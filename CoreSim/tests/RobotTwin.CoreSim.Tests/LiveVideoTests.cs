using System;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ai-rl-paralel-kalan] A video of the live run: one picture each 1/fps of simulated time however the steps fall, a GIF
    /// at the stop; a reload ends nothing it should not, and a stop with nothing recorded says so.
    /// </summary>
    public sealed class LiveVideoTests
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
        public void TheRunIsFilmedAtItsOwnRate()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.1,0.1,0.1],\"position\":[0,0,0.5],\"name\":\"Kutu\"}]}");
            Ok(s, "render.record", "{\"fps\":10,\"width\":64,\"height\":48,\"eye\":[1,-1,0.6],\"target\":[0,0,0.2]}");
            Ok(s, "sim.step", "{\"dt\":0.02,\"steps\":25}");   // 0.5 s in steps that do not fall on the frames
            Ok(s, "sim.step", "{\"dt\":0.5,\"steps\":1}");     // and 0.5 s in one step: its frames come from within it
            var film = Ok(s, "render.record_stop");
            Assert.Equal(11, (int)film["frames"]!);   // t = 0, 0.1 … 1.0
            var gif = Convert.FromBase64String((string)film["data"]!);
            Assert.Equal("GIF89a", Encoding.ASCII.GetString(gif, 0, 6));
            Assert.Equal(gif.Length, (int)film["bytes"]!);
            Assert.Equal("not_recording", (string)Request(s, "render.record_stop", "{}")["error"]!["data"]!["reason"]!);
            Assert.Equal("invalid_param", (string)Request(s, "render.record", "{\"width\":4}")["error"]!["data"]!["reason"]!);
        }
    }
}
