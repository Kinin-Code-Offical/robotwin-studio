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

        /// <summary>
        /// [resim-yarisi] What the world has not numbered (a vehicle's arena, its walls) is numbered in the order a picture first meets it: on every core,
        /// time after time, the same as on one, and no two things alike.
        /// </summary>
        [Theory]
        [InlineData("obstacle-avoider", false, "'eye':[0.6,-1.2,1.1],'target':[0,0,0]")]
        [InlineData("obstacle-avoider", false, "'object':'vehicle'")]
        [InlineData("servo-arm", true, "'view':'iso'")]
        public void WhatTheWorldHasNotNumberedIsNumberedAlikeEveryTime(string example, bool world, string look)
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"" + example + "\",\"world\":" + (world ? "true" : "false") + ",\"firmware\":false}");
            foreach (string style in new[] { "real", "flat" })
            {
                string req = ("{" + look + ",'width':200,'height':150,'output':'instance','style':'" + style + "'}").Replace('\'', '"');
                RayCamera.SingleCore = true;
                var one = Ok(s, "render.frame", req);
                RayCamera.SingleCore = false;
                var ids = one["instances"]!.AsArray().Select(x => (int)x!["id"]!).ToList();
                _out.WriteLine($"{example} {style}: " + string.Join(" ", one["instances"]!.AsArray().Select(x => (int)x!["id"]! + "=" + (string)x["object"]!)));
                Assert.Equal(ids.Count, ids.Distinct().Count());
                var raw = Convert.FromBase64String((string)one["data"]!);
                Assert.Empty(Enumerable.Range(0, raw.Length / 2).Select(i => raw[2 * i] | raw[2 * i + 1] << 8).Where(i => i != 0).Except(ids));
                for (int i = 0; i < 20; i++)
                {
                    var all = Ok(s, "render.frame", req);
                    Assert.Equal((string?)one["data"], (string?)all["data"]);
                    Assert.Equal(one["instances"]!.ToJsonString(), all["instances"]!.ToJsonString());
                }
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
