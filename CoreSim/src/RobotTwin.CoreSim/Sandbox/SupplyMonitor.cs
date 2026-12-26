using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Design;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [supply] The world's power-up and brown-out report. Every part with a datasheet supply range
    /// (<see cref="SupplyRatings"/>) has its supply pin watched against its own ground pin through the run: when it
    /// first came within its range (the power-up order), each time it then fell below its minimum (a brown-out: when,
    /// for how long, how deep) or rose above its maximum, and the parts that never got enough. The supply a part sees is
    /// the circuit's own: a battery's internal resistance, a thin cable, a regulator's dropout or a motor's starting
    /// current pulling the rail down all show up where they happen.
    /// </summary>
    public sealed class SupplyMonitor
    {
        public enum EventKind
        {
            Ready,
            BrownOut,
            Recovered,
            OverVoltage
        }

        public readonly struct Event
        {
            public Event(double time, Watch watch, EventKind kind, double volts, double duration = 0, int folded = 0)
            {
                Time = time;
                Watch = watch;
                Kind = kind;
                Volts = volts;
                Duration = duration;
                Folded = folded;
            }

            public double Time { get; }
            public Watch Watch { get; }
            public EventKind Kind { get; }

            /// <summary>The supply then (V): at a recovery, the lowest it went; at an over-voltage, the highest.</summary>
            public double Volts { get; }

            /// <summary>How long a brown-out lasted (s), at its recovery.</summary>
            public double Duration { get; }

            /// <summary>[quiet] At a shown brown-out or over-voltage: how many of the same kind on this supply went unshown since the last one shown.</summary>
            public int Folded { get; }
        }

        /// <summary>One watched supply pin.</summary>
        public sealed class Watch
        {
            internal int Supply, Ground;
            internal bool Low, High;
            internal double DipStart, DipMin, Peak;
            internal double ShownLowAt = double.NegativeInfinity, ShownHighAt = double.NegativeInfinity;   // [quiet]
            internal int UnshownLow, UnshownHigh;
            internal bool LowShown;

            public string ObjectId { get; internal set; } = "";
            public string Name { get; internal set; } = "";

            /// <summary>[besleme-araligi] Its designator in the circuit.</summary>
            public string Ref { get; internal set; } = "";
            public SupplyRating Rating { get; internal set; } = null!;

            /// <summary>When it first came within its range (s); NaN while it never has.</summary>
            public double ReadyAt { get; internal set; } = double.NaN;

            public double MinSeen { get; internal set; } = double.PositiveInfinity;
            public double MaxSeen { get; internal set; } = double.NegativeInfinity;

            /// <summary>The lowest it fell after it was up (V); NaN when it never fell below its minimum.</summary>
            public double DeepestDip { get; internal set; } = double.NaN;

            public int BrownOuts { get; internal set; }
            public double LongestBrownOut { get; internal set; }

            public bool Ready => !double.IsNaN(ReadyAt);

            /// <summary>[besleme-api] <see cref="DeepestDip"/>, a dip still under way included.</summary>
            public double Lowest => !Low ? DeepestDip : double.IsNaN(DeepestDip) ? DipMin : Math.Min(DeepestDip, DipMin);

            /// <summary>[besleme-api] <see cref="LongestBrownOut"/>, a dip still under way counted until <paramref name="time"/> (s).</summary>
            public double Longest(double time) => Low ? Math.Max(LongestBrownOut, time - DipStart) : LongestBrownOut;
        }

        private readonly List<Watch> _watches = new List<Watch>();
        private readonly List<Event> _events = new List<Event>();

        public IReadOnlyList<Watch> Watches => _watches;

        public IReadOnlyList<Event> Events => _events;

        /// <summary>
        /// [quiet] How long after a shown brown-out (or over-voltage) the same supply's next ones are only counted (s): a
        /// servo on an Uno's 5 V dipping under its 4.8 V at every move logged a warning a move, 33 in 20 s. The next one
        /// shown after the quiet time says how many went unshown; <see cref="Events"/> and the report keep every one.
        /// </summary>
        public double QuietSeconds { get; set; } = 5;

        /// <summary>Raised for every event shown in the run's log (all of them but the repeats a quiet time holds back: see <see cref="QuietSeconds"/>).</summary>
        public event Action<Event>? Occurred;

        /// <summary>The supply pins of every rated part in the world, as compiled into its circuit.</summary>
        public static SupplyMonitor Build(WorldDocument world, WorldCircuit circuit)
        {
            var m = new SupplyMonitor();
            foreach (var o in world.Objects.Where(o => o.Kind == WorldObjectKind.Component))
            {
                foreach (var r in SupplyRatings.Of(o))
                {
                    int s = circuit.NodeOf(new CableEnd { ObjectId = o.Id, Pin = r.Pin });
                    int g = circuit.NodeOf(new CableEnd { ObjectId = o.Id, Pin = r.Ground });
                    if (s < 0 || g < 0) continue;
                    string name = string.IsNullOrWhiteSpace(o.Name) ? o.Id : o.Name;
                    m._watches.Add(new Watch { ObjectId = o.Id, Name = name, Ref = circuit.ComponentRef(o.Id) ?? name, Rating = r, Supply = s, Ground = g });
                }
            }

            return m;
        }

        /// <summary>[besleme-araligi] The supply pins of every rated part of a drawing's or a vehicle's circuit.</summary>
        public static SupplyMonitor Build(IEnumerable<SchematicPart> parts, CompiledCircuit circuit)
        {
            var m = new SupplyMonitor();
            foreach (var p in parts)
            {
                foreach (var r in SupplyRatings.Of(p.PresetId, p.PartId))
                {
                    int s = circuit.PinNode(p.RefDes, r.Pin), g = circuit.PinNode(p.RefDes, r.Ground);
                    if (s >= 0 && g >= 0) m._watches.Add(new Watch { ObjectId = p.RefDes, Name = p.RefDes, Ref = p.RefDes, Rating = r, Supply = s, Ground = g });
                }
            }

            return m;
        }

        /// <summary>
        /// [longrun] How far back past a limit a supply must come for the excursion to end: 1 % of the limit (at least 10 mV), as
        /// a supervisor's hysteresis. A supply hovering on its limit (a servo on a 6.0 V battery sagging to 6.00 V) used to
        /// raise a new event at every crossing: 99 in 30 s.
        /// </summary>
        public static double Hysteresis(double limit) => Math.Max(0.01, 0.01 * Math.Abs(limit));

        /// <summary>Reads every watched supply at <paramref name="time"/>.</summary>
        public void Sample(double time, AnalogSimulator sim)
        {
            foreach (var w in _watches) Sample(w, time, sim.NodeVoltage(w.Supply) - sim.NodeVoltage(w.Ground));
        }

        /// <summary>A reading of one watched supply taken elsewhere (a recorded run, a test).</summary>
        public void Record(Watch w, double time, double v) => Sample(w, time, v);

        private void Sample(Watch w, double time, double v)
        {
            if (double.IsNaN(v)) return;
            w.MinSeen = Math.Min(w.MinSeen, v);
            w.MaxSeen = Math.Max(w.MaxSeen, v);
            var r = w.Rating;
            if (!w.Ready)
            {
                if (v >= r.Min) Raise(new Event(time, w, EventKind.Ready, v), () => w.ReadyAt = time);
            }
            else if (!w.Low && v < r.Min)
            {
                w.Low = true;
                w.DipStart = time;
                w.DipMin = v;
                w.BrownOuts++;
                w.LowShown = time - w.ShownLowAt >= QuietSeconds - 1e-9;
                if (w.LowShown)
                {
                    Raise(new Event(time, w, EventKind.BrownOut, v, 0, w.UnshownLow));
                    w.ShownLowAt = time;
                    w.UnshownLow = 0;
                }
                else
                {
                    w.UnshownLow++;
                    _events.Add(new Event(time, w, EventKind.BrownOut, v));
                }
            }
            else if (w.Low)
            {
                w.DipMin = Math.Min(w.DipMin, v);
                if (v >= r.Min + Hysteresis(r.Min))
                {
                    w.Low = false;
                    double d = time - w.DipStart;
                    w.LongestBrownOut = Math.Max(w.LongestBrownOut, d);
                    w.DeepestDip = double.IsNaN(w.DeepestDip) ? w.DipMin : Math.Min(w.DeepestDip, w.DipMin);
                    var recovered = new Event(time, w, EventKind.Recovered, w.DipMin, d);
                    if (w.LowShown) Raise(recovered);   // the recovery of a dip that was shown; an unshown one's stays in Events
                    else _events.Add(recovered);
                }
            }

            if (!w.High && v > r.Max)
            {
                w.High = true;
                w.Peak = v;
                if (time - w.ShownHighAt >= QuietSeconds - 1e-9)
                {
                    Raise(new Event(time, w, EventKind.OverVoltage, v, 0, w.UnshownHigh));
                    w.ShownHighAt = time;
                    w.UnshownHigh = 0;
                }
                else
                {
                    w.UnshownHigh++;
                    _events.Add(new Event(time, w, EventKind.OverVoltage, v));
                }
            }
            else if (w.High)
            {
                w.Peak = Math.Max(w.Peak, v);
                if (v <= r.Max - Hysteresis(r.Max)) w.High = false;
            }
        }

        private void Raise(Event e, Action? before = null)
        {
            before?.Invoke();
            _events.Add(e);
            Occurred?.Invoke(e);
        }

        /// <summary>A brown-out still under way at the end of the run counts until then.</summary>
        public void Finish(double time)
        {
            foreach (var w in _watches.Where(w => w.Low))
            {
                w.LongestBrownOut = w.Longest(time);
                w.DeepestDip = w.Lowest;
            }
        }

        private static string V(double v) => v.ToString("0.00", CultureInfo.InvariantCulture);

        /// <summary>A reading beside its limit, with a third decimal where two would show them equal (6.004 V against 6.00 V).</summary>
        private static string Near(double v, double limit) => V(v) == V(limit) ? v.ToString("0.000", CultureInfo.InvariantCulture) : V(v);

        private static string Ms(double s) => (s * 1000).ToString(s < 0.01 ? "0.00" : "0", CultureInfo.InvariantCulture);

        /// <summary>
        /// A line for an event, as the run's log shows it beside the part's name (the log's device column, the runner
        /// event's source), so it starts at the pin: "V+ 4.77 V'a düştü, …".
        /// </summary>
        /// <summary>[api-olaylar] <see cref="Describe"/> in English, for the API.</summary>
        public static string DescribeEnglish(Event e)
        {
            var w = e.Watch;
            string pin = w.Rating.Pin;
            return e.Kind switch
            {
                EventKind.Ready => $"{pin} {V(e.Volts)} V, within its working range (at least {V(w.Rating.Min)} V)",
                EventKind.BrownOut when e.Folded > 0 => $"{pin} fell to {Near(e.Volts, w.Rating.Min)} V, below its working limit (at least {V(w.Rating.Min)} V); {e.Folded} more times since the last warning",
                EventKind.BrownOut => $"{pin} fell to {Near(e.Volts, w.Rating.Min)} V, below its working limit (at least {V(w.Rating.Min)} V)",
                EventKind.Recovered => $"{pin} recovered; {Ms(e.Duration)} ms below the limit, at least {V(e.Volts)} V",
                _ when e.Folded > 0 => $"{pin} {Near(e.Volts, w.Rating.Max)} V, at most {V(w.Rating.Max)} V allowed; {e.Folded} more times since the last warning",
                _ => $"{pin} {Near(e.Volts, w.Rating.Max)} V, at most {V(w.Rating.Max)} V allowed"
            };
        }

        public static string Describe(Event e)
        {
            var w = e.Watch;
            string pin = w.Rating.Pin;
            return e.Kind switch
            {
                EventKind.Ready => $"{pin} {V(e.Volts)} V, çalışma aralığında (en az {V(w.Rating.Min)} V)",
                EventKind.BrownOut when e.Folded > 0 => $"{pin} {Near(e.Volts, w.Rating.Min)} V'a düştü, çalışma sınırının altında (en az {V(w.Rating.Min)} V); son uyarıdan beri {e.Folded} kez daha düşmüştü",
                EventKind.BrownOut => $"{pin} {Near(e.Volts, w.Rating.Min)} V'a düştü, çalışma sınırının altında (en az {V(w.Rating.Min)} V)",
                EventKind.Recovered => $"{pin} toparlandı; {Ms(e.Duration)} ms sınırın altında kaldı, en düşük {V(e.Volts)} V",
                _ when e.Folded > 0 => $"{pin} {Near(e.Volts, w.Rating.Max)} V, en çok {V(w.Rating.Max)} V olmalı; son uyarıdan beri {e.Folded} kez daha aştı",
                _ => $"{pin} {Near(e.Volts, w.Rating.Max)} V, en çok {V(w.Rating.Max)} V olmalı"
            };
        }

        /// <summary>
        /// The report: the parts in the order they came up, then each one's brown-outs and over-voltages, then the ones
        /// that never got enough.
        /// </summary>
        public List<string> Report()
        {
            var lines = new List<string>();
            int n = 0;
            foreach (var w in _watches.Where(w => w.Ready).OrderBy(w => w.ReadyAt))
                lines.Add($"{++n}. {w.Name} ({w.Rating.Pin}): {Ms(w.ReadyAt)} ms'de çalışma aralığında, {V(w.MinSeen)}–{V(w.MaxSeen)} V gördü");
            foreach (var w in _watches.Where(w => w.BrownOuts > 0))
                lines.Add($"{w.Name}: {w.BrownOuts} kez besleme düşmesi, en uzunu {Ms(w.LongestBrownOut)} ms, en düşük {V(w.DeepestDip)} V (en az {V(w.Rating.Min)} V)");
            foreach (var w in _watches.Where(w => w.MaxSeen > w.Rating.Max))
                lines.Add($"{w.Name}: {w.Rating.Pin} {V(w.MaxSeen)} V'u gördü, en çok {V(w.Rating.Max)} V olmalı");
            // Below its sheet's range is not the same as dead: a model may still run a little under it, a real part may not.
            // The highest it saw is cut, not rounded, so 4.8999 V under a 4.9 V minimum does not read as 4.90.
            foreach (var w in _watches.Where(w => !w.Ready))
                lines.Add($"{w.Name}: {w.Rating.Pin} hiç {V(w.Rating.Min)} V'a çıkmadı (en çok {(Math.Floor(w.MaxSeen * 1000) / 1000).ToString("0.000", CultureInfo.InvariantCulture)} V): veri sayfasındaki çalışma aralığının altında");
            return lines;
        }
    }
}
