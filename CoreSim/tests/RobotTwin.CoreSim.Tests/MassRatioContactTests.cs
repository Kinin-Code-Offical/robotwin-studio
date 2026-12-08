using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [dr-kutle-orani] A load resting on a light block on the ground, 1 to 100 000 times the block's mass. An outside tester
    /// found a 10 g block under a load a thousand times heavier pressed 19 mm into what held it.
    /// </summary>
    public class MassRatioContactTests
    {
        private readonly ITestOutputHelper _out;

        public MassRatioContactTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(1)]
        [InlineData(100)]
        [InlineData(1000)]
        [InlineData(10000)]
        [InlineData(100000)]
        public void ALoadRestsOnALightBlockWithoutSinkingIntoIt(double ratio)
        {
            var s = new PhysicsScene { AirDensity = 0 };
            const double a = 0.02, b = 0.04, light = 0.01;
            var block = s.AddBody(SceneBody.Box("block", new Vec3(a, a, a), light, new Vec3(0, 0, a / 2), "steel"));
            var load = s.AddBody(SceneBody.Box("load", new Vec3(b, b, b), light * ratio, new Vec3(0, 0, a + b / 2), "steel"));
            double worst = 0;
            for (int i = 0; i < 2000; i++)
            {
                s.Step(1e-3);
                worst = Math.Max(worst, a + b / 2 - load.Position.Z);
            }

            double sunk = a + b / 2 - load.Position.Z, blockSunk = a / 2 - block.Position.Z;
            _out.WriteLine($"{ratio}:1 — load x {load.Position.X * 1000:F3} y {load.Position.Y * 1000:F3} mm; the load {sunk * 1000:F4} mm below resting on a rigid block (at most {worst * 1000:F4} mm), the block {blockSunk * 1000:F4} mm into the ground; load at {load.Velocity.Length * 1000:F3} mm/s");
            Assert.True(double.IsFinite(load.Position.Z));
            // steel on steel under 10 kN at most (100 000:1): Hertz–Mindlin's flat-on-flat give is micrometres; the soft
            // step holds its contacts to a few hundredths of a millimetre whatever they carry
            Assert.True(sunk < 0.05e-3, $"at rest the load sinks under 0.05 mm, whatever its weight ({sunk * 1000:F3} mm)");
            Assert.True(worst < 0.2e-3, $"landing it sinks under 0.2 mm ({worst * 1000:F3} mm)");
            Assert.True(Math.Abs(block.Position.X) < 1e-4 && Math.Abs(load.Position.X) < 1e-4, "they stay stacked");
        }
    }
}
