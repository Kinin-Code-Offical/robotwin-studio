using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[api-olaylar] Every event through the API carries its permanent code and an English message; the Turkish stays beside it.</summary>
    public class ApiEventCodeTests
    {
        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            var r = JsonNode.Parse(s.Handle(line)!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Fact]
        public void TheRunnersOwnEventsHaveCodesAndEnglish()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            var started = ((JsonArray)Ok(s, "events.poll")).Single(e => (string)e!["code"]! == EventCodes.WorldStarted)!;
            Assert.Equal("world", (string)started["source"]!);
            Assert.Equal("0 objects, 0 cables, 0 parts solved as one circuit", (string)started["message"]!);
            Assert.Contains("nesne", (string)started["message_tr"]!);
        }

        [Fact]
        public void APhysicsFailureKeepsItsCode()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"water-rocket\"}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"set\",\"id\":\"2 L PET şişe\",\"params\":{\"pressure\":10}}]}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":2}");
            var burst = ((JsonArray)Ok(s, "events.poll")).FirstOrDefault(e => (string)e!["code"]! == EventCodes.VesselBurst);
            Assert.False(burst == null, "the bottle over its wall's strength bursts");
            Assert.Equal("failure", (string)burst!["kind"]!);
            Assert.Contains("burst", (string)burst["message"]!);
            Assert.Contains("patladı", (string)burst["message_tr"]!);
        }

        [Fact]
        public void TheCodesAreListedWithWhatTheyMean()
        {
            using var s = new ApiSession();
            var codes = ((JsonArray)Ok(s, "events.codes")).ToDictionary(c => (string)c!["code"]!, c => (string)c!["description"]!);
            Assert.Equal(EventCodes.Descriptions.Count, codes.Count);
            Assert.Contains(EventCodes.VesselBurst, codes.Keys);
            Assert.Contains(EventCodes.FirmwareRunning, codes.Keys);
            Assert.All(codes.Values, d => Assert.False(string.IsNullOrWhiteSpace(d)));
        }
    }
}
