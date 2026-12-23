using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Industrial;

namespace RobotTwin.CoreSim.Sandbox.Radio
{
    /// <summary>
    /// [hc05-at] What an HC-05 keeps in its flash: its name, UART, role, PIN and whom it connects to. Set with AT commands
    /// (or the part's parameters) and kept through power cuts.
    /// </summary>
    public sealed class Hc05Settings
    {
        public string Name = "HC-05";
        public int Baud = 9600;

        /// <summary>AT+UART's stop bits (0: one, 1: two) and parity (0: none, 1: odd, 2: even).</summary>
        public int StopBits, Parity;

        /// <summary>0: slave, 1: master.</summary>
        public int Role;

        public string Pin = "1234";

        /// <summary>A master's connection mode: 0 the bound address only, 1 any device.</summary>
        public int CMode = 1;

        public byte[]? Bind;

        /// <summary>The rates AT+UART takes (its datasheet's list).</summary>
        public static readonly int[] Rates = { 4800, 9600, 19200, 38400, 57600, 115200, 230400, 460800, 921600, 1382400 };

        public SerialFormat Format => new SerialFormat(8, Parity == 0 ? 0 : Parity == 1 ? 3 : 2, StopBits == 0 ? 1 : 2);

        /// <summary>AT+ORGL: the datasheet's factory values (name "H-C-2010-06-01", 38 400 baud, slave, PIN 1234, the bound address only).</summary>
        public static Hc05Settings Factory() => new Hc05Settings { Name = "H-C-2010-06-01", Baud = 38400, Role = 0, Pin = "1234", CMode = 0 };

        public Hc05Settings Clone()
        {
            var c = (Hc05Settings)MemberwiseClone();
            c.Bind = Bind == null ? null : (byte[])Bind.Clone();
            return c;
        }

        public void CopyFrom(Hc05Settings o)
        {
            Name = o.Name;
            Baud = o.Baud;
            StopBits = o.StopBits;
            Parity = o.Parity;
            Role = o.Role;
            Pin = o.Pin;
            CMode = o.CMode;
            Bind = o.Bind == null ? null : (byte[])o.Bind.Clone();
        }

        /// <summary>The settings a world object's parameters give (a missing one is its default).</summary>
        public static Hc05Settings FromParameters(IReadOnlyDictionary<string, string> p)
        {
            var s = new Hc05Settings();
            string Get(string key, string fallback) => p.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : fallback;
            int Int(string key, int fallback) => int.TryParse(Get(key, string.Empty), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;
            s.Name = Get("name", s.Name);
            s.Baud = Int("baud", s.Baud);
            var f = SerialFormat.Parse(Get("format", "8N1"));
            s.Parity = f.Parity == 3 ? 1 : f.Parity == 2 ? 2 : 0;
            s.StopBits = f.StopBits == 2 ? 1 : 0;
            s.Role = Int("role", 0) == 1 ? 1 : 0;
            s.Pin = Get("pin", s.Pin);
            s.CMode = Int("cmode", s.CMode) == 0 ? 0 : 1;
            s.Bind = ParseAddress(Get("bind", string.Empty));
            return s;
        }

        /// <summary>The parameters these settings write back into the world object.</summary>
        public IEnumerable<(string Key, string Value)> ToParameters()
        {
            yield return ("name", Name);
            yield return ("baud", Baud.ToString(CultureInfo.InvariantCulture));
            yield return ("format", Format.ToString());
            yield return ("role", Role.ToString(CultureInfo.InvariantCulture));
            yield return ("pin", Pin);
            yield return ("cmode", CMode.ToString(CultureInfo.InvariantCulture));
            yield return ("bind", Bind == null ? string.Empty : FormatAddress(Bind));
        }

        /// <summary>An address as the module prints it: NAP:UAP:LAP in hex, without leading zeros ("98d3:31:fd1234").</summary>
        public static string FormatAddress(byte[] a)
        {
            int nap = a[0] << 8 | a[1], uap = a[2], lap = a[3] << 16 | a[4] << 8 | a[5];
            return string.Format(CultureInfo.InvariantCulture, "{0:x}:{1:x}:{2:x}", nap, uap, lap);
        }

        /// <summary>"98d3,31,fd1234" (as AT+BIND and AT+LINK take it) or "98d3:31:fd1234"; null when it is not one.</summary>
        public static byte[]? ParseAddress(string text) => ParseAddress(text, out _);

        /// <summary>The same, with the datasheet's error code for a group too long (5 NAP, 6 UAP, 7 LAP; 0 otherwise).</summary>
        public static byte[]? ParseAddress(string text, out int error)
        {
            error = 0;
            var g = text.Trim().Split(',', ':');
            if (g.Length != 3) return null;
            int[] widths = { 4, 2, 6 };
            var v = new uint[3];
            for (int i = 0; i < 3; i++)
            {
                string x = g[i].Trim();
                if (x.Length > widths[i])
                {
                    error = 5 + i;
                    return null;
                }

                if (x.Length == 0 || !uint.TryParse(x, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v[i])) return null;
            }

            return new[] { (byte)(v[0] >> 8), (byte)v[0], (byte)v[1], (byte)(v[2] >> 16), (byte)(v[2] >> 8), (byte)v[2] };
        }
    }

