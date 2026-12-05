using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [h-isil-ayrim] An outside tester's 0.12 report: a part's hottest, mean and inner temperatures could not be read apart.
    /// thermal.list gives its surface's hottest and mean, its core, its mean and its range: a plastic block cooling in the
    /// air is coldest at its surface and warmest at its core; a small steel cube is one temperature.
    /// </summary>
    public class ApiThermalSplitTests
    {
        private readonly ITestOutputHelper _out;

        public ApiThermalSplitTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, JsonObject? args = null)
        {
            string line = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = args ?? new JsonObject() }.ToJsonString();
            var r = JsonNode.Parse(s.Handle(line)!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Fact]
        public void ACoolingBlockIsWarmestAtItsCore()
        {
            var w = new WorldDocument { Title = "Soğuma" };
            var block = w.AddBody("box", 0.08, 0.08, 0.08, new WorldPose { Z = 0.3 }, "PLA");
            block.Name = "Blok";
            block.IsStatic = true;
            block.Parameters["temperature"] = "80";
            var cube = w.AddBody("box", 0.01, 0.01, 0.01, new WorldPose { X = 0.3, Z = 0.3 }, "ÇELİK");
            cube.Name = "Küp";
            cube.IsStatic = true;
            cube.Parameters["temperature"] = "80";
            using var s = new ApiSession();
            Ok(s, "world.load", new JsonObject { ["world_json"] = w.ToJson() });
            Ok(s, "sim.step", new JsonObject { ["duration"] = 30.0 });
            var rows = ((JsonArray)Ok(s, "thermal.list")).Select(x => x!.AsObject()).ToList();
            foreach (var r in rows) _out.WriteLine(r.ToJsonString());
            var b = rows.Single(r => (string)r["name"]! == "Blok");
            Assert.False((bool)b["lumped"]!);
            double surface = (double)b["surface_mean_c"]!, mean = (double)b["mean_c"]!, core = (double)b["core_c"]!;
            Assert.True(surface < mean && mean < core, $"surface {surface:F2} < mean {mean:F2} < core {core:F2}");
            Assert.True(core > 70 && surface < 79);   // plastic: its middle still hot, its skin cooling
            Assert.InRange((double)b["max_c"]!, core - 1e-9, 80.01);
            var c = rows.Single(r => (string)r["name"]! == "Küp");
            Assert.True((bool)c["lumped"]!);
            Assert.Equal((double)c["core_c"]!, (double)c["surface_mean_c"]!);
        }
    }
}
