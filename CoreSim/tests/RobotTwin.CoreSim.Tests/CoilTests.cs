using System;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [em-induksiyon] A winding in the circuit (Analog/Devices/Coil.cs): its current rises along L/R's exponential, an
    /// induced voltage drives its loop as a source would, and two coupled windings are a transformer: the secondary's
    /// voltage over the primary's is ω·M/|R1 + jω·L1| open, and what the primary takes loaded is the load's and the copper's.
    /// </summary>
    public class CoilTests
    {
        private readonly ITestOutputHelper _out;

        public CoilTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void ACoilsCurrentRisesWithItsTimeConstant()
        {
            // 10 V into a 10 Ω, 10 mH winding: i = 1 A·(1 − e^(−t/τ)), τ = 1 ms
            var c = new AnalogCircuit();
            int vcc = c.Node("vcc");
            c.Add(new VoltageSource("V1", vcc, AnalogCircuit.Ground, new DcWaveform(10)));
            var coil = c.Add(new Coil("L1", vcc, AnalogCircuit.Ground, 10, 0.01));
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 2e-4, RelTol = 1e-3 });
            sim.Initialize();
            double worst = 0;
            while (sim.Time < 5e-3 - 1e-12)
            {
                sim.Step(2e-4);
                worst = Math.Max(worst, Math.Abs(coil.Current - (1 - Math.Exp(-sim.Time / 1e-3))));
            }

            _out.WriteLine($"RL through the winding: largest error {worst * 1000:F3} mA of 1 A; copper {coil.Power:F3} W");
            Assert.True(worst < 5e-3);
            double i5 = 1 - Math.Exp(-5);
            Assert.InRange(coil.Power, 10 * i5 * i5 * 0.999, 10 * i5 * i5 * 1.001);   // I²R at the end, its copper's
        }

        [Fact]
        public void AnInducedVoltageDrivesItsLoop()
        {
            var c = new AnalogCircuit();
            int top = c.Node("top");
            var coil = c.Add(new Coil("L1", top, AnalogCircuit.Ground, 1, 1e-3) { Emf = 2 });
            c.Add(new Resistor("R1", top, AnalogCircuit.Ground, 3));
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-4 });
            sim.Initialize();
            sim.Step(0.02);
            _out.WriteLine($"2 V induced in 1 Ω + 3 Ω: {coil.Current:F4} A through the winding from A to B, {sim.NodeVoltage("top"):F4} V across it");
            Assert.InRange(coil.Current, 0.5 - 1e-4, 0.5 + 1e-4);
            Assert.InRange(sim.NodeVoltage("top"), -1.5 - 1e-3, -1.5 + 1e-3);   // it drives A → B inside, the load carries it back
        }

        [Theory]
        [InlineData(1e6)]
        [InlineData(10)]
        public void TwoCoupledWindingsAreATransformer(double load)
        {
            // 10:1, k = 0.999: L1 = 100 mH, L2 = 1 mH, M = k·√(L1·L2); 10 V 50 Hz on the primary
            const double L1 = 0.1, L2 = 0.001, K = 0.999;
            double m = K * Math.Sqrt(L1 * L2);
            var c = new AnalogCircuit();
            int p = c.Node("p"), s = c.Node("s");
            c.Add(new VoltageSource("V1", p, AnalogCircuit.Ground, new SineWaveform(0, 10, 50, 0, 90)));
            var primary = c.Add(new Coil("P", p, AnalogCircuit.Ground, 0.5, L1));
            var secondary = c.Add(new Coil("S", s, AnalogCircuit.Ground, 0.005, L2));
            var r = c.Add(new Resistor("RL", s, AnalogCircuit.Ground, load));
            Coil.Couple(primary, secondary, m);
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 2e-5 });
            sim.Initialize();
            // started at its crest the magnetising current has no offset; amplitudes by Fourier over five whole cycles
            double pc = 0, ps = 0, sc = 0, ss = 0, pin = 0, pout = 0, copper = 0, t0 = 0.1;
            while (sim.Time < 0.2 - 1e-12)
            {
                double before = sim.Time;
                sim.Step(2e-5);
                double dt = sim.Time - before;
                if (sim.Time < t0) continue;
                double w = 2 * Math.PI * 50 * sim.Time;
                pc += sim.NodeVoltage("p") * Math.Cos(w) * dt;
                ps += sim.NodeVoltage("p") * Math.Sin(w) * dt;
                sc += sim.NodeVoltage("s") * Math.Cos(w) * dt;
                ss += sim.NodeVoltage("s") * Math.Sin(w) * dt;
                pin += sim.NodeVoltage("p") * primary.Current * dt;
                pout += r.Power * dt;
                copper += (primary.Power + secondary.Power) * dt;
            }

            pin /= 0.1;
            pout /= 0.1;
            copper /= 0.1;
            double peakP = 2 / 0.1 * Math.Sqrt(pc * pc + ps * ps), peakS = 2 / 0.1 * Math.Sqrt(sc * sc + ss * ss);
            double ratio = peakS / peakP;
            _out.WriteLine($"load {load} Ω: secondary {peakS:F4} V of the primary's {peakP:F3} V (ratio {ratio:F5}; M/L1 {m / L1:F5}); in {pin * 1000:F2} mW, out {pout * 1000:F2} mW, copper {copper * 1000:F2} mW");
            if (load > 1000)
            {
                // open: v2/v1 = ω·M / |R1 + jω·L1|
                double theory = 2 * Math.PI * 50 * m / Math.Sqrt(0.25 + Math.Pow(2 * Math.PI * 50 * L1, 2));
                ValidationRecord.Row("em.transformer", theory, ratio, "", 5, 3);
                Assert.InRange(ratio, theory * 0.999, theory * 1.001);
            }
            else
            {
                Assert.InRange(ratio, 0.08, 0.1);   // the load pulls it down by the windings' resistance and leakage
                Assert.InRange(pout + copper, 0.99 * pin, 1.01 * pin);   // what the primary takes is the load's and the copper's
            }
        }
    }
}
