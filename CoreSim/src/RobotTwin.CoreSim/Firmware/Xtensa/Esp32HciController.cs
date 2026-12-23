using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;

namespace RobotTwin.CoreSim.Firmware.Xtensa
{
    /// <summary>
    /// [ble] The ESP32's Bluetooth controller as the firmware's own host stack (Bluedroid, built in) sees it over VHCI: HCI
    /// command packets in, events and ACL data out, H4 framed (a type byte first). The controller's link layer is the world's
    /// radio (<see cref="IEsp32WifiNetwork"/>, one node of the medium): advertising goes out with the host's own advertising and
    /// scan-response data, scanning reports what the node hears (beacons, other boards in either mode) as advertising reports,
    /// and a connection the host makes as central reaches the peer's GATT table through the medium's link: the controller
    /// serves that table over ATT (discovery, read, write, notifications) so everything above HCI runs as built.
    /// </summary>
    public sealed partial class Esp32HciController
    {
        private readonly IEsp32WifiNetwork? _radio;

        public Esp32HciController(IEsp32WifiNetwork? radio) => _radio = radio;

        /// <summary>What the controller tells the board's log (commands it does not know, connections).</summary>
        public Action<Told>? Log;

        /// <summary>Every HCI packet each way, for debugging a host stack (RW_HCI_TRACE names a file to append them to).</summary>
        public Action<string>? TraceHci = Environment.GetEnvironmentVariable("RW_HCI_TRACE") is { Length: > 0 } file
            ? line => { lock (TraceGate) System.IO.File.AppendAllText(file, line + Environment.NewLine); }
            : null;

        private static readonly object TraceGate = new object();

        private readonly List<(byte[] Packet, double At)> _toHost = new List<(byte[], double)>();

        /// <summary>The next packet for the host due by <paramref name="t"/> (H4: 0x04 event, 0x02 ACL), oldest first.</summary>
        public bool TakeForHost(double t, out byte[] packet)
        {
            packet = Array.Empty<byte>();
            if (_toHost.Count == 0 || _toHost[0].At > t) return false;
            packet = _toHost[0].Packet;
            _toHost.RemoveAt(0);
            TraceHci?.Invoke($"{t:0.000000} <C {BitConverter.ToString(packet)}");
            return true;
        }

        public int Pending => _toHost.Count;

        private double _now;

        private void Send(byte[] packet, double delay = 20e-6)
        {
            double at = Math.Max(_now + delay, _toHost.Count > 0 ? _toHost[_toHost.Count - 1].At : 0);
            _toHost.Add((packet, at));
        }

        // ================================================================ from the host

        /// <summary>A packet the host sent (H4 framed).</summary>
        public void FromHost(byte[] h4, double t)
        {
            _now = t;
            TraceHci?.Invoke($"{t:0.000000} H> {BitConverter.ToString(h4)}");
            if (h4.Length < 1) return;
            switch (h4[0])
            {
                case 0x01 when h4.Length >= 4:
                    ushort opcode = (ushort)(h4[1] | h4[2] << 8);
                    int n = Math.Min(h4[3], h4.Length - 4);
                    var p = new byte[n];
                    Array.Copy(h4, 4, p, 0, n);
                    Command(opcode, p, t);
                    break;
                case 0x02 when h4.Length >= 5:
                    AclFromHost(h4, t);
                    break;
            }
        }

        // ================================================================ HCI events

        private void Event(byte code, params byte[] data)
        {
            var e = new byte[3 + data.Length];
            e[0] = 0x04;
            e[1] = code;
            e[2] = (byte)data.Length;
            Array.Copy(data, 0, e, 3, data.Length);
            Send(e);
        }

        private void Complete(ushort opcode, params byte[] ret) =>
            Event(0x0E, new byte[] { 1, (byte)opcode, (byte)(opcode >> 8) }.Concat(ret).ToArray());

        private void Status(ushort opcode, byte status = 0) => Event(0x0F, status, 1, (byte)opcode, (byte)(opcode >> 8));

        private void LeMeta(byte sub, params byte[] data) => Event(0x3E, new[] { sub }.Concat(data).ToArray());

        private static byte[] U16(int v) => new[] { (byte)v, (byte)(v >> 8) };

        private static byte[] Zeros(int n) => new byte[n];

        // ================================================================ commands

        private byte[] _localName = new byte[248];
        private byte[] _randomAddress = new byte[6];
        private double _advInterval = 0.1;
        private int _advType;
        private byte[] _advData = Array.Empty<byte>(), _scanResponse = Array.Empty<byte>();
        private bool _advertising;
        private bool _scanning, _activeScan, _filterDuplicates;
        private double _scanFrom;
        private readonly HashSet<string> _reported = new HashSet<string>(StringComparer.Ordinal);
        private (byte[] Address, byte AddressType, int Interval, int Latency, int Timeout)? _connecting;
        private double _connectRetry;

