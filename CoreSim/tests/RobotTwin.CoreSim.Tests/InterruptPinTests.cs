using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware;
using RobotTwin.CoreSim.Firmware.Devices;
using RobotTwin.CoreSim.Firmware.Esp32;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kesme-ucu] The modules' interrupt outputs (docs/gelistirici/tasarim/kesme-uclari.md): a message and a measurement interrupt the
    /// sketch once each, at the time the chip has them, and a line that nothing is wired to is not there.
    /// </summary>
    public class InterruptPinTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public InterruptPinTests(ITestOutputHelper output) => _out = output;

        private static FirmwareSource Program(string sketch, string board = "") => new FirmwareSource
        {
            BoardRefDes = board, FileName = sketch + ".ino.hex", Hex = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", sketch + ".ino.hex"))
        };

        private static void Wire(Schematic sch, SchematicPart part, string prefix, string pins)
        {
            foreach (var pair in pins.Split(' '))
            {
                var at = pair.Split(':');
                VehicleTemplates.Tie(sch, Lib, part, at[0], at[1] == "GND" || at[1].StartsWith("CAN", StringComparison.Ordinal) ? at[1] : prefix + at[1]);
            }
        }

        private string Hear(SimRunner r, double seconds)
        {
            for (double t = 0; t < seconds - 1e-9; t += 0.01) r.Step(0.01);
            string said = string.Concat(r.ReadSerial(null, true).Values);
            _out.WriteLine(string.Join(" | ", said.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).TakeLast(4)));
            return said;
        }

        // ================================================================ CAN

        /// <summary>Two Unos, a CAN module each: one sends a counted message every 3 ms, the other reads them.</summary>
        private static (Schematic, ProjectPackage) TwoNodes(bool looks, bool wired)
        {
            var sch = new Schematic();
            var package = new ProjectPackage { Schematic = sch };
            int i = 0;
            foreach (string node in new[] { "S_", "R_" })
            {
                var uno = sch.AddPart(Lib, "arduino-uno", new GridPoint(300 * i, 0));
                Wire(sch, uno, node, "5V:5V GND1:GND D10:CS D11:SI D12:SO D13:SCK" + (wired ? " D2:INT" : "") + (node == "S_" ? " D7:GND" : looks ? " D8:GND" : ""));
                Wire(sch, sch.AddPart(Lib, "mcp2515-tja1050", new GridPoint(300 * i++, 200)), node,
                    "VCC:5V GND:GND CS:CS SI:SI SO:SO SCK:SCK CANH:CANH CANL:CANL" + (wired ? " INT:INT" : ""));
                package.Firmware.Add(Program("CanInterrupt", uno.RefDes));
            }

            VehicleTemplates.Tie(sch, Lib, sch.AddPart(Lib, "gnd", new GridPoint(0, 60)), "GND", "GND");
            return (sch, package);
        }

        private sealed record Heard(int Reads, int Empty, int Twice, int Missed, int Last);

        private static Heard Counts(string said)
        {
            var w = said.Split('\n').Select(l => l.Trim().Split(' ')).Last(w => w.Length == 6 && w[0] == "R" && w[5].Length > 0);
            int At(int k) => int.Parse(w[k], CultureInfo.InvariantCulture);
            return new Heard(At(1), At(2), At(3), At(4), At(5));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void EveryMessageIsReadOnce(bool looks)
        {
            var (sch, package) = TwoNodes(looks, wired: true);
            using var r = new CircuitRunner(sch, package, new RunnerOptions());
            var heard = Counts(Hear(r, 1.05));
            Assert.InRange(heard.Reads, 280, 340);   // one in 3 ms
            Assert.Equal((0, 0, 0), (heard.Empty, heard.Twice, heard.Missed));   // INT low without a message, one read twice, one lost
        }

        private static string Source(string sketch)
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                string path = Path.Combine(dir.FullName, "CoreSim", "tests", "RobotTwin.CoreSim.Tests", "Fixtures", "I2cSketches", sketch, sketch + ".ino");
                if (File.Exists(path)) return File.ReadAllText(path);
            }

            throw new FileNotFoundException(sketch);
        }

        /// <summary>The same sketch on the boards that run on a HAL: they take a millisecond at a time, and hear their own reads as well.</summary>
        [Esp32Theory]
        [InlineData("esp32-devkitc", "3V3:5V GND1:GND IO5:CS IO23:SI IO19:SO IO18:SCK IO4:INT", "IO25:GND", "IO26:GND", true)]
        [InlineData("esp32-devkitc", "3V3:5V GND1:GND IO5:CS IO23:SI IO19:SO IO18:SCK IO4:INT", "IO25:GND", "IO26:GND", false)]
        [InlineData("rpi-pico", "3V3:5V GND:GND GP17:CS GP19:SI GP16:SO GP18:SCK GP15:INT", "GP14:GND", "GP13:GND", true)]
        public void OnAnEsp32AndAPicoToo(string preset, string pins, string sends, string looksPin, bool looks)
        {
            var sch = new Schematic();
            var package = new ProjectPackage { Schematic = sch };
            int i = 0;
            foreach (string node in new[] { "S_", "R_" })
            {
                var board = sch.AddPart(Lib, preset, new GridPoint(400 * i, 0));
                Wire(sch, board, node, pins + (node == "S_" ? " " + sends : looks ? " " + looksPin : ""));
                Wire(sch, sch.AddPart(Lib, "mcp2515-tja1050", new GridPoint(400 * i++, 300)), node,
                    "VCC:5V GND:GND CS:CS SI:SI SO:SO SCK:SCK INT:INT CANH:CANH CANL:CANL");
                package.Firmware.Add(new FirmwareSource { BoardRefDes = board.RefDes, FileName = "CanInterrupt.ino", Source = Source("CanInterrupt") });
            }

            VehicleTemplates.Tie(sch, Lib, sch.AddPart(Lib, "gnd", new GridPoint(0, 60)), "GND", "GND");
            using var r = new CircuitRunner(sch, package, new RunnerOptions { Esp32Builder = Esp32SketchCache.Builder(), Rp2040Builder = Esp32SketchCache.Builder(target: "rp2040") });
            var heard = Counts(Hear(r, 1.25));
            foreach (var e in r.DrainEvents().Where(e => e.Kind == RunnerEventKind.Warning)) _out.WriteLine(e.Message);
            Assert.InRange(heard.Reads, 200, 420);
            Assert.Equal((0, 0, 0), (heard.Empty, heard.Twice, heard.Missed));
        }

        [Fact]
        public void WithoutItsWireNothingInterruptsIt()
        {
            var (sch, package) = TwoNodes(looks: false, wired: false);
            using var r = new CircuitRunner(sch, package, new RunnerOptions());
            Assert.Equal(0, Counts(Hear(r, 0.35)).Reads);
            Assert.DoesNotContain(r.Compiled!.Circuit.Devices, d => d.Id.EndsWith(".INT", StringComparison.Ordinal));   // (what it drives would reach nothing)
        }

        /// <summary>The chip's INT falls as the frame ends on the bus and rises as the last flag is cleared, asked for or not.</summary>
        [Fact]
        public void TheControllersOutputHasTheFramesOwnTime()
        {
            double now = 0;
            var bus = new Firmware.Can.CanBus();
            void Spi(Mcp2515 m, params byte[] bytes)
            {
                m.Select(true);
                foreach (byte b in bytes) m.Transfer(b);
                m.Select(false);
            }

            Mcp2515 Node()
            {
                var m = new Mcp2515(bus, () => now);
                Spi(m, 0xC0);
                Spi(m, 0x02, Mcp2515.Cnf3, 0x02, 0x90, 0x00);
                Spi(m, 0x02, Mcp2515.RxB0Ctrl, 0x60);
                Spi(m, 0x02, Mcp2515.CanIntE, 0x03);
                Spi(m, 0x02, Mcp2515.CanCtrl, 0x00);
                return m;
            }

            var a = Node();
            var b = Node();
            var does = new List<(double Time, bool High)>();
            b.SignalUpto(0, does);
            does.Clear();
            Assert.True(b.SignalHigh);
            Spi(a, 0x40, 0x24, 0x60, 0, 0, 2, 1, 2);
            Spi(a, 0x81);
            double ends = new Firmware.Can.CanFrame { Id = 0x123, Dlc = 2, Data = new byte[] { 1, 2 } }.BitsOnWire() / 500e3;
            b.SignalUpto(ends - 1e-6, does);
            Assert.Empty(does);
            b.SignalUpto(1e-3, does);
            _out.WriteLine($"the frame ends at {ends * 1e6:F1} µs, INT falls at {does[0].Time * 1e6:F1}");
            var (time, high) = Assert.Single(does);
            Assert.False(high);
            Assert.InRange(time - ends, -1e-9, 1e-9);
            now = 1e-3;
            does.Clear();
            Spi(b, 0x92, 0, 0);
            b.SignalUpto(1e-3, does);
            Assert.Equal((1e-3, true), Assert.Single(does));
        }

        // ================================================================ measurements

        private static readonly string[] Bus = { "SDA:SDA", "SCL:SCL", "VCC:5V", "GND:GND" };

        private static (Schematic, ProjectPackage, SchematicPart Module) Sensor(string preset, string pin, string more = "", string uno = "")
        {
            var sch = new Schematic();
            var package = new ProjectPackage { Schematic = sch };
            var board = sch.AddPart(Lib, "arduino-uno", new GridPoint(0, 0));
            Wire(sch, board, "", "A4:SDA A5:SCL 5V:5V GND1:GND D2:INT" + uno);
            var module = sch.AddPart(Lib, preset, new GridPoint(300, 0));
            Wire(sch, module, "", string.Join(" ", Bus) + " " + pin + ":INT" + more);
            VehicleTemplates.Tie(sch, Lib, sch.AddPart(Lib, "gnd", new GridPoint(0, 60)), "GND", "GND");
            package.Firmware.Add(Program("DataReady", board.RefDes));
            return (sch, package, module);
        }

        private static (int Interrupts, int Read) Ready(string said)
        {
            var w = said.Split('\n').Select(l => l.Trim().Split(' ')).Single(w => w.Length == 3 && w[0] == "D");
            return (int.Parse(w[1], CultureInfo.InvariantCulture), int.Parse(w[2], CultureInfo.InvariantCulture));
        }

        /// <summary>A second of interrupts is the rate the sketch set: the gyro's 1 kHz over ten, 100 Hz, 75 Hz.</summary>
        [Theory]
        [InlineData("gy-521", "INT", "", 100)]   // a pulse of 50 µs each
        [InlineData("gy-521", "INT", " D7:GND", 100)]   // held low until the data is read, open drain
        [InlineData("adxl375", "INT1", "", 100)]
        [InlineData("gy-271", "DRDY", "", 75)]   // low for 250 µs each
        public void EveryMeasurementInterruptsOnce(string preset, string pin, string uno, int rate)
        {
            var (sch, package, _) = Sensor(preset, pin, uno: uno);
            using var r = new CircuitRunner(sch, package, new RunnerOptions());
            var (interrupts, read) = Ready(Hear(r, 1.3));
            Assert.InRange(interrupts, rate - 1, rate + 1);
            Assert.InRange(read, interrupts, interrupts * 1.15 + 2);   // (it counts those before the second too)
        }

        [Theory]
        [InlineData("", "68")]   // held low by the module
        [InlineData(" AD0:GND", "68")]
        [InlineData(" AD0:5V", "69")]
        public void AD0GivesTheAddressItsLastBit(string more, string address)
        {
            var (sch, package, module) = Sensor("gy-521", "INT", more);
            using var r = new CircuitRunner(sch, package, new RunnerOptions());
            string said = Hear(r, 0.1);
            Assert.Contains("A " + address, said, StringComparison.Ordinal);
            Assert.Contains(r.DrainEvents(), e => e.English?.Contains("0x" + address, StringComparison.Ordinal) == true);
        }

        [Fact]
        public void TwoOfThemAnswerOnOneLine()
        {
            var (sch, package, first) = Sensor("gy-521", "INT");
            var second = sch.AddPart(Lib, "gy-521", new GridPoint(600, 0));
            Wire(sch, second, "", string.Join(" ", Bus) + " AD0:5V");
            using var r = new CircuitRunner(sch, package, new RunnerOptions());
            Assert.InRange(Ready(Hear(r, 1.3)).Interrupts, 99, 101);
            Assert.Equal((0x68, 0x69), (r.I2cDevice(first.RefDes)!.Address, r.I2cDevice(second.RefDes)!.Address));
        }

        /// <summary>Without its supply the module lets go of the line; it does not hold the board's pin up through it.</summary>
        [Fact]
        public void AModuleWithoutSupplyLetsGo()
        {
            var (sch, package, module) = Sensor("gy-271", "DRDY");
            sch.Parts.Remove(module);
            var again = sch.AddPart(Lib, "gy-271", new GridPoint(600, 0));
            Wire(sch, again, "", "SDA:SDA SCL:SCL GND:GND DRDY:INT");
            using var r = new CircuitRunner(sch, package, new RunnerOptions());
            Hear(r, 0.05);
            Assert.Equal(PinMode.Input, r.Compiled!.Circuit.Find<DigitalPin>(again.RefDes + ".DRDY")!.Mode);
        }

        [Fact]
        public void ARunTakenBackIsInterruptedAsBefore()
        {
            string dir = Path.Combine(Path.GetTempPath(), "robotwin-kesme-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var (_, package) = TwoNodes(looks: true, wired: true);
                string path = Path.Combine(dir, "can.rwproj");
                package.Save(path);
                using var s = new ApiSession();
                s.Call("circuit.open", new JsonObject { ["path"] = path });
                s.Call("circuit.run", new JsonObject());
                string On()
                {
                    s.Call("sim.step", new JsonObject { ["dt"] = 0.01, ["steps"] = 25 });
                    return s.Call("serial.read", new JsonObject())!.ToJsonString();
                }

                On();
                string at = (string)s.Call("sim.checkpoint", new JsonObject())!["id"]!;
                string first = On();
                _out.WriteLine(first);
                s.Call("sim.checkpoint_restore", new JsonObject { ["id"] = at });
                Assert.Equal(first, On());
                Assert.Contains("R ", first, StringComparison.Ordinal);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        /// <summary>The same sensor on a cable in a world.</summary>
        [Fact]
        public void InAWorldTheCableCarriesIt()
        {
            var w = new WorldDocument();
            var uno = w.AddComponent(Lib, "arduino-uno", new WorldPose { X = 0, Y = 0, Z = 10 });
            uno.Firmware = Program("DataReady");
            uno.IsStatic = true;
            var imu = w.AddComponent(Lib, "gy-521", new WorldPose { X = 0, Y = 120, Z = 10 });
            imu.IsStatic = true;
            foreach (var (a, b) in new[] { ("5V", "VCC"), ("GND1", "GND"), ("A4", "SDA"), ("A5", "SCL"), ("D2", "INT"), ("3V3", "AD0") })
                w.Connect(new CableEnd { ObjectId = uno.Id, Pin = a }, new CableEnd { ObjectId = imu.Id, Pin = b });
            using var r = new WorldRunner(w, new RunnerOptions());
            string said = Hear(r, 1.3);
            Assert.Contains("A 69", said, StringComparison.Ordinal);
            Assert.InRange(Ready(said).Interrupts, 99, 101);
        }

        // ================================================================ the chips by themselves

        /// <summary>The pulses are 50 µs long, a sample period apart, and none is lost however long the look.</summary>
        [Theory]
        [InlineData(50e-6)]
        [InlineData(1e-3)]
        [InlineData(7.3e-3)]
        public void TheGyrosPulsesDoNotDependOnTheLook(double look)
        {
            double now = 0;
            var chip = new Mpu6050 { Clock = () => now };
            var does = new List<(double Time, bool High)>();
            chip.SignalUpto(0, does);
            void Put(byte register, byte value)
            {
                Assert.True(chip.Start(false));
                chip.Write(register);
                chip.Write(value);
                chip.Stop();
            }

            Put(Mpu6050.PwrMgmt1, 0);
            Put(Mpu6050.SmplrtDiv, 1);   // 8 kHz over two
            Put(Mpu6050.IntEnable, 1);
            Assert.Equal(4000, chip.SampleRate);
            for (now = 0; now < 0.1 - 1e-9; now += look) chip.SignalUpto(Math.Min(0.1, now + look), does);
            Assert.InRange(does.Count, 798, 800);
            for (int i = 0; i < does.Count; i++)
            {
                Assert.Equal(i % 2 == 0, does[i].High);
                Assert.Equal((i / 2 + 1) * 250e-6 + (i % 2) * 50e-6, does[i].Time, 9);
            }
        }

        [Fact]
        public void TheAccelerometerKeepsItsRateWhenLookedAtSeldom()
        {
            double now = 0;
            var chip = new Adxl375 { Clock = () => now };
            Assert.True(chip.Start(false));
            foreach (byte b in new byte[] { 0x2C, 0x0D, 0x08 }) chip.Write(b);   // 800 Hz, measuring
            chip.Stop();
            for (int ms = 0; ms <= 1000; ms++)
            {
                now = ms * 1e-3;
                chip.Update();
            }

            _out.WriteLine($"{chip.Samples} samples in a second");   // (looked at every millisecond it took 500)
            Assert.InRange(chip.Samples, 799, 802);
        }

        /// <summary>A single measurement is there after 6 ms; until then the registers hold what they held.</summary>
        [Fact]
        public void TheCompassTakesItsTime()
        {
            double now = 0;
            var chip = new Hmc5883l { Clock = () => now, FieldX = 0.3, Noise = 0 };
            byte Get(byte register)
            {
                chip.Start(false);
                chip.Write(register);
                chip.Start(true);
                byte v = chip.Read(false);
                chip.Stop();
                return v;
            }

            var does = new List<(double Time, bool High)>();
            chip.SignalUpto(0, does);
            chip.Start(false);
            chip.Write(0x02);
            chip.Write(0x01);
            chip.Stop();
            now = 5.9e-3;
            Assert.Equal((0, 0), (Get(3), Get(9) & 1));
            now = 6.1e-3;
            Assert.Equal(0, Get(9) & 1);   // being written
            now = 6.3e-3;
            Assert.Equal(1, Get(9) & 1);
            Assert.Equal(327, Get(3) << 8 | Get(4));   // 0.3 Ga at 1090 counts a gauss
            Assert.Equal(3, Get(2) & 3);   // idle again
            chip.SignalUpto(now, does);
            Assert.Equal(new[] { false, true }, does.Select(d => d.High));
            Assert.Equal(6e-3, does[0].Time, 9);
            Assert.Equal(6.25e-3, does[1].Time, 9);
        }
    }
}
