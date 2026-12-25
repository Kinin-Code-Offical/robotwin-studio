using System;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware;
using RobotTwin.CoreSim.Firmware.Devices;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[arac-hava] The sensors on a vehicle read the air it is in: a barometer its height, a chip's thermometer the arena's warmth.</summary>
    public class VehicleAirTests
    {
        private readonly ITestOutputHelper _out;

        public VehicleAirTests(ITestOutputHelper output) => _out = output;

        /// <summary>A bus read as a sketch makes it: the register's address, a repeated start, the bytes.</summary>
        private static byte[] Read(II2cDevice d, byte register, int count)
        {
            Assert.True(d.Start(false));
            d.Write(register);
            Assert.True(d.Start(true));
            var bytes = Enumerable.Range(0, count).Select(i => d.Read(i < count - 1)).ToArray();
            d.Stop();
            return bytes;
        }

        [Fact]
        public void AVehiclesBarometerClimbsWithItAndItsChipsAreAsWarmAsTheArena()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "Studio", "RobotWin.Studio", "Firmware"))) dir = dir.Parent;
            if (dir == null) return;   // repository layout not available
            var lib = PartLibrary.Default;
            var sch = VehicleTemplates.ObstacleAvoider(lib);
            var board = sch.Parts.First(p => lib.Get(p.PartId).Symbol == SymbolKind.Board);
            foreach (var (pin, at) in new[] { ("SDA", "A4"), ("SCL", "A5") }) VehicleTemplates.Tie(sch, lib, board, at, "BUS_" + pin);
            SchematicPart Chip(string id, int x)
            {
                var part = sch.AddPart(lib, id, new GridPoint(x, 200));
                foreach (var pin in new[] { "SDA", "SCL" }) VehicleTemplates.Tie(sch, lib, part, pin, "BUS_" + pin);
                return part;
            }

            var bmp = Chip("bmp280", 200);
            var mpu = Chip("gy-521", 260);
            sch.Assembly = AssemblyDocument.AutoConfigure(sch, lib, new AssemblyDocument { Kind = VehicleKind.Rover, Arena = "custom" });
            sch.Assembly.World = new WorldSpec { Width = 4, Depth = 4, AmbientC = -10 };
            var options = new RunnerOptions();
            options.FirmwareSearchPath.Add(Path.Combine(dir.FullName, "Studio", "RobotWin.Studio", "Firmware"));
            using var r = new VehicleRunner(sch, null, options);
            var chip = Assert.IsType<Mpu6050>(r.I2cDevice(mpu.RefDes));
            Assert.IsType<Bmp280>(r.I2cDevice(bmp.RefDes));
            r.Step(0.01);
            double floor = r.PressureOf(bmp.RefDes);
            r.Mechanics!.Body.Position += new Vec3(0, 0, 50);
            double up = r.PressureOf(bmp.RefDes);
            // the hydrostatic law of the standard troposphere, 50 m up from the ground
            double expected = 101325 * (1 - Math.Pow(1 - 0.0065 * 50 / 288.15, 9.80665 * 0.0289644 / (8.314462 * 0.0065)));
            _out.WriteLine($"{floor:F1} Pa on the floor, {up:F1} Pa 50 m up ({floor - up:F1}, {expected:F1} by the law); MPU-6050 at {chip.TemperatureC:F1} °C");
            Assert.InRange(floor - up, expected * 0.995, expected * 1.005);
            Assert.InRange(chip.TemperatureC, -10, -9.99);   // [arac-mpu] it has begun to warm up
            Assert.True(chip.Start(false));
            chip.Write(0x6B);
            chip.Write(0);   // out of its sleep, as every sketch does first
            chip.Stop();
            r.Step(0.02);
            var raw = Read(chip, 0x3B, 14);
            Assert.InRange((short)(raw[6] << 8 | raw[7]) / 340.0 + 36.53, -10.1, -9.9);   // TEMP_OUT as the data sheet reads it
        }

        /// <summary>An echo comes back at the speed of sound of the room the circuit is in, 20.05·√T.</summary>
        [Theory]
        [InlineData(-10)]
        [InlineData(25)]
        [InlineData(50)]
        public void AnEchoCrossesTheCircuitsOwnAir(double celsius)
        {
            var c = new AnalogCircuit();
            int vcc = c.Node("vcc"), trig = c.Node("trig"), echo = c.Node("echo");
            c.Add(new VoltageSource("V1", vcc, 0, 5.0));
            var pulse = c.Add(new VoltageSource("VT", trig, 0, 0.0));
            var sonar = c.Add(new UltrasonicSensor("U1", vcc, trig, echo, 0) { Distance = 1, RangeNoise = 0 });
            var sim = new AnalogSimulator(c, new AnalogOptions { AmbientTempC = celsius });
            sim.Initialize(InitialState.OperatingPoint);
            sim.Step(1e-4);
            pulse.Waveform = 5.0;
            sim.Step(12e-6);
            pulse.Waveform = 0.0;
            sim.Step(20e-3);
            _out.WriteLine($"{celsius} °C: {sonar.LastPulseWidth * 1e3:F4} ms");
            Assert.InRange(sonar.LastPulseWidth * 20.05 * Math.Sqrt(celsius + 273.15) / 2, 0.999, 1.001);
        }

        /// <summary>The same chip on a bench circuit in a cold room.</summary>
        [Fact]
        public void ACircuitsMotionSensorIsAsWarmAsItsRoom()
        {
            var lib = PartLibrary.Default;
            var sch = VehicleTemplates.ObstacleAvoider(lib);
            var board = sch.Parts.First(p => lib.Get(p.PartId).Symbol == SymbolKind.Board);
            var mpu = sch.AddPart(lib, "gy-521", new GridPoint(200, 200));
            foreach (var (pin, at) in new[] { ("SDA", "A4"), ("SCL", "A5") })
            {
                VehicleTemplates.Tie(sch, lib, board, at, "BUS_" + pin);
                VehicleTemplates.Tie(sch, lib, mpu, pin, "BUS_" + pin);
            }

            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "Studio", "RobotWin.Studio", "Firmware"))) dir = dir.Parent;
            if (dir == null) return;
            var options = new RunnerOptions();
            options.FirmwareSearchPath.Add(Path.Combine(dir.FullName, "Studio", "RobotWin.Studio", "Firmware"));
            using var r = new CircuitRunner(sch, null, options, 60);
            Assert.Equal(60, Assert.IsType<Mpu6050>(r.I2cDevice(mpu.RefDes)).TemperatureC, 6);
        }
    }
}
