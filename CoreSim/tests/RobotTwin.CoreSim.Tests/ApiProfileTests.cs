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

            // [profil] inside the rigid-body solver: its phases add up to (about) its time, the costliest first, with its substeps
            var phases = ((JsonArray)p["rigid_body_phases"]!).Select(x => (Name: (string)x!["name"]!, Seconds: (double)x["seconds"]!, Share: (double)x["share"]!)).ToList();
            foreach (var name in new[] { "collision_bounds", "collision_contacts", "constraint_setup", "solve", "integrate", "relax", "joint_loads", "other" })
                Assert.Contains(phases, x => x.Name == name);
            Assert.InRange(phases.Sum(x => x.Share), 0.999, 1.001);
            Assert.True(phases.Zip(phases.Skip(1), (a, b) => a.Seconds >= b.Seconds).All(x => x), "costliest first");
            double rigid = solvers.Single(x => x.Name == "rigid_bodies").Ms * 0.3 / 1000;
            Assert.InRange(phases.Sum(x => x.Seconds), 0.5 * rigid, 1.05 * rigid);   // the scene's step is most of rigid_bodies
            Assert.True((long)p["rigid_body_substeps"]! >= 300);
            Assert.True((int)p["bodies"]! > 0);

            // after reset: only what came since
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":10}");
            var since = Ok(s, "sim.profile");
            Assert.InRange((double)since["simulated_s"]!, 0.099, 0.101);
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            Assert.Equal(0.0, (double)Ok(s, "sim.profile")["simulated_s"]!);   // a new world starts its own count
        }

        /// <summary>
        /// [d13-1] Each solver's memory beside its time: the bytes it allocated on the managed heap over the stretch (the
        /// collector's work it makes), and the process's memory now. The glass of water's liquid is among the solvers that
        /// allocate, and every solver's bytes add up to at most what the run allocated.
        /// </summary>
        [Fact]
        public void EverySolversMemoryIsReportedBesideItsTime()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"su-bardagi\",\"firmware\":false}");
            Ok(s, "sim.profile", "{\"reset\":true}");
            long before = GC.GetAllocatedBytesForCurrentThread();
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":20}");
            long run = GC.GetAllocatedBytesForCurrentThread() - before;
            var p = Ok(s, "sim.profile");
            var solvers = ((JsonArray)p["solvers"]!).Select(x => (Name: (string)x!["name"]!, Bytes: (long)x["allocated_bytes"]!, MbPerS: (double?)x["allocated_mb_per_sim_s"])).ToList();
            foreach (var x in solvers) _out.WriteLine($"{x.Name}: {x.Bytes / 1024.0:F0} kB ({x.MbPerS:F2} MB per simulated s)");
            _out.WriteLine("memory: " + p["memory"]!.ToJsonString());
            Assert.Contains(solvers, x => x.Name == "liquids");
            Assert.All(solvers, x => Assert.True(x.Bytes >= 0));
            Assert.InRange(solvers.Sum(x => x.Bytes), 0, run);   // the step's own work; the request's JSON is the rest
            var m = p["memory"]!;
            Assert.True((long)m["managed_bytes"]! > 0 && (long)m["working_set_bytes"]! > 0);
            Assert.True((long)m["peak_working_set_bytes"]! >= (long)m["working_set_bytes"]!);
            Assert.Equal(3, ((JsonArray)m["collections"]!).Count);
        }
    }
}
