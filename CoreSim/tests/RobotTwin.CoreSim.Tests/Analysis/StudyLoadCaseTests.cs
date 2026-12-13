using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [fem-yukler] A study's load cases and factored combinations (each the sum of its cases' answers times their factors, the
    /// worst one shown) and a load's course in time (a load put on twice over two tables answers as their sum on one).
    /// </summary>
    public class StudyLoadCaseTests
    {
        private readonly ITestOutputHelper _out;

        public StudyLoadCaseTests(ITestOutputHelper output) => _out = output;

        private static int Face(PolyMesh part, Vec3 n) => Enumerable.Range(0, part.Faces.Count).OrderByDescending(f => part.FaceNormal(f).Dot(n)).First();

        /// <summary>A steel cantilever with 100 N down on its tip (case "G") and 60 N across it (case "Q").</summary>
        private static (PolyMesh Bar, PartStudy Study) Bar(double size = 5)
        {
            var bar = PrimitiveBuilder.Box(100, 10, 10);
            var study = new PartStudy { Material = "ÇELİK", ElementSize = size };
            study.Fixtures.Add(new StudyFixture { Faces = { Face(bar, -Vec3.UnitX) } });
            study.Loads.Add(new StudyLoad { Faces = { Face(bar, Vec3.UnitX) }, Magnitude = 100, Z = -1, Case = "G" });
            study.Loads.Add(new StudyLoad { Faces = { Face(bar, Vec3.UnitX) }, Magnitude = 60, Y = 1, Z = 0, Case = "Q" });
            return (bar, study);
        }

        [Fact]
        public void ACombinationIsItsCasesTimesTheirFactorsAndTheWorstIsShown()
        {
            var (bar, study) = Bar();
            study.LoadCases = true;
            var each = PartStudyRunner.Run(bar, study);   // no combination: each case on its own
            Assert.Equal(new[] { "G", "Q" }, each.Cases.Select(c => c.Name));
            Assert.Equal(0, each.WorstCase);

            StudyCombination Of(string name, double g, double q) => new StudyCombination { Name = name, Factors = { new StudyCaseFactor { Case = "G", Factor = g }, new StudyCaseFactor { Case = "Q", Factor = q } } };
            study.Combinations.AddRange(new[] { Of("1.35 G", 1.35, 0), Of("1.35 G + 1.5 Q", 1.35, 1.5), Of("G − 1.5 Q", 1, -1.5) });
            var r = PartStudyRunner.Run(bar, study);
            Assert.Equal(1, r.WorstCase);
            Assert.Equal(r.WorstCase, r.ShownCase);
            Assert.Equal(r.Cases.Max(c => c.MaxVonMises), r.MaxVonMises);
            double worst = 0, size = r.Cases[1].Displacement.Max(Math.Abs);
            for (int i = 0; i < r.Displacement.Length; i++) worst = Math.Max(worst, Math.Abs(r.Cases[1].Displacement[i] - 1.35 * each.Cases[0].Displacement[i] - 1.5 * each.Cases[1].Displacement[i]));
            _out.WriteLine(string.Join("; ", r.Cases.Select(c => $"{c.Name}: {c.MaxVonMises / 1e6:F2} MPa, SF {c.MinSafetyFactor:F2}")) + $"; the sum's largest difference {worst / size:G2}");
            Assert.True(worst < 1e-6 * size);
            Assert.Equal(-100, r.Applied[0].Force.Z, 6);   // as given, not factored

            r.Show(0);
            Assert.Equal(r.Cases[0].MaxVonMises, r.MaxVonMises);

            // the part's weight in a case; a combination of nothing, and cases in another kind of study, refused
            study.Gravity = true;
            study.GravityCase = "Q";
            Assert.Equal(2, study.Cases().Count);
            study.Combinations.Add(Of("0", 0, 0));
            Assert.Contains("Bir kombinasyonda etkiyen yük yok.", PartStudyRunner.Check(bar, study).Errors);
            study.Combinations.Clear();
            study.Kind = PartStudy.Buckling;
            Assert.False(PartStudyRunner.Check(bar, study).Ready);
        }

        [Fact]
        public void EachLoadFollowsItsOwnTable()
        {
            var (bar, study) = Bar();
            study.Kind = PartStudy.Transient;

            // both loads put on at once by a table: the study's own sudden load
            var sudden = PartStudyRunner.Run(bar, study);
            foreach (var l in study.Loads) l.History = new() { new StudyLoadPoint(0, 1), new StudyLoadPoint(3, 1) };
            var tabled = PartStudyRunner.Run(bar, study);
            _out.WriteLine($"sudden ×{sudden.Amplification:F4}, by tables ×{tabled.Amplification:F4}");
            Assert.InRange(tabled.Amplification / sudden.Amplification, 0.995, 1.005);

            // put on over 50 ms (forty of the first mode's periods): the bar goes where the loads held still put it
            foreach (var l in study.Loads) l.History = StudyLoadPoint.Read("t (ms);k\n0;0\n50;1\n60;1");
            Assert.Equal(3, study.Loads[0].History!.Count);
            var slow = PartStudyRunner.Run(bar, study);
            _out.WriteLine($"over 50 ms ×{slow.Amplification:F4}");
            Assert.InRange(slow.Amplification, 0.995, 1.05);

            // the first load's table at nothing: the bar answers to the second alone
            study.Loads[0].History = new() { new StudyLoadPoint(0, 0) };
            study.Loads[1].History = new() { new StudyLoadPoint(0, 0), new StudyLoadPoint(50, 1) };
            var one = PartStudyRunner.Run(bar, study);
            Assert.Equal(2, one.WatchAxis);   // the first load's way
            Assert.True(one.TransientDisplacement.Max(Math.Abs) < 0.02 * Math.Abs(one.WatchStatic), "the silent load moved the bar");

            study.Loads[1].History = new() { new StudyLoadPoint(-1, 1) };
            Assert.Contains("Bir yükün zaman tablosu boş ya da bozuk.", PartStudyRunner.Check(bar, study).Errors);
        }

        [Fact]
        public void ATableReadsCommasAndSemicolons()
        {
            Assert.Equal(new[] { 0.5, 2 }, StudyLoadPoint.Read("ms,k\n0.5,1\n2,0.25\n").Select(p => p.Ms));
            Assert.Equal(new[] { 1, 0.25 }, StudyLoadPoint.Read("0,5;1\r\n2;0,25").Select(p => p.Factor));
            Assert.Equal(0.5, StudyLoadPoint.Course(StudyLoadPoint.Read("0\t0\n10\t1"))(0.005), 9);
        }
    }
}
