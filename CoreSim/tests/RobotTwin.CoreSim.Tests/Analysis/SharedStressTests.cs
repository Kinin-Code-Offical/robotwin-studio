using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Analysis.Jobs;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [r-simulasyon] A part's stress instants shared by the cores: the frames are the same bit for bit on one core or many,
    /// for the tetrahedra (blocks of instants, each block's solver started from zero) and for the beam (each instant its own).
    /// </summary>
    public sealed class SharedStressTests
    {
        private readonly ITestOutputHelper _out;

        public SharedStressTests(ITestOutputHelper output) => _out = output;

        private static LoadSample[] Loads(int n)
        {
            var list = new LoadSample[n];
            for (int i = 0; i < n; i++)
            {
                var ls = new LoadSample { Time = i * 0.01, Gravity = new Vec3(0, 0, -9.81) };
                // a tip load that swings and grows: every instant a different problem
                double a = 0.5 + 0.1 * i;
                ls.Loads.Add((new Vec3(0.045, 0, 0), new Vec3(0, a * Math.Sin(i), -a), LoadSample.KindContact));
                list[i] = ls;
            }

            return list;
        }

        private static PartGeometry Part(double length) => new PartGeometry
        {
            ObjectId = "O1", Name = "kiriş", Solid = new BoxSolid(new Vec3(-length / 2, -0.01, -0.005), new Vec3(length / 2, 0.01, 0.005)), MaterialName = "ALÜMİNYUM",
            IsStatic = true, Size = new Vec3(length, 0.02, 0.01), Shape = "box", Mass = 0.054
        };

        [Theory]
        [InlineData("tet")]
        [InlineData("beam")]
        public void OneCoreAndManyGiveTheSameFrames(string method)
        {
            var loads = Loads(30);
            var one = StressJob.Run(Part(0.1), new AnalysisSettings { StressMethod = method, StressElementSize = 0.004, StressInstants = 10, Cores = 1 }, loads, default);
            var many = StressJob.Run(Part(0.1), new AnalysisSettings { StressMethod = method, StressElementSize = 0.004, StressInstants = 10, Cores = 6 }, loads, default);
            _out.WriteLine($"{method}: {one.Frames.Count} frames, max σ {one.Frames.Max(f => f.MaxVonMises) / 1e6:0.###} MPa");
            Assert.Equal(10, one.Frames.Count);
            Assert.Equal(one.Frames.Count, many.Frames.Count);
            for (int k = 0; k < one.Frames.Count; k++)
            {
                Assert.Equal(one.Frames[k].Time, many.Frames[k].Time);
                Assert.Equal(one.Frames[k].MaxVonMises, many.Frames[k].MaxVonMises);
                Assert.True(one.Frames[k].VonMises.SequenceEqual(many.Frames[k].VonMises), "frame " + k + " bit for bit");
                Assert.True(one.Frames[k].Displacement.SequenceEqual(many.Frames[k].Displacement));
            }

            // in time order, as the loads were
            Assert.True(one.Frames.Zip(one.Frames.Skip(1), (a, b) => a.Time < b.Time).All(x => x));
        }
    }
}
