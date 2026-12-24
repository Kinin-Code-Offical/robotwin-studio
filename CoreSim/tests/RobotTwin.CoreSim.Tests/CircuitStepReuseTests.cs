using System;
using System.Collections.Generic;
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
    /// <summary>
    /// What a circuit's step does not do again: factors of columns that stand as they were, stamps that do not look at the
    /// solution, a second solve that would only repeat the first, a wire's loss worked out anew for a millionth of a kelvin, a
    /// device's whole report for its heat. Each against the way that does it all.
    /// </summary>
    [Trait("Category", "Analog")]
    public class CircuitStepReuseTests
    {
        private readonly ITestOutputHelper _out;

        public CircuitStepReuseTests(ITestOutputHelper output) => _out = output;

        // ------------------------------------------------------------------ factors

        /// <summary>[lu-parca] A few entries change from solve to solve: the columns made anew give, to the last bit, what all of them made anew do.</summary>
        [Fact]
        public void FactorsMadeAnewInPartAreTheWholeOnesToTheLastBit()
        {
            var rng = new Random(20261224);
            long all = 0, redone = 0;
            for (int trial = 0; trial < 60; trial++)
            {
                int n = rng.Next(4, 90);
                var rows = new List<int>();
                var cols = new List<int>();
                for (int i = 0; i < n; i++)
                {
                    rows.Add(i);
                    cols.Add(i);
                    for (int k = rng.Next(1, 4); k > 0; k--)
                    {
                        int j = rng.Next(n);
                        if (j == i) continue;
                        rows.Add(i);
                        cols.Add(j);
                    }
                }

                double Entry(int e) => rows[e] == cols[e] ? 20 + 10 * rng.NextDouble() : rng.NextDouble() * 4 - 2;
                var values = Enumerable.Range(0, rows.Count).Select(Entry).ToArray();
                var first = values.ToArray();
                var part = new SparseLu();
                Assert.True(part.Analyze(n, values.Length, rows.ToArray(), cols.ToArray(), values));
                for (int solve = 0; solve < 25; solve++)
                {
                    for (int k = solve % 5 == 4 ? 0 : rng.Next(1, 4); k > 0; k--)
                    {
                        int e = rng.Next(values.Length);
                        values[e] = Entry(e);
                    }

                    var whole = new SparseLu();
                    Assert.True(whole.Analyze(n, values.Length, rows.ToArray(), cols.ToArray(), first));   // the same order of pivots
                    Assert.True(whole.Refactor(values));
                    Assert.True(part.Refactor(values));
                    var b = Enumerable.Range(0, n).Select(_ => rng.NextDouble() - 0.5).ToArray();
                    double[] x = new double[n], y = new double[n];
                    Assert.True(whole.Solve(b.ToArray(), x));
                    Assert.True(part.Solve(b.ToArray(), y));
                    Assert.Equal(x.Select(BitConverter.DoubleToInt64Bits), y.Select(BitConverter.DoubleToInt64Bits));
                }

                all += part.Columns.All;
                redone += part.Columns.Redone;
            }

            _out.WriteLine($"{redone} of {all} columns made anew");
            Assert.True(redone < 0.6 * all, $"{redone} of {all} columns made anew");
        }

        /// <summary>[lu-parca] A pivot that fails half way leaves factors of two matrices behind: the next ones are made whole.</summary>
        [Fact]
        public void FactorsLeftHalfWayAreNotBuiltOn()
        {
            int[] rows = { 0, 0, 1, 1, 2, 2, 2 }, cols = { 0, 1, 0, 1, 1, 2, 0 };
            double[] good = { 4, 1, 1, 3, 1, 5, 0.5 }, bad = { 4, 1, 4, 1, 1, 5, 0.5 };   // bad: two rows alike
            var lu = new SparseLu();
            Assert.True(lu.Analyze(3, 7, rows, cols, good));
            Assert.True(lu.Refactor(good));
            Assert.False(lu.Refactor(bad));
            Assert.True(lu.Refactor(good));
            var x = new double[3];
            Assert.True(lu.Solve(new double[] { 5, 4, 6.5 }, x));
            foreach (double v in x) Assert.Equal(1, v, 12);
        }

        // ------------------------------------------------------------------ stamps and iterations

        /// <summary>
        /// Off one battery: a motor driven by pulses, a regulator with a lamp behind it, a blocked diode; with
        /// <paramref name="transistors"/> the motor hangs on a transistor with its flyback diode and another one inverts the
        /// pulses, with <paramref name="amplifier"/> an amplifier follows the battery.
        /// </summary>
        private static AnalogCircuit Mixed(bool transistors = true, bool amplifier = true)
        {
            var c = new AnalogCircuit();
            int cell = c.Node("cell"), plus = c.Node("plus"), low = c.Node("low"), gate = c.Node("gate"), drive = c.Node("drive"), five = c.Node("five"), led = c.Node("led");
            int amp = c.Node("amp"), div = c.Node("div");
            c.Add(new VoltageSource("V", cell, 0, 11.1));
            c.Add(new Resistor("RI", cell, plus, 0.08));
            c.Add(new Capacitor("CB", plus, 0, 220e-6) { SeriesResistance = 0.05 });
            c.Add(new VoltageSource("G", drive, 0, new PulseWaveform(0, 5, 1e-3, 0.42e-3, delay: 0.03e-3)));
            c.Add(new Resistor("RG", drive, gate, transistors ? 150 : 0.4));
            if (transistors)
            {
                int b = c.Node("b"), k = c.Node("k");
                c.Add(new Mosfet("Q", low, gate, 0, Polarity.N));
                c.Add(new DcMotor("M", plus, low));
                c.Add(new Resistor("RB", drive, b, 4700));
                c.Add(new Resistor("RC", five, k, 1000));
                c.Add(new Bjt("T", k, b, 0, Polarity.N));
            }
            else
            {
                c.Add(new DcMotor("M", gate, 0));
                c.Add(new Resistor("RD", low, 0, 1e4));
            }

            c.Add(new Diode("DF", low, plus));
            c.Add(new LinearRegulator("U", plus, 0, five, 5));
            c.Add(new Capacitor("CO", five, 0, 10e-6));
            c.Add(new Resistor("RL", five, led, 220));
            c.Add(new Led("L", led, 0, 2.0));
            c.Add(new Resistor("R1", plus, div, 10e3));
            c.Add(new Resistor("R2", div, 0, 4.7e3));
            c.Add(new Resistor("RA", amp, 0, 2200));
            if (amplifier) c.Add(new OpAmp("A", div, amp, amp, plus, 0));
            else c.Add(new Resistor("RS", div, amp, 100));
            return c;
        }

        private static (AnalogSimulator Sim, List<double[]> Trace, long Iterations, long Steps) Run(AnalogCircuit c, bool plain, double seconds, double slice)
        {
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 2e-4, SplitIndependentParts = true }) { Plain = plain };
            sim.Initialize(InitialState.OperatingPoint);
            var trace = new List<double[]>();
            long iterations = 0, steps = 0;
            for (int i = 0, n = (int)Math.Round(seconds / slice); i < n; i++)
            {
                sim.Step(slice);
                iterations += sim.Statistics.NewtonIterations;
                steps += sim.Statistics.Substeps + sim.Statistics.RejectedSteps;
                trace.Add(c.NodeNames.Skip(1).Select(name => sim.NodeVoltage(name)).ToArray());
            }

            return (sim, trace, iterations, steps);
        }

        /// <summary>
        /// [damga-taban] [ilk-tur] The same circuit with every device stamped in every iteration and every step solved at least
        /// twice, both against steps of a fifth of a microsecond: what is not done again costs nothing of the answer, and a
        /// circuit of drives, lamps and regulators is solved for little more than one solve a step.
        /// </summary>
        [Theory]
        [InlineData(false, false, 0.2)]
        [InlineData(true, false, 0.95)]   // a transistor's edges take the iterations they take
        [InlineData(true, true, 1.0)]     // an amplifier's stamp is judged by what it reads, its supply among it
        public void AStepThatDoesNothingTwiceIsAsGoodAsOneThatDoesItAll(bool transistors, bool amplifier, double most)
        {
            var fine = new AnalogSimulator(Mixed(transistors, amplifier), new AnalogOptions { MaxStep = 2e-7, ErrorRelTol = 1e-5 }) { Plain = true };
            fine.Initialize(InitialState.OperatingPoint);
            var truth = new List<double[]>();
            for (int i = 0; i < 120; i++)
            {
                fine.Step(1e-4);
                truth.Add(fine.Circuit.NodeNames.Skip(1).Select(name => fine.NodeVoltage(name)).ToArray());
            }

            double Off(List<double[]> t) => Math.Sqrt(t.Select((r, i) => r.Select((v, j) => (v - truth[i][j]) * (v - truth[i][j])).Sum()).Average());
            var plain = Run(Mixed(transistors, amplifier), true, 0.012, 1e-4);
            var quick = Run(Mixed(transistors, amplifier), false, 0.012, 1e-4);
            double a = Off(plain.Trace), b = Off(quick.Trace);
            _out.WriteLine($"iterations {plain.Iterations} -> {quick.Iterations} for {plain.Steps} and {quick.Steps} steps; {a * 1e3:F3} and {b * 1e3:F3} mV off");
            Assert.True(b < 1.03 * a + 1e-5, $"{b * 1e3:F3} mV off, {a * 1e3:F3} mV when everything is done again");
            long more = quick.Iterations - quick.Steps, moreBefore = plain.Iterations - plain.Steps;   // past the one every step takes
            Assert.True(more < most * moreBefore, $"{more} solves past the first of a step, {moreBefore} when everything is done again");
        }

        /// <summary>
        /// A conductance until a moment, from then on one that depends on its own voltage: it reads the solution for the first
        /// time in the middle of a run, and its stamp is not one of those kept from then on.
        /// </summary>
        private sealed class LateReader : AnalogDevice
        {
            private readonly int _node;

            public LateReader(string id, int node) : base(id) => _node = node;

            public override bool IsNonlinear => true;

            public override double NextBreakpoint(double time) => time < 1e-3 ? 1e-3 : double.PositiveInfinity;

            public override void Stamp(StampContext ctx)
            {
                if (ctx.Time <= 1e-3 + 1e-12)
                {
                    ctx.AddConductance(_node, 0, 1e-3);
                    return;
                }

                double v = ctx.V(_node);   // i = 2 mA/V^2 · v^2
                double g = 2 * 2e-3 * v;
                ctx.AddConductance(_node, 0, g);
                ctx.AddCurrent(_node, 0, 2e-3 * v * v - g * v);
            }
        }

        [Fact]
        public void ADeviceThatStartsToLookIsStampedAnewFromThenOn()
        {
            var c = new AnalogCircuit();
            int a = c.Node("a"), b = c.Node("b");
            c.Add(new VoltageSource("V", a, 0, 5));
            c.Add(new Resistor("R", a, b, 1000));
            c.Add(new LateReader("X", b));
            var run = Run(c, false, 3e-3, 1e-4);
            Assert.Equal(2.5, run.Trace[5][1], 6);
            // (5 − v)/1000 = 0.002 v²: v = (−1 + √(1 + 40))/4
            Assert.Equal((Math.Sqrt(41) - 1) / 4, run.Trace[^1][1], 6);
        }

        /// <summary>A diode switched far from where it stood is not taken at its first solve.</summary>
        [Fact]
        public void ADiodeThatTurnsOnIsSolvedToItsOwnCurve()
        {
            var c = new AnalogCircuit();
            int a = c.Node("a"), k = c.Node("k");
            c.Add(new VoltageSource("V", a, 0, new PulseWaveform(-20, 5, 1e-3, 0.5e-3, delay: 0.25e-3)));
            c.Add(new Resistor("R", a, k, 1000));
            var diode = new Diode("D", k, 0);
            c.Add(diode);
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 2e-4 });
            sim.Initialize(InitialState.OperatingPoint);
            double worst = 0;
            for (int i = 0; i < 60; i++)
            {
                sim.Step(5e-5);
                double through = (sim.NodeVoltage("a") - sim.NodeVoltage("k")) / 1000;   // the resistor's current against the diode's own law
                worst = Math.Max(worst, Math.Abs(through - diode.Current) / Math.Max(1e-6, Math.Abs(through)));
            }

            _out.WriteLine($"{worst:E1} of the current off the diode's curve");
            Assert.True(worst < 1e-3, $"{worst:E1} of the current off the diode's curve");
        }

        // ------------------------------------------------------------------ ready worlds

        public static IEnumerable<object[]> Worlds() => new[] { "car", "servo-arm", "displays", "production-line", "mini-drone", "ps5-car", "factory-cell", "motor-glider" }
            .Where(n => WorldCatalog.Names.Contains(n)).Select(n => new object[] { n });

        /// <summary>
        /// [devre-defteri] The heat a device is asked for is what its report says, and one said to give none reports none.
        /// (Whether it is what the device takes from the circuit, reported or not: ToldPowerTests.)
        /// </summary>
        [Theory]
        [MemberData(nameof(Worlds))]
        public void TheHeatAskedForIsTheHeatReported(string name)
        {
            using var run = new WorldRunner(WorldCatalog.Build(name, PartLibrary.Default)!, new RunnerOptions { Firmware = false });
            var asked = new HashSet<string>();
            for (int i = 0; i < 6; i++)
            {
                run.Step(0.004);
                foreach (var d in run.Simulator!.Circuit.Devices)
                {
                    var said = new Heat();
                    d.Report(said);
                    if (!d.ReportsHeat) Assert.True(said.Times == 0, $"{d.Id} ({d.GetType().Name}) reports heat and is said not to");
                    double now = d.HeatNow;
                    if (double.IsNaN(now) || said.Times == 0) continue;
                    asked.Add(d.GetType().Name);
                    Assert.True(Math.Abs(Math.Abs(now) - said.Power) <= 1e-12 * Math.Max(1, said.Power), $"{d.Id} ({d.GetType().Name}): {now:R} W asked, {said.Power:R} W reported");
                }
            }

            _out.WriteLine(string.Join(", ", asked.OrderBy(s => s)));
            Assert.NotEmpty(asked);
        }

        private sealed class Heat : ISignalSink
        {
            public double Power;
            public int Times;

            public void Write(string deviceId, string key, double value)
            {
                if (key != "P" && key != "PLOSS") return;
                Times++;
                if (double.IsFinite(value)) Power += Math.Abs(value);
            }
        }

        /// <summary>[yayin-sorulunca] The signals are those of the last step whenever they are asked for, however seldom.</summary>
        [Fact]
        public void SignalsAskedForAfterManyStepsAreTheLastStepsOwn()
        {
            var c = Mixed();
            var seldom = new AnalogSimulator(c, new AnalogOptions { MaxStep = 2e-4 });
            var often = new AnalogSimulator(Mixed(), new AnalogOptions { MaxStep = 2e-4 });
            seldom.Initialize(InitialState.OperatingPoint);
            often.Initialize(InitialState.OperatingPoint);
            for (int i = 0; i < 100; i++)
            {
                seldom.Step(1e-4);
                often.Step(1e-4);
                Assert.Equal(often.NodeVoltage("low"), often.Signals["NET:low"]);
            }

            Assert.Equal(often.Signals.OrderBy(s => s.Key, StringComparer.Ordinal), seldom.Signals.OrderBy(s => s.Key, StringComparer.Ordinal));
            Assert.Equal(seldom.NodeVoltage("led"), seldom.Signals["NET:led"]);
        }

        // ------------------------------------------------------------------ a wire's loss

        /// <summary>[tel-kayip] A wire's loss followed along its slope while it warms and cools, against the loss worked out each time.</summary>
        [Theory]
        [InlineData(0.2, 0.3)]
        [InlineData(1.0, 0)]
        [InlineData(0.05, 0)]
        public void AWiresLossFollowedAlongItsSlopeIsItsLoss(double diameterMm, double insulationMm)
        {
            var rng = new Random(7);
            var wire = new HeatedWire("W", 1, 0, WireMaterial.Copper, diameterMm * 1e-3, 0.4) { Insulation = insulationMm * 1e-3 };
            double t = 25, worst = 0, up = 1;
            for (int i = 0; i < 60000; i++)
            {
                t += up * rng.NextDouble() * (i % 7 == 0 ? 0.2 : 0.02);
                if (t > 700) up = -1;
                if (t < 25.5) up = 1;
                double whole = wire.SurfaceLoss(t, 25), near = wire.SurfaceLossNear(t, 25);
                worst = Math.Max(worst, Math.Abs(near - whole) / Math.Max(1e-6, Math.Abs(whole)));
            }

            _out.WriteLine($"{worst:E1} of the loss off at most");
            Assert.True(worst < 3e-5, $"{worst:E1} of the loss off");
        }
    }
}
