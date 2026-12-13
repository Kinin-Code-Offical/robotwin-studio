using System;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[simetri] A differential drive turned left and right alike: a symmetric car turns the same angle either way.</summary>
    public class DriveSymmetryTests
    {
        private readonly ITestOutputHelper _out;

        public DriveSymmetryTests(ITestOutputHelper output) => _out = output;

        private static JsonObject Ok(ApiSession s, string method, object? args = null)
        {
            var req = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method };
            if (args != null) req["params"] = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(args));
            var r = JsonNode.Parse(s.Handle(req.ToJsonString())!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"] as JsonObject ?? new JsonObject { ["value"] = r["result"]?.DeepClone() };
        }

        /// <summary>
        /// Commanded from rest the two turns are one another's mirror image: a world's car to the last digit, a vehicle (its
        /// motors and drivers in the circuit, one of them starting first) at the same steady rate. An outside test found the
        /// line follower a third apart: it had let it run a second first, and it follows its line from the start, so it was
        /// already moving and turning when the command came.
        /// </summary>
        [Theory]
        [InlineData("car", "O1", 2.0, 1e-6)]
        [InlineData("line-follower", "vehicle", 2.0, 0.004)]
        [InlineData("obstacle-avoider", "vehicle", 2.0, 0.004)]
        public void LeftAndRightTurnsAreMirrorImages(string example, string id, double rate, double within)
        {
            (double Total, double Steady) Turn(double w)
            {
                using var s = new ApiSession();
                Ok(s, "world.load", new { example, firmware = false });
                Ok(s, "drive.differential", new { v = 0.0, w });
                double yaw = 0, half = 0, last = 0;
                for (int i = 0; i < 100; i++)
                {
                    Ok(s, "sim.step", new { dt = 0.01, steps = 1 });
                    double y = (double)Ok(s, "object.get_pose", new { id })["rpy"]![2]! * 180 / Math.PI;
                    yaw += i == 0 ? 0 : Math.IEEERemainder(y - last, 360);
                    last = y;
                    if (i == 49) half = yaw;
                }

                return (yaw, yaw - half);
            }

            var left = Turn(rate);
            var right = Turn(-rate);
            _out.WriteLine($"{example}: left {left.Total:F3} deg (the second half {left.Steady:F3}), right {right.Total:F3} ({right.Steady:F3})");
            Assert.True(left.Steady > 10, "it turns");
            Assert.True(Math.Abs(left.Steady + right.Steady) < within * left.Steady, "the same rate either way");
            Assert.True(Math.Abs(left.Total + right.Total) < Math.Max(within, 1e-6) * 10 * left.Total, "and all but the same angle");
        }
    }
}
