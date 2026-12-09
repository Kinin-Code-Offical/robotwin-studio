using System;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [api-zaman] A world's physics runs in whole 1 ms steps and keeps the rest for the next, so after a 100 µs sim.step the
    /// clock ("time") has moved on while the bodies are where they were at the last whole step. An outside tester stepping a
    /// body at 1 m/s in 20–500 µs steps saw it not move and the API's time disagree with its state. The answers now carry the
    /// state's own moment, "state_time", and the bodies are always where that moment puts them.
    /// </summary>
    public class ApiStateTimeTests
    {
        private readonly ITestOutputHelper _out;

        public ApiStateTimeTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(20e-6)]
        [InlineData(100e-6)]
        [InlineData(500e-6)]
        [InlineData(1e-3)]
        public void APoseIsDatedByItsOwnMoment(double dt)
        {
            using var s = new ApiSession();
            JsonNode Ok(string method, string json)
            {
                var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + json + "}"))!;
                Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
                return r["result"]!;
            }

            Ok("world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Ok("world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[0,0,0.5],\"name\":\"Cart\"," +
                "\"params\":{\"rb.kinematic\":\"1\",\"rb.kinvel\":\"1,0,0\"}}]}");
            double x0 = (double)Ok("object.get_pose", "{\"id\":\"Cart\"}")["position"]![0]!;
            string dts = dt.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            for (int k = 1; k <= 30; k++)
            {
                var step = Ok("sim.step", "{\"dt\":" + dts + ",\"steps\":1}");
                var pose = Ok("object.get_pose", "{\"id\":\"Cart\"}");
                double time = (double)step["time"]!, stateTime = (double)step["state_time"]!, poseTime = (double)pose["state_time"]!;
                double moved = (double)pose["position"]![0]! - x0;
                if (k % 10 == 0) _out.WriteLine($"dt {dt * 1e6:F0} µs, step {k}: time {time * 1e3:F3} ms, state_time {stateTime * 1e3:F3} ms, moved {moved * 1e3:F4} mm");
                Assert.Equal(stateTime, poseTime);
                Assert.InRange(time - stateTime, -1e-12, 1e-3);   // never ahead of the clock, never a whole step behind
                Assert.InRange(moved - stateTime * 1.0, -1e-9, 1e-9);   // where its own moment puts it, at 1 m/s
            }
        }
    }
}