        private void Command(ushort opcode, byte[] p, double t)
        {
            if (ClassicCommand(opcode, p, t)) return;   // [bt-classic] BR/EDR (Esp32HciController.Classic.cs)
            switch (opcode)
            {
                // ---------------------------------------------------------------- link control
                case 0x0406:   // Disconnect
                {
                    int handle = (p[0] | p[1] << 8) & 0x0FFF;
                    Status(opcode);
                    if (_links.TryGetValue(handle, out var link))
                    {
                        _radio?.BleDisconnect(link.Medium, t);
                        Drop(handle, 0x16);   // connection terminated by the local host
                    }

                    return;
                }
                case 0x041D:   // Read Remote Version Information
                {
                    int handle = p[0] | p[1] << 8;
                    Status(opcode);
                    Event(0x0C, new byte[] { 0, (byte)handle, (byte)(handle >> 8), 8 }.Concat(U16(0x02E5)).Concat(U16(0x030D)).ToArray());
                    return;
                }
                // ---------------------------------------------------------------- controller and baseband
                case 0x0C03:   // Reset
                    _advertising = _scanning = false;
                    ResetClassic(t);
                    _links.Clear();
                    _connecting = null;
                    _radio?.BleAdvertise(false, _advInterval, _advData, _scanResponse, true, t);
                    Complete(opcode, 0);
                    return;
                case 0x0C14:   // Read Local Name
                    Complete(opcode, new byte[] { 0 }.Concat(_localName.Concat(Zeros(248)).Take(248)).ToArray());
                    return;
                case 0x0C23: Complete(opcode, 0, 0, 0, 0); return;                      // Read Class of Device
                case 0x0C35: return;                                                   // Host Number Of Completed Packets: no event
                case 0x0C58: Complete(opcode, 0, 3); return;                           // Read Inquiry Response Tx Power
                case 0x0C6C: Complete(opcode, 0, 1, 0); return;                        // Read LE Host Support
                case 0x0C79: Complete(opcode, 0, 0); return;                           // Read Secure Connections Host Support
                case 0x0C7B: Complete(opcode, 0, p.Length > 1 ? p[0] : (byte)0, p.Length > 1 ? p[1] : (byte)0, 0xB8, 0x0B); return;   // Read Authenticated Payload Timeout

                // ---------------------------------------------------------------- informational
                case 0x1001:   // Read Local Version Information: Bluetooth 4.2, Espressif
                    Complete(opcode, new byte[] { 0, 8 }.Concat(U16(0x030D)).Concat(new byte[] { 8 }).Concat(U16(0x02E5)).Concat(U16(0x030D)).ToArray());
                    return;
                case 0x1002:   // Read Local Supported Commands
                {
                    var cmds = new byte[64];
                    for (int i = 0; i < 36; i++) cmds[i] = 0xFF;
                    Complete(opcode, new byte[] { 0 }.Concat(cmds).ToArray());
                    return;
                }
                case 0x1003:   // Read Local Supported Features: BR/EDR with LE (controller), SSP, extended features
                    Complete(opcode, 0, 0xBF, 0xEE, 0xCD, 0xFE, 0xDB, 0xFF, 0x7B, 0x87);
                    return;
                case 0x1004:   // Read Local Extended Features
                {
                    byte page = p.Length > 0 ? p[0] : (byte)0;
                    var f = page == 0 ? new byte[] { 0xBF, 0xEE, 0xCD, 0xFE, 0xDB, 0xFF, 0x7B, 0x87 } : page == 1 ? new byte[] { 0x03, 0, 0, 0, 0, 0, 0, 0 } : new byte[8];
                    Complete(opcode, new byte[] { 0, page, 2 }.Concat(f).ToArray());
                    return;
                }
                case 0x1005:   // Read Buffer Size: ACL 1021 × 9, SCO 255 × 4
                    Complete(opcode, new byte[] { 0 }.Concat(U16(1021)).Concat(new byte[] { 255 }).Concat(U16(9)).Concat(U16(4)).ToArray());
                    return;
                case 0x1009:   // Read BD_ADDR
                    Complete(opcode, new byte[] { 0 }.Concat(Reversed(Address)).ToArray());
                    return;
                case 0x1405:   // Read RSSI
                    Complete(opcode, 0, p.Length > 0 ? p[0] : (byte)0, p.Length > 1 ? p[1] : (byte)0, unchecked((byte)(sbyte)-60));
                    return;

                // ---------------------------------------------------------------- LE
                case 0x2002:   // LE Read Buffer Size: 251 bytes × 10
                    Complete(opcode, new byte[] { 0 }.Concat(U16(251)).Concat(new byte[] { 10 }).ToArray());
                    return;
                case 0x2003:   // LE Read Local Supported Features: encryption, parameters request, extended reject, slave features, ping, data length
                    Complete(opcode, 0, 0x3F, 0, 0, 0, 0, 0, 0, 0);
                    return;
                case 0x2005:   // LE Set Random Address
                    _randomAddress = p.Take(6).ToArray();
                    Complete(opcode, 0);
                    return;
                case 0x2006:   // LE Set Advertising Parameters
                    if (p.Length >= 5)
                    {
                        int min = p[0] | p[1] << 8, max = p[2] | p[3] << 8;
                        _advInterval = Math.Max(0.02, (min + max) / 2.0 * 0.625e-3);
                        _advType = p[4];
                    }

                    Complete(opcode, 0);
                    return;
                case 0x2007: Complete(opcode, 0, 3); return;   // LE Read Advertising Channel Tx Power: +3 dBm
                case 0x2008:   // LE Set Advertising Data
                    _advData = p.Length > 0 ? p.Skip(1).Take(Math.Min(31, (int)p[0])).ToArray() : Array.Empty<byte>();
                    Complete(opcode, 0);
                    if (_advertising) Advertise(t);
                    return;
                case 0x2009:   // LE Set Scan Response Data
                    _scanResponse = p.Length > 0 ? p.Skip(1).Take(Math.Min(31, (int)p[0])).ToArray() : Array.Empty<byte>();
                    Complete(opcode, 0);
                    if (_advertising) Advertise(t);
                    return;
                case 0x200A:   // LE Set Advertise Enable
                    _advertising = p.Length > 0 && p[0] != 0;
                    Complete(opcode, 0);
                    Advertise(t);
                    return;
                case 0x200B:   // LE Set Scan Parameters
                    _activeScan = p.Length > 0 && p[0] == 1;
                    Complete(opcode, 0);
                    return;
                case 0x200C:   // LE Set Scan Enable
                {
                    bool on = p.Length > 0 && p[0] != 0;
                    if (on && !_scanning)
                    {
                        _scanFrom = t;
                        _reported.Clear();
                    }

                    _scanning = on;
                    _filterDuplicates = p.Length > 1 && p[1] != 0;
                    Complete(opcode, 0);
                    return;
                }
                case 0x200D:   // LE Create Connection
                {
                    Status(opcode);
                    if (p.Length >= 25)
                    {
                        var address = Reversed(p.Skip(6).Take(6).ToArray());
                        _connecting = (address, p[5], p[13] | p[14] << 8, p[17] | p[18] << 8, p[19] | p[20] << 8);
                        _connectRetry = t;
                        TryConnect(t);
                    }

                    return;
                }
                case 0x200E:   // LE Create Connection Cancel
                    Complete(opcode, 0);
                    if (_connecting is { } c)
                    {
                        _connecting = null;
                        LeMeta(0x01, new byte[] { 0x02, 0, 0, 0, c.AddressType }.Concat(Reversed(c.Address)).Concat(Zeros(7)).ToArray());
                    }

                    return;
                case 0x200F: Complete(opcode, 0, 12); return;   // LE Read White List Size
                case 0x2013:   // LE Connection Update
                {
                    int handle = p[0] | p[1] << 8;
                    Status(opcode);
                    if (p.Length >= 10)
                        LeMeta(0x03, new byte[] { 0, (byte)handle, (byte)(handle >> 8) }.Concat(U16(p[2] | p[3] << 8)).Concat(U16(p[6] | p[7] << 8)).Concat(U16(p[8] | p[9] << 8)).ToArray());
                    return;
                }
                case 0x2016:   // LE Read Remote Features
                {
                    int handle = p[0] | p[1] << 8;
                    Status(opcode);
                    LeMeta(0x04, 0, (byte)handle, (byte)(handle >> 8), 0x3F, 0, 0, 0, 0, 0, 0, 0);
                    return;
                }
                case 0x2017:   // LE Encrypt: AES-128 of the plaintext with the key (both least significant octet first)
                {
                    var key = Reversed(p.Take(16).ToArray());
                    var plain = Reversed(p.Skip(16).Take(16).ToArray());
                    using var aes = Aes.Create();
                    aes.Key = key;
                    aes.Mode = CipherMode.ECB;
                    aes.Padding = PaddingMode.None;
                    var cipher = aes.CreateEncryptor().TransformFinalBlock(plain, 0, 16);
                    Complete(opcode, new byte[] { 0 }.Concat(Reversed(cipher)).ToArray());
                    return;
                }
                case 0x2018:   // LE Rand
                {
                    var r = new byte[8];
                    _rng.NextBytes(r);
                    Complete(opcode, new byte[] { 0 }.Concat(r).ToArray());
                    return;
                }
                case 0x201C: Complete(opcode, 0, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x03, 0, 0); return;   // LE Read Supported States
                case 0x2022: Complete(opcode, 0, p.Length > 0 ? p[0] : (byte)0, p.Length > 1 ? p[1] : (byte)0); return;   // LE Set Data Length
                case 0x2023: Complete(opcode, new byte[] { 0 }.Concat(U16(251)).Concat(U16(2120)).ToArray()); return;   // LE Read Suggested Default Data Length
                case 0x202A: Complete(opcode, 0, 8); return;   // LE Read Resolving List Size
                case 0x202F: Complete(opcode, new byte[] { 0 }.Concat(U16(251)).Concat(U16(2120)).Concat(U16(251)).Concat(U16(2120)).ToArray()); return;   // LE Read Maximum Data Length
            }

            // Setting writes that answer with their status alone (masks, timeouts, modes, filters, lists, host features).
            if (StatusOnly.Contains(opcode) || (opcode >> 10) == 0x3F)
            {
                Complete(opcode, 0);
                if ((opcode >> 10) == 0x3F && _vendorSeen.Add(opcode)) Log?.Invoke(($"BLE: üretici komutu 0x{opcode:X4} onaylandı", $"BLE: vendor command 0x{opcode:X4} acknowledged"));
                return;
            }

            Log?.Invoke(($"BLE: bilinmeyen HCI komutu 0x{opcode:X4} ({p.Length} bayt)", $"BLE: unknown HCI command 0x{opcode:X4} ({p.Length} bytes)"));
            Complete(opcode, 0x01);   // unknown HCI command
        }

