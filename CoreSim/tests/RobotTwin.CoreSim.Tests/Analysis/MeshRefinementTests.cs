using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [fem-ag-iyilestirme] Cutting the mesh finer where the error is, a region chosen by hand, a symmetry plane and an
    /// elastic support: the plate with a hole's Kt converges on Peterson's as the estimated error falls, a quarter
    /// model with a symmetry plane reads as the whole, a block on a foundation settles by p/k + p·H/E.
    /// </summary>
    public class MeshRefinementTests
    {
        private static readonly StructuralMaterial Steel = StructuralMaterial.For("ÇELİK");
        private readonly ITestOutputHelper _out;

        public MeshRefinementTests(ITestOutputHelper output) => _out = output;

        private const double A = 0.005, HalfW = 0.025, HalfL = 0.04, T = 0.001, S0 = 1e6;

        private static double Peterson
        {
            get
            {
                double dw = 2 * A / (2 * HalfW);
                return (3.0 - 3.14 * dw + 3.667 * dw * dw - 1.527 * dw * dw * dw) / (1 - dw);
            }
        }

        private static Solid Quarter => Solid.Box(new Vec3(0, 0, 0), new Vec3(HalfW, HalfL, T)).Minus(Solid.CylinderAt(Vec3.Zero, A, 1));

        /// <summary>The quarter plate in tension along y, its symmetry planes held: its solution and Kt at the hole's edge.</summary>
        private static (ElasticModel Model, FemSolution Solution, double Kt) SolveQuarter(TetMesh mesh)
        {
            var model = new ElasticModel(mesh, Steel) { Tolerance = 1e-10 };
            model.Symmetry(x => x.X < 1e-9, Vec3.UnitX);
            model.Symmetry(x => x.Y < 1e-9, Vec3.UnitY);
            model.Symmetry(x => x.Z < 1e-9, Vec3.UnitZ);
            model.Assemble();
            var f = new double[model.DofCount];
            model.AddTraction(f, c => c.Y > HalfL - 1e-9, new Vec3(0, S0, 0));
            var sol = model.Solve(f, model.Fixed);
            return (model, sol, Peak(mesh, sol, 0) / S0);
        }

        private static double Peak(TetMesh mesh, FemSolution sol, double atY)
        {
            double peak = 0;
            for (int n = 0; n < mesh.Nodes.Count; n++)
            {
                var x = mesh.Nodes[n];
                if (Math.Abs(x.Y - atY) < 1e-6 && x.X > 0) peak = Math.Max(peak, sol.Stress[n * 6 + 1]);   // the net section: its peak is at the hole's edge
            }

            return peak;
        }

        [Fact]
        public void TheErrorEstimateLeadsTheMeshToPetersonsKt()
        {
            var rounds = AdaptiveFem.Run(Quarter, 0.003, m => { var (model, sol, _) = SolveQuarter(m); return (model, sol); }, target: 0.005, rounds: 4);
            double first = double.NaN, last = double.NaN, lastError = double.MaxValue;
            var kts = new System.Collections.Generic.List<double>();
            foreach (var r in rounds)
            {
                double kt = Peak(r.Mesh, r.Solution, 0) / S0;
                _out.WriteLine($"{r.Mesh.Elements.Count} elements, finest {r.Mesh.MinElementSize * 1000:F2} mm: estimated error {r.Error.Relative * 100:F2} %, Kt {kt:F3} (Peterson {Peterson:F3}, {(kt / Peterson - 1) * 100:+0.0;-0.0} %)");
                if (double.IsNaN(first)) first = kt;
                last = kt;
                kts.Add(kt);
                Assert.True(r.Error.Relative <= lastError * 1.02, "the estimated error falls round by round");
                lastError = r.Error.Relative;
            }

            ValidationRecord.Cells("fem.adaptive-kt", new ValidationRecord.Cell(Peterson, "0.000"), ValidationRecord.Nums("0.000", "", " → ", kts.ToArray()),
                new ValidationRecord.Cell(last - Peterson, "+0.000"), new ValidationRecord.Cell((last - Peterson) / Peterson * 100, "+0.0", "", true));
            Assert.True(rounds.Count >= 2);
            Assert.True(Math.Abs(last - Peterson) < Math.Abs(first - Peterson), "the cut mesh reads nearer Peterson's");
            Assert.InRange(last / Peterson, 0.97, 1.03);
        }

        [Fact]
        public void ARegionChosenByHandIsMeshedFiner()
        {
            var coarse = TetMesh.FromSolid(Quarter, 0.003, 2, 400000, null);
            var fine = TetMesh.FromSolid(Quarter, 0.003, 2, 400000, new[] { new RefineRegion(new Vec3(0, 0, -1), new Vec3(0.008, 0.008, 1), 0.0005) });
            double ktCoarse = SolveQuarter(coarse).Kt, ktFine = SolveQuarter(fine).Kt;
            _out.WriteLine($"{coarse.Elements.Count} → {fine.Elements.Count} elements; finest {coarse.MinElementSize * 1000:F2} → {fine.MinElementSize * 1000:F2} mm; Kt {ktCoarse:F3} → {ktFine:F3} (Peterson {Peterson:F3})");
            Assert.True(fine.MinElementSize <= 0.0005 + 1e-9);
            Assert.InRange(ktFine / Peterson, 0.97, 1.03);
        }

        [Fact]
        public void AHalfWithASymmetryPlaneReadsAsTheWhole()
        {
            // a 40 × 20 × 4 mm steel plate on a 10¹⁰ N/m³ support, 1 MPa on a 10 × 6 mm patch in the middle of its top
            const double L = 0.04, W = 0.02, H = 0.004, p = 1e6;
            (double Sag, double Peak) Solve(bool half)
            {
                var mesh = TetMesh.Box(new Vec3(-L / 2, half ? 0 : -W / 2, 0), new Vec3(L / 2, W / 2, H), 20, half ? 5 : 10, 4);
                var model = new ElasticModel(mesh, Steel);
                if (half) model.Symmetry(x => x.Y < 1e-9, Vec3.UnitY);
                model.Assemble();
                model.AddSupport(x => x.Z < 1e-9, 1e10);
                var f = new double[model.DofCount];
                model.AddPressure(f, x => x.Z > H - 1e-9 && Math.Abs(x.X) < 0.005 && Math.Abs(x.Y) < 0.003, p);
                var sol = model.Solve(f, model.Fixed);
                return (sol.Displacement[3 * model.NearestNode(new Vec3(0, 0, H)) + 2], sol.MaxVonMises);
            }

            var whole = Solve(false);
            var halfModel = Solve(true);
            _out.WriteLine($"sag whole {whole.Sag * 1e6:F4} µm, half {halfModel.Sag * 1e6:F4} µm; von Mises {whole.Peak / 1e6:F3} / {halfModel.Peak / 1e6:F3} MPa");
            ValidationRecord.Row("fem.symmetry", whole.Sag * 1e6, halfModel.Sag * 1e6, "µm", 4, 2);
            Assert.InRange(halfModel.Sag / whole.Sag, 0.995, 1.005);
            Assert.InRange(halfModel.Peak / whole.Peak, 0.98, 1.02);
        }

        [Fact]
        public void ABlockOnAnElasticSupportSettlesByPOverKPlusItsOwnSquash()
        {
            // a 20 × 20 × 10 mm steel block on a 10⁹ N/m³ pad, 1 MPa on its top
            const double side = 0.02, height = 0.01, p = 1e6, k = 1e9;
            var mesh = TetMesh.Box(new Vec3(-side / 2, -side / 2, 0), new Vec3(side / 2, side / 2, height), 4, 4, 2);
            var model = new ElasticModel(mesh, Steel);
            model.Assemble();
            model.AddSupport(x => x.Z < 1e-9, k);
            var f = new double[model.DofCount];
            var total = model.AddPressure(f, x => x.Z > height - 1e-9, p);
            var sol = model.Solve(f, model.Fixed);
            double top = sol.Displacement[3 * model.NearestNode(new Vec3(0, 0, height)) + 2];
            double theory = -(p / k + p * height / Steel.E);
            _out.WriteLine($"pressure's force {total} N (p·A {p * side * side} N); top {top * 1e6:F3} µm, p/k + p·H/E {theory * 1e6:F3} µm");
            ValidationRecord.Row("fem.support", theory * 1e6, top * 1e6, "µm", 3, 2);
            Assert.InRange(total.Z / (-p * side * side), 0.9999, 1.0001);
            Assert.InRange(top / theory, 0.99, 1.01);
        }

        [Fact]
        public void ABoltCarriesItsPreloadAndItsShareOfAPull()
        {
            // a 4 × 4 mm steel core (the bolt) bonded in a 12 × 12 mm sleeve (what it clamps), 40 mm long, tightened to 2 kN
            const double half = 0.006, core = 0.002, len = 0.04, preload = 2000;
            var mesh = TetMesh.Box(new Vec3(-half, -half, 0), new Vec3(half, half, len), 6, 6, 20);
            var model = new ElasticModel(mesh, Steel);
            bool InCore(Vec3 x) => Math.Abs(x.X) < core && Math.Abs(x.Y) < core;
            var bolt = model.AddBolt(InCore, Vec3.UnitZ, preload);
            var held = model.ThreeTwoOne();
            model.TightenBolts(held);
            var f0 = new double[model.DofCount];
            model.AddInitialStrainLoads(f0);
            var tight = model.Solve(f0, held);
            double ab = 4 * core * core, am = 4 * half * half - ab;
            // plane sections: the core's shrink ε0 is shared out by the two areas, F = E·|ε0|·Ab·Am/(Ab + Am)
            double strain = -preload * (ab + am) / (Steel.E * ab * am);
            double boltNow = model.BoltForce(tight, bolt);
            _out.WriteLine($"bolt {boltNow:F1} N, its strain {bolt.Strain * 1e6:F1} µε (plane sections {strain * 1e6:F1} µε)");
            Assert.InRange(boltNow / preload, 0.999, 1.001);
            Assert.InRange(bolt.Strain / strain, 0.95, 1.05);

            // pulled apart by 1 kN over its ends: the bolt takes P·Ab/(Ab + Am) of it (the joint diagram, equal stiffness per area)
            const double pull = 1000;
            var f = new double[model.DofCount];
            model.AddInitialStrainLoads(f);
            model.AddTraction(f, x => x.Z > len - 1e-9, new Vec3(0, 0, pull / (4 * half * half)));
            model.AddTraction(f, x => x.Z < 1e-9, new Vec3(0, 0, -pull / (4 * half * half)));
            var loaded = model.Solve(f, held);
            double share = model.BoltForce(loaded, bolt) - preload, theory = pull * ab / (ab + am);
            _out.WriteLine($"pulled by {pull} N: the bolt takes {share:F1} N, Ab/(Ab + Am)·P {theory:F1} N");
            ValidationRecord.Row("fem.bolt", theory, share, "N", 1, 2);
            Assert.InRange(share / theory, 0.95, 1.05);
        }
    }
}
