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
    /// <summary>[calisma-noktasi] The DC operating point: solved to where it no longer moves, with every relay, amplifier and converter in the state its voltages put it in.</summary>
    public class OperatingPointTests
    {
        private readonly ITestOutputHelper _out;

        public OperatingPointTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData("irlz44n", 14.01733734, 1.5)]
        [InlineData("ao3400", 12.27632053, 1.05)]
        public void ATransistorJustPastItsThresholdCarriesItsCurrent(string transistor, double k, double threshold)
        {
            // a source follower: V_S = V_G − V_T − √(2·I/K) is a few millivolts past the threshold, where a search ended at a
            // thousandth of 12 V had it carrying five times the current its load takes
            foreach (double ohms in new[] { 1e3, 10e3, 55e3, 300e3 })
            {
                var volts = SpiceExportTests.Solve(SpiceExportTests.Circuit("follower", ("dc-source", "voltage=12;rs=0", "VCC GND"), (transistor, "", "VCC VCC S"),
                    ("resistor", FormattableString.Invariant($"resistance={ohms}"), "S GND")));
                double s = volts["S"], over = 12 - s - threshold;
                double carried = 0.5 * k * over * over * (1 + 0.01 * (12 - s));
                _out.WriteLine(FormattableString.Invariant($"{ohms} Ω: S {s:F6} V, {over * 1000:F4} mV past its threshold, {carried * 1e6:F3} µA carried, {s / ohms * 1e6:F3} µA taken"));
                Assert.InRange(carried / (s / ohms), 0.999, 1.001);
            }
        }

        [Fact]
        public void TwoDarlingtonsAreNotSolvedToHundredsOfKilovolts()
        {
            // every step of the search was within a thousandth of a node at −287 kV, and that was given as the answer
            var volts = SpiceExportTests.Solve(SpiceExportTests.Circuit("two Darlingtons", ("resistor", "resistance=39389.37", "N1 GND"), ("resistor", "resistance=39081.18", "N2 GND"), ("resistor", "resistance=91859.52", "N3 N2"),
                ("dc-source", "voltage=11.2755604;rs=0.2", "N2 GND"), ("dc-source", "voltage=13.26061375;rs=0.01", "N1 GND"), ("ntc-10k", "", "N2 N3"),
                ("tip120", "", "N2 N1 GND"), ("tip120", "", "N3 GND N2")));
            _out.WriteLine(string.Join(" ", volts.Select(n => FormattableString.Invariant($"{n.Key}={n.Value:G7}"))));
            Assert.All(volts.Values, v => Assert.InRange(v, -1, 13.3));
        }

        [Fact]
        public void EveryPartSettlesAtTheSamePointWhenSolvedAgain()
        {
            // a relay that had not pulled in, an amplifier fed from the wrong rail, a module drawing what it drew before: all gave
            // another answer the second time
            var library = PartLibrary.Default;
            var restless = new List<string>();
            int circuits = 0;
            foreach (var preset in library.Presets)
            {
                var definition = library.Get(preset.PartId);
                if (definition.Build == null || definition.Symbol is SymbolKind.Ground or SymbolKind.PowerRail) continue;
                for (int seed = 0; seed < 3; seed++)
                {
                    var random = new Random(seed * 7919 + circuits);
                    string R() => FormattableString.Invariant($"resistance={50 * Math.Pow(2000, random.NextDouble())}");
                    string V() => FormattableString.Invariant($"rs=1;voltage={random.NextDouble() * 20 - 6}");
                    var nets = new[] { "GND", "N1", "N2", "N3", "N4" };
                    var at = definition.Pins.Count <= 5 ? nets.OrderBy(_ => random.Next()).Take(definition.Pins.Count).ToArray() : definition.Pins.Select(_ => nets[random.Next(5)]).ToArray();
                    var compiled = CircuitCompiler.Compile(SpiceExportTests.Circuit(preset.Id,
                        ("resistor", R(), "N1 GND"), ("resistor", R(), "N2 N1"), ("resistor", R(), "N3 GND"), ("resistor", R(), "N4 N3"), ("resistor", R(), "N2 N4"),
                        ("dc-source", V(), "N1 GND"), ("dc-source", V(), "N3 GND"), (preset.Id, "", string.Join(" ", at))), library);
                    var solver = new AnalogSimulator(compiled.Circuit);
                    solver.Initialize();
                    Assert.True(solver.SolveOperatingPoint(), preset.Id);
                    circuits++;
                    // a gate or a driver fed from its own output has no point to settle at
                    if (!solver.StatesSettled)
                    {
                        restless.Add(preset.Id);
                        continue;
                    }

                    var first = compiled.NodeByNet.ToDictionary(n => n.Key, n => solver.NodeVoltage(n.Value));
                    Assert.True(solver.SolveOperatingPoint(), preset.Id);
                    foreach (var (net, node) in compiled.NodeByNet)
                        Assert.True(Math.Abs(solver.NodeVoltage(node) - first[net]) < 1e-4 + 1e-4 * Math.Abs(first[net]),
                            FormattableString.Invariant($"{preset.Id} (seed {seed}, pins on {string.Join(" ", at)}): {net} is {first[net]:G6} V, then {solver.NodeVoltage(node):G6} V"));
                }
            }

            _out.WriteLine($"{circuits} circuits; without a settled state: {string.Join(" ", restless)}");
            Assert.True(restless.Count < circuits / 100, string.Join(" ", restless));
        }

        private static (AnalogSimulator Solver, SwitchingRegulator Module, Func<string, double> V) Converter(string module, double volts, double ohms)
        {
            var circuit = SpiceExportTests.Circuit(module, ("dc-source", FormattableString.Invariant($"rs=0;voltage={volts}"), "IN GND"), (module, "", "IN GND OUT GND"),
                ("resistor", FormattableString.Invariant($"resistance={ohms};power=100"), "OUT GND"));
            var compiled = CircuitCompiler.Compile(circuit, PartLibrary.Default);
            var solver = new AnalogSimulator(compiled.Circuit);
            solver.Initialize(InitialState.OperatingPoint);
            return (solver, compiled.Circuit.Devices.OfType<SwitchingRegulator>().Single(), net => solver.NodeVoltage(compiled.NodeByNet[net]));
        }

        [Theory]
        [InlineData("lm2596-module", 12, 5, "set point")]
        [InlineData("lm2596-module", 5.5, 5, "out of duty")]
        [InlineData("lm2596-module", 12, 0.5, "current limit")]
        [InlineData("lm2596-module", 3, 5, "locked out")]
        [InlineData("mt3608-module", 3.7, 20, "set point")]
        [InlineData("mt3608-module", 9, 20, "past its diode")]
        [InlineData("xl6009-module", 9, 24, "set point")]
        public void AConverterIsRunningAtItsOperatingPoint(string module, double volts, double ohms, string held)
        {
            // it stood at 0 V, as at the moment it is plugged in: a DC sweep of any module's output was a row of zeros
            var (solver, m, v) = Converter(module, volts, ohms);
            double output = v("OUT"), amps = m.OutputCurrent, drawn = m.InputCurrent;
            double expected = held switch
            {
                "set point" => m.OutputVoltage,
                "out of duty" => (m.MaxDuty * volts - m.SwitchDrop) * ohms / (ohms + m.InductorResistance + m.SwitchResistance),
                "current limit" => m.CurrentLimit * ohms,
                "past its diode" => (volts - m.DiodeDrop) * ohms / (ohms + m.InductorResistance),
                _ => 0
            };
            _out.WriteLine(FormattableString.Invariant($"{module} from {volts} V into {ohms} Ω, {held}: {output:F5} V ({expected:F5} V), {amps:F4} A out, {drawn:F4} A in, efficiency {m.Efficiency:P1}"));
            Assert.InRange(output, expected * 0.999 - 1e-6, expected * 1.001 + 1e-6);
            Assert.InRange(amps, output / ohms * 0.9999 - 1e-6, output / ohms * 1.0001 + 1e-6);
            Assert.True(output * amps <= volts * drawn + 1e-9, "more power out than in");

            // and a run goes on from it: nothing moves
            double least = output, most = output;
            while (solver.Time < 0.02)
            {
                solver.Step(0.02 - solver.Time);
                least = Math.Min(least, v("OUT"));
                most = Math.Max(most, v("OUT"));
            }

            _out.WriteLine(FormattableString.Invariant($"  20 ms on: {least:F5} … {most:F5} V, {m.InputCurrent:F4} A in"));
            Assert.InRange(most - least, 0, 0.01 + 0.002 * output);
            Assert.InRange(m.InputCurrent, drawn * 0.99 - 1e-4, drawn * 1.01 + 1e-4);
        }

        private static (AnalogSimulator Solver, OpAmp Amp, VoltageSource Plus, VoltageSource Minus, Resistor Load, int Out) Follower(double volts, double ohms)
        {
            var c = new AnalogCircuit();
            int vp = c.Node("vp"), vn = c.Node("vn"), input = c.Node("in"), output = c.Node("out");
            var plus = c.Add(new VoltageSource("VP", vp, 0, 12));
            var minus = c.Add(new VoltageSource("VN", vn, 0, -12));
            c.Add(new VoltageSource("VI", input, 0, volts));
            var amp = c.Add(new OpAmp("U1", input, output, output, vp, vn));
            var load = c.Add(new Resistor("RL", output, 0, ohms));
            return (new AnalogSimulator(c), amp, plus, minus, load, output);
        }

        [Theory]
        [InlineData(4)]
        [InlineData(-4)]
        public void AnAmplifierTakesItsOutputsCurrentFromTheRailItComesFrom(double volts)
        {
            // at an operating point a sinking output's current came out of the positive rail
            var (solver, amp, plus, minus, _, output) = Follower(volts, 1000);
            solver.Initialize(InitialState.OperatingPoint);
            double load = volts / 1000, idle = 24 * amp.QuiescentCurrent / 5;
            _out.WriteLine(FormattableString.Invariant($"{solver.NodeVoltage(output):F4} V; {plus.Current * 1000:F4} mA from +12 V, {minus.Current * 1000:F4} mA from −12 V, {idle * 1000:F4} mA idle"));
            Assert.InRange(Math.Abs(solver.NodeVoltage(output) - volts), 0, 1e-3);
            Assert.InRange(Math.Abs(Math.Abs(plus.Current) - idle - Math.Max(0, load)), 0, 2e-6);
            Assert.InRange(Math.Abs(Math.Abs(minus.Current) - idle - Math.Max(0, -load)), 0, 2e-6);
        }

        [Fact]
        public void AnOutputComesBackFromItsCurrentLimitWhereItsLoadTakesLess()
        {
            // a comparator high at 10.5 V behind its 50 Ω: 320 Ω takes 28.4 mA of the 30 mA it can give; after a short it went on
            // giving 30 mA, 9.6 V
            var c = new AnalogCircuit();
            int vp = c.Node("vp"), input = c.Node("in"), output = c.Node("out");
            c.Add(new VoltageSource("VP", vp, 0, 12));
            c.Add(new VoltageSource("VI", input, 0, 1));
            c.Add(new OpAmp("U1", input, 0, output, vp, 0));
            var load = c.Add(new Resistor("RL", output, 0, 320));
            var solver = new AnalogSimulator(c);
            solver.Initialize(InitialState.OperatingPoint);
            double before = solver.NodeVoltage(output);
            load.Resistance = 1;
            Assert.True(solver.SolveOperatingPoint());
            double shorted = solver.NodeVoltage(output);
            load.Resistance = 320;
            Assert.True(solver.SolveOperatingPoint());
            double after = solver.NodeVoltage(output);
            _out.WriteLine(FormattableString.Invariant($"320 Ω: {before:F5} V; 1 Ω: {shorted:F5} V; 320 Ω again: {after:F5} V"));
            Assert.InRange(before, 10.5 * 320 / 370 - 0.02, 10.5 * 320 / 370 + 0.02);
            Assert.InRange(shorted, 0.0299, 0.0301);
            Assert.InRange(after, before - 1e-4, before + 1e-4);
        }
    }
}
