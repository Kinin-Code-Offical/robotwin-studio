using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace RobotTwin.CoreSim.Firmware.Xtensa
{
    /// <summary>
    /// [bp32-hci] Game controllers as a host stack on the emulated chip (Bluepad32 on BTstack) meets them over BR/EDR:
    /// the controller stands in for a Sony DualShock 4 or DualSense or a Microsoft Xbox Wireless Controller (Bluetooth HID
    /// devices). In pairing mode it answers inquiries
    /// (its class of device: a peripheral, a gamepad; its EIR: "Wireless Controller") and pages; its SDP server has the
    /// PnP record (Sony's vendor ID, its product ID) and the HID record; the host opens its HID control and interrupt
    /// channels, pairs with Secure Simple Pairing (Just Works) and gets its input reports: the basic 0x01 report until it
    /// reads a feature report, then the full 0x11 report (sticks, buttons, triggers, motion, battery, touch, CRC-32), at
    /// the controller's report rate. Its feature reports (calibration 0x02, firmware 0xA3) answer as a DualShock 4's do,
    /// and the host's output report 0x11 sets its lightbar and motors. A DualSense answers its pairing information (0x09),
    /// firmware (0x20) and calibration (0x05), sends its basic report until the host's first output report 0x31, then its
    /// full 0x31 report; the output's valid flags say which of its motors, lightbar and player LEDs change. An Xbox
    /// controller (firmware 4.8, as Bluepad32 tells it by its HID descriptor's length) has its descriptor read over SDP and
    /// sends report 0x01 (16-bit sticks, 10-bit triggers, a hat, fifteen buttons) and its battery in 0x04; its output
    /// report 0x03 drives the motors. A bonded controller switched on pages the host and opens the channels itself.
    /// </summary>
    public sealed partial class Esp32HciController
    {
        /// <summary>Controller models as the medium names them.</summary>
        private const int DualSense = 0, DualShock4 = 1, Xbox = 2;

        /// <summary>The PSMs of HID's control and interrupt channels.</summary>
        private const int HidControl = 0x11, HidInterrupt = 0x13;

        /// <summary>A DualShock 4's report period over Bluetooth (s).</summary>
        private const double PadReportPeriod = 0.004;

        /// <summary>How long a bonded controller waits before paging its host again after a failed try (s).</summary>
        private const double PadRecall = 2.0;

        private readonly Dictionary<string, double> _padCalls = new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>Set Event Filter's inquiry result filters: (class of device, mask) or an address; none: everything is reported.</summary>
        private readonly List<(byte[]? Address, int Cod, int Mask)> _inquiryFilters = new List<(byte[]?, int, int)>();

        private sealed class PadLink
        {
            public int Model;
            public Channel? Control, Interrupt;
            public bool Attached, Extended;
            public double NextReport;
            public int Counter;
            public ushort Stamp;
        }

        private static string PadName(int model) => model == Xbox ? "Xbox Wireless Controller" : "Wireless Controller";

        /// <summary>A controller's class of device: Sony's say limited discoverable, a peripheral, a gamepad (0x002508).</summary>
        private static int PadClass(int model) => model == Xbox ? 0x000508 : 0x002508;

        private static (int Vendor, int Product) PadIds(int model) => model switch
        {
            DualShock4 => (0x054C, 0x09CC),
            DualSense => (0x054C, 0x0CE6),
            _ => (0x045E, 0x02E0),
        };

        /// <summary>The models the controller can stand in for.</summary>
        private static bool PadModelled(int model) => model == DualShock4 || model == DualSense || model == Xbox;

        // ---------------------------------------------------------------- inquiry filters and periodic inquiry

        private void SetInquiryFilter(byte[] p)
        {
            byte type = P(p, 0);
            if (type == 0)
            {
                _inquiryFilters.Clear();
                _autoAccept = 0;
                return;
            }

            if (type != 1) return;
            switch (P(p, 1))
            {
                case 0: _inquiryFilters.Clear(); break;   // all devices
                case 1: _inquiryFilters.Add((null, P(p, 2) | P(p, 3) << 8 | P(p, 4) << 16, P(p, 5) | P(p, 6) << 8 | P(p, 7) << 16)); break;
                case 2: _inquiryFilters.Add((Bd(p, 2), 0, 0)); break;
            }
        }

        private bool InquiryPasses(byte[] address, int cod) =>
            _inquiryFilters.Count == 0 || _inquiryFilters.Any(f => f.Address != null ? f.Address.SequenceEqual(address) : (cod & f.Mask) == (f.Cod & f.Mask));

        private (double Min, double Max, int Length, int Max2)? _periodic;
        private double _nextPeriodic;

        /// <summary>Periodic Inquiry Mode: an inquiry of the given length, then another after a pause between min and max.</summary>
        private void PeriodicInquiry(byte[] p, double t)
        {
            int max = P(p, 0) | P(p, 1) << 8, min = P(p, 2) | P(p, 3) << 8;
            int length = Math.Max(1, (int)P(p, 7));
            if (min >= max || length >= min)
            {
                Complete(0x0403, 0x12);   // invalid parameters
                return;
            }

            Complete(0x0403, 0);
            _periodic = (min * 1.28, max * 1.28, length, P(p, 8));
            _inquiry = new Inquiry { Until = t + length * 1.28, Next = t + 1.28, Max = P(p, 8) };
            _nextPeriodic = t + (min + max) / 2.0 * 1.28;
        }

        private void ServicePeriodic(double t)
        {
            if (_periodic is not { } q || _inquiry != null || t < _nextPeriodic) return;
            _inquiry = new Inquiry { Until = t + q.Length * 1.28, Next = t + 1.28, Max = q.Max2 };
            _nextPeriodic = t + (q.Min + q.Max) / 2.0;
        }

        /// <summary>The controllers the inquiry hears, each once per inquiry: its class, its EIR with the name.</summary>
        private void InquirePads(Inquiry q, double t)
        {
            if (_radio == null) return;
            foreach (var d in _radio.PadInquire(t))
            {
                if (!PadModelled(d.Model) || !InquiryPasses(d.Address, PadClass(d.Model)) || !q.Reported.Add(Key(d.Address))) continue;
                var bd = Reversed(d.Address);
                int cod = PadClass(d.Model);
                byte level = unchecked((byte)(sbyte)Math.Max(-127, Math.Min(20, d.Rssi)));
                var cls = new[] { (byte)cod, (byte)(cod >> 8), (byte)(cod >> 16) };
                if (_inquiryMode == 2)
                {
                    var name = Encoding.ASCII.GetBytes(PadName(d.Model));
                    var eir = new List<byte> { (byte)(name.Length + 1), 0x09 };
                    eir.AddRange(name);
                    eir.AddRange(new byte[] { 5, 0x03, 0x24, 0x11, 0x00, 0x12 });   // HID, PnP information
                    Event(0x2F, new byte[] { 1 }.Concat(bd).Concat(new byte[] { 1, 0 }).Concat(cls).Concat(new byte[] { 0, 0, level }).Concat(eir).Concat(Zeros(240 - eir.Count)).ToArray());
                }
                else
                {
                    Event(0x22, new byte[] { 1 }.Concat(bd).Concat(new byte[] { 1, 0 }).Concat(cls).Concat(new byte[] { 0, 0, level }).ToArray());
                }

                if (q.Max > 0 && ++q.Count >= q.Max) q.Until = t;
            }
        }

        // ---------------------------------------------------------------- the controller's SDP records

        private const uint PadHidRecord = 0x00010001, PadPnpRecord = 0x00010002;

        /// <summary>A gamepad's HID report descriptor (its basic report): four 8-bit axes, fourteen buttons, a hat, two triggers.</summary>
        private static readonly byte[] PadDescriptor =
        {
            0x05, 0x01, 0x09, 0x05, 0xA1, 0x01, 0x85, 0x01,
            0x09, 0x30, 0x09, 0x31, 0x09, 0x32, 0x09, 0x35, 0x15, 0x00, 0x26, 0xFF, 0x00, 0x75, 0x08, 0x95, 0x04, 0x81, 0x02,
            0x09, 0x39, 0x15, 0x00, 0x25, 0x07, 0x35, 0x00, 0x46, 0x3B, 0x01, 0x65, 0x14, 0x75, 0x04, 0x95, 0x01, 0x81, 0x42,
            0x65, 0x00, 0x05, 0x09, 0x19, 0x01, 0x29, 0x0E, 0x15, 0x00, 0x25, 0x01, 0x75, 0x01, 0x95, 0x0E, 0x81, 0x02,
            0x06, 0x00, 0xFF, 0x09, 0x20, 0x75, 0x06, 0x95, 0x01, 0x15, 0x00, 0x25, 0x7F, 0x81, 0x02,
            0x05, 0x01, 0x09, 0x33, 0x09, 0x34, 0x15, 0x00, 0x26, 0xFF, 0x00, 0x75, 0x08, 0x95, 0x02, 0x81, 0x02,
            0xC0,
        };

        private static byte[] DeBool(bool v) => new byte[] { 0x28, (byte)(v ? 1 : 0) };

        private static byte[] DeBytes(byte[] b) =>
            (b.Length <= 255 ? new byte[] { 0x25, (byte)b.Length } : new byte[] { 0x26, (byte)(b.Length >> 8), (byte)b.Length }).Concat(b).ToArray();

        /// <summary>
        /// An Xbox Wireless Controller's HID report descriptor on its firmware 4.8 (334 octets, the length Bluepad32 tells
        /// that firmware by): report 1 the gamepad (X, Y, Z, Rz 16-bit; brake and accelerator 10-bit; a hat 1–8 with a null
        /// state; buttons 1–15; AC Back), report 2 AC Home, report 3 the force feedback output (actuators, four magnitudes
        /// 0–100, duration, start delay, loop count), report 4 the battery strength.
        /// </summary>
        private static readonly byte[] XboxDescriptor =
        {
            0x05, 0x01, 0x09, 0x05, 0xA1, 0x01,
            0x85, 0x01,
            0x09, 0x01, 0xA1, 0x00, 0x09, 0x30, 0x09, 0x31, 0x15, 0x00, 0x27, 0xFF, 0xFF, 0x00, 0x00, 0x95, 0x02, 0x75, 0x10, 0x81, 0x02, 0xC0,
            0x09, 0x01, 0xA1, 0x00, 0x09, 0x32, 0x09, 0x35, 0x15, 0x00, 0x27, 0xFF, 0xFF, 0x00, 0x00, 0x95, 0x02, 0x75, 0x10, 0x81, 0x02, 0xC0,
            0x05, 0x02, 0x09, 0xC5, 0x15, 0x00, 0x26, 0xFF, 0x03, 0x95, 0x01, 0x75, 0x0A, 0x81, 0x02, 0x15, 0x00, 0x25, 0x00, 0x75, 0x06, 0x95, 0x01, 0x81, 0x03,
            0x05, 0x02, 0x09, 0xC4, 0x15, 0x00, 0x26, 0xFF, 0x03, 0x95, 0x01, 0x75, 0x0A, 0x81, 0x02, 0x15, 0x00, 0x25, 0x00, 0x75, 0x06, 0x95, 0x01, 0x81, 0x03,
            0x05, 0x01, 0x09, 0x39, 0x15, 0x01, 0x25, 0x08, 0x35, 0x00, 0x46, 0x3B, 0x01, 0x66, 0x14, 0x00, 0x75, 0x04, 0x95, 0x01, 0x81, 0x42,
            0x75, 0x04, 0x95, 0x01, 0x15, 0x00, 0x25, 0x00, 0x35, 0x00, 0x45, 0x00, 0x65, 0x00, 0x81, 0x03,
            0x05, 0x09, 0x19, 0x01, 0x29, 0x0F, 0x15, 0x00, 0x25, 0x01, 0x75, 0x01, 0x95, 0x0F, 0x81, 0x02, 0x15, 0x00, 0x25, 0x00, 0x75, 0x01, 0x95, 0x01, 0x81, 0x03,
            0x05, 0x0C, 0x0A, 0x24, 0x02, 0x15, 0x00, 0x25, 0x01, 0x95, 0x01, 0x75, 0x01, 0x81, 0x02, 0x15, 0x00, 0x25, 0x00, 0x75, 0x07, 0x95, 0x01, 0x81, 0x03,
            0x05, 0x0C, 0x09, 0x01, 0x85, 0x02, 0xA1, 0x01, 0x05, 0x0C, 0x0A, 0x23, 0x02, 0x15, 0x00, 0x25, 0x01, 0x95, 0x01, 0x75, 0x01, 0x81, 0x02, 0x15, 0x00, 0x25, 0x00, 0x75, 0x07, 0x95, 0x01, 0x81, 0x03, 0xC0,
            0x05, 0x0F, 0x09, 0x21, 0x85, 0x03, 0xA1, 0x02,
            0x09, 0x97, 0x15, 0x00, 0x25, 0x01, 0x75, 0x04, 0x95, 0x01, 0x91, 0x02, 0x15, 0x00, 0x25, 0x00, 0x75, 0x04, 0x95, 0x01, 0x91, 0x03,
            0x09, 0x70, 0x15, 0x00, 0x25, 0x64, 0x75, 0x08, 0x95, 0x04, 0x91, 0x02,
            0x09, 0x50, 0x66, 0x01, 0x10, 0x55, 0x0E, 0x15, 0x00, 0x26, 0xFF, 0x00, 0x75, 0x08, 0x95, 0x01, 0x91, 0x02,
            0x09, 0xA7, 0x15, 0x00, 0x26, 0xFF, 0x00, 0x75, 0x08, 0x95, 0x01, 0x91, 0x02,
            0x65, 0x00, 0x55, 0x00, 0x09, 0x7C, 0x15, 0x00, 0x26, 0xFF, 0x00, 0x75, 0x08, 0x95, 0x01, 0x91, 0x02,
            0xC0,
            0x05, 0x06, 0x09, 0x20, 0x85, 0x04, 0x15, 0x00, 0x26, 0xFF, 0x00, 0x75, 0x08, 0x95, 0x01, 0x81, 0x02,
            0xC0,
        };

        /// <summary>The controller's records: HID (its two channels, its descriptor) and PnP information (its vendor and product).</summary>
        private static List<(uint Handle, int[] Uuids, List<(int Id, byte[] Value)> Attributes)> PadRecords(int model)
        {
            var (vendor, product) = PadIds(model);
            var hid = new List<(int, byte[])>
            {
                (0x0000, DeU32(PadHidRecord)),
                (0x0001, DeSeq(DeUuid(0x1124))),
                (0x0004, DeSeq(DeSeq(DeUuid(0x0100), DeU16(HidControl)), DeSeq(DeUuid(0x0011)))),
                (0x0005, DeSeq(DeUuid(0x1002))),
                (0x0006, DeSeq(DeU16(0x656E), DeU16(0x006A), DeU16(0x0100))),
                (0x0009, DeSeq(DeSeq(DeUuid(0x1124), DeU16(0x0100)))),
                (0x000D, DeSeq(DeSeq(DeSeq(DeUuid(0x0100), DeU16(HidInterrupt)), DeSeq(DeUuid(0x0011))))),
                (0x0100, DeText(PadName(model))),
                (0x0201, DeU16(0x0111)),
                (0x0202, DeU8(0x08)),
                (0x0203, DeU8(0x00)),
                (0x0204, DeBool(true)),
                (0x0205, DeBool(true)),
                (0x0206, DeSeq(DeSeq(DeU8(0x22), DeBytes(model == Xbox ? XboxDescriptor : PadDescriptor)))),
                (0x0207, DeSeq(DeSeq(DeU16(0x0409), DeU16(0x0100)))),
                (0x020E, DeBool(false)),
            };
            var pnp = new List<(int, byte[])>
            {
                (0x0000, DeU32(PadPnpRecord)),
                (0x0001, DeSeq(DeUuid(0x1200))),
                (0x0200, DeU16(0x0103)),
                (0x0201, DeU16(vendor)),
                (0x0202, DeU16(product)),
                (0x0203, DeU16(0x0100)),
                (0x0204, DeBool(true)),
                (0x0205, DeU16(0x0002)),   // the vendor ID is USB-IF's
            };
            return new List<(uint, int[], List<(int, byte[])>)>
            {
                (PadHidRecord, new[] { 0x1124, 0x0100, 0x0011, 0x1002 }, hid),
                (PadPnpRecord, new[] { 0x1200 }, pnp),
            };
        }

        // ---------------------------------------------------------------- HID channels and reports

        /// <summary>A HID channel is open: with both, the controller takes a slot of the board and starts reporting.</summary>
        private void HidChannelUp(Link link)
        {
            var c = link.Classic!;
            var pad = c.Pad;
            if (pad == null || pad.Attached || pad.Control is not { Open: true } || pad.Interrupt is not { Open: true } || _radio == null) return;
            if (!_radio.PadAttach(c.Peer, c.KeyMade, _now))
            {
                Log?.Invoke(($"BT: {Mac(c.Peer)} kumandası için boş yuva yok", $"BT: no free controller slot for {Mac(c.Peer)}"));
                DropClassic(link, 0x13);
                return;
            }

            pad.Attached = true;
            pad.NextReport = _now + PadReportPeriod;
            if (pad.Model == Xbox && _radio.PadInput(c.Peer, _now, out _) is { } first)
                Data(link, pad.Interrupt!, new byte[] { 0xA1, 0x04, (byte)Math.Max(0, Math.Min(255, first.Battery)) });   // its battery strength
            Log?.Invoke(($"BT: {Mac(c.Peer)} kumandasının HID kanalları açıldı", $"BT: the HID channels of controller {Mac(c.Peer)} opened"));
        }

        private void HidFrame(Link link, Channel ch, byte[] q)
        {
            var c = link.Classic!;
            var pad = c.Pad;
            if (pad == null || q.Length == 0) return;
            int type = q[0] >> 4, param = q[0] & 0x0F;
            if (ch.Psm == HidInterrupt)
            {
                if (type == 0x0A && param == 0x02 && q.Length > 1) PadOutputReport(link, q);   // DATA, output
                return;
            }

            switch (type)
            {
                case 0x04:   // GET_REPORT: a feature report answers (and the controller turns to its full report), others are refused
                {
                    int reportType = param & 0x03;
                    byte id = q.Length > 1 ? q[1] : (byte)0;
                    byte[]? report = reportType == 3 ? (pad.Model == DualSense ? Ds5Feature(id, c.Peer) : Ds4Feature(id)) : reportType == 1 ? PadReport(c, pad.Extended) : null;
                    if (report == null)
                    {
                        AfterOn(link, PeerTurn, () => Data(link, ch, new byte[] { 0x02 }));   // HANDSHAKE: invalid report ID
                        break;
                    }

                    if (reportType == 3 && pad.Model == DualShock4) pad.Extended = true;   // a feature read turns a DualShock 4 to report 0x11
                    var answer = new[] { (byte)(0xA0 | reportType) }.Concat(report).ToArray();
                    AfterOn(link, PeerTurn, () => Data(link, ch, answer));
                    break;
                }
                case 0x05:   // SET_REPORT: taken (an output report as on the interrupt channel)
                    if ((param & 0x03) == 2 && q.Length > 1) PadOutputReport(link, q);
                    AfterOn(link, PeerTurn, () => Data(link, ch, new byte[] { 0x00 }));
                    break;
                case 0x06:   // GET_PROTOCOL: the report protocol
                    AfterOn(link, PeerTurn, () => Data(link, ch, new byte[] { 0xA0, 0x01 }));
                    break;
                case 0x08:   // GET_IDLE
                    AfterOn(link, PeerTurn, () => Data(link, ch, new byte[] { 0xA0, 0x00 }));
                    break;
                case 0x07: case 0x09:   // SET_PROTOCOL, SET_IDLE
                    AfterOn(link, PeerTurn, () => Data(link, ch, new byte[] { 0x00 }));
                    break;
                case 0x01:   // HID_CONTROL: a virtual cable unplug ends the link
                    if (param == 0x05) AfterOn(link, PeerTurn, () => DropClassic(link, 0x13));
                    break;
                case 0x0A:   // DATA on the control channel: an output report
                    if (param == 0x02 && q.Length > 1) PadOutputReport(link, q);
                    break;
                default:
                    AfterOn(link, PeerTurn, () => Data(link, ch, new byte[] { 0x03 }));   // HANDSHAKE: unsupported request
                    break;
            }
        }

        /// <summary>
        /// The host's output report. A DualShock 4's 0x11: its flags say whether the motors (1) and the lightbar (2) change.
        /// A DualSense's 0x31 (the first one turns it to its full report): valid flag 0's vibration bits or flag 2's
        /// vibration2 for the motors, flag 1's 0x04 for the lightbar and 0x10 for the player LEDs.
        /// </summary>
        private void PadOutputReport(Link link, byte[] q)
        {
            var c = link.Classic!;
            if (_radio == null || c.Pad == null) return;
            if (c.Pad.Model == DualShock4 && q.Length >= 12 && q[1] == 0x11)
            {
                byte flags = q[4];
                (byte, byte, byte)? light = (flags & 0x02) != 0 ? (q[9], q[10], q[11]) : null;
                (byte, byte)? motors = (flags & 0x01) != 0 ? (q[7], q[8]) : null;
                _radio.PadOutput(c.Peer, light, motors, _now);
            }
            else if (c.Pad.Model == Xbox && q.Length >= 7 && q[1] == 0x03)
            {
                // the actuators (weak 1, strong 2) and their magnitudes 0–100; a stop clears them all
                byte enable = q[2];
                byte Level(byte m) => (byte)Math.Min(255, (int)Math.Round(Math.Min(100, (int)m) * 255 / 100.0));
                byte weak = (enable & 0x01) != 0 ? Level(q[6]) : (byte)0, strong = (enable & 0x02) != 0 ? Level(q[5]) : (byte)0;
                _radio.PadOutput(c.Peer, null, (weak, strong), _now);
            }
            else if (c.Pad.Model == DualSense && q.Length >= 51 && q[1] == 0x31)
            {
                c.Pad.Extended = true;
                byte f0 = q[4], f1 = q[5], f2 = q[42];
                (byte, byte, byte)? light = (f1 & 0x04) != 0 ? (q[48], q[49], q[50]) : null;
                (byte, byte)? motors = (f0 & 0x03) != 0 || (f2 & 0x04) != 0 ? (q[6], q[7]) : null;
                byte? players = (f1 & 0x10) != 0 ? q[47] : null;
                _radio.PadOutput(c.Peer, light, motors, _now, players);
            }
        }

        private byte[]? PadReport(Bredr c, bool extended) => c.Pad!.Model switch
        {
            DualSense => Ds5Report(c, extended),
            Xbox => XboxReport(c),
            _ => Ds4Report(c, extended),
        };

        /// <summary>
        /// An Xbox Wireless Controller's report 0x01 (17 octets, firmware 4.8): X, Y, Z (right X), Rz (right Y) unsigned
        /// 16-bit about 32768, brake and accelerator 0–1023, the hat 1–8 (0: none), buttons by their usage (A 1, B 2, X 4,
        /// Y 5, LB 7, RB 8, View 11, Menu 12, Xbox 13, LS 14, RS 15), AC Back.
        /// </summary>
        private byte[]? XboxReport(Bredr c)
        {
            var s = _radio?.PadInput(c.Peer, _now, out _);
            if (s == null) return null;
            var r = new byte[17];
            r[0] = 0x01;
            void W(int at, int v)
            {
                r[at] = (byte)v;
                r[at + 1] = (byte)(v >> 8);
            }

            int Axis(int v) => Math.Max(0, Math.Min(65535, v * 64 + 32768));
            W(1, Axis(s.X));
            W(3, Axis(s.Y));
            W(5, Axis(s.RX));
            W(7, Axis(s.RY));
            W(9, Math.Max(0, Math.Min(1023, s.Brake)));
            W(11, Math.Max(0, Math.Min(1023, s.Throttle)));
            int hat = Hat(s.Dpad);
            r[13] = (byte)(hat == 8 ? 0 : hat + 1);
            int b = 0;
            void Bit(bool on, int usage)
            {
                if (on) b |= 1 << (usage - 1);
            }

            Bit((s.Buttons & 0x0001) != 0, 1);
            Bit((s.Buttons & 0x0002) != 0, 2);
            Bit((s.Buttons & 0x0004) != 0, 4);
            Bit((s.Buttons & 0x0008) != 0, 5);
            Bit((s.Buttons & 0x0010) != 0, 7);
            Bit((s.Buttons & 0x0020) != 0, 8);
            Bit((s.Misc & 0x02) != 0, 11);
            Bit((s.Misc & 0x04) != 0, 12);
            Bit((s.Misc & 0x01) != 0, 13);
            Bit((s.Buttons & 0x0100) != 0, 14);
            Bit((s.Buttons & 0x0200) != 0, 15);
            W(14, b);
            return r;
        }

        /// <summary>
        /// A DualSense's input report over Bluetooth: the basic 0x01 until the host's first output report, then the full
        /// 0x31 (78 octets: a tag, sticks, triggers, a sequence number, hat and buttons (PS, touchpad, mute), the gyroscope
        /// and accelerometer raw, a sensor timestamp, two touch points, battery, CRC-32 over 0xA1 and the report).
        /// </summary>
        private byte[]? Ds5Report(Bredr c, bool extended)
        {
            var pad = c.Pad!;
            var s = _radio?.PadInput(c.Peer, _now, out _);
            if (s == null) return null;
            byte b0 = (byte)(Hat(s.Dpad) | ((s.Buttons & 0x0004) != 0 ? 0x10 : 0) | ((s.Buttons & 0x0001) != 0 ? 0x20 : 0)
                             | ((s.Buttons & 0x0002) != 0 ? 0x40 : 0) | ((s.Buttons & 0x0008) != 0 ? 0x80 : 0));
            byte l2 = Trigger(s.Brake), r2 = Trigger(s.Throttle);
            byte b1 = (byte)(((s.Buttons & 0x0010) != 0 ? 0x01 : 0) | ((s.Buttons & 0x0020) != 0 ? 0x02 : 0)
                             | ((s.Buttons & 0x0040) != 0 || l2 > 0 ? 0x04 : 0) | ((s.Buttons & 0x0080) != 0 || r2 > 0 ? 0x08 : 0)
                             | ((s.Misc & 0x02) != 0 ? 0x10 : 0) | ((s.Misc & 0x04) != 0 ? 0x20 : 0)
                             | ((s.Buttons & 0x0100) != 0 ? 0x40 : 0) | ((s.Buttons & 0x0200) != 0 ? 0x80 : 0));
            byte b2 = (byte)(((s.Misc & 0x01) != 0 ? 0x01 : 0) | ((s.Misc & 0x08) != 0 ? 0x04 : 0));   // PS; mute (Bluepad32's capture)
            pad.Counter = (pad.Counter + 1) & 0xFF;
            if (!extended) return new byte[] { 0x01, Stick(s.X), Stick(s.Y), Stick(s.RX), Stick(s.RY), b0, b1, b2, l2, r2 };

            var r = new byte[78];
            r[0] = 0x31;
            r[2] = Stick(s.X);
            r[3] = Stick(s.Y);
            r[4] = Stick(s.RX);
            r[5] = Stick(s.RY);
            r[6] = l2;
            r[7] = r2;
            r[8] = (byte)pad.Counter;
            r[9] = b0;
            r[10] = b1;
            r[11] = b2;
            void I16(int at, int v)
            {
                short x = (short)Math.Max(short.MinValue, Math.Min(short.MaxValue, v));
                r[at] = (byte)x;
                r[at + 1] = (byte)(x >> 8);
            }

            I16(17, (int)Math.Round(s.GyroX / 64.0));
            I16(19, (int)Math.Round(s.GyroY / 64.0));
            I16(21, (int)Math.Round(s.GyroZ / 64.0));
            I16(23, s.AccelX);
            I16(25, s.AccelY);
            I16(27, s.AccelZ);
            uint stamp = (uint)Math.Round(_now * 3e6);   // 1/3 µs
            r[29] = (byte)stamp;
            r[30] = (byte)(stamp >> 8);
            r[31] = (byte)(stamp >> 16);
            r[32] = (byte)(stamp >> 24);
            int tx = (int)Math.Round(Math.Max(0, Math.Min(1, s.TouchX)) * 1919), ty = (int)Math.Round(Math.Max(0, Math.Min(1, s.TouchY)) * 1079);
            r[34] = (byte)(s.Touch ? 0x00 : 0x80);
            r[35] = (byte)tx;
            r[36] = (byte)((tx >> 8) & 0x0F | (ty & 0x0F) << 4);
            r[37] = (byte)(ty >> 4);
            r[38] = 0x80;   // no second finger
            r[54] = (byte)Math.Max(0, Math.Min(10, (int)Math.Round((s.Battery - 1) / 25.0)));
            uint crc = Crc32(new byte[] { 0xA1 }.Concat(r.Take(74)));
            r[74] = (byte)crc;
            r[75] = (byte)(crc >> 8);
            r[76] = (byte)(crc >> 16);
            r[77] = (byte)(crc >> 24);
            return r;
        }

        /// <summary>
        /// A DualSense's feature reports over Bluetooth, each with its CRC-32 (over 0xA3 and the report): 0x09 its pairing
        /// information (its address), 0x20 its firmware (build date, versions; an update version past 2.21, so Bluepad32
        /// drives its motors the newer way), 0x05 its motion calibration (per axis: bias, plus, minus; as a DualShock 4's).
        /// </summary>
        private static byte[]? Ds5Feature(byte id, byte[] address)
        {
            byte[] Sealed(byte[] r)
            {
                uint crc = Crc32(new byte[] { 0xA3 }.Concat(r.Take(r.Length - 4)));
                r[r.Length - 4] = (byte)crc;
                r[r.Length - 3] = (byte)(crc >> 8);
                r[r.Length - 2] = (byte)(crc >> 16);
                r[r.Length - 1] = (byte)(crc >> 24);
                return r;
            }

            switch (id)
            {
                case 0x09:
                {
                    var r = new byte[20];
                    r[0] = 0x09;
                    for (int i = 0; i < 6; i++) r[1 + i] = address[5 - i];   // least significant octet first
                    return Sealed(r);
                }
                case 0x20:
                {
                    var r = new byte[64];
                    r[0] = 0x20;
                    Encoding.ASCII.GetBytes("Jun 19 2023").CopyTo(r, 1);
                    Encoding.ASCII.GetBytes("14:47:34").CopyTo(r, 12);
                    r[24] = 0x15;   // hardware version
                    r[25] = 0x06;
                    r[28] = 0x52;   // firmware version
                    r[29] = 0x04;
                    r[30] = 0x00;
                    r[31] = 0x01;
                    r[44] = 0x24;   // update version 2.36
                    r[45] = 0x02;
                    return Sealed(r);
                }
                case 0x05:
                {
                    var r = new byte[41];
                    r[0] = 0x05;
                    int[] values = { 0, 0, 0, 8640, -8640, 8640, -8640, 8640, -8640, 540, 540, 8192, -8192, 8192, -8192, 8192, -8192 };
                    for (int i = 0; i < values.Length; i++)
                    {
                        r[1 + 2 * i] = (byte)values[i];
                        r[2 + 2 * i] = (byte)(values[i] >> 8);
                    }

                    return Sealed(r);
                }
                default:
                    return null;
            }
        }

        private static readonly uint[] Crc32Table = BuildCrc32();

        private static uint[] BuildCrc32()
        {
            var t = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint r = i;
                for (int k = 0; k < 8; k++) r = (r & 1) != 0 ? (r >> 1) ^ 0xEDB88320u : r >> 1;
                t[i] = r;
            }

            return t;
        }

        private static uint Crc32(IEnumerable<byte> data)
        {
            uint c = 0xFFFFFFFFu;
            foreach (byte b in data) c = Crc32Table[(c ^ b) & 0xFF] ^ (c >> 8);
            return ~c;
        }

        private static byte Stick(int v) => (byte)Math.Max(0, Math.Min(255, (int)Math.Round(v / 4.0) + 127));

        private static byte Trigger(int v) => (byte)Math.Max(0, Math.Min(255, (int)Math.Round(v / 4.0)));

        /// <summary>The hat's direction from the d-pad's bits (up 1, down 2, right 4, left 8): 0 up … 7 up-left, 8 none.</summary>
        private static int Hat(int dpad)
        {
            bool up = (dpad & 1) != 0, down = (dpad & 2) != 0, right = (dpad & 4) != 0, left = (dpad & 8) != 0;
            if (up && right) return 1;
            if (right && down) return 3;
            if (down && left) return 5;
            if (left && up) return 7;
            return up ? 0 : right ? 2 : down ? 4 : left ? 6 : 8;
        }

        /// <summary>
        /// A DualShock 4's input report from the controller's state, as it sends it over Bluetooth: the basic 0x01 (10
        /// octets) or the full 0x11 (78 octets: two header octets, sticks, hat and buttons with a 6-bit counter, triggers,
        /// a timestamp, the gyroscope and accelerometer raw (the calibration Bluepad32 reads makes them its units again),
        /// battery, one touch point, CRC-32 over 0xA1 and the report).
        /// </summary>
        private byte[]? Ds4Report(Bredr c, bool extended)
        {
            var pad = c.Pad!;
            var s = _radio?.PadInput(c.Peer, _now, out _);
            if (s == null) return null;
            byte b0 = (byte)(Hat(s.Dpad) | ((s.Buttons & 0x0004) != 0 ? 0x10 : 0) | ((s.Buttons & 0x0001) != 0 ? 0x20 : 0)
                             | ((s.Buttons & 0x0002) != 0 ? 0x40 : 0) | ((s.Buttons & 0x0008) != 0 ? 0x80 : 0));
            byte l2 = Trigger(s.Brake), r2 = Trigger(s.Throttle);
            byte b1 = (byte)(((s.Buttons & 0x0010) != 0 ? 0x01 : 0) | ((s.Buttons & 0x0020) != 0 ? 0x02 : 0)
                             | ((s.Buttons & 0x0040) != 0 || l2 > 0 ? 0x04 : 0) | ((s.Buttons & 0x0080) != 0 || r2 > 0 ? 0x08 : 0)
                             | ((s.Misc & 0x02) != 0 ? 0x10 : 0) | ((s.Misc & 0x04) != 0 ? 0x20 : 0)
                             | ((s.Buttons & 0x0100) != 0 ? 0x40 : 0) | ((s.Buttons & 0x0200) != 0 ? 0x80 : 0));
            pad.Counter = (pad.Counter + 1) & 0x3F;
            byte b2 = (byte)(((s.Misc & 0x01) != 0 ? 0x01 : 0) | ((s.Misc & 0x08) != 0 ? 0x02 : 0) | pad.Counter << 2);
            if (!extended) return new byte[] { 0x01, Stick(s.X), Stick(s.Y), Stick(s.RX), Stick(s.RY), b0, b1, b2, l2, r2 };

            var r = new byte[78];
            r[0] = 0x11;
            r[1] = 0xC0;   // HID report, the poll rate it was set to
            r[3] = Stick(s.X);
            r[4] = Stick(s.Y);
            r[5] = Stick(s.RX);
            r[6] = Stick(s.RY);
            r[7] = b0;
            r[8] = b1;
            r[9] = b2;
            r[10] = l2;
            r[11] = r2;
            pad.Stamp = (ushort)(pad.Stamp + (int)Math.Round(PadReportPeriod / 5.33e-6));
            r[12] = (byte)pad.Stamp;
            r[13] = (byte)(pad.Stamp >> 8);
            void I16(int at, int v)
            {
                short x = (short)Math.Max(short.MinValue, Math.Min(short.MaxValue, v));
                r[at] = (byte)x;
                r[at + 1] = (byte)(x >> 8);
            }

            I16(15, (int)Math.Round(s.GyroX / 64.0));
            I16(17, (int)Math.Round(s.GyroY / 64.0));
            I16(19, (int)Math.Round(s.GyroZ / 64.0));
            I16(21, s.AccelX);
            I16(23, s.AccelY);
            I16(25, s.AccelZ);
            r[32] = (byte)Math.Max(0, Math.Min(10, (int)Math.Round((s.Battery - 1) / 25.0)));
            r[35] = 1;
            r[36] = (byte)pad.Counter;
            int tx = (int)Math.Round(Math.Max(0, Math.Min(1, s.TouchX)) * 1919), ty = (int)Math.Round(Math.Max(0, Math.Min(1, s.TouchY)) * 942);
            r[37] = (byte)(s.Touch ? 0x00 : 0x80);
            r[38] = (byte)tx;
            r[39] = (byte)((tx >> 8) & 0x0F | (ty & 0x0F) << 4);
            r[40] = (byte)(ty >> 4);
            uint crc = Crc32(new byte[] { 0xA1 }.Concat(r.Take(74)));
            r[74] = (byte)crc;
            r[75] = (byte)(crc >> 8);
            r[76] = (byte)(crc >> 16);
            r[77] = (byte)(crc >> 24);
            return r;
        }

        /// <summary>
        /// A DualShock 4's feature reports: 0x02 its motion calibration (a typical one: no bias, ±8640 at ±540 °/s, ±8192
        /// per g, which Bluepad32 turns into 1024 per °/s and 8192 per g), 0xA3 its firmware's build date and versions.
        /// </summary>
        private static byte[]? Ds4Feature(byte id)
        {
            if (id == 0x02)
            {
                var r = new byte[37];
                r[0] = 0x02;
                int[] values = { 0, 0, 0, 8640, 8640, 8640, -8640, -8640, -8640, 540, 540, 8192, -8192, 8192, -8192, 8192, -8192 };
                for (int i = 0; i < values.Length; i++)
                {
                    r[1 + 2 * i] = (byte)values[i];
                    r[2 + 2 * i] = (byte)(values[i] >> 8);
                }

                return r;
            }

            if (id == 0xA3)
            {
                var r = new byte[49];
                r[0] = 0xA3;
                Encoding.ASCII.GetBytes("Sep 21 2018").CopyTo(r, 1);
                Encoding.ASCII.GetBytes("04:50:51").CopyTo(r, 17);
                r[33] = 0x01;   // hardware version
                r[34] = 0x00;
                r[41] = 0x0B;   // firmware version
                r[42] = 0x01;
                return r;
            }

            return null;
        }

        /// <summary>The reports on the interrupt channel, one per period (a late slice catches up, a long gap starts over).</summary>
        private void ServicePadReports(Link link, double t)
        {
            var c = link.Classic!;
            var pad = c.Pad;
            if (pad == null || !pad.Attached || pad.Interrupt is not { Open: true } ch || _radio == null) return;
            if (t - pad.NextReport > 0.1) pad.NextReport = t;
            while (pad.NextReport <= t)
            {
                pad.NextReport += PadReportPeriod;
                if (_radio.PadInput(c.Peer, t, out bool off) == null)
                {
                    pad.Attached = false;
                    DropClassic(link, off ? (byte)0x13 : (byte)0x08);   // switched off, or out of range for the supervision timeout
                    return;
                }

                var report = PadReport(c, pad.Extended);
                if (report == null) return;
                Data(link, ch, new byte[] { 0xA1 }.Concat(report).ToArray());   // DATA, input
            }
        }

        // ---------------------------------------------------------------- a bonded controller pages its host

        private void ServicePadCalls(double t)
        {
            if (_radio == null || (_scanEnable & 2) == 0) return;
            if (_radio.PadCalling(t) is not { } call || !PadModelled(call.Model)) return;
            string key = Key(call.Address);
            if (ClassicByPeer(call.Address) != null || _incoming.ContainsKey(key)) return;
            if (_padCalls.TryGetValue(key, out double next) && t < next) return;
            _padCalls[key] = t + PadRecall;
            var inc = new Incoming { Peer = call.Address, Spp = -1, Name = PadName(call.Model), Pin = string.Empty, Pad = call.Model };
            if (_autoAccept >= 2)
            {
                After(PageTime, () => Connected(inc, false));
                return;
            }

            _incoming[key] = inc;
            int cod = PadClass(call.Model);
            After(PageTime, () =>
            {
                if (_incoming.ContainsKey(key)) Event(0x04, Reversed(call.Address).Concat(new[] { (byte)cod, (byte)(cod >> 8), (byte)(cod >> 16), (byte)1 }).ToArray());
            });
        }

        /// <summary>
        /// The bonded controller's link is up: as a DualShock 4 reconnecting, it authenticates with the key it keeps and
        /// encrypts first (security mode 4 refuses a HID channel on an unencrypted link where both sides take SSP), then
        /// opens HID control, then interrupt.
        /// </summary>
        private void PadReconnects(Link link) =>
            PeerAuthenticates(link, () => PeerEncrypts(link, () => AfterOn(link, PeerTurn, () => PadOpensChannels(link))), bonded: true);

        private void PadOpensChannels(Link link)
        {
            var pad = link.Classic!.Pad!;
            OpenChannel(link, HidControl, control =>
            {
                pad.Control = control;
                OpenChannel(link, HidInterrupt, interrupt =>
                {
                    pad.Interrupt = interrupt;
                    HidChannelUp(link);
                }, () => Abort(link));
            }, () => Abort(link));
        }
    }
}
