using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[sargi-enduktans] A coil, a solenoid and an electromagnet have their inductance in a bare circuit too, the one a world gives them.</summary>
    public class CoilInductanceTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public CoilInductanceTests(ITestOutputHelper output) => _out = output;

        private static (CompiledCircuit Compiled, Coil Coil, SchematicPart Part) Driven(string preset, double volts)
        {
            var sch = new Schematic();
            var part = sch.AddPart(Lib, preset, new GridPoint(40, 0));
            var source = sch.AddPart(Lib, "dc-source", new GridPoint(0, 0));
            source.Parameters["voltage"] = volts.ToString(System.Globalization.CultureInfo.InvariantCulture);
            source.Parameters["rs"] = "0";
            var pins = Lib.Get(part.PartId).Pins.Select(p => p.Name).ToArray();
            VehicleTemplates.Tie(sch, Lib, source, "+", "P");
            VehicleTemplates.Tie(sch, Lib, source, "-", "GND");
            VehicleTemplates.Tie(sch, Lib, part, pins.Contains("+") ? "+" : "1", "P");
            VehicleTemplates.Tie(sch, Lib, part, pins.Contains("-") ? "-" : "2", "GND");
            VehicleTemplates.Tie(sch, Lib, sch.AddPart(Lib, "gnd", new GridPoint(0, 60)), "GND", "GND");
            var compiled = CircuitCompiler.Compile(sch, Lib);
            return (compiled, compiled.Circuit.Devices.OfType<Coil>().Single(), part);
        }

        /// <summary>Its current rises to 63 % in L/R, as an oscilloscope shows it.</summary>
        [Theory]
        [InlineData("coil-500", 1.0)]
        [InlineData("solenoid-b12-12v", 12.0)]
        [InlineData("electromagnet-p20-12v", 12.0)]
        public void ItsCurrentRisesWithItsTimeConstant(string preset, double volts)
        {
            var (compiled, coil, _) = Driven(preset, volts);
            double ohms = coil.Resistance, tau = coil.Inductance / ohms;
            _out.WriteLine($"{preset}: {ohms:0.0} Ω, {coil.Inductance * 1e3:0.00} mH, {tau * 1e3:0.000} ms");
            Assert.True(coil.Inductance > 1e-4, "it has none");
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = tau / 200 });
            sim.Initialize();
            double Rises()
            {
                double last = 0, at = 0;
                for (int i = 0; i < 1500; i++)
                {
                    sim.Step(tau / 200);
                    double now = Math.Abs(coil.Current), full = volts / coil.Resistance;
                    if (now >= full * (1 - Math.Exp(-1)))
                        return at + (full * (1 - Math.Exp(-1)) - last) / (now - last) * (sim.Time - at);
                    (last, at) = (now, sim.Time);
                }

                return double.NaN;
            }

            Assert.Equal(tau, Rises(), tau * 0.01);
        }

        /// <summary>Let go in a world, the bench's figure is the world's own at the start.</summary>
        [Theory]
        [InlineData("coil-500")]
        [InlineData("electromagnet-p20-12v")]
        public void TheBenchAndAWorldAgree(string preset)
        {
            double bench = Driven(preset, 0).Coil.Inductance;
            var w = new WorldDocument();
            var o = w.AddComponent(Lib, preset, new WorldPose { Z = 1 });
            o.IsStatic = true;
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            for (int i = 0; i < 5; i++) r.Step(0.01);
            double world = r.Compiled!.Circuit.Devices.OfType<Coil>().Single().Inductance;
            _out.WriteLine($"{preset}: {bench * 1e3:0.000} mH on the bench, {world * 1e3:0.000} mH in a world");
            Assert.Equal(world, bench, world * 0.05);
        }

        /// <summary>Switched by a transistor without a diode, a coil's spike is told as a motor's is; with one it is not.</summary>
        [Theory]
        [InlineData("solenoid-b12-12v", "+", "-")]
        [InlineData("electromagnet-p20-12v", "+", "-")]
        [InlineData("coil-500", "1", "2")]
        public void ASwitchedCoilWithoutADiodeIsTold(string preset, string plus, string minus)
        {
            var sch = new Schematic();
            var parts = new[] { "bat-3s-lipo", "irlz44n", preset }.Select((p, i) => sch.AddPart(Lib, p, new GridPoint(40 * i, 0))).ToArray();
            void Tie(SchematicPart p, string pin, string net) => VehicleTemplates.Tie(sch, Lib, p, pin, net);
            Tie(parts[0], "+", "VBAT");
            Tie(parts[0], "-", "GND");
            Tie(parts[1], "D", "D");
            Tie(parts[1], "S", "GND");
            Tie(parts[1], "G", "VBAT");
            Tie(parts[2], plus, "VBAT");
            Tie(parts[2], minus, "D");
            List<Diagnosis> Found() => CircuitDiagnostics.Analyze(sch, Lib, CircuitCompiler.Compile(sch, Lib));
            var said = Assert.Single(Found(), x => x.Code == "NO_FLYBACK");
            Assert.Equal(parts[2].RefDes, said.Parts[0]);
            Assert.Contains("coil", said.InEnglish().Detail, StringComparison.OrdinalIgnoreCase);
            var d = sch.AddPart(Lib, "1n5819", new GridPoint(160, 0));
            Tie(d, "A", "D");
            Tie(d, "K", "VBAT");
            Assert.DoesNotContain(Found(), x => x.Code == "NO_FLYBACK");
        }

        /// <summary>[qtr-tohum] Another tolerance seed is another array, the same one the same array.</summary>
        [Fact]
        public void ALineSensorsSeedChoosesItsEyes()
        {
            string Eyes(string? seed)
            {
                var w = new WorldDocument();
                var o = w.AddComponent(Lib, "qtr-8a-array", new WorldPose { Z = 0.004 });
                var feed = w.AddComponent(Lib, "psu-5v", new WorldPose { X = 0.2 });
                w.Connect(new CableEnd { ObjectId = feed.Id, Pin = "+" }, new CableEnd { ObjectId = o.Id, Pin = "VCC" });
                w.Connect(new CableEnd { ObjectId = feed.Id, Pin = "-" }, new CableEnd { ObjectId = o.Id, Pin = "GND" });
                o.IsStatic = feed.IsStatic = true;
                if (seed != null) o.Parameters["seed"] = seed;
                using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
                r.Step(0.02);
                var line = r.Sensing!.Sensors.OfKind<LineSensorReading>().Single();
                return string.Join(" ", line.Channels.Select(c => c.Photocurrent.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));
            }

            string own = Eyes(null);
            Assert.Equal(own, Eyes("8"));
            Assert.NotEqual(own, Eyes("9"));
            Assert.Equal(Eyes("9"), Eyes("9"));
        }

        /// <summary>[ikinci-imu] Two IMUs of one board, at the bus's two addresses, both move with it in a world.</summary>
        [Fact]
        public void BothImusOfABoardMoveWithIt()
        {
            var sch = new Schematic();
            var board = sch.AddPart(Lib, "arduino-uno", new GridPoint(0, 0));
            var imus = new[] { "0x68", "0x69" }.Select((a, i) =>
            {
                var m = sch.AddPart(Lib, "gy-521", new GridPoint(100, 60 * i));
                m.Parameters["address"] = a;
                return m;
            }).ToArray();
            foreach (var (pin, at) in new[] { ("SDA", "A4"), ("SCL", "A5"), ("VCC", "5V"), ("GND", "GND1") })
                foreach (var p in imus.Prepend(board))
                    VehicleTemplates.Tie(sch, Lib, p, p == board ? at : pin, "BUS_" + pin);
            var package = new ProjectPackage { Schematic = sch };
            package.Firmware.Add(new FirmwareSource
            {
                BoardRefDes = board.RefDes, FileName = "I2cMpu6050.ino.hex", Hex = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "I2cMpu6050.ino.hex"))
            });
            var w = new WorldDocument();
            w.Designs.Add(new WorldDesign { Id = "d1", Name = "Kart", Package = package });
            w.Objects.Add(new WorldObject { Id = "O1", Name = "Kart", Kind = WorldObjectKind.Board, DesignId = "d1", IsStatic = true, Pose = new WorldPose { Z = 1, Roll = 90 } });
            using var r = new WorldRunner(w);
            r.Step(0.2);
            foreach (var m in imus)
            {
                var chip = Assert.IsType<Firmware.Devices.Mpu6050>(r.I2cDevice("O1/" + m.RefDes));
                _out.WriteLine($"{m.RefDes}: {chip.AccelX:0.00} {chip.AccelY:0.00} {chip.AccelZ:0.00} m/s²");
                Assert.InRange(chip.AccelY, 8.5, 11);
                Assert.InRange(chip.AccelZ, -1.5, 1.5);
            }

            var felt = r.Sensing!.Sensors.OfKind<ImuReading>().ToList();   // each module's own reading, under its own name
            Assert.Equal(new[] { "O1/" + imus[0].RefDes, "O1/" + imus[1].RefDes }, felt.Select(i => i.ObjectId).OrderBy(id => id, StringComparer.Ordinal));
        }
    }
}
