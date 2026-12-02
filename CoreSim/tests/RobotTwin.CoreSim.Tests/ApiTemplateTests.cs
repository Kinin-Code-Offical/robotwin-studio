using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [api-sablon] The API opens the app's ready-made worlds by the app's names: every name it lists loads and runs, a
    /// name the app alone builds says so, and an unknown one lists the names.
    /// </summary>
    public class ApiTemplateTests
    {
        public static IEnumerable<object[]> Names() => ApiSession.Examples.Select(n => new object[] { n });

        private static JsonObject Request(ApiSession s, string method, string paramsJson)
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            return JsonNode.Parse(s.Handle(line)!)!.AsObject();
        }

        [Theory]
        [MemberData(nameof(Names))]
        public void EveryListedExampleLoadsAndRuns(string name)
        {
            using var s = new ApiSession();
            var load = Request(s, "world.load", "{\"example\":\"" + name + "\",\"firmware\":false}");
            Assert.True(load["error"] == null, name + ": " + load["error"]?.ToJsonString());
            var step = Request(s, "sim.step", "{\"dt\":0.01,\"steps\":5}");
            Assert.True(step["error"] == null, name + ": " + step["error"]?.ToJsonString());
            Assert.InRange((double)step["result"]!["time"]!, 0.049, 0.051);
        }

        [Fact]
        public void HelloListsTheExamplesAndTheyAreTheAppsNames()
        {
            using var s = new ApiSession();
            var names = ((JsonArray)Request(s, "hello", "{}")["result"]!["examples"]!).Select(n => (string)n!).ToList();
            Assert.Equal(ApiSession.Examples, names);
            Assert.Contains("car", names);
            Assert.Contains("factory-cell", names);
            Assert.Contains("esnek-govdeler", names);
            Assert.True(names.Count >= 44, "only " + names.Count + " examples");
            Assert.Empty(WorldCatalog.Names.Intersect(WorldCatalog.AppOnly));
        }

        /// <summary>[api-sablon] Since 0.12 every template of the app opens by name (the last fourteen built in the core too); an unknown name lists them.</summary>
        [Fact]
        public void EveryTemplateOfTheAppOpensAndAnUnknownOneListsTheNames()
        {
            Assert.Empty(WorldCatalog.AppOnly);
            foreach (var name in new[] { "two-boards", "displays", "sonar", "motor-wheel", "prop-stand", "mini-drone", "mecanum", "lights",
                                         "line-follower", "sensor-rover", "camera-line", "wind-lab", "arazi-parkuru", "kapali-atolye" })
                Assert.Contains(name, ApiSession.Examples);
            using var s = new ApiSession();
            Assert.Null(Request(s, "world.load", "{\"example\":\"sonar\",\"firmware\":false}")["error"]);
            var unknown = Request(s, "world.load", "{\"example\":\"no-such-world\"}")["error"]!;
            Assert.Contains("servo-arm", (string)unknown["message"]!);
        }
    }
}
