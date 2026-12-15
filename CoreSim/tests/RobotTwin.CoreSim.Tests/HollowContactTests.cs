using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ince-dilim] A hollow part collides as convex pieces, and the faces between them are only cuts. Taken for surfaces, a block sliding
    /// over a plate with holes caught on a cut, rose 6 mm and fell off the plate; a roller pressed into a tube by 100 N went through
    /// its wall, and a ball bearing under 200 N came apart.
    /// </summary>
    public class HollowContactTests
    {
        private readonly ITestOutputHelper _out;

        public HollowContactTests(ITestOutputHelper output) => _out = output;

        /// <summary>A 400 × 60 × 10 mm plate, its top at 0, with or without twelve Ø10 mm holes beside its middle.</summary>
        private static MeshModel Plate(bool holes)
        {
            var b = PrimitiveBuilder.Box(400, 60, 10).Translate(new Vec3(150, 0, -5));
            for (int i = 0; i < 12 && holes; i++)
                b = Csg.Difference(b, PrimitiveBuilder.Cylinder(5, 20, 32).Translate(new Vec3(-25 + 32 * i, i % 2 == 0 ? 17 : -17, -5)));
            return b.ToMeshModel();
        }

        /// <summary>A tube (m) of flat facets, standing on its end round the origin.</summary>
        private static MeshModel Tube(double outer, double inner, double height, int sides)
        {
            var m = new MeshModel();
            for (int i = 0; i < sides; i++)
            {
                double a = 2 * Math.PI * i / sides, c = Math.Cos(a), s = Math.Sin(a);
                foreach (double r in new[] { outer, inner })
                    foreach (double z in new[] { -height / 2, height / 2 }) m.Vertices.Add(new Vec3(r * c, r * s, z));
            }

            void Quad(int a, int b, int c, int d) => m.Indices.AddRange(new[] { a, b, c, a, c, d });
            for (int i = 0; i < sides; i++)
            {
                int p = 4 * i, q = 4 * ((i + 1) % sides);
                Quad(p, q, q + 1, p + 1);
                Quad(p + 2, p + 3, q + 3, q + 2);
                Quad(p + 1, q + 1, q + 3, p + 3);
                Quad(p, p + 2, q + 2, q);
            }

            return m;
        }

        private (Vec3 At, double Up) Along(string what, bool holes)
        {
            var s = new PhysicsScene { MultiRate = true };
            var plate = SceneBody.FromMesh("plate", Plate(holes), massKg: 1, material: "steel", concave: true);
            plate.IsStatic = true;
            plate.Position += new Vec3(0, 0, 0.5);
            s.Bodies.Add(plate);
            var at = new Vec3(0, 0.001, 0.505);
            var b = what switch
            {
                "block" => SceneBody.Box("b", new Vec3(0.01, 0.01, 0.01), 0.008, at, "steel"),
                "puck" => SceneBody.Cylinder("b", 0.005, 0.01, 0.006, at, "steel"),
                "roller" => SceneBody.Cylinder("b", 0.005, 0.01, 0.006, at, "steel"),
                _ => SceneBody.Sphere("b", 0.005, 0.004, at, "steel")
            };
            if (what == "roller") b.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
            s.Bodies.Add(b);
            for (int i = 0; i < 50; i++) s.Step(1e-3);
            bool rolls = what is "ball" or "roller";
            b.Velocity = new Vec3(rolls ? 0.8 : 0.9, 0, 0);
            if (rolls) b.AngularVelocity = new Vec3(0, 0.8 / 0.005, 0);
            double up = 0;
            for (int i = 0; i < 400; i++)
            {
                s.Step(1e-3);
                up = Math.Max(up, b.Position.Z - 0.505);
            }

            return (b.Position - at, up);
        }

        [Theory]
        [InlineData("block")]
        [InlineData("puck")]
        [InlineData("ball")]
        [InlineData("roller")]
        public void APlateWithHolesIsAsSmoothAsOneWithout(string what)
        {
            var (solid, _) = Along(what, false);
            var (holes, up) = Along(what, true);
            _out.WriteLine($"{what}: {holes.X * 1000:F3} mm along the plate with holes, {solid.X * 1000:F3} mm along the solid one; {holes.Y * 1e6:F1} µm aside, {up * 1e6:F1} µm up at most");
            Assert.True((holes - solid).Length < 5e-5, $"{(holes - solid).Length * 1000:F3} mm from where it goes on a solid plate");
            Assert.True(up < 2e-6, $"it rose {up * 1e6:F1} µm");
        }

        [Theory]
        [InlineData("ball", 10)]
        [InlineData("ball", 1000)]
        [InlineData("roller", 10)]
        [InlineData("roller", 1000)]
        [InlineData("block", 100)]
        [InlineData("block", 1000)]
        public void WhatIsPressedIntoATubeStaysInIt(string what, double load)
        {
            foreach (int sides in new[] { 32, 128, 256 })
            {
                var s = new PhysicsScene { MultiRate = true, Gravity = Vec3.Zero };
                var tube = SceneBody.FromMesh("tube", Tube(0.02, 0.015, 0.03, sides), massKg: 1, material: "steel", concave: true);
                tube.IsStatic = true;
                tube.Position = new Vec3(0, 0, 0.5);
                s.Bodies.Add(tube);
                double a = 0.3 + Math.PI / sides, r = 0.004, start = 0.015 - r - 2e-4;
                var at = new Vec3(start * Math.Cos(a), start * Math.Sin(a), 0.5);
                var b = what switch
                {
                    "ball" => SceneBody.Sphere("b", r, 0.003, at, "steel"),
                    "roller" => SceneBody.Cylinder("b", r, 0.01, 0.003, at, "steel"),
                    _ => SceneBody.Box("b", new Vec3(2 * r, 0.004, 0.01), 0.003, at, "steel")
                };
                if (what == "block") b.Orientation = Quat.FromAxisAngle(Vec3.UnitZ, a);
                s.Bodies.Add(b);
                double most = double.NegativeInfinity, far = 0;
                for (int i = 0; i < 200; i++)
                {
                    b.AddForce(new Vec3(b.Position.X, b.Position.Y, 0).Normalized() * load);
                    s.Step(1e-3);
                    far = new Vec3(b.Position.X, b.Position.Y, 0).Length + r - 0.015;
                    most = Math.Max(most, far);
                }

                _out.WriteLine($"{what}, {load} N, {sides} sides: {far * 1e6:F1} µm past the tube's inner radius, {most * 1e6:F1} µm at most, {b.Velocity.Length * 1000:F3} mm/s");
                Assert.True(most < 2e-5, $"{most * 1e6:F0} µm into the wall");
                Assert.True(b.Velocity.Length < 0.01, "it lies still");
            }
        }

        /// <summary>A floor and a 30° ramp in one part, cut where they meet: a ball touches the ramp while its middle is still over the floor.</summary>
        [Theory]
        [InlineData("ball")]
        [InlineData("roller")]
        public void ItClimbsARampAsAPartOfItsOwn(string what)
        {
            (double Deep, double Far, int Pieces) Climb(bool one)
            {
                var s = new PhysicsScene { MultiRate = true, AirDensity = 0 };
                double rise = 0.1 * Math.Tan(Math.PI / 6);
                var m = new MeshModel();
                foreach (double y in new[] { -0.03, 0.03 })
                    m.Vertices.AddRange(new[] { new Vec3(-0.1, y, -0.01), new Vec3(0.1, y, -0.01), new Vec3(0.1, y, rise), new Vec3(0, y, 0), new Vec3(-0.1, y, 0) });
                foreach (var (a, b, d) in new[] { (0, 1, 3), (1, 2, 3), (0, 3, 4) })
                {
                    m.Indices.AddRange(new[] { a, b, d });
                    m.Indices.AddRange(new[] { a + 5, d + 5, b + 5 });
                }

                for (int i = 0; i < 5; i++)
                {
                    int j = (i + 1) % 5;
                    m.Indices.AddRange(new[] { i, i + 5, j, j, i + 5, j + 5 });
                }

                var at = new Vec3(0, 0, 0.5);
                int pieces = 2;
                if (one)
                {
                    var part = SceneBody.FromMesh("part", m, massKg: 1, material: "steel", concave: true);
                    part.IsStatic = true;
                    part.Position += at;
                    s.Bodies.Add(part);
                    pieces = part.Pieces?.Length ?? 1;
                }
                else
                {
                    foreach (var corners in new[] { new[] { 0, 4, 3 }, new[] { 1, 2, 3 } })
                    {
                        var points = corners.SelectMany(i => new[] { m.Vertices[i], m.Vertices[i + 5] }).Concat(new[] { new Vec3(0, -0.03, -0.01), new Vec3(0, 0.03, -0.01) }).ToArray();
                        s.Bodies.Add(new SceneBody("p" + corners[0]) { Shape = CollisionShape.ConvexHull(points), Material = "steel", IsStatic = true, Position = at });
                    }
                }

                const double r = 0.008;
                var start = at + new Vec3(-0.04, 0, r);
                var ball = what == "ball" ? SceneBody.Sphere("b", r, 0.017, start, "steel") : SceneBody.Cylinder("b", r, 0.02, 0.03, start, "steel");
                if (what == "roller") ball.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
                s.Bodies.Add(ball);
                ball.Velocity = new Vec3(0.3, 0, 0);
                ball.AngularVelocity = new Vec3(0, 0.3 / r, 0);
                double deep = 0, far = -1;
                for (int i = 0; i < 400; i++)
                {
                    s.Step(1e-3);
                    var p = ball.Position - at;
                    double ramp = p.Z * Math.Cos(Math.PI / 6) - p.X * Math.Sin(Math.PI / 6);   // over the ramp's plane
                    deep = Math.Max(deep, Math.Max(r - p.Z, r - ramp));
                    far = Math.Max(far, p.X);
                }

                return (deep, far, pieces);
            }

            var (own, ownFar, pieces) = Climb(true);
            var (apart, apartFar, _) = Climb(false);
            _out.WriteLine($"{what}: at most {own * 1e6:F1} µm into the part ({pieces} pieces), {apart * 1e6:F1} µm into two parts side by side; it climbs to {ownFar * 1000:F3} and {apartFar * 1000:F3} mm");
            Assert.True(pieces > 1, "the part is cut");
            Assert.True(own < apart + 2e-5, $"{own * 1e6:F0} µm into it");
            Assert.True(own < 1.5e-4);
            Assert.InRange(ownFar, 0.9 * apartFar, 1.1 * apartFar);
        }

        /// <summary>A cylinder along a ridge meets it all along: one nearest point went from end to end as the cylinder rocked on it.</summary>
        [Fact]
        public void ACylinderAlongARidgeLiesOnItsWholeLength()
        {
            var s = new PhysicsScene { MultiRate = true };
            var ridge = new SceneBody("ridge")
            {
                Shape = CollisionShape.ConvexHull(new[]
                {
                    new Vec3(-0.02, -0.01, 0), new Vec3(-0.02, 0.01, 0), new Vec3(-0.02, 0, 0.01), new Vec3(0.02, -0.01, 0), new Vec3(0.02, 0.01, 0), new Vec3(0.02, 0, 0.01)
                }),
                Position = new Vec3(0, 0, 0.5), Material = "steel", IsStatic = true
            };
            s.Bodies.Add(ridge);
            var pin = SceneBody.Cylinder("pin", 0.004, 0.03, 0.012, new Vec3(0.001, 0, 0.5145), "steel");
            pin.Orientation = Quat.FromAxisAngle(Vec3.UnitY, Math.PI / 2 + 0.01);
            pin.LockPosition = 2;   // it would roll off
            pin.LockRotation = 5;
            s.Bodies.Add(pin);
            for (int i = 0; i < 1500; i++) s.Step(1e-3);
            double lean = Math.Abs(pin.Orientation.Rotate(Vec3.UnitZ).Z);
            _out.WriteLine($"the pin {(pin.Position.Z - 0.514) * 1e6:F2} µm over the ridge, leaning {lean * 1e6:F2} µrad, {pin.Velocity.Length * 1000:F4} mm/s");
            Assert.InRange(pin.Position.Z - 0.514, -5e-6, 5e-6);
            Assert.True(lean < 2e-4 && pin.Velocity.Length < 1e-3);
        }

        /// <summary>
        /// A ball bearing with rings of flat facets, its inner ring turned at 100 rad/s and loaded by 20 N: the balls go round at the
        /// speed rolling gives, ω·ri/(ri + ro), and carry the ring. Two pieces of rings have more pairs than a contact's name had room for.
        /// </summary>
        [Fact]
        public void ABallBearingCarriesItsLoadAndRolls()
        {
            const int sides = 256, balls = 8;
            const double ro = 0.016, ri = 0.010, clearance = 2e-5, load = 20, speed = 100, rb = (ro - ri - clearance) / 2, orbit = (ri + ro) / 2;
            var s = new PhysicsScene { MultiRate = true, Gravity = Vec3.Zero, AirDensity = 0 };
            var at = new Vec3(0, 0, 0.5);
            var outer = SceneBody.FromMesh("outer", Tube(0.022, ro / Math.Cos(Math.PI / sides), 0.008, sides), material: "steel", concave: true);
            outer.IsStatic = true;
            outer.Position = at;
            var inner = SceneBody.FromMesh("inner", Tube(ri, 0.006, 0.008, sides), material: "steel", concave: true);
            inner.Position = at;
            inner.LockPosition = 4;
            inner.LockRotation = 3;
            s.Bodies.Add(outer);
            s.Bodies.Add(inner);
            double rolls = speed * ri / (ri + ro);
            var all = new List<SceneBody>();
            for (int i = 0; i < balls; i++)
            {
                double a = 2 * Math.PI * i / balls;
                var b = SceneBody.Sphere("ball" + i, rb, 4.0 / 3 * Math.PI * rb * rb * rb * 7850, at + new Vec3(Math.Cos(a), Math.Sin(a), 0) * orbit, "steel");
                b.LockPosition = 4;
                b.Velocity = new Vec3(-Math.Sin(a), Math.Cos(a), 0) * (rolls * orbit);
                b.AngularVelocity = new Vec3(0, 0, rolls - rolls * ro / rb);
                s.Bodies.Add(b);
                all.Add(b);
            }

            double turned = 0, last = 0, off = 0, deep = 0;
            for (int i = 0; i < 500; i++)
            {
                inner.AddForce(new Vec3(0, -load * Math.Min(1, i / 100.0), 0));
                inner.AngularVelocity = new Vec3(0, 0, speed);
                s.Step(1e-3);
                var p = all[0].Position - at;
                double now = Math.Atan2(p.Y, p.X), d = now - last;
                last = now;
                if (i < 150) continue;
                turned += d - 2 * Math.PI * Math.Round(d / (2 * Math.PI));
                off = Math.Max(off, (inner.Position - at).Length);
                deep = Math.Max(deep, all.Max(b => new Vec3(b.Position.X, b.Position.Y, 0).Length) + rb - ro);
            }

            _out.WriteLine($"the balls go round at {turned / 0.35:F2} rad/s (rolling {rolls:F2}), at most {deep * 1e6:F1} µm into the race; the ring {off * 1e6:F1} µm off its middle at most");
            Assert.InRange(turned / 0.35, 0.65 * rolls, 1.03 * rolls);   // (with no cage a ball may lean on the next and lag)
            Assert.True(deep < 2e-4, $"{deep * 1e6:F0} µm into the race");
            Assert.True(off < 3e-4, $"the ring {off * 1e6:F0} µm off");
        }
    }
}
