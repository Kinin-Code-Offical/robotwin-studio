using System;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [per-deney] An experiment's runs side by side on the cores: the servo arm's Arduino Uno running its real code (the
    /// built sketch), under eight gravities, gives every run the same numbers as one after the other, in the same order, and
    /// finishes several times faster.
    /// </summary>
    [Collection("Alone")]   // it measures time or memory: other tests beside it in one process are its noise
    public class ExperimentParallelTests
    {
        private readonly ITestOutputHelper _out;

        public ExperimentParallelTests(ITestOutputHelper output) => _out = output;

        private static WorldDocument Arm()
        {
            var w = WorldCatalog.Build("servo-arm", PartLibrary.Default)!;
            var uno = w.Objects.Single(o => o.Firmware != null || o.Name.Contains("Uno"));
            uno.Firmware ??= new Formats.FirmwareSource();
            uno.Firmware.Hex = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "servo-arm-debug.hex"));
            return w;
        }

        private static ExperimentSpec Spec(bool parallel) => new ExperimentSpec
        {
            Name = "Servo kolu, sekiz yerçekimi", Duration = 1.0, SampleInterval = 0.01, Repeats = 1, Seed = 1, Firmware = true, Parallel = parallel,
            Factors = { new ExperimentFactor { Target = "environment.Gravity", Values = { "9.81", "1.62", "3.71", "6", "12", "15", "20", "24.8" } } },
            Metrics =
            {
                new ExperimentMetric { Name = "kol 2 z", Source = "Kol 2.z", Reduce = "final" },
                new ExperimentMetric { Name = "kol 2 x", Source = "Kol 2.x", Reduce = "range" },
                new ExperimentMetric { Name = "en hızlı", Source = "Kol 2.speed", Reduce = "max" },
            }
        };

        [Fact]
        public void RunsWithFirmwareSideBySideComeOutAsOneAfterTheOtherAndFaster()
        {
            var world = Arm();
            var one = ExperimentRunner.Run(Spec(false), world);
            var many = ExperimentRunner.Run(Spec(true), world);
            int cores = Math.Max(1, Environment.ProcessorCount - 1);
            double speedup = one.Elapsed.TotalSeconds / many.Elapsed.TotalSeconds;
            _out.WriteLine($"8 runs with the Uno's code: one after the other {one.Elapsed.TotalSeconds:F1} s, side by side {many.Elapsed.TotalSeconds:F1} s (×{speedup:F1} on {cores} cores)");
            foreach (var r in one.Runs) _out.WriteLine($"  g {r.Levels[0]}: z {r.Values[0]:F6} x range {r.Values[1]:F6} fastest {r.Values[2]:F4} {r.Error}");
            Assert.All(one.Runs, r => Assert.Equal("", r.Error));
            Assert.True(one.Runs.All(r => r.Values[2] > 0.05), "the servos moved the arm: its code ran");
            Assert.True(one.Runs.Select(r => r.Values[0]).Distinct().Count() > 1, "gravity changed the runs");
            Assert.Equal(one.Runs.Select(r => string.Join(",", r.Levels)), many.Runs.Select(r => string.Join(",", r.Levels)));
            for (int i = 0; i < one.Runs.Count; i++)
                Assert.Equal(one.Runs[i].Values, many.Runs[i].Values);   // to the bit
            // how many ran at a time, by the runs' own times: the two passes' wall times are of two moments, and on a machine with other
            // work ×1.37 was once all that was left. A lock they all wait for would still leave nothing of the speed.
            double atATime = many.Runs.Sum(r => r.Seconds) / many.Elapsed.TotalSeconds;
            _out.WriteLine($"{atATime:F1} at a time");
            if (cores >= 4)
            {
                Assert.True(atATime > 2, $"they run side by side: {atATime:F2} at a time");
                Assert.True(speedup > 1.05, $"side by side it should be faster: ×{speedup:F2}");
            }
        }
    }
}
