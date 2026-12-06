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
    }
}
