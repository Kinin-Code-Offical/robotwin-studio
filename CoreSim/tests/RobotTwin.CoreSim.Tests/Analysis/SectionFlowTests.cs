using System;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>The air round a part's section (2D) has an answer at every speed.</summary>
    public class SectionFlowTests
    {
        private readonly ITestOutputHelper _out;

        public SectionFlowTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData("square", 0.4, 12)]   // it was drawn into the wind (Cd −0.8)
        [InlineData("square", 0.7, 12)]   // no number
        [InlineData("square", 0.73, 32)]
        [InlineData("turned", 0.5, 24)]
        [InlineData("round", 0.73, 8)]
        public void ThereIsAnAnswerBelowTheLatticesOwnReynoldsNumberToo(string shape, double speed, int cells)
        {
            // [kesit-patlama] between Re 400 and 1000 the eddies finer than a cell had no model yet
            var r = Blown(shape, speed, cells);
            _out.WriteLine($"{shape}, {cells} cells, Re {r.ReynoldsPhysical:F0}: Cd {r.MeanCd:F2}");
            Assert.InRange(r.ReynoldsPhysical, 400, 999);
            Assert.InRange(r.MeanCd, 1.2, 3);
        }

        private static CfdResult Blown(string shape, double speed, int cells)
        {
            var w = new WorldDocument();
            var pose = new WorldPose { Z = 0.1, Pitch = shape == "turned" ? 30 : 0, Roll = shape == "round" ? 90 : 0 };
            var rod = shape == "round" ? w.AddBody("cylinder", 0.02, 0.02, 0.2, pose, "ÇELİK") : w.AddBody("box", 0.02, 0.2, 0.02, pose, "ÇELİK");
            rod.IsStatic = true;
            return AnalysisRun.Run(w, new AnalysisSettings { Preset = AnalysisPreset.Custom, Duration = 0.02, OutputRate = 100, Firmware = false, Aero = true, AeroObject = rod.Id, AeroSpeed = speed, AeroResolution = cells, AeroPasses = 25 }).Aero!;
        }
    }
}
