using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [yandan-gecme] A wheel on its axle turns with its face half a millimetre beside a block's: they never meet, and it goes on turning as it did.
    /// It was thrown back by the air once or twice a turn: its rim came at the block's edge as if to land on it, and a jointed part was turned back
    /// at once where it would have met something in the next substep.
    /// </summary>
    public class PassingByTests
    {
        private readonly ITestOutputHelper _out;

        public PassingByTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(20, 0.5e-3)]
        [InlineData(45, 0.5e-3)]
        [InlineData(100, 0.5e-3)]
        [InlineData(250, 0.5e-3)]
        [InlineData(20, 1e-3)]
        [InlineData(45, 1e-3)]
        public void AWheelTurnsOnBesideABlock(double spin, double substep)
        {
            var s = new PhysicsScene { AirDensity = 0, Gravity = Vec3.Zero, GroundEnabled = false, MaxSubstep = substep };
            var block = s.AddBody(SceneBody.Box("block", new Vec3(0.06, 0.04, 0.03), 1, new Vec3(0, 0, 0.015)));
            block.IsStatic = true;
            var wheel = SceneBody.Cylinder("wheel", 0.0325, 0.026, 0.04, new Vec3(-0.011, 0.0335, 0.0394));
            wheel.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
            s.AddBody(wheel);
            (wheel.AngularDrag, wheel.LinearDrag, wheel.LinearDamping, wheel.AngularDamping) = (0, 0, 0, 0);
            var axle = s.AddJoint(JointKind.Hinge, wheel, null, wheel.Position, Vec3.UnitY, "axle");
            wheel.AngularVelocity = Vec3.UnitY * spin;
            double least = double.MaxValue;
            for (int i = 0; i < 1000; i++)
            {
                s.Step(1e-3);
                least = Math.Min(least, wheel.AngularVelocity.Y);
            }

            _out.WriteLine($"{spin} rad/s at {substep * 1e3} ms: {least:F3} rad/s at the least, {s.ContactCount} contacts looked at, {s.ContactHeatTotal * 1e3:F3} mJ of heat");
            Assert.InRange(least, spin * (1 - 1e-6), spin * (1 + 1e-6));
        }

        /// <summary>A ball on an arm goes round past a beam's edge, and one flies past it: a tenth of a millimetre clear of it they go on as they were, a tenth of one into it they meet it.</summary>
        [Theory]
        [InlineData(3, true)]
        [InlineData(12, true)]
        [InlineData(27, true)]
        [InlineData(3, false)]
        [InlineData(12, false)]
        [InlineData(27, false)]
        public void ABallGoesPastAnEdgeOrMeetsIt(double speed, bool arm)
        {
            double clear = Bend(speed, arm, 1e-4), into = Bend(speed, arm, -1e-4);
            _out.WriteLine($"{speed} m/s {(arm ? "on an arm" : "flying")}: its speed changed by {clear:E1} of itself 0.1 mm clear, by {into:E1} 0.1 mm into the edge");
            Assert.InRange(clear, 0, 1e-6);
            Assert.InRange(into, 1e-3, 3);
        }

        /// <summary>How much of its velocity changed as it went by an edge along Y, that far clear of it.</summary>
        private static double Bend(double speed, bool arm, double clear)
        {
            const double radius = 0.01, reach = 0.1;
            double worst = 0;
            for (int start = 0; start < 10; start++)   // (wherever in a step it comes by)
            {
                var s = new PhysicsScene { AirDensity = 0, Gravity = Vec3.Zero, GroundEnabled = false };
                double half = 0.01 * Math.Sqrt(2);
                var beam = s.AddBody(SceneBody.Box("beam", new Vec3(0.02, 0.1, 0.02), 1, new Vec3(0, 0, -radius - clear - half)));
                beam.IsStatic = true;
                beam.Orientation = Quat.FromAxisAngle(Vec3.UnitY, Math.PI / 4);   // its edge up, on the ball's way
                double back = 0.05 + start * 0.1 * speed * 0.5e-3, angle = back / reach;
                var at = arm ? new Vec3(-reach * Math.Sin(angle), 0, reach - reach * Math.Cos(angle)) : new Vec3(-back, 0, 0);
                var ball = s.AddBody(SceneBody.Sphere("ball", radius, 0.05, at));
                (ball.LinearDrag, ball.AngularDrag, ball.LinearDamping, ball.AngularDamping) = (0, 0, 0, 0);
                SceneJoint? hinge = null;
                if (arm)
                {
                    hinge = s.AddJoint(JointKind.Hinge, ball, null, new Vec3(0, 0, reach), Vec3.UnitY, "hinge");
                    ball.AngularVelocity = Vec3.UnitY * (-speed / reach);
                    ball.Velocity = ball.AngularVelocity.Cross(at - new Vec3(0, 0, reach));
                }
                else ball.Velocity = Vec3.UnitX * speed;
                int steps = (int)Math.Ceiling(0.12 / speed / 0.5e-3);
                for (int i = 0; i < steps; i++) s.Step(0.5e-3);
                worst = Math.Max(worst, arm ? Math.Abs(hinge!.Speed * reach / speed + 1) : (ball.Velocity - Vec3.UnitX * speed).Length / speed);
            }

            return worst;
        }
    }
}
