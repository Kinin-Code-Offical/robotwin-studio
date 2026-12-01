using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ai-rl-paralel] Domain randomization at reset: every free object's mass and the floor's friction drawn within their
    /// spreads of the world as loaded, the same seed drawing the same world, the run taking the drawn values, and a reset
    /// without them putting the world back.
    /// </summary>
    public class DomainRandomizationTests
    {
        private readonly ITestOutputHelper _out;

        public DomainRandomizationTests(ITestOutputHelper output) => _out = output;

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

        private static double MassNow(ApiSession s, string id) => ((WorldRunner)s.Runner!).Physics!.ObjectMass(id);

        [Fact]
        public void EachEpisodeDrawsItsWorldFromItsSeed()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            string box = (string)Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[0,0,0.025],\"name\":\"Kutu\"}]}")["ids"]![0]!;
            double baseMass = MassNow(s, box);
            double baseFriction = ((WorldRunner)s.Runner!).World.Environment.Friction;
            const string Spread = "\"randomize\":{\"mass\":0.2,\"friction\":0.3,\"position\":0,\"yaw_deg\":0}";

            var r1 = Ok(s, "world.reset", "{\"seed\":3," + Spread + "}");
            double m1 = (double)r1["randomized"]!["mass_kg"]![box]!, f1 = (double)r1["randomized"]!["friction"]!;
            _out.WriteLine($"base {baseMass:G6} kg, friction {baseFriction}; drawn {m1:G6} kg, friction {f1:G4}");
            Assert.InRange(m1, baseMass * 0.8, baseMass * 1.2);
            Assert.InRange(f1, baseFriction * 0.7, baseFriction * 1.3);
            Assert.NotEqual(baseMass, m1);
            Assert.Equal(m1, MassNow(s, box), 9);   // the run weighs what was drawn

            // the same seed, the same world; another seed, another
            var again = Ok(s, "world.reset", "{\"seed\":3," + Spread + "}");
            Assert.Equal(m1, (double)again["randomized"]!["mass_kg"]![box]!);
            Assert.Equal(f1, (double)again["randomized"]!["friction"]!);
            var other = Ok(s, "world.reset", "{\"seed\":4," + Spread + "}");
            Assert.NotEqual(m1, (double)other["randomized"]!["mass_kg"]![box]!);

            // a reset without the spreads puts the world back as it was loaded
            var plain = Ok(s, "world.reset", "{\"seed\":3}");
            Assert.Null(plain["randomized"]);
            Assert.Equal(baseMass, MassNow(s, box), 9);
            Assert.Equal(baseFriction, ((WorldRunner)s.Runner!).World.Environment.Friction);

            // a vehicle has no world to draw: refused before anything changed
            Ok(s, "world.load", "{\"example\":\"line-follower\",\"firmware\":false}");
            Assert.Equal("invalid_param", (string)Request(s, "world.reset", "{\"randomize\":{\"mass\":0.1}}")["error"]!["data"]!["reason"]!);
            Assert.Equal("invalid_param", (string)Request(s, "world.reset", "{\"randomize\":{\"mass\":2}}")["error"]!["data"]!["reason"]!);
        }

        [Fact]
        public void EachEpisodeDrawsItsSensorsNoise()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"car\",\"firmware\":false}");
            Ok(s, "sensor.add", "{\"type\":\"imu\",\"name\":\"imu\",\"object\":\"O1\",\"accel_noise\":0.1,\"gyro_noise\":0.01}");
            Ok(s, "sensor.add", "{\"type\":\"odometry\",\"name\":\"odom\",\"object\":\"O1\"}");
            double Param(string sensor, string key) => (double)((JsonArray)Ok(s, "sensor.list")).First(x => (string)x!["name"]! == sensor)!["params"]![key]!;
            const string Spread = "\"randomize\":{\"sensor_noise\":0.5,\"position\":0,\"yaw_deg\":0}";

            var r = Ok(s, "world.reset", "{\"seed\":3," + Spread + "}");
            var drawn = r["randomized"]!["sensor_noise"]!;
            _out.WriteLine(drawn.ToJsonString());
            double accel = (double)drawn["imu"]!["accel_noise"]!, gyro = (double)drawn["imu"]!["gyro_noise"]!;
            Assert.InRange(accel, 0.05, 0.15);
            Assert.InRange(gyro, 0.005, 0.015);
            Assert.Null(drawn["odom"]);   // a sensor without noise stays without
            Assert.Equal(accel, Param("imu", "accel_noise"), 9);
            Assert.Equal(accel, (double)Ok(s, "world.reset", "{\"seed\":3," + Spread + "}")["randomized"]!["sensor_noise"]!["imu"]!["accel_noise"]!);

            Ok(s, "world.reset", "{\"seed\":3}");
            Assert.Equal(0.1, Param("imu", "accel_noise"), 12);
            Assert.Equal(0.01, Param("imu", "gyro_noise"), 12);
        }

        [Fact]
        public void ActionsArriveAfterTheirLatency()
        {
            using var s = new ApiSession();
            Ok(s, "circuit.new");
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"arduino-uno\"},{\"op\":\"add_part\",\"part\":\"resistor\"},"
                + "{\"op\":\"connect\",\"a\":\"U1.D13\",\"b\":\"R1.1\"},{\"op\":\"net\",\"pins\":[\"R1.2\",\"U1.GND1\"],\"name\":\"GND\"}]}");
            Ok(s, "circuit.run", "{\"firmware\":false}");
            double Pin() => (double)Ok(s, "pin.read", "{\"pin\":\"D13\"}")["voltage"]!;

            // 25 ms on its way: still low after 20 ms, high after 30 ms (the step split where it arrives, not rounded to it)
            var r = Ok(s, "world.reset", "{\"randomize\":{\"action_latency_ms\":25,\"position\":0,\"yaw_deg\":0}}");
            Assert.Equal(25.0, (double)r["randomized"]!["action_latency_ms"]!, 9);
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":2,\"actions\":[{\"pin\":\"D13\",\"mode\":\"high\"}]}");
            Assert.True(Pin() < 0.5, "low at 20 ms: " + Pin());
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":1}");
            Assert.True(Pin() > 4, "high at 30 ms: " + Pin());
            Assert.Equal(0.03, (double)Ok(s, "sim.status")["time"]!, 9);

            // drawn from the seed within a range; a reset without it sends actions at once
            double drawn = (double)Ok(s, "world.reset", "{\"seed\":7,\"randomize\":{\"action_latency_ms\":[10,50]}}")["randomized"]!["action_latency_ms"]!;
            Assert.InRange(drawn, 10, 50);
            Assert.Equal(drawn, (double)Ok(s, "world.reset", "{\"seed\":7,\"randomize\":{\"action_latency_ms\":[10,50]}}")["randomized"]!["action_latency_ms"]!);
            Ok(s, "world.reset", "{}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":1,\"actions\":[{\"pin\":\"D13\",\"mode\":\"high\"}]}");
            Assert.True(Pin() > 4);
            Assert.Equal("invalid_param", (string)Request(s, "world.reset", "{\"randomize\":{\"action_latency_ms\":[50,10]}}")["error"]!["data"]!["reason"]!);
        }
    }
}
