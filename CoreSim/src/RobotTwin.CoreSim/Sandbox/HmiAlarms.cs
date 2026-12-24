using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[panel-pencere] What an alarm watches for, as a value: the panel's list as it is given to a run.</summary>
    public sealed record PanelAlarm(string Plc, string Variable, string Level, string Condition, double Threshold, string Text);

    /// <summary>[panel-pencere] One occurrence of an alarm: when it came, when it went and when the operator saw it (s; NaN for not yet).</summary>
    public sealed record PanelAlarmReading(long Number, string Level, int Severity, string Text, double Raised, double Cleared, double Acknowledged)
    {
        public bool Active => double.IsNaN(Cleared);

        public bool Acked => !double.IsNaN(Acknowledged);
    }

    /// <summary>[panel-pencere] A panel's alarms at one moment: how many hold, how many the operator has not seen, and the list's first rows.</summary>
    public sealed record PanelAlarmsReading(int Active, int Unacknowledged, IReadOnlyList<PanelAlarmReading> Shown)
    {
        public static PanelAlarmsReading None { get; } = new PanelAlarmsReading(0, 0, Array.Empty<PanelAlarmReading>());
    }

    /// <summary>
    /// [hmi-alarms] An alarm on a PLC variable, as operator panels define them: a level (high-high, high, low, low-low, or
    /// a message), a condition against a threshold, and the text the operator reads.
    /// </summary>
    public sealed class HmiAlarm
    {
        public const string HighHigh = "HH", High = "H", Low = "L", LowLow = "LL", Message = "mesaj";

        public static readonly string[] Levels = { HighHigh, High, Low, LowLow, Message };

        public static readonly string[] Conditions = { ">=", ">", "<=", "<", "=", "<>" };

        public string Plc { get; set; } = string.Empty;

        public string Variable { get; set; } = string.Empty;

        public string Level { get; set; } = High;

        public string Condition { get; set; } = ">=";

        public double Threshold { get; set; } = 1;

        public string Text { get; set; } = string.Empty;

        /// <summary>Whether <paramref name="value"/> raises it (a NaN, a variable not readable, never does).</summary>
        public bool Holds(double value) => !double.IsNaN(value) && Condition switch
        {
            ">" => value > Threshold,
            "<=" => value <= Threshold,
            "<" => value < Threshold,
            "=" => Math.Abs(value - Threshold) < 1e-9,
            "<>" => Math.Abs(value - Threshold) >= 1e-9,
            _ => value >= Threshold,
        };

        /// <summary>Its severity for sorting (high-high first).</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public int Severity => Level switch { HighHigh => 0, LowLow => 1, High => 2, Low => 3, _ => 4 };

        public PanelAlarm Told() => new PanelAlarm(Plc, Variable, Level, Condition, Threshold, Text);

        public static HmiAlarm From(PanelAlarm a) =>
            new HmiAlarm { Plc = a.Plc, Variable = a.Variable, Level = a.Level, Condition = a.Condition, Threshold = a.Threshold, Text = a.Text };

        public string Describe() => Text.Length > 0 ? Text : string.Format(CultureInfo.CurrentCulture, "{0} {1} {2}", Variable, Condition, Threshold);
    }

    /// <summary>[hmi-alarms] One occurrence: when it came, whether it went, whether the operator acknowledged it.</summary>
    public sealed class HmiAlarmEvent
    {
        public HmiAlarmEvent(HmiAlarm alarm, double raised, long number = 0)
        {
            Alarm = alarm;
            Raised = raised;
            Number = number;
        }

        public HmiAlarm Alarm { get; internal set; }

        /// <summary>Its place among all the run's occurrences, by which a panel's click names it.</summary>
        public long Number { get; }

        public double Raised { get; }

        /// <summary>When the condition stopped holding (NaN while it still does).</summary>
        public double Cleared { get; internal set; } = double.NaN;

        /// <summary>When the operator acknowledged it (NaN until then).</summary>
        public double Acknowledged { get; internal set; } = double.NaN;

        public bool Active => double.IsNaN(Cleared);

        public bool Acked => !double.IsNaN(Acknowledged);
    }

    /// <summary>
    /// [hmi-alarms] Watches the alarms as the world runs: an alarm comes when its condition starts to hold and goes when it
    /// stops; the list shows the ones still active and the ones gone but not yet acknowledged (as a panel keeps them until
    /// the operator has seen them). Every occurrence stays in <see cref="History"/>. A window reads it (<see cref="Read"/>) and
    /// acknowledges while the run goes on with it on another thread; <see cref="History"/> is for the run's own.
    /// </summary>
    public sealed class HmiAlarmMonitor
    {
        /// <summary>At most this many occurrences are kept; one still active is never dropped.</summary>
        public const int MostKept = 5000;

        /// <summary>At most this many rows are read for a list.</summary>
        public const int MostShown = 50;

        /// <summary>Held for as long as the alarms are looked over, never for a step.</summary>
        internal readonly object Gate = new object();
        private long _next = 1;
        private readonly Dictionary<HmiAlarm, HmiAlarmEvent> _open = new Dictionary<HmiAlarm, HmiAlarmEvent>();
        private readonly Dictionary<HmiAlarm, int> _count = new Dictionary<HmiAlarm, int>();

        public List<HmiAlarmEvent> History { get; } = new List<HmiAlarmEvent>();

        /// <summary>What the panel's list shows: active ones and unacknowledged ones, most severe and newest first.</summary>
        public IEnumerable<HmiAlarmEvent> Shown => History.Where(e => e.Active || !e.Acked).OrderBy(e => e.Alarm.Severity).ThenByDescending(e => e.Raised);

        public int ActiveCount => History.Count(e => e.Active);

        public int UnacknowledgedCount => History.Count(e => !e.Acked);

        /// <summary>Checks every alarm at <paramref name="time"/> with the values <paramref name="read"/> gives (plc, variable).</summary>
        public void Update(IEnumerable<HmiAlarm> alarms, Func<string, string, double> read, double time)
        {
            foreach (var a in alarms) Update(a, read(a.Plc, a.Variable), time);
        }

        /// <summary>Checks one alarm at <paramref name="time"/> with its variable's <paramref name="value"/>.</summary>
        public void Update(HmiAlarm alarm, double value, double time)
        {
            bool holds = alarm.Holds(value);
            lock (Gate)
            {
                if (holds && !_open.ContainsKey(alarm))
                {
                    var e = new HmiAlarmEvent(alarm, time, _next++);
                    _open[alarm] = e;
                    _count[alarm] = CountOf(alarm) + 1;
                    History.Add(e);
                    if (History.Count > MostKept) Drop();
                }
                else if (!holds && _open.TryGetValue(alarm, out var open))
                {
                    open.Cleared = time;
                    _open.Remove(alarm);
                }
            }
        }

        /// <summary>The alarms as they are now, as values: the first <see cref="MostShown"/> rows of <see cref="Shown"/>. From any thread.</summary>
        public PanelAlarmsReading Read()
        {
            List<PanelAlarmReading> rows;
            int active, unseen;
            lock (Gate)
            {
                if (History.Count == 0) return PanelAlarmsReading.None;
                (active, unseen) = (ActiveCount, UnacknowledgedCount);
                rows = History.Where(e => e.Active || !e.Acked)
                    .Select(e => new PanelAlarmReading(e.Number, e.Alarm.Level, e.Alarm.Severity, e.Alarm.Describe(), e.Raised, e.Cleared, e.Acknowledged)).ToList();
            }

            return new PanelAlarmsReading(active, unseen, rows.OrderBy(e => e.Severity).ThenByDescending(e => e.Raised).Take(MostShown).ToArray());
        }

        /// <summary>The operator has seen the occurrence of that number, or every one with null. From any thread.</summary>
        public void Acknowledge(long? number, double time)
        {
            lock (Gate)
                foreach (var e in History)
                    if (!e.Acked && (number == null || e.Number == number)) e.Acknowledged = time;
        }

        /// <summary>
        /// The panel's alarms were changed while it runs: one that is still among them keeps what came of it (an undo puts another copy
        /// of it in its place), one changed where it stands is still that one, one taken out goes with its occurrences.
        /// </summary>
        internal void Follow(IReadOnlyList<HmiAlarm> was, IReadOnlyList<HmiAlarm> now)
        {
            var to = new Dictionary<HmiAlarm, HmiAlarm>();
            var taken = new bool[now.Count];
            foreach (var a in was)
                for (int j = 0; j < now.Count; j++)
                {
                    if (taken[j] || now[j].Told() != a.Told()) continue;
                    (to[a], taken[j]) = (now[j], true);
                    break;
                }

            if (was.Count == now.Count)
                for (int i = 0; i < was.Count; i++)
                    if (!to.ContainsKey(was[i]) && !taken[i]) (to[was[i]], taken[i]) = (now[i], true);
            lock (Gate)
            {
                History.RemoveAll(e => !to.ContainsKey(e.Alarm));
                foreach (var e in History) e.Alarm = to[e.Alarm];
                var open = _open.Where(kv => to.ContainsKey(kv.Key)).Select(kv => (to[kv.Key], kv.Value)).ToList();
                var count = _count.Where(kv => to.ContainsKey(kv.Key)).Select(kv => (to[kv.Key], kv.Value)).ToList();
                _open.Clear();
                _count.Clear();
                foreach (var (a, e) in open) _open[a] = e;
                foreach (var (a, n) in count) _count[a] = n;
            }
        }

        /// <summary>How many times the alarm came since the run began, those no longer in <see cref="History"/> with them.</summary>
        public int CountOf(HmiAlarm alarm) => _count.TryGetValue(alarm, out int n) ? n : 0;

        /// <summary>
        /// Makes room: the oldest that went and was seen, else the oldest that went. (The oldest of all was dropped, so one alarm
        /// that came and went all the time took another that still held off the panel.)
        /// </summary>
        private void Drop()
        {
            int i = History.FindIndex(e => !e.Active && e.Acked);
            if (i < 0) i = History.FindIndex(e => !e.Active);
            if (i >= 0) History.RemoveAt(i);
        }

        public void Acknowledge(HmiAlarmEvent e, double time)
        {
            if (!e.Acked) e.Acknowledged = time;
        }

        public void AcknowledgeAll(double time)
        {
            foreach (var e in History.Where(e => !e.Acked)) e.Acknowledged = time;
        }

        /// <summary>The world was started again: nothing is open.</summary>
        public void Reset()
        {
            _open.Clear();
            _count.Clear();
            History.Clear();
        }
    }
}
