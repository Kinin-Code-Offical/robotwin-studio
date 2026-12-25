using System;
using System.Numerics;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [sargi-kayip] A motor's winding at a PWM's frequencies: its iron's eddy currents keep the field out, so its inductance
    /// falls from the catalogue's (at 1 kHz) and what lags is a resistance. Judged by the circuit's own algebra.
    /// </summary>
    public class MotorIronTests
    {
        private readonly ITestOutputHelper _out;

        public MotorIronTests(ITestOutputHelper output) => _out = output;

        private const double R = 2, L = 1e-3, Corner = 40e3;

        /// <summary>Winding and iron at one frequency: R + jω·0.2 L + (jω·0.8 L beside 2π·40 kHz·0.8 L).</summary>
        private static Complex Impedance(double hertz)
        {
            var w = Complex.ImaginaryOne * 2 * Math.PI * hertz;
            double lf = 0.8 * L, re = 2 * Math.PI * Corner * lf;
            return R + w * 0.2 * L + w * lf * re / (w * lf + re);
        }

        private static (AnalogSimulator, AnalogCircuit) Behind(double series)
        {
            var c = new AnalogCircuit();
            int a = c.Node("a"), b = c.Node("b");
            c.Add(new VoltageSource("V", a, 0, 0));
            c.Add(new Resistor("R", a, b, series));
            c.Add(new DcMotor("M", b, 0) { Resistance = R, Inductance = L, Jammed = true, CopperTempCo = 0 });
            var sim = new AnalogSimulator(c, new AnalogOptions { EnableDamage = false });
            sim.Initialize();
            return (sim, c);
        }

        [Fact]
        public void TheWindingsImpedanceIsTheIronsClosedForm()
        {
            var (sim, c) = Behind(100);
            var at = new[] { 100.0, 1e3, 5e3, 20e3, 50e3, 100e3, 1e6 };
            var response = sim.AcResponse("V", c.Node("b"), 0, at);
            for (int i = 0; i < at.Length; i++)
            {
                var z = 100 * response[i].Gain / (1 - response[i].Gain);
                var said = Impedance(at[i]);
                double left = z.Imaginary / (2 * Math.PI * at[i]) / L;
                _out.WriteLine(FormattableString.Invariant($"{at[i] / 1000,7:0.0} kHz: {left:P1} of the inductance, {z.Real:0.000} ohm ({said.Real:0.000})"));
                Assert.InRange((z - said).Magnitude / said.Magnitude, 0, 1e-6);
            }
        }

        [Fact]
        public void APwmsRippleLosesInTheIronWhatItsHarmonicsSay()
        {
            const double hertz = 20e3, volts = 12;
            // 12 V half of the time, over the locked winding: every odd harmonic by itself
            double copper = 6 / R * 6 / R * R, iron = 0;
            for (int k = 1; k < 4001; k += 2)
            {
                var z = Impedance(k * hertz);
                double i = 2 * volts / (Math.PI * k) / z.Magnitude, half = i * i / 2;
                copper += half * R;
                iron += half * (z.Real - R);
            }

            var c = new AnalogCircuit();
            int a = c.Node("a");
            c.Add(new VoltageSource("V", a, 0, new PulseWaveform(0, volts, 1 / hertz, 0.5 / hertz)));
            var m = c.Add(new DcMotor("M", a, 0) { Resistance = R, Inductance = L, Jammed = true, CopperTempCo = 0 });
            var sim = new AnalogSimulator(c, new AnalogOptions { EnableDamage = false });
            sim.Initialize();
            sim.Step(5e-3);   // ten of the winding's own times
            double lostCopper = 0, lostIron = 0, given = 0, last = sim.Time, before = m.Current, held = m.Stored;
            int steps = 0;
            sim.Observe(Array.Empty<int>(), t =>
            {
                double dt = t - last, i = m.Current, periods = (last + dt / 2) * hertz;
                lostCopper += (before * before + before * i + i * i) / 3 * R * dt;
                lostIron += m.IronLoss * dt;
                if (periods - Math.Floor(periods) < 0.5) given += volts * (before + i) / 2 * dt;
                (last, before) = (t, i);
                steps++;
            });
            const double run = 2e-3;
            sim.Step(run);
            _out.WriteLine(FormattableString.Invariant($"iron {lostIron / run:0.0000} W ({iron:0.0000}), copper {lostCopper / run:0.0000} W ({copper:0.0000}), given {given / run:0.0000} W, {steps / (run * hertz):0.0} steps a period"));
            Assert.InRange(lostIron / run / iron, 0.97, 1.03);
            Assert.InRange(lostCopper / run / copper, 0.995, 1.005);
            Assert.InRange((given - lostCopper - lostIron - (m.Stored - held)) / run / copper, -0.005, 0.005);
        }
    }
}
