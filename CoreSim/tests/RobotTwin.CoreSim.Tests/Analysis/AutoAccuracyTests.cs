using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Reports;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [hf-render] A render with its accuracy on automatic: the coarsest step whose result the next finer one confirms, what is
    /// left between the two told, and the analyses solved once, at the step that stands.
    /// </summary>
    public sealed class AutoAccuracyTests
    {
        private readonly ITestOutputHelper _out;

        public AutoAccuracyTests(ITestOutputHelper output) => _out = output;

        private static WorldDocument Resting()
        {
            var w = new WorldDocument { Title = "Duran" };
            w.AddBody("box", 0.1, 0.1, 0.02, new WorldPose(), "ÇELİK").Name = "Levha";
            return w;
        }

        /// <summary>A pole hit by a ball: its hardest load is the knock's, and how hard the knock is hangs on the step.</summary>
        private static WorldDocument Struck()
        {
            var w = new WorldDocument { Title = "Çarpma" };
            w.AddBody("box", 0.1, 0.1, 0.02, new WorldPose(), "ÇELİK").Name = "Levha";
            w.AddBody("sphere", 0.03, 0.03, 0.03, new WorldPose { X = 0.02, Z = 0.12 }, "ÇELİK").Name = "Bilye";
            return w;
        }

        private static AnalysisSettings Settings(WorldDocument w, AccuracyPreset a, double seconds) => new AnalysisSettings
        {
            Preset = AnalysisPreset.Custom, Duration = seconds, OutputRate = 200, Accuracy = a, Firmware = false, Stress = true,
            StressObjects = w.Objects.Select(o => o.Id).ToList(), StressInstants = 4, StressTargetCells = 60
        };

        [Fact]
        public void WhatStandsStillTakesTheCoarseStepAndComesOutAsThatStepGivesIt()
        {
            var w = Resting();
            var auto = AnalysisRun.Run(w, Settings(w, AccuracyPreset.Auto, 0.3));
            Assert.Equal(AccuracyPreset.Standard, auto.Settings.Accuracy);
            Assert.True(auto.StepCheck is { Chosen: true, Settled: true });
            Assert.Equal(new AnalysisSettings { Accuracy = AccuracyPreset.Standard }.AccuracyValues.MaxSubstep, auto.StepCheck!.Step);
            var plain = AnalysisRun.Run(w, Settings(w, AccuracyPreset.Standard, 0.3));
            Assert.Equal(plain.Channels.Channels.Count, auto.Channels.Channels.Count);
            foreach (var c in plain.Channels.Channels) Assert.Equal(c.ToArray(), auto.Channels.Find(c.Name)!.ToArray());
            Assert.Equal(plain.Stress[0].Frames.Select(f => f.MaxVonMises), auto.Stress[0].Frames.Select(f => f.MaxVonMises));
        }

        [Fact]
        public void AKnockIsFollowedUntilItsLoadSettles()
        {
            var w = Struck();
            var auto = AnalysisRun.Run(w, Settings(w, AccuracyPreset.Auto, 0.4));
            var check = auto.StepCheck!;
            double Hardest(AnalysisResult r, int k) => r.Loads[w.Objects[k].Id].Max(l => l.Magnitude);
            _out.WriteLine($"{auto.Settings.Accuracy}: {check.Step * 1e6:0} µs against {check.HalfStep * 1e6:0}, path {check.PositionM * 1000:0.000} mm ({check.PositionShare:0.00} of what may be), load {check.LoadRelative * 100:0.0} % ({check.LoadObject}), settled {check.Settled}");
            Assert.True(check.Chosen);
            Assert.Equal(check.Settled, check.LoadRelative <= AnalysisRun.AutoLoad && check.PositionShare <= 1);
            if (check.Settled && auto.Settings.Accuracy != AccuracyPreset.Reference)
            {
                var finest = AnalysisRun.Run(w, Settings(w, AccuracyPreset.Reference, 0.4));
                for (int k = 0; k < 2; k++) Assert.InRange(Hardest(auto, k) / Hardest(finest, k), 0.88, 1.12);
            }

            Assert.Equal(w.Objects.Count, auto.Stress.Count);   // solved once, at the step that stands
            Assert.All(auto.Stress, s => Assert.Equal(4, s.Frames.Count));
        }

        /// <summary>
        /// A glass of still water takes the coarse step too: its weight on the table is the same from step to step (on the coarsest
        /// it swung by a third, and the render went on to steps that took ten times as long), and the water's own middle is held
        /// against the coarser run's as the parts' paths are.
        /// </summary>
        [Fact]
        public void StillWaterTakesTheCoarseStep()
        {
            var w = new WorldDocument { Title = "Bardak" };
            var glass = w.AddBody("cylinder", 0.05, 0.05, 0.05, new WorldPose(), "CAM");
            glass.Name = "Bardak";
            glass.Parameters["tube.wall"] = "0.003";
            glass.Parameters["tube.bottom"] = "0.004";
            var water = w.AddBody("cylinder", 0.044, 0.044, 0.03, new WorldPose { Z = 0.004 }, "PLA");
            water.Name = "Su";
            water.Parameters["liquid"] = "water";
            var s = Settings(w, AccuracyPreset.Auto, 0.1);
            s.StressObjects.Remove(water.Id);
            var r = AnalysisRun.Run(w, s);
            var check = r.StepCheck!;
            _out.WriteLine($"{r.Settings.Accuracy}, load {check.LoadRelative:P1} ({check.LoadObject}), {check.PositionM * 1000:F3} mm ({check.PositionObject}), {check.PositionShare:F2} of what may be");
            Assert.Equal(AccuracyPreset.Standard, r.Settings.Accuracy);
            Assert.True(check.Settled);
            var path = r.LiquidPaths[water.Id];
            Assert.True(path.Count > 2);
            Assert.InRange(path.Max(p => (p.At - path[0].At).Length), 0, 5e-4);   // it stands still
        }

        [Fact]
        public void TheChoiceIsKeptInTheFileAndGradedInTheReport()
        {
            var w = Resting();
            var r = AnalysisRun.Run(w, Settings(w, AccuracyPreset.Auto, 0.1));
            r.StepCheck!.LoadRelative = 0.2;
            r.StepCheck.LoadObject = "Levha";
            r.StepCheck.Settled = false;
            string path = Path.Combine(Path.GetTempPath(), "rw-auto-" + Guid.NewGuid().ToString("N") + ".rwanalysis");
            try
            {
                r.Save(path);
                var back = AnalysisResult.Load(path).StepCheck!;
                Assert.True(back.Chosen);
                Assert.False(back.Settled);
                Assert.Equal((0.2, "Levha"), (back.LoadRelative, back.LoadObject));
                Assert.Equal(r.StepCheck.HalfStep, back.HalfStep);
            }
            finally
            {
                File.Delete(path);
            }

            var item = AccuracyReport.Of(r).Single(i => i.Check == AccuracyCheck.TimeStep);
            Assert.Equal(("Levha", AccuracyVerdict.Sensitive, false), (item.Subject, item.Verdict, item.Settled));
            r.StepCheck.LoadRelative = 0.01;   // what it was chosen by is judged, not a channel that barely moves
            r.StepCheck.WorstRelative = 9;
            Assert.Equal(AccuracyVerdict.Independent, AccuracyReport.Of(r).Single(i => i.Check == AccuracyCheck.TimeStep).Verdict);
        }

        [Fact]
        public void TheApiTakesAutoAndSaysWhatItChose()
        {
            using var s = new ApiSession();
            JsonObject Ask(string method, string p) => JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + p + "}")!)!.AsObject();
            Ask("world.load", "{\"example\":\"sarkac\"}");
            var run = Ask("analysis.run", "{\"seconds\":0.2,\"accuracy\":\"auto\"}")["result"]!;
            var step = run["step"]!;
            var graded = Ask("analysis.reliability", "{}")["result"]!["checks"]!["time_step"]!;
            Assert.Equal((bool)step["settled"]! ? "ok" : "caution", (string)graded["status"]!);
            Assert.Contains((string)step["accuracy"]!, new[] { "standard", "fine", "reference" });
            Assert.True((double)step["step_s"]! < (double)step["against_s"]!);
            Assert.NotNull(step["settled"]);
            Assert.Null(Ask("analysis.run", "{\"seconds\":0.1,\"accuracy\":\"fast\"}")["result"]!["step"]);
        }
    }
}
