using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [temas-darbe] An outside tester's 0.12 report: the run's impacts were recorded but its contact report could be empty,
    /// the contacts read at the recording's rate missing a knock between two samples. Now every impact's body has its contact.
    /// </summary>
    public class ApiContactReportTests
    {
        private readonly ITestOutputHelper _out;

        public ApiContactReportTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, JsonObject? args = null)
        {
            string line = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = args ?? new JsonObject() }.ToJsonString();
            var r = JsonNode.Parse(s.Handle(line)!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Fact]
        public void EveryImpactsBodyHasItsContact()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", new JsonObject { ["example"] = "empty", ["world"] = true });
            Ok(s, "world.edit", new JsonObject
            {
                ["ops"] = new JsonArray(JsonNode.Parse("{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"name\":\"Düşen\",\"mass_g\":200,\"material\":\"steel\",\"position\":[0,0,0.4]}")),
            });
            Ok(s, "analysis.run", new JsonObject { ["seconds"] = 0.8, ["accuracy"] = "fast", ["rate"] = 5 });   // five samples a second: the knock falls between two
            var report = Ok(s, "analysis.report", new JsonObject { ["kinds"] = new JsonArray("contacts") });
            var contacts = report["contacts"]!;
            var impacts = ((JsonArray)contacts["impacts"]!).Select(x => x!.AsObject()).ToList();
            var bodies = ((JsonArray)contacts["bodies"]!).Select(x => x!.AsObject()).ToList();
            foreach (var b in bodies) _out.WriteLine($"{b["name"]}: {b["peak_force_n"]} N at {b["peak_time_s"]} s");
            foreach (var i in impacts) _out.WriteLine($"impact {i["source"]} at {i["time"]}: {i["message"]}");
            Assert.NotEmpty(impacts);
            Assert.NotEmpty(bodies);
            var falling = bodies.Single(b => (string)b["name"]! == "Düşen");
            Assert.True((double)falling["peak_force_n"]! > 0);
        }
    }
}
