using System;
using RobotTwin.CoreSim.Analysis.Fem;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kompozit-2] The laminate shell against closed forms: the Navier solution of first-order shear deformation for simply
    /// supported cross-ply plates under a sinusoidal load (computed here, each mode a 5 × 5 system), thick and thin.
    /// </summary>
    public class LaminateShellTests
    {
        private readonly ITestOutputHelper _out;

        public LaminateShellTests(ITestOutputHelper output) => _out = output;

        /// <summary>Pagano's ply: E₁/E₂ = 25, G₁₂ = G₁₃ = 0.5·E₂, G₂₃ = 0.2·E₂, ν₁₂ = 0.25.</summary>
        private static readonly Lamina Ply = new Lamina { Name = "E1/E2=25", E1 = 25e9, E2 = 1e9, G12 = 0.5e9, G13 = 0.5e9, G23 = 0.2e9, Nu12 = 0.25, Xt = 1e9, Xc = 1e9, Yt = 1e8, Yc = 1e8, S = 1e8 };

        private static Laminate Stack(double h, params double[] angles)
        {
            var l = new Laminate();
            foreach (double a in angles) l.Ply(Ply, a, h / angles.Length);
            return l;
        }

        /// <summary>FSDT's Navier solution for the (1, 1) mode on an a × b plate under q₀·sin(πx/a)·sin(πy/b): the centre's deflection.</summary>
        private static double Navier(Laminate l, double a, double b, double q0)
        {
            var abd = l.Abd();
            var sh = l.TransverseShear();
            double A11 = abd[0, 0], A12 = abd[0, 1], A22 = abd[1, 1], A66 = abd[2, 2];
            double B11 = abd[0, 3], B12 = abd[0, 4], B22 = abd[1, 4], B66 = abd[2, 5];
            double D11 = abd[3, 3], D12 = abd[3, 4], D22 = abd[4, 4], D66 = abd[5, 5];
            double A44 = sh[0, 0], A55 = sh[1, 1], al = Math.PI / a, be = Math.PI / b;
            var s = new double[5, 6];
            s[0, 0] = A11 * al * al + A66 * be * be;
            s[0, 1] = (A12 + A66) * al * be;
            s[0, 3] = B11 * al * al + B66 * be * be;
            s[0, 4] = (B12 + B66) * al * be;
            s[1, 1] = A66 * al * al + A22 * be * be;
            s[1, 3] = (B12 + B66) * al * be;
            s[1, 4] = B66 * al * al + B22 * be * be;
            s[2, 2] = A55 * al * al + A44 * be * be;
            s[2, 3] = A55 * al;
            s[2, 4] = A44 * be;
            s[3, 3] = D11 * al * al + D66 * be * be + A55;
            s[3, 4] = (D12 + D66) * al * be;
            s[4, 4] = D66 * al * al + D22 * be * be + A44;
            for (int i = 0; i < 5; i++)
                for (int j = 0; j < i; j++) s[i, j] = s[j, i];
            s[2, 5] = q0;
            for (int k = 0; k < 5; k++)
            {
                int p = k;
                for (int i = k + 1; i < 5; i++)
                    if (Math.Abs(s[i, k]) > Math.Abs(s[p, k])) p = i;
                for (int j = 0; j < 6; j++) (s[k, j], s[p, j]) = (s[p, j], s[k, j]);
                for (int i = k + 1; i < 5; i++)
                {
                    double f = s[i, k] / s[k, k];
                    for (int j = k; j < 6; j++) s[i, j] -= f * s[k, j];
                }
            }

            var x = new double[5];
            for (int i = 4; i >= 0; i--)
            {
                double sum = s[i, 5];
                for (int j = i + 1; j < 5; j++) sum -= s[i, j] * x[j];
                x[i] = sum / s[i, i];
            }

            return x[2];
        }

        /// <summary>
        /// A free [0/90] strip pulled by Nx, and bent by edge moments Mx: every element takes the midplane strains and curvatures
        /// classical lamination theory gives for those resultants (the pull bends it: B couples them), and its ply stresses are the
        /// laminate's own for them.
        /// </summary>
        [Theory]
        [InlineData(800.0, 0.0)]
        [InlineData(0.0, 2.5)]
        [InlineData(500.0, -1.5)]
        public void AFreeStripTakesWhatLaminationTheoryGives(double nx, double mx)
        {
            const double a = 0.4, b = 0.2;
            const int ex = 8, ey = 4;
            var l = Stack(0.002, 0, 90);
            var shell = new LaminateShell(l, a, b, ex, ey);
            // held only as a body: u along x = 0, v at one corner, w at three corners
            for (int j = 0; j <= ey; j++) shell.Hold(shell.Node(0, j), 0);
            shell.Hold(shell.Node(0, 0), 1);
            foreach (int n in new[] { shell.Node(0, 0), shell.Node(0, ey), shell.Node(ex, 0) }) shell.Hold(n, 2);
            for (int j = 0; j <= ey; j++)
            {
                double share = (j == 0 || j == ey ? 0.5 : 1) * b / ey;
                shell.Load(shell.Node(ex, j), 0, nx * share);
                shell.Load(shell.Node(ex, j), 3, mx * share);
                shell.Load(shell.Node(0, j), 3, -mx * share);
            }

            shell.Solve();
            var expected = l.Response(nx, 0, 0, mx, 0, 0);
            var plies = l.PlyStresses(expected);
            double worst = 0, scale = 0;
            foreach (double e in expected) scale = Math.Max(scale, Math.Abs(e));
            double worstStress = 0;
            for (int ej = 0; ej < ey; ej++)
            for (int ei = 0; ei < ex; ei++)
            {
                var r = shell.Response(ei, ej);
                for (int k = 0; k < 6; k++) worst = Math.Max(worst, Math.Abs(r[k] - expected[k]) / scale);
                var got = shell.PlyStresses(ei, ej);
                for (int k = 0; k < got.Stresses.Count; k++)
                    worstStress = Math.Max(worstStress, Math.Abs(got.Stresses[k].S1 - plies.Stresses[k].S1) / Math.Max(1, Math.Abs(plies.Stresses[k].S1)));
            }

            _out.WriteLine($"Nx {nx} N/m, Mx {mx} N·m/m: expected [{string.Join(" ", Array.ConvertAll(expected, e => e.ToString("E3")))}]; off by {worst:E1} of the largest; ply stresses by {worstStress:E1}");
            Assert.True(worst < 1e-6, $"{worst:E1}");
            Assert.True(worstStress < 1e-6, $"{worstStress:E1}");
        }

        [Theory]
        [InlineData(5, 0.01)]
        [InlineData(10, 0.01)]
        [InlineData(20, 0.01)]
        [InlineData(100, 0.01)]
        [InlineData(1000, 0.02)]
        public void ACrossPlyPlateBendsAsNaviersSolution(double ratio, double within)
        {
            const double a = 1, q0 = 1000;
            foreach (var angles in new[] { new double[] { 0, 90, 90, 0 }, new double[] { 0, 90 } })
            {
                var l = Stack(a / ratio, angles);
                var shell = new LaminateShell(l, a, a, 16, 16);
                shell.Hold(PanelEdge.Simple, PanelEdge.Simple, PanelEdge.Simple, PanelEdge.Simple);
                shell.Pressure((x, y) => q0 * Math.Sin(Math.PI * x / a) * Math.Sin(Math.PI * y / a));
                var watch = System.Diagnostics.Stopwatch.StartNew();
                shell.Solve();
                double w = shell.W(shell.Node(8, 8)), closed = Navier(l, a, a, q0);
                _out.WriteLine($"[{string.Join("/", angles)}] a/h {ratio}: centre {w:E5} m, Navier {closed:E5} ({w / closed - 1:P3}), {watch.ElapsedMilliseconds} ms");
                Assert.InRange(w / closed, 1 - within, 1 + within);
            }
        }
    }
}
