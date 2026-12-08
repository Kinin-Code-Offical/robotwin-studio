using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [hf-operator] The world's step as a catalogue of operators: the catalogue is the step's own order (every step runs them
    /// one after another as it lists them), an operator of every step runs once a step, the ultrasonic rangers once every five,
    /// and the operators' measured costs add up to the step's own time.
    /// </summary>
    public class OperatorCatalogueTests
    {
        private readonly ITestOutputHelper _out;

        public OperatorCatalogueTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void TheCatalogueIsTheStepsOwnOrderAndItsCostsAddUpToTheStep()
        {
            var ops = WorldPhysics.Operators;
            Assert.Equal(ops.Count, ops.Select(o => o.Id).Distinct().Count());
            for (int i = 0; i < ops.Count; i++) Assert.Equal(i, ops[i].Index);

            var w = new WorldDocument();
            w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { Z = 0.2 }, "PLA");
            w.AddBody("cylinder", 0.03, 0.03, 0.06, new WorldPose { X = 0.1, Z = 0.1 }, "ÇELİK");
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Design.PartLibrary.Default).GeometryOf, null);
            const int steps = 503;
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < steps; i++) p.Advance(p.Step, null);
            double wall = watch.Elapsed.TotalSeconds;

            var costs = p.OperatorCosts;
            double sum = costs.Sum(c => c.Seconds);
            foreach (var c in costs.OrderByDescending(c => c.Seconds).Take(8))
                _out.WriteLine($"{c.Operator.Id,-16} {c.Calls,5} calls  {c.Seconds * 1e6 / Math.Max(1, c.Calls),8:F2} µs a call  {c.Bytes / Math.Max(1, c.Calls),7} B a call");
            _out.WriteLine($"{steps} steps: operators {sum * 1000:F2} ms of {wall * 1000:F2} ms around Advance");

            Assert.True(p.OperatorOrderKept);
            foreach (var op in ops.Where(o => o.TimeScale == OperatorTimeScale.EveryStep)) Assert.Equal(steps, p.CostOf(op).Calls);
            Assert.Equal(steps / 5, p.CostOf(ops.Single(o => o.Id == "ranging")).Calls);
            Assert.All(costs, c => Assert.True(c.Calls <= steps && c.Seconds >= 0));
            Assert.InRange(sum, 0.5 * wall, wall);
        }

        /// <summary>
        /// [hf-operator] Each state field has one writer, its owner, but for the named shared ones (each with its writers and
        /// why); every field an operator reads is written, added to or given from outside the step (the circuit); every law
        /// of physics writes or adds something; and what adds to the forces exchanges power in motion.
        /// </summary>
        [Fact]
        public void EachFieldHasOneWriterButTheNamedOnesAndEveryReadFieldIsGiven()
        {
            var ops = WorldPhysics.Operators;
            var shared = PhysicsOperator.SharedWrites.ToDictionary(s => s.Field);
            foreach (var op in ops)
                _out.WriteLine($"{op.Id,-16} reads {op.Reads}; writes {op.Writes}; adds {op.Adds}; ports {op.Ports}; property ports {op.PropertyPorts}");
            foreach (StateField f in Enum.GetValues(typeof(StateField)))
            {
                if (f == StateField.None) continue;
                var writers = ops.Where(o => (o.Writes & f) != 0).Select(o => o.Id).OrderBy(x => x, StringComparer.Ordinal).ToArray();
                if (shared.TryGetValue(f, out var s)) Assert.Equal(s.Writers.OrderBy(x => x, StringComparer.Ordinal), writers);
                else Assert.True(writers.Length <= 1, $"{f}: written by {string.Join(", ", writers)}");
                bool given = writers.Length > 0 || ops.Any(o => (o.Adds & f) != 0) || (PhysicsOperator.External & f) != 0;
                if (ops.Any(o => (o.Reads & f) != 0)) Assert.True(given, $"{f} is read but nothing gives it");
            }

            Assert.All(ops.Where(o => o.Kind == OperatorKind.Physics), o => Assert.True(o.Writes != StateField.None || o.Adds != StateField.None, o.Id));
            Assert.All(ops.Where(o => (o.Adds & StateField.Force) != 0), o => Assert.True((o.Ports & (EnergyPort.Translation | EnergyPort.Rotation)) != 0, o.Id));
            Assert.Equal(StateField.Temperature | StateField.Phase, ops.Single(o => o.Id == "thermal").Writes);
            Assert.Equal(StateField.Temperature, ops.Single(o => o.Id == "flex").PropertyPorts);   // its stiffness at its temperature
        }

        /// <summary>
        /// [hf-operator] The ledger by operator: a constant 0.2 N push on a 0.2 kg cube held off the floor moves it
        /// ½·(F/m)·t² = 125 mm in 0.5 s from rest, and the push's operator booked F·Δx = ½·m·v² = 25 mJ; every site the ledger
        /// booked in a world of many parts (a flexible ruler, a magnet over steel, a cell heating a resistor, a pushed cube)
        /// is one operator's, a shared one's or from outside the step, and no site is two operators' own.
        /// </summary>
        [Fact]
        public void EachOperatorsEnergyIsWhatTheLedgerBookedUnderItsSites()
        {
            var own = WorldPhysics.Operators.SelectMany(o => o.Sites).ToList();
            Assert.Equal(own.Count, own.Distinct(StringComparer.Ordinal).Count());
            Assert.Empty(own.Intersect(PhysicsOperator.SharedSites.Select(s => s.Site)));

            var lib = Design.PartLibrary.Default;
            var w = new WorldDocument();
            var cube = new WorldObject { Id = w.NextId("O"), Name = "Küp", Kind = WorldObjectKind.Body, Shape = "box", SizeX = 0.05, SizeY = 0.05, SizeZ = 0.05, MassKg = 0.2, Pose = new WorldPose { Z = 0.5 } };
            cube.Parameters["rb.lockpos"] = "z";
            cube.Parameters[WorldPhysics.ConstantForceKey] = "0.2,0,0";
            w.Objects.Add(cube);
            var ruler = w.AddBody("box", 0.30, 0.025, 0.001, new WorldPose { X = 1, Z = 0.5 }, "steel");
            ruler.MassKg = 7850 * 0.30 * 0.025 * 0.001;
            ruler.IsStatic = true;
            ruler.Parameters[WorldPhysics.FlexKey] = "true";
            var magnet = w.AddBody("cylinder", 0.01, 0.01, 0.005, new WorldPose { X = -1, Z = 0.02 }, "PLA");
            magnet.Parameters[WorldPhysics.MagnetKey] = "N42";
            w.AddBody("box", 0.02, 0.02, 0.005, new WorldPose { X = -1 }, "ÇELİK");
            var bat = w.AddComponent(lib, "bat-4aa", new WorldPose { Y = -0.5 });
            var res = w.AddComponent(lib, "resistor", new WorldPose { Y = 0.5 });
            res.Parameters["resistance"] = "10";
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = res.Id, Pin = "A" }, 22);
            w.Connect(new CableEnd { ObjectId = res.Id, Pin = "B" }, new CableEnd { ObjectId = bat.Id, Pin = "-" }, 22);
            var wc = WorldCompiler.Compile(w, lib, c => 0.25);
            var sim = new Analog.AnalogSimulator(wc.Compiled.Circuit, new Analog.AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(Analog.InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, lib).GeometryOf, wc);
            double x0 = p.PoseOf(cube.Id)!.Value.Position.X;
            for (int i = 0; i < 500; i++)
            {
                sim.Step(1e-3);
                p.Advance(1e-3, sim);
            }

            double dx = p.PoseOf(cube.Id)!.Value.Position.X - x0, push = p.EnergyOf(WorldPhysics.Operators.Single(o => o.Id == "constant-forces"));
            _out.WriteLine($"cube: Δx {dx * 1000:F2} mm for 125 mm; the push's operator booked {push * 1000:F3} mJ for F·Δx {0.2 * dx * 1000:F3} mJ (½mv² 25 mJ)");
            foreach (var op in WorldPhysics.Operators.Where(o => p.EnergyOf(o) != 0))
                _out.WriteLine($"{op.Id,-16} {p.EnergyOf(op) * 1000,10:F3} mJ  {string.Join(", ", p.LedgerOf(op).Select(s => $"{s.Site} {s.From}→{s.To}"))}");
            Assert.InRange(dx, 0.124, 0.126);
            Assert.InRange(push, 0.995 * 0.2 * dx, 1.005 * 0.2 * dx);

            var known = new HashSet<string>(own.Concat(PhysicsOperator.SharedSites.Select(s => s.Site)).Concat(PhysicsOperator.ExternalSites), StringComparer.Ordinal);
            var booked = p.Energy.Sites.Select(s => s.Site).Distinct().ToList();
            _out.WriteLine("booked: " + string.Join(", ", booked));
            Assert.All(booked, s => Assert.True(known.Contains(s), $"the ledger's site '{s}' is no operator's"));
            Assert.True(booked.Count >= 5);
        }

        /// <summary>[hf-operator] sim.operators: the catalogue with what each cost and moved in the loaded world, the shared writes and sites.</summary>
        [Fact]
        public void TheApiGivesTheOperatorsWithTheirCostsAndEnergy()
        {
            using var s = new Automation.ApiSession();
            Call(s, "world.load", "{\"example\":\"empty\"}");
            Call(s, "sim.step", "{\"dt\":0.01,\"steps\":20}");
            var r = Call(s, "sim.operators");
            var ops = (System.Text.Json.Nodes.JsonArray)r["operators"]!;
            _out.WriteLine(ops.Single(o => (string)o!["id"]! == "bodies")!.ToJsonString());
            Assert.Equal(WorldPhysics.Operators.Count, ops.Count);
            Assert.Equal(WorldPhysics.Operators.Select(o => o.Id), ops.Select(o => (string)o!["id"]!));
            var bodies = ops.Single(o => (string)o!["id"]! == "bodies")!;
            Assert.True((long)bodies["calls"]! >= 200);
            Assert.Contains("pose", ((System.Text.Json.Nodes.JsonArray)bodies["writes"]!).Select(x => (string)x!));
            Assert.Contains("translation", ((System.Text.Json.Nodes.JsonArray)bodies["ports"]!).Select(x => (string)x!));
            Assert.Equal("circuit_input", (string)((System.Text.Json.Nodes.JsonArray)ops.Single(o => (string)o!["id"]! == "feedback")!["adds"]!)[0]!);
            Assert.Equal(PhysicsOperator.SharedWrites.Count, ((System.Text.Json.Nodes.JsonArray)r["shared_writes"]!).Count);
            Assert.InRange((double)r["simulated_s"]!, 0.199, 0.201);
        }

        private static System.Text.Json.Nodes.JsonNode Call(Automation.ApiSession s, string method, string args = "{}")
        {
            var r = System.Text.Json.Nodes.JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args + "}")!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }
    }
}
