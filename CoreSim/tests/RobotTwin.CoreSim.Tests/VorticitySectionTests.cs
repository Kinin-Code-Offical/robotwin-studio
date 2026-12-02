using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Mechanics;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[d3-9] A section's vorticity: |curl| of the sampled velocity, by central differences.</summary>
    public class VorticitySectionTests
    {
        /// <summary>Air turning as a solid body about Z at ω: w = ω × r, whose vorticity is 2ω everywhere.</summary>
        private sealed class Spin : IFlowField
        {
            public double Omega = 3;

            public double Scale => 0.002;

            public bool TrySample(Vec3 p, out Vec3 velocity, out double pressure, out double fraction)
            {
                velocity = new Vec3(-Omega * p.Y, Omega * p.X, 0);
                pressure = 0;
                fraction = 1;
                return true;
            }
        }

        /// <summary>A uniform wind: no vorticity at all.</summary>
        private sealed class Wind : IFlowField
        {
            public double Scale => 0.002;

            public bool TrySample(Vec3 p, out Vec3 velocity, out double pressure, out double fraction)
            {
                velocity = new Vec3(5, 0, 0);
                pressure = 0;
                fraction = 1;
                return true;
            }
        }

        [Fact]
        public void ASolidBodySpinHasTwiceItsRateAndAUniformWindNone()
        {
            var origin = new Vec3(-0.1, -0.1, 0);
            var spin = FlowLines.VorticitySection(new Spin(), origin, new Vec3(0.2, 0, 0), new Vec3(0, 0.2, 0), 10, 10);
            Assert.All(spin, c => Assert.Equal(6, c, 6));
            var wind = FlowLines.VorticitySection(new Wind(), origin, new Vec3(0.2, 0, 0), new Vec3(0, 0.2, 0), 10, 10);
            Assert.All(wind, c => Assert.Equal(0, c, 9));
        }
    }
}
