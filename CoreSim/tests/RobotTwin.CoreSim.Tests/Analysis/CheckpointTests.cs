using System;
using System.IO;
using System.Linq;
using System.Threading;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [r-simulasyon] A long render written to a checkpoint as it goes and carried on from it after it was cut short: the
    /// world run again with the same seed, unrecorded, to the checkpoint, then recorded on — the same record bit for bit as a
    /// render never cut. A checkpoint of another world is refused.
    /// </summary>
    public sealed class CheckpointTests
    {
        private readonly ITestOutputHelper _out;

        public CheckpointTests(ITestOutputHelper output) => _out = output;

        private static WorldDocument Drop(double height = 0.10)
        {
            var w = new WorldDocument { Title = "Düşen bilye" };
            w.AddBody("sphere", 0.03, 0.03, 0.03, new WorldPose { Z = height }, "ÇELİK");
            w.AddBody("box", 0.04, 0.04, 0.04, new WorldPose { X = 0.1, Z = 0.2 }, "AHŞAP");
            return w;
        }

        private static AnalysisSettings Settings() => new AnalysisSettings
        {
            Duration = 0.4, OutputRate = 100, Firmware = false, RecordCircuit = false, RecordNodes = false, CheckpointEvery = 0.1
        };

        [Fact]
        public void ACarriedOnRenderIsTheUncutOneBitForBit()
        {
            var whole = AnalysisRun.Run(Drop(), Settings());
            string path = Path.Combine(Path.GetTempPath(), "rw-ck-" + Guid.NewGuid().ToString("N") + ".rwanalysis");
            try
            {
                // cut short past 0.3 s: its last checkpoint is at 0.3 s
                using var stop = new CancellationTokenSource();
                var cut = AnalysisRun.Run(Drop(), Settings(), null, stop.Token, (phase, p) =>
                {
                    if (phase == "Kayıt" && p >= 0.75) stop.Cancel();
                }, path);
                Assert.True(cut.Cancelled);
                var ck = AnalysisResult.Load(path).Checkpoint!;
                _out.WriteLine($"checkpoint at sample {ck["sample"]}, {ck["time"]} s; whole run {whole.Channels.Count} samples, {whole.Events.Count} events, dense {whole.Dense?.Count ?? 0}");
                Assert.Equal(30, (int)ck["sample"]!);

                var carried = AnalysisRun.Resume(Drop(), path);
                Assert.False(carried.Cancelled);
                Assert.Null(carried.Checkpoint);
                Assert.Equal(whole.Channels.Count, carried.Channels.Count);
                Assert.Equal(whole.Channels.Channels.Count, carried.Channels.Channels.Count);
                foreach (var c in whole.Channels.Channels)
                {
                    var d = carried.Channels.Find(c.Name);
                    Assert.NotNull(d);
                    for (int i = 0; i < c.Count; i++)
                        Assert.True(c[i].Equals(d![i]), $"{c.Name}[{i}]: {c[i]:R} vs {d[i]:R}");
                }

                for (int i = 0; i < whole.Channels.Count; i++) Assert.Equal(whole.Channels.Time(i), carried.Channels.Time(i));
                foreach (var kv in whole.Shake!.Velocity) Assert.Equal(kv.Value, carried.Shake!.Velocity[kv.Key]);   // [titresim-ornek]
                Assert.Equal(whole.Events.Select(e => (e.Time, e.Kind, e.Message)), carried.Events.Select(e => (e.Time, e.Kind, e.Message)));
                Assert.Equal(whole.Dense?.Count ?? 0, carried.Dense?.Count ?? 0);
                if (whole.Dense is { } dense)
                    foreach (var c in dense.Channels)
                        Assert.True(c.ToArray().SequenceEqual(carried.Dense!.Find(c.Name)!.ToArray()), "dense " + c.Name);

                // another world (the ball dropped from higher) does not take this checkpoint
                var refused = Assert.Throws<InvalidOperationException>(() => AnalysisRun.Resume(Drop(0.12), path));
                _out.WriteLine(refused.Message);
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
