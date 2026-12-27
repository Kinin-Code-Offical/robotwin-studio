using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Jobs;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>[render-serit] A render's parts solved beside one another: as each alone to the last bit, in no more memory than one may take, and stopped together.</summary>
    public sealed class StressLanesTests
    {
        private readonly ITestOutputHelper _out;

        public StressLanesTests(ITestOutputHelper output) => _out = output;

        private static WorldDocument Parts()
        {
            var w = new WorldDocument { Title = "lanes" };
            for (int i = 0; i < 9; i++)
            {
                // three of each size, lying on the ground; the last falls on its corner
                double long_ = 0.06 + 0.02 * (i % 3);
                var o = w.AddBody(i % 2 == 0 ? "box" : "cylinder", long_, 0.04, 0.02, new WorldPose { X = 0.2 * i, Z = i == 8 ? 0.05 : 0 }, i < 5 ? "PLA" : "aluminium");
                if (i == 8) o.Pose.Pitch = 0.6;
            }

            return w;
        }

        [Fact]
        public void PartsComeOutTheSameBesideOneAnother()
        {
            AnalysisResult Of(int cores, List<(string Name, double At)>? told = null)
            {
                var w = Parts();
                var s = new AnalysisSettings { Duration = 0.25, OutputRate = 200, Stress = true, StressObjects = w.Objects.Select(o => o.Id).ToList(), StressInstants = 6, StressMethod = "tet", Cores = cores, Clock = 1.8e9 };
                return AnalysisRun.Run(w, s, null, default, (name, at) =>
                {
                    if (told != null && name.StartsWith("Gerilme", StringComparison.Ordinal)) lock (told) told.Add((name, at));
                });
            }

            Assert.Equal(1, StressLanes.For(1));
            Assert.Equal(1, StressLanes.For(6));
            Assert.Equal(4, StressLanes.For(24));
            var told = new List<(string Name, double At)>();
            AnalysisResult one = Of(1), many = Of(24, told);
            Assert.Equal(9, one.Stress.Count);
            Assert.Equal(one.Stress.Select(x => x.ObjectId), many.Stress.Select(x => x.ObjectId));
            for (int k = 0; k < one.Stress.Count; k++)
            {
                var (a, b) = (one.Stress[k], many.Stress[k]);
                Assert.NotEmpty(a.Frames);
                Assert.Equal(a.Notes, b.Notes);
                Assert.True(a.Nodes.SequenceEqual(b.Nodes), a.Name + ": its mesh");
                Assert.Equal(a.Frames.Count, b.Frames.Count);
                for (int f = 0; f < a.Frames.Count; f++)
                {
                    Assert.True(a.Frames[f].VonMises.SequenceEqual(b.Frames[f].VonMises), a.Name + ": stress " + f);
                    Assert.True(a.Frames[f].Displacement.SequenceEqual(b.Frames[f].Displacement), a.Name + ": give " + f);
                }
            }

            _out.WriteLine(string.Join("; ", told.Select(t => $"{t.Name} {t.At:F2}").Distinct().Take(12)));
            for (int i = 1; i < told.Count; i++) Assert.True(told[i].At >= told[i - 1].At - 1e-12, $"{told[i - 1].At} and then {told[i].At}");
            Assert.InRange(told[told.Count - 1].At, 0.999, 1.0000001);
        }

        /// <summary>And so do the pieces a glass strip breaks into: the same ones, in the same order.</summary>
        [Fact]
        public void PiecesComeOutTheSameBesideOneAnother()
        {
            AnalysisResult Of(int cores)
            {
                var w = new WorldDocument();
                w.Environment.Fracture = true;
                foreach (double x in new[] { -0.155, 0.155 }) w.AddBody("box", 0.01, 0.08, 0.1, new WorldPose { X = x }, "ÇELİK").IsStatic = true;
                var strip = w.AddBody("box", 0.4, 0.04, 0.003, new WorldPose { Z = 0.1 }, "CAM");
                w.AddBody("cylinder", 0.08, 0.08, 0.1, new WorldPose { X = 0.004, Y = 0.05, Z = 0.4, Roll = 90 }, "ÇELİK");
                return AnalysisRun.Run(w, new AnalysisSettings
                {
                    Preset = AnalysisPreset.Custom, Duration = 0.5, OutputRate = 100, Accuracy = AccuracyPreset.Standard, Firmware = false, Stress = true, StressObjects = new List<string> { strip.Id }, StressInstants = 4, Cores = cores,
                    Clock = 1.8e9
                });
            }

            AnalysisResult one = Of(1), many = Of(24);
            Assert.InRange(one.PieceStress.Count, 2, 100);
            Assert.Equal(one.PieceStress.Select(x => (x.Stress.Name, string.Join("+", x.Numbers))), many.PieceStress.Select(x => (x.Stress.Name, string.Join("+", x.Numbers))));
            for (int k = 0; k < one.PieceStress.Count; k++)
            {
                var (a, b) = (one.PieceStress[k].Stress, many.PieceStress[k].Stress);
                Assert.True(a.Nodes.SequenceEqual(b.Nodes), a.Name + ": its mesh");
                Assert.Equal(a.Notes, b.Notes);
                Assert.Equal(a.Frames.Count, b.Frames.Count);
                for (int f = 0; f < a.Frames.Count; f++) Assert.True(a.Frames[f].VonMises.SequenceEqual(b.Frames[f].VonMises), a.Name + ": stress " + f);
            }
        }

        /// <summary>Twelve parts of 60 where there is room for 100: one at a time, though four lanes are there; of 30, three. One that needs a second does not wait for it.</summary>
        [Theory]
        [InlineData(60, 1)]
        [InlineData(30, 3)]
        [InlineData(250, 1)]
        public void AFactorWaitsUntilThereIsRoom(long entries, int most)
        {
            var lanes = new StressLanes(100);
            int standing = 0, top = 0, done = 0;
            var turns = Enumerable.Range(0, 12).Select(k => (Action<StressLanes.Lane, CancellationToken>)((lane, stop) =>
            {
                Assert.True(lane.Factor(entries, () => true, stop));
                int now = Interlocked.Increment(ref standing);
                lock (lanes) top = Math.Max(top, now);
                Thread.Sleep(10);
                Interlocked.Decrement(ref standing);
                if (k % 4 == 0) lane.Factor(entries, () => true, stop);   // its finer mesh
                Interlocked.Increment(ref done);
            })).ToArray();
            Assert.True(Task.Run(() => lanes.Run(turns, 4, default)).Wait(TimeSpan.FromMinutes(1)), "they wait for one another");
            Assert.Equal(12, done);
            Assert.InRange(top, 1, most);
            Assert.True(lanes.Fullest <= Math.Max(100, entries) + 4 * entries);
        }

        [Fact]
        public void TheFirstThatFailsStopsTheOthersAndComesOutAsItself()
        {
            int begun = 0;
            var turns = Enumerable.Range(0, 40).Select(k => (Action<StressLanes.Lane, CancellationToken>)((lane, stop) =>
            {
                Interlocked.Increment(ref begun);
                if (k == 2) throw new InvalidOperationException("the third");
                stop.WaitHandle.WaitOne(TimeSpan.FromSeconds(30));
                stop.ThrowIfCancellationRequested();
            })).ToArray();
            var ex = Assert.Throws<InvalidOperationException>(() => new StressLanes(100).Run(turns, 4, default));
            Assert.Equal("the third", ex.Message);
            Assert.InRange(begun, 3, 8);

            using var cancel = new CancellationTokenSource();
            cancel.CancelAfter(50);
            Assert.ThrowsAny<OperationCanceledException>(() => new StressLanes(100).Run(turns.Skip(3).ToArray(), 4, cancel.Token));
        }

        /// <summary>[iptal-serit] Stopped before the first of them began: that is told, not taken for all of them done.</summary>
        [Fact]
        public void StoppedBeforeItBeganIsStoppedNotDone()
        {
            using var cancel = new CancellationTokenSource();
            cancel.Cancel();
            int begun = 0;
            Assert.ThrowsAny<OperationCanceledException>(() => new StressLanes(100).Run(new Action<StressLanes.Lane, CancellationToken>[] { (_, _) => begun++, (_, _) => begun++ }, 2, cancel.Token));
            Assert.Equal(0, begun);
        }
    }
}
