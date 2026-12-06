using System;
using System.Diagnostics;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [render-kamera-kalan] The ray camera's rows on every core give the picture one core gives, bit for bit, in every output
    /// (colour, depth, instance, points); an exploded picture moves the parts apart in a copy and the run's bodies stay put.
    /// </summary>
    [Collection("RayCameraCores")]
    public sealed class RenderCoresExplodedTests
    {
        private readonly ITestOutputHelper _out;

        public RenderCoresExplodedTests(ITestOutputHelper output) => _out = output;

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

        [Theory]
        [InlineData("line-follower")]
        [InlineData("servo-arm")]
        [InlineData("cloth")]
        public void EveryCoreDrawsThePictureOneCoreDraws(string example)
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"" + example + "\",\"world\":true,\"firmware\":false}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":20}");
            foreach (var output in new[] { "rgb", "depth", "instance", "points" })
            {
                string req = "{\"width\":200,\"height\":150,\"output\":\"" + output + "\",\"view\":\"iso\",\"shadows\":true}";
                RayCamera.SingleCore = true;
                var watch = Stopwatch.StartNew();
                var one = Ok(s, "render.frame", req);
                double single = watch.Elapsed.TotalMilliseconds;
                RayCamera.SingleCore = false;
                watch.Restart();
                var all = Ok(s, "render.frame", req);
                double many = watch.Elapsed.TotalMilliseconds;
                _out.WriteLine($"{example} {output}: one core {single:0} ms, every core {many:0} ms");
                Assert.Equal((string?)one["data"], (string?)all["data"]);
                Assert.Equal(one["instances"]?.ToJsonString(), all["instances"]?.ToJsonString());
                Assert.Equal(one["count"]?.ToJsonString(), all["count"]?.ToJsonString());
            }
        }

        [Fact]
        public void AnExplodedPictureMovesThePartsApartInACopy()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"servo-arm\",\"world\":true,\"firmware\":false}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":5}");
            var before = Ok(s, "world.describe").ToJsonString();
            string req = "{\"width\":160,\"height\":120,\"output\":\"instance\",\"view\":\"iso\"";
            var still = Ok(s, "render.frame", req + "}");
            var apart = Ok(s, "render.frame", req + ",\"exploded\":1}");
            Assert.NotEqual((string?)still["data"], (string?)apart["data"]);
            Assert.Equal(before, Ok(s, "world.describe").ToJsonString());   // the run's bodies did not move
            Assert.Equal("invalid_param", (string)Request(s, "render.frame", req + ",\"exploded\":2}")["error"]!["data"]!["reason"]!);
        }
    }
}
