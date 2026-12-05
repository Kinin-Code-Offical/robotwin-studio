using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [api-0.13] Six bugs an outside tester found running 0.11 headless, each as the API should behave: a snapshot holds
    /// the world it was taken in, a restore brings back none of what came after it, an edit does not add the load's obstacles
    /// again, a sensor added through the API is saved, a randomized mass is the episode's and not the design's, and a step
    /// of a duration runs that long.
    /// </summary>
    public class ApiReportedBugsTests : IDisposable
    {
        private readonly ITestOutputHelper _out;
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "rw-api-bugs-" + Guid.NewGuid().ToString("N"));

        public ApiReportedBugsTests(ITestOutputHelper output)
        {
            _out = output;
            Directory.CreateDirectory(_dir);
        }

        public void Dispose()
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        private static JsonNode? Call(ApiSession s, string method, JsonObject? args = null)
        {
            string line = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = args ?? new JsonObject() }.ToJsonString();
            var r = JsonNode.Parse(s.Handle(line)!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"];
        }

        /// <summary>A world with a free 100 mm PLA box, "Kutu", at X = <paramref name="x"/>, 1 kg.</summary>
        private static WorldDocument World(double x)
        {
            var w = new WorldDocument();
            var box = w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { X = x }, "PLA");
            box.Name = "Kutu";
            box.MassKg = 1.0;
            return w;
        }

        private static double X(ApiSession s) => (double)Call(s, "object.get_pose", new JsonObject { ["id"] = "Kutu" })!["position"]![0]!;

        private string Save(WorldDocument w, string name)
        {
            string path = Path.Combine(_dir, name + WorldDocument.Extension);
            w.Save(path);
            return path;
        }

        /// <summary>1) [P0] A snapshot of a world loaded from a file holds that world, not the file's path.</summary>
        [Fact]
        public void ASnapshotHoldsTheWorldNotTheFilesPath()
        {
            string path = Save(World(0), "world");
            using var s = new ApiSession();
            Call(s, "world.load", new JsonObject { ["path"] = path, ["firmware"] = false });
            Call(s, "sim.snapshot", new JsonObject { ["name"] = "a" });
            Save(World(2), "world");   // the file changed after the snapshot
            Call(s, "sim.restore", new JsonObject { ["id"] = "a" });
            double x = X(s);
            _out.WriteLine($"restored: the box at X = {x:F3} m (it was at 0 when the snapshot was taken; the file now says 2)");
            Assert.InRange(x, -0.01, 0.01);
        }

        /// <summary>2) [P0] A restore brings back the run before a command sent later: the command on its way, and the latency, go.</summary>
        [Fact]
        public void ARestoreDropsTheCommandsOnTheirWayAndTheLatencyTakenAfterTheSnapshot()
        {
            using var s = new ApiSession();
            Call(s, "world.load", new JsonObject { ["world_json"] = World(0).ToJson(), ["firmware"] = false });
            Call(s, "sim.snapshot", new JsonObject { ["name"] = "a" });
            Call(s, "world.reset", new JsonObject { ["randomize"] = new JsonObject { ["action_latency_ms"] = 100, ["position"] = 0, ["yaw_deg"] = 0 } });
            Call(s, "sim.step", new JsonObject
            {
                ["dt"] = 0.01, ["steps"] = 1,
                ["actions"] = new JsonArray(new JsonObject { ["method"] = "object.set_pose", ["params"] = new JsonObject { ["id"] = "Kutu", ["position"] = new JsonArray(1.0, 0.0, 0.05) } }),
            });
            Call(s, "sim.restore", new JsonObject { ["id"] = "a" });
            Call(s, "sim.step", new JsonObject { ["dt"] = 0.01, ["steps"] = 20 });
            double x = X(s);
            _out.WriteLine($"after the restore and 0.2 s: the box at X = {x:F3} m (the move was sent after the snapshot, 100 ms on its way)");
            Assert.InRange(x, -0.01, 0.01);
        }

        /// <summary>3) The load's obstacles are added once: an edit, and another, and a save keep one.</summary>
        [Fact]
        public void EditsDoNotAddTheLoadsObstaclesAgain()
        {
            using var s = new ApiSession();
            Call(s, "world.load", new JsonObject
            {
                ["world_json"] = World(0).ToJson(), ["firmware"] = false,
                ["environment"] = new JsonObject { ["obstacles"] = new JsonArray(new JsonObject { ["x"] = 0.5, ["y"] = 0, ["size_x"] = 0.1, ["size_y"] = 0.1, ["height"] = 0.1 }) },
            });
            for (int i = 0; i < 2; i++)
                Call(s, "world.edit", new JsonObject { ["ops"] = new JsonArray(new JsonObject { ["op"] = "add_body", ["fixed"] = true, ["position"] = new JsonArray(-0.5 - i * 0.2, 0.0, 0.0) }) });
            string path = Path.Combine(_dir, "edited" + WorldDocument.Extension);
            Call(s, "world.save", new JsonObject { ["path"] = path });
            int n = WorldDocument.Load(path).Environment.Obstacles.Count;
            _out.WriteLine($"obstacles in the saved world after two edits: {n}");
            Assert.Equal(1, n);
        }

        /// <summary>4) A sensor added through the API is in the world it saves.</summary>
        [Fact]
        public void ASensorAddedThroughTheApiIsSaved()
        {
            using var s = new ApiSession();
            Call(s, "world.load", new JsonObject { ["world_json"] = World(0).ToJson(), ["firmware"] = false });
            Call(s, "sensor.add", new JsonObject { ["name"] = "imu1", ["type"] = "imu", ["object"] = "Kutu" });
            string path = Path.Combine(_dir, "sensors" + WorldDocument.Extension);
            Call(s, "world.save", new JsonObject { ["path"] = path });
            using var again = new ApiSession();
            Call(again, "world.load", new JsonObject { ["path"] = path, ["firmware"] = false });
            var names = ((JsonArray)Call(again, "sensor.list")!).Select(x => (string?)x!["name"]).ToList();
            _out.WriteLine("sensors after reopening: " + string.Join(", ", names));
            Assert.Contains("imu1", names);
        }

        /// <summary>5) A randomized mass is the episode's: after an edit and an episode without randomization the box is 1 kg again.</summary>
        [Fact]
        public void ARandomizedMassDoesNotBecomeTheDesigns()
        {
            using var s = new ApiSession();
            Call(s, "world.load", new JsonObject { ["world_json"] = World(0).ToJson(), ["firmware"] = false });
            var drawn = Call(s, "world.reset", new JsonObject { ["seed"] = 3, ["randomize"] = new JsonObject { ["mass"] = 0.5, ["position"] = 0, ["yaw_deg"] = 0 } })!;
            _out.WriteLine("drawn: " + drawn["randomized"]?.ToJsonString());
            Call(s, "world.edit", new JsonObject { ["ops"] = new JsonArray(new JsonObject { ["op"] = "add_body", ["fixed"] = true, ["position"] = new JsonArray(-0.5, 0.0, 0.0) }) });
            Call(s, "world.reset", new JsonObject { ["seed"] = 3 });
            string path = Path.Combine(_dir, "mass" + WorldDocument.Extension);
            Call(s, "world.save", new JsonObject { ["path"] = path });
            double? kg = WorldDocument.Load(path).Objects.Single(o => o.Name == "Kutu").MassKg;
            _out.WriteLine($"the box's mass in the saved design: {kg} kg");
            Assert.Equal(1.0, kg);
        }

        /// <summary>
        /// 7) A new world starts without the last one's results (an outside tester's 0.12.0 run): its analysis, its replay and
        /// its experiment were still read after another world was loaded, and an export of the new world's analysis carried
        /// the old experiment.
        /// </summary>
        [Fact]
        public void ANewWorldStartsWithoutTheLastOnesResults()
        {
            using var s = new ApiSession();
            Call(s, "world.load", new JsonObject { ["world_json"] = World(0).ToJson(), ["firmware"] = false });
            Call(s, "analysis.run", new JsonObject { ["seconds"] = 0.1, ["accuracy"] = "fast", ["rate"] = 100 });
            Call(s, "experiment.run", new JsonObject
            {
                ["spec"] = new JsonObject
                {
                    ["name"] = "eski deney", ["duration"] = 0.05, ["sample_interval"] = 0.01, ["repeats"] = 1, ["firmware"] = false,
                    ["metrics"] = new JsonArray(new JsonObject { ["name"] = "z", ["source"] = "Kutu.z", ["reduce"] = "final" }),
                },
            });
            Assert.NotNull(Call(s, "analysis.summary"));

            Call(s, "world.load", new JsonObject { ["example"] = "empty", ["firmware"] = false });
            string line = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "analysis.summary", ["params"] = new JsonObject() }.ToJsonString();
            var r = JsonNode.Parse(s.Handle(line)!)!.AsObject();
            _out.WriteLine("analysis.summary after a new world: " + (r["error"]?.ToJsonString() ?? r["result"]?.ToJsonString()));
            Assert.Equal("no_analysis", (string?)r["error"]?["data"]?["reason"]);

            // the new world's own analysis, exported: no trace of the old world's experiment
            Call(s, "world.edit", new JsonObject { ["ops"] = new JsonArray(new JsonObject { ["op"] = "add_body", ["name"] = "Top", ["shape"] = "sphere", ["position"] = new JsonArray(0.0, 0.0, 0.2) }) });
            Call(s, "analysis.run", new JsonObject { ["seconds"] = 0.1, ["accuracy"] = "fast", ["rate"] = 100 });
            string path = Path.Combine(_dir, "report.json");
            Call(s, "analysis.export", new JsonObject { ["path"] = path });
            string report = File.ReadAllText(path);
            Assert.DoesNotContain("eski deney", report);
        }

        /// <summary>
        /// 8) A world loaded with its baked geometry (the cables' plug places) keeps its cables' physics through an edit: the
        /// edit built the world again without the geometry it was loaded with, and every cable lost its plugs.
        /// </summary>
        [Fact]
        public void AnEditKeepsTheBakedGeometrysCables()
        {
            string baked = Path.Combine(_dir, "baked.json");
            using (var bake = new ApiSession())
            {
                Call(bake, "world.load", new JsonObject { ["example"] = "line-follower", ["world"] = true, ["firmware"] = false, ["cable_ropes"] = true });
                Call(bake, "world.export_geometry", new JsonObject { ["path"] = baked });
            }

            int Unplugged(ApiSession s) => ((JsonArray)Call(s, "events.poll", new JsonObject())!)
                .Count(e => ((string?)e!["message"] ?? "").Contains("no plug positions"));
            using var s = new ApiSession();
            Call(s, "world.load", new JsonObject { ["example"] = "line-follower", ["world"] = true, ["firmware"] = false, ["geometry"] = baked });
            int before = Unplugged(s);
            Call(s, "world.edit", new JsonObject { ["ops"] = new JsonArray(new JsonObject { ["op"] = "add_body", ["fixed"] = true, ["position"] = new JsonArray(0.8, 0.6, 0.0) }) });
            int after = Unplugged(s);
            _out.WriteLine($"'no plug positions' warnings: loaded {before}, after the edit {after}");
            Assert.Equal(0, before);
            Assert.Equal(0, after);
        }

        /// <summary>6) A step of a duration runs that long, its last step cut short to land on it.</summary>
        [Fact]
        public void AStepOfADurationRunsThatLong()
        {
            using var s = new ApiSession();
            Call(s, "world.load", new JsonObject { ["world_json"] = World(0).ToJson(), ["firmware"] = false });
            double t = (double)Call(s, "sim.step", new JsonObject { ["dt"] = 0.1, ["duration"] = 0.15 })!["time"]!;
            _out.WriteLine($"duration 0.15 s at dt 0.1: time {t:F3} s");
            Assert.Equal(0.15, t, 9);
        }
    }
}
