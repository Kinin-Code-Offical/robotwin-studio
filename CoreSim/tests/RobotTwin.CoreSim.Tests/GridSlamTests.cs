using System;
using System.Globalization;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [fuzyon-slam] A LiDAR carried round a pillar in a walled room with odometry 3 % off: the map it builds lies on the walls
    /// within 5 cm, and the pose it keeps stays near the true one.
    /// </summary>
    public sealed class GridSlamTests
    {
        private readonly ITestOutputHelper _out;

        public GridSlamTests(ITestOutputHelper output) => _out = output;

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

        /// <summary>[slam-montaj] A LiDAR ahead of the robot's middle, turned on its mount: taken for the middle's, its walls were drawn off by its lever arm.</summary>
        [Theory]
        [InlineData("0,0,0.15", "0")]
        [InlineData("0.25,0.1,0.15", "0")]
        [InlineData("0.2,0,0.15", "90")]
        public void ARoomIsMappedWithinFiveCentimetres(string offset, string turned)
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            string Wall(string name, double x, double y, double sx, double sy) => "{\"op\":\"add_body\",\"shape\":\"box\",\"fixed\":true,\"name\":\"" + name + "\",\"size\":["
                + sx.ToString(CultureInfo.InvariantCulture) + "," + sy.ToString(CultureInfo.InvariantCulture) + ",0.6],\"position\":[" + x.ToString(CultureInfo.InvariantCulture) + "," + y.ToString(CultureInfo.InvariantCulture) + ",0]}";
            Ok(s, "world.edit", "{\"ops\":[" + string.Join(",", Wall("N", 0, 1.5, 3.1, 0.1), Wall("S", 0, -1.5, 3.1, 0.1), Wall("E", 1.5, 0, 0.1, 3.1), Wall("W", -1.5, 0, 0.1, 3.1),
                Wall("Pillar", 0.2, 0.1, 0.3, 0.3), "{\"op\":\"add_body\",\"shape\":\"box\",\"fixed\":true,\"name\":\"Robot\",\"size\":[0.1,0.1,0.1],\"position\":[-0.8,-0.8,0]}") + "]}");
            Ok(s, "sim.step", "{\"dt\":0.001,\"steps\":1}");
            Ok(s, "sensor.add", "{\"name\":\"scan\",\"type\":\"lidar\",\"object\":\"Robot\",\"offset\":[" + offset + "],\"rpy_deg\":[0,0," + turned + "],\"samples\":360,\"range_max\":6,\"noise\":0.01}");
            var r = Ok(s, "fusion.slam", "{\"lidar\":\"scan\",\"odom_noise\":0.03,\"drive\":{\"speed\":0.3,\"path\":[[-0.8,-0.8],[0.8,-0.8],[0.8,0.8],[-0.8,0.8],[-0.8,-0.8]]}}");
            _out.WriteLine(r.ToJsonString());
            Assert.True((int)r["occupied_cells"]! > 100, "the walls are mapped");
            Assert.True((double)r["map_error_m"]! < 0.05, "on the walls: " + r["map_error_m"]);
            Assert.True((double)r["pose_rms_m"]! < 0.1, "the pose kept: " + r["pose_rms_m"]);
            Assert.Equal("invalid_param", (string)Request(s, "fusion.slam", "{\"lidar\":\"scan\",\"drive\":{\"path\":[[0,0]]}}")["error"]!["data"]!["reason"]!);
        }
    }
}