        private static readonly HashSet<ushort> StatusOnly = new HashSet<ushort>
        {
            0x080F,                                                                                     // Write Default Link Policy
            0x0C01, 0x0C05, 0x0C16, 0x0C18, 0x0C1A, 0x0C1C, 0x0C1E, 0x0C24, 0x0C2F, 0x0C31, 0x0C33, 0x0C3A,   // masks, timeouts, scan enable, class, flow control
            0x0C43, 0x0C45, 0x0C47, 0x0C52, 0x0C56, 0x0C59, 0x0C5B, 0x0C63, 0x0C6D, 0x0C7A, 0x0C7C,     // inquiry/page scan types, EIR, SSP, LE host
            0x2001, 0x2010, 0x2011, 0x2012, 0x2014, 0x2024, 0x2027, 0x2028, 0x2029, 0x202D, 0x202E,     // LE masks, white and resolving lists
        };

        private readonly Random _rng = new Random(0x5EED);
        private readonly HashSet<ushort> _vendorSeen = new HashSet<ushort>();

        /// <summary>The controller's public address (the board's Bluetooth MAC, most significant octet first).</summary>
        public byte[] Address => _radio?.BluetoothMac ?? new byte[] { 0x24, 0x0A, 0xC4, 0, 0, 2 };

        private static byte[] Reversed(byte[] b)
        {
            var r = (byte[])b.Clone();
            Array.Reverse(r);
            return r;
        }

        private void Advertise(double t)
        {
            if (_radio == null) return;
            if (_advertising) _radio.BleTableOverAtt(!_tableWatched && !_tableFound);   // [ble] NimBLE's table: found once a client connects
            _radio.BleAdvertise(_advertising, _advInterval, _advData, _scanResponse, _advType == 0 || _advType == 1, t);
        }

        // ================================================================ each slice

