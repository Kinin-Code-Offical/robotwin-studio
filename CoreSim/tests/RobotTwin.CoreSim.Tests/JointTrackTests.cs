using System;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[r-cesit-2] The render's force flow: what a joint carries, frame by frame.</summary>
    public class JointTrackTests
    {
        [Fact]
        public void AHangingBlocksJointCarriesItsWeight()
        {
            var w = new WorldDocument();
            var block = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { Z = 0.3 }, "ÇELİK");
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Name = "Askı", ObjectA = block.Id, ObjectB = null, Kind = WorldJointKind.Fixed, AnchorZ = 0.325 });
            var s = new AnalysisSettings { Preset = AnalysisPreset.Custom, Duration = 0.5, OutputRate = 100, Accuracy = AccuracyPreset.Fast, Firmware = false };
            var r = AnalysisRun.Run(w, s);
            Assert.NotNull(r.Joints);
            var track = r.Joints!;
            Assert.True(track.Frames.Count > 10, $"{track.Frames.Count} frames");

            // held from the world: the load comes from the ground ("") into the block, upwards, its weight
            var last = track.Frames[^1].Single(l => l.Child == block.Id);
            Assert.Equal(string.Empty, last.Parent);
            double weight = 0.05 * 0.05 * 0.05 * 7850 * 9.81;
            Assert.InRange(last.Force.Z, 0.9 * weight, 1.1 * weight);
            Assert.True(Math.Abs(last.Force.X) + Math.Abs(last.Force.Y) < 0.05 * weight, $"sideways {last.Force.X:0.###}, {last.Force.Y:0.###} N");
            Assert.InRange(last.Anchor.Z, 0.31, 0.34);
            Assert.InRange(track.Peak, 0.9 * weight, 3 * weight);

            // kept with the result
            string path = Path.Combine(Path.GetTempPath(), "rw-joints-" + Guid.NewGuid().ToString("N") + ".rwrender");
            try
            {
                r.Save(path);
                var back = AnalysisResult.Load(path);
                Assert.NotNull(back.Joints);
                Assert.Equal(track.Frames.Count, back.Joints!.Frames.Count);
                var b = back.Joints.Frames[^1].Single(l => l.Child == block.Id);
                Assert.Equal(last.Joint, b.Joint);
                Assert.Equal(last.Force.Z, b.Force.Z, 3);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }
    }
}
