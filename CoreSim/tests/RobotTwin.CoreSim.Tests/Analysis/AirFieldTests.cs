using System;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Mechanics;
using Xunit;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>[render] A recorded air flow's 3D field: sampled between its cells, round a solid, along a streamline and on a section.</summary>
    public class AirFieldTests
    {
        /// <summary>A 10 cm cube of 1 cm cells: 2 m/s along x, pressure 10 Pa per cell along x, one solid cell in its middle.</summary>
        private static CfdResult Frame()
        {
            var c = new CfdResult { Is3D = true, Nx = 10, Ny = 10, Nz = 10, Dx = 0.01, Speed = 2 };
            c.KeepField((x, y, z) => (new Vec3(2, 0, 0), 10.0 * x, x == 5 && y == 5 && z == 5));
            return c;
        }

        [Fact]
        public void TheFieldIsItsCellsBetweenThemAndNoAirInASolid()
        {
            var f = AirField.Of(Frame())!;
            Assert.Equal(1, Frame().Field3DCoarse);   // a thousand cells keep every one
            Assert.True(f.TrySample(new Vec3(0.02, 0.02, 0.02), out var v, out double p, out double air));
            Assert.Equal(2, v.X, 9);
            Assert.Equal(15, p, 9);   // halfway between cells 1 and 2 along x: 10 and 20 Pa
            Assert.Equal(1, air, 9);
            Assert.False(f.TrySample(new Vec3(0.055, 0.055, 0.055), out _, out _, out double inSolid));   // the solid cell's centre: no air
            Assert.Equal(0, inSolid, 9);
            Assert.False(f.TrySample(new Vec3(0.2, 0.05, 0.05), out _, out _, out _));
        }

        [Fact]
        public void AStreamlineRunsWithTheWindAndASectionShowsThePressure()
        {
            var f = AirField.Of(Frame())!;
            var line = FlowLines.Streamline(f, new Vec3(0.02, 0.02, 0.02));
            Assert.True(line[^1].Position.X - line[0].Position.X > 0.07, "along x through the box");
            Assert.All(line, q => Assert.InRange(q.Position.Y, 0.0199, 0.0201));
            var (speed, pressure) = FlowLines.Section(f, new Vec3(0, 0, 0.025), new Vec3(0.1, 0, 0), new Vec3(0, 0.1, 0), 10, 10);
            Assert.Equal(2, speed[0], 9);
            Assert.Equal(90, pressure[9], 9);   // the last cell along x
        }

        [Fact]
        public void ABigGridIsKeptCoarser()
        {
            var (k, v, p, s) = AirField.Coarsen(100, 80, 60, (x, y, z) => (new Vec3(1, 0, 0), 0, false));
            Assert.Equal(3, k);   // 480 000 cells to 40 000 at most: 3 × 3 × 3 cells each (∛12 = 2.29, up)
            Assert.Equal(34 * 27 * 20, p.Length);
            Assert.Equal(3 * p.Length, v.Length);
            Assert.DoesNotContain(true, s);
        }
    }
}
