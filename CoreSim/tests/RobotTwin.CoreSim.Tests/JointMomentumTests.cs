using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [eklem-momentum] What a joint gives one part it takes from the other, at one point: two parts on a joint, tumbling in space,
    /// keep their angular momentum to rounding and their energy, and a door left to itself on a fixed hinge goes on turning.
    /// </summary>
    public class JointMomentumTests
    {
        private readonly ITestOutputHelper _out;

        public JointMomentumTests(ITestOutputHelper output) => _out = output;

        private static double Kinetic(PhysicsScene s) => s.Bodies.Where(b => !b.IsStatic).Sum(b => b.KineticEnergy);

        /// <summary>Thirty pairs of random boxes a joint, set off turning as one; on a slide the parts run to its stop and lose energy there.</summary>
        [Theory]
        [InlineData(JointKind.Hinge, 60, 0.01)]
        [InlineData(JointKind.Ball, 60, 0.005)]
        [InlineData(JointKind.Fixed, 60, 0.005)]
        [InlineData(JointKind.Slider, 60, 1)]
        [InlineData(JointKind.Ball, 200, 0.1)]
        public void TwoPartsTumblingOnAJointKeepTheirMomentum(JointKind kind, double spin, double energy)
        {
            double worstL = 0, worstP = 0, gain = 0, loss = 0, apart = 0;
            for (int seed = 0; seed < 30; seed++)
            {
                var rng = new Random(seed);
                double U(double a, double b) => a + (b - a) * rng.NextDouble();
                var s = new PhysicsScene { AirDensity = 0, Gravity = Vec3.Zero, GroundEnabled = false };
                var a = s.AddBody(SceneBody.Box("a", new Vec3(U(0.02, 0.05), U(0.02, 0.05), U(0.01, 0.05)), U(0.02, 0.5), Vec3.Zero, "steel"));
                var b = s.AddBody(SceneBody.Box("b", new Vec3(U(0.02, 0.05), U(0.02, 0.05), U(0.01, 0.05)), U(0.02, 0.5), new Vec3(0, 0, 0.065), "steel"));
                var j = s.AddJoint(kind, b, a, new Vec3(0, 0, 0.0325), rng.Next(2) == 0 ? Vec3.UnitZ : Vec3.UnitX, "j");
                if (kind == JointKind.Slider) (j.Lower, j.Upper) = (-0.01, 0.02);
                var w = new Vec3(U(-1, 1), U(-1, 1), U(-1, 1)).Normalized() * spin;
                var middle = (a.Position * a.Mass + b.Position * b.Mass) / (a.Mass + b.Mass);
                foreach (var part in new[] { a, b })
                {
                    part.AngularVelocity = w;
                    part.Velocity = w.Cross(part.Position - middle);
                }

                if (kind == JointKind.Hinge)
                {
                    b.AngularVelocity += j.WorldAxis * 20;
                    b.Velocity = w.Cross(j.WorldAnchor - middle) + b.AngularVelocity.Cross(b.Position - j.WorldAnchor);
                }

                double e0 = Kinetic(s);
                var (p0, l0) = s.BodiesMomentum();
                for (int i = 0; i < 1000; i++)
                {
                    s.Step(1e-3);
                    if (kind != JointKind.Slider) apart = Math.Max(apart, (a.Position + a.Orientation.Rotate(j.LocalAnchorB) - b.Position - b.Orientation.Rotate(j.LocalAnchorA)).Length);
                }

                var (p1, l1) = s.BodiesMomentum();
                worstL = Math.Max(worstL, (l1 - l0).Length / l0.Length);
                worstP = Math.Max(worstP, (p1 - p0).Length / ((a.Mass + b.Mass) * spin * 0.03));
                double e = Kinetic(s) / e0 - 1;
                (gain, loss) = (Math.Max(gain, e), Math.Min(loss, e));
            }

            _out.WriteLine($"{kind} at {spin} rad/s for a second: angular momentum off {worstL:E1}, momentum {worstP:E1}, energy {loss:P2} to +{gain:P2}, the joint open {apart * 1e6:F0} um at most");
            Assert.True(worstL < 1e-9, $"angular momentum off {worstL:E2}");
            Assert.True(worstP < 1e-9, $"momentum off {worstP:E2}");
            Assert.True(gain < Math.Min(energy, 0.1), $"energy gained {gain:P3}");
            Assert.True(loss > -energy, $"energy lost {loss:P3}");
        }

        /// <summary>A door on a frictionless fixed hinge whose axis is askew to its own: nothing brakes it.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ADoorOnAnAxisAskewToItsOwnGoesOnTurning(bool aside)
        {
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false, Gravity = Vec3.Zero };
            var b = s.AddBody(SceneBody.Box("door", new Vec3(0.2, 0.06, 0.02), 0.5, new Vec3(aside ? 0.1 : 0, 0, 0), "steel"));
            var axis = new Vec3(0.3, 0.5, 0.8).Normalized();
            s.AddJoint(JointKind.Hinge, b, null, Vec3.Zero, axis, "hinge");
            b.AngularVelocity = axis * 25;
            b.Velocity = b.AngularVelocity.Cross(b.Position);
            double e0 = b.KineticEnergy;
            for (int i = 0; i < 2000; i++) s.Step(1e-3);
            _out.WriteLine($"{(aside ? "hung by its edge" : "through its middle")}: energy {b.KineticEnergy / e0 - 1:P3} after 50 rad");
            Assert.InRange(b.KineticEnergy / e0, 0.999, 1.001);
        }
    }
}
