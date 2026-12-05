using System;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[api-render] A picture of the world without a screen: it looks where it is told, gives depth, and tints by an overlay.</summary>
    public class ApiRenderTests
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

        private static ApiSession ABox()
        {
            var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.2,0.2,0.2],\"position\":[0,0,0.1],\"fixed\":true,\"name\":\"Kutu\"}]}");
            return s;
        }

        private static float CentreDepth(JsonNode frame)
        {
            int w = (int)frame["width"]!, h = (int)frame["height"]!;
            var raw = Convert.FromBase64String((string)frame["data"]!);
            return BitConverter.ToSingle(raw, ((h / 2) * w + w / 2) * 4);
        }

        [Fact]
        public void ItLooksWhereItIsToldAndGivesTheDepth()
        {
            using var s = ABox();
            // a metre from the box's middle, level with it: the middle of the picture is its face, 0.9 m away
            var depth = Ok(s, "render.frame", "{\"eye\":[-1,0,0.2],\"target\":[0,0,0.2],\"width\":33,\"height\":25,\"depth\":true}");
            Assert.Equal("32FC1", (string)depth["encoding"]!);
            Assert.InRange(CentreDepth(depth), 0.89f, 0.91f);
            // from above: an object stands on its pose point, so the box rises from 0.1 m to 0.3 m and its top is 0.9 m below the eye
            Assert.InRange(CentreDepth(Ok(s, "render.frame", "{\"eye\":[0,0,1.2],\"target\":[0,0,0],\"width\":33,\"height\":25,\"depth\":true}")), 0.89f, 0.91f);
            var colour = Ok(s, "render.frame", "{\"object\":\"Kutu\",\"width\":64,\"height\":48}");
            Assert.Equal("rgb8", (string)colour["encoding"]!);
            Assert.Equal(64 * 48 * 3, Convert.FromBase64String((string)colour["data"]!).Length);
        }

        [Fact]
        public void TheWholeSceneIsFramedWhenNothingIsNamed()
        {
            using var s = ABox();
            var frame = Ok(s, "render.frame", "{\"width\":33,\"height\":25,\"depth\":true}");
            Assert.True(float.IsFinite(CentreDepth(frame)), "the framed scene is in the middle of the picture");
        }

        [Fact]
        public void OverlaysTintByTemperatureAndStress()
        {
            using var hot = new ApiSession();
            Ok(hot, "world.load", "{\"example\":\"surfaces\"}");
            var t = Ok(hot, "render.frame", "{\"width\":32,\"height\":24,\"overlay\":\"temperature\"}");
            Assert.Equal("temperature", (string)t["overlay"]!);
            Assert.True((double)t["scale"]!["high"]! > 100, "the blocks set out at 150 °C: " + t["scale"]!.ToJsonString());

            using var flex = new ApiSession();
            Ok(flex, "world.load", "{\"example\":\"esnek-govdeler\"}");
            Ok(flex, "sim.step", "{\"dt\":0.01,\"steps\":2}");
            var st = Ok(flex, "render.frame", "{\"width\":32,\"height\":24,\"overlay\":\"stress\"}");
            Assert.Equal("of yield", (string)st["scale"]!["unit"]!);

            Assert.Equal("unknown_overlay", Reason(flex, "render.frame", "{\"overlay\":\"sound\"}"));   // [analiz-katmanlari] docs/API.md: an unknown overlay is unknown_overlay
            Assert.Equal("invalid_param", Reason(flex, "render.frame", "{\"width\":5000}"));
            Assert.Equal("invalid_param", Reason(flex, "render.frame", "{\"eye\":[0,0,0],\"target\":[0,0,0]}"));
        }
    }
}
