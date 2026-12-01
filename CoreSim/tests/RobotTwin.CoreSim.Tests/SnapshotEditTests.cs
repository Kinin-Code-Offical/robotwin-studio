using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [snapshot] A world built with world.edit, snapshot and restored (a reported bug): its cables were doubled on every
    /// restore (2 became 4, an RC circuit's 3 became 6), the steps taken before the edit were taken again, and a sensor
    /// added before an edit was lost by it.
    /// </summary>
    public class SnapshotEditTests
    {
        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            var r = JsonNode.Parse(s.Handle(line)!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static int Cables(ApiSession s) => ((JsonArray)Ok(s, "world.describe")["cables"]!).Count;

        [Fact]
        public void ARestoredWorldHasItsCablesOnce()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":30}");
            Ok(s, "sensor.add", "{\"name\":\"imu\",\"type\":\"imu\"}");
            // the report's circuit: a battery, a resistor and two cables, built in an empty world
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"bat-9v\",\"name\":\"Pil\"},"
                + "{\"op\":\"add_part\",\"part\":\"resistor\",\"name\":\"R\",\"position\":[0.1,0,0]},"
                + "{\"op\":\"connect\",\"a\":\"Pil:+\",\"b\":\"R:A\"},{\"op\":\"connect\",\"a\":\"Pil:-\",\"b\":\"R:B\"}]}");
            Assert.Equal(2, Cables(s));
            Assert.Contains((JsonArray)Ok(s, "sensor.list"), x => (string)x!["name"]! == "imu");   // the edit kept it
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":20}");
            double at = (double)Ok(s, "sim.status")["time"]!;
            Ok(s, "sim.snapshot", "{\"name\":\"a\"}");

            for (int i = 0; i < 3; i++)
            {
                var back = Ok(s, "sim.restore", "{\"id\":\"a\"}");
                Assert.Equal(2, Cables(s));
                Assert.Equal(at, (double)back["time"]!, 9);   // the steps before the edit not taken again
                Assert.Contains((JsonArray)Ok(s, "sensor.list"), x => (string)x!["name"]! == "imu");
            }

            // an edit after the snapshot does not reach it, and a sensor on a removed object goes with it
            Ok(s, "sensor.add", "{\"name\":\"on-r\",\"type\":\"odometry\",\"object\":\"R\"}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"remove\",\"id\":\"R\"}]}");
            Assert.Equal(0, Cables(s));
            Assert.DoesNotContain((JsonArray)Ok(s, "sensor.list"), x => (string)x!["name"]! == "on-r");
            Ok(s, "sim.restore", "{\"id\":\"a\"}");
            Assert.Equal(2, Cables(s));
        }
    }
}
