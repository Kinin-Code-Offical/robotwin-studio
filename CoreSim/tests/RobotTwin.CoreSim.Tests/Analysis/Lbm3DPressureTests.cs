using System;
using RobotTwin.CoreSim.Analysis.Cfd;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [cfd-sinir] Pressure faces on the 3D flow solver (Zou and He on x− and x+): a channel between two walls driven by
    /// nothing but the pressure difference across it carries plane Poiseuille's flow, Q = H³·Δp/(12·ν·L) per unit depth, and
    /// its pressure falls linearly; the vector path gives the scalar path's flow bit for bit with the faces on.
    /// </summary>
    [Collection("Lbm3D")]
    public class Lbm3DPressureTests
    {
        private readonly ITestOutputHelper _out;

        public Lbm3DPressureTests(ITestOutputHelper output) => _out = output;

        private const int Nx = 60, Ny = 22, Nz = 3;
        private const double Tau = 0.8, RhoIn = 1.001, RhoOut = 0.999;

        private static Lbm3D Channel(int steps)
        {
            var lbm = new Lbm3D(Nx, Ny, Nz, Tau, 0)
            {
                Smagorinsky = 0, PeriodicZ = true, InletDensity = RhoIn, OutletDensity = RhoOut
            };
            for (int z = 0; z < Nz; z++)
                for (int x = 0; x < Nx; x++)
                {
                    lbm.Solid[lbm.Index(x, 0, z)] = true;
                    lbm.Solid[lbm.Index(x, Ny - 1, z)] = true;
                }

            lbm.Step(steps);
            return lbm;
        }

        [Fact]
        public void APressureDifferenceDrivesPoiseuillesFlow()
        {
            var lbm = Channel(20000);
            double h = Ny - 2, l = Nx - 1, nu = (Tau - 0.5) / 3, dp = (RhoIn - RhoOut) / 3;
            double exact = h * h * h * dp / (12 * nu * l);
            double q0 = lbm.FlowRate(0) / Nz, qm = lbm.FlowRate(Nx / 2) / Nz, q1 = lbm.FlowRate(Nx - 1) / Nz;
            _out.WriteLine($"flow per unit depth: inlet {q0:E5}, middle {qm:E5}, outlet {q1:E5}; Poiseuille {exact:E5} ({qm / exact - 1:P2})");
            _out.WriteLine($"pressure: inlet {lbm.MeanPressure(0):F6} (held {RhoIn / 3:F6}), middle {lbm.MeanPressure(Nx / 2):F6}, outlet {lbm.MeanPressure(Nx - 1):F6} (held {RhoOut / 3:F6})");
            Assert.InRange(qm / exact, 0.98, 1.02);
            Assert.Equal(q0, q1, 4);   // mass kept along the channel
            Assert.Equal(RhoIn / 3, lbm.MeanPressure(0), 6);   // the density is kept in single precision
            Assert.Equal(RhoOut / 3, lbm.MeanPressure(Nx - 1), 6);
            double mid = 0.5 * (RhoIn + RhoOut) / 3;
            Assert.InRange(lbm.MeanPressure(Nx / 2), mid - 0.05 * dp, mid + 0.05 * dp);
            // no velocity across the faces' planes
            for (int y = 1; y < Ny - 1; y++) Assert.True(Math.Abs(lbm.Uy[lbm.Index(0, y, 1)]) < 1e-6);
        }

        [Fact]
        public void TheVectorPathKeepsTheScalarPathsFlowWithPressureFaces()
        {
            bool was = Lbm3D.UseSimd;
            try
            {
                Lbm3D.UseSimd = false;
                var scalar = Channel(400);
                Lbm3D.UseSimd = true;
                var vector = Channel(400);
                for (int i = 0; i < scalar.Ux.Length; i++)
                {
                    Assert.Equal(scalar.Ux[i], vector.Ux[i]);
                    Assert.Equal(scalar.Rho[i], vector.Rho[i]);
                }
            }
            finally
            {
                Lbm3D.UseSimd = was;
            }
        }

        /// <summary>
        /// [cfd-sinir] The volume flow of a rectangular duct w × h (w ≤ h) under a pressure gradient (Boussinesq's series):
        /// Q = w³·h·Δp/(12·μ·L)·[1 − 192·w/(π⁵·h)·Σ_{n odd} tanh(nπh/2w)/n⁵].
        /// </summary>
        private static double Duct(double w, double h, double dp, double mu, double l)
        {
            if (w > h) (w, h) = (h, w);
            double sum = 0;
            for (int n = 1; n < 200; n += 2) sum += Math.Tanh(n * Math.PI * h / (2 * w)) / Math.Pow(n, 5);
            return w * w * w * h * dp / (12 * mu * l) * (1 - 192 * w / (Math.Pow(Math.PI, 5) * h) * sum);
        }

        /// <summary>
        /// [cfd-sinir] The pressure faces across y and across z: a rectangular duct along either, walled round its sides, driven
        /// by nothing but the two faces' pressures, carries Boussinesq's flow, keeps its mass along its length and holds each
        /// face at its pressure.
        /// </summary>
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        public void ADuctDrivenAcrossYOrZCarriesBoussinesqsFlow(int axis)
        {
            const int across = 12, deep = 18, length = 40;
            int nx = across, ny = axis == 1 ? length : deep, nz = axis == 1 ? deep : length;
            var lbm = new Lbm3D(nx, ny, nz, Tau, 0) { Smagorinsky = 0 };
            if (axis == 1) (lbm.YMinDensity, lbm.YMaxDensity) = (RhoIn, RhoOut);
            else (lbm.ZMinDensity, lbm.ZMaxDensity) = (RhoIn, RhoOut);
            for (int z = 0; z < nz; z++)
                for (int y = 0; y < ny; y++)
                    for (int x = 0; x < nx; x++)
                    {
                        int other = axis == 1 ? z : y, otherN = axis == 1 ? nz : ny;
                        if (x == 0 || x == nx - 1 || other == 0 || other == otherN - 1) lbm.Solid[lbm.Index(x, y, z)] = true;
                    }

            lbm.Step(6000);
            double nu = (Tau - 0.5) / 3, dp = (RhoIn - RhoOut) / 3;
            double exact = Duct(across - 2, deep - 2, dp, nu, length - 1);
            double q0 = lbm.FlowRate(axis, 0), qm = lbm.FlowRate(axis, length / 2), q1 = lbm.FlowRate(axis, length - 1);
            _out.WriteLine($"axis {"xyz"[axis]}: flow inlet {q0:E5}, middle {qm:E5}, outlet {q1:E5}; Boussinesq {exact:E5} ({qm / exact - 1:P2}); pressure {lbm.MeanPressure(axis, 0):F6} / {lbm.MeanPressure(axis, length - 1):F6}");
            Assert.InRange(qm / exact, 0.97, 1.03);
            Assert.Equal(q0, q1, 4);
            Assert.Equal(RhoIn / 3, lbm.MeanPressure(axis, 0), 6);
            Assert.Equal(RhoOut / 3, lbm.MeanPressure(axis, length - 1), 6);
        }
    }
}
