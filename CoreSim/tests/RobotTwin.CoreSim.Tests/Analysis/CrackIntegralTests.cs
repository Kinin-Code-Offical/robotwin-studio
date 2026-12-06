using System;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [kirilma-mekanigi] K from the finite elements: an edge crack in a strip under tension, half the strip modelled across
    /// the crack's plane (the ligament held there by symmetry, the crack's faces free), in plane strain; the J-integral by the
    /// equivalent domain integral over two domains gives K_I = √(E'·J) at Tada's Y·σ·√(πa), and the two domains agree.
    /// </summary>
    public class CrackIntegralTests
    {
        private readonly ITestOutputHelper _out;

        public CrackIntegralTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(0.3)]
        [InlineData(0.5)]
        public void AnEdgeCrackInAStripHasTadasStressIntensity(double ratio)
        {
            const double b = 1, h = 2, t = 0.05, sigma = 1e6, e = 200e9, nu = 0.3;
            const int nx = 40, ny = 80;
            double a = ratio * b, cell = b / nx;
            var mesh = TetMesh.Box(new Vec3(0, 0, 0), new Vec3(b, h, t), nx, ny, 1, 2);
            var model = new ElasticModel(mesh, new StructuralMaterial { E = e, Nu = nu });
            model.Assemble();
            var f = new double[model.DofCount];
            model.AddTraction(f, p => p.Y > h - 1e-9, new Vec3(0, sigma, 0));
            var held = new bool[model.DofCount];
            for (int i = 0; i < mesh.Nodes.Count; i++)
            {
                var p = mesh.Nodes[i];
                held[3 * i + 2] = true;   // plane strain
                if (Math.Abs(p.Y) < 1e-9 && p.X > a - 1e-9) held[3 * i + 1] = true;   // the ligament, by symmetry
                if (Math.Abs(p.Y) < 1e-9 && Math.Abs(p.X - b) < 1e-9) held[3 * i] = true;   // no sliding
            }

            var sol = model.Solve(f, held);
            var tip = new Vec3(a, 0, 0);
            double j1 = CrackIntegral.J(model, sol.Displacement, tip, new Vec3(0, 0, 1), new Vec3(1, 0, 0), 2 * cell, 6 * cell, t, symmetric: true);
            double j2 = CrackIntegral.J(model, sol.Displacement, tip, new Vec3(0, 0, 1), new Vec3(1, 0, 0), 3 * cell, 10 * cell, t, symmetric: true);
            double k = CrackIntegral.StressIntensity(j1, e, nu, true);
            double tada = Fracture.StressIntensity(Fracture.EdgeCrackFactor(a, b), sigma, a);
            _out.WriteLine($"a/b {ratio}: J {j1:F3} and {j2:F3} J/m²; K {k / 1e6:F4} MPa√m, Tada {tada / 1e6:F4} ({k / tada - 1:P2})");
            Assert.InRange(k / tada, 0.97, 1.03);
            Assert.InRange(j2 / j1, 0.99, 1.01);
        }
    }
}
