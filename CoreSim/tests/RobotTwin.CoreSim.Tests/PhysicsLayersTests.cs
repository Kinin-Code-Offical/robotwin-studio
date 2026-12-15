using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ai-katman] The physics laid over a picture: its numbers are the engine's own, the forces on each part make up its motion,
    /// each row's pixel is where the picture shows the thing, and the render queue's pictures carry the same.
    /// </summary>
    public class PhysicsLayersTests
    {
        private readonly ITestOutputHelper _out;

        public PhysicsLayersTests(ITestOutputHelper output) => _out = output;

        private static JsonObject Request(ApiSession s, string method, JsonObject p) =>
            JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = p }.ToJsonString())!)!.AsObject();

        private static JsonNode Ok(ApiSession s, string method, JsonObject? p = null)
        {
            var r = Request(s, method, p ?? new JsonObject());
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static JsonArray List(params string[] names) => new JsonArray(names.Select(n => (JsonNode)n).ToArray());

        private static Vec3 V(JsonNode n) => new Vec3((double)n[0]!, (double)n[1]!, (double)n[2]!);

        private static ApiSession Example(string name, double seconds)
        {
            var s = new ApiSession();
            Ok(s, "world.load", new JsonObject { ["example"] = name, ["world"] = true });
            Ok(s, "sim.step", new JsonObject { ["duration"] = seconds });
            return s;
        }

        private static JsonObject Frame(params string[] layers) => new JsonObject { ["width"] = 160, ["height"] = 120, ["layers"] = List(layers) };

        /// <summary>On each part, its weight, its contacts and joints and the rest (a drone's thrust and drag) add up to its mass times its acceleration.</summary>
        [Theory]
        [InlineData("sarkac", false)]
        [InlineData("servo-arm", false)]
        [InlineData("mini-drone", true)]
        public void TheForcesOnEachPartMakeUpItsMotion(string example, bool flies)
        {
            using var s = Example(example, 0.8);
            var first = Ok(s, "render.frame", Frame("forces", "com"))["layers"]!;   // from here on each step's contacts are kept whole
            Assert.Equal("substep", (string)first["contacts_over"]!);
            var parts = first["com"]!.AsArray().Where(c => c!["object"] != null).Select(c => (string)c!["object"]!).ToList();
            Dictionary<string, Vec3> Speeds() => parts.ToDictionary(id => id, id => V(Ok(s, "object.get_pose", new JsonObject { ["id"] = id })["linear_velocity"]!));
            var before = Speeds();
            const double dt = 1e-3;
            Ok(s, "sim.step", new JsonObject { ["duration"] = dt });
            var after = Speeds();
            var layers = Ok(s, "render.frame", Frame("forces", "com"))["layers"]!;
            Assert.Equal("step", (string)layers["contacts_over"]!);
            var mass = layers["com"]!.AsArray().Where(c => c!["object"] != null).ToDictionary(c => (string)c!["object"]!, c => (double)c!["mass_kg"]!);
            double worst = 0;
            foreach (var part in layers["forces"]!.AsArray().GroupBy(f => (string)f!["object"]!))
            {
                var sum = part.Aggregate(Vec3.Zero, (v, f) => v + V(f!["force"]!));
                double size = part.Sum(f => (double)f!["force_n"]!);
                double miss = ((after[part.Key] - before[part.Key]) / dt * mass[part.Key] - sum).Length / size;
                worst = Math.Max(worst, miss);
            }

            bool rest = layers["forces"]!.AsArray().Any(f => (string)f!["source"]! == "rest");
            _out.WriteLine($"{example}: the forces miss m·a by {worst:P2} at most over {mass.Count} parts; a rest {(rest ? "is there" : "is none")}");
            Assert.True(worst < 0.02, $"{worst:P2}");
            Assert.Equal(flies, rest);
        }

        /// <summary>The contacts are contacts.list's to the figure, and a part's centre is at the pixel where the picture shows it.</summary>
        [Fact]
        public void TheRowsAreTheEnginesAndTheirPixelsThePictures()
        {
            using var s = Example("servo-arm", 0.5);
            var reading = Ok(s, "render.frame", Frame("contacts", "com", "joints", "inertia", "collision"));
            var listed = Ok(s, "contacts.list").AsArray();
            var drawn = reading["layers"]!["contacts"]!.AsArray();
            Assert.Equal(listed.Count, drawn.Count);
            Assert.NotEmpty(listed);
            for (int i = 0; i < listed.Count; i++)
                foreach (var (key, value) in listed[i]!.AsObject()) Assert.Equal(value?.ToJsonString(), drawn[i]![key]?.ToJsonString());

            var ids = Ok(s, "render.frame", new JsonObject { ["width"] = 160, ["height"] = 120, ["output"] = "instance" });
            var pixels = Convert.FromBase64String((string)ids["data"]!);
            var names = ids["instances"]!.AsArray().ToDictionary(n => (int)n!["id"]!, n => (string)n!["object"]!);
            int right = 0, all = 0;
            foreach (var c in reading["layers"]!["com"]!.AsArray())
            {
                if (c!["object"] == null) continue;
                int x = (int)Math.Round((double)c["px"]![0]!), y = (int)Math.Round((double)c["px"]![1]!), at = 2 * (y * 160 + x);
                all++;
                if (names.TryGetValue(pixels[at] | pixels[at + 1] << 8, out var seen) && seen == (string)c["object"]!) right++;
            }

            _out.WriteLine($"{listed.Count} contacts the same; {right} of {all} centres lie on their part in the picture");
            Assert.True(right >= all - 1, $"{right}/{all}");   // (one may be behind another)
            var hinge = reading["layers"]!["joints"]!.AsArray().First(j => (string)j!["kind"]! == "hinge")!;
            Assert.NotNull(hinge["angle_deg"]);
            foreach (var i in reading["layers"]!["inertia"]!.AsArray())
            {
                var m = i!["moments_kg_m2"]!.AsArray().Select(x => (double)x!).ToArray();
                Assert.True(m[0] <= m[1] && m[1] <= m[2] && m[2] <= (m[0] + m[1]) * (1 + 1e-9), string.Join(" ", m));   // a solid's: none past the other two
            }
        }

        /// <summary>A crop moves the pixels with it, the queue's pictures are the live one's, a film has the layers, and what cannot be is refused.</summary>
        [Fact]
        public void CropsQueuesAndFilmsCarryTheLayers()
        {
            using var s = Example("sarkac", 0.6);
            var whole = Ok(s, "render.frame", Frame("forces", "com"));
            var p = Frame("forces", "com");
            p["crop"] = new JsonArray(40, 30, 80, 60);
            var cut = Ok(s, "render.frame", p);
            Assert.Equal((double)whole["layers"]!["com"]![0]!["px"]![0]! - 40, (double)cut["layers"]!["com"]![0]!["px"]![0]!, 6);
            var plain = Ok(s, "render.frame", new JsonObject { ["width"] = 160, ["height"] = 120 });
            Assert.Null(plain["layers"]);
            Assert.NotEqual((string)plain["data"]!, (string)whole["data"]!);

            string dir = Directory.CreateTempSubdirectory("rw-layers").FullName;
            try
            {
                var job = Frame("forces", "com");
                string file = Path.Combine(dir, "q.png");
                job["path"] = file;
                string id = (string)Ok(s, "render.queue", new JsonObject { ["jobs"] = new JsonArray(job) })["queue_id"]!;
                var status = Ok(s, "render.queue_status", new JsonObject { ["queue_id"] = id });
                for (int i = 0; i < 1200 && (string)status["state"]! == "running"; i++)
                {
                    System.Threading.Thread.Sleep(50);
                    status = Ok(s, "render.queue_status", new JsonObject { ["queue_id"] = id });
                }

                Assert.Equal("done", (string)status["state"]!);
                Assert.Empty((JsonArray)status["errors"]!);
                Assert.Equal(PngImage.Encode(Convert.FromBase64String((string)whole["data"]!), 160, 120), File.ReadAllBytes(file));

                var film = Frame("forces");
                film["fps"] = 30;
                film["path"] = Path.Combine(dir, "f.mp4");
                Ok(s, "render.record", film);
                Ok(s, "sim.step", new JsonObject { ["duration"] = 0.1 });
                Assert.True((int)Ok(s, "render.record_stop")["frames"]! >= 3);
            }
            finally
            {
                Directory.Delete(dir, true);
            }

            string Why(JsonObject q) => (string)Request(s, "render.frame", q)["error"]!["data"]!["param"]!;
            Assert.Equal("layers", Why(Frame("bones")));
            var depth = Frame("com");
            depth["output"] = "depth";
            Assert.Equal("layers", Why(depth));
            var apart = Frame("com");
            apart["exploded"] = 0.5;
            Assert.Equal("layers", Why(apart));
        }

        /// <summary>A shape's edges: a box's twelve, a hull's by Euler's count, a mesh's folds without its flat faces' diagonals.</summary>
        [Fact]
        public void ShapesAreDrawnByTheirEdges()
        {
            Assert.Equal(12, PhysicsLayers.EdgesOf(CollisionShape.Box(new Vec3(0.02, 0.03, 0.04))).Count);
            var rng = new Random(3);
            var points = Enumerable.Range(0, 20).Select(_ => new Vec3(rng.NextDouble() - 0.5, rng.NextDouble() - 0.5, rng.NextDouble() - 0.5).Normalized() * 0.05).ToList();
            var hull = CollisionShape.ConvexHull(points);
            Assert.Equal(hull.Vertices.Count + hull.Planes.Length - 2, PhysicsLayers.EdgesOf(hull).Count);   // V + F − 2
        }
    }
}
