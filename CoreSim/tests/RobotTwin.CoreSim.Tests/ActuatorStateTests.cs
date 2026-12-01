using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [actuator-state] [motor-friction] A motor driven through the API runs at its datasheet's no-load speed and draws its
    /// no-load current (it ran at the frictionless V/(k·G), 5–12 % fast, drawing nothing), and actuator.list says what each
    /// actuator is doing: a motor's speed and current, a servo's horn angle and target.
    /// </summary>
    public class ActuatorStateTests
    {
        private readonly ITestOutputHelper _out;

        public ActuatorStateTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            var r = JsonNode.Parse(s.Handle(line)!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Theory]
        [InlineData("motor-tt", 6, 200, 0.15)]        // TT 1:48: 200 rpm, 0.15 A no-load at 6 V (its part's datasheet)
        [InlineData("motor-jga25-12v", 12, 100, 0.08)]
        public void AMotorOnABenchSupplyRunsAtItsDatasheetSpeed(string part, double volts, double rpm, double amps)
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            string id = (string)Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"" + part + "\",\"position\":[0,0,0.05],\"fixed\":true}]}")["ids"]![0]!;
            Ok(s, "actuator.set", "{\"name\":\"" + id + "\",\"mode\":\"voltage\",\"value\":" + volts + "}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":300}");
            var a = ((JsonArray)Ok(s, "actuator.list"))[0]!;
            _out.WriteLine(a.ToJsonString());
            Assert.InRange((double)a["speed_rpm"]!, rpm * 0.98, rpm * 1.02);
            Assert.InRange((double)a["current_a"]!, amps * 0.9, amps * 1.1);
            Assert.Equal(volts, (double)a["voltage_v"]!);
        }

        [Fact]
        public void AServoSaysWhereItsHornIsAndWhereItIsSent()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"servo-arm\",\"firmware\":false}");
            Ok(s, "actuator.set", "{\"name\":\"O3\",\"mode\":\"angle\",\"value\":45}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":150}");
            var a = ((JsonArray)Ok(s, "actuator.list")).First(x => (string)x!["name"]! == "O3")!;
            _out.WriteLine(a.ToJsonString());
            Assert.Equal(45, (double)a["target_deg"]!, 6);
            Assert.InRange((double)a["angle_deg"]!, 40, 50);
        }
    }
}
