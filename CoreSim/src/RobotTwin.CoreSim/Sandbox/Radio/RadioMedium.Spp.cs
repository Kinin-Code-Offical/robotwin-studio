using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Sandbox.Radio
{
    /// <summary>[spp] Something that happened on a node's Bluetooth Classic serial link: a client opened it (1) or it closed (2).</summary>
    public sealed class SppEvent
    {
        public const int Opened = 1, Closed = 2;
        public int Kind;
        public int Connection;
        public byte[] Peer = new byte[6];
        public double At;

        /// <summary>[spp-hci] Closed without a goodbye: the other side went out of range, off or restarted (its link timed out).</summary>
        public bool Lost;
    }

    /// <summary>[spp] A Bluetooth Classic serial port link (RFCOMM): a reliable, ordered byte stream each way.</summary>
    public sealed class SppConnection
    {
        public int Id;
        public Esp32RadioNode Client = null!;
        public Esp32RadioNode Server = null!;
        public bool Open = true;
        public double BadSince = double.NaN;
        public readonly Queue<(double At, byte[] Data)> ToServer = new Queue<(double, byte[])>();
        public readonly Queue<(double At, byte[] Data)> ToClient = new Queue<(double, byte[])>();
        public int ServerOffset, ClientOffset;   // how much of the first queued chunk each side has read
    }

    /// <summary>
    /// [spp] Bluetooth Classic's Serial Port Profile on the world's radio (BluetoothSerial, HC-05 style modules): a slave
    /// is discoverable under its name; a master finds it by name after an inquiry (the first full inquiry train, 1.28 s,
    /// up to 10.24 s before it gives up) or by address after paging, then each side writes bytes that arrive in order
    /// after a connection event and the time they take on air (about 1 Mbit/s of an EDR link's payload). Out of range or
    /// switched off for the supervision timeout, the link drops.
    /// </summary>
    public sealed partial class RadioMedium
    {
        private readonly Dictionary<int, SppConnection> _spp = new Dictionary<int, SppConnection>();

        /// <summary>[spp] Bluetooth serial modules on circuit pins (HC-05), served every step.</summary>
        public List<BtSerialModule> SerialModules { get; } = new List<BtSerialModule>();

        /// <summary>The time an inquiry takes to find a discoverable device (its first full train) and a page to reach a known one (s).</summary>
        public const double SppInquiry = 1.28, SppPage = 0.16, SppGiveUp = 10.24;

        /// <summary>
        /// [spp] BluetoothSerial's connect(name) on Bluedroid: its inquiry lasts 0x10 x 1.28 s; a device without EIR (a module
        /// that predates it) is named only after it, by a remote name request; connect() gives up after 32 s (SCAN_TIMEOUT).
        /// </summary>
        public const double BluedroidInquiry = 20.48, BluedroidGiveUp = 32.0;

        /// <summary>A payload's latency (s, a connection event) and the EDR link's payload rate (bit/s).</summary>
        public const double SppLatency = 0.008, SppRate = 1.0e6;

        /// <summary>The board's serial Bluetooth starts as a slave (discoverable as <paramref name="name"/>) or a master; its address.</summary>
        public byte[] SppBegin(Esp32RadioNode e, bool master, string name, double t)
        {
            lock (_gate)
            {
                e.SppOn = true;
                e.SppMaster = master;
                e.SppName = name ?? string.Empty;
                e.SppInquiryFrom = double.NaN;
                Raise(t, e, master ? ($"Bluetooth seri: ana cihaz ({e.SppName})", $"Bluetooth serial: master ({e.SppName})") : SppWaits(e));
                return e.BluetoothMac;
            }
        }

        private static Told SppWaits(Esp32RadioNode e) =>
            ($"Bluetooth seri: \"{e.SppName}\" görünür, bağlantı bekliyor", $"Bluetooth serial: \"{e.SppName}\" is discoverable and waits for a connection");

        public void SppEnd(Esp32RadioNode e, double t)
        {
            lock (_gate)
            {
                foreach (var c in _spp.Values.Where(c => c.Open && (c.Client == e || c.Server == e)).ToList()) CloseSpp(c, t, null);
                e.SppOn = false;
                e.SppInquiryFrom = double.NaN;
            }
        }

        /// <summary>
        /// A master's connection to a slave by name (null: by address; <paramref name="any"/>: the first that answers an
        /// inquiry, an HC-05's CMODE 1): its id; −2 while the inquiry or the page is under way; −1 when none answered within
        /// the inquiry's limit or the slave refused the PIN.
        /// </summary>
        /// <param name="paged">[spp-hci] The client's controller has already paged the slave (its ACL link is up): no wait.</param>
        /// <param name="pin">[spp-hci] The PIN the client's host gave its legacy pairing (instead of the node's own).</param>
        /// <param name="bluedroid">[spp] The client is an ESP32's BluetoothSerial: Bluedroid's inquiry and connect()'s 32 s wait.</param>
        public int SppConnect(Esp32RadioNode client, string? name, byte[]? address, double t, bool any = false, bool paged = false, string? pin = null, bool bluedroid = false)
        {
            lock (_gate)
            {
                if (!client.SppOn || !client.IsOn()) return -1;
                if (double.IsNaN(client.SppInquiryFrom)) client.SppInquiryFrom = t;
                double waited = paged ? BluedroidGiveUp : t - client.SppInquiryFrom;
                double giveUp = bluedroid && name != null ? BluedroidGiveUp : SppGiveUp;
                if (waited < (name != null || any ? SppInquiry : SppPage)) return -2;
                double rssi = double.NegativeInfinity;
                var server = _nodes.OfType<Esp32RadioNode>().FirstOrDefault(n => n != client && n.SppOn && !n.SppMaster && n.IsOn()
                    && (any || (name != null ? n.SppName == name : address != null && n.BluetoothMac.SequenceEqual(address)))
                    && !_spp.Values.Any(c => c.Open && c.Server == n)
                    && TryHop(n, client, RadioTech.Bluetooth, 8 * 60, t, NextSalt(), out rssi) && rssi >= RadioPropagation.SensitivityDbm(RadioTech.Bluetooth));
                if (server == null)
                {
                    if (waited < giveUp) return -2;
                    client.SppInquiryFrom = double.NaN;
                    Raise(t, client, any ? ("Bluetooth seri: menzilde bağlanılacak köle bulunamadı", "Bluetooth serial: no slave to connect to is in range")
                        : name != null ? ($"Bluetooth seri: \"{name}\" bulunamadı", $"Bluetooth serial: \"{name}\" was not found")
                        : ("Bluetooth seri: adresteki cihaz yanıt vermedi", "Bluetooth serial: the device at the address did not answer"), EventCodes.RadioFailed, true);
                    return -1;
                }

                // [spp] Bluedroid names a device without EIR (a module) only after its inquiry, by a remote name request
                if (bluedroid && name != null && server.SppPin.Length > 0 && waited < BluedroidInquiry + 2 * SppPage) return -2;
                // [hc05-at] legacy pairing: a module asks for its PIN and the master answers its own (an HC-05's, or the PIN a
                // BluetoothSerial sketch set); an ESP32 slave answers a module master the same way. Bluedroid leaves the request
                // unanswered when the sketch set none: the pairing hangs until connect() gives up. An emulated board pairs with
                // its own host stack (its controller asked the host already).
                string offered = pin ?? (client.SppPin.Length > 0 ? client.SppPin : client.SppOffer);
                bool clientModule = client.SppPin.Length > 0, serverModule = server.SppPin.Length > 0;
                string? asked = serverModule ? server.SppPin : clientModule && !server.SppHostPairs ? client.SppPin : null;
                string answered = serverModule ? offered : server.SppOffer;
                if (asked != null && answered != asked)
                {
                    if (answered.Length == 0 && waited < BluedroidGiveUp) return -2;   // the PIN request waits for an answer that never comes
                    client.SppInquiryFrom = double.NaN;
                    Raise(t, client, answered.Length == 0
                        ? ($"Bluetooth seri: {server.Name} PIN istedi, yanıt verilmedi (setPin yok)", $"Bluetooth serial: {server.Name} asked for a PIN and got no answer (no setPin)")
                        : ($"Bluetooth seri: {server.Name} eşleşmeyi reddetti (PIN uyuşmuyor)", $"Bluetooth serial: {server.Name} refused the pairing (the PINs differ)"), EventCodes.RadioFailed, true);
                    return -1;
                }

                client.SppInquiryFrom = double.NaN;

                var c = new SppConnection { Id = _nextConnection++, Client = client, Server = server };
                _spp[c.Id] = c;
                server.SppEvents.Add(new SppEvent { Kind = SppEvent.Opened, Connection = c.Id, Peer = client.BluetoothMac, At = t });
                Raise(t, client, ($"Bluetooth seri bağlandı: {server.Name} ({rssi:0} dBm)", $"Bluetooth serial connected: {server.Name} ({rssi:0} dBm)"), EventCodes.RadioConnected);
                return c.Id;
            }
        }

        /// <summary>[hc05-at] The discoverable serial slaves an inquiry from <paramref name="by"/> hears, with their levels (dBm).</summary>
        public List<(Esp32RadioNode Node, double Rssi)> SppInquire(Esp32RadioNode by, double t)
        {
            lock (_gate)
            {
                var found = new List<(Esp32RadioNode, double)>();
                foreach (var n in _nodes.OfType<Esp32RadioNode>())
                {
                    if (n == by || !n.SppOn || n.SppMaster || !n.IsOn()) continue;
                    double rssi = Rssi(n, by, RadioTech.Bluetooth, t);
                    if (rssi >= RadioPropagation.SensitivityDbm(RadioTech.Bluetooth)) found.Add((n, rssi));
                }

                return found;
            }
        }

        /// <summary>
        /// [spp-hci] An emulated board's controller with page scan on (connectable, found under its host's local name) or
        /// off (it can still page others); <paramref name="paging"/>: its host pages a slave (it starts as a master if it was
        /// not on). Its open links stay either way.
        /// </summary>
        public void SppScan(Esp32RadioNode e, bool connectable, string name, double t, bool paging = false)
        {
            lock (_gate)
            {
                bool was = e.SppOn && !e.SppMaster;
                string before = e.SppName;
                e.SppHostPairs = true;
                if (connectable)
                {
                    e.SppOn = true;
                    e.SppMaster = false;
                    e.SppName = name ?? string.Empty;
                    if (!was || before != e.SppName) Raise(t, e, SppWaits(e));
                }
                else if (e.SppOn || paging)
                {
                    if (!e.SppOn) e.SppName = name ?? string.Empty;
                    e.SppOn = true;
                    e.SppMaster = true;
                }
            }
        }

        /// <summary>
        /// [spp-hci] The node a page from <paramref name="by"/> to <paramref name="address"/> reaches (on, its serial Bluetooth
        /// started, in range), with its level (dBm); null: no answer (the page times out).
        /// </summary>
        public (Esp32RadioNode Node, double Rssi)? SppReach(Esp32RadioNode by, byte[] address, double t)
        {
            lock (_gate)
            {
                foreach (var n in _nodes.OfType<Esp32RadioNode>())
                {
                    if (n == by || !n.SppOn || !n.IsOn() || !n.BluetoothMac.SequenceEqual(address)) continue;
                    double rssi = Rssi(n, by, RadioTech.Bluetooth, t);
                    if (rssi >= RadioPropagation.SensitivityDbm(RadioTech.Bluetooth)) return (n, rssi);
                }

                return null;
            }
        }

        /// <summary>Bytes written to the link: they reach the other side in order, a connection event and their air time later.</summary>
        public int SppWrite(Esp32RadioNode from, int connection, byte[] data, double t)
        {
            lock (_gate)
            {
                if (!_spp.TryGetValue(connection, out var c) || !c.Open || (c.Client != from && c.Server != from)) return -1;
                var queue = from == c.Client ? c.ToServer : c.ToClient;
                double at = t + SppLatency + data.Length * 8 / SppRate;
                if (queue.Count > 0) at = Math.Max(at, queue.Last().At);
                queue.Enqueue((at, (byte[])data.Clone()));
                from.Stats.Sent(t, data.Length);
                return data.Length;
            }
        }

        /// <summary>What has arrived for <paramref name="by"/> on the link by <paramref name="t"/>, at most <paramref name="max"/> bytes; null when it is closed and empty.</summary>
        public byte[]? SppRead(Esp32RadioNode by, int connection, int max, double t)
        {
            lock (_gate)
            {
                if (!_spp.TryGetValue(connection, out var c) || (c.Client != by && c.Server != by)) return null;
                bool server = by == c.Server;
                var queue = server ? c.ToServer : c.ToClient;
                int offset = server ? c.ServerOffset : c.ClientOffset;
                var got = new List<byte>();
                while (queue.Count > 0 && queue.Peek().At <= t && got.Count < max)
                {
                    var chunk = queue.Peek().Data;
                    int take = Math.Min(max - got.Count, chunk.Length - offset);
                    for (int i = 0; i < take; i++) got.Add(chunk[offset + i]);
                    offset += take;
                    if (offset >= chunk.Length)
                    {
                        queue.Dequeue();
                        offset = 0;
                    }
                }

                if (server) c.ServerOffset = offset;
                else c.ClientOffset = offset;
                if (got.Count > 0) by.Stats.Received(t);
                return got.Count == 0 && !c.Open && queue.Count == 0 ? null : got.ToArray();
            }
        }

        public void SppDisconnect(Esp32RadioNode by, int connection, double t)
        {
            lock (_gate)
            {
                if (_spp.TryGetValue(connection, out var c) && c.Open && (c.Client == by || c.Server == by)) CloseSpp(c, t, null);
            }
        }

        /// <summary>The next event due for the node by <paramref name="t"/>, or null.</summary>
        public SppEvent? SppPoll(Esp32RadioNode e, double t)
        {
            lock (_gate)
            {
                int best = -1;
                for (int i = 0; i < e.SppEvents.Count; i++)
                    if (e.SppEvents[i].At <= t && (best < 0 || e.SppEvents[i].At < e.SppEvents[best].At)) best = i;
                if (best < 0) return null;
                var ev = e.SppEvents[best];
                e.SppEvents.RemoveAt(best);
                return ev;
            }
        }

        private void CloseSpp(SppConnection c, double t, Told? reason)
        {
            c.Open = false;
            c.Client.SppEvents.Add(new SppEvent { Kind = SppEvent.Closed, Connection = c.Id, Peer = c.Server.BluetoothMac, At = t, Lost = reason != null });
            c.Server.SppEvents.Add(new SppEvent { Kind = SppEvent.Closed, Connection = c.Id, Peer = c.Client.BluetoothMac, At = t, Lost = reason != null });
            if (reason is { } why)
                Raise(t, c.Client, ($"Bluetooth seri bağlantısı koptu: {c.Server.Name} ({why.Turkish})", $"Bluetooth serial connection lost: {c.Server.Name} ({why.English})"), EventCodes.RadioLost, true);
        }

        /// <summary>[spp] The open links, for the radio panel and the overlay.</summary>
        private IEnumerable<RadioLink> SppLinks(double t) =>
            _spp.Values.Where(c => c.Open).Select(c => new RadioLink(c.Server, c.Client, RadioTech.Bluetooth, Rssi(c.Server, c.Client, RadioTech.Bluetooth, t), "BT seri (SPP)"));

        /// <summary>[spp] What a node's serial Bluetooth is doing, for its status line.</summary>
        private Told? DescribeSpp(Esp32RadioNode e)
        {
            if (!e.SppOn) return null;
            var c = _spp.Values.FirstOrDefault(x => x.Open && (x.Client == e || x.Server == e));
            if (c != null)
            {
                string other = c.Client == e ? c.Server.Name : c.Client.Name;
                return ($"BT seri: {other} ile bağlı", $"BT serial: connected to {other}");
            }

            if (e.SppMaster) return double.IsNaN(e.SppInquiryFrom) ? ("BT seri: ana cihaz", "BT serial: master") : ("BT seri: aranıyor…", "BT serial: searching…");
            return ($"BT seri \"{e.SppName}\": bağlantı bekliyor", $"BT serial \"{e.SppName}\": waiting for a connection");
        }

        /// <summary>A link out of range, or with a side off, for the supervision timeout drops.</summary>
        private void SuperviseSpp(double t)
        {
            foreach (var c in _spp.Values.Where(c => c.Open).ToList())
            {
                bool off = !c.Client.IsOn() || !c.Server.IsOn();
                double rssi = off ? -200 : Rssi(c.Server, c.Client, RadioTech.Bluetooth, t);
                if (off || rssi < RadioPropagation.SensitivityDbm(RadioTech.Bluetooth))
                {
                    if (double.IsNaN(c.BadSince)) c.BadSince = t;
                    if (t - c.BadSince >= SupervisionTimeout) CloseSpp(c, t, Silent(off, rssi));
                }
                else
                {
                    c.BadSince = double.NaN;
                }
            }
        }

        private void ResetSpp(Esp32RadioNode e, double t)
        {
            foreach (var c in _spp.Values.Where(c => c.Open && (c.Client == e || c.Server == e)).ToList()) CloseSpp(c, t, Restarted);
        }
    }
}
