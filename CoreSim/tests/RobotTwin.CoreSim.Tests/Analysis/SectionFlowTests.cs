using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>The air round a part's section (2D): its wake wakes, and it has an answer at every speed.</summary>
    public class SectionFlowTests
    {
        private readonly ITestOutputHelper _out;

        public SectionFlowTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void ASquareRodsWakeSwings()
        {
            // [iz-uyanis] blown at square on, a square rod takes 2.1 of ½ρv²A and is pushed to and fro across the wind; in air begun perfectly even it took 1.6, and nothing across it
            var r = Blown("square", 2, 12);
            double across = Math.Sqrt(r.Cl.Average(c => c * c));
            _out.WriteLine($"Cd {r.MeanCd:F2}, across the wind {across:F2}, Strouhal {r.Strouhal:F3}");
            Assert.InRange(r.MeanCd, 1.8, 2.6);
            Assert.InRange(across, 0.6, 2);
            Assert.InRange(r.Strouhal, 0.08, 0.25);
        }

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
