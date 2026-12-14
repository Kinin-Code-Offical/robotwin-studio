using System;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [lab-mekanizma] A disc crank, a connecting rod and a piston on a rail, driven by a steady torque far past the speeds a hand
    /// turns them at: all the torque's work is in their motion, and nothing stops them.
    /// </summary>
    public class FastCrankTests
    {
        private readonly ITestOutputHelper _out;

        public FastCrankTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(0.020, 1)]
        [InlineData(0.010, 1)]
        [InlineData(0.020, -1)]
        public void ItKeepsItsWorkAsItSpeedsUp(double torque, int way)
        {
            const double r = 0.03, l = 0.12;
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            var disc = w.AddBody("cylinder", 0.1, 0.1, 0.01, new WorldPose { Z = 0.3 }, "ALÜMİNYUM");
            var rod = w.AddBody("box", l + 0.02, 0.01, 0.006, new WorldPose { X = r + l / 2, Z = 0.312 }, "ALÜMİNYUM");
            var piston = w.AddBody("box", 0.03, 0.03, 0.02, new WorldPose { X = r + l, Z = 0.32 }, "ALÜMİNYUM");
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Hinge, ObjectA = disc.Id, AnchorZ = 0.305, AxisZ = 1 });
            w.Joints.Add(new WorldJoint { Id = "J2", Kind = WorldJointKind.Hinge, ObjectA = rod.Id, ObjectB = disc.Id, AnchorX = r, AnchorZ = 0.311, AxisZ = 1 });
            w.Joints.Add(new WorldJoint { Id = "J3", Kind = WorldJointKind.Hinge, ObjectA = piston.Id, ObjectB = rod.Id, AnchorX = r + l, AnchorZ = 0.319, AxisZ = 1 });
            w.Joints.Add(new WorldJoint { Id = "J4", Kind = WorldJointKind.Slider, ObjectA = piston.Id, AnchorX = r + l, AnchorZ = 0.33, AxisX = 1, AxisZ = 0 });
            disc.Parameters[WorldPhysics.ConstantTorqueKey] = WorldPhysics.VectorText(new Vec3(0, 0, way * torque));
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            p.Scene.AirDensity = 0;
            var body = p.Scene.Bodies.First(b => b.Tag == disc);
            double last = 0, drop = 0, at = 0;
            for (int i = 0; i < 6000; i++)
            {
                p.Advance(p.Step, null);
                double s = Math.Abs(body.AngularVelocity.Z);
                if (last - s > drop) (drop, at) = (last - s, p.Scene.Time);
                last = s;
                if (i % 500 == 499) _out.WriteLine($"{p.Scene.Time:F2} s: {s:F2} rad/s, {p.EnergyBalance().Single(a => a.Account == EnergyAccount.Mechanical) is var m} short {m.Unaccounted * 1000:F2} mJ of {m.In * 1000:F1}");
                if (s > 150) break;
            }

            var mech = p.EnergyBalance().Single(a => a.Account == EnergyAccount.Mechanical);
            foreach (var s in p.Energy.Sites.Where(s => Math.Abs(s.Joules) > 1e-6)) _out.WriteLine($"  {s.Site}: {s.From} → {s.To} {s.Joules * 1000:F4} mJ");
            _out.WriteLine($"{last:F1} rad/s; the largest drop in a step {drop:F2} rad/s at {at:F3} s; short {mech.Unaccounted * 1000:F3} mJ of {mech.In * 1000:F1} ({100 * mech.Unaccounted / mech.In:F3} %)");
            Assert.True(last > 100, $"it reached {last:F1} rad/s");
            Assert.InRange(drop, 0, 8);
            Assert.InRange(Math.Abs(mech.Unaccounted), 0, 2e-3 * mech.In);
        }

        /// <summary>Cranks of random sizes and materials, some light and some heavy, through every speed up to 200 rad/s.</summary>
        [Fact]
        public void NoSpeedStopsACrankOfAnySize()
        {
            int stopped = 0;
            double worst = 0;
            for (int seed = 0; seed < 40; seed++)
            {
                var rng = new Random(seed * 7919 + 5);
                double In(double a, double b) => a + (b - a) * rng.NextDouble();
                double r = In(0.01, 0.045), l = r * In(2.2, 6), disc0 = r + In(0.01, 0.03), thick = In(0.005, 0.015);
                string[] of = { "ÇELİK", "ALÜMİNYUM", "PLA" };
                var w = new WorldDocument();
                w.Environment.AmbientC = 20;
                var disc = w.AddBody("cylinder", 2 * disc0, 2 * disc0, thick, new WorldPose { Z = 0.3 }, of[rng.Next(3)]);
                var rod = w.AddBody("box", l + 0.02, 0.01, 0.006, new WorldPose { X = r + l / 2, Z = 0.3 + thick + 0.002 }, of[rng.Next(3)]);
                var piston = w.AddBody("box", 0.03, 0.03, 0.02, new WorldPose { X = r + l, Z = 0.3 + thick + 0.01 }, of[rng.Next(3)]);
                w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Hinge, ObjectA = disc.Id, AnchorZ = 0.3 + thick / 2, AxisZ = 1 });
                w.Joints.Add(new WorldJoint { Id = "J2", Kind = WorldJointKind.Hinge, ObjectA = rod.Id, ObjectB = disc.Id, AnchorX = r, AnchorZ = 0.3 + thick + 0.001, AxisZ = 1 });
                w.Joints.Add(new WorldJoint { Id = "J3", Kind = WorldJointKind.Hinge, ObjectA = piston.Id, ObjectB = rod.Id, AnchorX = r + l, AnchorZ = 0.3 + thick + 0.009, AxisZ = 1 });
                w.Joints.Add(new WorldJoint { Id = "J4", Kind = WorldJointKind.Slider, ObjectA = piston.Id, AnchorX = r + l, AnchorZ = 0.33, AxisX = 1, AxisZ = 0 });
                var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
                p.Scene.AirDensity = 0;
                var body = p.Scene.Bodies.First(b => b.Tag == disc);
                // 200 rad/s after three seconds, whatever it weighs
                double energy = 0.5 * 2 * p.Scene.Bodies.Where(b => !b.IsStatic).Sum(b => b.Mass * r * r) + 0.5 * body.Mass * disc0 * disc0;
                var torque = new Vec3(0, 0, energy * 200 / 3 * (seed % 2 == 0 ? 1 : -1));
                double last = 0, peak = 0, drop = 0, at = 0, from = 0;
                for (int i = 0; i < 4000 && last < 200; i++)
                {
                    body.AddTorque(torque);
                    p.Advance(p.Step, null);
                    double k = p.Scene.Bodies.Sum(b => b.KineticEnergy);
                    if (peak - k > drop) (drop, at, from) = (peak - k, p.Scene.Time, last);
                    peak = Math.Max(peak, k);
                    last = Math.Abs(body.AngularVelocity.Z);
                }

                var mech = p.EnergyBalance().Single(a => a.Account == EnergyAccount.Mechanical);
                double lost = drop / Math.Max(peak, 1e-12), off = Math.Abs(mech.Unaccounted) / mech.In;
                worst = Math.Max(worst, off);
                if (lost > 0.05 || off > 5e-3)
                {
                    stopped++;
                    _out.WriteLine($"seed {seed}: r {r * 1000:F1} l {l * 1000:F1} disc {disc0 * 1000:F1} {disc.Material}/{rod.Material}/{piston.Material}: lost {100 * lost:F1} % of {peak * 1000:F1} mJ at {at:F3} s from {from:F1} rad/s; books off {100 * off:F2} %");
                }
            }

            _out.WriteLine($"{stopped} of 40 stopped; the books off by {100 * worst:F3} % at most");
            Assert.Equal(0, stopped);
        }
    }
}
