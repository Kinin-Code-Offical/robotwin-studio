using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [sensor-zaman-esit] sensors.record: the sensors on one time axis, each channel with its measured value, the ground
    /// truth at the same instant, when it was sampled and when it was delivered.
    /// </summary>
    public class ApiSensorRecordTests
    {
        private readonly ITestOutputHelper _out;

        public ApiSensorRecordTests(ITestOutputHelper output) => _out = output;

        private static JsonObject Send(ApiSession s, string method, string args)
        {
            string line = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = JsonNode.Parse(args) }.ToJsonString();
            return JsonNode.Parse(s.Handle(line)!)!.AsObject();
        }

        private static JsonNode Ok(ApiSession s, string method, string args = "{}")
        {
            var r = Send(s, method, args);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static double[] Column(JsonNode rec, string channel, string part) =>
            ((JsonArray)rec["channels"]![channel]![part]!).Select(x => x == null ? double.NaN : (double)x).ToArray();

        private static ApiSession Car()
        {
            var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"car\",\"firmware\":false}");
            Ok(s, "sensor.add", "{\"type\":\"imu\",\"name\":\"imu\",\"object\":\"O1\",\"accel_noise\":0.2,\"gyro_noise\":0.01}");
            return s;
        }

        [Fact]
        public void AnImusReadingsScatterAroundTheTruthByItsNoise()
        {
            using var s = Car();
            var rec = Ok(s, "sensors.record", "{\"sensors\":[\"imu\"],\"rate_hz\":200,\"duration_s\":1}");
            Assert.Equal(201, (int)rec["rows"]!);
            var measured = Column(rec, "imu.linear_acceleration.z", "measured");
            var truth = Column(rec, "imu.linear_acceleration.z", "truth");
            var error = measured.Zip(truth, (m, t) => m - t).ToArray();
            double mean = error.Average(), sd = Math.Sqrt(error.Sum(e => (e - mean) * (e - mean)) / (error.Length - 1));
            _out.WriteLine($"error mean {mean:0.0000} sd {sd:0.0000}; truth z {truth.Average():0.000}");
            Assert.InRange(sd, 0.16, 0.24);   // accel_noise 0.2 m/s²
            Assert.InRange(Math.Abs(mean), 0, 0.05);
            Assert.InRange(truth.Average(), 9.3, 10.3);   // standing still: the specific force is gravity's
            // a sensor without its own rate samples every row
            Assert.Equal(((JsonArray)rec["times"]!).Select(x => (double)x!), Column(rec, "imu.linear_acceleration.z", "sampled_at"));
        }

        [Fact]
        public void ReadingTheTruthLeavesTheMeasuredSequenceAsItWas()
        {
            using var a = Car();
            var rec = Ok(a, "sensors.record", "{\"sensors\":[\"imu\"],\"rate_hz\":100,\"duration_s\":0.2}");
            var recorded = Column(rec, "imu.linear_acceleration.x", "measured");

            using var b = Car();
            var plain = new double[recorded.Length];
            for (int i = 0; i < plain.Length; i++)
            {
                if (i > 0) Ok(b, "sim.step", "{\"duration\":0.01}");
                plain[i] = (double)Ok(b, "sensor.read", "{\"name\":\"imu\"}")["linear_acceleration"]![0]!;
            }

            Assert.Equal(plain, recorded);
            var one = Ok(b, "sensor.read", "{\"name\":\"imu\",\"truth\":true}");
            Assert.NotNull(one["truth"]!["linear_acceleration"]);
        }

        [Fact]
        public void ASerialGpsIsDeliveredAfterItsSentencesTransfer()
        {
            using var s = Car();
            Ok(s, "sensor.add", "{\"type\":\"gps\",\"name\":\"gps\",\"object\":\"O1\",\"noise\":0.5,\"rate_hz\":10,\"baud\":115200}");
            var rec = Ok(s, "sensors.record", "{\"sensors\":[\"gps\"],\"rate_hz\":100,\"duration_s\":0.5}");
            var sampled = Column(rec, "gps.latitude", "sampled_at");
            var delivered = Column(rec, "gps.latitude", "delivered_at");
            foreach (var (d, t) in delivered.Zip(sampled)) Assert.Equal(72 * 10 / 115200.0, d - t, 9);   // an NMEA GGA sentence, 8N1
            var times = ((JsonArray)rec["times"]!).Select(x => (double)x!).ToArray();
            Assert.Equal(6, sampled.Distinct().Count());   // 0, 0.1 … 0.5: it samples at 10 Hz, the rows between repeat it
            Assert.All(sampled.Zip(times), x => Assert.InRange(x.Second - x.First, -1e-9, 0.1 + 1e-9));
            Assert.Contains((JsonArray)rec["warnings"]!, w => (string)w!["code"]! == "rate_above_sensor" && (double)w["expected"]! == 10);

            var linear = Ok(s, "sensors.record", "{\"sensors\":[\"gps\"],\"rate_hz\":100,\"duration_s\":0.3,\"align\":\"linear\"}");
            var lt = ((JsonArray)linear["times"]!).Select(x => (double)x!).ToArray();
            var ls = Column(linear, "gps.latitude", "sampled_at");
            for (int i = 0; i < lt.Length - 10; i++) Assert.Equal(lt[i], ls[i], 9);   // drawn between its samples: at the row's own time
        }

        [Fact]
        public void ObservedThingsComeAlongAndACsvIsWritten()
        {
            using var s = Car();
            string dir = Path.Combine(Path.GetTempPath(), "rw-sensor-record-" + Guid.NewGuid().ToString("N"));
            try
            {
                string path = Path.Combine(dir, "rec.csv");
                var rec = Ok(s, "sensors.record", "{\"sensors\":[\"imu\"],\"observe\":[\"pose:O1\"],\"rate_hz\":50,\"duration_s\":0.1,\"path\":" + JsonValue.Create(path).ToJsonString() + "}");
                Assert.Equal(Path.GetFullPath(path), (string)rec["path"]!);
                var lines = File.ReadAllLines(path);
                Assert.Equal(1 + 6, lines.Length);
                Assert.StartsWith("t,", lines[0]);
                Assert.Contains("imu.linear_acceleration.z.truth", lines[0]);
                Assert.Contains("pose:O1.position.x.measured", lines[0]);
                Assert.Contains((JsonArray)rec["channel_names"]!, n => (string)n! == "pose:O1.position.z");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Fact]
        public void WrongAsksAreRefusedWithWhatThereIs()
        {
            using var s = Car();
            var e = Send(s, "sensors.record", "{\"sensors\":[\"imuu\"]}")["error"]!;
            Assert.Equal("unknown_sensor", (string)e["data"]!["reason"]!);
            Assert.Contains("imu", e.ToJsonString());
            Assert.Equal("invalid_param", (string)Send(s, "sensors.record", "{\"align\":\"cubic\"}")["error"]!["data"]!["reason"]!);
            Assert.Equal("invalid_param", (string)Send(s, "sensors.record", "{\"path\":\"rec.parquet\"}")["error"]!["data"]!["reason"]!);
            Assert.Equal("invalid_param", (string)Send(s, "sensor.add", "{\"type\":\"gps\",\"name\":\"g\",\"baud\":0}")["error"]!["data"]!["reason"]!);
        }
    }
}
