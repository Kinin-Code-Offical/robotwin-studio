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
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[ters-besleme] A part whose supply is wired the wrong way round.</summary>
    public class ReversedSupplyTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public ReversedSupplyTests(ITestOutputHelper output) => _out = output;

        /// <summary>A part between a source and the ground, its plus and minus pins as named.</summary>
        private static (AnalogSimulator Sim, CompiledCircuit Compiled, Schematic Sheet, string Ref) On(string part, string plus, string minus, double volts, double ohms = 0, bool reversed = true)
        {
            var sch = new Schematic();
            var u = sch.AddPart(Lib, part, new GridPoint(0, 0));
            if (u.PartId.StartsWith("arduino", StringComparison.Ordinal) || u.PartId.StartsWith("esp32", StringComparison.Ordinal) || u.PartId.StartsWith("rpi", StringComparison.Ordinal) ||
                u.PartId.StartsWith("stm32", StringComparison.Ordinal)) u.Parameters["usb"] = "false";
            var v = sch.AddPart(Lib, "dc-source", new GridPoint(40, 0));
            v.Parameters["voltage"] = volts.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string live = "LIVE";
            if (ohms > 0)
            {
                var r = sch.AddPart(Lib, "resistor", new GridPoint(40, 20));
                r.Parameters["resistance"] = ohms.ToString(System.Globalization.CultureInfo.InvariantCulture);
                r.Parameters["power"] = "100";
                ToleranceAndSourceTests.Tie(sch, r, "A", "SOURCE");
                ToleranceAndSourceTests.Tie(sch, r, "B", live);
                live = "SOURCE";
            }

            ToleranceAndSourceTests.Tie(sch, v, "+", live);
            ToleranceAndSourceTests.Tie(sch, v, "-", "GND");
            ToleranceAndSourceTests.Tie(sch, u, plus, reversed ? "GND" : "LIVE");
            ToleranceAndSourceTests.Tie(sch, u, minus, reversed ? "LIVE" : "GND");
            var compiled = CircuitCompiler.Compile(sch, Lib);
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize();
            return (sim, compiled, sch, u.RefDes);
        }

        private static List<Diagnosis> Told(Schematic sch, CompiledCircuit compiled, AnalogSimulator? sim) =>
            CircuitDiagnostics.Analyze(sch, Lib, compiled, sim).Where(d => d.Code is "SUPPLY_REVERSED" or "FAILED").ToList();

        /// <summary>
        /// [ters-fan] A brushless fan's own driver works one way: backwards it stands and is an open circuit (a 40 mm fan's data sheet says so of
        /// its protection). An active buzzer is silent. Both are told of, from the drawing and from the run, and neither of the right way round.
        /// </summary>
        [Theory]
        [InlineData("fan-4010-5v", 0.0)]
        [InlineData("fan-4010-5v", 10.0)]
        [InlineData("buzzer-5v", 0.0)]
        [InlineData("buzzer-5v", 10.0)]
        public void AFanOrABuzzerWiredBackwardsIsToldOf(string part, double ohms)
        {
            foreach (bool reversed in new[] { false, true })
            {
                var (sim, compiled, sch, id) = On(part, "+", "-", 5, ohms, reversed);
                for (int i = 0; i < 3000; i++) sim.Step(1e-3);
                var told = CircuitDiagnostics.Analyze(sch, Lib, compiled, sim).Where(d => d.Code == "PART_REVERSED").ToList();
                Assert.Equal(reversed ? 1 : 0, told.Count);
                Assert.Equal(reversed && ohms == 0 ? 1 : 0, CircuitDiagnostics.Analyze(sch, Lib, compiled, null).Count(d => d.Code == "PART_REVERSED"));
                if (reversed)
                {
                    var english = told[0].InEnglish();
                    _out.WriteLine($"{english.Title} | {english.Detail} | {english.Suggestion}");
                    Assert.Contains(id, english.Parts);
                    Assert.Contains("connected backwards", english.Title);
                    Assert.Contains("Connect the + lead", english.Suggestion);
                }

                switch (compiled.DevicesOf(id).Single())
                {
                    case Fan fan:
                        Assert.InRange(fan.Current, reversed ? 0 : 0.08, reversed ? 0 : 0.101);
                        Assert.InRange(fan.Speed, reversed ? 0 : 0.7 * fan.RatedSpeed, reversed ? 0 : fan.RatedSpeed);
                        double given = Math.Abs(compiled.Circuit.Devices.OfType<VoltageSource>().Single().Current);
                        Assert.InRange(given, reversed ? 0 : 0.08, reversed ? 1e-6 : 0.101);
                        break;
                    case Buzzer buzzer:
                        Assert.InRange(buzzer.Loudness, reversed ? 0 : 0.8, reversed ? 0 : 1);
                        break;
                    case var other:
                        Assert.Fail(other.GetType().Name);
                        break;
                }
            }
        }

        /// <summary>
        /// 0.7 V and an ohm on five volts: 4.3 A, 21.5 W into the ten thousandths of a joule a kelvin of its die. From 25 to 250 °C takes
        /// 0.11 s; what goes on to the air in that time is little.
        /// </summary>
        [Fact]
        public void AStiffSourceBurnsItInATenthOfASecond()
        {
            var (sim, compiled, sch, u) = On("oled-128x64", "VCC", "GND", 5);
            var diode = compiled.DevicesOf(u).OfType<SubstrateDiode>().Single();
            sim.Step(1e-3);
            Assert.InRange(diode.Current, -4.35, -4.25);
            while (!diode.IsFailed && sim.Time < 1) sim.Step(1e-3);
            _out.WriteLine($"burnt at {sim.Time * 1000:F0} ms");
            Assert.InRange(sim.Time, 0.100, 0.120);

            var e = Assert.Single(sim.DrainEvents(), x => x.Kind == AnalogEventKind.Failure);
            Assert.Equal(EventCodes.SupplyReversed, e.Code);
            _out.WriteLine(e.Message + " | " + e.English);
            sim.Step(0.01);
            Assert.InRange(diode.Current, -0.51, -0.49);   // what is left of it: ten ohms
            Assert.Equal(0, compiled.SupplyVoltage(sim, u));

            var told = Told(sch, compiled, sim);
            foreach (var d in told) _out.WriteLine($"{d.Code} {d.Title} | {d.Detail} | {d.Suggestion}\n   {d.InEnglish().Title} | {d.InEnglish().Detail} | {d.InEnglish().Suggestion}");
            Assert.Equal(new[] { "FAILED", "SUPPLY_REVERSED" }, told.Select(d => d.Code).OrderBy(c => c));
        }

        /// <summary>A source that gives no more than its limit does not heat it enough: a quarter of a watt, thirty degrees.</summary>
        [Fact]
        public void ALimitedSourceSparesIt()
        {
            var (sim, compiled, sch, u) = On("oled-128x64", "VCC", "GND", 5, ohms: 15);
            var diode = compiled.DevicesOf(u).OfType<SubstrateDiode>().Single();
            for (int i = 0; i < 1000; i++) sim.Step(0.01);
            double amps = 4.3 / 16, watts = amps * (0.7 + amps);
            _out.WriteLine($"{-diode.Current:F3} A, {diode.TemperatureC:F1} °C");
            Assert.InRange(-diode.Current, amps - 0.01, amps + 0.01);
            Assert.InRange(diode.TemperatureC, 25 + 0.9 * 120 * watts, 25 + 1.1 * 120 * watts);
            Assert.False(diode.IsFailed);
            Assert.Equal("SUPPLY_REVERSED", Assert.Single(Told(sch, compiled, sim)).Code);
        }

        public static TheoryData<string> Modules()
        {
            var data = new TheoryData<string>();
            foreach (var p in Lib.Presets.Where(p => p.PartId != null && Of(p.PartId) != null).Select(p => p.Id)) data.Add(p);
            return data;
        }

        /// <summary>The supply pins a part's own drawing has, by their names.</summary>
        private static (string Plus, string Minus)? Of(string part)
        {
            var def = Lib.Find(part);
            if (def == null || def.Symbol == SymbolKind.Board || def.Category == StandardParts.Instruments) return null;
            string? plus = new[] { "VCC", "VDD", "3V3", "VS", "VBAT", "VMOT", "VM", "12V", "IN+", "IN", "V+" }.FirstOrDefault(n => def.FindPin(n) != null);
            string? minus = new[] { "GND", "DGND", "V-", "IN-" }.FirstOrDefault(n => def.FindPin(n) != null);
            if (def.Id == "opamp") (plus, minus) = ("V+", "V-");
            return plus != null && minus != null ? (plus, minus) : null;
        }

        /// <summary>Every part of the library with a supply: told the wrong way round, burnt unless its input is guarded, and silent the right way round.</summary>
        [Theory]
        [MemberData(nameof(Modules))]
        public void EveryPartWithASupplyIsTold(string preset)
        {
            var (plus, minus) = Of(Lib.FindPreset(preset)!.PartId)!.Value;
            var right = On(preset, plus, minus, preset == "gy-bmp280" ? 3.3 : 5, reversed: false);   // [modul-rayi] it has no regulator
            for (int i = 0; i < 100; i++) right.Sim.Step(1e-3);
            Assert.DoesNotContain(Told(right.Sheet, right.Compiled, right.Sim), d => d.Code == "SUPPLY_REVERSED");
            Assert.All(right.Compiled.DevicesOf(right.Ref).OfType<SubstrateDiode>(), d => Assert.True(d.Current == 0 && d.HeatNow == 0));
            if (preset == "joystick-axis") return;   // two potentiometers

            var (sim, compiled, sheet, u) = On(preset, plus, minus, 5);
            Assert.Equal("SUPPLY_REVERSED", Assert.Single(Told(sheet, compiled, null)).Code);   // from the drawing
            for (int i = 0; i < 400; i++) sim.Step(1e-3);
            var told = Told(sheet, compiled, sim);
            bool guarded = preset is "drv8833" or "tb6612-ch" or "pir-hcsr501";
            Assert.Equal(guarded ? new[] { "SUPPLY_REVERSED" } : new[] { "FAILED", "SUPPLY_REVERSED" }, told.Select(d => d.Code).OrderBy(c => c));
            Assert.Equal(guarded ? DiagnosisSeverity.Warning : DiagnosisSeverity.Error, told.Single(d => d.Code == "SUPPLY_REVERSED").Severity);
        }

        /// <summary>A board's own inputs: the chip goes on its supply line, a regulator before it.</summary>
        [Theory]
        [InlineData("arduino-uno", "5V", "GND1", "mikrodenetleyici")]
        [InlineData("arduino-uno", "VIN", "GND1", "5 V regülatörü")]
        [InlineData("arduino-nano", "VIN", "GND1", "5 V regülatörü")]
        [InlineData("esp32-devkit-v1", "3V3", "GND1", "mikrodenetleyici")]
        [InlineData("esp32-devkit-v1", "VIN", "GND1", "3,3 V regülatörü")]
        [InlineData("stm32-bluepill", "3V3", "GND", "mikrodenetleyici")]
        [InlineData("rpi-pico", "VSYS", "GND", "3,3 V regülatörü")]
        public void ABoardLosesThePieceBehindThePin(string board, string plus, string minus, string piece)
        {
            var (sim, compiled, sheet, u) = On(board, plus, minus, 5);
            Assert.Contains(Told(sheet, compiled, null), d => d.Code == "SUPPLY_REVERSED");
            for (int i = 0; i < 500; i++) sim.Step(1e-3);
            var told = Told(sheet, compiled, sim);
            foreach (var d in told) _out.WriteLine($"{d.Code} {d.Title} | {d.Detail}");
            Assert.Contains(told, d => d.Code == "FAILED" && d.Title.Contains(piece) && d.Title.EndsWith("yandı", StringComparison.Ordinal));
            Assert.StartsWith(plus + " ucu, ", told.Single(d => d.Code == "SUPPLY_REVERSED").Detail, StringComparison.Ordinal);   // where it came in
        }

        /// <summary>A module burnt that way says nothing once it is fed the right way again, on the bench as in a world; a new one does.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ABurntModuleStaysSilentUntilItIsReplaced(bool world)
        {
            string[] parts = { "gps-neo6m", "gy-521" };
            var program = new FirmwareSource { FileName = "I2cMpu6050.ino.hex", Hex = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "I2cMpu6050.ino.hex")) };
            SimRunner r;
            string[] names;
            if (world)
            {
                var w = new WorldDocument();
                var uno = w.AddComponent(Lib, "arduino-uno", new WorldPose { Z = 0.1 });
                uno.Firmware = program;
                var source = w.AddComponent(Lib, "dc-source", new WorldPose { X = 0.1, Z = 0.1 });
                var modules = parts.Select((p, i) => w.AddComponent(Lib, p, new WorldPose { X = 0.2 + 0.05 * i, Z = 0.1 })).ToList();
                void Wire(WorldObject a, string pin, WorldObject b, string other) => w.Connect(new CableEnd { ObjectId = a.Id, Pin = pin }, new CableEnd { ObjectId = b.Id, Pin = other });
                Wire(source, "-", uno, "GND1");
                foreach (var m in modules)
                {
                    Wire(source, "+", m, "VCC");
                    Wire(source, "-", m, "GND");
                }

                Wire(uno, "A4", modules[1], "SDA");
                Wire(uno, "A5", modules[1], "SCL");
                foreach (var o in w.Objects) o.IsStatic = true;
                r = new WorldRunner(w);
                names = new[] { modules[0].Id + ".gps", modules[1].Id + ".imu" };
            }
            else
            {
                var sch = new Schematic();
                var board = sch.AddPart(Lib, "arduino-uno", new GridPoint(0, 0));
                var source = sch.AddPart(Lib, "dc-source", new GridPoint(60, 0));
                foreach (var (part, pin, net) in new[] { (board, "GND1", "GND"), (board, "A4", "SDA"), (board, "A5", "SCL"), (source, "+", "V"), (source, "-", "GND") }) VehicleTemplates.Tie(sch, Lib, part, pin, net);
                var modules = parts.Select((p, i) => sch.AddPart(Lib, p, new GridPoint(100, 40 * i))).ToList();
                foreach (var m in modules)
                {
                    VehicleTemplates.Tie(sch, Lib, m, "VCC", "V");
                    VehicleTemplates.Tie(sch, Lib, m, "GND", "GND");
                }

                VehicleTemplates.Tie(sch, Lib, modules[1], "SDA", "SDA");
                VehicleTemplates.Tie(sch, Lib, modules[1], "SCL", "SCL");
                var package = new ProjectPackage { Schematic = sch };
                program.BoardRefDes = board.RefDes;
                package.Firmware.Add(program);
                r = new CircuitRunner(sch, package, new RunnerOptions());
                names = modules.Select(m => m.RefDes).ToArray();
            }

            using (r)
            {
                var supply = r.Compiled!.Circuit.Devices.OfType<VoltageSource>().Single(v => v.Id.EndsWith(".V1", StringComparison.Ordinal) || v.Id == "V1" || v.Id.EndsWith("/V1", StringComparison.Ordinal));
                bool[] Told() => names.Select(n => (bool)r.Sensors.Read(n)["valid"]!).ToArray();
                r.Step(2.5);
                Assert.All(Told(), Assert.True);

                supply.Waveform = new DcWaveform(-5);
                r.Step(0.3);
                var burnt = r.DrainEvents().Where(e => e.Code == EventCodes.SupplyReversed).ToList();
                foreach (var e in burnt) _out.WriteLine($"{e.Time:F3} {e.Source}: {e.English}");
                Assert.Equal(2, burnt.Count);

                supply.Waveform = new DcWaveform(5);
                r.Step(1.2);
                Assert.All(names, n => Assert.False((bool)r.Sensors.Read(n)["powered"]!));

                foreach (var d in r.Compiled.Circuit.Devices.Where(d => d.IsFailed).ToList()) d.Repair();
                r.Step(2.5);
                Assert.All(Told(), Assert.True);
            }
        }
    }
}
