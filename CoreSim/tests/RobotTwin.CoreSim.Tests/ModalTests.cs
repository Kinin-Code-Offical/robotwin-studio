using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Analysis.Jobs;
using RobotTwin.CoreSim.Analysis.Numerics;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[modal] Natural frequencies by FEM (consistent mass, shift-invert subspace iteration) against beam theory.</summary>
    public class ModalTests
    {
        private readonly ITestOutputHelper _out;

        public ModalTests(ITestOutputHelper output) => _out = output;

        private static double Factorial(int k) => k <= 1 ? 1 : k * Factorial(k - 1);

        [Fact]
        public void TheMassRuleIntegratesEveryPolynomialUpToDegreeFive()
        {
            var rule = ElasticModel.MassRule;
            Assert.Equal(14, rule.Count);
            Assert.Equal(1.0 / 6, rule.Sum(r => r.W), 12);
            for (int a = 0; a <= 5; a++)
            for (int b = 0; a + b <= 5; b++)
            for (int c = 0; a + b + c <= 5; c++)
            {
                double exact = Factorial(a) * Factorial(b) * Factorial(c) / Factorial(a + b + c + 3);
                double q = rule.Sum(r => r.W * Math.Pow(r.L[1], a) * Math.Pow(r.L[2], b) * Math.Pow(r.L[3], c));
                Assert.True(Math.Abs(q - exact) < 1e-12, $"x^{a} y^{b} z^{c}: {q} vs {exact}");
            }
        }

        private static ElasticModel Bar(int nx = 40)
        {
            var mesh = TetMesh.Box(new Vec3(0, 0, 0), new Vec3(0.2, 0.01, 0.01), nx, 2, 2, 2);
            return new ElasticModel(mesh, StructuralMaterial.For("ÇELİK")) { Tolerance = 1e-10 };
        }

        /// <summary>Euler–Bernoulli: f = (βL)² / (2π L²) · √(EI / ρA) for a 200 × 10 × 10 mm steel bar.</summary>
        private static double Beam(StructuralMaterial m, double betaL)
        {
            double L = 0.2, h = 0.01, i = h * h * h * h / 12, area = h * h;
            return betaL * betaL / (2 * Math.PI * L * L) * Math.Sqrt(m.E * i / (m.Density * area));
        }

        [Fact]
        public void ACantileverRingsAtItsBeamTheoryFrequencies()
        {
            var model = Bar();
            var mass = model.AssembleMass();
            double total = 0;
            for (int r = 0; r < mass.Size; r += 3)
                for (int k = mass.RowStart[r]; k < mass.RowStart[r + 1]; k++) total += mass.Values[k];
            Assert.Equal(model.Material.Density * 0.2 * 0.01 * 0.01, total, 9);   // the consistent mass sums to ρV

            model.FixNodes(p => p.X < 1e-6);
            var modes = model.NaturalFrequencies(4, model.Fixed);
            double f1 = Beam(model.Material, 1.875104069), f2 = Beam(model.Material, 4.694091133);
            _out.WriteLine($"cantilever: {string.Join(", ", modes.Frequencies.Select(f => f.ToString("0.0")))} Hz (beam theory {f1:0.0}, {f2:0.0}); {modes.Iterations} rounds, converged {modes.Converged}");
            Assert.True(modes.Converged);
            Assert.Equal(0, modes.RigidModes);
            // the square section bends alike both ways: the first two modes are a pair
            Assert.InRange(modes.Frequencies[0], 0.98 * f1, 1.02 * f1);
            Assert.InRange(modes.Frequencies[1], 0.98 * f1, 1.02 * f1);
            Assert.InRange(modes.Frequencies[2], 0.96 * f2, 1.02 * f2);   // shear and rotary inertia lower it a little
            ValidationRecord.Row("fem.modal-1", f1, modes.Frequencies[0], "Hz", 1);   // [d21-1b]
            ValidationRecord.Row("fem.modal-2", f2, modes.Frequencies[2], "Hz", 1, 1);
        }

        /// <summary>The stress study's option: a static part's natural frequencies, where it stands on its lowest face, in its notes.</summary>
        [Fact]
        public void TheStressStudyListsAPartsNaturalFrequencies()
        {
            var part = new PartGeometry
            {
                ObjectId = "O1", Name = "kiriş", Solid = new BoxSolid(new Vec3(-0.05, -0.01, -0.005), new Vec3(0.05, 0.01, 0.005)), MaterialName = "ALÜMİNYUM",
                IsStatic = true, Size = new Vec3(0.1, 0.02, 0.01), Shape = "box", Mass = 0.054
            };
            var load = new LoadSample { Time = 0, Gravity = new Vec3(0, 0, -9.81) };
            var settings = new AnalysisSettings { StressModal = true, StressElementSize = 0.004 };
            var result = StressJob.Run(part, settings, new[] { load }, default);
            _out.WriteLine(string.Join(Environment.NewLine, result.Notes));
            Assert.NotNull(result.Modal);
            Assert.Equal(6, result.Modal!.Frequencies.Count);
            Assert.True(result.Modal.Frequencies.Zip(result.Modal.Frequencies.Skip(1), (a, b) => a <= b * 1.000001).All(x => x), "lowest first");
            Assert.Contains(result.Notes, n => n.StartsWith("Doğal frekanslar (mesnetli):"));
        }

        /// <summary>
        /// [ince-kip] A slender free bar, which the automatic method solves as a beam: asked for its natural frequencies it is solved on its
        /// mesh, and the lowest is the free bar's (βL = 4.730). They were left out without a word.
        /// </summary>
        [Fact]
        public void ASlenderBarHasItsNaturalFrequenciesToo()
        {
            var part = new PartGeometry
            {
                ObjectId = "O1", Name = "çubuk", Solid = new BoxSolid(new Vec3(-0.1, -0.01, -0.005), new Vec3(0.1, 0.01, 0.005)), MaterialName = "ALÜMİNYUM",
                Size = new Vec3(0.2, 0.02, 0.01), Shape = "box", Mass = 0.108
            };
            var load = new LoadSample { Time = 0, Gravity = new Vec3(0, 0, -9.81) };
            var result = StressJob.Run(part, new AnalysisSettings { StressModal = true, StressElementSize = 0.005 }, new[] { load }, default);
            var mat = StructuralMaterial.For("ALÜMİNYUM");
            double beam = 4.730041 * 4.730041 / (2 * Math.PI) * Math.Sqrt(mat.E * 0.01 * 0.01 / 12 / (mat.Density * Math.Pow(0.2, 4)));
            _out.WriteLine($"{result.Method}: {string.Join(", ", result.Modal!.Frequencies.Select(f => f.ToString("0.0")))} Hz, beam theory {beam:0.0}");
            Assert.InRange(result.Modal.Frequencies[0], 0.98 * beam, 1.01 * beam);
            Assert.Equal("beam", StressJob.Run(part, new AnalysisSettings(), new[] { load }, default).Method);
            var asked = StressJob.Run(part, new AnalysisSettings { StressModal = true, StressMethod = "beam" }, new[] { load }, default);
            Assert.Null(asked.Modal);
            Assert.Contains("Doğal frekanslar kiriş yöntemiyle hesaplanmaz.", asked.Notes);
        }

        /// <summary>[modal] [fatigue] A saved render keeps a part's modes and fatigue: reopened, the mode view and the numbers are there.</summary>
        [Fact]
        public void ASavedRenderKeepsTheModesAndTheFatigue()
        {
            var r = new AnalysisResult();
            var st = new StressResult { ObjectId = "O1", Name = "kiriş", Method = "tet", Material = "ÇELİK", Order = 2 };
            st.Frames.Add(new StressFrame { Time = 0, VonMises = new float[] { 1, 2 }, Displacement = new float[6] });
            st.Notes.Add("not");
            st.Fatigue = new FatigueResult { Damage = 1e-6, WorstNode = 1, LifeSeconds = 3.9e6, PeakAmplitude = 2e8, Cycles = 19.5 };
            st.Modal = new ModalResult { RigidModes = 6, Iterations = 4, Converged = true };
            st.Modal.Frequencies.Add(1285.8);
            st.Modal.Shapes.Add(new float[] { 0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f });
            r.Stress.Add(st);
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rw-modal-" + Guid.NewGuid().ToString("N") + ".rwanalysis");
            try
            {
                r.Save(path);
                var back = AnalysisResult.Load(path).Stress.Single();
                Assert.Equal(19.5, back.Fatigue!.Cycles);
                Assert.Equal(1e-6, back.Fatigue.Damage);
                Assert.Equal(1285.8, back.Modal!.Frequencies.Single());
                Assert.Equal(6, back.Modal.RigidModes);
                Assert.Equal(0.6f, back.Modal.Shapes.Single()[5]);
                Assert.Equal("not", back.Notes.Single());
            }
            finally
            {
                System.IO.File.Delete(path);
            }
        }

        [Fact]
        public void AFreeBarLeavesOutItsRigidModes()
        {
            var model = Bar();
            var modes = model.NaturalFrequencies(2, free: true);
            double f1 = Beam(model.Material, 4.730040745);
            _out.WriteLine($"free-free: {string.Join(", ", modes.Frequencies.Select(f => f.ToString("0.0")))} Hz (beam theory {f1:0.0}); rigid {modes.RigidModes}, {modes.Iterations} rounds");
            Assert.Equal(6, modes.RigidModes);
            ValidationRecord.Row("fem.modal-free", f1, modes.Frequencies[0], "Hz", 1, 1);   // [d21-1b]
            Assert.InRange(modes.Frequencies[0], 0.97 * f1, 1.02 * f1);
            Assert.InRange(modes.Frequencies[1], 0.97 * f1, 1.02 * f1);
        }

        /// <summary>
        /// [kip-saglam] Many modes of a free part: its motions as a whole grew a million times faster than the rest each round, the
        /// vectors became one another and every frequency came out as 0 Hz.
        /// </summary>
        [Fact]
        public void AFreeBarsThirtyModesAreFoundUpToItsRingingAlong()
        {
            var model = Bar(12);
            var modes = model.NaturalFrequencies(30, free: true);
            double f1 = Beam(model.Material, 4.730040745), along = Math.Sqrt(model.Material.E / model.Material.Density) / (2 * 0.2);
            _out.WriteLine($"{string.Join(", ", modes.Frequencies.Select(f => f.ToString("0")))} Hz (bending {f1:0}, along {along:0}); {modes.Iterations} rounds");
            Assert.True(modes.Converged);
            Assert.Equal(30, modes.Frequencies.Count);
            Assert.InRange(modes.Frequencies[0], 0.97 * f1, 1.02 * f1);
            Assert.InRange(modes.Frequencies.Min(f => Math.Abs(f - along)) / along, 0, 0.01);
            Assert.True(modes.Frequencies.Zip(modes.Frequencies.Skip(1), (a, b) => a <= b * 1.000001).All(x => x), "lowest first");
        }

        /// <summary>
        /// [kip-hiz] A free steel ball rings first in twisting halves against each other: ω = 2.501·√(G/ρ)/a, whatever Poisson's ratio is, five times over
        /// (Lamb). Its stiffness is too wide for a band: cut across its middle over and over it factors all the same, and given no room for that its modes
        /// come by the iterative solver.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AFreeSteelBallRingsAtLambsTwistingMode(bool factored)
        {
            const double a = 0.01;
            var mesh = TetMesh.FromSolid(new SphereSolid(Vec3.Zero, a), a / 8, 2);
            var model = new ElasticModel(mesh, StructuralMaterial.For("ÇELİK"));
            model.Assemble();
            Assert.Null(SkylineCholesky.TryFactor(model.Stiffness!, model.ThreeTwoOne()));
            if (!factored) model.MostFactor = 1;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var modes = model.NaturalFrequencies(6, free: true, settle: 1e-4);
            double f = 2.501 / (2 * Math.PI * a) * Math.Sqrt(model.Material.ShearModulus / model.Material.Density);
            _out.WriteLine($"{mesh.Nodes.Count} nodes: {string.Join(", ", modes.Frequencies.Select(x => (x / 1000).ToString("0.00")))} kHz (Lamb {f / 1000:0.00}); {modes.Iterations} rounds, {watch.Elapsed.TotalSeconds:0.0} s");
            Assert.True(modes.Converged);
            for (int i = 0; i < 5; i++) Assert.InRange(modes.Frequencies[i] / f, 0.99, 1.02);
            Assert.True(modes.Frequencies[5] > 1.03 * modes.Frequencies[4]);
            if (factored) ValidationRecord.Row("fem.modal-ball", f / 1000, modes.Frequencies[0] / 1000, "kHz", 2);
        }

        /// <summary>[kip-hiz] A search asked for more modes goes on from those it has: the same ones come out, in no more rounds.</summary>
        [Fact]
        public void MoreModesAreFoundFromTheOnesBefore()
        {
            var model = Bar(12);
            var few = model.NaturalFrequencies(8, free: true);
            var afresh = model.NaturalFrequencies(20, free: true);
            var on = model.NaturalFrequencies(20, free: true, near: few);
            _out.WriteLine($"{afresh.Iterations} rounds afresh, {on.Iterations} from eight");
            Assert.True(on.Converged);
            Assert.True(on.Iterations <= afresh.Iterations);
            for (int i = 0; i < 20; i++) Assert.InRange(on.Frequencies[i] / afresh.Frequencies[i], 1 - 1e-5, 1 + 1e-5);
        }

        /// <summary>[kip-hiz] Right sides that go through the factor together come out as each does alone, whatever is left over in the last group.</summary>
        [Fact]
        public void ManyRightSidesSolvedTogetherAreEachSolvedAlone()
        {
            var model = Bar(10);
            model.FixNodes(p => p.X < 1e-6);
            model.Assemble();
            var factor = SkylineCholesky.TryFactor(model.Stiffness!, model.Fixed)!;
            int n = model.DofCount;
            var rng = new Random(3);
            var b = Enumerable.Range(0, 11).Select(_ => Enumerable.Range(0, n).Select(_ => rng.NextDouble() - 0.5).ToArray()).ToArray();
            var x = b.Select(_ => new double[n]).ToArray();
            factor.Solve(b, x);
            for (int r = 0; r < b.Length; r++)
            {
                var alone = new double[n];
                factor.Solve(b[r], alone);
                double size = alone.Max(Math.Abs), off = alone.Zip(x[r], (u, v) => Math.Abs(u - v)).Max();
                Assert.True(off < 1e-9 * size, $"{r}: {off / size:G3}");
            }
        }

        /// <summary>[kip-hiz] Vectors made orthonormal in the mass all at once: their products with it are one and nothing; two that are the same are told.</summary>
        [Fact]
        public void VectorsAreMadeOrthonormalInTheMassTogether()
        {
            var model = Bar(8);
            var mass = model.AssembleMass();
            int n = model.DofCount;
            var rng = new Random(5);
            var v = Enumerable.Range(0, 9).Select(_ => Enumerable.Range(0, n).Select(_ => rng.NextDouble() - 0.5).ToArray()).ToArray();
            for (int i = 0; i < n; i++) v[4][i] = v[3][i] + 1e-3 * v[4][i];   // nearly the one before it
            double[][] Times() => v.Select(x =>
            {
                var y = new double[n];
                mass.Multiply(x, y);
                return y;
            }).ToArray();
            var none = new System.Collections.Generic.List<(double[], double[])>();
            Assert.True(Columns.Orthonormal(v, Times(), none));
            var g = Columns.Gram(v, Times());
            for (int i = 0; i < 9; i++)
                for (int j = 0; j < 9; j++) Assert.InRange(g[i * 9 + j], (i == j ? 1 : 0) - 1e-10, (i == j ? 1 : 0) + 1e-10);
            v[7] = (double[])v[2].Clone();
            Assert.False(Columns.Orthonormal(v, Times(), none));
        }
    }
}
