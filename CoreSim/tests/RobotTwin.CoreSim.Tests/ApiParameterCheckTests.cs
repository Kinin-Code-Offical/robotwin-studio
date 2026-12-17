using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [api-parametre] [api-hata] An outside tester's 0.12 reports: a liquid or water name with a slip in it ran as water or as
    /// a plain body, a parameter name with a slip ("cloth.cellz") or a value out of its range was taken and ignored, and an
    /// error said only what was wrong. Now each is refused with what was sent, what was likely meant, that the world did not
    /// change and that the session goes on.
    /// </summary>
    public class ApiParameterCheckTests
    {
        private static JsonObject Send(ApiSession s, string method, JsonObject? args = null)
        {
            string line = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = args ?? new JsonObject() }.ToJsonString();
            return JsonNode.Parse(s.Handle(line)!)!.AsObject();
        }

        private static JsonNode Ok(ApiSession s, string method, JsonObject? args = null)
        {
            var r = Send(s, method, args);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static JsonObject Edit(string op) => new JsonObject { ["ops"] = new JsonArray(JsonNode.Parse(op)) };

        private static ApiSession Loaded()
        {
            var s = new ApiSession();
            Ok(s, "world.load", new JsonObject { ["example"] = "empty", ["world"] = true });
            return s;
        }

        private static JsonObject Refused(ApiSession s, string op, string reason)
        {
            int before = ((JsonArray)Ok(s, "world.describe")["objects"]!).Count;
            var r = Send(s, "world.edit", Edit(op));
            var data = r["error"]?["data"]?.AsObject();
            Assert.True(data != null, "refused: " + op);
            Assert.Equal(reason, (string)data!["reason"]!);
            Assert.False((bool)data["world_modified"]!);
            Assert.True((bool)data["recoverable"]!);
            Assert.Equal(before, ((JsonArray)Ok(s, "world.describe")["objects"]!).Count);   // nothing added
            return data;
        }

        /// <summary>
        /// [carpisma-sekli] [montaj-ici] The two collision choices are parameters the API knows: "collision.assembly" was taken for a
        /// slip of "collision.pieces" and refused, so the switch could not be set from outside the app.
        /// </summary>
        [Fact]
        public void TheCollisionChoicesAreTakenAndAWrongWordIsRefusedWithTheRightOnes()
        {
            using var s = Loaded();
            var added = Ok(s, "world.edit", Edit("{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"params\":{\"collision.assembly\":\"off\",\"collision.shape\":\"none\"}}"));
            Assert.True(added["warnings"] == null, added["warnings"]?.ToJsonString());
            var d = Refused(s, "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"params\":{\"collision.shape\":\"hul\"}}", "unknown_collision_shape");
            Assert.Equal("hull", (string)d["suggestions"]![0]!);
            Assert.Equal("params.collision.shape", (string)d["param"]!);
            Refused(s, "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"params\":{\"collision.assembly\":\"on\"}}", "unknown_assembly_collision");
        }

        [Fact]
        public void AMisspelledLiquidOrWaterIsRefusedWithTheLikelyOne()
        {
            using var s = Loaded();
            var d = Refused(s, "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"params\":{\"liquid\":\"waterr\"}}", "unknown_liquid");
            Assert.Equal("waterr", (string)d["received"]!);
            Assert.Equal("water", (string)d["suggestions"]![0]!);
            Assert.Equal("params.liquid", (string)d["param"]!);
            d = Refused(s, "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[1,1,0.5],\"fixed\":true,\"params\":{\"water\":\"seawatr\"}}", "unknown_liquid");
            Assert.Equal("seawater", (string)d["suggestions"]![0]!);

            // the right names are taken: by id, by name, and "true" for fresh water
            Ok(s, "world.edit", Edit("{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[1,1,0.5],\"fixed\":true,\"params\":{\"water\":\"true\"}}"));
            Ok(s, "world.edit", Edit("{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.03,0.03,0.03],\"position\":[2,0,0.5],\"params\":{\"liquid\":\"honey\"}}"));
        }

        [Fact]
        public void AParameterWithASlipOrOutOfItsRangeIsRefused()
        {
            using var s = Loaded();
            var d = Refused(s, "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.5,0.5,0.001],\"params\":{\"cloth\":true,\"cloth.cellz\":30}}", "unknown_param");
            Assert.Equal("cloth.cells", (string)d["suggestions"]![0]!);
            Assert.Equal("cloth.cellz", (string)d["received"]!);
            d = Refused(s, "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.5,0.5,0.001],\"params\":{\"cloth\":true,\"cloth.cells\":500}}", "out_of_range");
            Assert.Equal(500, (double)d["received"]!);
            d = Refused(s, "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.1,0.1,0.1],\"mass_g\":-5}", "invalid_param");
            Assert.Equal("mass_g", (string)d["param"]!);

            // a name far from every one the physics reads is kept, and said
            var r = Ok(s, "world.edit", Edit("{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.1,0.1,0.1],\"params\":{\"my.label.for.later\":\"A\"}}"));
            Assert.Contains("my.label.for.later", r["warnings"]![0]!.ToString());
        }

        /// <summary>Every key the physics reads by name is in <see cref="Sandbox.BodyParameters.Known"/>: a new one added there is refused nowhere.</summary>
        [Fact]
        public void TheKnownParametersAreTheOnesThePhysicsReads()
        {
            string? dir = System.AppContext.BaseDirectory;
            while (dir != null && !System.IO.Directory.Exists(System.IO.Path.Combine(dir, "CoreSim", "src", "RobotTwin.CoreSim", "Sandbox"))) dir = System.IO.Path.GetDirectoryName(dir);
            Assert.NotNull(dir);
            var read = new System.Text.RegularExpressions.Regex("(?:Parameters\\s*\\[\\s*|Parameters\\.(?:TryGetValue|ContainsKey)\\(\\s*|\\bParam\\w*\\(\\s*\\w+\\s*,\\s*)\"([a-z][a-z0-9_.\\-]*)\"");
            var missing = new System.Collections.Generic.SortedSet<string>();
            foreach (var f in System.IO.Directory.GetFiles(System.IO.Path.Combine(dir!, "CoreSim", "src", "RobotTwin.CoreSim", "Sandbox"), "*.cs", System.IO.SearchOption.AllDirectories))
                foreach (System.Text.RegularExpressions.Match m in read.Matches(System.IO.File.ReadAllText(f)))
                    if (!Sandbox.BodyParameters.IsKnown(m.Groups[1].Value)) missing.Add(m.Groups[1].Value + " (" + System.IO.Path.GetFileName(f) + ")");
            Assert.True(missing.Count == 0, "read by the physics but not in BodyParameters.Known: " + string.Join(", ", missing));
        }

        [Fact]
        public void EveryErrorSaysWhatWasSentAndThatTheSessionGoesOn()
        {
            using var s = new ApiSession();
            var e = Send(s, "world.load", new JsonObject { ["example"] = "no-such-world" })["error"]!["data"]!.AsObject();
            Assert.Equal("no-such-world", (string)e["received"]!);
            Assert.False((bool)e["world_modified"]!);
            Assert.True((bool)e["recoverable"]!);
        }
    }
}
