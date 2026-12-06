using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ai-goruntu-kanallari] The picture channels for AI: a sphere's normals match the analytic ones, a box moving across the
    /// view moves f·v/d pixels a second at the centre (and dt of that a frame), a box half behind another is half visible,
    /// two materials get two ids that stay, a wireframe has the box's edges, field:temperature reads the hot box.
    /// </summary>
    public sealed class ImageChannelsTests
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

        private static float[] Floats(JsonNode r)
        {
            var b = Convert.FromBase64String((string)r["data"]!);
            var f = new float[b.Length / 4];
            Buffer.BlockCopy(b, 0, f, 0, b.Length);
            return f;
        }

        [Fact]
        public void TheChannelsMeasureWhatTheyShow()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"sphere\",\"size\":[0.2,0.2,0.2],\"position\":[0,0,0.5],\"name\":\"Küre\"}]}");
            Ok(s, "sim.step", "{\"dt\":0.0001,\"steps\":1}");   // the scene is built with its first step
            const int W = 64, H = 64;
            var n = Floats(Ok(s, "render.frame", "{\"width\":64,\"height\":64,\"output\":\"normal\",\"eye\":[1,0,0.6],\"target\":[0,0,0.6],\"fov_deg\":20}"));
            // a body's position is its base: the sphere's centre is 0.1 m above it, at z 0.6
            // the centre pixel sees the sphere's nearest point: normal +x
            int c = (H / 2) * W + W / 2;
            Assert.True(n[3 * c] > 0.99, $"centre normal {n[3 * c]} {n[3 * c + 1]} {n[3 * c + 2]}");
            // a pixel off to the side: the analytic normal of the ray's hit on the sphere
            int u = W / 2 + 8, v = H / 2;
            double f = W / 2.0 / Math.Tan(10 * Math.PI / 180);
            double ny = -(u + 0.5 - W / 2.0) / f, nz = -(v + 0.5 - H / 2.0) / f;
            var ray = new[] { 1.0, ny, nz };
            double len = Math.Sqrt(ray.Sum(x => x * x));
            var d = new[] { -ray[0] / len, ray[1] / len, ray[2] / len };   // camera at +x looking -x: its forward is world -x, its left world -y
            // the camera looks along -x from (1, 0, 0.5): world ray (−1, −ny, nz)/len
            var wd = new[] { -1 / len, -ny / len, nz / len };
            var o = new[] { 1.0, 0, 0 };   // relative to the sphere's centre
            double b = o.Zip(wd, (x, y) => x * y).Sum(), cc = o.Sum(x => x * x) - 0.01;
            double t = -b - Math.Sqrt(b * b - cc);
            var hit = o.Zip(wd, (x, y) => x + t * y).ToArray();
            int k = v * W + u;
            for (int i = 0; i < 3; i++) Assert.Equal(hit[i] / 0.1, n[3 * k + i], 2);

            // motion: a box at 0.5 m/s across a camera 1 m away
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.1,0.1,0.1],\"position\":[0,0,1.5],\"name\":\"Kutu\"}]}");
            Ok(s, "sim.step", "{\"dt\":0.0001,\"steps\":1}");
            Ok(s, "object.set_pose", "{\"id\":\"Kutu\",\"velocity\":[0.5,0,0]}");
            string cam = "\"eye\":[0,-1,1.55],\"target\":[0,0,1.55],\"fov_deg\":30,\"width\":64,\"height\":64";
            var m = Floats(Ok(s, "render.frame", "{\"output\":\"motion\"," + cam + "}"));
            double fm = 32 / Math.Tan(15 * Math.PI / 180);
            double expected = fm * 0.5 / 0.95;   // the box's front face is 0.95 m from the camera
            Assert.InRange(Math.Abs(m[2 * c]), expected * 0.97, expected * 1.03);
            Assert.True(Math.Abs(m[2 * c + 1]) < expected * 0.05);
            var flow = Floats(Ok(s, "render.frame", "{\"output\":\"flow\",\"dt\":0.1," + cam + "}"));
            Assert.Equal(m[2 * c] * 0.1, flow[2 * c], 3);

            // visibility, material, wireframe, the temperature field
            using var t2 = new ApiSession();
            Ok(t2, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Ok(t2, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.2,0.2,0.2],\"position\":[0,0,0.1],\"name\":\"Ön\",\"material\":\"PLA\",\"params\":{\"temperature\":\"60\"}},{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.2,0.2,0.2],\"position\":[0.5,0.1,0.1],\"name\":\"Arka\",\"material\":\"Çelik\"}]}");
            Ok(t2, "sim.step", "{\"dt\":0.01,\"steps\":2}");
            string view = "\"eye\":[-1.2,0,0.15],\"target\":[0.3,0,0.1],\"fov_deg\":40,\"width\":96,\"height\":64";
            var vis = (JsonArray)Ok(t2, "render.frame", "{\"output\":\"visibility\"," + view + "}")["visibility"]!;
            double Frac(string name) => (double)vis.First(x => (string)x!["name"]! == name)!["fraction"]!;
            Assert.True(Frac("Ön") > 0.98);
            Assert.InRange(Frac("Arka"), 0.05, 0.9);
            var mat1 = (JsonArray)Ok(t2, "render.frame", "{\"output\":\"material\"," + view + "}")["materials"]!;
            Assert.True(mat1.Count >= 2, mat1.ToJsonString());
            var mat2 = (JsonArray)Ok(t2, "render.frame", "{\"output\":\"material\",\"eye\":[-1,0.3,0.4],\"target\":[0.3,0,0.1],\"width\":48,\"height\":32}")["materials"]!;
            foreach (var x in mat2) Assert.Contains(mat1, y => (int)y!["id"]! == (int)x!["id"]! && (string)y["name"]! == (string)x["name"]! || !mat1.Any(z => (string)z!["name"]! == (string)x!["name"]!));
            var wire = Ok(t2, "render.frame", "{\"output\":\"wireframe\"," + view + "}");
            var px = Convert.FromBase64String((string)wire["data"]!);
            Assert.True(Enumerable.Range(0, px.Length / 3).Count(i => px[3 * i] == 0) > 50, "the boxes' edges are drawn");
            var temp = Floats(Ok(t2, "render.frame", "{\"output\":\"field:temperature\"," + view + "}"));
            Assert.Contains(temp, x => x > 55 && x < 61);
            Assert.Equal("invalid_param", (string)Request(t2, "render.frame", "{\"output\":\"field:colour\"}")["error"]!["data"]!["reason"]!);
        }
    }
}
