using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [deney-karsilastirma] The same drop on the Earth and on the Moon, compared at 0.2 s: the box is where free fall puts it
    /// in each, so their difference is ½(g₁ − g₂)t²; the picture colours it; an event one of them never has is named.
    /// </summary>
    public sealed class ExperimentDiffTests
    {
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
        public void TwoExperimentsDifferByTheirFreeFalls()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"world\":true}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"name\":\"Kutu\",\"position\":[0,0,0.5]}]}");
            string Run(double g) => (string)Ok(s, "experiment.run", "{\"spec\":{\"name\":\"drop\",\"duration\":0.35,\"repeats\":1,\"firmware\":false,"
                + "\"factors\":[{\"target\":\"environment.Gravity\",\"values\":[" + g.ToString(System.Globalization.CultureInfo.InvariantCulture) + "]}],"
                + "\"metrics\":[{\"name\":\"z\",\"source\":\"Kutu.z\",\"reduce\":\"final\"}]}}")["provenance"]!["run_id"]!;
            string earth = Run(9.81), moon = Run(1.62);
            var d = Ok(s, "experiment.diff", "{\"a\":\"" + earth + "\",\"b\":\"" + moon + "\",\"at\":{\"time\":0.2},\"width\":64,\"height\":48}");
            double expected = 0.5 * (9.81 - 1.62) * 0.2 * 0.2;
            Assert.Equal("Kutu", (string)d["largest"]!["name"]!);
            Assert.Equal(expected, (double)d["largest"]!["value"]!, 2);
            Assert.NotEmpty(Convert.FromBase64String((string)d["picture"]!["png"]!));
            Assert.Equal("m", (string)d["picture"]!["scale"]!["unit"]!);
            Assert.Equal("unknown_event", (string)Request(s, "experiment.diff", "{\"a\":\"" + earth + "\",\"b\":\"" + moon + "\",\"at\":{\"event\":\"impact\"}}")["error"]!["data"]!["reason"]!);
        }
    }
}
