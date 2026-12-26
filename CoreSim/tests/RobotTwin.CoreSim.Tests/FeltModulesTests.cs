using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [havacilik-i2c] The pressure modules and the high-g accelerometer answer a sketch on the bus: on the bench, on a
    /// vehicle and in a world, with the pressure and the acceleration that are where they are.
    /// </summary>
    public class FeltModulesTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private static readonly string[] Parts = { "ms5611", "ms5837", "adxl375" };
        private readonly ITestOutputHelper _out;

        public FeltModulesTests(ITestOutputHelper output) => _out = output;

        /// <summary>What the sketch prints: Pa and hundredths of a degree of both, and the accelerometer's counts of 49 mg.</summary>
        private sealed record Said(double Air, double AirC, double Deep, double DeepC, double X, double Y, double Z)
        {
            public double G => Math.Sqrt(X * X + Y * Y + Z * Z) * 0.049;
        }

        private static FirmwareSource Program(string? board = null, string sketch = "I2cPressure") => new FirmwareSource
        {
            BoardRefDes = board ?? string.Empty, FileName = sketch + ".ino.hex", Hex = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", sketch + ".ino.hex"))
        };

        private static List<Said> Read(string serial)
        {
            var all = new List<Said>();
            foreach (var line in serial.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("B ", StringComparison.Ordinal)))
            {
                var w = line.Split(' ');
                if (w.Length != 10) continue;
                double At(int i) => double.Parse(w[i], CultureInfo.InvariantCulture);
                all.Add(new Said(At(1), At(2) / 100, At(4), At(5) / 100, At(7), At(8), At(9)));
            }

            return all;
        }

        private string Hear(SimRunner r, double seconds)
        {
            for (double t = 0; t < seconds - 1e-9; t += 0.01) r.Step(0.01);
            string said = string.Concat(r.ReadSerial(null, true).Values);
            _out.WriteLine(string.Join(" | ", said.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(3)));
            return said;
        }

        private static (Schematic, SchematicPart Board) Bench(Schematic sch, SchematicPart board)
        {
            foreach (var (pin, at) in new[] { ("SDA", "A4"), ("SCL", "A5"), ("VCC", "5V"), ("GND", "GND1") }) VehicleTemplates.Tie(sch, Lib, board, at, "BUS_" + pin);
            int i = 0;
            foreach (var part in Parts)
            {
                var m = sch.AddPart(Lib, part, new GridPoint(200, 200 + 40 * i++));
                foreach (var pin in new[] { "SDA", "SCL", "VCC", "GND" }) VehicleTemplates.Tie(sch, Lib, m, pin, "BUS_" + pin);
            }

            return (sch, board);
        }

        private static ProjectPackage Package(Schematic sch, SchematicPart board, string sketch = "I2cPressure")
        {
            var p = new ProjectPackage { Schematic = sch };
            p.Firmware.Add(Program(board.RefDes, sketch));
            return p;
        }

        private static (Schematic, SchematicPart Board) OnTheBench()
        {
            var sch = new Schematic();
            var made = Bench(sch, sch.AddPart(Lib, "arduino-uno", new GridPoint(0, 0)));
            VehicleTemplates.Tie(sch, Lib, sch.AddPart(Lib, "gnd", new GridPoint(0, 60)), "GND", "BUS_GND");
            return made;
        }

        [Fact]
        public void OnTheBenchTheyReadTheAirAndTheirOwnWeight()
        {
            var (sch, board) = OnTheBench();
            using var r = new CircuitRunner(sch, Package(sch, board), new RunnerOptions());
            string said = Hear(r, 1.5);
            Assert.StartsWith("ok ok E5", said, StringComparison.Ordinal);
            var all = Read(said);
            Assert.True(all.Count > 8, $"{all.Count} readings");
            foreach (var s in all)
            {
                Assert.InRange(s.Air, 101325 - 15, 101325 + 15);   // the sheet's 1.2 Pa of noise and the compensation's rounding
                Assert.InRange(s.Deep, 101325 - 120, 101325 + 120);   // 2 cm of water
                Assert.InRange(s.AirC, 24.9, 25.1);
                Assert.InRange(s.DeepC, 24.9, 25.1);
            }

            // ±400 mg of offset (1σ) and 49 mg a count: its weight, within three of them
            Assert.InRange(all.Average(s => s.Z) * 0.049, 1 - 1.2, 1 + 1.2);
        }

        [Fact]
        public void TheBarometerAnswersOnSpiToo()
        {
            var sch = new Schematic();
            var board = sch.AddPart(Lib, "arduino-uno", new GridPoint(0, 0));
            var baro = sch.AddPart(Lib, "ms5611", new GridPoint(200, 0));
            foreach (var (pin, at) in new[] { ("SCL", "D13"), ("SDO", "D12"), ("SDA", "D11"), ("CSB", "D10"), ("VCC", "5V"), ("GND", "GND1") })
            {
                VehicleTemplates.Tie(sch, Lib, board, at, "BUS_" + pin);
                VehicleTemplates.Tie(sch, Lib, baro, pin, "BUS_" + pin);
            }

            VehicleTemplates.Tie(sch, Lib, sch.AddPart(Lib, "gnd", new GridPoint(0, 60)), "GND", "BUS_GND");
            using var r = new CircuitRunner(sch, Package(sch, board, "SpiPressure"), new RunnerOptions());
            var all = Hear(r, 0.5).Split('\n').Select(l => l.Trim().Split(' ')).Where(w => w.Length == 3 && w[0] == "S").ToList();
            Assert.True(all.Count > 15, $"{all.Count} readings");
            foreach (var w in all)
            {
                Assert.InRange(int.Parse(w[1], CultureInfo.InvariantCulture), 101325 - 15, 101325 + 15);
                Assert.InRange(int.Parse(w[2], CultureInfo.InvariantCulture), 2490, 2510);
            }
        }

        /// <summary>A run taken back reads them again as it did: their conversions, noise and offsets are part of its state.</summary>
        [Fact]
        public void ARunTakenBackReadsTheSameAgain()
        {
            var (sch, board) = OnTheBench();
            string dir = Path.Combine(Path.GetTempPath(), "robotwin-basinc-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "masa.rwproj");
                Package(sch, board).Save(path);
                using var s = new ApiSession();
                s.Call("circuit.open", new JsonObject { ["path"] = path });
                s.Call("circuit.run", new JsonObject());
                string On()
                {
                    s.Call("sim.step", new JsonObject { ["dt"] = 0.01, ["steps"] = 60 });
                    return s.Call("serial.read", new JsonObject())!.ToJsonString();
                }

                On();
                string at = (string)s.Call("sim.checkpoint", new JsonObject())!["id"]!;
                string first = On();
                s.Call("sim.checkpoint_restore", new JsonObject { ["id"] = at });
                Assert.Equal(first, On());
                Assert.Contains(" G ", first, StringComparison.Ordinal);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        /// <summary>Dropped in a world, the accelerometer reads its fall and the barometer the air getting denser.</summary>
        [Fact]
        public void DroppedInAWorldTheyFeelTheFall()
        {
            var read = new[] { true, false }.Select(held =>
            {
                var w = new WorldDocument();
                var uno = w.AddComponent(Lib, "arduino-uno", new WorldPose { Z = 40 });
                uno.Firmware = Program();
                var all = Parts.Select((p, i) => w.AddComponent(Lib, p, new WorldPose { X = 0.1 + 0.04 * i, Z = 40 })).ToList();
                foreach (var m in all)
                    foreach (var (pin, at) in new[] { ("SDA", "A4"), ("SCL", "A5"), ("VCC", "5V"), ("GND", "GND1") })
                        w.Connect(new CableEnd { ObjectId = uno.Id, Pin = at }, new CableEnd { ObjectId = m.Id, Pin = pin });
                foreach (var o in w.Objects) o.IsStatic = held;
                using var r = new WorldRunner(w);
                var said = Read(Hear(r, 0.3));
                r.TryGetBody(all[2].Id, out var b);
                _out.WriteLine($"{(held ? "held" : "falling")}: {said.Last()} at {b.Position.Z:0.00} m, {b.Velocity.Z:0.00} m/s");
                return said.Last();
            }).ToArray();
            Assert.InRange((read[0].Z - read[1].Z) * 0.049, 0.75, 1.1);   // at 3 m/s the air already carries a tenth of so small a board
        }

        [Fact]
        public void OnAVehicleTheyFeelWhatItDoes()
        {
            var sch = VehicleTemplates.ObstacleAvoider(Lib);
            var (_, board) = Bench(sch, sch.Parts.First(p => Lib.Get(p.PartId).Symbol == SymbolKind.Board));
            sch.Assembly = AssemblyDocument.AutoConfigure(sch, Lib, new AssemblyDocument { Kind = VehicleKind.Rover, Arena = "custom" });
            sch.Assembly.World = new WorldSpec { Width = 4, Depth = 4 };
            foreach (var key in board.Parameters.Where(kv => kv.Value.StartsWith("builtin:", StringComparison.Ordinal)).Select(kv => kv.Key).ToList()) board.Parameters.Remove(key);
            using var r = new VehicleRunner(sch, Package(sch, board), new RunnerOptions());
            var level = Read(Hear(r, 1.2)).Last();
            Assert.InRange(level.Air, 101325 - 20, 101325 + 20);
            r.Mechanics!.Body.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI) * r.Mechanics.Body.Orientation;   // on its back
            r.Mechanics.Body.Position = new Vec3(0, 0, 100);
            var falling = Read(Hear(r, 0.35)).Last();
            _out.WriteLine($"level {level.X} {level.Y} {level.Z}, falling {falling.X} {falling.Y} {falling.Z}; {level.Air - falling.Air:0} Pa less up there");
            Assert.InRange((level.Z - falling.Z) * 0.049, 0.8, 1.2);   // its offset is out of the difference
            Assert.InRange(level.Air - falling.Air, 1160, 1220);   // 12 Pa a metre
        }

        /// <summary>Poured water presses on what is in it by the column that stands over it, and not on what lies beside the glass.</summary>
        [Fact]
        public void PouredWaterPressesByTheColumnOverIt()
        {
            var w = new WorldDocument();
            var glass = w.AddBody("cylinder", 0.1, 0.1, 0.14, new WorldPose(), "CAM");
            glass.Parameters["tube.wall"] = "0.003";
            glass.Parameters["tube.bottom"] = "0.003";
            var fill = w.AddBody("cylinder", 0.094, 0.094, 0.1, new WorldPose { Z = 0.003 });
            fill.Parameters["liquid"] = "water";
            var boxes = new[] { (0.0, 0.02), (0.0, 0.06), (0.3, 0.02) }.Select(at => w.AddBody("box", 0.02, 0.02, 0.005, new WorldPose { X = at.Item1, Z = at.Item2 }, "PLA")).ToList();
            foreach (var o in w.Objects) o.IsStatic = true;
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, Lib).GeometryOf, null);
            for (int i = 0; i < 1500; i++) p.Advance(1e-3, null);
            var water = p.Liquids[0].Body;
            double bottom = 0.003, level = bottom + 2 * (water.CentreOfMass().Z - bottom), g = w.Environment.RunGravity;
            foreach (var b in boxes)
            {
                var at = p.PoseOf(b.Id)!.Value.Position;
                double wet = p.PressureAround(b.Id, at) - Sdk.Atmosphere.PressureIn(w.Sdk?.Atmosphere, at.Z), still = b == boxes[2] ? 0 : water.RestDensity * g * (level - at.Z);
                _out.WriteLine($"{at.X:0.0} {at.Z:0.0000}: {wet:0.0} Pa, still water's {still:0.0}");
                Assert.Equal(still, wet, still == 0 ? 0.0 : 30.0);   // half a particle's spacing of level
            }
        }

        /// <summary>Under water a depth sensor reads the water above it on top of the air, and says how deep it is.</summary>
        [Theory]
        [InlineData(0.5)]
        [InlineData(1.5)]
        public void UnderWaterTheDepthIsRead(double deep)
        {
            var w = new WorldDocument();
            var pool = w.AddBody("box", 3, 3, 2, new WorldPose { Z = 0 }, "PLA");
            pool.Parameters["water"] = "water";
            var boat = w.AddComponent(Lib, "arduino-uno", new WorldPose { X = 5, Z = 0.1 });
            boat.Firmware = Program();
            var modules = Parts.Select((p, i) => w.AddComponent(Lib, p, new WorldPose { X = 0.1 * i, Z = 2 - deep })).ToList();
            foreach (var m in modules)
                foreach (var (pin, at) in new[] { ("SDA", "A4"), ("SCL", "A5"), ("VCC", "5V"), ("GND", "GND1") })
                    w.Connect(new CableEnd { ObjectId = boat.Id, Pin = at }, new CableEnd { ObjectId = m.Id, Pin = pin });
            foreach (var o in w.Objects) o.IsStatic = true;
            using var r = new WorldRunner(w);
            var said = Read(Hear(r, 1.2)).Last();
            var water = r.Physics!.Waters.First();
            double g = w.Environment.RunGravity, air = Sdk.Atmosphere.PressureIn(w.Sdk?.Atmosphere, water.SurfaceZ), under = water.SurfaceZ - (2 - deep);
            _out.WriteLine($"{under:0.000} m under: {said.Deep - air:0} Pa of water, {(said.Deep - air) / (water.Liquid.Density * g):0.0000} m");
            Assert.Equal(under, (said.Deep - air) / (water.Liquid.Density * g), 0.015);
            Assert.Equal(said.Deep, said.Air, 200.0);   // the barometer beside it is under the same water
        }
    }
}
