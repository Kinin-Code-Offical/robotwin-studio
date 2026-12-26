using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[cip-besleme] A board's chip against its datasheet's highest supply: told above it, burnt out well above it, its program with it.</summary>
    public class ChipSupplyTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;

        /// <summary>A chip alone on a source behind a tenth of an ohm, stepped a tenth of a millisecond at a time.</summary>
        private static (AnalogSimulator Sim, ChipLoad Chip) OnSource(Waveform volts, bool damage = true)
        {
            var c = new AnalogCircuit();
            int rail = c.Node("rail");
            c.Add(new VoltageSource("V1", rail, 0, volts) { SeriesResistance = 0.1 });
            var chip = c.Add(new ChipLoad("U1.CORE", rail, 0, 5, 0.045) { Chip = "ATmega328P", MaxSupply = 6 });
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-4, EnableDamage = damage });
            sim.Initialize();
            return (sim, chip);
        }

        [Theory]
        [InlineData(5.0, false)]
        [InlineData(6.5, false)]    // over the sheet's 6.0 V, not yet by the margin it gives in at
        [InlineData(6.8, false)]
        [InlineData(7.1, true)]
        [InlineData(12.0, true)]
        public void AChipGivesInWellAboveItsHighestSupply(double volts, bool burns)
        {
            var (sim, chip) = OnSource(new DcWaveform(volts));
            for (int i = 0; i < 100; i++) sim.Step(1e-4);
            Assert.Equal(burns, chip.IsFailed);
            if (!burns)
            {
                Assert.Equal(volts / (0.1 + 5 / 0.045) * 5 / 0.045, chip.SupplyVoltage, 6);
                return;
            }

            // what is left of it: ten ohms behind the source's tenth
            Assert.Equal(EventCodes.ChipOvervoltage, chip.FailureCode);
            Assert.Equal(volts * 10 / 10.1, chip.SupplyVoltage, 6);
            Assert.Equal(volts / 10.1, chip.SupplyCurrent, 6);
        }

        /// <summary>An ordinary 5 V is 83 % of what an ATmega328P may have: near its limit by nature, so no layer of the sheet warns of it.</summary>
        [Fact]
        public void ItsOrdinarySupplyIsNearItsLimitByNature()
        {
            var (sim, chip) = OnSource(new DcWaveform(5));
            for (int i = 0; i < 100; i++) sim.Step(1e-4);
            var supply = Assert.Single(CircuitDiagnostics.Stresses(chip), s => s.Key == "VDD");
            Assert.InRange(supply.Ratio, 0.8, 0.85);
            Assert.True(CircuitDiagnostics.NearByNature(chip, "VDD"));
            Assert.False(CircuitDiagnostics.NearByNature(chip, "T"));
            Assert.False(CircuitDiagnostics.NearByNature(new Resistor("R1", 1, 0, 100), "P"));
        }

        [Fact]
        public void AShortSpikeDoesNotBurnIt()
        {
            // 12 V for 0.6 ms in every 10 ms; then for 1.5 ms
            foreach (var (wide, burns) in new[] { (0.6e-3, false), (1.5e-3, true) })
            {
                var (sim, chip) = OnSource(new PulseWaveform(5, 12, 10e-3, wide, 2e-3, 1e-6, 1e-6));
                for (int i = 0; i < 400; i++) sim.Step(1e-4);
                Assert.Equal(burns, chip.IsFailed);
            }
        }

        [Fact]
        public void WithoutDamageItGoesOn()
        {
            var (sim, chip) = OnSource(new DcWaveform(12), false);
            for (int i = 0; i < 100; i++) sim.Step(1e-4);
            Assert.False(chip.IsFailed);
        }

        private static JsonNode Ok(ApiSession s, string method, string p = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + p.Replace('\'', '"') + "}")!)!;
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        /// <summary>A burnt chip's program is over in a circuit, on a vehicle and in a world, with its pins let go; a new board starts it anew.</summary>
        [Theory]
        [InlineData("{'example':'arduino-blink'}")]
        [InlineData("{'example':'obstacle-avoider'}")]
        [InlineData("{'example':'servo-arm','world':true}")]
        public void ABurntChipsProgramStopsInEveryHost(string host)
        {
            using var s = new ApiSession();
            Ok(s, "world.load", host);
            string board = s.Runner!.Boards.First(x => x.Mcu == "atmega328p").RefDes;
            string hex = System.IO.File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", "button-count.hex"));
            Ok(s, "firmware.set", "{'board':'" + board + "','hex':" + JsonValue.Create(hex)!.ToJsonString() + "}");
            Ok(s, "world.reset");
            Ok(s, "sim.step", "{'dt':0.01,'steps':20}");
            var program = s.Runner!.Boards.First(x => x.RefDes == board).Avr!;
            var chip = s.Runner.Compiled!.Device<ChipLoad>(board + ".CORE")!;
            Assert.False(program.InBrownOut || program.Mcu.HoldReset || chip.IsFailed);
            Assert.InRange(chip.SupplyVoltage, 4.5, 5.2);

            chip.MaxSupply = 3;   // as though it had been given twice what it stands
            Ok(s, "events.poll");
            Ok(s, "sim.step", "{'dt':0.01,'steps':5}");
            Assert.True(chip.IsFailed && program.InBrownOut && program.Mcu.HoldReset);
            Assert.Contains(Ok(s, "events.poll").AsArray(), e => (string?)e!["code"] == EventCodes.ChipOvervoltage && ((string)e["source"]!).StartsWith(board, StringComparison.Ordinal));
            Assert.Contains(Ok(s, "circuit.diagnose")["findings"]!.AsArray(), f => (string)f!["title"]! == board + " was damaged: microcontroller burnt out");
            Assert.All(s.Runner.Compiled.DevicesOf(board).OfType<DigitalPin>(), pin => Assert.True(pin.Mode == PinMode.Input));

            chip.MaxSupply = 6;
            Assert.Equal("burnt", Power());
            Assert.StartsWith((string)Ok(s, "circuit.repair")["repaired"]!.AsArray().Single()!, board, StringComparison.Ordinal);   // a world's by its object
            Ok(s, "sim.step", "{'dt':0.01,'steps':5}");
            Assert.False(chip.IsFailed || program.InBrownOut || program.Mcu.HoldReset);
            Assert.Equal("on", Power());

            string? Power() => (string?)Ok(s, "sim.status")["boards"]!.AsArray().Single(b => (string)b!["refdes"]! == board)!["power"];
        }

        /// <summary>Each board with a supply on the pin the chip runs from: at a tenth over the highest supply it is told, at a third over it burns.</summary>
        [Theory]
        [InlineData("arduino-uno", "5V", "GND1", 6.0)]
        [InlineData("arduino-nano", "5V", "GND1", 6.0)]
        [InlineData("esp32-devkit-v1", "3V3", "GND1", 3.6)]
        [InlineData("esp32-devkitc", "3V3", "GND1", 3.6)]
        [InlineData("rpi-pico", "3V3", "GND1", 3.63)]
        [InlineData("rpi-pico-w", "3V3", "GND1", 3.63)]
        [InlineData("stm32-bluepill", "3V3", "GND1", 4.0)]
        [InlineData("stm32-nucleo-f401re", "3V3", "GND1", 4.0)]
        public void EveryBoardsChipHasItsSheetsLimit(string board, string pin, string ground, double max)
        {
            var part = Lib.Parts.Single(p => p.Id == board);
            string gnd = part.Pins.Any(p => p.Name == ground) ? ground : part.Pins.First(p => p.Name.StartsWith("GND", StringComparison.Ordinal)).Name;
            foreach (var (share, told, burnt) in new[] { (0.9, false, false), (1.07, true, false), (1.35, false, true) })
            {
                var sch = new Schematic();
                var u = sch.AddPart(Lib, board, new GridPoint(0, 0));
                u.Parameters["usb"] = "false";
                var v = sch.AddPart(Lib, "dc-source", new GridPoint(20, 0));
                v.Parameters["voltage"] = (max * share).ToString(System.Globalization.CultureInfo.InvariantCulture);
                sch.AddPart(Lib, "ground", new GridPoint(20, 10));
                ToleranceAndSourceTests.Tie(sch, v, "+", "RAIL");
                ToleranceAndSourceTests.Tie(sch, u, pin, "RAIL");
                ToleranceAndSourceTests.Tie(sch, v, "-", "GND");
                ToleranceAndSourceTests.Tie(sch, u, gnd, "GND");
                var compiled = CircuitCompiler.Compile(sch, Lib);
                var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-3, EnableDamage = true });
                sim.Initialize();
                var stress = new StressTracker();
                for (int i = 0; i < 100; i++)
                {
                    sim.Step(1e-3);
                    stress.Sample(compiled.Circuit, sim.Time);
                }

                var chip = compiled.DevicesOf(u.RefDes).OfType<ChipLoad>().Single();
                Assert.Equal(max, chip.MaxSupply, 9);
                Assert.Equal(burnt, chip.IsFailed);
                var found = CircuitDiagnostics.Analyze(sch, Lib, compiled, sim, stress);
                Assert.Equal(told, found.Any(d => d.Code == "OVER_RATING" && d.Title.Contains("mikrodenetleyici", StringComparison.Ordinal)));
                Assert.Equal(burnt, found.Any(d => d.Code == "FAILED" && d.Title == u.RefDes + " hasar gördü: mikrodenetleyici yandı"));
                foreach (var d in found) Assert.DoesNotContain("ı", d.InEnglish().Title + d.InEnglish().Detail + d.InEnglish().Suggestion, StringComparison.Ordinal);
            }
        }
    }
}
