using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [fem-burkulma] Linear buckling by FEM (geometric stiffness of the loads' stress, subspace iteration) against Euler's
    /// columns: a 200 × 10 × 10 mm steel bar held at one end and pushed along its axis at the other buckles at
    /// π²EI/(4L²), its next pair at nine times that, in the shape 1 − cos(πx/2L); held at the other end only sideways (its
    /// face free to slide along the axis and so to turn: pinned) at (4.4934/L)²·EI, shear lowering it a little (Engesser:
    /// P/(1 + P/(κGA))).
    /// </summary>
    public class BucklingTests
    {
        private const double L = 0.2, H = 0.01;
        private readonly ITestOutputHelper _out;

        public BucklingTests(ITestOutputHelper output) => _out = output;

        private static ElasticModel Bar(int nx = 40) =>
            new ElasticModel(TetMesh.Box(new Vec3(0, 0, 0), new Vec3(L, H, H), nx, 2, 2, 2), StructuralMaterial.For("ÇELİK")) { Tolerance = 1e-10 };

        /// <summary>The bar pushed (or pulled) along −x (+x) at its free end by <paramref name="force"/> newtons, spread over the end face.</summary>
        private static double[] EndLoad(ElasticModel m, double force)
        {
            var f = new double[m.DofCount];
            m.AddTraction(f, p => p.X > L - 1e-6, new Vec3(force / (H * H), 0, 0));
            return f;
        }

        private static double Euler(StructuralMaterial m, double k) => Math.PI * Math.PI * m.E * Math.Pow(H, 4) / 12 / Math.Pow(k * L, 2);

        [Fact]
        public void ACantileverColumnBucklesAtEulersLoad()
        {
            var model = Bar();
            model.FixNodes(p => p.X < 1e-6);
            var r = model.Buckling(EndLoad(model, -1), model.Fixed, 4);
            double p1 = Euler(model.Material, 2), p3 = Euler(model.Material, 2.0 / 3);
            _out.WriteLine($"cantilever: {string.Join(", ", r.Factors.Select(f => f.ToString("0")))} N (Euler {p1:0}, {p3:0}); {r.Iterations} rounds, converged {r.Converged}");
            Assert.True(r.Converged);
            Assert.Equal(4, r.Factors.Count);
            // the square section buckles alike both ways: a pair, then the next pair at nine times
            Assert.InRange(r.Factors[0], 0.98 * p1, 1.01 * p1);
            Assert.InRange(r.Factors[1], 0.98 * p1, 1.01 * p1);
            Assert.InRange(r.Factors[2], 0.96 * p3, 1.01 * p3);
            ValidationRecord.Row("fem.buckling-1", p1, r.Factors[0], "N", 0);

            // the first shape: sideways along the bar as 1 − cos(πx/2L), the axis it bends about whichever
            var shape = r.Shapes[0];
            var axis = Enumerable.Range(0, model.Mesh.Nodes.Count).Where(i => Math.Abs(model.Mesh.Nodes[i].Y - H / 2) < 1e-9 && Math.Abs(model.Mesh.Nodes[i].Z - H / 2) < 1e-9).ToArray();
            int tip = axis.OrderBy(i => model.Mesh.Nodes[i].X).Last();
            double Side(int i) => shape[3 * i + 1] * shape[3 * tip + 1] + shape[3 * i + 2] * shape[3 * tip + 2];
            double tipSide = Side(tip), worst = 0;
            foreach (int i in axis)
            {
                double x = model.Mesh.Nodes[i].X;
                worst = Math.Max(worst, Math.Abs(Side(i) / tipSide - (1 - Math.Cos(Math.PI * x / (2 * L)))));
            }

            _out.WriteLine($"shape against 1 − cos(πx/2L): worst {worst:0.0000} of the tip's");
            Assert.True(worst < 0.01, $"shape off by {worst:0.0000}");
        }

        [Fact]
        public void AColumnClampedAtOneEndAndPinnedAtTheOtherBucklesAtEulersLoad()
        {
            var model = Bar();
            model.FixNodes(p => p.X < 1e-6);
            model.FixNodes(p => p.X > L - 1e-6, x: false);   // the pushed end held sideways; its nodes slide along the axis each, so it turns
            var r = model.Buckling(EndLoad(model, -1), model.Fixed, 2);
            var mat = model.Material;
            double pe = 4.4934094579 * 4.4934094579 * mat.E * Math.Pow(H, 4) / 12 / (L * L), kga = 5.0 / 6 * mat.E / (2 * (1 + mat.Nu)) * H * H, engesser = pe / (1 + pe / kga);
            _out.WriteLine($"clamped and pinned: {r.Factors[0]:0} N (Euler (4.4934/L)²EI {pe:0}, with shear {engesser:0}); {r.Iterations} rounds");
            Assert.True(r.Converged);
            Assert.InRange(r.Factors[0], 0.98 * engesser, 1.02 * engesser);
        }

        /// <summary>The part study's buckling kind: a 200 × 10 × 10 mm steel bar held at one face and pushed by 1 kN at the other buckles at the loads times Euler's 10.3 kN over 1 kN.</summary>
        [Fact]
        public void APartStudyFindsTheBucklingFactorOfItsLoads()
        {
            var bar = PrimitiveBuilder.Box(200, 10, 10);
            int root = -1, tip = -1;
            for (int f = 0; f < bar.Faces.Count; f++)
            {
                var n = bar.FaceNormal(f);
                if (n.X < -0.9) root = f;
                if (n.X > 0.9) tip = f;
            }

            var study = new PartStudy { Material = "ÇELİK", ElementSize = 5, Kind = PartStudy.Buckling };
            study.Fixtures.Add(new StudyFixture { Faces = { root } });
            study.Loads.Add(new StudyLoad { Faces = { tip }, Kind = StudyLoad.Force, Magnitude = 1000, X = -1, Y = 0, Z = 0 });
            var r = PartStudyRunner.Run(bar, study);
            double euler = Euler(StructuralMaterial.For("ÇELİK"), 2) / 1000;
            _out.WriteLine($"study: factors {string.Join(", ", r.BucklingFactors.Select(f => f.ToString("0.000")))} (Euler {euler:0.000}); {r.Notes.Last()}");
            Assert.Equal(4, r.BucklingFactors.Length);
            Assert.InRange(r.BucklingFactors[0], 0.97 * euler, 1.03 * euler);
            Assert.Equal(r.Displacement.Length, r.BucklingShape.Length);
        }

        [Fact]
        public void TheFactorScalesWithTheLoadAndAPulledBarDoesNotBuckle()
        {
            var model = Bar(20);
            model.FixNodes(p => p.X < 1e-6);
            var one = model.Buckling(EndLoad(model, -1), model.Fixed, 1);
            var two = model.Buckling(EndLoad(model, -2), model.Fixed, 1);
            Assert.InRange(two.Factors[0], 0.5 * one.Factors[0] * (1 - 1e-6), 0.5 * one.Factors[0] * (1 + 1e-6));
            var pulled = model.Buckling(EndLoad(model, 1), model.Fixed, 2);
            Assert.Empty(pulled.Factors);
        }
    }
}
