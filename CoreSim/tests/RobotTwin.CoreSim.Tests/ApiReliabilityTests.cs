using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[guvenilirlik-raporu] How far a run's numbers can be trusted, check by check.</summary>
    public class ApiReliabilityTests
    {
        private readonly ITestOutputHelper _out;

        public ApiReliabilityTests(ITestOutputHelper output) => _out = output;

        private static JsonObject Send(ApiSession s, string method, string args = "{}")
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

        [Fact]
        public void AFallingBoxIsTrustedAndSaysWhatWasNotChecked()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            Assert.Equal("no_analysis", (string)Send(s, "analysis.reliability")["error"]!["data"]!["reason"]!);
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[0,0,0.3],\"name\":\"Kutu\"}]}");
            Ok(s, "analysis.run", "{\"seconds\":0.6,\"accuracy\":\"standard\",\"rate\":200}");
            var r = Ok(s, "analysis.reliability", "{\"determinism\":true}");
            _out.WriteLine(r.ToJsonString());
            var c = r["checks"]!;
            Assert.Equal("ok", (string)c["determinism"]!["status"]!);
            Assert.Equal((string)c["determinism"]!["digest_a"]!, (string)c["determinism"]!["digest_b"]!);
            Assert.Equal("ok", (string)c["energy"]!["status"]!);
            Assert.True((double)c["contacts"]!["penetration_m"]! < 1e-3, "it landed and lies on the floor");
            Assert.Equal("skipped", (string)c["time_step"]!["status"]!);
            Assert.Equal("analysis.run {time_step_check: true}", (string)c["time_step"]!["enable"]!);
            Assert.Contains("fem", ((JsonArray)r["skipped"]!).Select(x => (string)x!));
            Assert.Equal("ok", (string)r["verdict"]!);
        }

        [Fact]
        public void AStepCheckGradesHowMuchTheResultOwesToTheStep()
        {
            var values = new System.Collections.Generic.Dictionary<string, double>();
            foreach (var accuracy in new[] { "fast", "reference" })
            {
                using var s = new ApiSession();
                Ok(s, "world.load", "{\"example\":\"sarkac\",\"world\":true}");
                Ok(s, "analysis.run", "{\"seconds\":1,\"accuracy\":\"" + accuracy + "\",\"rate\":200,\"time_step_check\":true}");
                var r = Ok(s, "analysis.reliability");
                var step = r["checks"]!["time_step"]!;
                _out.WriteLine(accuracy + ": " + step.ToJsonString() + " → " + r["verdict"]);
                Assert.NotEqual("skipped", (string)step["status"]!);
                values[accuracy] = (double)step["value"]!;
            }

            Assert.True(values["fast"] > 3 * values["reference"], "a finer step owes less to its step: " + values["fast"] + " % against " + values["reference"] + " %");
        }
    }
}
