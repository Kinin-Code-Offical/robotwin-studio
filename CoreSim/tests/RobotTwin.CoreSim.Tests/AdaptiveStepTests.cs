using System;
using System.Collections.Generic;
using System.Diagnostics;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [adaptif-adim] Adaptive substeps (Mechanics/PhysicsScene.Adaptive.cs): each body at what its own error estimate
    /// allows, the fixed substep for what touches or is joined.
    /// </summary>
    [Collection("Alone")]
    public class AdaptiveStepTests
    {
        private const double G = 9.81;
        private readonly ITestOutputHelper _out;

        public AdaptiveStepTests(ITestOutputHelper output) => _out = output;

        private static PhysicsScene Scene(StepMode mode, double tolerance = PhysicsScene.DefaultTolerance) =>
            new PhysicsScene { StepMode = mode, Tolerance = tolerance, AirDensity = 0 };

        private static long Run(PhysicsScene s, double seconds, double dt, Action? each = null)
        {
            long from = s.PhaseTimes.Substeps;
            int n = (int)Math.Round(seconds / dt);
            for (int i = 0; i < n; i++)
            {
                s.Step(dt);
                each?.Invoke();
            }

            return s.PhaseTimes.Substeps - from;
        }

        [Fact]
        public void ABodyInFreeFlightWithoutGravityTakesTheWholeStepAndMovesExactly()
        {
            var s = Scene(StepMode.Adaptive);
            s.Gravity = Vec3.Zero;
            s.GroundEnabled = false;
            var b = s.AddBody(SceneBody.Box("box", new Vec3(0.1, 0.05, 0.02), 0.3, new Vec3(0, 0, 1)));
            b.Velocity = new Vec3(1, 0.5, 0);
            long substeps = Run(s, 1, 0.01);
            _out.WriteLine($"1 s at 10 ms steps: {substeps} substeps, the last {s.LastCoarsestSubstep * 1e3:F2} ms");
            Assert.Equal(0.01, s.LastCoarsestSubstep, 12);
            Assert.True(substeps < 2000 / 10, "far fewer than the fixed 0.5 ms's 2000");
            Assert.True((b.Position - new Vec3(1, 0.5, 1)).Length < 1e-9);
        }

        [Theory]
        [InlineData(3e-3)]
        [InlineData(3e-4)]
        [InlineData(1e-3)]
        public void AFallGathersNoMoreErrorThanTheToleranceAllows(double tolerance)
        {
            var s = Scene(StepMode.Adaptive, tolerance);
            s.GroundEnabled = false;
            var b = s.AddBody(SceneBody.Sphere("ball", 0.02, 0.05, new Vec3(0, 0, 0)));
            double t = 0.5;
            long substeps = Run(s, t, 1e-3);
            double error = Math.Abs(b.Position.Z + 0.5 * G * t * t);
            _out.WriteLine($"tolerance {tolerance * 1e3:G3} mm/s: substep {s.LastFinestSubstep * 1e6:F1} µs, {substeps} substeps, error after {t} s {error * 1e3:F4} mm (allowed {tolerance * t * 1e3:F4})");
            Assert.True(error <= tolerance * t, "within what the tolerance lets it gather");
            if (tolerance >= PhysicsScene.DefaultTolerance) Assert.Equal(5e-4, s.LastFinestSubstep, 12);   // under 1 g the default keeps the fixed substep
        }

        [Fact]
        public void TheDefaultModeIsTheFixedOneToTheBit()
        {
            Vec3 Drop(bool setMode)
            {
                var s = new PhysicsScene { AirDensity = 0, GroundMaterial = "steel" };
                if (setMode) s.StepMode = StepMode.Fixed;
                var b = s.AddBody(SceneBody.Sphere("ball", 0.02, 0.033, new Vec3(0, 0, 0.3), "steel"));
                Run(s, 0.6, 1e-3);
                return b.Position;
            }

            Assert.Equal(Drop(false), Drop(true));
        }

        [Fact]
        public void AnImpactMakesTheStepsAfterItFinerAndTheBounceIsTheFixedStepsOne()
        {
            (double Apex, double Finest, double LastH, long Substeps) Bounce(StepMode mode)
            {
                var s = new PhysicsScene { GroundMaterial = "steel", AirDensity = 0, StepMode = mode };
                double r = 0.02, h0 = 0.5;
                var b = s.AddBody(SceneBody.Sphere("ball", r, 0.033, new Vec3(0, 0, h0 + r), "steel"));
                bool up = false;
                double apex = 0, finest = 1;
                long n = Run(s, 1.2, 1e-3, () =>
                {
                    if (s.LastFinestSubstep > 0) finest = Math.Min(finest, s.LastFinestSubstep);
                    if (b.Velocity.Z > 0.1) up = true;
                    if (up) apex = Math.Max(apex, b.Position.Z - r);
                });
                return (apex, finest, s.LastFinestSubstep, n);
            }

            var fixedRun = Bounce(StepMode.Fixed);
            var adaptive = Bounce(StepMode.Adaptive);
            _out.WriteLine($"steel ball from 0.5 m: rebound fixed {fixedRun.Apex * 1e3:F1} mm ({fixedRun.Substeps} substeps), adaptive {adaptive.Apex * 1e3:F1} mm ({adaptive.Substeps} substeps, finest {adaptive.Finest * 1e6:F0} µs, last {adaptive.LastH * 1e6:F0} µs)");
            Assert.True(adaptive.Finest < 5e-4, "the impact made the steps after it finer");
            Assert.True(Math.Abs(adaptive.Apex - fixedRun.Apex) < 0.03 * fixedRun.Apex, "the bounce is the fixed step's within 3 %");
        }

        [Fact]
        public void APendulumKeepsItsPeriodAndRepeatsToTheBit()
        {
            (double Period, Vec3 End) Swing(double tolerance)
            {
                var s = Scene(StepMode.Adaptive, tolerance);
                s.GroundEnabled = false;
                double len = 0.3, t = 0.01, m = 0.2, amp = 30 * Math.PI / 180;
                var rod = s.AddBody(SceneBody.Box("rod", new Vec3(len, t, t), m, new Vec3(len / 2, 0, 1.0)));
                var hang = Quat.FromAxisAngle(Vec3.UnitY, Math.PI / 2 - amp);
                rod.Orientation = hang;
                rod.Position = new Vec3(0, 0, 1.0) + hang.Rotate(new Vec3(len / 2, 0, 0));
                var hinge = s.AddJoint(JointKind.Hinge, rod, null, new Vec3(0, 0, 1.0), Vec3.UnitY, "pivot");
                double prev = hinge.Angle, first = -1, last = -1;
                int crossings = 0;
                Run(s, 5, 1e-3, () =>
                {
                    double a = hinge.Angle - amp;
                    if (prev - amp < 0 && a >= 0)
                    {
                        if (first < 0) first = s.Time;
                        last = s.Time;
                        crossings++;
                    }

                    prev = hinge.Angle;
                });
                return ((last - first) / (crossings - 1), rod.Position);
            }

            // the physical pendulum's period at 30° (the series in θ₀ to its fourth power)
            double len0 = 0.3, t0 = 0.01, amp0 = 30 * Math.PI / 180;
            double inertia = (len0 * len0 + t0 * t0) / 12 + len0 * len0 / 4;
            double period = 2 * Math.PI * Math.Sqrt(inertia / (G * len0 / 2)) * (1 + amp0 * amp0 / 16 + 11 * Math.Pow(amp0, 4) / 3072);
            var a = Swing(PhysicsScene.DefaultTolerance);
            var b = Swing(PhysicsScene.DefaultTolerance);
            var tight = Swing(3e-4);
            _out.WriteLine($"pendulum 30°: theory {period:F5} s, default tolerance {a.Period:F5} s, 0.3 mm/s {tight.Period:F5} s");
            Assert.Equal(a.End, b.End);   // the same world twice: the same to the bit
            Assert.True(Math.Abs(a.Period - period) < 0.005 * period);
            Assert.True(Math.Abs(tight.Period - period) < 0.005 * period);
        }

        private (Dictionary<string, Vec3> Where, double Seconds, long Substeps) Template(string id, bool adaptive, double seconds)
        {
            var w = WorldCatalog.Build(id, PartLibrary.Default)!;
            if (adaptive) w.Environment.StepMode = "adaptive";
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            Assert.Equal(adaptive ? StepMode.Adaptive : StepMode.Fixed, r.Physics!.Scene.StepMode);   // the headless run reads it as the app's does
            var clock = Stopwatch.StartNew();
            long from = r.Physics.Scene.PhaseTimes.Substeps;
            for (double t = 0; t < seconds - 1e-9; t += 0.05) r.Step(0.05);
            var where = new Dictionary<string, Vec3>();
            foreach (var o in w.Objects)
                if (r.TryGetBody(o.Id, out var s)) where[o.Id] = s.Position;
            return (where, clock.Elapsed.TotalSeconds, r.Physics.Scene.PhaseTimes.Substeps - from);
        }

        [Theory]
        [InlineData("sarkac")]
        [InlineData("servo-arm")]
        public void ATemplateRunsAdaptiveAndEndsWhereTheFixedStepLeavesIt(string id)
        {
            var one = Template(id, false, 2);
            var ad = Template(id, true, 2);
            double worst = 0;
            foreach (var kv in one.Where) worst = Math.Max(worst, (ad.Where[kv.Key] - kv.Value).Length);
            _out.WriteLine($"{id}, 2 s: fixed {one.Seconds:F2} s ({one.Substeps} substeps), adaptive {ad.Seconds:F2} s ({ad.Substeps} substeps); farthest apart {worst * 1e3:F2} mm");
            Assert.True(worst < 0.005, "within 5 mm of the fixed step's");
        }
    }
}
