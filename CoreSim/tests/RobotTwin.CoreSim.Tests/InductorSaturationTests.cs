using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [bobin-doyma] An inductor's inductance falls with its current as the makers' tables give it: a rated saturation current was only
    /// held against the peaks, and at three times it the current still ran up a straight line.
    /// </summary>
    public class InductorSaturationTests
    {
        private readonly ITestOutputHelper _out;

        public InductorSaturationTests(ITestOutputHelper output) => _out = output;

        /// <summary>The law itself, written here without the model's integrals: what an outside judge integrates.</summary>
        private static double Slope(double l0, double isat, double i) => l0 * (0.09 + 0.91 / (1 + 10.0 / 81 * Math.Pow(i / isat, 6)));

        /// <summary>Currents at which 10, 20 and 30 % of the inductance is gone, radial and open ferrite drums (maker's tables, 25 °C).</summary>
        [Theory]
        [InlineData("RFC0807B 12 µH", 5.70, 6.30, 6.65)]
        [InlineData("RFC0807B 470 µH", 0.90, 1.0, 1.1)]
        [InlineData("RFC0810B 33 µH", 3.5, 4.0, 4.3)]
        [InlineData("DR0608 10 µH", 3.2, 3.6, 4.0)]
        [InlineData("DR0608 100 µH", 1.0, 1.2, 1.3)]
        [InlineData("DR0608 1 mH", 0.35, 0.40, 0.43)]
        public void ItFallsAsTheTablesSay(string part, double ten, double twenty, double thirty)
        {
            double Loses(double share)
            {
                double from = 0, to = 10 * ten;
                for (int k = 0; k < 60; k++)
                {
                    double at = 0.5 * (from + to);
                    if (At(at) > 1 - share) from = at;
                    else to = at;
                }

                return from;
            }

            double At(double amps)
            {
                var c = new AnalogCircuit();
                int a = c.Node("a");
                var coil = c.Add(new Inductor("L1", a, 0, 1e-5) { SeriesResistance = 0.01, SaturationCurrent = ten });
                c.Add(new CurrentSource("I1", 0, a, new DcWaveform(amps)));
                var sim = new AnalogSimulator(c);
                sim.Initialize(InitialState.OperatingPoint);
                Assert.Equal(amps, Math.Abs(coil.Current), 1e-9 * amps + 1e-12);
                return coil.InductanceNow / 1e-5;
            }

            _out.WriteLine($"{part}: {Loses(0.1):0.###} / {Loses(0.2):0.###} / {Loses(0.3):0.###} A, the table {ten} / {twenty} / {thirty} A");
            Assert.Equal(ten, Loses(0.1), 1e-6 * ten);
            Assert.InRange(Loses(0.2), 0.92 * twenty, 1.08 * twenty);
            Assert.InRange(Loses(0.3), 0.92 * thirty, 1.08 * thirty);
        }

        /// <summary>Deeper: the measured MSS7341 loses 30 % at 2.24 A and 70 % at 3.07 A.</summary>
        [Fact]
        public void DeepInItGoesThroughTheMeasuredInductor()
        {
            double Where(double left) => Math.Pow((0.91 / (left - 0.09) - 1) * 8.1, 1.0 / 6);   // over its rated current
            Assert.InRange(Where(0.3) / Where(0.7), 0.98 * 3.07 / 2.24, 1.02 * 3.07 / 2.24);
            Assert.Equal(0.7, Slope(1, 1, Where(0.7)), 1e-12);
            Assert.Equal(CoreSaturation.Share(Where(0.7) / CoreSaturation.KneeOverRated), Slope(1, 1, Where(0.7)), 1e-12);
        }

        /// <summary>Flux and energy are the integrals of the inductance, whatever the current: closed forms against Simpson's rule.</summary>
        [Fact]
        public void FluxAndEnergyAreItsIntegrals()
        {
            foreach (double x in new[] { 1e-6, 1e-3, 0.05, 0.0999, 0.1001, 0.3, 0.9, 1, 1.4, 3, 20 })
            {
                double flux = 0, energy = 0;
                const int n = 20000;
                for (int k = 0; k <= n; k++)
                {
                    double at = x * k / n, w = (k == 0 || k == n ? 1 : k % 2 == 1 ? 4 : 2) * x / n / 3;
                    flux += w * CoreSaturation.Share(at);
                    energy += w * at * CoreSaturation.Share(at);
                }

                Assert.Equal(1, CoreSaturation.Flux(x) / flux, 1e-9);
                Assert.Equal(1, CoreSaturation.Energy(x) / energy, 1e-9);
                Assert.Equal(-CoreSaturation.Flux(x), CoreSaturation.Flux(-x), 1e-15);
                Assert.Equal(CoreSaturation.Energy(x), CoreSaturation.Energy(-x), 1e-15);
            }
        }

        private static (AnalogSimulator Sim, Inductor Coil) Ramp(double volts, double l, double isat, double ohms, double step)
        {
            var c = new AnalogCircuit();
            int p = c.Node("p"), a = c.Node("a");
            c.Add(new VoltageSource("V1", p, 0, volts));
            c.Add(new Resistor("R1", p, a, ohms));
            var coil = c.Add(new Inductor("L1", a, 0, l) { SeriesResistance = 1e-3, SaturationCurrent = isat });
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = step, QuietMaxStep = step });
            sim.Initialize();
            return (sim, coil);
        }

        /// <summary>
        /// 12 V over 100 µH rated 2.1 A: a straight line to 2 A, then away. Judged by a Runge–Kutta run of L(i)·di/dt = V − R·i that knows
        /// neither the model's flux nor its steps, at three step lengths.
        /// </summary>
        [Theory]
        [InlineData(1e-6, 1e-3)]
        [InlineData(1e-5, 0.01)]
        [InlineData(1e-4, 0.02)]
        public void TheCurrentRunsAwayAsTheEquationSays(double step, double within)
        {
            const double volts = 12, l = 100e-6, isat = 2.1, ohms = 0.5;
            var (sim, coil) = Ramp(volts, l, isat, ohms, step);
            double i = 0, h = 2e-9;
            double F(double at) => (volts - (ohms + 1e-3) * at) / Slope(l, isat, at);
            for (int m = 0; m < 30000; m++)
            {
                double k1 = F(i), k2 = F(i + h / 2 * k1), k3 = F(i + h / 2 * k2), k4 = F(i + h * k3);
                i += h / 6 * (k1 + 2 * k2 + 2 * k3 + k4);
            }

            sim.Step(60e-6);
            double straight = volts / ohms * (1 - Math.Exp(-60e-6 * ohms / l));
            _out.WriteLine($"after 60 µs {coil.Current:0.###} A, the equation {i:0.###} A, without saturation {straight:0.###} A; {sim.Statistics.Substeps} steps");
            Assert.InRange(coil.Current / i, 1 - within, 1 + within);
            Assert.True(i > 2.2 * straight);
        }

        /// <summary>A capacitor rings with it: what leaves the one is in the other or has become heat, however hard the core saturates.</summary>
        [Fact]
        public void ARingLosesOnlyWhatTheWireTakes()
        {
            var c = new AnalogCircuit();
            int a = c.Node("a");
            var cap = c.Add(new Capacitor("C1", a, 0, 10e-6) { InitialVoltage = 40, SeriesResistance = 0 });
            var coil = c.Add(new Inductor("L1", a, 0, 100e-6) { SeriesResistance = 0.05, SaturationCurrent = 2.1 });
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-6, QuietMaxStep = 1e-6 });
            sim.Initialize();
            double start = 0.5 * 10e-6 * 40 * 40, heat = 0, before = 0, peak = 0, least = 1;
            for (int k = 0; k < 20000; k++)
            {
                sim.Step(5e-8);
                double p = coil.Current * coil.Current * coil.SeriesResistance;
                heat += 0.5 * (p + before) * 5e-8;
                before = p;
                peak = Math.Max(peak, Math.Abs(coil.Current));
                least = Math.Min(least, coil.InductanceNow / 100e-6);
            }

            double left = coil.Energy + 0.5 * 10e-6 * sim.NodeVoltage(a) * sim.NodeVoltage(a);
            _out.WriteLine($"{start * 1e3:0.###} mJ: {left * 1e3:0.###} mJ left, {heat * 1e3:0.###} mJ of heat; peak {peak:0.#} A at {100 * least:0} % of its inductance");
            Assert.True(peak > 15 && least < 0.12);
            Assert.InRange((left + heat) / start, 0.997, 1.003);
        }

        /// <summary>On a DC current past its rating the small signal sees what is left of it: the corner of R–L goes up by as much.</summary>
        [Fact]
        public void ASmallSignalSeesWhatIsLeft()
        {
            double Corner(double amps)
            {
                var c = new AnalogCircuit();
                int p = c.Node("p"), a = c.Node("a");
                c.Add(new VoltageSource("V1", p, 0, 0.0));
                c.Add(new Inductor("L1", p, a, 100e-6) { SeriesResistance = 0, SaturationCurrent = 2.1 });
                c.Add(new Resistor("R1", a, 0, 10));
                c.Add(new CurrentSource("I1", a, 0, new DcWaveform(amps)));
                var sim = new AnalogSimulator(c);
                sim.Initialize(InitialState.OperatingPoint);
                return AnalogSimulator.Corner(sim.AcResponse("V1", a, 0, AnalogSimulator.Decades(100, 1e7, 40).ToList()));
            }

            double small = Corner(0), much = Corner(3);
            _out.WriteLine($"corner {small:0} Hz with no current, {much:0} Hz at 3 A");
            Assert.InRange(small, 0.99 * 15915, 1.01 * 15915);
            Assert.InRange(much / small * Slope(1, 2.1, 3), 0.98, 1.02);
        }

        /// <summary>
        /// Thrown about by a square wave of 60 V in steps a millisecond long, from deep in saturation one way to deep the other: the guesses
        /// settle and the current is the one of small steps. Without a saturation current nothing changes at all.
        /// </summary>
        [Fact]
        public void LongStepsAcrossBothEndsSettle()
        {
            Inductor Run(double step, double isat, out AnalogSimulator sim)
            {
                var c = new AnalogCircuit();
                int p = c.Node("p"), a = c.Node("a");
                c.Add(new VoltageSource("V1", p, 0, new PulseWaveform(-60, 60, 8e-3, 4e-3, 0, 1e-6, 1e-6)));
                c.Add(new Resistor("R1", p, a, 3));
                var coil = c.Add(new Inductor("L1", a, 0, 1e-3) { SeriesResistance = 0.5, SaturationCurrent = isat });
                sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = step, QuietMaxStep = step });
                sim.Initialize();
                return coil;
            }

            var coarse = Run(1e-3, 0.65, out var a);
            var fine = Run(1e-6, 0.65, out var b);
            int forced = 0;
            for (int k = 0; k < 40; k++)
            {
                a.Step(1e-3);
                b.Step(1e-3);
                forced += a.Statistics.ForcedSteps;
                Assert.Equal(fine.Current, coarse.Current, 0.05);
            }

            Assert.Equal(0, forced);
        }

        /// <summary>The ready part in a circuit: a transistor left on for 60 µs draws the current a real coil would, and fault finding still tells.</summary>
        [Fact]
        public void TheReadyPartSaturates()
        {
            Schematic Circuit(string isat) => SpiceExportTests.Circuit("t", ("psu-5v", "voltage=12;rs=0.2", "P GND"), ("ind-100u", isat, "P L"), ("resistor", "resistance=0.2;power=50", "L GND"), ("gnd", "", "GND"));
            double Peak(string isat)
            {
                var compiled = CircuitCompiler.Compile(Circuit(isat), SpiceExportTests.Library);
                var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-6 });
                sim.Initialize();
                sim.Step(40e-6);
                return Math.Abs(compiled.Circuit.Devices.OfType<Inductor>().Single().Current);
            }

            double real = Peak(""), straight = Peak("isat=0");
            _out.WriteLine($"40 µs at 12 V: {real:0.##} A, {straight:0.##} A if it did not saturate");
            Assert.InRange(straight, 4, 4.8);
            Assert.True(real > 2.5 * straight);
        }

        /// <summary>
        /// The netlist this circuit is written as, solved by ngspice-47 (reltol 1e-6, steps of 20 ns) from no current: the voltage over the
        /// half ohm after 10, 20 … 50 µs.
        /// </summary>
        [Fact]
        public void NgspiceSolvesTheWrittenCoreTheSame()
        {
            var sheet = SpiceExportTests.Circuit("saturating", ("dc-source", "voltage=12;rs=0.2", "P GND"), ("ind-100u", "", "P L"), ("resistor", "resistance=0.5;power=500", "L GND"), ("gnd", "", "GND"));
            string text = SpiceExporter.ExportSpice(sheet, SpiceExportTests.Library, out var missing);
            Assert.Empty(missing);
            Assert.Contains("BL1_FLUX", text);
            Assert.DoesNotContain("BL1_FLUX", SpiceExporter.ExportSpice(SpiceExportTests.Circuit("straight", ("dc-source", "", "P GND"), ("ind-10m", "", "P GND"), ("gnd", "", "GND")), SpiceExportTests.Library, out _));
            var compiled = CircuitCompiler.Compile(sheet, SpiceExportTests.Library);
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 2e-7, EnableDamage = false });
            sim.Initialize();
            foreach (double volts in new[] { 0.571773, 1.11224, 2.01888, 4.48798, 5.56838 })
            {
                sim.Step(10e-6);
                Assert.InRange(sim.NodeVoltage(compiled.NodeByNet["L"]), volts * (1 - 2e-4), volts * (1 + 2e-4));
            }
        }
    }
}
