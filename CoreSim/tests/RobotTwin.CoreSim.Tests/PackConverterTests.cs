using System;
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
    /// <summary>[usb-sarj] The converters inside battery packs draw what they give and lose; judged by the chips' sheets and a cell's measured capacities.</summary>
    public class PackConverterTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public PackConverterTests(ITestOutputHelper output) => _out = output;

        /// <summary>An IP2326 between a supply and a pack of so many volts.</summary>
        private static (AnalogSimulator Sim, PackConverter Charger) StepUp(double amperes, double pack, double ohms = 0)
        {
            var c = new AnalogCircuit();
            int usb = c.Node("usb"), at = c.Node("pack");
            c.Add(new VoltageSource("VUSB", usb, 0, new DcWaveform(5)) { SeriesResistance = ohms });
            c.Add(new VoltageSource("VPACK", at, 0, new DcWaveform(pack)));
            var charger = c.Add(new PackConverter("CHG", usb, 0, at, pack + 0.4)
            {
                CurrentLimit = amperes, Reach = 5, InputLoss = 0.14, QuiescentCurrent = 0.02, LeastInput = 4.55
            });
            var sim = new AnalogSimulator(c);
            sim.Initialize(InitialState.OperatingPoint);
            sim.Step(0.01);
            return (sim, charger);
        }

        private static (CompiledCircuit Compiled, AnalogSimulator Sim, Battery Cell, string Ref) Pack(string preset, double soc, bool usb, double load = 0)
        {
            var s = SpiceExportTests.Circuit("pack", (preset, FormattableString.Invariant($"soc={soc};usb={(usb ? "true" : "false")}"), "VB GND"),
                ("resistor", FormattableString.Invariant($"resistance={(load > 0 ? load : 1e6)};power=50"), "VB GND"));
            var compiled = CircuitCompiler.Compile(s, Lib);
            var sim = new AnalogSimulator(compiled.Circuit) { MaxSubstepsPerCall = 20_000 };
            sim.Initialize();
            string id = compiled.Circuit.Devices.OfType<Battery>().Single().Id;
            return (compiled, sim, compiled.Circuit.Find<Battery>(id)!, id);
        }

        [Theory]
        [InlineData(8.0, 1.0, 0.94)]
        [InlineData(8.0, 1.5, 0.92)]
        [InlineData(12.0, 1.0, 0.915)]
        public void AStepUpChargerIsAsEfficientAsItsSheet(double pack, double amperes, double sheet)
        {
            var (_, charger) = StepUp(amperes, pack);
            double given = charger.Vout * charger.Current, drawn = given + charger.Power;
            _out.WriteLine($"{pack} V at {charger.Current:F3} A: {charger.InputCurrent:F3} A from 5 V, {100 * given / drawn:F1} % (sheet {100 * sheet} %)");
            Assert.Equal(amperes, charger.Current, 6);
            Assert.Equal(5.0 * (charger.InputCurrent + 0.02), drawn, 6);
            Assert.InRange(given / drawn, sheet - 0.006, sheet + 0.006);
        }

        [Fact]
        public void ALithiumAaGivesLessTheHarderItIsDrawn()
        {
            // an XTAR AA gave 2120 mAh at 0.3 A, 1863 at 1 A and 1663 at 1.5 A (ChargerLAB)
            double Charge(double amperes)   // out of its pins, for a joule out of its chemistry
            {
                var (compiled, sim, cell, id) = Pack("bat-aa-usbc", 0.5, false, 1.47 / amperes);
                sim.Step(1);
                double before = cell.EnergyLeft, sum = 0;
                for (int i = 0; i < 50; i++)
                {
                    sim.Step(0.1);
                    sum += compiled.Circuit.Find<PackConverter>(id + ".REG")!.Current * 0.1;
                }

                _out.WriteLine($"{sum / 5:F3} A: {sum:F3} A·s for {before - cell.EnergyLeft:F3} J");
                return sum / (before - cell.EnergyLeft);
            }

            double gentle = Charge(0.3);
            Assert.InRange(Charge(1.0) / gentle, 1863.0 / 2120 - 0.03, 1863.0 / 2120 + 0.03);
            Assert.InRange(Charge(1.5) / gentle, 1663.0 / 2120 - 0.03, 1663.0 / 2120 + 0.03);
        }

        [Fact]
        public void ALithiumAaHoldsTheEnergyWrittenOnIt()
        {
            var (_, _, cell, _) = Pack("bat-aa-usbc", 1, false);
            Assert.InRange(cell.EnergyLeft / 3.6, 2500, 2750);   // mWh
        }

        [Theory]
        [InlineData("bat-18650-usbc", 1.0, 1.0)]
        [InlineData("bat-2s-usbc", 1.0, 1.70)]
        [InlineData("bat-aa-usbc", 0.35, 0.35)]
        [InlineData("bat-4aa-usbc", 0.35, 1.40)]
        public void WhatACableGivesGoesIntoTheCellsOrIsHeat(string preset, double charge, double drawn)
        {
            var (compiled, sim, cell, id) = Pack(preset, 0.5, true);
            sim.Step(0.5);
            var charger = compiled.Circuit.Find<PackConverter>(id + ".CHG")!;
            var usb = compiled.Circuit.Find<VoltageSource>(id + ".USB")!;
            var books = new CircuitBooks();
            books.Follow(sim);
            for (int i = 0; i < 100; i++) sim.Step(0.1);
            double given = 0, spent = 0, heat = 0;
            foreach (var row in books.All())
            {
                spent += row.Held;
                if (row.Device.Id.Contains('#')) continue;
                (given, spent, heat) = (given + row.Given, spent + row.Heat + row.Work, heat + row.Heat);
            }

            double into = cell.Voltage * -cell.Current, from = 5.0 * usb.Current;
            _out.WriteLine($"{preset}: {-cell.Current:F3} A into the cells for {charger.InputCurrent:F3} A from USB; {from:F3} W given, {into:F3} W into the cells, {heat / 10:F3} W heat; books apart by {given - spent:E2} J");
            Assert.InRange(-cell.Current, charge - 0.002, charge + 0.002);
            Assert.InRange(charger.InputCurrent, drawn - 0.02, drawn + 0.02);
            Assert.True(from > into, $"{from} W gives {into} W");
            Assert.InRange(given - spent, -1e-5, 1e-5);
        }

        [Fact]
        public void AnEmptyPackGetsATenthFirst()
        {
            var (compiled, sim, cell, id) = Pack("bat-18650-usbc", 0.0005, true);
            var charger = compiled.Circuit.Find<PackConverter>(id + ".CHG")!;
            sim.Step(0.1);
            Assert.True(charger.Trickles);
            Assert.InRange(-cell.Current, 0.0995, 0.1005);
            double seconds = 0.1, last = charger.Vout;
            while (charger.Trickles && seconds < 3600)
            {
                last = charger.Vout;
                sim.Step(1);
                seconds++;
            }

            sim.Step(1);
            _out.WriteLine($"the small current for {seconds:F0} s, until {last:F3} V ({100 * cell.StateOfCharge:F2} %); then {-cell.Current:F3} A at {charger.Vout:F3} V");
            Assert.InRange(last, 2.8, 2.9);
            Assert.InRange(-cell.Current, 0.995, 1.005);
            Assert.False(charger.Trickles);
        }

        [Theory]
        [InlineData("bat-18650-usbc", 0.1, 4.05)]
        [InlineData("bat-2s-usbc", 0.2, 8.0)]
        public void AFullPackIsLeftAloneUntilItsVoltageHasFallen(string preset, double end, double again)
        {
            var (compiled, sim, cell, id) = Pack(preset, 0.98, true);
            var charger = compiled.Circuit.Find<PackConverter>(id + ".CHG")!;
            double last = 0, seconds = 0;
            while (!charger.IsFull && seconds < 1800)
            {
                last = charger.Current;
                sim.Step(0.5);
                seconds += 0.5;
            }

            _out.WriteLine($"{preset}: full after {seconds} s, at {last:F3} A, {100 * cell.StateOfCharge:F2} %");
            Assert.True(charger.IsFull);
            Assert.InRange(last, 0.3 * end, end + 0.01);
            sim.Step(5);
            Assert.True(charger.IsFull);
            Assert.True(Math.Abs(cell.Current) < 1e-3);
            cell.StateOfCharge = 0.70;   // used meanwhile
            sim.Step(1);
            Assert.True(cell.Voltage < again + 0.1);
            Assert.False(charger.IsFull);
            Assert.InRange(-cell.Current, 0.995, 1.005);
        }

        [Theory]
        [InlineData(0.05)]
        [InlineData(0.25)]
        [InlineData(1.0)]
        [InlineData(5.0)]
        [InlineData(50.0)]
        public void AWeakSupplyIsNotPulledDown(double ohms)
        {
            var (sim, charger) = StepUp(1.5, 8.0, ohms);
            _out.WriteLine($"behind {ohms} Ω: {charger.Vin:F3} V, {charger.InputCurrent:F4} A in, {charger.Current:F4} A out");
            Assert.True(sim.Statistics.Converged);
            Assert.InRange(charger.Vin, ohms > 20 ? 3.0 : 4.54, 5.0);
            Assert.Equal((5 - charger.Vin) / ohms, charger.InputCurrent + charger.Vin * 0.02 / 5, 4);
            Assert.InRange(charger.Power, 0, 1.2);
            if (ohms <= 0.05) Assert.Equal(1.5, charger.Current, 4);
            else Assert.True(charger.Current < 1.5);
        }

        [Fact]
        public void AChargingPackHasNoFindings()
        {
            foreach (string preset in new[] { "bat-18650-usbc", "bat-2s-usbc", "bat-aa-usbc", "bat-4aa-usbc" })
            {
                var s = SpiceExportTests.Circuit("pack", (preset, "soc=0.5;usb=true", "VB GND"), ("resistor", "resistance=100;power=50", "VB GND"));
                using var r = new CircuitRunner(s, null, new RunnerOptions { Firmware = false }, 25);
                for (int i = 0; i < 20; i++) r.Step(0.1);
                var found = r.Diagnose().Where(d => d.Severity != DiagnosisSeverity.Info && d.Code != "NO_GROUND").Select(d => d.Code + ": " + d.Detail).ToArray();
                Assert.True(found.Length == 0, preset + ": " + string.Join(" | ", found));
            }
        }

        [Fact]
        public void APackChargedInAWorldKeepsItsEnergy()
        {
            var w = new WorldDocument();
            var bat = w.AddComponent(Lib, "bat-2s-usbc", new WorldPose { Z = 0.05 });
            bat.IsStatic = true;
            bat.Parameters["soc"] = "0.4";
            bat.Parameters["usb"] = "true";
            using var r = new WorldRunner(w, new RunnerOptions { Library = Lib, Firmware = false });
            for (int i = 0; i < 20; i++) r.Step(0.05);
            r.Physics!.Energy.Reset();
            for (int i = 0; i < 100; i++) r.Step(0.05);
            foreach (var row in r.Physics.EnergyBalance())
            {
                _out.WriteLine($"{row.Account}: in {row.In:F4}, out {row.Out:F4}, unaccounted {row.Unaccounted:E2}");
                Assert.InRange(row.Unaccounted, -1e-3, 1e-3);
            }
        }
    }
}
