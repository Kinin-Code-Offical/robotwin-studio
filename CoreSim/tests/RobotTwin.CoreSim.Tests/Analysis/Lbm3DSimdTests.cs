using System;
using System.Diagnostics;
using RobotTwin.CoreSim.Analysis.Cfd;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [per-simd] The 3D flow solver's vector path (four interior cells at a time) gives the scalar path's results bit for
    /// bit: a sphere at Re 1000 with the eddy viscosity and an absorbing layer, stepped both ways, leaves the same flow and
    /// the same drag, and runs faster.
    /// </summary>
    [Collection("Lbm3DSimd")]
    public class Lbm3DSimdTests
    {
        private readonly ITestOutputHelper _out;

        public Lbm3DSimdTests(ITestOutputHelper output) => _out = output;

        private static (Lbm3D Lbm, double Seconds) Run(bool simd)
        {
            int d = 12, nx = 6 * d, ny = 3 * d, nz = 3 * d;
            double cx = 2 * d, cy = ny / 2.0, cz = nz / 2.0, r = d / 2.0, u = 0.06;
            var lbm = new Lbm3D(nx, ny, nz, 3 * u * d / 1000 + 0.5, u) { Smagorinsky = 0.17, FarField = LbmFarField.Open, Sponge = 4 };
            for (int z = 0; z < nz; z++)
            for (int y = 0; y < ny; y++)
            for (int x = 0; x < nx; x++)
                lbm.Solid[lbm.Index(x, y, z)] = (x - cx) * (x - cx) + (y - cy) * (y - cy) + (z - cz) * (z - cz) < r * r;
            bool was = Lbm3D.UseSimd;
            Lbm3D.UseSimd = simd;
            try
            {
                var watch = Stopwatch.StartNew();
                lbm.Step(300);
                return (lbm, watch.Elapsed.TotalSeconds);
            }
            finally
            {
                Lbm3D.UseSimd = was;
            }
        }

        [Fact]
        public void TheVectorPathGivesTheScalarPathsFlowBitForBit()
        {
            var (scalar, ts) = Run(false);
            var (vector, tv) = Run(true);
            _out.WriteLine($"scalar {ts:F2} s, vector {tv:F2} s (×{ts / tv:F2}); drag {scalar.BodyFx:R} / {vector.BodyFx:R}");
            Assert.Equal(scalar.BodyFx, vector.BodyFx);
            for (int i = 0; i < scalar.Ux.Length; i++)
            {
                Assert.Equal(scalar.Ux[i], vector.Ux[i]);
                Assert.Equal(scalar.Uz[i], vector.Uz[i]);
                Assert.Equal(scalar.Rho[i], vector.Rho[i]);
            }
        }
    }
}
