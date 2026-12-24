using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Fluids;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [suda-surukleme] The drag of a body under water is that of the side it shows the flow: a ball's is the same however it has rolled,
    /// a bottle's however it has turned about its own axis, and a block's is what its faces show.
    /// </summary>
    public sealed class WaterDragTests
    {
        private readonly ITestOutputHelper _out;

        public WaterDragTests(ITestOutputHelper output) => _out = output;

        /// <summary>The drag (N) at 1 m/s along +X, deep in still water, of the shape turned so.</summary>
        private static double Drag(CollisionShape shape, Quat turned)
        {
            var water = new WaterBody { Min = new Vec3(-5, -5, 0), Max = new Vec3(5, 5, 10), SurfaceZ = 10 };
            var b = new RigidBody { Mass = 1000, Inertia = new Vec3(10, 10, 10), Position = new Vec3(0, 0, 5), Orientation = turned, Velocity = new Vec3(1, 0, 0) };
            var told = HydroForces.Apply(b, HydroShape.For(shape), water, 0, 1e-4, new Vec3(0, 0, -9.81), addedMass: false);
            Assert.Equal(1, told.Fraction, 6);
            Assert.InRange(told.Drag.Y * told.Drag.Y + told.Drag.Z * told.Drag.Z, 0, 1e-18);
            return -told.Drag.X;
        }

        private static IEnumerable<Quat> Turns()
        {
            var random = new Random(160);
            for (int i = 0; i < 200; i++)
                yield return Quat.FromAxisAngle(new Vec3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5).Normalized(), random.NextDouble() * Math.PI);
        }

        [Fact]
        public void ABallsDragIsTheSameHoweverItHasRolled()
        {
            const double r = 0.05;
            var ball = CollisionShape.Sphere(r);
            double re = Liquids.Water.Density * 2 * r / Liquids.Water.Viscosity;
            double formula = 0.5 * Liquids.Water.Density * 0.47 * Math.PI * r * r * Math.Max(1, HydroForces.SchillerNaumann(re) / 0.47);
            foreach (var q in Turns()) Assert.Equal(formula, Drag(ball, q), 9);
        }

        [Fact]
        public void ABottleTurnedAboutItsAxisDragsTheSame()
        {
            const double r = 0.025, l = 0.2;
            var bottle = CollisionShape.Cylinder(r, l);
            Quat lying(double about, double yaw) => Quat.FromAxisAngle(Vec3.UnitZ, yaw) * Quat.FromAxisAngle(Vec3.UnitY, Math.PI / 2) * Quat.FromAxisAngle(Vec3.UnitZ, about);
            foreach (double yaw in new[] { 0, 0.4, Math.PI / 2, 2.2 })
            {
                double still = Drag(bottle, lying(0, yaw));
                for (int i = 1; i < 24; i++) Assert.Equal(still, Drag(bottle, lying(i * Math.PI / 12, yaw)), 9);
            }

            double across = Drag(bottle, lying(0.3, Math.PI / 2)), along = Drag(bottle, lying(0.3, 0));
            _out.WriteLine($"across {across:F3} N, along {along:F3} N");
            Assert.True(across > 3 * along);
        }

        [Fact]
        public void ABlockShowsTheFacesItShows()
        {
            var size = new Vec3(0.1, 0.06, 0.04);
            var block = CollisionShape.Box(size);
            double x = Drag(block, Quat.Identity);
            double y = Drag(block, Quat.FromAxisAngle(Vec3.UnitZ, Math.PI / 2));
            double z = Drag(block, Quat.FromAxisAngle(Vec3.UnitY, Math.PI / 2));
            foreach (var q in Turns())
            {
                var u = q.InverseRotate(Vec3.UnitX);
                Assert.Equal(Math.Abs(u.X) * x + Math.Abs(u.Y) * y + Math.Abs(u.Z) * z, Drag(block, q), 8);
            }
        }

        /// <summary>A model's shape is looked at: one of a ball or of a round bar is round, one of a block or of a plate is not.</summary>
        [Fact]
        public void AModelIsAsRoundAsItIs()
        {
            var ball = new List<Vec3>();
            for (int i = 0; i < 400; i++)
            {
                double z = 1 - 2 * (i + 0.5) / 400, a = i * Math.PI * (3 - Math.Sqrt(5)), s = Math.Sqrt(1 - z * z);
                ball.Add(new Vec3(s * Math.Cos(a), s * Math.Sin(a), z) * 0.05);
            }

            var bar = Enumerable.Range(0, 32).SelectMany(i => new[] { -0.1, 0.1 }.Select(x => new Vec3(x, 0.02 * Math.Cos(i * Math.PI / 16), 0.02 * Math.Sin(i * Math.PI / 16)))).ToList();
            var plate = new[] { -0.1, 0.1 }.SelectMany(x => new[] { -0.05, 0.05 }.SelectMany(y => new[] { -0.004, 0.004 }.Select(z => new Vec3(x, y, z)))).ToList();
            Assert.Equal((3, 0, -1), (HydroShape.For(CollisionShape.ConvexHull(ball, 64)).Round, HydroShape.For(CollisionShape.ConvexHull(bar, 64)).Round, HydroShape.For(CollisionShape.ConvexHull(plate)).Round));
            var drags = Turns().Select(q => Drag(CollisionShape.ConvexHull(ball, 64), q)).ToList();
            Assert.InRange(drags.Max() / drags.Min(), 1, 1.02);
        }

        /// <summary>The same in the air: a bare ball of the scene, however it is turned.</summary>
        [Fact]
        public void ABareBallsAirDragIsTheSameHoweverItIsTurned()
        {
            double Slowed(Quat turned)
            {
                var ball = SceneBody.Sphere("ball", 0.05, 0.01);
                ball.Orientation = turned;
                return ball.DragAreaAlong(turned.InverseRotate(Vec3.UnitX));
            }

            foreach (var q in Turns()) Assert.Equal(0.47 * Math.PI * 0.05 * 0.05, Slowed(q), 9);
        }
    }
}
