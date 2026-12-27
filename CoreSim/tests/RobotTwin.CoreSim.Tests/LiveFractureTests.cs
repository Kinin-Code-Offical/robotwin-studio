using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [canli-kirilma] A rigid part parts where a section of it cannot carry what goes through it: a clamped bar at the load the
    /// handbook gives it (b·h²·σ/6 of moment where it is brittle, b·h²·σ/4 where it flows), a hit one where its moment is largest and
    /// only when the hit brings the energy, in pieces that have the mass, the momentum and the angular momentum it had.
    /// </summary>
    public class LiveFractureTests
    {
        private readonly ITestOutputHelper _out;

        public LiveFractureTests(ITestOutputHelper output) => _out = output;

        private static WorldDocument Space(double gravity = 0)
        {
            var w = new WorldDocument();
            w.Environment.Gravity = gravity;
            w.Environment.AmbientC = 20;
            w.Environment.Fracture = true;
            w.Sdk.Aero.Drag = false;
            return w;
        }

        private static WorldPhysics Build(WorldDocument w)
        {
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            p.Scene.AirDensity = 0;
            foreach (var b in p.Scene.Bodies) b.LinearDrag = b.AngularDrag = 0;
            return p;
        }

        /// <summary>A bar clamped at one end in a fixed block, its tip pushed harder and harder.</summary>
        [Theory]
        [InlineData("CAM", 6.0, true)]
        [InlineData("CAM", 6.0, false)]
        [InlineData("PLA", 0, true)]
        [InlineData("ALÜMİNYUM", 4.0, true)]
        public void AClampedBarBreaksAtTheHandbooksLoad(string material, double divisor, bool anchored)
        {
            const double b = 0.01, h = 0.012, l = 0.2;
            var m = StructuralMaterial.For(material);
            if (divisor == 0) divisor = m.Elongation < 0.05 ? 6 : 4;
            var w = Space();
            var block = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = -0.025, Z = 0.975 }, "ÇELİK");
            block.IsStatic = true;
            var bar = w.AddBody("box", l, b, h, new WorldPose { X = l / 2, Z = 1 - h / 2 }, material);
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = bar.Id, ObjectB = block.Id, AnchorX = anchored ? 0 : 0.0375, AnchorZ = 1 });   // (a joint given no place stands between the two middles)
            double expected = b * h * h * m.Ultimate / divisor / (0.96 * l);   // the first section is a twenty-fifth of the bar in
            w.Loads = new List<TimedLoad>
            {
                new TimedLoad { Id = "L1", Target = bar.Id, Kind = TimedLoadKind.Force, Z = -2 * expected, Start = 0, Duration = 4, Rise = 4, At = new[] { l / 2, 0, h } }
            };
            var p = Build(w);
            double force = 0;
            while (p.Breaks.Count == 0 && p.Scene.Time < 3.9)
            {
                force = p.TimedLoadNow("L1") is { } now ? -now.Force.Z : 0;
                p.Advance(p.Step, null);
            }

            Assert.True(p.Breaks.Count > 0, "it did not break");
            var broke = p.Breaks[0];
            double bent = p.Bends.Sum(x => x.Angle);   // [canli-hasar] a ductile one hangs down by then: the push has a shorter arm
            expected /= Math.Cos(bent);
            _out.WriteLine($"{material}: broke at {force:F1} N of {expected:F1}, {broke.Point.X * 1000:F1} mm from the clamp, bent {bent * 180 / Math.PI:F0}°, {broke.Pieces} pieces");
            Assert.InRange(force / expected, 0.97, 1.03);
            Assert.InRange(broke.Point.X, 0, 0.1 * l);
            Assert.Equal(2, broke.Pieces);
            var pieces = p.PiecesOf(bar.Id)!;
            Assert.Equal(p.Scene.Bodies.Where(x => x.Tag == bar).Sum(x => x.Mass), pieces.Sum(x => x.Body.Mass), 9);
        }

        [Fact]
        public void ABreakKeepsTheMassTheMomentumAndTheTurning()
        {
            // a glass bar thrown turning in empty space into a heavy steel block's edge
            var w = Space();
            var bar = w.AddBody("box", 0.3, 0.02, 0.01, new WorldPose { Z = 10 }, "CAM");
            var block = w.AddBody("box", 0.05, 0.2, 0.05, new WorldPose { X = 0.05, Z = 9.9 }, "ÇELİK");
            w.Loads = new List<TimedLoad>
            {
                new TimedLoad { Id = "L1", Target = bar.Id, Kind = TimedLoadKind.Velocity, Z = -15, Start = 0 },
                new TimedLoad { Id = "L2", Target = bar.Id, Kind = TimedLoadKind.Spin, X = 1, Y = 5, Z = 2, Start = 0 }
            };
            var p = Build(w);
            (Vec3 L, Vec3 H, double M) Sum()
            {
                Vec3 l = Vec3.Zero, h = Vec3.Zero;
                double m = 0;
                foreach (var b in p.Scene.Bodies.Where(b => !b.IsStatic))
                {
                    l += b.LinearMomentum;
                    h += b.Position.Cross(b.LinearMomentum) + b.SpinMomentum;
                    m += b.Mass;
                }

                return (l, h, m);
            }

            p.Advance(2e-3, null);
            var before = Sum();
            for (int i = 0; i < 300; i++) p.Advance(p.Step, null);
            var after = Sum();
            foreach (var b in p.Breaks) _out.WriteLine($"{b.Time * 1000:F1} ms: {b.Stress / 1e6:F0} MPa, {(b.Knock ? "a knock" : "a load")}, {b.Energy * 1000:F1} mJ, {b.Pieces} pieces");
            Assert.NotEmpty(p.Breaks);
            Assert.Equal(before.M, after.M, 9);
            Assert.InRange((after.L - before.L).Length / before.L.Length, 0, 1e-6);
            _out.WriteLine($"L {before.L} → {after.L}; H {before.H} → {after.H}");
            Assert.InRange((after.H - before.H).Length / (before.L.Length * 0.15), 0, 1e-5);   // of what the blow can turn the bar with: its momentum on half the bar's length
        }

        [Fact]
        public void ASoftKnockDoesNotBreakAndAHardOneDoesAtTheMiddle()
        {
            // a glass strip on two supports, a steel ball dropped on its middle from 7 cm, from 20 and from a metre: by its modes it parts at
            // 1.5 m/s or so (StruckPartTests); held still, the blow's peak would break it from 5 mm
            (int Breaks, double At) Drop(double height)
            {
                var w = Space(9.81);
                foreach (double x in new[] { -0.1, 0.1 })
                {
                    var s = w.AddBody("box", 0.01, 0.06, 0.1, new WorldPose { X = x }, "ÇELİK");
                    s.IsStatic = true;
                }

                var strip = w.AddBody("box", 0.24, 0.04, 0.004, new WorldPose { Z = 0.1 }, "CAM");
                w.AddBody("sphere", 0.02, 0.02, 0.02, new WorldPose { X = 0.002, Z = 0.104 + height }, "ÇELİK");
                var p = Build(w);
                for (int i = 0; i < 1000 && p.Breaks.Count == 0; i++) p.Advance(p.Step, null);
                foreach (var b in p.Breaks) _out.WriteLine($"{height} m: {b.Time:F3} s, x {b.Point.X * 1000:F1} mm, {b.Stress / 1e6:F0} MPa, {b.Energy * 1000:F2} mJ, {(b.Knock ? "a knock" : "a load")}");
                return (p.Breaks.Count, p.Breaks.Count > 0 ? p.Breaks[0].Point.X : double.NaN);
            }

            Assert.Equal(0, Drop(0.07).Breaks);
            Assert.Equal(1, Drop(0.2).Breaks);
            var hard = Drop(1);
            Assert.InRange(hard.Breaks, 1, 8);   // (it goes on into the pieces in the same step: as many in all as when they waited for the next ones)
            Assert.InRange(hard.At, -0.02, 0.02);
        }

        /// <summary>
        /// [kirilma-salinim] A glass strip held at one end, struck near the other: the blow is over in a tenth of a millisecond, the strip
        /// swings for sixteen. It breaks at its root, and the ball is on its way back by then.
        /// </summary>
        [Fact]
        public void AStripStruckAtItsEndBreaksAtItsRootOnceTheBallIsGone()
        {
            var w = Space();
            w.AddBody("box", 0.05, 0.06, 0.05, new WorldPose { X = -0.145, Z = 0.077 }, "ÇELİK").IsStatic = true;
            var strip = w.AddBody("box", 0.24, 0.04, 0.004, new WorldPose { Z = 0.1 }, "CAM");
            var ball = w.AddBody("sphere", 0.02, 0.02, 0.02, new WorldPose { X = 0.11, Z = 0.11 }, "ÇELİK");
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = strip.Id, ObjectB = w.Objects[0].Id, AnchorX = -0.12, AnchorZ = 0.102 });
            w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = ball.Id, Kind = TimedLoadKind.Velocity, Z = -1.8, Start = 0 } };
            var p = Build(w);
            var b = p.Scene.Bodies.First(x => x.Tag == ball);
            double struck = double.NaN;
            while (p.Breaks.Count == 0 && p.Scene.Time < 0.05)
            {
                p.Advance(p.Step, null);
                if (double.IsNaN(struck) && b.PeakImpactForce > 0) struck = p.Scene.Time;
            }

            Assert.NotEmpty(p.Breaks);
            var broke = p.Breaks[0];
            _out.WriteLine($"struck at {struck * 1000:F0} ms, broke at {broke.Time * 1000:F0} ms, {broke.Point.X * 1000 + 120:F1} mm from the clamp, {broke.Stress / 1e6:F1} MPa; the ball goes at {b.Velocity.Z:F2} m/s");
            Assert.InRange(broke.Time - struck, 0.5e-3, 6e-3);
            Assert.InRange(broke.Point.X + 0.12, 0, 0.012);
            Assert.True(b.Velocity.Z > 0.5);
            Assert.True(broke.Knock);
        }

        /// <summary>
        /// [kirilma-salinim] A glass bar fixed in a steel block: nothing touches the bar, the block lands and stops under it. It breaks at its
        /// root at the speed the cantilever's modes give under the block's stop (its landing is half a sine of 6.7 ms on this floor).
        /// </summary>
        [Fact]
        public void ABarBreaksOffTheBlockThatLands()
        {
            const double L = 0.2, h = 0.006;   // (thin enough for the block not to rock under it)
            var glass = StructuralMaterial.For("CAM");
            (bool Broke, double At, double Lasts, double Back) Land(double v)
            {
                var w = Space();
                var block = w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { X = -0.05, Z = 0.0035 * v }, "ÇELİK");
                var bar = w.AddBody("box", L, h, h, new WorldPose { X = L / 2, Z = 0.0035 * v + 0.05 }, "CAM");
                w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = bar.Id, ObjectB = block.Id, AnchorX = 0, AnchorZ = 0.0035 * v + 0.05 + h / 2 });
                w.Loads = new[] { block, bar }.Select((o, i) => new TimedLoad { Id = "L" + i, Target = o.Id, Kind = TimedLoadKind.Velocity, Z = -v, Start = 0 }).ToList();
                var p = Build(w);
                var b = p.Scene.Bodies.First(x => x.Tag == block);
                double lasts = 0, back = 0;
                while (p.Breaks.Count == 0 && p.Scene.Time < 0.03)
                {
                    p.Advance(p.Step, null);
                    if (b.PeakImpactForce > 0) (lasts, back) = (b.PeakImpactDuration, b.PeakImpactImpulse / (b.PeakImpactMass * b.PeakImpactSpeed) - 1);
                }

                return (p.Breaks.Count > 0, p.Breaks.Count > 0 ? p.Breaks[0].Point.X : double.NaN, lasts, back);
            }

            // the modes of a bar held at one end whose hold goes from v to −e·v: to rest in half of π·√(m/k), and back in e of that
            double ei = glass.E * h * h * h * h / 12, line = glass.Density * h * h, near = 0.04 * L;
            var (_, _, lasting, e) = Land(1);
            double squeeze = lasting / (1 + e), most = 0;
            double Stop(double t) => t < squeeze ? Math.PI / 2 / squeeze * Math.Sin(Math.PI / 2 * (t / squeeze)) : t < lasting ? Math.PI / 2 / squeeze * Math.Cos(Math.PI / 2 * ((t - squeeze) / (e * squeeze))) : 0;
            var z = new[] { 1.875104069, 4.694091133, 7.854757438, 10.99554073, 14.13716839 };
            double[] x = new double[z.Length], xd = new double[z.Length];
            for (double t = 0; t < lasting + 3e-3; t += 2e-7)
            {
                double moment = 0;
                for (int i = 0; i < z.Length; i++)
                {
                    double s = (Math.Cosh(z[i]) + Math.Cos(z[i])) / (Math.Sinh(z[i]) + Math.Sin(z[i])), beta = z[i] / L, w2 = beta * beta * beta * beta * ei / line;
                    xd[i] += (Stop(t) * 2 * s / beta / L - w2 * x[i]) * 2e-7;
                    x[i] += xd[i] * 2e-7;
                    moment += ei * beta * beta * (Math.Cosh(beta * near) + Math.Cos(beta * near) - s * (Math.Sinh(beta * near) + Math.Sin(beta * near))) * x[i];
                }

                most = Math.Max(most, Math.Abs(moment));
            }

            double speed = glass.Ultimate * h * h * h / 6 / most, lo = 0.5 * speed, hi = 2 * speed, at = double.NaN;
            for (int i = 0; i < 8; i++)
            {
                double v = Math.Sqrt(lo * hi);
                var landed = Land(v);
                if (landed.Broke) (hi, at) = (v, landed.At);
                else lo = v;
            }

            _out.WriteLine($"breaks from {hi:F2} m/s, {at * 1000:F1} mm from the block; by the bar's modes {speed:F2} m/s ({lasting * 1e3:F1} ms, gives back {e:F2})");
            ValidationRecord.Row("fracture.landing-block", speed, hi, "m/s", 2);
            Assert.InRange(hi / speed, 0.94, 1.06);
            Assert.InRange(at, 0, 0.1 * L);
        }

        /// <summary>
        /// A steel ball dropped a metre on a glass strip on two supports: what it meets once the glass is in pieces are the pieces near
        /// it, a tenth of its own mass, so it goes on down through them. The energy books close over it.
        /// </summary>
        [Fact]
        public void ABallGoesThroughTheGlassItBreaks()
        {
            var w = Space(9.81);
            foreach (double x in new[] { -0.12, 0.12 }) w.AddBody("box", 0.02, 0.08, 0.12, new WorldPose { X = x }, "AHŞAP").IsStatic = true;
            var strip = w.AddBody("box", 0.28, 0.06, 0.006, new WorldPose { Z = 0.12 }, "CAM");
            var ball = w.AddBody("sphere", 0.04, 0.04, 0.04, new WorldPose { X = 0.004, Z = 1.126 }, "ÇELİK");
            var p = Build(w);
            var it = p.Scene.Bodies.First(b => b.Tag == ball);
            double fallen = Math.Sqrt(2 * 9.81 * 1);
            while (p.Breaks.Count == 0 && p.Scene.Time < 1) p.Advance(p.Step, null);
            Assert.NotEmpty(p.Breaks);
            Assert.InRange(-it.Velocity.Z / fallen, 0.86, 1.0);   // it has only given what the breaks took and what the pieces under it go with, or jam with
            while (it.Position.Z > 0.1 && p.Scene.Time < 1) p.Advance(p.Step, null);
            double left = -it.Velocity.Z / fallen;
            _out.WriteLine($"{p.Breaks.Count} breaks, {p.Breaks.Sum(b => b.Energy) * 1000:F1} mJ; the ball has {left:P0} of its speed");
            Assert.InRange(left, 0.72, 0.98);
            Assert.InRange(p.Breaks.Count, 2, 40);
            for (int i = 0; i < 300; i++) p.Advance(p.Step, null);
            while (Math.Abs(p.Scene.Time / WorldPhysics.ThermalStep - Math.Round(p.Scene.Time / WorldPhysics.ThermalStep)) > 0.01) p.Advance(p.Step, null);   // the contacts' heat is booked every 50 ms
            var mechanical = p.EnergyBalance().First(a => a.Account == EnergyAccount.Mechanical);
            _out.WriteLine($"mechanical unbooked {mechanical.Unaccounted * 1000:F2} mJ of {mechanical.Out * 1000:F0}");
            Assert.InRange(Math.Abs(mechanical.Unaccounted) / mechanical.Out, 0, 0.01);
            Assert.Equal(0.28 * 0.06 * 0.006 * StructuralMaterial.For("CAM").Density, p.PiecesOf(strip.Id)!.Sum(x => x.Body.Mass), 6);
            Assert.All(p.PiecesOf(strip.Id)!, x => Assert.InRange(x.Body.Position.Z, 0, 0.6));   // none through the ground
        }

        /// <summary>
        /// [sikisan-enerji] How much the ball keeps hangs on which pieces jam between the others on their way out, and that is chance: put down a millimetre or two aside it is anything
        /// from 75 to 93 %. Forty of them solved to the end, with 400 rounds a substep, keep 94.5 % (the median) as the glass breaks and 84 to 85 % as they come out under it.
        /// </summary>
        [Fact]
        public void BallsThroughGlassKeepWhatTheFullSolutionLeavesThem()
        {
            const int n = 24;
            double fallen = Math.Sqrt(2 * 9.81 * 1);
            var broke = new double[n];
            var left = new double[n];
            System.Threading.Tasks.Parallel.For(0, n, i =>
            {
                var random = new Random(i);
                double Off() => 0.004 * (random.NextDouble() - 0.5);
                var w = Space(9.81);
                foreach (double x in new[] { -0.12, 0.12 }) w.AddBody("box", 0.02, 0.08, 0.12, new WorldPose { X = x }, "AHŞAP").IsStatic = true;
                w.AddBody("box", 0.28, 0.06, 0.006, new WorldPose { Z = 0.12 }, "CAM");
                var ball = w.AddBody("sphere", 0.04, 0.04, 0.04, new WorldPose { X = 0.004 + Off(), Y = Off(), Z = 1.128 + Off() }, "ÇELİK");
                var p = Build(w);
                var it = p.Scene.Bodies.First(b => b.Tag == ball);
                while (p.Breaks.Count == 0 && p.Scene.Time < 1) p.Advance(p.Step, null);
                broke[i] = -it.Velocity.Z / fallen;
                while (it.Position.Z > 0.1 && p.Scene.Time < 1) p.Advance(p.Step, null);
                left[i] = -it.Velocity.Z / fallen;
            });

            Array.Sort(broke);
            Array.Sort(left);
            _out.WriteLine($"as it breaks {broke[0]:F3} .. {broke[n / 2]:F3} .. {broke[n - 1]:F3}; under it {left[0]:F3} .. {left[n / 2]:F3} .. {left[n - 1]:F3} of the speed");
            Assert.InRange(broke[n / 2], 0.93, 0.975);
            Assert.InRange(left[n / 2], 0.80, 0.89);
            Assert.InRange(broke[0], 0.86, 1);
            Assert.InRange(left[0], 0.72, 1);
            Assert.InRange(left[n - 1], 0.8, 0.97);
        }

        /// <summary>A bar pulled down at its tip until it breaks at its clamp: the pull goes on with the tip, at the point it was put on, and the stub is let go.
        /// [kirik-itis] What pulls has the mass that weighs its force: the point goes down as that falls, not as a bare force would throw a light tip.</summary>
        [Fact]
        public void APullOnTheTipGoesWithTheTip()
        {
            var w = Space();
            w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = -0.025, Z = 0.975 }, "ÇELİK").IsStatic = true;
            var bar = w.AddBody("box", 0.2, 0.01, 0.012, new WorldPose { X = 0.1, Z = 0.994 }, "CAM");
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = bar.Id, ObjectB = w.Objects[0].Id, AnchorX = 0, AnchorZ = 1 });
            w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = bar.Id, Kind = TimedLoadKind.Force, Z = -120, Start = 0, Duration = 4, Rise = 4, At = new[] { 0.1, 0, 0.012 } } };
            var p = Build(w);
            while (p.Breaks.Count == 0 && p.Scene.Time < 3.9) p.Advance(p.Step, null);
            double force = -p.TimedLoadNow("L1")!.Value.Force.Z;
            var tip = p.PiecesOf(bar.Id)!.Select(x => x.Body).OrderByDescending(b => b.Position.X).First();
            double Down() => -(tip.Velocity + tip.AngularVelocity.Cross(p.TimedLoadNow("L1")!.Value.Point - tip.Position)).Z;
            p.Advance(p.Step, null);
            double was = Down(), since = p.Scene.Time;
            for (int i = 0; i < 30; i++) p.Advance(p.Step, null);
            var now = p.TimedLoadNow("L1")!.Value;
            double gained = (Down() - was) / (p.Scene.Time - since);
            _out.WriteLine($"{force:F1} N on {tip.Mass * 1000:F1} g: its point gains {gained:F2} m/s a second; it is at {now.Point}");
            Assert.InRange(gained / 9.80665, 0.95, 1.05);
            Assert.InRange((now.Point - tip.Position).Length, 0.08, 0.11);
            foreach (var stub in p.PiecesOf(bar.Id)!.Select(x => x.Body).Where(b => b != tip)) Assert.InRange(stub.Position.Z, 0.9965, 1.0005);   // back up in its clamp, whose screws gave 3 mm under the pull
        }

        [Fact]
        public void WhatHungOnTheBarStaysOnThePieceItIsOn()
        {
            // a glass bar hung by a hinge at each end of its upper edge: cut by a push, one half still hangs left and one right
            var w = Space(9.81);
            var bar = w.AddBody("box", 0.4, 0.01, 0.01, new WorldPose { Z = 1 }, "CAM");
            foreach (double x in new[] { -0.19, 0.19 })
                w.Joints.Add(new WorldJoint { Id = "J" + (x < 0 ? 1 : 2), Kind = WorldJointKind.Hinge, ObjectA = bar.Id, AnchorX = x, AnchorZ = 1.01, AxisX = 0, AxisY = 1, AxisZ = 0 });
            w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = bar.Id, Kind = TimedLoadKind.Force, Z = -400, Start = 0.1, Duration = 2, Rise = 2, At = new[] { 0, 0, 0.01 } } };
            var p = Build(w);
            while (p.Breaks.Count == 0 && p.Scene.Time < 2) p.Advance(p.Step, null);
            Assert.NotEmpty(p.Breaks);
            p.SetTimedLoads(null);
            for (int i = 0; i < 1500; i++) p.Advance(p.Step, null);
            Assert.Equal(2, p.Scene.Joints.Select(j => j.ChildBody).Distinct().Count());
            foreach (var j in p.Scene.Joints) Assert.InRange((j.WorldAnchor - new Vec3(j.Id == "J1" ? -0.19 : 0.19, 0, 1.01)).Length, 0, 1e-4);
            foreach (var piece in p.PiecesOf(bar.Id)!) Assert.True(piece.Body.Position.Z < 1, $"{piece.Body.Position}");
        }

        /// <summary>
        /// Its hinges on its middle line instead, the halves of the bar lean on each other above that line and stand, an arch of two stones: each
        /// half's weight about its hinge is the thrust between them times how high it passes. Their faces are flat and square on each other, so
        /// how high is for them to share: from their upper edges alone, as of two rigid stones, to all of the upper half, as of two that give.
        /// </summary>
        [Fact]
        public void TheHalvesOfABarHingedOnItsMiddleLineStandAsAnArch()
        {
            const double l = 0.4, h = 0.01, out_ = 0.19;
            var w = Space(9.81);
            var bar = w.AddBody("box", l, 0.01, h, new WorldPose { Z = 1 }, "CAM");
            foreach (double x in new[] { -out_, out_ })
                w.Joints.Add(new WorldJoint { Id = "J" + (x < 0 ? 1 : 2), Kind = WorldJointKind.Hinge, ObjectA = bar.Id, AnchorX = x, AnchorZ = 1 + h / 2, AxisX = 0, AxisY = 1, AxisZ = 0 });
            w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = bar.Id, Kind = TimedLoadKind.Force, Z = -400, Start = 0.1, Duration = 2, Rise = 2, At = new[] { 0, 0, h } } };
            var p = Build(w);
            while (p.Breaks.Count == 0 && p.Scene.Time < 2) p.Advance(p.Step, null);
            Assert.NotEmpty(p.Breaks);
            p.SetTimedLoads(null);
            for (int i = 0; i < 300; i++) p.Advance(p.Step, null);
            var pieces = p.PiecesOf(bar.Id)!;
            double turns = pieces[0].Body.Mass * 9.81 * (out_ - l / 4);   // each half's weight about its hinge
            var met = new List<ContactSample>();
            p.Scene.CopyContacts(met);
            double thrust = met.Sum(c => Math.Abs(c.ForceOnA.X)), about = met.Sum(c => Math.Abs(c.ForceOnA.X) * (c.Point.Z - (1 + h / 2)));
            _out.WriteLine($"thrust {thrust:F3} N, {about / thrust * 1e3:F2} mm above the hinges; {about * 1e3:F3} N·mm of the {turns * 1e3:F3} the weight asks");
            Assert.Equal(turns, about, 0.005 * turns);
            Assert.InRange(thrust, turns / (h / 2) * 0.995, turns / (h / 3) * 1.005);
            foreach (var j in p.Scene.Joints) Assert.Equal(thrust, Math.Abs(j.ReactionForce.X), 0.005 * thrust);
            for (int i = 0; i < 1200; i++) p.Advance(p.Step, null);

            foreach (var piece in pieces) Assert.InRange(piece.Body.Position.Z, 1 + h / 2 - 1e-4, 1 + h / 2 + 1e-4);
        }

        [Fact]
        public void TheApiTellsTheBreaks()
        {
            using var s = new Automation.ApiSession();
            System.Text.Json.Nodes.JsonObject Ok(string method, string p)
            {
                var reply = System.Text.Json.Nodes.JsonNode.Parse(s.Handle($"{{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"{method}\",\"params\":{p}}}")!)!;
                Assert.True(reply["error"] == null, $"{method}: {reply["error"]}");
                return (System.Text.Json.Nodes.JsonObject)reply["result"]!;
            }

            Ok("world.load", "{\"example\":\"empty\",\"firmware\":false,\"environment\":{\"fracture\":true}}");
            Ok("world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.02,0.08,0.12],\"fixed\":true,\"name\":\"S1\",\"position\":[-0.12,0,0]},"
                + "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.02,0.08,0.12],\"fixed\":true,\"name\":\"S2\",\"position\":[0.12,0,0]},"
                + "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.28,0.06,0.006],\"name\":\"strip\",\"material\":\"CAM\",\"position\":[0,0,0.12]},"
                + "{\"op\":\"add_body\",\"shape\":\"sphere\",\"size\":[0.04,0.04,0.04],\"name\":\"ball\",\"material\":\"ÇELİK\",\"position\":[0.004,0,0.6]}]}");
            Assert.True((bool)Ok("breaks.list", "{}")["enabled"]!);
            Assert.Empty((System.Text.Json.Nodes.JsonArray)Ok("breaks.list", "{}")["breaks"]!);
            Ok("sim.step", "{\"duration\":0.5}");
            var told = Ok("breaks.list", "{}");
            var first = told["breaks"]![0]!;
            Assert.Equal("strip", (string)first["name"]!);
            Assert.Equal("knock", (string)first["cause"]!);
            Assert.True((double)first["used"]! >= 1);
            Assert.Equal((int)told["breaks"]!.AsArray()[^1]!["pieces"]!, told["pieces"]!.AsArray().Count);
            Assert.Equal(0.28 * 0.06 * 0.006 * StructuralMaterial.For("CAM").Density, told["pieces"]!.AsArray().Sum(x => (double)x!["mass_kg"]!), 6);
        }

        /// <summary>A recording keeps the pieces from the break on, whole before it, and a saved one reads the same; the part's loads end where it breaks.</summary>
        [Fact]
        public void ARecordingKeepsThePieces()
        {
            var w = Space(9.81);
            foreach (double x in new[] { -0.12, 0.12 }) w.AddBody("box", 0.02, 0.08, 0.12, new WorldPose { X = x }, "AHŞAP").IsStatic = true;
            var strip = w.AddBody("box", 0.28, 0.06, 0.006, new WorldPose { Z = 0.12 }, "CAM");
            w.AddBody("sphere", 0.04, 0.04, 0.04, new WorldPose { X = 0.004, Z = 0.326 }, "ÇELİK");
            var r = CoreSim.Analysis.AnalysisRun.Run(w, new CoreSim.Analysis.AnalysisSettings
            {
                Preset = CoreSim.Analysis.AnalysisPreset.Custom, Duration = 0.4, OutputRate = 200, Accuracy = CoreSim.Analysis.AccuracyPreset.Standard, Firmware = false
            });
            Assert.NotNull(r.Breaks);
            double at = r.Breaks!.Stages[0].Times[0];
            _out.WriteLine($"broken from {at:F3} s, {r.Breaks.Stages.Count} stages, {r.Breaks.Stages[^1].Meshes.Count} pieces");
            Assert.Null(r.Breaks.At(strip.Id, at - 1e-3));
            Assert.InRange(at, 0.2, 0.22);   // √(2·0.2/9.81) = 0.202 s
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rw-break-" + Guid.NewGuid().ToString("N") + CoreSim.Analysis.AnalysisResult.Extension);
            try
            {
                r.Save(path);
                var back = CoreSim.Analysis.AnalysisResult.Load(path).Breaks!;
                var was = r.Breaks.At(strip.Id, 0.4)!;
                var now = back.At(strip.Id, 0.4)!;
                Assert.Equal(was.Count, now.Count);
                for (int i = 0; i < was.Count; i++)
                {
                    Assert.Equal(was[i].Position, now[i].Position);
                    Assert.Equal(was[i].Mesh.Indices, now[i].Mesh.Indices);
                    Assert.InRange((was[i].Mesh.Vertices[0] - now[i].Mesh.Vertices[0]).Length, 0, 1e-7);
                }
            }
            finally
            {
                System.IO.File.Delete(path);
            }
        }

        /// <summary>
        /// [kirilma-render] A render with stress of a strip that breaks on the way: it is solved as the whole strip it was, for the loads up to
        /// the break, and says when it broke. It was solved and painted as the one piece its body went on as, from the start.
        /// </summary>
        [Fact]
        public void ARendersStressIsTheWholePartsUpToTheBreak()
        {
            var w = Space(9.81);
            foreach (double x in new[] { -0.12, 0.12 }) w.AddBody("box", 0.02, 0.08, 0.12, new WorldPose { X = x }, "AHŞAP").IsStatic = true;
            var strip = w.AddBody("box", 0.28, 0.06, 0.006, new WorldPose { Z = 0.12 }, "CAM");
            w.AddBody("sphere", 0.04, 0.04, 0.04, new WorldPose { X = 0.004, Z = 0.326 }, "ÇELİK");
            var r = CoreSim.Analysis.AnalysisRun.Run(w, new CoreSim.Analysis.AnalysisSettings
            {
                Preset = CoreSim.Analysis.AnalysisPreset.Custom, Duration = 0.3, OutputRate = 200, Accuracy = CoreSim.Analysis.AccuracyPreset.Standard, Firmware = false,
                Stress = true, StressObjects = new List<string> { strip.Id }, StressInstants = 4
            });
            double at = r.Breaks!.BrokeAt(strip.Id)!.Value;
            var st = Assert.Single(r.Stress);
            var x0 = Enumerable.Range(0, st.NodeCount).Select(n => st.Node(n).X).ToList();
            _out.WriteLine($"broke at {at:F3} s; solved over {(x0.Max() - x0.Min()) * 1000:F1} mm, {st.Frames.Count} moments up to {st.Frames.Max(f => f.Time):F3} s, middle {st.BodyOffset}; {st.Notes[0]}");
            Assert.InRange(x0.Max() - x0.Min(), 0.279, 0.281);
            Assert.InRange(st.BodyOffset.X, -1e-6, 1e-6);
            Assert.All(st.Frames, f => Assert.True(f.Time <= at));
            Assert.Contains("kırıldı", st.Notes[0]);
        }

        /// <summary>Nothing in the app's own worlds is loaded past what it carries: two seconds of each, nothing breaks.</summary>
        [Fact]
        [Trait("Speed", "Slow")]
        public void NoTemplateBreaksByItself()
        {
            var failed = new List<string>();
            foreach (string id in WorldCatalog.Names)
            {
                var w = WorldCatalog.Build(id, PartLibrary.Default)!;
                w.Environment.Fracture = true;
                var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
                for (int i = 0; i < 2000 && p.Breaks.Count + p.Bends.Count == 0; i++) p.Advance(p.Step, null);
                foreach (var b in p.Bends) failed.Add($"{id}: {w.Find(b.ObjectId)?.Name} bent at {b.Time:F2} s, {b.Angle * 180 / Math.PI:F2}°, {b.Holds:F2} N·m");
                foreach (var b in p.Breaks) failed.Add($"{id}: {w.Find(b.ObjectId)?.Name} at {b.Time:F2} s, {b.Stress / 1e6:F0} MPa, {(b.Knock ? "a knock" : "a load")}");
            }

            foreach (var f in failed) _out.WriteLine(f);
            Assert.Empty(failed);
        }
    }
}
