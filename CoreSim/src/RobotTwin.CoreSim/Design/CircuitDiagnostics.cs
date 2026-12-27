using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Instruments;
using static RobotTwin.CoreSim.Instruments.InvariantText;

namespace RobotTwin.CoreSim.Design
{
    public enum DiagnosisSeverity
    {
        Info,
        Warning,
        Error
    }

    /// <summary>One finding of the fault diagnosis: what is wrong, why it matters and how to fix it.</summary>
    public sealed class Diagnosis
    {
        public Diagnosis(DiagnosisSeverity severity, string code, string title, string detail, string suggestion, params string[] parts)
        {
            Severity = severity;
            Code = code;
            Title = title;
            Detail = detail;
            Suggestion = suggestion;
            Parts = parts.Where(p => !string.IsNullOrEmpty(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        public DiagnosisSeverity Severity { get; }

        /// <summary>Stable identifier of the rule ("LED_NO_RESISTOR", "OVER_RATING"...).</summary>
        public string Code { get; }

        public string Title { get; }
        public string Detail { get; }
        public string Suggestion { get; }

        /// <summary>Parts to highlight (first one is the main suspect).</summary>
        public List<string> Parts { get; }

        public string? Net { get; set; }

        /// <summary>Remaining margin to the rating in percent (negative = beyond the rating).</summary>
        public double? MarginPercent { get; set; }

        /// <summary>[ariza-api] The finding in English, as the API tells it.</summary>
        public Diagnosis InEnglish() => new Diagnosis(Severity, Code, TitleEnglish ?? English(Title), DetailEnglish ?? English(Detail), SuggestionEnglish ?? English(Suggestion), Parts.ToArray())
        {
            Net = Net, MarginPercent = MarginPercent
        };

        /// <summary>The English of a text put together of words that change; null: the language pack has the text.</summary>
        internal string? TitleEnglish { get; set; }
        internal string? DetailEnglish { get; set; }
        internal string? SuggestionEnglish { get; set; }

        /// <summary>A text out of the language pack; one put together of several is looked for by its sentences.</summary>
        internal static string English(string text)
        {
            string whole = CatalogueEnglish.Say(text);
            if (!IsTurkish(whole)) return whole;
            bool all = true;
            var said = new List<string>();
            var ends = Enumerable.Range(0, text.Length).Where(i => i == text.Length - 1 || (text[i] == '.' || text[i] == '!' || text[i] == '?') && i + 2 < text.Length && text[i + 1] == ' ' && !char.IsLower(text[i + 2])).ToList();
            for (int from = 0, k = 0; k < ends.Count; k++)
            {
                // the fewest sentences the pack has together; it keeps those that follow another with the space before them
                int to = k;
                string? found = null;
                for (; to < ends.Count && found == null; to++)
                {
                    string part = text.Substring(from, ends[to] + 1 - from);
                    found = new[] { CatalogueEnglish.Say(part), CatalogueEnglish.Say(" " + part) }.FirstOrDefault(x => !IsTurkish(x))?.Trim();
                }

                if (found == null) (found, to, all) = (CatalogueEnglish.Say(text.Substring(from, ends[k] + 1 - from)), k + 1, false);
                said.Add(found);
                k = to - 1;
                from = ends[k] + 2;
            }

            return !all && whole != text ? whole : string.Join(" ", said);   // a name in it may have such letters itself
        }

        private static bool IsTurkish(string text) => text.IndexOfAny(Letters) >= 0;

        private static readonly char[] Letters = "çğışöüÇĞİŞÖÜ".ToCharArray();

        public override string ToString() => $"[{Severity}] {Code} {string.Join(",", Parts)}: {Title}";
    }

    /// <summary>A stress quantity of a device against its rating.</summary>
    public readonly struct DeviceStress
    {
        public DeviceStress(string key, string quantity, string unit, double value, double rating, double ratio)
        {
            Key = key;
            Quantity = quantity;
            Unit = unit;
            Value = value;
            Rating = rating;
            Ratio = ratio;
        }

        public string Key { get; }
        public string Quantity { get; }

        /// <summary>[ariza-api] What it is, inside a sentence: "forward current", but "Vce" and "mA input".</summary>
        internal Told Within => new Told(Lower(Quantity, RobotTwin.CoreSim.Formats.TextCulture.Turkish), Lower(CatalogueEnglish.Of(Quantity), CultureInfo.InvariantCulture));

        private string Lower(string text, CultureInfo culture) => Key is "VCE" or "VDS" or "VGS" or "IMA" || text.Length == 0 ? text : char.ToLower(text[0], culture) + text.Substring(1);

        public string Unit { get; }
        public double Value { get; }
        public double Rating { get; }

        /// <summary>Stress / rating (1 = at the rating).</summary>
        public double Ratio { get; }

        public double MarginPercent => (1.0 - Ratio) * 100.0;
    }

    /// <summary>Peak stresses seen during a run (smoothed over ~20 ms so inrush spikes do not count as overloads).</summary>
    public sealed class StressTracker
    {
        public sealed class Peak
        {
            public string DeviceId { get; set; } = string.Empty;
            public DeviceStress Stress { get; set; }
            public double Time { get; set; }
        }

        /// <summary>[ariza-api] One load of a device: what it came to since the last look, over every step the solver took, what it is judged at now and at most.</summary>
        private sealed class Window
        {
            public Window(string device, string key) => (Device, Key) = (device, key);

            public readonly string Device, Key;
            public double Sum, Most, Over;
            public int Followers;   // how many parts of the circuit it has been in, one after the other
            public DeviceStress? Now;
            public Peak? Peak;

            // [surekli-yuk] the last second in tenths, for a load whose rating is told for as long as one likes
            private const int Tenths = 10;
            private double[]? _sums, _spans;
            private int _next;
            private double _sum, _span, _most;
            private bool _whole;

            /// <summary>[surekli-yuk] It bore <paramref name="value"/> for <paramref name="dt"/> more seconds.</summary>
            public void Bore(LoadJudged judged, double value, double dt)
            {
                if (!(dt > 0)) return;
                _sums ??= new double[Tenths];
                _spans ??= new double[Tenths];
                _sum += (judged == LoadJudged.ByRms ? value * value : value) * dt;
                _span += dt;
                if (_span < 0.0999 * StressTracker.Second) return;
                (_sums[_next], _spans[_next]) = (_sum, _span);
                _next = (_next + 1) % Tenths;
                (_sum, _span) = (0, 0);
                if (_spans.Sum() < 0.999 * StressTracker.Second) return;
                _whole = true;
                _most = Math.Max(_most, Mean(judged));
            }

            private double Mean(LoadJudged judged)
            {
                double sum = _sum + _sums!.Sum(), span = _span + _spans!.Sum(), mean = span > 0 ? sum / span : 0;
                return judged == LoadJudged.ByRms ? Math.Sqrt(mean) : mean;
            }

            /// <summary>[surekli-yuk] The most it bore through a whole second; before a second has gone by, its mean till now. NaN: nothing yet.</summary>
            public double Lasting(LoadJudged judged) => _whole ? _most : _sums == null ? double.NaN : Mean(judged);

            /// <summary>Its value, and it begins anew; NaN when no step was taken.</summary>
            public double Close(LoadJudged judged)
            {
                double value = !(Over > 0) ? double.NaN : judged == LoadJudged.ByPeak ? Most : judged == LoadJudged.ByRms ? Math.Sqrt(Sum / Over) : Sum / Over;
                Sum = Most = Over = 0;
                return value;
            }

            public void Keep(DeviceStress s, double time)
            {
                Now = s;
                if (Peak is { } peak && s.Ratio <= peak.Stress.Ratio) return;
                Peak = new Peak { DeviceId = Device, Stress = s, Time = time };
            }

            public void Forget()
            {
                Sum = Most = Over = _sum = _span = _most = 0;
                (_sums, _spans, _next, _whole) = (null, null, 0, false);
                (Now, Peak) = (null, null);
            }
        }

        /// <summary>[ariza-api] A device's loads in the order they are asked in, and its temperature.</summary>
        private sealed class Row
        {
            public AnalogDevice Device = null!;
            public Window[] Loads = null!;
            public Window Heat = null!;
        }

        /// <summary>[ariza-api] The loads of a part of the circuit that is solved by itself, gone through at each of its steps.</summary>
        private sealed class Followed
        {
            public Followed(List<(AnalogDevice Device, DeviceLoad Load, Window Window)> all)
            {
                Turn = 1 + all.Select(x => x.Window.Followers).DefaultIfEmpty().Max();
                foreach (var x in all) x.Window.Followers = Turn;
                all = all.OrderBy(x => x.Load.Judged).ToList();
                _devices = all.Select(x => x.Device).ToArray();
                _of = all.Select(x => x.Load.Of).ToArray();
                _windows = all.Select(x => x.Window).ToArray();
                _held = new double[all.Count];
                _squares = all.Count(x => x.Load.Judged == LoadJudged.ByMean);
                _peaks = _squares + all.Count(x => x.Load.Judged == LoadJudged.ByRms);
            }

            private readonly AnalogDevice[] _devices;
            private readonly Func<AnalogDevice, double>[] _of;
            private readonly Window[] _windows;
            private readonly double[] _held;
            private readonly int _squares, _peaks;   // the means, then the squares, then the peaks

            /// <summary>[ayni-ozet] After every part that had one of its devices before it: a load is summed in the order of its time.</summary>
            public readonly int Turn;

            private double _over;

            public void Took(double dt)
            {
                var (devices, of, held) = (_devices, _of, _held);
                _over += dt;
                int i = 0;
                for (; i < _squares; i++) held[i] += Math.Abs(of[i](devices[i])) * dt;
                for (; i < _peaks; i++)
                {
                    double x = of[i](devices[i]);
                    held[i] += x * x * dt;
                }

                for (; i < held.Length; i++) held[i] = Math.Max(held[i], Math.Abs(of[i](devices[i])));
            }

            public void Close()
            {
                if (!(_over > 0)) return;
                for (int i = 0; i < _held.Length; i++)
                {
                    var w = _windows[i];
                    w.Over += _over;
                    if (i < _peaks) w.Sum += _held[i];
                    else w.Most = Math.Max(w.Most, _held[i]);
                    _held[i] = 0;
                }

                _over = 0;
            }
        }

        private readonly Dictionary<string, Window> _windows = new Dictionary<string, Window>(StringComparer.OrdinalIgnoreCase);
        private readonly System.Collections.Concurrent.ConcurrentDictionary<AnalogDevice[], Followed> _parts = new System.Collections.Concurrent.ConcurrentDictionary<AnalogDevice[], Followed>();
        private Row?[] _rows = Array.Empty<Row?>();   // beside the circuit's devices
        private AnalogSimulator? _sim;
        private double _lastTime = double.NaN;

        public double SmoothingTime { get; set; } = 20e-3;

        /// <summary>
        /// [surekli-yuk] How long a load has to last to count against a rating told for as long as one likes (s): a battery, a motor
        /// driver, a fuse and a resistor bear several times their rating for the tenths of a second a motor takes to run up.
        /// </summary>
        public const double Second = 1.0;

        public void Clear()
        {
            _windows.Clear();
            _parts.Clear();
            _rows = Array.Empty<Row?>();
            if (_sim != null) _sim.StepTaken -= Took;
            _sim = null;
            _lastTime = double.NaN;
        }

        private Window WindowOf(AnalogDevice device, string key)
        {
            string id = device.Id + "|" + key;
            lock (_windows)
            {
                if (!_windows.TryGetValue(id, out var w)) _windows[id] = w = new Window(device.Id, key);
                return w;
            }
        }

        private Row Lay(AnalogDevice device) => new Row
        {
            Device = device, Loads = CircuitDiagnostics.Loads(device).Select(load => WindowOf(device, load.Key)).ToArray(), Heat = WindowOf(device, "T")
        };

        /// <summary>[ariza-api] How often a run looks (s): a load is judged over tens of milliseconds, a look costs as much as the circuit has parts.</summary>
        public const double Every = 10e-3;

        /// <summary>
        /// [ariza-api] After each slice of a run: looks when it is time to. Between the looks it hears every step the solver takes:
        /// a load on PWM looked at only now and then is seen at whichever of its two values the look falls on.
        /// </summary>
        public void Look(AnalogSimulator sim, double ambientC)
        {
            if (!ReferenceEquals(_sim, sim))
            {
                Clear();
                _sim = sim;
                _lastTime = sim.Time;
                _rows = sim.Circuit.Devices.Select(Lay).ToArray();
                sim.StepTaken += Took;
                return;
            }

            if (sim.Time - _lastTime < Every * 0.999 && sim.Time >= _lastTime) return;
            Sample(sim.Circuit, sim.Time, ambientC);
        }

        /// <summary>Parts solved side by side come side by side: each touches its own windows.</summary>
        private void Took(AnalogDevice[] devices, double dt, bool afterBreak, bool trapezoidal)
        {
            if (!_parts.TryGetValue(devices, out var part)) part = _parts.GetOrAdd(devices, Follow);
            part.Took(dt);
        }

        private Followed Follow(AnalogDevice[] devices) =>
            new Followed(devices.SelectMany(d => CircuitDiagnostics.Loads(d).Select(load => (d, load, WindowOf(d, load.Key)))).ToList());

        private void CloseAll()
        {
            foreach (var part in _parts.Values.OrderBy(p => p.Turn)) part.Close();
        }

        /// <summary>[ariza-api] A new part has been put in: what the old one bore is not its own.</summary>
        public void Forget(string deviceId)
        {
            CloseAll();
            foreach (var w in WindowsOf(deviceId)) w.Forget();
        }

        private List<Window> WindowsOf(string deviceId)
        {
            lock (_windows) return _windows.Values.Where(w => string.Equals(w.Device, deviceId, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        public void Sample(AnalogCircuit circuit, double time, double ambientC = 25.0)
        {
            double dt = double.IsNaN(_lastTime) ? 0.0 : Math.Max(0.0, time - _lastTime);
            _lastTime = time;
            double a = dt <= 0 ? 1.0 : 1.0 - Math.Exp(-dt / SmoothingTime);
            CloseAll();
            if (_parts.Count > 64) _parts.Clear();   // the solver's parts changed over and over
            var devices = circuit.Devices;
            if (_rows.Length != devices.Count) Array.Resize(ref _rows, devices.Count);
            for (int i = 0; i < _rows.Length; i++)
            {
                var device = devices[i];
                if (device.IsFailed) continue;
                var row = _rows[i];
                if (row == null || !ReferenceEquals(row.Device, device)) _rows[i] = row = Lay(device);
                int k = 0;
                foreach (var load in CircuitDiagnostics.Loads(device))
                {
                    if (k >= row.Loads.Length || row.Loads[k].Key != load.Key)   // it has another set of them now: a meter's jack was changed
                    {
                        _rows[i] = row = Lay(device);
                        _parts.Clear();
                    }

                    var w = row.Loads[k++];
                    double value = w.Close(load.Judged);
                    if (double.IsNaN(value)) value = Math.Abs(load.Of(device));
                    if (!double.IsFinite(value)) continue;
                    if (load.Lasting) w.Bore(load.Judged, value, dt);
                    w.Keep(load.At(w.Now is { } before ? before.Value + (value - before.Value) * a : value * a), time);
                }

                if (CircuitDiagnostics.Heat(device, ambientC) is { } heat) row.Heat.Keep(heat, time);
            }
        }

        /// <summary>[surekli-yuk] The most a load of a device came to that counts against its rating (<see cref="DeviceLoad.Lasting"/>); null: it was not looked at.</summary>
        internal DeviceStress? Counted(AnalogDevice device, DeviceLoad load)
        {
            var w = WindowsOf(device.Id).FirstOrDefault(x => x.Key == load.Key);
            if (w == null || !load.Lasting) return w?.Peak?.Stress;
            double value = w.Lasting(load.Judged);
            return double.IsNaN(value) ? (DeviceStress?)null : load.At(value);
        }

        public IEnumerable<Peak> PeaksOf(string deviceId) => WindowsOf(deviceId).Where(w => w.Peak != null).Select(w => w.Peak!);

        /// <summary>[ariza-api] What a device bears now, as it is judged; as it stands this moment while the run has not been looked at.</summary>
        public IEnumerable<DeviceStress> Now(AnalogDevice device, double ambientC)
        {
            var kept = WindowsOf(device.Id);
            foreach (var load in CircuitDiagnostics.Loads(device))
                yield return kept.FirstOrDefault(w => w.Key == load.Key)?.Now ?? load.At(Math.Abs(load.Of(device)));
            if (CircuitDiagnostics.Heat(device, ambientC) is { } heat) yield return heat;
        }
    }

    /// <summary>[ariza-api] How a load that comes and goes is judged: what heats by its mean (a resistance's heat by its power's), a lamp by its RMS voltage, what breaks down at once by its peak.</summary>
    internal enum LoadJudged { ByMean, ByRms, ByPeak }

    /// <summary>[ariza-api] A load a device has a rating for; <see cref="WhenBorne"/>: told only while there is any.</summary>
    internal readonly struct DeviceLoad
    {
        public DeviceLoad(string key, string quantity, string unit, double rating, LoadJudged judged, Func<AnalogDevice, double> of, bool whenBorne = false, bool lasting = false, bool closeByNature = false) =>
            (Key, Quantity, Unit, Rating, Judged, Of, WhenBorne, Lasting, CloseByNature) = (key, quantity, unit, rating, judged, of, whenBorne, lasting, closeByNature);

        public string Key { get; }
        public string Quantity { get; }
        public string Unit { get; }
        public double Rating { get; }
        public LoadJudged Judged { get; }
        public Func<AnalogDevice, double> Of { get; }
        public bool WhenBorne { get; }

        /// <summary>[surekli-yuk] Its rating is a continuous one, set by how warm the part gets: a load counts by its mean over a second (<see cref="StressTracker.Second"/>).</summary>
        public bool Lasting { get; }

        /// <summary>[cip-besleme] What it is made to run at stands close under its limit (3.3 V under 3.6 V): it is told only when it is over.</summary>
        public bool CloseByNature { get; }

        public DeviceStress At(double value) => new DeviceStress(Key, Quantity, Unit, value, Rating, Rating > 0 ? Math.Abs(value) / Rating : 0.0);
    }

    /// <summary>
    /// Fault diagnosis ("Arıza tespiti"): structural checks on the schematic (shorted supplies,
    /// LEDs without a series resistor, reversed polarity, floating CMOS / MOSFET / MCU inputs,
    /// unconnected pins, missing ground, motors on pins or on undersized drivers, missing flyback
    /// diodes, regulator headroom) plus, while simulating, every part against its ratings with the
    /// remaining margin, regulator dropout and battery overload, and an explanation of why a part burned.
    /// </summary>
    public static class CircuitDiagnostics
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // ------------------------------------------------------------------ ratings

        /// <summary>Stress quantities of a device against its ratings.</summary>
        public static IEnumerable<DeviceStress> Stresses(AnalogDevice device, double ambientC = 25.0)
        {
            foreach (var load in Loads(device))
            {
                double value = load.Of(device);
                if (!load.WhenBorne || value > 0) yield return load.At(value);
            }

            if (Heat(device, ambientC) is { } heat) yield return heat;
        }

        /// <summary>[cip-besleme] Whether a quantity stands near its limit by nature (a chip on its ordinary supply), so that being near it says nothing.</summary>
        public static bool NearByNature(AnalogDevice device, string key) => Loads(device).Any(l => l.CloseByNature && l.Key == key);

        /// <summary>[ariza-api] What a device bears that it has a rating for, beside its temperature.</summary>
        internal static IEnumerable<DeviceLoad> Loads(AnalogDevice device)
        {
            switch (device)
            {
                case Lamp lamp:
                    yield return new DeviceLoad("V", "Gerilim", "V", lamp.RatedVoltage * 1.1, LoadJudged.ByRms, d => ((Lamp)d).Voltage);
                    break;
                case ResettableFuse f:   // [ptc-sigorta]
                    yield return new DeviceLoad("I", "Akım", "A", f.Hold, LoadJudged.ByRms, d => ((ResettableFuse)d).Current, lasting: true);
                    break;
                case HeatedWire w:
                    if (w.FuseRating > 0) yield return new DeviceLoad("I", "Akım", "A", w.FuseRating, LoadJudged.ByRms, d => ((HeatedWire)d).Current, lasting: true);
                    break;
                case Switch { RatedCurrent: > 0 } sw:   // [kontak-siniri]
                    yield return new DeviceLoad("I", "Kontak akımı", "A", sw.RatedCurrent, LoadJudged.ByRms, d => ((Switch)d).Current, lasting: true);
                    break;
                case Relay relay:
                    if (relay.RatedCurrent > 0) yield return new DeviceLoad("I", "Kontak akımı", "A", relay.RatedCurrent, LoadJudged.ByRms, d => ((Relay)d).ContactCurrent, lasting: true);
                    if (relay.MaxCoilVoltage > 0) yield return new DeviceLoad("VCOIL", "Bobin gerilimi", "V", relay.MaxCoilVoltage, LoadJudged.ByRms, d => ((Relay)d).CoilVoltageNow, lasting: true, closeByNature: true);   // [role-bobini]
                    break;
                case Buzzer _:
                    break;
                case Coil { RatedVoltage: > 0 } wound:   // [bobin-sozu]
                    yield return new DeviceLoad("VCOIL", "Bobin gerilimi", "V", 1.1 * wound.RatedVoltage, LoadJudged.ByRms, d => ((Coil)d).Voltage, lasting: true, closeByNature: true);
                    break;
                case Resistor r when r.PowerRating > 0 && !(r is Thermistor) && !(r is Photoresistor) && !(r is GroundCopper):
                    yield return new DeviceLoad("P", "Güç", "W", r.PowerRating, LoadJudged.ByMean, d => ((Resistor)d).Power, lasting: true);
                    break;
                case Potentiometer { PowerRating: > 0 } pot:   // [pot-gucu]
                    yield return new DeviceLoad("P", "Güç", "W", pot.PowerRating, LoadJudged.ByMean, d => ((Potentiometer)d).TrackPower, lasting: true);
                    break;
                case Inductor { RatedCurrent: > 0 } coil:   // [bobin-akimi]
                    yield return new DeviceLoad("I", "Akım", "A", coil.RatedCurrent, LoadJudged.ByRms, d => ((Inductor)d).Current, lasting: true);
                    if (coil.SaturationCurrent > 0) yield return new DeviceLoad("ISAT", "Doyma akımı", "A", coil.SaturationCurrent, LoadJudged.ByPeak, d => ((Inductor)d).Current);
                    break;
                case Capacitor c:
                    if (c.VoltageRating > 0) yield return new DeviceLoad("V", "Gerilim", "V", c.VoltageRating, LoadJudged.ByPeak, d => ((Capacitor)d).Voltage);
                    if (c.Polarized) yield return new DeviceLoad("VR", "Ters gerilim", "V", 1.5, LoadJudged.ByPeak, d => Math.Max(0, -((Capacitor)d).Voltage), true);
                    break;
                case Diode e:
                    if (e.MaxCurrent > 0) yield return new DeviceLoad("I", "İleri akım", "A", e.MaxCurrent, LoadJudged.ByMean, d => Math.Max(0, ((Diode)d).Current), true);
                    if (!(e is Led) && e.BreakdownVoltage > 0)
                        yield return new DeviceLoad("VR", "Ters gerilim", "V", e.BreakdownVoltage, LoadJudged.ByPeak, d => ((Diode)d).BreakdownCurrent < 1e-3 ? Math.Max(0, -((Diode)d).Voltage) : 0, true);
                    break;
                case Bjt q:
                    if (q.MaxCollectorCurrent > 0) yield return new DeviceLoad("IC", "Kollektör akımı", "A", q.MaxCollectorCurrent, LoadJudged.ByMean, d => ((Bjt)d).CollectorCurrent);
                    if (q.MaxCollectorEmitterVoltage > 0)
                        yield return new DeviceLoad("VCE", "Vce", "V", q.MaxCollectorEmitterVoltage, LoadJudged.ByPeak, d => (int)((Bjt)d).Polarity * ((Bjt)d).Vce > 0 ? ((Bjt)d).Vce : 0.0);
                    break;
                case Mosfet m:
                    if (m.MaxDrainSourceVoltage > 0)
                        yield return new DeviceLoad("VDS", "Vds", "V", m.MaxDrainSourceVoltage, LoadJudged.ByPeak, d => (int)((Mosfet)d).Polarity * ((Mosfet)d).Vds > 0 ? ((Mosfet)d).Vds : 0.0);
                    if (m.AvalancheEnergy > 0)
                        yield return new DeviceLoad("EAS", "Çığ enerjisi", "mJ", 1000 * m.AvalancheEnergy, LoadJudged.ByPeak, d => 1000 * ((Mosfet)d).AvalancheLoad);
                    if (m.MaxGateSourceVoltage > 0) yield return new DeviceLoad("VGS", "Vgs", "V", m.MaxGateSourceVoltage, LoadJudged.ByPeak, d => ((Mosfet)d).Vgs);
                    if (m.MaxDrainCurrent > 0) yield return new DeviceLoad("ID", "Drain akımı", "A", m.MaxDrainCurrent, LoadJudged.ByMean, d => ((Mosfet)d).DrainCurrent);
                    break;
                case LinearRegulator reg:
                    if (reg.MaxInputVoltage > 0) yield return new DeviceLoad("VIN", "Giriş gerilimi", "V", reg.MaxInputVoltage, LoadJudged.ByPeak, d => ((LinearRegulator)d).Vin);
                    if (reg.RatedCurrent > 0) yield return new DeviceLoad("I", "Çıkış akımı", "A", reg.RatedCurrent, LoadJudged.ByMean, d => ((LinearRegulator)d).Current, lasting: true);   // [regulator-siniri]
                    else if (reg.CurrentLimit > 0) yield return new DeviceLoad("I", "Çıkış akımı", "A", reg.CurrentLimit, LoadJudged.ByPeak, d => ((LinearRegulator)d).Current);
                    break;
                case PackConverter { EndCurrent: 0 } supply:   // [usb-sarj]
                    yield return new DeviceLoad("I", "Çıkış akımı", "A", supply.CurrentLimit, LoadJudged.ByMean, d => ((PackConverter)d).Current, lasting: true);
                    break;
                case UsbPort port:   // [usb-portu]
                    if (port.RatedCurrent > 0) yield return new DeviceLoad("I", "Çıkış akımı", "A", port.RatedCurrent, LoadJudged.ByMean, d => ((UsbPort)d).Current, lasting: true);
                    break;
                case Fuse f:
                    yield return new DeviceLoad("I", "Akım", "A", f.RatedCurrent, LoadJudged.ByRms, d => ((Fuse)d).Current, lasting: true);
                    break;
                case ControlledSource { CurrentLimit: > 0 }:   // [pnp-cikis] 10 V into the least load, 1 kΩ
                    yield return new DeviceLoad("I", "Çıkış akımı", "A", 0.010, LoadJudged.ByMean, d => ((ControlledSource)d).Current, lasting: true);
                    break;
                case DigitalPin { HighSide: { } } output:   // [pnp-cikis]
                    yield return new DeviceLoad("I", "Çıkış akımı", "A", output.AbsoluteMaxCurrent, LoadJudged.ByMean, d => ((DigitalPin)d).Current, lasting: true);
                    break;
                case DigitalPin p:
                    yield return new DeviceLoad("I", "Pin akımı", "A", p.AbsoluteMaxCurrent, LoadJudged.ByPeak, d => ((DigitalPin)d).Current);
                    break;
                case AveragedPwmDriver drv:
                    yield return new DeviceLoad("I", "Çıkış akımı", "A", drv.CurrentRating, LoadJudged.ByMean, d => ((AveragedPwmDriver)d).OutputCurrent, lasting: true);
                    if (drv.MaxSupply > 0 && drv.SpeaksForItsChip)   // [surucu-gerilim]
                        yield return new DeviceLoad("VM", "Motor beslemesi", "V", drv.MaxSupply, LoadJudged.ByPeak, d => ((AveragedPwmDriver)d).SupplyVoltage);
                    break;
                case ChipLoad { MaxSupply: > 0 } chip:   // [cip-besleme]
                    yield return new DeviceLoad("VDD", "Çip beslemesi", "V", chip.MaxSupply, LoadJudged.ByPeak, d => double.IsFinite(((ChipLoad)d).SupplyVoltage) ? ((ChipLoad)d).SupplyVoltage : 0, closeByNature: true);
                    break;
                case LogicGate { MaxOutputCurrent: > 0 } gate:   // [kapi-akimi]
                    yield return new DeviceLoad("I", "Çıkış akımı", "A", gate.MaxOutputCurrent, LoadJudged.ByMean, d => ((LogicGate)d).OutputCurrent, lasting: true);
                    break;
                case Timer555 timer:   // [zamanlayici-555] what its output is made for, sinking and sourcing
                    yield return new DeviceLoad("ISINK", "Çıkışa giren akım", "A", timer.MaxSinkCurrent, LoadJudged.ByPeak, d => Math.Max(0, -((Timer555)d).OutputCurrent));
                    yield return new DeviceLoad("ISOURCE", "Çıkıştan çıkan akım", "A", timer.MaxSourceCurrent, LoadJudged.ByPeak, d => Math.Max(0, ((Timer555)d).OutputCurrent));
                    break;
                case SubstrateDiode { MaxSupply: > 0, Watched: false } die:   // [yonga-siniri]
                    yield return new DeviceLoad("VS", "Çip beslemesi", "V", die.MaxSupply, LoadJudged.ByPeak, d => double.IsFinite(((SubstrateDiode)d).Voltage) ? Math.Max(0, ((SubstrateDiode)d).Voltage) : 0, closeByNature: true);
                    break;
                case StepperMotor { RatedCurrent: > 0 } stepper:   // [sinir-adim]
                    yield return new DeviceLoad("I", "Faz akımı", "A", stepper.RatedCurrent, LoadJudged.ByRms, d => ((StepperMotor)d).PhaseCurrent, lasting: true);
                    break;
                case SwitchingRegulator conv:   // [anahtar-regulator]
                    if (conv.MaxInput > 0) yield return new DeviceLoad("VIN", "Giriş gerilimi", "V", conv.MaxInput, LoadJudged.ByPeak, d => ((SwitchingRegulator)d).InputVoltage);
                    if (conv.CurrentLimit > 0) yield return new DeviceLoad("I", "Bobin akımı", "A", conv.CurrentLimit, LoadJudged.ByMean, d => ((SwitchingRegulator)d).OutputCurrent, lasting: true);
                    break;
                case StepperDriver step:
                    yield return new DeviceLoad("VM", "Motor beslemesi", "V", step.MaxVmot, LoadJudged.ByPeak, d => ((StepperDriver)d).SupplyVoltage);
                    break;
                case Battery b when b.CapacityAh > 0:
                    yield return new DeviceLoad("I", "Deşarj akımı", "A", MaxDischargeCurrent(b), LoadJudged.ByMean, d => Math.Max(0, ((Battery)d).Current), lasting: true);
                    if (b.Rechargeable)   // [pil-sarji]
                        yield return new DeviceLoad("IC", "Şarj akımı", "A", MaxChargeCurrent(b), LoadJudged.ByMean, d => Math.Max(0, -((Battery)d).Current), whenBorne: true, lasting: true);
                    break;
                case Multimeter dmm:
                    if (dmm.MilliAmpNode >= 0 && !dmm.UsesAmpJack && MultimeterSpec.IsCurrent(dmm.Mode))
                        yield return new DeviceLoad("IMA", "mA girişi", "A", MultimeterSpec.MilliAmpFuse, LoadJudged.ByRms, d => ((Multimeter)d).MilliAmpFuseBlown ? 0 : ((Multimeter)d).LastCurrent, lasting: true);
                    break;
            }
        }

        /// <summary>[ariza-api] How warm a device is against its limit; null: it has none.</summary>
        internal static DeviceStress? Heat(AnalogDevice device, double ambientC)
        {
            DeviceStress Temp(double t, double max) =>
                new DeviceStress("T", "Sıcaklık", "°C", t, max, max > ambientC ? Math.Max(0.0, (t - ambientC) / (max - ambientC)) : 0.0);

            return device switch
            {
                HeatedWire w => !(w is Lamp) && !(w.FuseRating > 0) && w.Insulation > 0 ? Temp(w.TemperatureC, HeatedWire.InsulationSoftensC) : (DeviceStress?)null,
                Diode { Thermal: { } } d => Temp(d.Thermal.TemperatureC, d.MaxJunctionTempC),
                Bjt { Thermal: { } } q => Temp(q.Thermal.TemperatureC, q.MaxJunctionTempC),
                Mosfet { Thermal: { } } m => Temp(m.Thermal.TemperatureC, m.MaxJunctionTempC),
                LinearRegulator { Thermal: { } } reg => Temp(reg.Thermal.TemperatureC, reg.ShutdownTempC),
                DcMotor motor => Temp(motor.Thermal.TemperatureC, motor.MaxWindingTempC),
                AveragedPwmDriver drv => Temp(drv.Thermal.TemperatureC, 150.0),
                StepperMotor stepper => Temp(stepper.Thermal.TemperatureC, stepper.MaxWindingTempC),   // [sinir-adim]
                StepperDriver step => Temp(step.Thermal.TemperatureC, step.ShutdownC),
                SwitchingRegulator conv => Temp(conv.Thermal.TemperatureC, conv.ShutdownC),
                Timer555 timer => Temp(timer.Thermal.TemperatureC, 150.0),   // [zamanlayici-555]
                Battery { CapacityAh: > 0 } b => Temp(b.Thermal.TemperatureC, b.IsLithium ? 60.0 : 55.0),
                _ => null
            };
        }

        /// <summary>Continuous discharge current a pack is rated for (C-rate × capacity): its own rate, else what its chemistry's cells bear.</summary>
        public static double MaxDischargeCurrent(Battery b)
        {
            if (b.DischargeRate > 0) return b.DischargeRate * b.CapacityAh;   // [pil-c]
            double c;
            switch (b.Chemistry)
            {
                case BatteryChemistry.LithiumIon: c = 5.0; break;
                case BatteryChemistry.LiFePO4: c = 3.0; break;
                case BatteryChemistry.NiMH: c = 2.0; break;
                case BatteryChemistry.LeadAcid: c = 1.0; break;
                case BatteryChemistry.LithiumCoin: c = 0.05; break;
                case BatteryChemistry.ZincCarbon: c = 0.3; break;
                default: c = 0.5; break;
            }

            return c * b.CapacityAh;
        }

        /// <summary>[pil-sarji] The current a pack may be charged with: once its capacity in an hour, a lead-acid one four tenths of it; none for a primary cell.</summary>
        public static double MaxChargeCurrent(Battery b) =>
            !b.Rechargeable ? 0 : (b.Chemistry == BatteryChemistry.LeadAcid ? 0.4 : 1.0) * b.CapacityAh;

        /// <summary>
        /// [pil-sarji] The current (A) pushed on average into a cell that could not store it; null while it is no more than a cell
        /// bears: a nickel-metal hydride cell's trickle (its makers advise a fortieth of its capacity), what leaks through a diode,
        /// the pulses a braking motor gives back to the cell it runs on.
        /// </summary>
        private static double? PushedInVain(Battery b, double seconds)
        {
            if (!(seconds > 0) || b.CapacityAh <= 0 || b.RefusedCharge <= 0.1 * b.GivenCharge) return null;
            double mean = b.RefusedCharge / seconds, borne = !b.Rechargeable ? 1e-3 : b.Chemistry == BatteryChemistry.NiMH ? 0.05 : 0.01;
            return mean > borne * b.CapacityAh ? mean : (double?)null;
        }

        private const string PartIt = "Dış beslemeyi pilden bir diyotla ya da anahtarla ayırın; ya da şarj edilebilir bir pil ve şarj devresi kullanın.";   // [pil-sarji]
        private const string StopIt = "Pil dolunca akımı kesen bir şarj devresi kullanın; hücre başına lityum iyonda 4,2 V'u, LiFePO4'te 3,6 V'u aşmayın.";

        // ------------------------------------------------------------------ analysis

        private sealed class Model
        {
            public Model(CompiledCircuit compiled, IReadOnlyList<Net> all, AnalogSimulator? sim)
            {
                (Compiled, All, Sim) = (compiled, all, sim);
                foreach (var net in all)
                {
                    Nets[net.Name] = net;
                    foreach (var c in net.Connections) NetOfPin[c.RefDes + "." + c.Pin] = net.Name;
                }
            }

            public readonly CompiledCircuit? Compiled;
            public readonly IReadOnlyList<Net> All;
            public readonly AnalogSimulator? Sim;
            public bool Cabled;
            public readonly Dictionary<string, string> NetOfPin = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, Net> Nets = new Dictionary<string, Net>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, (SchematicPart Part, PartDefinition Def, Dictionary<string, string> P)> Parts =
                new Dictionary<string, (SchematicPart, PartDefinition, Dictionary<string, string>)>(StringComparer.OrdinalIgnoreCase);

            /// <summary>Nets held at a known positive voltage by a stiff source: net → (volts, description).</summary>
            public readonly Dictionary<string, (double Volts, Told Source)> Supply = new Dictionary<string, (double, Told)>(StringComparer.OrdinalIgnoreCase);

            /// <summary>Nets driven by a microcontroller pin: net → (volts, "U1.D13").</summary>
            public readonly Dictionary<string, (double Volts, string Source)> McuPins = new Dictionary<string, (double, string)>(StringComparer.OrdinalIgnoreCase);

            public readonly HashSet<string> Negative = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            public string? Net(string refDes, string pin) => NetOfPin.TryGetValue(refDes + "." + pin, out var n) ? n : null;

            public bool IsGround(string? net) => net != null && Nets.TryGetValue(net, out var n) && n.IsGround;

            public bool IsLow(string? net) => net != null && (IsGround(net) || Negative.Contains(net));

            public IEnumerable<NetConnection> Conns(string? net) =>
                net != null && Nets.TryGetValue(net, out var n) ? n.Connections : Enumerable.Empty<NetConnection>();

            public PartDefinition? Def(string refDes) => Parts.TryGetValue(refDes, out var p) ? p.Def : null;

            public double Num(string refDes, string key, double fallback) =>
                Parts.TryGetValue(refDes, out var p) && p.P.TryGetValue(key, out var v) ? SiValue.Parse(v, fallback) : fallback;
        }

        public static List<Diagnosis> Analyze(Schematic schematic, PartLibrary library, CompiledCircuit? compiled = null,
            AnalogSimulator? simulator = null, StressTracker? stress = null, double ambientC = 25.0, Sandbox.SupplyMonitor? supply = null)
        {
            compiled ??= CircuitCompiler.Compile(schematic, library);
            var m = new Model(compiled, compiled.Netlist.Nets, simulator);
            foreach (var part in schematic.Parts)
            {
                var def = library.Find(part.PartId);
                if (def != null) m.Parts[part.RefDes] = (part, def, schematic.ResolveParameters(library, part));
            }

            return Analyze(m, stress, ambientC, supply);
        }

        /// <summary>
        /// [ariza-api] The circuit of a run, whichever it is: a circuit's or a vehicle's own drawing, or a world's boards and parts
        /// by their full designators with the nets its cables make (<paramref name="cabled"/>: a part without a cable, or a
        /// board without the ground symbol, is nothing wrong there).
        /// </summary>
        internal static List<Diagnosis> Analyze(IEnumerable<(string FullRef, PartDefinition Def, IReadOnlyDictionary<string, string> Parameters)> parts, IReadOnlyList<Net> nets,
            CompiledCircuit compiled, AnalogSimulator simulator, StressTracker? stress, double ambientC, bool cabled, Sandbox.SupplyMonitor? supply = null)
        {
            var m = new Model(compiled, nets, simulator) { Cabled = cabled };
            foreach (var (fullRef, def, parameters) in parts)
                m.Parts[fullRef] = (new SchematicPart { RefDes = fullRef, PartId = def.Id }, def, new Dictionary<string, string>(parameters, StringComparer.OrdinalIgnoreCase));
            return Analyze(m, stress, ambientC, supply);
        }

        private static List<Diagnosis> Analyze(Model m, StressTracker? stress, double ambientC, Sandbox.SupplyMonitor? supply)
        {
            BuildSupplies(m);

            var list = new List<Diagnosis>();
            CheckFailed(m, list, stress);
            CheckShorts(m, list);
            CheckLeds(m, list);
            CheckPolarity(m, list);
            CheckFloatingInputs(m, list);
            CheckMotorsAndCoils(m, list);
            CheckRegulators(m, list, ambientC);
            CheckConverters(m, list);
            CheckPinVoltages(m, list, CheckGroundWires(m, list));
            CheckReversedSupplies(m, list);
            CheckAddresses(m, list);
            if (supply != null && m.Sim is { Time: > 0 }) CheckSupplies(supply, m.Sim.Time, list);
            CheckDriverChips(m, list);
            CheckOpenPins(m, list);
            CheckJoinedPins(m, list);
            if (!m.Cabled) CheckGround(m, list);
            if (m.Sim != null) CheckRatings(m, list, stress, ambientC);

            // One entry per (code, part): the first (most specific) wins.
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return list
                .Where(d => seen.Add(d.Code + "|" + string.Join(",", d.Parts) + "|" + d.Title))
                .OrderByDescending(d => d.Severity)
                .ThenBy(d => d.Parts.FirstOrDefault() ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static void BuildSupplies(Model m)
        {
            foreach (var (refDes, (part, def, p)) in m.Parts.Select(kv => (kv.Key, kv.Value)))
            {
                switch (def.Id)
                {
                    case "dc-source":
                        AddSupply(m, refDes, "+", "-", SiValue.Parse(p.TryGetValue("voltage", out var v) ? v : "5", 5), refDes);
                        break;
                    case "bench-psu":
                        AddSupply(m, refDes, "+", "-", SiValue.Parse(p.TryGetValue("voltage", out var bv) ? bv : "12", 12), refDes);
                        break;
                    case "acdc-psu":
                    {
                        // [psu] The highest voltage it reaches: the DC set point plus the AC peak.
                        string mode = p.TryGetValue("mode", out var md) ? md : "dc";
                        double dc = mode == "ac" ? 0 : SiValue.Parse(p.TryGetValue("voltage", out var dv) ? dv : "12", 12);
                        double peak = mode == "dc" ? 0 : Math.Sqrt(2) * SiValue.Parse(p.TryGetValue("vrms", out var rv) ? rv : "12", 12);
                        AddSupply(m, refDes, "+", "-", dc + peak, refDes);
                        break;
                    }
                    case "battery":
                    {
                        var chem = Enum.TryParse(p.TryGetValue("chemistry", out var c) ? c : "Alkaline", true, out BatteryChemistry ch) ? ch : BatteryChemistry.Alkaline;
                        double cells = Math.Max(1, SiValue.Parse(p.TryGetValue("cells", out var n) ? n : "1", 1));
                        AddSupply(m, refDes, "+", "-", cells * Battery.NominalCellVoltage(chem), refDes);
                        break;
                    }

                    case "regulator":
                    {
                        string? outNet = m.Net(refDes, "OUT");
                        if (outNet != null && !m.IsGround(outNet)) m.Supply[outNet] = (SiValue.Parse(p.TryGetValue("vout", out var vo) ? vo : "5", 5), (refDes + " çıkışı", refDes + "'s output"));
                        break;
                    }
                }

                if (def.Symbol == SymbolKind.Board)
                {
                    bool esp = def.Id.IndexOf("esp32", StringComparison.OrdinalIgnoreCase) >= 0;
                    foreach (var pin in def.Pins)
                    {
                        string? net = m.Net(refDes, pin.Name);
                        if (net == null || m.IsGround(net)) continue;
                        if (pin.Name == "5V") m.Supply[net] = (5.0, Named(refDes + " 5V"));
                        else if (pin.Name == "3V3") m.Supply[net] = (3.3, Named(refDes + " 3V3"));
                        else if (IsIoPin(pin.Name)) m.McuPins[net] = (esp ? 3.3 : 5.0, refDes + "." + pin.Name);
                    }
                }
            }

            // Named rails ("5V", "12V", "3V3") that a source drives.
            foreach (var net in m.All)
            {
                if (net.IsGround || net.IsAutoNamed || m.Supply.ContainsKey(net.Name)) continue;
                if (char.IsDigit(net.Name[0]) && SiValue.TryParse(net.Name, out double volts) && volts > 0 && volts < 60)
                {
                    m.Supply[net.Name] = (volts, (net.Name + " hattı", net.Name));
                }
            }
        }

        private static void AddSupply(Model m, string refDes, string plus, string minus, double volts, string source)
        {
            string? p = m.Net(refDes, plus), n = m.Net(refDes, minus);
            if (n != null) m.Negative.Add(n);
            if (p != null && p != n && !m.IsGround(p)) m.Supply[p] = (volts, Named(source));
        }

        private static Told Named(string name) => new Told(name, name);

        private static bool IsIoPin(string name) =>
            name.Length >= 2 && (name[0] == 'D' || name[0] == 'A') && char.IsDigit(name[1]) ||
            name.StartsWith("IO", StringComparison.OrdinalIgnoreCase) && name.Length > 2 && char.IsDigit(name[2]) ||
            name.StartsWith("GPIO", StringComparison.OrdinalIgnoreCase);

        // ------------------------------------------------------------------ failures

        private static void CheckFailed(Model m, List<Diagnosis> list, StressTracker? stress)
        {
            if (m.Compiled == null) return;
            foreach (var kv in m.Compiled.DevicesByPart)
            {
                foreach (var device in kv.Value)
                {
                    if (!device.IsFailed || device.DiedWith != null || device is AveragedPwmDriver { SpeaksForItsChip: false } half && half.Chip[0].IsFailed) continue;   // [surucu-gerilim] one chip, one damage
                    bool burnt = device is ChipLoad or SubstrateDiode;
                    string what = burnt ? "yandı" : device.Failure == FailureMode.Short ? "kısa devre oldu" : "açık devre oldu (yandı)", part = Called(kv.Key);
                    var piece = PieceOf(kv.Key, kv.Value, device);   // [cip-besleme] which of the board's parts it is
                    list.Add(new Diagnosis(DiagnosisSeverity.Error, "FAILED", $"{part} hasar gördü: {(piece is { } own ? own.Turkish + " " : string.Empty)}{what}",
                        ExplainFailure(m.Compiled, device, stress), FailureSuggestion(m, kv.Key, device, stress), part)
                    {
                        DetailEnglish = ExplainFailureInEnglish(m.Compiled, device, stress),
                        TitleEnglish = piece is { } its ? $"{part} was damaged: {its.English} {(burnt ? "burnt out" : device.Failure == FailureMode.Short ? "failed short" : "failed open (burnt out)")}" : burnt ? $"{part} was damaged: burnt out" : null
                    });
                }

                if (kv.Value.FirstOrDefault() is Multimeter dmm && (dmm.MilliAmpFuseBlown || dmm.AmpFuseBlown))
                {
                    list.Add(new Diagnosis(DiagnosisSeverity.Error, "METER_FUSE", $"{kv.Key}: multimetre sigortası atık",
                        $"{(dmm.MilliAmpFuseBlown ? "mA (F 440 mA)" : "A (F 11 A)")} girişinin sigortası attı; bu girişle akım okunamaz.",
                        "Akım ölçerken multimetreyi devreye SERİ bağlayın, gerilim ölçerken kırmızı probu VΩ girişine takın. Parçayı onararak sigortayı değiştirin.", kv.Key));
                }
            }
        }

        /// <summary>[cip-besleme] What a device inside a board is called ("5 V regülatörü"), or null: not a board's, or one that has no name of its own.</summary>
        private static Told? PieceOf(string refDes, IReadOnlyList<AnalogDevice> board, AnalogDevice device)
        {
            if (device.Id.Length <= refDes.Length + 1 || !board.Any(d => d is ChipLoad)) return null;
            if (device is SubstrateDiode { Chip: { Count: > 0 } its }) return PieceOf(refDes, board, its[0]);   // [ters-besleme]
            string id = device.Id.Substring(refDes.Length + 1);
            return device switch
            {
                ChipLoad _ => ("mikrodenetleyici", "microcontroller"),
                LinearRegulator { OutputVoltage: > 4 } => ("5 V regülatörü", "5 V regulator"),
                LinearRegulator _ or SwitchingRegulator _ => ("3,3 V regülatörü", "3.3 V regulator"),
                Fuse _ or ResettableFuse _ => ("USB sigortası", "USB fuse"),
                UsbPort _ => ("USB portu", "USB port"),
                Diode _ when id is "D1" or "DUSB" => ("USB diyodu", "USB diode"),   // [usb-yolu]
                DigitalPin _ => (id + " pini", "pin " + id),
                _ => (Told?)null
            };
        }

        /// <summary>What a part is called: a world's cable by its own id.</summary>
        private static string Called(string key) => key.StartsWith("cable:", StringComparison.Ordinal) ? key.Substring(6) : key;

        /// <summary>[ariza-api] "Why did it burn", in English: the failure's own words and the cause's.</summary>
        internal static string ExplainFailureInEnglish(CompiledCircuit compiled, AnalogDevice device, StressTracker? stress)
        {
            string cause = Diagnosis.English(Explain(compiled, device, stress, string.Empty, true).Trim());
            string said = (Sentence(device.FailureReasonEnglish, CultureInfo.InvariantCulture) + cause).Trim();
            return said.Length > 0 ? said : Diagnosis.English(Beyond);
        }

        private const string Beyond = "Parça sınır değerlerinin dışında çalıştırıldı.";

        private static string Sentence(string reason, CultureInfo culture) => string.IsNullOrEmpty(reason) ? string.Empty : char.ToUpper(reason[0], culture) + reason.Substring(1) + ". ";

        /// <summary>"Why did it burn": the failure, the peak stress against the rating, and the likely cause.</summary>
        public static string ExplainFailure(CompiledCircuit compiled, AnalogDevice device, StressTracker? stress) =>
            Explain(compiled, device, stress, Sentence(device.FailureReason, RobotTwin.CoreSim.Formats.TextCulture.Turkish)) is { Length: > 0 } said ? said : Beyond;

        private static string Explain(CompiledCircuit compiled, AnalogDevice device, StressTracker? stress, string reason, bool english = false)
        {
            var peaks = stress?.PeaksOf(device.Id).Select(p => p.Stress).ToList() ?? new List<DeviceStress>();
            string Peak(string key, string fallback)
            {
                var s = peaks.Where(p => p.Key == key).OrderByDescending(p => p.Ratio).FirstOrDefault();
                return s.Rating > 0
                    ? english
                        ? I($"{CatalogueEnglish.Of(s.Quantity)} up to {SiValue.Format(s.Value, s.Unit, 3)}, rated {SiValue.Format(s.Rating, s.Unit, 3)} ({s.Ratio:0.0}×).")
                        : I($"{s.Quantity} en çok {SiValue.Format(s.Value, s.Unit, 3)}, anma {SiValue.Format(s.Rating, s.Unit, 3)} ({s.Ratio:0.0}×).")
                    : fallback;
            }

            switch (device)
            {
                case Lamp _:
                    return reason + "Flaman anma geriliminin çok üstünde çalıştırıldı.";
                case GroundCopper _:   // [yanan-acilir]
                    return reason + "Modülün iki toprak bacağı kartında birbirine bağlıdır. Biri beslemenin artısına, öteki eksisine değince akım bu bakırdan geçer.";
                case ResettableFuse r:   // [ptc-sigorta]
                    return reason + $"Kendini sıfırlayan sigorta attıktan sonra devrenin gerilimini tek başına tutar; bu tip {SiValue.Format(r.MaxVoltage, "V")} tutabilir.";
                case HeatedWire { FuseRating: > 0 } f:   // [ariza-api] the library's fuse: it was explained as a resistor
                    return reason + $"Sigorta {SiValue.Format(f.FuseRating, "A")} anma akımının üstündeki akımla eridi. Bu bir koruma: devrede kısa devre ya da aşırı yük var.";
                case HeatedWire _:
                    return reason + "Telden geçen akım onu, havaya verebildiğinden çok ısıttı.";
                case Relay { Burnt: { } gone }:
                    return reason + ContactsWhy(gone);
                case Relay { CoilVoltage: > 0 } r:   // [role-bobini]
                    return reason + $"Bobini {SiValue.Format(r.CoilVoltage, "V")} için sarılmıştır. Üstündeki gerilim onu, havaya verebildiğinden çok ısıttı ve telinin emayesi geçti.";
                case Switch sw:
                    return reason + ContactsWhy(sw);
                case Coil { RatedVoltage: > 0 } wound:   // [bobin-sozu]
                    return reason + $"Bobini {SiValue.Format(wound.RatedVoltage, "V")} için sarılmıştır. Üstündeki gerilim onu, havaya verebildiğinden çok ısıttı ve telinin emayesi geçti.";
                case Coil _:
                    return reason + "Sargının direncinde I²·R kadar güç ısıya döner; anma akımı aşılınca telin lakı yanar.";
                case Resistor r:
                {
                    double p = Math.Abs(r.Power);
                    string pk = Peak("P", p > 0 ? $"Harcanan güç {SiValue.Format(p, "W", 3)}, anma {SiValue.Format(r.PowerRating, "W", 3)}." : string.Empty);
                    return reason + pk + " Direnç, gücü ısıya çevirir; anma gücünü aşınca gövde ısınır, kömürleşir ve açık devre olur. " +
                           "P = V²/R = I²·R: direncin üzerindeki gerilimi azaltın veya daha büyük değer / daha yüksek güçlü direnç kullanın.";
                }

                case Potentiometer _:   // [pot-gucu]
                    return reason + "Akım yolun yalnız bir parçasından geçince ısı o parçada toplanır. Orta uç bir uca yaklaştıkça aradaki direnç azalır ve akım artar.";
                case Inductor _:   // [bobin-akimi]
                    return reason + "Sargının direncinde I²·R kadar güç ısıya döner; anma akımı aşılınca telin lakı yanar.";
                case Led led:
                    return reason + Peak("I", $"LED akımı {SiValue.Format(led.Current, "A", 3)}.") +
                           $" LED nominal {SiValue.Format(led.RatedCurrent, "A")} için yapılmıştır; akım sınırlama direnci olmadan ya da çok küçük dirençle jonksiyon aşırı ısınır ve LED kalıcı olarak söner.";
                case Diode d:
                    return reason + Peak("I", Peak("T", Peak("VR", string.Empty))) +
                           " Diyot ileri yönde anma akımının, ters yönde kırılma geriliminin üzerinde zorlandı.";
                case Capacitor c:
                    return reason + (c.Polarized
                        ? "Elektrolitik kondansatör kutupludur: ters bağlanır ya da anma geriliminin üstüne çıkılırsa içindeki elektrolit gaz yapar, kapak şişer ve patlar."
                        : Peak("V", "Dielektrik, anma gerilimini aşan gerilimde delindi."));
                case Fuse f:
                    return reason + $"Sigorta {SiValue.Format(f.RatedCurrent, "A")} anma akımının üstündeki akımla eridi. Bu bir koruma: devrede kısa devre ya da aşırı yük var.";
                case Bjt q:
                    return reason + Peak("T", Peak("IC", Peak("VCE", string.Empty))) +
                           " Transistörün kayıp gücü P ≈ Vce·Ic'dir; doyuma girmeyen (yarı iletimde çalışan) ya da sınırının üstünde akım çeken transistör ısınır.";
                case Mosfet fet:
                {
                    string drive = Math.Abs(fet.Vgs) < fet.Threshold * 2.0 && !fet.IsFailed
                        ? $" Kapı gerilimi ({SiValue.Format(Math.Abs(fet.Vgs), "V")}) tam iletim için düşük: MOSFET yarı iletimde direnç gibi ısınıyor."
                        : string.Empty;
                    return reason + Peak("T", Peak("VDS", Peak("VGS", string.Empty))) + drive +
                           " Kayıp P ≈ I²·Rds(on) ya da yarı iletimde Vds·Id'dir.";
                }

                case LinearRegulator reg:
                    return reason + Peak("VIN", Peak("T", string.Empty)) +
                           $" Lineer regülatör (Vin − Vout)·I = {SiValue.Format(Math.Max(0, (reg.Vin - reg.Vout) * reg.Current), "W")} gücü ısıya çevirir.";
                case InputPad _:   // [giris-siniri]
                case DigitalPin { Guard: { OverTime: > 0 } or { UnderTime: > 0 } }:
                    return reason + "Bir çipin bacaklarından beslemesine ve toprağına koruma diyotları vardır; akımı yalnız sinyalin kaynağı sınırlar.";
                case DigitalPin { HighSide: { } }:   // [pnp-cikis]
                    return reason + "Çıkış besleme geriliminin üstünde bir gerilimle geriye doğru beslendi: akım, anahtarın gövde diyodundan geçer ve onu yalnız kaynak sınırlar.";
                case DigitalPin pin:
                    return reason + Peak("I", string.Empty) +
                           " Mikrodenetleyici pini en çok 20 mA (mutlak sınır 40 mA) verebilir; LED'i seri dirençle, motor/röle gibi yükleri transistör veya MOSFET ile sürün.";
                case SubstrateDiode { FailureCode: EventCodes.ChipOvervoltage }:   // [yonga-siniri]
                case ChipLoad _:   // [cip-besleme]
                    return reason + "Çipin transistörleri bu gerilimi kesemez: delinirler ve besleme çipin içinden toprağa akar.";
                case SubstrateDiode _:   // [ters-besleme]
                    return reason + "Bir çipin toprağından beslemesine alt katmanının diyodu vardır. Besleme ters bağlanınca bu diyot iletir ve akımı yalnız kaynak sınırlar.";
                case DcMotor motor:
                    return reason + Peak("T", string.Empty) +
                           " Sargı akımı I²·R kadar ısı üretir; motor kilitlenince (stall) akım en yüksek değerine çıkar ve sargı yanar.";
                case AveragedPwmDriver { MaxSupply: > 0 } drv when drv.SupplyVoltage > drv.MaxSupply * 1.15:   // [surucu-gerilim]
                case StepperDriver sd when sd.SupplyVoltage > sd.MaxVmot * 1.15:
                    return reason + "Köprünün transistörleri bu gerilimi kesemez: delinirler ve besleme çipin içinden geçer.";
                case AveragedPwmDriver drv:
                    return reason + Peak("I", string.Empty) + " Motor sürücü sürekli akım sınırının üstünde zorlandı.";
                case Battery b when b.RefusedCharge > b.GivenCharge:   // [pil-sarji]
                    return reason + (b.Rechargeable
                        ? "Dolu pile akım basılmaya devam etti: saklayamadığı yükün gücü ısıya döndü."
                        : "Şarj edilemeyen bir pile akım basıldı: saklayamadığı yükün gücü ısıya döndü.");
                case Battery b:
                    return reason + Peak("I", string.Empty) + $" Pilin iç direnci I²·R ile ısınır; {SiValue.Format(MaxDischargeCurrent(b), "A")} üstündeki sürekli akım pili aşırı ısıtır.";
                default:
                    return reason;
            }
        }

        private static string ContactsWhy(Switch s) =>
            $"Kontaklar en çok {SiValue.Format(s.LargestParted, "A", 3)} akarken ayrıldı. Ayrılırken çıkan ark metali eritir; sönmesi uzadıkça daha çoğunu götürür.";

        private static string FailureSuggestion(Model m, string refDes, AnalogDevice device, StressTracker? stress)
        {
            switch (device)
            {
                case Lamp _:
                    return "Lambayı anma gerilimiyle besleyin.";
                case GroundCopper _:   // [yanan-acilir]
                    return "Modülün bütün toprak bacaklarını aynı toprağa bağlayın. Sonra parçayı onarın.";
                case ResettableFuse r:   // [ptc-sigorta]
                    return $"Bu hatta en çok {SiValue.Format(r.MaxVoltage, "V")} verin ya da daha yüksek gerilimli bir sigorta seçin.";
                case HeatedWire { FuseRating: > 0 }:   // [ariza-api]
                    return "Önce kısa devreyi / aşırı yükü bulun (Arıza tespiti ve multimetre ile), sonra sigortayı değiştirin. Sigortayı büyütmek sorunu gizler.";
                case HeatedWire _:
                    return "Daha kalın bir tel kullanın ya da akımı azaltın; hattın başına telin taşıyabildiği akımda bir sigorta koyun.";
                case Relay { Burnt: null }:   // [role-bobini]
                    return CoilIt + " Sonra parçayı onarın (değiştirin).";
                case Coil _:   // [bobin-sozu]
                    return WoundIt + " Sonra parçayı onarın (değiştirin).";
                case Relay _:
                case Switch _:
                    return "Bu gerilim ve akımı kesebilen bir kontak seçin ya da yükü MOSFET ile anahtarlayın. Bobinli yükün uçlarına ters bir diyot bağlayın. Sonra parçayı onarın (değiştirin).";
                case Resistor r:
                {
                    double peak = stress?.PeaksOf(device.Id).Where(p => p.Stress.Key == "P").Select(p => p.Stress.Value).DefaultIfEmpty(Math.Abs(r.Power)).Max() ?? Math.Abs(r.Power);
                    double need = StandardPower(2.0 * Math.Abs(peak));
                    return $"En az {SiValue.Format(need, "W")}'lık direnç kullanın (2× güvenlik payı) ya da direnç değerini artırarak akımı düşürün. Sonra parçayı onarın (değiştirin).";
                }

                case Potentiometer _:   // [pot-gucu]
                    return DivideIt + " Sonra parçayı onarın (değiştirin).";
                case Inductor _:   // [bobin-akimi]
                    return CarryIt + " Sonra parçayı onarın (değiştirin).";
                case Led _:
                {
                    var (vs, src) = SupplyFor(m, m.Net(refDes, "A"));
                    double vf = m.Num(refDes, "vf", 2.0), iF = m.Num(refDes, "if", 0.02);
                    return vs > vf
                        ? I($"LED'e seri {SiValue.Format(StandardResistor((vs - vf) / iF), "Ω")} direnç ekleyin: R = ({vs:0.##} V − {vf:0.##} V) / {SiValue.Format(iF, "A")}. Sonra LED'i değiştirin (onarın).")
                        : "LED'e seri akım sınırlama direnci ekleyin: R = (Vkaynak − Vf) / If. Sonra LED'i değiştirin (onarın).";
                }

                case Capacitor c when c.Polarized:
                    return "Kondansatörü + ucu yüksek gerilime bakacak şekilde bağlayın ve gerilim değeri devredeki en yüksek gerilimin en az 1.5 katı olanı seçin.";
                case Capacitor _:
                    return "Daha yüksek gerilim değerli kondansatör seçin.";
                case Fuse _:
                    return "Önce kısa devreyi / aşırı yükü bulun (Arıza tespiti ve multimetre ile), sonra sigortayı değiştirin. Sigortayı büyütmek sorunu gizler.";
                case Bjt _:
                case Mosfet _:
                    return "Transistörü tam doyuma/iletime sürün, akımı sınırlayın veya soğutucu ekleyin; endüktif yüklerde serbest dolaşım diyodu kullanın.";
                case LinearRegulator _:
                    return "Giriş gerilimini regülatörün sınırının altında tutun; yüksek giriş/çıkış farkında soğutucu veya anahtarlamalı regülatör kullanın.";
                case InputPad _:   // [giris-siniri]
                case DigitalPin { Guard: { OverTime: > 0 } or { UnderTime: > 0 } }:
                    return "Araya gerilim bölücü ya da seviye dönüştürücü koyun. Sonra parçayı onarın (değiştirin).";
                case DigitalPin { HighSide: { } }:   // [pnp-cikis]
                    return "Çıkışa beslemesinden yüksek gerilim vermeyin. Sonra parçayı onarın (değiştirin).";
                case DigitalPin _:
                    return DriveIt;
                case DcMotor _:
                    return "Motorun kilitlenmesini önleyin, akım sınırlı sürücü kullanın ve anma geriliminde çalıştırın.";
                case AveragedPwmDriver { MaxSupply: > 0 } drv when drv.SupplyVoltage > drv.MaxSupply * 1.15:   // [surucu-gerilim]
                case StepperDriver sd when sd.SupplyVoltage > sd.MaxVmot * 1.15:
                    return "Motor beslemesini düşürün ya da daha yüksek gerilimli bir sürücü kullanın. Sonra parçayı onarın (değiştirin).";
                case SubstrateDiode { FailureCode: EventCodes.ChipOvervoltage }:   // [yonga-siniri]
                    return LowerIt + " Sonra parçayı onarın (değiştirin).";
                case SubstrateDiode _:   // [ters-besleme]
                    return TurnIt + " Sonra parçayı onarın (değiştirin).";
                case ChipLoad _:   // [cip-besleme]
                    return FeedIt + " Sonra kartı onarın (değiştirin).";
                case AveragedPwmDriver _:
                    return "Motorun kilitlenme akımına dayanabilen bir sürücü seçin (ör. BTS7960 / VNH5019) ya da akım sınırlama ekleyin.";
                case Battery b when b.RefusedCharge > b.GivenCharge:   // [pil-sarji]
                    return (b.Rechargeable ? StopIt : PartIt) + " Sonra parçayı onarın (değiştirin).";
                case Battery _:
                    return "Kısa devreyi giderin, deşarj akımını pilin C değerine göre sınırlayın; lityum pillerde koruma devresi (BMS) kullanın.";
                default:
                    return "Parçayı sınırları içinde çalıştırın ve onarın (değiştirin).";
            }
        }

        // ------------------------------------------------------------------ structural rules

        private static bool IsLowImpedance(Model m, SchematicPart part, PartDefinition def, Dictionary<string, string> p, out (string A, string B)[] pairs)
        {
            pairs = Array.Empty<(string, string)>();
            switch (def.Id)
            {
                case "resistor":
                    if (SiValue.Parse(p.TryGetValue("resistance", out var r) ? r : "1k", 1000) > 0.5) return false;
                    pairs = new[] { ("A", "B") };
                    return true;
                case "fuse":
                case "inductor":
                case "ammeter":
                    pairs = def.Id == "ammeter" ? new[] { ("+", "-") } : new[] { ("A", "B") };
                    return true;
                case "button":
                case "switch":
                {
                    bool closed = p.TryGetValue("closed", out var c) && (c == "true" || c == "1" || c == "closed");
                    if (m.Sim != null && m.Compiled?.DevicesOf(part.RefDes).FirstOrDefault() is Switch sw) closed = sw.Closed;
                    if (!closed) return false;
                    pairs = new[] { ("A", "B") };
                    return true;
                }

                case "multimeter":
                    pairs = new[] { ("mA", "COM"), ("A", "COM") };
                    return true;
            }

            return false;
        }

        private static bool GroundOf(string pin) => pin.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9') is "GND" or "AGND";

        /// <summary>[usb-portu] Where a part gives a supply: its plus and its minus pin, several pairs for a board.</summary>
        private static IEnumerable<(string Plus, string Minus)> SupplyEnds(PartDefinition def)
        {
            if (def.Id is "dc-source" or "bench-psu" or "acdc-psu" or "battery") return new[] { ("+", "-") };
            if (def.Id == "regulator") return new[] { ("OUT", "GND") };
            if (def.Symbol != SymbolKind.Board || def.Pins.FirstOrDefault(p => GroundOf(p.Name)) is not { } ground) return Array.Empty<(string, string)>();
            return new[] { "5V", "3V3", "VBUS", "VSYS", "U5V" }.Where(n => def.FindPin(n) != null).Select(n => (n, ground.Name));
        }

        private static void CheckShorts(Model m, List<Diagnosis> list)
        {
            var parent = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string Find(string x)
            {
                while (parent.TryGetValue(x, out var p) && !string.Equals(p, x, StringComparison.OrdinalIgnoreCase)) x = p;
                return x;
            }

            var low = new List<(string RefDes, string Net)>();
            foreach (var (part, def, p) in m.Parts.Values)
            {
                if (!IsLowImpedance(m, part, def, p, out var pairs)) continue;
                foreach (var (a, b) in pairs)
                {
                    string? na = m.Net(part.RefDes, a), nb = m.Net(part.RefDes, b);
                    if (na == null || nb == null) continue;
                    string ra = Find(na), rb = Find(nb);
                    if (!string.Equals(ra, rb, StringComparison.OrdinalIgnoreCase)) parent[ra] = rb;
                    low.Add((part.RefDes, na));
                }
            }

            string Root(string? net) => net == null ? string.Empty : Find(net);

            var told = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (part, def, plusPin, minusPin) in m.Parts.Values.SelectMany(x => SupplyEnds(x.Def).Select(e => (x.Part, x.Def, e.Plus, e.Minus))))
            {
                string? np = m.Net(part.RefDes, plusPin), nn = m.Net(part.RefDes, minusPin);
                if (np == null || nn == null) continue;
                if (m.Conns(np).Count() <= 1 && !string.Equals(np, nn, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.Equals(Root(np), Root(nn), StringComparison.OrdinalIgnoreCase) || !told.Add(part.RefDes + "|" + Root(np))) continue;
                var chain = new List<string> { part.RefDes };
                chain.AddRange(low.Where(x => string.Equals(Root(x.Net), Root(np), StringComparison.OrdinalIgnoreCase)).Select(x => x.RefDes));
                bool direct = string.Equals(np, nn, StringComparison.OrdinalIgnoreCase);
                Told what = def.Id == "regulator" ? ("regülatör çıkışı", "The regulator's output and its ground")
                    : def.Symbol == SymbolKind.Board ? ($"kartın {plusPin} beslemesi", $"The board's {(plusPin == "5V" ? "5 V" : plusPin == "3V3" ? "3.3 V" : plusPin)} supply and its ground") : ("kaynağın + ve − ucu", "The source's + and − terminals");
                string through = string.Join(", ", chain.Skip(1).Distinct());
                var d = new Diagnosis(DiagnosisSeverity.Error, "SUPPLY_SHORT", $"{part.RefDes}: besleme kısa devre",
                    direct
                        ? $"{what.Turkish} aynı hatta ({np}) bağlı: aralarında hiçbir yük yok."
                        : $"{what.Turkish} {through} üzerinden (neredeyse 0 Ω) birbirine bağlı. Kaynak verebildiği bütün akımı verir: sigorta atabilir, pil ısınabilir, iletkenler yanabilir.",
                    "Kablolamayı kontrol edin: + ile − arasında mutlaka bir yük (direnç, LED+direnç, motor...) olmalı. Ampermetre/multimetre akım girişi devreye SERİ bağlanır, kaynağın uçlarına değil.",
                    chain.Distinct().ToArray())
                {
                    Net = np, MarginPercent = -100,
                    DetailEnglish = direct
                        ? $"{what.English} are on the same net ({np}): there is no load between them."
                        : $"{what.English} are joined through {through} (almost 0 Ω). The source gives all the current it can: a fuse may blow, a battery heat up, wires burn."
                };
                list.Add(d);
            }

            // Two stiff supplies with different voltages tied together.
            var byRoot = new Dictionary<string, (double V, Told Src, string Net)>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in m.Supply)
            {
                if (kv.Value.Source.Turkish.EndsWith("hattı", StringComparison.Ordinal)) continue;
                string root = Root(kv.Key);
                if (byRoot.TryGetValue(root, out var other) && Math.Abs(other.V - kv.Value.Volts) > 0.2 && other.Net != kv.Key)
                {
                    list.Add(new Diagnosis(DiagnosisSeverity.Error, "SUPPLY_CONFLICT", "Farklı gerilimli iki kaynak birbirine bağlı",
                        I($"{other.Src.Turkish} ({other.V:0.##} V) ve {kv.Value.Source.Turkish} ({kv.Value.Volts:0.##} V) düşük dirençle birleşiyor: aralarında büyük akım akar."),
                        "Kaynakları ayırın; ortak olan yalnızca GND olmalı.", Head(other.Src.Turkish), Head(kv.Value.Source.Turkish))
                    {
                        DetailEnglish = I($"{other.Src.English} ({other.V:0.##} V) and {kv.Value.Source.English} ({kv.Value.Volts:0.##} V) are joined by a low resistance: a large current flows between them.")
                    });
                }
                else if (!byRoot.ContainsKey(root))
                {
                    byRoot[root] = (kv.Value.Volts, kv.Value.Source, kv.Key);
                }
            }
        }

        private static string Head(string source)
        {
            int cut = source.IndexOfAny(new[] { ' ', '.' });
            return cut > 0 ? source.Substring(0, cut) : source;
        }

        private static (double Volts, Told Source) SupplyFor(Model m, string? net)
        {
            if (net == null) return (double.NaN, Named(string.Empty));
            if (m.Supply.TryGetValue(net, out var s)) return s;
            if (m.McuPins.TryGetValue(net, out var p)) return (p.Volts, Named(p.Source));
            return (double.NaN, Named(string.Empty));
        }

        private static void CheckLeds(Model m, List<Diagnosis> list)
        {
            foreach (var (part, def, p) in m.Parts.Values)
            {
                if (def.Symbol != SymbolKind.Led) continue;
                string? a = m.Net(part.RefDes, "A"), k = m.Net(part.RefDes, "K");
                if (a == null || k == null) continue;
                double vf = SiValue.Parse(p.TryGetValue("vf", out var vfs) ? vfs : "2", 2.0);
                double iF = SiValue.Parse(p.TryGetValue("if", out var ifs) ? ifs : "20m", 0.02);
                var (va, srcA) = SupplyFor(m, a);
                if (!double.IsNaN(va) && m.IsLow(k))
                {
                    bool pin = m.McuPins.ContainsKey(a);
                    double r = Math.Max(1.0, (va - vf) / iF);
                    double rs = StandardResistor(r);
                    double pw = iF * iF * rs;
                    list.Add(new Diagnosis(DiagnosisSeverity.Error, pin ? "LED_ON_PIN" : "LED_NO_RESISTOR",
                        $"{part.RefDes}: akım sınırlama direnci yok",
                        pin
                            ? I($"LED doğrudan {srcA.Turkish} pinine ({va:0.#} V) ve toprağa bağlı. Pin ~{SiValue.Format((va - vf) / 25.0, "A")} vermeye zorlanır: hem LED hem pin (en çok 40 mA) zarar görür.")
                            : I($"LED anodu doğrudan {srcA.Turkish} ({va:0.##} V) hattına, katodu toprağa bağlı. LED'in Vf'si ({vf:0.##} V) kaynaktan küçük; aradaki farkı karşılayacak direnç olmadığından akım yalnızca LED'in iç direnciyle sınırlanır ve LED yanar."),
                        I($"Anoda seri direnç ekleyin: R = ({va:0.##} − {vf:0.##}) V / {SiValue.Format(iF, "A")} = {SiValue.Format(r, "Ω")} → standart {SiValue.Format(rs, "Ω")} ({SiValue.Format(StandardPower(2 * pw), "W")})."),
                        part.RefDes)
                    {
                        Net = a, MarginPercent = -100,
                        DetailEnglish = pin
                            ? I($"The LED is connected straight to the {srcA.English} pin ({va:0.#} V) and to ground. The pin is forced to deliver ~{SiValue.Format((va - vf) / 25.0, "A")}: both the LED and the pin (40 mA at most) are damaged.")
                            : I($"The LED's anode is connected directly to {srcA.English} ({va:0.##} V) and its cathode to ground. The LED's Vf ({vf:0.##} V) is lower than the source; with no resistor to take up the difference, the current is limited only by the LED's internal resistance and the LED burns out.")
                    });
                }

                var (vk, srcK) = SupplyFor(m, k);
                if (!double.IsNaN(vk) && m.IsLow(a) && !m.McuPins.ContainsKey(k))
                {
                    list.Add(new Diagnosis(DiagnosisSeverity.Error, "LED_REVERSED", $"{part.RefDes}: LED ters bağlı",
                        I($"Katot (K) {srcK.Turkish} hattına, anot (A) toprağa bağlı: LED ters kutuplanır ve hiç yanmaz. {vk:0.#} V ters gerilim LED'lerin dayanabildiği ~5 V'u da aşabilir."),
                        "LED'i çevirin: uzun bacak (anot, A) + tarafına, düz kenarlı bacak (katot, K) toprağa.", part.RefDes)
                    {
                        Net = k,
                        DetailEnglish = I($"The cathode (K) is connected to {srcK.English} and the anode (A) to ground: the LED is reverse biased and never lights. {vk:0.#} V of reverse voltage can also exceed the ~5 V LEDs withstand.")
                    });
                }

                if (m.Sim != null && m.Compiled?.DevicesOf(part.RefDes).FirstOrDefault() is Led led && !led.IsFailed && led.Voltage < -1.0)
                {
                    list.Add(new Diagnosis(DiagnosisSeverity.Warning, "LED_REVERSE_BIAS", $"{part.RefDes}: LED ters kutuplanmış",
                        I($"LED üzerinde {led.Voltage:0.00} V ters gerilim var; LED sönük kalır."),
                        "LED'in yönünü kontrol edin (A yüksek, K düşük gerilime).", part.RefDes));
                }
            }
        }

        /// <summary>[ters-fan] A brushless fan or an active buzzer wired backwards: a driver of its own that works one way only.</summary>
        private static void CheckOneWay(Model m, List<Diagnosis> list, string part, bool fan)
        {
            string? plus = m.Net(part, "+"), minus = m.Net(part, "-");
            var (volts, source) = SupplyFor(m, minus);
            bool drawn = !double.IsNaN(volts) && m.IsLow(plus);
            double now = 0, rated = 1;
            if (m.Sim != null)
                switch (m.Compiled?.DevicesOf(part).FirstOrDefault())
                {
                    case Fan f:
                        (now, rated) = (f.Voltage, f.RatedVoltage);
                        break;
                    case Buzzer { IsFailed: false } b:
                        (now, rated) = (b.Voltage, b.RatedCurrent * b.Resistance);
                        break;
                }

            if (!drawn && now > -0.3 * rated) return;
            list.Add(new Diagnosis(DiagnosisSeverity.Error, "PART_REVERSED", fan ? $"{part}: fan ters bağlı" : $"{part}: buzzer ters bağlı",
                (drawn ? I($"− ucu {source.Turkish} ({volts:0.##} V) hattına, + ucu toprağa bağlı.") : I($"Üzerinde {-now:0.00} V ters gerilim var.")) +
                (fan ? " Fanın kendi sürücüsü ters gerilimde çalışmaz: akım çekmez, pervane dönmez." : " Aktif buzzer'ın kendi devresi ters gerilimde çalışmaz: ses vermez."),
                "+ ucunu beslemeye, − ucunu toprağa bağlayın.", part)
            {
                Net = minus,
                DetailEnglish = (drawn ? I($"The − lead is connected to {source.English} ({volts:0.##} V), the + lead to ground.") : I($"It has {-now:0.00} V of reverse voltage across it.")) +
                    (fan ? " The fan's own driver does not work backwards: it draws nothing and the blades stand still." : " An active buzzer's own circuit does not work backwards: it makes no sound.")
            });
        }

        private static void CheckPolarity(Model m, List<Diagnosis> list)
        {
            foreach (var (part, def, p) in m.Parts.Values)
            {
                if (def.Id is "buzzer" or "fan") CheckOneWay(m, list, part.RefDes, def.Id == "fan");
                if (def.Symbol != SymbolKind.PolarCapacitor) continue;
                string? plus = m.Net(part.RefDes, "+"), minus = m.Net(part.RefDes, "-");
                var (vm, src) = SupplyFor(m, minus);
                bool staticReverse = !double.IsNaN(vm) && m.IsLow(plus);
                double vNow = double.NaN;
                if (m.Sim != null && m.Compiled?.DevicesOf(part.RefDes).FirstOrDefault() is Capacitor cap && !cap.IsFailed) vNow = cap.Voltage;
                if (staticReverse || vNow < -0.5)
                {
                    double rating = SiValue.Parse(p.TryGetValue("voltage", out var vr) ? vr : "16", 16);
                    list.Add(new Diagnosis(DiagnosisSeverity.Error, "CAP_REVERSED", $"{part.RefDes}: elektrolitik kondansatör ters bağlı",
                        (staticReverse ? I($"− ucu {src.Turkish} ({vm:0.##} V) hattına, + ucu toprağa bağlı.") : I($"Üzerinde {vNow:0.00} V ters gerilim var.")) +
                        " Elektrolitik kondansatörler ters gerilimde içten ısınır, gaz yapar; kapak şişer ve patlar.",
                        I($"Kondansatörü çevirin: + ucu yüksek gerilime, şeritli (−) ucu toprağa. Anma gerilimi ({rating:0.#} V) devredeki gerilimin ≥1.5 katı olmalı."),
                        part.RefDes)
                    {
                        Net = minus,
                        DetailEnglish = (staticReverse ? I($"The − lead is connected to {src.English} ({vm:0.##} V), the + lead to ground.") : I($"It has {vNow:0.00} V of reverse voltage across it.")) +
                            " Under reverse voltage an electrolytic capacitor heats up inside and makes gas; its cap bulges and it bursts."
                    });
                }
            }
        }

        private enum Drive
        {
            None,
            Driven,
            ThroughOpenSwitch
        }

        private static void CheckFloatingInputs(Model m, List<Diagnosis> list)
        {
            foreach (var (part, def, p) in m.Parts.Values)
            {
                string[] inputs;
                Told kind;
                if (def.Symbol == SymbolKind.Gate)
                {
                    inputs = def.Pins.Where(x => x.Name == "A" || x.Name == "B").Select(x => x.Name).ToArray();
                    kind = ("CMOS lojik girişi", "CMOS logic input");
                }
                else if (def.Symbol == SymbolKind.Nmos || def.Symbol == SymbolKind.Pmos)
                {
                    inputs = new[] { "G" };
                    kind = ("MOSFET kapısı", "MOSFET gate");
                }
                else if (def.Symbol == SymbolKind.OpAmp)
                {
                    inputs = new[] { "IN+", "IN-" };
                    kind = ("op-amp girişi", "op-amp input");
                }
                else if (def.Id == TimerParts.Id)   // [zamanlayici-555] TRIG, and the CMOS one's RESET: the bipolar one's pulls itself high
                {
                    inputs = string.Equals(p.TryGetValue("type", out var type) ? type : null, "cmos", StringComparison.OrdinalIgnoreCase) ? new[] { "TRIG", "THRES", "RESET" } : new[] { "TRIG", "THRES" };
                    kind = ("555 girişi", "555 input");
                }
                else if (def.Symbol == SymbolKind.Board)
                {
                    inputs = def.Pins.Where(x => IsIoPin(x.Name)).Select(x => x.Name).ToArray();
                    kind = ("mikrodenetleyici girişi", "microcontroller input");
                }
                else
                {
                    continue;
                }

                foreach (string pin in inputs)
                {
                    string? net = m.Net(part.RefDes, pin);
                    bool board = def.Symbol == SymbolKind.Board;
                    if (net == null) continue;
                    var others = m.Conns(net).Where(c => !(string.Equals(c.RefDes, part.RefDes, StringComparison.OrdinalIgnoreCase) && c.Pin == pin)).ToList();
                    if (board)
                    {
                        // Unused board pins are normal; only pins wired to a switch without a pull resistor matter.
                        if (!others.Any(c => IsSwitch(m, c.RefDes))) continue;
                        var mode = (m.Compiled?.DevicesOf(part.RefDes).OfType<DigitalPin>().FirstOrDefault(d => d.Id.EndsWith("." + pin, StringComparison.OrdinalIgnoreCase)))?.Mode;
                        if (mode == PinMode.InputPullup || mode == PinMode.OutputHigh || mode == PinMode.OutputLow) continue;
                    }

                    if (others.Count == 0 && !m.IsGround(net) && !m.Supply.ContainsKey(net))
                    {
                        if (board) continue;
                        list.Add(new Diagnosis(def.Symbol == SymbolKind.OpAmp ? DiagnosisSeverity.Warning : DiagnosisSeverity.Warning, "FLOATING_INPUT",
                            $"{part.RefDes}.{pin}: {kind.Turkish} boşta",
                            def.Symbol == SymbolKind.Nmos || def.Symbol == SymbolKind.Pmos
                                ? "Kapı hiçbir yere bağlı değil. MOSFET kapısı bir kondansatördür: boşta kalınca statik yükle rastgele açılır/kapanır ve yarı iletimde ısınabilir."
                                : $"{kind.Turkish.Substring(0, 1).ToUpper(RobotTwin.CoreSim.Formats.TextCulture.Turkish) + kind.Turkish.Substring(1)} hiçbir yere bağlı değil. CMOS girişler çok yüksek empedanslıdır; boşta kalınca gürültüyle rastgele 0/1 okur ve fazladan akım çeker.",
                            def.Symbol == SymbolKind.Nmos || def.Symbol == SymbolKind.Pmos
                                ? "Kapı ile source arasına 10–100 kΩ direnç ekleyin ve kapıyı bir sürücüye bağlayın."
                                : "Kullanılmayan girişi GND'ye veya VCC'ye bağlayın; sinyal girişine 10 kΩ pull-up/pull-down ekleyin.",
                            part.RefDes)
                        {
                            Net = net, TitleEnglish = $"{part.RefDes}.{pin}: {kind.English} left floating",
                            DetailEnglish = def.Symbol == SymbolKind.Nmos || def.Symbol == SymbolKind.Pmos
                                ? "The gate is connected to nothing. A MOSFET's gate is a capacitor: left floating, stray charge turns it on and off at random, and it can heat up half on."
                                : $"The {kind.English} is connected to nothing. Such inputs have a very high impedance; left floating they read 0 or 1 at random from noise and draw extra current."
                        });
                        continue;
                    }

                    var drive = Reach(m, net, part.RefDes, pin, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                    if (drive == Drive.Driven) continue;
                    string sw = others.Select(c => c.RefDes).FirstOrDefault(r => IsSwitch(m, r)) ?? string.Empty;
                    list.Add(new Diagnosis(DiagnosisSeverity.Warning, "FLOATING_INPUT",
                        $"{part.RefDes}.{pin}: {kind.Turkish} {(drive == Drive.ThroughOpenSwitch ? "anahtar açıkken boşta kalıyor" : "tanımsız seviyede")}",
                        drive == Drive.ThroughOpenSwitch
                            ? $"Giriş yalnızca {(sw.Length > 0 ? sw : "anahtar")} kapalıyken bir gerilime bağlanıyor; açıkken hiçbir şey seviyesini belirlemiyor (pull-up/pull-down direnci yok). Okunan değer rastgele değişir."
                            : "Bu hatta girişi bir seviyeye çeken direnç ya da sürücü yok.",
                        board
                            ? "pinMode(pin, INPUT_PULLUP) kullanın (buton GND'ye bağlıyken) ya da pinden GND'ye 10 kΩ pull-down direnci ekleyin."
                            : def.Symbol == SymbolKind.Nmos || def.Symbol == SymbolKind.Pmos
                                ? "Kapıdan source'a 10–100 kΩ direnç ekleyin: sürücü kapalıyken MOSFET kesin olarak kapanır."
                                : "Girişten GND'ye (veya VCC'ye) 10 kΩ pull-down (pull-up) direnci ekleyin.",
                        part.RefDes, sw)
                    {
                        Net = net, TitleEnglish = $"{part.RefDes}.{pin}: {kind.English} {(drive == Drive.ThroughOpenSwitch ? "floats while the switch is open" : "has no defined level")}",
                        DetailEnglish = drive == Drive.ThroughOpenSwitch
                            ? $"The input is tied to a voltage only while {(sw.Length > 0 ? sw : "the switch")} is closed; while it is open nothing sets its level (there is no pull-up or pull-down resistor). What is read changes at random."
                            : "Nothing on this net pulls the input to a level: no resistor, no driver."
                    });
                }
            }
        }

        private static bool IsSwitch(Model m, string refDes)
        {
            var def = m.Def(refDes);
            return def != null && (def.Symbol == SymbolKind.PushButton || def.Symbol == SymbolKind.Switch);
        }

        /// <summary>Does anything give this net a DC level? Open switches are crossed but remembered.</summary>
        private static Drive Reach(Model m, string net, string selfRef, string selfPin, HashSet<string> visited)
        {
            if (!visited.Add(net)) return Drive.None;
            if (m.IsGround(net) || m.Supply.ContainsKey(net)) return Drive.Driven;
            var result = Drive.None;
            foreach (var c in m.Conns(net))
            {
                if (string.Equals(c.RefDes, selfRef, StringComparison.OrdinalIgnoreCase) && c.Pin == selfPin) continue;
                var def = m.Def(c.RefDes);
                if (def == null) continue;
                switch (def.Symbol)
                {
                    case SymbolKind.Capacitor:
                    case SymbolKind.PolarCapacitor:
                        continue;
                    case SymbolKind.Gate when c.Pin == "A" || c.Pin == "B":
                    case SymbolKind.Nmos when c.Pin == "G":
                    case SymbolKind.Pmos when c.Pin == "G":
                    case SymbolKind.OpAmp when c.Pin.StartsWith("IN", StringComparison.Ordinal):
                        continue;
                    case SymbolKind.Board when IsIoPin(c.Pin):
                    {
                        // A board pin drives only when the firmware makes it an output or pull-up.
                        var pinDev = m.Compiled?.DevicesOf(c.RefDes).OfType<DigitalPin>().FirstOrDefault(d => d.Id.EndsWith("." + c.Pin, StringComparison.OrdinalIgnoreCase));
                        if (pinDev != null && pinDev.Mode != PinMode.Input) return Drive.Driven;
                        continue;
                    }

                    case SymbolKind.PushButton:
                    case SymbolKind.Switch:
                    {
                        bool closed = m.Compiled?.DevicesOf(c.RefDes).FirstOrDefault() is Switch sw && sw.Closed;
                        string otherPin = c.Pin == "A" ? "B" : "A";
                        string? other = m.Net(c.RefDes, otherPin);
                        if (other == null) continue;
                        var through = Reach(m, other, c.RefDes, otherPin, visited);
                        if (through == Drive.Driven) result = closed ? Drive.Driven : Drive.ThroughOpenSwitch;
                        if (result == Drive.Driven) return result;
                        continue;
                    }

                    default:
                        return Drive.Driven;
                }
            }

            return result;
        }

        /// <summary>The leads of a part's windings: a motor's, a relay's, a solenoid's, the coils of a machine's valve.</summary>
        private static IEnumerable<(string A, string B)> Windings(PartDefinition def, IReadOnlyDictionary<string, string> p)
        {
            if (def.MotorLeads is { } motor) return new[] { motor };
            if (def.Symbol == SymbolKind.Relay) return new[] { ("COIL1", "COIL2") };
            bool two = p.TryGetValue("valve", out var valve) && valve == CellParts.ValveDouble;
            return def.Id switch
            {
                "coil" => new[] { ("1", "2") },
                "solenoid" or "solenoid-valve" or "electromagnet" => new[] { ("+", "-") },   // [sargi-enduktans]
                CellParts.CylinderId or CellParts.RotaryId => two ? new[] { ("SOL", "GND"), ("SOL2", "GND") } : new[] { ("SOL", "GND") },   // [valf-bobini]
                CellParts.HydraulicCylinderId => new[] { ("SOLA", "GND"), ("SOLB", "GND") },
                _ => Array.Empty<(string, string)>()
            };
        }

        private static void CheckMotorsAndCoils(Model m, List<Diagnosis> list)
        {
            foreach (var (part, def, p) in m.Parts.Values)
            foreach (var (pa, pb) in Windings(def, p))
            {
                bool motor = def.MotorLeads != null;
                bool relay = def.Symbol == SymbolKind.Relay;
                string? na = m.Net(part.RefDes, pa), nb = m.Net(part.RefDes, pb);
                if (na == null || nb == null) continue;

                double istall = motor ? SiValue.Parse(p.TryGetValue("istall", out var s) ? s : "1.5", 1.5) : 0.0;
                var told = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // both leads of a motor may hang on one driver
                foreach (var net in new[] { na, nb })
                {
                    if (motor && m.McuPins.TryGetValue(net, out var mcu))
                    {
                        list.Add(new Diagnosis(DiagnosisSeverity.Error, "MOTOR_ON_PIN", $"{part.RefDes}: motor doğrudan mikrodenetleyici pinine bağlı",
                            $"{mcu.Source} pini en çok 40 mA verir; motor kalkışta {SiValue.Format(istall, "A")}'e kadar akım ister. Pin yanar, motor dönmez.",
                            "Motoru bir MOSFET/transistör ya da motor sürücü (TB6612, L298N) üzerinden sürün; serbest dolaşım diyodu ekleyin.",
                            part.RefDes, Head(mcu.Source)) { Net = net, MarginPercent = (1 - istall / 0.04) * 100 });
                    }

                    foreach (var c in m.Conns(net))
                    {
                        var d = m.Def(c.RefDes);
                        if (d == null) continue;
                        if (motor && (d.Id == "motor-driver" && c.Pin == "OUT" || d.Id == "flight-controller" && c.Pin.StartsWith("M", StringComparison.Ordinal) || BridgeParts.IsOutput(d.Id, c.Pin)))
                        {
                            double imax = d.Id == "flight-controller" ? 4.0 : m.Num(c.RefDes, "imax", 1.2);
                            if (istall > imax && told.Add(c.RefDes))
                            {
                                list.Add(new Diagnosis(DiagnosisSeverity.Warning, "DRIVER_STALL", $"{part.RefDes}: kilitlenme akımı sürücü sınırının üstünde",
                                    $"Motorun kilitlenme (stall) akımı {SiValue.Format(istall, "A")}, {c.RefDes} sürücüsünün sürekli akımı {SiValue.Format(imax, "A")}. Kalkışta ve motor zorlanınca sürücü aşırı ısınır.",
                                    "Daha yüksek akımlı sürücü seçin ya da motoru yumuşak kalkışla (PWM rampası) sürün.",
                                    part.RefDes, c.RefDes) { Net = net, MarginPercent = (1 - istall / imax) * 100 });
                            }
                        }
                    }
                }

                // Switched by a transistor without a flyback diode across it.
                bool switched = new[] { na, nb }.Any(n => !m.IsGround(n) && m.Conns(n).Any(c =>
                {
                    var d = m.Def(c.RefDes);
                    return d != null && (d.Symbol == SymbolKind.Nmos && c.Pin == "D" || d.Symbol == SymbolKind.Pmos && c.Pin == "D" ||
                                         (d.Symbol == SymbolKind.Npn || d.Symbol == SymbolKind.Darlington) && c.Pin == "C" || d.Symbol == SymbolKind.Pnp && c.Pin == "C");
                }));
                bool diode = m.Parts.Values.Any(x =>
                    (x.Def.Symbol == SymbolKind.Diode || x.Def.Symbol == SymbolKind.Schottky) &&
                    (m.Net(x.Part.RefDes, "A") == na && m.Net(x.Part.RefDes, "K") == nb || m.Net(x.Part.RefDes, "A") == nb && m.Net(x.Part.RefDes, "K") == na));
                if (switched && !diode)
                {
                    list.Add(new Diagnosis(DiagnosisSeverity.Warning, "NO_FLYBACK", $"{part.RefDes}: serbest dolaşım (flyback) diyodu yok",
                        $"{(motor ? "Motor" : relay ? "Röle bobini" : "Bobin")} bir transistörle anahtarlanıyor. Transistör kesime gittiğinde bobin akımı aniden kesilemez; L·di/dt gerilim sıçraması transistörü delebilir.",
                        $"{part.RefDes} uçlarına ters yönde bir diyot (1N4007 / 1N5819) bağlayın: katot + tarafına.", part.RefDes)
                    {
                        DetailEnglish = $"{(motor ? "The motor" : relay ? "The relay's coil" : "The coil")} is switched by a transistor. When the transistor turns off, the coil's current can't stop at once; the L·di/dt voltage spike can break the transistor down."
                    });
                }
            }
        }

        /// <summary>[surucu-koruma] A driver chip that turned its outputs off to save itself: the motor stands or jerks, and nothing is broken.</summary>
        private static void CheckDriverChips(Model m, List<Diagnosis> list)
        {
            foreach (var (part, def, _) in m.Parts.Values)   // [cift-kopru]
                if (def.Id == BridgeParts.Tb6612Id && !m.Conns(m.Net(part.RefDes, "STBY")).Any(c => !c.RefDes.Equals(part.RefDes, StringComparison.OrdinalIgnoreCase)))
                    list.Add(new Diagnosis(DiagnosisSeverity.Warning, "DRIVER_ASLEEP", $"{part.RefDes}: STBY bağlı değil",
                        "STBY'ı çip içeriden toprağa çeker: HIGH olmadıkça bütün çıkışlar açık kalır, motorlar dönmez.",
                        "STBY'ı VCC'ye bağlayın ya da kartın bir pinine bağlayıp yazılımda HIGH yapın.", part.RefDes));

            foreach (var (part, def, _) in m.Parts.Values)   // [surucu-uyku]
            {
                bool down = def.Id == MotionParts.Drv8825Id;
                if (!down && def.Id != MotionParts.A4988Id) continue;
                string? rst = m.Net(part.RefDes, "RST"), slp = m.Net(part.RefDes, "SLP");
                bool Held(string? net) => m.Conns(net).Any(c => !c.RefDes.Equals(part.RefDes, StringComparison.OrdinalIgnoreCase));
                bool reset = !Held(rst) && (down || rst == null || rst != slp), sleep = down && !Held(slp);
                if (!reset && !sleep) continue;
                string pins = reset && sleep ? "RST, SLP" : reset ? "RST" : "SLP";
                list.Add(new Diagnosis(DiagnosisSeverity.Warning, "DRIVER_ASLEEP", $"{part.RefDes}: {pins} bağlı değil",
                    down ? "Çip RST ile SLP'yi içeriden toprağa çeker: ikisi de HIGH olmadıkça çıkışları kapalı kalır, motor dönmez."
                        : "Bu kartta RST'yi HIGH yapan bir şey yoktur: boştayken çip sıfırlamada kalır, motor dönmez.",
                    down ? "RST ile SLP'yi 3,3–5 V'a ya da kartın bir pinine bağlayın." : "RST'yi yanındaki SLP'ye ya da VDD'ye bağlayın.", part.RefDes)
                {
                    TitleEnglish = $"{part.RefDes}: {pins} not connected",
                    DetailEnglish = down ? "The chip pulls RST and SLP to ground inside: unless both are HIGH its outputs stay off and the motor doesn't turn."
                        : "Nothing on this board makes RST HIGH: left open, the chip stays in reset and the motor doesn't turn."
                });
            }

            foreach (var (part, def, _) in m.Parts.Values)   // [surucu-kisa]
            {
                string[]? outputs = def.Id == MotionParts.A4988Id ? new[] { "1A", "1B", "2A", "2B" }
                    : def.Id is MotionParts.Drv8825Id or MotionParts.Tmc2209Id ? new[] { "A1", "A2", "B1", "B2" } : null;
                if (outputs == null) continue;
                foreach (var joined in outputs.Where(p => m.Net(part.RefDes, p) != null).GroupBy(p => m.Net(part.RefDes, p)!, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                {
                    string tr = string.Join(", ", joined.Take(joined.Count() - 1)) + " ve " + joined.Last(), en = string.Join(", ", joined.Take(joined.Count() - 1)) + " and " + joined.Last();
                    list.Add(new Diagnosis(DiagnosisSeverity.Error, "PINS_JOINED", $"{part.RefDes}: {tr} çıkışları birleşik",
                        "Sürücünün akımı sargıdan değil, çıkışları birleştiren kablodan geçer: motor dönmez.", "Uçları birleştiren kabloyu kaldırın ya da başka yerden geçirin.", part.RefDes)
                    {
                        Net = joined.Key, TitleEnglish = $"{part.RefDes}: outputs {en} joined",
                        DetailEnglish = "The driver's current runs through the wire that joins its outputs, not through a winding: the motor doesn't turn."
                    });
                }
            }

            foreach (var (part, def, _) in m.Parts.Values)   // [surucu-kilidi]
            {
                if (def.Id is not (MotionParts.A4988Id or MotionParts.Drv8825Id or MotionParts.Tmc2209Id)) continue;
                string[] outputs = def.Id == MotionParts.A4988Id ? new[] { "1A", "1B", "2A", "2B" } : new[] { "A1", "A2", "B1", "B2" };
                string supply = def.Id == MotionParts.Tmc2209Id ? "VM" : "VMOT";
                bool told = false;
                foreach (string pin in outputs)
                {
                    if (m.Net(part.RefDes, pin) is not { } net) continue;
                    bool On(string other) => string.Equals(m.Net(part.RefDes, other), net, StringComparison.OrdinalIgnoreCase);
                    if (!On("GND") && !On("GND2") && !On(supply)) continue;
                    list.Add(Shorted(part.RefDes, def.Id, pin, On(supply) ? OutputShort.ToSupply : OutputShort.ToGround, pin));
                    told = true;
                }

                if (told || !(m.Sim?.Time > 0) || m.Compiled?.DevicesOf(part.RefDes).OfType<StepperDriver>().FirstOrDefault(d => !d.IsFailed) is not { Short: not OutputShort.None } chip) continue;
                if (chip.Short != OutputShort.AcrossPhase || !string.Equals(m.Net(part.RefDes, outputs[chip.ShortedOutput]), m.Net(part.RefDes, outputs[chip.ShortedOutput ^ 1]), StringComparison.OrdinalIgnoreCase))   // (else PINS_JOINED tells it)
                    list.Add(Shorted(part.RefDes, def.Id, outputs[chip.ShortedOutput], chip.Short, outputs[chip.ShortedOutput ^ 1]));
            }

            if (m.Sim == null || m.Compiled == null) return;
            foreach (var (part, _, _) in m.Parts.Values)   // [sinir-adim]
            {
                if (m.Sim.Time <= 0 || m.Compiled.DevicesOf(part.RefDes).OfType<StepperDriver>().FirstOrDefault(d => !d.IsFailed) is not { } step) continue;
                // [surucu-uyanma] one that falls and comes back again and again is a weak supply; one that fell once and stayed down was switched off
                if (step.Lockouts > 1 || step.Lockouts == 1 && !step.SupplyMissing)
                {
                    string least = I($"{step.MinimumVmot:0.##} V");
                    list.Add(new Diagnosis(DiagnosisSeverity.Warning, "SUPPLY_DIPS", $"{part.RefDes}: beslemesi düşüyor",
                        (step.Lockouts == 1 ? $"Motor beslemesi {least} altına düştü" : $"Motor beslemesi {step.Lockouts} kez {least} altına düştü") + "; sürücü çıkışlarını kapattı.",
                        "Motor beslemesini güçlendirin ya da sürücünün akım sınırını düşürün.", part.RefDes)
                    {
                        TitleEnglish = $"{part.RefDes}: supply dips",
                        DetailEnglish = (step.Lockouts == 1 ? $"Its motor supply fell below {least}" : $"Its motor supply fell below {least} {step.Lockouts} times") + "; the driver turned its outputs off."
                    });
                }
                else if (step.SupplyMissing)
                    list.Add(new Diagnosis(DiagnosisSeverity.Error, "DRIVER_NO_SUPPLY", $"{part.RefDes}: motor beslemesi yetersiz",
                        I($"Sürücünün motor beslemesi {Math.Max(0, step.SupplyVoltage):0.0} V; en az {step.MinimumVmot:0.##} V olmadan bütün çıkışlarını kapalı tutar."),
                        "Motor beslemesini bağlayın ya da yükseltin.", part.RefDes)
                    {
                        TitleEnglish = $"{part.RefDes}: motor supply too low",
                        DetailEnglish = I($"The driver's motor supply is {Math.Max(0, step.SupplyVoltage):0.0} V; under {step.MinimumVmot:0.##} V it keeps all its outputs off.")
                    });
                if (step.LogicMissing)
                    list.Add(new Diagnosis(DiagnosisSeverity.Error, "DRIVER_NO_LOGIC", $"{part.RefDes}: mantık beslemesi yok",
                        "Sürücünün mantık beslemesi 3 V'un altında: bütün çıkışlarını kapalı tutar.", "Mantık besleme ayağına (VDD, VIO) 3,3–5 V verin.", part.RefDes));
                if (step.InThermalShutdown)
                    list.Add(new Diagnosis(DiagnosisSeverity.Error, "DRIVER_THERMAL", $"{part.RefDes}: termal kapanmada",
                        I($"Sürücünün jonksiyonu {step.ShutdownC:0} °C'ye ulaştı; çıkışlarını kapattı, {step.ShutdownC - 15:0} °C'ye soğuyunca açar."),
                        "Sürücünün akım sınırını düşürün ya da sürücüyü soğutun.", part.RefDes));
            }

            foreach (var (part, _, _) in m.Parts.Values)
            {
                if (m.Sim.Time > 0 && m.Compiled.DevicesOf(part.RefDes).OfType<AveragedPwmDriver>().FirstOrDefault(d => d.LogicMissing) is { } dead)
                    list.Add(new Diagnosis(DiagnosisSeverity.Error, "DRIVER_NO_LOGIC", $"{part.RefDes}: mantık beslemesi yok",
                        I($"Sürücünün mantık beslemesi {Math.Max(0, dead.LogicSupply):0.0} V; en az {dead.LogicOn:0.0} V olmadan bütün çıkışlarını kapalı tutar."),
                        "TB6612FNG'de VCC'ye 3,3–5 V verin. L298N kartında 5 V köprüsünü takın ya da 5V ucuna 5 V verin.", part.RefDes));

                AveragedPwmDriver? tripped = null, hot = null;
                foreach (var d in m.Compiled.DevicesOf(part.RefDes))
                {
                    if (d is not AveragedPwmDriver half) continue;
                    if (half.InCurrentShutdown) tripped = half;
                    if (half.InThermalShutdown && (hot == null || half.Thermal.TemperatureC > hot.Thermal.TemperatureC)) hot = half;
                }

                if (hot != null)
                    list.Add(new Diagnosis(DiagnosisSeverity.Error, "DRIVER_THERMAL", $"{part.RefDes}: termal kapanmada",
                        I($"Sürücünün jonksiyonu {hot.ShutdownTempC:0} °C'ye ulaştı; çıkışlarını kapattı, {hot.ShutdownTempC - hot.ShutdownHysteresis:0} °C'ye soğuyunca açar."),
                        "Motorun yükünü azaltın, sürücüyü soğutun veya daha düşük dirençli bir sürücü kullanın.", part.RefDes));
                else if (tripped != null)
                    list.Add(new Diagnosis(DiagnosisSeverity.Error, "DRIVER_TRIP", $"{part.RefDes}: aşırı akımda kapanıyor",
                        I($"Çıkış akımı {tripped.OverCurrentTrip:0.##} A'e ulaşınca sürücü köprüyü kapatıyor ve {tripped.OverCurrentRetry * 1e3:0.##} ms sonra yeniden deniyor. Motor kilitli ya da çıkış kısa devre."),
                        "Motorun önünü açın, çıkıştaki kısa devreyi giderin ya da daha yüksek akımlı bir sürücü kullanın.", part.RefDes));
            }
        }

        /// <summary>[surucu-kilidi] A stepper driver's shorted output, and what its chip does about it.</summary>
        private static Diagnosis Shorted(string refdes, string chip, string pin, OutputShort to, string other)
        {
            bool allegro = chip == MotionParts.A4988Id, locks = chip == MotionParts.Drv8825Id || allegro && to == OutputShort.ToGround;
            string trip = allegro ? "2.1" : "3", by = allegro ? "SLP" : "RST", supply = allegro ? "VDD" : "VMOT";
            return new Diagnosis(DiagnosisSeverity.Error, "DRIVER_SHORT",
                refdes + ": " + (to == OutputShort.AcrossPhase ? $"{pin} ile {other} çıkışları" : $"{pin} çıkışı {(to == OutputShort.ToGround ? "toprağa" : "beslemeye")}") + " kısa devre",
                locks ? $"Çip bu kısa devrede {trip.Replace('.', ',')} A'de köprülerini kapatır; {by} ucu alçalıp yükselene ya da {supply} kesilene kadar açmaz."
                    : "Sürücünün akımı motordan değil, kısa devreden geçer.",
                "Çıkışı kısa devre eden bağlantıyı kaldırın, sonra sürücüyü sıfırlayın.", refdes)
            {
                TitleEnglish = refdes + ": " + (to == OutputShort.AcrossPhase ? $"outputs {pin} and {other} are shorted" : $"output {pin} is shorted to {(to == OutputShort.ToGround ? "ground" : "its supply")}"),
                DetailEnglish = locks ? $"At this short the chip turns its bridges off at {trip} A and keeps them off until {by} goes low and high again or {supply} is removed."
                    : "The driver's current runs through the short, not through the motor."
            };
        }

        private static void CheckRegulators(Model m, List<Diagnosis> list, double ambientC)
        {
            foreach (var (part, def, p) in m.Parts.Values)
            {
                if (def.Id != "regulator") continue;
                double vout = SiValue.Parse(p.TryGetValue("vout", out var vo) ? vo : "5", 5);
                double drop = SiValue.Parse(p.TryGetValue("dropout", out var dr) ? dr : "2", 2);
                double vinMax = SiValue.Parse(p.TryGetValue("vinmax", out var vm) ? vm : "35", 35);
                double rth = SiValue.Parse(p.TryGetValue("rth", out var rt) ? rt : "65", 65);
                var reg = m.Compiled?.DevicesOf(part.RefDes).FirstOrDefault() as LinearRegulator;
                double vin = m.Sim != null && reg != null ? reg.Vin : SupplyFor(m, m.Net(part.RefDes, "IN")).Volts;
                if (double.IsNaN(vin)) continue;
                if (vin > 0.5 && vin < vout + drop)
                {
                    list.Add(new Diagnosis(DiagnosisSeverity.Warning, "REG_DROPOUT", $"{part.RefDes}: regülatör düşme geriliminde",
                        I($"Giriş {vin:0.00} V; {vout:0.##} V çıkış için en az {vout + drop:0.##} V gerekir (düşme gerilimi {drop:0.##} V). Çıkış {(reg != null && m.Sim != null ? reg.Vout.ToString("0.00", Inv) + " V'a" : "ayarın altına")} düşer ve girişteki dalgalanmayı geçirir."),
                        I($"Girişi en az {vout + drop + 0.5:0.#} V yapın ya da düşük düşmeli (LDO) bir regülatör kullanın."),
                        part.RefDes)
                    {
                        MarginPercent = (vin / (vout + drop) - 1) * 100,
                        DetailEnglish = I($"The input is {vin:0.00} V; an output of {vout:0.##} V needs at least {vout + drop:0.##} V (dropout {drop:0.##} V). The output falls {(reg != null && m.Sim != null ? "to " + reg.Vout.ToString("0.00", Inv) + " V" : "below its setting")} and lets the input's ripple through.")
                    });
                }

                if (vin > vinMax)
                {
                    list.Add(new Diagnosis(DiagnosisSeverity.Error, "REG_OVERVOLTAGE", $"{part.RefDes}: giriş gerilimi sınırın üstünde",
                        I($"Giriş {vin:0.0} V, regülatörün en yüksek giriş gerilimi {vinMax:0.#} V."),
                        "Giriş gerilimini düşürün veya daha yüksek gerilimli regülatör seçin.", part.RefDes) { MarginPercent = (1 - vin / vinMax) * 100 });
                }

                if (reg != null && m.Sim != null && reg.Current > 1e-3)
                {
                    double tj = ambientC + reg.Power * rth;
                    if (reg.InThermalShutdown)
                    {
                        list.Add(new Diagnosis(DiagnosisSeverity.Error, "REG_THERMAL", $"{part.RefDes}: termal kapanmada",
                            I($"Kayıp güç {SiValue.Format(reg.Power, "W")}: jonksiyon {reg.ShutdownTempC:0} °C'ye ulaştı ve regülatör çıkışı kapattı."),
                            "Soğutucu ekleyin, giriş-çıkış farkını azaltın veya anahtarlamalı (buck) regülatör kullanın.", part.RefDes));
                    }
                    else if (tj > 125)
                    {
                        list.Add(new Diagnosis(DiagnosisSeverity.Warning, "REG_HEATSINK", $"{part.RefDes}: soğutucu gerekli",
                            I($"Kayıp güç (Vin − Vout)·I = {SiValue.Format(reg.Power, "W")}; soğutucusuz Rth = {rth:0} K/W ile kalıcı jonksiyon sıcaklığı ≈ {tj:0} °C olur (sınır ~125–{reg.ShutdownTempC:0} °C)."),
                            I($"Soğutucu kullanın (gerekli toplam Rth < {(125 - ambientC) / Math.Max(1e-3, reg.Power):0} K/W) veya giriş gerilimini düşürün."),
                            part.RefDes) { MarginPercent = (1 - (tj - ambientC) / (reg.ShutdownTempC - ambientC)) * 100 });
                    }
                }
            }
        }

        /// <summary>
        /// [besleme-araligi] The parts whose supply was outside what their sheets give: above it, never up to it, or falling under it while they ran.
        /// The run told each as an event as it came; what was wrong with the circuit did not name them. A part without any supply is no more than
        /// switched off, and what is a hundredth outside, or falls by less than a twentieth, is no fault.
        /// </summary>
        private static void CheckSupplies(Sandbox.SupplyMonitor supply, double time, List<Diagnosis> list)
        {
            foreach (var w in supply.Watches)
            {
                string least = I($"{w.Rating.Min:0.0#} V"), most = I($"{w.Rating.Max:0.0#} V"), pin = w.Rating.Pin;
                if (w.MaxSeen > w.Rating.Max + Sandbox.SupplyMonitor.Hysteresis(w.Rating.Max))
                {
                    string saw = I($"{w.MaxSeen:0.0#} V");
                    Say(DiagnosisSeverity.Error, "SUPPLY_HIGH", "besleme gerilimi yüksek", "supply too high", $"{pin} ayağı {saw} gördü; parça en çok {most} kaldırır.",
                        $"Its {pin} pin was given {saw}; the part takes at most {most}.", LowerIt);
                }

                if (!w.Ready && time >= 0.1 && w.MaxSeen >= 0.5 && w.MaxSeen < w.Rating.Min - Sandbox.SupplyMonitor.Hysteresis(w.Rating.Min))
                {
                    string saw = I($"{w.MaxSeen:0.0#} V");
                    Say(DiagnosisSeverity.Error, "SUPPLY_LOW", "beslemesi yetmiyor", "supply too low", $"{pin} ayağı en çok {saw} gördü; parça en az {least} ister.",
                        $"Its {pin} pin had at most {saw}; the part needs at least {least}.", "Besleme gerilimini yükseltin.");
                }

                double depth = w.Lowest;
                if (depth < 0.95 * w.Rating.Min)   // an SG90 on five volts is at 4.77 of its 4.8 at every move
                {
                    string lowest = I($"{depth:0.0#} V");
                    Say(DiagnosisSeverity.Warning, "SUPPLY_DIPS", "beslemesi düşüyor", "supply dips", w.BrownOuts == 1 ? $"{pin} ayağı {least} altına düştü, en düşüğü {lowest}." : $"{pin} ayağı {w.BrownOuts} kez {least} altına düştü, en düşüğü {lowest}.",
                        w.BrownOuts == 1 ? $"Its {pin} pin fell below {least}, to {lowest} at the lowest." : $"Its {pin} pin fell below {least} {w.BrownOuts} times, to {lowest} at the lowest.", "Beslemeyi güçlendirin: ayrı bir regülatör, daha kalın kablo ya da parçanın yanına kondansatör.");
                }

                void Say(DiagnosisSeverity severity, string code, string title, string titleEnglish, string detail, string detailEnglish, string suggestion) =>
                    list.Add(new Diagnosis(severity, code, $"{w.Ref}: {title}", detail, suggestion, w.Ref) { TitleEnglish = $"{w.Ref}: {titleEnglish}", DetailEnglish = detailEnglish });
            }
        }

        /// <summary>
        /// [ters-besleme] The parts whose supply is the wrong way round: as a run had it, or before any run as the drawing says it (its supply pin on
        /// the ground, its ground pin on a supply).
        /// </summary>
        private static void CheckReversedSupplies(Model m, List<Diagnosis> list)
        {
            if (m.Compiled == null) return;
            bool ran = m.Sim is { Time: > 0 };
            foreach (var kv in m.Compiled.DevicesByPart)
            {
                // a board fed backwards at its input has its other lines pulled after it: the one furthest under its ground is where it comes in
                if (kv.Value.OfType<SubstrateDiode>().Select(x => (Diode: x, Volts: ran ? x.ReversedTime >= 0.02 || x.IsFailed ? -x.ReversedVoltage : 0 : Drawn(m, kv.Key, x)))
                        .Where(x => x.Volts > 0).OrderByDescending(x => x.Diode.IsFailed).ThenByDescending(x => x.Volts).FirstOrDefault() is { Diode: { } d, Volts: var volts })
                {
                    string v = I($"{volts:0.0} V"), name = Called(kv.Key);
                    list.Add(new Diagnosis(d.Guarded ? DiagnosisSeverity.Warning : DiagnosisSeverity.Error, "SUPPLY_REVERSED", $"{name}: beslemesi ters bağlı",
                        $"{d.SupplyPin} ucu, {d.GroundPin} ucundan {v} aşağıda." + (d.Guarded ? " Girişi buna karşı korumalı: parça bozulmaz ama çalışmaz."
                            : d.IsFailed ? " Çipi yandı." : " Akım çipin alt katmanından geçer ve onu ısıtır."), TurnIt, name)
                    {
                        TitleEnglish = $"{name}: its supply is the wrong way round",
                        DetailEnglish = $"Its {d.SupplyPin} pin is {v} below its {d.GroundPin} pin." + (d.Guarded ? " Its input is protected against that: the part is not harmed, but does not work."
                            : d.IsFailed ? " Its chip burnt out." : " The current goes through the chip's substrate and heats it.")
                    });
                }
            }
        }

        /// <summary>What the drawing has a part's ground above its supply (V), NaN where it is not so.</summary>
        private static double Drawn(Model m, string refDes, SubstrateDiode d)
        {
            if (!m.IsLow(m.Net(refDes, d.SupplyPin))) return double.NaN;
            return GroundPins(m, refDes, d).Select(p => SupplyFor(m, m.Net(refDes, p)).Volts).Where(v => !double.IsNaN(v)).DefaultIfEmpty(double.NaN).Max();
        }

        /// <summary>The pins that are a chip's ground; a board has several, joined on it.</summary>
        private static IEnumerable<string> GroundPins(Model m, string refDes, SubstrateDiode d) => !d.GroundPin.StartsWith("GND", StringComparison.Ordinal) ? new[] { d.GroundPin }
            : m.Def(refDes)?.Pins.Select(p => p.Name).Where(n => n.StartsWith("GND", StringComparison.Ordinal)) ?? Array.Empty<string>();

        /// <summary>
        /// [i2c-adres] Modules at one address on a board's I²C lines: they all answer, and what is read is mixed. (Two BMP280 on an SPI bus share
        /// the same two pins and are none.) Displays only take what they are given: they show the same.
        /// </summary>
        private static void CheckAddresses(Model m, List<Diagnosis> list)
        {
            var buses = new HashSet<(string, string)>();
            foreach (var (refDes, board) in m.Parts.Where(p => p.Value.Def.Symbol == SymbolKind.Board).Select(p => (p.Key, p.Value.Def)))
            {
                var (sdaPins, sclPins) = Firmware.I2cWiring.BoardPins(n => board.FindPin(n) != null);
                foreach (var sda in sdaPins)
                    foreach (var scl in sclPins)
                        if (m.Net(refDes, sda) is { } data && m.Net(refDes, scl) is { } clock) buses.Add((data, clock));
            }

            var at = m.Parts.Keys.Where(r => m.Net(r, "SDA") is { } sda && m.Net(r, "SCL") is { } scl && m.Parts[r].Def.Symbol != SymbolKind.Board && buses.Contains((sda, scl)))
                .Select(r => (Ref: r, Bus: m.Net(r, "SDA"), Address: AddressOf(m, r))).Where(d => d.Address > 0 && (m.Sim == null || m.Compiled!.SupplyVoltage(m.Sim, d.Ref) > 2.7))
                .GroupBy(d => (d.Bus, d.Address)).ToList();
            foreach (var same in at.Where(g => g.Count() > 1))
            {
                var parts = same.Select(d => d.Ref).OrderBy(r => r, StringComparer.OrdinalIgnoreCase).ToArray();
                string names = string.Join(", ", parts.Select(Called)), address = "0x" + same.Key.Address.ToString("X2", CultureInfo.InvariantCulture);
                bool show = parts.All(r => Firmware.I2cWiring.OnlyShows(m.Parts[r].Def.Id));
                var taken = new HashSet<int>(at.Where(g => g.Key.Bus == same.Key.Bus).Select(g => g.Key.Address));
                var free = Enumerable.Reverse(parts).Select(r => (Ref: r, Address: m.Parts[r].Def.Parameters.FirstOrDefault(p => p.Key == "address")?.Choices?.FirstOrDefault(c => !taken.Contains(Firmware.I2cWiring.Parse(c)))))
                    .FirstOrDefault(f => f.Address != null);
                list.Add(new Diagnosis(show ? DiagnosisSeverity.Info : DiagnosisSeverity.Warning, "I2C_ADDRESS_SHARED", $"{names}: aynı I²C adresi ({address})",
                    show ? "Hepsi aynı görüntüyü gösterir." : "Hepsi birden yanıt verir, okunan baytlar karışır.",
                    free.Address != null ? $"{Called(free.Ref)}: I²C adresini {free.Address} yapın." : "Bu parçaların adresi değişmez: birini başka bir I²C hattına bağlayın.", parts.Select(Called).ToArray()));
            }
        }

        /// <summary>The address a module answers at (0: none, or not known without a run). A GY-521's AD0, when wired, is its last bit.</summary>
        private static int AddressOf(Model m, string refDes)
        {
            var (_, def, parameters) = m.Parts[refDes];
            int address = Firmware.I2cWiring.Address(def.Id, parameters);
            if (def.Id != "mpu6050" || m.Net(refDes, "AD0") is not { } ad0 || !(m.IsLow(ad0) || m.Conns(ad0).Any(c => !string.Equals(c.RefDes, refDes, StringComparison.OrdinalIgnoreCase)))) return address;
            if (m.IsLow(ad0)) return 0x68;
            if (m.Sim != null) return m.Compiled!.PinVoltage(m.Sim, refDes, "AD0") - m.Compiled.PinVoltage(m.Sim, refDes, "GND") > 0.5 * 3.3 ? 0x69 : 0x68;
            return ad0 == m.Net(refDes, "VCC") || m.Supply.ContainsKey(ad0) ? 0x69 : 0;
        }

        /// <summary>
        /// [kart-topragi] The parts fed at a supply pin whose ground goes nowhere: a wire forgotten. They have no supply, and what their pins do
        /// then (a button lets the board's current out by a protection diode) comes of that and is not told beside it.
        /// </summary>
        private static HashSet<string> CheckGroundWires(Model m, List<Diagnosis> list)
        {
            var without = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (m.Compiled == null) return without;
            foreach (var kv in m.Compiled.DevicesByPart)
            {
                if (kv.Value.OfType<VoltageSource>().Any()) continue;   // a board on its USB has that one's ground
                bool Wired(string pin) => m.Net(kv.Key, pin) is { } net && (m.IsGround(net) || m.Conns(net).Any(c => !string.Equals(c.RefDes, kv.Key, StringComparison.OrdinalIgnoreCase)));
                var d = kv.Value.OfType<SubstrateDiode>().FirstOrDefault(x => Wired(x.SupplyPin) && !m.IsLow(m.Net(kv.Key, x.SupplyPin)));
                if (d == null || GroundPins(m, kv.Key, d).Any(Wired)) continue;
                without.Add(kv.Key);
                string name = Called(kv.Key), ground = d.GroundPin.StartsWith("GND", StringComparison.Ordinal) ? "GND" : d.GroundPin;
                list.Add(new Diagnosis(DiagnosisSeverity.Error, "GROUND_OPEN", $"{name}: toprak kablosu eksik", $"{d.SupplyPin} ucu bağlı, {ground} ucu boşta: parçanın beslemesi yok.",
                    "Toprak ucunu beslemenin − ucuna bağlayın.", name)
                {
                    TitleEnglish = $"{name}: ground wire missing",
                    DetailEnglish = $"Its {d.SupplyPin} pin is wired and its {ground} pin is not: the part has no supply."
                });
            }

            return without;
        }

        /// <summary>
        /// [pin-koruma] The pins of boards and modules that were given more than their data sheet allows, or less than their ground, for 20 ms in all or more (a
        /// rail that is still rising is not counted against them): a 5 V sensor on an ESP32, a signal into a board that is switched off. One
        /// finding a board, with the worst of its pins.
        /// </summary>
        private static void CheckPinVoltages(Model m, List<Diagnosis> list, HashSet<string> ungrounded)
        {
            if (m.Sim is not { Time: > 0 } || m.Compiled == null) return;
            foreach (var kv in m.Compiled.DevicesByPart)
            {
                if (ungrounded.Contains(kv.Key)) continue;
                List<(string Name, PinGuard Guard)>? over = null, under = null;
                foreach (var d in kv.Value)
                {
                    var (name, held) = d is DigitalPin { Guard: { } of } ? (d.Id.Substring(d.Id.LastIndexOf('.') + 1), of) : d is InputPad pad ? (pad.Name, pad.Guard) : default;
                    if (held == null) continue;
                    if (held.OverTime >= 0.02) (over ??= new List<(string, PinGuard)>()).Add((name, held));
                    if (held.UnderTime >= 0.02) (under ??= new List<(string, PinGuard)>()).Add((name, held));
                }

                string who = Called(kv.Key);
                static string Names(List<(string Name, PinGuard Guard)> pins) => string.Join(", ", pins.Select(p => p.Name).Distinct());
                static string Amps(double a) => SiValue.Format(Math.Abs(a), "A");
                if (over != null)
                {
                    var (pin, p) = over.OrderByDescending(d => d.Guard.OverVoltage - d.Guard.OverSupply).First();
                    var guard = p.Of;
                    string v = I($"{p.OverVoltage:0.0} V"), supply = I($"{p.OverSupply:0.0} V"), most = I($"{guard.Highest(p.OverSupply):0.0} V");
                    list.Add(new Diagnosis(DiagnosisSeverity.Error, "PIN_OVERVOLTAGE", $"{who} ({Names(over)}): pine fazla gerilim",
                        guard.ToSupply ? $"{pin} pini {v} oldu, beslemesi {supply}: koruma diyodundan beslemeye {Amps(p.OverCurrent)} aktı; en çok {Amps(guard.Rating)} olmalı."
                            : $"{pin} pini {v} oldu, beslemesi {supply}; bu pin en çok {most} kaldırır.",
                        "Araya gerilim bölücü ya da seviye dönüştürücü koyun.", who)
                    {
                        TitleEnglish = $"{who} ({Names(over)}): pin voltage too high",
                        DetailEnglish = guard.ToSupply ? $"Pin {pin} was at {v} with its supply at {supply}: {Amps(p.OverCurrent)} flowed through its protection diode into the supply; at most {Amps(guard.Rating)} should."
                            : $"Pin {pin} was at {v} with its supply at {supply}; this pin takes at most {most}."
                    });
                }

                if (under == null) continue;
                var (lowest, low) = under.OrderBy(d => d.Guard.UnderVoltage).First();
                string at = I($"{low.UnderVoltage:0.0} V");
                list.Add(new Diagnosis(DiagnosisSeverity.Error, "PIN_BELOW_GROUND", $"{who} ({Names(under)}): pin toprağın altında",
                    $"{lowest} pini {at} oldu: koruma diyodundan {Amps(low.UnderCurrent)} aktı; en çok {Amps(low.Of.Rating)} olmalı.",
                    "Pine toprağın altına inmeyen bir sinyal verin ya da araya akımı sınırlayan bir direnç koyun.", who)
                {
                    TitleEnglish = $"{who} ({Names(under)}): pin below ground",
                    DetailEnglish = $"Pin {lowest} was at {at}: {Amps(low.UnderCurrent)} flowed through its protection diode; at most {Amps(low.Of.Rating)} should."
                });
            }
        }

        /// <summary>[anahtar-regulator] Why a switching regulator's output is not what it is set to: nothing said so, and the load behind it only ran badly.</summary>
        private static void CheckConverters(Model m, List<Diagnosis> list)
        {
            if (m.Sim is not { Time: > 0 } || m.Compiled == null) return;
            foreach (var kv in m.Compiled.DevicesByPart)
            {
                foreach (var conv in kv.Value.OfType<SwitchingRegulator>())
                {
                    if (conv.IsFailed) continue;
                    string who = Called(kv.Key), vin = I($"{conv.InputVoltage:0.00} V"), vout = I($"{conv.OutputVoltageNow:0.00} V"), set = I($"{conv.OutputVoltage:0.##} V");
                    bool low = conv.OutputVoltageNow < 0.97 * conv.OutputVoltage;
                    if (conv.InThermalShutdown)
                        Say(DiagnosisSeverity.Error, "REG_THERMAL", "termal kapanmada", "in thermal shutdown", I($"Jonksiyon {conv.ShutdownC:0} °C'ye ulaştı ve regülatör durdu; soğuyunca yeniden açar."),
                            I($"Its junction reached {conv.ShutdownC:0} °C and it stopped; it starts again once it has cooled."), "Yükü azaltın ya da regülatörü soğutun.");
                    else if (conv.PassesItsInput)
                        Say(DiagnosisSeverity.Warning, "REG_PASSES", "giriş, ayarlı çıkıştan yüksek", "its input is above its set output", $"Giriş {vin}, ayar {set}. Yükseltici regülatör girişi diyodundan geçirir, düşüremez: çıkış {vout}.",
                            $"Its input is {vin}, its setting {set}. A boost regulator passes its input through its diode and can't bring it down: its output is {vout}.", "Girişi ayarlı çıkışın altında tutun ya da düşürücü (buck) bir regülatör kullanın.");
                    else if (!conv.Running && conv.InputVoltage > 0.5)
                        Say(DiagnosisSeverity.Error, "REG_UNDERVOLTAGE", "giriş, açılma geriliminin altında", "its input is below what it starts from", I($"Giriş {vin}; regülatör {conv.MinInput:0.##} V'un üstünde çalışmaya başlar."),
                            I($"Its input is {vin}; it starts working above {conv.MinInput:0.##} V."), "Giriş gerilimini yükseltin.");
                    else if (low && conv.InDropout)
                        Say(DiagnosisSeverity.Warning, "REG_DROPOUT", "regülatör düşme geriliminde", "regulator in dropout", $"Giriş {vin}, {set} çıkış için yetmiyor: çıkış {vout}.",
                            $"Its input of {vin} is not enough for an output of {set}: its output is {vout}.", "Giriş gerilimini yükseltin.");
                    else if (low && conv.InCurrentLimit)
                        Say(DiagnosisSeverity.Error, "REG_LIMIT", "akım sınırında", "at its current limit", $"Yük, {SiValue.Format(conv.CurrentLimit, "A")} sınırının verdiğinden fazlasını istiyor: çıkış {set} yerine {vout}.",
                            $"The load asks for more than its limit of {SiValue.Format(conv.CurrentLimit, "A")} gives: its output is {vout} instead of {set}.", "Yükü azaltın veya daha güçlü regülatör seçin.");

                    void Say(DiagnosisSeverity severity, string code, string title, string titleEnglish, string detail, string detailEnglish, string suggestion) =>
                        list.Add(new Diagnosis(severity, code, $"{who}: {title}", detail, suggestion, who) { TitleEnglish = $"{who}: {titleEnglish}", DetailEnglish = detailEnglish });
                }
            }
        }

        private static void CheckOpenPins(Model m, List<Diagnosis> list)
        {
            foreach (var (part, def, p) in m.Parts.Values)
            {
                if (def.Build == null || def.Pins.Count > 5) continue;
                if (def.Symbol is SymbolKind.Board or SymbolKind.Connector or SymbolKind.Module or SymbolKind.Multimeter or SymbolKind.Ground or SymbolKind.PowerRail or SymbolKind.Relay) continue;
                if (m.Cabled && !def.Pins.Any(x => m.Conns(m.Net(part.RefDes, x.Name)).Count() > 1)) continue;
                foreach (var pin in def.Pins)
                {
                    if (def.Symbol is SymbolKind.Gate or SymbolKind.Nmos or SymbolKind.Pmos or SymbolKind.OpAmp && (pin.Name == "A" || pin.Name == "B" || pin.Name == "G" || pin.Name.StartsWith("IN", StringComparison.Ordinal))) continue;
                    if (def.Symbol == SymbolKind.Potentiometer && pin.Name == "W") continue;
                    string? net = m.Net(part.RefDes, pin.Name);
                    if (net == null) continue;
                    var n = m.Nets[net];
                    if (n.IsGround || n.Connections.Count > 1) continue;
                    bool labelOnly = !n.IsAutoNamed;
                    list.Add(new Diagnosis(DiagnosisSeverity.Warning, "OPEN_PIN",
                        $"{part.RefDes}.{pin.Name} bağlı değil",
                        labelOnly
                            ? $"Pin yalnızca '{net}' etiketine bağlı; bu hatta başka hiçbir parça yok. Devre burada açık: bu koldan akım akmaz."
                            : "Bu pine hiçbir kablo gelmiyor. Devre burada açık: bu koldan akım akmaz ve parça çalışmaz.",
                        "Pini devrenin ilgili noktasına kablo ile bağlayın (pine tıklayıp hedefe tıklayın).", part.RefDes) { Net = net });
                }
            }
        }

        /// <summary>
        /// [giris-kisa] A part of two ends that are one net, or an amplifier whose two inputs are: a wire that runs over a pin on its way joins it.
        /// (A source is told as a short circuit.)
        /// </summary>
        private static void CheckJoinedPins(Model m, List<Diagnosis> list)
        {
            foreach (var (part, def, _) in m.Parts.Values)
            {
                if (def.Build == null || def.Symbol is SymbolKind.Connector or SymbolKind.Battery or SymbolKind.VoltageSource or SymbolKind.CurrentSource or SymbolKind.SignalSource or SymbolKind.BenchSupply) continue;
                bool amplifier = def.Symbol == SymbolKind.OpAmp;
                if (!amplifier && def.Pins.Count != 2) continue;
                string a = amplifier ? "IN+" : def.Pins[0].Name, b = amplifier ? "IN-" : def.Pins[1].Name;
                if (m.Net(part.RefDes, a) is not { } net || !string.Equals(net, m.Net(part.RefDes, b), StringComparison.OrdinalIgnoreCase)) continue;
                string name = Called(part.RefDes);
                list.Add(new Diagnosis(DiagnosisSeverity.Warning, "PINS_JOINED", $"{name}: {a} ve {b} uçları birleşik",
                    amplifier ? "İki girişi aynı hatta: aralarında gerilim olmaz, yükselteç hiçbir şeyi yükseltmez." : "İki ucu aynı hatta: üzerinde gerilim olmaz, parça bir iş görmez.",
                    "Uçları birleştiren kabloyu kaldırın ya da başka yerden geçirin.", name)
                {
                    Net = net, TitleEnglish = $"{name}: pins {a} and {b} joined",
                    DetailEnglish = amplifier ? "Both its inputs are on one net: there is no voltage between them, and nothing is amplified." : "Both its ends are on one net: there is no voltage across it, and it does nothing."
                });
            }
        }

        private static void CheckGround(Model m, List<Diagnosis> list)
        {
            if (m.Compiled == null) return;
            foreach (var w in m.Compiled.Warnings)
            {
                if (w.IndexOf("GND'ye bağlı değil", StringComparison.Ordinal) < 0) continue;
                int q1 = w.IndexOf('\''), q2 = q1 >= 0 ? w.IndexOf('\'', q1 + 1) : -1;
                string netName = q1 >= 0 && q2 > q1 ? w.Substring(q1 + 1, q2 - q1 - 1) : string.Empty;
                var parts = m.Conns(netName).Select(c => c.RefDes).Take(3).ToArray();
                if (parts.Length == 0 && netName.Contains('.')) parts = new[] { netName.Substring(0, netName.IndexOf('.')) };
                list.Add(new Diagnosis(DiagnosisSeverity.Warning, "NO_GROUND", "Toprak (GND) referansı eksik",
                    $"'{netName}' içeren devre parçasının GND ile bağlantısı yok. Gerilimler bir referansa göre ölçülür; simülatör bu bölümde rastgele bir noktayı 0 V kabul etti.",
                    "Kaynağın − ucunu ve devrenin ortak noktasını bir GND sembolüne bağlayın.", parts) { Net = netName });
            }

            if (!m.All.Any(n => n.IsGround) && m.Parts.Values.Any(x => x.Def.Build != null))
            {
                list.Add(new Diagnosis(DiagnosisSeverity.Warning, "NO_GROUND", "Devrede GND sembolü yok",
                    "Hiçbir hat GND olarak işaretlenmemiş.", "Kütüphaneden 'Toprak (GND)' sembolünü ekleyip kaynağın − ucuna bağlayın."));
            }
        }

        private static void CheckRatings(Model m, List<Diagnosis> list, StressTracker? stress, double ambientC)
        {
            if (m.Compiled == null) return;
            foreach (var kv in m.Compiled.DevicesByPart)
            {
                foreach (var device in kv.Value)
                {
                    if (device.IsFailed) continue;
                    var byKey = new Dictionary<string, DeviceStress>();
                    foreach (var s in stress?.Now(device, ambientC) ?? Stresses(device, ambientC)) byKey[s.Key] = s;
                    if (stress != null)
                    {
                        var lasting = Loads(device).Where(l => l.Lasting).ToDictionary(l => l.Key);   // [surekli-yuk]
                        foreach (var peak in stress.PeaksOf(device.Id))
                        {
                            if (lasting.ContainsKey(peak.Stress.Key)) continue;
                            if (!byKey.TryGetValue(peak.Stress.Key, out var now) || peak.Stress.Ratio > now.Ratio) byKey[peak.Stress.Key] = peak.Stress;
                        }

                        foreach (var load in lasting.Values)
                            if (stress.Counted(device, load) is { } counted) byKey[load.Key] = counted;
                    }

                    foreach (var s in byKey.Values)
                    {
                        if (s.Ratio < 0.6 || s.Key == "T" && device is AveragedPwmDriver { SpeaksForItsChip: false }) continue;
                        if (!(s.Ratio > 1.0) && NearByNature(device, s.Key)) continue;   // [cip-besleme]
                        Told who = device.Id == kv.Key ? Named(Called(kv.Key))
                            : PieceOf(kv.Key, kv.Value, device) is { } piece ? ($"{kv.Key} ({piece.Turkish})", $"{kv.Key} ({piece.English})")
                            : Named($"{kv.Key} ({device.Id.Substring(Math.Min(device.Id.Length, kv.Key.Length)).TrimStart('.')})");
                        var sev = s.Ratio > 1.0 ? DiagnosisSeverity.Error : s.Ratio >= 0.8 ? DiagnosisSeverity.Warning : DiagnosisSeverity.Info;
                        string valueText = SiValue.Format(Math.Abs(s.Value), s.Unit, 3), ratingText = SiValue.Format(s.Rating, s.Unit, 3);
                        string detail = s.Key == "T"
                            ? I($"{s.Quantity} {valueText}; sınır {ratingText}. Sıcaklık artışının sınıra oranı %{s.Ratio * 100:0}.")
                            : I($"{s.Quantity} {valueText}, anma değeri {ratingText} (%{s.Ratio * 100:0} kullanım).");
                        Told load = s.Within;
                        Told title = sev == DiagnosisSeverity.Error ? ($"{who.Turkish}: {load.Turkish} anma değerinin üstünde", $"{who.English}: {load.English} above its rating")
                            : sev == DiagnosisSeverity.Warning ? ($"{who.Turkish}: {load.Turkish} sınıra yakın", $"{who.English}: {load.English} close to its limit")
                            : (I($"{who.Turkish}: {load.Turkish} marjı %{(1 - s.Ratio) * 100:0}"), I($"{who.English}: {load.English} margin {(1 - s.Ratio) * 100:0}%"));
                        list.Add(new Diagnosis(sev, sev == DiagnosisSeverity.Info ? "MARGIN" : "OVER_RATING", title.Turkish, detail,
                            RatingSuggestion(device, s), Called(kv.Key))
                        {
                            MarginPercent = (1 - s.Ratio) * 100, TitleEnglish = title.English,
                            DetailEnglish = s.Key == "T"
                                ? I($"{CatalogueEnglish.Of(s.Quantity)} {valueText}; limit {ratingText}. The rise is {s.Ratio * 100:0}% of the one allowed.")
                                : I($"{CatalogueEnglish.Of(s.Quantity)} {valueText}, rated {ratingText} ({s.Ratio * 100:0}% used).")
                        });
                    }

                    if (device is Battery b && b.StateOfCharge < 0.1 && !b.IsFailed)
                    {
                        list.Add(new Diagnosis(DiagnosisSeverity.Info, "BATTERY_LOW", $"{kv.Key}: pil bitmek üzere",
                            I($"Kalan şarj %{b.StateOfCharge * 100:0}; iç direnç yükseliyor ve gerilim düşüyor."), "Pili değiştirin veya şarj edin.", kv.Key));
                    }

                    if (device is Battery cell && PushedInVain(cell, m.Sim?.Time ?? 0) is { } vain)   // [pil-sarji]
                    {
                        string amps = SiValue.Format(vain, "A", 3), warmth = I($"{cell.Thermal.TemperatureC:0} °C");
                        list.Add(cell.Rechargeable
                            ? new Diagnosis(cell.IsLithium ? DiagnosisSeverity.Error : DiagnosisSeverity.Warning, "BATTERY_OVERCHARGED", $"{kv.Key}: dolu pil hâlâ şarj ediliyor",
                                $"Pil dolu ve ortalama {amps} basılmaya devam ediyor; gelen güç ısıya dönüyor ({warmth})." + (cell.Burns ? " Lityum pili bu, termal kaçağa götürür." : string.Empty), StopIt, kv.Key)
                            {
                                TitleEnglish = $"{kv.Key}: a full battery is still being charged",
                                DetailEnglish = $"It is full and {amps} is still pushed into it on average; the power becomes heat ({warmth})." + (cell.Burns ? " In a lithium cell this leads to thermal runaway." : string.Empty)
                            }
                            : new Diagnosis(DiagnosisSeverity.Error, "BATTERY_CHARGED", $"{kv.Key}: şarj edilemeyen pil şarj ediliyor",
                                $"Pile ortalama {amps} basılıyor. Pil bu yükü saklayamaz: gelen güç ısıya döner ({warmth}), pil gaz çıkarır ve akabilir.", PartIt, kv.Key)
                            {
                                TitleEnglish = $"{kv.Key}: a battery that cannot be recharged is being charged",
                                DetailEnglish = $"{amps} is pushed into it on average. It cannot store that charge: the power becomes heat ({warmth}), and it gives off gas and may leak."
                            });
                    }

                    if (device is StepperMotor { SlippedSteps: > 0, IsFailed: false } stepper)   // [adim-kaybi]
                    {
                        int off = Math.Abs(stepper.LostSteps);
                        double degrees = off * 90.0 / stepper.RotorTeeth;
                        list.Add(new Diagnosis(off > 0 ? DiagnosisSeverity.Error : DiagnosisSeverity.Warning, "STEPS_LOST", $"{kv.Key}: adım kaçırdı",
                            off > 0
                                ? I($"Mil, verilen darbelerin gösterdiği yerden {off} tam adım ({degrees:0.#}°) uzakta; koşu başından beri {stepper.SlippedSteps} adım kaydı. Yük, hız ya da hızlanma, motorun o hızdaki torkundan fazlasını istedi.")
                                : I($"Koşu başından beri {stepper.SlippedSteps} adım kaydı ve geri geldi. Yük, hız ya da hızlanma, motorun o hızdaki torkundan fazlasını istedi."),
                            "Darbeleri daha yavaş hızlandırın, mikro adım kullanın, sürücünün akım sınırını (motorun anma akımına kadar) ya da besleme gerilimini yükseltin.", Called(kv.Key))
                        {
                            TitleEnglish = $"{kv.Key}: lost steps",
                            DetailEnglish = off > 0
                                ? I($"Its shaft stands {off} full steps ({degrees:0.#}°) from where the pulses say; {stepper.SlippedSteps} steps have slipped since the run began. The load, the speed or the acceleration asked for more torque than it has at that speed.")
                                : I($"{stepper.SlippedSteps} steps have slipped since the run began, and come back. The load, the speed or the acceleration asked for more torque than it has at that speed.")
                        });
                    }

                    if (device is ResettableFuse { Tripped: true, IsFailed: false } ptc)   // [ptc-sigorta]
                    {
                        var piece = PieceOf(kv.Key, kv.Value, device) ?? new Told("sigorta", "fuse");
                        list.Add(new Diagnosis(DiagnosisSeverity.Error, "FUSE_TRIPPED", $"{kv.Key}: {piece.Turkish} attı",
                            I($"{SiValue.Format(ptc.Hold, "A")} tutan sigorta ısındı ({ptc.CoreC:0} °C) ve direnci {SiValue.Format(ptc.EffectiveResistance, "Ω")} oldu; üstünde {SiValue.Format(Math.Abs(ptc.Voltage), "V")} kalıyor. Akım kesilip soğuyunca yeniden iletir."),
                            "Kısa devreyi ya da fazla akım çeken yükü bulup ayırın; sigortayı değiştirmek gerekmez.", Called(kv.Key))
                        {
                            TitleEnglish = $"{kv.Key}: the {piece.English} tripped",
                            DetailEnglish = I($"The fuse, which holds {SiValue.Format(ptc.Hold, "A")}, warmed up ({ptc.CoreC:0} °C) and its resistance is {SiValue.Format(ptc.EffectiveResistance, "Ω")}; {SiValue.Format(Math.Abs(ptc.Voltage), "V")} stays across it. Once the current is cut and it has cooled it conducts again.")
                        });
                    }

                    if (device is DigitalPin { HighSide: { Cuts: true } side, IsFailed: false } output)   // [pnp-cikis]
                    {
                        string most = SiValue.Format(side.CurrentLimit, "A"), pin = output.Id.Substring(output.Id.LastIndexOf('.') + 1);
                        list.Add(new Diagnosis(DiagnosisSeverity.Error, "OUTPUT_OFF", $"{kv.Key}: {pin} çıkışı ısınıp kapanıyor",
                            I($"Yük, çıkışın {most} sınırından fazlasını istiyor. Çıkış {side.OffC:0} °C'de kapanır, {side.OnC:0} °C'ye soğuyunca yeniden dener ve yük durdukça yine kapanır."), RelayIt, Called(kv.Key))
                        {
                            TitleEnglish = $"{kv.Key}: output {pin} keeps turning off, too hot",
                            DetailEnglish = I($"The load asks for more than the output's limit of {most}. The output turns off at {side.OffC:0} °C, tries again once it has cooled to {side.OnC:0} °C, and turns off again as long as the load is there.")
                        });
                    }

                    if (device is UsbPort { Cuts: true } port)   // [usb-portu]
                    {
                        string most = SiValue.Format(port.CurrentLimit, "A");
                        list.Add(new Diagnosis(DiagnosisSeverity.Error, "USB_PORT_OFF", $"{kv.Key}: USB portu akımı kesiyor",
                            I($"Yük, portun {most} sınırından fazlasını istiyor. Port 8 ms sonra kapanır, 0,1 s sonra yeniden açılır ve yük durdukça yine kapanır."), FeedApart, Called(kv.Key))
                        {
                            TitleEnglish = $"{kv.Key}: the USB port keeps turning off",
                            DetailEnglish = $"The load asks for more than the port's limit of {most}. The port turns off after 8 ms, comes on again 0.1 s later, and turns off again as long as the load is there."
                        });
                    }

                    if (device is BenchSupply psu && psu.Regulation == SupplyRegulation.ConstantCurrent)
                    {
                        list.Add(new Diagnosis(DiagnosisSeverity.Info, "PSU_CC", $"{kv.Key}: güç kaynağı akım sınırında (CC)",
                            I($"Yük {SiValue.Format(psu.CurrentLimit, "A")} sınırından fazlasını istiyor; çıkış {psu.OutputVoltage:0.00} V'a düştü (ayar {psu.Voltage:0.00} V)."),
                            "Bu bir kısa devre ya da beklenenden fazla akım çeken bir yük olabilir; akım sınırı devreyi koruyor.", kv.Key));
                    }
                }
            }
        }

        private const string FeedApart = "Kısa devre varsa kaldırın; motorları, servoları ve LED şeritlerini USB'den değil ayrı bir kaynaktan besleyin, topraklarını birleştirin.";   // [usb-portu]
        private const string RelayIt = "Kısa devre varsa kaldırın; 0,5 A'ten çok çeken yükü araya bir röle koyarak sürün.";   // [pnp-cikis]
        private const string TurnIt = "Besleme uçlarını yer değiştirin.";   // [ters-besleme]
        private const string DriveIt = "Yükü pinden doğrudan değil, seri direnç ya da transistör/MOSFET üzerinden sürün.";

        private const string DivideIt = "Yükü potansiyometreden geçirmeyin: onu gerilim bölücü olarak kullanın ya da araya seri direnç koyun.";

        private const string CarryIt = "Akımı azaltın ya da anma akımı daha yüksek bir bobin seçin.";

        private const string WoundIt = "Bobini bu gerilim için sarılmış bir parça seçin ya da bobinin gerilimini düşürün.";
        private const string CoilIt = "Bobini bu gerilim için sarılmış bir röle seçin ya da bobinin gerilimini düşürün.";

        private const string LowerIt = "Besleme gerilimini düşürün ya da araya bir regülatör koyun.";

        private const string FeedIt = "Kartı USB'den ya da kendi besleme girişinden (VIN, VSYS) besleyin; 5V ve 3V3 pinlerine yalnız adlarındaki gerilimi verin.";

        private static string RatingSuggestion(AnalogDevice device, DeviceStress s)
        {
            switch (device)
            {
                case ResettableFuse _:   // [ptc-sigorta]
                    return "Yük akımını azaltın ya da tutma akımı daha yüksek bir sigorta seçin; sıcak yerde daha azını tutar.";
                case HeatedWire { FuseRating: > 0 }:   // [ariza-api]
                    return "Yük akımını kontrol edin; sigorta anma akımının ~%75'inden fazlası sürekli akmamalı.";
                case HeatedWire _ when device is not Lamp:
                    return "Daha kalın bir tel kullanın ya da akımı azaltın.";
                case Resistor _ when s.Key == "P":
                    return $"En az {SiValue.Format(StandardPower(2 * Math.Abs(s.Value)), "W")}'lık direnç kullanın ya da direnç değerini artırın.";
                case Potentiometer _:   // [pot-gucu]
                    return DivideIt;
                case Inductor _ when s.Key == "ISAT":   // [bobin-akimi]
                    return "Doyma akımı daha yüksek bir bobin seçin: çekirdeği doyunca endüktansı düşer ve akım hızla büyür.";
                case Inductor _:
                    return CarryIt;
                case Capacitor _ when s.Key == "VR":
                    return "Kondansatörü doğru yönde bağlayın.";
                case Capacitor _:
                    return $"Anma gerilimi en az {SiValue.Format(1.5 * Math.Abs(s.Value), "V")} olan kondansatör seçin.";
                case Led _:
                    return "Seri direnci büyütün: R = (Vkaynak − Vf) / If.";
                case Diode _:
                    return "Daha yüksek akım/gerilim değerli diyot seçin.";
                case Bjt _ when s.Key == "T":
                case Mosfet _ when s.Key == "T":
                    return "Soğutucu ekleyin ya da transistörü tam iletime sürün (doyum / yeterli Vgs).";
                case Mosfet _ when s.Key == "VGS":
                    return "Kapı gerilimini sınırlayın (zener veya gerilim bölücü).";
                case Bjt _:
                case Mosfet _:
                    return "Daha yüksek değerli bir transistör seçin veya yükü azaltın.";
                case StepperMotor _:   // [sinir-adim]
                    return "Sürücünün akım sınırını düşürün: iki fazın etkin akımı motorun anma akımını geçmemeli.";
                case StepperDriver _ when s.Key == "T":
                    return "Sürücünün akım sınırını düşürün ya da sürücüyü soğutun.";
                case SwitchingRegulator _ when s.Key == "VIN":   // [anahtar-regulator]
                    return "Giriş gerilimini düşürün veya daha yüksek gerilimli regülatör seçin.";
                case SwitchingRegulator _:
                    return "Yükü azaltın veya daha güçlü regülatör seçin.";
                case AveragedPwmDriver _ when s.Key == "VM":   // [surucu-gerilim]
                case StepperDriver _ when s.Key == "VM":
                    return "Motor beslemesini düşürün ya da daha yüksek gerilimli bir sürücü kullanın.";
                case ChipLoad _:   // [cip-besleme]
                    return FeedIt;
                case SubstrateDiode _:   // [yonga-siniri]
                    return LowerIt;
                case Timer555 _:   // [zamanlayici-555]
                case LogicGate _:   // [kapi-akimi]
                    return DriveIt;
                case UsbPort _:   // [usb-portu]
                    return FeedApart;
                case LinearRegulator _ when s.Key == "VIN":
                    return "Giriş gerilimini düşürün veya daha yüksek gerilimli regülatör seçin.";
                case LinearRegulator _ when s.Key == "T":
                    return "Soğutucu ekleyin veya giriş-çıkış farkını azaltın.";
                case LinearRegulator _:
                    return "Yükü azaltın veya daha güçlü regülatör seçin.";
                case PackConverter _:   // [usb-sarj]
                    return "Yükü azaltın ya da daha çok akım veren bir pil kullanın.";
                case Fuse _:
                    return "Yük akımını kontrol edin; sigorta anma akımının ~%75'inden fazlası sürekli akmamalı.";
                case ControlledSource _:   // [pnp-cikis]
                    return "Analog çıkışa en az 1 kΩ'luk yük bağlayın.";
                case DigitalPin { HighSide: { } }:   // [pnp-cikis]
                    return RelayIt;
                case DigitalPin _:
                    return "Yükü transistör/MOSFET ile sürün ya da seri direnci büyütün (pin başına ≤ 20 mA).";
                case Coil _:   // [bobin-sozu]
                    return WoundIt;
                case Relay _ when s.Key == "VCOIL":   // [role-bobini]
                    return CoilIt;
                case Switch _:   // [kontak-siniri]
                case Relay _:
                    return "Bu akım için yapılmış bir anahtar ya da röle kullanın, ya da yükü bir MOSFET ile sürüp kontağa yalnız kapısını bırakın.";
                case DcMotor _:
                    return "Motor zorlanıyor: yükü azaltın, kilitlenmeyi önleyin.";
                case AveragedPwmDriver _:
                    return "Daha yüksek akımlı motor sürücü seçin.";
                case Battery _ when s.Key == "IC":   // [pil-sarji]
                    return "Şarj akımını azaltın: akımı sınırlayan bir şarj devresi kullanın.";
                case Battery _:
                    return "Deşarj akımını azaltın ya da daha yüksek C değerli pil kullanın.";
                case Lamp _:
                    return "Lambayı anma geriliminde çalıştırın.";
                case Multimeter _:
                    return "Bu akım için kırmızı probu 10 A girişine takın.";
                default:
                    return "Parçayı sınırları içinde çalıştırın.";
            }
        }

        // ------------------------------------------------------------------ helpers

        private static readonly double[] E12 = { 1.0, 1.2, 1.5, 1.8, 2.2, 2.7, 3.3, 3.9, 4.7, 5.6, 6.8, 8.2 };

        /// <summary>Smallest E12 value at least <paramref name="ohms"/>.</summary>
        public static double StandardResistor(double ohms)
        {
            if (!(ohms > 0)) return 1.0;
            double exp = Math.Floor(Math.Log10(ohms));
            for (int e = (int)exp; e <= exp + 1; e++)
            {
                foreach (double mant in E12)
                {
                    double r = mant * Math.Pow(10, e);
                    if (r >= ohms * 0.999) return Math.Round(r, 6);
                }
            }

            return Math.Pow(10, exp + 1);
        }

        /// <summary>Next standard resistor power rating.</summary>
        public static double StandardPower(double watts)
        {
            foreach (double p in new[] { 0.125, 0.25, 0.5, 1, 2, 3, 5, 10, 25, 50 })
            {
                if (p >= watts) return p;
            }

            return Math.Ceiling(watts);
        }
    }
}
