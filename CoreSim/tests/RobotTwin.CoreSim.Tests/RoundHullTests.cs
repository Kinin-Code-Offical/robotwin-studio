using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [yuvarlak-zarf] A part turned on a lathe and drawn as a mesh touches things as the round it was drawn for, wherever in its body its axle lies: as a hull of 32 or 64 sides it landed on each of
    /// them, and a steel roller let go at 1 m/s had 0.35 a second later where a cylinder has 0.96.
    /// </summary>
    public class RoundHullTests
    {
        private readonly ITestOutputHelper _out;

        public RoundHullTests(ITestOutputHelper output) => _out = output;

        /// <summary>The corners of what is turned about a way through a place: rings of (how far along, radius), so many round each, the first of each ring turned on by a share of a side.</summary>
        internal static List<Vec3> Turned((double Z, double R)[] rings, int around, Vec3 axle, Vec3 middle, double on = 0)
        {
            var u = (Math.Abs(axle.X) < 0.6 ? Vec3.UnitX : Vec3.UnitY).Cross(axle).Normalized();
            var v = axle.Cross(u);
            var points = new List<Vec3>();
            for (int r = 0; r < rings.Length; r++)
                for (int i = 0; i < around; i++)
                {
                    double way = 2 * Math.PI * (i + on * r) / around;
                    points.Add(middle + axle * rings[r].Z + (u * Math.Cos(way) + v * Math.Sin(way)) * rings[r].R);
                }

            return points;
        }

        private static (double Speed, double Way) Rolls(SceneBody body, Vec3 axle, double radius, double speed)
        {
            var s = new PhysicsScene { AirDensity = 0 };
            s.AddBody(body);
            body.Velocity = new Vec3(speed, 0, 0);
            body.AngularVelocity = new Vec3(0, speed / radius, 0);
            Assert.True(Math.Abs(body.Orientation.Rotate(axle).Y) > 1 - 1e-9);
            double from = body.Position.X;
            for (int i = 0; i < 1000; i++) s.Step(1e-3);
            return (body.Velocity.X, body.Position.X - from);
        }

        private static readonly Vec3 Aslant = new Vec3(1, -2, 0.5).Normalized();

        private static Quat Laying(Vec3 axle) => Vec3.UnitZ.Cross(axle).Length < 1e-9 ? Quat.Identity : Quat.FromAxisAngle(Vec3.UnitZ.Cross(axle).Normalized(), Math.Acos(axle.Z));

        [Theory]
        [InlineData(0.0093, 0.065, 16, 1.0, 0)]
        [InlineData(0.0093, 0.065, 32, 1.0, 1)]
        [InlineData(0.0093, 0.065, 64, 1.0, 2)]
        [InlineData(0.0093, 0.065, 64, 0.1, 0)]
        [InlineData(0.03, 0.02, 32, 1.0, 1)]
        [InlineData(0.03, 0.02, 100, 1.0, 2)]
        public void ARollerDrawnAsAMeshRollsAsARoller(double radius, double length, int around, double speed, int lies)
        {
            var axle = lies == 0 ? Vec3.UnitZ : lies == 1 ? Vec3.UnitY : Aslant;
            double mass = 7850 * Math.PI * radius * radius * length;
            var round = SceneBody.Cylinder("round", radius, length, mass, new Vec3(0, 0, radius), "steel");
            round.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
            var (v0, x0) = Rolls(round, Vec3.UnitZ, radius, speed);

            // (the same moments about the axle, whichever way it lies in the body)
            var body = SceneBody.Cylinder("hull", radius, length, mass, new Vec3(0, 0, radius), "steel");
            body.Shape = CollisionShape.ConvexHull(Turned(new[] { (-length / 2, radius), (length / 2, radius) }, around, axle, Vec3.Zero, 0.3), 64);
            body.PrincipalAxes = Laying(axle);
            body.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2) * Laying(axle).Conjugate;
            var (v1, x1) = Rolls(body, axle, radius, speed);
            _out.WriteLine($"{radius * 1000} mm, {around} sides, {speed} m/s: {v1:F4} m/s and {x1 * 1000:F1} mm after a second; a cylinder {v0:F4} and {x0 * 1000:F1}");
            Assert.InRange(v1, v0 - 0.002 * speed, v0 + 0.002 * speed);
            Assert.InRange(x1, x0 - 0.002 * speed, x0 + 0.002 * speed);
        }

        /// <summary>A wheel with rounded shoulders whose middle lies beside its body's: how far any place is off it and which way out, by looking all along its outline.</summary>
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void WhatItIsMadeOfIsWhereTheOutlineSays(int seed)
        {
            var random = new Random(seed);
            var axle = new Vec3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5).Normalized();
            var middle = new Vec3(0.01, -0.02, 0.005) * random.NextDouble();
            var rings = new[] { (-0.012, 0.02), (-0.01, 0.027), (-0.008, 0.03), (0.007, 0.03), (0.011, 0.024) };
            var hull = CollisionShape.ConvexHull(Turned(rings, 360, axle, middle), 64);
            var turned = hull.AsTurned;
            Assert.Equal(ShapeKind.Cylinder, turned.Kind);
            Assert.Same(turned, hull.AsTurned);
            Assert.Equal(0.03, turned.Radius, 9);
            Assert.Equal(0.0075, turned.HalfHeight, 9);
            double mostOff = 0, mostWay = 0, mostFar = 0, mostBox = 0;
            var outline = new List<(double Z, double R)>();
            void Line((double Z, double R) a, (double Z, double R) b)
            {
                for (int i = 0; i <= 4000; i++) outline.Add((a.Z + (b.Z - a.Z) * i / 4000, a.R + (b.R - a.R) * i / 4000));
            }

            Line((rings[0].Item1, 0), rings[0]);
            for (int i = 0; i + 1 < rings.Length; i++) Line(rings[i], rings[i + 1]);
            Line(rings[^1], (rings[^1].Item1, 0));
            for (int n = 0; n < 400; n++)
            {
                double z = 0.05 * (random.NextDouble() - 0.5), rho = 0.05 * random.NextDouble(), way = 2 * Math.PI * random.NextDouble();
                var u = (Math.Abs(axle.X) < 0.6 ? Vec3.UnitX : Vec3.UnitY).Cross(axle).Normalized();
                var side = u * Math.Cos(way) + axle.Cross(u) * Math.Sin(way);
                var near = outline.OrderBy(q => (q.Z - z) * (q.Z - z) + (q.R - rho) * (q.R - rho)).First();
                double away = Math.Sqrt((near.Z - z) * (near.Z - z) + (near.R - rho) * (near.R - rho));
                bool inside = true;
                for (int i = 0; i + 1 < rings.Length; i++)
                    inside &= (rho - rings[i].Item2) * (rings[i + 1].Item1 - rings[i].Item1) - (z - rings[i].Item1) * (rings[i + 1].Item2 - rings[i].Item2) < 0;
                inside &= z > rings[0].Item1 && z < rings[^1].Item1;
                Assert.True(turned.SignedDistance(middle + axle * z + side * rho, 1, out double d, out var out1));
                mostOff = Math.Max(mostOff, Math.Abs(d - (inside ? -away : away)));
                if (away > 1e-3) mostWay = Math.Max(mostWay, (out1 - (axle * (z - near.Z) + side * (rho - near.R)) * ((inside ? -1 : 1) / away)).Length);

                var dir = new Vec3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5);
                double along = dir.Dot(axle), aside = Math.Sqrt(Math.Max(0, dir.LengthSquared - along * along));
                mostFar = Math.Max(mostFar, Math.Abs(turned.Support(dir).Dot(dir) - middle.Dot(dir) - rings.Max(r => r.Item1 * along + r.Item2 * aside)));
            }

            var place = new Vec3(1, 2, 3);
            var lies = Quat.FromAxisAngle(new Vec3(0.3, 0.5, -0.2).Normalized(), 1.3);
            var box = turned.WorldBounds(place, lies);
            foreach (var way in new[] { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ })
            {
                mostBox = Math.Max(mostBox, Math.Abs(box.Max.Dot(way) - (place + lies.Rotate(turned.Support(lies.InverseRotate(way)))).Dot(way)));
                mostBox = Math.Max(mostBox, Math.Abs(box.Min.Dot(way) - (place + lies.Rotate(turned.Support(lies.InverseRotate(-way)))).Dot(way)));
            }

            // its core: as far in from every face
            double skin = turned.Skin, mostCore = 0;
            for (int n = 0; n < 200; n++)
            {
                var dir = new Vec3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5);
                Assert.True(turned.SignedDistance(turned.Core.Support(dir), 1, out double d, out _));
                mostCore = Math.Max(mostCore, Math.Abs(d + skin));
            }

            _out.WriteLine($"off by {mostOff * 1e9:G3} nm, the way out by {mostWay:G3}, its furthest place by {mostFar * 1e9:G3} nm, its box by {mostBox * 1e9:G3} nm, its core by {mostCore * 1e9:G3} nm of {skin * 1000:G3} mm");
            Assert.True(mostOff < 2e-7 && mostWay < 5e-3 && mostFar < 1e-8 && mostBox < 1e-9 && mostCore < 1e-9 && skin > 5e-4);
        }

        [Fact]
        public void WhatIsNotTurnedStaysAsItIsDrawn()
        {
            void Stays(string what, IReadOnlyList<Vec3> corners)
            {
                var hull = CollisionShape.ConvexHull(corners, 64);
                Assert.True(ReferenceEquals(hull, hull.AsTurned), what);
            }

            (double, double)[] straight = { (-0.01, 0.03), (0.01, 0.03) };
            Stays("twelve sides", Turned(straight, 12, Vec3.UnitZ, Vec3.Zero));
            Stays("an oval", Turned(straight, 64, Vec3.UnitZ, Vec3.Zero).Select(v => new Vec3(v.X * 1.01, v.Y, v.Z)).ToList());
            Stays("a half", Turned(straight, 64, Vec3.UnitZ, Vec3.Zero).Where(v => v.X > -1e-9).ToList());
            Stays("one with a flat", Turned(straight, 64, Vec3.UnitZ, Vec3.Zero).Where(v => v.X < 0.022).ToList());
            Stays("a cone", Turned(new[] { (-0.01, 0.03), (0.01, 0.02) }, 64, Vec3.UnitZ, Vec3.Zero));
            var cut = CollisionShape.ConvexHull(Turned(straight, 64, Vec3.UnitZ, Vec3.Zero), 64);
            Assert.Equal(ShapeKind.Cylinder, cut.AsTurned.Kind);
            Assert.Equal(0.06, cut.Grown(2)!.AsTurned.Radius, 9);
        }

        /// <summary>A ball drawn as a mesh rolls as a ball does.</summary>
        [Fact]
        public void ABallDrawnAsAMeshRollsAsABall()
        {
            const double Radius = 0.02, Mass = 0.1;
            var points = new List<Vec3>();
            for (int i = 0; i <= 24; i++)
                for (int j = 0; j < (i % 24 == 0 ? 1 : 48); j++)
                    points.Add(new Vec3(Math.Sin(Math.PI * i / 24) * Math.Cos(Math.PI * j / 24), Math.Sin(Math.PI * i / 24) * Math.Sin(Math.PI * j / 24), Math.Cos(Math.PI * i / 24)) * Radius);
            var ball = SceneBody.Sphere("ball", Radius, Mass, new Vec3(0, 0, Radius), "steel");
            var mesh = SceneBody.Sphere("mesh", Radius, Mass, new Vec3(0, 0, Radius), "steel");
            mesh.Shape = CollisionShape.ConvexHull(points, 64);
            mesh.Orientation = ball.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
            var (v0, x0) = Rolls(ball, Vec3.UnitZ, Radius, 0.5);
            var (v1, x1) = Rolls(mesh, Vec3.UnitZ, Radius, 0.5);
            _out.WriteLine($"{v1:F4} m/s and {x1 * 1000:F1} mm; a ball {v0:F4} and {x0 * 1000:F1}");
            Assert.InRange(v1, v0 - 1e-3, v0 + 1e-3);
            Assert.InRange(x1, x0 - 1e-3, x0 + 1e-3);
        }

        /// <summary>
        /// Wheels with rounded shoulders, their axles beside their bodies' middles (what is on them weighs on the one side): four carry a cart down a slope, and it goes as its weight and its
        /// wheels' moments have it.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ACartGoesDownASlopeOnThemByTheClosedForm(bool drawn)
        {
            const double Radius = 0.03, Slope = 0.05, Mass = 1, WheelMass = 0.05, Seconds = 1;
            var s = new PhysicsScene { AirDensity = 0, Gravity = new Vec3(9.80665 * Math.Sin(Slope), 0, -9.80665 * Math.Cos(Slope)) };
            var deck = s.AddBody(SceneBody.Box("deck", new Vec3(0.2, 0.1, 0.02), Mass, new Vec3(0, 0, Radius + 0.02), "aluminium"));
            double spin = 0, crr = Materials.Pair(Materials.IndexOf("rubber"), Materials.IndexOf(s.GroundMaterial)).RollingResistance;
            for (int i = 0; i < 4; i++)
            {
                var at = new Vec3(i < 2 ? 0.08 : -0.08, i % 2 == 0 ? 0.08 : -0.08, Radius);
                var offset = new Vec3(0, 0, 0.004);   // along its axle: its middle of mass beside its tread's
                var wheel = SceneBody.Cylinder("w" + i, Radius, 0.016, WheelMass, at, "rubber");
                wheel.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
                if (drawn)
                {
                    wheel.Shape = CollisionShape.ConvexHull(Turned(new[] { (-0.008, 0.026), (-0.006, Radius), (0.006, Radius), (0.008, 0.026) }, 48, Vec3.UnitZ, offset, 0.37), 64);
                    wheel.Position = at - wheel.Orientation.Rotate(offset);
                }

                spin = wheel.Inertia.Z;
                s.AddBody(wheel);
                s.AddJoint(JointKind.Hinge, wheel, deck, at, Vec3.UnitY);
            }

            int steps = (int)(Seconds / 1e-3);
            for (int i = 0; i < steps; i++) s.Step(1e-3);
            double all = Mass + 4 * WheelMass, a = all * 9.80665 * (Math.Sin(Slope) - crr * Math.Cos(Slope)) / (all + 4 * spin / (Radius * Radius));
            _out.WriteLine($"{(drawn ? "drawn" : "round")} wheels: {deck.Velocity.X:F4} m/s after a second, {a * Seconds:F4} by its closed form; rolling resistance {crr}");
            Assert.InRange(deck.Velocity.X, 0.985 * a * Seconds, 1.01 * a * Seconds);
        }

        /// <summary>The mesh of an outline of (radius, how far along) turned about z, so many sides; <paramref name="teeth"/> cuts it down to a share of its radius for half of every so many.</summary>
        private static MeshModel Lathe((double R, double Z)[] outline, int sides, int teeth = 0, double root = 1)
        {
            var mesh = new MeshModel();
            int m = outline.Length;
            for (int i = 0; i < sides; i++)
                foreach (var (r, z) in outline)
                {
                    double way = 2 * Math.PI * i / sides, at = teeth > 0 && r > 0.02 && i * teeth * 2 / sides % 2 == 1 ? r * root : r;
                    mesh.AddVertex(new Vec3(at * Math.Cos(way), at * Math.Sin(way), z));
                }

            for (int i = 0; i < sides; i++)
                for (int k = 0; k < m; k++)
                {
                    int a = i * m + k, b = i * m + (k + 1) % m, c = (i + 1) % sides * m + k, d = (i + 1) % sides * m + (k + 1) % m;
                    mesh.AddTriangle(a, c, b);
                    mesh.AddTriangle(b, c, d);
                }

            return mesh;
        }

        private static readonly (double R, double Z)[] Rim = { (0.003, -0.002), (0.024, -0.002), (0.024, -0.010), (0.028, -0.010), (0.030, -0.008), (0.030, 0.008), (0.028, 0.010), (0.024, 0.010), (0.024, 0.002), (0.003, 0.002) };
        private static readonly (double R, double Z)[] Tube = { (0.024, -0.03), (0.030, -0.03), (0.030, 0.03), (0.024, 0.03) };

        private static SceneBody Hollow((double R, double Z)[] outline, int sides, Vec3 at)
        {
            var body = SceneBody.FromMesh("hollow", Lathe(outline, sides), 1200, material: "plastic", maxHullVertices: 64, concave: true);
            Assert.True(body.Pieces!.Length > 8);
            body.Position = at;
            body.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
            return body;
        }

        /// <summary>A hollow wheel is cut into pieces, and rolls on the floor, on a slab, over the joint of two and on a mesh as a cylinder does; and along a kerb.</summary>
        [Theory]
        [InlineData("floor", 48)]
        [InlineData("slab", 48)]
        [InlineData("slab", 100)]
        [InlineData("slabs", 48)]
        [InlineData("mesh", 48)]
        [InlineData("kerb", 48)]
        public void AHollowWheelRollsAsACylinder(string on, int sides)
        {
            const double Radius = 0.03, Speed = 1;
            var speeds = new double[2];
            for (int drawn = 0; drawn < 2; drawn++)
            {
                var s = new PhysicsScene { AirDensity = 0, GroundEnabled = on == "floor" };
                if (on == "slab" || on == "kerb") s.AddBody(SceneBody.StaticBox("slab", new Vec3(4, 1, 0.1), new Vec3(1, 0, -0.05), Quat.Identity, "wood"));
                if (on == "slabs")
                    for (int i = 0; i < 4; i++) s.AddBody(SceneBody.StaticBox("slab" + i, new Vec3(0.3, 1, 0.1), new Vec3(0.3 * i, 0, -0.05), Quat.Identity, "wood"));
                if (on == "mesh")
                {
                    var mesh = MeshModel.CreateBox(new Vec3(4, 1, 0.1));
                    s.AddBody(new SceneBody("mesh") { IsStatic = true, Shape = CollisionShape.TriangleMesh(mesh), Position = new Vec3(1, 0, -0.05), Material = "wood" });
                }

                if (on == "kerb") s.AddBody(SceneBody.StaticBox("kerb", new Vec3(4, 0.02, 0.05), new Vec3(1, 0.0215, 0), Quat.Identity, "wood"));   // (1.5 mm beside it)
                var hollow = Hollow(Rim, sides, new Vec3(0, 0, Radius));
                var body = hollow;
                if (drawn == 0)
                {
                    body = SceneBody.Cylinder("round", Radius, 0.016, hollow.Mass, hollow.Position, "plastic");
                    (body.Inertia, body.PrincipalAxes, body.Orientation) = (hollow.Inertia, hollow.PrincipalAxes, hollow.Orientation);
                }

                s.AddBody(body);
                body.Velocity = new Vec3(Speed, 0, 0);
                body.AngularVelocity = new Vec3(0, Speed / Radius, 0);
                for (int i = 0; i < 800; i++) s.Step(1e-3);
                speeds[drawn] = body.Velocity.X;
                _out.WriteLine($"{(drawn == 0 ? "a cylinder" : sides + " sides in " + body.Pieces!.Length)} on {on}: {body.Velocity.X:F4} m/s after 0.8 s, {body.Position.Y * 1000:F2} mm to one side, {(body.Position.Z - Radius) * 1e6:F1} um up");
                double aside = on == "slabs" ? 3e-3 : 1e-4;   // (a cylinder, too, goes 1.3 mm to one side over three joints)
                Assert.InRange(body.Position.Y, -aside, aside);
                Assert.InRange(body.Position.Z, Radius - 1e-4, Radius + 1e-4);
            }

            Assert.InRange(speeds[1], speeds[0] - 5e-3, speeds[0] + 5e-3);
        }

        /// <summary>What is inside a tube meets the inside of its wall, and one lying on its side over a post, the post in its hollow, lies on the floor.</summary>
        [Fact]
        public void WhatIsInItsHollowMeetsItsPieces()
        {
            var s = new PhysicsScene { AirDensity = 0 };
            var tube = s.AddBody(Hollow(Tube, 96, new Vec3(0, 0, 0.03)));
            var ball = s.AddBody(SceneBody.Sphere("ball", 0.008, 0.01, new Vec3(0, 0, 0.03), "steel"));
            var wheel = Hollow(Rim, 48, new Vec3(0.3, 0, 0.0101));
            wheel.Orientation = Quat.Identity;
            s.AddBody(wheel);
            s.AddBody(SceneBody.StaticBox("post", new Vec3(0.01, 0.01, 0.007), new Vec3(0.31, 0, 0.0035), Quat.Identity, "steel"));
            for (int i = 0; i < 1000; i++) s.Step(1e-3);
            _out.WriteLine($"the ball {(ball.Position.Z - 0.006 - 0.008) * 1e6:F1} um over the tube's inside, the tube {(tube.Position.Z - 0.03) * 1e6:F1} um up, the wheel {(wheel.Position.Z - 0.01) * 1e6:F1} um up");
            Assert.InRange(ball.Position.Z, 0.014 - 5e-5, 0.014 + 5e-5);
            Assert.InRange(tube.Position.Z, 0.03 - 5e-5, 0.03 + 5e-5);
            Assert.InRange(wheel.Position.Z, 0.01 - 5e-5, 0.01 + 5e-5);
        }

        /// <summary>A gear's hull is as round as a wheel's, and there is nothing between its teeth.</summary>
        [Fact]
        public void AGearIsNotRound()
        {
            var gear = SceneBody.FromMesh("gear", Lathe(Tube, 160, 20, 0.92), 1200, material: "plastic", maxHullVertices: 64, concave: true);
            Assert.NotNull(gear.Shape!.AsTurned.Rings);
            Assert.Null(PhysicsScene.RoundOf(gear, gear.Shape));
            var tube = Hollow(Tube, 160, Vec3.Zero);
            Assert.NotNull(PhysicsScene.RoundOf(tube, tube.Shape!));
        }
    }
}
