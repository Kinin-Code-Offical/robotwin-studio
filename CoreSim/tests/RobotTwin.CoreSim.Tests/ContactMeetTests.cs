using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[degmeden-sekme] What falls bounces where it meets, not a substep's way above it, and as fast as it came by its bounce.</summary>
    public class ContactMeetTests
    {
        private readonly ITestOutputHelper _out;

        public ContactMeetTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(0.1)]
        [InlineData(0.37)]
        [InlineData(1.2)]
        public void ABallComesDownToTheFloorBeforeItBounces(double height)
        {
            var scene = new PhysicsScene();
            var ball = SceneBody.Sphere("b", 0.02, 0.25, new Vec3(0, 0, 0.02 + height), "steel");
            ball.LinearDrag = ball.AngularDrag = 0;
            scene.AddBody(ball);
            double h = scene.MaxSubstep, lowest = 1, down = 0, up = 0;
            for (int i = 0; i < 4000 && up == 0; i++)
            {
                double before = ball.Velocity.Z;
                scene.Step(h);
                lowest = Math.Min(lowest, ball.Position.Z - 0.02);
                if (before < 0 && ball.Velocity.Z > 0) (down, up) = (-before, ball.Velocity.Z);
            }

            _out.WriteLine($"from {height} m: {down:F4} → {up:F4} m/s ({up / down:F4}), lowest {lowest * 1e6:F2} µm, a substep's way {down * h * 1e6:F0} µm");
            Assert.InRange(lowest, -2e-5, 2e-5);
            Assert.InRange(down / Math.Sqrt(2 * 9.81 * height), 0.99, 1.001);
        }
    }
}
