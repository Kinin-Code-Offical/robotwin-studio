using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [fuzyon-ekf] The line-following car with a GPS reading 1 m off at random and a noisy IMU: the fused track stays within
    /// a metre of the antenna's true place; during a GPS outage the error and the filter's own σ grow, and a second after the
    /// fixes return the error is back down.
    /// </summary>
    public sealed class FusionEkfTests
    {
        private readonly ITestOutputHelper _out;

        public FusionEkfTests(ITestOutputHelper output) => _out = output;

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
        public void TheFusedTrackStaysWithinAMetreAndAnOutageShowsInItsSigma()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"line-follower\",\"seed\":7}");
            Ok(s, "sensor.add", "{\"name\":\"fix\",\"type\":\"gps\",\"object\":\"vehicle\",\"noise\":1.0}");
            Ok(s, "sensor.add", "{\"name\":\"ins\",\"type\":\"imu\",\"object\":\"vehicle\",\"gyro_noise\":0.005,\"accel_noise\":0.05}");
            var r = Ok(s, "fusion.ekf", "{\"imu\":\"ins\",\"gps\":\"fix\",\"duration_s\":20,\"gps_hz\":5,\"gps_outage\":[8,14]}");
            _out.WriteLine(r["rms_m"] + " " + r["max_m"] + " " + r["outage"]!.ToJsonString());
            Assert.True((double)r["rms_m"]! < 1.0, "rms " + r["rms_m"]);
            var sigma = ((JsonArray)r["track"]!["sigma"]!).Select(v => (double)v!).ToArray();
            var t = ((JsonArray)r["track"]!["t"]!).Select(v => (double)v!).ToArray();
            double SigmaAt(double time) => sigma[Array.FindIndex(t, x => x >= time)];
            Assert.True(SigmaAt(13.9) > 2 * SigmaAt(7.9), "the σ grows without fixes: " + SigmaAt(7.9) + " → " + SigmaAt(13.9));
            Assert.True(SigmaAt(16) < SigmaAt(13.9) / 2, "and falls when they return");
            var o = r["outage"]!;
            Assert.True((double)o["error_1s_after_m"]! < 1.5, o.ToJsonString());

            Assert.Equal("invalid_param", (string)Request(s, "fusion.ekf", "{\"imu\":\"fix\",\"gps\":\"fix\"}")["error"]!["data"]!["reason"]!);
        }
    }
}
