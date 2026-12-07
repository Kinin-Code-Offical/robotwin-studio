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
