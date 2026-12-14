using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[newton-sonum] [zikzak] [cinlama] The circuit solver's search for an operating point and its choice of step.</summary>
    [Trait("Category", "Analog")]
    public class CircuitSteppingTests
    {
        private readonly ITestOutputHelper _out;

        public CircuitSteppingTests(ITestOutputHelper output) => _out = output;

        /// <summary>
        /// A P-channel MOSFET conducting backwards beside its body diode (a reverse-polarity guard): Newton's iteration went
        /// back and forth between two guesses, -3.2 V and 620 V, and no operating point was found. Its source is at the supply
        /// less 0.2 mA times the channel's few tenths of an ohm.
        /// </summary>
        [Fact]
        public void AMosfetConductingBackwardsHasAnOperatingPoint()
        {
            var c = new AnalogCircuit();
            int supply = c.Node("supply"), low = c.Node("low"), gate = c.Node("gate"), source = c.Node("source");
            c.Add(new VoltageSource("V1", supply, 0, 5));
            c.Add(new VoltageSource("V2", low, 0, -3.2));
            c.Add(new Resistor("Rg", low, gate, 221));
            c.Add(new Resistor("Rd", gate, 0, 2040));
            c.Add(new Resistor("Rl", source, low, 41200));
            c.Add(new Mosfet("M", supply, gate, source, Polarity.P));
            var sim = new AnalogSimulator(c, new AnalogOptions { EnableDamage = false });
            sim.Initialize(InitialState.OperatingPoint);
            double drop = 5 - sim.NodeVoltage("source");
            _out.WriteLine($"the source is {drop * 1e6:F1} uV under the supply");
            Assert.InRange(drop, 10e-6, 200e-6);
        }

        /// <summary>A tank of 1 mH and 1 uF rung by a step: its period at the solver's own step, over twenty swings.</summary>
        [Fact]
        public void ARingingTankKeepsItsPeriodAtTheSolversOwnStep()
        {
            var c = new AnalogCircuit();
            int a = c.Node("a"), b = c.Node("b"), d = c.Node("d");
            c.Add(new VoltageSource("V", a, 0, 5));
            c.Add(new Resistor("R", a, b, 0.3));
            c.Add(new Inductor("L", b, d, 1e-3) { SeriesResistance = 0 });
            c.Add(new Capacitor("C", d, 0, 1e-6));
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 2e-4 });
            sim.Initialize();
            var ups = new List<double>();   // where it passes 5 V going up
            double tb = 0, vb = 0;
            int steps = 0;
            sim.SubstepAccepted = t =>
            {
                double v = sim.NodeVoltage("d");
                if (vb < 5 && v >= 5) ups.Add(tb + (5 - vb) / (v - vb) * (t - tb));
                (tb, vb) = (t, v);
                steps++;
            };
            while (ups.Count < 21) sim.Step(1e-4);
            double period = (ups[20] - ups[0]) / 20, expected = 2 * Math.PI * Math.Sqrt(1e-9);
            _out.WriteLine($"period {period * 1e6:F3} us, the tank's own {expected * 1e6:F3} ({(period / expected - 1):P2}), {steps / (ups[20] / period):F0} steps a period");
            Assert.InRange(period / expected, 1.0, 1.008);
        }

        /// <summary>
        /// A MOSFET switching a resistor and an inductor at 1 kHz, its gate behind 100 ohm: after an edge the step grows with
        /// what happens. The trapezoidal rule's zigzag of 0.1 mV at the drain had held it at tens of nanoseconds for
        /// hundreds of steps an edge.
        /// </summary>
        [Fact]
        public void TheStepGrowsAgainAfterASwitchingEdge()
        {
            var c = new AnalogCircuit();
            int vcc = c.Node("vcc"), drive = c.Node("drive"), gate = c.Node("gate"), drain = c.Node("drain"), mid = c.Node("mid");
            c.Add(new VoltageSource("V", vcc, 0, 12));
            c.Add(new VoltageSource("P", drive, 0, new PulseWaveform(0, 5, 1e-3, 5e-4, 0, 1e-7, 1e-7)));
            c.Add(new Resistor("Rg", drive, gate, 100));
            c.Add(new Resistor("Rl", vcc, mid, 10));
            c.Add(new Inductor("L", mid, drain, 1e-3));
            c.Add(new Diode("D", drain, vcc) { SeriesResistance = 0.05, JunctionCapacitance = 1e-10 });
            c.Add(new Mosfet("M", drain, gate, 0) { Transconductance = 20, GateSourceCapacitance = 1e-9, GateDrainCapacitance = 2e-10 });
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 2e-4, EnableDamage = false });
            sim.Initialize();
            for (int i = 0; i < 20; i++) sim.Step(1e-3);
            int steps = 0;
            for (int i = 0; i < 10; i++)
            {
                sim.Step(1e-3);
                steps += sim.Statistics.Substeps;
            }

            _out.WriteLine($"{steps / 10} steps a period of two edges");
            Assert.True(steps / 10 < 400, $"{steps / 10} steps a period");
        }
    }
}
