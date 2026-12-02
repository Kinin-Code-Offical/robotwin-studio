using System;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[r-cesit-2] The render's contacts: where a dropped block touches the floor, and its landing's peak between frames.</summary>
    public class ContactTrackTests
    {
        [Fact]
        public void ADroppedBlockTouchesDownAndItsImpactIsKept()
        {
            var w = new WorldDocument();
            var block = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { Z = 0.035 }, "ÇELİK");
            var s = new AnalysisSettings { Preset = AnalysisPreset.Custom, Duration = 1.5, OutputRate = 200, Accuracy = AccuracyPreset.Fast, Firmware = false };
            var r = AnalysisRun.Run(w, s);
            Assert.NotNull(r.Contacts);
            var track = r.Contacts!;
            Assert.True(track.Frames.Count > 10, $"{track.Frames.Count} frames");

            // resting at the end: its contacts on the floor at z ≈ 0, pushing it up with about its weight
            var last = track.Frames[^1].Where(t => t.A == block.Id && t.Impact == 0).ToArray();
            Assert.NotEmpty(last);
            Assert.All(last, t => Assert.InRange(t.Point.Z, -0.003, 0.003));
            double weight = 0.05 * 0.05 * 0.05 * 7850 * 9.81;
            double up = last.Sum(t => t.Force.Z);
            Assert.InRange(up, 0.8 * weight, 1.2 * weight);

            // its landing: an impact far harder than its weight, kept although it lasted less than a frame
            var impacts = track.Frames.SelectMany(f => f).Where(t => t.Impact > 0 && t.A == block.Id).ToArray();
            Assert.NotEmpty(impacts);
            Assert.True(impacts.Max(t => t.Impact) > 5 * weight, $"hardest impact {impacts.Max(t => t.Impact):0.#} N, weight {weight:0.##} N");

            // kept with the result
            string path = Path.Combine(Path.GetTempPath(), "rw-contacts-" + Guid.NewGuid().ToString("N") + ".rwrender");
            try
            {
                r.Save(path);
                var back = AnalysisResult.Load(path);
                Assert.NotNull(back.Contacts);
                Assert.Equal(track.Frames.Count, back.Contacts!.Frames.Count);
                Assert.Equal(track.Frames[^1].Length, back.Contacts.Frames[^1].Length);
                Assert.Equal(track.Frames[^1][0].A, back.Contacts.Frames[^1][0].A);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }
    }
}
