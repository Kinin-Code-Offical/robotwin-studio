using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Models3D;
using RobotTwin.CoreSim.Models3D.Shapes;
using RobotTwin.CoreSim.Pcb;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [bas-isik] The parts' own models in a picture made without a window: what is printed on them, the trees a ray goes through, a
    /// board with its parts and its lit LEDs, the cables between them.
    /// </summary>
    public class PartPictureTests
    {
        private readonly ITestOutputHelper _out;

        public PartPictureTests(ITestOutputHelper output) => _out = output;

        private static WorldRunner Run(WorldDocument w, double seconds = 0)
        {
            var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            for (double t = 0; t < seconds - 1e-9; t += 0.01) r.Step(0.01);
            return r;
        }

        [Fact]
        public void WhatIsPaintedCoversAsMuchAsItsShape()
        {
            var on = new PicturePainter.Canvas(200, 100, metal: true);
            var red = Color.FromRgb(255, 0, 0);
            on.Fill(new[] { new[] { new Point(10.25, 10.5), new Point(60.75, 10.5), new Point(60.75, 40.25), new Point(10.25, 40.25) } }, red);   // 50.5 × 29.75
            on.Disc(150, 50, 20, red, 1);
            on.Fill(new[] { Square(100, 80, 12), Square(100, 80, 6) }, red, evenOdd: true);   // a square with a square hole
            var picture = on.Done();
            double left = 0, right = 0, ring = 0;
            for (int y = 0; y < 100; y++)
                for (int x = 0; x < 200; x++)
                {
                    double a = picture.Pixels[4 * (y * 200 + x) + 3] / 255.0;
                    if (x < 70 && y < 50) left += a;
                    else if (x > 125) right += a;
                    else ring += a;
                }

            _out.WriteLine($"rectangle {left:F1} of {50.5 * 29.75:F1}, disc {right:F1} of {Math.PI * 400:F1}, ring {ring:F1} of {576 - 144}");
            Assert.Equal(50.5 * 29.75, left, 0.01 * 50.5 * 29.75);
            Assert.Equal(Math.PI * 400, right, 0.01 * Math.PI * 400);
            Assert.Equal(576 - 144, ring, 0.01 * 432);
            Assert.True(picture.At(0.75, 0.5, 1).Metal > 0.99, "the disc is bare metal");
            Assert.True(picture.At(0.15, 0.25, 1).Metal < 0.01, "the rectangle is paint");
            // seen from far away, a picture is the mean of what is on it
            Assert.Equal((left + right + ring) / 20000, picture.At(0.5, 0.5, 400).A, 0.01);

            static Point[] Square(double x, double y, double half) =>
                new[] { new Point(x - half, y - half), new Point(x + half, y - half), new Point(x + half, y + half), new Point(x - half, y + half) };
        }

        /// <summary>Every letter printed on a part has its strokes: one without them was left out of a label.</summary>
        [Fact]
        public void EveryLetterPrintedOnAPartIsDrawn()
        {
            var library = PartLibrary.Default;
            var unknown = new SortedDictionary<char, string>();
            int texts = 0;
            void Look(PartModel m, string of)
            {
                foreach (var picture in m.Faces.Select(f => f.Material.Picture).Append(m.BodyPicture))
                    foreach (var mark in picture?.Marks ?? (IReadOnlyList<PictureMark>)Array.Empty<PictureMark>())
                    {
                        if (mark.Text == null) continue;
                        texts++;
                        foreach (char c in mark.Text.Text)
                            if (!StrokeFont.Has(c)) unknown[c] = of + ": " + mark.Text.Text;
                    }
            }

            foreach (var def in library.Parts)
            {
                Look(PartModels.Of(def, library.ResolveParameters(def, null, new Dictionary<string, string>())), def.Id);
                foreach (var preset in library.Presets.Where(x => x.PartId == def.Id)) Look(PartModels.Of(def, library.ResolveParameters(def, preset, new Dictionary<string, string>())), preset.Id);
            }

            foreach (string id in new[] { MotionParts.A4988Id, MotionParts.Drv8825Id, MotionParts.Tmc2209Id }) Look(WorldModels.DriverCarrier(id), id);
            _out.WriteLine(texts + " texts");
            Assert.True(texts > 300, texts + " texts");
            Assert.True(unknown.Count == 0, string.Join("; ", unknown.Select(u => $"'{u.Key}' U+{(int)u.Key:X4} in {u.Value}")));
            Assert.Equal(Strokes("µ"), Strokes("μ"));
            Assert.NotEqual(0, Strokes("µ"));

            static int Strokes(string s)
            {
                int n = 0;
                StrokeFont.Draw((_, _, _, _, _) => n++, s, 0, 0, 1, 0.1);
                return n;
            }
        }

        /// <summary>The finer tree finds what the plain one does, over a mesh of big and small triangles.</summary>
        [Fact]
        public void TheFinerTreeFindsTheSameTriangles()
        {
            var random = new Random(7);
            double R(double a) => (2 * random.NextDouble() - 1) * a;
            var mesh = new MeshModel();
            for (int i = 0; i < 3000; i++)
            {
                double size = i % 100 == 0 ? 1 : 0.02;
                var at = new Vec3(R(1), R(1), R(0.3));
                int first = mesh.Vertices.Count;
                for (int k = 0; k < 3; k++) mesh.Vertices.Add(at + new Vec3(R(size), R(size), R(size)));
                mesh.AddTriangle(first, first + 1, first + 2);
            }

            var plain = new MeshBvh(mesh);
            var fine = new MeshBvh(mesh, fine: true);
            int met = 0;
            for (int i = 0; i < 20000; i++)
            {
                var from = new Vec3(R(2), R(2), R(2));
                var dir = (new Vec3(R(1), R(1), R(0.3)) - from).Normalized();   // (through a place among them)
                bool a = plain.Raycast(from, dir, 10, out var ha), b = fine.Raycast(from, dir, 10, out var hb);
                Assert.Equal(a, b);
                if (!a) continue;
                met++;
                Assert.Equal(ha.Distance, hb.Distance, 12);
            }

            Assert.InRange(met, 5000, 19000);
        }

        /// <summary>The tree of a picture's surfaces gives the first of them, as asking every one does.</summary>
        [Fact]
        public void TheFirstSurfaceOfManyIsTheNearest()
        {
            var random = new Random(3);
            double R(double a) => (2 * random.NextDouble() - 1) * a;
            var cube = new MeshBvh(VisualMeshes.Boxes(new List<(Vec3, Quat, Vec3)> { (Vec3.Zero, Quat.Identity, new Vec3(0.1, 0.06, 0.04)) }));
            var many = Enumerable.Range(0, 150).Select(i => new VisualSurface("o" + i, "o" + i, "body", (1, 1, 1), cube, new Vec3(R(1), R(1), R(1)), Quat.FromAxisAngle(new Vec3(R(1), R(1), 1).Normalized(), R(3)))).ToList();
            var tree = new SurfaceTree(many);
            int met = 0;
            for (int i = 0; i < 5000; i++)
            {
                var from = new Vec3(R(1.5), R(1.5), R(1.5));
                var dir = (new Vec3(R(0.8), R(0.8), R(0.8)) - from).Normalized();
                VisualSurface? nearest = null;
                double reach = 5;
                foreach (var s in many)
                    if (s.Raycast(from, dir, reach, out var h) && h.Distance < reach) (nearest, reach) = (s, h.Distance);
                var found = tree.First(from, dir, 5, null, out var hit);
                Assert.Same(nearest, found);
                if (found == null) continue;
                met++;
                Assert.Equal(reach, hit.Distance, 12);
            }

            Assert.True(met > 500, met + " rays met one");
        }

        /// <summary>A board's surface is its own: laminate, the parts on it with their leads, and it stands where the board does.</summary>
        [Fact]
        public void ABoardIsDrawnWithItsParts()
        {
            using var r = Run(WorldExamples.TwoBoards(PartLibrary.Default));
            Assert.DoesNotContain(r.VisualSurfaces(), s => s.Look != null);   // (a plain picture stays what it was)
            foreach (var o in r.World.Objects)
            {
                var board = Assert.Single(r.VisualSurfaces(true), s => s.Key == o.Id);
                var size = board.Bounds.Size;
                var body = r.Geometry.GeometryOf(o);
                double tall = body.Max.Z - body.Min.Z;
                _out.WriteLine($"{o.Name}: {board.Look!.Bvh.TriangleCount} triangles, {size.X * 1000:F1} × {size.Y * 1000:F1} × {size.Z * 1000:F1} mm, its box {tall * 1000:F1} mm high");
                Assert.InRange(size.X, 0.98 * (body.Max.X - body.Min.X), 1.3 * (body.Max.X - body.Min.X));   // (a battery's wires reach out past the edge)
                Assert.InRange(board.Look.Materials.Count(m => m.Picture != null), 2, 200);   // its two printed faces at least
                Assert.InRange(board.Look.Bvh.TriangleCount, 1000, 200000);
            }
        }

        /// <summary>
        /// A lit LED shines at its own lens: the whole board it is on glowed with it, and so did its neighbour that is off.
        /// </summary>
        [Fact]
        public void OnlyTheLitLensShines()
        {
            var w = WorldExamples.TwoBoards(PartLibrary.Default);
            var led = w.Objects.First(o => o.Name.Contains("LED"));
            var design = w.FindDesign(led.DesignId)!.Package.Schematic;
            // the two LEDs' own lamps, as the run lights them: one with its switch closed
            foreach (var o in w.Objects)
                foreach (var part in w.FindDesign(o.DesignId)!.Package.Schematic.Parts)
                    if (PartLibrary.Default.Find(part.PartId) is { } def && def.Parameters.Any(p => p.Key == "closed")) part.Parameters["closed"] = "1";
            using var r = Run(w, 0.05);
            var lights = r.Sensing!.LightsNow().Where(l => l.ObjectId == led.Id && l.Emitter.Flux > 0).ToList();
            Assert.NotEmpty(lights);
            Assert.All(lights, l => Assert.NotNull(design.FindPart(l.Part)));

            var surfaces = r.VisualSurfaces(true).ToList();
            var look = new RealLook(r, surfaces, _ => true, null, new Vec3(0.2, 0.3, 1).Normalized(), 50, 1e-4, 1);
            var board = PinPlaces.BoardOf(design, PartLibrary.Default)!;
            var pose = r.Physics.PoseOf(led.Id)!.Value;
            double Over(double x, double y)   // the light straight up from a place on the board (mm, the board's own)
            {
                var at = pose.Position + pose.Orientation.Rotate(new Vec3(x - board.Width / 2, board.Height / 2 - y, 0) * 1e-3);
                return look.Light(4, 4, (u, v) => (new Vec3(at.X + (u - 1.5) * 1e-4, at.Y + (v - 1.5) * 1e-4, 0.2), -Vec3.UnitZ, 1, 0), true).Average(c => Math.Max(c.R, Math.Max(c.G, c.B)));
            }

            foreach (var l in lights)
            {
                var comp = board.Components.First(c => c.RefDes == l.Part);
                double lens = Over(comp.X, comp.Y);
                _out.WriteLine($"{l.Part}: its lens {lens:F2}");
                Assert.True(lens > 0.8, "a lit lens is drawn as bright as its colour goes");
            }

            double bare = Over(3, 3);
            _out.WriteLine($"the board by its corner {bare:F2}");
            Assert.InRange(bare, 0.01, 0.5);
        }

        /// <summary>A board's LED lights a light sensor held over it, by its beam and the inverse square: it lit nothing but its own picture.</summary>
        [Fact]
        public void ABoardsLedLightsALightSensor()
        {
            double Lux(bool on, out double beam)
            {
                var library = PartLibrary.Default;
                var w = WorldExamples.TwoBoards(library);
                w.RoomLight = 0;
                foreach (var part in w.Objects.SelectMany(o => w.FindDesign(o.DesignId)!.Package.Schematic.Parts))
                    if (library.Find(part.PartId) is { } def && def.Parameters.Any(p => p.Key == "closed")) part.Parameters["closed"] = on ? "1" : "0";
                var led = w.Objects.First(o => o.Name.Contains("LED"));
                var board = PinPlaces.BoardOf(w.FindDesign(led.DesignId)!.Package.Schematic, library)!;
                var at = board.Components.First(c => c.RefDes == "D1");
                foreach (var o in w.Objects) o.IsStatic = true;
                var ldr = w.AddComponent(library, "ldr", new WorldPose { X = led.Pose.X + (at.X - board.Width / 2) * 1e-3, Y = led.Pose.Y + (board.Height / 2 - at.Y) * 1e-3, Z = led.Pose.Z + 0.07, Roll = 180 });
                ldr.IsStatic = true;
                using var r = Run(w, 0.3);
                beam = 0;
                var face = r.Physics.PoseOf(ldr.Id)!.Value.Position - new Vec3(0, 0, r.Geometry.GeometryOf(ldr).Max.Z);
                foreach (var l in r.Sensing!.LightsNow().Where(l => l.ObjectId == led.Id))
                {
                    var to = face - l.Position;
                    beam += l.Emitter.Flux * l.Emitter.IntensityPerLumen(to.Normalized().Dot(l.Axis)) * to.Normalized().Z / to.Dot(to);
                }

                return r.Circuit.Compiled.DevicesOf(r.Circuit.ComponentRef(ldr.Id)!).OfType<RobotTwin.CoreSim.Analog.Devices.Photoresistor>().Single().Lux;
            }

            double dark = Lux(false, out _), lit = Lux(true, out double beam);
            _out.WriteLine($"off {dark:F2} lx, on {lit:F0} lx, its beams alone {beam:F0} lx");
            Assert.True(dark < 0.01 * lit, "a dark room");
            Assert.InRange(lit, 0.8 * beam, 1.5 * beam);   // (and what the board sends back)
        }

        /// <summary>A header's plugs sit on its pins, where the part's model has them, in a run with no window too.</summary>
        [Fact]
        public void APlugSitsOnItsPin()
        {
            var w = WorldExamples.TwoBoards(PartLibrary.Default);
            using var r = Run(w);
            foreach (var o in w.Objects)
            {
                var design = w.FindDesign(o.DesignId)!.Package.Schematic;
                var board = PinPlaces.BoardOf(design, PartLibrary.Default)!;
                var header = board.Components.First(c => c.RefDes == "J1");
                var part = design.FindPart("J1")!;
                var model = PartModels.OnBoard(FootprintLibrary.Get(header.FootprintId)!, PartLibrary.Default.Find(part.PartId), design.ResolveParameters(PartLibrary.Default, part), header.Value, "J1");
                double top = model.Faces.SelectMany(f => f.Mesh.Positions).Max(p => p.Z) + PinPlaces.BoardThickness;
                var pins = PinPlaces.OfBoard(w, o, PartLibrary.Default);
                _out.WriteLine($"{o.Name}: J1.1 at {pins["J1.1"].Z * 1000:F2} mm, the header's top {top:F2} mm");
                Assert.InRange(pins["J1.1"].Z * 1000, top - 6, top + 0.5);
            }

            // each cable drawn from pin to pin
            var drawn = r.VisualSurfaces(true).Where(s => s.Look != null && w.Cables.Any(c => c.Id == s.Key)).ToList();
            Assert.Equal(w.Cables.Count, drawn.Count);
            foreach (var c in drawn)
            {
                var cable = w.Cables.First(x => x.Id == c.Key);
                foreach (var end in new[] { cable.A, cable.B })
                {
                    var o = w.Find(end.ObjectId)!;
                    var pose = r.Physics.PoseOf(o.Id)!.Value;
                    var pin = pose.Position + pose.Orientation.Rotate(PinPlaces.OfBoard(w, o, PartLibrary.Default)[end.Pin]);
                    var box = c.Bounds;
                    Assert.True(pin.X > box.Min.X - 1e-3 && pin.X < box.Max.X + 1e-3 && pin.Y > box.Min.Y - 1e-3 && pin.Y < box.Max.Y + 1e-3 && pin.Z > box.Min.Z - 1e-3 && pin.Z < box.Max.Z + 1e-3, $"{cable.Name} does not reach {end}");
                }
            }
        }

        /// <summary>A wire laid over a wooden board lies on it: hung between its pins it went through the wood.</summary>
        [Fact]
        public void AWireLiesOverTheBoardItsPartsStandOn()
        {
            var w = WorldExamples.TrafficLight(PartLibrary.Default);
            using var r = Run(w);
            var wood = w.Objects.First(o => o.Kind == WorldObjectKind.Body);
            var body = r.Geometry.GeometryOf(wood);
            var pose = r.Physics.PoseOf(wood.Id)!.Value;
            int wires = 0, deep = 0;
            foreach (var s in r.VisualSurfaces(true).Where(s => s.Look != null && w.Cables.Any(c => c.Id == s.Key)))
            {
                wires++;
                // how far under the wood's top a wire's surface goes over the wood
                var mesh = s.Look!.Bvh;
                double low = double.PositiveInfinity;
                for (double x = body.Min.X; x < body.Max.X; x += 0.004)
                    for (double y = body.Min.Y; y < body.Max.Y; y += 0.004)
                    {
                        var from = pose.Position + pose.Orientation.Rotate(new Vec3(x, y, body.Min.Z + 1e-4));
                        if (mesh.Raycast(from, pose.Orientation.Rotate(Vec3.UnitZ), 0.3, out var hit)) low = Math.Min(low, hit.Distance + 1e-4 - (body.Max.Z - body.Min.Z));
                    }

                if (low < -0.0025)   // (a plug on a leg that ends at the wood is a 4 mm block round it: 2 mm of it is under)
                {
                    deep++;
                    _out.WriteLine($"{w.Cables.First(c => c.Id == s.Key).Name}: {-low * 1000:F1} mm under the top");
                }
            }

            _out.WriteLine($"{wires} wires, {deep} of them in the wood");
            Assert.Equal(w.Cables.Count, wires);
            Assert.Equal(0, deep);
        }

        /// <summary>A servo's horn turns with its shaft; the rest of it stays as it stands.</summary>
        [Fact]
        public void AServosHornTurnsWithItsShaft()
        {
            var w = WorldExamples.ServoArm(PartLibrary.Default);
            using var r = Run(w);
            var servo = w.Objects.First(o => o.Kind == WorldObjectKind.Component && o.PartId!.Contains("servo"));
            var parts = r.VisualSurfaces(true).Where(s => s.Key == servo.Id).ToList();
            Assert.True(parts.Count >= 2, "its case and its horn");
            double turned = r.Physics.PortAngle(servo.Id);
            var pose = r.Physics.PoseOf(servo.Id)!.Value;
            Assert.Contains(parts, p => (p.Turned(Vec3.UnitX) - pose.Orientation.Rotate(Vec3.UnitX)).Length < 1e-9);
            Assert.Contains(parts, p => (p.Turned(Vec3.UnitX) - pose.Orientation.Rotate(Quat.FromAxisAngle(Vec3.UnitZ, turned).Rotate(Vec3.UnitX))).Length < 1e-6);
        }
    }
}
