using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    [Trait("Category", "Instruments")]
    public class DiagnosticsTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;

        private static void Tie(Schematic sch, SchematicPart part, string pin, string net) => ToleranceAndSourceTests.Tie(sch, part, pin, net);

        private static SchematicPart Add(Schematic sch, string preset, double x, double y = 0) => sch.AddPart(Lib, preset, new GridPoint(x, y));

        private static List<Diagnosis> Analyze(Schematic sch) => InEnglishToo(CircuitDiagnostics.Analyze(sch, Lib));

        /// <summary>[ariza-api] Each finding says all it says in English too.</summary>
        internal static List<Diagnosis> InEnglishToo(List<Diagnosis> found)
        {
            var still = new List<string>();
            foreach (var d in found)
            {
                var e = d.InEnglish();
                still.AddRange(new[] { e.Title, e.Detail, e.Suggestion }.Where(text => System.Text.RegularExpressions.Regex.IsMatch(text,
                    "[çğışöüÇĞİŞÖÜ]|\b(ve|ile|bir|yok|var|devre|gerilim|sigorta|pini|kart|en az|anma)\b")).Select(text => d.Code + ": " + text));
            }

            Assert.Empty(still);
            return found;
        }

        private static (List<Diagnosis> List, AnalogSimulator Sim, CompiledCircuit Compiled, StressTracker Stress) Simulate(Schematic sch, double seconds, bool damage = false)
        {
            var compiled = CircuitCompiler.Compile(sch, Lib);
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-3, EnableDamage = damage });
            sim.Initialize();
            var stress = new StressTracker();
            while (sim.Time < seconds - 1e-12)
            {
                sim.Step(Math.Min(5e-3, seconds - sim.Time));
                stress.Sample(compiled.Circuit, sim.Time);
            }

            return (InEnglishToo(CircuitDiagnostics.Analyze(sch, Lib, compiled, sim, stress)), sim, compiled, stress);
        }

        /// <summary>A stepper motor on a driver's carrier, 12 V for it and 5 V for its logic, and the wires given ("RST-SLP", "RST-VDD") on its reset and sleep pins.</summary>
        private static Schematic Stepper(string driver, string wires, string volts = "12", string imax = "", string motor = "nema17-17hs4401")
        {
            var sch = new Schematic();
            SchematicPart vm = Add(sch, "dc-source", 0), logic = Add(sch, "dc-source", 0, 40), u = Add(sch, driver, 40), m = Add(sch, motor, 80);
            vm.Parameters["voltage"] = volts;
            logic.Parameters["voltage"] = "5";
            if (imax.Length > 0) u.Parameters["imax"] = imax;
            Tie(sch, vm, "+", "VM");
            Tie(sch, vm, "-", "GND");
            Tie(sch, logic, "+", "V5");
            Tie(sch, logic, "-", "GND");
            var pins = Lib.Get(u.PartId)!.Pins.Where(p => p.X > 0).OrderBy(p => p.Y).Select(p => p.Name).ToArray();   // supply, ground, B, B, A, A, logic supply (or a fault's), ground
            Tie(sch, u, pins[0], "VM");
            Tie(sch, u, pins[1], "GND");
            foreach (var (pin, lead) in new[] { (pins[2], "B-"), (pins[3], "B+"), (pins[4], "A+"), (pins[5], "A-") })
            {
                Tie(sch, u, pin, "OUT" + pin);
                Tie(sch, m, lead, "OUT" + pin);
            }

            if (driver != "drv8825") Tie(sch, u, pins[6], "V5");
            foreach (string wire in wires.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string net = wire.EndsWith("VDD", StringComparison.Ordinal) ? "V5" : "RS";
                Tie(sch, u, wire.Substring(0, 3), net);
                if (net == "RS") Tie(sch, u, "SLP", net);
            }

            return sch;
        }

        /// <summary>
        /// [surucu-uyku] What a carrier does with RST and SLP left open is its chip's: an A4988 stays in reset until RST is wired (to the
        /// SLP beside it, which it pulls up), a DRV8825 pulls both down inside, a TMC2209 has neither. All three ran with nothing on them.
        /// </summary>
        [Theory]
        [InlineData("a4988", "", false, "RST")]
        [InlineData("a4988", "RST-SLP", true, null)]
        [InlineData("a4988", "RST-VDD", true, null)]
        [InlineData("drv8825", "", false, "RST, SLP")]
        [InlineData("drv8825", "RST-SLP", false, "RST, SLP")]
        [InlineData("drv8825", "RST-VDD", false, "SLP")]
        [InlineData("drv8825", "RST-VDD SLP-VDD", true, null)]
        [InlineData("tmc2209", "", true, null)]
        public void AStepperDriversOpenResetAndSleepPinsKeepItOff(string driver, string wires, bool runs, string? told)
        {
            var sch = Stepper(driver, wires);
            var (list, _, compiled, _) = Simulate(sch, 0.1);
            var chip = compiled.Circuit.Devices.OfType<StepperDriver>().Single();
            var motor = compiled.Circuit.Devices.OfType<StepperMotor>().Single();
            Assert.Equal(runs, chip.Enabled);
            Assert.InRange(Math.Abs(motor.CurrentA), runs ? 0.5 : 0, runs ? 1.5 : 1e-6);
            string part = sch.Parts.Single(p => p.PartId == Lib.Get(p.PartId)!.Id && MotionParts.IsDriver(p.PartId)).RefDes;
            var expected = told == null ? Array.Empty<string>() : new[] { $"{part}: {told} not connected" };
            Assert.Equal(expected, list.Where(d => d.Code == "DRIVER_ASLEEP").Select(d => d.InEnglish().Title));
            Assert.Equal(expected, Analyze(sch).Where(d => d.Code == "DRIVER_ASLEEP").Select(d => d.InEnglish().Title));   // and before it runs
        }

        /// <summary>
        /// [surucu-gerilim] A motor driver is held against the highest supply its data sheet runs it from: told above it, burnt 15 % above it.
        /// A TB6612FNG for 13.5 V drove a motor from 24 V without a word.
        /// </summary>
        [Theory]
        [InlineData("tb6612fng", 9, 14.5, 16)]
        [InlineData("tb6612-ch", 9, 14.5, 16)]
        [InlineData("l298n-ch", 24, 48, 54)]
        [InlineData("drv8833", 7.4, 11.5, 13)]
        [InlineData("a4988", 24, 37, 42)]
        [InlineData("drv8825", 24, 47, 53)]
        [InlineData("tmc2209", 12, 31, 35)]
        public void AMotorDriverKnowsTheHighestSupplyItTakes(string driver, double well, double tooHigh, double burns)
        {
            foreach (var (volts, told, broken) in new[] { (well, false, false), (tooHigh, true, false), (burns, false, true) })
            {
                string v = volts.ToString(System.Globalization.CultureInfo.InvariantCulture);
                Schematic sch;
                if (MotionParts.IsDriver(Lib.Get(Lib.FindPreset(driver)!.PartId)!.Id)) sch = Stepper(driver, driver == "tmc2209" ? "" : "RST-VDD SLP-VDD", v);
                else
                {
                    sch = new Schematic();
                    var (vm, u) = (Add(sch, "dc-source", 0), Add(sch, driver, 40));
                    vm.Parameters["voltage"] = v;
                    Tie(sch, vm, "+", "VM");
                    Tie(sch, vm, "-", "GND");
                    Tie(sch, u, "VM", "VM");
                    Tie(sch, u, "GND", "GND");
                }

                var (list, _, compiled, _) = Simulate(sch, 0.05, damage: true);
                Assert.Equal(told ? 1 : 0, list.Count(d => d.Code == "OVER_RATING" && d.Severity == DiagnosisSeverity.Error && d.InEnglish().Title.EndsWith("motor supply above its rating", StringComparison.Ordinal)));
                var failed = list.Where(d => d.Code == "FAILED").Select(d => d.InEnglish()).ToList();
                Assert.Equal(broken, failed.Count > 0);
                Assert.All(failed, d => Assert.StartsWith("Motor supply " + volts.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " V (at most ", d.Detail));
                Assert.All(failed, d => Assert.Equal("Lower the motor supply or use a higher-voltage driver. Then repair (replace) the part.", d.Suggestion));
            }
        }

        /// <summary>[pin-koruma] Five volts on an ESP32's pin are told, on an Uno's they are fine; so is a voltage under the ground.</summary>
        [Theory]
        [InlineData("esp32-devkit-v1", "IO4", "3V3", 3.3, 5, "PIN_OVERVOLTAGE")]
        [InlineData("esp32-devkit-v1", "IO4", "3V3", 3.3, 3.3, "")]
        [InlineData("arduino-uno", "D4", "5V", 5, 5, "")]
        [InlineData("arduino-uno", "D4", "5V", 5, 9, "PIN_OVERVOLTAGE")]
        [InlineData("arduino-uno", "D4", "5V", 5, -3, "PIN_BELOW_GROUND")]
        public void APinGivenMoreThanItsChipTakesIsTold(string board, string pin, string supplyPin, double supply, double volts, string code)
        {
            var sch = new Schematic();
            SchematicPart rail = Add(sch, "dc-source", 0), signal = Add(sch, "dc-source", 40), u = Add(sch, board, 80), r = Add(sch, "res-470", 160);
            rail.Parameters["voltage"] = supply.ToString(System.Globalization.CultureInfo.InvariantCulture);
            signal.Parameters["voltage"] = volts.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string ground = Lib.Get(u.PartId)!.Pins.First(p => p.Name.StartsWith("GND", StringComparison.Ordinal)).Name;
            Tie(sch, rail, "+", "VS");
            Tie(sch, rail, "-", "GND");
            Tie(sch, u, supplyPin, "VS");
            Tie(sch, u, ground, "GND");
            Tie(sch, signal, "+", "IN");
            Tie(sch, signal, "-", "GND");
            Tie(sch, r, "A", "IN");
            Tie(sch, r, "B", "P");
            Tie(sch, u, pin, "P");
            var found = Simulate(sch, 0.05).List.Where(d => d.Code.StartsWith("PIN_", StringComparison.Ordinal)).ToList();
            Assert.Equal(code.Length == 0 ? Array.Empty<string>() : new[] { code }, found.Select(d => d.Code));
            foreach (var d in found)
            {
                Assert.Equal(DiagnosisSeverity.Error, d.Severity);
                Assert.Contains("(" + pin + ")", d.Title);
                string expected = board != "arduino-uno" ? "Pin IO4 was at 5.0 V with its supply at 3.3 V; this pin takes at most 3.6 V."
                    : volts > 0 ? "Pin D4 was at 5.7 V with its supply at 5.0 V: 6.94 mA flowed through its protection diode into the supply; at most 1 mA should."
                    : "Pin D4 was at -0.7 V: 4.9 mA flowed through its protection diode; at most 1 mA should.";
                Assert.Equal(expected, d.InEnglish().Detail);
            }
        }

        /// <summary>[surucu-kisa] A driver whose outputs a wire joins: its current never reaches the motor. Nothing was said, before a run or after one.</summary>
        [Theory]
        [InlineData("a4988", "1A", "1B")]
        [InlineData("drv8825", "B1", "B2")]
        [InlineData("tmc2209", "A2", "B1")]
        public void ADriversJoinedOutputsAreTold(string driver, string a, string b)
        {
            var sch = Stepper(driver, driver == "a4988" ? "RST-SLP" : driver == "drv8825" ? "RST-VDD SLP-VDD" : "");
            Assert.DoesNotContain(Analyze(sch), d => d.Code == "PINS_JOINED");
            Tie(sch, sch.Parts[2], b, "OUT" + a);
            var told = Assert.Single(InEnglishToo(Analyze(sch)), d => d.Code == "PINS_JOINED").InEnglish();
            Assert.Equal((DiagnosisSeverity.Error, $"{sch.Parts[2].RefDes}: outputs {a} and {b} joined"), (told.Severity, told.Title));
        }

        /// <summary>
        /// [sinir-adim] A stepper motor and its driver are held against what they are made for: the phases' current against the motor's, the
        /// driver's junction against its shutdown, its supplies against what its chip starts from. They burnt without a word before.
        /// </summary>
        [Fact]
        public void AStepperMotorAndItsDriverAreHeldAgainstTheirRatings()
        {
            // 2 A on a motor wound for 1.0: each phase carries 1.41 A for good
            var (list, _, compiled, _) = Simulate(Stepper("a4988", "RST-SLP", imax: "2", motor: "nema17-17hs08"), 1.5);
            var over = list.Single(d => d.Code == "OVER_RATING" && d.Severity == DiagnosisSeverity.Error).InEnglish();
            Assert.EndsWith(": phase current above its rating", over.Title);
            Assert.Equal("Phase current 1.41 A, rated 1 A (141% used).", over.Detail);
            Assert.StartsWith("Lower the driver's current limit: ", over.Suggestion);
            Assert.DoesNotContain(Simulate(Stepper("a4988", "RST-SLP"), 1.5).List, d => d.Code is "OVER_RATING" or "DRIVER_NO_SUPPLY" or "DRIVER_NO_LOGIC" or "DRIVER_THERMAL" or "DRIVER_ASLEEP");

            var sch = Stepper("a4988", "RST-SLP");
            compiled = CircuitCompiler.Compile(sch, Lib);
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-4 });
            sim.Initialize();
            var chip = compiled.Circuit.Devices.OfType<StepperDriver>().Single();
            chip.Thermal.Reset(170);
            sim.Step(1e-3);
            Assert.False(chip.Enabled);
            Assert.Single(InEnglishToo(CircuitDiagnostics.Analyze(sch, Lib, compiled, sim)), d => d.Code == "DRIVER_THERMAL");

            Assert.Single(Simulate(Stepper("drv8825", "RST-VDD SLP-VDD", "7"), 0.05).List, d => d.Code == "DRIVER_NO_SUPPLY");

            // [surucu-uyanma] a supply that falls under what it runs from again and again, and one that holds
            Schematic Behind(string ohm)
            {
                var weak = Stepper("a4988", "RST-SLP", imax: "1");
                weak.Parts.Single(p => p.Parameters.TryGetValue("voltage", out var v) && v == "12").Parameters["rs"] = ohm;
                Tie(weak, Add(weak, "ecap-470u", 0, 80), "+", "VM");
                Tie(weak, weak.Parts.Last(), "-", "GND");
                return weak;
            }

            var dips = InEnglishToo(Simulate(Behind("30"), 0.3).List).Single(d => d.Code == "SUPPLY_DIPS").InEnglish();
            Assert.EndsWith(": supply dips", dips.Title);
            Assert.Matches(@"^Its motor supply fell below 8 V \d+ times; the driver turned its outputs off\.$", dips.Detail);
            Assert.DoesNotContain(Simulate(Behind("0.1"), 0.3).List, d => d.Code is "SUPPLY_DIPS" or "PINS_JOINED");
            var dark = Stepper("a4988", "RST-SLP");
            dark.Parts.Where(p => p.Parameters.TryGetValue("voltage", out var v) && v == "5").Single().Parameters["voltage"] = "2";
            Assert.Single(Simulate(dark, 0.05).List, d => d.Code == "DRIVER_NO_LOGIC");
        }

        /// <summary>
        /// [anahtar-regulator] A switching regulator says why its output is not what it is set to: nothing did. The buck for 5 V (LM2596) from 12 V
        /// is fine at 1 A; from 5 V it lacks headroom, from 4 V it doesn't start, at 6 A it is at its limit; past 40 V it is over its rating.
        /// </summary>
        [Theory]
        [InlineData("lm2596-module", 12, 5, "", 4.9, 5.1)]
        [InlineData("lm2596-module", 5, 5, "REG_DROPOUT", 3, 4.5)]
        [InlineData("lm2596-module", 4, 5, "REG_UNDERVOLTAGE", -0.1, 0.1)]
        [InlineData("lm2596-module", 12, 0.8, "REG_LIMIT", 2.5, 3)]
        [InlineData("lm2596-module", 43, 50, "OVER_RATING", 4.9, 5.1)]
        [InlineData("mt3608-module", 3.7, 10, "", 4.9, 5.1)]
        [InlineData("mt3608-module", 9, 10, "REG_PASSES", 8, 9)]
        public void ASwitchingRegulatorSaysWhyItsOutputIsNotWhatItIsSetTo(string module, double volts, double ohms, string code, double least, double most)
        {
            var sch = new Schematic();
            SchematicPart src = Add(sch, "dc-source", 0), u = Add(sch, module, 40), r = Add(sch, "res-470", 80);
            src.Parameters["voltage"] = volts.ToString(System.Globalization.CultureInfo.InvariantCulture);
            r.Parameters["resistance"] = ohms.ToString(System.Globalization.CultureInfo.InvariantCulture);
            r.Parameters["power"] = "100";
            Tie(sch, src, "+", "VIN");
            Tie(sch, src, "-", "GND");
            Tie(sch, u, "IN+", "VIN");
            Tie(sch, u, "IN-", "GND");
            Tie(sch, u, "OUT+", "VOUT");
            Tie(sch, u, "OUT-", "GND");
            Tie(sch, r, "A", "VOUT");
            Tie(sch, r, "B", "GND");
            var (list, sim, compiled, _) = Simulate(sch, 0.2);
            var conv = compiled.Circuit.Devices.OfType<SwitchingRegulator>().Single();
            Assert.InRange(conv.OutputVoltageNow, least, most);
            Assert.Equal(code.Length == 0 ? Array.Empty<string>() : new[] { code }, list.Where(d => d.Severity != DiagnosisSeverity.Info && (d.Code.StartsWith("REG_", StringComparison.Ordinal) || d.Severity == DiagnosisSeverity.Error)).Select(d => d.Code));
            conv.Thermal.Reset(170);
            sim.Step(1e-4);
            Assert.Single(InEnglishToo(CircuitDiagnostics.Analyze(sch, Lib, compiled, sim)), d => d.Code == "REG_THERMAL");
        }

        [Fact]
        public void LedStraightAcrossABatteryNeedsAResistor()
        {
            var sch = new Schematic();
            var bat = Add(sch, "bat-9v", 0);
            var led = Add(sch, "led5-red", 20);
            Tie(sch, bat, "+", "VBAT");
            Tie(sch, bat, "-", "GND");
            Tie(sch, led, "A", "VBAT");
            Tie(sch, led, "K", "GND");

            var d = Analyze(sch).Single(x => x.Code == "LED_NO_RESISTOR");
            Assert.Equal(DiagnosisSeverity.Error, d.Severity);
            Assert.Equal(led.RefDes, d.Parts[0]);
            Assert.Contains("390", d.Suggestion);
        }

        [Fact]
        public void LedWithASeriesResistorIsFine()
        {
            var sch = new Schematic();
            var bat = Add(sch, "bat-9v", 0);
            var r = Add(sch, "res-470", 20);
            var led = Add(sch, "led5-red", 40);
            Tie(sch, bat, "+", "VBAT");
            Tie(sch, bat, "-", "GND");
            Tie(sch, r, "A", "VBAT");
            Tie(sch, r, "B", "LA");
            Tie(sch, led, "A", "LA");
            Tie(sch, led, "K", "GND");

            var list = Simulate(sch, 0.05).List;
            Assert.DoesNotContain(list, x => x.Severity == DiagnosisSeverity.Error);
            Assert.DoesNotContain(list, x => x.Code == "LED_NO_RESISTOR");
        }

        [Fact]
        public void SupplyShortedThroughAFuseIsFound()
        {
            var sch = new Schematic();
            var psu = Add(sch, "psu-5v", 0);
            var f = Add(sch, "fuse-500mA", 20);
            Tie(sch, psu, "+", "VCC");
            Tie(sch, psu, "-", "GND");
            Tie(sch, f, "A", "VCC");
            Tie(sch, f, "B", "GND");

            var d = Analyze(sch).Single(x => x.Code == "SUPPLY_SHORT");
            Assert.Contains(psu.RefDes, d.Parts);
            Assert.Contains(f.RefDes, d.Parts);
        }

        [Fact]
        public void MultimeterAmpJackAcrossASupplyIsAShort()
        {
            var sch = new Schematic();
            var psu = Add(sch, "psu-5v", 0);
            var dmm = Add(sch, "dmm", 20);
            Tie(sch, psu, "+", "VCC");
            Tie(sch, psu, "-", "GND");
            Tie(sch, dmm, "A", "VCC");
            Tie(sch, dmm, "COM", "GND");

            Assert.Contains(Analyze(sch), x => x.Code == "SUPPLY_SHORT" && x.Parts.Contains(dmm.RefDes));
        }

        [Fact]
        public void ReversedElectrolyticAndReversedLed()
        {
            var sch = new Schematic();
            var psu = Add(sch, "psu-12v", 0);
            var c = Add(sch, "ecap-100u", 20);
            var led = Add(sch, "led5-green", 40);
            Tie(sch, psu, "+", "12V");
            Tie(sch, psu, "-", "GND");
            Tie(sch, c, "+", "GND");
            Tie(sch, c, "-", "12V");
            Tie(sch, led, "K", "12V");
            Tie(sch, led, "A", "GND");

            var list = Analyze(sch);
            Assert.Contains(list, x => x.Code == "CAP_REVERSED" && x.Parts[0] == c.RefDes);
            Assert.Contains(list, x => x.Code == "LED_REVERSED" && x.Parts[0] == led.RefDes);
        }

        [Fact]
        public void FloatingCmosInputsAndSwitchWithoutPullDown()
        {
            var sch = new Schematic();
            var psu = Add(sch, "psu-5v", -20);
            var u = Add(sch, "74hc00", 0);
            var sw = Add(sch, "toggle-spst", 20);
            Tie(sch, psu, "+", "5V");
            Tie(sch, psu, "-", "GND");
            Tie(sch, u, "VCC", "5V");
            Tie(sch, u, "GND", "GND");
            Tie(sch, u, "B", "IN_B");
            Tie(sch, sw, "A", "5V");
            Tie(sch, sw, "B", "IN_B");

            var list = Analyze(sch);
            var open = list.Single(x => x.Code == "FLOATING_INPUT" && x.Title.Contains(".A:"));
            Assert.Equal(u.RefDes, open.Parts[0]);
            var viaSwitch = list.Single(x => x.Code == "FLOATING_INPUT" && x.Title.Contains(".B:"));
            Assert.Contains(sw.RefDes, viaSwitch.Parts);
            Assert.Contains("açık", viaSwitch.Title);

            // A pull-down fixes the switched input.
            var r = Add(sch, "res-10000", 40);
            Tie(sch, r, "A", "IN_B");
            Tie(sch, r, "B", "GND");
            Assert.DoesNotContain(Analyze(sch), x => x.Code == "FLOATING_INPUT" && x.Title.Contains(".B:"));
        }

        [Fact]
        public void OverloadedResistorShowsNegativeMargin()
        {
            var sch = new Schematic();
            var psu = Add(sch, "psu-9v", 0);
            var r = Add(sch, "res-100", 20);
            Tie(sch, psu, "+", "9V");
            Tie(sch, psu, "-", "GND");
            Tie(sch, r, "A", "9V");
            Tie(sch, r, "B", "GND");

            var d = Simulate(sch, 0.1).List.Single(x => x.Code == "OVER_RATING" && x.Parts[0] == r.RefDes);
            Assert.Equal(DiagnosisSeverity.Error, d.Severity);
            Assert.InRange(d.MarginPercent!.Value, -240, -210);
            Assert.Contains("2 W", d.Suggestion);
        }

        [Fact]
        public void RegulatorWithoutHeadroomIsInDropout()
        {
            var sch = new Schematic();
            var psu = Add(sch, "psu-5v", 0);
            psu.Parameters["voltage"] = "6";
            var reg = Add(sch, "lm7805", 20);
            var load = Add(sch, "res-100", 40);
            Tie(sch, psu, "+", "VIN");
            Tie(sch, psu, "-", "GND");
            Tie(sch, reg, "IN", "VIN");
            Tie(sch, reg, "GND", "GND");
            Tie(sch, reg, "OUT", "5V");
            Tie(sch, load, "A", "5V");
            Tie(sch, load, "B", "GND");

            Assert.Contains(Analyze(sch), x => x.Code == "REG_DROPOUT" && x.Parts[0] == reg.RefDes);
            var dyn = Simulate(sch, 0.05).List.Single(x => x.Code == "REG_DROPOUT");
            Assert.Contains("6.0", dyn.Detail);
        }

        [Fact]
        public void MotorStallCurrentAboveDriverRatingAndMotorOnPin()
        {
            var sch = new Schematic();
            var drv = Add(sch, "tb6612-ch", 0);
            var m = Add(sch, "motor-25ga370", 20);
            Tie(sch, drv, "OUT", "M+");
            Tie(sch, m, "A", "M+");
            Tie(sch, m, "B", "GND");
            Tie(sch, drv, "GND", "GND");
            var d = Analyze(sch).Single(x => x.Code == "DRIVER_STALL");
            Assert.Equal(m.RefDes, d.Parts[0]);
            Assert.True(d.MarginPercent < 0);

            var sch2 = new Schematic();
            var uno = Add(sch2, "arduino-uno", 0);
            var m2 = Add(sch2, "motor-tt", 30);
            Tie(sch2, uno, "D9", "PWM");
            Tie(sch2, uno, "GND1", "GND");
            Tie(sch2, m2, "A", "PWM");
            Tie(sch2, m2, "B", "GND");
            Assert.Contains(Analyze(sch2), x => x.Code == "MOTOR_ON_PIN" && x.Parts[0] == m2.RefDes);
        }

        [Fact]
        public void TransistorSwitchedMotorWithoutFlybackDiode()
        {
            var sch = new Schematic();
            var bat = Add(sch, "bat-3s-lipo", 0);
            var q = Add(sch, "irlz44n", 20);
            var m = Add(sch, "motor-25ga370", 40);
            Tie(sch, bat, "+", "VBAT");
            Tie(sch, bat, "-", "GND");
            Tie(sch, m, "A", "VBAT");
            Tie(sch, m, "B", "D");
            Tie(sch, q, "D", "D");
            Tie(sch, q, "S", "GND");
            Tie(sch, q, "G", "VBAT");
            Assert.Contains(Analyze(sch), x => x.Code == "NO_FLYBACK" && x.Parts[0] == m.RefDes);

            var d = Add(sch, "1n5819", 60);
            Tie(sch, d, "A", "D");
            Tie(sch, d, "K", "VBAT");
            Assert.DoesNotContain(Analyze(sch), x => x.Code == "NO_FLYBACK");
        }

        [Fact]
        public void UnconnectedPinAndMissingGround()
        {
            var sch = new Schematic();
            var psu = Add(sch, "psu-5v", 0);
            var r = Add(sch, "res-1000", 20);
            Tie(sch, psu, "+", "VCC");
            Tie(sch, psu, "-", "RET");
            Tie(sch, r, "A", "VCC");

            var list = Analyze(sch);
            Assert.Contains(list, x => x.Code == "OPEN_PIN" && x.Title.StartsWith(r.RefDes + ".B"));
            Assert.Contains(list, x => x.Code == "NO_GROUND");
        }

        [Fact]
        public void BurnedResistorIsExplained()
        {
            var sch = new Schematic();
            var psu = Add(sch, "psu-9v", 0);
            var r = Add(sch, "res-10", 20);
            Tie(sch, psu, "+", "9V");
            Tie(sch, psu, "-", "GND");
            Tie(sch, r, "A", "9V");
            Tie(sch, r, "B", "GND");

            var (list, _, compiled, stress) = Simulate(sch, 20.0, damage: true);   // [paket-isi] 8 W into a quarter-watt body: some ten seconds
            var device = compiled.Device<Resistor>(r.RefDes)!;
            Assert.True(device.IsFailed);
            var d = list.Single(x => x.Code == "FAILED");
            Assert.Equal(r.RefDes, d.Parts[0]);
            Assert.Contains("anma", d.Detail);
            Assert.Contains("W", d.Detail);
            Assert.Contains("W'lık", d.Suggestion);
            string why = CircuitDiagnostics.ExplainFailure(compiled, device, stress);
            Assert.Contains("×", why);
        }

        [Fact]
        public void ExamplesOfTheStudioHaveNoErrors()
        {
            // The LED-and-button example drawn the same way as the Studio example.
            var sch = new Schematic();
            var bat = Add(sch, "bat-9v", 0);
            var sw = Add(sch, "tact-6mm", 20);
            var r = Add(sch, "res-470", 40);
            var led = Add(sch, "led5-red", 60);
            Tie(sch, bat, "+", "VBAT");
            Tie(sch, bat, "-", "GND");
            Tie(sch, sw, "A", "VBAT");
            Tie(sch, sw, "B", "S");
            Tie(sch, r, "A", "S");
            Tie(sch, r, "B", "LA");
            Tie(sch, led, "A", "LA");
            Tie(sch, led, "K", "GND");
            Assert.DoesNotContain(Simulate(sch, 0.05).List, x => x.Severity == DiagnosisSeverity.Error);
        }

        [Fact]
        public void StandardValuesRoundUp()
        {
            Assert.Equal(390, CircuitDiagnostics.StandardResistor(350), 6);
            Assert.Equal(1000, CircuitDiagnostics.StandardResistor(1000), 6);
            Assert.Equal(1200, CircuitDiagnostics.StandardResistor(1050), 6);
            Assert.Equal(0.5, CircuitDiagnostics.StandardPower(0.3), 9);
        }
            [Fact]
        public void RepairedPartComesBackCoolAndWorks()
        {
            var c = new AnalogCircuit();
            int vcc = c.Node("vcc");
            var src = c.Add(new VoltageSource("V1", vcc, 0, 9.0));
            var r = c.Add(new Resistor("R1", vcc, 0, 10.0) { PowerRating = 0.25 });
            var sim = new AnalogSimulator(c);
            sim.Initialize();
            sim.Step(1.0);
            Assert.True(r.IsFailed);

            // The cause is fixed (supply lowered to a safe level) and the part replaced.
            ((DcWaveform)src.Waveform).Level = 1.0;
            r.Repair();
            Assert.False(r.IsFailed);
            Assert.Equal(25.0, r.Thermal!.TemperatureC, 6);
            sim.Step(0.5);
            Assert.False(r.IsFailed);
            Assert.InRange(r.Current, 0.099, 0.101);
        }

        [Fact]
        public void PlacedMultimeterMeasuresSeriesCurrentFromTheSchematic()
        {
            var sch = new Schematic();
            var psu = Add(sch, "psu-5v", 0);
            var dmm = Add(sch, "dmm-ampere", 20);
            var r = Add(sch, "res-100", 40);
            Tie(sch, psu, "+", "VCC");
            Tie(sch, psu, "-", "GND");
            Tie(sch, dmm, "mA", "VCC");
            Tie(sch, dmm, "COM", "M");
            Tie(sch, r, "A", "M");
            Tie(sch, r, "B", "GND");
            var compiled = CircuitCompiler.Compile(sch, Lib);
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize();
            sim.Step(1.6);
            var meter = compiled.Device<RobotTwin.CoreSim.Instruments.Multimeter>(dmm.RefDes)!;
            Assert.Equal(RobotTwin.CoreSim.Instruments.MultimeterMode.DcCurrent, meter.Mode);
            Assert.Equal("mA", meter.Reading.Unit);
            Assert.InRange(meter.Reading.Value, 0.0485, 0.0496);
            Assert.DoesNotContain(Analyze(sch), x => x.Code == "SUPPLY_SHORT");
        }
    }
}
