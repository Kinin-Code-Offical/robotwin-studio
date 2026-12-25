using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[sakin-adim] What nothing happens to may take longer substeps: it is to stand and move as it does in the scene's own.</summary>
    public class LongerSubstepTests
    {
        private readonly ITestOutputHelper _out;

        public LongerSubstepTests(ITestOutputHelper output) => _out = output;

        /// <summary>
        /// Three boxes on each other, a ball and a roller at rest go over to substeps of a millisecond and back. A contact is the same spring at both, so nothing moves
        /// by a tenth of a micrometre. Its spring was held to a quarter of the substep's rate, 250 Hz in place of 480 at a millisecond: they sank by up to 26 µm as
        /// the substep changed and rose again.
        /// </summary>
        [Fact]
        public void WhatStandsStaysWhereItIsAsTheSubstepChanges()
        {
            var s = new PhysicsScene { AirDensity = 0, SleepEnabled = false, LongerWhileQuiet = true };
            var parts = new List<SceneBody>();
            for (int i = 0; i < 3; i++) parts.Add(s.AddBody(SceneBody.Box("box " + i, new Vec3(0.05, 0.05, 0.05), 0.5, new Vec3(0, 0, 0.025 + 0.05 * i), "steel")));
            parts.Add(s.AddBody(SceneBody.Sphere("ball", 0.02, 0.2, new Vec3(0.3, 0, 0.02), "steel")));
            var roller = SceneBody.Cylinder("roller", 0.02, 0.05, 0.3, new Vec3(0.6, 0, 0.02), "steel");
            roller.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
            parts.Add(s.AddBody(roller));
            for (int i = 0; i < 600; i++) s.Step(1e-3);
            var stood = parts.Select(p => p.Position).ToArray();
            double fine = s.MaxSubstep, moved = 0, speed = 0;
            foreach (double substep in new[] { 1e-3, fine })
            {
                s.MaxSubstep = substep;
                for (int i = 0; i < 200; i++)
                {
                    s.Step(1e-3);
                    for (int k = 0; k < parts.Count; k++) moved = Math.Max(moved, (parts[k].Position - stood[k]).Length);
                    speed = Math.Max(speed, parts.Max(p => p.Velocity.Length));
                }

                _out.WriteLine($"in substeps of {substep * 1e3} ms: {moved * 1e6:F3} um from where it stood at most, {speed * 1e6:F2} um/s");
            }

            Assert.True(moved < 1e-7, $"{moved * 1e6:F3} um");
        }

        /// <summary>
        /// [sakin-yigin] A stack comes to rest where substeps grow as in the usual ones. Its contacts are solved in turn, and what that left of its lean grew in the longer ones: five
        /// blocks, every other 2 mm aside, swayed at 0.2 mm/s for good and ten at 2 to 7. A block alone still has them, and so has one on another.
        /// </summary>
        [Theory]
        [InlineData(1, true)]
        [InlineData(2, true)]
        [InlineData(3, false)]
        [InlineData(4, false)]
        [InlineData(5, false)]
        [InlineData(10, false)]
        [InlineData(15, false)]
        public void AStackComesToRest(int high, bool longer)
        {
            var s = new PhysicsScene { AirDensity = 0, SleepEnabled = false, LongerWhileQuiet = true };
            var parts = new List<SceneBody>();
            for (int i = 0; i < high; i++) parts.Add(s.AddBody(SceneBody.Box("block " + i, new Vec3(0.05, 0.05, 0.05), 0.5, new Vec3(i % 2 == 0 ? 0 : 0.002, 0, 0.025 + 0.05 * i), "steel")));
            for (int i = 0; i < 8000; i++) s.Step(1e-3);
            double speed = 0;
            for (int i = 0; i < 500; i++)
            {
                s.Step(1e-3);
                speed = Math.Max(speed, parts.Max(p => p.Velocity.Length));
            }

            _out.WriteLine($"{high} high: {speed * 1e3:0.0e0} mm/s, {100.0 * s.QuietStepsTaken / 8500:F0} % of the steps in longer substeps");
            Assert.True(speed < 1e-7, $"{speed * 1e3} mm/s");
            Assert.Equal(longer, s.QuietStepsTaken > 4000);
        }

        /// <summary>[sakin-yigin] And whatever its blocks: one of three of twelve such stacks swayed at 0.4 mm/s.</summary>
        [Fact]
        public void ThreeBlocksOfAnySizeStandStill()
        {
            for (int seed = 0; seed < 12; seed++)
            {
                var rng = new Random(seed);
                double U(double a, double b) => a + (b - a) * rng.NextDouble();
                var s = new PhysicsScene { AirDensity = 0, SleepEnabled = false, LongerWhileQuiet = true };
                var parts = new List<SceneBody>();
                double z = 0;
                for (int i = 0; i < 3; i++)
                {
                    double high = U(0.02, 0.06), wide = U(0.03, 0.06);
                    parts.Add(s.AddBody(SceneBody.Box("block " + i, new Vec3(wide, wide, high), U(0.03, 0.3), new Vec3(U(-0.006, 0.006), U(-0.006, 0.006), z + high / 2), "wood")));
                    z += high;
                }

                double speed = 0;
                for (int i = 0; i < 5000; i++)
                {
                    s.Step(1e-3);
                    if (i >= 4500) speed = Math.Max(speed, parts.Max(p => p.Velocity.Length));
                }

                Assert.True(speed < 1e-9, $"stack {seed}: {speed * 1e3} mm/s");
            }
        }

        /// <summary>[sakin-yigin] What stands on several parts is no stack: a table keeps its longer substeps, and stands still in them.</summary>
        [Fact]
        public void ATableStandsStillInLongerSubsteps()
        {
            var s = new PhysicsScene { AirDensity = 0, SleepEnabled = false, LongerWhileQuiet = true };
            var parts = new List<SceneBody>();
            foreach (var (x, y) in new[] { (-0.08, -0.08), (0.08, -0.08), (-0.08, 0.08), (0.08, 0.08) })
                parts.Add(s.AddBody(SceneBody.Box("leg " + parts.Count, new Vec3(0.02, 0.02, 0.05), 0.2, new Vec3(x, y, 0.025), "wood")));
            parts.Add(s.AddBody(SceneBody.Box("top", new Vec3(0.2, 0.2, 0.01), 0.5, new Vec3(0, 0, 0.055), "wood")));
            for (int i = 0; i < 3000; i++) s.Step(1e-3);
            Assert.True(s.QuietStepsTaken > 2000, $"{s.QuietStepsTaken} of 3000");
            Assert.True(parts.Max(p => p.Velocity.Length) < 1e-9);
        }
    }
}
