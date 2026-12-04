using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kumas-zar] A render records a cloth's particles, so its replay draws the sheet as it was: a tablecloth dropped over a
    /// table is recorded flat at the start and draped (its corners well below the table's top) at the end, on the grid the
    /// world laid it out with.
    /// </summary>
    public class ClothReplayTests
    {
        private readonly ITestOutputHelper _out;

        public ClothReplayTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void ARenderRecordsTheTableclothAsItDrapes()
        {
            var w = new WorldDocument();
            var table = w.AddBody("box", 0.4, 0.4, 0.7, new WorldPose(), "wood");
            table.IsStatic = true;
            var cloth = w.AddBody("box", 0.7, 0.7, 0.0003, new WorldPose { Z = 0.72 }, "fabric");
            cloth.MassKg = 0.15 * 0.7 * 0.7;
            cloth.Parameters[WorldPhysics.ClothKey] = "true";
            cloth.Parameters["cloth.cells"] = "12";
            var s = new AnalysisSettings { Preset = AnalysisPreset.Custom, Duration = 1.0, OutputRate = 50, Accuracy = AccuracyPreset.Fast, Firmware = false };
            var r = AnalysisRun.Run(w, s);
            int last = r.Channels.Count - 1;
            var first = AnalysisRun.RecordedCloth(r.Channels, cloth.Id, 0);
            var end = AnalysisRun.RecordedCloth(r.Channels, cloth.Id, last);
            Assert.NotNull(first);
            Assert.NotNull(end);
            Assert.Equal(13, end!.Value.Nx);
            Assert.Equal(13, end.Value.Ny);
            double Lowest(float[] xyz) => Enumerable.Range(0, xyz.Length / 3).Min(k => xyz[3 * k + 2]);
            _out.WriteLine($"lowest particle: {Lowest(first!.Value.Positions) * 1000:F0} mm at the start, {Lowest(end.Value.Positions) * 1000:F0} mm after {r.Channels.Time(last):F2} s");
            Assert.True(Lowest(first.Value.Positions) > 0.7, "recorded flat over the table at the start");
            Assert.True(Lowest(end.Value.Positions) < 0.6, "recorded draped at the end");
        }
    }
}
