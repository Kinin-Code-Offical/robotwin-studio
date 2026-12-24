using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[arac-pusula] A compass reads the Earth's field and a GPS its place in every run, as a sketch reads them.</summary>
    public class CarriedSensorsTests
    {
        private readonly ITestOutputHelper _out;

        public CarriedSensorsTests(ITestOutputHelper output) => _out = output;

        /// <summary>Of a new world: 47.5 µT, dipping 56.5° and 6° east of north, in Gauss.</summary>
        private static readonly Vec3 Earth = new Vec3(
            0.475 * Math.Cos(56.5 * Math.PI / 180) * Math.Sin(6 * Math.PI / 180),
            0.475 * Math.Cos(56.5 * Math.PI / 180) * Math.Cos(6 * Math.PI / 180),
            -0.475 * Math.Sin(56.5 * Math.PI / 180));

        /// <summary>A program for the board: without one its pins drive no bus.</summary>
        private static FirmwareSource Program(string? board = null) => new FirmwareSource
        {
            BoardRefDes = board ?? string.Empty, FileName = "I2cMpu6050.ino.hex", Hex = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "I2cMpu6050.ino.hex"))
        };

        private static ProjectPackage Package(Schematic sch, SchematicPart board)
        {
            var p = new ProjectPackage { Schematic = sch };
            p.Firmware.Add(Program(board.RefDes));
            return p;
        }

        private static void Write(II2cDevice d, params byte[] bytes)
        {
            Assert.True(d.Start(false));
            foreach (var b in bytes) d.Write(b);
            d.Stop();
        }

        /// <summary>The data registers, X Z Y at 1090 LSB/G, in Gauss.</summary>
        private static Vec3 Field(II2cDevice d)
        {
            Assert.True(d.Start(false));
            d.Write(3);
            Assert.True(d.Start(true));
            var b = Enumerable.Range(0, 6).Select(i => d.Read(i < 5)).ToArray();
            d.Stop();
            double At(int i) => (short)(b[i] << 8 | b[i + 1]) / 1090.0;
            return new Vec3(At(0), At(4), At(2));
        }

        /// <summary>75 Hz, 1.3 Ga, continuous, as a sketch sets it up; then the mean of what it reads in a second.</summary>
        private static (Vec3 Mean, double Sd, List<double> X) Listen(SimRunner r, II2cDevice d, bool setUp = true)
        {
            if (setUp) Write(d, 0, 0x18, 0x20, 0x00);
            r.Step(0.05);
            var all = new List<Vec3>();
            for (int i = 0; i < 150; i++)
            {
                r.Step(0.02);   // slower than its 75 Hz: each reading is a new one
                all.Add(Field(d));
            }

            var mean = all.Aggregate(Vec3.Zero, (a, v) => a + v) * (1.0 / all.Count);
            double sd = Math.Sqrt(all.Sum(v => (v - mean).Dot(v - mean)) / (3.0 * (all.Count - 1)));
            return (mean, sd, all.Select(v => v.X - mean.X).ToList());
        }

        private static void Near(Vec3 expected, Vec3 said)
        {
            Assert.InRange((said - expected).Length, 0, 0.0015);   // 150 readings of 2 mG, a step of 0.9 mG
        }

        [Fact]
        public void AVehiclesCompassTurnsWithIt()
        {
            var lib = PartLibrary.Default;
            var sch = VehicleTemplates.ObstacleAvoider(lib);
            var board = sch.Parts.First(p => lib.Get(p.PartId).Symbol == SymbolKind.Board);
            foreach (var (pin, at) in new[] { ("SDA", "A4"), ("SCL", "A5"), ("VCC", "5V"), ("GND", "GND1") }) VehicleTemplates.Tie(sch, lib, board, at, "BUS_" + pin);
            var mag = sch.AddPart(lib, "gy-271", new GridPoint(200, 200));
            foreach (var pin in new[] { "SDA", "SCL", "VCC", "GND" }) VehicleTemplates.Tie(sch, lib, mag, pin, "BUS_" + pin);
            sch.Assembly = AssemblyDocument.AutoConfigure(sch, lib, new AssemblyDocument { Kind = VehicleKind.Rover, Arena = "custom" });
            sch.Assembly.World = new WorldSpec { Width = 4, Depth = 4 };
            foreach (var key in board.Parameters.Where(kv => kv.Value.StartsWith("builtin:", StringComparison.Ordinal)).Select(kv => kv.Key).ToList()) board.Parameters.Remove(key);
            using var r = new VehicleRunner(sch, Package(sch, board), new RunnerOptions());
            r.Step(0.3);
            foreach (var e in r.DrainEvents()) _out.WriteLine(e.Source + ": " + (e.English ?? e.Message));
            var chip = Assert.IsType<Hmc5883l>(r.I2cDevice(mag.RefDes));
            var first = Listen(r, chip).Mean;
            var q = r.Mechanics!.Body.Orientation;
            Near(q.InverseRotate(Earth), first);
            r.Mechanics.Body.Orientation = Quat.FromAxisAngle(Vec3.UnitZ, Math.PI / 2) * q;
            var turned = Listen(r, chip, false).Mean;
            _out.WriteLine($"{first.X * 1000:F1} {first.Y * 1000:F1} {first.Z * 1000:F1} mG, a quarter turn on {turned.X * 1000:F1} {turned.Y * 1000:F1} {turned.Z * 1000:F1} mG; the field {Earth.X * 1000:F1} {Earth.Y * 1000:F1} {Earth.Z * 1000:F1}");
            Near(r.Mechanics.Body.Orientation.InverseRotate(Earth), turned);
            Assert.InRange((turned - first).Length, 0.3, 0.42);   // the horizontal field's 262 mG turned a quarter: √2 of it
        }

        [Fact]
        public void ACompassOnTheBenchGoesOnMeasuring()
        {
            var lib = PartLibrary.Default;
            var sch = new Schematic();
            var board = sch.AddPart(lib, "arduino-uno", new GridPoint(0, 0));
            foreach (var (pin, at) in new[] { ("SDA", "A4"), ("SCL", "A5"), ("VCC", "5V"), ("GND", "GND1") }) VehicleTemplates.Tie(sch, lib, board, at, "BUS_" + pin);
            var mags = new[] { 100, 140 }.Select(x => sch.AddPart(lib, "gy-271", new GridPoint(x, 0))).ToArray();
            foreach (var m in mags)
                foreach (var pin in new[] { "SDA", "SCL", "VCC", "GND" }) VehicleTemplates.Tie(sch, lib, m, pin, "BUS_" + pin);
            mags[1].Parameters[SensingParts.HardIronKey] = "100,-50,20";
            VehicleTemplates.Tie(sch, lib, sch.AddPart(lib, "gnd", new GridPoint(0, 60)), "GND", "BUS_GND");
            using var r = new CircuitRunner(sch, Package(sch, board), new RunnerOptions());
            r.Step(0.3);
            foreach (var e in r.DrainEvents()) _out.WriteLine(e.Source + ": " + (e.English ?? e.Message));
            var a = Listen(r, r.I2cDevice(mags[0].RefDes)!);
            var b = Listen(r, r.I2cDevice(mags[1].RefDes)!);
            double together = a.X.Zip(b.X, (p, q) => p * q).Sum() / Math.Sqrt(a.X.Sum(p => p * p) * b.X.Sum(p => p * p));
            _out.WriteLine($"{a.Mean.X * 1000:F1} {a.Mean.Y * 1000:F1} {a.Mean.Z * 1000:F1} mG ± {a.Sd * 1000:F2}; beside iron {b.Mean.X * 1000:F1} {b.Mean.Y * 1000:F1} {b.Mean.Z * 1000:F1}; their noise goes together {together:F2}");
            Near(Earth, a.Mean);
            Near(Earth + new Vec3(0.1, -0.05, 0.02), b.Mean);
            Assert.InRange(a.Sd, 0.0017, 0.0023);   // the sheet's 2 mG
            Assert.InRange(Math.Abs(together), 0, 0.3);
        }

        /// <summary>
        /// A GPS on the bench: its TX line, watched four times a bit and read as 8N1, carries sentences whose own check sums
        /// agree, and they give the place a new world is at.
        /// </summary>
        [Fact]
        public void AGpsOnTheBenchSendsItsPlaceDownItsLine()
        {
            var lib = PartLibrary.Default;
            var sch = new Schematic();
            var board = sch.AddPart(lib, "arduino-uno", new GridPoint(0, 0));
            var gps = sch.AddPart(lib, "gps-neo6m", new GridPoint(100, 0));
            foreach (var (pin, at) in new[] { ("VCC", "5V"), ("GND", "GND1") })
            {
                VehicleTemplates.Tie(sch, lib, board, at, "BUS_" + pin);
                VehicleTemplates.Tie(sch, lib, gps, pin, "BUS_" + pin);
            }

            VehicleTemplates.Tie(sch, lib, sch.AddPart(lib, "gnd", new GridPoint(0, 60)), "GND", "BUS_GND");
            using var r = new CircuitRunner(sch, Package(sch, board), new RunnerOptions());
            r.Step(3);   // a hot start takes a second
            const int perBit = 4;
            double bit = 1.0 / 9600;
            var line = new List<bool>();
            for (int i = 0; i < 9600 * perBit * 5 / 4; i++)
            {
                r.Step(bit / perBit);
                line.Add(r.Compiled!.PinVoltage(r.Simulator!, gps.RefDes, "TX") > 1.5);
            }

            var text = new System.Text.StringBuilder();
            for (int i = 1; i < line.Count - 10 * perBit; i++)
            {
                if (!line[i - 1] || line[i]) continue;   // a start bit's edge
                int value = 0;
                for (int b = 0; b < 8; b++) if (line[i + perBit * (b + 1) + perBit / 2]) value |= 1 << b;
                text.Append((char)value);
                i += perBit * 9 + perBit / 2;   // into its stop bit
            }

            var whole = text.ToString().Split('\n').Select(s => s.Trim()).Where(s => s.StartsWith("$", StringComparison.Ordinal) && s.Length > 6 && s[s.Length - 3] == '*').ToList();
            foreach (var s in whole) _out.WriteLine(s);
            Assert.NotEmpty(whole);
            foreach (var s in whole)
                Assert.Equal(s.Substring(1, s.Length - 4).Aggregate(0, (a, c) => a ^ c), Convert.ToInt32(s.Substring(s.Length - 2), 16));
            var rmc = whole.First(s => s.Substring(3, 3) == "RMC").Split(',');
            Assert.Equal("A", rmc[2]);
            double Degrees(string v, int whole_) => int.Parse(v.Substring(0, whole_)) + double.Parse(v.Substring(whole_), System.Globalization.CultureInfo.InvariantCulture) / 60;
            var at0 = new SensingEnvironment();
            Assert.InRange((Degrees(rmc[3], 2) - at0.OriginLatitude) * 111200, -12, 12);   // CEP 2.5 m: five of its σ
            Assert.InRange((Degrees(rmc[5], 3) - at0.OriginLongitude) * 111200 * Math.Cos(at0.OriginLatitude * Math.PI / 180), -12, 12);
        }

        [Fact]
        public void AVehiclesGpsFollowsIt()
        {
            var lib = PartLibrary.Default;
            var sch = VehicleTemplates.ObstacleAvoider(lib);
            var gps = sch.AddPart(lib, "gps-neo6m", new GridPoint(200, 200));
            VehicleTemplates.Tie(sch, lib, gps, "VCC", "5V");
            VehicleTemplates.Tie(sch, lib, gps, "GND", "GND");
            sch.Assembly = AssemblyDocument.AutoConfigure(sch, lib, new AssemblyDocument { Kind = VehicleKind.Rover, Arena = "custom" });
            sch.Assembly.World = new WorldSpec { Width = 4, Depth = 4 };
            using var r = new VehicleRunner(sch, null, new RunnerOptions());
            r.Step(3);
            var receiver = r.Carried!.Receiver(gps.RefDes)!;
            var here = receiver.Latest!;
            Assert.True(here.Valid);
            r.Mechanics!.Body.Position += new Vec3(0, 500, 0);
            r.Step(2.2);
            var there = receiver.Latest!;
            double north = (there.Latitude - here.Latitude) * 111200, east = (there.Longitude - here.Longitude) * 111200 * Math.Cos(here.Latitude * Math.PI / 180);
            _out.WriteLine($"{north:F1} m north, {east:F1} m east");
            Assert.InRange(north, 495, 505);
            Assert.InRange(east, -5, 5);
        }

        [Fact]
        public void AWorldsBoardReadsItsCompassWithTheSheetsNoise()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var mag = w.AddComponent(lib, "gy-271", new WorldPose { X = 0.2, Z = 0.1 });
            mag.IsStatic = true;
            var uno = w.AddComponent(lib, "arduino-uno", new WorldPose { Z = 0.1 });
            uno.IsStatic = true;
            uno.Firmware = Program();
            foreach (var (a, b) in new[] { ("5V", "VCC"), ("GND1", "GND"), ("A4", "SDA"), ("A5", "SCL") })
                w.Connect(new CableEnd { ObjectId = uno.Id, Pin = a }, new CableEnd { ObjectId = mag.Id, Pin = b });
            using var r = new WorldRunner(w);
            r.Step(0.3);
            var chip = Assert.Single(r.I2cDeviceMap.Values.OfType<Hmc5883l>());
            var said = Listen(r, r.I2cDeviceMap.Single(kv => kv.Value == chip).Value);
            _out.WriteLine($"{said.Mean.X * 1000:F1} {said.Mean.Y * 1000:F1} {said.Mean.Z * 1000:F1} mG ± {said.Sd * 1000:F2}");
            Near(Earth, said.Mean);
            Assert.InRange(said.Sd, 0.0017, 0.0023);
        }
    }
}
