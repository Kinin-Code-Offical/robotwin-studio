using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [h-kumas-durum] An outside tester's 0.12 report: a cloth's state could not be read. cloth.state gives its particles,
    /// stretch, shear, bending and folds: a cloth hung over a rod folds along the rod, one lying flat does not.
    /// </summary>
    public class ApiClothStateTests
    {
        private readonly ITestOutputHelper _out;

        public ApiClothStateTests(ITestOutputHelper output) => _out = output;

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

        private static WorldDocument Draped(bool overRod)
        {
            var w = new WorldDocument { Title = "Kumaş" };
            if (overRod)
            {
                var rod = w.AddBody("cylinder", 0.02, 0.02, 0.6, new WorldPose { Z = 0.3, Roll = 90 }, "ÇELİK");
                rod.Name = "Çubuk";
                rod.IsStatic = true;
            }

            var cloth = w.AddBody("box", 0.4, 0.4, 0.0003, new WorldPose { Z = overRod ? 0.35 : 0.002 }, "fabric");
            cloth.Name = "Örtü";
            cloth.MassKg = 0.15 * 0.4 * 0.4;
            cloth.Parameters[WorldPhysics.ClothKey] = "true";
            cloth.Parameters["cloth.cells"] = "16";
            return w;
        }

        [Fact]
        public void AClothHungOverARodFoldsAlongIt()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", new JsonObject { ["world_json"] = Draped(true).ToJson() });
            Ok(s, "sim.step", new JsonObject { ["duration"] = 1.5 });
            var list = (JsonArray)Ok(s, "cloth.list");
            Assert.Equal("Örtü", (string)list.Single()!["name"]!);
            var st = Ok(s, "cloth.state", new JsonObject { ["id"] = "Örtü", ["positions"] = true, ["max_points"] = 100 });
            _out.WriteLine(st.ToJsonString().Substring(0, 600));
            var folds = (JsonArray)st["folds"]!;
            Assert.NotEmpty(folds);   // over the rod: both halves hang, the cloth turns back on itself along it
            var f = folds.OrderByDescending(x => (double)x!["angle_deg"]!).First()!;
            Assert.InRange((double)f["angle_deg"]!, 120, 180);
            Assert.InRange((double)f["from"]![2]!, 0.25, 0.36);   // at the rod's height
            Assert.InRange((double)st["bend"]!["max_curvature_1_m"]!, 10, 1e4);
            Assert.True((int)st["stride"]! >= 3);   // 289 particles, at most 100 asked: every third
        }

        [Fact]
        public void AClothLyingFlatHasNoFoldAndIsNotStretched()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", new JsonObject { ["world_json"] = Draped(false).ToJson() });
            Ok(s, "sim.step", new JsonObject { ["duration"] = 0.5 });
            var st = Ok(s, "cloth.state", new JsonObject { ["id"] = "Örtü" });
            Assert.Empty((JsonArray)st["folds"]!);
            Assert.InRange((double)st["stretch"]!["max"]!, -0.05, 0.05);
            Assert.InRange((double)st["shear"]!["max_deg"]!, 0, 5);

            var e = Send(s, "cloth.state", new JsonObject { ["id"] = "Örtü2" })["error"]!["data"]!;
            Assert.Equal("Örtü", (string)e["suggestions"]![0]!);
        }
    }
}
