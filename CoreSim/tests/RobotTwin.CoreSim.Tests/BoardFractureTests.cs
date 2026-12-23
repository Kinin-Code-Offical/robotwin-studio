using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Pcb;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kirilma-kart] A circuit board breaks as FR-4 of its outline and thickness does, and its circuit with it: an LED past the crack
    /// goes dark, one beside the supply stays lit, whichever way its copper goes round.
    /// </summary>
    public class BoardFractureTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public BoardFractureTests(ITestOutputHelper output) => _out = output;

        /// <summary>An 80 × 30 mm board: a supply header and a resistor with an LED on the left, another pair on the right; laid out and routed by hand.</summary>
        private static ProjectPackage TwoLeds(bool routed = true)
        {
            var s = new Schematic { Title = "İki LED" };
            var j = s.AddPart(Lib, "hdr-1x2", new GridPoint(0, 0));
            VehicleTemplates.Tie(s, Lib, j, "1", "VIN");
            VehicleTemplates.Tie(s, Lib, j, "2", "GND");
            for (int k = 0; k < 2; k++)
            {
                var r = s.AddPart(Lib, "res-470", new GridPoint(20, 20 * k));
                var led = s.AddPart(Lib, "led5-red", new GridPoint(40, 20 * k));
                VehicleTemplates.Tie(s, Lib, r, "A", "VIN");
                VehicleTemplates.Tie(s, Lib, r, "B", "LA" + k);
                VehicleTemplates.Tie(s, Lib, led, "A", "LA" + k);
                VehicleTemplates.Tie(s, Lib, led, "K", "GND");
            }

            var board = s.Board = BoardDocument.Synchronize(s, Lib);
            (board.Width, board.Height) = (80, 30);
            foreach (var (part, x, y) in new[] { ("J1", 6.0, 15.0), ("R1", 18.0, 8.0), ("D1", 18.0, 22.0), ("R2", 62.0, 8.0), ("D2", 62.0, 22.0) })
            {
                var c = board.Components.First(q => q.RefDes == part);
                (c.X, c.Y) = (x, y);
            }

            board.Tracks.Clear();
            board.Vias.Clear();
            if (routed)
                foreach (var net in board.Pads().GroupBy(p => p.Net).Where(g => g.Key.Length > 0))
                {
                    var pads = net.OrderBy(p => p.X).ToList();
                    for (int i = 1; i < pads.Count; i++)
                        board.Tracks.Add(new Track { Net = net.Key, Layer = net.Key == "GND" ? CopperLayer.Bottom : CopperLayer.Top, X1 = pads[i - 1].X, Y1 = pads[i - 1].Y, X2 = pads[i].X, Y2 = pads[i].Y });
                }

            return new ProjectPackage { Schematic = s };
        }

        private static (WorldPhysics P, AnalogSimulator Sim, WorldCircuit Circuit, WorldObject Board) Scene(bool routed = true)
        {
            var w = new WorldDocument();
            w.Environment.Gravity = 0;
            w.Environment.Fracture = true;
            var board = w.AddBoard(w.AddDesign(TwoLeds(routed)), new WorldPose { Z = 1 });
            var battery = w.AddComponent(Lib, "bat-9v", new WorldPose { X = -0.5, Z = 1 });
            w.Connect(new CableEnd { ObjectId = battery.Id, Pin = "+" }, new CableEnd { ObjectId = board.Id, Pin = "J1.1" });
            w.Connect(new CableEnd { ObjectId = battery.Id, Pin = "-" }, new CableEnd { ObjectId = board.Id, Pin = "J1.2" });
            var circuit = WorldCompiler.Compile(w, Lib, _ => 0.6);
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Lib).GeometryOf, circuit);
            var sim = new AnalogSimulator(circuit.Compiled.Circuit);
            sim.Initialize(InitialState.OperatingPoint);
            return (p, sim, circuit, board);
        }

        private static double Led(WorldCircuit c, WorldObject board, string part) => c.DevicesOf(board.Id, part).OfType<Led>().Single().Current * 1000;

        private static void Run(WorldPhysics p, AnalogSimulator sim, double seconds)
        {
            for (int i = 0; i < seconds * 1000; i++)
            {
                sim.Step(1e-3);
                p.Advance(1e-3, sim);
            }
        }

        [Theory]
        [InlineData(0.0, true, true, false)]       // across the middle: the right LED loses its supply
        [InlineData(0.0, false, true, false)]      // the same on a board not routed yet
        [InlineData(0.033, true, true, true)]      // past the right LED: nothing that conducts is cut
        [InlineData(-0.0335, true, false, false)]  // between the header and the rest: both lose it
        [InlineData(-0.0385, true, true, true)]    // the bare edge
        public void TheCircuitPartsWithTheBoard(double at, bool routed, bool left, bool right)
        {
            var (p, sim, circuit, board) = Scene(routed);
            Run(p, sim, 0.02);
            double one = Led(circuit, board, "D1"), two = Led(circuit, board, "D2");
            _out.WriteLine($"whole: {one:F2} and {two:F2} mA");
            Assert.InRange(one, 12, 18);
            Assert.InRange(two, 12, 18);
            var body = p.Scene.Bodies.First(b => ReferenceEquals(b.Tag, board));
            var (place, _) = p.PoseOf(board.Id)!.Value;   // (the board's own middle, not its weight's: its header stands at one end)
            Assert.True(p.BreakApart(body, new Vec3(at + place.X - body.Position.X, 0, 0), Vec3.UnitX), "it does not break there");
            Run(p, sim, 0.05);
            double one1 = Led(circuit, board, "D1"), two1 = Led(circuit, board, "D2");
            var opened = p.Scene.PendingEvents.Where(e => e.Code == EventCodes.BoardNetsOpened).ToList();
            _out.WriteLine($"broken at {at * 1000:F1} mm: {one1:F3} and {two1:F3} mA; {string.Join("; ", opened.Select(e => e.Message))}");
            Assert.Equal(at is 0 or -0.0335 ? 2 : 1, p.BoardPartsOn(board.Id)!.Values.Distinct().Count());
            Assert.InRange(one1 / one, left ? 0.95 : -0.001, left ? 1.1 : 0.001);
            Assert.InRange(two1 / two, right ? 0.95 : -0.001, right ? 1.1 : 0.001);
            Assert.Equal(left && right ? 0 : 1, opened.Count);
        }

        /// <summary>The piece that came off breaks again, between its resistor and its LED: one more net opens, and the first half still runs.</summary>
        [Fact]
        public void APieceOfABoardBreaksAgain()
        {
            var (p, sim, circuit, board) = Scene();
            Run(p, sim, 0.02);
            var body = p.Scene.Bodies.First(b => ReferenceEquals(b.Tag, board));
            Assert.True(p.BreakApart(body, Vec3.Zero, Vec3.UnitX));
            Run(p, sim, 0.02);
            int nodes = circuit.Compiled.Circuit.NodeCount;
            var right = p.BoardPartsOn(board.Id)!["D2"];
            Assert.NotSame(p.BoardPartsOn(board.Id)!["D1"], right);
            Assert.True(p.BreakApart(right, Vec3.Zero, Vec3.UnitY));
            Run(p, sim, 0.02);
            var on = p.BoardPartsOn(board.Id)!;
            string last = p.Scene.PendingEvents.Last(e => e.Code == EventCodes.BoardNetsOpened).Message;
            _out.WriteLine($"{last}; {circuit.Compiled.Circuit.NodeCount - nodes} more nodes, D1 {Led(circuit, board, "D1"):F2} mA");
            Assert.Equal(3, on.Values.Distinct().Count());
            Assert.NotSame(on["R2"], on["D2"]);
            Assert.EndsWith("LA1", last);
            Assert.Equal(1, circuit.Compiled.Circuit.NodeCount - nodes);
            Assert.InRange(Led(circuit, board, "D1"), 12, 18);
        }

        /// <summary>
        /// A board held by its left edge, its right one pushed down harder and harder, parts at b·h²·σ/6 of moment as an FR-4 bar of its
        /// width and thickness does; it was a 12 mm thick block as far as its strength went, and never broke.
        /// </summary>
        [Fact]
        public void AHeldBoardBreaksAtItsLaminatesMoment()
        {
            var w = new WorldDocument();
            w.Environment.Gravity = 0;
            w.Environment.Fracture = true;
            w.Sdk.Aero.Drag = false;
            var block = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = -0.065, Z = 0.975 }, "ÇELİK");
            block.IsStatic = true;
            var board = w.AddBoard(w.AddDesign(TwoLeds()), new WorldPose { Z = 1 });
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = board.Id, ObjectB = block.Id, AnchorX = -0.04, AnchorZ = 1 });
            double ultimate = RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For("FR4").Ultimate;
            const double l = 0.08, b = 0.03, h = 0.0016;
            double expected = b * h * h * ultimate / 6 / (0.96 * l);
            w.Loads = new List<TimedLoad>
            {
                new TimedLoad { Id = "L1", Target = board.Id, Kind = TimedLoadKind.Force, Z = -2 * expected, Start = 0, Duration = 4, Rise = 4, At = new[] { l / 2, 0, h } }
            };
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Lib).GeometryOf, null);
            double force = 0;
            while (p.Breaks.Count == 0 && p.Scene.Time < 3.9)
            {
                force = p.TimedLoadNow("L1") is { } now ? -now.Force.Z : 0;
                p.Advance(p.Step, null);
            }

            Assert.True(p.Breaks.Count > 0, "it did not break");
            _out.WriteLine($"broke at {force:F1} N of {expected:F1}, {p.Breaks[0].Point.X * 1000 + 40:F1} mm from its held edge");
            ValidationRecord.Row("fracture.board", expected, force, "N", 1, 2);
            Assert.InRange(force / expected, 0.95, 1.05);
            Assert.InRange(p.Breaks[0].Point.X + 0.04, 0, 0.1 * l);
        }

        /// <summary>
        /// [kirik-itis] A board over two blocks, pushed down in the middle by a force that goes on rising past its break: it parts in
        /// two and the halves go down with what pushes them, at a fall's speed. The bare force took each chip's speed into the
        /// thousands of metres a second and ground the board to dust, 22 pieces in nine milliseconds. A half the floor has stopped
        /// bears the push from there on. Worked up against the floor a pass at a time, the push drove one 15 mm into it, and starts
        /// 10 nm apart ended in two to nine pieces, their fastest at 1 to 12 m/s.
        /// </summary>
        [Fact]
        public void WhatBrokeABoardFollowsItDownAndDoesNotGrindIt()
        {
            foreach (int start in new[] { 0, 1, 2, 3 })
            {
                var w = new WorldDocument();
                w.Environment.Fracture = true;
                var board = w.AddBoard(w.AddDesign(TwoLeds()), new WorldPose { Z = 0.04 + start * 1e-8 });
                foreach (int side in new[] { -1, 1 }) w.AddBody("box", 0.02, 0.05, 0.04, new WorldPose { X = side * 0.035 }, "ÇELİK").IsStatic = true;
                w.Loads = new List<TimedLoad>
                {
                    new TimedLoad { Id = "L1", Target = board.Id, Kind = TimedLoadKind.Force, Z = -800, Start = 0.2, Duration = 0.4, Rise = 0.4, At = new[] { 0, 0, 0.0016 } }
                };
                var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Lib).GeometryOf, null);
                double fastest = 0, lowest = 1;
                while (p.Scene.Time < 0.9)
                {
                    p.Advance(1e-3, null);
                    foreach (var b in p.Scene.Bodies.Where(b => ReferenceEquals(b.Tag, board)))
                    {
                        fastest = Math.Max(fastest, b.Velocity.Length);
                        lowest = Math.Min(lowest, b.EffectiveShape!.WorldBounds(b.Position, b.Orientation).Min.Z);
                    }
                }

                _out.WriteLine($"{p.PiecesOf(board.Id)?.Count ?? 1} pieces, broke at {p.Breaks[0].Time:F3} s, {fastest:F2} m/s at most, {-lowest * 1000:F2} mm into the floor");
                Assert.InRange(p.PiecesOf(board.Id)!.Count, 2, 4);
                Assert.InRange(fastest, 0.1, 5);
                Assert.True(lowest > -1e-3, $"it was pushed {-lowest * 1000:F1} mm into the floor");
                Assert.All(p.PiecesOf(board.Id)!, x => Assert.True(x.Body.Position.Z < 0.03, "it stayed up"));
            }
        }
    }
}
