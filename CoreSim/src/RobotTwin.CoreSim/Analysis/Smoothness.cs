using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;

namespace RobotTwin.CoreSim.Analysis
{
    /// <summary>
    /// [akicilik-olcum] How smooth a live run looks and how soon it answers, from what each frame saw: when it was drawn, the
    /// simulated time it drew, and the simulated time the run had reached. An average frame rate hides what the eye catches, a
    /// frame that stands still and the next that jumps: the slowest frames are told apart, and how evenly the motion advances.
    /// </summary>
    public sealed class Smoothness
    {
        private readonly List<(double Wall, double Drawn, double Reached)> _frames = new List<(double, double, double)>();
        private readonly List<double> _controls = new List<double>(), _published = new List<double>();

        /// <summary>A frame drawn at a wall-clock time (s), of the state at a simulated time, when the run had reached another (NaN: no run).</summary>
        public void Frame(double wall, double drawn = double.NaN, double reached = double.NaN) => _frames.Add((wall, drawn, reached));

        /// <summary>Seconds from a control given to the first frame that draws what it did.</summary>
        public void Control(double seconds) => _controls.Add(seconds);

        /// <summary>Seconds from a state's publishing to the first frame that had it.</summary>
        public void Published(double seconds) => _published.Add(seconds);

        /// <summary>The frames as a table (wall s, drawn s, reached s), to see where the motion broke.</summary>
        public string ToCsv() => "wall_s,drawn_s,reached_s\n" + string.Concat(_frames.Select(f => string.Format(CultureInfo.InvariantCulture, "{0:F6},{1:F6},{2:F6}\n", f.Wall, f.Drawn, f.Reached)));

        public sealed class Reading
        {
            /// <summary>Frames counted, and their mean time (ms).</summary>
            public int Frames { get; set; }

            public double MeanMs { get; set; } = double.NaN;

            /// <summary>The mean time of the slowest hundredth and of the slowest thousandth of the frames (at least one), and the slowest (ms).</summary>
            public double Slowest1Ms { get; set; } = double.NaN;

            public double Slowest01Ms { get; set; } = double.NaN;
            public double WorstMs { get; set; } = double.NaN;

            /// <summary>Frames a minute that took over twice the median and 8 ms more than it.</summary>
            public double HitchesPerMinute { get; set; } = double.NaN;

            /// <summary>Simulated seconds drawn a second of wall clock.</summary>
            public double RealTime { get; set; } = double.NaN;

            /// <summary>How unevenly the motion advances: the RMS of each frame's step off the run's own pace, as a share of the mean step.</summary>
            public double Unevenness { get; set; } = double.NaN;

            /// <summary>The share of frames that drew the same instant as the one before.</summary>
            public double StillShare { get; set; } = double.NaN;

            /// <summary>The longest the motion jumped from one frame to the next past the run's own pace (ms of simulated time).</summary>
            public double JumpMs { get; set; } = double.NaN;

            /// <summary>How far the picture is behind the run (ms of wall clock).</summary>
            public double BehindMs { get; set; } = double.NaN;

            /// <summary>From a control to the frame that shows it: the middle one and the slowest (ms).</summary>
            public double ControlMs { get; set; } = double.NaN;

            public double ControlWorstMs { get; set; } = double.NaN;

            /// <summary>From a state's publishing to the frame that has it (ms).</summary>
            public double PublishedMs { get; set; } = double.NaN;

            public JsonObject ToJson()
            {
                static JsonNode? N(double v) => double.IsFinite(v) ? JsonValue.Create(Math.Round(v, 4)) : null;
                return new JsonObject
                {
                    ["frames"] = Frames, ["mean_ms"] = N(MeanMs), ["slowest_1_ms"] = N(Slowest1Ms), ["slowest_01_ms"] = N(Slowest01Ms), ["worst_ms"] = N(WorstMs),
                    ["hitches_per_minute"] = N(HitchesPerMinute), ["real_time"] = N(RealTime), ["unevenness"] = N(Unevenness), ["still_share"] = N(StillShare),
                    ["jump_ms"] = N(JumpMs), ["behind_ms"] = N(BehindMs), ["control_ms"] = N(ControlMs), ["control_worst_ms"] = N(ControlWorstMs), ["published_ms"] = N(PublishedMs)
                };
            }
        }

