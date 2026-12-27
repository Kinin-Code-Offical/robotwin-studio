using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [agir-kule] A load of 200 kg on light things, more of them than three: a pile of 1 kg boxes, a bed of balls, posts of blocks. Only up to sixteen contact points were
    /// solved as one; past that each face was held rigidly on its own, a few times over, and never came to bear the load: five boxes shook at 0.1 m/s and
    /// ten threw it 78 mm into the air. Each face bears the weight above it, and everything rests.
    /// </summary>
    public class HeavyPileTests
    {
        private readonly ITestOutputHelper _out;

        public HeavyPileTests(ITestOutputHelper output) => _out = output;

        private static PhysicsScene Ground(bool rates)
        {
            var s = new PhysicsScene { AirDensity = 0, MultiRate = rates, KeepStepContacts = true };
            s.AddBody(SceneBody.Box("floor", new Vec3(2, 2, 0.1), 1, new Vec3(0, 0, -0.05), "steel")).IsStatic = true;
            return s;
        }

        private static SceneBody Put(PhysicsScene s, string id, Vec3 size, double mass, double x, double y, double bottom) =>
            s.AddBody(SceneBody.Box(id, size, mass, new Vec3(x, y, bottom + 0.5 * size.Z), "steel"));

        /// <summary>Two seconds of it: the fastest anything went in the last half second (m/s), and how far the load went up and down (m).</summary>
        private (double Speed, double Up, double Down) Rest(PhysicsScene s, SceneBody load, string what)
        {
            double at = load.Position.Z, up = 0, down = 0, speed = 0;
            for (int i = 0; i < 2000; i++)
            {
                s.Step(1e-3);
                (up, down) = (Math.Max(up, load.Position.Z - at), Math.Max(down, at - load.Position.Z));
                if (i >= 1500) speed = Math.Max(speed, s.Bodies.Max(b => b.Velocity.Length));
            }

            _out.WriteLine($"{what}: {speed * 1000:G3} mm/s at the end, the load {up * 1e6:F1} um up and {down * 1e6:F1} um down, now {(load.Position.Z - at) * 1e6:F1} um");
            return (speed, up, down);
        }

        /// <summary>What bears on each body from below, against the weight of all that stands on it.</summary>
        private static double WorstShare(PhysicsScene s, IReadOnlyList<SceneBody> pile)
        {
            var touches = new List<ContactSample>();
            s.CopyStepContacts(touches);
            double worst = 0;
            for (int i = 0; i < pile.Count; i++)
            {
                double above = pile.Skip(i).Sum(b => b.Mass) * 9.81, below = 0;
                foreach (var c in touches)
                    if (ReferenceEquals(c.A, pile[i]) && c.ForceOnA.Z > 0) below += c.ForceOnA.Z;
                    else if (ReferenceEquals(c.B, pile[i]) && c.ForceOnA.Z < 0) below -= c.ForceOnA.Z;
                worst = Math.Max(worst, Math.Abs(below / above - 1));
            }

            return worst;
        }

        [Theory]
        [InlineData(3, 200, false)]
        [InlineData(5, 50, true)]
        [InlineData(5, 200, true)]
        [InlineData(5, 1000, false)]
        [InlineData(10, 200, true)]
        [InlineData(10, 1000, true)]
        [InlineData(16, 200, true)]
        public void AHeavyLoadRestsOnAPileOfLightBoxes(int boxes, double load, bool rates)
        {
            var s = Ground(rates);
            var pile = new List<SceneBody>();
            for (int i = 0; i < boxes; i++) pile.Add(Put(s, $"box {i}", new Vec3(0.1, 0.1, 0.05), i == boxes - 1 ? load : 1, 0, 0, 0.05 * i));
            var (speed, up, _) = Rest(s, pile[^1], $"{boxes} boxes, {load} kg on top");
            double share = WorstShare(s, pile);
            _out.WriteLine($"each face's load to {share:P3} of the weight on it");
            Assert.True(speed < 1e-4, $"{speed * 1000:G3} mm/s at the end");
            Assert.True(up < 2e-5, $"thrown up by {up * 1e6:F1} um");
            Assert.True(share < 2e-3, $"a face bears {share:P2} other than what stands on it");
            Assert.True(pile[^1].Position.Z > 0.05 * boxes - 0.025 - 1e-4, $"sank by {(0.05 * boxes - 0.025 - pile[^1].Position.Z) * 1e6:F0} um");
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        public void AHeavyLoadRestsOnACrookedPile(int seed)
        {
            var random = new Random(seed);
            double Off(double most) => most * (2 * random.NextDouble() - 1);
            var s = Ground(true);
            var pile = new List<SceneBody>();
            for (int i = 0; i < 8; i++)
            {
                var b = Put(s, $"box {i}", new Vec3(0.1, 0.1, 0.05), i == 7 ? 300 : 0.5 + random.NextDouble(), Off(0.01), Off(0.01), 0.05 * i);
                b.Orientation = Quat.FromAxisAngle(Vec3.UnitZ, Off(0.5));
                pile.Add(b);
            }

            var (speed, up, _) = Rest(s, pile[^1], $"crooked pile {seed}");
            double share = WorstShare(s, pile);
            _out.WriteLine($"each face's load to {share:P3} of the weight on it");
            Assert.True(speed < 1e-4, $"{speed * 1000:G3} mm/s at the end");
            Assert.True(up < 2e-5, $"thrown up by {up * 1e6:F1} um");
            Assert.True(share < 2e-3, $"a face bears {share:P2} other than what stands on it");
        }

        [Theory]
        [InlineData(3, 200)]
        [InlineData(5, 200)]
        [InlineData(5, 2000)]
        public void AHeavyPlateRestsOnABedOfBalls(int across, double load)
        {
            var s = Ground(true);
            for (int i = 0; i < across; i++)
                for (int j = 0; j < across; j++)
                    s.AddBody(SceneBody.Sphere($"ball {i} {j}", 0.01, 0.03, new Vec3(0.03 * (i - 0.5 * (across - 1)), 0.03 * (j - 0.5 * (across - 1)), 0.01), "steel"));
            var plate = Put(s, "plate", new Vec3(0.2, 0.2, 0.02), load, 0, 0, 0.02);
            var (speed, up, down) = Rest(s, plate, $"{across * across} balls under {load} kg");
            Assert.True(speed < 1e-3, $"{speed * 1000:G3} mm/s at the end");
            Assert.True(up < 2e-5, $"thrown up by {up * 1e6:F1} um");
            Assert.True(down < 3e-3, $"sank by {down * 1e6:F0} um");
        }

        [Theory]
        [InlineData(2, 200)]
        [InlineData(3, 200)]
        public void AHeavyTopRestsOnFourPostsOfBlocks(int high, double load)
        {
            var s = Ground(true);
            foreach (double x in new[] { -0.2, 0.2 })
                foreach (double y in new[] { -0.2, 0.2 })
                    for (int i = 0; i < high; i++) Put(s, $"block {x} {y} {i}", new Vec3(0.05, 0.05, 0.04), 0.5, x, y, 0.04 * i);
            var top = Put(s, "top", new Vec3(0.5, 0.5, 0.05), load, 0, 0, 0.04 * high);
            var (speed, up, down) = Rest(s, top, $"four posts of {high} under {load} kg");
            Assert.True(speed < 1e-4, $"{speed * 1000:G3} mm/s at the end");
            Assert.True(up < 2e-5, $"thrown up by {up * 1e6:F1} um");
            Assert.True(down < 5e-4, $"sank by {down * 1e6:F0} um");
        }

        /// <summary>
        /// [agir-kule] [dik-silindir] Posts of light things of any size, turn and material side by side, a heavy plate on them: nothing gains energy, everything
        /// rests, and no part creeps. A cylinder that stood on its whole end was held against rolling as if it stood on its rim, and crept at 20 um/s for it.
        /// </summary>
        [Theory]
        [InlineData(3)]
        [InlineData(8)]
        [InlineData(17)]
        [InlineData(24)]
        [InlineData(39)]
        [InlineData(4)]
        [InlineData(27)]
        public void AHeavyPlateRestsOnAnyHeap(int seed)
        {
            var random = new Random(seed);
            double Between(double a, double b) => a + (b - a) * random.NextDouble();
            string[] materials = { "steel", "wood", "PLA", "rubber", "aluminium" };
            var s = Ground(true);
            int wide = 1 + random.Next(3), layers = 1 + random.Next(5), n = 0;
            double z = 0;
            for (int k = 0; k < layers; k++)
            {
                double h = Between(0.02, 0.05);
                for (int x = 0; x < wide; x++)
                    for (int y = 0; y < wide; y++)
                    {
                        double mass = Between(0.05, 1);
                        string material = materials[random.Next(5)];
                        var at = new Vec3(0.09 * (x - 0.5 * (wide - 1)) + Between(-0.004, 0.004), 0.09 * (y - 0.5 * (wide - 1)) + Between(-0.004, 0.004), z + 0.5 * h);
                        bool round = random.Next(4) == 0;
                        var b = round
                            ? SceneBody.Cylinder($"part {n}", Between(0.02, 0.035), h, mass, at, material)
                            : SceneBody.Box($"part {n}", new Vec3(Between(0.05, 0.075), Between(0.05, 0.075), h), mass, at, material);
                        if (!round) b.Orientation = Quat.FromAxisAngle(Vec3.UnitZ, Between(-0.3, 0.3));
                        s.AddBody(b);
                        n++;
                    }

                z += h;
            }

            double load = 30 * Math.Pow(30, random.NextDouble());
            s.AddBody(SceneBody.Box("plate", new Vec3(0.09 * wide, 0.09 * wide, 0.04), load, new Vec3(0, 0, z + 0.02), materials[random.Next(5)]));

            double Energy() => s.KineticEnergy() + s.Bodies.Where(b => !b.IsStatic).Sum(b => b.Mass * 9.81 * b.Position.Z);
            double first = Energy(), most = 0, speed = 0;
            const int Steps = 1000;
            var began = new Vec3[s.Bodies.Count];
            for (int i = 0; i < Steps; i++)
            {
                if (i == Steps / 4) for (int j = 0; j < began.Length; j++) began[j] = s.Bodies[j].Position;
                s.Step(1e-3);
                most = Math.Max(most, Energy() - first);
                if (i >= Steps / 2) speed = Math.Max(speed, s.Bodies.Max(b => b.Velocity.Length));
            }

            double creep = 0;
            string which = "";
            for (int j = 0; j < began.Length; j++)
            {
                double v = (s.Bodies[j].Position - began[j]).Length / (0.75e-3 * Steps);
                if (v > creep) (creep, which) = (v, s.Bodies[j].Id);
            }

            _out.WriteLine($"heap {seed}: {wide}x{wide}x{layers}, {load:F0} kg on top: {speed * 1000:G3} mm/s in the second half, {which} creeps at {creep * 1e6:G3} um/s, energy at most +{most:G3} J");
            Assert.True(most < 1e-6, $"{most:G3} J came from nowhere");
            Assert.True(speed < 1e-6, $"{speed * 1000:G3} mm/s in the second half");
            Assert.True(creep < 1e-7, $"{which} creeps at {creep * 1e6:G3} um/s");
        }

        [Theory]
        [InlineData(15.0, 0.02, 0.004, 5e6)]
        [InlineData(17.0, 0.05, -0.006, 2.5e6)]
        public void WhatABlowShattersIsNotOnePile(double speed, double aside, double above, double most)
        {
            // a steel ball through a free glass strip: some fifty splinters about it, that no load holds together. Taken for one pile, their thousand points slid, opened and closed without
            // an end, and the step that breaks it took twenty seconds. How often is chance, down to the last bit: forty strips a nanometre apart took 1.2 to 3.6 million at 15 m/s and at most
            // 1.2 at 17; as one pile some 8.5 and 4.4
            var w = new WorldDocument();
            (w.Environment.Gravity, w.Environment.Fracture, w.Sdk.Aero.Drag) = (0, true, false);
            var ball = w.AddBody("sphere", 0.04, 0.04, 0.04, new WorldPose { X = -0.05, Y = aside, Z = 10 + above }, "ÇELİK");
            w.AddBody("box", 0.004, 0.3, 0.03, new WorldPose { Z = 10 }, "CAM");
            w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = ball.Id, Kind = TimedLoadKind.Velocity, X = speed, Start = 0 } };
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Design.PartLibrary.Default).GeometryOf, null);
            while (p.Scene.Time < 0.01) p.Advance(p.Step, null);
            _out.WriteLine($"{speed} m/s: {p.Breaks.Count} breaks, {p.Scene.LargeStackWork} points solved in large stacks");
            Assert.InRange(p.Breaks.Count, 20, 100);
            Assert.InRange((double)p.Scene.LargeStackWork, 0, most);
        }
    }
}
