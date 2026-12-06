using System;
using RobotTwin.CoreSim.Analysis.Cfd;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [cfd-sinir] Pressure and velocity boundaries of the lattice-Boltzmann solver against plane Poiseuille flow between
    /// two walls H apart: the flow per depth Q = G·H³/(12μ) under a pressure gradient G, the same gradient whether the
    /// pressure drives it (pressure in, pressure out) or a velocity inlet does (velocity in, pressure out), and the flow the
    /// same through every section.
    /// </summary>
    public class CfdBoundaryTests
    {
        private readonly ITestOutputHelper _out;

        public CfdBoundaryTests(ITestOutputHelper output) => _out = output;

        private static Lbm2D Channel(int nx, int ny, double tau) => new Lbm2D(nx, ny, tau, 0)
        {
            Bottom = LbmBoundary.Wall, Top = LbmBoundary.Wall, Smagorinsky = 0
        };

        [Fact]
        public void APressureDrivenChannelCarriesPoiseuillesFlow()
        {
            const int nx = 120, ny = 21;
            var lbm = Channel(nx, ny, 0.8);
            lbm.Left = LbmBoundary.Pressure;
            lbm.Right = LbmBoundary.Pressure;
            lbm.LeftDensity = 1.003;
            lbm.RightDensity = 0.997;
            lbm.Initialise(0, 0);
            lbm.Step(20000);
            double g = (lbm.MeanPressure(30) - lbm.MeanPressure(90)) / 60;
            double q = lbm.FlowRate(60), expected = g * Math.Pow(ny, 3) / (12 * lbm.Viscosity);   // ρ ≈ 1: μ = ν
            _out.WriteLine($"gradient {g:E4}, Q {q:E5} (G·H³/(12μ) {expected:E5}, {(q / expected - 1) * 100:+0.00;-0.00} %); in {lbm.FlowRate(2):E5}, out {lbm.FlowRate(nx - 3):E5}");
            Assert.InRange(q / expected, 0.98, 1.02);
            Assert.InRange(lbm.FlowRate(2) / q, 0.995, 1.005);
            Assert.InRange(lbm.FlowRate(nx - 3) / q, 0.995, 1.005);
        }

        [Fact]
        public void AVelocityInletIntoAPressureOutletLosesPoiseuillesPressure()
        {
            const int nx = 160, ny = 21;
            double umax = 0.03;
            var lbm = Channel(nx, ny, 0.8);
            lbm.Left = LbmBoundary.FreeStream;
            lbm.InletProfile = y => { double eta = (y + 0.5) / ny; return 4 * umax * eta * (1 - eta); };
            lbm.Right = LbmBoundary.Pressure;
            lbm.RightDensity = 1;
            lbm.Initialise(0, 0);
            lbm.Step(25000);
            double qIn = 0;
            for (int y = 0; y < ny; y++) qIn += lbm.InletProfile(y);
            double g = (lbm.MeanPressure(40) - lbm.MeanPressure(120)) / 80;
            double q = lbm.FlowRate(80), expected = 12 * lbm.Viscosity * q / Math.Pow(ny, 3);
            _out.WriteLine($"inlet Q {qIn:E5}, middle Q {q:E5}; gradient {g:E5} (12μQ/H³ {expected:E5}, {(g / expected - 1) * 100:+0.00;-0.00} %), loss over the channel {(lbm.MeanPressure(1) - lbm.MeanPressure(nx - 2)):E4}");
            Assert.InRange(q / qIn, 0.99, 1.01);
            Assert.InRange(g / expected, 0.98, 1.02);
        }
    }
}
