using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [mil-sizinti] A disc on a frictionless bearing at the end of an arm that hangs from a ball joint, its axis level: it goes round at m·g·l over I·ω, keeps
    /// its spin and gives the arm none. The bearing held the axis where it lay as the substep began: at 300 rad/s the disc lost a tenth of its spin in a
    /// second and the arm turned about its own axis at 33 rad/s.
    /// </summary>
    public class ShaftSpinTests
    {
        private readonly ITestOutputHelper _out;

        public ShaftSpinTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(300)]
        [InlineData(1000)]
        [InlineData(4000)]
        public void ADiscGivesItsArmNoneOfItsSpin(double spin)
        {
            const double Mass = 0.2, Radius = 0.03, ArmMass = 0.05, Lever = 0.08;
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            var pivot = new Vec3(0, 0, 1);
            var arm = s.AddBody(SceneBody.Sphere("arm", 0.021, ArmMass, pivot + Vec3.UnitX * Lever));
            var disc = s.AddBody(SceneBody.Cylinder("disc", Radius, 0.01, Mass, pivot + Vec3.UnitX * Lever));
            disc.Orientation = Quat.FromAxisAngle(Vec3.UnitY, Math.PI / 2);
            foreach (var b in s.Bodies) (b.Collides, b.LinearDamping, b.AngularDamping) = (false, 0, 0);
            s.AddJoint(JointKind.Ball, arm, null, pivot, Vec3.UnitZ, "pivot");
            var bearing = s.AddJoint(JointKind.Hinge, arm, disc, disc.Position, Vec3.UnitX, "bearing");
            // the steady rate of a level axis, which it starts with, so it does not nod
            double rate = (Mass + ArmMass) * s.Gravity.Length * Lever / (0.5 * Mass * Radius * Radius * spin);
            foreach (var b in s.Bodies) (b.AngularVelocity, b.Velocity) = (Vec3.UnitZ * rate, (Vec3.UnitZ * rate).Cross(b.Position - pivot));
            disc.AngularVelocity += Vec3.UnitX * spin;

            double round = 0, was = 0, nod = 0, armSpin = 0, began = s.KineticEnergy() + s.PotentialEnergy();
            for (int i = 0; i < 1000; i++)
            {
                s.Step(1e-3);
                var d = (disc.Position - pivot).Normalized();
                double now = Math.Atan2(d.Y, d.X);
                round += Math.IEEERemainder(now - was, 2 * Math.PI);
                was = now;
                nod = Math.Max(nod, Math.Abs(d.Z));
                armSpin = Math.Max(armSpin, Math.Abs(arm.AngularVelocity.Dot(d)));
            }

            double energy = (s.KineticEnergy() + s.PotentialEnergy()) / began - 1;
            _out.WriteLine($"{spin} rad/s: round at {round / rate:F5} of m·g·l/(I·ω), nods by {nod:E1}, keeps {bearing.Speed / spin:F6} of its spin, the arm's own {armSpin:E1} rad/s, energy {energy:E1}");
            Assert.InRange(round / rate, 0.999, 1.001);
            Assert.InRange(bearing.Speed / spin, 1 - 1e-4, 1 + 1e-4);
            Assert.True(armSpin < 0.05, $"the arm turns about its own axis at {armSpin:F3} rad/s");
            Assert.True(nod < 3e-3 && Math.Abs(energy) < 1e-5, $"nods by {nod:E1}, energy {energy:E1}");
        }
    }
}
