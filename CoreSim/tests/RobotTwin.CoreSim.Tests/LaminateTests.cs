using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kompozit] Classical lamination theory against Kaw's worked examples (Mechanics of Composite Materials, 2nd ed.,
    /// graphite/epoxy E1 181, E2 10.3, G12 7.17 GPa, ν12 0.28: Ex. 2.6's Q and Ex. 2.7's Q̄ at 60°) and its closed forms: a
    /// symmetric laminate has no coupling (B = 0), an antisymmetric cross-ply's B11 = (Q22 − Q11)·t²/2, a [0/±45/90]s
    /// laminate is in-plane isotropic (A11 = A22, A66 = (A11 − A12)/2, A16 = A26 = 0); Tsai–Wu and Hashin fail a ply at its
    /// strengths.
    /// </summary>
    public class LaminateTests
    {
        private static readonly Lamina Gr = new Lamina { E1 = 181e9, E2 = 10.3e9, Nu12 = 0.28, G12 = 7.17e9, Xt = 1500e6, Xc = 1500e6, Yt = 40e6, Yc = 246e6, S = 68e6 };
        private readonly ITestOutputHelper _out;

        public LaminateTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void TheStiffnessesAreKawsExamples()
        {
            var (q11, q12, q22, q66) = Gr.Reduced;
            Assert.Equal(181.8, q11 / 1e9, 1);
            Assert.Equal(2.897, q12 / 1e9, 3);
            Assert.Equal(10.35, q22 / 1e9, 2);
            Assert.Equal(7.17, q66 / 1e9, 2);
            var q = Gr.Transformed(60);
            _out.WriteLine($"Q̄(60°) GPa: {q[0, 0] / 1e9:0.00} {q[0, 1] / 1e9:0.00} {q[0, 2] / 1e9:0.00} / {q[1, 1] / 1e9:0.0} {q[1, 2] / 1e9:0.00} / {q[2, 2] / 1e9:0.00}");
            double[,] kaw = { { 23.65, 32.46, 20.05 }, { 32.46, 109.4, 54.19 }, { 20.05, 54.19, 36.74 } };
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++) Assert.InRange(q[i, j] / 1e9, kaw[i, j] * 0.995, kaw[i, j] * 1.005);
        }

        [Fact]
        public void CouplingAndIsotropyFollowTheLayUp()
        {
            const double t = 0.125e-3;
            var sym = new Laminate().Ply(Gr, 0, t).Ply(Gr, 90, t).Ply(Gr, 90, t).Ply(Gr, 0, t).Abd();
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++) Assert.Equal(0, sym[i, j + 3], 6);

            var anti = new Laminate().Ply(Gr, 0, t).Ply(Gr, 90, t).Abd();
            var (q11, _, q22, _) = Gr.Reduced;
            Assert.Equal((q22 - q11) * t * t / 2, anti[0, 3], 3);
            Assert.Equal(-anti[0, 3], anti[1, 4], 3);

            var quasi = new Laminate();
            foreach (double a in new[] { 0.0, 45, -45, 90, 90, -45, 45, 0 }) quasi.Ply(Gr, a, t);
            var abd = quasi.Abd();
            _out.WriteLine($"[0/±45/90]s A (MN/m): {abd[0, 0] / 1e6:0.000} {abd[0, 1] / 1e6:0.000} {abd[1, 1] / 1e6:0.000} {abd[2, 2] / 1e6:0.000}, A16 {abd[0, 2]:E2}");
            Assert.Equal(abd[0, 0], abd[1, 1], 3);
            Assert.Equal((abd[0, 0] - abd[0, 1]) / 2, abd[2, 2], 3);
            Assert.Equal(0, abd[0, 2], 3);
            Assert.Equal(0, abd[1, 2], 3);
        }

        [Fact]
        public void APlyFailsAtItsStrengths()
        {
            Assert.Equal(1, Gr.TsaiWu(1500e6, 0, 0), 9);   // along the fibres at X_t
            Assert.Equal(1, Gr.TsaiWu(0, -246e6, 0), 9);   // across them in compression at Y_c
            Assert.Equal(1, Gr.TsaiWu(0, 0, 68e6), 9);     // in shear at S
            Assert.Equal(2, Gr.TsaiWuReserve(750e6, 0, 0), 9);
            Assert.Equal((1.0, "fibre tension"), Gr.Hashin(1500e6, 0, 0));
            Assert.Equal((1.0, "matrix tension"), Gr.Hashin(0, 40e6, 0));

            // a [0/90]s plate pulled along x: the 90° plies' matrix goes first, at σ2 = Y_t
            const double t = 0.125e-3;
            var lam = new Laminate().Ply(Gr, 0, t).Ply(Gr, 90, t).Ply(Gr, 90, t).Ply(Gr, 0, t);
            var (stresses, first, reserve) = lam.PlyStresses(lam.Response(10e3, 0, 0));
            var ply90 = stresses.First(s => s.Ply == 1);
            _out.WriteLine($"[0/90]s at 10 kN/m: 90° ply σ2 {ply90.S1 / 1e6:0.00}/{ply90.S2 / 1e6:0.00} MPa; first ply to fail {first}, at {reserve:0.00} × the load");
            Assert.True(first == 1 || first == 2);
            Assert.InRange(reserve * ply90.S2, 0.9 * 40e6, 1.1 * 40e6);
        }
    }
}
