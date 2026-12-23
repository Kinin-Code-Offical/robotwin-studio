using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d20-21] Campaigns of many small runs with drawn factors: the draws (Latin hypercube strata, a log-uniform range's
    /// median, a normal band), and a campaign of two thousand boxes dropped from random heights with random masses, every run against
    /// free fall: in vacuum the landing time follows the height and not the mass, in air a light box lands late.
    /// </summary>
    [Collection("Alone")]   // thousands of runs on every core: alone, so no other test's server waits for a thread
    public class ExperimentCampaignTests
    {
        private readonly ITestOutputHelper _out;

        public ExperimentCampaignTests(ITestOutputHelper output) => _out = output;

        private static double Num(string s) => double.Parse(s, CultureInfo.InvariantCulture);

        [Fact]
        public void TheDrawsFillTheirDistributions()
        {
            var spec = new ExperimentSpec
            {
                Sampling = "latin", Samples = 400, Seed = 7,
                Factors =
                {
                    new ExperimentFactor { Target = "a", From = 0, To = 1 },
                    new ExperimentFactor { Target = "b", From = 0.001, To = 10, Distribution = "log" },
                    new ExperimentFactor { Target = "c", From = 9, To = 11, Distribution = "normal" },
                    new ExperimentFactor { Target = "d", Values = { "PLA", "ABS" } },
                }
            };
            var rows = ExperimentSampling.Draws(spec);
            Assert.Equal(400, rows.Count);
            // Latin hypercube: each of the 400 strata of a factor drawn exactly once
            Assert.Equal(400, rows.Select(r => (int)(Num(r[0]) * 400)).Distinct().Count());
            // log-uniform: half below the geometric middle (0.1)
            Assert.InRange(rows.Count(r => Num(r[1]) < 0.1), 190, 210);
            // normal with 9 … 11 its 95 % band: 95 % inside, the mean 10
            Assert.InRange(rows.Count(r => Num(r[2]) >= 9 && Num(r[2]) <= 11) / 400.0, 0.93, 0.97);
            Assert.InRange(rows.Average(r => Num(r[2])), 9.97, 10.03);
            Assert.InRange(rows.Count(r => r[3] == "PLA"), 190, 210);
            // the same seed draws the same campaign
            Assert.Equal(rows.Select(r => string.Join(",", r)), ExperimentSampling.Draws(spec).Select(r => string.Join(",", r)));
            Assert.InRange(ExperimentSampling.NormalQuantile(0.975), 1.959963, 1.959965);
            Assert.Equal(1.0, ExperimentSampling.Spearman(new[] { 1.0, 2, 3, 4 }, new[] { 10.0, 20, 25, 90 }), 9);
        }

        private static (WorldDocument World, ExperimentSpec Spec) Drops(int samples, double? air, bool parallel)
        {
            var w = new WorldDocument { Title = "Düşme" };
            w.Environment.AirDensity = air;
            var box = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { Z = 0.5 }, "PLA");
            box.Name = "Kutu";
            var spec = new ExperimentSpec
            {
                Name = "Düşme kampanyası", Duration = air > 0 ? 2.0 : 0.5,   // a gram of 5 cm falls at ~2.5 m/s at most in air
                SampleInterval = 0.001, Repeats = 1, Seed = 3, Firmware = false,
                Sampling = "latin", Samples = samples, Parallel = parallel,
                Factors =
                {
                    new ExperimentFactor { Target = "Kutu.z", From = 0.1, To = 1.0 },
                    new ExperimentFactor { Target = "Kutu.mass", From = 0.001, To = 10, Distribution = "log" },
                },
                // a box's place is its bottom face's middle: the moment it has fallen to 25.1 mm above the floor
                Metrics = { new ExperimentMetric { Name = "landing", Source = "Kutu.z", Reduce = "time ≤ 0.0251" } }
            };
            return (w, spec);
        }

        [Fact]
        public void ThousandsOfBoxesFallAsGalileoSaysInVacuumAndLightOnesLandLateInAir()
        {
            var (vacuum, spec) = Drops(2000, 0, true);   // thousands of small experiments
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var result = ExperimentRunner.Run(spec, vacuum);
            _out.WriteLine($"{result.Runs.Count} runs in {clock.Elapsed.TotalSeconds:0.0} s");
            Assert.All(result.Runs, r => Assert.Equal("", r.Error));
            double worst = 0;
            foreach (var r in result.Runs)
            {
                double h = Num(r.Levels[0]) - 0.0251, theory = Math.Sqrt(2 * h / 9.81);
                worst = Math.Max(worst, Math.Abs(r.Values[0] / theory - 1));
            }

            var spread = ExperimentSampling.Spread(result, 0);
            _out.WriteLine($"vacuum: worst off free fall {worst * 100:0.00} %, ρ(height) {spread.Rho[0]:+0.000;-0.000}, ρ(mass) {spread.Rho[1]:+0.000;-0.000}");
            Assert.InRange(worst, 0, 0.01);   // every run within 1 % of √(2h/g) (the step: half a millisecond of 140–450 ms)
            Assert.InRange(spread.Rho[0], 0.999, 1.0);   // the height sets it
            Assert.InRange(Math.Abs(spread.Rho[1]), 0, 0.15);   // and the mass does not

            var (air, airSpec) = Drops(1000, 1.2, true);
            var inAir = ExperimentRunner.Run(airSpec, air);
            // the lightest tenth (1–2.5 g, a 5 cm box: drag matters) against the heaviest tenth, landing over free fall
            Assert.All(inAir.Runs, r => Assert.False(double.IsNaN(r.Values[0]), "every box lands within 2 s"));
            double Late(IEnumerable<ExperimentResult.Run> runs) => runs.Average(r => r.Values[0] / Math.Sqrt(2 * (Num(r.Levels[0]) - 0.0251) / 9.81));
            var byMass = inAir.Runs.OrderBy(r => Num(r.Levels[1])).ToList();
            double light = Late(byMass.Take(100)), heavy = Late(byMass.Skip(900));
            var lateness = inAir.Runs.Select(r => r.Values[0] / Math.Sqrt(2 * (Num(r.Levels[0]) - 0.0251) / 9.81)).ToList();
            double rho = ExperimentSampling.Spearman(inAir.Runs.Select(r => Num(r.Levels[1])).ToList(), lateness);
            _out.WriteLine($"air: the lightest tenth lands {(light - 1) * 100:0.0} % late, the heaviest {(heavy - 1) * 100:0.00} %; ρ(mass, lateness) {rho:+0.000;-0.000}");
            Assert.True(light > 1.02, "a 1–2.5 g box of 5 cm is slowed by the air");
            Assert.InRange(heavy, 0.99, 1.01);
            Assert.True(rho < -0.8, "in air, the lighter the later (the heavy ones are on time, their ranks the step's noise)");

            // the report reads the campaign as a whole
            string md = inAir.Markdown("Düşme");
            Assert.Contains("## Campaign", md);
            Assert.DoesNotContain("| n | mean | sd | 95 % CI |", md);
            Assert.StartsWith("metric,n,mean,sd,min,p5,p50,p95,max", inAir.SummaryCsv());
        }

        /// <summary>Two thousand 5 cm boxes of 1 g to 100 kg, dropped from 0.1–2 m turned any way: every one comes to rest on a face.</summary>
        [Fact]
        public void TwoThousandTumblingBoxesAllComeToRestOnAFace()
        {
            var w = new WorldDocument { Title = "Yuvarlanma" };
            w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { Z = 0.5 }, "PLA").Name = "Kutu";
            var spec = new ExperimentSpec
            {
                Duration = 3, SampleInterval = 0.01, Repeats = 1, Seed = 11, Firmware = false, Sampling = "latin", Samples = 2000, Parallel = true,
                Factors =
                {
                    new ExperimentFactor { Target = "Kutu.z", From = 0.1, To = 2.0 },
                    new ExperimentFactor { Target = "Kutu.mass", From = 0.001, To = 100, Distribution = "log" },
                    new ExperimentFactor { Target = "Kutu.roll", From = 0, To = 90 },
                    new ExperimentFactor { Target = "Kutu.pitch", From = 0, To = 90 },
                },
                Metrics =
                {
                    new ExperimentMetric { Name = "z", Source = "Kutu.z" }, new ExperimentMetric { Name = "tilt", Source = "Kutu.tilt" },
                    new ExperimentMetric { Name = "speed", Source = "Kutu.speed" },
                }
            };
            var r = ExperimentRunner.Run(spec, w);
            var wrong = r.Runs.Where(run =>
            {
                double z = run.Values[0], tilt = Math.Abs(run.Values[1]);
                // its place is its own bottom face's middle: 0 on that face, 25 mm on a side, 50 mm upside down
                double expect = tilt < 45 ? 0 : tilt > 135 ? 0.05 : 0.025, face = Math.Min(tilt % 90, 90 - tilt % 90);
                return run.Error.Length > 0 || Math.Abs(z - expect) > 2e-4 || face > 1 || run.Values[2] > 0.01;
            }).ToList();
            _out.WriteLine($"{r.Runs.Count} runs in {r.Elapsed.TotalSeconds:0.0} s; not at rest on a face: {wrong.Count}; on their own bottom / a side / the top: " +
                $"{r.Runs.Count(x => Math.Abs(x.Values[1]) < 45)} / {r.Runs.Count(x => Math.Abs(x.Values[1]) is >= 45 and <= 135)} / {r.Runs.Count(x => Math.Abs(x.Values[1]) > 135)}");
            Assert.Empty(wrong);
        }

        /// <summary>A thousand 1 cm balls dropped onto a fixed 1 mm plate from up to 30 m at up to 100 g (up to 233 m/s): none goes through.</summary>
        [Fact]
        public void AThousandFastBallsNeverPassThroughAThinPlate()
        {
            var w = new WorldDocument { Title = "Levha" };
            var plate = w.AddBody("box", 0.3, 0.3, 0.001, new WorldPose { Z = 0.2 }, "PLA");
            plate.IsStatic = true;
            w.AddBody("sphere", 0.01, 0.01, 0.01, new WorldPose { Z = 1 }, "PLA").Name = "Bilye";
            var spec = new ExperimentSpec
            {
                Duration = 3, SampleInterval = 0.01, Repeats = 1, Seed = 5, Firmware = false, Sampling = "latin", Samples = 1000, Parallel = true,
                Factors =
                {
                    new ExperimentFactor { Target = "Bilye.z", From = 0.3, To = 30 },
                    new ExperimentFactor { Target = "environment.Gravity", From = 9.81, To = 981, Distribution = "log" },
                    new ExperimentFactor { Target = "Bilye.mass", From = 0.0005, To = 0.05, Distribution = "log" },
                },
                Metrics = { new ExperimentMetric { Name = "lowest", Source = "Bilye.z", Reduce = "min" }, new ExperimentMetric { Name = "z", Source = "Bilye.z" } }
            };
            var r = ExperimentRunner.Run(spec, w);
            double fastest = r.Runs.Max(x => Math.Sqrt(2 * Num(x.Levels[1]) * (Num(x.Levels[0]) - 0.2)));
            _out.WriteLine($"{r.Runs.Count} runs in {r.Elapsed.TotalSeconds:0.0} s, the fastest at {fastest:0} m/s; lowest point {r.Runs.Min(x => x.Values[0]) * 1000:0.0} mm");
            Assert.All(r.Runs, run => Assert.Equal("", run.Error));
            Assert.All(r.Runs, run => Assert.True(run.Values[0] > 0.2005, "it stayed above the plate's top (201 mm)"));
            Assert.True(fastest > 200);
        }

        [Fact]
        public void SideBySideTheRunsComeOutTheSameAsOneAfterTheOther()
        {
            var (w1, s1) = Drops(24, 1.2, false);
            var (w2, s2) = Drops(24, 1.2, true);
            var one = ExperimentRunner.Run(s1, w1);
            var many = ExperimentRunner.Run(s2, w2);
            Assert.Equal(one.Runs.Select(r => r.Values[0]), many.Runs.Select(r => r.Values[0]));
            Assert.Equal(one.Runs.Select(r => string.Join(",", r.Levels)), many.Runs.Select(r => string.Join(",", r.Levels)));
        }

        [Fact]
        public void ABadCampaignIsSaidBeforeAnyRun()
        {
            var (w, spec) = Drops(10, 0, false);
            spec.Factors[1].From = 0;   // log from 0
            spec.Sampling = "sobol";
            var ex = Assert.Throws<ExperimentSpecException>(() => ExperimentRunner.Run(spec, w));
            Assert.Contains(ex.Problems, p => p.Turkish.Contains("sobol"));
            Assert.Contains(ex.Problems, p => p.Turkish.Contains("log"));
        }
    }
}
