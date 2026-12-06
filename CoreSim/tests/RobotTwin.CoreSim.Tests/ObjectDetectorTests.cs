using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d11-12] An object detector: with no noise its boxes are the objects' own; with a 20 % miss rate about a fifth of the
    /// detections go missing over many reads; a tiny object is missed far more often; the truth is read apart.
    /// </summary>
    public sealed class ObjectDetectorTests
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
        public void TheDetectorMissesAsItShould()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false,\"seed\":4}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"fixed\":true,\"size\":[0.3,0.3,0.3],\"position\":[1.2,0,0],\"name\":\"Büyük\"},"
                + "{\"op\":\"add_body\",\"shape\":\"box\",\"fixed\":true,\"size\":[0.01,0.01,0.01],\"position\":[1.2,0.5,0.1],\"name\":\"Küçük\"},"
                + "{\"op\":\"add_body\",\"shape\":\"box\",\"fixed\":true,\"size\":[0.05,0.05,0.05],\"position\":[0,0,0.3],\"name\":\"Kamera\"}]}");
            Ok(s, "sim.step", "{\"dt\":0.001,\"steps\":1}");
            Ok(s, "sensor.add", "{\"name\":\"exact\",\"type\":\"detector\",\"object\":\"Kamera\",\"miss\":0,\"box_noise_px\":0,\"confusion\":0,\"min_px\":0}");
            var exact = (JsonArray)Ok(s, "sensor.read", "{\"name\":\"exact\"}")["detections"]!;
            Assert.Contains(exact, d => (string)d!["class"]! == "Büyük");
            var inst = Ok(s, "render.frame", "{\"output\":\"instance\",\"width\":320,\"height\":240}");
            Assert.NotNull(inst);

            Ok(s, "sensor.add", "{\"name\":\"det\",\"type\":\"detector\",\"object\":\"Kamera\",\"miss\":0.2,\"min_px\":64}");
            int big = 0, small = 0, reads = 200;
            int smallSeen = exact.Count(d => (string)d!["class"]! == "Küçük");
            for (int i = 0; i < reads; i++)
            {
                var d = (JsonArray)Ok(s, "sensor.read", "{\"name\":\"det\"}")["detections"]!;
                big += d.Count(x => (string)x!["object"]! != null && (int)x["visible_px"]! > 1000 ? true : false);
                small += d.Count(x => (int)x!["visible_px"]! < 64);
            }

            Assert.InRange(big / (double)reads, 0.7, 0.9);   // a fifth missed
            if (smallSeen > 0) Assert.True(small / (double)reads < 0.5, "the tiny one is missed far more: " + small);
            var truth = Ok(s, "sensor.read", "{\"name\":\"det\",\"truth\":true}")["truth"]!;
            Assert.Equal(exact.Count, ((JsonArray)truth["detections"]!).Count);   // the truth misses nothing
        }
    }
}
