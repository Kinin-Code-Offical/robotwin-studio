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
    /// Mixed mode by the interaction integral: a cracked square whose edges are moved as Williams' field of a given K_I and
    /// K_II gives both back; the whole strip, its crack cut open in the mesh, gives Tada's K_I and no K_II.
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

        /// <summary>
        /// A crack cut into a box mesh along y = 0 from x = <paramref name="x0"/> to the tip at <paramref name="tip"/>: the nodes
        /// on the crack's plane behind the tip are doubled, the elements below it taking the copies.
        /// </summary>
        private static void CutCrack(TetMesh mesh, double x0, double tip)
        {
            var copy = new int[mesh.Nodes.Count];
            for (int i = 0; i < copy.Length; i++)
            {
                copy[i] = -1;
                var p = mesh.Nodes[i];
                if (Math.Abs(p.Y) < 1e-9 && p.X < tip - 1e-9 && p.X > x0 - 1e-9)
                {
                    copy[i] = mesh.Nodes.Count;
                    mesh.Nodes.Add(p);
                }
            }

            foreach (var el in mesh.Elements)
            {
                double cy = 0;
                for (int k = 0; k < 4; k++) cy += mesh.Nodes[el[k]].Y;
                if (cy >= 0) continue;
                for (int k = 0; k < el.Length; k++)
                    if (el[k] < copy.Length && copy[el[k]] >= 0) el[k] = copy[el[k]];
            }
        }

        [Theory]
        [InlineData(1.0, 0.0)]
        [InlineData(0.0, 1.0)]
        [InlineData(1.0, 0.5)]
        public void ACrackedSquareMovedAsWilliamsFieldGivesItsKsBack(double ki, double kii)
        {
            const double l = 1, t = 0.05, e = 200e9, nu = 0.3, scale = 1e6;
            const int cells = 40;
            double cell = 2 * l / cells, mu = e / (2 * (1 + nu)), kappa = 3 - 4 * nu;
            var mesh = TetMesh.Box(new Vec3(-l, -l, 0), new Vec3(l, l, t), cells, cells, 1, 2);
            int grid = mesh.Nodes.Count;   // the copies on the crack's lower face come after
            CutCrack(mesh, -l, 0);
            var model = new ElasticModel(mesh, new StructuralMaterial { E = e, Nu = nu });
            model.Assemble();
            // the edges moved as the field, the rest found: f = −K·u_edge on the free components
            var edge = new double[model.DofCount];
            var held = new bool[model.DofCount];
            for (int i = 0; i < mesh.Nodes.Count; i++)
            {
                var p = mesh.Nodes[i];
                held[3 * i + 2] = true;   // plane strain
                bool onEdge = Math.Abs(Math.Abs(p.X) - l) < 1e-9 || Math.Abs(Math.Abs(p.Y) - l) < 1e-9;
                if (!onEdge) continue;
                // a node on the crack's faces at x = −l: its side from the elements that hold it
                double y = Math.Abs(p.Y) < 1e-9 && p.X < 0 ? (i >= grid ? -1e-12 : 1e-12) : p.Y;
                var (u1, u2) = CrackIntegral.WilliamsDisplacement(ki * scale, kii * scale, p.X, y, mu, kappa);
                edge[3 * i] = u1;
                edge[3 * i + 1] = u2;
                held[3 * i] = held[3 * i + 1] = true;
            }

            var ku = new double[model.DofCount];
            model.Stiffness!.Multiply(edge, ku);
            var f = new double[model.DofCount];
            for (int i = 0; i < f.Length; i++) f[i] = held[i] ? 0 : -ku[i];
            var sol = model.Solve(f, held);
            var u = new double[model.DofCount];
            for (int i = 0; i < u.Length; i++) u[i] = held[i] ? edge[i] : sol.Displacement[i];
            var (k1, k2) = CrackIntegral.StressIntensities(model, u, Vec3.Zero, new Vec3(0, 0, 1), new Vec3(1, 0, 0), 2 * cell, 6 * cell, t);
            var (k1b, k2b) = CrackIntegral.StressIntensities(model, u, Vec3.Zero, new Vec3(0, 0, 1), new Vec3(1, 0, 0), 3 * cell, 9 * cell, t);
            _out.WriteLine($"K_I {k1 / scale:F4} ({k1b / scale:F4}), K_II {k2 / scale:F4} ({k2b / scale:F4}); given {ki} and {kii} MPa√m");
            Assert.InRange(k1 / scale, ki - 0.015, ki + 0.015);
            Assert.InRange(k2 / scale, kii - 0.015, kii + 0.015);
            Assert.InRange(k1b / scale, ki - 0.015, ki + 0.015);
            Assert.InRange(k2b / scale, kii - 0.015, kii + 0.015);
        }

        /// <summary>
        /// [kirilma-mekanigi] Mode III: a cracked square whose edges are moved along the front as Williams' antiplane field
        /// (u3 = 2K_III/μ·√(r/2π)·sin(θ/2), nothing in the plane), the inside found (Laplace's equation for u3, the faces' shear
        /// taken by the held in-plane components), gives K_III back and no K_I or K_II.
        /// </summary>
        [Theory]
        [InlineData(1.0)]
        [InlineData(-0.6)]
        public void ACrackedSquareTornAsWilliamsFieldGivesItsKIIIBack(double kiii)
        {
            const double l = 1, t = 0.05, e = 200e9, nu = 0.3, scale = 1e6;
            const int cells = 40;
            double cell = 2 * l / cells, mu = e / (2 * (1 + nu));
            var mesh = TetMesh.Box(new Vec3(-l, -l, 0), new Vec3(l, l, t), cells, cells, 1, 2);
            int grid = mesh.Nodes.Count;
            CutCrack(mesh, -l, 0);
            var model = new ElasticModel(mesh, new StructuralMaterial { E = e, Nu = nu });
            model.Assemble();
            var edge = new double[model.DofCount];
            var held = new bool[model.DofCount];
            for (int i = 0; i < mesh.Nodes.Count; i++)
            {
                var p = mesh.Nodes[i];
                held[3 * i] = held[3 * i + 1] = true;   // antiplane: nothing moves in the plane
                bool onEdge = Math.Abs(Math.Abs(p.X) - l) < 1e-9 || Math.Abs(Math.Abs(p.Y) - l) < 1e-9;
                if (!onEdge) continue;
                double y = Math.Abs(p.Y) < 1e-9 && p.X < 0 ? (i >= grid ? -1e-12 : 1e-12) : p.Y;
                edge[3 * i + 2] = CrackIntegral.WilliamsAntiplane(kiii * scale, p.X, y, mu);
                held[3 * i + 2] = true;
            }

            var ku = new double[model.DofCount];
            model.Stiffness!.Multiply(edge, ku);
            var f = new double[model.DofCount];
            for (int i = 0; i < f.Length; i++) f[i] = held[i] ? 0 : -ku[i];
            var sol = model.Solve(f, held);
            var u = new double[model.DofCount];
            for (int i = 0; i < u.Length; i++) u[i] = held[i] ? edge[i] : sol.Displacement[i];
            var (k1, k2, k3) = CrackIntegral.StressIntensitiesAll(model, u, Vec3.Zero, new Vec3(0, 0, 1), new Vec3(1, 0, 0), 2 * cell, 6 * cell, t);
            var (_, _, k3b) = CrackIntegral.StressIntensitiesAll(model, u, Vec3.Zero, new Vec3(0, 0, 1), new Vec3(1, 0, 0), 3 * cell, 9 * cell, t);
            _out.WriteLine($"K_III {k3 / scale:F4} ({k3b / scale:F4}), K_I {k1 / scale:F4}, K_II {k2 / scale:F4}; given {kiii} MPa√m");
            Assert.InRange(k3 / scale, kiii - 0.015, kiii + 0.015);
            Assert.InRange(k3b / scale, kiii - 0.015, kiii + 0.015);
            Assert.InRange(Math.Abs(k1 / scale), 0, 0.005);
            Assert.InRange(Math.Abs(k2 / scale), 0, 0.005);
        }

        [Fact]
        public void TheWholeStripCutOpenHasTadasKAndNoSliding()
        {
            const double b = 1, h = 2, t = 0.05, sigma = 1e6, e = 200e9, nu = 0.3, a = 0.5;
            const int nx = 40, ny = 160;
            double cell = b / nx;
            var mesh = TetMesh.Box(new Vec3(0, -h, 0), new Vec3(b, h, t), nx, ny, 1, 2);
            CutCrack(mesh, 0, a);
            var model = new ElasticModel(mesh, new StructuralMaterial { E = e, Nu = nu });
            model.Assemble();
            var f = new double[model.DofCount];
            model.AddTraction(f, p => p.Y > h - 1e-9, new Vec3(0, sigma, 0));
            model.AddTraction(f, p => p.Y < -h + 1e-9, new Vec3(0, -sigma, 0));
            var held = new bool[model.DofCount];
            for (int i = 0; i < mesh.Nodes.Count; i++)
            {
                var p = mesh.Nodes[i];
                held[3 * i + 2] = true;   // plane strain
                // still as the symmetric answer is: the ligament's far end held, and one more of its points across
                if (Math.Abs(p.Y) < 1e-9 && Math.Abs(p.X - b) < 1e-9) held[3 * i] = held[3 * i + 1] = true;
                if (Math.Abs(p.Y) < 1e-9 && Math.Abs(p.X - 0.75) < 1e-9) held[3 * i + 1] = true;
            }

            var sol = model.Solve(f, held);
            var tip = new Vec3(a, 0, 0);
            var (k1, k2) = CrackIntegral.StressIntensities(model, sol.Displacement, tip, new Vec3(0, 0, 1), new Vec3(1, 0, 0), 2 * cell, 6 * cell, t);
            double j = CrackIntegral.J(model, sol.Displacement, tip, new Vec3(0, 0, 1), new Vec3(1, 0, 0), 2 * cell, 6 * cell, t);
            double fromJ = CrackIntegral.StressIntensity(j, e, nu, true);
            double tada = Fracture.StressIntensity(Fracture.EdgeCrackFactor(a, b), sigma, a);
            _out.WriteLine($"K_I {k1 / 1e6:F4} MPa√m, K_II {k2 / 1e6:F5}; from J {fromJ / 1e6:F4}; Tada {tada / 1e6:F4} ({k1 / tada - 1:P2})");
            Assert.InRange(k1 / tada, 0.97, 1.03);
            Assert.InRange(k1 / fromJ, 0.995, 1.005);
            Assert.True(Math.Abs(k2) < 0.005 * k1, k2.ToString());
        }
    }
}
