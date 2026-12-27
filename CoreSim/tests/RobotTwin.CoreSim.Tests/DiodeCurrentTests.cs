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

        /// <summary>A transistor on the high side, its gate or base swept slowly: a PNP's told current was a tenth of its load's off for a moment, at 60 V.</summary>
        [Theory]
        [InlineData(5.0, false)]
        [InlineData(24.0, false)]
        [InlineData(60.0, false)]
        [InlineData(24.0, true)]
        [InlineData(60.0, true)]
        public void AHighSideTransistorsCurrentIsItsLoads(double volts, bool mosfet)
        {
            var c = new AnalogCircuit();
            int v = c.Node("v"), g = c.Node("g"), y = c.Node("y"), s = c.Node("s");
            c.Add(new VoltageSource("V1", v, 0, volts));
            double low = mosfet ? volts - 10 : volts - 4.8;
            c.Add(new VoltageSource("V2", s, 0, new SineWaveform(0.5 * (low + volts), 0.5 * (volts - low), 200)));
            var rb = c.Add(new Resistor("RB", s, g, 470));
            var load = c.Add(new Resistor("RL", y, 0, (mosfet ? 2 : 20) * volts));
            var q = mosfet ? null : c.Add(new Bjt("Q1", y, g, v, Polarity.P));
            var m = mosfet ? c.Add(new Mosfet("Q1", y, g, v, Polarity.P)) : null;
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 2e-4 });
            sim.Initialize(InitialState.OperatingPoint);
            double worst = 0, most = 0;
            sim.Observe(new[] { y }, t =>
            {
                double through = load.Current;
                most = Math.Max(most, through);
                worst = Math.Max(worst, Math.Abs(through + (q?.CollectorCurrent ?? m!.DrainCurrent)) / (volts / load.Resistance));
                if (q != null) worst = Math.Max(worst, Math.Abs(rb.Current - q.BaseCurrent) / (volts / load.Resistance));
            });
            sim.Step(0.04);
            _out.WriteLine($"{worst:0.0e+0} of {most * 1000:0.0} mA");
            Assert.True(most > 0.9 * volts / load.Resistance, "it conducts");
            Assert.True(worst < 1e-6);
        }
    }
}
