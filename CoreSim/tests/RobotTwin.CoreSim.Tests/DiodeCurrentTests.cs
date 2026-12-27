using System;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[diyot-akimi] What a diode tells of its current is what the parts in series with it carry, however steep its curve and however high it sits.</summary>
    public class DiodeCurrentTests
    {
        private readonly ITestOutputHelper _out;

        public DiodeCurrentTests(ITestOutputHelper output) => _out = output;

        private double Worst(AnalogCircuit c, Resistor r, Diode d, int watched, double sign)
        {
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 2e-4 });
            sim.Initialize(InitialState.OperatingPoint);
            double worst = 0;
            sim.Observe(new[] { watched }, t =>
            {
                if (Math.Abs(r.Current) > 1e-4) worst = Math.Max(worst, Math.Abs(sign * d.Current / r.Current - 1));
            });
            sim.Step(0.02);
            _out.WriteLine($"{worst:0.0e+0}");
            return worst;
        }

        /// <summary>A zener whose supply jumps up and down: 15 % off at 47 V before.</summary>
        [Theory]
        [InlineData(5.1)]
        [InlineData(47.0)]
        [InlineData(200.0)]
        public void AZenersCurrentIsItsResistors(double volts)
        {
            var c = new AnalogCircuit();
            int a = c.Node("a"), k = c.Node("k");
            c.Add(new VoltageSource("V1", a, 0, 0) { Waveform = new PulseWaveform(volts * 1.2, volts * 1.8, 1e-3, 0.5e-3, 0, 1e-6, 1e-6) });
            var r = c.Add(new Resistor("R1", a, k, volts * 20));
            var z = c.Add(new Diode("D1", 0, k) { BreakdownVoltage = volts });
            Assert.True(Worst(c, r, z, k, -1) < 1e-6);
        }

        /// <summary>A diode high above the ground, where a thousandth of its voltage is more than its curve's own step.</summary>
        [Fact]
        public void AHighDiodesCurrentIsItsResistors()
        {
            var c = new AnalogCircuit();
            int a = c.Node("a"), k = c.Node("k"), top = c.Node("top");
            c.Add(new VoltageSource("V1", top, 0, 400));
            c.Add(new VoltageSource("V2", a, top, 0) { Waveform = new PulseWaveform(1, 5, 1e-3, 0.5e-3, 0, 1e-6, 1e-6) });
            var d = c.Add(new Diode("D1", a, k));
            var r = c.Add(new Resistor("R1", k, top, 100));
            Assert.True(Worst(c, r, d, k, 1) < 1e-6);
        }
    }
}
