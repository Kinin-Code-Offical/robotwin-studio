using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [drive] A world's machine parts are joined by where they stand in a headless run as in the app. Left apart, the Z axis
    /// example's coupler and motor shaft pressed into each other with 700 N, 1.5 mm deep, and the API's reader saw that.
    /// </summary>
    public class HeadlessMechanismTests
    {
        private readonly ITestOutputHelper _out;

        public HeadlessMechanismTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, JsonObject p)
        {
            var r = JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = p }.ToJsonString())!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Fact]
        public void TheZAxisIsPutTogetherWithoutTheApp()
        {
            using var s = new ApiSession();
            var world = Ok(s, "world.load", new JsonObject { ["example"] = "z-axis", ["world"] = true });
            int joints = world["joints"]!.AsArray().Count;
            Assert.True((int)world["mechanism"]!["joints"]! >= 4, world["mechanism"]!.ToJsonString());
            Assert.Equal(0, (int)world["mechanism"]!["problems"]!);
            Assert.Contains(world["joints"]!.AsArray(), j => (string)j!["kind"]! == "slider");
            Ok(s, "sim.step", new JsonObject { ["duration"] = 1.0 });
            double most = 0, deepest = 0;
            foreach (var c in Ok(s, "contacts.list", new JsonObject()).AsArray())
            {
                if (c!["b"] == null || (string)c["b"]! == "floor") continue;
                most = Math.Max(most, (double)c["normal_force_n"]!);
                deepest = Math.Max(deepest, (double)c["penetration_m"]! * 1000);
            }

            _out.WriteLine($"{joints} joints; between parts at most {most:F2} N, {deepest:F3} mm deep");
            Assert.True(most < 20 && deepest < 0.1, $"{most:F1} N, {deepest:F3} mm");
        }

        /// <summary>A world without machine parts is left as it is, and a second runner of an assembled one adds nothing.</summary>
        [Fact]
        public void NothingIsAddedWhereThereIsNothingToJoin()
        {
            var plain = WorldExamples.Pendulum(Design.PartLibrary.Default);
            int before = plain.Joints.Count;
            using (var r = new WorldRunner(plain, new RunnerOptions { Firmware = false })) Assert.Null(r.Mechanism);
            Assert.Equal(before, plain.Joints.Count);
            var z = WorldExamples.ZAxis(Design.PartLibrary.Default);
            using (new WorldRunner(z, new RunnerOptions { Firmware = false })) { }
            int once = z.Joints.Count;
            using (var again = new WorldRunner(z, new RunnerOptions { Firmware = false })) Assert.Equal(0, again.Mechanism!.Joints + again.Mechanism.Couplings);
            Assert.Equal(once, z.Joints.Count);
        }
    }
}
