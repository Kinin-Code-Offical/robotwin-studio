using System;
using System.Linq;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [hf-derleyici] The step compiled from its operators: nothing read is given by nothing, no field has an unnamed second
    /// writer, every port its exchange needs is there, and the loops the physics has come out of the operators' own reads and
    /// writes without being written down: current → loss → temperature → resistance → current (the circuit and the heat), and
    /// the circuit's drive → the shaft's motion → its load → the circuit (the actuators, the bodies and the feedback).
    /// </summary>
    public class PhysicsPlanTests
    {
        private readonly ITestOutputHelper _out;

        public PhysicsPlanTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void TheStepsLoopsComeOutOfTheOperatorsReadsAndWrites()
        {
            var plan = PhysicsPlan.Compile();
            foreach (var loop in plan.Loops) _out.WriteLine("loop: " + string.Join(" → ", loop));
            foreach (var (a, b) in plan.TwoWay) _out.WriteLine($"two-way: {a} ⇄ {b}");
            foreach (var l in plan.Links.Where(l => l.Lagged && (l.Field & PhysicsPlan.Mechanical) == 0)) _out.WriteLine("lagged: " + l);
            foreach (var e in plan.Errors) _out.WriteLine("error: " + e);
            foreach (var w in plan.Warnings) _out.WriteLine("warning: " + w);

            Assert.Empty(plan.Errors);
            Assert.Empty(plan.Warnings);
            Assert.Equal(WorldPhysics.Operators, plan.Order);
            bool Pair(string a, string b) => plan.TwoWay.Any(p => p.A == a && p.B == b || p.A == b && p.B == a);
            Assert.True(Pair(PhysicsPlan.Circuit, "thermal"), "current → loss → temperature → resistance → current");
            Assert.True(Pair("flex", "thermal"), "plastic work → heat → temperature → softening");
            Assert.True(Pair("actuators", "bodies"), "the drive → the shaft's motion → the drive");
            var drive = plan.Loops.Single(l => l.Contains("actuators"));
            Assert.Contains(PhysicsPlan.Circuit, drive);
            Assert.Contains("bodies", drive);
            Assert.Contains("feedback", drive);
            Assert.Contains("thermal", drive);   // one loop: the heat's resistance sets the current that drives the shaft
            // what the world gives the circuit reaches it in the next step: the circuit is stepped first
            Assert.All(plan.Links.Where(l => l.To == PhysicsPlan.Circuit), l => Assert.True(l.Lagged));
        }

        /// <summary>[hf-derleyici] A plan that leaves out the bodies' step has fields read that nothing gives: the compiler says which.</summary>
        [Fact]
        public void AMissingWriterIsACompileError()
        {
            var plan = PhysicsPlan.Compile(WorldPhysics.Operators.Where(o => o.Id != "bodies").ToList());
            foreach (var e in plan.Errors) _out.WriteLine(e);
            Assert.Contains(plan.Errors, e => e.StartsWith("Constraint: read by", StringComparison.Ordinal));
        }

        /// <summary>[hf-derleyici] sim.plan gives the compiled step: its order, the couplings, the loops and the two-way pairs, no errors.</summary>
        [Fact]
        public void TheApiGivesThePlan()
        {
            using var s = new Automation.ApiSession();
            var line = s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"sim.plan\",\"params\":{}}")!;
            var r = System.Text.Json.Nodes.JsonNode.Parse(line)!["result"]!;
            Assert.Equal(WorldPhysics.Operators.Count, ((System.Text.Json.Nodes.JsonArray)r["order"]!).Count);
            Assert.Empty((System.Text.Json.Nodes.JsonArray)r["errors"]!);
            Assert.Contains(((System.Text.Json.Nodes.JsonArray)r["two_way"]!).Select(x => ((string)x!["a"]!, (string)x["b"]!)), x => x == ("circuit", "thermal"));
            Assert.Contains(((System.Text.Json.Nodes.JsonArray)r["links"]!).Select(x => x!.AsObject()), l => (string)l["to"]! == "circuit" && (bool)l["lagged"]!);
        }
    }
}
