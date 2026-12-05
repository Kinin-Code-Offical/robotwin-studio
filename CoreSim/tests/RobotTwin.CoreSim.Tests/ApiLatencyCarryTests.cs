using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [h-gecikme-deney] An outside tester's 0.12 report: one episode's action latency must not reach the next experiment or
    /// episode. An experiment's runs do not take the session's latency, and a reset without one leaves none.
    /// </summary>
    public class ApiLatencyCarryTests
    {
        private static JsonNode Ok(ApiSession s, string method, string args = "{}")
        {
            string line = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = JsonNode.Parse(args) }.ToJsonString();
            var r = JsonNode.Parse(s.Handle(line)!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Fact]
        public void ALatencyStaysInItsOwnEpisode()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"world\":true}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"name\":\"Kutu\",\"position\":[0,0,0.3]}]}");
            const string spec = "{\"spec\":{\"duration\":0.3,\"repeats\":1,\"firmware\":false,\"metrics\":[{\"name\":\"z\",\"source\":\"Kutu.z\",\"reduce\":\"final\"}]}}";
            double before = (double)Ok(s, "experiment.run", spec)["runs"]![0]!["values"]!["z"]!;

            var drawn = Ok(s, "world.reset", "{\"randomize\":{\"action_latency_ms\":150}}");
            Assert.Equal(150, (double)drawn["randomized"]!["action_latency_ms"]!);
            double during = (double)Ok(s, "experiment.run", spec)["runs"]![0]!["values"]!["z"]!;
            Assert.Equal(before, during);   // the experiment's runs do not take the episode's latency

            var next = Ok(s, "world.reset", "{}");
            Assert.Null(next["randomized"]?["action_latency_ms"]);   // the next episode starts with none
            double after = (double)Ok(s, "experiment.run", spec)["runs"]![0]!["values"]!["z"]!;
            Assert.Equal(before, after);
        }
    }
}
