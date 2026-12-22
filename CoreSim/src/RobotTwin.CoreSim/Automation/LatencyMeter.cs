using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [latency] How long a cause takes to show in its effect (YOL_HARITASI d6-5): each time one signal rises through its
    /// level (a sensor's output, a board's input pin) a clock starts, and the next time a second rises through its own (the
    /// board's output pin, the driver's output, a motor's speed) it stops; each stop is one delay. Both crossings are placed
    /// between their samples by linear interpolation, so the delays are good to a fraction of the sampling interval. Several
    /// meters along a chain (sensor → pin, pin → pin, pin → actuator) say where its time goes.
    /// </summary>
    public sealed class LatencyMeter
    {
        private readonly Func<double> _from, _to;
        private readonly double _fromLevel, _toLevel;
        private double _lastTime = double.NaN, _lastFrom = double.NaN, _lastTo = double.NaN, _started = double.NaN;

        public LatencyMeter(Func<double> from, double fromLevel, Func<double> to, double toLevel)
        {
            _from = from;
            _to = to;
            _fromLevel = fromLevel;
            _toLevel = toLevel;
        }

        /// <summary>The delays measured so far (s), in order.</summary>
        public List<double> Delays { get; } = new List<double>();

        /// <summary>The cause rose and its effect has not yet: a clock running.</summary>
        public bool Waiting => !double.IsNaN(_started);

        /// <summary>Reads both signals at a time (s); returns the delay that ended in this interval, or NaN.</summary>
        public double Sample(double time)
        {
            double a = _from(), b = _to(), ended = double.NaN;
            if (!double.IsNaN(_lastTime) && time > _lastTime)
            {
                double ta = Crossing(_lastFrom, a, _fromLevel), tb = Crossing(_lastTo, b, _toLevel);
                double at = _lastTime + ta * (time - _lastTime), bt = _lastTime + tb * (time - _lastTime);
                // the effect of an earlier cause first, then the new cause (both in one interval: the effect comes after)
                if (Waiting && !double.IsNaN(tb))
                {
                    ended = bt - _started;
                    Delays.Add(ended);
                    _started = double.NaN;
                }

                if (!double.IsNaN(ta) && !Waiting)
                {
                    _started = at;
                    if (!double.IsNaN(tb) && tb >= ta && double.IsNaN(ended))
                    {
                        ended = bt - at;
                        Delays.Add(ended);
                        _started = double.NaN;
                    }
                }
            }

            _lastTime = time;
            _lastFrom = a;
            _lastTo = b;
            return ended;
        }

        /// <summary>Where in (0, 1] between two samples a signal rose through a level, or NaN.</summary>
        private static double Crossing(double before, double now, double level)
        {
            if (double.IsNaN(before) || double.IsNaN(now) || !(before < level) || !(now >= level)) return double.NaN;
            return Math.Max(1e-9, Math.Min(1.0, (level - before) / (now - before)));
        }

        /// <summary>
        /// Splits a metric source "latency:&lt;from&gt;@&lt;level&gt; -> &lt;to&gt;@&lt;level&gt;" (also "→") into its two sources and levels.
        /// </summary>
        public static (string From, double FromLevel, string To, double ToLevel) Parse(string source)
        {
            string rest = source.Trim();
            if (rest.StartsWith("latency:", StringComparison.OrdinalIgnoreCase)) rest = rest.Substring(8);
            var parts = rest.Split(new[] { "->", "→" }, StringSplitOptions.None);
            if (parts.Length != 2) throw new ToldException($"'{source}' bir gecikme ölçütü değil: latency:kaynak@eşik -> kaynak@eşik yazın.", $"'{source}' is not a latency metric: write latency:source@level -> source@level.");
            (string, double) Side(string s)
            {
                int at = s.LastIndexOf('@');
                if (at <= 0 || !double.TryParse(s.Substring(at + 1).Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double level))
                    throw new ToldException($"'{s.Trim()}': gecikmenin iki ucu da bir eşik ister (kaynak@eşik).", $"'{s.Trim()}': both ends of a latency need a level (source@level).");
                return (s.Substring(0, at).Trim(), level);
            }

            var (from, fl) = Side(parts[0]);
            var (to, tl) = Side(parts[1]);
            return (from, fl, to, tl);
        }
    }
}
