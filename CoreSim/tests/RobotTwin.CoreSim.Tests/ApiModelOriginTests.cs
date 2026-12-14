using System;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [api-koken] A model in the world stands by the middle of its base, as every object does, and says where its own origin is
    /// when that is elsewhere; with origin "own" the position given is the model's origin, so a cam drawn off its shaft is off it.
    /// </summary>
    public class ApiModelOriginTests
    {
        [Fact]
        public void ACamDrawnOffItsOriginKeepsItsThrow()
        {
            using var s = new ApiSession();
            JsonNode Ok(string method, string p)
            {
                var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + p + "}")!)!;
                Assert.True(r["result"] != null, r["error"]?.ToJsonString());
                return r["result"]!;
            }

            Ok("model.new", "{\"title\":\"Kam\"}");
            Ok("model.edit", "{\"ops\":[{\"op\":\"add_shape\",\"kind\":\"cylinder\",\"at\":[15,0,0]}]}");
            Ok("world.load", "{\"example\":\"empty\",\"firmware\":false}");
            var r = Ok("world.edit", "{\"ops\":[{\"op\":\"add_model\",\"origin\":\"own\",\"position\":[0.2,0.1,0.3],\"rpy_deg\":[0,0,90]},{\"op\":\"add_model\",\"position\":[0.4,0.1,0.3]}]}");
            var ids = (JsonArray)r["ids"]!;
            double[] At(int k)
            {
                var p = Ok("object.get_pose", "{\"id\":\"" + (string)ids[k]! + "\"}")["position"]!;
                return new[] { (double)p[0]!, (double)p[1]!, (double)p[2]! };
            }

            // turned a quarter about its own origin: its middle is 15 mm along y from where it was put
            var own = At(0);
            Assert.Equal(0.2, own[0], 6);
            Assert.Equal(0.115, own[1], 6);
            Assert.Equal(0.3, own[2], 6);
            var middle = At(1);
            Assert.Equal(0.4, middle[0], 6);
            var said = (JsonArray)r["warnings"]!;
            Assert.Single(said);
            Assert.Contains("[0.385, 0.1, 0.3]", (string)said[0]!);
        }
    }
}