        /// <summary>Scanning reports, connection attempts, and what the world's link brings (notifications, the peer leaving).</summary>
        public void Service(double t)
        {
            _now = t;
            ServiceClassic(t);
            if (_radio == null) return;
            if (_scanning && t - _scanFrom >= 0.05)
            {
                foreach (var r in _radio.BleScan(_scanFrom, t))
                {
                    string key = BitConverter.ToString(r.Address);
                    if (_filterDuplicates && !_reported.Add(key)) continue;
                    byte type = r.Connectable ? (byte)0x00 : r.ScanResponse.Length > 0 ? (byte)0x02 : (byte)0x03;
                    Report(type, r.Address, r.Adv, r.Rssi);
                    if (_activeScan && r.ScanResponse.Length > 0) Report(0x04, r.Address, r.ScanResponse, r.Rssi);
                }

                _scanFrom = t;
            }

            Refresh(t);
            if (_connecting != null && t - _connectRetry >= 0.05)
            {
                _connectRetry = t;
                TryConnect(t);
            }

            while (_radio.BlePoll(t) is { } ev)
            {
                if (ev.Kind == 3)
                {
                    // a client connected to the board's own server: the controller is the peripheral of a new link
                    // the host sets the link up (L2CAP, remote features) before it takes ATT on it: the controller's first request waits a little
                    var made = new Link { Handle = _nextHandle++, Medium = ev.Connection, Peripheral = true, NextRefresh = t + 0.03, ReadyAt = t + 0.03 };
                    _links[made.Handle] = made;
                    Request(made, new byte[] { 0x02 }.Concat(U16(247)).ToArray());   // as a client would: the MTU first
                    if (!_tableWatched && !_tableFound)
                    {
                        made.Discovery = new Discovery();
                        Request(made, ServicesFrom(1), DiscoveryRequest);
                    }
                    _advertising = false;   // a connectable advertiser stops on connection
                    Log?.Invoke(($"BLE: {Mac(ev.Peer)} bağlandı (çevre birimi)", $"BLE: {Mac(ev.Peer)} connected (peripheral)"));
                    LeMeta(0x01, new byte[] { 0, (byte)made.Handle, (byte)(made.Handle >> 8), 1, 0 }.Concat(Reversed(ev.Peer))
                        .Concat(U16(24)).Concat(U16(0)).Concat(U16(400)).Concat(new byte[] { 0 }).ToArray());
                    continue;
                }

                var link = _links.Values.FirstOrDefault(l => l.Medium == ev.Connection);
                if (link == null) continue;
                switch (ev.Kind)
                {
                    case 2 when link.Peripheral:   // a client wrote one of the board's characteristics: an ATT write to its server
                        if (_localByMedium.TryGetValue(ev.Handle, out var local))
                            Request(link, new byte[] { 0x12, (byte)local.Value, (byte)(local.Value >> 8) }.Concat(ev.Data.Take(link.Mtu - 3)).ToArray());
                        break;
                    case 6 when link.Peripheral:   // a client reads: the app's value, read over ATT now
                        if (_localByMedium.TryGetValue(ev.Handle, out var asked) && asked.Readable)
                            Request(link, new byte[] { 0x0A, (byte)asked.Value, (byte)(asked.Value >> 8) }, asked.Value);
                        break;
                    case 5 when link.Peripheral:   // a client turned notifications on or off: a write to the characteristic's CCCD
                        if (_localByMedium.TryGetValue(ev.Handle, out var sub) && sub.Cccd != 0)
                            Request(link, new byte[] { 0x12, (byte)sub.Cccd, (byte)(sub.Cccd >> 8), ev.Data.Length > 0 ? ev.Data[0] : (byte)0, 0 });
                        break;
                    case 1:   // a notification from the peer's characteristic
                        if (link.ValueOf.TryGetValue(ev.Handle, out var attr))
                        {
                            var value = ev.Data.Take(Math.Max(0, link.Mtu - 3)).ToArray();
                            Att(link, new byte[] { (byte)(attr.Indicate ? 0x1D : 0x1B), (byte)attr.Handle, (byte)(attr.Handle >> 8) }.Concat(value).ToArray());
                        }

                        break;
                    case 4:   // the peer left (or the link's supervision timed out)
                        Drop(link.Handle, 0x13);
                        break;
                }
            }
        }

        private void Report(byte type, byte[] address, byte[] data, int rssi)
        {
            var d = data.Take(31).ToArray();
            LeMeta(0x02, new byte[] { 1, type, 0 }.Concat(Reversed(address)).Concat(new[] { (byte)d.Length }).Concat(d).Concat(new[] { unchecked((byte)(sbyte)Math.Max(-127, Math.Min(20, rssi))) }).ToArray());
        }

        // ================================================================ connections (central) and their ATT

        private sealed class Attr
        {
            public ushort Handle;
            public byte[] Type = Array.Empty<byte>();   // 2 or 16 octets, least significant first
            public byte[] Value = Array.Empty<byte>();
            public int Medium = -1;                      // the medium's characteristic handle, for a value
            public ushort GroupEnd;                      // a service's last handle
            public bool IsService, IsDeclaration, IsValue, IsCccd, Indicate;
            public Attr? ValueOf;                        // a CCCD's characteristic value
        }

        private sealed class Link
        {
            public int Handle, Medium, Mtu = 23;
            public bool Peripheral;

            // [ble] the controller as the client of the firmware's own server: one request at a time, as ATT has it
            public readonly Queue<(byte[] Pdu, int Reads)> Requests = new Queue<(byte[], int)>();
            public bool Waiting;
            public int Reading;
            public double NextRefresh, ReadyAt;

            // [ble] the firmware's own table being found over ATT (see Discovery); as a central, the peer's table not yet known
            public Discovery? Discovery;
            public bool DbPending;
            public readonly List<byte[]> Deferred = new List<byte[]>();

            // [ble] a central's read of a live value, answered once the server's fresh value is in (or after a while)
            public (byte Op, int Handle, int Offset, int Medium, int Version, double Until)? PendingRead;
            public readonly List<Attr> Db = new List<Attr>();
            public readonly Dictionary<int, Attr> ValueOf = new Dictionary<int, Attr>();
            public readonly List<byte> Rx = new List<byte>();

            // [bt-classic] a BR/EDR link: the peer's stack as the controller stands in for it (null: an LE link)
            public Bredr? Classic;
        }

        private readonly Dictionary<int, Link> _links = new Dictionary<int, Link>();
        private int _nextHandle = 1;

        // ---------------------------------------------------------------- the board's own GATT server, as the world sees it

        private sealed class LocalAttr
        {
            public int Value, Cccd, Medium;
            public bool Readable;
        }

        private readonly Dictionary<int, LocalAttr> _localByMedium = new Dictionary<int, LocalAttr>();
        private readonly Dictionary<int, LocalAttr> _localByHandle = new Dictionary<int, LocalAttr>();

        /// <summary>
        /// [ble] A characteristic the firmware's GATT server added (its service and UUID, its attribute handle, ATT's property
        /// bits): the world's clients find it, read the value the firmware sets, and their writes come back to the server.
        /// </summary>
        public void AddLocalCharacteristic(string service, string uuid, int handle, byte attProperties, byte[]? value)
        {
            if (_radio == null) return;
            _tableWatched = true;
            _radio.BleTableOverAtt(false);
            RegisterLocal(service, uuid, handle, attProperties, value);
        }

        private void RegisterLocal(string service, string uuid, int handle, byte attProperties, byte[]? value)
        {
            if (_radio == null) return;
            int medium = _radio.BleAddCharacteristic(service, uuid, ArduinoProperties(attProperties));
            if (medium < 0) return;
            var a = new LocalAttr { Value = handle, Medium = medium, Readable = (attProperties & 0x02) != 0 };
            _localByMedium[medium] = a;
            _localByHandle[handle] = a;
            if (value != null) _radio.BleSetValue(medium, value, false, _now);
        }

        /// <summary>[ble] The firmware's server added a descriptor; a CCCD (0x2902) belongs to the characteristic before it.</summary>
        public void AddLocalDescriptor(int handle, ushort uuid16)
        {
            if (uuid16 != 0x2902) return;
            var owner = _localByHandle.Values.Where(a => a.Value < handle).OrderByDescending(a => a.Value).FirstOrDefault();
            if (owner != null && owner.Cccd == 0) owner.Cccd = handle;
        }

