using System;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [render-yeni-fizik] The render records the magnetic field for its replay: two N42 discs give a frame every tenth of a
    /// second, lines closing from pole to pole, a strength map strongest at the magnets, all kept with the result; a world
    /// with no magnet records none.
    /// </summary>
    public class FieldTrackTests
    {
        private readonly ITestOutputHelper _out;

        public FieldTrackTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void MagnetsFieldIsRecordedAndKept()
        {
            var w = new WorldDocument();
            foreach (double x in new[] { -0.03, 0.03 })
            {
                var disc = w.AddBody("cylinder", 0.02, 0.02, 0.01, new WorldPose { X = x, Z = 0.06 }, "PLA");
                disc.IsStatic = true;
                disc.Parameters[WorldPhysics.MagnetKey] = "N42";
            }

            var s = new AnalysisSettings { Preset = AnalysisPreset.Custom, Duration = 0.5, OutputRate = 100, Accuracy = AccuracyPreset.Fast, Firmware = false };
            var r = AnalysisRun.Run(w, s);
            Assert.NotNull(r.Field);
            var track = r.Field!;
            var f = track.Frames[^1];
            _out.WriteLine($"{track.Frames.Count} frames, {f.Lines.Count} lines, peak {f.Peak * 1000:F1} mT, map {f.Map.Length} points");
            Assert.InRange(track.Frames.Count, 5, 7);   // 0, 0.1 … 0.5 s
            Assert.Equal(16, f.Lines.Count);            // eight through each magnet
            Assert.Equal(FieldTrack.MapSize * FieldTrack.MapSize, f.Map.Length);
            Assert.InRange(f.Peak, 1e-3, 2);            // millitesla to a tesla near an N42 disc
            // the map is strongest under the magnets, weakest at its corners
            int n = FieldTrack.MapSize;
            Assert.True(f.Map.Max() > 100 * Math.Min(f.Map[0], f.Map[n * n - 1]));

            string path = Path.Combine(Path.GetTempPath(), "rw-field-" + Guid.NewGuid().ToString("N") + ".rwrender");
            try
            {
                r.Save(path);
                var back = AnalysisResult.Load(path).Field;
                Assert.NotNull(back);
                Assert.Equal(track.Frames.Count, back!.Frames.Count);
                Assert.Equal(track.Times, back.Times);
                Assert.Equal(f.Lines[3], back.Frames[^1].Lines[3]);
                Assert.Equal(f.Map, back.Frames[^1].Map);
                Assert.Equal(track.FrameAt(0.25), back.FrameAt(0.25));
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }

            var plain = new WorldDocument();
            plain.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { Z = 0.03 }, "PLA");
            Assert.Null(AnalysisRun.Run(plain, s).Field);
        }

        /// <summary>
        /// The glowing-wire world's render keeps what the replay shows of its wires: each cable's copper temperature and
        /// insulation (the thin one's softens and smokes), and the magnetic force the loop's currents put on its cables.
        /// </summary>
        [Fact]
        public void WiresHeatAndTheForcesOnThemAreRecorded()
        {
            var w = WorldExamples.GlowingWire(RobotTwin.CoreSim.Design.PartLibrary.Default);
            var thin = w.Cables.First(c => c.Awg >= 30);
            var s = new AnalysisSettings { Preset = AnalysisPreset.Custom, Duration = 0.6, OutputRate = 100, Accuracy = AccuracyPreset.Fast, Firmware = false };
            var r = AnalysisRun.Run(w, s, new RobotTwin.CoreSim.Automation.ApproximateGeometry(w, RobotTwin.CoreSim.Design.PartLibrary.Default) { Pins = true });   // the cables as ropes between their pins
            var store = r.Channels;
            var temp = store.Find("dev/cable:" + thin.Id + ":T");
            var ins = store.Find("dev/cable:" + thin.Id + ":INS");
            Assert.NotNull(temp);
            Assert.NotNull(ins);
            double hot = temp!.Where(double.IsFinite).Max(), state = ins!.Where(double.IsFinite).Max();
            var forces = store.Channels.Where(c => c.Name.StartsWith("cablef/", StringComparison.Ordinal)).ToList();
            double force = forces.SelectMany(c => c).Where(double.IsFinite).DefaultIfEmpty(0).Max();
            _out.WriteLine($"thin cable: {hot:F0} °C, insulation state {state}; {forces.Count} cables with a magnetic force, at most {force * 1000:F2} mN");
            Assert.True(hot > 200);
            Assert.True(state >= 2);   // smoking
            Assert.NotEmpty(forces);
            Assert.True(force > 0);
        }
    }
}
