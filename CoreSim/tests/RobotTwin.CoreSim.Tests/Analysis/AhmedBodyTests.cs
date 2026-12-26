using System;
using System.Diagnostics;
using RobotTwin.CoreSim.Analysis.Cfd;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [d3-1] A complex shape against the wind tunnel, as a measured limit: the Ahmed body (Ahmed, Ramm and Faltin 1984),
    /// 1044 × 389 × 288 mm, its front edges rounded at 100 mm, a square back, 50 mm above the ground, at Re 4.3·10⁶
    /// (40 m/s): Cd 0.25 measured. On the render's grid (10 cells high) over a free-slip ground (Lbm3D.FloorSlip: the
    /// air slides along it, as over a road moving with it) the solver stays stable at that Reynolds number but drags
    /// about three times too much (0.76; 0.97 on 16 cells): its rounded nose is too small a few cells across to keep
    /// the flow on it, and with no wall model its boundary layer is not resolved. A resting no-slip floor or an open
    /// bottom ran away at this Reynolds number.
    /// </summary>
    [Collection("Lbm3D")]   // [per-takim] the flow solvers one after another, each with the whole work team, beside the other tests
    public class AhmedBodyTests
    {
        private readonly ITestOutputHelper _out;

        public AhmedBodyTests(ITestOutputHelper output) => _out = output;

        private const double U = 0.06, Tunnel = 0.25, Height = 10;

        [Fact]
        public void TheAhmedBodyRunsStablyAtTheTunnelsReynoldsNumberAndItsDragIsMeasured()
        {
            double scale = Height / 0.288, length = 1.044 * scale, width = 0.389 * scale, radius = 0.100 * scale, clearance = 0.050 * scale;
            int nx = (int)(4 * length), ny = (int)(4 * width), nz = (int)(3.6 * Height);
            double x0 = length, yc = ny / 2.0, z0 = clearance;   // its nose a body length from the inlet, the ground the box's bottom face
            var lbm = new Lbm3D(nx, ny, nz, 3 * U * length / 4.3e6 + 0.5, U)
            {
                Smagorinsky = Lbm3D.Eddies, FarField = LbmFarField.Open, Sponge = (int)Height / 2, SpongeBottom = false, FloorSlip = true
            };

            bool Inside(double x, double y, double z)
            {
                double bx = x - x0, by = Math.Abs(y - yc), bz = z - z0;
                if (bx < 0 || bx > length || by > width / 2 || bz < 0 || bz > Height) return false;
                if (bx >= radius) return true;
                // the front's four edges rounded (its corners spherical)
                double dy = Math.Max(0, by - (width / 2 - radius)), dz = Math.Max(0, Math.Max(bz - (Height - radius), radius - bz)), dx = radius - bx;
                return dx * dx + dy * dy + dz * dz <= radius * radius;
            }

            var mask = new bool[lbm.Solid.Length];
            for (int z = 0; z < nz; z++)
            for (int y = 0; y < ny; y++)
            for (int x = 0; x < nx; x++)
            {
                if (!Inside(x + 0.5, y + 0.5, z + 0.5)) continue;
                int i = lbm.Index(x, y, z);
                lbm.Solid[i] = true;
                mask[i] = true;
            }

            lbm.ForceMask = mask;
            // where its surface lies along each link: the inside test bisected between the fluid node and its solid neighbour
            lbm.SetWallFractions((x, y, z, q) =>
            {
                if (!Inside(x + Lbm3D.Cx[q] + 0.5, y + Lbm3D.Cy[q] + 0.5, z + Lbm3D.Cz[q] + 0.5)) return double.NaN;
                double a = 0, b = 1;
                for (int k = 0; k < 14; k++)
                {
                    double m = (a + b) / 2;
                    if (Inside(x + 0.5 + m * Lbm3D.Cx[q], y + 0.5 + m * Lbm3D.Cy[q], z + 0.5 + m * Lbm3D.Cz[q])) b = m;
                    else a = m;
                }

                return (a + b) / 2;
            });

            lbm.Stir(U);   // [iz-uyanis]
            var watch = Stopwatch.StartNew();
            int through = (int)(nx / U);
            lbm.Step(through);
            double fx = 0;
            int n = 2 * through;
            for (int i = 0; i < n; i++)
            {
                lbm.Step();
                fx += lbm.BodyFx;
            }

            double cd = fx / n / (0.5 * U * U * width * Height);
            _out.WriteLine($"Ahmed body, square back: {nx}×{ny}×{nz} cells, {lbm.Steps} steps in {watch.Elapsed.TotalSeconds:F0} s: Cd {cd:F3} (tunnel {Tunnel}, {100 * (cd / Tunnel - 1):+0;-0} %)");
            ValidationRecord.Row("cfd.ahmed", Tunnel, cd, "", 2, 0);
            Assert.True(double.IsFinite(cd), "it stays stable at the tunnel's Reynolds number");
            Assert.InRange(cd, Tunnel, 4 * Tunnel);   // the measured limit: about three times the tunnel's, not below it
        }
    }
}
