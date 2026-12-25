using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kenar-adim] After an edge the solver starts again with two short steps, and the first long one is as long as what those
    /// two showed allows: what follows an edge is right from its first microsecond, whatever pace the circuit was going at.
    /// </summary>
    [Trait("Category", "Analog")]
    public class EdgeRestartTests
    {
        private readonly ITestOutputHelper _out;

        public EdgeRestartTests(ITestOutputHelper output) => _out = output;

        private static int Many(int n) => (int)(n * (double.TryParse(Environment.GetEnvironmentVariable("ROBOTWIN_HUNT"), out var k) ? Math.Max(1, k) : 1));

        /// <summary>A train of pulses with ramped edges through one pole, from rest: each edge is a ramp begun and a ramp ended.</summary>
        private static double Exact(double t, double tau, double period, double width, double edge)
        {
            double Ramp(double s) => s <= 0 ? 0 : s - tau * (1 - Math.Exp(-s / tau));
            double v = 0;
            for (double at = 0; at < t; at += period)
                v += (Ramp(t - at) - Ramp(t - at - edge) - Ramp(t - at - width) + Ramp(t - at - width - edge)) / edge;
            return v;
        }

        /// <summary>
        /// Random dividers with a capacitor (10 ns to 1 ms) behind a pulse source, at random call lengths: every solved point is
        /// the closed form's. The output never passes the level it goes to, which one pole cannot.
        /// </summary>
        [Fact]
        public void APulseTrainThroughOnePoleIsTheClosedForms()
        {
            var random = new Random(5);
            const double edge = 10e-9;
            double slowWorst = 0, beyond = 0, mean = 0;
            string where = "";
            int n = Many(150);
            for (int k = 0; k < n; k++)
            {
                double tau = Math.Pow(10, -8 + 5 * random.NextDouble()), period = Math.Pow(10, -4 + 1.7 * random.NextDouble()), width = period * (0.2 + 0.6 * random.NextDouble());
                double r = Math.Pow(10, 1 + 3 * random.NextDouble()), call = new[] { 1e-5, 5e-5, 2e-4, 1e-3 }[random.Next(4)], max = random.Next(2) == 0 ? 2e-4 : 5e-5;
                double load = r * (1 + 9 * random.NextDouble()), top = 5 * load / (load + r), c = tau * (load + r) / (r * load);
                var circuit = new AnalogCircuit();
                int a = circuit.Node("a"), b = circuit.Node("b");
                circuit.Add(new VoltageSource("V", a, 0, new PulseWaveform(0, 5, period, width - edge, 0, edge, edge)));
                circuit.Add(new Resistor("R", a, b, r));
                circuit.Add(new Resistor("RL", b, 0, load));
                circuit.Add(new Capacitor("C", b, 0, c));
                var sim = new AnalogSimulator(circuit, new AnalogOptions { MaxStep = max });
                double worst = 0, area = 0, last = 0, lastError = 0;
                sim.SubstepAccepted = t =>
                {
                    double v = sim.NodeVoltage(b) / top, error = Math.Abs(v - Exact(t, tau, period, width, edge));
                    worst = Math.Max(worst, error);
                    beyond = Math.Max(beyond, Math.Max(v - 1, -v));
                    area += 0.5 * (error + lastError) * (t - last);
                    (last, lastError) = (t, error);
                };
                sim.Initialize(InitialState.OperatingPoint);
                double end = Math.Max(3, Math.Min(20, (int)(0.01 / period))) * period;
                while (sim.Time < end) sim.Step(call);
                mean = Math.Max(mean, area / sim.Time);
                if (tau >= 1e-6 && worst > slowWorst) (slowWorst, where) = (worst, $"τ {tau:E2} s, period {period:E2} s");
            }

            _out.WriteLine($"{n} circuits: from a microsecond's time constant on the worst point is {100 * slowWorst:F3} % off ({where}); past the level by at most {100 * beyond:F3} %; mean error at most {100 * mean:F3} %");
            Assert.True(slowWorst < 0.01, $"{100 * slowWorst:F2} % off: {where}");
            Assert.True(beyond < 0.005, $"past its level by {100 * beyond:F2} %");
            Assert.True(mean < 0.004, $"{100 * mean:F2} %");
        }

        /// <summary>The rise through 50 Ω into a capacitor, 10 % to 90 %: 2.197·RC, at the solver's own steps.</summary>
        [Theory]
        [InlineData(10e-9)]
        [InlineData(100e-9)]
        [InlineData(1e-6)]
        public void ARiseTakesItsTime(double farads)
        {
            var circuit = new AnalogCircuit();
            int a = circuit.Node("a"), b = circuit.Node("b");
            circuit.Add(new VoltageSource("V", a, 0, new PulseWaveform(0, 5, 2e-3, 1e-3, 1e-3, 1e-9, 1e-9)));
            circuit.Add(new Resistor("R", a, b, 50));
            circuit.Add(new Capacitor("C", b, 0, farads));
            var sim = new AnalogSimulator(circuit, new AnalogOptions());
            var points = new List<(double T, double V)>();
            sim.SubstepAccepted = t => points.Add((t, sim.NodeVoltage(b)));
            sim.Initialize(InitialState.OperatingPoint);
            sim.Step(1.9e-3);
            double At(double level)
            {
                int k = points.FindIndex(p => p.V >= level);
                var (p0, p1) = (points[k - 1], points[k]);
                return p0.T + (p1.T - p0.T) * (level - p0.V) / (p1.V - p0.V);
            }

            double rise = At(4.5) - At(0.5), expected = Math.Log(9) * 50 * farads;
            _out.WriteLine($"{farads * 1e9:F0} nF: {rise * 1e6:F3} µs, {expected * 1e6:F3} µs by 2.197·RC, {points.Count} steps, highest {points.Max(p => p.V):F4} V");
            Assert.InRange(rise, 0.97 * expected, 1.03 * expected);
            Assert.InRange(points.Max(p => p.V), 4.9, 5.0 + 1e-4);
        }

        /// <summary>
        /// A coil's current chopped by a MOSFET at 1 kHz: the gate's 20 µs ramp passes the threshold a few microseconds after its
        /// own edge. At the solver's own steps the current is the one a hundred-nanosecond step finds.
        /// </summary>
        [Fact]
        public void AChoppersCurrentDoesNotDependOnItsPaceBeforeTheEdge()
        {
            double Mean(AnalogOptions o, out int steps)
            {
                var c = new AnalogCircuit();
                int vp = c.Node("v+"), mid = c.Node("mid"), sw = c.Node("sw"), gate = c.Node("gate");
                c.Add(new VoltageSource("V1", vp, AnalogCircuit.Ground, 12.0));
                var coil = c.Add(new Inductor("L1", vp, mid, 5e-3) { SeriesResistance = 0.0 });
                c.Add(new Resistor("R1", mid, sw, 4.0));
                c.Add(new Diode("D1", sw, vp));
                c.Add(new Mosfet("Q1", sw, gate, AnalogCircuit.Ground) { Threshold = 2.0, Transconductance = 20 });
                c.Add(new VoltageSource("VG", gate, AnalogCircuit.Ground, PulseWaveform.FromDuty(0, 10, 1000, 0.5, 0, 2e-5)));
                var sim = new AnalogSimulator(c, o);
                sim.Initialize(InitialState.Zero);
                double sum = 0;
                steps = 0;
                for (int i = 1; i <= 40; i++)
                {
                    steps += sim.Step(5e-4).Substeps;
                    if (i > 20) sum += coil.Current / 20;
                }

                return sum;
            }

            double own = Mean(new AnalogOptions(), out int steps), fine = Mean(new AnalogOptions { MaxStep = 1e-7, RestartStep = 1e-9 }, out int fineSteps);
            _out.WriteLine($"{own:F5} A in {steps} steps, {fine:F5} A in {fineSteps}");
            Assert.InRange(own, fine * 0.998, fine * 1.002);
        }

        /// <summary>
        /// A logic level into a megohm and the few picofarads of an input: there within the first short step, and the circuit is
        /// back at its pace in the third. A minute's edges are no work of their own.
        /// </summary>
        [Fact]
        public void AnEdgeThatSettlesAtOnceIsPassedInAFewSteps()
        {
            var c = new AnalogCircuit();
            int a = c.Node("a"), b = c.Node("b");
            c.Add(new VoltageSource("V", a, 0, new PulseWaveform(0, 3.3, 1e-3, 5e-4 - 1e-9, 0, 1e-9, 1e-9)));
            c.Add(new Resistor("R", a, b, 220));
            c.Add(new Resistor("RI", b, 0, 1e6));
            c.Add(new Capacitor("CI", b, 0, 5e-12));
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 2e-4 });
            sim.Initialize(InitialState.OperatingPoint);
            int steps = 0;
            for (int i = 0; i < 100; i++) steps += sim.Step(1e-3).Substeps;
            _out.WriteLine($"{steps / 400.0:F2} steps a corner of the pulse, {steps / 200.0:F1} an edge");
            Assert.True(steps < 200 * 12, $"{steps / 200.0:F1} steps an edge");
        }

        /// <summary>
        /// Contacts parting under a resistive load tell no spark at any pace of the solver: nearer than a micrometre a supply of
        /// some volts crosses the gap for a moment, and below an arc's own falls nothing can burn in it.
        /// </summary>
        [Theory]
        [InlineData(5, 1000)]
        [InlineData(12, 1000)]
        [InlineData(12, 100)]
        [InlineData(24, 1000)]
        [InlineData(48, 4800)]
        public void ContactsPartingUnderAResistorTellNoSpark(double volts, double ohms)
        {
            foreach (double max in new[] { 1e-3, 2e-4, 1e-5, 1e-6 })
            {
                var c = new AnalogCircuit();
                int v = c.Node("v"), s = c.Node("s");
                c.Add(new VoltageSource("V", v, 0, volts));
                var contact = c.Add(new Switch("S1", v, s, true));
                c.Add(new Resistor("R", s, 0, ohms));
                var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = max });
                sim.Initialize(InitialState.OperatingPoint);
                sim.Step(1e-3);
                contact.Closed = false;
                sim.Step(2e-3);
                Assert.DoesNotContain(sim.Events, e => e.Code == EventCodes.GapBreakdown || e.Code == EventCodes.ArcOut);
                Assert.True(contact.ArcEnergy < 1e-6 && Math.Abs(sim.NodeVoltage(s)) < 1e-3, $"{volts} V, {ohms} Ω, step {max}: {contact.ArcEnergy:E1} J, {sim.NodeVoltage(s)} V");
            }
        }
    }
}