        private static double Median(List<double> v)
        {
            if (v.Count == 0) return double.NaN;
            var s = v.OrderBy(x => x).ToList();
            return s.Count % 2 == 1 ? s[s.Count / 2] : 0.5 * (s[s.Count / 2 - 1] + s[s.Count / 2]);
        }

        /// <summary>The mean of the slowest share of frame times, of one frame at least.</summary>
        public static double SlowestMean(IReadOnlyCollection<double> times, double share)
        {
            if (times.Count == 0) return double.NaN;
            return times.OrderByDescending(t => t).Take(Math.Max(1, (int)Math.Round(share * times.Count))).Average();
        }

        public Reading Read()
        {
            var r = new Reading { Frames = Math.Max(0, _frames.Count - 1) };
            if (_frames.Count < 2) return r;
            var ms = new List<double>(_frames.Count);
            for (int i = 1; i < _frames.Count; i++) ms.Add((_frames[i].Wall - _frames[i - 1].Wall) * 1000);
            double span = _frames[_frames.Count - 1].Wall - _frames[0].Wall, median = Median(ms);
            r.MeanMs = ms.Average();
            r.Slowest1Ms = SlowestMean(ms, 0.01);
            r.Slowest01Ms = SlowestMean(ms, 0.001);
            r.WorstMs = ms.Max();
            r.HitchesPerMinute = span > 0 ? ms.Count(t => t > 2 * median && t > median + 8) * 60 / span : double.NaN;

            var seen = _frames.Where(f => double.IsFinite(f.Drawn)).ToList();
            if (seen.Count > 2 && seen[seen.Count - 1].Wall > seen[0].Wall)
            {
                double pace = (seen[seen.Count - 1].Drawn - seen[0].Drawn) / (seen[seen.Count - 1].Wall - seen[0].Wall);
                r.RealTime = pace;
                if (pace > 1e-6)
                {
                    double jump = 0, sum = 0, mean = (seen[seen.Count - 1].Drawn - seen[0].Drawn) / (seen.Count - 1);
                    int still = 0;
                    for (int i = 1; i < seen.Count; i++)
                    {
                        double step = seen[i].Drawn - seen[i - 1].Drawn, off = step - pace * (seen[i].Wall - seen[i - 1].Wall);
                        sum += off * off;
                        jump = Math.Max(jump, off);
                        if (step <= 1e-9) still++;
                    }

                    r.Unevenness = Math.Sqrt(sum / (seen.Count - 1)) / mean;
                    r.JumpMs = jump * 1000;
                    r.StillShare = still / (double)(seen.Count - 1);
                    var behind = seen.Where(f => double.IsFinite(f.Reached)).Select(f => Math.Max(0, f.Reached - f.Drawn) / pace * 1000).ToList();
                    if (behind.Count > 0) r.BehindMs = behind.Average();
                }
            }

            if (_controls.Count > 0) (r.ControlMs, r.ControlWorstMs) = (Median(_controls) * 1000, _controls.Max() * 1000);
            if (_published.Count > 0) r.PublishedMs = _published.Average() * 1000;
            return r;
        }

        /// <summary>The reading in two lines, as the benchmark's report has it.</summary>
        public static string Describe(Reading r, CultureInfo culture)
        {
            string F(double v, string format = "0.0") => double.IsFinite(v) ? v.ToString(format, culture) : "–";
            return $"en yavaş %1 {F(r.Slowest1Ms)} ms · %0,1 {F(r.Slowest01Ms)} ms · takılma {F(r.HitchesPerMinute)}/dk · hareketin düzensizliği {F(r.Unevenness, "0.00")} · duran kare {F(100 * r.StillShare)} % · en büyük sıçrama {F(r.JumpMs)} ms"
                + $" · resim koşunun {F(r.BehindMs)} ms gerisinde · kumandadan harekete {F(r.ControlMs)} ms (en çok {F(r.ControlWorstMs)}) · yayından kareye {F(r.PublishedMs)} ms";
        }
    }
}
