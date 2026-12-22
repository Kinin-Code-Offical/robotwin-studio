using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[render-kamera] The headless camera: orthographic scale, a lens by focal length, kept and following cameras, hidden objects, smoothing, the memory limit.</summary>
    public class ApiCameraTests
    {
        private readonly ITestOutputHelper _out;

        public ApiCameraTests(ITestOutputHelper output) => _out = output;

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

        private static ApiSession Cube(double z = 0)
        {
            var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"world\":true}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.1,0.1,0.1],\"name\":\"Kutu\",\"position\":[0,0," + z.ToString(System.Globalization.CultureInfo.InvariantCulture) + "]}]}");
            return s;
        }

        /// <summary>The instance ids of a row of an instance picture.</summary>
        private static int[] Row(JsonNode reading, int y)
        {
            int w = (int)reading["width"]!;
            var data = Convert.FromBase64String((string)reading["data"]!);
            return Enumerable.Range(0, w).Select(x => data[(y * w + x) * 2] | data[(y * w + x) * 2 + 1] << 8).ToArray();
        }

        [Fact]
        public void AnOrthographicCubeIsItsSizeInPixels()
        {
            using var s = Cube();
            var r = Ok(s, "render.frame", "{\"target\":[0,0,0.05],\"view\":\"front\",\"projection\":\"orthographic\",\"ortho_height_m\":0.5,\"width\":200,\"height\":200,\"output\":\"instance\"}");
            Assert.Equal("orthographic", (string)r["projection"]!);
            Assert.Equal(0.0025, (double)r["metres_per_pixel"]!, 9);
            int id = (int)r["instances"]![0]!["id"]!;
            int across = Row(r, 100).Count(x => x == id);
            _out.WriteLine($"{across} pixels across");
            Assert.InRange(across, 39, 41);   // 0.1 m at 2.5 mm a pixel, whatever the distance
            var far = Ok(s, "render.frame", "{\"target\":[0,0,0.05],\"view\":\"front\",\"distance\":5,\"projection\":\"orthographic\",\"ortho_height_m\":0.5,\"width\":200,\"height\":200,\"output\":\"instance\"}");
            Assert.Equal(across, Row(far, 100).Count(x => x == id));
        }

        [Fact]
        public void AFocalLengthIsItsAngle()
        {
            using var s = Cube();
            string view = "\"eye\":[-0.6,-0.4,0.3],\"target\":[0,0,0.05],\"width\":64,\"height\":48";
            var a = Ok(s, "render.frame", "{" + view + ",\"focal_mm\":18}");   // 36 mm across: 90°
            var b = Ok(s, "render.frame", "{" + view + ",\"fov_deg\":90}");
            Assert.Equal(90, (double)a["fov_deg"]!, 6);
            Assert.Equal((string)b["data"]!, (string)a["data"]!);
        }

        [Fact]
        public void APictureIsBoundedByItsMemoryAndSmoothedOnRequest()
        {
            using var s = Cube();
            var e = Send(s, "render.frame", "{\"width\":4096,\"height\":4096,\"samples\":4}")["error"]!["data"]!;
            Assert.Equal("invalid_param", (string)e["reason"]!);
            Assert.Equal(64L << 20, (long)e["expected"]!["max_bytes"]!);
            Assert.Equal(4096, (int)Ok(s, "render.frame", "{\"width\":4096,\"height\":8}")["width"]!);
            var smooth = Ok(s, "render.frame", "{\"width\":40,\"height\":30,\"samples\":4,\"target\":[0,0,0.05]}");
            Assert.Equal(40, (int)smooth["width"]!);
            Assert.Equal(4, (int)smooth["samples"]!);
            Assert.Equal(40 * 30 * 3, Convert.FromBase64String((string)smooth["data"]!).Length);
            Assert.Equal("invalid_param", (string)Send(s, "render.frame", "{\"samples\":3}")["error"]!["data"]!["reason"]!);
        }

        [Fact]
        public void AKeptCameraTurnsWithItsObject()
        {
            // [kamera-takip] a box spun about the vertical: the camera behind it goes round with it, one without "turn" does not
            using var s = Cube(0.05);
            Ok(s, "camera.add", "{\"name\":\"Arka\",\"follow\":\"Kutu\",\"offset\":[-1,0,0.2],\"turn\":true}");
            Ok(s, "camera.add", "{\"name\":\"Yan\",\"follow\":\"Kutu\",\"offset\":[-1,0,0.2]}");
            Ok(s, "object.set_pose", "{\"id\":\"Kutu\",\"position\":[0.3,0,0.05],\"rpy_deg\":[0,0,90]}");
            var turned = (JsonArray)Ok(s, "camera.list");
            Assert.True((bool)turned[0]!["turn"]!);
            Assert.Null(turned[1]!["turn"]);
            Assert.Equal(0.3, (double)turned[0]!["eye"]![0]!, 3);   // behind it: from +X round to +Y, the camera at −Y
            Assert.Equal(-1, (double)turned[0]!["eye"]![1]!, 3);
            Assert.Equal(-0.7, (double)turned[1]!["eye"]![0]!, 3);
            Assert.Equal("turn", (string)Send(s, "camera.add", "{\"name\":\"X\",\"target\":[0,0,0],\"view\":\"top\",\"turn\":true}")["error"]!["data"]!["param"]!);
        }

        [Fact]
        public void AKeptCameraFollowsItsObject()
        {
            using var s = Cube(0.5);
            var cam = Ok(s, "camera.add", "{\"name\":\"Takip\",\"follow\":\"Kutu\",\"offset\":[-1,0,0.2]}");
            Assert.Equal(-1, (double)cam["offset"]![0]!, 6);
            Ok(s, "camera.add", "{\"name\":\"Üst\",\"target\":[0,0,0],\"view\":\"top\",\"distance\":2}");
            Assert.Equal(2, ((JsonArray)Ok(s, "camera.list")).Count);
            double z0 = (double)Ok(s, "render.frame", "{\"camera\":\"Takip\",\"width\":32,\"height\":24}")["target"]![2]!;
            Ok(s, "sim.step", "{\"duration\":0.2}");
            var after = Ok(s, "render.frame", "{\"camera\":\"Takip\",\"width\":32,\"height\":24}");
            double z1 = (double)after["target"]![2]!;
            _out.WriteLine($"target z {z0:F4} → {z1:F4}");
            Assert.InRange(z0 - z1, 0.15, 0.25);   // it fell g·t²/2 ≈ 0.196 m and the camera kept it in the middle
            Assert.Equal(z1 + 0.2, (double)after["eye"]![2]!, 6);

            var e = Send(s, "render.frame", "{\"camera\":\"Takp\"}")["error"]!["data"]!;
            Assert.Equal("unknown_camera", (string)e["reason"]!);
            Assert.Equal("Takip", (string)e["suggestions"]![0]!);
            Ok(s, "camera.remove", "{\"name\":\"Üst\"}");
            Assert.Single((JsonArray)Ok(s, "camera.list"));
        }

        [Fact]
        public void AHiddenObjectIsNotInThePicture()
        {
            using var s = Cube();
            string view = "\"target\":[0,0,0.05],\"view\":\"iso\",\"distance\":1,\"width\":64,\"height\":48,\"output\":\"instance\"";
            Assert.NotEmpty((JsonArray)Ok(s, "render.frame", "{" + view + "}")["instances"]!);
            Assert.Empty((JsonArray)Ok(s, "render.frame", "{" + view + ",\"hide\":[\"Kutu\"]}")["instances"]!);
        }
    }
}
