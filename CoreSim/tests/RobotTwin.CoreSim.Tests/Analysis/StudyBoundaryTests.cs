using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [fem-sinir-kosullari] The boundary conditions picked on faces: rollers that hold one axis each (a pulled bar is in pure
    /// tension), an elastic support (a block sinks by F/(k·A)) and faces held at temperatures (the temperature runs straight
    /// between two held ends; a bar on rollers warmed evenly grows freely; held at both ends and warmed, it carries −E·α·ΔT).
    /// </summary>
    public class StudyBoundaryTests
    {
        private readonly ITestOutputHelper _out;

        public StudyBoundaryTests(ITestOutputHelper output) => _out = output;

        /// <summary>The face of a part whose normal is closest to <paramref name="n"/>.</summary>
        private static int Face(PolyMesh part, Vec3 n) => Enumerable.Range(0, part.Faces.Count).OrderByDescending(f => part.FaceNormal(f).Dot(n)).First();

        /// <summary>A 100 × 10 × 10 mm bar held by rollers: its −X end along X, its −Y side along Y, its −Z side along Z.</summary>
        private static (PolyMesh Bar, PartStudy Study) RollerBar()
        {
            var bar = PrimitiveBuilder.Box(100, 10, 10);
            var study = new PartStudy { Material = "ÇELİK", ElementSize = 2.5 };
            study.Fixtures.Add(new StudyFixture { Faces = { Face(bar, -Vec3.UnitX) }, Y = false, Z = false });
            study.Fixtures.Add(new StudyFixture { Faces = { Face(bar, -Vec3.UnitY) }, X = false, Z = false });
            study.Fixtures.Add(new StudyFixture { Faces = { Face(bar, -Vec3.UnitZ) }, X = false, Y = false });
            return (bar, study);
        }

        /// <summary>The von Mises stress over the bar's middle fifth (its ends are where the loads and holds sit).</summary>
        private static (double Min, double Max) Middle(PartStudyResult r)
        {
            double lo = r.Nodes.Min(p => p.X), hi = r.Nodes.Max(p => p.X), mid = (lo + hi) / 2, half = (hi - lo) / 10;
            var vm = Enumerable.Range(0, r.Nodes.Length).Where(i => Math.Abs(r.Nodes[i].X - mid) <= half).Select(i => r.VonMises[i]).ToList();
            return (vm.Min(), vm.Max());
        }

        [Fact]
        public void RollersLeaveAPulledBarInPureTension()
        {
            var (bar, study) = RollerBar();
            study.Loads.Add(new StudyLoad { Faces = { Face(bar, Vec3.UnitX) }, Kind = StudyLoad.Pressure, Magnitude = -10e6 });   // a pull of 10 MPa
            Assert.True(PartStudyRunner.Check(bar, study).Ready);
            var r = PartStudyRunner.Run(bar, study);
            var (min, max) = Middle(r);
            var steel = StructuralMaterial.For("ÇELİK");
            double stretch = 10e6 / steel.E * 0.1;
            _out.WriteLine($"middle σ {min / 1e6:F3}–{max / 1e6:F3} MPa (10 MPa); the end moved {r.MaxDisplacement * 1e6:F3} µm (σL/E {stretch * 1e6:F3} µm, with the sides' Poisson shrink)");
            Assert.InRange(min, 9.9e6, 10.1e6);
            Assert.InRange(max, 9.9e6, 10.1e6);
            Assert.InRange(r.MaxDisplacement, stretch, stretch * 1.05);
            Assert.Contains(r.Assumptions, a => a.Contains("Kayar"));
        }

        /// <summary>[fem-yer-degistirme] A bar whose end is taken 0.05 mm along it: E·δ/L in it, and E·A·δ/L at both its ends, with no load given.</summary>
        [Fact]
        public void ABarsEndTakenSomewhereStretchesItByItsStiffness()
        {
            var (bar, study) = RollerBar();
            study.Fixtures.Add(new StudyFixture { Faces = { Face(bar, Vec3.UnitX) }, Y = false, Z = false, MoveX = 0.05 });
            Assert.True(PartStudyRunner.Check(bar, study).Ready, string.Join("; ", PartStudyRunner.Check(bar, study).Errors));
            var r = PartStudyRunner.Run(bar, study);
            double stress = StructuralMaterial.For("ÇELİK").E * 0.05e-3 / 0.1, force = stress * 1e-4;
            _out.WriteLine($"σ {r.VonMises.Min() / 1e6:F3}–{r.MaxVonMises / 1e6:F3} MPa (E·δ/L {stress / 1e6:F3}); its ends take {r.Holds[0].X:F1} and {r.Holds[3].X:F1} N (E·A·δ/L {force:F1})");
            ValidationRecord.Row("fem.moved-bar", force, r.Holds[3].X, "N", 1);
            Assert.InRange(r.VonMises.Min(), 0.999 * stress, 1.001 * stress);
            Assert.InRange(r.MaxVonMises, 0.999 * stress, 1.001 * stress);
            Assert.InRange(r.Holds[3].X, 0.999 * force, 1.001 * force);
            Assert.InRange(r.Holds[0].X, -1.001 * force, -0.999 * force);
            Assert.InRange(r.MaxDisplacement, 0.05e-3, 0.0502e-3);

            // twice as far, twice the stress; a swinging study has no such face
            study.Fixtures[3].MoveX = 0.1;
            Assert.InRange(PartStudyRunner.Run(bar, study.Clone()).MaxVonMises / r.MaxVonMises, 1.999, 2.001);
            study.Kind = PartStudy.Frequency;
            Assert.False(PartStudyRunner.Check(bar, study).Ready);
        }

        /// <summary>[ag-denetimi] A mesh check that was made says how far the stress may be off, also where three meshes' differences do not shrink in order (as this bar's).</summary>
        [Theory]
        [InlineData(2.5)]
        [InlineData(3)]
        [InlineData(4)]
        public void AMeshCheckAlwaysGivesItsUncertainty(double size)
        {
            var bar = PrimitiveBuilder.Box(100, 10, 10);
            var study = new PartStudy { Material = "ÇELİK", ElementSize = size, MeshCheck = true };
            study.Fixtures.Add(new StudyFixture { Faces = { Face(bar, -Vec3.UnitX) } });
            study.Loads.Add(new StudyLoad { Faces = { Face(bar, Vec3.UnitX) }, Magnitude = 100 });
            var r = PartStudyRunner.Run(bar, study);
            _out.WriteLine($"{size} mm: 98 % stress {r.P98 / 1e6:F2} MPa, uncertainty {r.MeshGci:P1}");
            Assert.InRange(r.MeshGci, 0, 0.5);
        }

        /// <summary>[fem-yer-degistirme] Held along another axis, a fixture takes the faces as far along that one; added to one, the first keeps its own.</summary>
        [Fact]
        public void ADisplacementGoesWithItsAxis()
        {
            var f = new StudyFixture { X = false, Y = false, MoveZ = -1, Displaces = true };
            f.Hold(true, false, false);
            Assert.Equal((-1.0, 0.0, 0.0), (f.MoveX, f.MoveY, f.MoveZ));
            f.Hold(true, true, false);
            Assert.Equal((-1.0, 0.0, 0.0), (f.MoveX, f.MoveY, f.MoveZ));
            f.Hold(false, true, true);
            Assert.Equal((0.0, -1.0, 0.0), (f.MoveX, f.MoveY, f.MoveZ));
            f.MoveY = 0;
            Assert.False(f.Moves);
            Assert.True(new PartStudy { Fixtures = { f } }.Clone().Fixtures[0].Displaces);
            var plain = new StudyFixture();
            plain.Hold(false, false, true);
            Assert.False(plain.Moves);
        }

        /// <summary>[fem-yer-degistirme] A cantilever pushed down 0.2 mm at its end face: the force is what gives a load there that deflection, F = δ/(L³/3EI + L/κGA).</summary>
        [Fact]
        public void ACantileversTipPushedDownTakesBeamTheorysForce()
        {
            var bar = PrimitiveBuilder.Box(100, 10, 10);
            var study = new PartStudy { Material = "ÇELİK", ElementSize = 2.5 };
            study.Fixtures.Add(new StudyFixture { Faces = { Face(bar, -Vec3.UnitX) } });
            study.Fixtures.Add(new StudyFixture { Faces = { Face(bar, Vec3.UnitX) }, X = false, Y = false, MoveZ = -0.2 });
            var r = PartStudyRunner.Run(bar, study);
            var steel = StructuralMaterial.For("ÇELİK");
            double i = 0.01 * 1e-6 / 12, force = 0.2e-3 / (1e-3 / (3 * steel.E * i) + 0.1 / (5.0 / 6 * steel.ShearModulus * 1e-4));
            _out.WriteLine($"{-r.Holds[1].Z:F1} N pushes it down 0.2 mm (beam theory {force:F1}); its root takes {r.Holds[0].Z:F1} N");
            ValidationRecord.Row("fem.moved-tip", force, -r.Holds[1].Z, "N", 1);
            Assert.InRange(-r.Holds[1].Z / force, 0.98, 1.02);
            Assert.Equal(-r.Holds[1].Z, r.Holds[0].Z, 3);
            Assert.Equal(-r.Holds[1].Z, Assert.Single(r.Displaced).Newtons, 6);
            Assert.StartsWith("Z -0", r.Displaced[0].Ways);
            Assert.Contains("T10", r.Notes[0]);
        }

        [Fact]
        public void ABlockOnAnElasticSupportSinksByTheLoadOverItsModulus()
        {
            // 20 × 20 × 10 mm of steel on a pad of 1 N/mm³ (every way), 400 N on its top: it sinks F/(k·A) = 1 mm, itself hardly squeezed
            var block = PrimitiveBuilder.Box(20, 20, 10);
            var study = new PartStudy { Material = "ÇELİK", ElementSize = 2.5 };
            study.Supports.Add(new StudySupport { Faces = { Face(block, -Vec3.UnitZ) }, Stiffness = 1 });
            study.Loads.Add(new StudyLoad { Faces = { Face(block, Vec3.UnitZ) }, Kind = StudyLoad.Force, Magnitude = 400, Z = -1 });
            Assert.True(PartStudyRunner.Check(block, study).Ready, string.Join("; ", PartStudyRunner.Check(block, study).Errors));
            var r = PartStudyRunner.Run(block, study);
            double sink = -Enumerable.Range(0, r.Nodes.Length).Average(i => r.Displacement[3 * i + 2]);
            _out.WriteLine($"sank {sink * 1e3:F4} mm on average, at most {r.MaxDisplacement * 1e3:F4} mm (F/(k·A) 1 mm)");
            Assert.InRange(sink, 0.99e-3, 1.01e-3);
            Assert.Equal(0, r.FixedNodes);

            // the same pad along X only holds nothing up: the pre-check says the part is free
            study.Supports[0].Axis = "x";
            Assert.False(PartStudyRunner.Check(block, study).Ready);
        }

        [Fact]
        public void TheTemperatureRunsStraightBetweenTwoHeldEnds()
        {
            // copper (its conductivity does not change with temperature), its ends at 20 and 120 °C, its sides insulated
            var (bar, study) = RollerBar();
            study.Material = "BAKIR";
            study.Temperatures.Add(new StudyTemperature { Faces = { Face(bar, -Vec3.UnitX) }, Celsius = 20 });
            study.Temperatures.Add(new StudyTemperature { Faces = { Face(bar, Vec3.UnitX) }, Celsius = 120 });
            Assert.True(PartStudyRunner.Check(bar, study).Ready, string.Join("; ", PartStudyRunner.Check(bar, study).Errors));
            var r = PartStudyRunner.Run(bar, study);
            double lo = r.Nodes.Min(p => p.X), hi = r.Nodes.Max(p => p.X), worst = 0;
            for (int i = 0; i < r.Nodes.Length; i++) worst = Math.Max(worst, Math.Abs(r.Temperature[i] - (20 + 100 * (r.Nodes[i].X - lo) / (hi - lo))));
            _out.WriteLine($"the temperature {worst * 1000:F3} mK at most off the straight line");
            Assert.True(worst < 0.01, $"{worst:F4} K off");
        }

        [Fact]
        public void ABarOnRollersWarmedEvenlyGrowsFreely()
        {
            // the rollers hold three faces flat, as an even expansion keeps them: the bar grows α·ΔT·L and carries nothing
            var (bar, study) = RollerBar();
            study.Material = "BAKIR";
            var ends = new[] { Face(bar, -Vec3.UnitX), Face(bar, Vec3.UnitX) };
            study.Temperatures.Add(new StudyTemperature { Faces = ends.ToList(), Celsius = 70 });
            var r = PartStudyRunner.Run(bar, study);
            var copper = StructuralMaterial.For("BAKIR");
            int end = Enumerable.Range(0, r.Nodes.Length).OrderByDescending(i => r.Nodes[i].X).First();
            double grow = copper.FreeStrain(20, 70) * 0.1, scale = copper.E * copper.Alpha * 50;
            _out.WriteLine($"the end moved {r.Displacement[3 * end] * 1e6:F3} µm along X (free {grow * 1e6:F3} µm); largest stress {r.MaxVonMises / 1e6:F4} MPa (E·α·ΔT {scale / 1e6:F0} MPa)");
            Assert.InRange(r.Displacement[3 * end], grow * 0.999, grow * 1.001);
            Assert.True(r.MaxVonMises < 1e-3 * scale, $"{r.MaxVonMises / 1e6:F3} MPa");
        }

        [Theory]
        [InlineData("ÇELİK")]
        [InlineData("BAKIR")]
        public void ABarHeldAtBothEndsAndWarmedPushesOnThem(string material)
        {
            // both ends held along the bar (free to widen; fixed every way they would hold its ends narrow and add a few
            // per cent in a bar ten times its width), the whole bar 20 K over its stress-free temperature: σ = −E·α·ΔT
            var (bar, study) = RollerBar();
            study.Material = material;
            int root = Face(bar, -Vec3.UnitX), tip = Face(bar, Vec3.UnitX);
            study.Fixtures.Add(new StudyFixture { Faces = { tip }, Y = false, Z = false });
            study.Temperatures.Add(new StudyTemperature { Faces = { root, tip }, Celsius = 40 });
            var r = PartStudyRunner.Run(bar, study);
            var steel = StructuralMaterial.For(material);
            double sigma = steel.AtTemperature(40).E * steel.FreeStrain(20, 40);
            var (min, max) = Middle(r);
            _out.WriteLine($"middle σ {min / 1e6:F2}–{max / 1e6:F2} MPa (E·α·ΔT {sigma / 1e6:F2} MPa)");
            Assert.InRange(min, sigma * 0.98, sigma * 1.02);
            Assert.InRange(max, sigma * 0.98, sigma * 1.02);

            // a temperature in a buckling study is refused
            study.Kind = PartStudy.Buckling;
            Assert.False(PartStudyRunner.Check(bar, study).Ready);
        }
    }
}
