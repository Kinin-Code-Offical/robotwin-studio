using System;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[experiment] Designed experiments run headless: factors, seeded repeats, metrics, statistics, report.</summary>
    public class ExperimentTests
    {
        private readonly ITestOutputHelper _out;

        public ExperimentTests(ITestOutputHelper output) => _out = output;

        /// <summary>A 40 mm steel ball let go 1 m above the floor.</summary>
        private static WorldDocument Drop()
        {
            var w = new WorldDocument { Title = "Düşen top" };
            var ball = w.AddBody("sphere", 0.04, 0.04, 0.04, new WorldPose { Z = 1.0 }, "ÇELİK");
            ball.Name = "Top";
            return w;
        }

        [Fact]
        public void AFallMeasuredUnderTwoGravitiesGivesTheirSpeeds()
        {
            var spec = new ExperimentSpec
            {
                Name = "Serbest düşme", Duration = 0.3, SampleInterval = 0.005, Repeats = 2, Seed = 7, Firmware = false,
                Factors = { new ExperimentFactor { Target = "environment.Gravity", Values = { "9.81", "1.62" } } },
                Metrics =
                {
                    new ExperimentMetric { Name = "en yüksek hız", Source = "Top.speed", Reduce = "max" },
                    new ExperimentMetric { Name = "düşüş", Source = "Top.z", Reduce = "range" }
                }
            };
            int reported = 0;
            var result = ExperimentRunner.Run(spec, Drop(), new SyncProgress(_ => reported++));
            _out.WriteLine(result.Markdown("Düşen top"));
            _out.WriteLine(result.SummaryCsv());
            Assert.Equal(4, result.Runs.Count);
            Assert.Equal(4, reported);
            Assert.All(result.Runs, r => Assert.Equal("", r.Error));
            Assert.Equal(new[] { 7, 8, 7, 8 }, result.Runs.Select(r => r.Seed));
            // v = g·t and h = g·t²/2 at 0.3 s (air drag on a steel ball is under 1 % here).
            var earth = result.StatOf(0, 0);
            var moon = result.StatOf(1, 0);
            Assert.InRange(earth.Mean, 9.81 * 0.3 * 0.97, 9.81 * 0.3 * 1.01);
            Assert.InRange(moon.Mean, 1.62 * 0.3 * 0.97, 1.62 * 0.3 * 1.01);
            Assert.InRange(result.StatOf(0, 1).Mean, 0.5 * 9.81 * 0.09 * 0.95, 0.5 * 9.81 * 0.09 * 1.02);
            Assert.Equal(2, earth.N);
            Assert.Contains("en yüksek hız mean", result.SummaryCsv().Split('\n')[0]);
            Assert.Contains("| 9.81 |", result.Markdown("Düşen top"));
            // The spec saved beside the results reads back the same.
            var back = ExperimentSpec.FromJson(spec.ToJson());
            Assert.Equal("environment.Gravity", back.Factors.Single().Target);
            Assert.Equal(2, back.Metrics.Count);
            // [d12-9] with what made them: the version, the commit and the system
            Assert.Equal(BuildInfo.Line, back.MadeWith);
            Assert.Contains("- Made with: RobotWin Studio " + BuildInfo.Version, result.Markdown("Düşen top"));
        }

        [Fact]
        public void FactorsReachPosesParametersAndTheEnvironment()
        {
            var w = Drop();
            ExperimentRunner.Apply(w, "Top.z", "0.5");
            ExperimentRunner.Apply(w, "Top.mass", "0,25");
            ExperimentRunner.Apply(w, "Top.fault_value", "40");
            ExperimentRunner.Apply(w, "environment.AmbientC", "-10");
            var ball = w.Objects.Single(o => o.Name == "Top");
            Assert.Equal(0.5, ball.Pose.Z);
            Assert.Equal(0.25, ball.MassKg);
            Assert.Equal("40", ball.Parameters["fault_value"]);
            Assert.Equal(-10, w.Environment.AmbientC);
            Assert.Throws<ToldException>(() => ExperimentRunner.Apply(w, "Yok.x", "1"));
            var range = new ExperimentFactor { Target = "Top.z", From = 0.2, To = 1.0, Steps = 5 };
            Assert.Equal(new[] { "0.2", "0.4", "0.6", "0.8", "1" }, range.Levels().Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)));
        }

        [Fact]
        public void TheConfidenceIntervalUsesStudentsT()
        {
            Assert.Equal(12.706, ExperimentResult.StudentT95(1), 3);
            Assert.Equal(2.262, ExperimentResult.StudentT95(9), 3);
            Assert.Equal(1.96, ExperimentResult.StudentT95(1000), 2);
        }

        /// <summary>
        /// [experiment] H10 of the 0.8.0 review: a definition is checked whole before the first run, and every problem is
        /// named at once (a metric no world has failed all six runs, its reason only in runs.csv).
        /// </summary>
        [Fact]
        public void ABadDefinitionIsRefusedWholeBeforeAnyRun()
        {
            var spec = new ExperimentSpec
            {
                Duration = 0, Repeats = 0, Firmware = false,
                Factors = { new ExperimentFactor { Target = "Yok.x", Values = { "1" } }, new ExperimentFactor { Target = "Top.z", Values = { "bir" } } },
                Metrics =
                {
                    new ExperimentMetric { Source = "nope:zz", Reduce = "median" },
                    new ExperimentMetric { Source = "Top.speed", Accept = "çok" }
                }
            };
            int reported = 0;
            var ex = Assert.Throws<ExperimentSpecException>(() => ExperimentRunner.Run(spec, Drop(), new SyncProgress(_ => reported++)));
            _out.WriteLine(ex.Message);
            Assert.Equal(0, reported);
            Assert.Contains(ex.Problems, p => p.Turkish.StartsWith("Süre", StringComparison.Ordinal));
            Assert.Contains(ex.Problems, p => p.Turkish.StartsWith("Tekrar", StringComparison.Ordinal));
            Assert.Contains(ex.Problems, p => p.Turkish.Contains("Yok.x"));
            Assert.Contains(ex.Problems, p => p.Turkish.Contains("Top.z") && p.Turkish.Contains("bir"));
            Assert.Contains(ex.Problems, p => p.Turkish.Contains("median"));
            Assert.Contains(ex.Problems, p => p.Turkish.Contains("'çok' bir kabul ölçütü değil"));

            // [api-dil] each in English too, the names in it as they were written
            _out.WriteLine(ex.English);
            Assert.Contains(ex.Problems, p => p.English == "The duration must be above 0.");
            Assert.Contains(ex.Problems, p => p.English == "Factor 'Yok.x' = 1: There is no object called 'Yok' in the world.");
            Assert.Contains(ex.Problems, p => p.English == "Factor 'Top.z' = bir: not a number.");
            Assert.All(ex.Problems, p => Assert.DoesNotContain(p.English.Replace("'çok'", ""), c => "çğıöşüÇĞİÖŞÜ".Contains(c)));

            // The numbers right, a source no world has: named before the first run, not in every run's error.
            spec = new ExperimentSpec { Duration = 0.1, Repeats = 2, Firmware = false, Metrics = { new ExperimentMetric { Source = "nope:zz" }, new ExperimentMetric { Source = "machine:Top.x" } } };
            ex = Assert.Throws<ExperimentSpecException>(() => ExperimentRunner.Run(spec, Drop()));
            Assert.Equal(2, ex.Problems.Count);
            Assert.Contains("'Top' bir makine değil", ex.Problems[1].Turkish);
        }

        /// <summary>
        /// [experiment] The API's names measure (machine:Silindir.x, as machine.get reads it), and a criterion judges every run:
        /// the press's 200 mm stroke passes "≤ 0,201" and misses "≤ 0,1", in the report, the CSV files and the run.
        /// </summary>
        [Fact]
        public void TheApisNamesMeasureAndCriteriaJudgeEveryRun()
        {
            var world = WorldExamples.HydraulicPress(Design.PartLibrary.Default);
            var spec = new ExperimentSpec
            {
                Name = "Pres", Duration = 2.0, SampleInterval = 0.02, Repeats = 2, Firmware = false,
                Metrics =
                {
                    new ExperimentMetric { Name = "strok", Source = "machine:Silindir.x", Reduce = "max", Accept = "≤ 0,201" },
                    new ExperimentMetric { Name = "kısa strok", Source = "machine:Silindir.x", Reduce = "max", Accept = "<= 0.1" },
                    new ExperimentMetric { Name = "basınç", Source = "machine:Silindir.pa", Reduce = "max" }
                }
            };
            var result = ExperimentRunner.Run(spec, world);
            string md = result.Markdown(world.Title);
            _out.WriteLine(md);
            Assert.All(result.Runs, r => Assert.Equal("", r.Error));
            Assert.InRange(result.StatOf(0, 0).Mean, 0.19, 0.2001);   // out to the end cap, never past it (H3)
            Assert.True(result.StatOf(0, 2).Mean > 1);                // bar
            Assert.True(result.HasCriteria);
            Assert.Equal(0, result.AcceptedRuns);
            Assert.All(result.Runs, r => Assert.Contains("kısa strok", r.Missed));
            Assert.All(result.Runs, r => Assert.DoesNotContain("strok 0", r.Missed.Replace("kısa strok", "")));
            Assert.Contains("## Acceptance", md);
            Assert.Contains("**Not passed:** 0 of 2", md);
            Assert.Contains(",accepted,", result.RunsCsv().Split('\n')[0]);
            Assert.EndsWith(",accepted,runs", result.SummaryCsv().Split('\n')[0]);

            // Only the criterion it meets: every run passes.
            spec.Metrics.RemoveAt(1);
            result = ExperimentRunner.Run(spec, world);
            Assert.Equal(2, result.AcceptedRuns);
            Assert.Contains("**Passed:** 2 of 2", result.Markdown(world.Title));
        }

        [Fact]
        public void ACriterionReadsAsWritten()
        {
            Assert.True(AcceptCriterion.Parse("≤ 0,2").Holds(0.2));
            Assert.False(AcceptCriterion.Parse("< 0.2").Holds(0.2));
            Assert.True(AcceptCriterion.Parse(">= 1").Holds(1));
            Assert.False(AcceptCriterion.Parse("> 1").Holds(1));
            Assert.True(AcceptCriterion.Parse("0,1 … 0,3").Holds(0.25));
            Assert.False(AcceptCriterion.Parse("0.1..0.3").Holds(0.31));
            Assert.False(AcceptCriterion.Parse("≤ 1").Holds(double.NaN));
            Assert.Throws<ToldException>(() => AcceptCriterion.Parse("0.3 … 0.1"));
            Assert.Throws<ToldException>(() => AcceptCriterion.Parse("about 1"));
        }

        /// <summary>A run that measured nothing is no number in the tables, not a 0 that reads as a result.</summary>
        [Fact]
        public void ACombinationWithNoRunsShowsNoNumbers()
        {
            var r = new ExperimentResult();
            r.Metrics.Add("m");
            r.Combinations.Add(Array.Empty<string>());
            var s = r.StatOf(0, 0);
            Assert.Equal(0, s.N);
            Assert.True(double.IsNaN(s.Mean));
            Assert.DoesNotContain("| 0 | 0 |", r.Markdown("w"));
        }

        /// <summary>Progress reported on the calling thread (Progress&lt;T&gt; posts to a context the test does not pump).</summary>
        private sealed class SyncProgress : IProgress<(int Done, int Total)>
        {
            private readonly Action<(int, int)> _report;
            public SyncProgress(Action<(int, int)> report) => _report = report;
            public void Report((int Done, int Total) value) => _report(value);
        }
    }
}
