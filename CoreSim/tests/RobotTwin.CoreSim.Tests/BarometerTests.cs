using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware;
using RobotTwin.CoreSim.Firmware.Devices;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [bmp-olcumu] A BMP280 measures as its data sheet says it does (BST-BMP280-DS001, rev. 1.14): how long, how often, how noisily, through
    /// its filter; [basinc-oku] and what a pressure or a high-g module measured is among its run's sensors, on the bench, on a vehicle and in
    /// a world.
    /// </summary>
    public class BarometerTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;
        private double _now;

        public BarometerTests(ITestOutputHelper output) => _out = output;

        private Bmp280 Chip(int seed = 1, bool noise = false) => new Bmp280(0x76, seed) { Clock = () => _now, Noise = noise };

        private static void Put(Bmp280 chip, byte register, int value)
        {
            Assert.True(chip.Start(false));
            chip.Write(register);
            chip.Write((byte)value);
            chip.Stop();
        }

        /// <summary>A burst read without its STOP.</summary>
        private static byte[] Get(Bmp280 chip, byte register, int count)
        {
            Assert.True(chip.Start(false));
            chip.Write(register);
            Assert.True(chip.Start(true));
            return Enumerable.Range(0, count).Select(i => chip.Read(i < count - 1)).ToArray();
        }

        private static (int Pressure, int Temperature) Raw(byte[] b) => (b[0] << 12 | b[1] << 4 | b[2] >> 4, b[3] << 12 | b[4] << 4 | b[5] >> 4);

        private static double Pascal((int Pressure, int Temperature) raw) => Bmp280.CompensatePressure(raw.Pressure, Bmp280.TFine(raw.Temperature)) / 256.0;

        /// <summary>What its registers hold (Pa).</summary>
        private static double Held(Bmp280 chip)
        {
            var b = Get(chip, 0xF7, 6);
            chip.Stop();
            return Pascal(Raw(b));
        }

        private static bool Measuring(Bmp280 chip)
        {
            byte s = Get(chip, 0xF3, 1)[0];
            chip.Stop();
            return (s & 8) != 0;
        }

        private static int Control(int osrP, int osrT, int mode) => osrT << 5 | osrP << 2 | mode;

        /// <summary>Table 13, typical.</summary>
        [Theory]
        [InlineData(1, 1, 5.5)]
        [InlineData(2, 1, 7.5)]
        [InlineData(3, 1, 11.5)]
        [InlineData(4, 1, 19.5)]
        [InlineData(5, 2, 37.5)]
        public void AMeasurementTakesTheSheetsTime(int osrP, int osrT, double milliseconds)
        {
            var chip = Chip();
            chip.Pressure = 90000;
            Put(chip, 0xF4, Control(osrP, osrT, 1));
            Assert.True(Measuring(chip));
            Assert.Equal((0x80000, 0x80000), Raw(Get(chip, 0xF7, 6)));   // the start-up's values: nothing was measured yet
            chip.Stop();
            int steps = 0;
            while (Measuring(chip) && steps < 10000) _now = ++steps * 1e-5;
            Assert.InRange(_now * 1e3, milliseconds - 0.001, milliseconds + 0.011);
            Assert.InRange(Held(chip), 90000 - 2, 90000 + 2);
            Assert.Equal(0, Get(chip, 0xF4, 1)[0] & 3);   // forced: it sleeps again
            chip.Stop();
            _now += 1;
            Assert.Equal(1, Measured(chip));
        }

        private static int Measured(Bmp280 chip)
        {
            chip.Settle();
            return chip.Measurements;
        }

        /// <summary>Table 14.</summary>
        [Theory]
        [InlineData(1, 1, new[] { 166.67, 14.71, 7.66, 3.91, 1.98, 0.99, 0.50, 0.25 })]
        [InlineData(2, 1, new[] { 125.00, 14.29, 7.55, 3.88, 1.97, 0.99, 0.50, 0.25 })]
        [InlineData(3, 1, new[] { 83.33, 13.51, 7.33, 3.82, 1.96, 0.99, 0.50, 0.25 })]
        [InlineData(4, 1, new[] { 50.00, 12.20, 6.92, 3.71, 1.92, 0.98, 0.50, 0.25 })]
        [InlineData(5, 2, new[] { 26.32, 10.00, 6.15, 3.48, 1.86, 0.96, 0.49, 0.25 })]
        public void InNormalModeItMeasuresAsOftenAsTheSheetSays(int osrP, int osrT, double[] perSecond)
        {
            for (int standby = 0; standby < 8; standby++)
                foreach (bool looked in new[] { true, false })   // each ending as it comes, or all of them at once after minutes
                {
                    _now = 0;
                    var chip = Chip();
                    Put(chip, 0xF5, standby << 5);
                    Put(chip, 0xF4, Control(osrP, osrT, 3));
                    double seconds = 600 / perSecond[standby];
                    if (looked)
                    {
                        while (chip.ConversionEnds is { } ends && ends < seconds)
                        {
                            _now = ends;
                            chip.Settle();
                        }

                        Assert.Equal(perSecond[standby], chip.Measurements / seconds, 0.006 * perSecond[standby] + 0.005);
                    }
                    else
                    {
                        _now = seconds;
                        chip.Settle();
                        Assert.InRange(chip.Measurements, 80, 110);   // only those its filter remembers
                    }

                    Assert.InRange(chip.ConversionEnds!.Value - _now, -1e-9, 1.02 / perSecond[standby] + 0.02);
                }
        }

        /// <summary>
        /// Table 8. Its first column is the model's; the filter's equation gives the others. The sheet takes the deviation of 32 readings in a row,
        /// which for the slow filters is less than a long run's: its figures lie between the two.
        /// </summary>
        [Theory]
        [InlineData(1, new[] { 3.3, 1.9, 1.2, 0.9, 0.4 })]
        [InlineData(2, new[] { 2.6, 1.5, 1.0, 0.6, 0.4 })]
        [InlineData(3, new[] { 2.1, 1.2, 0.8, 0.5, 0.3 })]
        [InlineData(4, new[] { 1.6, 1.0, 0.6, 0.4, 0.2 })]
        [InlineData(5, new[] { 1.3, 0.8, 0.5, 0.4, 0.2 })]
        public void ItIsAsNoisyAsTheSheetSays(int osrP, double[] pascal)
        {
            var got = new (double Row, double Whole)[5];
            for (int filter = 0; filter < 5; filter++)
            {
                _now = 0;
                var chip = Chip(7 + filter, noise: true);
                Put(chip, 0xF5, filter << 2);
                Put(chip, 0xF4, Control(osrP, osrP == 5 ? 2 : 1, 3));
                double Next()
                {
                    _now = chip.ConversionEnds!.Value;
                    return Held(chip);
                }

                for (int i = 0; i < 200; i++) Next();
                static double Deviation(IReadOnlyCollection<double> x)
                {
                    double mean = x.Average();
                    return Math.Sqrt(x.Sum(v => (v - mean) * (v - mean)) / (x.Count - 1));
                }

                var all = Enumerable.Range(0, 400 * 32).Select(_ => Next()).ToArray();
                got[filter] = (all.Chunk(32).Average(Deviation), Deviation(all));
            }

            _out.WriteLine(string.Join("  ", got.Select((g, i) => $"{g.Row:0.00}…{g.Whole:0.00} ({pascal[i]:0.0})")));
            for (int i = 0; i < 5; i++) Assert.InRange(pascal[i], got[i].Row - 0.09, got[i].Whole + 0.09);   // the sheet's have one decimal
        }

        /// <summary>Table 6: how many readings it takes to reach three quarters of a step.</summary>
        [Theory]
        [InlineData(0, 1)]
        [InlineData(1, 2)]
        [InlineData(2, 5)]
        [InlineData(3, 11)]
        [InlineData(4, 22)]
        public void TheFilterFollowsAStepAsTheSheetSays(int filter, int readings)
        {
            var chip = Chip();
            Put(chip, 0xF5, filter << 2);
            Put(chip, 0xF4, Control(5, 1, 3));
            void Next()
            {
                _now = chip.ConversionEnds!.Value;
                chip.Settle();
            }

            chip.Pressure = 100000;
            Next();
            Assert.InRange(Held(chip), 99999, 100001);   // the first one passes through
            chip.Pressure = 99000;
            int n = 0;
            do
            {
                Next();
                n++;
            }
            while (Held(chip) > 100000 - 750 && n < 100);
            Assert.Equal(readings, n);

            // its memory is emptied by writing another filter (§3.3.3)
            Put(chip, 0xF5, (filter + 1) % 5 << 2);
            chip.Pressure = 95000;
            Next();
            Assert.InRange(Held(chip), 94999, 95001);
        }

        /// <summary>§3.10: a burst read has one measurement's bytes, whatever ends in it; the next read has the new ones.</summary>
        [Fact]
        public void ABurstReadHoldsOneMeasurement()
        {
            var chip = Chip();
            chip.Pressure = 101325;
            Put(chip, 0xF4, Control(1, 1, 3));
            _now = 0.0056;
            chip.Settle();
            chip.Start(false);
            chip.Write(0xF7);
            chip.Start(true);
            var b = new byte[6];
            chip.Pressure = 60000;
            for (int i = 0; i < 6; i++)
            {
                b[i] = chip.Read(i < 5);
                _now += 0.003;   // more than a measurement passes in the middle of it
            }

            chip.Stop();
            Assert.InRange(Pascal(Raw(b)), 101322, 101328);
            Assert.InRange(Held(chip), 59997, 60003);

            // and on SPI, from one chip select to the next
            chip.Select(true);
            chip.Transfer(0xF7);
            chip.Pressure = 80000;
            for (int i = 0; i < 6; i++)
            {
                b[i] = chip.Transfer(0);
                _now += 0.003;
            }

            chip.Select(false);
            Assert.InRange(Pascal(Raw(b)), 59997, 60003);
            Assert.InRange(Held(chip), 79997, 80003);
        }

        /// <summary>§3.6: a command that comes during a measurement waits for its end, what is not measured reads 0x80000, and a reset ends everything.</summary>
        [Fact]
        public void CommandsWaitForTheMeasurementUnderWay()
        {
            var chip = Chip();
            chip.Pressure = 70000;
            Put(chip, 0xF4, Control(5, 2, 1));   // 37.5 ms
            _now = 0.010;
            Put(chip, 0xF4, Control(1, 0, 1));   // the pressure alone, 3.5 ms: after this one
            _now = 0.0374;
            Assert.True(Measuring(chip));
            Assert.Equal(0, chip.Measurements);
            _now = 0.0400;
            Assert.InRange(Held(chip), 69998, 70002);
            Assert.True(Measuring(chip));
            _now = 0.0411;
            Assert.False(Measuring(chip));
            Assert.Equal(2, chip.Measurements);
            var raw = Raw(Get(chip, 0xF7, 6));
            chip.Stop();
            Assert.Equal(0x80000, raw.Temperature);
            Assert.NotEqual(0x80000, raw.Pressure);
            Assert.True(double.IsNaN(chip.Last!.Value.Celsius));
            Assert.InRange(chip.Last.Value.Pascal, 69996, 70004);
            Assert.InRange(chip.Last.Value.Time, 0.0409999, 0.0410001);

            Put(chip, 0xF4, Control(5, 2, 3));
            Put(chip, 0xE0, 0xB6);
            Assert.False(Measuring(chip));
            Assert.Null(chip.ConversionEnds);
            Assert.Equal((0x80000, 0x80000), Raw(Get(chip, 0xF7, 6)));
            chip.Stop();
        }

        /// <summary>Without a clock it converts at once.</summary>
        [Fact]
        public void WithoutAClockItMeasuresAtOnce()
        {
            var chip = new Bmp280 { Noise = false, Pressure = 88000 };
            Put(chip, 0xF4, Control(5, 2, 1));
            Assert.InRange(Held(chip), 87998, 88002);
            Put(chip, 0xF4, Control(5, 2, 3));
            chip.Pressure = 77000;
            Held(chip);
            Assert.InRange(Held(chip), 76998, 77002);
        }

        // ------------------------------------------------------------------ in a run

        private static FirmwareSource Program(string board, string sketch) => new FirmwareSource
        {
            BoardRefDes = board, FileName = sketch + ".ino.hex", Hex = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", sketch + ".ino.hex"))
        };

        private static readonly (string Pin, string At)[] Bus = { ("SDA", "A4"), ("SCL", "A5"), ("VCC", "3V3"), ("GND", "GND1") };   // the module has no regulator

        /// <summary>An Uno with modules on its bus: on the bench ("circuit"), on a vehicle or in a world. The names are those of <c>sensor.list</c>.</summary>
        private static (SimRunner Runner, string[] Names) Host(string host, string sketch, params string[] parts)
        {
            string[] types = parts.Select(p => p == "adxl375" ? "accelerometer" : "pressure").ToArray();
            if (host == "world")
            {
                var w = World(sketch, parts);
                return (new WorldRunner(w), w.Objects.Skip(1).Select((m, i) => m.Id + "." + types[i]).ToArray());
            }

            var (package, names) = Drawn(host, sketch, parts);
            return (host == "circuit" ? (SimRunner)new CircuitRunner(package.Schematic, package, new RunnerOptions()) : new VehicleRunner(package.Schematic, package, new RunnerOptions()), names);
        }

        private static WorldDocument World(string sketch, params string[] parts)
        {
            var w = new WorldDocument();
            var uno = w.AddComponent(Lib, "arduino-uno", new WorldPose { Z = 30 });
            uno.Firmware = Program(string.Empty, sketch);
            var modules = parts.Select((p, i) => w.AddComponent(Lib, p, new WorldPose { X = 0.1 + 0.04 * i, Z = 30 })).ToList();
            foreach (var m in modules)
                foreach (var (pin, at) in Bus) w.Connect(new CableEnd { ObjectId = uno.Id, Pin = at }, new CableEnd { ObjectId = m.Id, Pin = pin });
            foreach (var o in w.Objects) o.IsStatic = true;
            return w;
        }

        private static (ProjectPackage Package, string[] Names) Drawn(string host, string sketch, params string[] parts)
        {
            var sch = host == "circuit" ? new Schematic() : VehicleTemplates.ObstacleAvoider(Lib);
            var board = host == "circuit" ? sch.AddPart(Lib, "arduino-uno", new GridPoint(0, 0)) : sch.Parts.First(p => Lib.Get(p.PartId).Symbol == SymbolKind.Board);
            foreach (var (pin, at) in Bus) VehicleTemplates.Tie(sch, Lib, board, at, "BUS_" + pin);
            var added = parts.Select((p, i) => sch.AddPart(Lib, p, new GridPoint(200, 200 + 40 * i))).ToList();
            foreach (var m in added)
                foreach (var (pin, _) in Bus) VehicleTemplates.Tie(sch, Lib, m, pin, "BUS_" + pin);
            var package = new ProjectPackage { Schematic = sch };
            package.Firmware.Add(Program(board.RefDes, sketch));
            string[] names = added.Select(m => m.RefDes).ToArray();
            if (host == "circuit")
            {
                VehicleTemplates.Tie(sch, Lib, sch.AddPart(Lib, "gnd", new GridPoint(0, 60)), "GND", "BUS_GND");
                return (package, names);
            }

            foreach (var key in board.Parameters.Where(kv => kv.Value.StartsWith("builtin:", StringComparison.Ordinal)).Select(kv => kv.Key).ToList()) board.Parameters.Remove(key);
            sch.Assembly = AssemblyDocument.AutoConfigure(sch, Lib, new AssemblyDocument { Kind = VehicleKind.Rover, Arena = "custom" });
            sch.Assembly.World = new WorldSpec { Width = 4, Depth = 4 };
            return (package, names);
        }

        private static string Hear(SimRunner r, double seconds)
        {
            for (double t = 0; t < seconds - 1e-9; t += 0.01) r.Step(0.01);
            return string.Concat(r.ReadSerial(null, true).Values);
        }

        /// <summary>What the sketch prints: Pa read at once, Pa read when it is done, hundredths of a degree, µs between.</summary>
        private static List<double[]> Read(string serial) => serial.Split('\n').Select(l => l.Trim().Split(' ')).Where(w => w.Length == 5 && w[0] == "F")
            .Select(w => w.Skip(1).Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray()).ToList();

        /// <summary>A program that reads at once gets the measurement before; it waits 37.5 ms for its own, and what it works out is what the list says.</summary>
        [Theory]
        [InlineData("circuit")]
        [InlineData("vehicle")]
        [InlineData("world")]
        public void AProgramWaitsForItsMeasurement(string host)
        {
            var (r, names) = Host(host, "Barometer", "bmp280");
            using (r)
            {
                Assert.False((bool)r.Sensors.Read(names[0])["valid"]!);
                string said = Hear(r, 1.5);
                var all = Read(said);
                var told = r.Sensors.Read(names[0]);
                _out.WriteLine(string.Join(" | ", said.Split('\n').Take(4).Select(l => l.Trim())) + " … " + string.Join(" ", all[^1]) + "; " + told.ToJsonString());
                Assert.StartsWith("id 58", said, StringComparison.Ordinal);
                Assert.True(all.Count > 10, $"{all.Count} readings");
                double air = r.PressureOf(names[0].Split('.')[0]);
                Assert.InRange(all[0][0], 60000, 90000);   // 0x80000 and 0x80000, worked out: before the first there is nothing
                for (int i = 1; i < all.Count; i++) Assert.Equal(all[i - 1][1], all[i][0]);
                foreach (var a in all)
                {
                    Assert.InRange(a[1], air - 8, air + 8);   // 1.3 Pa of noise
                    Assert.InRange(a[3], 37300, 38200);
                }

                Assert.True((bool)told["valid"]! && (bool)told["powered"]!);
                Assert.InRange((double)told["pressure_pa"]! - air, -8, 8);
                Assert.Equal(all[^1][1], Math.Floor((double)told["pressure_pa"]!), 8.0);
                Assert.InRange((double)told["temperature_c"]!, 24.5, 25.5);
                Assert.InRange((double)told["measured_at"]!, 1.35, 1.5);
                var listed = r.Sensors.List().Single(s => (string)s!["name"]! == names[0])!;
                Assert.Equal(("pressure", "bmp280"), ((string)listed["type"]!, (string)listed["module"]!));
            }
        }

        /// <summary>The list has what the chips of all of them gave the board.</summary>
        [Theory]
        [InlineData("circuit")]
        [InlineData("vehicle")]
        [InlineData("world")]
        public void TheListHasWhatTheBoardWasGiven(string host)
        {
            var (r, names) = Host(host, "I2cPressure", "ms5611", "ms5837", "adxl375");
            using (r)
            {
                var last = Hear(r, 1.5).Split('\n').Select(l => l.Trim().Split(' ')).Last(w => w.Length == 10 && w[0] == "B").Skip(1)
                    .Where(w => w.All(c => char.IsDigit(c) || c is '-' or '.')).Select(w => double.Parse(w, CultureInfo.InvariantCulture)).ToArray();
                var told = names.Select(n => r.Sensors.Read(n)).ToArray();
                foreach (var t in told) _out.WriteLine(t.ToJsonString());
                Assert.All(told, t => Assert.True((bool)t["valid"]!));
                Assert.Equal(last[0], (double)told[0]["pressure_pa"]!, 10.0);
                Assert.Equal(last[1] / 100, (double)told[0]["temperature_c"]!, 0.1);
                Assert.Equal(last[2], (double)told[1]["pressure_pa"]!, 100.0);
                Assert.Equal(last[3] / 100, (double)told[1]["temperature_c"]!, 0.1);
                var g = told[2]["linear_acceleration"]!;
                for (int i = 0; i < 3; i++) Assert.Equal(last[4 + i] * 0.049 * 9.80665, (double)g[i]!, 2.5);   // five steps of 49 mg: its noise
                var kinds = r.Sensors.List().Where(s => names.Contains((string)s!["name"]!)).Select(s => (string)s!["type"]!);
                Assert.Equal(new[] { "pressure", "pressure", "accelerometer" }, kinds);
            }
        }

        /// <summary>Under water a BMP280 has the water on it too, as the depth sensor beside it.</summary>
        [Fact]
        public void UnderWaterItReadsTheWaterToo()
        {
            var w = new WorldDocument();
            var pool = w.AddBody("box", 3, 3, 2, new WorldPose(), "PLA");
            pool.Parameters["water"] = "water";
            var uno = w.AddComponent(Lib, "arduino-uno", new WorldPose { X = 5, Z = 0.1 });
            uno.Firmware = Program(string.Empty, "Barometer");
            var baro = w.AddComponent(Lib, "bmp280", new WorldPose { Z = 1.5 });
            foreach (var (pin, at) in Bus) w.Connect(new CableEnd { ObjectId = uno.Id, Pin = at }, new CableEnd { ObjectId = baro.Id, Pin = pin });
            foreach (var o in w.Objects) o.IsStatic = true;
            using var r = new WorldRunner(w);
            double read = Read(Hear(r, 0.6)).Last()[1];
            var water = r.Physics!.Waters.First();
            double air = Sdk.Atmosphere.PressureIn(w.Sdk?.Atmosphere, water.SurfaceZ), under = water.SurfaceZ - 1.5;
            _out.WriteLine($"{under:0.000} m under: {read - air:0} Pa over the air's");
            Assert.True(under > 0.3);
            Assert.Equal(under, (read - air) / (water.Liquid.Density * w.Environment.RunGravity), 0.015);
        }

        /// <summary>A run taken back measures the same again: the measurement under way, its filter and its noise are the run's.</summary>
        [Fact]
        public void ARunTakenBackMeasuresTheSameAgain()
        {
            var (package, names) = Drawn("circuit", "Barometer", "bmp280");
            string dir = Path.Combine(Path.GetTempPath(), "robotwin-olcum-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "masa.rwproj");
                package.Save(path);
                using var s = new ApiSession();
                s.Call("circuit.open", new JsonObject { ["path"] = path });
                s.Call("circuit.run", new JsonObject());
                string On()
                {
                    s.Call("sim.step", new JsonObject { ["dt"] = 0.01, ["steps"] = 53 });
                    return s.Call("serial.read", new JsonObject())!.ToJsonString() + s.Call("sensor.read", new JsonObject { ["name"] = names[0] })!.ToJsonString();
                }

                On();
                string at = (string)s.Call("sim.checkpoint", new JsonObject())!["id"]!;
                string first = On();
                s.Call("sim.checkpoint_restore", new JsonObject { ["id"] = at });
                Assert.Equal(first, On());
                Assert.Contains("pressure_pa", first, StringComparison.Ordinal);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        /// <summary>Switched off, it has nothing to say; on again, it starts from nothing.</summary>
        [Fact]
        public void WithoutItsSupplyItSaysNothing()
        {
            var (r, names) = Host("circuit", "Barometer", "bmp280");
            using (r)
            {
                Hear(r, 0.5);
                Assert.True((bool)r.Sensors.Read(names[0])["valid"]!);
                var chip = Assert.IsType<Bmp280>(r.I2cDevice(names[0]));
                foreach (var v in r.Compiled!.Circuit.Devices.OfType<RobotTwin.CoreSim.Analog.Devices.VoltageSource>()) v.Waveform = 0.0;
                Hear(r, 0.5);
                var off = r.Sensors.Read(names[0]);
                _out.WriteLine(off.ToJsonString());
                Assert.False(chip.Supplied);
                Assert.False((bool)off["valid"]!);
                Assert.False((bool)off["powered"]!);
                Assert.Null(chip.Last);
            }
        }

        /// <summary>The data log has each measurement once, beside what was round the chip then.</summary>
        [Fact]
        public void TheDataLogHasEachMeasurementOnce()
        {
            var w = World("Barometer", "bmp280");
            using var r = new WorldRunner(w);
            var log = new Sandbox.Sensing.SensorLog(w);
            r.Sensing!.Sensors.Published += log.Take;
            int read = Read(Hear(r, 1.2)).Count;
            var lines = log.Csv(w.Objects[1].Id)!.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            _out.WriteLine($"{read} readings; {lines.Length - 1} rows, the last {lines[^1]}");
            Assert.Equal("time_s,pressure_pa,temperature_c,true_pressure_pa,label", lines[0]);
            Assert.InRange(lines.Length - 1, read, read + 1);
            foreach (var row in lines.Skip(1).Select(l => l.Split(',')))
            {
                Assert.InRange(double.Parse(row[1], CultureInfo.InvariantCulture) - double.Parse(row[3], CultureInfo.InvariantCulture), -8, 8);
                Assert.Equal(r.PressureOf(w.Objects[1].Id), double.Parse(row[3], CultureInfo.InvariantCulture), 0.5);
                Assert.Equal("normal", row[4]);
            }
        }

        /// <summary>What they measured is recorded with the other sensors' readings.</summary>
        [Fact]
        public void TheirReadingsAreRecorded()
        {
            string path = Path.Combine(Path.GetTempPath(), "robotwin-olcum-" + Guid.NewGuid().ToString("N") + ".rwworld");
            using var s = new ApiSession();
            try
            {
                World("I2cPressure", "ms5611", "adxl375").Save(path);
                s.Call("world.load", new JsonObject { ["path"] = path });
            }
            finally
            {
                File.Delete(path);
            }

            s.Call("analysis.run", new JsonObject { ["seconds"] = 0.4, ["accuracy"] = "fast", ["rate"] = 100 });
            var sense = ((JsonArray)s.Call("analysis.channels", new JsonObject { ["prefix"] = "sense/", ["max"] = 5000 })!).ToList();
            foreach (var c in sense) _out.WriteLine(c!.ToJsonString().Substring(0, Math.Min(160, c.ToJsonString().Length)));
            Assert.Contains(sense, c => ((string)c!["name"]!).EndsWith("/pressure", StringComparison.Ordinal) && (string)c["unit"]! == "Pa");
            Assert.Contains(sense, c => ((string)c!["name"]!).EndsWith("/az", StringComparison.Ordinal));
        }
    }
}
