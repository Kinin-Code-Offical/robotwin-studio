using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [hf-cizge] The interaction graph: an edge wherever an operator applies, its measure the operator's own. A 1 kg box at
    /// rest on the floor presses it with m·g = 9.81 N, asleep too (its contacts kept as the solver last solved them); a
    /// 0.3 kg block hanging from a point by a rope pulls it taut to m·g = 2.94 N; a magnet held over a steel plate pulls it up
    /// against its face, which carries the pull less the plate's weight; a cell's cable carries the resistor's current and a part's heat path to the room is the heat
    /// network's own.
    /// </summary>
    public class InteractionGraphTests
    {
        private readonly ITestOutputHelper _out;

        public InteractionGraphTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void EachEdgeIsWhereAnOperatorAppliesWithItsOwnMeasure()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var box = w.AddBody("box", 0.1, 0.1, 0.05, new WorldPose(), "PLA");
            box.MassKg = 1;
            var hung = w.AddBody("box", 0.04, 0.04, 0.04, new WorldPose { X = 1, Z = 0.4 }, "ÇELİK");
            hung.MassKg = 0.3;
            w.Ropes = new List<WorldRope>
            {
                new WorldRope { Id = "R1", A = new WorldRopeEnd { X = 1, Z = 1 }, B = new WorldRopeEnd { ObjectId = hung.Id, Z = 0.04 }, Modulus = 2e11 }
            };
            var steel = w.AddBody("box", 0.02, 0.02, 0.005, new WorldPose { X = -1 }, "ÇELİK");
            var magnet = w.AddBody("cylinder", 0.01, 0.01, 0.005, new WorldPose { X = -1, Z = 0.008 }, "PLA");   // held 3 mm over the plate
            magnet.Parameters[WorldPhysics.MagnetKey] = "N42";
            magnet.IsStatic = true;
            var bat = w.AddComponent(lib, "bat-4aa", new WorldPose { Y = -0.5 });
            var res = w.AddComponent(lib, "resistor", new WorldPose { Y = 0.5 });
            res.Parameters["resistance"] = "10";
            var cable = w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = res.Id, Pin = "A" }, 22);
            w.Connect(new CableEnd { ObjectId = res.Id, Pin = "B" }, new CableEnd { ObjectId = bat.Id, Pin = "-" }, 22);
            var wc = WorldCompiler.Compile(w, lib, c => 0.25);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, lib).GeometryOf, wc);
            for (int i = 0; i < 1500; i++)
            {
                sim.Step(1e-3);
                p.Advance(1e-3, sim);
            }

            var g = p.Graph();
            foreach (var e in g.Edges) _out.WriteLine(e.ToString());
            Interaction Edge(string a, string b, InteractionKind kind) =>
                g.Edges.Single(e => e.Kind == kind && (e.A == a && e.B == b || e.A == b && e.B == a));

            Assert.Contains(InteractionGraph.World, g.Nodes);
            Assert.Equal(p.PhysicalObjects.Count + 1, g.Nodes.Count);

            var floor = Edge(box.Id, InteractionGraph.World, InteractionKind.Contact);
            Assert.Equal("bodies", floor.Operator.Id);
            Assert.InRange(floor.Measure, 0.98 * 9.81, 1.02 * 9.81);

            var rope = Edge(hung.Id, InteractionGraph.World, InteractionKind.Rope);
            Assert.Equal("R1", rope.Id);
            Assert.Equal(p.RopeTension("R1")!.Value, rope.Measure);
            Assert.InRange(rope.Measure, 0.98 * 0.3 * 9.81, 1.02 * 0.3 * 9.81);

            var pull = Edge(magnet.Id, steel.Id, InteractionKind.Magnet);
            Assert.Equal("magnets", pull.Operator.Id);
            Assert.True(pull.Measure > 0.0154 * 9.81, "it holds the plate up");
            Assert.True(p.PoseOf(steel.Id)!.Value.Position.Z > 0.001, "the plate is up at the magnet");
            var touch = Edge(magnet.Id, steel.Id, InteractionKind.Contact);
            double weight = 0.02 * 0.02 * 0.005 * 7850 * 9.81;
            Assert.InRange(touch.Measure, 0.98 * (pull.Measure - weight), 1.02 * (pull.Measure - weight));   // the face carries the pull less the plate's weight
            Assert.True(p.Scene.IsSleeping(p.Scene.Bodies.First(b => b.Tag == box)), "the box is asleep");

            var wire = g.Edges.Single(e => e.Kind == InteractionKind.Cable && e.Id == cable.Id);
            Assert.Equal("cables", wire.Operator.Id);
            Assert.True(wire.Measure > 0.05, "the cell drives the resistor through it");

            var air = Edge(res.Id, InteractionGraph.World, InteractionKind.Heat);
            Assert.Equal("thermal", air.Operator.Id);
            Assert.True(air.Measure > 0);
            Assert.All(g.Edges, e => Assert.NotEqual(e.A, e.B));
        }

        /// <summary>[hf-cizge] world.graph gives the engine's graph: a pendulum's hinge with the load it carries (its reaction, by the bodies' operator), the floor and the room as "world".</summary>
        [Fact]
        public void TheApiGraphIsTheEnginesOwn()
        {
            using var s = new Automation.ApiSession();
            Call(s, "world.load", "{\"example\":\"sarkac\",\"world\":true}");
            Call(s, "sim.step", "{\"dt\":0.01,\"steps\":30}");
            var edges = ((System.Text.Json.Nodes.JsonArray)Call(s, "world.graph")["edges"]!).Select(x => x!.AsObject()).ToList();
            foreach (var e in edges) _out.WriteLine(e.ToJsonString());
            var hinge = edges.First(e => (string)e["kind"]! == "joint");
            Assert.Equal("bodies", (string)hinge["operator"]!);
            Assert.Equal("N", (string)hinge["unit"]!);
            Assert.True((double)hinge["measure"]! > 0, "it carries the bob");
            Assert.Contains(edges, e => (string)e["kind"]! == "heat");
            Assert.DoesNotContain(edges, e => (string)e["a"]! == "floor" || (string)e["b"]! == "floor");
        }

        /// <summary>
        /// [hf-cizge] The graph's changes, step by step: a steel ball dropped 0.1 m meets the floor at √(2h/g) = 0.143 s (the
        /// contact made), leaves it on its bounce (gone) and meets it again 2·v/g later, v its speed up as it left; a world
        /// built with a joint and a cable starts with no change (what it was built with is not news).
        /// </summary>
        [Fact]
        public void TheGraphKeepsEdgesMadeAndGoneWhenTheyCome()
        {
            var w = new WorldDocument();
            var ball = w.AddBody("sphere", 0.02, 0.02, 0.02, new WorldPose { Z = 0.1 }, "ÇELİK");
            var post = w.AddBody("box", 0.02, 0.02, 0.2, new WorldPose { X = 0.5 }, "PLA");
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), ObjectA = post.Id, Kind = WorldJointKind.Fixed });
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            Assert.Empty(p.InteractionChanges);
            var body = p.Scene.Bodies.First(b => b.Tag == ball);
            var vz = new List<(double T, double V)>();
            for (int i = 0; i < (int)(0.6 / p.Step); i++)
            {
                p.Advance(p.Step, null);
                vz.Add((p.Scene.Time, body.Velocity.Z));
            }

            var floor = p.InteractionChanges.Where(c => c.Kind == InteractionKind.Contact && (c.A == ball.Id || c.B == ball.Id)).ToList();
            foreach (var c in floor.Take(6)) _out.WriteLine(c.ToString());
            Assert.True(floor.Count >= 3, "met, left and met again");
            Assert.True(floor[0].Made && !floor[1].Made && floor[2].Made);
            double first = Math.Sqrt(2 * 0.1 / 9.81);
            Assert.InRange(floor[0].Time, first - 2 * p.Step, first + 2 * p.Step);
            double up = vz.First(s => s.T >= floor[1].Time - 1e-12).V, again = floor[1].Time + 2 * up / 9.81;
            _out.WriteLine($"first meeting {floor[0].Time:F4} s for √(2h/g) {first:F4} s; left at {up:F3} m/s, met again {floor[2].Time:F4} s for {again:F4} s");
            Assert.True(up > 0.1, "it bounced");
            Assert.InRange(floor[2].Time, again - 3 * p.Step, again + 3 * p.Step);
            Assert.DoesNotContain(p.InteractionChanges, c => c.Kind == InteractionKind.Joint);   // the post's joint held all along
        }

        private static System.Text.Json.Nodes.JsonNode Call(Automation.ApiSession s, string method, string args = "{}")
        {
            var r = System.Text.Json.Nodes.JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args + "}")!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }
    }
}
