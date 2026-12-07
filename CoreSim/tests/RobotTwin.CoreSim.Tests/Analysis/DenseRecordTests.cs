using System;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [r-simulasyon] The dense record of an event's window: after a ball hits the floor the next 50 ms are stepped at a tenth
    /// of the output step and recorded at every sub-step beside the fixed-rate channels, which keep their rate.
    /// </summary>
    public sealed class DenseRecordTests
    {
        private readonly ITestOutputHelper _out;

        public DenseRecordTests(ITestOutputHelper output) => _out = output;

        private static WorldDocument Drop()
        {
            var w = new WorldDocument { Title = "Düşen bilye" };
            w.AddBody("sphere", 0.03, 0.03, 0.03, new WorldPose { Z = 0.10 }, "ÇELİK");
            return w;
        }

        private static AnalysisSettings Settings(double rate, int k) => new AnalysisSettings
        {
            Duration = 0.4, OutputRate = rate, Firmware = false, RecordCircuit = false, RecordNodes = false,
            DenseWindow = k > 1 ? 0.05 : 0, DenseFactor = k
        };

        [Fact]
        public void AnImpactsWindowIsRecordedAtEverySubStep()
        {
            var r = AnalysisRun.Run(Drop(), Settings(100, 10));
            var impact = r.Events.FirstOrDefault(e => e.Kind == "impact" || e.Code == EventCodes.Impact);
            Assert.NotNull(impact);
            Assert.NotNull(r.Dense);
            var dense = r.Dense!;
            _out.WriteLine($"impact at {impact!.Time:0.000} s; main {r.Channels.Count} samples, dense {dense.Count} from {dense.Time(0):0.000} to {dense.Time(dense.Count - 1):0.000} s");

            // the fixed-rate channels keep their rate: 0.4 s at 100 Hz
            Assert.Equal(Settings(100, 10).SampleCount + 1, r.Channels.Count);
            for (int i = 1; i < r.Channels.Count; i++) Assert.Equal(0.01, r.Channels.Time(i) - r.Channels.Time(i - 1), 9);

            // the dense samples: a millisecond apart, starting after the impact, a window of 50 ms at least (more impacts extend it)
            Assert.True(dense.Count >= 50, "50 ms at 1 ms: " + dense.Count);
            Assert.True(dense.Time(0) > impact.Time - 1e-9);
            for (int i = 1; i < dense.Count; i++)
            {
                double gap = dense.Time(i) - dense.Time(i - 1);
                Assert.True(Math.Abs(gap - 0.001) < 1e-9 || gap > 0.0011, "a sub-step or the start of another window: " + gap);
            }

            // where a dense sample and a main sample fall at the same time, they read the same state, bit for bit
            var pz = r.Channels.Channels.First(c => c.Name.EndsWith("/pz", StringComparison.Ordinal));
            var dz = dense.Find(pz.Name)!;
            int shared = 0;
            for (int i = 0; i < dense.Count; i++)
            {
                int m = (int)Math.Round(dense.Time(i) * 100);
                if (m >= r.Channels.Count || Math.Abs(r.Channels.Time(m) - dense.Time(i)) > 1e-9) continue;
                Assert.Equal(pz[m], dz[i]);
                shared++;
            }

            Assert.True(shared >= 5, "frames shared with the main channels: " + shared);

            // the record keeps it
            string path = Path.Combine(Path.GetTempPath(), "rw-dense-" + Guid.NewGuid().ToString("N") + ".rwanalysis");
            try
            {
                r.Save(path);
                var back = AnalysisResult.Load(path);
                Assert.Equal(dense.Count, back.Dense!.Count);
                Assert.Equal(dz[dense.Count - 1], back.Dense.Find(pz.Name)![dense.Count - 1]);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void WithoutTheWindowNothingDenseIsKept()
        {
            var r = AnalysisRun.Run(Drop(), Settings(100, 1));
            Assert.Null(r.Dense);
        }

        /// <summary>
        /// Inside the window the dense values are the ones a run stepped at 1 ms all along gives: the same chunks (1 ms), so the
        /// same physics as far as the stepping before the window allowed (its 10 ms steps add their 1 ms chunks up in floating
        /// point, a last chunk 1e-18 s short) — the difference is shown, and kept far under a micrometre.
        /// </summary>
        [Fact]
        public void TheWindowMatchesARunAtTheFineStep()
        {
            var dense = AnalysisRun.Run(Drop(), Settings(100, 10));
            var fine = AnalysisRun.Run(Drop(), Settings(1000, 1));
            var name = dense.Channels.Channels.First(c => c.Name.EndsWith("/pz", StringComparison.Ordinal)).Name;
            var dz = dense.Dense!.Find(name)!;
            var fz = fine.Channels.Find(name)!;
            double worst = 0;
            int compared = 0;
            for (int i = 0; i < dense.Dense.Count; i++)
            {
                int m = (int)Math.Round(dense.Dense.Time(i) * 1000);
                if (m >= fine.Channels.Count || Math.Abs(fine.Channels.Time(m) - dense.Dense.Time(i)) > 1e-9) continue;
                worst = Math.Max(worst, Math.Abs(fz[m] - dz[i]));
                compared++;
            }

            _out.WriteLine($"{compared} samples compared, largest difference {worst:0.###e0} m");
            Assert.True(compared >= 50);
            Assert.True(worst < 1e-6, "the window as the fine run has it: " + worst);
        }
    }
}
