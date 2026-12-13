using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;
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

        /// <summary>
        /// [hf-cizge] A liquid's and two windings' edges: 48 g of water poured into a glass presses it, once still, with its
        /// weight (Archimedes at rest, the glass carrying the water); two 100-turn coils of 5 mm radius 50 mm apart on one axis are
        /// coupled by about the dipole limit μ0·π·R⁴·N²/(2·d³) = 98.7 nH, and the edge holds the windings' own mutual inductance.
        /// </summary>
        [Fact]
        public void LiquidAndCoupledWindingsAreEdgesWithTheirOwnersMeasures()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var glass = w.AddBody("cylinder", 0.06, 0.06, 0.08, new WorldPose(), "PLA");
            glass.MassKg = 0.3;
            glass.Parameters["tube.wall"] = "0.003";
            glass.Parameters["tube.bottom"] = "0.003";
            var water = w.AddBody("box", 0.04, 0.04, 0.03, new WorldPose { Z = 0.004 }, "PLA");
            water.Parameters["liquid"] = "water";
            water.Parameters["liquid.spacing"] = "0.004";
            WorldObject Winding(double x)
            {
                var c = w.AddComponent(lib, "coil", new WorldPose { X = x, Y = 0.5, Z = 0.05 });
                c.IsStatic = true;
                c.Parameters["turns"] = "100";
                c.Parameters["diameter"] = "10";
                c.Parameters["length"] = "4";
                c.Pose.Pitch = 90;   // along x, the two on one axis
                return c;
            }

            var c1 = Winding(0.3);
            var c2 = Winding(0.35);
            var wc = WorldCompiler.Compile(w, lib, c => 0.25);
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, lib).GeometryOf, wc);
            var pushes = new List<double>();
            for (int i = 0; i < 1500; i++)
            {
                p.Advance(1e-3, null);
                if (i >= 1000 && i % 10 == 0)
                    pushes.Add(p.Graph().Edges.Where(e => e.Kind == InteractionKind.Liquid && (e.A == glass.Id || e.B == glass.Id)).Sum(e => e.Measure));
            }

            double weight = p.Liquids.Single().Body.TotalMass * 9.81, mean = pushes.Average();
            var g = p.Graph();
            var liquid = g.Edges.Where(e => e.Kind == InteractionKind.Liquid).ToList();
            var coupling = g.Edges.Single(e => e.Kind == InteractionKind.Induction);
            var device = wc.Compiled.DevicesOf(wc.ComponentRef(c1.Id)!).OfType<Analog.Devices.Coil>().Single();
            double own = Math.Abs(device.Couplings.Single().M), dipole = 4e-7 * Math.PI * Math.PI * Math.Pow(0.005, 4) * 100 * 100 / (2 * Math.Pow(0.05, 3));
            _out.WriteLine($"water {weight * 1000:F1} mN; its push on the glass {mean * 1000:F1} mN ({(mean / weight - 1) * 100:+0.0;-0.0} %); liquid edges: {string.Join(", ", liquid)}");
            _out.WriteLine($"windings: {coupling}; their own M {own * 1e9:F2} nH, the dipole limit {dipole * 1e9:F2} nH");
            Assert.All(liquid, e => Assert.Equal("liquids", e.Operator.Id));
            Assert.InRange(mean, 0.95 * weight, 1.05 * weight);
            Assert.Equal("induction", coupling.Operator.Id);
            Assert.Equal("H", Interaction.UnitOf(coupling.Kind));
            Assert.Equal(own, coupling.Measure, 15);
            Assert.InRange(own, 0.9 * dipole, 1.1 * dipole);
            Assert.Contains(new[] { c1.Id, c2.Id }, id => id == coupling.A);
        }

        /// <summary>
        /// [hf-cizge] The sensors give the graph what they find: an 800 lm point light 1 m above a light sensor lights its face
        /// with I/d² = 800/(4π) = 63.7 lx (its 10 m reach's fade a hair under that), a light edge from the light to the sensor by
        /// the sensors' operator, its measure the sensor's own share from that light.
        /// </summary>
        [Fact]
        public void ALightOnALightSensorIsAnEdge()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument { RoomLight = 0 };
            var ldr = w.AddComponent(lib, "ldr", new WorldPose());
            var lamp = new WorldObject
            {
                Id = w.NextId("O"), Name = "Işık", Kind = WorldObjectKind.Empty, Shape = "empty", SizeX = 0.02, SizeY = 0.02, SizeZ = 0.02, Pose = new WorldPose { Z = 1.0 }
            };
            lamp.Parameters[WorldLights.LightKey] = "point";
            lamp.Parameters[WorldLights.LumenKey] = "800";
            w.Objects.Add(lamp);
            var run = w.ForRun();
            var wc = WorldCompiler.Compile(run, lib, c => 0.2);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            var physics = WorldPhysics.Build(run, new Automation.ApproximateGeometry(run, lib).GeometryOf, wc);
            var sensing = WorldSensing.Build(run, wc, physics);
            for (int i = 0; i < 200; i++)
            {
                sim.Step(1e-3);
                physics.Advance(1e-3, sim);
                sensing.Advance(sim.Time, 1e-3, sim);
            }

            var light = physics.Graph().Edges.Single(e => e.Kind == InteractionKind.Light);
            double expected = 800 / (4 * Math.PI) * Math.Pow(1 - Math.Pow(1.0 / 10, 4), 2);
            _out.WriteLine($"{light}; I/d² {expected:F1} lx, the sensor's own {sensing.LuxAt(ldr.Id):F1} lx (the floor's bounce on top)");
            Assert.Equal(lamp.Id, light.A == ldr.Id ? light.B : light.A);
            Assert.Equal("sensing", light.Operator.Id);
            Assert.Equal("lx", Interaction.UnitOf(light.Kind));
            Assert.InRange(light.Measure, 0.97 * expected, 1.03 * expected);
            Assert.Contains(physics.InteractionChanges, c => c.Kind == InteractionKind.Light && c.Made);
        }

        private static System.Text.Json.Nodes.JsonNode Call(Automation.ApiSession s, string method, string args = "{}")
        {
            var r = System.Text.Json.Nodes.JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args + "}")!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        /// <summary>
        /// [cizge-eksik] What an outside test found acting with no edge: a magnet on a winding it falls through (their mutual
        /// inductance, the magnet being its side's current) and open water on a float (its push: the weight, once it floats).
        /// </summary>
        [Fact]
        public void AMagnetAtAWindingAndOpenWaterOnAFloatAreEdges()
        {
            var lib = PartLibrary.Default;
            var (w, coil, magnet) = InductionTests.MagnetOverCoil(1e6);
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, lib).GeometryOf, WorldCompiler.Compile(w, lib));
            for (int i = 0; i < 20; i++) p.Advance(1e-3, null);
            var link = p.Graph().Edges.Single(e => e.Kind == InteractionKind.Induction);
            Assert.Equal(new[] { coil.Id, magnet.Id }.OrderBy(x => x, StringComparer.Ordinal), new[] { link.A, link.B });
            double current = Magnetics.Remanence("N42") / MagneticField.Mu0 * 0.005;   // 5 mm long
            Assert.Equal(p.CoilState(coil.Id)!.Value.Linkage / current, link.Measure * Math.Sign(p.CoilState(coil.Id)!.Value.Linkage), 9);

            var sea = new WorldDocument();
            var pool = sea.AddBody("box", 1, 1, 0.5, new WorldPose(), "PLA");
            pool.Parameters[WorldPhysics.WaterKey] = "water";
            pool.IsStatic = true;
            var raft = sea.AddBody("box", 0.1, 0.1, 0.05, new WorldPose { Z = 0.47 }, "wood");
            var q = WorldPhysics.Build(sea, new Automation.ApproximateGeometry(sea, lib).GeometryOf, null);
            for (int i = 0; i < 6000; i++) q.Advance(1e-3, null);
            var push = q.Graph().Edges.Single(e => e.Kind == InteractionKind.Liquid);
            double mean = 0;   // it bobs a little still: over four seconds
            for (int i = 0; i < 4000; i++)
            {
                q.Advance(1e-3, null);
                mean += q.Graph().Edges.Single(e => e.Kind == InteractionKind.Liquid).Measure / 4000;
            }

            double weight = q.Scene.Bodies.First(b => ReferenceEquals(b.Tag, raft) || b.Id == raft.Id).Mass * 9.81;
            _out.WriteLine($"{link}; {push}, {mean:F3} N over 4 s, the float's weight {weight:F3} N");
            Assert.Equal("waters", push.Operator.Id);
            Assert.InRange(mean, 0.97 * weight, 1.03 * weight);
        }

        /// <summary>
        /// [cizge-eksik] contacts.list: a block gone to sleep still rests on the floor (its contacts as last solved, marked), and
        /// one taken away by object.set_pose rests on it no more, before any step.
        /// </summary>
        [Fact]
        public void ASleepingBlocksContactsAreListedAndAMovedOnesAreNot()
        {
            using var s = new Automation.ApiSession();
            System.Text.Json.Nodes.JsonNode Call(string method, object args) =>
                System.Text.Json.Nodes.JsonNode.Parse(s.Handle(System.Text.Json.JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method, @params = args }))!)!["result"]!;
            var w = new WorldDocument();
            var block = w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose(), "steel");
            Call("world.load", new { world_json = w.ToJson() });
            Call("sim.step", new { dt = 0.01, steps = 10 });
            double Held(out bool asleep)
            {
                var list = Call("contacts.list", new { @object = block.Id }).AsArray();
                asleep = list.Count > 0 && list.All(c => c!["asleep"] != null);
                return list.Sum(c => (double)c!["normal_force_n"]!);
            }

            double awake = Held(out bool slept);
            Assert.False(slept);
            Call("sim.step", new { dt = 0.01, steps = 400 });
            double resting = Held(out slept);
            _out.WriteLine($"awake {awake:F3} N, later {resting:F3} N, asleep {slept}");
            Assert.True(slept, "it went to sleep");
            Assert.InRange(resting, 0.99 * awake, 1.01 * awake);
            Call("object.set_pose", new { id = block.Id, position = new[] { 0.5, 0, 0.5 } });
            Assert.Equal(0, Held(out _));
        }
    }
}