    /// <summary>
    /// [spp] An HC-05 style Bluetooth serial module on the world's radio: its UART pins (RXD, TXD) carry the frames bit by
    /// bit (<see cref="UartLine"/>), and while a link is up what arrives on RXD goes over the air and what comes over the
    /// air goes out on TXD; STATE is high while connected. It is off below its regulator's dropout (3.6 V on VCC).
    /// <para>
    /// [hc05-at] With EN (KEY) high at power-up it starts in its AT command mode: 38 400 baud whatever its UART setting,
    /// not discoverable, answering the commands of its datasheet (each line ended with CR LF). Otherwise it starts as its
    /// settings say: a slave discoverable under its name, or a master that connects by itself to its bound address (CMODE
    /// 0) or to any slave an inquiry finds (CMODE 1), reconnecting when the link drops. Its PIN is asked in pairing.
    /// </para>
    /// </summary>
    public sealed class BtSerialModule
    {
        public BtSerialModule(Esp32RadioNode node, UartLine line, Hc05Settings settings)
        {
            Node = node;
            Line = line;
            Settings = settings;
            AtPowerUp = settings.Clone();
            Node.IsOn = () => Powered;
        }

        public BtSerialModule(Esp32RadioNode node, UartLine line, string name) : this(node, line, new Hc05Settings { Name = name })
        {
        }

        public Esp32RadioNode Node { get; }
        public UartLine Line { get; }

        /// <summary>Its flash: what AT commands changed stays here for the rest of the run (and goes back to the world after it).</summary>
        public Hc05Settings Settings { get; }

        /// <summary>[hc05-at] What its flash held as the run began: a setting that differs from it now, an AT command changed.</summary>
        public Hc05Settings AtPowerUp { get; }

        public string Name => Settings.Name;
        public DigitalPin? State { get; set; }

        /// <summary>[hc05-at] The EN (KEY) pin: high at power-up for the AT mode.</summary>
        public DigitalPin? En { get; set; }

        /// <summary>The world object it is (its settings go back into its parameters when the run ends).</summary>
        public string? ObjectId { get; set; }

        /// <summary>
        /// [radio-current] The module's draw from VCC, as its datasheets give it: about 35 mA while discoverable and waiting
        /// (inquiry and page scans, its LED blinking fast), about 8 mA once linked and idle.
        /// </summary>
        public Resistor? Load { get; set; }

        public double WaitingCurrent { get; set; } = 0.035;
        public double LinkedCurrent { get; set; } = 0.008;

        private void SetDraw(double amps)
        {
            if (Load == null) return;
            // its regulator draws the same current whatever VCC is (3.6–6 V): the load follows VCC to keep it
            double vcc = Supply?.Invoke() ?? 5.0;
            if (vcc < 1.0) vcc = 5.0;
            double r = vcc / Math.Max(1e-4, amps);
            if (Math.Abs(r - Load.Resistance) > 0.02 * Load.Resistance) Load.Resistance = r;
        }

        /// <summary>VCC − GND as the module's sense pin reads it (null: always powered).</summary>
        public Func<double>? Supply { get; set; }

