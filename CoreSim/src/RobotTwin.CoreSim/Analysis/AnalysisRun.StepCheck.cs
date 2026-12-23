using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using RobotTwin.CoreSim.Analysis.Recording;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Analysis
{
    /// <summary>A run's start repeated another way and compared with the run: every object's path and every channel.</summary>
    public abstract class RunComparison
    {
        /// <summary>Simulated time compared (s): the run's start, at most <see cref="AnalysisRun.StepCheckSeconds"/>.</summary>
        public double Seconds { get; set; }

        /// <summary>The largest difference of any object's position between the two (m), and whose it was.</summary>
        public double PositionM { get; set; }

        public string? PositionObject { get; set; }

        /// <summary>
        /// [hf-render] The largest such difference against what may be left: a hundredth of that object's own way, or, for one that goes
        /// little, of its size (half a millimetre at most). 1: as much as may be.
        /// </summary>
        public double PositionShare { get; set; }

        /// <summary>[hf-render] The largest difference of any part's hardest load between the two, relative to it, and whose it was.</summary>
        public double LoadRelative { get; set; }

        public string? LoadObject { get; set; }

        /// <summary>The recorded quantity that moved most, its difference relative to its own range over the window.</summary>
        public double WorstRelative { get; set; }

        public string? WorstChannel { get; set; }
    }

    /// <summary>[uncertainty] How much a result owes to the solver's step, measured instead of assumed.</summary>
    public sealed class StepCheck : RunComparison
    {
        /// <summary>The physics substep of the run and of the check (s).</summary>
        public double Step { get; set; }

        public double HalfStep { get; set; }

        /// <summary>
        /// [hf-render] The step was chosen for the world: <see cref="HalfStep"/> is then the coarser one the run was held against, and
        /// <see cref="Settled"/> says whether the difference came within what was asked.
        /// </summary>
        public bool Chosen { get; set; }

        public bool Settled { get; set; } = true;

        /// <summary>[hf-render] What the result rests on the step by: the most any channel moved, or, where the step was chosen, what it was chosen by (the hardest loads, the paths).</summary>
        public double Share => Chosen ? Math.Max(LoadRelative, PositionShare * AnalysisRun.AutoPath) : Math.Max(LoadRelative, WorstRelative);
    }

    /// <summary>
    /// [order] How much a result owes to the order of the coupled solvers: the firmware and the circuit, then the mechanics
    /// (the run) against the mechanics first (the check), in every slice. The two orders lag each other by one slice, so
    /// the difference is a splitting error of the slice's order and shrinks with it.
    /// </summary>
    public sealed class OrderCheck : RunComparison
    {
    }

    public static partial class AnalysisRun
    {
        /// <summary>A centred moving average over <paramref name="width"/> samples.</summary>
        private static double[] Smooth(double[] v, int width)
        {
            var o = new double[v.Length];
            int half = width / 2;
            for (int i = 0; i < v.Length; i++)
            {
                int lo = Math.Max(0, i - half), hi = Math.Min(v.Length - 1, i + half);
                double sum = 0;
                for (int k = lo; k <= hi; k++) sum += v[k];
                o[i] = sum / (hi - lo + 1);
            }

            return o;
        }

        /// <summary>The start of a run that the time-step check repeats at half the step (s).</summary>
        public const double StepCheckSeconds = 2.0;

        /// <summary>
        /// [uncertainty] Repeats the start of the run with half the physics substep and compares what both recorded: every
        /// object's path and every channel. Semi-implicit Euler is first order, so the run's own step error is about the
        /// difference between the two (the half-step run carries about half of it): a measured bound on how far the
        /// result depends on the step, for this world, instead of a figure from a test somewhere else.
        /// </summary>
        private static void TimeStepCheck(WorldDocument world, AnalysisSettings s, IWorldGeometry? geometry, AnalysisResult result,
            CancellationToken cancel, Action<string, double>? progress)
        {
            var acc = s.AccuracyValues;
            double dt = 1.0 / s.OutputRate;
            int n = Math.Min(result.Channels.Count, (int)Math.Round(StepCheckSeconds / dt) + 1);
            if (n < 3) return;
            var temp = RepeatStart(world, s, geometry, n, 0.5, false, "Zaman adımı denetimi (yarım adımla)", cancel, progress);
            if (temp == null || cancel.IsCancellationRequested) return;
            var check = new StepCheck { Seconds = (n - 1) * dt, Step = acc.MaxSubstep, HalfStep = acc.MaxSubstep / 2 };
            Compare(world, result, temp, n, dt, check);
            result.StepCheck = check;
        }

        /// <summary>
        /// [order] Repeats the start of the run with the mechanics stepped before the firmware and the circuit in every
        /// slice, and compares what both recorded, as the time-step check does. A small difference says the result does
        /// not depend on which coupled solver goes first; one near the time-step check's says the order's lag is part of
        /// the step error and shrinks with the step.
        /// </summary>
        private static void OrderCheck(WorldDocument world, AnalysisSettings s, IWorldGeometry? geometry, AnalysisResult result,
            CancellationToken cancel, Action<string, double>? progress)
        {
            double dt = 1.0 / s.OutputRate;
            int n = Math.Min(result.Channels.Count, (int)Math.Round(StepCheckSeconds / dt) + 1);
            if (n < 3) return;
            var temp = RepeatStart(world, s, geometry, n, 1.0, true, "Adım sırası denetimi (mekanik önce)", cancel, progress);
            if (temp == null || cancel.IsCancellationRequested) return;
            var check = new OrderCheck { Seconds = (n - 1) * dt };
            Compare(world, result, temp, n, dt, check);
            result.OrderCheck = check;
        }

        /// <summary>The run's first <paramref name="n"/> samples again: its physics substep scaled, the mechanics first or not.</summary>
        private static AnalysisResult? RepeatStart(WorldDocument world, AnalysisSettings s, IWorldGeometry? geometry, int n, double substepScale,
            bool mechanicsFirst, string label, CancellationToken cancel, Action<string, double>? progress)
        {
            var acc = s.AccuracyValues;
            double dt = 1.0 / s.OutputRate;
            var options = new RunnerOptions { Seed = s.Seed, Clock = s.Clock, Firmware = s.Firmware, MaxStep = acc.AnalogMaxStep, RelTol = acc.RelTol, Liquid = s.LiquidQuality, Esp32Builder = Esp32Builder, Rp2040Builder = Rp2040Builder, AvrBuilder = AvrBuilder, MechanicsFirst = mechanicsFirst };
            var temp = new AnalysisResult { Settings = s };
            using (var runner = new WorldRunner(world, options, geometry))
            {
                var scene = runner.Physics?.Scene;
                if (scene == null) return null;
                scene.MaxSubstep = acc.MaxSubstep * substepScale;
                runner.Physics!.SubstepScale = substepScale;   // [shared] a flexible body's own substep follows
                scene.Iterations = Math.Max(scene.Iterations, acc.Iterations);
                scene.SleepEnabled = acc.Sleep;
                var probe = new WorldProbe(runner, s, temp, Array.Empty<string>());
                var poses = PoseRecorder(world, temp.Channels);
                var replay = s.Inputs is { Count: > 0 } journal ? new InputReplay(journal) : null;
                replay?.Start(runner);
                probe.Sample();
                RecordPoses(runner.Physics, temp.Channels, poses, world);
                for (int i = 1; i < n && !cancel.IsCancellationRequested; i++)
                {
                    if (replay != null) replay.Step(runner, dt);
                    else runner.Step(dt);
                    probe.Sample();
                    RecordPoses(runner.Physics, temp.Channels, poses, world);
                    if (runner.Halted) break;
                    if ((i & 31) == 0) progress?.Invoke(label, (double)i / n);
                }

                probe.Detach();
            }

            return temp;
        }

        /// <summary>The run against its repeat over the first <paramref name="n"/> samples: paths, then every other channel.</summary>
        private static void Compare(WorldDocument world, AnalysisResult result, AnalysisResult temp, int n, double dt, RunComparison check)
        {
            var main = result.Channels.Channels.ToDictionary(c => c.Name, StringComparer.Ordinal);

            // Paths: the largest distance between where an object was in the two runs.
            foreach (var o in world.Objects)
            {
                string key = "pose/" + o.Id + "/";
                if (!main.TryGetValue(key + "px", out var ax) || !main.TryGetValue(key + "py", out var ay) || !main.TryGetValue(key + "pz", out var az)) continue;
                var bx = temp.Channels.Find(key + "px");
                var by = temp.Channels.Find(key + "py");
                var bz = temp.Channels.Find(key + "pz");
                if (bx == null || by == null || bz == null) continue;
                int m = Math.Min(n, Math.Min(Math.Min(ax.Count, bx.Count), Math.Min(Math.Min(ay.Count, by.Count), Math.Min(az.Count, bz.Count))));
                double way = 0, off = 0;
                for (int i = 0; i < m; i++)
                {
                    double dx = ax[i] - bx[i], dy = ay[i] - by[i], dz = az[i] - bz[i];
                    double d = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    if (!double.IsFinite(d)) continue;
                    off = Math.Max(off, d);
                    way = Math.Max(way, new Mechanics.Vec3(ax[i] - ax[0], ay[i] - ay[0], az[i] - az[0]).Length);
                    if (d <= check.PositionM) continue;
                    check.PositionM = d;
                    check.PositionObject = o.Name;
                }

                double still = Math.Max(1e-5, Math.Min(5e-4, 0.01 * (result.Sizes.TryGetValue(o.Id, out double size) ? size : 0.05)));
                check.PositionShare = Math.Max(check.PositionShare, off / Math.Max(still, AutoPath * way));
            }

            // [hf-render] and each liquid by its middle: a splash is a tenth off where it would be a drop's way for a part
            foreach (var (id, path) in result.LiquidPaths)
            {
                if (!temp.LiquidPaths.TryGetValue(id, out var other) || path.Count == 0 || other.Count == 0) continue;
                double way = 0, off = 0;
                int k = 0;
                foreach (var (time, at) in path)
                {
                    while (k + 1 < other.Count && Math.Abs(other[k + 1].Time - time) <= Math.Abs(other[k].Time - time)) k++;
                    way = Math.Max(way, (at - path[0].At).Length);
                    if (Math.Abs(other[k].Time - time) < dt) off = Math.Max(off, (at - other[k].At).Length);
                }

                check.PositionShare = Math.Max(check.PositionShare, off / Math.Max(5e-4, AutoLiquid * way));
                if (off <= check.PositionM) continue;
                check.PositionM = off;
                check.PositionObject = world.Find(id)?.Name ?? id;
            }

            // [hf-render] the hardest load on each part whose loads both kept: what its strength is judged by
            foreach (var (id, loads) in result.Loads)
            {
                if (!temp.Loads.TryGetValue(id, out var others) || loads.Count == 0 || others.Count == 0) continue;
                double a = loads.Max(l => l.Magnitude), b = others.Max(l => l.Magnitude), most = Math.Max(a, b);
                if (!(most > 0.05) || Math.Abs(a - b) / most <= check.LoadRelative) continue;
                check.LoadRelative = Math.Abs(a - b) / most;
                check.LoadObject = world.Find(id)?.Name ?? id;
            }

            // [oto-incelik] a flexible body's path is its held piece's: how far its tip goes at most and how hard it is bent
            foreach (var o in world.Objects)
            {
                if (!WorldPhysics.IsFlexible(o)) continue;
                foreach (string kind in new[] { "tip", "stress" })
                {
                    string name = "flex/" + o.Id + "/" + kind;
                    if (!main.TryGetValue(name, out var a) || temp.Channels.Find(name) is not { } b) continue;
                    double ma = 0, mb = 0;
                    for (int i = 0; i < Math.Min(n, Math.Min(a.Count, b.Count)); i++) (ma, mb) = (Math.Max(ma, Math.Abs(a[i])), Math.Max(mb, Math.Abs(b[i])));
                    double most = Math.Max(ma, mb), off = Math.Abs(ma - mb) / Math.Max(most, 1e-12);
                    if (!double.IsFinite(off) || most < (kind == "tip" ? 0.05 : 0.1) || off <= check.LoadRelative) continue;   // (mm, MPa)
                    check.LoadRelative = off;
                    check.LoadObject = o.Name;
                }
            }

            // Everything else recorded, smoothed over 50 ms: the difference against the channel's own range in the window.
            // Two kinds of channel are left out, as they differ from run to run whatever the step and say nothing about it:
            // one that is mostly jitter (its smoothed range under a fifth of its raw one), and one that barely moves next to
            // the others of its unit (under 5 % of the largest range in it, such as a turning wheel's sideways spin beside
            // its spin about its axle).
            int w = Math.Max(1, (int)Math.Round(0.05 / dt));
            var pairs = new List<(Channel A, double[] Sa, double[] Sb, double Range)>();
            var widest = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var b in temp.Channels.Channels)
            {
                if (b.Name.StartsWith("pose/", StringComparison.Ordinal) || !main.TryGetValue(b.Name, out var a)) continue;
                int m = Math.Min(n, Math.Min(a.Count, b.Count));
                if (m < 3) continue;
                double[] ra = new double[m], rb = new double[m];
                bool finite = true;
                for (int i = 0; i < m && finite; i++)
                {
                    ra[i] = a[i];
                    rb[i] = b[i];
                    finite = double.IsFinite(ra[i]) && double.IsFinite(rb[i]);
                }

                if (!finite || ra.All(v => v == Math.Round(v))) continue;   // counts and states (contacts, a switch) jump, they do not drift
                double raw = ra.Max() - ra.Min();
                var sa = Smooth(ra, w);
                var sb = Smooth(rb, w);
                double range = sa.Max() - sa.Min();
                if (!(range > 1e-12) || range < 0.2 * raw) continue;
                pairs.Add((a, sa, sb, range));
                widest[a.Unit] = Math.Max(widest.TryGetValue(a.Unit, out var x) ? x : 0, range);
            }

            foreach (var (a, sa, sb, range) in pairs)
            {
                if (range < 0.05 * widest[a.Unit]) continue;
                double diff = 0;
                for (int i = 0; i < sa.Length; i++) diff = Math.Max(diff, Math.Abs(sa[i] - sb[i]));
                double rel = diff / range;
                if (rel <= check.WorstRelative) continue;
                check.WorstRelative = rel;
                check.WorstChannel = a.Label;
            }
        }
    }
}