        /// <summary>[ble] The firmware set a characteristic's value (esp_ble_gatts_set_attr_value): what the world's clients read.</summary>
        public void SetLocalValue(int handle, byte[] value)
        {
            if (_radio != null && _localByHandle.TryGetValue(handle, out var a)) _radio.BleSetValue(a.Medium, value, false, _now);
        }

        private static uint ArduinoProperties(byte p) => (uint)(((p & 0x02) != 0 ? 1 : 0) | ((p & 0x08) != 0 ? 2 : 0) | ((p & 0x10) != 0 ? 4 : 0)
                                                               | ((p & 0x01) != 0 ? 8 : 0) | ((p & 0x20) != 0 ? 16 : 0) | ((p & 0x04) != 0 ? 32 : 0));

        private void TryConnect(double t)
        {
            if (_connecting is not { } c || _radio == null) return;
            int id = _radio.BleConnect(c.Address, t);
            if (id < 0) return;
            _connecting = null;
            var link = new Link { Handle = _nextHandle++, Medium = id };
            if (_radio.BleServerDiscovering(id)) link.DbPending = true;   // [ble] its stack's table is being found: the host's discovery waits
            else BuildDatabase(link, _radio.BleServerTable(id));
            _links[link.Handle] = link;
            Log?.Invoke(($"BLE: {Mac(c.Address)} ile bağlandı (merkez, {link.Db.Count} öznitelik)", $"BLE: connected to {Mac(c.Address)} (central, {link.Db.Count} attributes)"));
            LeMeta(0x01, new byte[] { 0, (byte)link.Handle, (byte)(link.Handle >> 8), 0, c.AddressType }.Concat(Reversed(c.Address))
                .Concat(U16(c.Interval)).Concat(U16(c.Latency)).Concat(U16(c.Timeout)).Concat(new byte[] { 0 }).ToArray());
        }

        private static string Mac(byte[] a) => string.Join(":", a.Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));

        private void Drop(int handle, byte reason)
        {
            if (_links.TryGetValue(handle, out var gone) && gone.Discovery != null) _radio?.BleDiscovered(gone.Medium);
            if (!_links.Remove(handle)) return;
            Event(0x05, 0, (byte)handle, (byte)(handle >> 8), reason);
        }

        /// <summary>The peer's GATT table as attributes: each service, its characteristics' declarations and values, a CCCD for those that notify or indicate.</summary>
        private static void BuildDatabase(Link link, List<(string Service, string Uuid, int Handle, uint Properties)> table)
        {
            ushort h = 1;
            foreach (var service in table.GroupBy(c => c.Service.Trim().ToLowerInvariant()).OrderBy(g => g.Min(c => c.Handle)))
            {
                var s = new Attr { Handle = h++, Type = U16Le(0x2800), Value = UuidBytes(service.First().Service), IsService = true };
                link.Db.Add(s);
                foreach (var c in service.OrderBy(c => c.Handle))
                {
                    byte props = AttProperties(c.Properties);
                    var uuid = UuidBytes(c.Uuid);
                    ushort valueHandle = (ushort)(h + 1);
                    link.Db.Add(new Attr { Handle = h++, Type = U16Le(0x2803), Value = new[] { props, (byte)valueHandle, (byte)(valueHandle >> 8) }.Concat(uuid).ToArray(), IsDeclaration = true });
                    var value = new Attr { Handle = h++, Type = uuid, Medium = c.Handle, IsValue = true, Indicate = (props & 0x30) == 0x20 };
                    link.Db.Add(value);
                    link.ValueOf[c.Handle] = value;
                    if ((props & 0x30) != 0) link.Db.Add(new Attr { Handle = h++, Type = U16Le(0x2902), Value = new byte[2], IsCccd = true, ValueOf = value });
                }

                s.GroupEnd = (ushort)(h - 1);
            }
        }

        /// <summary>Arduino's property bits (the medium's) as ATT's.</summary>
        private static byte AttProperties(uint p) => (byte)(((p & 1) != 0 ? 0x02 : 0) | ((p & 2) != 0 ? 0x08 : 0) | ((p & 4) != 0 ? 0x10 : 0)
                                                           | ((p & 8) != 0 ? 0x01 : 0) | ((p & 16) != 0 ? 0x20 : 0) | ((p & 32) != 0 ? 0x04 : 0));

        private static byte[] U16Le(int v) => new[] { (byte)v, (byte)(v >> 8) };