        public bool Powered => Supply == null || Supply() >= 3.6;

        /// <summary>The open link, 0 when none.</summary>
        public int Connection { get; private set; }

        /// <summary>[hc05-at] In the AT command mode (EN was high at power-up).</summary>
        public bool AtMode { get; private set; }

        /// <summary>The AT mode's fixed rate.</summary>
        public const int AtBaud = 38400;

        private bool _on, _sppStarted, _initialised, _resetting;
        private readonly StringBuilder _command = new StringBuilder();
        private double _inquiryFrom = double.NaN;
        private int _inquiryMax = 1, _inquiryUnits = 48;   // AT+INQM's: devices, × 1.28 s
        private readonly List<Esp32RadioNode> _reported = new List<Esp32RadioNode>();
        private byte[]? _linking;

        public void Step(RadioMedium m, double now)
        {
            if (!Powered)
            {
                if (_on) m.SppEnd(Node, now);
                _on = _sppStarted = false;
                Connection = 0;
                AtMode = false;
                Line.Receive(now);   // what reaches an unpowered RXD is lost
                if (State != null) State.Mode = PinMode.Input;
                if (Line.Tx != null) Line.Tx.Mode = PinMode.Input;
                return;
            }

            if (!_on) Boot(m, now);
            while (m.SppPoll(Node, now) is { } ev)
            {
                if (ev.Kind == SppEvent.Opened && Connection == 0) Connection = ev.Connection;
                else if (ev.Kind == SppEvent.Closed && ev.Connection == Connection) Connection = 0;
            }

            // the wire is known only as far as the circuit has run: frames are taken up to its time, and what goes out
            // starts no earlier than it (the radio's clock and the circuit's can be a step apart)
            double circuit = Line.Rx is { } rx && !double.IsNaN(rx.Time) ? Math.Min(now, rx.Time) : now;
            double outAt = Line.Tx is { } tx && !double.IsNaN(tx.Time) ? Math.Max(now, tx.Time) : now;
            var got = Line.Receive(circuit);
            if (AtMode && Connection == 0)
            {
                foreach (var g in got) Command(m, g.Value, now, outAt);
                AtProgress(m, now, outAt);
            }
            else
            {
                // a broken frame's byte is still sent, as a module's UART passes on what it latched
                if (Connection > 0 && got.Count > 0) m.SppWrite(Node, Connection, got.Select(g => g.Value).ToArray(), now);
                if (Connection == 0 && _sppStarted && Settings.Role == 1 && (Settings.CMode == 1 || Settings.Bind != null))
                {
                    // a master pages its bound address (or inquires for any slave) until a link is up, and again when it drops
                    int id = m.SppConnect(Node, null, Settings.CMode == 0 ? Settings.Bind : null, now, any: Settings.CMode == 1);
                    if (id > 0) Connection = id;
                }
            }

            if (Connection > 0)
            {
                var data = m.SppRead(Node, Connection, 4096, now);
                if (data == null) Connection = 0;
                else if (data.Length > 0) Line.Send(data, outAt);
            }

            if (State != null) State.Mode = Connection > 0 ? PinMode.OutputHigh : PinMode.OutputLow;
            SetDraw(Connection > 0 ? LinkedCurrent : WaitingCurrent);
            if (_resetting)
            {
                // AT+RESET: it answered, then starts again (and looks at EN again)
                _resetting = false;
                if (Connection > 0) m.SppDisconnect(Node, Connection, now);
                m.SppEnd(Node, now);
                Connection = 0;
                _on = _sppStarted = false;
            }
        }

        private void Boot(RadioMedium m, double now)
        {
            _on = true;
            _initialised = false;
            _command.Clear();
            _inquiryFrom = double.NaN;
            _linking = null;
            AtMode = En?.DigitalValue == true;
            Line.Baud = AtMode ? AtBaud : Settings.Baud;
            Line.Format = AtMode ? new SerialFormat(8, 0, 1) : Settings.Format;
            if (Line.Tx != null) Line.Tx.Mode = PinMode.OutputHigh;   // an idle line is high
            Node.SppPin = Settings.Pin;
            if (AtMode)
            {
                _sppStarted = false;
                m.Note(Node, now, ($"{Node.Name}: AT komut kipi ({AtBaud} baud)", $"{Node.Name}: AT command mode ({AtBaud} baud)"));
            }
            else
            {
                m.SppBegin(Node, Settings.Role == 1, Settings.Name, now);
                _sppStarted = true;
            }
        }

