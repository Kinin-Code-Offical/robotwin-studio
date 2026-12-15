using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Analysis.Jobs;
using RobotTwin.CoreSim.Analysis.Reports;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [hf-render] The mesh a part gets on Automatic accuracy: finer where it works hardest until its largest stress stands, the one
    /// it had where that decides nothing, and a word where no mesh settles it. And a part's instants put together from a few solutions.
    /// </summary>
    public sealed class MeshSettleTests
    {
        private readonly ITestOutputHelper _out;

        public MeshSettleTests(ITestOutputHelper output) => _out = output;

        private static PartGeometry Part(Solid solid, string shape = "box") => new PartGeometry
        {
            ObjectId = "O1", Name = "parça", Solid = solid, MaterialName = "PLA", Size = solid.Bounds.Size / 2, Shape = shape, Mass = 0.02
        };

        private static AnalysisSettings Settings(bool auto, int cells = 700, int instants = 1) => new AnalysisSettings { StressMethod = "tet", StressTargetCells = cells, StressInstants = instants, AutoMesh = auto };

        private static LoadSample Push(double time, params (Vec3 At, Vec3 Force)[] forces)
        {
            var ls = new LoadSample { Time = time };
            foreach (var (at, force) in forces) ls.Loads.Add((at, force, LoadSample.KindContact));
            return ls;
        }

        /// <summary>A thin plate knocked at its corner: the load's place is finer than its elements, which read a third of the stress.</summary>
        [Fact]
        public void APartThatWorksHardIsMeshedFinerWhereItDoes()
        {
            var plate = Part(Solid.Box(new Vec3(0.1, 0.05, 0.003)));
            var load = new[] { Push(0, (new Vec3(0.05, 0.025, 0), new Vec3(-6, 0, 0))) };
            var coarse = StressJob.Run(plate, Settings(false), load, default);
            var own = StressJob.Run(plate, Settings(true), load, default);
            var fine = StressJob.Run(plate, Settings(true, 3000), load, default);
            double a = coarse.Frames[0].MaxVonMises, b = own.Frames[0].MaxVonMises, c = fine.Frames[0].MaxVonMises;
            _out.WriteLine($"{a / 1e6:F2} MPa on {coarse.NodeCount} nodes, {b / 1e6:F2} on {own.NodeCount} (changes {own.MeshChange:P1}), {c / 1e6:F2} on {fine.NodeCount}; holds {own.Frames[0].MinSafetyFactor:F1} times over");
            foreach (var n in own.Notes) _out.WriteLine("  " + n);
            Assert.True(own.MeshChosen && own.MeshSettled);
            Assert.InRange(own.MeshChange, 0, AnalysisRun.AutoLoad);
            Assert.True(a < 0.6 * c);
            Assert.InRange(b / c, 0.92, 1.08);
            Assert.True(own.NodeCount < fine.NodeCount);
        }

        /// <summary>Where the figure decides nothing the mesh is left as it was: a part that hardly works, and one that gives way on any mesh.</summary>
        [Theory]
        [InlineData(0.05)]
        [InlineData(400)]
        public void WhereTheFigureDecidesNothingTheMeshIsLeft(double force)
        {
            var plate = Part(Solid.Box(new Vec3(0.1, 0.05, 0.003)));
            var load = new[] { Push(0, (new Vec3(0.05, 0.025, 0), new Vec3(-force, 0, 0))) };
            var own = StressJob.Run(plate, Settings(true), load, default);
            Assert.False(own.MeshChosen);
            Assert.True(double.IsNaN(own.MeshChange));
            Assert.Equal(StressJob.Run(plate, Settings(false), load, default).NodeCount, own.NodeCount);
        }

        /// <summary>A bracket pulled open has no largest stress at its sharp inside corner: every finer mesh reads more, and the result says so.</summary>
        [Fact]
        public void ASharpInsideCornerDoesNotSettleAndSaysSo()
        {
            var bracket = Part(Solid.Box(new Vec3(0.06, 0.02, 0.06)).Minus(Solid.Box(new Vec3(-0.018, -0.02, -0.018), new Vec3(0.04, 0.02, 0.04))), "hull");
            var load = new[] { Push(0, (new Vec3(0.025, 0, -0.018), new Vec3(0, 0, -60)), (new Vec3(-0.018, 0, 0.025), new Vec3(-60, 0, 0))) };
            var own = StressJob.Run(bracket, Settings(true), load, default);
            _out.WriteLine($"changes {own.MeshChange:P1}, {own.Frames[0].MaxVonMises / 1e6:F1} MPa, holds {own.Frames[0].MinSafetyFactor:F1} times over");
            foreach (var n in own.Notes) _out.WriteLine("  " + n);
            Assert.True(own.MeshChosen && !own.MeshSettled);
            ValidationRecord.Row("fem.sharp-corner", (1 - Math.Pow(2, -0.4555)) * 100, own.MeshChange * 100, "%", 1, 1);
            Assert.InRange(own.MeshChange, 0.25, 0.29);   // 1 − 2^−0.4555, the right-angled corner's own
            Assert.Equal(StressJob.Run(bracket, Settings(false), load, default).NodeCount, own.NodeCount);
            var r = new AnalysisResult();
            r.Stress.Add(own);
            var item = AccuracyReport.Of(r).Single();
            Assert.True(item.Chosen && !item.Settled && item.Verdict == AccuracyVerdict.Sensitive);
        }

        /// <summary>Thirty loads made of four are solved four times: the vectors given back are the loads to a thousandth, and the frames are each instant's own.</summary>
        [Fact]
        public void InstantsArePutTogetherFromTheFewLoadsTheyAreMadeOf()
        {
            var rng = new Random(7);
            var basis = Enumerable.Range(0, 4).Select(_ => Enumerable.Range(0, 500).Select(_ => rng.NextDouble() - 0.5).ToArray()).ToArray();
            var loads = Enumerable.Range(0, 30).Select(_ =>
            {
                var c = basis.Select(_ => rng.NextDouble() - 0.5).ToArray();
                return Enumerable.Range(0, 500).Select(i => c.Select((x, k) => x * basis[k][i]).Sum()).ToArray();
            }).ToArray();
            var (few, share) = StressJob.Spanning(loads);
            Assert.Equal(4, few.Count);
            for (int k = 0; k < loads.Length; k++)
                for (int i = 0; i < 500; i++) Assert.Equal(loads[k][i], few.Select((q, j) => share[k][j] * q[i]).Sum(), 2e-2 * loads[k].Max(Math.Abs));

            var bar = Part(Solid.Box(new Vec3(0.1, 0.02, 0.01)));
            var swing = Enumerable.Range(0, 12).Select(i => Push(0.01 * i, (new Vec3(0.045, 0, 0.005), new Vec3(0, 3 * Math.Sin(i), -2 - Math.Cos(2 * i))), (new Vec3(-0.045, 0, -0.005), new Vec3(0, 0, 2 + 0.1 * i)))).ToArray();
            var all = StressJob.Run(bar, Settings(false, 700, 12), swing, default);
            foreach (var frame in all.Frames)
            {
                var alone = StressJob.Run(bar, Settings(false), new[] { swing[(int)Math.Round(frame.Time * 100)] }, default).Frames[0];
                Assert.InRange(frame.MaxVonMises / alone.MaxVonMises, 0.998, 1.002);
                Assert.InRange(frame.MaxDisplacement / alone.MaxDisplacement, 0.998, 1.002);
                Assert.Equal(alone.TotalLoad, frame.TotalLoad, 9);
            }
        }
    }
}
