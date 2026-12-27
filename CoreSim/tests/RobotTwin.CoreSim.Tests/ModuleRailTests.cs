using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [modul-rayi] What a module's bus is pulled up to: a GY-521 fed with 5 V has its lines at the 3.3 V its own regulator makes (an ESP32 on
    /// it was told of a pin at 4.7 V); a GY-BMP280 of six pins has no regulator, and 5 V is more than its chip takes.
    /// </summary>
    public class ModuleRailTests
    {
        private readonly ITestOutputHelper _out;

        public ModuleRailTests(ITestOutputHelper output) => _out = output;

        private static (AnalogSimulator Sim, CompiledCircuit Compiled, Schematic Sheet) On(string board, string five, string module, string moduleNets)
        {
            var sheet = SpiceExportTests.Circuit("t", (module, "", moduleNets));
            var lib = SpiceExportTests.Library;
            var u = sheet.AddPart(lib, board, new GridPoint(400, 0));
            foreach (var (pin, net) in new[] { (five, "SUP"), (lib.Get(u.PartId).Pins.First(p => p.Name.StartsWith("GND", StringComparison.Ordinal)).Name, "GND"), (board.StartsWith("esp32", StringComparison.Ordinal) ? "IO21" : "A4", "SDA"), (board.StartsWith("esp32", StringComparison.Ordinal) ? "IO22" : "A5", "SCL") })
                ToleranceAndSourceTests.Tie(sheet, u, pin, net);
            var compiled = CircuitCompiler.Compile(sheet, lib);
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { EnableDamage = true });
            sim.Initialize();
            return (sim, compiled, sheet);
        }

        private const string Imu = "SUP GND SCL SDA - -", Baro = "SUP GND SCL SDA - -";

        [Theory]
        [InlineData("esp32-devkit-v1", "VIN")]
        [InlineData("arduino-uno", "5V")]
        [InlineData("esp32-devkit-v1", "3V3")]
        public void AnImuModulesBusIsAtItsOwnRail(string board, string feed)
        {
            var (sim, compiled, sheet) = On(board, feed, "gy-521", Imu);
            var stress = new StressTracker();
            for (int k = 0; k < 30; k++)
            {
                sim.Step(0.01);
                stress.Sample(compiled.Circuit, sim.Time);
            }

            double sda = sim.NodeVoltage(compiled.NodeByNet["SDA"]), vcc = sim.NodeVoltage(compiled.NodeByNet["SUP"]);
            var found = CircuitDiagnostics.Analyze(sheet, SpiceExportTests.Library, compiled, sim, stress);
            _out.WriteLine($"{board} {feed}: VCC {vcc:0.00} V, SDA {sda:0.00} V; {string.Join(", ", found.Select(f => f.Code))}");
            Assert.InRange(sda, 2.7, 3.35);
            Assert.True(sda <= vcc);
            Assert.DoesNotContain(found, f => f.Code == "PIN_OVERVOLTAGE");
        }

        [Fact]
        public void AnotherModulesPullUpsToFiveVoltsShareTheBus()
        {
            var sheet = SpiceExportTests.Circuit("t", ("dc-source", "voltage=5;rs=0.05", "SUP GND"), ("gy-521", "", Imu), ("resistor", "resistance=4.7k", "SUP SDA"), ("gnd", "", "GND"));
            var compiled = CircuitCompiler.Compile(sheet, SpiceExportTests.Library);
            var sim = new AnalogSimulator(compiled.Circuit);
            sim.Initialize();
            for (int k = 0; k < 20; k++) sim.Step(0.01);
            Assert.InRange(sim.NodeVoltage(compiled.NodeByNet["SCL"]), 3.25, 3.35);
            Assert.Equal(3.902, sim.NodeVoltage(compiled.NodeByNet["SDA"]), 2e-3);   // it would come to 4.15 V: the sensor's own diode holds it 0.6 V above its rail
            var pad = compiled.DevicesOf("U1").OfType<InputPad>().Single(d => d.Name == "SDA");
            Assert.Equal((5 - 3.902) / 4700 - (3.902 - 3.3) / 4700, pad.Guard.Current, 3e-6);   // a tenth of a milliampere: nothing to tell of
            Assert.Equal(0, pad.Guard.OverTime);
        }

        [Theory]
        [InlineData(3.3, null, null)]
        [InlineData(4.2, "SUPPLY_HIGH", "at most 3.6 V")]
        [InlineData(5.0, "FAILED", "at most 4.25 V")]
        public void ABarometerModuleTakesThreePointThreeVoltsOnly(double volts, string? code, string? says)
        {
            using var s = new ApiSession();
            s.Call("circuit.new", new JsonObject { ["name"] = "t" });
            s.Call("circuit.edit", new JsonObject
            {
                ["ops"] = new JsonArray(
                    new JsonObject { ["op"] = "add_part", ["part"] = "dc-source", ["ref"] = "V1", ["params"] = new JsonObject { ["voltage"] = volts, ["rs"] = 0.05 } },
                    new JsonObject { ["op"] = "add_part", ["part"] = "gy-bmp280", ["ref"] = "U1" },
                    new JsonObject { ["op"] = "add_part", ["part"] = "gnd", ["ref"] = "G1" },
                    new JsonObject { ["op"] = "connect", ["a"] = "V1.+", ["b"] = "U1.VCC" },
                    new JsonObject { ["op"] = "net", ["name"] = "GND", ["pins"] = new JsonArray("V1.-", "U1.GND", "G1.GND") })
            });
            s.Call("circuit.run", new JsonObject { ["firmware"] = false });
            s.Call("sim.step", new JsonObject { ["dt"] = 0.01, ["steps"] = 50 });
            var found = s.Call("circuit.diagnose", new JsonObject())["findings"]!.AsArray().Where(f => (string)f!["severity"]! != "info").ToList();
            _out.WriteLine($"{volts} V: " + string.Join("\n", found.Select(f => f!.ToJsonString())));
            if (code == null) Assert.Empty(found);
            else Assert.Contains(found, f => (string)f!["code"]! == code && ((string)f["detail"]!).Contains(says!, StringComparison.Ordinal));
        }
    }
}