        // ------------------------------------------------------------------ [hc05-at] the AT commands

        private void Command(RadioMedium m, byte b, double now, double at)
        {
            if (b == (byte)'\n')
            {
                string line = _command.ToString();
                _command.Clear();
                if (!line.EndsWith("\r", StringComparison.Ordinal)) return;   // it acts on a line ended with CR LF only
                Reply(Answer(m, line.Substring(0, line.Length - 1).Trim(), now), at);
                return;
            }

            if (_command.Length < 256) _command.Append((char)b);
        }

        private void Reply(string? text, double at)
        {
            if (!string.IsNullOrEmpty(text)) Line.Send(Encoding.ASCII.GetBytes(text), at);
        }

        private const string Ok = "OK\r\n";

        private static string Error(int code) => string.Format(CultureInfo.InvariantCulture, "ERROR:({0:X})\r\n", code);

        private static string Value(string key, string value) => "+" + key + ":" + value + "\r\n" + Ok;

        /// <summary>The answer to one command line (null: it answers later, an inquiry or a link).</summary>
        private string? Answer(RadioMedium m, string line, double now)
        {
            if (line.Equals("AT", StringComparison.OrdinalIgnoreCase)) return Ok;
            if (!line.StartsWith("AT+", StringComparison.OrdinalIgnoreCase)) return Error(0);
            string body = line.Substring(3);
            int eq = body.IndexOf('=');
            string key = (eq >= 0 ? body.Substring(0, eq) : body).Trim().ToUpperInvariant();
            string? arg = eq >= 0 ? body.Substring(eq + 1).Trim() : null;
            bool ask = key.EndsWith("?", StringComparison.Ordinal);
            if (ask) key = key.Substring(0, key.Length - 1);
            var s = Settings;
            switch (key)
            {
                case "RESET" when !ask && arg == null:
                    _resetting = true;
                    return Ok;
                case "VERSION" when ask:
                    return Value("VERSION", "2.0-20100601");
                case "ORGL" when !ask && arg == null:
                    s.CopyFrom(Hc05Settings.Factory());
                    return Ok;
                case "ADDR" when ask:
                    return Value("ADDR", Hc05Settings.FormatAddress(Node.BluetoothMac));
                case "NAME" when ask:
                    return Value("NAME", s.Name);
                case "NAME" when arg != null:
                    if (arg.Length == 0) return Error(4);
                    if (arg.Length > 32) return Error(3);
                    s.Name = arg;
                    return Ok;
                case "ROLE" when ask:
                    return Value("ROLE", s.Role.ToString(CultureInfo.InvariantCulture));
                case "ROLE" when arg != null:
                    if (arg != "0" && arg != "1") return Error(0x11);
                    s.Role = arg == "1" ? 1 : 0;
                    return Ok;
                case "PSWD" when ask:
                    return Value("PSWD", s.Pin);
                case "PSWD" when arg != null:
                    string pin = arg.Trim('"');
                    if (pin.Length == 0) return Error(0xF);
                    if (pin.Length > 16) return Error(0x10);
                    s.Pin = pin;
                    return Ok;
                case "UART" when ask:
                    return Value("UART", string.Format(CultureInfo.InvariantCulture, "{0},{1},{2}", s.Baud, s.StopBits, s.Parity));
                case "UART" when arg != null:
                {
                    var p = arg.Split(',');
                    if (p.Length != 3) return Error(0);
                    if (!int.TryParse(p[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int baud) || Array.IndexOf(Hc05Settings.Rates, baud) < 0) return Error(0x12);
                    if (p[1].Trim() != "0" && p[1].Trim() != "1") return Error(0x13);
                    if (p[2].Trim() != "0" && p[2].Trim() != "1" && p[2].Trim() != "2") return Error(0x14);
                    s.Baud = baud;
                    s.StopBits = p[1].Trim()[0] - '0';
                    s.Parity = p[2].Trim()[0] - '0';
                    return Ok;   // the new rate holds from the next start in data mode (the AT mode stays at 38 400)
                }

                case "CMODE" when ask:
                    return Value("CMODE", s.CMode.ToString(CultureInfo.InvariantCulture));
                case "CMODE" when arg != null:
                    if (arg != "0" && arg != "1") return Error(0);
                    s.CMode = arg == "1" ? 1 : 0;
                    return Ok;
                case "BIND" when ask:
                    return Value("BIND", s.Bind == null ? "0:0:0" : Hc05Settings.FormatAddress(s.Bind));
                case "BIND" when arg != null:
                {
                    var a = Hc05Settings.ParseAddress(arg, out int error);
                    if (a == null) return Error(error);
                    s.Bind = a;
                    return Ok;
                }

                case "STATE" when ask:
                    return Value("STATE", !double.IsNaN(_inquiryFrom) ? "INQUIRING" : _linking != null ? "CONNECTING" : _initialised ? "READY" : "INITIALIZED");
                case "INIT" when !ask && arg == null:
                    if (_initialised) return Error(0x17);
                    _initialised = true;
                    return Ok;
                case "INQM" when ask:
                    return Value("INQM", string.Format(CultureInfo.InvariantCulture, "1,{0},{1}", _inquiryMax, _inquiryUnits));
                case "INQM" when arg != null:
                {
                    var p = arg.Split(',');
                    if (p.Length != 3 || !int.TryParse(p[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int max)
                        || !int.TryParse(p[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int units)) return Error(0x18);
                    if (units < 1 || units > 48) return Error(0x19);
                    _inquiryMax = Math.Max(1, max);
                    _inquiryUnits = units;
                    return Ok;
                }

                case "INQ" when !ask && arg == null:
                    if (!_initialised) return Error(0x16);
                    // it inquires as a master would: the slaves it finds come as +INQ lines, then OK
                    m.SppBegin(Node, true, s.Name, now);
                    _inquiryFrom = now;
                    _reported.Clear();
                    return null;
                case "INQC" when !ask && arg == null:
                    _inquiryFrom = double.NaN;
                    return Ok;
                case "LINK" when arg != null:
                {
                    if (!_initialised) return Error(0x16);
                    var a = Hc05Settings.ParseAddress(arg, out int error);
                    if (a == null) return Error(error);
                    m.SppBegin(Node, true, s.Name, now);
                    _linking = a;
                    return null;
                }

                default:
                    return Error(0);
            }
        }

        /// <summary>An inquiry's or a link's answer, when it is due.</summary>
        private void AtProgress(RadioMedium m, double now, double at)
        {
            if (!double.IsNaN(_inquiryFrom) && now - _inquiryFrom >= RadioMedium.SppInquiry)
            {
                var sb = new StringBuilder();
                foreach (var (node, rssi) in m.SppInquire(Node, now))
                {
                    if (_reported.Count >= _inquiryMax || _reported.Contains(node)) continue;
                    _reported.Add(node);
                    sb.Append(string.Format(CultureInfo.InvariantCulture, "+INQ:{0},1F00,{1:X4}\r\n", Hc05Settings.FormatAddress(node.BluetoothMac), (ushort)(short)Math.Round(rssi)));
                }

                bool done = _reported.Count >= _inquiryMax || now - _inquiryFrom >= _inquiryUnits * RadioMedium.SppInquiry;
                if (done)
                {
                    sb.Append(Ok);
                    _inquiryFrom = double.NaN;
                    m.SppEnd(Node, now);
                }

                Reply(sb.ToString(), at);
            }

            if (_linking != null)
            {
                int id = m.SppConnect(Node, null, _linking, now);
                if (id == -2) return;
                _linking = null;
                if (id > 0)
                {
                    Connection = id;
                    AtMode = false;   // linked: what comes on RXD now goes over the air
                    Reply(Ok, at);
                }
                else
                {
                    m.SppEnd(Node, now);
                    Reply("FAIL\r\n", at);
                }
            }
        }
    }
}
