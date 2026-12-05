using System;
using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [bilimsel-iz] Every analysis and experiment run has an id and a record: the build, the world's SHA-256, the seed, the
    /// settings and the result's SHA-256. It travels with every export, and a saved experiment replays to the same result
    /// only on the world it ran on.
    /// </summary>
    public class ApiProvenanceTests
    {
        private static readonly Regex UuidV7 = new Regex("^[0-9a-f]{8}-[0-9a-f]{4}-7[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$");
        private static readonly Regex Sha = new Regex("^[0-9a-f]{64}$");

        private static JsonObject Send(ApiSession s, string method, string args)
        {
            string line = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = JsonNode.Parse(args) }.ToJsonString();
            return JsonNode.Parse(s.Handle(line)!)!.AsObject();
        }

        private static JsonNode Ok(ApiSession s, string method, string args = "{}")
        {
            var r = Send(s, method, args);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private const string Spec = "\"spec\":{\"name\":\"drop\",\"duration\":0.3,\"repeats\":2,\"seed\":4,\"firmware\":false,\"metrics\":[{\"name\":\"z\",\"source\":\"Kutu.z\",\"reduce\":\"final\"}]}";

        private static ApiSession Box()
        {
            var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"world\":true}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"name\":\"Kutu\",\"position\":[0,0,0.3]}]}");
            return s;
        }

        [Fact]
        public void AnExperimentCarriesItsRecordIntoEveryFile()
        {
            using var s = Box();
            string dir = Path.Combine(Path.GetTempPath(), "rw-provenance-" + Guid.NewGuid().ToString("N"));
            try
            {
                var r = Ok(s, "experiment.run", "{" + Spec + ",\"out\":" + JsonValue.Create(dir).ToJsonString() + "}");
                var p = r["provenance"]!;
                string id = (string)p["run_id"]!;
                Assert.Matches(UuidV7, id);
                Assert.Equal("experiment", (string)p["kind"]!);
                Assert.Matches(Sha, (string)p["world"]!["sha256"]!);
                Assert.Matches(Sha, (string)p["results_sha256"]!);
                Assert.Equal(4, (int)p["seed"]!);
                Assert.Equal(BuildInfo.Version, (string)p["version"]!);
                Assert.Equal("drop", (string)p["settings"]!["name"]!);

                Assert.Equal(id, (string)JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "experiment.json")))!["provenance"]!["run_id"]!);
                Assert.Contains("- Run: " + id, File.ReadAllText(Path.Combine(dir, "report.md")));
                Assert.Contains("name=\"run_id\" value=\"" + id + "\"", File.ReadAllText(Path.Combine(dir, "junit.xml")));
                Assert.Equal(id, (string)Ok(s, "analysis.provenance")["run_id"]!);

                // the saved experiment run again: the same result, a new id that sorts after the first
                var again = Ok(s, "experiment.replay", "{\"path\":" + JsonValue.Create(Path.Combine(dir, "experiment.json")).ToJsonString() + "}");
                Assert.Equal(id, (string)again["replay_of"]!);
                Assert.True((bool)again["same_results"]!);
                string second = (string)again["provenance"]!["run_id"]!;
                Assert.True(string.CompareOrdinal(second, id) > 0);
                Assert.True((bool)Ok(s, "experiment.replay", "{\"run_id\":\"" + id + "\"}")["same_results"]!);

                // another world: refused, the two hashes side by side
                Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.02,0.02,0.02],\"name\":\"Taş\",\"position\":[0.3,0,0.1]}]}");
                var e = Send(s, "experiment.replay", "{\"run_id\":\"" + id + "\"}")["error"]!["data"]!;
                Assert.Equal("provenance_mismatch", (string)e["reason"]!);
                Assert.Equal((string)p["world"]!["sha256"]!, (string)e["expected"]!["world_sha256"]!);
                Assert.NotEqual((string)e["expected"]!["world_sha256"]!, (string)e["received"]!["world_sha256"]!);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Fact]
        public void AnAnalysisRunHasItsIdAndRecord()
        {
            using var s = Box();
            Assert.Equal("no_run", (string)Send(s, "analysis.provenance", "{}")["error"]!["data"]!["reason"]!);
            var r = Ok(s, "analysis.run", "{\"seconds\":0.2}");
            string id = (string)r["run_id"]!;
            Assert.Matches(UuidV7, id);
            var p = Ok(s, "analysis.provenance", "{\"run_id\":\"" + id + "\"}");
            Assert.Equal("analysis", (string)p["kind"]!);
            Assert.Equal(0.2, (double)p["settings"]!["seconds"]!);
            Assert.Matches(Sha, (string)p["results_sha256"]!);
            Assert.Equal("unknown_run", (string)Send(s, "analysis.provenance", "{\"run_id\":\"nope\"}")["error"]!["data"]!["reason"]!);

            string dir = Path.Combine(Path.GetTempPath(), "rw-provenance-" + Guid.NewGuid().ToString("N"));
            try
            {
                string path = Path.Combine(dir, "a.json");
                Ok(s, "analysis.export", "{\"path\":" + JsonValue.Create(path).ToJsonString() + "}");
                Assert.Equal(id, (string)JsonNode.Parse(File.ReadAllText(path))!["provenance"]!["run_id"]!);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }

            // the same world and settings give the same channels, bit for bit
            Assert.Equal((string)p["results_sha256"]!, (string)Ok(s, "analysis.run", "{\"seconds\":0.2}")["provenance"]!["results_sha256"]!);
        }
    }
}
