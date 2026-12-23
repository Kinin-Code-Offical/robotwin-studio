using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Models3D;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [govde-uretici] A part's body, its shaft and its plugs come from the model it is drawn with, whatever its parameters. A run
    /// without a window had them from numbers written down once: a lead-acid battery had the size and the 23 g of one AA cell.
    /// </summary>
    public sealed class ModelBodyTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public ModelBodyTests(ITestOutputHelper output)
        {
            _out = output;
        }

        private static WorldObject Part(string part, string? preset = null, params (string Key, string Value)[] own)
        {
            var o = new WorldObject { Id = "P", Kind = WorldObjectKind.Component, PartId = part, PresetId = preset };
            foreach (var (key, value) in own) o.Parameters[key] = value;
            return o;
        }

        private static WorldBodyGeometry Of(WorldObject o) => new ApproximateGeometry(new WorldDocument(), Lib).GeometryOf(o);

        /// <summary>Every part and preset, and every part the built-in worlds place with parameters of their own, each once.</summary>
        internal static List<WorldObject> Parts()
        {
            var by = new Dictionary<string, WorldObject>(StringComparer.Ordinal);
            void Take(WorldObject o) => by.TryAdd(KeyOf(o), o);
            foreach (var def in Lib.Parts) Take(Part(def.Id));
            foreach (var preset in Lib.Presets) Take(Part(preset.PartId, preset.Id));
            foreach (var name in WorldCatalog.Names)
                foreach (var o in WorldCatalog.Build(name, Lib)?.Objects.Where(o => o.Kind == WorldObjectKind.Component && o.PartId != null) ?? Enumerable.Empty<WorldObject>()) Take(o);
            return by.Values.ToList();
        }

        /// <summary>A part, its preset and its own parameters, for a message.</summary>
        internal static string KeyOf(WorldObject o) => o.PartId + "|" + o.PresetId + string.Concat(o.Parameters.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => "|" + kv.Key + "=" + kv.Value));

        /// <summary>Every part of the library and of the ready worlds has its box, its hull and a place for each pin from its own model.</summary>
        [Fact]
        public void EveryPartHasItsBodyFromItsModel()
        {
            var without = new List<string>();
            int here = 0, pins = 0;
            foreach (var o in Parts())
            {
                if (ReadyParts.Geometry(o) != null || DriveParts.Geometry(o) != null) continue;
                here++;
                var body = ModelBody.Of(o, Lib);
                if (body?.Hull == null) without.Add(KeyOf(o) + " body");
                foreach (var pin in Lib.Find(o.PartId!)?.Pins ?? new List<PinDefinition>())
                {
                    pins++;
                    if (body != null && !body.Pins.ContainsKey(pin.Name)) without.Add(KeyOf(o) + " pin " + pin.Name);
                }
            }

            _out.WriteLine($"{here} parts, {pins} pins; without: {string.Join(", ", without)}");
            Assert.Empty(without);
            Assert.True(here > 350);
        }

        /// <summary>The shafts, horns and faces as measured on the parts (mm): where a wheel goes on, where a sonar looks out.</summary>
        [Theory]
        [InlineData("dc-motor", "motor-tt", "shaft", -22.7, 18.3, 11.2, 0, 1, 0)]
        [InlineData("dc-motor", "motor-n20", "shaft", -24, 0, 5, -1, 0, 0)]
        [InlineData("dc-motor", "motor-25ga370", "shaft", -49.2, 0, 12.5, -1, 0, 0)]
        [InlineData("dc-motor", "motor-130", "shaft", -22.75, 0, 7.5, -1, 0, 0)]
        [InlineData("dc-motor", "motor-8520", "shaft", 0, 0, 25.5, 0, 0, 1)]
        [InlineData("dc-motor", "motor-2212-1000kv", "shaft", 0, 0, 40, 0, 0, 1)]
        [InlineData("servo", "servo-sg90", "horn", -5.3, 0, 32.58, 0, 0, 1)]
        [InlineData("servo", "servo-mg996r", "horn", -10.35, 0, 45.5, 0, 0, 1)]
        [InlineData("potentiometer", "", "knob", 2.5, 4.4, 21.5, 0, 0, 1)]
        [InlineData("potentiometer", "trimpot-10k", "screw", -0.51, 0, 10.6, 0, 0, 1)]
        [InlineData("sensor-module", "joystick-axis", "stick", 17, -2.54, 13.1, 0, 1, 0)]
        public void AnOutputTurnsWhereItsModelHasIt(string part, string preset, string name, double x, double y, double z, double ax, double ay, double az)
        {
            var g = Of(Part(part, preset.Length > 0 ? preset : null));
            Assert.Equal(name, g.PortName);
            Assert.True((g.PortPivot * 1e3 - new Vec3(x, y, z)).Length < 0.02, $"{g.PortPivot * 1e3}");
            Assert.True((g.PortAxis - new Vec3(ax, ay, az)).Length < 1e-9, $"{g.PortAxis}");
        }

        [Fact]
        public void ASonarLooksAwayFromItsPins()
        {
            var g = Of(Part("hc-sr04", "hc-sr04"));
            Assert.True((g.SensorOrigin!.Value * 1e3 - new Vec3(-14.9, -3.81, 10.15)).Length < 0.02, $"{g.SensorOrigin * 1e3}");
            Assert.True((g.SensorAxis - new Vec3(-1, 0, 0)).Length < 1e-9);
            Assert.Null(Of(Part("resistor")).SensorOrigin);
        }

        /// <summary>Another choice in a part's inspector is another body and another weight (mm, g).</summary>
        [Theory]
        [InlineData("battery", null, "chemistry", "LeadAcid", 151, 65, 89, 2200, 2600)]
        [InlineData("battery", null, "chemistry", "LiFePO4", 69.7, 32, 32, 140, 160)]
        [InlineData("battery", null, "chemistry", "LithiumCoin", 20, 20, 3.2, 2.8, 3.2)]
        [InlineData("battery", null, "cells", "2", 57.5, 32, 15.5, 50, 60)]
        [InlineData("battery", "bat-2s-lipo", "capacity", "4.4", 132.3, 42.8, 20.4, 190, 210)]
        [InlineData("lcd-i2c", null, "rows", "4", 97, 40, 25.6, 60, 90)]
        [InlineData("fan", null, "body", "12025", 120, 120, 25, 120, 140)]
        [InlineData("bare-wire", null, "length", "0.2", 216, 8, 7.4, 50, 60)]
        [InlineData("led-strip", null, "sections", "6", 300, 10, 0.3, 5.9, 6.1)]
        [InlineData("resistor", null, "power", "0.5", 7.96, 3.2, 6.45, 0.4, 0.5)]
        public void APartsBodyFollowsItsParameters(string part, string? preset, string key, string value, double x, double y, double z, double least, double most)
        {
            var g = Of(Part(part, preset, (key, value)));
            var size = (g.Max - g.Min) * 1e3;
            _out.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0} mm, {1:0.##} g, {2}", size, g.MassKg * 1e3, g.Shape));
            Assert.True(Math.Abs(size.X - x) < 0.3 && Math.Abs(size.Y - y) < 0.3 && Math.Abs(size.Z - z) < 0.3, $"{size}");
            Assert.InRange(g.MassKg * 1e3, least, most);
            Assert.True(g.Shape.StartsWith("cylinder", StringComparison.Ordinal) || g.Hull is { Count: >= 4 }, g.Shape);
        }

        /// <summary>
        /// The makers' and sellers' weights (g). A Ø25 mm gear motor, an N20 and an FA-130 were all 30 g: a rover on four of the
        /// first was a quarter of a kilogram too light.
        /// </summary>
        [Theory]
        [InlineData("dc-motor", "motor-25ga370", 85, 100)]
        [InlineData("dc-motor", "motor-jga25-12v", 85, 100)]
        [InlineData("dc-motor", "motor-n20", 9, 12)]
        [InlineData("dc-motor", "motor-130", 16, 19)]
        [InlineData("dc-motor", "motor-tt", 27, 33)]
        [InlineData("dc-motor", "motor-8520", 4.5, 5.5)]
        [InlineData("dc-motor", "motor-0720", 2.5, 3.2)]
        [InlineData("servo", "servo-sg90", 8.5, 9.5)]
        [InlineData("servo", "servo-mg90s", 13, 14)]
        [InlineData("servo", "servo-mg996r", 54, 57)]
        [InlineData("servo", "servo-ds3218", 58, 62)]
        public void AMotorWeighsWhatItsKindWeighs(string part, string preset, double least, double most) =>
            Assert.InRange(Of(Part(part, preset)).MassKg * 1e3, least, most);

        /// <summary>The boards' weights (g): each but an Uno's size weighed an Uno's 25 g, a small drone's flight controller too.</summary>
        [Theory]
        [InlineData("flight-controller", 2.5, 4)]
        [InlineData("arduino-uno", 23, 27)]
        [InlineData("arduino-nano", 6, 8)]
        [InlineData("esp32-devkitc", 9, 11)]
        [InlineData("rpi-pico", 2.8, 3.2)]
        [InlineData("stm32-bluepill", 6, 9)]
        [InlineData("stm32-nucleo-f401re", 44, 48)]
        public void ABoardWeighsWhatItWeighs(string part, double least, double most) => Assert.InRange(Of(Part(part)).MassKg * 1e3, least, most);

        /// <summary>
        /// [tek-kutle] A vehicle put together from its circuit weighs its parts as a world does. It had a rule of its own: a servo,
        /// a relay and a resistor weighed nothing there, a lidar 3 g and a pack of four AA cells 192 g.
        /// </summary>
        [Fact]
        public void AVehiclesPartsWeighAsInAWorld()
        {
            var sch = new Schematic();
            double Vehicle(string preset, params (string Key, string Value)[] own)
            {
                var part = sch.AddPart(Lib, preset, new GridPoint(0, 0));
                foreach (var (key, value) in own) part.Parameters[key] = value;
                return AssemblyDocument.PartMass(part, Lib) * 1e3;
            }

            foreach (var preset in Lib.Presets)
            {
                double vehicle = Vehicle(preset.Id), world = Of(Part(preset.PartId, preset.Id)).MassKg * 1e3;
                if (vehicle > 0) Assert.Equal(world, vehicle, 9);
                else Assert.True(Lib.Find(preset.PartId)!.Pins.Count == 0 || Lib.Find(preset.PartId)!.Symbol is SymbolKind.Ground or SymbolKind.PowerRail or SymbolKind.VoltageSource or SymbolKind.CurrentSource or SymbolKind.SignalSource
                    or SymbolKind.BenchSupply or SymbolKind.Ammeter or SymbolKind.Voltmeter or SymbolKind.Multimeter || preset.PartId is "line-fault" or "loose-contact", preset.Id);
            }

            Assert.InRange(Vehicle("servo-sg90"), 8.5, 9.5);
            Assert.InRange(Vehicle("bat-4nimh"), 100, 125);
            Assert.InRange(Vehicle("bat-2s-lipo", ("capacity", "4.4")), 190, 210);
            Assert.InRange(new[] { "line-follower", "obstacle-avoider", "quadcopter" }.Select(n => Total(n)).Min(), 25, 60);

            double Total(string name)
            {
                var s = name switch { "line-follower" => VehicleTemplates.LineFollower(Lib), "obstacle-avoider" => VehicleTemplates.ObstacleAvoider(Lib), _ => VehicleTemplates.MicroQuadcopter(Lib) };
                double g = s.Parts.Sum(p => AssemblyDocument.PartMass(p, Lib)) * 1e3;
                _out.WriteLine(FormattableString.Invariant($"{name}: its parts {g:0.0} g"));
                return g;
            }
        }

        /// <summary>
        /// A model's sines end in another last bit on another processor: a corner half way between two places of the grid went to
        /// either, and the same world had another body on Linux. Every corner lies on the grid, and one half way always goes outward.
        /// </summary>
        [Fact]
        public void EveryCornerLiesOnTheGrid()
        {
            foreach (var o in Parts())
            {
                if (ModelBody.Of(o, Lib)?.Hull is not { } hull) continue;
                foreach (var p in hull)
                    foreach (double v in new[] { p.X, p.Y, p.Z }) Assert.Equal(Math.Round(v / 1e-4) * 1e-4, v);
            }

            var cylinder = ModelBody.Of(Part("resistor"), Lib)!;   // 2.85 mm up, half way
            Assert.Equal(2.9, cylinder.Hull!.Max(p => p.Z) * 1e3, 9);
        }

        /// <summary>A body is its model's to the grid: a corner limit made a Ø25 mm gear motor a millimetre thicker and 6 % larger.</summary>
        [Fact]
        public void ARoundMotorIsAsThickAsItsModel()
        {
            foreach (var preset in new[] { "motor-jga25-12v", "motor-25ga370" })
            {
                var o = Part("dc-motor", preset);
                var body = ModelBody.Of(o, Lib)!;
                var def = Lib.Find("dc-motor")!;
                var model = PartModels.Of(def, Lib.ResolveParameters(def, Lib.FindPreset(preset), null));
                var hull = ConvexHull.Compute(body.Hull!);
                var shell = model.Body!.Positions.Select(p => new Vec3(p.X, p.Y, p.Z) * 1e-3).ToList();
                double outside = shell.Max(hull.SignedDistance), over = body.Hull!.Max(p => p.Y) - body.Max.Y;
                _out.WriteLine(FormattableString.Invariant($"{preset}: {body.Hull!.Count} corners, the model {outside * 1e3:0.000} mm out of its body, the body {over * 1e3:0.000} mm wider"));
                Assert.InRange(outside, -1e-3, 1.5e-4);
                Assert.InRange(over, -1.5e-4, 1.5e-4);
            }
        }
    }
}
