using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [phys] Fast bodies do not pass through thin ones, whatever carries them there: a bar swung about a pivot (its tip
    /// faster than its centre), a bar thrown spinning, a model's convex hull and a static triangle mesh as the thin wall.
    /// </summary>
    public class TunnellingTests
    {
        private readonly ITestOutputHelper _out;

        public TunnellingTests(ITestOutputHelper output) => _out = output;

        private static SceneBody Free(SceneBody b)
        {
            b.LinearDrag = 0;
            b.AngularDrag = 0;
            b.DragArea = Vec3.Zero;
            return b;
        }

        /// <summary>
        /// A 0.3 m steel bar hinged at one end, swung so its tip moves at 30 or 60 m/s, into a steel plate across its sweep
        /// at 60°: it stops there (its turn, unwrapped, never passes the plate).
        /// </summary>
        [Theory]
        [InlineData(100, 0.002)]
        [InlineData(200, 0.002)]
        [InlineData(200, 0.0005)]
        public void ASwungBarStopsAtAThinPlate(double omega, double plate)
        {
            var s = new PhysicsScene { Gravity = Vec3.Zero, GroundEnabled = false, AirDensity = 0 };
            var bar = s.AddBody(Free(SceneBody.Box("bar", new Vec3(0.3, 0.02, 0.005), 0.2, new Vec3(0.15, 0, 0), "steel")));
            s.AddJoint(JointKind.Hinge, bar, null, Vec3.Zero, Vec3.UnitZ, "pivot");
            bar.AngularVelocity = new Vec3(0, 0, omega);
            bar.Velocity = new Vec3(0, omega * 0.15, 0);
            double at = 60 * Math.PI / 180;
            var wall = SceneBody.Box("wall", new Vec3(0.25, plate, 0.1), 1, new Vec3(Math.Cos(at), Math.Sin(at), 0) * 0.225, "steel");
            wall.IsStatic = true;
            wall.Orientation = Quat.FromAxisAngle(Vec3.UnitZ, at);
            s.AddBody(wall);
            double turned = 0, most = 0, last = 0;
            for (int i = 0; i < 200; i++)
            {
                s.Step(1e-3);
                var tip = bar.Position + bar.Orientation.Rotate(new Vec3(0.15, 0, 0));
                double a = Math.Atan2(tip.Y, tip.X), d = a - last;
                if (d > Math.PI) d -= 2 * Math.PI;
                if (d < -Math.PI) d += 2 * Math.PI;
                turned += d;
                last = a;
                most = Math.Max(most, turned);
            }

            _out.WriteLine($"tip at {omega * 0.3:F0} m/s into a {plate * 1000:F1} mm plate at 60°: it turned {most * 180 / Math.PI:F1}° at most");
            Assert.True(most < at, "it stops at the plate");
        }

        /// <summary>
        /// A 0.2 m bar thrown at 20 m/s and spinning at 150 rad/s (its ends 15 m/s faster still) at a 1 mm aluminium plate:
        /// it stays on its side.
        /// </summary>
        [Fact]
        public void AThrownSpinningBarDoesNotPassAThinPlate()
        {
            var s = new PhysicsScene { Gravity = Vec3.Zero, GroundEnabled = false, AirDensity = 0 };
            s.AddBody(SceneBody.StaticBox("plate", new Vec3(0.001, 0.4, 0.4), new Vec3(0, 0, 0), Quat.Identity, "aluminium"));
            var bar = s.AddBody(Free(SceneBody.Box("bar", new Vec3(0.2, 0.01, 0.004), 0.05, new Vec3(-0.25, 0, 0), "steel")));
            bar.Velocity = new Vec3(20, 0, 0);
            bar.AngularVelocity = new Vec3(0, 0, 150);
            double furthest = double.MinValue;
            for (int i = 0; i < 100; i++)
            {
                s.Step(1e-3);
                for (int k = -1; k <= 1; k += 2) furthest = Math.Max(furthest, (bar.Position + bar.Orientation.Rotate(new Vec3(0.1 * k, 0, 0))).X);
            }

            _out.WriteLine($"its ends at most {furthest * 1000:F2} mm past the plate's middle; its centre now {bar.Position.X * 1000:F0} mm, moving {bar.Velocity.X:F1} m/s");
            Assert.True(furthest < 0.0005 + 0.002, "neither end passes the plate");
            Assert.True(bar.Position.X < 0, "it comes back off it");
        }

        /// <summary>A 12 mm model's convex hull (an octahedron) at 60 m/s at a 2 mm plate: it bounces off.</summary>
        [Fact]
        public void AFastConvexHullDoesNotPassAThinPlate()
        {
            var s = new PhysicsScene { Gravity = Vec3.Zero, GroundEnabled = false, AirDensity = 0 };
            s.AddBody(SceneBody.StaticBox("plate", new Vec3(0.002, 0.2, 0.2), new Vec3(0, 0, 0), Quat.Identity, "aluminium"));
            var mesh = new MeshModel();
            double r = 0.006;
            var v = new[] { new Vec3(r, 0, 0), new Vec3(-r, 0, 0), new Vec3(0, r, 0), new Vec3(0, -r, 0), new Vec3(0, 0, r), new Vec3(0, 0, -r) };
            foreach (var p in v) mesh.Vertices.Add(p);
            int[] f = { 0, 2, 4, 2, 1, 4, 1, 3, 4, 3, 0, 4, 2, 0, 5, 1, 2, 5, 3, 1, 5, 0, 3, 5 };
            for (int i = 0; i < f.Length; i += 3) mesh.AddTriangle(f[i], f[i + 1], f[i + 2]);
            var gem = s.AddBody(Free(SceneBody.FromMesh("gem", mesh, massKg: 0.002, material: "steel", modelOrigin: new Vec3(-0.05, 0, 0))));
            Assert.Equal(ShapeKind.ConvexHull, gem.Shape!.Kind);
            gem.Velocity = new Vec3(60, 0, 0);
            gem.AngularVelocity = new Vec3(40, 70, 20);
            for (int i = 0; i < 20; i++) s.Step(1e-3);
            _out.WriteLine($"the hull at x = {gem.Position.X * 1000:F1} mm, vx {gem.Velocity.X:F1} m/s");
            Assert.True(gem.Position.X < 0, "it bounces off the 2 mm plate instead of passing through");
        }

        /// <summary>A 4 mm steel ball at 60 m/s at a 2 mm wall that is a static triangle mesh: it bounces off.</summary>
        [Fact]
        public void AFastBallDoesNotPassAThinMeshWall()
        {
            var s = new PhysicsScene { Gravity = Vec3.Zero, GroundEnabled = false, AirDensity = 0 };
            s.AddBody(SceneBody.StaticMesh("wall", MeshModel.CreateBox(new Vec3(0.002, 0.2, 0.2)), "aluminium"));
            var ball = s.AddBody(Free(SceneBody.Sphere("ball", 0.002, 0.001, new Vec3(-0.05, 0, 0), "steel")));
            ball.Velocity = new Vec3(60, 0, 0);
            for (int i = 0; i < 20; i++) s.Step(1e-3);
            _out.WriteLine($"ball at x = {ball.Position.X * 1000:F1} mm, vx {ball.Velocity.X:F1} m/s");
            Assert.True(ball.Position.X < 0, "it bounces off the mesh wall instead of passing through");
        }

        /// <summary>
        /// [ccd-zemin] A 3 mm shaft 14 cm long sliding along the ground at 4 m/s cannot tunnel into it: the scene keeps its own substeps
        /// (it took six times as many, for a fall the shaft was not taking). One falling onto the ground at that speed still gets them,
        /// and stops on it.
        /// </summary>
        [Fact]
        public void AThinShaftRunningAlongTheGroundKeepsTheSubstepsAndOneFallingOntoItGetsThem()
        {
            int Substeps(Vec3 velocity, out double lowest)
            {
                var s = new PhysicsScene { AirDensity = 0 };
                var shaft = Free(SceneBody.Cylinder("shaft", 0.0015, 0.14, 0.004, new Vec3(0, 0, 0.0015 + (velocity.Z < 0 ? 0.004 : 0)), "steel"));
                shaft.Orientation = Quat.FromAxisAngle(Vec3.UnitY, Math.PI / 2);   // lying along x
                shaft.Velocity = velocity;
                s.AddBody(shaft);
                long before = s.PhaseTimes.Substeps;
                s.Step(1e-3);
                int taken = (int)(s.PhaseTimes.Substeps - before);
                lowest = shaft.Position.Z;
                for (int i = 0; i < 20; i++)
                {
                    s.Step(1e-3);
                    lowest = Math.Min(lowest, shaft.Position.Z);
                }

                return taken;
            }

            int along = Substeps(new Vec3(4, 0, 0), out _);
            int falling = Substeps(new Vec3(0, 0, -4), out double lowest);
            _out.WriteLine($"along the ground: {along} substeps a step; falling onto it: {falling}, lowest centre {lowest * 1000:F2} mm");
            Assert.True(along <= 2, $"{along} substeps");
            Assert.True(falling >= 6, $"{falling} substeps");
            Assert.True(lowest > 0.0008, "it stops on the ground, not under it");
        }
    }
}
