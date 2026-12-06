using System;
using RobotTwin.CoreSim.Analysis.Cfd;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [cht] The implicit steady heat solver: 1D advection–diffusion between two held ends against
    /// (e^(Pe·x/L) − 1)/(e^Pe − 1), and laminar flow between two plates held hot reaching the fully developed Nusselt number
    /// 7.54 (Shah and London), each in one solve.
    /// </summary>
    public class SteadyHeatTests
    {
        private readonly ITestOutputHelper _out;

        public SteadyHeatTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(2.0)]
        [InlineData(20.0)]
        public void OneDimensionalAdvectionDiffusionIsItsClosedForm(double pe)
        {
            const int nx = 80;
            var h = new SteadyHeat3D(nx, 1, 1);
            double alpha = 0.1, u = pe * alpha / nx;
            for (int i = 0; i < nx; i++)
            {
                h.Ux[i] = (float)u;
                h.Diffusivity[i] = alpha;
            }

            for (int f = 2; f < 6; f++) h.Sides[f] = ThermalSide.Insulated;
            h.Sides[1] = ThermalSide.Fixed;
            h.SideTemperature[1] = 1;
            h.Solve();
            double worst = 0;
            for (int x = 0; x < nx; x++)
            {
                double xi = (x + 0.5) / nx, exact = (Math.Exp(pe * xi) - 1) / (Math.Exp(pe) - 1);
                worst = Math.Max(worst, Math.Abs(h.Temperature[x] - exact));
            }

            _out.WriteLine($"Pe {pe}: {h.Iterations} iterations, worst gap {worst:E3}");
            Assert.True(worst < 0.005, worst.ToString());
        }

        [Fact]
        public void FlowBetweenHotPlatesReachesNusselt754()
        {
            const int nx = 600, ny = 40;
            const double umean = 0.05, alpha = 0.05;   // Pe = ū·H/α = 40
            var h = new SteadyHeat3D(nx, ny, 1);
            for (int y = 0; y < ny; y++)
            {
                double eta = (y + 0.5) / ny, u = 6 * umean * eta * (1 - eta);
                for (int x = 0; x < nx; x++)
                {
                    int i = h.Index(x, y, 0);
                    h.Ux[i] = (float)u;
                    h.Diffusivity[i] = alpha;
                }
            }

            h.Sides[0] = ThermalSide.Fixed;          // inflow at 0
            h.Sides[1] = ThermalSide.Outflow;
            h.Sides[2] = h.Sides[3] = ThermalSide.Fixed;
            h.SideTemperature[2] = h.SideTemperature[3] = 1;
            h.Sides[4] = h.Sides[5] = ThermalSide.Insulated;
            h.Solve();
            int x0 = 400;
            double ut = 0, uu = 0;
            for (int y = 0; y < ny; y++)
            {
                int i = h.Index(x0, y, 0);
                ut += h.Ux[i] * h.Temperature[i];
                uu += h.Ux[i];
            }

            double tb = ut / uu, qw = alpha * (1 - h.Temperature[h.Index(x0, 0, 0)]) / 0.5, nu = qw / (1 - tb) * 2 * ny / alpha;
            _out.WriteLine($"{h.Iterations} iterations (residual {h.Residual:E1}); bulk at x {x0}: {tb:0.0000}, Nu {nu:0.000} (7.54)");
            Assert.InRange(nu, 7.54 * 0.97, 7.54 * 1.03);
        }

        /// <summary>Blasius's f(η) and f′(η) from f‴ + ½·f·f″ = 0, f″(0) = 0.332057 (RK4, step 0.002 to η = 12).</summary>
        private static (double[] F, double[] Fp, double Step) Blasius()
        {
            const double step = 0.002;
            int n = (int)(12 / step) + 1;
            var f = new double[n];
            var fp = new double[n];
            double a = 0, b = 0, c = 0.332057336;
            for (int k = 0; k < n; k++)
            {
                f[k] = a;
                fp[k] = b;
                (double, double, double) D(double x, double y, double z) => (y, z, -0.5 * x * z);
                var k1 = D(a, b, c);
                var k2 = D(a + step / 2 * k1.Item1, b + step / 2 * k1.Item2, c + step / 2 * k1.Item3);
                var k3 = D(a + step / 2 * k2.Item1, b + step / 2 * k2.Item2, c + step / 2 * k2.Item3);
                var k4 = D(a + step * k3.Item1, b + step * k3.Item2, c + step * k3.Item3);
                a += step / 6 * (k1.Item1 + 2 * k2.Item1 + 2 * k3.Item1 + k4.Item1);
                b += step / 6 * (k1.Item2 + 2 * k2.Item2 + 2 * k3.Item2 + k4.Item2);
                c += step / 6 * (k1.Item3 + 2 * k2.Item3 + 2 * k3.Item3 + k4.Item3);
            }

            return (f, fp, step);
        }

        /// <summary>
        /// A flat plate held hot in the Blasius boundary layer (its velocities u = U·f′, v = ½·√(νU/x)·(η·f′ − f) frozen on the
        /// cells), Pr = 1 so that the temperature is 1 − f′ and the local Nusselt number Nu_x = 0.332·Re_x^½ exactly
        /// (Pohlhausen; 0.332·Re^½·Pr^⅓ for other Prandtl numbers). Once with the plate as the grid's held bottom face, once as a
        /// row of held cells under the wall law, which in a resolved layer is conduction through the half cell to the surface.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AFlatPlateInItsBoundaryLayerIsPohlhausen(bool wallLaw)
        {
            const int nx = 400, rows = 80, x0 = 300;
            const double U = 0.05, nu = 0.05 * 300 / 3600.0;   // Re = 3600 at x0: the layer 25 cells thick there
            var (f, fp, step) = Blasius();
            int below = wallLaw ? 1 : 0;
            var h = new SteadyHeat3D(nx, rows + below, 1);
            for (int y = 0; y < rows + below; y++)
                for (int x = 0; x < nx; x++)
                {
                    int i = h.Index(x, y, 0);
                    h.Diffusivity[i] = nu;
                    if (y < below)
                    {
                        h.Held[i] = true;
                        h.Temperature[i] = 1;
                        continue;
                    }

                    double xs = x + 0.5, ys = y - below + 0.5, eta = ys * Math.Sqrt(U / (nu * xs));
                    int k = Math.Min(f.Length - 2, (int)(eta / step));
                    double w = Math.Min(1, eta / step - k), fv = f[k] + w * (f[k + 1] - f[k]), fpv = fp[k] + w * (fp[k + 1] - fp[k]);
                    h.Ux[i] = (float)(U * fpv);
                    h.Uy[i] = (float)(0.5 * Math.Sqrt(nu * U / xs) * (eta * fpv - fv));
                }

            h.Sides[0] = ThermalSide.Fixed;   // the free stream comes in cold
            h.Sides[1] = ThermalSide.Outflow;
            h.Sides[2] = wallLaw ? ThermalSide.Insulated : ThermalSide.Fixed;
            h.SideTemperature[2] = 1;
            h.Sides[3] = ThermalSide.Fixed;
            h.Sides[4] = h.Sides[5] = ThermalSide.Insulated;
            if (wallLaw)
            {
                h.WallViscosity = nu;
                h.Prandtl = 1;
            }

            h.Solve();
            double q = 2 * nu * (1 - h.Temperature[h.Index(x0, below, 0)]), nuX = q * (x0 + 0.5) / nu, exact = 0.332057 * Math.Sqrt(U * (x0 + 0.5) / nu);
            if (wallLaw)
            {
                // the wall law's own flux out of the plate's cell under x0
                var label = new int[h.Temperature.Length];
                Array.Fill(label, -1);
                label[h.Index(x0, 0, 0)] = 0;
                var (heat, faces) = h.HeatOut(label, 1);
                Assert.Equal(1, faces[0]);
                Assert.Equal(q, heat[0], 9);
            }

            _out.WriteLine($"wall law {wallLaw}: {h.Iterations} iterations; Nu_x {nuX:0.000} at Re_x {U * (x0 + 0.5) / nu:0} (Pohlhausen {exact:0.000})");
            Assert.InRange(nuX, exact * 0.98, exact * 1.02);
        }

        /// <summary>
        /// The wall law against its own closed forms: within the viscous sublayer it conducts α/y; on the log law at y⁺ = 100
        /// (u = u_τ·ln(E·y⁺)/κ) it carries u_τ/T⁺ with Jayatilleke's T⁺; the sublayer meets the thermal log law at y⁺ ≈ 12 for air.
        /// </summary>
        [Fact]
        public void TheWallLawIsItsClosedForms()
        {
            double nu = 1.5e-5, pr = 0.71, prt = 0.85;
            Assert.Equal(nu / pr / 0.002, SteadyHeat3D.WallConductance(0, 0.002, nu, pr, prt), 12);
            Assert.Equal(nu / pr / 0.002, SteadyHeat3D.WallConductance(0.05, 0.002, nu, pr, prt), 12);   // Re_y 6.7: in the sublayer
            double uTau = 0.3, yPlus = 100, y = yPlus * nu / uTau, u = uTau * Math.Log(9.793 * yPlus) / 0.41;
            double g = SteadyHeat3D.WallConductance(u, y, nu, pr, prt), expected = uTau / SteadyHeat3D.LogTemperature(yPlus, pr, prt);
            _out.WriteLine($"log law: h = {g * 1.2 * 1005:0.0} W/m²K at y {y * 1000:0.0} mm, u {u:0.00} m/s; sublayer to y⁺ {SteadyHeat3D.ThermalSublayer(pr, prt):0.00}");
            Assert.Equal(expected, g, 9);
            Assert.InRange(SteadyHeat3D.ThermalSublayer(pr, prt), 11.5, 13.5);
        }

        /// <summary>
        /// The run length along a plate from its leading edge in a uniform stream: one cell more per cell along it (the first cell
        /// on the plate one), and the unresolved laminar layer's conductance there is Pohlhausen's 0.332·Re_x^(−½)·Pr^(−⅔)·U at that
        /// run; in still air no run, conduction.
        /// </summary>
        [Fact]
        public void TheRunAlongAPlateCountsFromItsLeadingEdge()
        {
            const int nx = 50, lead = 10;
            var h = new SteadyHeat3D(nx, 3, 1) { WallViscosity = 1e-5 };
            for (int i = 0; i < nx * 3; i++)
            {
                h.Ux[i] = 0.05f;
                h.Diffusivity[i] = 1e-5 / 0.71;
            }

            for (int x = lead; x < nx; x++) h.Held[h.Index(x, 0, 0)] = true;
            var run = h.RunLength();
            for (int x = lead; x < nx; x++) Assert.Equal(x - lead + 1, run[h.Index(x, 1, 0)], 9);
            Assert.True(double.IsNaN(run[h.Index(lead - 1, 1, 0)]));
            Assert.True(double.IsNaN(run[h.Index(30, 2, 0)]));
            double x0 = 30 - lead + 1, rex = 0.05 * x0 / 1e-5;
            double g = SteadyHeat3D.WallConductance(0.05, 0.5, 1e-5, 0.71, 0.85, x0, 0.05);
            Assert.Equal(0.332 * Math.Pow(0.71, -2.0 / 3) * 0.05 / Math.Sqrt(rex), g, 12);
            Assert.Equal(1e-5 / 0.71 / 0.5, SteadyHeat3D.WallConductance(0, 0.5, 1e-5, 0.71, 0.85, double.PositiveInfinity), 12);
        }
    }
}
