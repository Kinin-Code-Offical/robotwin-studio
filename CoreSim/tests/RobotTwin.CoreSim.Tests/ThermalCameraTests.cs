using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [termal-kamera] A block at 80 °C on the floor seen from above by a thermal camera: its pixels read its temperature
    /// (as a radiometer: its emissivity and the room reflected), within the camera's noise; the floor reads the room.
    /// </summary>
    public sealed class ThermalCameraTests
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
        public void AHotBlockReadsItsTemperatureAndTheFloorTheRoom()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.2,0.2,0.1],\"position\":[0,0,0.05],\"name\":\"Sıcak\",\"params\":{\"temperature\":\"80\"}}]}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":2}");
            Ok(s, "sensor.add", "{\"name\":\"ir\",\"type\":\"thermal_camera\",\"offset\":[0,0,1.2],\"rpy_deg\":[0,90,0],\"width\":80,\"height\":60,\"fov_deg\":40,\"netd_k\":0.05}");
            var r = Ok(s, "sensor.read", "{\"name\":\"ir\"}");
            Assert.Equal("32FC1", (string)r["encoding"]!);
            int w = (int)r["width"]!, h = (int)r["height"]!;
            var bytes = Convert.FromBase64String((string)r["data"]!);
            var t = new float[w * h];
            Buffer.BlockCopy(bytes, 0, t, 0, bytes.Length);
            double centre = t[(h / 2) * w + w / 2], corner = t[2 * w + 2];
            var objects = (JsonObject)r["objects"]!;
            double block = (double)objects.First().Value!;
            Assert.InRange(block, 70, 80.01);   // 80 °C seen through its emissivity, the room reflected
            Assert.InRange(centre, block - 0.3, block + 0.3);   // the camera's noise is 50 mK
            Assert.InRange(corner, 15, 30);   // the floor at the room's temperature
            Assert.NotEmpty(Convert.FromBase64String((string)r["png"]!));
            Assert.Equal("invalid_param", (string)Request(s, "sensor.add", "{\"name\":\"x\",\"type\":\"thermal_camera\",\"palette\":\"neon\"}")["error"]!["data"]!["reason"]!);
        }

        /// <summary>
        /// [termal-alan] A post on a hot plate is hot at its foot and cold at its top, and its picture with it: every pixel of it had
        /// the post's mean temperature.
        /// </summary>
        [Fact]
        public void EachPixelReadsThePartWhereItLooks()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.2,0.2,0.02],\"position\":[0,0,0],\"name\":\"Plaka\",\"fixed\":true,\"material\":\"aluminium\",\"params\":{\"temperature\":\"150\"}},"
                + "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.03,0.03,0.12],\"position\":[0,0,0.02],\"name\":\"Direk\",\"material\":\"PLA\"}]}");
            Ok(s, "sensor.add", "{\"name\":\"ir\",\"type\":\"thermal_camera\",\"offset\":[-0.5,0,0.08],\"width\":41,\"height\":61,\"fov_deg\":12,\"netd_k\":0}");
            Ok(s, "sim.step", "{\"dt\":0.02,\"steps\":1500}");
            var r = Ok(s, "sensor.read", "{\"name\":\"ir\"}");
            var bytes = Convert.FromBase64String((string)r["data"]!);
            var t = new float[41 * 61];
            Buffer.BlockCopy(bytes, 0, t, 0, bytes.Length);
            var runner = (WorldRunner)s.Runner!;
            string id = runner.World.Objects.Single(o => o.Name == "Direk").Id;
            double eps = runner.Physics!.MaterialOf(id)!.Emissivity, room = Math.Pow(runner.World.Environment.AmbientC + 273.15, 4), f = 20.5 / Math.Tan(6 * Math.PI / 180);
            double foot = 0, top = 0;
            for (int v = 0; v < 61; v++)
            {
                double z = 0.08 - (v - 30) / f * 0.485;   // the post's near face stands 485 mm off
                if (z < 0.022 || z > 0.138) continue;
                double real = runner.Physics.TemperatureAt(id, new RobotTwin.CoreSim.Mechanics.Vec3(-0.015, 0, z));
                double want = Math.Pow(eps * Math.Pow(real + 273.15, 4) + (1 - eps) * room, 0.25) - 273.15;
                Assert.InRange(t[v * 41 + 20], want - 0.1, want + 0.1);
                foot = Math.Max(foot, t[v * 41 + 20]);
                top = t[10 * 41 + 20];
            }

            Assert.True(foot > top + 15, "foot " + foot + " °C, top " + top + " °C");
        }
    }
}
