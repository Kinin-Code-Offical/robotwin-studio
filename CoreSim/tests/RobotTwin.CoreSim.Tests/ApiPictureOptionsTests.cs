using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [render-kamera] render.frame's crop, clear background (RGBA and a PNG), see-through objects and section.
    /// </summary>
    public class ApiPictureOptionsTests
    {
        private static JsonObject Send(ApiSession s, string method, string args)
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

        private static byte[] Data(JsonNode r) => Convert.FromBase64String((string)r["data"]!);

        // the camera on +x looking back at the origin: box A (nearer) in front of box B
        private const string View = "\"eye\":[1.2,0,0.15],\"target\":[0,0,0.15],\"width\":64,\"height\":48";   // a box stands on its position: A spans z 0.1 … 0.2

        private static ApiSession Boxes()
        {
            var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"world\":true}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.1,0.1,0.1],\"name\":\"A\",\"position\":[0.3,0,0.1],\"fixed\":true},"
                + "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.2,0.2,0.2],\"name\":\"B\",\"position\":[-0.2,0,0.1],\"fixed\":true,\"material\":\"ALUMINIUM\"}]}");
            return s;
        }

        [Fact]
        public void ACropIsThatRegionOfThePicture()
        {
            using var s = Boxes();
            var full = Ok(s, "render.frame", "{" + View + "}");
            var part = Ok(s, "render.frame", "{" + View + ",\"crop\":[10,5,20,15]}");
            Assert.Equal((20, 15, 60), ((int)part["width"]!, (int)part["height"]!, (int)part["step"]!));
            byte[] a = Data(full), b = Data(part);
            for (int y = 0; y < 15; y++)
                for (int x = 0; x < 20 * 3; x++)
                    Assert.Equal(a[((y + 5) * 64 + 10) * 3 + x], b[y * 60 + x]);
            Assert.Equal((double)full["cx"]! - 10, (double)part["cx"]!, 9);
        }

        [Fact]
        public void AClearBackgroundKeepsOnlyTheObjects()
        {
            using var s = Boxes();
            var r = Ok(s, "render.frame", "{" + View + ",\"background\":\"transparent\",\"samples\":4}");
            Assert.Equal("rgba8", (string)r["encoding"]!);
            var px = Data(r);
            Assert.Equal(64 * 48 * 4, px.Length);
            Assert.Equal(0, px[3]);   // the top left corner: sky
            Assert.Equal(255, px[(24 * 64 + 32) * 4 + 3]);   // the middle: box A
            var png = Convert.FromBase64String((string)r["png"]!);
            Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, png.Take(4).ToArray());
            Assert.Equal(6, png[25]);   // IHDR's colour type: RGBA
        }

        [Fact]
        public void ASeeThroughObjectIsLaidOverWhatIsBehindIt()
        {
            using var s = Boxes();
            var normal = Data(Ok(s, "render.frame", "{" + View + "}"));
            var without = Data(Ok(s, "render.frame", "{" + View + ",\"hide\":[\"A\"]}"));
            var ghost = Ok(s, "render.frame", "{" + View + ",\"ghost\":[\"A\"],\"ghost_alpha\":0.35}");
            var g = Data(ghost);
            int mid = (24 * 64 + 32) * 3;
            Assert.NotEqual(normal[mid], without[mid]);   // A covers B in the middle
            for (int c = 0; c < 3; c++) Assert.Equal((byte)Math.Round(0.35 * normal[mid + c] + 0.65 * without[mid + c]), g[mid + c]);
            Assert.Equal(normal[3], g[3]);   // the sky is the same either way
        }

        [Fact]
        public void ASectionCutsAwayTheCamerasSide()
        {
            using var s = Boxes();
            float Depth(string extra)
            {
                var d = Data(Ok(s, "render.frame", "{" + View + ",\"output\":\"depth\"" + extra + "}"));
                return BitConverter.ToSingle(d, (24 * 64 + 32) * 4);
            }

            float whole = Depth("");
            Assert.InRange(whole, 0.84, 0.86);   // A's face at x = 0.35, the camera at 1.2
            float cut = Depth(",\"section\":{\"point\":[0,0,0],\"normal\":[1,0,0]}");
            Assert.True(cut >= 1.2f - 1e-4f, "the cut starts at x = 0: A (all on the camera's side) is gone, the depth is past the plane: " + cut);
            var r = Ok(s, "render.frame", "{" + View + ",\"section\":{\"point\":[0,0,0],\"normal\":[1,0,0]}}");
            Assert.Equal(1, (double)r["section"]!["normal"]![0]!, 9);
        }

        [Fact]
        public void WrongAsksAreRefused()
        {
            using var s = Boxes();
            var e = Send(s, "render.frame", "{" + View + ",\"crop\":[60,40,10,10]}")["error"]!["data"]!;
            Assert.Equal("invalid_param", (string)e["reason"]!);
            Assert.Equal(64, (int)e["expected"]!["width"]!);
            Assert.Equal("invalid_param", (string)Send(s, "render.frame", "{" + View + ",\"ghost\":[\"A\"],\"output\":\"depth\"}")["error"]!["data"]!["reason"]!);
            Assert.Equal("invalid_param", (string)Send(s, "render.frame", "{" + View + ",\"background\":\"blue\"}")["error"]!["data"]!["reason"]!);
            Assert.Equal("invalid_param", (string)Send(s, "render.frame", "{" + View + ",\"section\":{\"point\":[0,0,0],\"normal\":[0,0,0]}}")["error"]!["data"]!["reason"]!);
            Assert.Equal("unknown_object", (string)Send(s, "render.frame", "{" + View + ",\"ghost\":[\"Nope\"]}")["error"]!["data"]!["reason"]!);
        }
    }
}
