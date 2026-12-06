using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kirilma-mekanigi] The element fields read from outside the solver: a bar pulled to 100 MPa reads 100 MPa along it
    /// and its strain σ/E at every rule point of every element; the rule integrates the elements' volume to the bar's.
    /// </summary>
    public class ElementFieldTests
    {
        [Fact]
        public void APulledBarReadsItsStressAndStrainInEveryElement()
        {
            const double L = 0.1, W = 0.01, S = 100e6;
            var m = new StructuralMaterial { Name = "steel", E = 200e9, Nu = 0.3, Yield = 250e6, Density = 7850 };
            var mesh = TetMesh.Box(Vec3.Zero, new Vec3(L, W, W), 8, 2, 2, 2);
            var model = new ElasticModel(mesh, m);
            model.FixNodes(p => p.X < 1e-9, x: true, y: false, z: false);
            model.FixNodes(p => p.Y < 1e-9, x: false, y: true, z: false);
            model.FixNodes(p => p.Z < 1e-9, x: false, y: false, z: true);
            var f = new double[model.DofCount];
            model.AddTraction(f, p => p.X > L - 1e-9, new Vec3(S, 0, 0));
            var u = model.Solve(f, model.Fixed).Displacement;
            double volume = 0, worst = 0;
            var gu = new double[9];
            var e = new double[6];
            var s = new double[6];
            for (int el = 0; el < mesh.Elements.Count; el++)
                foreach (var (l, w) in ElasticModel.ElementRule)
                {
                    double det = model.ElementFields(el, l, u, gu, e, s);
                    volume += w * Math.Abs(det);
                    worst = Math.Max(worst, Math.Max(Math.Abs(s[0] - S) / S, Math.Abs(e[0] - S / m.E) / (S / m.E)));
                }

            Assert.InRange(volume, L * W * W * (1 - 1e-12), L * W * W * (1 + 1e-12));
            Assert.True(worst < 1e-6, $"off by {worst}");
        }
    }
}
