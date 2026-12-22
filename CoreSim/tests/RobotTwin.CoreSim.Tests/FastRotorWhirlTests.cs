using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [doner-top] What turns fast on a shaft stays on it. A joint held with the soft step's give is a spring of 240 Hz on what it holds; past
    /// 1508 rad/s a centre off the shaft pulled harder than that spring, and a 0.3 kg ball 39 mm out on a small motor's shaft left it by 4 mm
    /// and was thrown at 22 m/s, with 400 J of its spin gone, within the speeds such a motor runs at.
    /// </summary>
    public class FastRotorWhirlTests
    {
        private readonly ITestOutputHelper _out;

        public FastRotorWhirlTests(ITestOutputHelper output) => _out = output;

        /// <summary>
        /// A ball out along its shaft, nudged aside by 0.01 rad/s: the nudge dies, the ball stays where it was and keeps its spin; on a still
        /// frame, on a second bearing beyond it, and on a frame of 1 kg that floats (which the nudge leaves turning by next to nothing).
        /// </summary>
        [Theory]
        [InlineData(1000, "still")]
        [InlineData(1500, "still")]
        [InlineData(2000, "still")]
        [InlineData(3000, "still")]
        [InlineData(2500, "two bearings")]
        [InlineData(1500, "floating")]
        [InlineData(2500, "floating")]
        public void ABallOutOnItsShaftStaysOnIt(double spin, string on)
        {
            const double lever = 0.039;
            var s = new PhysicsScene { AirDensity = 0, Gravity = Vec3.Zero, GroundEnabled = false };
            var frame = s.AddBody(SceneBody.Box("frame", new Vec3(0.06, 0.06, 0.06), 1, new Vec3(0.03, 0, 0.2)));
            frame.IsStatic = on != "floating";
            var shaft = s.AddBody(SceneBody.Cylinder("shaft", 0.001, 0.01, 0.01, new Vec3(0, 0, 0.2)));
            var ball = s.AddBody(SceneBody.Sphere("ball", 0.03, 0.3, new Vec3(-lever, 0, 0.2)));
            foreach (var b in s.Bodies) (b.Collides, b.LinearDrag, b.AngularDrag, b.LinearDamping, b.AngularDamping) = (false, 0, 0, 0, 0);
            s.AddJoint(JointKind.Fixed, shaft, ball, shaft.Position, Vec3.UnitZ, "glue").Weld = true;
            var hinge = s.AddJoint(JointKind.Hinge, frame, shaft, shaft.Position, Vec3.UnitX, "bearing");
            if (on == "two bearings") s.AddJoint(JointKind.Hinge, frame, ball, new Vec3(-2 * lever, 0, 0.2), Vec3.UnitX, "outboard");
            foreach (var b in new[] { shaft, ball }) b.AngularVelocity = Vec3.UnitX * spin + Vec3.UnitY * 0.01;
            double most = 0, fast = 0, energy = s.KineticEnergy();
            for (int i = 0; i < 300; i++)
            {
                s.Step(1e-3);
                var off = frame.Orientation.InverseRotate(ball.Position - frame.Position) - new Vec3(-lever - 0.03, 0, 0);
                most = Math.Max(most, off.Length);
                fast = Math.Max(fast, ball.Velocity.Length);
            }

            _out.WriteLine($"{on} at {spin} rad/s: off its place by {most * 1e6:E1} µm at most, {fast:E1} m/s; {hinge.Speed:F4} rad/s after, energy {s.KineticEnergy():F4} of {energy:F4} J");
            Assert.InRange(most, 0, 1e-6);
            Assert.InRange(fast, 0, 0.01);
            Assert.InRange(Math.Abs(hinge.Speed) / spin, 0.9999, 1.0001);
            Assert.InRange(s.KineticEnergy() / energy, 0.9998, 1.0001);
        }

        /// <summary>A disc whose centre is 2 mm off its shaft: the bearing carries m·ω²·e, the shaft stays in it, and the spin stays what it was.</summary>
        [Theory]
        [InlineData(100)]
        [InlineData(500)]
        [InlineData(1000)]
        [InlineData(2000)]
        public void AnEccentricDiscsBearingCarriesItsPull(double spin)
        {
            const double e = 0.002, m = 0.1;
            var s = new PhysicsScene { AirDensity = 0, Gravity = Vec3.Zero, GroundEnabled = false };
            var disc = s.AddBody(SceneBody.Cylinder("disc", 0.03, 0.01, m, new Vec3(e, 0, 0.2)));
            (disc.Collides, disc.LinearDrag, disc.AngularDrag, disc.LinearDamping, disc.AngularDamping) = (false, 0, 0, 0, 0);
            var hinge = s.AddJoint(JointKind.Hinge, null, disc, new Vec3(0, 0, 0.2), Vec3.UnitZ, "bearing");
            disc.AngularVelocity = Vec3.UnitZ * spin;
            disc.Velocity = new Vec3(0, spin * e, 0);
            double pull = 0, gap = 0;
            for (int i = 0; i < 300; i++)
            {
                s.Step(1e-4);
                if (i < 100) continue;
                pull += hinge.ReactionForce.Length / 200;
                gap = Math.Max(gap, (disc.Position + disc.Orientation.Rotate(new Vec3(-e, 0, 0)) - new Vec3(0, 0, 0.2)).Length);
            }

            _out.WriteLine($"{spin} rad/s: the bearing carries {pull:F3} N of {m * spin * spin * e:F3}, the shaft {gap * 1e6:F3} µm out of it, {disc.AngularVelocity.Z:F4} rad/s after");
            Assert.InRange(pull / (m * spin * spin * e), 0.997, 1.001);
            Assert.InRange(gap, 0, 1e-7);
            Assert.InRange(disc.AngularVelocity.Z / spin, 0.99999, 1.00001);
        }
    }
}
