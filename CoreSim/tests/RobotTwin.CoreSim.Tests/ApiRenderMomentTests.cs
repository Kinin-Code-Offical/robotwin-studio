using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[render-olay] The replay drawn at an event, at a channel's peak, between samples, on a fixed scale; the object under a pixel.</summary>
    public class ApiRenderMomentTests
    {
        private readonly ITestOutputHelper _out;

        public ApiRenderMomentTests(ITestOutputHelper output) => _out = output;

        private static JsonObject Send(ApiSession s, string method, string args = "{}")
        {
            string line = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = JsonNode.Parse(args) }.ToJsonString();
            return JsonNode.Parse(s.Handle(line)!)!.AsObject();
        }

        private static JsonNode Ok(ApiSession s, string method, string args = "{}")
        {
            var r = Send(s, method, args);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static JsonNode Error(ApiSession s, string method, string args) => Send(s, method, args)["error"]!["data"]!;

        private static ApiSession Dropped(out string box)
        {
            var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            box = (string)Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[0,0,0.5],\"name\":\"Kutu\"}]}")["ids"]![0]!;
            Ok(s, "analysis.run", "{\"seconds\":0.5,\"accuracy\":\"fast\",\"rate\":200}");
            return s;
        }

        private const string Small = "\"width\":32,\"height\":24";

        [Fact]
        public void AFrameIsDrawnAtTheImpactAndAtTheFastestMoment()
        {
            using var s = Dropped(out string box);
            double fall = Math.Sqrt(2 * 0.475 / 9.81);   // from 0.5 m to its half width above the floor
            var at = Ok(s, "analysis.frame", "{\"event\":{\"code\":\"impact\"}," + Small + "}");
            _out.WriteLine(at["moment"]!.ToJsonString());
            Assert.Equal("impact", (string)at["moment"]!["event"]!["code"]!);
            Assert.InRange((double)at["time"]!, fall - 0.01, fall + 0.02);
            var before = Ok(s, "analysis.frame", "{\"event\":{\"code\":\"impact\",\"offset_s\":-0.1}," + Small + "}");
            Assert.Equal((double)at["time"]! - 0.1, (double)before["time"]!, 6);

            string v = ((JsonArray)Ok(s, "analysis.channels", "{\"prefix\":\"body/\"}")).Select(c => (string)c!["name"]!).First(n => n.EndsWith("/v", StringComparison.Ordinal));
            var peak = Ok(s, "analysis.frame", "{\"peak\":{\"channel\":\"" + v + "\"}," + Small + "}");
            Assert.InRange((double)peak["time"]!, fall - 0.02, fall + 0.01);   // the fastest just before it lands
            Assert.InRange((double)peak["moment"]!["peak"]!["value"]!, 0.9 * 9.81 * fall, 1.05 * 9.81 * fall);

            var e = Error(s, "analysis.frame", "{\"event\":{\"code\":\"part_failed\"}," + Small + "}");
            Assert.Equal("unknown_event", (string)e["reason"]!);
            Assert.Contains("impact", ((JsonArray)e["suggestions"]!).Select(x => (string)x!));
            Assert.Equal("out_of_range", (string)Error(s, "analysis.frame", "{\"time\":5," + Small + "}")["reason"]!);
            Assert.Equal("out_of_range", (string)Error(s, "analysis.frame", "{\"event\":{\"code\":\"impact\",\"index\":999}," + Small + "}")["reason"]!);
        }

        [Fact]
        public void AFrameBetweenSamplesIsPlacedBetweenThemAndMarked()
        {
            using var s = Dropped(out string box);
            var on = Ok(s, "analysis.frame", "{\"time\":0.1," + Small + ",\"object\":\"Kutu\"}");
            Assert.False((bool)on["interpolated"]!);
            var between = Ok(s, "analysis.frame", "{\"time\":0.1025," + Small + ",\"object\":\"Kutu\"}");
            var next = Ok(s, "analysis.frame", "{\"time\":0.105," + Small + ",\"object\":\"Kutu\"}");
            Assert.True((bool)between["interpolated"]!);
            Assert.Equal(0.1, (double)between["sample_time"]!, 6);
            double z0 = (double)on["target"]![2]!, z1 = (double)between["target"]![2]!, z2 = (double)next["target"]![2]!;
            Assert.InRange(z1, z2 + 1e-6, z0 - 1e-6);   // the box between where the two samples had it
        }

        [Fact]
        public void AFixedScaleGivesTheSameColourTheSameValue()
        {
            using var s = Dropped(out string box);
            string scale = ",\"overlay\":\"speed\",\"scale\":{\"min\":0,\"max\":4,\"palette\":\"viridis\"}";
            var a = Ok(s, "analysis.frame", "{\"time\":0.05," + Small + scale + "}");
            var b = Ok(s, "analysis.frame", "{\"time\":0.25," + Small + scale + "}");
            Assert.Equal(a["scale"]!.ToJsonString(), b["scale"]!.ToJsonString());
            Assert.Equal("viridis", (string)a["scale"]!["palette"]!);
            // the default is the whole recording's range: the same in every frame too
            var c = Ok(s, "analysis.frame", "{\"time\":0.05," + Small + ",\"overlay\":\"speed\"}");
            var d = Ok(s, "analysis.frame", "{\"time\":0.25," + Small + ",\"overlay\":\"speed\"}");
            Assert.Equal(c["scale"]!.ToJsonString(), d["scale"]!.ToJsonString());
            Assert.Equal((0.267, 0.005, 0.329), ApiSession.PaletteColour("viridis", 0));
            Assert.Equal((1.0, 1.0, 1.0), ApiSession.PaletteColour("grey", 1));
            var two = Ok(s, "analysis.frame", "{\"time\":0.25," + Small + ",\"overlays\":[{\"kind\":\"speed\",\"alpha\":0.5},{\"kind\":\"stress\"}]}");
            Assert.Equal(2, ((JsonArray)two["overlays"]!).Count);
            Assert.Equal("invalid_param", (string)Error(s, "analysis.frame", "{\"time\":0.1," + Small + ",\"overlay\":\"speed\",\"scale\":{\"palette\":\"rainbow\"}}")["reason"]!);
            Assert.Equal("invalid_param", (string)Error(s, "analysis.frame", "{\"time\":0.1," + Small + ",\"overlay\":\"speed\",\"scale\":{\"min\":0,\"log\":true}}")["reason"]!);
        }

        [Fact]
        public void APixelSaysWhatItSees()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"world\":true}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[0,0,0.5],\"name\":\"Kutu\"}]}");
            string view = "\"eye\":[-1,0,0.525],\"target\":[0,0,0.525],\"width\":320,\"height\":240,\"fov_deg\":60";
            var mid = Ok(s, "render.pick", "{\"x\":159.5,\"y\":119.5," + view + "}");
            _out.WriteLine(mid.ToJsonString());
            Assert.True((bool)mid["hit"]!);
            Assert.Equal("Kutu", (string)mid["name"]!);
            Assert.InRange((double)mid["distance"]!, 0.975 - 1e-3, 0.975 + 1e-3);   // to its near face (its centre half a side above its origin)
            Assert.InRange((double)mid["normal"]![0]!, -1.0001, -0.999);
            var low = Ok(s, "render.pick", "{\"x\":159.5,\"y\":239," + view + "}");
            Assert.Equal("floor", (string)low["object"]!);
            Assert.Equal("invalid_param", (string)Error(s, "render.pick", "{\"x\":400,\"y\":10," + view + "}")["reason"]!);
        }

        [Fact]
        public void AVideoIsCutRoundAnEvent()
        {
            using var s = Dropped(out _);
            string dir = Path.Combine(Path.GetTempPath(), "rw-render-olay-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                Directory.CreateDirectory(dir);
                var v = Ok(s, "analysis.video", "{\"path\":\"" + Path.Combine(dir, "impact.gif").Replace("\\", "\\\\") + "\",\"around\":{\"event\":{\"code\":\"impact\"},\"before_s\":0.1,\"after_s\":0.1},\"fps\":20,\"width\":32,\"height\":24}");
                double impact = (double)Ok(s, "analysis.frame", "{\"event\":{\"code\":\"impact\"}," + Small + "}")["time"]!;
                Assert.Equal(impact - 0.1, (double)v["from"]!, 6);
                Assert.Equal(impact + 0.1, (double)v["to"]!, 6);
                Assert.Equal(5, (int)v["frames"]!);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Fact]
        public void ASolvedPartIsDrawnBent()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            string bar = (string)Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.1,0.02,0.02],\"position\":[0,0,0.2],\"name\":\"Kiris\"}]}")["ids"]![0]!;
            Ok(s, "analysis.run", "{\"seconds\":0.25,\"accuracy\":\"fast\",\"rate\":100,\"stress\":[\"" + bar + "\"],\"fem\":{\"instants\":2}}");
            string view = "\"time\":0.24,\"width\":48,\"height\":36,\"object\":\"Kiris\",\"overlay\":\"stress\"";
            var flat = Ok(s, "analysis.frame", "{" + view + "}");
            var bent = Ok(s, "analysis.frame", "{" + view + ",\"deform_scale\":20000}");
            Assert.Equal(20000, (double)bent["deform_scale"]!);
            Assert.NotEqual((string)flat["data"]!, (string)bent["data"]!);   // the part drawn by its bent surface, not its box
        }
    }
}
