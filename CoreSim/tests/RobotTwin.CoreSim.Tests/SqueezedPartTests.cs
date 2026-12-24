using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [sikisan-yigin] Parts a little too thick for the gap they are in. Nothing presses them but their overlap, so each side pushes as its contact's spring does,
    /// m·(2π·f)² times how far it is in, the part stands in the middle of the gap, and it stands still.
    /// </summary>
    public class SqueezedPartTests
    {
        private readonly ITestOutputHelper _out;

        public SqueezedPartTests(ITestOutputHelper output) => _out = output;

        private static double Spring(PhysicsScene s, double mass) => mass * Math.Pow(2 * Math.PI * s.ContactHertz, 2);

        /// <summary>
        /// Put against the one of two parallel walls, 0.05 and 0.35 mm into the other: half of that on either side, and seven times the push. At 0.35 mm it was a load to its
        /// contacts (a box's weight 317 times over): the box stood 0.39 mm in the one wall, pushed by 670 N in place of 318 N.
        /// </summary>
        [Theory]
        [InlineData("box")]
        [InlineData("ball")]
        [InlineData("roller")]
        public void APartTooThickForItsGapStandsInTheMiddleOfIt(string kind)
        {
            const double r = 0.02;
            double Push(double tooThick)
            {
                var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
                var left = s.AddBody(SceneBody.StaticBox("left", new Vec3(0.05, 0.2, 0.4), new Vec3(-0.025 - r, 0, 0), Quat.Identity, "steel"));
                s.AddBody(SceneBody.StaticBox("right", new Vec3(0.05, 0.2, 0.4), new Vec3(0.025 + r - tooThick, 0, 0), Quat.Identity, "steel"));
                var part = kind == "box" ? SceneBody.Box("part", new Vec3(2 * r, 2 * r, 2 * r), 0.2, Vec3.Zero, "steel")
                    : kind == "ball" ? SceneBody.Sphere("part", r, 0.2, Vec3.Zero, "steel") : SceneBody.Cylinder("part", r, 0.05, 0.2, Vec3.Zero, "steel");
                if (kind == "roller") part.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
                s.AddBody(part);
                for (int i = 0; i < 1000; i++) s.Step(1e-3);
                var touches = new List<ContactSample>();
                s.CopyContacts(touches);
                double off = part.Position.X + tooThick / 2;
                double push = touches.Where(c => c.A == left || c.B == left).Sum(c => c.NormalForce), deepest = touches.Max(c => c.Penetration);
                _out.WriteLine($"{kind} {tooThick * 1e3:F2} mm too thick: {push:F1} N, {off * 1e6:F2} um off the middle, {deepest * 1e3:F4} mm in, {part.Velocity.Length:E1} m/s");
                Assert.InRange(off, -0.01 * tooThick, 0.01 * tooThick);
                Assert.InRange(deepest, 0.49 * tooThick, 0.51 * tooThick);
                Assert.True(part.Velocity.Length < 1e-6, "it moves");
                return push;
            }

            double thin = Push(5e-5), thick = Push(3.5e-4);
            Assert.InRange(thick / thin, 6.9, 7.1);
        }

        /// <summary>
        /// Boxes, balls and rollers of 20 to 500 g on a floor, between a wall and a block that leans by up to 0.35 rad and is up to 0.4 mm too near (more where it leans).
        /// The spring's push is the most any point has: 1.01 times it in 600 of these at most, and all 600 stand still. Before, 61 of the 600 did not, and what held them
        /// grew without an end: 610 MN on a roller of 417 g (435).
        /// </summary>
        [Fact]
        public void WhatIsJammedIsPushedAsFarAsItIsInAndStandsStill()
        {
            var worst = new List<(double Times, int Seed)>();
            var moving = new List<(double Speed, int Seed)>();
            foreach (int seed in Enumerable.Range(0, 40).Concat(new[] { 180, 435, 498, 529, 595 }))
            {
                var (s, part) = Jam(seed);
                var touches = new List<ContactSample>();
                double times = 0, speed = 0;
                for (int i = 0; i < 2000; i++)
                {
                    s.Step(1e-3);
                    if (i < 1500) continue;
                    touches.Clear();
                    s.CopyContacts(touches);
                    foreach (var c in touches)
                        if (c.Penetration > 2e-6) times = Math.Max(times, c.NormalForce / (Spring(s, part.Mass) * c.Penetration));
                    speed = Math.Max(speed, part.Velocity.Length);
                }

                worst.Add((times, seed));
                moving.Add((speed, seed));
            }

            foreach (var w in worst.OrderByDescending(w => w.Times).Take(4)) _out.WriteLine($"{w.Times:G4} times its spring's push: {w.Seed}");
            foreach (var m in moving.OrderByDescending(m => m.Speed).Take(4)) _out.WriteLine($"{m.Speed:E1} m/s: {m.Seed}");
            Assert.True(worst.Max(w => w.Times) < 1.05, "pushed by more than its overlap gives");
            Assert.True(moving.Max(m => m.Speed) < 1e-3, "one does not stand still");
        }

        /// <summary>
        /// And with 300 N on it from above, which its contacts are to bear without giving: what comes on top is some times that load, as a wedge makes it, and does not grow.
        /// 435 was held by 257 MN; 837 by 86 kN where the way out alone was asked for, whatever its friction held.
        /// </summary>
        [Theory]
        [InlineData(435, 5e4)]
        [InlineData(595, 5e4)]
        [InlineData(837, 3e4)]
        public void ALoadOnAJammedPartIsBorneAndNoMore(int seed, double most)
        {
            var (s, part) = Jam(seed);
            var touches = new List<ContactSample>();
            double push = 0;
            for (int i = 0; i < 2000; i++)
            {
                part.AddForce(new Vec3(0, 0, -300));
                s.Step(1e-3);
                if (i < 300) continue;
                touches.Clear();
                s.CopyContacts(touches);
                push = Math.Max(push, touches.Sum(c => c.NormalForce));
            }

            _out.WriteLine($"{seed}: {push:F0} N at most, {part.Velocity.Length:E1} m/s at the end");
            Assert.InRange(push, 300, most);
            Assert.True(part.Velocity.Length < 1e-3, "it does not stand");
        }

        /// <summary>A part on a floor between a wall and a block that is a little too near.</summary>
        private static (PhysicsScene Scene, SceneBody Part) Jam(int seed)
        {
            string[] stuff = { "steel", "wood", "PLA", "rubber", "aluminium", "glass" };
            var rng = new Random(seed);
            double U(double a, double b) => a + (b - a) * rng.NextDouble();
            var s = new PhysicsScene { AirDensity = 0 };
            double r = U(0.01, 0.025), length = U(0.02, 0.05), mass = U(0.02, 0.5), tooThick = U(0.02e-3, 0.4e-3);
            double lean = rng.Next(3) == 0 ? 0 : U(-0.35, 0.35), tip = rng.Next(3) == 0 ? 0 : U(-0.1, 0.1);
            int kind = rng.Next(3);
            s.AddBody(SceneBody.StaticBox("floor", new Vec3(1, 1, 0.1), new Vec3(0, 0, -0.05), Quat.Identity, stuff[rng.Next(6)]));
            s.AddBody(SceneBody.StaticBox("wall", new Vec3(0.4, 0.05, 0.4), new Vec3(0, -0.025 - r, 0.1), Quat.Identity, stuff[rng.Next(6)]));
            var turned = (Quat.FromAxisAngle(Vec3.UnitY, lean) * Quat.FromAxisAngle(Vec3.UnitX, tip)).Normalized();
            double high = U(0.02, 0.08);
            var at = new Vec3(U(-0.02, 0.02), r + 0.025 - tooThick, r + U(-0.3, 0.3) * high);
            s.AddBody(SceneBody.StaticBox("block", new Vec3(0.2, 0.05, high), at, turned, stuff[rng.Next(6)]));
            var middle = new Vec3(0, 0, r);
            string of = stuff[rng.Next(6)];
            var part = kind == 0 ? SceneBody.Box("part", new Vec3(length, 2 * r, 2 * r), mass, middle, of)
                : kind == 1 ? SceneBody.Sphere("part", r, mass, middle, of) : SceneBody.Cylinder("part", r, length, mass, middle, of);
            if (kind == 2) part.Orientation = Quat.FromAxisAngle(Vec3.UnitY, Math.PI / 2 + (rng.Next(2) == 0 ? 0 : U(-0.2, 0.2)));
            s.AddBody(part);
            return (s, part);
        }
    }
}
