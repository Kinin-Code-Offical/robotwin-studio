using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [takilma-nedeni] What made a frame late, for the frame-rate bench. The smoothness line counts the frames that came
    /// twice the usual time after the one before; it did not say whose doing each was. Between two frames the drawing
    /// thread waits for the simulation's gate, reads the run under it, builds what it read, hands the picture to the GPU,
    /// and does whatever else the window asks of it; the collector may stop it anywhere. Each frame's shares are noted,
    /// and a late frame is put down to the one that took most of its lateness.
    /// </summary>
    public sealed partial class WorldScene
    {
        private readonly List<FrameCost> _frameCosts = new List<FrameCost>();
        private bool _frameCostsOn;
        private double _costHeld, _costBuild, _costGpu, _costGc;

        private readonly struct FrameCost
        {
            public FrameCost(double wall, double wait, double held, double build, double gpu, double gc)
            {
                Wall = wall;
                Wait = wait;
                Held = held;
                Build = build;
                Gpu = gpu;
                Gc = gc;
            }

            /// <summary>When the frame had the gate (s); what it waited for it and, since the frame before had it: the time under the gate, building, drawing, and the collector's stops (ms).</summary>
            public readonly double Wall, Wait, Held, Build, Gpu, Gc;
        }

        /// <summary>Starts (or ends) noting each frame's shares.</summary>
        internal void WatchFrames(bool on)
        {
            _frameCosts.Clear();
            _frameCostsOn = on;
            _costHeld = _costBuild = _costGpu = 0;
            _costGc = GC.GetTotalPauseDuration().TotalMilliseconds;
        }

        private static double Ms(long from) => (System.Diagnostics.Stopwatch.GetTimestamp() - from) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

        /// <summary>The frame has the gate: the interval that ends here is noted with what filled it.</summary>
        private void NoteFrame(long gateAt, double waitMs)
        {
            if (!_frameCostsOn) return;
            double gc = GC.GetTotalPauseDuration().TotalMilliseconds;
            _frameCosts.Add(new FrameCost(gateAt / (double)System.Diagnostics.Stopwatch.Frequency, waitMs, _costHeld, _costBuild, _costGpu, gc - _costGc));
            _costGc = gc;
            _costHeld = _costBuild = _costGpu = 0;
        }

        /// <summary>
        /// What filled the time between two frames (s on the stopwatch) besides the frame's own shares (<paramref name="own"/>,
        /// ms): the rest of the window's drawing passes (layout, WPF's own drawing, other frame handlers), each other piece of
        /// the window's work by what it ran, and the time nothing ran beyond a usual frame's worth. The largest is returned.
        /// </summary>
        private static (string What, double Ms) OtherWork(double from, double to, double own, double usual)
        {
            long a = (long)(from * System.Diagnostics.Stopwatch.Frequency), b = (long)(to * System.Diagnostics.Stopwatch.Frequency);
            double perMs = System.Diagnostics.Stopwatch.Frequency / 1000.0, passes = 0, busy = 0;
            var others = new Dictionary<string, double>();
            foreach (var w in Simulation.SimThread.LongWork)
            {
                long over = Math.Min(w.Began + w.Took, b) - Math.Max(w.Began, a);
                if (over <= 0) continue;
                busy += over / perMs;
                if (w.What.Contains("RenderMessageHandler", StringComparison.Ordinal)) passes += over / perMs;
                else others[w.What] = (others.TryGetValue(w.What, out double had) ? had : 0) + over / perMs;
            }

            var best = ("pencerenin düzeni ve çizimi", Math.Max(0, passes - own));
            foreach (var o in others)
                if (o.Value > best.Item2) best = (o.Key, o.Value);
            double idle = Math.Max(0, (to - from) * 1000 - busy - usual);
            if (idle > best.Item2) best = ("kare geç başladı (pencere boşta)", idle);
            return best;
        }

        /// <summary>
        /// The late frames of the watched stretch by what made them late, most often first, each with its count and its longest
        /// frame: by the smoothness line's own rule (twice the usual frame and 8 ms over it). A frame is the collector's when its
        /// stops took half the lateness; else it is put down to the largest of the wait for the gate, the read under it, the
        /// building and the drawing when that took half of it, and otherwise to the window's other work.
        /// </summary>
        internal string Hitches
        {
            get
            {
                if (_frameCosts.Count < 3) return "–";
                var ms = new List<double>(_frameCosts.Count);
                for (int i = 1; i < _frameCosts.Count; i++) ms.Add((_frameCosts[i].Wall - _frameCosts[i - 1].Wall) * 1000);
                var sorted = ms.OrderBy(x => x).ToList();
                double median = sorted[sorted.Count / 2];
                var by = new Dictionary<string, (int Count, double Longest)>();
                int late = 0;
                for (int i = 1; i < _frameCosts.Count; i++)
                {
                    double t = ms[i - 1];
                    if (!(t > 2 * median && t > median + 8)) continue;
                    late++;
                    var f = _frameCosts[i];
                    double over = t - median;
                    string who;
                    if (f.Gc > 0.5 * over) who = "çöp toplama";
                    else
                    {
                        (string Name, double Ms)[] shares = { ("kilidi bekleme", f.Wait), ("koşuyu okuma", f.Held), ("sahneyi kurma", f.Build), ("çizim", f.Gpu) };
                        var most = shares.OrderByDescending(s => s.Ms).First();
                        var other = OtherWork(_frameCosts[i - 1].Wall, f.Wall, f.Wait + f.Held + f.Build + f.Gpu, median);
                        who = most.Ms >= other.Ms ? most.Name : other.What;
                    }

                    by[who] = by.TryGetValue(who, out var was) ? (was.Count + 1, Math.Max(was.Longest, t)) : (1, t);
                }

                if (late == 0) return string.Format(CultureInfo.InvariantCulture, "yok · olağan kare {0:F1} ms", median);
                return string.Format(CultureInfo.InvariantCulture, "{0} geç kare (olağan kare {1:F1} ms): ", late, median) + string.Join(" · ", by.OrderByDescending(b => b.Value.Count).Select(b =>
                    string.Format(CultureInfo.InvariantCulture, "{0} {1} kez (en uzun {2:F1} ms)", b.Key, b.Value.Count, b.Value.Longest)));
            }
        }
    }
}
