using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [temas-payi] What two things that go together do to each other is what they do standing (Galileo). A contact was looked for as far ahead as each of the two goes in a substep, not as they go
    /// against each other: on a cart at 12 m/s two parts met from 2 cm, by corners that had nothing to do with where they touch.
    /// </summary>
    public class MetOnTheMoveTests
    {
        private readonly ITestOutputHelper _out;

        public MetOnTheMoveTests(ITestOutputHelper output) => _out = output;

        /// <summary>Six random blocks, rods and hulls dropped on a plate that goes at this speed: where they are on it, and how they are turned, all the way.</summary>
        private static List<(Vec3 At, Quat Turn)> Drop(int seed, Vec3 speed, double seconds, double nudge = 0)
        {
            var r = new Random(seed);
            double U(double a, double b) => a + (b - a) * r.NextDouble();
            var s = new PhysicsScene { AirDensity = 0, Gravity = new Vec3(0, 0, -9.81), GroundEnabled = false };
            var plate = new SceneBody { IsStatic = true, IsKinematic = true, Shape = CollisionShape.Box(new Vec3(0.4, 0.4, 0.04)), Material = "steel", Position = new Vec3(0, 0, -0.02), Velocity = speed };
            s.Bodies.Add(plate);
            for (int i = 0; i < 6; i++)
            {
                double x = U(0.012, 0.04), y = U(0.012, 0.04), z = U(0.012, 0.04), kg = 7850 * x * y * z;
                CollisionShape shape;
                switch (r.Next(3))
                {
                    case 0:
                        shape = CollisionShape.Box(new Vec3(x, y, z));
                        break;
                    case 1:
                        shape = CollisionShape.Cylinder(x / 2, z);
                        break;
                    default:
                        shape = CollisionShape.ConvexHull(Enumerable.Range(0, 12).Select(_ => new Vec3(U(-x, x) / 2, U(-y, y) / 2, U(-z, z) / 2)).ToArray());
                        break;
                }

                s.Bodies.Add(new SceneBody
                {
                    Shape = shape, Mass = kg, Inertia = new Vec3(y * y + z * z, x * x + z * z, x * x + y * y) * (kg / 12), Material = "steel",
                    Position = new Vec3(U(-0.03, 0.03) + nudge * i, U(-0.03, 0.03), 0.03 + 0.04 * i),
                    Orientation = new Quat(U(-1, 1), U(-1, 1), U(-1, 1), U(-1, 1)).Normalized(), Velocity = speed + new Vec3(0, 0, -1)
                });
            }

            var all = new List<(Vec3, Quat)>();
            for (int k = 0; k < seconds * 1000; k++)
            {
                s.Step(1e-3);
                foreach (var b in s.Bodies) if (!b.IsStatic) all.Add((b.Position - plate.Position, b.Orientation));
            }

            return all;
        }

        [Theory]
        [InlineData(3)]
        [InlineData(12)]
        [InlineData(40)]
        public void WhatFallsOnAPlateThatGoesFallsAsOnOneThatStands(double speed)
        {
            var way = new Vec3(0.8, 0.6, 0) * speed;
            var off = new List<(int Seed, double Far)>();
            var chaos = new List<double>();
            for (int seed = 0; seed < 40; seed++)
            {
                var still = Drop(seed, Vec3.Zero, 0.15);
                var goes = Drop(seed, way, 0.15);
                chaos.Add(still.Zip(Drop(seed, Vec3.Zero, 0.15, 1e-13), (a, b) => (a.At - b.At).Length).Max());
                off.Add((seed, still.Zip(goes, (a, b) => (a.At - b.At).Length).Max()));
            }

            chaos.Sort();
            _out.WriteLine($"nudged by 1e-13 m: the worst {chaos[^1] * 1e3:E2} mm, the middle one {chaos[chaos.Count / 2] * 1e3:E2} mm; {chaos.Count(o => o > 1e-6)} past a micrometre");
            off.Sort((a, b) => b.Far.CompareTo(a.Far));
            _out.WriteLine($"{speed} m/s: the worst {string.Join(", ", off.Take(5).Select(o => $"seed {o.Seed} {o.Far * 1e3:E2} mm"))}; the middle one {off[off.Count / 2].Far * 1e3:E2} mm; {off.Count(o => o.Far > 1e-6)} past a micrometre");
            // (what a nudge of 1e-13 m parts too is chaos, and no law of the engine)
            Assert.True(off[off.Count / 2].Far < 1e-7, $"{off[off.Count / 2].Far * 1e3:F3} mm from where it was on a plate that stands, the middle one of all");
            Assert.True(off.Count(o => o.Far > 1e-6) <= 2 * Math.Max(4, chaos.Count(o => o > 1e-6)), $"{off.Count(o => o.Far > 1e-6)} of {off.Count} elsewhere than on a plate that stands");
        }

        /// <summary>Plates and blocks fly one behind the other, a few millimetres between them, at a wall: the first is stopped in one substep, and those behind it do not go into it.</summary>
        [Theory]
        [InlineData(0.002, 12, 0.003)]
        [InlineData(0.002, 40, 0.015)]
        [InlineData(0.02, 12, 0.003)]
        [InlineData(0.02, 18, 0.004)]
        [InlineData(0.02, 40, 0.004)]
        [InlineData(0.02, 40, 0.007)]
        public void OneStoppedBeforeAnotherIsNotGoneThrough(double thick, double speed, double between)
        {
            const double wide = 0.05;
            var s = new PhysicsScene { AirDensity = 0, Gravity = Vec3.Zero, GroundEnabled = false };
            s.Bodies.Add(new SceneBody { IsStatic = true, Shape = CollisionShape.Box(new Vec3(0.2, 1, 1)), Material = "steel", Position = new Vec3(0.1, 0, 0) });
            double kg = 7850 * thick * wide * wide;
            for (int i = 0; i < 4; i++)
                s.Bodies.Add(new SceneBody
                {
                    Shape = CollisionShape.Box(new Vec3(thick, wide, wide)), Mass = kg, Inertia = new Vec3(2 * wide * wide, wide * wide + thick * thick, wide * wide + thick * thick) * (kg / 12), Material = "steel",
                    Position = new Vec3(-0.0123 - thick / 2 - i * (thick + between), 0, 0), Velocity = new Vec3(speed, 0, 0)
                });
            double deepest = 0, energy = s.Bodies.Sum(b => b.IsStatic ? 0 : b.KineticEnergy);
            var began = s.BodiesMomentum().Linear;
            for (int k = 0; k < 30; k++)
            {
                s.Step(1e-3);
                for (int i = 1; i < s.Bodies.Count; i++)
                    deepest = Math.Max(deepest, (i == 1 ? 0 : s.Bodies[i - 1].Position.X - thick / 2) - s.Bodies[i].Position.X - thick / 2 is var gap ? -gap : 0);
            }

            double left = s.Bodies.Sum(b => b.IsStatic ? 0 : b.KineticEnergy);
            _out.WriteLine($"{thick * 1e3} mm thick, {speed} m/s, {between * 1e3} mm between them: {deepest * 1e3:F3} mm into each other at the most, solved again {s.FarMeetings} times, {left / energy:P1} of the energy left");
            Assert.True(deepest < 0.02 * thick, $"{deepest * 1e3:F3} mm into each other");   // ([darbe-yayi] the plate at the wall rests on a spring there: 1.04 mm, 5 %)
            Vec3 given = s.MomentumFrom(MomentumSource.Ground), got = s.BodiesMomentum().Linear - began;
            Assert.True((given - got).Length < 1e-9 * began.Length, $"the wall gave {given.X:F6} N·s by its book, and they have {got.X:F6}");   // (a solve that comes again is in no book)
            Assert.InRange(left / energy, 0.35, 0.6);   // (in steps of 5 µs 51 % of it, however far apart they fly)
        }

        /// <summary>
        /// [darbe-yayi] What rests on the floor is struck from above by its like. A contact at rest is a spring, and let a thirtieth of the blow's speed
        /// through in the substep it came: 0.6 mm at 40 m/s, where the same part a hair above the floor would have gone in by nothing.
        /// </summary>
        [Theory]
        [InlineData("box")]
        [InlineData("ball")]
        [InlineData("hinged")]
        [InlineData("welded")]
        public void WhatRestsIsStruckAndDoesNotGoIntoTheFloor(string what)
        {
            foreach (double speed in new[] { 1.0, 5, 15, 40 })
            {
                var s = new PhysicsScene { AirDensity = 0, SleepEnabled = false };
                SceneBody Part(string id, double z) => s.AddBody(what == "ball" ? SceneBody.Sphere(id, 0.02, 0.26, new Vec3(0, 0, z), "steel") : SceneBody.Box(id, new Vec3(0.05, 0.05, 0.04), 0.78, new Vec3(0, 0, z), "steel"));
                var rests = Part("rests", 0.02);
                if (what is "hinged" or "welded")
                {
                    var beside = s.AddBody(SceneBody.Box("beside", new Vec3(0.05, 0.05, 0.04), 0.78, new Vec3(0.06, 0, 0.02), "steel"));
                    s.AddJoint(what == "hinged" ? JointKind.Hinge : JointKind.Fixed, rests, beside, new Vec3(0.03, 0, 0.02), Vec3.UnitY, "j").Weld = what == "welded";
                }

                for (int i = 0; i < 100; i++) s.Step(1e-3);
                var comes = Part("comes", 0.0601 + 1e-3);
                comes.Velocity = new Vec3(0, 0, -speed);
                double deepest = 0;
                for (int i = 0; i < 10; i++)
                {
                    s.Step(5e-4);
                    deepest = Math.Max(deepest, 0.02 - rests.Position.Z);
                }

                _out.WriteLine($"{what}, {speed} m/s: {deepest * 1e6:F1} µm into the floor");
                // (a pair struck beside its middle: three faces solved in turn, which leave a hundredth of the way it came in a substep)
                Assert.True(deepest < 2e-5 + (what == "welded" ? 0.01 * speed * 5e-4 : 0), $"{what}, {speed} m/s: {deepest * 1e6:F1} µm into the floor");
            }
        }

        /// <summary>
        /// [duz-dizi] Four plates fly at a wall one behind another, square to it. Nothing there turns them, and none goes into another. A third of such rows spun: across a
        /// gap of more than a millimetre each corner of a face counted twice, and of a thin plate the back corners too, so its face was solved one point after another; and the blows of
        /// plates that rest on others' springs went in by a twentieth of a plate and more in 32 rows of 2000.
        /// </summary>
        [Fact]
        public void RowsOfPlatesStayStraightAndOutOfEachOther()
        {
            var rng = new Random(5);
            FlyAtAWall(Enumerable.Repeat(rng, 400));
        }

        /// <summary>[koseden-sekme] Of 20 000 more such rows, those that spun at 3 to 12 rad/s: a face whose blow two of its corners bore was thrown back one corner after another.</summary>
        [Fact]
        public void AFaceWhoseBlowTwoCornersBoreIsThrownBackAsOne() =>
            FlyAtAWall(new[] { 1739, 1875, 3749, 4536, 6513, 6752, 12154, 12290, 13054, 14539, 15752, 17303, 19655 }.Select(k => new Random(100000 + k)));

        private void FlyAtAWall(IEnumerable<Random> rows)
        {
            const double wide = 0.05;
            double worst = 0, turns = 0;
            int k = -1;
            foreach (var rng in rows)
            {
                k++;
                double thick = rng.Next(2) == 0 ? 0.002 + 0.004 * rng.NextDouble() : 0.01 + 0.02 * rng.NextDouble(), speed = 5 + 40 * rng.NextDouble(), between = 0.002 + 0.015 * rng.NextDouble();
                var s = new PhysicsScene { AirDensity = 0, Gravity = Vec3.Zero, GroundEnabled = false };
                s.Bodies.Add(new SceneBody { IsStatic = true, Shape = CollisionShape.Box(new Vec3(0.2, 1, 1)), Material = "steel", Position = new Vec3(0.1, 0, 0) });
                double kg = 7850 * thick * wide * wide;
                var row = new SceneBody[4];
                for (int i = 0; i < 4; i++)
                    s.Bodies.Add(row[i] = new SceneBody
                    {
                        Shape = CollisionShape.Box(new Vec3(thick, wide, wide)), Mass = kg, Inertia = new Vec3(2 * wide * wide, wide * wide + thick * thick, wide * wide + thick * thick) * (kg / 12), Material = "steel",
                        Position = new Vec3(-0.0123 - thick / 2 - i * (thick + between), 0, 0), Velocity = new Vec3(speed, 0, 0)
                    });
                for (int step = 0; step < 30; step++)
                {
                    s.Step(1e-3);
                    for (int i = 0; i < 4; i++)
                    {
                        double ahead = i == 0 ? 0 : row[i - 1].Position.X - thick / 2, into = (row[i].Position.X + thick / 2 - ahead) / thick;
                        (worst, turns) = (Math.Max(worst, into), Math.Max(turns, row[i].AngularVelocity.Length));
                        Assert.True(into < 0.05 && row[i].AngularVelocity.Length < 1e-6, $"row {k}, {thick * 1e3:F2} mm, {speed:F1} m/s, {between * 1e3:F2} mm apart, plate {i + 1} after {step + 1} ms: {into:P1} into what is before it, {row[i].AngularVelocity.Length:E1} rad/s");
                    }
                }
            }

            _out.WriteLine($"{k + 1} rows: at the most {worst:P2} of a plate into another, {turns:E1} rad/s");
        }
    }
}
