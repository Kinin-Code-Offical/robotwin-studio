using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [zincir-nisan] Three links on skew hinges thrown about in empty space, on a still base or a loose one: nothing takes their energy or gives them any. Their
    /// joints were held where the substep began, not where it ends, and at 200 rad/s that took a third of it in half a second.
    /// </summary>
    public class OpenChainEnergyTests
    {
        private readonly ITestOutputHelper _out;

        public OpenChainEnergyTests(ITestOutputHelper output) => _out = output;

        private static Vec3 Way(Random r)
        {
            double z = 2 * r.NextDouble() - 1, a = 2 * Math.PI * r.NextDouble(), q = Math.Sqrt(1 - z * z);
            return new Vec3(q * Math.Cos(a), q * Math.Sin(a), z);
        }

        [Theory]
        [InlineData(5e-4, 50, 1e-3)]
        [InlineData(5e-4, 200, 5e-3)]
        [InlineData(6e-5, 200, 2e-4)]
        public void AChainThrownAboutKeepsItsEnergy(double substep, double spin, double most)
        {
            double low = 0, high = 0;
            for (int seed = 0; seed < 8; seed++)
            {
                var r = new Random(seed * 17 + 5);
                var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false, Gravity = Vec3.Zero, MaxSubstep = substep };
                var parent = s.AddBody(SceneBody.Box("b", new Vec3(0.05, 0.04, 0.03), 0.3, new Vec3(0, 0, 1)));
                parent.IsStatic = seed % 2 == 0;
                var joints = new List<SceneJoint>();
                for (int i = 0; i < 3; i++)
                {
                    var anchor = parent.Position + Way(r) * 0.03;
                    var link = s.AddBody(SceneBody.Box("l" + i, new Vec3(0.05, 0.02, 0.015), 0.05 * Math.Exp(2 * r.NextDouble() - 1), anchor + Way(r) * 0.03));
                    joints.Add(s.AddJoint(JointKind.Hinge, parent, link, anchor, Way(r), "j" + i));
                    parent = link;
                }

                foreach (var b in s.Bodies) (b.Collides, b.LinearDamping, b.AngularDamping) = (false, 0, 0);
                for (int k = 0; k < 4000 && joints.Max(j => Math.Abs(j.Speed)) < spin; k++)
                {
                    foreach (var j in joints) j.MotorTorque = 2e-7 * spin * spin;
                    s.Step(1e-3);
                }

                foreach (var j in joints) j.MotorTorque = 0;
                s.Step(1e-3);
                double began = s.KineticEnergy();
                for (int k = 0; k < 500; k++) s.Step(1e-3);
                double off = s.KineticEnergy() / began - 1;
                (low, high) = (Math.Min(low, off), Math.Max(high, off));
            }

            _out.WriteLine($"{substep * 1e6:F0} µs, {spin} rad/s: {low:P3} to {high:P3} of its energy in half a second");
            Assert.InRange(low, -most, 0);
            Assert.InRange(high, 0, most);
        }
    }
}
