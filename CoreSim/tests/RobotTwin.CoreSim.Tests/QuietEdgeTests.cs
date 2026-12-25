using System;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [sessiz-kenar] An edge that leaves the slope of all that is integrated as it was does not start the solver again: beside a
    /// line of bits a slow charge keeps its pace and its curve, and the line's edges cost their own corners and one short
    /// step. An edge that does bend something is followed as before.
    /// </summary>
    public sealed class QuietEdgeTests
    {
        private readonly ITestOutputHelper _out;

        public QuietEdgeTests(ITestOutputHelper output) => _out = output;

        /// <summary>A 5 V supply charging 1 µF through 10 kΩ, and on the same supply a 50 kHz line into an input and an LED (<paramref name="across"/>: a capacitor on the line, F).</summary>
        private (int Steps, double Worst, double Line) Follow(double across, double seconds)
        {
            var c = new AnalogCircuit();
            int supply = c.Node("5v"), charge = c.Node("charge"), line = c.Node("line"), led = c.Node("led");
            c.Add(new VoltageSource("V5", supply, 0, 5));
            c.Add(new Resistor("R", supply, charge, 10e3));
            c.Add(new Capacitor("C", charge, 0, 1e-6));
            c.Add(new Resistor("Rup", supply, line, 47e3));
            c.Add(new VoltageSource("TX", line, 0, PulseWaveform.FromDuty(0, 3.3, 50e3, 0.5, 3e-6)) { SeriesResistance = 40 });
            c.Add(new Resistor("Rin", line, 0, 100e3));
            c.Add(new Resistor("Rled", line, led, 220));
            c.Add(new Led("LED", led, 0, 1.8));
            if (across > 0) c.Add(new Capacitor("Cl", line, 0, across));
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 2e-4 });
            sim.Initialize();
            int steps = 0;
            double worst = 0;
            sim.Observe(Array.Empty<int>(), t =>
            {
                steps++;
                worst = Math.Max(worst, Math.Abs(sim.NodeVoltage(charge) - 5 * (1 - Math.Exp(-t / 10e-3))));
            });
            sim.Step(seconds);
            return (steps, worst, sim.NodeVoltage(line));
        }

        [Fact]
        public void ALineOfBitsLeavesASlowChargeItsPace()
        {
            const double seconds = 0.02;
            const int edges = 2 * 1000;   // 50 kHz for 20 ms
            var (steps, worst, _) = Follow(0, seconds);
            _out.WriteLine($"{edges} edges in {steps} steps ({(double)steps / edges:F2} each), the charge at most {worst * 1e3:F2} mV off 5·(1 − e^(−t/τ))");
            Assert.True(steps < 3.2 * edges, $"{steps} steps for {edges} edges");   // to the ramp's start, its end and one short step; it took 5.3
            Assert.True(worst < 5e-3, $"{worst * 1e3:F2} mV");
        }

        [Fact]
        public void AnEdgeThatChargesTheLineIsStillFollowed()
        {
            const double seconds = 0.002;
            const int edges = 2 * 100;
            var (steps, worst, _) = Follow(10e-9, seconds);   // 40 Ω and 10 nF: 0.4 µs
            _out.WriteLine($"{edges} edges in {steps} steps ({(double)steps / edges:F2} each), the charge at most {worst * 1e3:F2} mV off");
            Assert.True(steps > 6 * edges, $"{steps} steps for {edges} edges");
            Assert.True(worst < 5e-3, $"{worst * 1e3:F2} mV");
        }
    }
}
