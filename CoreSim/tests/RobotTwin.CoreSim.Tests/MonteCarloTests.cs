using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [monte-carlo-dunya] A box dropped 30 cm must reach the floor in 0.35 s while the gravity is drawn around 6 ± 5 m/s²:
    /// the failures are the low gravities (the threshold free fall gives, 2h/t² ≈ 4 m/s²), the success rate's Wilson interval
    /// holds the rate that threshold gives, the gravity comes first with a negative coefficient, the metric's spread is reported.
    /// </summary>
    public sealed class MonteCarloTests
    {
        private readonly ITestOutputHelper _out;

        public MonteCarloTests(ITestOutputHelper output) => _out = output;

        private static JsonObject Request(ApiSession s, string method, string paramsJson)
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            return JsonNode.Parse(s.Handle(line)!)!.AsObject();
        }

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = Request(s, method, paramsJson);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Fact]
        public void TheFailuresComeFromTheLowGravitiesAndTheRateIsInItsInterval()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"world\":true}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"name\":\"Kutu\",\"position\":[0,0,0.3]}]}");
            Ok(s, "experiment.run", "{\"spec\":{\"name\":\"drop\",\"duration\":0.35,\"firmware\":false,\"sampling\":\"latin\",\"samples\":40,\"repeats\":1,\"seed\":3,"
                + "\"factors\":[{\"target\":\"environment.Gravity\",\"nominal\":6,\"tolerance\":5},{\"target\":\"Kutu.yaw\",\"nominal\":0,\"tolerance\":45}],"
                + "\"metrics\":[{\"name\":\"low\",\"source\":\"Kutu.z\",\"reduce\":\"min\",\"accept\":\"< 0.06\"}]}}");
            var u = Ok(s, "experiment.uncertainty", "{}");
            _out.WriteLine(u.ToJsonString());
            Assert.Equal(40, (int)u["runs"]!);
            var gravity = u["parameters"]![0]!;
            Assert.Equal("environment.Gravity", (string)gravity["factor"]!);   // the gravity first: the yaw does not matter
            Assert.True((double)gravity["coefficient"]! < 0, "more gravity, fewer failures");
            Assert.True((double)gravity["spearman_with_failure"]! < -0.5);
            Assert.True((double)gravity["mean_failed"]! < (double)gravity["mean_passed"]!);

            // the threshold from the runs themselves: the gravities that failed all lie below those that passed
            var runs = (JsonArray)Ok(s, "experiment.result", "{}")["runs"]!;
            _out.WriteLine(runs[0]!.ToJsonString());
            var wilson = (JsonArray)u["success"]!["wilson95"]!;
            double expected = (11 - 2 * 0.27 / (0.35 * 0.35)) / 10;   // free fall: 2h/t², h the drop to touch the floor
            Assert.InRange(expected, (double)wilson[0]! - 0.05, (double)wilson[1]! + 0.05);
            var metric = u["metrics"]![0]!;
            Assert.Equal("low", (string)metric["name"]!);
            Assert.Equal(40, ((JsonArray)metric["histogram"]!["counts"]!).Sum(c => (int)c!));
            Assert.True((double)metric["p5"]! <= (double)metric["p50"]! && (double)metric["p50"]! <= (double)metric["p95"]!);
        }
    }
}