        /// <summary>A UUID as ATT carries it: 16-bit ("180F", "0x180F") or 128-bit, least significant octet first.</summary>
        public static byte[] UuidBytes(string uuid)
        {
            string s = uuid.Trim().Replace("-", string.Empty);
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s.Substring(2);
            if (s.Length <= 4 && ushort.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort u16)) return U16Le(u16);
            if (s.Length == 8 && uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint u32)) s = u32.ToString("X8", CultureInfo.InvariantCulture) + "00001000800000805F9B34FB";
            if (s.Length != 32) return U16Le(0);
            var b = new byte[16];
            for (int i = 0; i < 16; i++) b[15 - i] = byte.Parse(s.Substring(2 * i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return b;
        }

        // ---------------------------------------------------------------- the firmware's table found over ATT

        /// <summary>The request slot of a discovery step (an ATT request the controller sends the firmware's server).</summary>
        private const int DiscoveryRequest = -1;

        /// <summary>Bluedroid's table was watched being built (its GATT API); found over ATT for any other stack (NimBLE).</summary>
        private bool _tableWatched, _tableFound;

        /// <summary>
        /// [ble] The firmware's GATT server found as a client finds it, for a host stack whose building of it the emulator
        /// does not watch (NimBLE): its primary services (Read By Group Type), each one's characteristics (Read By Type), the
        /// CCCD of each that notifies or indicates (Find Information). Each request waits for the server's answer, as ATT
        /// has it; then the table is the world's to read, write and subscribe to, as with Bluedroid's.
        /// </summary>
        private sealed class Discovery
        {
            public int Phase;   // 0 services, 1 characteristics, 2 descriptors
            public int Index;
            public readonly List<(int Start, int End, string Uuid)> Services = new List<(int, int, string)>();
            public readonly List<(int Decl, int Value, byte Props, string Uuid, int Service)> Chars = new List<(int, int, byte, string, int)>();
            public readonly Dictionary<int, int> Cccd = new Dictionary<int, int>();   // characteristic index → its CCCD
        }

        private static byte[] ServicesFrom(int start) => new byte[] { 0x10, (byte)start, (byte)(start >> 8), 0xFF, 0xFF, 0x00, 0x28 };

        private static byte[] CharacteristicsIn(int start, int end) =>
            new byte[] { 0x08, (byte)start, (byte)(start >> 8), (byte)end, (byte)(end >> 8), 0x03, 0x28 };

        private static byte[] DescriptorsIn(int start, int end) => new byte[] { 0x04, (byte)start, (byte)(start >> 8), (byte)end, (byte)(end >> 8) };

        /// <summary>A UUID as ATT carried it (2 or 16 octets, least significant first), as the medium names it.</summary>
        private static string UuidText(byte[] b, int at, int length)
        {
            if (length == 2) return (b[at] | b[at + 1] << 8).ToString("X4", CultureInfo.InvariantCulture);
            if (length != 16) return string.Empty;
            var h = string.Concat(Enumerable.Range(0, 16).Select(i => b[at + 15 - i].ToString("x2", CultureInfo.InvariantCulture)));
            return $"{h.Substring(0, 8)}-{h.Substring(8, 4)}-{h.Substring(12, 4)}-{h.Substring(16, 4)}-{h.Substring(20, 12)}";
        }

        private void Discovered(Link link, byte[] q)
        {
            var d = link.Discovery!;
            bool error = q[0] == 0x01;
            switch (d.Phase)
            {
                case 0:
                {
                    int last = 0xFFFF;
                    if (!error && q.Length >= 2 && q[1] >= 6)
                    {
                        int size = q[1];
                        for (int at = 2; at + size <= q.Length; at += size)
                        {
                            int start = q[at] | q[at + 1] << 8, end = q[at + 2] | q[at + 3] << 8;
                            d.Services.Add((start, end, UuidText(q, at + 4, size - 4)));
                            last = end;
                        }
                    }

                    if (!error && last < 0xFFFF)
                    {
                        Request(link, ServicesFrom(last + 1), DiscoveryRequest);
                        return;
                    }

                    d.Phase = 1;
                    d.Index = 0;
                    NextCharacteristics(link, d, -1);
                    return;
                }
                case 1:
                {
                    var service = d.Services[d.Index];
                    int last = service.End;
                    if (!error && q.Length >= 2 && q[1] >= 7)
                    {
                        int size = q[1];
                        for (int at = 2; at + size <= q.Length; at += size)
                        {
                            int decl = q[at] | q[at + 1] << 8, value = q[at + 3] | q[at + 4] << 8;
                            d.Chars.Add((decl, value, q[at + 2], UuidText(q, at + 5, size - 5), d.Index));
                            last = decl;
                        }
                    }

                    NextCharacteristics(link, d, error ? service.End : last);
                    return;
                }
                case 2:
                {
                    if (!error && q.Length >= 2)
                    {
                        int size = q[1] == 1 ? 2 : 16;
                        for (int at = 2; at + 2 + size <= q.Length; at += 2 + size)
                            if (size == 2 && (q[at + 2] | q[at + 3] << 8) == 0x2902) d.Cccd[d.Index] = q[at] | q[at + 1] << 8;
                    }

                    d.Index++;
                    NextDescriptors(link, d);
                    return;
                }
            }
        }

        /// <summary>The service's characteristics after <paramref name="after"/>, or the next service's, or on to the descriptors.</summary>
        private void NextCharacteristics(Link link, Discovery d, int after)
        {
            while (d.Index < d.Services.Count)
            {
                var service = d.Services[d.Index];
                int from = after < 0 ? service.Start + 1 : after + 1;
                if (from <= service.End)
                {
                    Request(link, CharacteristicsIn(from, service.End), DiscoveryRequest);
                    return;
                }

                d.Index++;
                after = -1;
            }

            d.Phase = 2;
            d.Index = 0;
            NextDescriptors(link, d);
        }

        /// <summary>The descriptors between a notifying characteristic's value and the next declaration; then the table is known.</summary>
        private void NextDescriptors(Link link, Discovery d)
        {
            for (; d.Index < d.Chars.Count; d.Index++)
            {
                var c = d.Chars[d.Index];
                if ((c.Props & 0x30) == 0) continue;
                int end = d.Index + 1 < d.Chars.Count && d.Chars[d.Index + 1].Service == c.Service ? d.Chars[d.Index + 1].Decl - 1 : d.Services[c.Service].End;
                if (c.Value + 1 > end) continue;
                Request(link, DescriptorsIn(c.Value + 1, end), DiscoveryRequest);
                return;
            }

            // known: the world's clients find it on the medium, the controller reads its values and takes their writes
            for (int i = 0; i < d.Chars.Count; i++)
            {
                var c = d.Chars[i];
                RegisterLocal(d.Services[c.Service].Uuid, c.Uuid, c.Value, c.Props, null);
            }

            foreach (var cccd in d.Cccd.Values.OrderBy(h => h)) AddLocalDescriptor(cccd, 0x2902);
            _tableFound = true;
            link.Discovery = null;
            link.NextRefresh = _now;   // the values at once
            _radio?.BleTableOverAtt(false);
            _radio?.BleDiscovered(link.Medium);
            Log?.Invoke(($"BLE: yazılımın GATT tablosu ATT ile bulundu ({d.Services.Count} hizmet, {d.Chars.Count} özellik)", $"BLE: the firmware's GATT table was found over ATT ({d.Services.Count} services, {d.Chars.Count} characteristics)"));
        }

        // ---------------------------------------------------------------- ACL, L2CAP

        private void AclFromHost(byte[] h4, double t)
        {
            int header = h4[1] | h4[2] << 8;
            int handle = header & 0x0FFF, pb = (header >> 12) & 3, length = h4[3] | h4[4] << 8;
            Event(0x13, 1, (byte)handle, (byte)(handle >> 8), 1, 0);   // Number Of Completed Packets: the buffer is free again
            if (!_links.TryGetValue(handle, out var link)) return;
            var data = h4.Skip(5).Take(length);
            if (pb != 1) link.Rx.Clear();   // a first fragment starts a new L2CAP frame
            link.Rx.AddRange(data);
            if (link.Rx.Count < 4) return;
            int l2len = link.Rx[0] | link.Rx[1] << 8, cid = link.Rx[2] | link.Rx[3] << 8;
            if (link.Rx.Count < 4 + l2len) return;
            var payload = link.Rx.Skip(4).Take(l2len).ToArray();
            link.Rx.Clear();
            if (link.Classic != null)
            {
                ClassicFrame(link, cid, payload);
                return;
            }

            switch (cid)
            {
                case 4 when link.Peripheral: AttFromServer(link, payload, t); break;
                case 4: AttRequest(link, payload, t); break;
                case 5 when payload.Length >= 12 && payload[0] == 0x12:   // Connection Parameter Update Request: accepted
                    L2cap(link, 5, new byte[] { 0x13, payload[1], 2, 0, 0, 0 });
                    LeMeta(0x03, new byte[] { 0, (byte)link.Handle, (byte)(link.Handle >> 8) }.Concat(U16(payload[4] | payload[5] << 8)).Concat(U16(payload[8] | payload[9] << 8)).Concat(U16(payload[10] | payload[11] << 8)).ToArray());
                    break;
                case 5:   // LE signalling: a command this side does not take is rejected
                    if (payload.Length >= 2 && payload[0] != 0x13 && payload[0] != 0x01) L2cap(link, 5, new byte[] { 0x01, payload[1], 2, 0, 0, 0 });
                    break;
                case 6:   // SMP: pairing is not supported by the world's peers
                    if (payload.Length >= 1 && payload[0] == 0x01) L2cap(link, 6, new byte[] { 0x05, 0x05 });
                    break;
            }
        }

        private void L2cap(Link link, int cid, byte[] payload)
        {
            int length = payload.Length + 4;
            var p = new byte[5 + length];
            p[0] = 0x02;
            p[1] = (byte)link.Handle;
            p[2] = (byte)(link.Handle >> 8 | 0x20);   // first automatically flushable fragment
            p[3] = (byte)length;
            p[4] = (byte)(length >> 8);
            p[5] = (byte)payload.Length;
            p[6] = (byte)(payload.Length >> 8);
            p[7] = (byte)cid;
            p[8] = (byte)(cid >> 8);
            Array.Copy(payload, 0, p, 9, payload.Length);
            Send(p, 0.0075);   // the next connection event
        }

        private void Att(Link link, byte[] pdu) => L2cap(link, 4, pdu);

        private void AttError(Link link, byte request, int handle, byte code) =>
            Att(link, new byte[] { 0x01, request, (byte)handle, (byte)(handle >> 8), code });

        /// <summary>
        /// [ble] What the firmware's GATT server sends on a link where the board is the peripheral: notifications and
        /// indications go to the world's subscribed clients; the answers to the writes the controller brought are taken.
        /// </summary>
        private void AttFromServer(Link link, byte[] q, double t)
        {
            if (q.Length == 0 || _radio == null) return;
            if (link.Reading == DiscoveryRequest && link.Discovery != null && (q[0] == 0x11 || q[0] == 0x09 || q[0] == 0x05 || q[0] == 0x01))
            {
                Discovered(link, q);
                Answered(link);
                return;
            }

            switch (q[0])
            {
                case 0x1B:   // Handle Value Notification
                case 0x1D:   // Handle Value Indication
                {
                    int handle = q.Length >= 3 ? q[1] | q[2] << 8 : 0;
                    if (_localByHandle.TryGetValue(handle, out var a)) _radio.BleSetValue(a.Medium, q.Skip(3).ToArray(), true, t);
                    if (q[0] == 0x1D) Att(link, new byte[] { 0x1E });   // confirmed: the medium delivers it
                    return;
                }
                case 0x03:   // the MTU the server takes
                    link.Mtu = Math.Max(23, Math.Min(247, q.Length >= 3 ? q[1] | q[2] << 8 : 23));
                    Answered(link);
                    return;
                case 0x0B:   // a read's answer: the value the app keeps (Arduino answers reads itself), for the world's clients
                    if (link.Reading != 0 && _localByHandle.TryGetValue(link.Reading, out var read)) _radio.BleSetValue(read.Medium, q.Skip(1).ToArray(), false, t);
                    Answered(link);
                    return;
                case 0x13:   // a write's answer
                case 0x01:   // an error answer
                    Answered(link);
                    return;
                case 0x02:   // the server asked for the MTU
                    link.Mtu = Math.Max(23, Math.Min(247, q.Length >= 3 ? q[1] | q[2] << 8 : 23));
                    Att(link, new byte[] { 0x03 }.Concat(U16(247)).ToArray());
                    return;
            }
        }

        private void Request(Link link, byte[] pdu, int reads = 0)
        {
            link.Requests.Enqueue((pdu, reads));
            Pump(link);
        }

        private void Pump(Link link)
        {
            if (link.Waiting || link.Requests.Count == 0 || _now < link.ReadyAt) return;
            var (pdu, reads) = link.Requests.Dequeue();
            link.Waiting = true;
            link.Reading = reads;
            Att(link, pdu);
        }

        private void Answered(Link link)
        {
            link.Waiting = false;
            link.Reading = 0;
            Pump(link);
        }

        /// <summary>
        /// [ble] The values of the firmware's readable characteristics, read over ATT as a client would, right after a client
        /// connects and then every 100 ms: what the world's clients read is what the app answers.
        /// </summary>
        private void Refresh(double t)
        {
            foreach (var link in _links.Values.Where(l => l.DbPending && !_radio!.BleServerDiscovering(l.Medium)).ToList())
            {
                link.DbPending = false;
                BuildDatabase(link, _radio!.BleServerTable(link.Medium));
                var waiting = link.Deferred.ToList();
                link.Deferred.Clear();
                foreach (var q in waiting) AttRequest(link, q, t);
            }

            foreach (var link in _links.Values.Where(l => l.Peripheral)) Pump(link);
            foreach (var link in _links.Values.Where(l => !l.Peripheral && l.PendingRead != null).ToList())
            {
                var p = link.PendingRead!.Value;
                if (_radio!.BleValueState(link.Medium, p.Medium).Version == p.Version && t < p.Until) continue;
                link.PendingRead = null;
                var value = _radio.BleRead(link.Medium, p.Medium) ?? Array.Empty<byte>();
                Att(link, new[] { (byte)(p.Op + 1) }.Concat(value.Skip(p.Offset).Take(link.Mtu - 1)).ToArray());
            }
            foreach (var link in _links.Values.Where(l => l.Peripheral && t >= l.NextRefresh && !l.Waiting && l.Requests.Count == 0).ToList())
            {
                link.NextRefresh = t + 0.1;
                foreach (var a in _localByHandle.Values.Where(a => a.Readable).OrderBy(a => a.Value))
                    Request(link, new byte[] { 0x0A, (byte)a.Value, (byte)(a.Value >> 8) }, a.Value);
            }
        }

        /// <summary>The peer's GATT server, answering the host's ATT requests from the world's table.</summary>
        private void AttRequest(Link link, byte[] q, double t)
        {
            if (q.Length == 0 || _radio == null) return;
            if (link.DbPending && q[0] != 0x02)
            {
                link.Deferred.Add(q);   // answered once the peer's table is known (see Refresh)
                return;
            }

            byte op = q[0];
            int H(int at) => at + 1 < q.Length ? q[at] | q[at + 1] << 8 : 0;
            switch (op)
            {
                case 0x02:   // Exchange MTU
                    link.Mtu = Math.Max(23, Math.Min(247, H(1)));
                    Att(link, new byte[] { 0x03 }.Concat(U16(247)).ToArray());
                    return;
                case 0x04:   // Find Information
                {
                    int start = H(1), end = H(3);
                    var found = link.Db.Where(a => a.Handle >= start && a.Handle <= end).ToList();
                    if (found.Count == 0 || start == 0 || start > end)
                    {
                        AttError(link, op, start, 0x0A);
                        return;
                    }

                    int size = found[0].Type.Length;
                    var r = new List<byte> { 0x05, (byte)(size == 2 ? 1 : 2) };
                    foreach (var a in found.TakeWhile(a => a.Type.Length == size))
                    {
                        if (r.Count + 2 + size > link.Mtu) break;
                        r.AddRange(U16(a.Handle));
                        r.AddRange(a.Type);
                    }

                    Att(link, r.ToArray());
                    return;
                }
                case 0x06:   // Find By Type Value (a primary service by its UUID)
                {
                    int start = H(1), end = H(3), type = H(5);
                    var value = q.Skip(7).ToArray();
                    var found = link.Db.Where(a => a.IsService && type == 0x2800 && a.Handle >= start && a.Handle <= end && a.Value.SequenceEqual(value)).ToList();
                    if (found.Count == 0)
                    {
                        AttError(link, op, start, 0x0A);
                        return;
                    }

                    var r = new List<byte> { 0x07 };
                    foreach (var s in found.Take((link.Mtu - 1) / 4))
                    {
                        r.AddRange(U16(s.Handle));
                        r.AddRange(U16(s.GroupEnd));
                    }

                    Att(link, r.ToArray());
                    return;
                }
                case 0x08:   // Read By Type: characteristic declarations, or values by their UUID
                {
                    int start = H(1), end = H(3);
                    var type = q.Skip(5).ToArray();
                    bool declarations = type.Length == 2 && (type[0] | type[1] << 8) == 0x2803;
                    var found = link.Db.Where(a => a.Handle >= start && a.Handle <= end && (declarations ? a.IsDeclaration : a.IsValue && a.Type.SequenceEqual(type))).ToList();
                    if (found.Count == 0)
                    {
                        AttError(link, op, start, 0x0A);
                        return;
                    }

                    byte[] ValueOf(Attr a) => a.IsValue ? (_radio.BleRead(link.Medium, a.Medium) ?? Array.Empty<byte>()) : a.Value;
                    int size = Math.Min(ValueOf(found[0]).Length, link.Mtu - 4);
                    var r = new List<byte> { 0x09, (byte)(2 + size) };
                    foreach (var a in found)
                    {
                        var v = ValueOf(a);
                        if (Math.Min(v.Length, link.Mtu - 4) != size || r.Count + 2 + size > link.Mtu) break;
                        r.AddRange(U16(a.Handle));
                        r.AddRange(v.Take(size));
                    }

                    Att(link, r.ToArray());
                    return;
                }
                case 0x0A:   // Read
                case 0x0C:   // Read Blob
                {
                    int handle = H(1), offset = op == 0x0C ? H(3) : 0;
                    var a = link.Db.FirstOrDefault(x => x.Handle == handle);
                    if (a == null)
                    {
                        AttError(link, op, handle, 0x01);
                        return;
                    }

                    if (a.IsValue && op == 0x0A && _radio.BleValueState(link.Medium, a.Medium) is { Live: true } live)
                    {
                        // the peer's value is its firmware's own: ask its server, answer when the value comes (as ATT waits on air)
                        _radio.BleRequestRead(link.Medium, a.Medium, t);
                        link.PendingRead = (op, handle, offset, a.Medium, live.Version, t + 0.3);
                        return;
                    }

                    var value = a.IsValue ? _radio.BleRead(link.Medium, a.Medium) ?? Array.Empty<byte>() : a.Value;
                    if (offset > value.Length)
                    {
                        AttError(link, op, handle, 0x07);   // invalid offset
                        return;
                    }

                    Att(link, new[] { (byte)(op + 1) }.Concat(value.Skip(offset).Take(link.Mtu - 1)).ToArray());
                    return;
                }
                case 0x10:   // Read By Group Type (primary services)
                {
                    int start = H(1), end = H(3);
                    var found = link.Db.Where(a => a.IsService && a.Handle >= start && a.Handle <= end).ToList();
                    if (found.Count == 0)
                    {
                        AttError(link, op, start, 0x0A);
                        return;
                    }

                    int size = found[0].Value.Length;
                    var r = new List<byte> { 0x11, (byte)(4 + size) };
                    foreach (var s in found.TakeWhile(s => s.Value.Length == size))
                    {
                        if (r.Count + 4 + size > link.Mtu) break;
                        r.AddRange(U16(s.Handle));
                        r.AddRange(U16(s.GroupEnd));
                        r.AddRange(s.Value);
                    }

                    Att(link, r.ToArray());
                    return;
                }
                case 0x12:   // Write Request
                case 0x52:   // Write Command
                {
                    int handle = H(1);
                    var value = q.Skip(3).ToArray();
                    var a = link.Db.FirstOrDefault(x => x.Handle == handle);
                    bool ok = false;
                    if (a != null && a.IsValue) ok = _radio.BleWrite(link.Medium, a.Medium, value, t);
                    else if (a != null && a.IsCccd && a.ValueOf != null)
                    {
                        a.Value = value.Concat(Zeros(2)).Take(2).ToArray();
                        ok = _radio.BleSubscribe(link.Medium, a.ValueOf.Medium, (value.Length > 0 ? value[0] : 0) != 0);
                    }

                    if (op == 0x52) return;
                    if (ok) Att(link, new byte[] { 0x13 });
                    else AttError(link, op, handle, a == null ? (byte)0x01 : (byte)0x03);
                    return;
                }
                case 0x1E:   // Handle Value Confirmation
                    return;
                default:
                    if ((op & 0x40) == 0) AttError(link, op, 0, 0x06);   // request not supported (commands get no answer)
                    return;
            }
        }
    }
}
