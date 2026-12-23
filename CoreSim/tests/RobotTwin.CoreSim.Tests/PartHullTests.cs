using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    /// [govde-zarf] A run without the app's window gives its parts and boards the bodies the app gives them: the hull of a
    /// part's model, not the box around it, and a board's outline with what stands on it. The same world run both ways parted
    /// by up to 30 mm in its first second.
    /// </summary>
    public sealed class PartHullTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public PartHullTests(ITestOutputHelper output)
        {
            _out = output;
        }

        private static WorldObject Part(string part, string? preset = null) => new WorldObject { Id = "P", Kind = WorldObjectKind.Component, PartId = part, PresetId = preset };

        private static WorldBodyGeometry Of(WorldObject o) => new ApproximateGeometry(new WorldDocument(), Lib).GeometryOf(o);

        /// <summary>Coin cells, coils and round gear motors stay round; every other part the app has a hull for has it here.</summary>
        [Fact]
        public void EveryPartHasItsModelsHull()
        {
            var boxes = new List<string>();
            int hulls = 0;
            foreach (var o in ModelBodyTests.Parts())
            {
                if ((Models3D.ModelBody.Of(o, Lib)?.Hull ?? HullTable.Find(o)) == null || ReadyParts.Geometry(o) != null || DriveParts.Geometry(o) != null) continue;
                var g = Of(o);
                if (g.Shape == "hull") hulls++;
                else if (!g.Shape.StartsWith("cylinder", StringComparison.Ordinal) && CellGeometry.For(o) == null) boxes.Add($"{PinTable.KeyOf(o)} {g.Shape} {g.Min * 1e3} {g.Max * 1e3}");
            }

            _out.WriteLine($"{hulls} hulls; {string.Join("; ", boxes)}");
            Assert.Empty(boxes);
            Assert.True(hulls > 200);
        }

        /// <summary>
        /// A round part's hull has more corners than touch things: a 6 × 20 mm cartridge heater's surface was 230 mm² of its 433
        /// where its heat goes out and where a break cuts it.
        /// </summary>
        [Fact]
        public void EveryHullHasItsWholeSurface()
        {
            int round = 0;
            foreach (var o in ModelBodyTests.Parts())
            {
                if (Of(o).Hull is not { Count: >= 4 } hull) continue;
                var whole = MassProperties.FromMesh(ConvexHull.Compute(hull).ToMesh(), 1000);
                var body = WorldPhysics.HullBody("P", hull, 0.01, "ABS")!;
                if (body.EffectiveShape.Vertices.Count < hull.Count) round++;
                var own = WorldPhysics.MeshOf(body.EffectiveShape)!;
                Assert.InRange(own.SurfaceArea() / whole.SurfaceArea, 0.999, 1.001);
                Assert.InRange(MassProperties.FromMesh(own, 1000).Volume / whole.Volume, 0.999, 1.001);
            }

            _out.WriteLine(round + " hulls with more corners than touch");
            Assert.True(round > 50);
        }

        /// <summary>
        /// [uc-izgara] The same pin worked out two ways differs in its last bit: a drone's wires lying in the middle fell to either side by it.
        /// </summary>
        [Fact]
        public void AWireLiesTheSameWhateverItsPinsLastBit()
        {
            List<Vec3> Lying(double off)
            {
                var w = WorldExamples.MiniDrone(PartLibrary.Default);
                var g = new ApproximateGeometry(w, PartLibrary.Default) { Pins = true };
                var p = WorldPhysics.Build(w, g.GeometryOf, null);
                var by = new Vec3(off, -off, off);
                p.AttachCables(w, c => g.PinsOf(c) is { } q ? new CablePins(q.A + by, q.B + by) : (CablePins?)null);
                return w.Cables.SelectMany(c => p.RopeOf(c.Id)!.Points).ToList();
            }

            var one = Lying(0);
            Assert.True(one.Count > 60);
            Assert.Equal(one, Lying(7e-18));
            Assert.Equal(one, Lying(-7e-18));
        }

        /// <summary>A gear motor's can is narrower than its gearbox: its weight lies on the gearbox's side of the box around both.</summary>
        [Fact]
        public void AGearMotorsWeightLiesTowardsItsGearbox()
        {
            var o = Part("dc-motor", "motor-tt");
            var g = Of(o);
            Assert.Equal("hull", g.Shape);
            var solid = MassProperties.FromMesh(ConvexHull.Compute(g.Hull!).ToMesh(), 1000);
            var box = g.Max - g.Min;
            _out.WriteLine($"box {box * 1e3} mm, centre {(g.Min + g.Max) * 500} mm; hull centre {solid.CenterOfMass * 1e3} mm, volume {solid.Volume / (box.X * box.Y * box.Z):P1} of the box");
            Assert.InRange(solid.Volume / (box.X * box.Y * box.Z), 0.5, 0.95);
            Assert.True((solid.CenterOfMass - (g.Min + g.Max) * 0.5).Length > 1e-3);
        }

        /// <summary>A part its parameters made another size than the model the table has keeps its box.</summary>
        [Fact]
        public void ABodyOfAnotherSizeKeepsItsBox()
        {
            var o = Part("stepper");
            Assert.Equal("hull", Of(o).Shape);
            var g = new WorldBodyGeometry { Min = new Vec3(-0.05, -0.05, 0), Max = new Vec3(0.05, 0.05, 0.05) };
            Assert.Equal("box", HullTable.Shape(o, g).Shape);
        }

        /// <summary>A leaded part stands on its leads, and its heat leaves through its package alone.</summary>
        [Fact]
        public void ALeadedPartsHeatGoesByItsPackage()
        {
            var g = Of(Part("resistor", "res-10R-2W"));
            Assert.True(g.HeatSize is not null);
            var package = g.HeatSize!.Value;
            Assert.InRange(package.X * package.Y * package.Z * 1e9, 0.99 * 15 * 5 * 5, 1.01 * 15 * 5 * 5);
            Assert.InRange(g.Max.Z - g.Min.Z - package.Z, 0.0025, 0.0033);   // its leads' ends below the board they are soldered in
        }

        private static (WorldDocument World, WorldObject Board, Schematic Design, BoardDocument Layout) Terminal(int rotation)
        {
            var design = new Schematic();
            design.AddPart(Lib, "terminal-2", new GridPoint(0, 0));
            var layout = BoardDocument.Synchronize(design, Lib);
            layout.Width = 60;
            layout.Height = 40;
            layout.CornerRadius = 6;
            layout.Components[0].X = 50;
            layout.Components[0].Y = 20;
            layout.Components[0].Rotation = rotation;
            design.Board = layout;
            var world = new WorldDocument();
            return (world, world.AddBoard(world.AddDesign(new ProjectPackage { Schematic = design }), new WorldPose()), design, layout);
        }

        /// <summary>A board with one terminal block at its right end: thin where nothing stands, round at its corners, its weight low.</summary>
        [Fact]
        public void ABoardIsItsOutlineAndWhatStandsOnIt()
        {
            var (world, board, _, layout) = Terminal(0);
            var g = new ApproximateGeometry(world, Lib).GeometryOf(board);
            Assert.Equal("hull", g.Shape);
            var hull = MassProperties.FromMesh(ConvexHull.Compute(g.Hull!).ToMesh(), 1000);
            double height = PinPlaces.BoardHeight(layout) * 1e-3;
            _out.WriteLine($"{g.Hull!.Count} points; {hull.Volume * 1e9:F0} mm³ of the box's {60 * 40 * height * 1e3:F0}; centre {hull.CenterOfMass * 1e3} mm");
            Assert.Equal(0.0, g.Hull!.Min(p => p.Z), 9);
            Assert.Equal(height, g.Hull!.Max(p => p.Z), 3);
            Assert.All(g.Hull!.Where(p => p.X < 0.005), p => Assert.True(p.Z < 0.0017));
            Assert.DoesNotContain(g.Hull!, p => Math.Abs(p.X) > 0.0295 && Math.Abs(p.Y) > 0.0195);   // its corners are cut round
            Assert.True(hull.Volume < 0.6 * 60 * 40 * height * 1e-6);
            Assert.True(hull.CenterOfMass.Z < 0.45 * height && hull.CenterOfMass.X > 0.002);
        }

        /// <summary>A terminal block takes its wires at its side: they stood 12 mm over it, 4 mm in, as a jumper on a header's pins.</summary>
        [Theory]
        [InlineData(0)]
        [InlineData(90)]
        [InlineData(180)]
        [InlineData(270)]
        public void ATerminalBlockTakesItsWiresAtItsSide(int rotation)
        {
            var (world, board, design, layout) = Terminal(rotation);
            var on = layout.Components[0];
            var pad = FootprintLibrary.Get(on.FootprintId)!.FindPad("1")!;
            var (x, y) = on.ToBoard(pad.X, pad.Y);
            var over = new Vec3(x - 30, 20 - y, 0) * 1e-3;
            var place = new ApproximateGeometry(world, Lib).PinPlace(board, on.RefDes + ".1");
            _out.WriteLine($"pad {over * 1e3} mm, plug {place * 1e3} mm");
            Assert.Equal(0.0057, place.Z, 6);
            Assert.Equal(0.0044, new Vec3(place.X - over.X, place.Y - over.Y, 0).Length, 6);
            // the same side of it the wires leave its footprint by, turned with it
            var (sx, sy) = on.ToBoard(pad.X, pad.Y + 4.4);
            Assert.InRange((new Vec3(sx - 30, 20 - sy, 5.7) * 1e-3 - place).Length, 0, 1e-6);
        }

        /// <summary>A world's baked bodies come back as they went: their hulls and what their heat goes by too.</summary>
        [Fact]
        public void BakedBodiesComeBackAsTheyWent()
        {
            var world = WorldCatalog.Build("ps5-car", Lib)!;
            var own = new ApproximateGeometry(world, Lib) { Pins = true };
            var baked = BakedGeometry.Parse(BakedGeometry.Export(world, own), new ApproximateGeometry(new WorldDocument(), Lib));
            Assert.Contains(world.Objects, o => own.GeometryOf(o).Shape == "hull");
            foreach (var o in world.Objects)
            {
                var a = own.GeometryOf(o);
                var b = baked.GeometryOf(o);
                Assert.Equal((a.Shape, a.MassKg, a.SpecificHeat, a.HeatSize, a.Assumed, a.Weighed), (b.Shape, b.MassKg, b.SpecificHeat, b.HeatSize, b.Assumed, b.Weighed));
                Assert.Equal(a.Hull ?? new List<Vec3>(), b.Hull ?? new List<Vec3>());
            }

            foreach (var c in world.Cables) Assert.Equal(own.PinsOf(c), baked.PinsOf(c));
        }

        /// <summary>
        /// [bayat-govde] A file of baked bodies kept a pack's body when its capacity had been changed, and a board's when a part
        /// on it had been moved, and said nothing of it. What has another body now gets the core's, its wires with it, and the
        /// run names it; a resistor's value and a place in the world change no body.
        /// </summary>
        [Fact]
        public void WhatWasEditedSinceTheBodiesWereBakedGetsItsNewBody()
        {
            var (world, board, _, layout) = Terminal(0);
            var pack = world.AddComponent(Lib, "bat-2s-lipo", new WorldPose { X = 0.3 });
            pack.Name = "the pack";
            var resistor = world.AddComponent(Lib, "resistor", new WorldPose { X = 0.5 });
            var toBoard = world.Connect(new CableEnd { ObjectId = pack.Id, Pin = "+" }, new CableEnd { ObjectId = board.Id, Pin = layout.Components[0].RefDes + ".1" }, 20);
            var toResistor = world.Connect(new CableEnd { ObjectId = resistor.Id, Pin = "A" }, new CableEnd { ObjectId = board.Id, Pin = layout.Components[0].RefDes + ".2" }, 20);
            string json = BakedGeometry.Export(world, new ApproximateGeometry(world, Lib) { Pins = true });

            // the app's own bodies and plugs, a tenth of a millimetre off the core's: whose are used shows
            var root = System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject();
            foreach (var body in root["objects"]!.AsObject()) body.Value!["mass"] = (double)body.Value!["mass"]! * 1.001;
            foreach (var cable in root["pins"]!.AsObject())
                foreach (string end in new[] { "a", "b" }) cable.Value![end]![2] = (double)cable.Value![end]![2]! + 1e-4;
            json = root.ToJsonString();

            BakedGeometry Loaded() => BakedGeometry.Parse(json, new ApproximateGeometry(world, Lib));
            ApproximateGeometry Core() => new ApproximateGeometry(world, Lib) { Pins = true };
            bool FromFile(WorldObject o) => Math.Abs(Loaded().GeometryOf(o).MassKg / Core().GeometryOf(o).MassKg - 1.001) < 1e-9;
            double Off(WorldCable c, bool a) => a ? (Loaded().PinsOf(c)!.Value.A - Core().PinsOf(c)!.Value.A).Length : (Loaded().PinsOf(c)!.Value.B - Core().PinsOf(c)!.Value.B).Length;
            RunnerEvent? Told()
            {
                using var r = new WorldRunner(world, new RunnerOptions { Firmware = false }, Loaded());
                return r.DrainEvents().SingleOrDefault(e => e.Source == "geometry");
            }

            Assert.All(new[] { board, pack, resistor }, o => Assert.True(FromFile(o)));
            Assert.Null(Told());

            resistor.Parameters["resistance"] = "4700";
            resistor.Pose.X = 0.6;
            Assert.True(FromFile(resistor));
            Assert.Equal(1e-4, Off(toResistor, true), 8);
            Assert.Null(Told());

            double before = Core().GeometryOf(pack).MassKg;
            pack.Parameters["capacity"] = "0.8";
            Assert.True(Core().GeometryOf(pack).MassKg < 0.6 * before);
            Assert.False(FromFile(pack));
            Assert.True(FromFile(board));
            Assert.Equal(0, Off(toBoard, true), 8);      // its own end moved with it
            Assert.Equal(1e-4, Off(toBoard, false), 8);  // the board's has not
            var told = Told()!;
            _out.WriteLine(told.English + "\n" + told.Message);
            Assert.EndsWith("body: the pack", told.English);
            Assert.EndsWith("çalışan: the pack", told.Message);

            world.FindDesign(board.DesignId)!.Package.Schematic.Board!.Components[0].X = 20;
            Assert.False(FromFile(board));
            Assert.Equal(0, Off(toResistor, false), 8);
            Assert.Equal(Core().CableLength(toBoard), Loaded().CableLength(toBoard), 8);
        }
    }
}
