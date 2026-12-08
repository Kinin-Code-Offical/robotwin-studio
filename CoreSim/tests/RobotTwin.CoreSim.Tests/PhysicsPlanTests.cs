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

        /// <summary>
        /// [hf-derleyici] An operator with nothing to apply to is skipped at its turn, each one's condition its step's own
        /// emptiness: two plain blocks have no gas vessel, flexible part, bearing, fan or magnet, so those operators are skipped
        /// every step while the bodies and the heat run; a clamped flexible ruler brings the flexible operators back.
        /// </summary>
        [Fact]
        public void AnOperatorWithNothingToApplyToIsSkipped()
        {
            var w = new WorldDocument();
            w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { Z = 0.2 }, "PLA");
            w.AddBody("cylinder", 0.03, 0.03, 0.06, new WorldPose { X = 0.1, Z = 0.1 }, "ÇELİK");
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Design.PartLibrary.Default).GeometryOf, null);
            const int steps = 400;
            for (int i = 0; i < steps; i++) p.Advance(p.Step, null);
            var idle = p.IdleOperators.Select(o => o.Id).ToList();
            _out.WriteLine("idle: " + string.Join(", ", idle));
            double skipped = WorldPhysics.Operators.Where(o => p.SkippedOf(o) > 0).Sum(o => p.CostOf(o).Seconds) / steps;
            _out.WriteLine($"the skipped operators' turns: {skipped * 1e6:F2} µs a step (measured before skipping: gas 4.8, flex 3.1, life 2.7 µs)");
            foreach (var id in new[] { "gas", "flex", "hinges", "life", "cloths", "fans", "magnets", "coils", "induction", "valves", "pumps", "waters" })
            {
                var op = WorldPhysics.Operators.Single(o => o.Id == id);
                Assert.Equal(steps, p.SkippedOf(op));
                Assert.Equal(steps, p.CostOf(op).Calls);
            }

            Assert.Equal(0, p.SkippedOf(WorldPhysics.Operators.Single(o => o.Id == "bodies")));
            Assert.Equal(0, p.SkippedOf(WorldPhysics.Operators.Single(o => o.Id == "thermal")));
            Assert.True(p.OperatorOrderKept);

            var w2 = new WorldDocument();
            var ruler = w2.AddBody("box", 0.30, 0.025, 0.001, new WorldPose { Z = 0.5 }, "steel");
            ruler.MassKg = 7850 * 0.30 * 0.025 * 0.001;
            ruler.IsStatic = true;
            ruler.Parameters[WorldPhysics.FlexKey] = "true";
            var q = WorldPhysics.Build(w2, new Automation.ApproximateGeometry(w2, Design.PartLibrary.Default).GeometryOf, null);
            for (int i = 0; i < 20; i++) q.Advance(q.Step, null);
            foreach (var id in new[] { "flex", "flex-substep", "life" })
                Assert.Equal(0, q.SkippedOf(WorldPhysics.Operators.Single(o => o.Id == id)));
            Assert.Equal(20, q.SkippedOf(WorldPhysics.Operators.Single(o => o.Id == "gas")));
        }

        /// <summary>
        /// [hf-derleyici] The ledger takes a stage's forces only when something that moves or pushes the bodies ran since its
        /// last take: in a world of two blocks that is what came between two steps and the room's air and behaviours before and
        /// after the step, three takes a step where it took twenty; a constant push brings its stage's take back (four), and its
        /// operator still books F·Δx = 25 mJ for the 0.2 N push over 125 mm.
        /// </summary>
        [Fact]
        public void TheLedgerTakesOnlyAfterSomethingMoved()
        {
            var w = new WorldDocument();
            w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { Z = 0.2 }, "PLA");
            w.AddBody("cylinder", 0.03, 0.03, 0.06, new WorldPose { X = 0.1, Z = 0.1 }, "ÇELİK");
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Design.PartLibrary.Default).GeometryOf, null);
            const int steps = 400;
            for (int i = 0; i < steps; i++) p.Advance(p.Step, null);
            var books = p.CostOf(WorldPhysics.Operators.Single(o => o.Id == "push-books"));
            _out.WriteLine($"two blocks: {p.ForceTakes} takes in {steps} steps; the ledger {books.Seconds / steps * 1e6:F2} µs a step, the bodies {p.CostOf(WorldPhysics.Operators.Single(o => o.Id == "bodies")).Seconds / steps * 1e6:F2} µs");
            Assert.Equal(3 * steps, p.ForceTakes);

            var w2 = new WorldDocument();
            var cube = new WorldObject { Id = w2.NextId("O"), Name = "Küp", Kind = WorldObjectKind.Body, Shape = "box", SizeX = 0.05, SizeY = 0.05, SizeZ = 0.05, MassKg = 0.2, Pose = new WorldPose { Z = 0.5 } };
            cube.Parameters["rb.lockpos"] = "z";
            cube.Parameters[WorldPhysics.ConstantForceKey] = "0.2,0,0";
            w2.Objects.Add(cube);
            var q = WorldPhysics.Build(w2, new Automation.ApproximateGeometry(w2, Design.PartLibrary.Default).GeometryOf, null);
            double x0 = q.PoseOf(cube.Id)!.Value.Position.X;
            for (int i = 0; i < 500; i++) q.Advance(1e-3, null);
            double dx = q.PoseOf(cube.Id)!.Value.Position.X - x0, push = q.EnergyOf(WorldPhysics.Operators.Single(o => o.Id == "constant-forces"));
            _out.WriteLine($"pushed cube: {q.ForceTakes} takes in 500 steps; Δx {dx * 1000:F2} mm, the push booked {push * 1000:F3} mJ for F·Δx {0.2 * dx * 1000:F3} mJ");
            Assert.Equal(4 * 500, q.ForceTakes);   // and the push's own stage
            Assert.InRange(push, 0.995 * 0.2 * dx, 1.005 * 0.2 * dx);
        }
    }
}
