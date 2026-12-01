using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Recording;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis
{
    /// <summary>[render] What a replay can colour the scene by: each a quantity the run recorded.</summary>
    public enum RenderColourMode
    {
        None,

        /// <summary>A flexible beam's stress piece by piece (von Mises, MPa: the "flexs/" channels).</summary>
        Stress,

        /// <summary>The parts' and the liquids' temperatures (°C: "pose/…/temp", "liquid/…/temp").</summary>
        Temperature,

        /// <summary>The puffs of vapour by their temperature (°C: the recorded steam).</summary>
        VapourTemperature,

        /// <summary>A liquid's particles by their speed (m/s: from one recorded frame to the next).</summary>
        LiquidSpeed
    }

    /// <summary>[render] A colour scale over a range of a quantity: where a value falls on it, its ticks and its caption.</summary>
    public sealed class RenderColourScale
    {
        public RenderColourScale(RenderColourMode mode, string label, string unit, double low, double high)
        {
            Mode = mode;
            Label = label;
            Unit = unit;
            Low = low;
            High = high > low ? high : low + 1;
        }

        public RenderColourMode Mode { get; }

        /// <summary>Its caption (Turkish source text, translated where it is shown).</summary>
        public string Label { get; }

        public string Unit { get; }
        public double Low { get; }
        public double High { get; }

        /// <summary>Where a value falls on the scale, 0 at its low end and 1 at its high end (clamped).</summary>
        public double Fraction(double value) => double.IsFinite(value) ? Math.Max(0, Math.Min(1, (value - Low) / (High - Low))) : 0;

        /// <summary>Round values along the scale (1, 2, 5 × 10ⁿ) with their text in a culture, for its legend.</summary>
        public IReadOnlyList<(double Value, string Text)> Ticks(int count = 5, CultureInfo? culture = null)
        {
            double span = High - Low, raw = span / Math.Max(1, count);
            double mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
            double step = raw / mag < 1.5 ? mag : raw / mag < 3.5 ? 2 * mag : raw / mag < 7.5 ? 5 * mag : 10 * mag;
            string fmt = step >= 1 ? "0" : step >= 0.1 ? "0.#" : step >= 0.01 ? "0.##" : "0.###";
            var list = new List<(double, string)>();
            for (double v = Math.Ceiling(Low / step) * step; v <= High + step * 1e-9; v += step)
            {
                double x = Math.Abs(v) < step * 1e-9 ? 0 : v;
                list.Add((x, x.ToString(fmt, culture ?? CultureInfo.CurrentCulture)));
            }

            return list;
        }
    }

    /// <summary>
    /// [render] The physics behind the replay's colour modes: which ones a recording can show, each one's range over the run
    /// (what its legend spans) and each object's value at a time. The window draws them; this holds no state of its own.
    /// </summary>
    public static class RenderColourModes
    {
        /// <summary>The modes a recording has data for (None first).</summary>
        public static IReadOnlyList<RenderColourMode> Available(AnalysisResult r)
        {
            var list = new List<RenderColourMode> { RenderColourMode.None };
            if (Channels(r, c => c.Name.StartsWith("flexs/", StringComparison.Ordinal)).Any()) list.Add(RenderColourMode.Stress);
            if (TemperatureChannels(r).Any(c => Spread(c) > 0.05)) list.Add(RenderColourMode.Temperature);
            if (r.Vapour != null && r.Vapour.Frames.Any(f => f.Length > 0)) list.Add(RenderColourMode.VapourTemperature);
            if (r.Liquids.Any(l => l.Frames.Count > 1)) list.Add(RenderColourMode.LiquidSpeed);
            return list;
        }

        /// <summary>A mode's scale over the whole recording: what its colours span.</summary>
        public static RenderColourScale ScaleFor(RenderColourMode mode, AnalysisResult r)
        {
            switch (mode)
            {
                case RenderColourMode.Stress:
                {
                    double high = Channels(r, c => c.Name.StartsWith("flexs/", StringComparison.Ordinal)).Select(c => c.Count > 0 ? c.Max() : 0).DefaultIfEmpty(0).Max();
                    return new RenderColourScale(mode, "Gerilme (von Mises)", "MPa", 0, high);
                }

                case RenderColourMode.Temperature:
                {
                    var all = TemperatureChannels(r).Where(c => c.Count > 0).ToList();
                    double low = all.Count > 0 ? all.Min(c => c.Min()) : 20, high = all.Count > 0 ? all.Max(c => c.Max()) : 21;
                    return new RenderColourScale(mode, "Sıcaklık", "°C", low, high);
                }

                case RenderColourMode.VapourTemperature:
                {
                    var temps = r.Vapour?.Frames.SelectMany(f => f.Select(p => (double)p.Temperature)).ToList() ?? new List<double>();
                    return new RenderColourScale(mode, "Buhar sıcaklığı", "°C", temps.Count > 0 ? temps.Min() : 20, temps.Count > 0 ? temps.Max() : 21);
                }

                case RenderColourMode.LiquidSpeed:
                {
                    // up to the 98th percentile: a lone particle thrown out does not wash the rest into blue
                    var speeds = new List<double>();
                    foreach (var l in r.Liquids)
                    {
                        int stride = Math.Max(1, l.Frames.Count / 50);
                        for (int f = 1; f < l.Frames.Count; f += stride)
                            if (LiquidSpeeds(l, f) is { } s) speeds.AddRange(s);
                    }

                    speeds.Sort();
                    double high = speeds.Count > 0 ? speeds[(int)Math.Min(speeds.Count - 1, Math.Floor(0.98 * speeds.Count))] : 1;
                    return new RenderColourScale(mode, "Sıvı hızı", "m/s", 0, high);
                }

                default:
                    return new RenderColourScale(mode, "Renk yok", string.Empty, 0, 1);
            }
        }

        /// <summary>A flexible beam's piece's stress at a time (MPa), or null when it was not recorded.</summary>
        public static double? PieceStress(AnalysisResult r, string objectId, int piece, double time) =>
            ValueAt(r.Channels, r.Channels.Find("flexs/" + objectId + "/" + piece), time);

        /// <summary>
        /// [e-render-fizik] A part's temperature at a point of it (its object's frame, m) at a time (°C): its recorded field's
        /// there, between the cells around it; its one recorded temperature for a part without a field; null when neither was recorded.
        /// </summary>
        public static double? TemperatureAt(AnalysisResult r, string objectId, Vec3 objectLocal, double time)
        {
            foreach (var f in r.HeatFields)
                if (string.Equals(f.ObjectId, objectId, StringComparison.OrdinalIgnoreCase) && f.Frames.Count > 0) return f.At(objectLocal, time);
            return Temperature(r, objectId, time);
        }

        /// <summary>A part's or a liquid's temperature at a time (°C), or null when it was not recorded.</summary>
        public static double? Temperature(AnalysisResult r, string objectId, double time) =>
            ValueAt(r.Channels, r.Channels.Find("liquid/" + objectId + "/temp") ?? r.Channels.Find("pose/" + objectId + "/temp"), time);

        /// <summary>
        /// Each particle's speed in a liquid's recorded frame (m/s): its move since the frame before over the time between
        /// (particles keep their numbers between frames); null for the first frame or when the count changed.
        /// </summary>
        public static double[]? LiquidSpeeds(LiquidTrack l, int frame)
        {
            if (frame <= 0 || frame >= l.Frames.Count) return null;
            var a = l.Positions(frame - 1);
            var b = l.Positions(frame);
            double dt = l.Times[frame] - l.Times[frame - 1];
            if (!(dt > 0) || a.Length != b.Length) return null;
            var v = new double[b.Length / 3];
            for (int i = 0; i < v.Length; i++)
            {
                double dx = b[3 * i] - a[3 * i], dy = b[3 * i + 1] - a[3 * i + 1], dz = b[3 * i + 2] - a[3 * i + 2];
                v[i] = Math.Sqrt(dx * dx + dy * dy + dz * dz) / dt;
            }

            return v;
        }

        /// <summary>A channel's value at a time: the last sample at or before it (the first before the recording starts).</summary>
        public static double? ValueAt(ChannelStore store, Channel? c, double time)
        {
            if (c == null || c.Count == 0 || store.Count == 0) return null;
            int lo = 0, hi = Math.Min(store.Count, c.Count) - 1, found = 0;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (store.Time(mid) <= time + 1e-12)
                {
                    found = mid;
                    lo = mid + 1;
                }
                else hi = mid - 1;
            }

            return c[found];
        }

        private static IEnumerable<Channel> Channels(AnalysisResult r, Func<Channel, bool> which) => r.Channels.Channels.Where(which);

        private static IEnumerable<Channel> TemperatureChannels(AnalysisResult r) =>
            Channels(r, c => (c.Name.StartsWith("pose/", StringComparison.Ordinal) || c.Name.StartsWith("liquid/", StringComparison.Ordinal)) && c.Name.EndsWith("/temp", StringComparison.Ordinal));

        private static double Spread(Channel c) => c.Count > 0 ? c.Max() - c.Min() : 0;
    }
}
