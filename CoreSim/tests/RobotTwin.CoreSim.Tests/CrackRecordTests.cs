using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[catlak-kayit] The cracks that stop in parts, in a recording and in the API's pictures: Analysis/BreakTrack.Cracks.cs.</summary>
    public class CrackRecordTests
    {
        private readonly ITestOutputHelper _out;

        public CrackRecordTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, JsonObject? p = null) => s.Call(method, p ?? new JsonObject())!;

        /// <summary>A clamped concrete bar with a steel block over its end.</summary>
        private static ApiSession Bar(double gap)
        {
            var s = new ApiSession();
            Ok(s, "world.load", JsonNode.Parse("{\"example\":\"empty\",\"world\":true,\"environment\":{\"fracture\":true}}")!.AsObject());
            Ok(s, "world.edit", JsonNode.Parse("""
                {"ops":[
                  {"op":"add_body","shape":"box","name":"block","size":[0.05,0.05,0.05],"position":[-0.025,0,1],"material":"ÇELİK","fixed":true},
                  {"op":"add_body","shape":"box","name":"bar","size":[0.05,0.012,0.01],"position":[0.025,0,1.02],"material":"BETON"},
                  {"op":"add_body","shape":"box","name":"hammer","size":[0.01,0.01,0.01],"position":[0.045,0,
                """ + (1.03 + gap).ToString(System.Globalization.CultureInfo.InvariantCulture) + """
                ],"mass_g":200,"material":"ÇELİK"},
                  {"op":"join","a":"bar","b":"block","kind":"fixed"}]}
                """)!.AsObject());
            return s;
        }

        private static JsonObject Look(double? time, string style)
        {
            var p = JsonNode.Parse("{\"eye\":[0.004,-0.03,1.034],\"target\":[0.003,0,1.027],\"width\":160,\"height\":120,\"fov_deg\":40,\"shadows\":false}")!.AsObject();
            if (time is { } t) p["time"] = t;
            p["style"] = style;
            return p;
        }

        /// <summary>The pixels darker than the bar around them: a crack's line.</summary>
        private static int Dark(JsonNode picture)
        {
            var px = Convert.FromBase64String((string)picture["data"]!);
            return Enumerable.Range(0, px.Length / 3).Count(i => px[3 * i] + px[3 * i + 1] + px[3 * i + 2] < 120);
        }

        /// <summary>A recording has the crack from the blow on, where the running world has it; a saved one opened again reads the same, and both are drawn with it.</summary>
        [Fact]
        public void ARecordingKeepsTheCrack()
        {
            const double gap = 0.0025;
            using var s = Bar(gap);
            Ok(s, "analysis.run", new JsonObject { ["seconds"] = 0.08, ["accuracy"] = "standard", ["rate"] = 500 });
            string path = Path.Combine(Path.GetTempPath(), "rw-crack-" + Guid.NewGuid().ToString("N") + AnalysisResult.Extension);
            try
            {
                Ok(s, "analysis.save", new JsonObject { ["path"] = path });
                var track = AnalysisResult.Load(path).Breaks;
                Assert.NotNull(track);
                string bar = ((WorldRunner)s.Runner!).World.Objects.Single(o => o.Name == "bar").Id;
                double at = track!.CrackedAt(bar)!.Value, falls = Math.Sqrt(2 * gap / 9.81);
                _out.WriteLine($"cracked at {at * 1000:0.0} ms, the block lands at {falls * 1000:0.0} ms; {track.CrackStages.Count} stages");
                Assert.InRange(at, falls, falls + 0.004);
                Assert.Null(track.BrokeAt(bar));
                Assert.Null(track.CrackedAt("block"));

                // where it is: across the bar at its clamp, from the top down
                var stands = (Position: new Vec3(0.025, 0, 1.02), Orientation: Quat.Identity);
                Assert.Null(track.CracksAt(bar, at - 1e-4, stands));
                var crack = Assert.Single(track.CracksAt(bar, 0.08, stands)!);
                var points = crack.Lines.SelectMany(l => new[] { l.From, l.To }).Select(v => crack.Position + crack.Orientation.Rotate(v)).ToList();
                double top = points.Max(v => v.Z), low = points.Min(v => v.Z);
                _out.WriteLine($"{crack.Lines.Count} lines, x {points.Min(v => v.X) * 1000:0.00} … {points.Max(v => v.X) * 1000:0.00} mm, z {low * 1000:0.00} … {top * 1000:0.00} mm");
                Assert.InRange(top, 1.0299, 1.0301);
                Assert.InRange(low, 1.0205, 1.0297);
                Assert.InRange(points.Max(v => v.Y) - points.Min(v => v.Y), 0.0119, 0.0121);
                Assert.All(points, v => Assert.InRange(v.X, -1e-5, 0.01));

                foreach (string style in new[] { "flat", "real" })
                {
                    int before = Dark(Ok(s, "analysis.frame", Look(at - 0.004, style))), after = Dark(Ok(s, "analysis.frame", Look(0.08, style)));
                    _out.WriteLine($"{style}: {before} dark pixels before it, {after} after");
                    Assert.True(after > before + 40, $"{style}: {before} dark pixels before the crack, {after} after");
                }
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>The running world's picture shows the crack too.</summary>
        [Fact]
        public void ARunningWorldsPictureShowsTheCrack()
        {
            using var s = Bar(0.0025);
            int before = Dark(Ok(s, "render.frame", Look(null, "flat")));
            Ok(s, "sim.step", new JsonObject { ["duration"] = 0.05 });
            Assert.Single((JsonArray)Ok(s, "breaks.list")["cracks"]!);
            int after = Dark(Ok(s, "render.frame", Look(null, "flat")));
            _out.WriteLine($"{before} dark pixels before, {after} after");
            Assert.True(after > before + 40, $"{before} dark pixels before the crack, {after} after");
        }

        /// <summary>A crack in a piece goes with the piece: a bar cracked at its clamp breaks in the middle, and the crack is on the piece the clamp holds, before and after a file.</summary>
        [Fact]
        public void ACrackInAPieceGoesWithIt()
        {
            var w = new WorldDocument();
            (w.Environment.Gravity, w.Environment.Fracture, w.Sdk.Aero.Drag) = (0, true, false);
            var block = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = -0.025, Z = 1 }, "ÇELİK");
            block.IsStatic = true;
            var bar = w.AddBody("box", 0.08, 0.012, 0.01, new WorldPose { X = 0.04, Z = 0.995 }, "BETON");
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = bar.Id, ObjectB = block.Id, AnchorX = 0, AnchorZ = 1 });
            var hammer = w.AddBody("box", 0.01, 0.01, 0.01, new WorldPose { X = 0.075, Z = 1.006 }, "ÇELİK");
            hammer.MassKg = 0.2;
            w.Loads = new List<TimedLoad>
            {
                new TimedLoad { Id = "L1", Target = bar.Id, Kind = TimedLoadKind.Force, Z = 80, Start = 0.1, Duration = 2, Rise = 2, At = new[] { 0.0, 0, 0.005 } },
                new TimedLoad { Id = "L2", Target = bar.Id, Kind = TimedLoadKind.Force, Z = -40, Start = 0.1, Duration = 2, Rise = 2, At = new[] { 0.035, 0, 0.005 } },
            };
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            p.Scene.Bodies.Single(b => ReferenceEquals(b.Tag, hammer)).Velocity = new Vec3(0, 0, -0.27);
            var track = new BreakTrack();
            double next = 0, broke = double.NaN;
            while (p.Scene.Time < 2 && !(p.Scene.Time > broke + 0.001))
            {
                p.Advance(p.Step, null);
                if (double.IsNaN(broke) && p.Breaks.Count > 0) broke = p.Scene.Time;
                if (p.Scene.Time < next) continue;
                track.Add(p.Scene.Time, p);
                next += 0.001;
            }

            track.Add(p.Scene.Time, p);
            var kept = Assert.Single(p.StoppedCracks);
            using var file = new MemoryStream();
            track.Write(file);
            track.WriteCracks(file);
            file.Position = 0;
            using var reader = new BinaryReader(file);
            var again = BreakTrack.Read(reader);
            again.ReadCracks(reader);
            foreach (var t in new[] { track, again })
            {
                Assert.NotNull(t.CrackedAt(bar.Id));
                Assert.True(t.CrackedAt(bar.Id) < t.BrokeAt(bar.Id));
                var there = Assert.Single(t.CracksAt(bar.Id, p.Scene.Time, p.PoseOf(bar.Id)!.Value)!);
                var from = there.Position + there.Orientation.Rotate(there.Lines[0].From);
                var now = kept.In.Position + kept.In.Orientation.Rotate(kept.Lines[0].From);
                _out.WriteLine($"cracked at {t.CrackedAt(bar.Id):0.000} s, broke at {t.BrokeAt(bar.Id):0.000} s; the line starts {(from - now).Length * 1e6:0.00} µm from the running world's, {t.CrackStages.Count} stages");
                Assert.InRange((from - now).Length, 0, 1e-6);
            }
        }
    }
}
