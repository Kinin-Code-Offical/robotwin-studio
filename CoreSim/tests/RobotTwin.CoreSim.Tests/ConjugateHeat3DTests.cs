using System;
using RobotTwin.CoreSim.Analysis.Cfd;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [cht] The 3D temperature field against closed forms: heat through a solid and a still fluid layer in series, a sealed
    /// solid and fluid settling at their heat-capacity-weighted mean, and steady 1D advection–diffusion through a uniform
    /// flow between two held ends, T = (e^(Pe·x/L) − 1)/(e^Pe − 1).
    /// </summary>
    public class ConjugateHeat3DTests
    {
        private readonly ITestOutputHelper _out;

        public ConjugateHeat3DTests(ITestOutputHelper output) => _out = output;

        private static (bool[] Solid, float[] U, float[] V, float[] W) Grid(int n) => (new bool[n], new float[n], new float[n], new float[n]);

        [Fact]
        public void ASolidAndAStillFluidConductInSeries()
        {
            const int nx = 3, ny = 3, nz = 40;
            var (solid, u, v, w) = Grid(nx * ny * nz);
            var heat = new LbmThermal3D(nx, ny, nz, solid, u, v, w, 0.02, 0.2);
            for (int z = 0; z < 20; z++)
                for (int y = 0; y < ny; y++)
                    for (int x = 0; x < nx; x++) solid[heat.Index(x, y, z)] = true;
            for (int f = 0; f < 4; f++) heat.Sides[f] = ThermalSide.Periodic;
            heat.Sides[4] = ThermalSide.Fixed;
            heat.Sides[5] = ThermalSide.Fixed;
            heat.SideTemperature[4] = 1;
            heat.Initialise(0.5);
            heat.Step(40000);
            double q = 1 / (20 / 0.2 + 20 / 0.02);
            double gradF = (heat.Temperature[heat.Index(1, 1, 25)] - heat.Temperature[heat.Index(1, 1, 35)]) / 10;
            double gradS = (heat.Temperature[heat.Index(1, 1, 5)] - heat.Temperature[heat.Index(1, 1, 15)]) / 10;
            _out.WriteLine($"flux in the fluid {0.02 * gradF:E5}, in the solid {0.2 * gradS:E5} (series {q:E5})");
            Assert.InRange(0.02 * gradF / q, 0.99, 1.01);
            Assert.InRange(0.2 * gradS / q, 0.99, 1.01);
        }

        [Theory]
        [InlineData(1.0)]
        [InlineData(5.0)]
        public void ASealedSolidAndFluidSettleAtTheirHeatCapacitiesMean(double ratio)
        {
            const int nx = 2, ny = 2, nz = 30;
            var (solid, u, v, w) = Grid(nx * ny * nz);
            var heat = new LbmThermal3D(nx, ny, nz, solid, u, v, w, 0.05, 0.05) { SolidHeatCapacityRatio = ratio };
            var t = new double[nx * ny * nz];
            for (int z = 0; z < 15; z++)
                for (int y = 0; y < ny; y++)
                    for (int x = 0; x < nx; x++)
                    {
                        solid[heat.Index(x, y, z)] = true;
                        t[heat.Index(x, y, z)] = 1;
                    }

            for (int f = 0; f < 4; f++) heat.Sides[f] = ThermalSide.Periodic;
            heat.Initialise(t);
            double h0 = heat.Enthalpy();
            heat.Step(40000);
            double settled = heat.Temperature[heat.Index(0, 0, 25)];
            _out.WriteLine($"ρc ratio {ratio}: {settled:0.00000} ({ratio / (ratio + 1):0.00000}), heat {heat.Enthalpy() / h0:0.0000000}");
            Assert.InRange(settled, ratio / (ratio + 1) - 0.002, ratio / (ratio + 1) + 0.002);
            Assert.InRange(heat.Enthalpy() / h0, 0.9999, 1.0001);
        }

        [Fact]
        public void AUniformFlowCarriesHeatAsTheAdvectionDiffusionSolution()
        {
            const int nx = 60, ny = 2, nz = 2;
            var (solid, u, v, w) = Grid(nx * ny * nz);
            const double speed = 0.02, alpha = 0.12;   // Pe 10: the outflow's boundary layer six cells deep
            Array.Fill(u, (float)speed);
            var heat = new LbmThermal3D(nx, ny, nz, solid, u, v, w, alpha, alpha);
            for (int f = 2; f < 6; f++) heat.Sides[f] = ThermalSide.Periodic;
            heat.Sides[0] = ThermalSide.Fixed;
            heat.Sides[1] = ThermalSide.Fixed;
            heat.SideTemperature[1] = 1;
            heat.Step(60000);
            double length = nx, pe = speed * length / alpha, worst = 0;
            for (int x = 0; x < nx; x++)
            {
                double xi = (x + 0.5) / length, exact = (Math.Exp(pe * xi) - 1) / (Math.Exp(pe) - 1);
                worst = Math.Max(worst, Math.Abs(heat.Temperature[heat.Index(x, 0, 0)] - exact));
            }

            _out.WriteLine($"Pe {pe:0.0}: worst gap to the closed form {worst:E3}");
            Assert.True(worst < 0.01, worst.ToString());
        }
    }
}
