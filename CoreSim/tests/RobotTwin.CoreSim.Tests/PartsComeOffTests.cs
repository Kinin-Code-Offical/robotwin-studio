using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Automation;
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
    /// [parca-kopma] An electronic part comes off its board where its solder or its leads can carry no more, by the strengths such joints
    /// were measured at; its circuit goes on without it, and neither mass, momentum nor energy is lost on the way.
    /// </summary>
    public class PartsComeOffTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public PartsComeOffTests(ITestOutputHelper output) => _out = output;

        private static PartMount Mount(string footprint, double mass = 1e-3, int turned = 0, CopperLayer side = CopperLayer.Top)
        {
            var board = new BoardDocument { Width = 100, Height = 100 };
            return PartMount.Of(board, new BoardComponent { RefDes = "X1", FootprintId = footprint, X = 50, Y = 50, Rotation = turned, Side = side }, mass)!;
        }

        /// <summary>
        /// A chip resistor pushed along the board across its two pads, 5 mil above it as the shear tester's tool stood, comes off at what
        /// such joints were measured at (SAC305; here on the usual land patterns, IPC-7351 nominal): the mean force of 0402 to 1206.
        /// </summary>
        [Theory]
        [InlineData("0402", 0.51, 0.54, 0.64, 1.0, 0.5, 0.35, 14.8)]
        [InlineData("0603", 0.825, 0.80, 0.95, 1.6, 0.8, 0.45, 32.2)]
        [InlineData("0805", 0.9125, 1.025, 1.40, 2.0, 1.25, 0.50, 54.6)]
        [InlineData("1206", 1.4625, 1.125, 1.75, 3.2, 1.6, 0.55, 86.4)]
        public void AChipResistorShearsOffAsMeasured(string size, double at, double width, double height, double length, double wide, double tall, double measured)
        {
            var fp = new Footprint { Id = "SINAMA-" + size, Height = tall };
            foreach (int side in new[] { -1, 1 }) fp.Pads.Add(new Pad { Name = side < 0 ? "1" : "2", X = side * at, Width = width, Height = height, Shape = PadShape.Rect });
            foreach (int side in new[] { -1, 1 }) fp.FabLines.Add(new Segment2(-length / 2, side * wide / 2, length / 2, side * wide / 2));
            FootprintLibrary.Register(fp);
            var m = Mount(fp.Id);
            var push = Vec3.UnitY;
            double off = 1 / m.Used(push, (Vec3.UnitZ * 0.127e-3).Cross(push));
            _out.WriteLine($"{size}: {off:F1} N, measured {measured} N; its pads alone {m.Shear:F1} N");
            ValidationRecord.Row("board.chip-shear-" + size, measured, off, "N", 15, 1);
            Assert.InRange(off / measured, 0.85, 1.15);
        }

        /// <summary>A part on two leads by hand: pulled straight off, tipped over its edge across its leads and along them, pushed along the board and twisted on it.</summary>
        [Fact]
        public void APartOnTwoLeadsComesOffAsByHand()
        {
            var m = Mount("LED-5MM");
            Assert.Equal(2, m.Joints.Count);
            var (a, b) = (m.Joints[0], m.Joints[1]);
            double pitch = Math.Abs(a.At.X - b.At.X), d = a.Reach, lead = Math.PI * d * d / 4 * 250e6, solder = 34.7 + 27e3 * 1.6e-3, one = Math.Min(lead, solder);
            _out.WriteLine($"leads {d * 1000:F2} mm thick, {pitch * 1000:F2} mm apart: {one:F1} N each (copper {lead:F1}, solder {solder:F1})");
            Assert.Equal(one, a.Pull, 9);
            Assert.Equal(1, m.Used(new Vec3(0, 0, 2 * one), Vec3.Zero), 9);
            Assert.Equal(0, m.Used(new Vec3(0, 0, -1000), Vec3.Zero), 9);   // pressed onto the board it holds

            // tipped along the row: over its body's edge (or the far lead), the near one twice as far
            double edge = Math.Max((m.High.X - m.Low.X) / 2, Math.Max(a.At.X, b.At.X) - m.Foot.X), mid = m.Foot.X;
            double along = one * Math.Max(edge - (a.At.X - mid), d / 4) + one * Math.Max(edge - (b.At.X - mid), d / 4);
            Assert.Equal(1, m.Used(Vec3.Zero, new Vec3(0, along, 0)), 9);
            double across = 2 * one * (m.High.Y - m.Low.Y) / 2;
            Assert.Equal(1, m.Used(Vec3.Zero, new Vec3(across, 0, 0)), 9);
            double shear = Math.Min(lead * 0.6, solder);
            Assert.Equal(1, m.Used(new Vec3(2 * shear, 0, 0), Vec3.Zero), 9);
            Assert.Equal(1, m.Used(Vec3.Zero, new Vec3(0, 0, shear * pitch)), 9);

            // turned on the board, or under it, it holds as much
            foreach (var (turn, side) in new[] { (90, CopperLayer.Top), (270, CopperLayer.Top), (0, CopperLayer.Bottom), (90, CopperLayer.Bottom) })
            {
                var t = Mount("LED-5MM", turned: turn, side: side);
                Assert.Equal(m.Pull, t.Pull, 9);
                Assert.Equal(1, t.Used(new Vec3(0, 0, side == CopperLayer.Top ? 2 * one : -2 * one), Vec3.Zero), 9);
                Assert.Equal(1, t.Used(Vec3.Zero, turn % 180 == 0 ? new Vec3(0, along, 0) : new Vec3(along, 0, 0)), 9);
            }
        }

        /// <summary>A gull-wing lead on a 0.7 × 1.4 mm pad: such leads were pulled off at 10 to 35 N (nickel-palladium-gold finish, as soldered and aged).</summary>
        [Fact]
        public void ALeadOnAPadHoldsWhatSuchLeadsWerePulledOffAt()
        {
            var fp = new Footprint { Id = "SINAMA-BACAK", Height = 1.6 };
            fp.FabLines.Add(new Segment2(-2.5, -1.95, 2.5, 1.95));
            for (int k = 0; k < 8; k++) fp.Pads.Add(new Pad { Name = (k + 1).ToString(), X = (k % 4 - 1.5) * 1.27, Y = k < 4 ? -2.7 : 2.7, Width = 0.7, Height = 1.4, Shape = PadShape.Rect });
            FootprintLibrary.Register(fp);
            var m = Mount(fp.Id);
            Assert.Equal(8, m.Joints.Count);
            Assert.All(m.Joints, j => Assert.InRange(j.Pull, 10, 35));
            Assert.Equal(8 * m.Joints[0].Pull, 1 / m.Used(Vec3.UnitZ, Vec3.Zero), 9);
        }

        // ---------------------------------------------------------------- on a board in the world

        /// <summary>An 80 × 30 mm board: a supply header, two LEDs with their resistors one at each end, and a relay in the middle that no net reaches.</summary>
        private static ProjectPackage Relayed(bool relay)
        {
            var s = new Schematic { Title = "Röleli" };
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

            if (relay) s.AddPart(Lib, "relay", new GridPoint(60, 0));
            var board = s.Board = BoardDocument.Synchronize(s, Lib);
            (board.Width, board.Height) = (80, 30);
            foreach (var (part, x, y) in new[] { ("J1", 6.0, 15.0), ("R1", 16.0, 6.0), ("D1", 16.0, 22.0), ("R2", 66.0, 6.0), ("D2", 66.0, 22.0) })
            {
                var c = board.Components.First(q => q.RefDes == part);
                (c.X, c.Y) = (x, y);
            }

            foreach (var c in board.Components.Where(c => c.FootprintId.StartsWith("RELAY"))) (c.X, c.Y) = (40, 15);
            board.Tracks.Clear();
            board.Vias.Clear();
            foreach (var net in board.Pads().GroupBy(p => p.Net).Where(g => g.Key.Length > 0))
            {
                var pads = net.OrderBy(p => p.X).ToList();
                for (int i = 1; i < pads.Count; i++)
                    board.Tracks.Add(new Track { Net = net.Key, Layer = net.Key == "GND" ? CopperLayer.Bottom : CopperLayer.Top, X1 = pads[i - 1].X, Y1 = pads[i - 1].Y, X2 = pads[i].X, Y2 = pads[i].Y });
            }

            return new ProjectPackage { Schematic = s };
        }

        private static WorldDocument Space(double gravity = 0)
        {
            var w = new WorldDocument();
            w.Environment.Gravity = gravity;
            w.Environment.AmbientC = 25;
            w.Environment.Fracture = true;
            w.Sdk.Aero.Drag = false;
            return w;
        }

        private static WorldPhysics Built(WorldDocument w, WorldCircuit? circuit = null)
        {
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Lib).GeometryOf, circuit);
            p.Scene.AirDensity = 0;
            foreach (var b in p.Scene.Bodies) b.LinearDrag = b.AngularDrag = 0;
            return p;
        }

        private static double Led(WorldCircuit c, WorldObject board, string part) => c.DevicesOf(board.Id, part).OfType<Led>().Single().Current * 1000;

        /// <summary>
        /// A board held by its edge, one of its LEDs pulled straight up harder and harder: it comes off at what its two leads hold, goes dark
        /// and flies with what pulls it; the other stays lit, the board is lighter by it and stays whole.
        /// </summary>
        [Fact]
        public void AnLedPulledOffGoesDarkAndTheOtherStaysLit()
        {
            var w = Space();
            var block = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = 0.065, Z = 0.975 }, "ÇELİK");
            block.IsStatic = true;
            var board = w.AddBoard(w.AddDesign(Relayed(false)), new WorldPose { Z = 1 });
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = board.Id, ObjectB = block.Id, AnchorX = 0.04, AnchorZ = 1 });
            var battery = w.AddComponent(Lib, "bat-9v", new WorldPose { X = -0.5, Z = 1 });
            w.Connect(new CableEnd { ObjectId = battery.Id, Pin = "+" }, new CableEnd { ObjectId = board.Id, Pin = "J1.1" });
            w.Connect(new CableEnd { ObjectId = battery.Id, Pin = "-" }, new CableEnd { ObjectId = board.Id, Pin = "J1.2" });
            var mount = PartMount.Of(w.FindDesign(board.DesignId)!.Package.Schematic.Board!, w.FindDesign(board.DesignId)!.Package.Schematic.Board!.Components.First(c => c.RefDes == "D2"), 3.5e-4)!;
            w.Loads = new List<TimedLoad>
            {
                new TimedLoad { Id = "L1", Target = board.Id, Kind = TimedLoadKind.Force, Z = 2 * mount.Pull, Start = 0.05, Duration = 0.4, Rise = 0.4, At = new[] { mount.Middle.X, mount.Middle.Y, mount.High.Z } }
            };
            var circuit = WorldCompiler.Compile(w, Lib, _ => 0.6);
            var p = Built(w, circuit);
            var sim = new AnalogSimulator(circuit.Compiled.Circuit);
            sim.Initialize(InitialState.OperatingPoint);
            void Step()
            {
                sim.Step(1e-3);
                p.Advance(1e-3, sim);
            }

            while (p.Scene.Time < 0.04) Step();
            var body = p.Scene.Bodies.First(b => ReferenceEquals(b.Tag, board));
            double one = Led(circuit, board, "D1"), two = Led(circuit, board, "D2"), mass = body.Mass, force = 0;
            Assert.InRange(one, 12, 18);
            Assert.InRange(two, 12, 18);
            while (p.Breaks.Count == 0 && p.Scene.Time < 0.45)
            {
                force = p.TimedLoadNow("L1") is { } now ? now.Force.Z : 0;
                Step();
            }

            Assert.True(p.Breaks.Count == 1, $"{p.Breaks.Count} breaks");
            var on = p.BoardPartsOn(board.Id)!;
            var led = on["D2"];
            _out.WriteLine($"D2 came off at {force:F1} N of {mount.Pull:F1}; {p.Scene.PendingEvents.Last(e => e.Code == EventCodes.PartCameOff).Message}");
            ValidationRecord.Row("board.lead-pull", mount.Pull, force, "N", 2, 1);
            Assert.InRange(force / mount.Pull, 0.98, 1.03);
            Assert.Equal("D2", p.Breaks[0].Part);
            Assert.False(p.Breaks[0].Knock);
            Assert.Equal(mass, body.Mass + led.Mass, 12);
            Assert.InRange(led.Mass, 3e-4, 4e-4);
            Assert.All(on.Where(kv => kv.Key != "D2"), kv => Assert.Same(body, kv.Value));
            for (int i = 0; i < 20; i++) Step();
            _out.WriteLine($"after it: D1 {Led(circuit, board, "D1"):F2} mA of {one:F2}, D2 {Led(circuit, board, "D2"):F4} of {two:F2}; the LED goes at {led.Velocity.Z:F1} m/s");
            Assert.InRange(Led(circuit, board, "D1") / one, 0.98, 1.1);
            Assert.InRange(Led(circuit, board, "D2"), -0.001, 0.001);
            Assert.InRange(led.Velocity.Z, 0.15, 0.25);   // what pulls it goes after it as it would fall ([kirik-itis]): 9.81 × 20 ms
            Assert.Equal(2, p.PiecesOf(board.Id)!.Count);
            Assert.DoesNotContain(p.Scene.PendingEvents, e => e.Code == EventCodes.BoardNetsOpened || e.Code == EventCodes.PartBroken);
        }

        /// <summary>
        /// The supply's header pulled off its board: both LEDs go dark, and the cables stay in the header, which is all they hold. With
        /// fracture off the same pull takes nothing off.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AHeaderPulledOffTakesItsCables(bool fracture)
        {
            var w = Space();
            w.Environment.Fracture = fracture;
            var block = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = -0.065, Z = 0.975 }, "ÇELİK");
            block.IsStatic = true;
            var board = w.AddBoard(w.AddDesign(Relayed(false)), new WorldPose { Z = 1 });
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = board.Id, ObjectB = block.Id, AnchorX = -0.04, AnchorZ = 1 });
            var battery = w.AddComponent(Lib, "bat-9v", new WorldPose { X = -0.2, Z = 1 });
            w.Connect(new CableEnd { ObjectId = battery.Id, Pin = "+" }, new CableEnd { ObjectId = board.Id, Pin = "J1.1" });
            w.Connect(new CableEnd { ObjectId = battery.Id, Pin = "-" }, new CableEnd { ObjectId = board.Id, Pin = "J1.2" });
            var plan = w.FindDesign(board.DesignId)!.Package.Schematic.Board!;
            var mount = PartMount.Of(plan, plan.Components.First(c => c.RefDes == "J1"), 2.2e-4)!;
            w.Loads = new List<TimedLoad>
            {
                new TimedLoad { Id = "L1", Target = board.Id, Kind = TimedLoadKind.Force, Z = 1.5 * mount.Pull, Start = 0.02, Duration = 0.2, Rise = 0.1, At = new[] { mount.Middle.X, mount.Middle.Y, mount.High.Z } }
            };
            var circuit = WorldCompiler.Compile(w, Lib, _ => 0.6);
            var p = Built(w, circuit);
            p.AttachCables(w, c => new CablePins(new Vec3(0, 0, 0.02), new Vec3(mount.Middle.X, mount.Middle.Y, mount.High.Z)), 50);
            var sim = new AnalogSimulator(circuit.Compiled.Circuit);
            sim.Initialize(InitialState.OperatingPoint);
            var body = p.Scene.Bodies.First(b => ReferenceEquals(b.Tag, board));
            while (p.Scene.Time < 0.15)
            {
                sim.Step(1e-3);
                p.Advance(1e-3, sim);
            }

            string off = string.Join(", ", p.Breaks.Select(b => b.Part));
            _out.WriteLine($"fracture {fracture}: off {(off.Length == 0 ? "nothing" : off)}; D1 {Led(circuit, board, "D1"):F3} mA, D2 {Led(circuit, board, "D2"):F3} mA");
            if (!fracture)
            {
                Assert.Empty(p.Breaks);
                Assert.InRange(Led(circuit, board, "D1"), 12, 18);
                return;
            }

            Assert.Equal("J1", off);
            Assert.InRange(Led(circuit, board, "D1"), -0.001, 0.001);
            Assert.InRange(Led(circuit, board, "D2"), -0.001, 0.001);
            var header = p.BoardPartsOn(board.Id)!["J1"];
            Assert.NotSame(body, header);
            Assert.Equal(2, p.Ropes.Count());
            Assert.All(p.Ropes, r => Assert.Single(new[] { r.A.Body, r.B.Body }, b => ReferenceEquals(b, header)));
        }

        /// <summary>
        /// Two boards of a circuit nobody has laid out, one thrown at the other: at 5 m/s all stays on, at 25 m/s what stands on leads flies off
        /// and the light resistors stay. A realistic picture shows each part in its own model where it is, and the wires in the header that
        /// came off with them; kept in a file and opened again, each piece still has its parts.
        /// </summary>
        [Theory]
        [InlineData(5.0, "")]
        [InlineData(25.0, "D1 D2 J1 SW1")]
        public void ACircuitWithNoLayoutLosesItsPartsToo(double speed, string gone)
        {
            var w = WorldExamples.TwoBoards(Lib);
            Assert.All(w.Designs, d => Assert.True(d.Package.Schematic.Board is not { Components.Count: > 0 }));
            w.Environment.Fracture = true;
            var boards = w.Objects.Where(o => o.Kind == WorldObjectKind.Board).ToList();
            w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = boards[0].Id, Kind = TimedLoadKind.Velocity, X = speed, Z = 1 } };
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var track = new BreakTrack();
            while (r.Physics!.Scene.Time < 0.35 / speed)
            {
                r.Step(1e-3);
                track.Add(r.Physics.Scene.Time, r.Physics);
            }

            var p = r.Physics;
            string off = string.Join(" ", p.Breaks.Select(b => b.Part).OrderBy(n => n, StringComparer.Ordinal));
            _out.WriteLine($"{speed} m/s: {(off.Length == 0 ? "nothing" : off)} off");
            Assert.Equal(gone, off);
            var drawn = r.VisualSurfaces(true);
            if (gone.Length == 0)
            {
                Assert.All(boards, o => Assert.Single(drawn, s => s.Key == o.Id));
                return;
            }

            foreach (var o in boards)
            {
                // its laminate by itself, and each part's model by itself, where the part's body is
                var pieces = drawn.Where(s => s.Key == o.Id).ToList();
                var on = p.BoardPartsOn(o.Id)!;
                Assert.All(pieces, s => Assert.NotNull(s.Look));
                Assert.Equal(on.Count + 1, pieces.Count);
                Assert.Equal(1, pieces.Count(s => s.Look!.Materials.Count(m => m.Picture != null) >= 2 && s.Bounds.Size.X > 0.05));
                foreach (var part in p.PiecesOf(o.Id)!.Where(x => x.Part != null))
                    Assert.Contains(pieces, s => s.Bounds.Size.Length < 0.05 && (s.Bounds.Center - part.Body.Position).Length < 0.01);
            }

            foreach (var c in w.Cables)
            {
                var wire = Assert.Single(drawn, s => s.Key == c.Id);
                foreach (var end in new[] { c.A, c.B })
                {
                    var o = w.Find(end.ObjectId)!;
                    var (at, turned) = p.PoseOfPart(o.Id, end.Pin.Split('.')[0])!.Value;
                    var pin = at + turned.Rotate(new ApproximateGeometry(w, Lib).PinPlace(o, end.Pin));
                    var to = new Vec3(Math.Clamp(pin.X, wire.Bounds.Min.X, wire.Bounds.Max.X), Math.Clamp(pin.Y, wire.Bounds.Min.Y, wire.Bounds.Max.Y), Math.Clamp(pin.Z, wire.Bounds.Min.Z, wire.Bounds.Max.Z));
                    Assert.InRange((pin - to).Length, 0, 1e-3);
                }

                Assert.InRange(wire.Bounds.Size.X, 0, 0.12);   // (the board its header came off is farther on by now)
            }

            BreakTrack again;
            using (System.IO.MemoryStream stages = new System.IO.MemoryStream(), places = new System.IO.MemoryStream(), carried = new System.IO.MemoryStream())
            {
                track.Write(stages);
                track.WritePlaces(places);
                track.WriteCarried(carried);
                foreach (var s in new[] { stages, places, carried }) s.Position = 0;
                again = BreakTrack.Read(new System.IO.BinaryReader(stages));
                again.ReadPlaces(new System.IO.BinaryReader(places));
                again.ReadCarried(new System.IO.BinaryReader(carried));
            }

            Assert.Equal(track.Stages.SelectMany(s => s.Meshes).Select(m => m.IsPart + ":" + string.Join(" ", m.Carries!)), again.Stages.SelectMany(s => s.Meshes).Select(m => m.IsPart + ":" + string.Join(" ", m.Carries!)));

            // the same picture out of the file
            double end1 = p.Scene.Time;
            r.Replay = new ReplayMoment { Time = end1, Broken = id => again.At(id, end1 + 1e-9) };
            var kept = r.VisualSurfaces(true);
            foreach (var o in boards)
            {
                var (live, back) = (drawn.Where(s => s.Key == o.Id).ToList(), kept.Where(s => s.Key == o.Id).ToList());
                Assert.Equal(live.Count, back.Count);
                for (int i = 0; i < live.Count; i++) Assert.InRange((live[i].Bounds.Center - back[i].Bounds.Center).Length, 0, 1e-5);
            }
        }

        /// <summary>
        /// A board with a relay near its end turned faster and faster about its middle in empty space: the relay flies off at the speed its own
        /// mass pulls its leads out at, as by hand; and the board balances where its laminate and its relay weigh, before and after.
        /// </summary>
        [Fact]
        public void ARelayFliesOffABoardTurnedTooFast()
        {
            var package = OneRelay();
            var plan = package.Schematic.Board!;
            var w = Space();
            var board = w.AddBoard(w.AddDesign(package), new WorldPose { Z = 10 });
            var axle = w.AddBody("cylinder", 0.004, 0.004, 0.01, new WorldPose { Z = 9.98 }, "ÇELİK");
            axle.IsStatic = true;
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Hinge, ObjectA = axle.Id, ObjectB = board.Id, AnchorZ = 10, AxisZ = 1 });
            w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = board.Id, Kind = TimedLoadKind.Spin, Z = 3000, Start = 0, Duration = 3, Rise = 3 } };
            var p = Built(w);
            var body = p.Scene.Bodies.First(b => ReferenceEquals(b.Tag, board));
            double spin = 0, mass = body.Mass, off = body.ModelOffset.X;
            while (p.Breaks.Count == 0 && p.Scene.Time < 3)
            {
                spin = body.AngularVelocity.Z;
                p.Advance(p.Step, null);
            }

            Assert.Single(p.Breaks);
            var relay = p.BoardPartsOn(board.Id)![plan.Components[0].RefDes];
            var mount = PartMount.Of(plan, plan.Components[0], relay.Mass)!;
            double r = mount.Middle.X;
            Assert.Equal(r * relay.Mass / mass, off, 9);
            Assert.InRange(body.ModelOffset.Length, 0, 0.0009);   // what is left is the bare laminate
            var push = Vec3.UnitX;
            double holds = 1 / mount.Used(push, (mount.Middle - mount.Foot).Cross(push)), due = Math.Sqrt(holds / (relay.Mass * r));
            _out.WriteLine($"{relay.Mass * 1000:F1} g at {r * 1000:F1} mm, held by {holds:F1} N along the board: off at {spin:F0} rad/s, due {due:F0}");
            ValidationRecord.Row("board.part-thrown", due, spin, "rad/s", 3, 1);
            Assert.InRange(spin / due, 0.98, 1.03);
        }

        /// <summary>A bare 80 × 30 mm board with a relay near its end.</summary>
        private static ProjectPackage OneRelay()
        {
            var s = new Schematic { Title = "Tek röle" };
            s.AddPart(Lib, "relay", new GridPoint(0, 0));
            var plan = s.Board = BoardDocument.Synchronize(s, Lib);
            (plan.Width, plan.Height) = (80, 30);
            (plan.Components[0].X, plan.Components[0].Y) = (64, 15);
            return new ProjectPackage { Schematic = s };
        }

        /// <summary>
        /// A board held by its edge with a relay near its other end, under a weight that only just breaks it: the relay's own weight at the
        /// relay's own arm bends it, as by hand. With the relay's weight spread over the board it held half as much again.
        /// </summary>
        [Theory]
        [InlineData(0.96, false)]
        [InlineData(1.04, true)]
        public void AHeavyPartsOwnWeightBreaksAHeldBoard(double share, bool breaks)
        {
            const double l = 0.08, b = 0.03, h = 0.0016, relay = 0.010;
            double ultimate = RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For("FR4").Ultimate, held = 0.04 * l;
            var package = OneRelay();
            var plan = package.Schematic.Board!;
            double arm = PartMount.Of(plan, plan.Components[0], relay)!.Middle.X + l / 2 - held, laminate = l * b * h * MaterialDensity.Fr4;
            double weight = share * (b * h * h * ultimate / 6) / (relay * arm + laminate * 0.96 * 0.96 * l / 2);
            var w = Space(weight);
            var block = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = -0.065, Z = 0.975 }, "ÇELİK");
            block.IsStatic = true;
            var board = w.AddBoard(w.AddDesign(package), new WorldPose { Z = 1 });
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = board.Id, ObjectB = block.Id, AnchorX = -0.04, AnchorZ = 1 });
            var p = Built(w);
            while (p.Breaks.Count == 0 && p.Scene.Time < 0.1) p.Advance(p.Step, null);
            _out.WriteLine($"{weight / 9.80665:F0} g on it, {share:P0} of what breaks it: {(p.Breaks.Count > 0 ? $"broke {p.Breaks[0].Point.X * 1000 + 40:F1} mm from its held edge" : "held")}");
            Assert.Equal(breaks, p.Breaks.Any(x => x.Part == null));
            Assert.DoesNotContain(p.Breaks, x => x.Part != null);
        }

        /// <summary>
        /// A board with a relay at its end broken across as it flies and tumbles: the half the relay is on weighs its laminate and the relay,
        /// and the halves together have the board's weight, motion and turning. Without the relay's own weight there they had 5 % more.
        /// </summary>
        [Theory]
        [InlineData(0.0)]
        [InlineData(0.02)]
        [InlineData(-0.025)]
        public void AHalfKeepsThePartsOnIt(double at)
        {
            var w = Space();
            var board = w.AddBoard(w.AddDesign(OneRelay()), new WorldPose { Z = 10 });
            w.Loads = new List<TimedLoad>
            {
                new TimedLoad { Id = "L1", Target = board.Id, Kind = TimedLoadKind.Velocity, X = 3, Y = -2, Start = 0 },
                new TimedLoad { Id = "L2", Target = board.Id, Kind = TimedLoadKind.Spin, X = 20, Y = 35, Z = -15, Start = 0 }
            };
            var p = Built(w);
            while (p.Scene.Time < 0.01) p.Advance(p.Step, null);
            (double M, Vec3 P, Vec3 L, double E) Sum()
            {
                double m = 0;
                Vec3 q = Vec3.Zero, l = Vec3.Zero;
                foreach (var x in p.Scene.Bodies.Where(x => !x.IsStatic)) (m, q, l) = (m + x.Mass, q + x.LinearMomentum, l + (x.Position - new Vec3(0, 0, 10)).Cross(x.LinearMomentum) + x.SpinMomentum);
                return (m, q, l, p.Scene.KineticEnergy());
            }

            var body = p.Scene.Bodies.First(b => ReferenceEquals(b.Tag, board));
            var before = Sum();
            Assert.True(p.BreakApart(body, new Vec3(at, 0, 0.0008) - body.ModelOffset, Vec3.UnitX));
            var after = Sum();
            var halves = p.PiecesOf(board.Id)!;
            Assert.Equal(2, halves.Count);
            var with = p.BoardPartsOn(board.Id)!.Single().Value;
            double laminate = (before.M - 0.010) * (at < 0.032 - 0.0001 ? (0.04 - at) / 0.08 : 0);
            _out.WriteLine($"cut at {at * 1000:F0} mm: {string.Join(" and ", halves.Select(h => $"{h.Body.Mass * 1000:F2} g"))}, the relay's {with.Mass * 1000:F2} g; momentum off {(after.P - before.P).Length / before.P.Length:E1}, turning {(after.L - before.L).Length / before.L.Length:E1}, energy {(after.E - before.E) / before.E:E1}");
            Assert.InRange(with.Mass / (laminate + 0.010), 0.999, 1.001);
            Assert.Equal(before.M, after.M, 12);
            Assert.InRange((after.P - before.P).Length / before.P.Length, 0, 1e-12);
            Assert.InRange((after.L - before.L).Length / before.L.Length, 0, 1e-9);
            Assert.InRange(Math.Abs(after.E - before.E) / before.E, 0, 1e-9);
            // and it lies on what stands on it: its solid is its laminate's and the relay's
            Assert.InRange(with.EffectiveShape!.BoundingRadius, 0.012, 0.06);
            Assert.True(with.Pieces is { Length: >= 2 });
        }

        /// <summary>
        /// In empty space a board flies edge on into a steel block, a relay on it: slowly it all stays, fast the relay goes on without the
        /// board. What the motion loses is what the contacts warm by at every step, and the momentum and the angular momentum are what they were.
        /// </summary>
        [Theory]
        [InlineData(2.0, false)]
        [InlineData(12.0, true)]
        [InlineData(20.0, true)]
        [InlineData(30.0, true)]
        [InlineData(45.0, true)]
        [InlineData(100.0, true)]
        [InlineData(60.0, true)]
        public void ARelayFliesOnWhereItsBoardStops(double speed, bool off)
        {
            var w = Space();
            var block = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = 0.4, Y = 0.002, Z = 9.98 }, "ÇELİK");
            var board = w.AddBoard(w.AddDesign(Relayed(true)), new WorldPose { Z = 10 });
            w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = board.Id, Kind = TimedLoadKind.Velocity, X = speed, Start = 0 } };
            var p = Built(w);
            (Vec3 P, Vec3 L) Sum()
            {
                Vec3 m = Vec3.Zero, l = Vec3.Zero;
                foreach (var x in p.Scene.Bodies.Where(x => !x.IsStatic)) (m, l) = (m + x.LinearMomentum, l + (x.Position - new Vec3(0, 0, 10)).Cross(x.LinearMomentum) + x.SpinMomentum);
                return (m, l);
            }

            while (p.Scene.KineticEnergy() <= 0) p.Advance(p.Step, null);
            var before = Sum();
            double began = p.Scene.KineticEnergy(), worst = 0, most = 0;
            while (p.Scene.Time < 0.35 / speed + 0.04)
            {
                double e0 = p.Scene.KineticEnergy(), q0 = p.Scene.ContactHeatTotal;
                p.Advance(p.Step, null);
                double lost = e0 - p.Scene.KineticEnergy();
                worst = Math.Max(worst, Math.Abs(lost - (p.Scene.ContactHeatTotal - q0)));
                most = Math.Max(most, -lost);
            }

            var after = Sum();
            string relay = w.FindDesign(board.DesignId)!.Package.Schematic.Board!.Components.First(c => c.FootprintId.StartsWith("RELAY")).RefDes;
            _out.WriteLine($"{speed} m/s: {began:F3} J → {p.Scene.KineticEnergy():F3}; {string.Join("; ", p.Scene.PendingEvents.Where(e => e.Code == EventCodes.PartCameOff).Select(e => e.Message))}; books off by {worst / began:E1}, gained {most / began:E1}, momentum {(after.P - before.P).Length / before.P.Length:E1}, {(after.L - before.L).Length:E1}");
            Assert.Equal(off, p.Breaks.Any(b => b.Part == relay));
            Assert.InRange(worst, 0, 1e-8 * began);
            Assert.InRange(most, 0, 1e-9 * began);
            Assert.InRange((after.P - before.P).Length / before.P.Length, 0, 1e-11);
            Assert.InRange((after.L - before.L).Length / (before.P.Length * 0.03), 0, 1e-7);
        }
    }
}
