using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// What a break leaves is struck again at once: splinters that end in next to nothing, pressed between the others by contacts far too stiff for the steps to follow. Their swing came to
    /// 10^43 MPa: the contacts gave more than they took.
    /// </summary>
    public class StruckSplinterTests
    {
        private const double Stiff = 2e8;

        private readonly ITestOutputHelper _out;

        public StruckSplinterTests(ITestOutputHelper output) => _out = output;

        /// <summary>A glass splinter 40 mm long that runs out to a point, what lies against it anywhere, with friction any way, and a steel ball of 5 g that strikes it at <paramref name="speed"/>.</summary>
        private static (StruckPart Part, double Mass, double Ball, double Shortest) Splinter(Random r, double speed, double ultimate, double friction, bool atTip = false)
        {
            var m = StructuralMaterial.For("CAM");
            const double l = 0.04, b = 0.006, h = 0.004, ball = 0.005, radius = 0.0053;
            double tip = 0.02 + 0.1 * r.NextDouble();   // the size it ends with, of the size it begins with
            var mesh = WorldPhysics.MeshOf(CollisionShape.Box(new Vec3(l, b, h)))!;
            for (int i = 0; i < mesh.Vertices.Count; i++)
            {
                var v = mesh.Vertices[i];
                double by = v.X > 0 ? tip : 1;
                mesh.Vertices[i] = new Vec3(v.X, v.Y * by, v.Z * by);
            }

            var all = MassProperties.FromMesh(mesh, m.Density);
            for (int i = 0; i < mesh.Vertices.Count; i++) mesh.Vertices[i] -= all.CenterOfMass;
            double from = mesh.Vertices.Min(v => v.X);
            Vec3 On(double share, double side) => new Vec3(from + share * l, 0, side * h / 2 * (1 + (tip - 1) * share));
            Vec3 With(Vec3 normal)
            {
                double way = 2 * Math.PI * r.NextDouble();
                return normal + (Vec3.UnitX * Math.Cos(way) + Vec3.UnitY * Math.Sin(way)) * friction;
            }

            var struck = On(atTip ? 0.97 : 0.1 + 0.85 * r.NextDouble(), 1);
            double spring = 1e7, shortest = Math.PI * Math.Sqrt(ball * all.Mass / (ball + all.Mass) / spring);
            var rough = SectionChain.Of(mesh, Vec3.UnitX, all.Mass, m.Density, SectionChain.Fewest)!;
            var chain = SectionChain.Of(mesh, Vec3.UnitX, all.Mass, m.Density, rough.For(shortest, m.E, m.Density), new[] { struck })!;
            var part = new StruckPart(chain, m.E, m.Nu, new PartingStrength(ultimate, 1e-4, m.E, double.NaN), new List<StruckPart.Other> { new StruckPart.Other(ball, struck + Vec3.UnitZ * radius, Mat3.Identity * (0.4 * ball * radius * radius)) });
            part.Touch(0, StruckPart.Part, struck, Vec3.UnitZ, With(Vec3.UnitZ), spring, 0, speed, 0, 0.72);
            int beside = 3 + r.Next(6);
            for (int i = 0; i < beside; i++)
            {
                double side = r.Next(3) == 0 ? 1 : -1;
                part.Touch(StruckPart.Part, StruckPart.Ground, On(r.NextDouble(), side), Vec3.UnitZ * -side, With(Vec3.UnitZ * -side), Stiff, 0.02);
            }

            return (part, all.Mass, ball, shortest);
        }

        /// <summary>[sacma-gerilme], [surtunme-yonu] It never leaves with more than the ball brought, wherever and however it is held.</summary>
        [Fact]
        public void ASplinterAmongStiffContactsGetsNoMoreThanTheBallBrought()
        {
            const double speed = 5;
            var got = Enumerable.Range(0, 60).AsParallel().Select(seed =>
            {
                var (part, mass, ball, shortest) = Splinter(new Random(seed), speed, 1e30, 0.4);
                if (part.Bounce(shortest, 20) is not { } after) return (Seed: seed, Share: double.NaN);
                Vec3 its = after.Others[0].Moves - Vec3.UnitZ * speed;
                return (Seed: seed, Share: (0.5 * mass * after.Moves.LengthSquared + 0.5 * ball * its.LengthSquared) / (0.5 * ball * speed * speed));
            }).OrderByDescending(x => x.Share).ToList();
            _out.WriteLine($"of the ball's energy at most {string.Join(", ", got.Take(5).Select(x => $"{x.Share:G4} (seed {x.Seed})"))}; {got.Count(x => double.IsNaN(x.Share))} still pressed at the end");
            Assert.InRange(got[0].Share, 0, 1.01);
            Assert.True(got.Count(x => double.IsNaN(x.Share)) < 15);
        }

        /// <summary>[kopma-ani] The step in which a tip parts begins with none of its load and ends with a hundred times what it bears: it parts at its strength, on the way.</summary>
        [Fact]
        public void ATipPartsAtItsStrengthWhateverTheStepBrings()
        {
            double most = 0, latest = 0;
            for (int seed = 0; seed < 40; seed++)
            {
                var (part, _, _, shortest) = Splinter(new Random(seed), 6, 45e6, 0.2, atTip: true);
                var found = part.Run(shortest)!.Value;
                Assert.InRange(found.Load.Used, 1, double.PositiveInfinity);
                (most, latest) = (Math.Max(most, found.Load.Used), Math.Max(latest, found.When / shortest));
            }

            _out.WriteLine($"parted at {most:F4} of its strength at most, {latest:F3} of the blow's length after it began at the latest");
            Assert.InRange(most, 1, 1.002);
        }

        private static WorldPhysics Built(WorldDocument w) => WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);

        /// <summary>The speed a blow breaks from, to a twentieth.</summary>
        private static double LeastSpeed(Func<double, bool> breaks)
        {
            double holds = 0.2, least = 6;
            Assert.True(breaks(least) && !breaks(holds));
            while (least > 1.05 * holds)
            {
                double v = Math.Sqrt(holds * least);
                if (breaks(v)) least = v;
                else holds = v;
            }

            return Math.Sqrt(holds * least);
        }

        /// <summary>
        /// A glass strip on two wooden posts and a ball of its own weight that falls on it: a beam in forty of its own modes on one-sided springs, solved apart from this engine, comes to its
        /// strength at 0.85 m/s in the middle and 0.98 at 20 mm from it, with nothing lost in the touch.
        /// </summary>
        [Theory]
        [InlineData(0, 0.85)]
        [InlineData(0.02, 0.98)]
        public void AStripOnTwoPostsBreaksWhereABeamOfItsModesDoes(double beside, double beam)
        {
            double least = LeastSpeed(speed =>
            {
                var w = new WorldDocument();
                w.Environment.Fracture = true;
                foreach (double x in new[] { -0.12, 0.12 }) w.AddBody("box", 0.02, 0.08, 0.12, new WorldPose { X = x }, "AHŞAP").IsStatic = true;
                w.AddBody("box", 0.28, 0.06, 0.006, new WorldPose { Z = 0.12 }, "CAM");
                var ball = w.AddBody("sphere", 0.04, 0.04, 0.04, new WorldPose { X = beside, Z = 0.1261 }, "ÇELİK");
                var p = Built(w);
                p.BodiesOf(ball.Id).Single().Velocity = new Vec3(0, 0, -speed);
                while (p.Scene.Time < 0.01) p.Advance(p.Step, null);
                return p.Breaks.Count > 0;
            });
            _out.WriteLine($"{beside * 1e3:F0} mm beside its middle it breaks from {least:F2} m/s, the beam from {beam:F2}");
            Assert.InRange(least / beam, 0.9, 1.25);
        }

        /// <summary>
        /// [donen-sakin] A glass strip that turns about no axis of its own is pulled by it (ρ·ω²·L²/8 = 6 MPa of the 45 it bears): a ball breaks it that much sooner than one at rest. How its turning changes by
        /// itself was taken for a load that bent it: 58 MPa, more than it bears.
        /// </summary>
        [Fact]
        public void AStripThatTurnsBreaksSoonerByWhatItsTurningPulls()
        {
            double Least(double turns) => LeastSpeed(speed =>
            {
                var w = new WorldDocument();
                (w.Environment.Gravity, w.Environment.AmbientC, w.Environment.Fracture, w.Sdk.Aero.Drag) = (0, 20, true, false);
                var strip = w.AddBody("box", 0.2, 0.012, 0.004, new WorldPose { Z = 1 }, "CAM");
                var ball = w.AddBody("sphere", 0.012, 0.012, 0.012, new WorldPose { Z = 1.0041 }, "ÇELİK");
                var p = Built(w);
                p.BodiesOf(strip.Id).Single().AngularVelocity = new Vec3(0.05 * turns, 0, turns);   // (it rolls by two degrees in the blow)
                p.BodiesOf(ball.Id).Single().Velocity = new Vec3(0, 0, -speed);
                while (p.Scene.Time < 0.004) p.Advance(p.Step, null);
                return p.Breaks.Count > 0;
            });

            double still = Least(0), turning = Least(700);
            _out.WriteLine($"at rest it breaks from {still:F2} m/s, turning from {turning:F2}");
            Assert.InRange(turning / still / (1 - 2500 * 700 * 700 * 0.2 * 0.2 / 8 / 45e6), 0.92, 1.08);
        }
    }
}
