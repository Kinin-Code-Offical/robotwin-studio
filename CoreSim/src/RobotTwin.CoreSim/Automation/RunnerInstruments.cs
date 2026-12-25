using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Instruments;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [alet-api] The bench instruments a client puts on a running circuit, as a hand does in the app: a four-channel oscilloscope
    /// with its probes and a multimeter with its leads. They load the circuit as the real ones do, are read at the solver's own steps,
    /// stay on through a reset, and are asked for in the words of scope.set and meter.set: what was asked is kept as it was
    /// said, so an edited world has them put on again by the same call.
    /// </summary>
    public sealed class RunnerInstruments
    {
        public const int Channels = 4;
        public const string MeterId = "~DMM";

        private readonly Probe?[] _probes = new Probe?[Channels];
        private AnalogSimulator? _sim;
        private double _nextLook;

        public Oscilloscope Scope { get; private set; } = new Oscilloscope(Channels);
        public Multimeter? Meter { get; private set; }

        /// <summary>What scope.set and meter.set have asked for up to now; null: the instrument is not on the bench.</summary>
        public JsonObject? ScopeAsked { get; private set; }
        public JsonObject? MeterAsked { get; private set; }

        /// <summary>A probe on a net (or between two) or round a part's lead: its samples at every step the solver accepts there.</summary>
        private sealed class Probe : ISignalSink
        {
            public string? Net, Reference, Part;
            public double Attenuation;
            public bool Loads;
            public int Node, ReferenceNode;
            public AnalogDevice? Device;
            public ScopeProbeLoad? Load;
            public AnalogSimulator Sim = null!;
            public readonly SampleBuffer Buffer = new SampleBuffer();
            private double _current;
            private int _rank;

            // what a part calls the current through it, the likeliest first
            private static readonly string[] Keys = { "I", "IC", "ID", "IOUT", "IIN", "ICOIL", "IA", "IPH", "IRMS" };

            public void Sample(double t)
            {
                double v = Device != null ? Current(Device) : Sim.NodeVoltage(Node) - Sim.NodeVoltage(ReferenceNode);
                if (!double.IsNaN(v)) Buffer.Add(t, v);
            }

            private double Current(AnalogDevice d)
            {
                _rank = int.MaxValue;
                _current = double.NaN;
                d.Report(this);
                return _current;
            }

            public void Write(string deviceId, string key, double value)
            {
                int at = Array.IndexOf(Keys, key);
                if (at < 0 || at >= _rank) return;
                (_rank, _current) = (at, value);
            }

            /// <summary>The first of a part's devices that tells a current.</summary>
            public static AnalogDevice? WithCurrent(IEnumerable<AnalogDevice> devices)
            {
                var one = new Probe();
                foreach (var d in devices)
                {
                    one.Current(d);
                    if (one._rank != int.MaxValue) return d;
                }

                return null;
            }

            public bool Same(Wire w) => Net == w.Net && Reference == w.Reference && Part == w.Part && Loads == w.Loads && Attenuation.Equals(w.Attenuation);
        }

        /// <summary>One channel as it was asked for, its names found in the circuit.</summary>
        private sealed class Wire
        {
            public string? Net, Reference, Part, Label;
            public double Attenuation = 10;
            public double? Scale, Position;
            public ScopeCoupling Coupling;
            public bool Loads, Bandwidth, Invert;
            public int Node, ReferenceNode;
            public AnalogDevice? Device;
        }

        // ================================================================ the oscilloscope

        private bool _autoTime = true, _autoLevel = true;
        private readonly bool[] _autoScale = new bool[Channels], _autoPosition = new bool[Channels];

        private static readonly string[] Couplings = { "dc", "ac", "gnd" }, Slopes = { "rising", "falling" }, Modes = { "auto", "normal" },
            Functions = { "add", "subtract", "multiply", "integrate", "differentiate", "fft" }, Protocols = { "uart", "i2c", "spi" }, Parities = { "none", "even", "odd" };

        /// <summary>scope.set: what is given changes, the rest stays. Everything is checked before anything is touched.</summary>
        public void SetScope(JsonObject given, SimRunner r)
        {
            if (J.Bool(given, "off", false))
            {
                if (given.Count > 1) throw ApiException.BadParam("off", "takes the oscilloscope away: send it alone");
                TakeScopeOff();
                return;
            }

            var asked = Merge(given);
            bool keep = J.Bool(given, "keep", false);
            string? acquire = J.Str(given, "acquire") is { } a ? Word(given, "acquire", new[] { "run", "stop", "single" }, a) : null;
            var wires = Wires(asked, r);
            double? time = J.Num(asked, "seconds_per_div", Oscilloscope.MinSecondsPerDiv, Oscilloscope.MaxSecondsPerDiv);
            double delay = J.Num(asked, "delay", -500, 500) ?? 0;
            int record = J.Int(asked, "record", 1000, 1_000_000) ?? 10_000;
            double? mask = J.Num(asked, "mask", 0.01, 8);
            bool noise = J.Bool(asked, "noise", true);

            var trigger = Inside(asked, "trigger");
            int source = Channel(trigger, "channel", FirstOf(wires), "trigger.");
            string slope = Word(trigger, "slope", Slopes, "rising"), mode = Word(trigger, "mode", Modes, "auto");
            double? level = J.Num(trigger, "level", -1e6, 1e6);
            double holdoff = J.Num(trigger, "holdoff", 0, 100) ?? 0;

            var math = Inside(asked, "math");
            var function = math == null ? ScopeMathFunction.Off : Function(Word(math, "function", Functions, null));
            int ma = Channel(math, "a", 0, "math."), mb = Channel(math, "b", 1, "math.");
            int zoom = J.Int(math, "zoom", 1, 1000) ?? 0;

            var decode = Inside(asked, "decode");
            string protocol = decode == null ? string.Empty : Word(decode, "protocol", Protocols, null);
            int da = 0, db = 1, dc = -1, spi = 0;
            double baud = 9600;
            string parity = "none";
            switch (protocol)
            {
                case "uart":
                    da = Channel(decode, "channel", 0, "decode.");
                    baud = J.Num(decode, "baud", 1, 1e8) ?? 9600;
                    parity = Word(decode, "parity", Parities, "none");
                    break;
                case "i2c":
                    da = Channel(decode, "scl", 0, "decode.");
                    db = Channel(decode, "sda", 1, "decode.");
                    break;
                case "spi":
                    da = Channel(decode, "sck", 0, "decode.");
                    db = Channel(decode, "data", 1, "decode.");
                    dc = J.Has(decode, "cs") ? Channel(decode, "cs", 2, "decode.") : -1;
                    spi = J.Int(decode, "spi_mode", 0, 3) ?? 0;
                    break;
            }

            // ---- nothing is refused from here on
            var sim = Bench(r);
            double now = r.Time;
            for (int i = 0; i < Channels; i++) Put(sim, i, wires[i], now);
            Scope.Delay = delay;
            Scope.RecordLength = record;
            Scope.NoiseEnabled = noise;
            Scope.MaskDivisions = mask ?? 0;
            _autoTime = time == null;
            if (time != null) Scope.SecondsPerDiv = time.Value;
            Scope.TriggerSource = source;
            Scope.TriggerSlope = slope == "falling" ? TriggerSlope.Falling : TriggerSlope.Rising;
            _autoLevel = level == null;
            if (level != null) Scope.TriggerLevel = level.Value;
            Scope.Holdoff = holdoff;
            Scope.MathFunction = function;
            Scope.MathSourceA = ma;
            Scope.MathSourceB = mb;
            Scope.MathAutoScale = function != ScopeMathFunction.Off;
            Scope.FftZoom = Math.Max(1, zoom);
            _zoom = zoom;
            Scope.DecodeProtocol = protocol.ToUpperInvariant();
            (Scope.DecodeA, Scope.DecodeB, Scope.DecodeC) = (da, db, dc);
            (Scope.DecodeBaud, Scope.DecodeParity, Scope.DecodeSpiMode) = (baud, parity, spi);

            bool waiting = Scope.Running && Scope.TriggerMode == TriggerMode.Single;
            if (acquire == "single" || (acquire == null && waiting))
            {
                Scope.Arm(now);
            }
            else if (acquire == "stop")
            {
                Read(now);   // the screen as it is, then held
                Scope.Stop();
            }
            else if (acquire == "run" || Scope.Running)
            {
                Scope.TriggerMode = mode == "normal" ? TriggerMode.Normal : TriggerMode.Auto;
                Scope.Run();
                Scope.ResetTriggerScan();   // the memory is looked through again with the new settings
            }

            _nextLook = 0;
            if (keep)
            {
                Read(now);
                Scope.KeepReference();
            }
            else if (given.ContainsKey("keep"))
            {
                Scope.Reference = null;
            }

            if (acquire != null) asked["acquire"] = acquire;
            ScopeAsked = asked;
        }

        private int _zoom;

        private static int FirstOf(Wire?[] wires)
        {
            int first = Array.FindIndex(wires, w => w != null);
            return first < 0 ? 0 : first;
        }

        private static ScopeMathFunction Function(string name) => name switch
        {
            "add" => ScopeMathFunction.Add,
            "subtract" => ScopeMathFunction.Subtract,
            "multiply" => ScopeMathFunction.Multiply,
            "integrate" => ScopeMathFunction.Integrate,
            "differentiate" => ScopeMathFunction.Differentiate,
            _ => ScopeMathFunction.Fft
        };

        /// <summary>One of a few words, its default when it is left out; without a default it must be given.</summary>
        private static string Word(JsonObject? p, string name, string[] words, string? fallback)
        {
            string? given = J.Str(p, name) ?? fallback;
            if (given == null) throw ApiException.BadParam(name, "required: one of " + string.Join(" | ", words));
            return words.FirstOrDefault(w => string.Equals(w, given, StringComparison.OrdinalIgnoreCase)) ?? throw ApiException.BadParam(name, "one of " + string.Join(" | ", words));
        }

        private static JsonObject? Inside(JsonObject p, string name) =>
            !J.Has(p, name) ? null : J.Get(p, name) as JsonObject ?? throw ApiException.BadParam(name, "expected an object");

        /// <summary>A channel by its number on the front panel (1 … 4), as an index.</summary>
        private static int Channel(JsonObject? p, string name, int fallback, string within)
        {
            if (!(J.Int(p, name) is { } n)) return fallback;
            if (n < 1 || n > Channels) throw ApiException.BadParam(within + name, "a channel, 1 … " + Channels.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return n - 1;
        }

        /// <summary>What was asked for before with what is given now over it: a null puts a setting back to its own choice.</summary>
        private JsonObject Merge(JsonObject given)
        {
            var all = (JsonObject)(ScopeAsked?.DeepClone() ?? new JsonObject());
            foreach (var kv in given)
            {
                switch (kv.Key)
                {
                    case "off":
                    case "acquire":
                    case "keep":
                        break;   // done once, not a setting
                    case "channels":
                        MergeChannels(all, kv.Value as JsonArray ?? throw ApiException.BadParam("channels", "expected a list of channels"));
                        break;
                    case "trigger" when kv.Value is JsonObject changes:
                    {
                        var into = J.Get(all, "trigger") as JsonObject;
                        if (into == null) all["trigger"] = into = new JsonObject();
                        Over(into, changes);
                        break;
                    }

                    default:
                        if (kv.Value == null) all.Remove(kv.Key);
                        else all[kv.Key] = kv.Value.DeepClone();
                        break;
                }
            }

            return all;
        }

        private static void Over(JsonObject into, JsonObject changes)
        {
            foreach (var kv in changes)
                if (kv.Value == null) into.Remove(kv.Key);
                else into[kv.Key] = kv.Value.DeepClone();
        }

        private static void MergeChannels(JsonObject all, JsonArray list)
        {
            var now = new JsonObject?[Channels];
            foreach (var one in (J.Get(all, "channels") as JsonArray ?? new JsonArray()).OfType<JsonObject>()) now[J.Int(one, "channel", 1) - 1] = (JsonObject)one.DeepClone();
            var said = new HashSet<int>();
            for (int i = 0; i < list.Count; i++)
            {
                string at = "channels[" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + "]";
                var one = list[i] as JsonObject ?? throw ApiException.BadParam(at, "expected a channel (an object)");
                int n = Channel(one, "channel", i, at + ".");
                if (n >= Channels) throw ApiException.BadParam("channels", "an oscilloscope has four");
                if (!said.Add(n)) throw ApiException.BadParam(at + ".channel", "channel " + (n + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + " is given twice");
                if (J.Bool(one, "off", false))
                {
                    now[n] = null;
                    continue;
                }

                var kept = now[n] ?? new JsonObject();
                if (J.Has(one, "net") && J.Has(one, "part")) throw ApiException.BadParam(at, "'net' (its voltage) or 'part' (its current), not both");
                if (J.Has(one, "net")) kept.Remove("part");
                if (J.Has(one, "part"))
                {
                    if (J.Has(one, "reference")) throw ApiException.BadParam(at + ".reference", "goes with 'net': a current has none");
                    kept.Remove("net");
                    kept.Remove("reference");
                }

                Over(kept, one);
                kept.Remove("off");
                if (!J.Has(kept, "net") && !J.Has(kept, "part")) throw ApiException.BadParam(at, "'net' or 'part': where the probe goes");
                kept["channel"] = n + 1;
                now[n] = kept;
            }

            all["channels"] = new JsonArray(now.Where(x => x != null).Select(x => (JsonNode)x!).ToArray());
        }

        /// <summary>The channels asked for, their nets and parts found in the circuit; an unknown one is refused with those there are.</summary>
        private static Wire?[] Wires(JsonObject asked, SimRunner r)
        {
            var wires = new Wire?[Channels];
            bool loads = J.Bool(asked, "probe_load", true);
            foreach (var one in (J.Get(asked, "channels") as JsonArray ?? new JsonArray()).OfType<JsonObject>())
            {
                var w = new Wire
                {
                    Net = J.Str(one, "net"), Reference = J.Str(one, "reference"), Part = J.Str(one, "part"), Label = J.Str(one, "label"), Loads = loads,
                    Bandwidth = J.Bool(one, "bandwidth_limit", false), Invert = J.Bool(one, "invert", false),
                    Coupling = (ScopeCoupling)Array.IndexOf(Couplings, Word(one, "coupling", Couplings, "dc"))
                };
                double probe = J.Num(one, "probe") ?? 10;
                if (probe != 1 && probe != 10) throw ApiException.BadParam("probe", "1 | 10 (a 1× or a 10× probe)");
                w.Attenuation = w.Part != null ? 1 : probe;
                double most = w.Part != null ? 10 : 10 * probe, least = w.Part != null ? 1e-3 : 1e-3 * probe;
                w.Scale = J.Num(one, "scale", least, most);
                w.Position = J.Num(one, "position", -8, 8);
                if (w.Part != null) w.Device = Carrying(r, w.Part);
                else
                {
                    w.Node = r.NodeIndex(w.Net!);
                    w.ReferenceNode = w.Reference == null ? 0 : r.NodeIndex(w.Reference);
                }

                wires[J.Int(one, "channel", 1) - 1] = w;
            }

            return wires;
        }

        /// <summary>The device whose current a probe round a part's lead reads: the part's first that tells one, or the one named ("U1.REG5V").</summary>
        private static AnalogDevice Carrying(SimRunner r, string part)
        {
            var compiled = r.Compiled ?? throw new ApiException(ApiException.NotLoaded, "Nothing is loaded");
            IEnumerable<AnalogDevice> devices = compiled.DevicesOf(r.PartRef(part));
            if (!devices.Any() && compiled.Circuit.Find(part) is { } named) devices = new[] { named };
            if (!devices.Any()) throw ApiException.Missing("part", part, compiled.DevicesByPart.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase));
            return Probe.WithCurrent(devices)
                ?? throw ApiException.BadParam("part", "'" + part + "' tells no current of its own: probe the voltage across a resistor in its lead ('net' and 'reference')");
        }

        private AnalogSimulator Bench(SimRunner r)
        {
            var sim = r.Simulator ?? throw new ApiException(ApiException.NotLoaded, "Nothing is loaded");
            if (ReferenceEquals(sim, _sim)) return sim;
            // another run: the probes and leads that were on the last one went with it
            Array.Clear(_probes, 0, Channels);
            foreach (var ch in Scope.Channels) ch.Source = null;
            Scope.ResetAcquisition();
            Meter = null;
            _nextLook = 0;
            return _sim = sim;
        }

        private void Put(AnalogSimulator sim, int i, Wire? w, double now)
        {
            var ch = Scope.Channels[i];
            var probe = _probes[i];
            if (probe != null && (w == null || !probe.Same(w)))
            {
                sim.StopObserving(probe.Sample);
                if (probe.Load != null) sim.Detach(probe.Load);
                _probes[i] = probe = null;
                ch.Source = null;
            }

            if (w == null) return;
            if (probe == null)
            {
                probe = new Probe
                {
                    Net = w.Net, Reference = w.Reference, Part = w.Part, Attenuation = w.Attenuation, Loads = w.Loads,
                    Node = w.Node, ReferenceNode = w.ReferenceNode, Device = w.Device, Sim = sim
                };
                if (w.Device != null)
                {
                    sim.Observe(w.Device, probe.Sample);
                }
                else
                {
                    if (w.Node != w.ReferenceNode)
                    {
                        // without its load the probe still joins its two nets: their steps are then the same ones
                        probe.Load = new ScopeProbeLoad("~" + ch.Name) { Node = w.Node, Reference = w.ReferenceNode };
                        probe.Load.SetProbe(w.Attenuation);
                        if (!w.Loads) (probe.Load.Resistance, probe.Load.Capacitance) = (1e12, 0);
                        sim.Attach(probe.Load, w.Node > 0 ? w.Node : w.ReferenceNode);
                    }

                    sim.Observe(new[] { w.Node, w.ReferenceNode }, probe.Sample);
                }

                _probes[i] = probe;
                probe.Sample(now);
                ch.Source = probe.Buffer;
            }

            ch.Unit = w.Part != null ? "A" : "V";
            ch.ProbeAttenuation = w.Attenuation;
            ch.Label = w.Part ?? (w.Reference == null ? w.Net! : w.Net + " − " + w.Reference);
            ch.Title = w.Label ?? ch.Label;
            ch.Coupling = w.Coupling;
            ch.BandwidthLimit = w.Bandwidth;
            ch.Invert = w.Invert;
            _autoScale[i] = w.Scale == null;
            _autoPosition[i] = w.Position == null;
            if (w.Scale != null) ch.Scale = w.Scale.Value;
            if (w.Position != null) ch.Position = w.Position.Value;
        }

        private void TakeScopeOff()
        {
            if (_sim != null)
                for (int i = 0; i < Channels; i++) Put(_sim, i, null, 0);
            Scope = new Oscilloscope(Channels);
            ScopeAsked = null;
        }

        /// <summary>
        /// After every slice: an oscilloscope that waits for its trigger looks for it as the run goes on, as the real one does. One
        /// that runs free is read when it is asked.
        /// </summary>
        internal void Look(double now)
        {
            if (ScopeAsked == null || !Scope.Running || Scope.TriggerMode == TriggerMode.Auto) return;
            if (Scope.TriggerMode == TriggerMode.Normal)
            {
                if (now < _nextLook) return;
                _nextLook = now + Math.Max(Math.Max(0.01, Oscilloscope.HorizontalDivisions * Scope.SecondsPerDiv), 1e-6 * Scope.RecordLength);
            }

            Read(now);
        }

        /// <summary>The screen at <paramref name="now"/>, with what was left to the oscilloscope set for the signal; null while it waits for its first trigger.</summary>
        public ScopeFrame? Read(double now)
        {
            if (Scope.Running)
            {
                var source = Scope.Channels[Scope.TriggerSource];
                if (_autoTime && Scope.TriggerMode == TriggerMode.Auto && (source.Source != null ? source : Scope.Channels.FirstOrDefault(c => c.Source != null)) is { } shown)
                    Scope.SecondsPerDiv = Oscilloscope.SuggestSecondsPerDiv(shown, now);
                double window = Math.Max(0.05, Oscilloscope.HorizontalDivisions * Scope.SecondsPerDiv);
                foreach (var ch in Scope.Channels)
                {
                    if (!_autoScale[ch.Index] && !_autoPosition[ch.Index]) continue;
                    double scale = ch.Scale, position = ch.Position;
                    Scope.AutoScaleChannel(ch, now, false);
                    if (!_autoScale[ch.Index])
                    {
                        if (Oscilloscope.Swing(ch, now, window) is { } own) ch.Position = Math.Max(-3.5, Math.Min(3.5, -0.5 * (own.Min + own.Max) / scale));
                        ch.Scale = scale;
                    }

                    if (!_autoPosition[ch.Index]) ch.Position = position;
                    else if (Math.Abs(ch.Position) < 1e-6) ch.Position = 0;   // a swing about nought to the last bits
                }

                if (_autoLevel && Oscilloscope.Swing(source, now, window) is { } swing)
                {
                    double level = 0.5 * (swing.Min + swing.Max);
                    Scope.TriggerLevel = Math.Abs(level) < 1e-6 * source.Scale ? 0 : level;
                }

                if (Scope.MathFunction != ScopeMathFunction.Off)
                {
                    Scope.MathAutoScale = true;
                    if (_zoom > 0) Scope.FftZoom = _zoom;
                }
            }

            return Scope.Acquire(now);
        }

        /// <summary>Since when a channel's memory holds its signal (s); NaN without one.</summary>
        internal double RecordedFrom(int channel) => _probes[channel]?.Buffer.FirstTime ?? double.NaN;

        // ================================================================ the multimeter

        private static readonly string[] MeterModes = Enum.GetValues(typeof(MultimeterMode)).Cast<MultimeterMode>().Select(MultimeterSpec.ModeKey).ToArray(), Jacks = { "v", "ma", "a" };

        /// <summary>meter.set: the leads, the function and the range; what is not given stays.</summary>
        public void SetMeter(JsonObject given, SimRunner r)
        {
            if (J.Bool(given, "off", false))
            {
                if (given.Count > 1) throw ApiException.BadParam("off", "takes the multimeter away: send it alone");
                if (Meter != null) _sim?.Detach(Meter);
                (Meter, MeterAsked) = (null, null);
                return;
            }

            var asked = (JsonObject)(MeterAsked?.DeepClone() ?? new JsonObject());
            Over(asked, given);
            asked.Remove("off");
            asked.Remove("new_fuse");
            if (!J.Has(asked, "red")) throw ApiException.BadParam("red", "required: the net the red lead goes on");
            string red = J.ReqStr(asked, "red"), black = J.Str(asked, "black") ?? "0";
            var mode = MultimeterSpec.ParseMode(Word(asked, "mode", MeterModes, "dcv"));
            string jack = Word(asked, "jack", Jacks, MultimeterSpec.IsCurrent(mode) ? "ma" : "v");
            int range = Range(asked, mode, jack == "a");
            int a = r.NodeIndex(red), b = r.NodeIndex(black);
            if (a == b) throw ApiException.BadParam("red", "'" + red + "' and '" + black + "' are the same net");

            var sim = Bench(r);
            var where = jack == "a" ? MultimeterJack.Amp : jack == "ma" ? MultimeterJack.MilliAmp : MultimeterJack.VoltOhm;
            bool moved = Meter == null || Meter.ComNode != b || (where switch { MultimeterJack.Amp => Meter.AmpNode, MultimeterJack.MilliAmp => Meter.MilliAmpNode, _ => Meter.VoltOhmNode }) != a;
            if (moved)
            {
                if (Meter != null) sim.Detach(Meter);
                Meter ??= new Multimeter(MeterId, -1, -1);
                Meter.Connect(a, b, where);
                sim.Attach(Meter, a > 0 ? a : b);
                Meter.StartAt(r.Time);
            }

            Turn(Meter!, mode, range, J.Bool(asked, "hold", false), J.Bool(given, "new_fuse", false));
            if (!moved) sim.NotifyDiscontinuity();
            MeterAsked = asked;
        }

        /// <summary>The front panel of a multimeter that stands on the schematic: its leads are wired there.</summary>
        public static void SetPlaced(Multimeter meter, JsonObject given)
        {
            foreach (string wired in new[] { "red", "black", "jack", "off" })
                if (given.ContainsKey(wired)) throw ApiException.BadParam(wired, "the multimeter stands on the schematic: its leads are wired there");
            var mode = J.Has(given, "mode") ? MultimeterSpec.ParseMode(Word(given, "mode", MeterModes, null)) : meter.Mode;
            int range = given.ContainsKey("range") ? Range(given, mode, meter.AmpNode >= 0 && meter.MilliAmpNode < 0) : meter.AutoRange || mode != meter.Mode ? -1 : meter.RangeIndex;
            Turn(meter, mode, range, J.Bool(given, "hold", meter.Hold), J.Bool(given, "new_fuse", false));
        }

        private static void Turn(Multimeter meter, MultimeterMode mode, int range, bool hold, bool fuse)
        {
            if (fuse) meter.Repair();
            meter.Mode = mode;
            if (range < 0) meter.SetAutoRange();
            else if (meter.AutoRange || meter.RangeIndex != range) meter.SetRange(range);
            meter.Hold = hold;
            if (!hold) meter.Reading.Hold = false;
        }

        /// <summary>The range that holds a value (6 V holds 5), by its place among the function's; −1: chosen by the meter.</summary>
        private static int Range(JsonObject p, MultimeterMode mode, bool ampJack)
        {
            if (!(J.Num(p, "range") is { } most)) return -1;
            var ranges = MultimeterSpec.Ranges(mode, ampJack);
            for (int i = 0; i < ranges.Count; i++)
                if (most > 0 && most <= ranges[i].FullScale * (1 + 1e-9)) return i;
            throw ApiException.BadParam("range", "up to " + ranges[ranges.Count - 1].Label + " (ranges: " + string.Join(", ", ranges.Select(x => x.Label)) + ")");
        }

        // ================================================================ another run of the same bench

        /// <summary>After a reset: the same instruments on the circuit built anew.</summary>
        internal void Follow(SimRunner r)
        {
            var left = new List<string>();
            PutOn(r, ScopeAsked, MeterAsked, left);
        }

        /// <summary>
        /// The instruments of another run put on this one (an edited world): a probe or a lead whose net or part is gone is left off
        /// and named in <paramref name="left"/>.
        /// </summary>
        internal void PutOn(SimRunner r, JsonObject? scope, JsonObject? meter, List<string> left)
        {
            if (scope != null)
            {
                scope = (JsonObject)scope.DeepClone();
                var channels = J.Get(scope, "channels") as JsonArray ?? new JsonArray();
                var there = new JsonArray();
                foreach (var one in channels.OfType<JsonObject>())
                {
                    try
                    {
                        Wires(new JsonObject { ["channels"] = new JsonArray(one.DeepClone()) }, r);
                        there.Add(one.DeepClone());
                    }
                    catch (ApiException)
                    {
                        left.Add("CH" + J.Int(one, "channel", 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + " (" + (J.Str(one, "net") ?? J.Str(one, "part")) + ")");
                    }
                }

                scope["channels"] = there;
                ScopeAsked = null;
                SetScope(scope, r);
            }

            if (meter != null)
            {
                MeterAsked = null;
                try
                {
                    SetMeter((JsonObject)meter.DeepClone(), r);
                }
                catch (ApiException)
                {
                    left.Add("multimeter (" + J.Str(meter, "red") + ", " + (J.Str(meter, "black") ?? "0") + ")");
                }
            }
        }
    }
}
