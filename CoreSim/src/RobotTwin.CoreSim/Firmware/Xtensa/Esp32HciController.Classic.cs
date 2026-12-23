using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace RobotTwin.CoreSim.Firmware.Xtensa
{
    /// <summary>
    /// [bt-classic] Bluetooth Classic (BR/EDR) in the emulated controller. The board's host (Bluedroid) inquires, pages,
    /// accepts, pairs and opens its serial port as it does on the chip; the peers are the world's serial links (the radio
    /// medium's SPP: BluetoothSerial boards in the fast mode, HC-05 modules, other emulated boards). Above the baseband the
    /// controller stands in for the peer's own stack: its L2CAP signalling; as a slave, its SDP server (one serial port
    /// record on RFCOMM channel 1); as a master, its SDP query of the board's records and its RFCOMM connection; its pairing
    /// (Secure Simple Pairing with an ESP32, Just Works as BluetoothSerial's no-input, no-output side has it; the PIN with
    /// a module that pairs the legacy way); and RFCOMM (the multiplexer, parameter negotiation, modem status, credit-based
    /// flow control), whose serial port carries the medium's byte stream both ways.
    /// </summary>
    public sealed partial class Esp32HciController
    {
        /// <summary>The peer's answer to an L2CAP, SDP or RFCOMM request: a poll interval or two and its host's turn (s).</summary>
        private const double PeerTurn = 0.003;

        /// <summary>An LMP exchange on an established link: features, a name, a pairing step, encryption (s).</summary>
        private const double LmpTurn = 0.002;

        /// <summary>A page reaching a device in page scan (the medium's paging time, s).</summary>
        private const double PageTime = 0.16;

        /// <summary>The peer's RFCOMM server channel for its serial port: the first one a stack hands out.</summary>
        private const int PeerChannel = 1;

        /// <summary>The L2CAP MTU the peer takes (an ACL packet's worth) and its RFCOMM frame size (BluetoothSerial's 990).</summary>
        private const int PeerMtu = 1017, PeerFrame = 990;

        /// <summary>RFCOMM credits the peer gives at a time (PN's three bits).</summary>
        private const int MaxCredits = 7;

        /// <summary>The peers' class of device: uncategorized (least significant octet first).</summary>
        private static readonly byte[] PeerClass = { 0x00, 0x1F, 0x00 };

        private static readonly byte[] Empty = Array.Empty<byte>();

        // ================================================================ the host's settings

        private int _scanEnable;      // Write Scan Enable: 1 inquiry scan, 2 page scan
        private int _inquiryMode;     // Write Inquiry Mode: 0 standard, 1 with RSSI, 2 extended
        private int _autoAccept;      // Set Event Filter (connection setup, all devices): 2, 3 accepted without asking the host
        private int _pinType;         // Write PIN Type: 0 variable, 1 fixed
        private bool _simplePairing;  // Write Simple Pairing Mode
        private double _pageTimeout = 5.12;

        private string LocalName => Encoding.UTF8.GetString(_localName.TakeWhile(b => b != 0).ToArray());

        // ================================================================ what happens later

        private readonly List<(double At, long Order, Action Do)> _later = new List<(double, long, Action)>();
        private long _laterOrder;

        private void After(double delay, Action action) => _later.Add((_now + delay, _laterOrder++, action));

        private void AfterOn(Link link, double delay, Action action) => After(delay, () =>
        {
            if (Alive(link)) action();
        });

        private bool Alive(Link link) => _links.TryGetValue(link.Handle, out var l) && l == link;

        private void RunDue(double t)
        {
            while (true)
            {
                int best = -1;
                for (int i = 0; i < _later.Count; i++)
                {
                    var x = _later[i];
                    if (x.At > t) continue;
                    if (best < 0 || x.At < _later[best].At || (x.At == _later[best].At && x.Order < _later[best].Order)) best = i;
                }

                if (best < 0) return;
                var action = _later[best].Do;
                _later.RemoveAt(best);
                action();
            }
        }

        // ================================================================ a link's Classic side

        private sealed class Bredr
        {
            public byte[] Peer = new byte[6];   // most significant octet first
            public string Name = string.Empty;
            public string Pin = string.Empty;   // the peer's legacy PIN; empty: it pairs with Secure Simple Pairing
            public bool Outgoing;               // the board's host paged the peer (it reached a slave)
            public bool Master;                 // the board's role on the link
            public int Spp = -1;                // the medium's serial link
            public bool PeerClosed;             // the peer ended the serial link (what is left still arrives)
            public bool Authenticated, Encrypted;
            public string? HostPin;             // the PIN the host gave its legacy pairing

            // pairing
            public int Pairing;                 // NoPairing, KeyAsked, IoAsked, Confirming, PinAsked
            public bool HostAsked;              // the host asked (Authentication Requested): Authentication Complete owed
            public Action? Then;                // the peer asked: what it does once paired
            public int Asked;                   // the host's answers awaited so far (the LMP response timeout's)

            // L2CAP
            public readonly Dictionary<int, Channel> Channels = new Dictionary<int, Channel>();   // by the peer's CID
            public int NextCid = 0x0040;
            public byte Ident;

            // SDP (the peer as a master, asking the board) and RFCOMM
            public readonly List<byte> SdpAnswer = new List<byte>();
            public int SdpTransaction;
            public Rfcomm? Rf;

            // [bp32-hci] a game controller the controller stands in for (null: a serial port's peer); a key made on this link
            public PadLink? Pad;
            public bool KeyMade;
        }

        private const int NoPairing = 0, KeyAsked = 1, IoAsked = 2, Confirming = 3, PinAsked = 4;

        private sealed class Channel
        {
            public int Psm, Ours, Theirs, TheirMtu = 672;
            public bool Outgoing;          // the peer asked for it
            public bool Accepted, Taken;   // the peer took the host's configuration; the host took the peer's
            public bool Open;
            public Action<Channel>? OnOpen;
            public Action? OnFail;
        }

        private sealed class Rfcomm
        {
            public Channel L2 = null!;
            public bool PeerStarted;        // the peer opened the multiplexer (the initiator)
            public bool MuxUp;
            public int Dlci;                // the serial port's
            public bool Open, MscIn;
            public bool Credits;            // credit-based flow control
            public int ToHost, FromHost;    // frames the host lets the peer send; frames the peer lets the host send
            public int Frame = 127;         // N1
            public bool Stopped;            // the host said FCoff (or FC in its modem status) without credits
        }

        private sealed class Incoming
        {
            public byte[] Peer = new byte[6];
            public int Spp;
            public string Name = string.Empty, Pin = string.Empty;
            public int Pad = -1;   // [bp32-hci] a controller's model: it reconnects (pages the board)
        }

        private Inquiry? _inquiry;
        private readonly Dictionary<string, Incoming> _incoming = new Dictionary<string, Incoming>(StringComparer.Ordinal);
        private readonly Dictionary<string, double> _pages = new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>The peers this controller saw pair (their side keeps the bond: a later challenge needs the host's key).</summary>
        private readonly HashSet<string> _bonds = new HashSet<string>(StringComparer.Ordinal);

        private static string Key(byte[] address) => BitConverter.ToString(address);

        private static byte P(byte[] p, int i) => i < p.Length ? p[i] : (byte)0;

        /// <summary>A BD_ADDR as HCI carries it (least significant octet first), most significant first.</summary>
        private static byte[] Bd(byte[] p, int at) => Reversed(p.Skip(at).Concat(Zeros(6)).Take(6).ToArray());

        private static byte[] U32(uint v) => new[] { (byte)v, (byte)(v >> 8), (byte)(v >> 16), (byte)(v >> 24) };

        private static byte[] B16(int v) => new[] { (byte)(v >> 8), (byte)v };

        private Link? ClassicOf(byte[] p) =>
            p.Length >= 2 && _links.TryGetValue((p[0] | p[1] << 8) & 0x0FFF, out var l) && l.Classic != null ? l : null;

        private Link? ClassicByPeer(byte[] peer) => _links.Values.FirstOrDefault(l => l.Classic != null && l.Classic.Peer.SequenceEqual(peer));

        private static byte[] Handle(Link link) => new[] { (byte)link.Handle, (byte)(link.Handle >> 8) };

        // ================================================================ commands

        /// <summary>The BR/EDR commands (and the settings they share with LE); false: not one of them.</summary>
        private bool ClassicCommand(ushort opcode, byte[] p, double t)
        {
            switch (opcode)
            {
                case 0x0401: Inquire(p, t); return true;
                case 0x0402: _inquiry = null; Complete(opcode, 0); return true;   // Inquiry Cancel: no Inquiry Complete follows
                case 0x0403: PeriodicInquiry(p, t); return true;                    // [bp32-hci] Periodic Inquiry Mode
                case 0x0404:   // Exit Periodic Inquiry Mode
                    _periodic = null;
                    _inquiry = null;
                    Complete(opcode, 0);
                    return true;
                case 0x0405: CreateConnection(p, t); return true;
                case 0x0406 when ClassicOf(p) is { } gone:   // Disconnect
                    Status(opcode);
                    AfterOn(gone, LmpTurn, () => DropClassic(gone, 0x16));   // terminated by the local host
                    return true;
                case 0x0408:   // Create Connection Cancel
                {
                    var peer = Bd(p, 0);
                    bool paging = _pages.Remove(Key(peer));
                    Complete(opcode, new[] { (byte)(paging ? 0 : 0x02) }.Concat(Reversed(peer)).ToArray());
                    if (paging) Event(0x03, new byte[] { 0x02, 0, 0 }.Concat(Reversed(peer)).Concat(new byte[] { 1, 0 }).ToArray());
                    return true;
                }
                case 0x0409: Accept(p); return true;
                case 0x040A: Reject(p); return true;
                case 0x040B: LinkKeyReply(opcode, p, true); return true;
                case 0x040C: LinkKeyReply(opcode, p, false); return true;
                case 0x040D: PinReply(opcode, p, true); return true;
                case 0x040E: PinReply(opcode, p, false); return true;
                case 0x040F:   // Change Connection Packet Type: the EDR packets the host allows
                {
                    if (ClassicOf(p) is not { } link)
                    {
                        Status(opcode, 0x02);
                        return true;
                    }

                    Status(opcode);
                    byte lo = P(p, 2), hi = P(p, 3);
                    AfterOn(link, LmpTurn, () => Event(0x1D, new byte[] { 0 }.Concat(Handle(link)).Concat(new[] { lo, hi }).ToArray()));
                    return true;
                }
                case 0x0411: AuthenticationRequested(p); return true;
                case 0x0413: SetEncryption(p); return true;
                case 0x0419: RemoteName(p); return true;
                case 0x041A: Complete(opcode, new byte[] { 0 }.Concat(p.Take(6)).ToArray()); return true;   // Remote Name Request Cancel
                case 0x041B:   // Read Remote Supported Features
                {
                    if (ClassicOf(p) is not { } link)
                    {
                        Status(opcode, 0x02);
                        return true;
                    }

                    Status(opcode);
                    AfterOn(link, LmpTurn, () => Event(0x0B, new byte[] { 0 }.Concat(Handle(link)).Concat(PeerFeatures(link.Classic!)).ToArray()));
                    return true;
                }
                case 0x041C:   // Read Remote Extended Features
                {
                    if (ClassicOf(p) is not { } link)
                    {
                        Status(opcode, 0x02);
                        return true;
                    }

                    byte page = P(p, 2);
                    var c = link.Classic!;
                    Status(opcode);
                    AfterOn(link, LmpTurn, () => Event(0x23, new byte[] { 0 }.Concat(Handle(link)).Concat(new[] { page, (byte)(c.Pin.Length > 0 ? 0 : 1) })
                        .Concat(page == 0 ? PeerFeatures(c) : page == 1 ? new byte[] { (byte)(c.Pin.Length > 0 ? 0 : 1), 0, 0, 0, 0, 0, 0, 0 } : new byte[8]).ToArray()));
                    return true;
                }
                case 0x041F:   // Read Clock Offset
                {
                    if (ClassicOf(p) is not { } link)
                    {
                        Status(opcode, 0x02);
                        return true;
                    }

                    Status(opcode);
                    AfterOn(link, LmpTurn, () => Event(0x1C, new byte[] { 0 }.Concat(Handle(link)).Concat(new byte[] { 0, 0 }).ToArray()));
                    return true;
                }
                case 0x042B: IoCapabilityReply(opcode, p, true); return true;
                case 0x0434: IoCapabilityReply(opcode, p, false); return true;
                case 0x042C: ConfirmReply(opcode, p, true); return true;
                case 0x042D: ConfirmReply(opcode, p, false); return true;
                case 0x042E: case 0x042F:   // User Passkey Request (Negative) Reply: the peers have no keyboard to ask one
                    Complete(opcode, new byte[] { 0 }.Concat(p.Take(6)).ToArray());
                    return true;

                // ---------------------------------------------------------------- link policy
                case 0x0803:   // Sniff Mode: the slots between anchor points the host asked for
                case 0x0804:   // Exit Sniff Mode
                {
                    if (ClassicOf(p) is not { } link)
                    {
                        Status(opcode, 0x02);
                        return true;
                    }

                    Status(opcode);
                    int interval = opcode == 0x0803 ? (p.Length >= 4 ? p[2] | p[3] << 8 : 0x0320) : 0;
                    byte mode = (byte)(opcode == 0x0803 ? 2 : 0);
                    AfterOn(link, LmpTurn, () => Event(0x14, new byte[] { 0 }.Concat(Handle(link)).Concat(new[] { mode }).Concat(U16(interval)).ToArray()));
                    return true;
                }
                case 0x0809:   // Role Discovery
                {
                    var r = ClassicOf(p);
                    Complete(opcode, r != null ? (byte)0 : (byte)0x02, P(p, 0), P(p, 1), (byte)(r?.Classic!.Master == true ? 0 : 1));
                    return true;
                }
                case 0x080B:   // Switch Role
                {
                    var link = ClassicByPeer(Bd(p, 0));
                    if (link == null)
                    {
                        Status(opcode, 0x02);
                        return true;
                    }

                    Status(opcode);
                    bool master = P(p, 6) == 0;
                    AfterOn(link, LmpTurn, () =>
                    {
                        link.Classic!.Master = master;
                        Event(0x12, new byte[] { 0 }.Concat(p.Take(6)).Concat(new[] { (byte)(master ? 0 : 1) }).ToArray());
                    });
                    return true;
                }
                case 0x080C: Complete(opcode, 0, P(p, 0), P(p, 1), 0x0F, 0); return true;   // Read Link Policy Settings: switch, hold, sniff, park
                case 0x080D: case 0x0811: Complete(opcode, 0, P(p, 0), P(p, 1)); return true;   // Write Link Policy Settings, Sniff Subrating

                // ---------------------------------------------------------------- controller and baseband
                case 0x0C05:   // Set Event Filter: inquiry results (by class or address), connection setup for all devices
                    if (P(p, 0) == 2)
                    {
                        if (P(p, 1) == 0) _autoAccept = P(p, 2);
                    }
                    else
                    {
                        SetInquiryFilter(p);
                    }

                    Complete(opcode, 0);
                    return true;
                case 0x0C09: Complete(opcode, 0, (byte)_pinType); return true;   // Read PIN Type
                case 0x0C0A: _pinType = P(p, 0); Complete(opcode, 0); return true;   // Write PIN Type: variable or fixed (a host's own business)
                case 0x0C0D: Complete(opcode, 0, 0x10, 0, 0, 0); return true;   // Read Stored Link Key: room for 16, none kept
                case 0x0C11: Complete(opcode, 0, P(p, 0)); return true;          // Write Stored Link Key
                case 0x0C12: Complete(opcode, 0, 0, 0); return true;             // Delete Stored Link Key
                case 0x0C13:   // Write Local Name: a connectable board is found under it
                    _localName = p.Take(248).ToArray();
                    Complete(opcode, 0);
                    if ((_scanEnable & 2) != 0) _radio?.SppScan(true, LocalName, t);
                    return true;
                case 0x0C15: Complete(opcode, 0, 0xA0, 0x1F); return true;   // Read Connection Accept Timeout: 5 s
                case 0x0C17: Complete(opcode, new byte[] { 0 }.Concat(U16((int)Math.Round(_pageTimeout / 0.625e-3))).ToArray()); return true;
                case 0x0C18:   // Write Page Timeout
                    if (p.Length >= 2) _pageTimeout = Math.Max(0.000625, (p[0] | p[1] << 8) * 0.625e-3);
                    Complete(opcode, 0);
                    return true;
                case 0x0C19: Complete(opcode, 0, (byte)_scanEnable); return true;
                case 0x0C1A:   // Write Scan Enable: page scan makes the board connectable (and found by name)
                    _scanEnable = P(p, 0);
                    Complete(opcode, 0);
                    _radio?.SppScan((_scanEnable & 2) != 0, LocalName, t);
                    return true;
                case 0x0C1B: case 0x0C1D: Complete(opcode, 0, 0x00, 0x08, 0x12, 0x00); return true;   // Read Page / Inquiry Scan Activity: 1.28 s, 11.25 ms
                case 0x0C25: Complete(opcode, 0, 0x60, 0x00); return true;   // Read Voice Setting
                case 0x0C36: Complete(opcode, 0, P(p, 0), P(p, 1), 0x00, 0x7D); return true;   // Read Link Supervision Timeout: 20 s
                case 0x0C37: Complete(opcode, 0, P(p, 0), P(p, 1)); return true;   // Write Link Supervision Timeout
                case 0x0C38: Complete(opcode, 0, 1); return true;                  // Read Number Of Supported IAC
                case 0x0C39: Complete(opcode, 0, 1, 0x33, 0x8B, 0x9E); return true;   // Read Current IAC LAP: the general inquiry access code
                case 0x0C44: Complete(opcode, 0, (byte)_inquiryMode); return true;
                case 0x0C45: _inquiryMode = P(p, 0); Complete(opcode, 0); return true;
                case 0x0C55: Complete(opcode, 0, (byte)(_simplePairing ? 1 : 0)); return true;
                case 0x0C56: _simplePairing = P(p, 0) != 0; Complete(opcode, 0); return true;
                case 0x0C26: case 0x0C3F: case 0x0C49: Complete(opcode, 0); return true;   // Write Voice Setting, AFH host classification, AFH assessment mode
                case 0x1408: Complete(opcode, 0, P(p, 0), P(p, 1), 16); return true;      // Read Encryption Key Size
            }

            return false;
        }

        private void ResetClassic(double t)
        {
            foreach (var link in _links.Values.Where(l => l.Classic is { Spp: >= 0 }).ToList())
            {
                var c = link.Classic!;
                _radio?.SppDisconnect(c.Spp, t);
                c.Spp = -1;
            }

            foreach (var inc in _incoming.Values) _radio?.SppDisconnect(inc.Spp, t);
            _later.Clear();
            _inquiry = null;
            _periodic = null;
            _inquiryFilters.Clear();
            _padCalls.Clear();
            _incoming.Clear();
            _pages.Clear();
            _scanEnable = _inquiryMode = _autoAccept = 0;
            _simplePairing = false;
            _pageTimeout = 5.12;
            _radio?.SppScan(false, string.Empty, t);
        }

        // ================================================================ inquiry

        private sealed class Inquiry
        {
            public double Until, Next;
            public int Max, Count;
            public readonly HashSet<string> Reported = new HashSet<string>(StringComparer.Ordinal);
        }

        /// <summary>Inquiry (LAP, length × 1.28 s, responses): the discoverable devices answer in the first full train.</summary>
        private void Inquire(byte[] p, double t)
        {
            Status(0x0401);
            int length = Math.Max(1, (int)P(p, 3));
            _inquiry = new Inquiry { Until = t + length * 1.28, Next = t + 1.28, Max = P(p, 4) };
        }

        private void ServiceInquiry(double t)
        {
            var q = _inquiry;
            if (q == null || _radio == null) return;
            if (t >= q.Next)
            {
                q.Next += 1.28;
                foreach (var d in _radio.SppInquire(t))
                {
                    if (!InquiryPasses(d.Address, PeerClass[0] | PeerClass[1] << 8 | PeerClass[2] << 16) || !q.Reported.Add(Key(d.Address))) continue;
                    InquiryResult(d.Address, d.Name, d.Rssi, d.Legacy);
                    if (q.Max > 0 && ++q.Count >= q.Max)
                    {
                        q.Until = t;
                        break;
                    }
                }

                InquirePads(q, t);
            }

            if (t < q.Until) return;
            _inquiry = null;
            Event(0x01, 0);   // Inquiry Complete
        }

        /// <summary>
        /// A device that answered, as the host's inquiry mode has it: an ESP32 with its extended inquiry response (its name
        /// and the serial port's service class); a module that pairs the legacy way predates EIR (the host asks its name).
        /// </summary>
        private void InquiryResult(byte[] address, string name, int rssi, bool legacy)
        {
            var bd = Reversed(address);
            byte level = unchecked((byte)(sbyte)Math.Max(-127, Math.Min(20, rssi)));
            if (_inquiryMode == 2 && !legacy)
            {
                var eir = new List<byte>();
                var n = Encoding.UTF8.GetBytes(name);
                int take = Math.Min(n.Length, 234);
                if (take > 0)
                {
                    eir.Add((byte)(take + 1));
                    eir.Add((byte)(take == n.Length ? 0x09 : 0x08));   // complete or shortened local name
                    eir.AddRange(n.Take(take));
                }

                eir.AddRange(new byte[] { 3, 0x03, 0x01, 0x11 });   // complete 16-bit service classes: the serial port
                Event(0x2F, new byte[] { 1 }.Concat(bd).Concat(new byte[] { 1, 0 }).Concat(PeerClass).Concat(new byte[] { 0, 0, level }).Concat(eir).Concat(Zeros(240 - eir.Count)).ToArray());
            }
            else if (_inquiryMode >= 1)
            {
                Event(0x22, new byte[] { 1 }.Concat(bd).Concat(new byte[] { 1, 0 }).Concat(PeerClass).Concat(new byte[] { 0, 0, level }).ToArray());
            }
            else
            {
                Event(0x02, new byte[] { 1 }.Concat(bd).Concat(new byte[] { 1, 0, 0 }).Concat(PeerClass).Concat(new byte[] { 0, 0 }).ToArray());
            }
        }

        private void RemoteName(byte[] p)
        {
            var peer = Bd(p, 0);
            Status(0x0419);
            if (ClassicByPeer(peer) is { } link)
            {
                AfterOn(link, LmpTurn, () => NameComplete(peer, link.Classic!.Name));
                return;
            }

            // no link yet: a page, the name over LMP, the link let go again
            After(PageTime, () =>
            {
                if (_radio?.SppPage(peer, _now) is { Master: false } found) After(LmpTurn, () => NameComplete(peer, found.Name));
                else if (_radio?.PadPage(peer, _now) is { } model && PadModelled(model)) After(LmpTurn, () => NameComplete(peer, PadName(model)));
                else After(Math.Max(0, _pageTimeout - PageTime), () => Event(0x07, new byte[] { 0x04 }.Concat(Reversed(peer)).Concat(Zeros(248)).ToArray()));
            });
        }

        private void NameComplete(byte[] peer, string name) =>
            Event(0x07, new byte[] { 0 }.Concat(Reversed(peer)).Concat(Encoding.UTF8.GetBytes(name).Concat(Zeros(248)).Take(248)).ToArray());

        /// <summary>The peer's LMP features: an ESP32's (the chip's own); a legacy module's without EIR, SSP, LE or extended pages.</summary>
        private static byte[] PeerFeatures(Bredr c) =>
            c.Pin.Length > 0 ? new byte[] { 0xBF, 0xEE, 0xCD, 0xFE, 0x9B, 0xFF, 0x70, 0x07 } : new byte[] { 0xBF, 0xEE, 0xCD, 0xFE, 0xDB, 0xFF, 0x7B, 0x87 };

        // ================================================================ connections

        /// <summary>Create Connection: a page to the address; a slave in page scan answers, anything else lets it time out.</summary>
        private void CreateConnection(byte[] p, double t)
        {
            var peer = Bd(p, 0);
            if (_radio == null)
            {
                Status(0x0405, 0x0C);
                return;
            }

            if (ClassicByPeer(peer) != null)
            {
                Status(0x0405, 0x0B);   // connection already exists
                return;
            }

            Status(0x0405);
            _radio.SppScan((_scanEnable & 2) != 0, LocalName, t, paging: true);
            _pages[Key(peer)] = t;
            After(PageTime, () => Paged(peer, t));
        }

        private void Paged(byte[] peer, double began)
        {
            if (!_pages.Remove(Key(peer))) return;   // cancelled
            var found = _radio?.SppPage(peer, _now);
            int? padModel = found is { Master: false } ? null : _radio?.PadPage(peer, _now);
            if (found is not { Master: false } && (padModel is not { } m || !PadModelled(m)))
            {
                After(Math.Max(0, began + _pageTimeout - _now), () =>
                    Event(0x03, new byte[] { 0x04, 0, 0 }.Concat(Reversed(peer)).Concat(new byte[] { 1, 0 }).ToArray()));   // page timeout
                return;
            }

            string name = padModel is { } pm ? PadName(pm) : found!.Value.Name;
            var link = NewClassic(peer, name, padModel != null ? string.Empty : found!.Value.Pin, outgoing: true, master: true, spp: -1);
            if (padModel is { } model) link.Classic!.Pad = new PadLink { Model = model };
            Log?.Invoke(($"BT: {Mac(peer)} \"{name}\" ile bağlandı (BR/EDR, ana cihaz)", $"BT: connected to {Mac(peer)} \"{name}\" (BR/EDR, master)"));
            Event(0x03, new byte[] { 0 }.Concat(Handle(link)).Concat(Reversed(peer)).Concat(new byte[] { 1, 0 }).ToArray());
        }

        private Link NewClassic(byte[] peer, string name, string pin, bool outgoing, bool master, int spp)
        {
            var link = new Link
            {
                Handle = _nextHandle++, Medium = -1,
                Classic = new Bredr { Peer = peer, Name = name, Pin = pin, Outgoing = outgoing, Master = master, Spp = spp },
            };
            _links[link.Handle] = link;
            return link;
        }

        /// <summary>A master on the world's radio opened a serial link to this board (a slave): its page reaches the host.</summary>
        private void IncomingSpp(int connection, byte[] peer, double t)
        {
            var found = _radio?.SppPage(peer, t);
            var inc = new Incoming { Peer = peer, Spp = connection, Name = found?.Name ?? string.Empty, Pin = found?.Pin ?? string.Empty };
            if (_autoAccept >= 2)
            {
                After(LmpTurn, () => Connected(inc, false));
                return;
            }

            _incoming[Key(peer)] = inc;
            Event(0x04, Reversed(peer).Concat(PeerClass).Concat(new byte[] { 1 }).ToArray());   // Connection Request: an ACL link
        }

        private void Accept(byte[] p)
        {
            var peer = Bd(p, 0);
            if (!_incoming.TryGetValue(Key(peer), out var inc))
            {
                Status(0x0409, 0x02);
                return;
            }

            _incoming.Remove(Key(peer));
            Status(0x0409);
            bool master = P(p, 6) == 0;
            After(LmpTurn, () => Connected(inc, master));
        }

        private void Reject(byte[] p)
        {
            var peer = Bd(p, 0);
            if (!_incoming.TryGetValue(Key(peer), out var inc))
            {
                Status(0x040A, 0x02);
                return;
            }

            _incoming.Remove(Key(peer));
            Status(0x040A);
            _radio?.SppDisconnect(inc.Spp, _now);
            byte reason = P(p, 6) == 0 ? (byte)0x0F : P(p, 6);
            After(LmpTurn, () => Event(0x03, new[] { reason, (byte)0, (byte)0 }.Concat(Reversed(peer)).Concat(new byte[] { 1, 0 }).ToArray()));
        }

        /// <summary>The incoming link is up: the peer (a master) finds the board's serial port and connects to it, as BluetoothSerial does.</summary>
        private void Connected(Incoming inc, bool master)
        {
            if (master) Event(0x12, new byte[] { 0 }.Concat(Reversed(inc.Peer)).Concat(new byte[] { 0 }).ToArray());   // Role Change: the board leads
            var link = NewClassic(inc.Peer, inc.Name, inc.Pin, outgoing: false, master: master, spp: inc.Spp);
            if (inc.Pad >= 0) link.Classic!.Pad = new PadLink { Model = inc.Pad };
            Log?.Invoke(($"BT: {Mac(inc.Peer)} \"{inc.Name}\" bağlandı (BR/EDR, köle)", $"BT: {Mac(inc.Peer)} \"{inc.Name}\" connected (BR/EDR, slave)"));
            Event(0x03, new byte[] { 0 }.Concat(Handle(link)).Concat(Reversed(inc.Peer)).Concat(new byte[] { 1, 0 }).ToArray());
            AfterOn(link, 0.02, () =>
            {
                if (link.Classic!.Pad != null) PadReconnects(link);
                else PeerQueriesSdp(link);
            });
        }

        private void DropClassic(Link link, byte reason)
        {
            var c = link.Classic!;
            if (c.Pad is { Attached: true } pad)
            {
                pad.Attached = false;
                _radio?.PadDetach(c.Peer, _now);
            }

            if (c.Spp >= 0)
            {
                _radio?.SppDisconnect(c.Spp, _now);
                c.Spp = -1;
            }

            Log?.Invoke(($"BT: {Mac(c.Peer)} bağlantısı kapandı (0x{reason:X2})", $"BT: the link to {Mac(c.Peer)} closed (0x{reason:X2})"));
            Drop(link.Handle, reason);
        }

        /// <summary>The peer gives up on the link (it found no serial port, or could not open it).</summary>
        private void Abort(Link link)
        {
            if (Alive(link)) DropClassic(link, 0x13);
        }

        /// <summary>The medium closed a serial link: without a goodbye the link times out, with one the peer closes the port.</summary>
        private void SppClosed(int connection, bool lost)
        {
            foreach (var key in _incoming.Where(kv => kv.Value.Spp == connection).Select(kv => kv.Key).ToList()) _incoming.Remove(key);
            var link = _links.Values.FirstOrDefault(l => l.Classic is { } c && c.Spp == connection);
            if (link == null) return;
            if (lost)
            {
                link.Classic!.Spp = -1;
                DropClassic(link, 0x08);   // connection timeout
                return;
            }

            link.Classic!.PeerClosed = true;   // what is still under way arrives first (see Deliver)
            if (link.Classic.Rf is not { Open: true }) PeerLeft(link);
        }

        private void PeerLeft(Link link)
        {
            var c = link.Classic!;
            c.Spp = -1;
            if (c.Rf is { Open: true } rf)
            {
                rf.Open = false;
                RfSend(link, rf, rf.Dlci, 0x43, true, true, Empty);   // DISC the serial port
            }

            AfterOn(link, 0.02, () => DropClassic(link, 0x13));   // and the link: terminated by the remote user
        }

        // ================================================================ pairing and encryption

        private void AuthenticationRequested(byte[] p)
        {
            if (ClassicOf(p) is not { } link)
            {
                Status(0x0411, 0x02);
                return;
            }

            Status(0x0411);
            var c = link.Classic!;
            c.HostAsked = true;
            if (c.Pairing != NoPairing) return;   // already under way: its end answers
            c.Pairing = KeyAsked;
            AfterOn(link, LmpTurn, () =>
            {
                Event(0x17, Reversed(c.Peer));   // Link Key Request
                AwaitHost(link);
            });
        }

        /// <summary>
        /// The peer authenticates (a master securing the link before its serial port, a bonded controller before its HID
        /// channels): with the key it holds (<paramref name="bonded"/>, or one made on this controller), or by pairing.
        /// </summary>
        private void PeerAuthenticates(Link link, Action then, bool bonded = false)
        {
            var c = link.Classic!;
            if (c.Authenticated)
            {
                then();
                return;
            }

            c.Then = then;
            if (bonded || _bonds.Contains(Key(c.Peer)))
            {
                c.Pairing = KeyAsked;
                Event(0x17, Reversed(c.Peer));
                AwaitHost(link);
            }
            else
            {
                BeginPairing(link);
            }
        }

        /// <summary>
        /// Pairing: Secure Simple Pairing when both sides take it (the peer's capabilities: no input, no output, so Just
        /// Works and the host confirms), else the legacy PIN. The side that started sends its capabilities first.
        /// </summary>
        private void BeginPairing(Link link)
        {
            var c = link.Classic!;
            if (c.Pin.Length == 0 && _simplePairing)
            {
                c.Pairing = IoAsked;
                if (!c.HostAsked) Event(0x32, PeerIoCapabilities(c));
                Event(0x31, Reversed(c.Peer));   // IO Capability Request
                AwaitHost(link);
            }
            else
            {
                c.Pairing = PinAsked;
                Event(0x16, Reversed(c.Peer));   // PIN Code Request
                AwaitHost(link);
            }
        }

        /// <summary>LMP's response timeout: a pairing step the host never answers (a PIN request Bluedroid leaves) fails the link.</summary>
        private const double LmpResponseTimeout = 30.0;

        private void AwaitHost(Link link)
        {
            var c = link.Classic!;
            int asked = ++c.Asked;
            AfterOn(link, LmpResponseTimeout, () =>
            {
                if (c.Pairing == NoPairing || c.Asked != asked) return;
                Log?.Invoke(($"BT: {Mac(c.Peer)} eşleşme adımına yanıt gelmedi (LMP zaman aşımı)", $"BT: no answer to a pairing step with {Mac(c.Peer)} (LMP response timeout)"));
                c.Then = null;
                PairingFailed(link, 0x22);
                if (Alive(link)) DropClassic(link, 0x22);   // LMP response timeout: the peer detaches
            });
        }

        /// <summary>IO Capability Response: no input and no output, no OOB data, general bonding without MITM protection.</summary>
        private static byte[] PeerIoCapabilities(Bredr c) => Reversed(c.Peer).Concat(new byte[] { 0x03, 0x00, 0x04 }).ToArray();

        private Link? Replying(ushort opcode, byte[] p, int stage)
        {
            var link = ClassicByPeer(Bd(p, 0));
            Complete(opcode, new[] { (byte)(link == null ? 0x02 : 0) }.Concat(p.Take(6)).ToArray());
            if (link == null || link.Classic!.Pairing != stage) return null;
            link.Classic.Asked++;   // answered: the step's timeout is void
            return link;
        }

        private void LinkKeyReply(ushort opcode, byte[] p, bool has)
        {
            if (Replying(opcode, p, KeyAsked) is not { } link) return;
            if (has) AfterOn(link, LmpTurn, () => Paired(link));   // the peer holds the bond: the challenge passes
            else AfterOn(link, LmpTurn, () => BeginPairing(link));
        }

        private void IoCapabilityReply(ushort opcode, byte[] p, bool positive)
        {
            if (Replying(opcode, p, IoAsked) is not { } link) return;
            var c = link.Classic!;
            if (!positive)
            {
                byte reason = P(p, 6) == 0 ? (byte)0x18 : P(p, 6);
                AfterOn(link, LmpTurn, () =>
                {
                    Event(0x36, new[] { reason }.Concat(Reversed(c.Peer)).ToArray());
                    PairingFailed(link, reason);
                });
                return;
            }

            c.Pairing = Confirming;
            AfterOn(link, LmpTurn, () =>
            {
                if (c.HostAsked) Event(0x32, PeerIoCapabilities(c));
                // after the public keys: Just Works, which the host confirms (a numeric value nobody has to compare)
                Event(0x33, Reversed(c.Peer).Concat(U32((uint)_rng.Next(0, 1000000))).ToArray());
                AwaitHost(link);
            });
        }

        private void ConfirmReply(ushort opcode, byte[] p, bool yes)
        {
            if (Replying(opcode, p, Confirming) is not { } link) return;
            var c = link.Classic!;
            AfterOn(link, 2 * LmpTurn, () =>
            {
                Event(0x36, new[] { (byte)(yes ? 0 : 0x05) }.Concat(Reversed(c.Peer)).ToArray());   // Simple Pairing Complete
                if (!yes)
                {
                    PairingFailed(link, 0x05);
                    return;
                }

                KeyNotification(link, 4);   // an unauthenticated combination key (P-192)
                Paired(link);
            });
        }

        private void PinReply(ushort opcode, byte[] p, bool given)
        {
            if (Replying(opcode, p, PinAsked) is not { } link) return;
            var c = link.Classic!;
            if (!given)
            {
                AfterOn(link, LmpTurn, () => PairingFailed(link, 0x06));   // PIN or key missing
                return;
            }

            int length = Math.Min(16, Math.Min((int)P(p, 6), Math.Max(0, p.Length - 7)));
            string pin = Encoding.ASCII.GetString(p, 7, length);
            c.HostPin = pin;
            string expected = c.Pin.Length > 0 ? c.Pin : "1234";   // an ESP32 asked for a PIN answers BluetoothSerial's
            AfterOn(link, 2 * LmpTurn, () =>
            {
                if (pin != expected)
                {
                    Log?.Invoke(($"BT: {Mac(c.Peer)} eşleşmeyi reddetti (PIN uyuşmuyor)", $"BT: {Mac(c.Peer)} refused the pairing (the PIN does not match)"));
                    PairingFailed(link, 0x05);
                    return;
                }

                KeyNotification(link, 0);   // a combination key
                Paired(link);
            });
        }

        private void KeyNotification(Link link, byte type)
        {
            var c = link.Classic!;
            var key = new byte[16];
            _rng.NextBytes(key);
            _bonds.Add(Key(c.Peer));
            c.KeyMade = true;
            Event(0x18, Reversed(c.Peer).Concat(key).Concat(new[] { type }).ToArray());   // Link Key Notification
        }

        private void Paired(Link link)
        {
            var c = link.Classic!;
            c.Pairing = NoPairing;
            c.Authenticated = true;
            if (c.HostAsked)
            {
                c.HostAsked = false;
                Event(0x06, new byte[] { 0 }.Concat(Handle(link)).ToArray());   // Authentication Complete
            }

            var then = c.Then;
            c.Then = null;
            then?.Invoke();
        }

        private void PairingFailed(Link link, byte status)
        {
            var c = link.Classic!;
            c.Pairing = NoPairing;
            if (c.HostAsked)
            {
                c.HostAsked = false;
                Event(0x06, new[] { status }.Concat(Handle(link)).ToArray());
            }

            if (c.Then == null) return;
            c.Then = null;
            DropClassic(link, 0x05);   // the peer that wanted the pairing leaves: authentication failure
        }

        /// <summary>The peer starts encryption on its authenticated link (Encryption Change), then goes on.</summary>
        private void PeerEncrypts(Link link, Action then) => AfterOn(link, LmpTurn, () =>
        {
            var c = link.Classic!;
            if (!c.Encrypted)
            {
                c.Encrypted = true;
                Event(0x08, new byte[] { 0 }.Concat(Handle(link)).Concat(new byte[] { 1 }).ToArray());   // Encryption Change
            }

            then();
        });

        private void SetEncryption(byte[] p)
        {
            if (ClassicOf(p) is not { } link)
            {
                Status(0x0413, 0x02);
                return;
            }

            Status(0x0413);
            bool on = P(p, 2) != 0;
            AfterOn(link, LmpTurn, () =>
            {
                var c = link.Classic!;
                bool ok = !on || c.Authenticated;
                if (ok) c.Encrypted = on;
                Event(0x08, new[] { (byte)(ok ? 0 : 0x05) }.Concat(Handle(link)).Concat(new[] { (byte)(c.Encrypted ? 1 : 0) }).ToArray());
            });
        }

        // ================================================================ L2CAP

        /// <summary>An L2CAP frame to the host, in ACL packets of at most 1021 octets (the host's buffers).</summary>
        private void ClassicL2cap(Link link, int cid, byte[] payload)
        {
            var frame = U16(payload.Length).Concat(U16(cid)).Concat(payload).ToArray();
            for (int at = 0; at < frame.Length; at += 1021)
            {
                int n = Math.Min(1021, frame.Length - at);
                var p = new byte[5 + n];
                p[0] = 0x02;
                p[1] = (byte)link.Handle;
                p[2] = (byte)(link.Handle >> 8 | (at == 0 ? 0x20 : 0x10));   // first automatically flushable, then continuing
                p[3] = (byte)n;
                p[4] = (byte)(n >> 8);
                Array.Copy(frame, at, p, 5, n);
                Send(p);
            }
        }

        private void Signal(Link link, byte code, byte ident, byte[] data) =>
            ClassicL2cap(link, 1, new[] { code, ident }.Concat(U16(data.Length)).Concat(data).ToArray());

        private static byte NextIdent(Bredr c) => c.Ident = (byte)(c.Ident % 255 + 1);

        private void Data(Link link, Channel ch, byte[] payload) => ClassicL2cap(link, ch.Theirs, payload);

        private void ClassicFrame(Link link, int cid, byte[] payload)
        {
            if (cid == 1)
            {
                Signalling(link, payload);
                return;
            }

            if (!link.Classic!.Channels.TryGetValue(cid, out var ch) || !ch.Open) return;
            if (ch.Psm == 1) Sdp(link, ch, payload);
            else if (ch.Psm == 3) RfFrame(link, ch, payload);
            else if (ch.Psm == HidControl || ch.Psm == HidInterrupt) HidFrame(link, ch, payload);
        }

        /// <summary>The peer's L2CAP signalling: the host's commands answered, the answers to its own taken.</summary>
        private void Signalling(Link link, byte[] s)
        {
            var c = link.Classic!;
            for (int at = 0; at + 4 <= s.Length;)
            {
                byte code = s[at], ident = s[at + 1];
                int length = s[at + 2] | s[at + 3] << 8;
                var d = s.Skip(at + 4).Take(length).ToArray();
                at += 4 + length;
                int W(int i) => i + 1 < d.Length ? d[i] | d[i + 1] << 8 : 0;
                switch (code)
                {
                    case 0x02:   // Connection Request: SDP and RFCOMM are served
                    {
                        int psm = W(0), theirs = W(2);
                        if (!(psm == 1 || (c.Pad != null ? psm == HidControl || psm == HidInterrupt : psm == 3)))
                        {
                            AfterOn(link, PeerTurn, () => Signal(link, 0x03, ident, U16(0).Concat(U16(theirs)).Concat(U16(2)).Concat(U16(0)).ToArray()));   // PSM not supported
                            break;
                        }

                        var ch = new Channel { Psm = psm, Ours = c.NextCid++, Theirs = theirs };
                        c.Channels[ch.Ours] = ch;
                        if (c.Pad != null && psm == HidControl) c.Pad.Control = ch;
                        if (c.Pad != null && psm == HidInterrupt) c.Pad.Interrupt = ch;
                        if (psm == HidControl || psm == HidInterrupt) ch.OnOpen = _ => HidChannelUp(link);
                        AfterOn(link, PeerTurn, () =>
                        {
                            Signal(link, 0x03, ident, U16(ch.Ours).Concat(U16(theirs)).Concat(U16(0)).Concat(U16(0)).ToArray());
                            Configure(link, ch);
                        });
                        break;
                    }
                    case 0x03:   // Connection Response, to the peer's request
                    {
                        if (!c.Channels.TryGetValue(W(2), out var ch) || ch.Theirs != 0) break;
                        int result = W(4);
                        if (result == 1) break;   // pending: the host is securing the link first
                        if (result != 0)
                        {
                            c.Channels.Remove(ch.Ours);
                            ch.OnFail?.Invoke();
                            break;
                        }

                        ch.Theirs = W(0);
                        Configure(link, ch);
                        break;
                    }
                    case 0x04:   // Configuration Request: the host's MTU taken; basic mode only
                    {
                        if (!c.Channels.TryGetValue(W(0), out var ch))
                        {
                            AfterOn(link, PeerTurn, () => Signal(link, 0x01, ident, U16(2).Concat(U16(W(0))).Concat(U16(0)).ToArray()));   // invalid CID
                            break;
                        }

                        bool basic = true;
                        for (int o = 4; o + 2 <= d.Length;)
                        {
                            int type = d[o] & 0x7F, olen = d[o + 1];
                            if (type == 0x01 && olen >= 2 && o + 3 < d.Length) ch.TheirMtu = d[o + 2] | d[o + 3] << 8;
                            if (type == 0x04 && olen >= 1 && o + 2 < d.Length && d[o + 2] != 0) basic = false;
                            o += 2 + olen;
                        }

                        var answer = U16(ch.Theirs).Concat(U16(0)).Concat(U16(basic ? 0 : 1)).ToArray();
                        if (!basic) answer = answer.Concat(new byte[] { 0x04, 9, 0, 0, 0, 0, 0, 0, 0, 0, 0 }).ToArray();   // unacceptable: basic mode
                        AfterOn(link, PeerTurn, () =>
                        {
                            Signal(link, 0x05, ident, answer);
                            if (!basic) return;
                            ch.Accepted = true;   // the channel is open for the host once this answer is out
                            Opened(ch);
                        });
                        break;
                    }
                    case 0x05:   // Configuration Response, to the peer's (an unacceptable one leaves basic mode and the default MTU)
                    {
                        if (!c.Channels.TryGetValue(W(0), out var ch)) break;
                        ch.Taken = true;
                        Opened(ch);
                        break;
                    }
                    case 0x06:   // Disconnection Request
                    {
                        int ours = W(0), theirs = W(2);
                        if (c.Channels.TryGetValue(ours, out var ch))
                        {
                            c.Channels.Remove(ours);
                            ChannelClosed(link, ch);
                        }

                        AfterOn(link, PeerTurn, () => Signal(link, 0x07, ident, U16(ours).Concat(U16(theirs)).ToArray()));
                        break;
                    }
                    case 0x07:   // Disconnection Response, to the peer's
                        c.Channels.Remove(W(2));
                        break;
                    case 0x08:   // Echo Request
                        AfterOn(link, PeerTurn, () => Signal(link, 0x09, ident, d));
                        break;
                    case 0x0A:   // Information Request: fixed channels (signalling only), the connectionless MTU
                    {
                        int type = W(0);
                        byte[] data = type == 1 ? U16(type).Concat(U16(0)).Concat(U16(672)).ToArray()
                            : type == 2 ? U16(type).Concat(U16(0)).Concat(U32(0x80)).ToArray()
                            : type == 3 ? U16(type).Concat(U16(0)).Concat(new byte[] { 0x02, 0, 0, 0, 0, 0, 0, 0 }).ToArray()
                            : U16(type).Concat(U16(1)).ToArray();
                        AfterOn(link, PeerTurn, () => Signal(link, 0x0B, ident, data));
                        break;
                    }
                    case 0x01: case 0x09: case 0x0B:   // Command Reject, Echo and Information Responses
                        break;
                    default:
                        AfterOn(link, PeerTurn, () => Signal(link, 0x01, ident, U16(0)));   // command not understood
                        break;
                }
            }
        }

        private void Configure(Link link, Channel ch) =>
            Signal(link, 0x04, NextIdent(link.Classic!), U16(ch.Theirs).Concat(U16(0)).Concat(new byte[] { 0x01, 2 }).Concat(U16(PeerMtu)).ToArray());

        private static void Opened(Channel ch)
        {
            if (!ch.Accepted || !ch.Taken || ch.Open) return;
            ch.Open = true;
            ch.OnOpen?.Invoke(ch);
        }

        /// <summary>The peer opens a channel to the host's PSM.</summary>
        private void OpenChannel(Link link, int psm, Action<Channel> onOpen, Action onFail)
        {
            var c = link.Classic!;
            var ch = new Channel { Psm = psm, Ours = c.NextCid++, Outgoing = true, OnOpen = onOpen, OnFail = onFail };
            c.Channels[ch.Ours] = ch;
            Signal(link, 0x02, NextIdent(c), U16(psm).Concat(U16(ch.Ours)).ToArray());
        }

        private void CloseChannel(Link link, Channel ch)
        {
            ch.Open = false;
            Signal(link, 0x06, NextIdent(link.Classic!), U16(ch.Theirs).Concat(U16(ch.Ours)).ToArray());
        }

        private void ChannelClosed(Link link, Channel ch)
        {
            var c = link.Classic!;
            if (ch.Psm != 3 || c.Rf == null || c.Rf.L2 != ch) return;
            DlcClosed(c);
            c.Rf = null;
        }

        // ================================================================ SDP

        private static byte[] DeU8(int v) => new byte[] { 0x08, (byte)v };

        private static byte[] DeU16(int v) => new byte[] { 0x09, (byte)(v >> 8), (byte)v };

        private static byte[] DeU32(uint v) => new byte[] { 0x0A, (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };

        private static byte[] DeUuid(int v) => new byte[] { 0x19, (byte)(v >> 8), (byte)v };

        private static byte[] DeText(string s)
        {
            var b = Encoding.UTF8.GetBytes(s);
            return new byte[] { 0x25, (byte)b.Length }.Concat(b).ToArray();
        }

        private static byte[] DeSeq(params byte[][] items)
        {
            var body = items.SelectMany(x => x).ToArray();
            var head = body.Length <= 255 ? new byte[] { 0x35, (byte)body.Length } : new byte[] { 0x36, (byte)(body.Length >> 8), (byte)body.Length };
            return head.Concat(body).ToArray();
        }

        private const uint PeerRecord = 0x00010001;

        /// <summary>The peer's serial port record, as a stack registers one for its RFCOMM server (BluetoothSerial's "ESP32SPP").</summary>
        private static List<(int Id, byte[] Value)> SerialPortRecord(Bredr c) => new List<(int, byte[])>
        {
            (0x0000, DeU32(PeerRecord)),
            (0x0001, DeSeq(DeUuid(0x1101))),
            (0x0004, DeSeq(DeSeq(DeUuid(0x0100)), DeSeq(DeUuid(0x0003), DeU8(PeerChannel)))),
            (0x0005, DeSeq(DeUuid(0x1002))),
            (0x0006, DeSeq(DeU16(0x656E), DeU16(0x006A), DeU16(0x0100))),
            (0x0009, DeSeq(DeSeq(DeUuid(0x1101), DeU16(0x0102)))),
            (0x0100, DeText(c.Pin.Length > 0 ? "SPP" : "ESP32SPP")),
        };

        private static readonly int[] SerialPortUuids = { 0x1101, 0x0100, 0x0003, 0x1002 };

        /// <summary>A data element at <paramref name="at"/>: its type, where its value starts and its length; the next element's offset.</summary>
        private static int Element(byte[] b, int at, out int type, out int start, out int length)
        {
            byte h = b[at++];
            type = h >> 3;
            int size = h & 7;
            if (type == 0)
            {
                start = at;
                length = 0;
                return at;
            }

            switch (size)
            {
                case 5: length = b[at]; at += 1; break;
                case 6: length = b[at] << 8 | b[at + 1]; at += 2; break;
                case 7: length = b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]; at += 4; break;
                default: length = 1 << size; break;
            }

            start = at;
            if (at + length > b.Length) throw new IndexOutOfRangeException();
            return at + length;
        }

        private static readonly byte[] BaseUuidTail = { 0x00, 0x00, 0x10, 0x00, 0x80, 0x00, 0x00, 0x80, 0x5F, 0x9B, 0x34, 0xFB };

        /// <summary>A UUID element's value as a short UUID (16 or 32 bits, or a 128-bit one on the Bluetooth base); −1 otherwise.</summary>
        private static long UuidValue(byte[] b, int start, int length)
        {
            if (length == 2) return b[start] << 8 | b[start + 1];
            if (length == 4 || length == 16)
            {
                if (length == 16 && !b.Skip(start + 4).Take(12).SequenceEqual(BaseUuidTail)) return -1;
                return (long)b[start] << 24 | (long)b[start + 1] << 16 | (long)b[start + 2] << 8 | b[start + 3];
            }

            return -1;
        }

        private void Sdp(Link link, Channel ch, byte[] q)
        {
            if (q.Length < 5) return;
            if (ch.Outgoing)
            {
                SdpAnswered(link, ch, q);
                return;
            }

            byte pdu;
            byte[] answer;
            try
            {
                (pdu, answer) = SdpServe(link.Classic!, ch, q[0], q.Skip(5).ToArray());
            }
            catch (IndexOutOfRangeException)
            {
                (pdu, answer) = ((byte)0x01, B16(0x0003));   // invalid request syntax
            }

            var reply = new[] { pdu, q[1], q[2] }.Concat(B16(answer.Length)).Concat(answer).ToArray();
            AfterOn(link, PeerTurn, () => Data(link, ch, reply));
        }

        /// <summary>The peer's SDP server: a slave's serial port record; a master has none to offer.</summary>
        private static (byte Pdu, byte[] Answer) SdpServe(Bredr c, Channel ch, byte pdu, byte[] p)
        {
            var records = c.Pad != null ? PadRecords(c.Pad.Model)
                : c.Outgoing ? new List<(uint Handle, int[] Uuids, List<(int Id, byte[] Value)> Attributes)> { (PeerRecord, SerialPortUuids, SerialPortRecord(c)) }
                : new List<(uint Handle, int[] Uuids, List<(int Id, byte[] Value)> Attributes)>();
            List<long> Uuids(int start, int length)
            {
                var list = new List<long>();
                for (int at = start; at < start + length;)
                {
                    at = Element(p, at, out int type, out int s, out int l);
                    if (type == 3) list.Add(UuidValue(p, s, l));
                }

                return list;
            }

            List<(int Lo, int Hi)> Ranges(int start, int length)
            {
                var list = new List<(int, int)>();
                for (int at = start; at < start + length;)
                {
                    at = Element(p, at, out _, out int s, out int l);
                    if (l == 2) list.Add((p[s] << 8 | p[s + 1], p[s] << 8 | p[s + 1]));
                    else if (l == 4) list.Add((p[s] << 8 | p[s + 1], p[s + 2] << 8 | p[s + 3]));
                }

                return list;
            }

            bool Matches(List<long> pattern, int[] uuids) => pattern.All(u => uuids.Contains((int)u));
            byte[] Attributes(List<(int Id, byte[] Value)> record, List<(int Lo, int Hi)> ranges) =>
                DeSeq(record.Where(a => ranges.Any(r => a.Id >= r.Lo && a.Id <= r.Hi)).Select(a => DeU16(a.Id).Concat(a.Value).ToArray()).ToArray());
            int Room(int max) => Math.Max(7, Math.Min(max, ch.TheirMtu - 5 - 2 - 3));
            (byte, byte[]) Continued(byte reply, byte[] full, int offset, int max)
            {
                offset = Math.Min(offset, full.Length);
                var chunk = full.Skip(offset).Take(max).ToArray();
                bool more = offset + chunk.Length < full.Length;
                var tail = more ? new byte[] { 2 }.Concat(B16(offset + chunk.Length)).ToArray() : new byte[] { 0 };
                return (reply, B16(chunk.Length).Concat(chunk).Concat(tail).ToArray());
            }

            int Continuation(int at) => p[at] == 2 ? p[at + 1] << 8 | p[at + 2] : 0;

            switch (pdu)
            {
                case 0x02:   // Service Search Request: the matching records' handles
                {
                    int next = Element(p, 0, out _, out int s, out int l);
                    var pattern = Uuids(s, l);
                    var found = records.Where(r => Matches(pattern, r.Uuids)).ToList();
                    int max = p[next] << 8 | p[next + 1];
                    var handles = found.Take(max).SelectMany(r => B16((int)(r.Handle >> 16)).Concat(B16((int)(r.Handle & 0xFFFF)))).ToArray();
                    return (0x03, B16(found.Count).Concat(B16(handles.Length / 4)).Concat(handles).Concat(new byte[] { 0 }).ToArray());
                }
                case 0x04:   // Service Attribute Request: one record's attributes
                {
                    uint handle = (uint)(p[0] << 24 | p[1] << 16 | p[2] << 8 | p[3]);
                    int max = p[4] << 8 | p[5];
                    int after = Element(p, 6, out _, out int s, out int l);
                    var record = records.FirstOrDefault(r => r.Handle == handle);
                    if (record.Attributes == null) return (0x01, B16(0x0002));   // invalid record handle
                    return Continued(0x05, Attributes(record.Attributes, Ranges(s, l)), Continuation(after), Room(max));
                }
                case 0x06:   // Service Search Attribute Request: the matching records' attributes
                {
                    int next = Element(p, 0, out _, out int s1, out int l1);
                    int max = p[next] << 8 | p[next + 1];
                    int after = Element(p, next + 2, out _, out int s2, out int l2);
                    var ranges = Ranges(s2, l2);
                    var pattern = Uuids(s1, l1);
                    var found = records.Where(r => Matches(pattern, r.Uuids)).ToList();
                    return Continued(0x07, DeSeq(found.Select(r => Attributes(r.Attributes, ranges)).ToArray()), Continuation(after), Room(max));
                }
                default:
                    return (0x01, B16(0x0003));
            }
        }

        /// <summary>The peer as a master: it asks the board's SDP server for a serial port (all its attributes).</summary>
        private void PeerQueriesSdp(Link link)
        {
            link.Classic!.SdpAnswer.Clear();
            OpenChannel(link, 1, ch => AskSdp(link, ch, Empty), () => Abort(link));
        }

        private void AskSdp(Link link, Channel ch, byte[] continuation)
        {
            var c = link.Classic!;
            var param = DeSeq(DeUuid(0x1101)).Concat(B16(0x0400)).Concat(DeSeq(new byte[] { 0x0A, 0x00, 0x00, 0xFF, 0xFF }))
                .Concat(new[] { (byte)continuation.Length }).Concat(continuation).ToArray();
            int tid = ++c.SdpTransaction;
            Data(link, ch, new byte[] { 0x06 }.Concat(B16(tid)).Concat(B16(param.Length)).Concat(param).ToArray());
        }

        private void SdpAnswered(Link link, Channel ch, byte[] q)
        {
            var c = link.Classic!;
            if (q[0] != 0x07 || q.Length < 8)
            {
                CloseChannel(link, ch);
                AfterOn(link, PeerTurn, () => Abort(link));
                return;
            }

            int count = q[5] << 8 | q[6];
            c.SdpAnswer.AddRange(q.Skip(7).Take(count));
            int contLength = 7 + count < q.Length ? q[7 + count] : 0;
            if (contLength > 0)
            {
                AskSdp(link, ch, q.Skip(8 + count).Take(contLength).ToArray());
                return;
            }

            int channel;
            try
            {
                var all = c.SdpAnswer.ToArray();
                channel = RfcommChannel(all, 0, all.Length);
            }
            catch (IndexOutOfRangeException)
            {
                channel = 0;
            }

            CloseChannel(link, ch);
            if (channel <= 0)
            {
                Log?.Invoke(($"BT: {Mac(c.Peer)} kartta seri port (SPP) bulamadı", $"BT: {Mac(c.Peer)} found no serial port (SPP) on the board"));
                AfterOn(link, PeerTurn, () => Abort(link));
                return;
            }

            // its RFCOMM connection needs a secured link (security mode 4): authenticated, then encrypted
            AfterOn(link, PeerTurn, () => PeerAuthenticates(link, () => PeerEncrypts(link, () =>
                AfterOn(link, PeerTurn, () => OpenChannel(link, 3, rf => StartMux(link, rf, channel), () => Abort(link))))));
        }

        /// <summary>The first RFCOMM server channel in a protocol descriptor list (an RFCOMM UUID followed by its channel).</summary>
        private static int RfcommChannel(byte[] b, int start, int end)
        {
            for (int at = start; at < end;)
            {
                int next = Element(b, at, out int type, out int s, out int l);
                if (type == 6 || type == 7)
                {
                    if (l > 0)
                    {
                        int second = Element(b, s, out int t1, out int s1, out int l1);
                        if (t1 == 3 && UuidValue(b, s1, l1) == 0x0003 && second < s + l)
                        {
                            Element(b, second, out int t2, out int s2, out int l2);
                            if (t2 == 1 && l2 == 1) return b[s2];
                        }
                    }

                    int inner = RfcommChannel(b, s, s + l);
                    if (inner > 0) return inner;
                }

                at = next;
            }

            return 0;
        }

        // ================================================================ RFCOMM

        private static readonly byte[] FcsTable = BuildFcsTable();

        /// <summary>TS 07.10's CRC-8 (x⁸ + x² + x + 1, reflected).</summary>
        private static byte[] BuildFcsTable()
        {
            var table = new byte[256];
            for (int i = 0; i < 256; i++)
            {
                int r = i;
                for (int k = 0; k < 8; k++) r = (r & 1) != 0 ? (r >> 1) ^ 0xE0 : r >> 1;
                table[i] = (byte)r;
            }

            return table;
        }

        private static byte Fcs(byte[] b, int count)
        {
            byte f = 0xFF;
            for (int i = 0; i < count; i++) f = FcsTable[f ^ b[i]];
            return (byte)(0xFF - f);
        }

        /// <summary>
        /// A frame from the peer. C/R: the initiator's commands and the responder's responses carry 1. The FCS covers the
        /// address and control of a UIH frame, and the length too for the others; a credit octet follows a UIH's length.
        /// </summary>
        private void RfSend(Link link, Rfcomm rf, int dlci, byte control, bool command, bool pf, byte[] info, int credits = -1)
        {
            bool cr = command == rf.PeerStarted;
            var head = new List<byte> { (byte)(dlci << 2 | (cr ? 2 : 0) | 1), (byte)(control | (pf ? 0x10 : 0)) };
            if (info.Length <= 127) head.Add((byte)(info.Length << 1 | 1));
            else
            {
                head.Add((byte)(info.Length << 1));
                head.Add((byte)(info.Length >> 7));
            }

            var h = head.ToArray();
            byte fcs = Fcs(h, control == 0xEF ? 2 : h.Length);
            var frame = credits >= 0 ? h.Concat(new[] { (byte)credits }) : h;
            Data(link, rf.L2, frame.Concat(info).Concat(new[] { fcs }).ToArray());
        }

        /// <summary>A multiplexer message on DLCI 0 (in a UIH frame): its type, command or response, its values.</summary>
        private void RfMux(Link link, Rfcomm rf, int type, bool command, byte[] values) =>
            RfSend(link, rf, 0, 0xEF, true, false, new[] { (byte)(type << 2 | (command ? 2 : 0) | 1), (byte)(values.Length << 1 | 1) }.Concat(values).ToArray());

        private void RfFrame(Link link, Channel l2, byte[] b)
        {
            var c = link.Classic!;
            if (b.Length < 4) return;
            int dlci = b[0] >> 2;
            byte control = (byte)(b[1] & 0xEF);
            bool pf = (b[1] & 0x10) != 0;
            int length, at;
            if ((b[2] & 1) != 0)
            {
                length = b[2] >> 1;
                at = 3;
            }
            else
            {
                length = b[2] >> 1 | b[3] << 7;
                at = 4;
            }

            var rf = c.Rf;
            switch (control)
            {
                case 0x2F:   // SABM
                    if (dlci == 0)
                    {
                        var mux = new Rfcomm { L2 = l2, PeerStarted = false, MuxUp = true };
                        c.Rf = mux;
                        AfterOn(link, PeerTurn, () => RfSend(link, mux, 0, 0x63, false, true, Empty));   // UA
                    }
                    else if (rf != null)
                    {
                        AfterOn(link, PeerTurn, () => OpenDlc(link, rf, dlci));
                    }

                    return;
                case 0x63:   // UA: the host took the peer's SABM
                    if (rf != null && rf.PeerStarted) Acknowledged(link, rf, dlci);
                    return;
                case 0x0F:   // DM: the host refused it
                    if (rf != null && rf.PeerStarted && !rf.Open)
                    {
                        Log?.Invoke(($"BT: kart {dlci >> 1}. RFCOMM kanalını reddetti", $"BT: the board refused RFCOMM channel {dlci >> 1}"));
                        Abort(link);
                    }

                    return;
                case 0x43:   // DISC
                    if (rf == null) return;
                    AfterOn(link, PeerTurn, () => RfSend(link, rf, dlci, 0x63, false, true, Empty));
                    if (dlci == 0 || dlci == rf.Dlci) DlcClosed(c);
                    if (dlci == 0) c.Rf = null;
                    return;
                case 0xEF:   // UIH
                {
                    if (rf == null) return;
                    if (dlci != 0 && pf && rf.Credits && at < b.Length) rf.ToHost += b[at++];
                    var info = b.Skip(at).Take(length).ToArray();
                    if (dlci == 0) Multiplexer(link, rf, info);
                    else if (dlci == rf.Dlci && rf.Open && info.Length > 0) Received(link, rf, info);
                    return;
                }
            }
        }

        /// <summary>The host connects to the peer's serial port (the board a master): the medium's link opens, or DM.</summary>
        private void OpenDlc(Link link, Rfcomm rf, int dlci)
        {
            var c = link.Classic!;
            int spp = -1;
            if (!rf.PeerStarted && c.Outgoing && dlci >> 1 == PeerChannel && c.Spp < 0 && !rf.Open && _radio != null)
                spp = _radio.SppConnect(c.Peer, c.HostPin ?? string.Empty, _now);
            if (spp < 0)
            {
                RfSend(link, rf, dlci, 0x0F, false, true, Empty);   // DM: no serial port there (or the slave refused it)
                return;
            }

            c.Spp = spp;
            rf.Dlci = dlci;
            rf.Open = true;
            Log?.Invoke(($"BT: {Mac(c.Peer)} seri portu açıldı (RFCOMM {dlci >> 1})", $"BT: the serial port of {Mac(c.Peer)} opened (RFCOMM {dlci >> 1})"));
            RfSend(link, rf, dlci, 0x63, false, true, Empty);   // UA
            RfMux(link, rf, 0x38, true, new[] { (byte)(dlci << 2 | 3), (byte)0x8D });   // MSC: ready to communicate, ready to receive
        }

        /// <summary>The peer (a master) starts RFCOMM on its open channel: the multiplexer, then the board's serial port.</summary>
        private void StartMux(Link link, Channel l2, int channel)
        {
            var rf = new Rfcomm { L2 = l2, PeerStarted = true, Dlci = channel << 1 };
            link.Classic!.Rf = rf;
            RfSend(link, rf, 0, 0x2F, true, true, Empty);   // SABM 0
        }

        private void Acknowledged(Link link, Rfcomm rf, int dlci)
        {
            if (dlci == 0 && !rf.MuxUp)
            {
                rf.MuxUp = true;
                rf.Frame = Math.Max(23, Math.Min(PeerFrame, rf.L2.TheirMtu - 6));
                rf.Credits = true;
                rf.FromHost = MaxCredits;
                // PN: the serial port's DLCI, credit-based flow control asked (CL 0xF), its frame size, the credits it gives
                RfMux(link, rf, 0x20, true, new byte[] { (byte)rf.Dlci, 0xF0, 7, 0, (byte)rf.Frame, (byte)(rf.Frame >> 8), 0, MaxCredits });
            }
            else if (dlci == rf.Dlci && dlci != 0 && !rf.Open)
            {
                rf.Open = true;
                Log?.Invoke(($"BT: {Mac(link.Classic!.Peer)} kartın seri portunu açtı (RFCOMM {dlci >> 1})", $"BT: {Mac(link.Classic!.Peer)} opened the board's serial port (RFCOMM {dlci >> 1})"));
                RfMux(link, rf, 0x38, true, new[] { (byte)(dlci << 2 | 3), (byte)0x8D });
            }
        }

        private void Multiplexer(Link link, Rfcomm rf, byte[] info)
        {
            for (int at = 0; at + 2 <= info.Length;)
            {
                byte typeByte = info[at];
                int type = typeByte >> 2;
                bool command = (typeByte & 2) != 0;
                int length = info[at + 1] >> 1, values = at + 2;
                if ((info[at + 1] & 1) == 0 && at + 2 < info.Length)
                {
                    length |= info[at + 2] << 7;
                    values++;
                }

                var v = info.Skip(values).Take(length).ToArray();
                at = values + length;
                switch (type)
                {
                    case 0x20:   // PN, parameter negotiation
                        if (v.Length < 8) break;
                        if (command)
                        {
                            bool cfc = v[1] >> 4 == 0xF;
                            int frame = Math.Max(23, Math.Min(Math.Min(v[4] | v[5] << 8, PeerFrame), rf.L2.TheirMtu - 6));
                            rf.Credits = cfc;
                            rf.ToHost = cfc ? v[7] & 7 : 0;
                            rf.FromHost = cfc ? MaxCredits : 0;
                            rf.Frame = frame;
                            var answer = new byte[] { (byte)(v[0] & 0x3F), (byte)(cfc ? 0xE0 : 0), v[2], 0, (byte)frame, (byte)(frame >> 8), 0, (byte)(cfc ? MaxCredits : 0) };
                            AfterOn(link, PeerTurn, () => RfMux(link, rf, 0x20, false, answer));
                        }
                        else if (rf.PeerStarted)
                        {
                            rf.Credits = v[1] >> 4 == 0xE;
                            rf.ToHost = rf.Credits ? v[7] & 7 : 0;
                            if (!rf.Credits) rf.FromHost = 0;
                            rf.Frame = Math.Max(23, Math.Min(rf.Frame, v[4] | v[5] << 8));
                            RfSend(link, rf, rf.Dlci, 0x2F, true, true, Empty);   // SABM on the serial port
                        }

                        break;
                    case 0x38:   // MSC, modem status
                        if (!command) break;
                        rf.MscIn = true;
                        if (!rf.Credits && v.Length >= 2) rf.Stopped = (v[1] & 0x02) != 0;
                        AfterOn(link, PeerTurn, () => RfMux(link, rf, 0x38, false, v));
                        break;
                    case 0x24:   // RPN, remote port settings: a query answered with 9600 8N1, a setting taken as asked
                        if (!command) break;
                        var port = v.Length >= 8 ? v.Take(8).ToArray() : new byte[] { v.Length > 0 ? v[0] : (byte)0x03, 0x03, 0x03, 0x00, 0x11, 0x13, 0x7F, 0x3F };
                        AfterOn(link, PeerTurn, () => RfMux(link, rf, 0x24, false, port));
                        break;
                    case 0x14: case 0x08:   // RLS, Test: echoed
                        if (command) AfterOn(link, PeerTurn, () => RfMux(link, rf, type, false, v));
                        break;
                    case 0x28: case 0x18:   // FCon, FCoff
                        if (!command) break;
                        rf.Stopped = type == 0x18;
                        AfterOn(link, PeerTurn, () => RfMux(link, rf, type, false, Empty));
                        break;
                    case 0x04:   // NSC
                        break;
                    default:
                        if (command) AfterOn(link, PeerTurn, () => RfMux(link, rf, 0x04, false, new[] { typeByte }));   // not supported
                        break;
                }
            }
        }

        /// <summary>The host's bytes on the serial port go out on the medium's link; the credits they used come back.</summary>
        private void Received(Link link, Rfcomm rf, byte[] data)
        {
            var c = link.Classic!;
            if (c.Spp >= 0) _radio?.SppWrite(c.Spp, data, _now);
            if (!rf.Credits) return;
            rf.FromHost--;
            if (rf.FromHost > MaxCredits / 2) return;
            int give = MaxCredits - rf.FromHost;
            rf.FromHost = MaxCredits;
            AfterOn(link, PeerTurn, () =>
            {
                if (link.Classic!.Rf == rf && rf.Open) RfSend(link, rf, rf.Dlci, 0xEF, true, true, Empty, give);
            });
        }

        /// <summary>What the medium's link brought for the board, in frames of the negotiated size, while the host's credits last.</summary>
        private void Deliver(Link link, double t)
        {
            var c = link.Classic!;
            var rf = c.Rf;
            if (_radio == null || c.Spp < 0 || rf == null || !rf.Open || !rf.MscIn) return;
            while (rf.Credits ? rf.ToHost > 0 : !rf.Stopped)
            {
                var data = _radio.SppRead(c.Spp, rf.Frame, t);
                if (data == null)
                {
                    PeerLeft(link);
                    return;
                }

                if (data.Length == 0) break;
                int give = -1;
                if (rf.Credits)
                {
                    rf.ToHost--;
                    if (rf.FromHost < MaxCredits)
                    {
                        give = MaxCredits - rf.FromHost;
                        rf.FromHost = MaxCredits;
                    }
                }

                RfSend(link, rf, rf.Dlci, 0xEF, true, give >= 0, data, give);
            }

            if (c.PeerClosed && _radio.SppRead(c.Spp, 0, t) == null) PeerLeft(link);
        }

        /// <summary>The host closed the serial port (or its multiplexer, or the channel under it): the medium's link closes.</summary>
        private void DlcClosed(Bredr c)
        {
            if (c.Rf != null) c.Rf.Open = false;
            if (c.Spp < 0) return;
            _radio?.SppDisconnect(c.Spp, _now);
            c.Spp = -1;
        }

        // ================================================================ each slice

        private void ServiceClassic(double t)
        {
            RunDue(t);
            ServicePeriodic(t);
            ServiceInquiry(t);
            if (_radio == null) return;
            ServicePadCalls(t);
            while (_radio.SppPoll(t) is { } ev)
            {
                if (ev.Kind == 1) IncomingSpp(ev.Connection, ev.Peer, t);
                else if (ev.Kind == 2) SppClosed(ev.Connection, ev.Lost);
            }

            foreach (var link in _links.Values.Where(l => l.Classic != null).ToList())
            {
                if (Alive(link)) Deliver(link, t);
                if (Alive(link)) ServicePadReports(link, t);
            }
        }
    }
}
