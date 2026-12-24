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
            var s = new PhysicsScene { AirDensity = 0, SleepEnabled = false };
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
    }
}
