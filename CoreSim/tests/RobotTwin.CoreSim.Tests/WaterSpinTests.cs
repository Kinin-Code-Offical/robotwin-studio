using System;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Fluids;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [su-donus] What the water does to a body turning in it: the push on every wet place of its faces, whichever way the faces are
    /// split into triangles, and the drag where the water is.
    /// </summary>
    public sealed class WaterSpinTests
    {
        private readonly ITestOutputHelper _out;

        public WaterSpinTests(ITestOutputHelper output) => _out = output;

        private static Vec3 Push(HydroShape shape, Vec3 at, Quat turned, Vec3 com, Vec3 spin, double level, Vec3 up)
        {
            var plane = new Vec3(0, 0, level);
            shape.Submerge(at, turned, plane, up);
            return shape.SpinPush(com, spin, plane, up);
        }

        [Fact]
        public void ABlockTurningUnderWaterMeetsTheWaterItsFacesPush()
        {
            // half its sides a, b, c, about its c axis: each of the four faces beside it pushes with one half, ∫ y³ dy · 2c = b⁴·c/2
            const double a = 0.05, b = 0.03, c = 0.02, spin = 3;
            var block = HydroShape.For(CollisionShape.Box(new Vec3(2 * a, 2 * b, 2 * c)));
            var deep = Push(block, Vec3.Zero, Quat.Identity, Vec3.Zero, new Vec3(0, 0, spin), 1, Vec3.UnitZ);
            double theory = -spin * spin * c * (Math.Pow(a, 4) + Math.Pow(b, 4));
            Assert.Equal(theory, deep.Z, Math.Abs(theory) * 1e-12);
            Assert.InRange(Math.Abs(deep.X) + Math.Abs(deep.Y), 0, Math.Abs(theory) * 1e-12);

            // half out of the water: the wet half of the same faces
            var half = Push(block, Vec3.Zero, Quat.Identity, Vec3.Zero, new Vec3(0, 0, spin), 0, Vec3.UnitZ);
            Assert.Equal(theory / 2, half.Z, Math.Abs(theory) * 1e-12);
            Assert.Equal(0, Push(block, Vec3.Zero, Quat.Identity, Vec3.Zero, new Vec3(0, 0, spin), -c, Vec3.UnitZ).Length);
        }

        [Fact]
        public void TheMirrorImageTurnsTheMirroredWay()
        {
            var random = new Random(2612);
            double R(double most) => (2 * random.NextDouble() - 1) * most;
            var block = HydroShape.For(CollisionShape.Box(new Vec3(0.3, 0.15, 0.08)));
            var bar = HydroShape.For(CollisionShape.Cylinder(0.04, 0.2));
            double worst = 0;
            for (int i = 0; i < 400; i++)
            {
                var shape = i % 2 == 0 ? block : bar;
                Vec3 at = new Vec3(R(0.2), R(0.2), R(0.05)), com = at + new Vec3(R(0.03), R(0.03), R(0.03)), spin = new Vec3(R(5), R(5), R(5)), up = new Vec3(R(0.3), R(0.3), 1).Normalized();
                var q = Quat.FromAxisAngle(new Vec3(R(1), R(1), R(1)).Normalized(), R(Math.PI));
                var push = Push(shape, at, q, com, spin, 0, up);
                // in the mirror y → −y a turn keeps its y and has its x and z the other way
                Vec3 Place(Vec3 v) => new Vec3(v.X, -v.Y, v.Z);
                Vec3 Turn(Vec3 v) => new Vec3(-v.X, v.Y, -v.Z);
                var image = Push(shape, Place(at), new Quat(q.W, -q.X, q.Y, -q.Z), Place(com), Turn(spin), 0, Place(up));
                if (push.Length > 1e-9) worst = Math.Max(worst, (Turn(image) - push).Length / push.Length);
                Assert.True(push.Dot(spin) <= 0, "the water never turns it faster");
            }

            _out.WriteLine($"400 bodies and their images: the pushes part by {worst:E1} of themselves at the most");
            Assert.InRange(worst, 0, 1e-9);
        }

        [Fact]
        public void ABoatHeadingIntoTheWavesNeitherRollsNorTurnsByItself()
        {
            var w = WorldCatalog.Build("lake", PartLibrary.Default);
            var hull = w.Objects.First(o => o.Id == "O2");
            var r = new WorldRunner(w, new RunnerOptions { Clock = 0 });
            double aside = 0, pitch = 0;
            for (int i = 0; i < 30; i++)
            {
                r.Step(0.1);
                var pose = r.Physics!.PoseOf(hull.Id)!.Value;
                Vec3 along = pose.Orientation.Rotate(Vec3.UnitX), up = pose.Orientation.Rotate(Vec3.UnitZ);
                pitch = Math.Max(pitch, Math.Abs(along.Z));
                aside = Math.Max(aside, Math.Max(Math.Abs(along.Y), Math.Max(Math.Abs(up.Y), Math.Abs(pose.Position.Y))));
                Assert.True(pose.Position.Z > 0.9, $"it rides them: its floor at {pose.Position.Z:F3} m at {r.Time:F1} s");
            }

            _out.WriteLine($"3 s of waves from ahead: it pitches by {Math.Asin(pitch) * 180 / Math.PI:F1}°, and goes aside by {aside:E1}");
            Assert.True(pitch > 0.02, "the waves do pitch it");
            Assert.InRange(aside, 0, 1e-6);
        }

        [Fact]
        public void ARockingHullIsNotGivenSpeedByItsOwnRocking()
        {
            // tipped by 25° in still water with nothing else about: what it and the water it carries have, height, turning and going, only ever falls
            var w = new WorldDocument();
            var pool = w.AddBody("box", 4, 4, 1, new WorldPose(), "PLA");
            pool.IsStatic = true;
            pool.Parameters[WorldPhysics.WaterKey] = "water";
            var hull = w.AddBody("box", 0.3, 0.15, 0.06, new WorldPose { Z = 0.96, Roll = 25 }, "wood");
            hull.MassKg = 1.2;
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            var body = p.Scene.FindBody(hull.Id)!;
            var shape = HydroShape.For(body.EffectiveShape!);
            var water = new WaterBody { Min = new Vec3(-2, -2, 0), Max = new Vec3(2, 2, 1), SurfaceZ = 1 };
            double most = double.PositiveInfinity, rise = 0, first = 0, drift = 0;
            for (int i = 0; i < 4000; i++)
            {
                p.Advance(1e-3, null);
                // the work the water's push keeps for it: ρ·g·∫ V dz, from its wet volume's middle under the surface
                var sub = shape.Submerge(body.Position, body.Orientation, new Vec3(0, 0, 1), Vec3.UnitZ);
                double kept = 9.81 * (body.Mass * body.Position.Z + water.Liquid.Density * sub.Volume * (1 - sub.Centroid.Z)), moving = body.KineticEnergy + 0.5 * HydroForces.AddedMassCoefficient * water.Liquid.Density * sub.Volume * body.Velocity.LengthSquared;
                double all = kept + moving;
                if (i == 0) first = moving;
                rise = Math.Max(rise, all - most);
                most = Math.Min(most, all);
                drift = Math.Max(drift, Math.Abs(body.Position.X) + Math.Abs(body.Position.Y));
            }

            _out.WriteLine($"its energy rises by {rise * 1e3:F4} mJ at the most above what it had fallen to; {drift * 1000:F1} mm aside, first {first:E1} J");
            Assert.InRange(rise, 0, 2e-3);
        }
    }
}
