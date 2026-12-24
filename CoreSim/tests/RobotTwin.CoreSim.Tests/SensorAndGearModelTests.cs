using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Models3D;
using RobotTwin.CoreSim.Models3D.Shapes;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Radio;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [bas-isik] Sensors, cameras, lidars, game controllers, computers and LED strips by the core's own generator: where a cable goes
    /// on, where the glass is that the simulation looks through, and what their lamps show.
    /// </summary>
    public class SensorAndGearModelTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public SensorAndGearModelTests(ITestOutputHelper output) => _out = output;

        private static readonly string[] Gear =
        {
            SensingParts.Tcrt5000Id, SensingParts.Line5Id, SensingParts.Qtr8aId, SensingParts.Qtr8rcId, SensingParts.CameraId, SensingParts.LidarId, SensingParts.GpsId,
            SensingParts.CompassId, SensingParts.EncoderMotorId, WirelessParts.GamepadId, WirelessParts.UsbHostId, WirelessParts.NetServerId, WirelessParts.RouterId,
            WirelessParts.BeaconId, WirelessParts.IrRemoteId, Firmware.LedStripWiring.PartId
        };

        private static PartModel Model(PartPreset preset, params (string Key, string Value)[] own)
        {
            var def = Lib.Find(preset.PartId)!;
            var given = own.ToDictionary(x => x.Key, x => x.Value);
            return PartModels.Of(def, Lib.ResolveParameters(def, preset, given));
        }

        [Fact]
        public void EveryPinHasItsPlaceAndNothingStandsUnderTheFloor()
        {
            int pins = 0;
            var wrong = new List<string>();
            foreach (var preset in Lib.Presets.Where(p => Gear.Contains(p.PartId)))
            {
                var def = Lib.Find(preset.PartId)!;
                var o = new WorldObject { Id = "P", Kind = WorldObjectKind.Component, PartId = def.Id, PresetId = preset.Id };
                var m = Model(preset);
                Assert.Single(WorldModels.Of(o, Lib));
                var p = Lib.ResolveParameters(def, preset, null);
                foreach (var pin in def.Pins)
                {
                    pins++;
                    Assert.True(m.Anchors.Any(a => string.Equals(a.Pad, def.ResolvePad(pin, p), StringComparison.OrdinalIgnoreCase)), $"{preset.Id}: no place for {pin.Name}");
                }

                if (m.Bounds.Z < -0.02 || m.Bounds.Z > 0.6) wrong.Add($"{preset.Id} stands at {m.Bounds.Z:F3} mm");
                var body = ModelBody.Of(o, Lib);
                Assert.True(def.Pins.Count == 0 || body != null, preset.Id);
                if (m.Solid is { } solid)
                {
                    // the box it gives its body holds the model but for its pins and cable
                    var b = m.Body!.Bounds();
                    if (!(b.X > solid.X - 0.6 && b.Y > solid.Y - 0.6 && b.X + b.SizeX < solid.X + solid.SizeX + 0.6 && b.Y + b.SizeY < solid.Y + solid.SizeY + 0.6)) wrong.Add($"{preset.Id}: {b.X:F1} {b.Y:F1} {b.SizeX:F1} × {b.SizeY:F1} outside {solid.X:F1} {solid.Y:F1} {solid.SizeX:F1} × {solid.SizeY:F1}");
                }
            }

            _out.WriteLine($"{pins} pins");
            Assert.True(wrong.Count == 0, string.Join("\n", wrong));
            Assert.True(pins > 90);
        }

        /// <summary>The front of the lens is where the simulated camera looks from, and a lidar's window is at the height it scans at.</summary>
        [Fact]
        public void TheGlassIsWhereTheSimulationLooksThrough()
        {
            foreach (var preset in Lib.Presets.Where(p => p.PartId == SensingParts.CameraId))
            {
                var p = Lib.ResolveParameters(Lib.Find(preset.PartId)!, preset, null);
                var lens = SensingParts.CameraLens(p["model"]) * 1000;
                double front = double.MinValue;
                foreach (var f in Model(preset).Faces)
                    foreach (var at in f.Mesh.Positions)
                        if (Math.Abs(at.Y - lens.Y) < 3 && Math.Abs(at.Z - lens.Z) < 3) front = Math.Max(front, at.X);
                _out.WriteLine($"{preset.Id}: lens front {front:F2} mm, looks from {lens.X:F2}");
                Assert.InRange(front, lens.X - 1.0, lens.X + 0.3);
            }

            foreach (var preset in Lib.Presets.Where(p => p.PartId == SensingParts.LidarId))
            {
                var m = Model(preset);
                var p = Lib.ResolveParameters(Lib.Find(preset.PartId)!, preset, null);
                var centre = SensingParts.LidarCentre(p["model"]) * 1000;
                Assert.InRange(centre.Z, m.Bounds.Z + 0.3 * m.Bounds.SizeZ, m.Bounds.Z + 0.9 * m.Bounds.SizeZ);
            }
        }

        /// <summary>A strip's LEDs are its lamps, all of them, at its pitch; a metre of it weighs what a metre does.</summary>
        [Theory]
        [InlineData(1)]
        [InlineData(8)]
        [InlineData(60)]
        [InlineData(300)]
        public void AStripHasItsLedsAtItsPitch(int count)
        {
            var preset = Lib.Presets.First(p => p.PartId == Firmware.LedStripWiring.PartId);
            var m = Model(preset, ("count", count.ToString()));
            Assert.Equal(count, m.Lamps.Count);
            var x = m.Lamps.Select(l => l.Mesh.Bounds()).Select(b => b.X + b.SizeX / 2).ToList();
            for (int i = 1; i < count; i++) Assert.Equal(1000.0 / 60, x[i] - x[i - 1], 6);   // sixty to the metre
            var o = new WorldObject { Id = "P", Kind = WorldObjectKind.Component, PartId = preset.PartId, PresetId = preset.Id };
            o.Parameters["count"] = count.ToString();
            double grams = 1000 * new ApproximateGeometry(new WorldDocument(), Lib).GeometryOf(o).MassKg;
            _out.WriteLine($"{count} LEDs: {grams:F1} g");
            if (count == 60) Assert.InRange(grams, 20, 50);   // a metre of bare strip
        }

        [Fact]
        public void AControllersLightBarTellsItsLink()
        {
            var lamps = Model(Lib.Presets.First(p => p.PartId == WirelessParts.GamepadId)).Lamps.Select(l => l.Name).ToList();
            Assert.Equal("bar", Assert.Single(lamps));
            var pad = new GamepadNode("G", "pad", new byte[6], GamepadModel.DualSense);
            var colours = new (byte R, byte G, byte B)[1];
            bool Lit(double t) => PartLamps.Read(WirelessParts.GamepadId, lamps, null, pad, t, colours);
            Assert.True(Lit(0));   // looking for its host: a slow blue blink
            var first = colours[0];
            Assert.True(Lit(0.5));
            Assert.True(first.B > 3 * colours[0].B);
            pad.PairingMode = true;
            Assert.True(Lit(0));
            first = colours[0];
            Assert.True(Lit(0.125));
            Assert.True(first.R > 5 * colours[0].R, "the pairing blink is four times as fast");
            pad.PoweredOn = false;
            Assert.False(Lit(0));
            Assert.Equal(((byte)0, (byte)0, (byte)0), colours[0]);
            Assert.False(PartLamps.Read(WirelessParts.GamepadId, lamps, null, null, 0, colours));   // not in a run
        }

        /// <summary>The strip an Uno lights shows its colours in a picture too: the LEDs it latched, in its own order.</summary>
        [Fact]
        public void ALitStripIsLitInThePicture()
        {
            var w = new WorldDocument();
            var uno = w.AddComponent(Lib, "arduino-uno", new WorldPose());
            var strip = w.AddComponent(Lib, "ws2812-strip", new WorldPose { X = 0.1 });
            strip.Parameters["count"] = "3";
            void Wire(string a, string b) => w.Connect(new CableEnd { ObjectId = uno.Id, Pin = a }, new CableEnd { ObjectId = strip.Id, Pin = b });
            Wire("5V", "VDD");
            Wire("GND1", "GND");
            Wire("D6", "DIN");
            uno.Firmware = new FirmwareSource { FileName = "neopixel-avr.hex", Hex = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "neopixel-avr.hex")) };
            using var r = new WorldRunner(w, new RunnerOptions());
            Assert.All(r.VisualSurfaces(true).Where(s => s.Key == strip.Id), s => Assert.Null(s.Lamps));
            r.Step(0.1);
            var lit = r.VisualSurfaces(true).Single(s => s.Key == strip.Id && s.Lamps != null).Lamps!;
            _out.WriteLine(string.Join(" ", lit));
            Assert.Equal(3, lit.Count);
            static byte Seen(int v) => (byte)Math.Round(255 * Math.Sqrt(v / 255.0));
            Assert.Equal((Seen(20), Seen(10), Seen(30)), lit[0]);
            Assert.Equal(((byte)0, Seen(128), (byte)0), lit[1]);
            Assert.Equal(((byte)0, (byte)0, Seen(7)), lit[2]);
        }

        /// <summary>A plain wheel body is a tyre on a hub in a picture, exactly as large as the body the physics rolls.</summary>
        [Theory]
        [InlineData(0.065, 0.026)]
        [InlineData(0.2, 0.05)]
        [InlineData(0.02, 0.004)]
        public void AWheelIsAsLargeAsItsBody(double diameter, double width)
        {
            var w = new WorldDocument();
            var o = new WorldObject { Id = "W", Name = "W", Kind = WorldObjectKind.Body, Shape = "wheel", SizeX = diameter, SizeY = width, SizeZ = width, Material = "KAUÇUK" };
            w.Objects.Add(o);
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            Assert.Contains(r.VisualSurfaces(true), s => s.Key == "W" && s.Look != null);
            var b = WorldModels.PlainWheel(diameter * 1000, width * 1000, 0x242426).Bounds;
            Assert.Equal(diameter * 1000, b.SizeX, 0.2);
            Assert.Equal(diameter * 1000, b.SizeZ, 0.2);
            Assert.Equal(width * 1000, b.SizeY, 6);
        }

        /// <summary>The blended surface against shapes with a closed form: its area, what it encloses, and which way it faces.</summary>
        [Fact]
        public void ABlendedSurfaceIsTheShapeItsDistanceSays()
        {
            (double Area, double Volume) Of(Func<Point3D, double> f, Rect3D box, double cell)
            {
                var m = new MeshBuilder(new Frame());
                Blend.Skin(m, f, box, cell);
                double area = 0, volume = 0;
                var edges = new Dictionary<(int, int), int>();
                for (int i = 0; i < m.Indices.Count; i += 3)
                {
                    int a = m.Indices[i], b = m.Indices[i + 1], c = m.Indices[i + 2];
                    Point3D p = m.Positions[a], q = m.Positions[b], s = m.Positions[c];
                    var n = Vector3D.CrossProduct(q - p, s - p);
                    area += n.Length / 2;
                    volume += Vector3D.DotProduct(new Vector3D(p.X, p.Y, p.Z), n) / 6;
                    foreach (var (u, v) in new[] { (a, b), (b, c), (c, a) })
                    {
                        edges[(u, v)] = edges.TryGetValue((u, v), out int k) ? k + 1 : 1;
                    }
                }

                Assert.All(edges, e => Assert.True(e.Value == 1 && edges.ContainsKey((e.Key.Item2, e.Key.Item1)), "the surface is closed and faces one way"));
                return (area, volume);
            }

            var o = new Point3D(0, 0, 0);
            var ball = Of(p => (p - o).Length - 10, new Rect3D(-10, -10, -10, 20, 20, 20), 1);
            Assert.Equal(4 * Math.PI * 100, ball.Area, 0.01 * 4 * Math.PI * 100);
            Assert.Equal(4000 * Math.PI / 3, ball.Volume, 0.01 * 4000 * Math.PI / 3);
            var rod = Of(p => Blend.Rod(p, new Point3D(-15, 0, 0), new Point3D(15, 0, 0), 5, 5), new Rect3D(-20, -5, -5, 40, 10, 10), 0.7);
            Assert.Equal(Math.PI * 25 * 30 + 500 * Math.PI / 3, rod.Volume, 0.015 * (Math.PI * 25 * 30 + 500 * Math.PI / 3));
            // two balls joined hold more than the two apart by the fillet alone, and one cut by a plane holds less
            var cut = Of(p => Blend.Cut((p - o).Length - 10, p.Z, 0.01), new Rect3D(-10, -10, -10, 20, 20, 11), 0.7);
            Assert.Equal(2000 * Math.PI / 3, cut.Volume, 0.02 * 2000 * Math.PI / 3);
            double Two(double k) => Of(p => Blend.Join((p - new Point3D(-8, 0, 0)).Length - 10, (p - new Point3D(8, 0, 0)).Length - 10, k), new Rect3D(-18, -11, -11, 36, 22, 22), 0.7).Volume;
            double sharp = Two(0.01), lens = 2 * Math.PI * 2 * 2 * (30 - 2) / 3;   // (each ball's cap over the plane between them is 2 deep)
            Assert.Equal(8000 * Math.PI / 3 - lens, sharp, 0.015 * 8000 * Math.PI / 3);
            Assert.InRange(Two(6) / sharp, 1.005, 1.1);
        }
    }
}
