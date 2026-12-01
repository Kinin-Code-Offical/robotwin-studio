using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[d11-9][d11-3] Masks and points from the ray-cast camera: each pixel's class and object, and the points it saw.</summary>
    public class ApiVisionTests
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

        private static ApiSession TwoBoxes()
        {
            var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            Ok(s, "world.edit", @"{""ops"":[
                {""op"":""add_body"",""shape"":""box"",""size"":[0.2,0.2,0.2],""position"":[0,0,0],""fixed"":true,""name"":""A""},
                {""op"":""add_body"",""shape"":""box"",""size"":[0.2,0.2,0.1],""position"":[0.4,0,0],""fixed"":true,""name"":""B""}]}");
            return s;
        }

        private const string FromAbove = "\"eye\":[0.2,0,1.5],\"target\":[0.2,0,0],\"width\":64,\"height\":48";

        private static Dictionary<int, int> Counts(JsonNode frame)
        {
            var raw = Convert.FromBase64String((string)frame["data"]!);
            var counts = new Dictionary<int, int>();
            for (int i = 0; i + 1 < raw.Length; i += 2)
            {
                int id = raw[i] | (raw[i + 1] << 8);
                counts[id] = counts.TryGetValue(id, out int n) ? n + 1 : 1;
            }

            return counts;
        }

        [Fact]
        public void AnInstanceMaskNamesEveryObjectItShows()
        {
            using var s = TwoBoxes();
            var mask = Ok(s, "render.frame", "{" + FromAbove + ",\"output\":\"instance\"}");
            Assert.Equal("mono16", (string)mask["encoding"]!);
            var legend = ((JsonArray)mask["instances"]!).ToDictionary(x => (string)x!["name"]!, x => (int)x!["id"]!);
            Assert.Equal(new[] { "A", "B" }, legend.Keys.OrderBy(x => x));
            var counts = Counts(mask);
            Assert.True(counts[legend["A"]] > 20 && counts[legend["B"]] > 20, "both boxes cover pixels");
            Assert.True(counts[0] > 100, "the floor and the sky have no instance");
            // the ids stay: the same world asked again gives the same numbers
            var again = ((JsonArray)Ok(s, "render.frame", "{" + FromAbove + ",\"output\":\"instance\"}")["instances"]!).ToDictionary(x => (string)x!["name"]!, x => (int)x!["id"]!);
            Assert.Equal(legend, again);
        }

        [Fact]
        public void ASegmentationGivesEachPixelsClass()
        {
            using var s = TwoBoxes();
            var seg = Ok(s, "render.frame", "{" + FromAbove + ",\"output\":\"segmentation\"}");
            var classes = ((JsonArray)seg["classes"]!).ToDictionary(x => (string)x!["name"]!, x => (int)x!["id"]!);
            Assert.Contains("floor", classes.Keys);
            Assert.Contains("body", classes.Keys);
            var counts = Counts(seg);
            Assert.True(counts[classes["body"]] > 40);
            Assert.Equal(RayCamera.Classes.ToList().IndexOf("body"), classes["body"]);
        }

        [Fact]
        public void APointCloudLiesOnWhatTheCameraSaw()
        {
            using var s = TwoBoxes();
            var cloud = Ok(s, "render.frame", "{" + FromAbove + ",\"output\":\"points\"}");
            Assert.Equal("xyz32", (string)cloud["encoding"]!);
            int n = (int)cloud["count"]!;
            var raw = Convert.FromBase64String((string)cloud["data"]!);
            Assert.Equal(n * 12, raw.Length);
            var z = Enumerable.Range(0, n).Select(i => BitConverter.ToSingle(raw, i * 12 + 8)).ToList();
            Assert.All(z, v => Assert.InRange(v, -0.001f, 0.201f));   // the floor, the low box's top, the tall box's top
            Assert.Contains(z, v => Math.Abs(v - 0.2f) < 0.002f);
            Assert.Contains(z, v => Math.Abs(v - 0.1f) < 0.002f);
        }

        [Fact]
        public void TheMountedCameraGivesTheSameOutputs()
        {
            using var s = TwoBoxes();
            var types = ((JsonArray)Ok(s, "sensor.types")).Select(x => (string)x!).ToList();
            Assert.Contains("segmentation", types);
            Assert.Contains("instance", types);
            Assert.Contains("pointcloud", types);
            Ok(s, "sensor.add", "{\"type\":\"instance\",\"name\":\"maske\",\"object\":\"A\",\"offset\":[-0.3,0,0.3],\"width\":32,\"height\":24}");
            var r = Ok(s, "sensor.read", "{\"name\":\"maske\"}");
            Assert.Equal("mono16", (string)r["encoding"]!);
            Assert.Equal(32 * 24 * 2, Convert.FromBase64String((string)r["data"]!).Length);
        }
    }
}
