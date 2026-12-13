using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [yatan-silindir] A cylinder lying on its side on a box stays on it, whatever its size, its length and its turn. Eighteen of
    /// these seventy-two fell through: the test that proves two solids apart asks for a solid's furthest point along their gap,
    /// and under a nanometre of gap the cylinder answered without its rim, a radius too near its middle; the pair was taken for a
    /// radius apart, and not looked at again until the cylinder had sunk that far.
    /// </summary>
    public class CylinderOnBoxTests
    {
        private readonly ITestOutputHelper _out;

        public CylinderOnBoxTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(0.01)]
        [InlineData(0.02)]
        [InlineData(0.04)]
        public void ACylinderLyingOnABoxStaysOnIt(double radius)
        {
            double worst = 0;
            foreach (double length in new[] { 0.01, 0.03, 0.1 })
            foreach (double yaw in new[] { 0.0, 30, 45, 90 })
            foreach (double side in new[] { 0.05, 0.15 })
            {
                var s = new PhysicsScene { AirDensity = 0 };
                var box = s.AddBody(SceneBody.Box("box", new Vec3(side, side, 0.05), 5, new Vec3(0, 0, 0.025), "wood"));
                box.IsStatic = true;
                var c = s.AddBody(SceneBody.Cylinder("cylinder", radius, length, 0.2, new Vec3(0.003, 0.002, 0.051 + radius), "wood"));
                c.Orientation = Quat.FromAxisAngle(Vec3.UnitZ, yaw * Math.PI / 180) * Quat.FromAxisAngle(Vec3.UnitY, Math.PI / 2);
                for (int i = 0; i < 500; i++) s.Step(1e-3);
                double off = Math.Abs(c.Position.Z - 0.05 - radius);
                worst = Math.Max(worst, off);
                Assert.True(off < 5e-4, $"radius {radius}, length {length}, turned {yaw}, on {side}: {off * 1000:F2} mm off the box's top");
            }

            _out.WriteLine($"radius {radius * 1000} mm: within {worst * 1e6:F1} um of the box's top");
        }
    }
}
