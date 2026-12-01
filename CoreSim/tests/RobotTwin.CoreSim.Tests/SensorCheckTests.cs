using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [sensor-check] A sensor asked for with settings no real one has is refused with the reason (a least range not below
    /// the most, a count beyond what it can have: before, taken and its counts silently clipped), and a single-beam range
    /// sensor closer to a wall than its least range reads no distance and says why, where it read the distance as valid.
    /// </summary>
    public class SensorCheckTests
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

        private static (string Reason, string? Param, string Message) Refused(ApiSession s, string paramsJson)
        {
            var r = Request(s, "sensor.add", paramsJson);
            Assert.True(r["error"] != null, "should be refused: " + paramsJson);
            return ((string)r["error"]!["data"]!["reason"]!, (string?)r["error"]!["data"]!["param"], (string)r["error"]!["message"]!);
        }

        [Fact]
        public void ImpossibleSettingsAreRefusedWithTheReason()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            // the report's case: a range sensor whose least distance (2 m) is beyond its most (1 m)
            var bad = Refused(s, "{\"name\":\"test\",\"type\":\"range\",\"offset\":[0,0,1],\"range_min\":2,\"range_max\":1}");
            Assert.Equal(("invalid_param", "range_min"), (bad.Reason, bad.Param));
            Assert.Contains("must be below range_max", bad.Message);
            Assert.Equal("range_max", Refused(s, "{\"type\":\"range\",\"range_max\":-1}").Param);
            Assert.Equal("range_min", Refused(s, "{\"type\":\"lidar\",\"range_min\":-0.1}").Param);
            Assert.Equal("range_min", Refused(s, "{\"type\":\"lidar\",\"range_min\":9}").Param);   // above the default 8 m most
            Assert.Equal("samples", Refused(s, "{\"type\":\"lidar\",\"samples\":5000}").Param);   // was clipped to 4096
            Assert.Equal("samples", Refused(s, "{\"type\":\"lidar\",\"samples\":2.5}").Param);
            Assert.Equal("angle_min", Refused(s, "{\"type\":\"lidar\",\"angle_min\":1,\"angle_max\":-1}").Param);
            Assert.Equal("width", Refused(s, "{\"type\":\"camera\",\"width\":0}").Param);   // was clipped to 1
            Assert.Equal("fov_deg", Refused(s, "{\"type\":\"camera\",\"fov_deg\":0}").Param);
            Assert.Equal("noise", Refused(s, "{\"type\":\"imu\",\"noise\":-1}").Param);
            Assert.Equal("threshold", Refused(s, "{\"type\":\"line\",\"threshold\":2}").Param);
            Assert.Empty((JsonArray)Ok(s, "sensor.list"));   // nothing refused was kept

            // sensible ones are taken as they were asked
            Ok(s, "sensor.add", "{\"name\":\"ok\",\"type\":\"range\",\"offset\":[0,0,1],\"range_min\":0.5,\"range_max\":3}");
            var lidar = Ok(s, "sensor.add", "{\"type\":\"lidar\",\"samples\":4096,\"layers\":64}");
            Assert.Equal(4096, (int)lidar["samples"]!);
        }

        [Fact]
        public void AMistypedNameIsAnsweredWithTheClosestAndTheKnownOnes()
        {
            // [api-hint] an object or a sensor named wrong: the error names the likely one and what there is
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.1,0.1,0.1],\"name\":\"Kutu\"}]}");
            Ok(s, "sensor.add", "{\"name\":\"imu\",\"type\":\"imu\"}");
            var moved = Request(s, "world.edit", "{\"ops\":[{\"op\":\"move\",\"id\":\"kutuu\",\"position\":[0,0,1]}]}");
            string m = (string)moved["error"]!["message"]!;
            Assert.Contains("did you mean 'Kutu'?", m);
            Assert.Contains("objects: ", m);
            var read = Request(s, "sensor.read", "{\"name\":\"imuu\"}");
            Assert.Equal("unknown_sensor", (string)read["error"]!["data"]!["reason"]!);
            Assert.Contains("did you mean 'imu'?", (string)read["error"]!["message"]!);
            Assert.Null(RobotTwin.CoreSim.Automation.ApiException.Closest("xyz", new[] { "Kutu", "imu" }));   // nothing close: no guess
        }

        [Fact]
        public void ARangeSensorTooCloseReadsNoDistance()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            // a wall 0.3 m in front of a sensor whose least range is 0.5 m, then one 1.5 m away
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,1,1],\"position\":[0.3,0,0.5],\"fixed\":true,\"name\":\"Duvar\"}]}");
            Ok(s, "sensor.add", "{\"name\":\"tof\",\"type\":\"range\",\"offset\":[0,0,0.5],\"range_min\":0.5,\"range_max\":3}");
            var close = Ok(s, "sensor.read", "{\"name\":\"tof\"}");
            Assert.False((bool)close["valid"]!);
            Assert.Equal("below_min", (string)close["status"]!);
            Assert.Null(close["range"]);

            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"move\",\"id\":\"Duvar\",\"position\":[1.5,0,0.5]}]}");
            Ok(s, "sensor.add", "{\"name\":\"tof\",\"type\":\"range\",\"offset\":[0,0,0.5],\"range_min\":0.5,\"range_max\":3}");
            var far = Ok(s, "sensor.read", "{\"name\":\"tof\"}");
            Assert.True((bool)far["valid"]!);
            Assert.Equal("ok", (string)far["status"]!);
            Assert.InRange((double)far["range"]!, 1.45, 1.5);
        }
    }
}
