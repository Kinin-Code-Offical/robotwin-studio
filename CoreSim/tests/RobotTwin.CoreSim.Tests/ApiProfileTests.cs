using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[d6-8] Which solver holds a run back, through the API: each solver's milliseconds per simulated second and its share.</summary>
    public class ApiProfileTests
    {
        private readonly ITestOutputHelper _out;

        public ApiProfileTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            var r = JsonNode.Parse(s.Handle(line)!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Fact]
        public void EverySolversShareOfTheRunIsReported()
        {
            using var s = ApiSnapshotTests.WithFirmware();
            Ok(s, "world.load", "{\"example\":\"servo-arm\"}");   // an Arduino running its sketch, its circuit and two servos on a free base
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":30}");
            var p = Ok(s, "sim.profile", "{\"reset\":true}");
            _out.WriteLine(p.ToJsonString());
            Assert.InRange((double)p["simulated_s"]!, 0.299, 0.301);
            var solvers = ((JsonArray)p["solvers"]!).Select(x => (Name: (string)x!["name"]!, Ms: (double)x["ms_per_sim_s"]!, Share: (double)x["share"]!)).ToList();
            Assert.Contains(solvers, x => x.Name == "firmware" && x.Ms > 1);   // a 16 MHz AVR emulated costs milliseconds a second
            Assert.Contains(solvers, x => x.Name == "circuit");
            Assert.Contains(solvers, x => x.Name == "rigid_bodies");
            Assert.InRange(solvers.Sum(x => x.Share), 0.999, 1.001);
            Assert.True(solvers.Zip(solvers.Skip(1), (a, b) => a.Ms >= b.Ms).All(x => x), "costliest first");
            Assert.True((long)p["physics_steps"]! >= 300);
            Assert.True((long)p["circuit_substeps"]! > 0);

            // after reset: only what came since
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":10}");
            var since = Ok(s, "sim.profile");
            Assert.InRange((double)since["simulated_s"]!, 0.099, 0.101);
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            Assert.Equal(0.0, (double)Ok(s, "sim.profile")["simulated_s"]!);   // a new world starts its own count
        }
    }
}
