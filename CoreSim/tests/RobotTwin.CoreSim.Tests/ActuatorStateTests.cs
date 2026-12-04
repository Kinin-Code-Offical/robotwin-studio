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
            if (part == "motor-tt")   // [d21-1b]
            {
                double speed = (double)a["speed_rpm"]!, current = (double)a["current_a"]!;
                ValidationRecord.Cells("el.no-load", ValidationRecord.Text("{0} rpm / {1} A", "{0} rpm / {1} A", ValidationRecord.Num(rpm, "0"), ValidationRecord.Num(amps, "0.00")),
                    ValidationRecord.Text("{0} rpm / {1} A", "{0} rpm / {1} A", ValidationRecord.Num(speed, "0"), ValidationRecord.Num(current, "0.00")), ValidationRecord.Cell.Of("—"),
                    ValidationRecord.Text("{0} / {1} %", "{0} / {1} %", ValidationRecord.Num((speed / rpm - 1) * 100, "+0.0"), ValidationRecord.Num((current / amps - 1) * 100, "+0")));
            }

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

        [Fact]
        public void ARoverTurnsAtTheAskedRateAndItsWheelMotorsSayHowTheyRun()
        {
            // [vehicle-motor-state] drive.differential turns about the driven wheels' track (it took the body's width:
            // 0.13 m on the line follower, ~17 % slow turns), and a vehicle's wheel motor reads like a world's
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"line-follower\",\"firmware\":false}");
            var cmd = Ok(s, "drive.differential", "{\"v\":0.3,\"w\":1.0}");
            Assert.True((double)cmd["track"]! > 0.14, "track " + cmd["track"]);
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":150}");
            double w = (double)Ok(s, "object.get_pose", "{\"id\":\"vehicle\"}")["angular_velocity"]![2]!;
            double v = (double)Ok(s, "sensor.read", "{\"name\":\"odom\"}")["linear_velocity"]![0]!;
            _out.WriteLine($"asked w 1.0 → {w:F3} rad/s, v {v:F3} m/s");
            Assert.InRange(w, 0.9, 1.1);

            var wheels = ((JsonArray)Ok(s, "actuator.list")).Where(a => (string)a!["type"]! == "wheel-motor").ToList();
            Assert.Equal(2, wheels.Count);
            double left = (double)wheels.First(a => (string)a!["role"]! == "L")!["speed_rpm"]!, right = (double)wheels.First(a => (string)a!["role"]! == "R")!["speed_rpm"]!;
            Assert.True(right > left, "the outer (right) wheel turns faster in a left turn");
            // the wheels roll without slipping: their mean speed is the body's (r 33 mm)
            Assert.InRange((left + right) / 2 * 2 * Math.PI / 60 * 0.033, v * 0.95, v * 1.05);
            foreach (var a in wheels)
            {
                Assert.InRange((double)a!["current_a"]!, 0.03, 1.0);
                Assert.InRange((double)a["duty"]!, 0.05, 0.95);
                Assert.False((bool)a["jammed"]!);
            }
        }
    }
}
