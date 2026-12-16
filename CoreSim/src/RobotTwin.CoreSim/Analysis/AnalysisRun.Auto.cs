using System;
using System.Threading;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Analysis
{
    public static partial class AnalysisRun
    {
        /// <summary>
        /// [hf-render] What a chosen step may leave the result off by: a hundredth of each object's way (for one that goes little, of
        /// its size) and a twentieth of any part's hardest load. The other channels are told, not asked: what barely moves (a
        /// hinge's play, a bearing's friction) differs from step to step by more than it is.
        /// </summary>
        public const double AutoPath = 0.01, AutoLoad = 0.05, AutoLiquid = 0.1;

        /// <summary>
        /// [hf-render] A difference that did not shrink with the step, or that at the rate it shrinks would still be this many times too
        /// large after the next one, is not the step's to mend (a bounce off an edge, a pile coming down): the finer run is spared.
        /// </summary>
        private const double AutoHopeless = 3;

        /// <summary>[oto-incelik] With each step the flexible bodies' pieces and the steaming air's cells, so many times finer.</summary>
        private static readonly double[] AutoRefine = { 1, 1.5, 2, 3 };

        private static readonly AccuracyPreset[] AutoSteps = { AccuracyPreset.Fast, AccuracyPreset.Standard, AccuracyPreset.Fine, AccuracyPreset.Reference };

        /// <summary>
        /// [hf-render] The run at the coarsest step that gives the world's result: recorded at one step and at the next finer, held
        /// against each other over the whole run (the paths, the hardest loads, how far and how hard each flexible body bends), and finer yet until the two agree,
        /// or until a finer step brings them no nearer. The stress, the air and the heat are solved once, after the step that
        /// stands. Each step takes two to three times the one before it, so the runs let go cost less than half of the one kept.
        /// </summary>
        private static AnalysisResult RunAuto(WorldDocument world, AnalysisSettings settings, IWorldGeometry? geometry, CancellationToken cancel,
            Action<string, double>? progress, string? checkpoint)
        {
            AnalysisResult? coarser = null;
            double was = double.PositiveInfinity, spent = 0;
            // a liquid's finest has three times the particles at half the step: past Fine it is the user's to ask for
            int last = Array.IndexOf(AutoSteps, world.Objects.Exists(WorldPhysics.IsLiquid) ? AccuracyPreset.Fine : AccuracyPreset.Reference);
            for (int k = 0; ; k++)
            {
                var s = settings.Clone();
                s.Accuracy = AutoSteps[k];
                s.Refine = AutoRefine[k];
                if (s.Accuracy != AccuracyPreset.Reference) s.AirAccuracy = AccuracyPreset.Fine;
                s.AutoMesh = s.StressElementSize <= 0;   // a size asked for is kept
                StepCheck? check = null;
                bool stands = false;
                var r = RunAt(world, s, geometry, cancel, progress, k > 0 ? checkpoint : null, null, now =>
                {
                    if (now.Cancelled) return true;
                    if (coarser == null) return false;
                    int n = Math.Min(now.Channels.Count, coarser.Channels.Count);
                    double dt = 1.0 / s.OutputRate;
                    check = new StepCheck
                    {
                        Seconds = Math.Max(0, n - 1) * dt, Step = s.AccuracyValues.MaxSubstep, HalfStep = coarser.Settings.AccuracyValues.MaxSubstep, Chosen = true
                    };
                    if (n >= 3) Compare(world, now, coarser, n, dt, check);
                    double off = Math.Max(check.PositionShare, check.LoadRelative / AutoLoad);
                    check.Settled = off <= 1;
                    stands = check.Settled || k == last || off >= was || off * off / was > AutoHopeless;
                    was = off;
                    return stands;
                });
                spent += r.WallSeconds;
                if (!stands && !r.Cancelled && !cancel.IsCancellationRequested)
                {
                    coarser = r;
                    r.Liquids.Clear();
                    r.HeatFields.Clear();
                    r.Cables.Clear();
                    r.Vapour = null;
                    r.Pressure = null;
                    r.Field = null;
                    continue;
                }

                if (check != null) r.StepCheck ??= check;
                if (r.Costs is { } costs)
                {
                    costs.Accuracy = AccuracyPreset.Auto;   // the next one's estimate: every step tried again
                    costs.Recording += spent - r.WallSeconds;
                }

                r.WallSeconds = spent;
                return r;
            }
        }
    }
}
