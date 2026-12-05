using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [em-alan] The magnetic field through the headless API, one to one with the physics: field.at over a magnet's axis is
    /// its sheet currents' formula, field.lines close through it, field.slice is field.at's grid.
    /// </summary>
    public class ApiFieldTests
    {
        private readonly ITestOutputHelper _out;

        public ApiFieldTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, JsonObject? args = null)
        {
            string line = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = args ?? new JsonObject() }.ToJsonString();
            var r = JsonNode.Parse(s.Handle(line)!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Fact]
        public void TheFieldOfAMagnetReadsAsItsFormula()
        {
            const double R = 0.005, L = 0.01, Gap = 0.02;
            double br = Magnetics.Remanence("N42");
            var w = new WorldDocument();
            var disc = w.AddBody("cylinder", 2 * R, 2 * R, L, new WorldPose { Z = 0.1 }, "PLA");   // its base at 0.1 m
            disc.IsStatic = true;
            disc.Parameters[WorldPhysics.MagnetKey] = "N42";
            using var s = new ApiSession();
            Ok(s, "world.load", new JsonObject { ["world_json"] = w.ToJson() });
            var at = Ok(s, "field.at", new JsonObject { ["x"] = 0, ["y"] = 0, ["z"] = 0.1 + L + Gap, ["earth"] = false });
            double bz = (double)at["b_t"]![2]!;
            double theory = br / 2 * ((Gap + L) / Math.Sqrt((Gap + L) * (Gap + L) + R * R) - Gap / Math.Sqrt(Gap * Gap + R * R));
            _out.WriteLine($"Bz {bz * 1e3:F4} mT, theory {theory * 1e3:F4} mT");
            Assert.InRange(Math.Abs(bz), Math.Abs(theory) * 0.999, Math.Abs(theory) * 1.001);
            Assert.InRange((double)at["magnitude_g"]!, Math.Abs(theory) * 1e4 * 0.999, Math.Abs(theory) * 1e4 * 1.001);

            var lines = (JsonArray)Ok(s, "field.lines", new JsonObject { ["per_source"] = 4 });
            Assert.NotEmpty(lines);
            var slice = Ok(s, "field.slice", new JsonObject
            {
                ["corner"] = new JsonArray(-0.02, -0.02, 0.1 + L + Gap), ["u"] = new JsonArray(0.04, 0, 0), ["v"] = new JsonArray(0, 0.04, 0), ["nu"] = 3, ["nv"] = 3, ["earth"] = false,
            });
            Assert.Equal(9, ((JsonArray)slice["b_t"]!).Count);
            Assert.InRange((double)slice["b_t"]![4]![2]!, bz * 0.999, bz * 1.001);   // its middle: field.at's point
        }
    }
}
