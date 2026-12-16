using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [oto-incelik] With its step Automatic accuracy makes what else a result hangs on finer: the pieces a flexible body is cut into and the cells of the
    /// air over a liquid that steams. It went by the step alone, and called a body of ten pieces settled whatever ten pieces gave.
    /// </summary>
    public sealed class AutoRefineTests
    {
        private readonly ITestOutputHelper _out;

        public AutoRefineTests(ITestOutputHelper output) => _out = output;

        private static WorldObject Sheet(WorldDocument w, double wide, double thick)
        {
            var o = w.AddBody("box", 0.2, wide, thick, new WorldPose { Z = 0.1 }, "ALÜMİNYUM");
            o.IsStatic = true;
            o.MassKg = 2700 * 0.2 * wide * thick;
            o.Parameters[WorldPhysics.FlexKey] = "true";
            return o;
        }

        [Fact]
        public void ABodyIsCutFinerAndStaysWhatItIs()
        {
            var w = new WorldDocument();
            var (strip, plate, asked) = (Sheet(w, 0.02, 0.001), Sheet(w, 0.15, 0.001), Sheet(w, 0.02, 0.001));
            asked.Parameters[WorldPhysics.FlexSegmentsKey] = "7";
            var fine = WorldPhysics.Refined(w, 2);
            int Pieces(WorldDocument d, WorldObject o) => WorldPhysics.FlexPieceSizes(d.Find(o.Id)!)!.Count;
            Assert.Equal((11, 21), (Pieces(w, strip), Pieces(fine, strip)));
            Assert.Equal((7 * 5, 13 * 10), (Pieces(w, plate), Pieces(fine, plate)));
            Assert.Equal((8, 8), (Pieces(w, asked), Pieces(fine, asked)));
            Assert.False(strip.Parameters.ContainsKey(WorldPhysics.FlexSegmentsKey), "the world itself is left as it is");

            // a thick slab is a plate only while its cells are wider than twice its thickness
            var thick = new WorldDocument();
            var slab = Sheet(thick, 0.15, 0.012);
            Assert.NotNull(WorldPhysics.FlexPlateFor(slab, WorldPhysics.FlexSize(slab)));
            Assert.NotNull(WorldPhysics.FlexPlateFor(WorldPhysics.Refined(thick, 3).Find(slab.Id)!, WorldPhysics.FlexSize(slab)));

            // a replay of the finer one draws as many pieces, on the world's own object
            foreach (var o in new[] { strip, plate })
            {
                var sizes = WorldPhysics.FlexPieceSizes(o, Pieces(fine, o))!;
                Assert.Equal(WorldPhysics.FlexPieceSizes(fine.Find(o.Id)!)!, sizes);
                Assert.Equal(o.SizeX * o.SizeY * o.SizeZ, sizes.Sum(s => s.X * s.Y * s.Z), 12);
            }
        }

        [Fact]
        public void ABendingPlateIsCutFinerUntilItsBendSettles()
        {
            var w = new WorldDocument { Title = "Levha" };
            var o = Sheet(w, 0.15, 0.001);
            AnalysisSettings Settings(AccuracyPreset a, double refine) => new AnalysisSettings
            {
                Preset = AnalysisPreset.Custom, Duration = 0.12, OutputRate = 1000, Accuracy = a, Refine = refine, Firmware = false
            };
            double Most(AnalysisResult r, string kind) => r.Channels.Find("flex/" + o.Id + "/" + kind)!.ToArray().Max(Math.Abs);
            var auto = AnalysisRun.Run(w, Settings(AccuracyPreset.Auto, 1));
            var finest = AnalysisRun.Run(w, Settings(AccuracyPreset.Reference, 3));
            int pieces = AnalysisRun.RecordedFlexPieces(auto.Channels, o.Id, 5)!.Count;
            _out.WriteLine($"{auto.Settings.Accuracy}, cut {auto.Settings.Refine}× finer, {pieces} pieces: tip {Most(auto, "tip"):F3} mm, {Most(auto, "stress"):F2} MPa; the finest {Most(finest, "tip"):F3} mm, {Most(finest, "stress"):F2} MPa; left between its last two {auto.StepCheck!.LoadRelative:P1} ({auto.StepCheck.LoadObject})");
            Assert.True(auto.StepCheck is { Chosen: true, Settled: true });
            Assert.True(auto.Settings.Refine > 1 && pieces > WorldPhysics.FlexPieceSizes(o)!.Count);
            Assert.NotNull(WorldPhysics.FlexPieceSizes(o, pieces));
            Assert.InRange(Most(auto, "tip") / Most(finest, "tip"), 0.95, 1.05);
            Assert.InRange(Most(auto, "stress") / Most(finest, "stress"), 0.9, 1.1);
        }

        [Fact]
        public void TheSteamingAirsCellsAreFiner()
        {
            int Cells(double finer)
            {
                var w = WorldExamples.SteamLid(PartLibrary.Default);
                var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null, new WorldPhysics.LiquidQuality { AirCells = finer });
                for (int i = 0; i < 400 && p.Steam.Count == 0; i++) p.Advance(1e-3, null);
                var air = p.Steam.Single();
                return air.Nx * air.Ny * air.Nz;
            }

            int own = Cells(1), fine = Cells(2);
            _out.WriteLine($"{own} cells, {fine} twice as fine");
            Assert.InRange(fine / (double)own, 2.5, 8);
            Assert.Equal(1.5, new AnalysisSettings { Refine = 1.5 }.LiquidQuality.AirCells);
            Assert.Equal(2, AnalysisSettings.FromJson(new AnalysisSettings { Refine = 2 }.ToJson()).Refine);
        }
    }
}
