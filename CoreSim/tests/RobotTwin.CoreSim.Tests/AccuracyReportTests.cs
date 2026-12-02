using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Reports;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[d3-3] A render's checks as a report: each check's change, its verdict on 2 % / 10 %, and the run's worst.</summary>
    public class AccuracyReportTests
    {
        [Fact]
        public void EachCheckIsJudgedAndTheRunTakesTheWorst()
        {
            var r = new AnalysisResult
            {
                StepCheck = new StepCheck { WorstRelative = 0.012, WorstChannel = "scene/ke", PositionM = 0.0004, PositionObject = "Kutu" },
                OrderCheck = new OrderCheck { WorstRelative = 0.05, WorstChannel = "M1/I" }
            };
            r.Stress.Add(new StressResult { Name = "Kol", MeshChange = -0.14 });
            r.Stress.Add(new StressResult { Name = "Taban" });   // no mesh study: left out
            r.AeroFrames.Add(new CfdResult { Name = "Kanat", GridUncertainty = 0.03 });
            r.AeroFrames.Add(new CfdResult { Name = "Kanat", GridUncertainty = 0.018 });
            var items = AccuracyReport.Of(r);
            Assert.Equal(4, items.Count);
            Assert.Equal(AccuracyVerdict.Independent, items.Single(i => i.Check == AccuracyCheck.TimeStep).Verdict);
            Assert.Equal(AccuracyVerdict.Slight, items.Single(i => i.Check == AccuracyCheck.StepOrder).Verdict);
            var mesh = items.Single(i => i.Check == AccuracyCheck.Mesh);
            Assert.Equal("Kol", mesh.Subject);
            Assert.Equal(0.14, mesh.Share, 9);   // a stress falling on the finer mesh is as uncertain as one rising
            Assert.Equal(AccuracyVerdict.Sensitive, mesh.Verdict);
            Assert.Equal(0.03, items.Single(i => i.Check == AccuracyCheck.FlowGrid).Share, 9);   // the flow's worst frame
            Assert.Equal(AccuracyVerdict.Sensitive, AccuracyReport.Overall(items));
            Assert.Null(AccuracyReport.Overall(AccuracyReport.Of(new AnalysisResult())));
            Assert.Equal(AccuracyVerdict.Independent, AccuracyReport.VerdictOf(0.02));
            Assert.Equal(AccuracyVerdict.Slight, AccuracyReport.VerdictOf(0.10));
            Assert.Equal(AccuracyVerdict.Sensitive, AccuracyReport.VerdictOf(double.NaN));
        }
    }
}
