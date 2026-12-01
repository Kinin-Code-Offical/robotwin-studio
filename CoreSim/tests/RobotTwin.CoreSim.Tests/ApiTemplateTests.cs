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
            Assert.True(names.Count >= 30, "only " + names.Count + " examples");
            Assert.Empty(WorldCatalog.Names.Intersect(WorldCatalog.AppOnly));
        }

        [Fact]
        public void AnAppOnlyOrUnknownExampleSaysWhy()
        {
            using var s = new ApiSession();
            var app = Request(s, "world.load", "{\"example\":\"sonar\"}")["error"]!;
            Assert.Equal("invalid_param", (string)app["data"]!["reason"]!);
            Assert.Contains("only in the app", (string)app["message"]!);
            var unknown = Request(s, "world.load", "{\"example\":\"no-such-world\"}")["error"]!;
            Assert.Contains("servo-arm", (string)unknown["message"]!);
        }
    }
}
