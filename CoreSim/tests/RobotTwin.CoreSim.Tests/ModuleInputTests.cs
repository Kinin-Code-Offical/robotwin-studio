using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [giris-siniri] The pins of modules and gates, held to their chips' data sheets: twelve volts on an ADC's channel or a motor driver's input
    /// were a clean "high", and nothing was said.
    /// </summary>
    public class ModuleInputTests
    {
        private readonly ITestOutputHelper _out;

        public ModuleInputTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => SpiceExportTests.Library;

        private static double Feed(string part) => part switch { "bmp280" or "can-transceiver" => 3.3, "drv8833" => 9, "drv8825-stepper" => 12, _ => 5 };

        public static TheoryData<string> Parts
        {
            get
            {
                var all = new TheoryData<string>();
                foreach (string part in InputJunctions.Judged.Select(j => j.Part).Distinct()) all.Add(part);
                return all;
            }
        }

        private static (AnalogSimulator Sim, CompiledCircuit Compiled, Schematic Sheet, PinGuard Guard, StressTracker Stress) Bench(string part, string pin, string feed, string ground, double volts, double ohms, double seconds = 0.03)
        {
            var sheet = SpiceExportTests.Circuit("t", ("dc-source", FormattableString.Invariant($"voltage={Feed(part)};rs=0.01"), "SUP GND"), ("dc-source", FormattableString.Invariant($"voltage={volts};rs=0"), "SIG GND"),
                ("resistor", FormattableString.Invariant($"resistance={ohms};power=1000"), "SIG IN"), ("gnd", "", "GND"));
            string preset = Lib.FindPreset(part) != null ? part : Lib.Presets.First(p => p.PartId == part).Id;
            var u = sheet.AddPart(Lib, preset, new GridPoint(400, 200));
            u.RefDes = "U1";
            foreach (var (at, net) in new[] { (feed, "SUP"), (ground, "GND"), (pin, "IN") }) ToleranceAndSourceTests.Tie(sheet, u, at, net);
            var compiled = CircuitCompiler.Compile(sheet, Lib);
            Assert.Empty(compiled.Warnings);
            var devices = compiled.DevicesOf("U1");
            var guard = devices.OfType<InputPad>().SingleOrDefault()?.Guard ?? devices.OfType<DigitalPin>().Single(d => d.Pin == compiled.PinNode("U1", pin)).Guard!;
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-4, EnableDamage = true });
            sim.Initialize();
            var stress = new StressTracker();
            for (int k = 0; k < 3; k++)
            {
                sim.Step(seconds / 3);
                stress.Sample(compiled.Circuit, sim.Time);
            }

            return (sim, compiled, sheet, guard, stress);
        }

        /// <summary>
        /// Every pin of the table: at its supply it does nothing; through a resistor that lets half its current by nothing is told, at twice it is;
        /// straight on seven volts above its limit it burns, and its chip with it.
        /// </summary>
        [Theory]
        [MemberData(nameof(Parts))]
        public void EveryPinIsHeldToItsSheet(string part)
        {
            foreach (var (_, pin, feed, ground, of) in InputJunctions.Judged.Where(j => j.Part == part))
            {
                string vcc = feed ?? "VCC";
                double rail = feed == null ? 3.3 : Feed(part);
                var inside = Bench(part, pin, vcc, ground, Math.Min(rail, of.Highest(rail)), 100);
                Assert.Equal((0.0, 0.0, 0.0), (inside.Guard.Current, inside.Guard.OverTime, inside.Guard.UnderTime));

                bool drives = inside.Compiled.DevicesOf("U1").OfType<DigitalPin>().Any(d => d.Guard == inside.Guard);   // an interrupt line: what comes in goes to its driver
                if (drives)
                {
                }
                else if (of.ToSupply)
                {
                    foreach (double share in new[] { 0.5, 2.0 })
                    {
                        double amps = share * of.Rating, r = (24 - rail - PinProtection.Forward) / amps - PinProtection.Resistance;
                        var g = Bench(part, pin, vcc, ground, 24, r).Guard;
                        Assert.InRange(g.Current / amps, share > 1 ? 0.5 : 0, 1.02);   // what the module's own pull-up or pull-down takes is not in it
                        Assert.Equal(share > 1, g.OverTime > 0.02);
                    }

                    var below = Bench(part, pin, vcc, ground, -5, (5 - PinProtection.Forward) / (2 * of.Rating) - PinProtection.Resistance).Guard;
                    Assert.True(below.UnderTime > 0.02 || below.Current < -0.5 * of.Rating, $"{part} {pin}: {below.Current}");
                }
                else
                {
                    Assert.Equal(0, Bench(part, pin, vcc, ground, of.Highest(rail) - 0.2, 100).Guard.OverTime);
                    Assert.True(Bench(part, pin, vcc, ground, of.Highest(rail) + 0.5, 100).Guard.OverTime > 0.02);
                }

                var burnt = Bench(part, pin, vcc, ground, of.Highest(rail) + 7, 1);
                var gone = burnt.Compiled.DevicesOf("U1").Where(d => d.IsFailed && d.FailureCode == EventCodes.PinDriverBurnt).ToList();
                Assert.NotEmpty(gone);
                Assert.All(gone, d => Assert.Equal(FailureMode.Open, d.Failure));
                var found = CircuitDiagnostics.Analyze(burnt.Sheet, Lib, burnt.Compiled, burnt.Sim, burnt.Stress).Single(f => f.Code == "FAILED").InEnglish();
                if (pin == InputJunctions.Judged.First(j => j.Part == part).Pin) _out.WriteLine($"{part}.{pin}: {found.Detail} {found.Suggestion}");
                Assert.Contains("through its protection diode", found.Detail);
                Assert.Contains("divider", found.Suggestion);
            }
        }

        /// <summary>By hand: (12 − 5.6) / 1020 = 6.27 mA on a gate, within the 20 mA of its sheet; the same on an ADC's channel is not within a milliampere.</summary>
        [Theory]
        [InlineData("gate2", "A", "VCC", "GND", false)]
        [InlineData("mcp3008", "CH0", "VDD", "DGND", true)]
        public void TwelveVoltsThroughAKilohm(string part, string pin, string feed, string ground, bool told)
        {
            var b = Bench(part, pin, feed, ground, 12, 1000);
            Assert.Equal((12 - 5 - PinProtection.Forward) / 1020, b.Guard.Current, 2e-5);
            var found = CircuitDiagnostics.Analyze(b.Sheet, Lib, b.Compiled, b.Sim, b.Stress).Where(f => f.Code == "PIN_OVERVOLTAGE").Select(f => f.InEnglish()).ToList();
            Assert.Equal(told, found.Count == 1);
            if (!told) return;
            _out.WriteLine(found[0].Title + ": " + found[0].Detail);
            Assert.Contains("CH0 was at 5.7 V with its supply at 5.0 V: 6.27 mA", found[0].Detail);
        }

        /// <summary>A pin nothing is wired to has no pad; a chip whose pin burnt answers no more.</summary>
        [Fact]
        public void ABurntPinSilencesItsModule()
        {
            var b = Bench("bmp280", "SCL", "VCC", "GND", 12, 1);
            Assert.Equal("SCL", b.Compiled.DevicesOf("U1").OfType<InputPad>().Single().Name);
            Assert.True(b.Compiled.Burnt("U1"));
            Assert.Equal(0, b.Compiled.SupplyVoltage(b.Sim, "U1"));
            var gate = Bench("gate1", "A", "VCC", "GND", 12, 1);
            Assert.True(gate.Compiled.DevicesOf("U1").OfType<LogicGate>().Single().IsFailed);
            var whole = Bench("bmp280", "SCL", "VCC", "GND", 3.3, 1);
            Assert.False(whole.Compiled.Burnt("U1"));
        }

        /// <summary>
        /// An Uno's 5 V on a pin of a barometer fed with 3.3 V, 10 mA more on that rail: it is fed through the pin, the rail rises to 4.1 V, and on the
        /// bench and in a world, over cables, it is the same.
        /// </summary>
        [Fact]
        public void TheSameOnTheBenchAndInAWorld()
        {
            var sheet = new Schematic();
            var u = sheet.AddPart(Lib, "arduino-uno", new GridPoint(0, 0));
            var b = sheet.AddPart(Lib, "gy-bmp280", new GridPoint(400, 0));
            var load = sheet.AddPart(Lib, "resistor", new GridPoint(600, 0));
            load.Parameters["resistance"] = "330";
            var wires = new[] { ("3V3", "VCC", "V"), ("GND1", "GND", "GND"), ("5V", "CSB", "S") };
            foreach (var (from, to, net) in wires)
            {
                ToleranceAndSourceTests.Tie(sheet, u, from, net);
                ToleranceAndSourceTests.Tie(sheet, b, to, net);
            }

            ToleranceAndSourceTests.Tie(sheet, load, "A", "V");
            ToleranceAndSourceTests.Tie(sheet, load, "B", "GND");

            var world = new WorldDocument();
            var uno = world.AddComponent(Lib, "arduino-uno", new WorldPose { X = 0.1 });
            var bmp = world.AddComponent(Lib, "gy-bmp280", new WorldPose());
            foreach (var (from, to, _) in wires) world.Connect(new CableEnd { ObjectId = uno.Id, Pin = from }, new CableEnd { ObjectId = bmp.Id, Pin = to });

            var r1 = world.AddComponent(Lib, "resistor", new WorldPose { X = -0.05 });
            r1.Parameters["resistance"] = "330";
            world.Connect(new CableEnd { ObjectId = bmp.Id, Pin = "VCC" }, new CableEnd { ObjectId = r1.Id, Pin = "A" });
            world.Connect(new CableEnd { ObjectId = bmp.Id, Pin = "GND" }, new CableEnd { ObjectId = r1.Id, Pin = "B" });

            var amps = new List<double>();
            foreach (var r in new SimRunner[] { new CircuitRunner(sheet, null, new RunnerOptions { Library = Lib, Firmware = false }), new WorldRunner(world, new RunnerOptions { Library = Lib, Firmware = false }) })
            {
                using (r)
                {
                    r.Step(0.05);
                    var pad = r.Compiled!.Circuit.Devices.OfType<InputPad>().Single();
                    _out.WriteLine($"{r.GetType().Name}: {pad.Name} {pad.Voltage:0.000} V, {pad.Guard.Current * 1000:0.0} mA");
                    Assert.Equal("CSB", pad.Name);
                    Assert.True(pad.Guard.OverTime > 0.04);
                    Assert.False(pad.IsFailed);
                    amps.Add(pad.Guard.Current);
                }
            }

            Assert.Equal(0.0132, amps[0], 5e-4);
            Assert.Equal(amps[0], amps[1], 5e-4);
        }
    }
}
