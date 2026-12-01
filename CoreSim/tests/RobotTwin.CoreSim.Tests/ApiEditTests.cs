using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[d12-6] A world built through the API: parts added and wired, run, changed, and an edit that fails changes nothing.</summary>
    public class ApiEditTests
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

        private static string Reason(ApiSession s, string method, string paramsJson) => (string)Request(s, method, paramsJson)["error"]!["data"]!["reason"]!;

        private const string BatteryAndMotor = @"{""ops"":[
            {""op"":""add_part"",""part"":""bat-4aa"",""name"":""Pil"",""position"":[-0.1,0,0.02]},
            {""op"":""add_part"",""part"":""motor-tt"",""name"":""Motor"",""position"":[0.05,0,0.03],""fixed"":true},
            {""op"":""connect"",""a"":""Pil:+"",""b"":""Motor:A"",""awg"":22},
            {""op"":""connect"",""a"":""Pil:-"",""b"":""Motor:B"",""awg"":22}]}";

        [Fact]
        public void APartsCatalogueTellsWhatCanBeAdded()
        {
            using var s = new ApiSession();
            var motors = (JsonArray)Ok(s, "parts.list", "{\"query\":\"motor-tt\"}");
            var tt = motors.First(m => (string)m!["id"]! == "motor-tt")!;
            Assert.Contains("A", ((JsonArray)tt["pins"]!).Select(x => (string)x!));
            Assert.Equal("invalid_param", Reason(s, "parts.list", "{\"max\":0}"));
        }

        [Fact]
        public void AWorldIsBuiltWiredAndRun()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"seed\":3}");
            var built = Ok(s, "world.edit", BatteryAndMotor);
            Assert.Equal(4, ((JsonArray)built["ids"]!).Count);
            Assert.Equal(2, ((JsonArray)Ok(s, "object.list")).Count);
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":20}");
            var cables = (JsonArray)Ok(s, "cable.list");
            Assert.Equal(2, cables.Count);
            Assert.True(cables.All(c => System.Math.Abs((double)c!["current_a"]!) > 0.01), "the motor draws from the pack: " + cables.ToJsonString());

            // moved, set and taken off: the world is built again from its start with the same seed
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"move\",\"id\":\"Pil\",\"position\":[-0.2,0,0.02]},{\"op\":\"disconnect\",\"cable\":\"" + (string)cables[0]!["id"]! + "\"}]}");
            Assert.Equal(0.0, (double)Ok(s, "sim.status")["time"]!);
            Assert.Single((JsonArray)Ok(s, "cable.list"));
            var pose = (JsonArray)Ok(s, "object.get_pose", "{\"id\":\"Pil\"}")["position"]!;
            Assert.Equal(-0.2, (double)pose[0]!, 3);
        }

        [Fact]
        public void AnEditThatFailsChangesNothing()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            Ok(s, "world.edit", BatteryAndMotor);
            // the second edit is good, the third names a pin the motor does not have: none of them is made
            Assert.Equal("unknown_pin", Reason(s, "world.edit", @"{""ops"":[
                {""op"":""add_body"",""shape"":""box"",""size"":[0.05,0.05,0.05]},
                {""op"":""remove"",""id"":""Pil""},
                {""op"":""connect"",""a"":""Motor:A"",""b"":""Motor:X9""}]}"));
            Assert.Equal(2, ((JsonArray)Ok(s, "object.list")).Count);
            Assert.Equal("unknown_part", Reason(s, "world.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"no-such-part\"}]}"));
            Assert.Equal("invalid_param", Reason(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"size\":[0,1,1]}]}"));
            Assert.Equal("invalid_param", Reason(s, "world.edit", "{\"ops\":[{\"op\":\"fly\"}]}"));
            Assert.Equal("invalid_param", Reason(s, "world.edit", "{\"ops\":[{\"op\":\"set\",\"id\":\"Motor\",\"name\":\"Pil\"}]}"));   // a taken name
            using var v = new ApiSession();
            Ok(v, "world.load", "{\"example\":\"line-follower\",\"firmware\":false}");
            Assert.Equal("unsupported", Reason(v, "world.edit", BatteryAndMotor));
        }
    }
}
