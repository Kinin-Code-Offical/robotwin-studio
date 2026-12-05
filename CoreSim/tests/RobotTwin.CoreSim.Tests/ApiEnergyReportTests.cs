using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [api-atomik] [enerji-ayri] An outside tester's 0.12 reports on energy.balance: a call refused for a wrong site name had
    /// already cleared the muted sites, and a heater and a cooler were summed into one line that read as nothing moving.
    /// </summary>
    public class ApiEnergyReportTests
    {
        private readonly ITestOutputHelper _out;

        public ApiEnergyReportTests(ITestOutputHelper output) => _out = output;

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

        [Fact]
        public void ARefusedCallLeavesTheSettingsAsTheyWere()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", new JsonObject { ["example"] = "sarkac", ["world"] = true });
            Ok(s, "energy.balance", new JsonObject { ["mute"] = new JsonArray("contact") });
            var e = Send(s, "energy.balance", new JsonObject { ["mute"] = new JsonArray("contact", "no-such-site") });
            Assert.NotNull(e["error"]);
            Assert.False((bool)e["error"]!["data"]!["world_modified"]!);
            var muted = ((JsonArray)Ok(s, "energy.balance")["muted"]!).Select(x => (string)x!).ToList();
            Assert.Equal(new[] { "contact" }, muted);   // as before the refused call, not cleared
        }

        [Fact]
        public void AHeaterAndACoolerAreTwoLines()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", new JsonObject { ["example"] = "empty", ["world"] = true });
            Ok(s, "world.edit", new JsonObject
            {
                ["ops"] = new JsonArray(
                    JsonNode.Parse("{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"fixed\":true,\"material\":\"aluminium\",\"position\":[0,0,0.1],\"params\":{\"heat.w\":10}}"),
                    JsonNode.Parse("{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"fixed\":true,\"material\":\"aluminium\",\"position\":[0.5,0,0.1],\"params\":{\"heat.w\":-10}}")),
            });
            Ok(s, "sim.step", new JsonObject { ["duration"] = 1.0 });
            var heat = ((JsonArray)Ok(s, "energy.balance")["sites"]!).Select(x => x!.AsObject()).Where(x => (string)x["site"]! == "heat source").ToList();
            foreach (var h in heat) _out.WriteLine($"{h["from"]} → {h["to"]}: {h["joules"]} J");
            var given = heat.Single(x => (string)x["to"]! == "thermal");
            var taken = heat.Single(x => (string)x["from"]! == "thermal");
            Assert.InRange((double)given["joules"]!, 9, 11);   // 10 W for 1 s in
            Assert.InRange((double)taken["joules"]!, 9, 11);   // and 10 W out, not netted to nothing
        }
    }
}
