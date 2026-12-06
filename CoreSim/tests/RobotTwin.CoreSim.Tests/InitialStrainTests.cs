using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [sunme] A strain the elements take without stress: a free bar given ε₀ along it stretches by ε₀·L and carries
    /// nothing; held at both ends it carries −E·ε₀; without one the part is as before.
    /// </summary>
    public class InitialStrainTests
    {
        private const double L = 0.1, W = 0.01, Eps = 1e-3;

        private static (ElasticModel Model, int[] End) Bar(bool held)
        {
            var mesh = TetMesh.Box(Vec3.Zero, new Vec3(L, W, W), 8, 2, 2, 2);
            var m = new ElasticModel(mesh, new StructuralMaterial { Name = "steel", E = 200e9, Nu = 0.3, Yield = 250e6, Density = 7850 });
            m.FixNodes(p => p.X < 1e-9, x: true, y: false, z: false);
            m.FixNodes(p => p.Y < 1e-9, x: false, y: true, z: false);
            m.FixNodes(p => p.Z < 1e-9, x: false, y: false, z: true);
            if (held) m.FixNodes(p => p.X > L - 1e-9, x: true, y: false, z: false);
            var eps = new double[6 * mesh.Elements.Count];
            for (int e = 0; e < mesh.Elements.Count; e++) eps[6 * e] = Eps;
            m.InitialStrain = eps;
            return (m, Enumerable.Range(0, mesh.Nodes.Count).Where(i => mesh.Nodes[i].X > L - 1e-9).ToArray());
        }

        [Fact]
        public void AFreeBarStretchesWithoutStress()
        {
            var (m, end) = Bar(false);
            var sol = m.Solve(new FemLoadCase { InertiaRelief = false });
            double stretch = end.Average(i => sol.Displacement[3 * i]);
            Assert.InRange(stretch, Eps * L * (1 - 1e-9), Eps * L * (1 + 1e-9));
            Assert.True(sol.MaxVonMises < 1e-6 * 200e9 * Eps, $"stress {sol.MaxVonMises}");
            var gu = new double[9];
            var e = new double[6];
            var s = new double[6];
            m.ElementFields(0, new[] { 0.25, 0.25, 0.25, 0.25 }, sol.Displacement, gu, e, s);
            Assert.InRange(e[0], Eps * (1 - 1e-9), Eps * (1 + 1e-9));
            Assert.True(Math.Abs(s[0]) < 1e-6 * 200e9 * Eps);
        }

        [Fact]
        public void ABarHeldAtBothEndsCarriesMinusEEps()
        {
            var (m, _) = Bar(true);
            var sol = m.Solve(new FemLoadCase { InertiaRelief = false });
            double expected = -200e9 * Eps;
            for (int i = 0; i < m.Mesh.Nodes.Count; i++)
                Assert.InRange(sol.Stress[6 * i], expected * (1 + 1e-6), expected * (1 - 1e-6));
            m.InitialStrain = null;
            var none = m.Solve(new FemLoadCase { InertiaRelief = false });
            Assert.True(none.MaxVonMises == 0 && none.MaxDisplacement == 0, "without one, nothing");
        }

        /// <summary>
        /// At the integration points: a bar held at both ends given ε₀ along it rising linearly from ε₀ to 2ε₀ (its points'
        /// own values) carries −E·mean(ε₀) everywhere, read back at each point by PointStress.
        /// </summary>
        [Fact]
        public void AStrainAtTheIntegrationPointsIsReadBackThere()
        {
            var (m, _) = Bar(true);
            var rule = m.StiffnessRule;
            int q = rule.Count, ne = m.Mesh.Elements.Count;
            var eps = new double[6 * q * ne];
            Vec3 At(int e, double[] l)
            {
                var el = m.Mesh.Elements[e];
                var p = Vec3.Zero;
                for (int j = 0; j < 4; j++) p += m.Mesh.Nodes[el[j]] * l[j];
                return p;
            }

            for (int e = 0; e < ne; e++)
                for (int k = 0; k < q; k++) eps[6 * (q * e + k)] = Eps * (1 + At(e, rule[k].L).X / L);   // linear along the bar
            m.InitialStrain = eps;
            var sol = m.Solve(new FemLoadCase { InertiaRelief = false });
            double worst = 0;
            var s = new double[6];
            var st = new double[6];
            for (int e = 0; e < ne; e++)
                for (int k = 0; k < q; k++)
                {
                    m.PointStress(e, k, sol.Displacement, st, s);
                    // held at both ends, nothing else on it: its stress is the same all along (equilibrium), and its ends held
                    // make its total stretch nothing: σ = −E·mean(ε₀) = −1.5·E·ε₀, its strain σ/E + ε₀(x) varying with it
                    double expect = -1.5 * 200e9 * Eps;
                    worst = Math.Max(worst, Math.Abs(s[0] - expect) / (200e9 * Eps));
                }

            Assert.True(worst < 1e-6, $"off by {worst}");
        }
    }
}
