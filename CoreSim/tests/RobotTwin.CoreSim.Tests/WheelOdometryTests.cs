using System;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [odom-wheels] An odometry sensor with source "wheels" dead-reckons from the drive wheels' encoders as a real robot's
    /// does: close to the truth while the wheels roll, blind to a robot carried off without them turning. The odometry read
    /// the ground truth only (a perfect estimate no robot has), so localisation code was never tested against drift.
    /// </summary>
    public class WheelOdometryTests
    {
        private readonly ITestOutputHelper _out;

        public WheelOdometryTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            var r = JsonNode.Parse(s.Handle(line)!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static double Gap(JsonNode a, JsonNode b) =>
            Math.Sqrt(Math.Pow((double)a["position"]![0]! - (double)b["position"]![0]!, 2) + Math.Pow((double)a["position"]![1]! - (double)b["position"]![1]!, 2));

        [Fact]
        public void WheelOdometryFollowsTheRollingRobotAndMissesACarriedOne()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"line-follower\",\"firmware\":false}");
            // the settings nested as world.edit nests a part's are taken too ([sensor-params])
            var added = Ok(s, "sensor.add", "{\"name\":\"wodom\",\"type\":\"odometry\",\"object\":\"vehicle\",\"params\":{\"source\":\"wheels\",\"cpr\":360}}");
            Assert.Equal("wheels", (string)added["source"]!);
            Ok(s, "drive.differential", "{\"v\":0.3,\"w\":0}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":200}");
            var truth = Ok(s, "object.get_pose", "{\"id\":\"vehicle\"}");
            var odom = Ok(s, "sensor.read", "{\"name\":\"wodom\"}");
            double travelled = (double)odom["distance"]!;
            _out.WriteLine($"2 s: odometry {Gap(odom, truth) * 1000:F1} mm off after {travelled:F3} m, v {(double)odom["linear_velocity"]![0]!:F3} m/s");
            Assert.InRange(travelled, 0.5, 0.65);
            Assert.True(Gap(odom, truth) < 0.03 * travelled, "within 3 % of the path while rolling");
            Assert.InRange((double)odom["linear_velocity"]![0]!, 0.25, 0.33);

            // lifted and set down 0.5 m to the side: the ground truth jumps, the wheels never turned for it
            Ok(s, "drive.stop");
            var p = (JsonArray)truth["position"]!;
            var moveTo = new JsonArray((double)p[0]!, (double)p[1]! + 0.5, (double)p[2]!);
            Ok(s, "object.set_pose", "{\"position\":" + moveTo.ToJsonString() + ",\"id\":\"vehicle\"}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":20}");
            var moved = Ok(s, "object.get_pose", "{\"id\":\"vehicle\"}");
            var after = Ok(s, "sensor.read", "{\"name\":\"wodom\"}");
            _out.WriteLine($"carried: truth {Gap(moved, truth) * 1000:F0} mm away, odometry {Gap(after, odom) * 1000:F0} mm");
            Assert.True(Gap(after, moved) > 0.4, "the wheel odometry does not see a robot carried off");
            Assert.True(Gap(after, odom) < 0.15, "only the coasting after drive.stop (released wheels roll on)");
        }

        [Fact]
        public void AnUnknownOdometrySourceIsRefused()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"line-follower\",\"firmware\":false}");
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"sensor.add\",\"params\":{\"type\":\"odometry\",\"object\":\"vehicle\",\"source\":\"wheel\"}}")!)!;
            Assert.Contains("truth | wheels", (string)r["error"]!["message"]!);
        }
    }
}
