using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[schmitt] [kapi-akimi] A 74HC gate's inputs and output against its sheet: the 74HC14's two thresholds, and the most an output may give.</summary>
    public class LogicGateLimitTests
    {
        private static readonly PartLibrary Lib = SpiceExportTests.Library;
        private readonly ITestOutputHelper _out;

        public LogicGateLimitTests(ITestOutputHelper output) => _out = output;

        /// <summary>An inverter with its input on IN and its output on OUT, on a supply of <paramref name="vcc"/>.</summary>
        private static (Schematic Sheet, CompiledCircuit Compiled, AnalogSimulator Sim, LogicGate Gate) Inverter(string part, double vcc, params (string, string, string)[] more)
        {
            var sheet = SpiceExportTests.Circuit("t", new[] { ("dc-source", FormattableString.Invariant($"rs=0.01;voltage={vcc}"), "VCC GND"), (part, "", "IN OUT VCC GND") }.Concat(more).ToArray());
            var compiled = CircuitCompiler.Compile(sheet, Lib);
            var sim = new AnalogSimulator(compiled.Circuit);
            sim.Initialize();
            return (sheet, compiled, sim, compiled.Circuit.Devices.OfType<LogicGate>().Single());
        }

        /// <summary>
        /// The oscillator of a 74HC14, a resistor and a capacitor: its input goes to and fro between the two thresholds, so its period is
        /// RC·ln(V+ (Vcc − V−) / (V− (Vcc − V+))), the output's own 50 Ω beside the resistor.
        /// </summary>
        [Theory]
        [InlineData(4.5, 10e3, 100e-9)]
        [InlineData(4.5, 100e3, 1e-6)]
        [InlineData(3.3, 47e3, 10e-9)]
        [InlineData(5.0, 1e3, 100e-9)]
        [InlineData(6.0, 22e3, 1e-6)]
        [InlineData(2.0, 10e3, 100e-9)]
        public void ASchmittInverterOscillatesAtItsClosedForm(double vcc, double ohms, double farads)
        {
            var (_, _, sim, gate) = Inverter("74hc14", vcc, ("resistor", FormattableString.Invariant($"resistance={ohms};tolerance=0"), "OUT IN"), ("capacitor", FormattableString.Invariant($"capacitance={farads}"), "IN GND"));
            double up = LogicGate.Threshold(vcc, true), down = LogicGate.Threshold(vcc, false);
            double period = (ohms + gate.OutputResistance) * farads * Math.Log(up * (vcc - down) / (down * (vcc - up)));
            var rises = new List<double>();
            bool last = false;
            double least = 9, most = 0;
            sim.Observe(gate.Inputs.ToArray(), t =>
            {
                if (rises.Count > 1)
                {
                    double v = sim.NodeVoltage(gate.Inputs[0]);
                    (least, most) = (Math.Min(least, v), Math.Max(most, v));
                }

                if (gate.OutputState == last) return;
                last = gate.OutputState;
                if (last) rises.Add(t);
            });
            for (int i = 0; i < 48; i++) sim.Step(period / 4);
            double mean = (rises[rises.Count - 1] - rises[1]) / (rises.Count - 2);
            _out.WriteLine($"{vcc} V {ohms} ohm {farads} F: {mean * 1e6:0.000} us, closed form {period * 1e6:0.000} us, input {least:0.0000} … {most:0.0000} V");
            Assert.InRange(rises.Count, 10, 13);
            Assert.InRange(mean / period, 0.995, 1.005);
            Assert.InRange(least, down - 0.01 * vcc, down + 1e-3);
            Assert.InRange(most, up - 1e-3, up + 0.01 * vcc);
        }

        /// <summary>A slow triangle: the 74HC14 turns at the sheet's typical 2.5 V up and 1.6 V down, a 74HC04 at half the supply both ways.</summary>
        [Theory]
        [InlineData("74hc14", 2.5, 1.6)]
        [InlineData("74hc04", 2.25, 2.25)]
        public void ASlowInputTurnsItAtItsThresholds(string part, double up, double down)
        {
            var (_, compiled, sim, gate) = Inverter(part, 4.5, ("dc-source", "rs=1;voltage=0", "IN GND"));
            var source = compiled.Circuit.Devices.OfType<VoltageSource>().Last();
            double Turns(double from, double to)
            {
                bool was = gate.OutputState;
                for (int i = 0; i <= 4500; i++)
                {
                    double v = from + (to - from) * i / 4500;
                    source.Waveform = new DcWaveform(v);
                    sim.Step(1e-5);
                    if (gate.OutputState != was) return v;
                }

                return double.NaN;
            }

            sim.Step(1e-3);
            Assert.True(gate.OutputState);
            Assert.InRange(Turns(0, 4.5), up - 1e-6, up + 0.003);
            Assert.InRange(Turns(4.5, 0), down - 0.003, down + 1e-6);
        }

        /// <summary>Its output's current is told of above the sheet's 25 mA, and not below: a lamp or a coil belongs behind a transistor.</summary>
        [Theory]
        [InlineData("74hc04", 330.0, false)]
        [InlineData("74hc04", 220.0, false)]
        [InlineData("74hc04", 100.0, true)]
        [InlineData("74hc14", 10.0, true)]
        public void AnOutputsCurrentIsJudgedByItsSheet(string part, double ohms, bool told)
        {
            var (sheet, compiled, sim, gate) = Inverter(part, 5, ("resistor", "resistance=10k", "IN GND"), ("resistor", FormattableString.Invariant($"resistance={ohms};tolerance=0;power=2"), "OUT GND"));
            var stress = new StressTracker();
            for (int i = 0; i < 1500; i++)
            {
                sim.Step(1e-3);
                stress.Look(sim, 25);
            }

            Assert.InRange(gate.OutputCurrent * (50 + ohms), 4.9, 5.0);
            var found = CircuitDiagnostics.Analyze(sheet, Lib, compiled, sim, stress).Where(d => d.Code is "OVER_RATING").Select(d => d.InEnglish()).ToList();
            foreach (var d in found) _out.WriteLine(d.Title + " | " + d.Detail + " | " + d.Suggestion);
            Assert.Equal(told ? 1 : 0, found.Count);
            if (told) Assert.Contains("transistor", found[0].Suggestion);
        }
    }
}
