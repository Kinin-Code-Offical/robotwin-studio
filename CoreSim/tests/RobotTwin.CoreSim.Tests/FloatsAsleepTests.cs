using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [yuzen-uyku] Still water sleeps with what floats in it. The particles nudge a float about by a fraction of a millimetre, which was more than any body may go while its water
    /// falls asleep: a glass with a block of wood in it was stepped for ever.
    /// </summary>
    public class FloatsAsleepTests
    {
        private readonly ITestOutputHelper _out;

        public FloatsAsleepTests(ITestOutputHelper output) => _out = output;

        private static (WorldPhysics World, LiquidBody Water, SceneBody Glass, List<SceneBody> Floats) Glass(string what)
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            var glass = w.AddBody("cylinder", 0.056, 0.056, 0.07, new WorldPose(), "CAM");
            glass.IsStatic = true;
            (glass.Parameters["tube.wall"], glass.Parameters["tube.bottom"]) = ("0.003", "0.005");
            var fill = w.AddBody("cylinder", 0.0494, 0.0494, 0.03, new WorldPose { Z = 0.0053 }, "PLA");
            (fill.Parameters["liquid"], fill.Parameters["liquid.spacing"]) = ("water", 0.0035.ToString(CultureInfo.InvariantCulture));
            WorldObject Wood(double x, double y, double z, double sx, double sy, double sz, double density)
            {
                var o = w.AddBody("box", sx, sy, sz, new WorldPose { X = x, Y = y, Z = z }, "AHŞAP");
                o.MassKg = density * sx * sy * sz;
                return o;
            }

            if (what == "ball") w.AddBody("sphere", 0.02, 0.02, 0.02, new WorldPose { X = 0.003, Z = 0.032 }, "PLA").MassKg = 0.002;
            else if (what == "hull")
            {
                var a = Wood(0.002, 0, 0.034, 0.024, 0.016, 0.006, 500);
                var b = Wood(0.002, 0, 0.040, 0.008, 0.008, 0.006, 500);
                w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = a.Id, ObjectB = b.Id });
            }
            else
            {
                Wood(0.002, 0, 0.034, 0.024, 0.02, 0.01, 500);
                if (what == "raft") Wood(0.002, 0, 0.044, 0.008, 0.008, 0.004, 900);
            }

            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            return (p, p.Liquids.Single().Body, p.Scene.Bodies.First(b => b.Tag == glass), p.Scene.Bodies.Where(b => !b.IsStatic).ToList());
        }

        private static int UntilAsleep(WorldPhysics p, LiquidBody water, int most)
        {
            for (int i = 0; i < most; i++)
            {
                if (water.Asleep) return i;
                p.Advance(1e-3, null);
            }

            return -1;
        }

        /// <summary>It falls asleep, the water goes on bearing the float where it lies, and a thousandth of its weight from the side sets it going.</summary>
        [Theory]
        [InlineData("block")]
        [InlineData("ball")]
        [InlineData("hull")]
        [InlineData("raft")]
        public void WaterSleepsWithWhatFloatsInIt(string what)
        {
            var (p, water, glass, floats) = Glass(what);
            int after = UntilAsleep(p, water, 8000);
            Assert.True(after > 0, "it falls asleep");
            var lay = floats.Select(b => b.Position).ToList();
            double weight = floats.Sum(b => b.Mass) * p.Scene.Gravity.Length, most = 0;
            for (int i = 0; i < 1000; i++)
            {
                p.Advance(1e-3, null);
                Assert.True(water.Asleep, $"and sleeps on (it woke after {i} ms)");
                most = Math.Max(most, floats.Select((b, k) => (b.Position - lay[k]).Length).Max());
            }

            double borne = floats.Sum(b => water.LastForces.TryGetValue(b, out var f) ? f.Z : 0), load = -water.LastForces[glass].Z, all = weight + water.TotalMass * p.Scene.Gravity.Length;
            _out.WriteLine($"{what}: asleep after {after} ms; it went {most * 1e6:0.0} µm in a second; the water bears {borne / weight:0.0000} of its weight, the glass {load / all:0.000} of all");
            Assert.InRange(most, 0, 5e-5);
            Assert.InRange(borne / weight, 0.999, 1.001);
            Assert.InRange(load / all, 0.98, 1.02);
            if (what == "raft") return;   // (a raft and what lies on it sleep as a pile of their own)
            int woke = -1;
            for (int i = 0; i < 200 && woke < 0; i++)
            {
                floats[0].AddForce(new Vec3(1e-3 * weight, 0, 0));
                p.Advance(1e-3, null);
                if (!water.Asleep) woke = i + 1;
            }

            var from = floats[0].Position;
            for (int i = 0; i < 300; i++)
            {
                floats[0].AddForce(new Vec3(0.1 * weight, 0, 0));
                p.Advance(1e-3, null);
            }

            double went = floats[0].Position.X - from.X;
            _out.WriteLine($"  pushed with a thousandth of its weight it wakes after {woke} ms; with a tenth it goes {went * 1e3:0.00} mm in 0.3 s (free it would go {0.5 * 0.1 * p.Scene.Gravity.Length * 0.09 * 1e3:0.00})");
            Assert.InRange(woke, 1, 100);
            Assert.InRange(went, 1e-3, 0.044);
        }

        /// <summary>What drifts under a steady push is not put to sleep on its way.</summary>
        [Fact]
        public void WhatDriftsGoesOn()
        {
            var (p, water, _, floats) = Glass("ball");
            Assert.True(UntilAsleep(p, water, 8000) > 0);
            var ball = floats[0];
            double push = 0.05 * ball.Mass * p.Scene.Gravity.Length, x = ball.Position.X;
            int asleep = 0;
            for (int i = 0; i < 700; i++)
            {
                ball.AddForce(new Vec3(push, 0, 0));
                p.Advance(1e-3, null);
                if (i > 100 && water.Asleep) asleep++;
                if (i % 100 == 99) _out.WriteLine($"  {i + 1} ms: {(ball.Position.X - x) * 1e3:0.00} mm");
            }

            _out.WriteLine($"in 0.7 s it went {(ball.Position.X - x) * 1e3:0.0} mm, asleep for {asleep} ms of them");
            Assert.Equal(0, asleep);
            Assert.InRange(ball.Position.X - x, 2e-3, 1.2e-2);
        }
    }
}
