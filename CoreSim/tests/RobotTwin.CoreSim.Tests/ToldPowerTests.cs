using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Instruments;
using RobotTwin.CoreSim.Libraries;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [devre-isi] What a part says it turns into heat against what its own equations take from the circuit: the solved
    /// circuit's voltages, each device's stamp alone put on them, Σ V·I over its pins. A second formula beside the solved one
    /// drifts from it unseen: a motor driver of 6.7 W and a converter of 12 W told none at all.
    /// </summary>
    public class ToldPowerTests
    {
        private sealed class Sink : ISignalSink
        {
            public readonly Dictionary<string, double> Told = new Dictionary<string, double>();
            public void Write(string deviceId, string key, double value) => Told[key] = value;
        }

        private static readonly FieldInfo Solved = typeof(AnalogSimulator).GetField("_x", BindingFlags.NonPublic | BindingFlags.Instance)!;

        /// <summary>What a device (with those it is made of) takes from the circuit where it stands solved (W).</summary>
        private static double Takes(AnalogSimulator solver, AnalogDevice d)
        {
            var x = (double[])Solved.GetValue(solver)!;
            var mna = new MnaSystem();
            mna.Resize(solver.UnknownCount);
            mna.Clear();
            var ctx = new StampContext { Mna = mna, X = x, Time = solver.Time, Dt = 1e-3, AmbientTempC = 25, Moved = d.Moved };
            foreach (var own in solver.Circuit.Devices)
                if (own == d || own.Id.StartsWith(d.Id + "#", StringComparison.Ordinal) && !(own is Capacitor)) own.Stamp(ctx);
            var op = d as OpAmp;   // (its pole is a node of its own, fed from ground)
            bool Outside(int n) => op == null || n == op.Output || n == op.PositiveRail || n == op.NegativeRail || n == op.Inverting || n == op.NonInverting;
            int nodes = solver.Circuit.NodeCount;
            double power = 0;
            foreach (var e in mna.Entries())
                if (e.Key.Row < nodes && Outside(e.Key.Row + 1)) power += e.Value * x[e.Key.Col] * x[e.Key.Row];
            for (int n = 1; n <= nodes; n++)
                if (Outside(n)) power -= mna.GetRhs(n - 1) * x[n - 1];
            return power;
        }

        /// <summary>A part with its pins on nodes picked at random, among random resistors and two supplies.</summary>
        internal static AnalogSimulator Network(string preset, PartDefinition definition, int seed)
        {
            var random = new Random(seed * 1000 + preset.Length);
            string R() => (5 * Math.Pow(2000, random.NextDouble())).ToString("R", CultureInfo.InvariantCulture);
            // every third at voltages past most ratings: a burnt or shorted part is judged as well
            string V() => ((random.NextDouble() * 20 - 6) * (seed % 3 == 2 ? 6 : 1)).ToString("R", CultureInfo.InvariantCulture);
            var nets = new[] { "GND", "N1", "N2", "N3", "N4", "N5" };
            var at = definition.Pins.Count <= nets.Length ? nets.OrderBy(_ => random.Next()).Take(definition.Pins.Count).ToArray()
                : Enumerable.Range(0, definition.Pins.Count).Select(_ => nets[random.Next(nets.Length)]).ToArray();
            var circuit = SpiceExportTests.Circuit(preset,
                ("resistor", "resistance=" + R(), "N1 GND"), ("resistor", "resistance=" + R(), "N2 N1"), ("resistor", "resistance=" + R(), "N3 GND"),
                ("resistor", "resistance=" + R(), "N4 N3"), ("resistor", "resistance=" + R(), "N2 N4"), ("resistor", "resistance=" + R(), "N5 N4"),
                ("dc-source", "rs=1;voltage=" + V(), "N1 GND"), ("dc-source", "rs=1;voltage=" + V(), "N3 GND"), (preset, "", string.Join(" ", at)));
            var solver = new AnalogSimulator(CircuitCompiler.Compile(circuit, SpiceExportTests.Library).Circuit);
            solver.Options.AveragePwm = seed % 2 == 1;
            foreach (var pin in solver.Circuit.Devices.OfType<DigitalPin>())
            {
                pin.Mode = (PinMode)random.Next(4);
                if (random.Next(3) == 0) pin.SetPwm(490, random.NextDouble(), 0);
            }

            return solver;
        }

        /// <summary>Runs it 50 ms; what each device held and took one millisecond before the end. False for a circuit no real one could settle.</summary>
        internal static bool Settle(AnalogSimulator solver, out Dictionary<AnalogDevice, double> held, out Dictionary<AnalogDevice, double> took)
        {
            held = took = new Dictionary<AnalogDevice, double>();
            try
            {
                solver.Initialize();
                for (int i = 0; i < 49; i++) solver.Step(1e-3);
                held = solver.Circuit.Devices.ToDictionary(d => d, d => d.Stored);
                took = solver.Circuit.Devices.ToDictionary(d => d, d => Takes(solver, d));
                solver.Step(1e-3);
                solver.Step(1e-6);   // (what switched at the last step's end is solved for)
                return true;
            }
            catch (AnalogSimulationException)
            {
                return false;
            }
        }

        [Fact]
        public void EveryPartTurnsIntoHeatWhatItTakesFromTheCircuit()
        {
            // what they take is not all heat: turned into work or carried elsewhere, each booked where it goes
            var works = new HashSet<string> { nameof(DcMotor), nameof(StepperMotor), nameof(Servo), nameof(Peltier), nameof(MotorLoad) };
            var wrong = new List<string>();
            var judged = new Dictionary<string, int>();
            foreach (var preset in SpiceExportTests.Library.Presets)
            {
                var definition = SpiceExportTests.Library.Get(preset.PartId);
                if (definition.Symbol is SymbolKind.Ground or SymbolKind.PowerRail || definition.Build == null) continue;
                for (int seed = 0; seed < 12; seed++)
                {
                    var solver = Network(preset.Id, definition, seed);
                    if (!Settle(solver, out var held, out var before)) continue;
                    foreach (var d in solver.Circuit.Devices)
                    {
                        string kind = d.GetType().Name;
                        if (d.Id.Contains("#") || works.Contains(kind) || d is VoltageSource || d is CurrentSource || d is BenchSupply || d is Battery) continue;
                        if (d is Capacitor || d is Inductor) continue;   // what passes through them is filled in and given back: their own tests
                        double takes = Takes(solver, d), heat = CircuitBooks.HeatNow(d);
                        if (Math.Abs(d.Stored - held[d]) / 1e-3 > 1e-3 * Math.Abs(takes) + 1e-6) continue;   // still filling or emptying
                        if (Math.Abs(takes - before[d]) > 0.005 * Math.Abs(takes) + 1e-5) continue;   // still moving
                        var sink = new Sink();
                        d.Report(sink);
                        if (sink.Told.TryGetValue("ARC", out double arc) && arc != 0) continue;   // its gap grows from step to step
                        judged[kind] = judged.TryGetValue(kind, out int n) ? n + 1 : 1;
                        if (Math.Abs(takes - heat) > 0.01 * Math.Abs(takes) + 1e-4)
                            wrong.Add(FormattableString.Invariant($"{preset.Id}#{seed} {kind} takes {takes:G5} W, turns {heat:G5} W into heat, {d.Failure}"));
                    }
                }
            }

            Assert.True(wrong.Count == 0, wrong.Count + " wrong:\n" + string.Join("\n", wrong.GroupBy(w => w.Split(' ')[1]).SelectMany(g => g.Take(6))));
            foreach (string kind in new[] { nameof(AveragedPwmDriver), nameof(SwitchingRegulator), nameof(LinearRegulator), nameof(DigitalPin), nameof(OpAmp), nameof(Bjt), nameof(Mosfet),
                nameof(LogicGate), nameof(Relay), nameof(Potentiometer), nameof(Switch), nameof(ResettableFuse), nameof(SupplySelector), nameof(ControlledSource), nameof(QuadratureEncoder), nameof(StepperDriver), nameof(Multimeter) })
                Assert.True(judged.TryGetValue(kind, out int count) && count >= 5, $"{kind} was judged {(judged.TryGetValue(kind, out int c) ? c : 0)} times");
        }

        private static AnalogSimulator Settled(AnalogCircuit c, double seconds = 0.1, Action<AnalogSimulator>? set = null)
        {
            var solver = new AnalogSimulator(c);
            set?.Invoke(solver);
            solver.Initialize();
            for (int i = 0; i < seconds * 1000; i++) solver.Step(1e-3);
            return solver;
        }

        [Fact]
        public void ASensorsOutputFallsUnderItsLoad()
        {
            // 2.5 V behind 100 Ω into 100 Ω: 1.25 V. (Its output resistance had the other sign: loaded, it gave more than its level.)
            var c = new AnalogCircuit();
            int supply = c.Node("5V"), o = c.Node("OUT");
            c.Add(new VoltageSource("V", supply, 0, new DcWaveform(5)));
            var sensor = c.Add(new ControlledSource("S", o, supply, 0) { Level = 0.5, OutputResistance = 100, SupplyCurrent = 0 });
            var load = c.Add(new Resistor("RL", o, 0, 100));
            var solver = Settled(c);
            Assert.Equal(1.25, solver.NodeVoltage(o), 6);
            Assert.Equal(1.25 * 1.25 / 100, load.Power, 6);
        }

        [Fact]
        public void ASensorsOutputPulledUpSinksToGround()
        {
            // at zero volts, 5 V through 400 Ω into its 100 Ω: 10 mA to ground, none of it back into the supply
            var c = new AnalogCircuit();
            int supply = c.Node("5V"), o = c.Node("OUT"), pull = c.Node("PULL");
            var feeds = c.Add(new VoltageSource("V", supply, 0, new DcWaveform(5)));
            var pulls = c.Add(new VoltageSource("P", pull, 0, new DcWaveform(5)));
            c.Add(new Resistor("RP", pull, o, 400));
            var sensor = c.Add(new ControlledSource("S", o, supply, 0) { Level = 0, OutputResistance = 100, SupplyCurrent = 0 });
            var solver = Settled(c);
            Assert.Equal(1.0, solver.NodeVoltage(o), 6);
            Assert.Equal(0.010, Math.Abs(pulls.Current), 6);
            Assert.Equal(0.0, feeds.Current, 9);
            Assert.Equal(0.010 * 1.0, CircuitBooks.HeatNow(sensor), 6);
        }

        [Fact]
        public void AnEncodersOutputFallsUnderItsLoad()
        {
            var c = new AnalogCircuit();
            int supply = c.Node("5V"), a = c.Node("A"), b = c.Node("B");
            c.Add(new VoltageSource("V", supply, 0, new DcWaveform(5)));
            c.Add(new QuadratureEncoder("E", a, b, supply, 0, () => 0.2) { OutputResistance = 220, SupplyCurrent = 0 });
            c.Add(new Resistor("RA", a, 0, 220));
            c.Add(new Resistor("RB", b, 0, 220));
            var solver = Settled(c);
            foreach (int n in new[] { a, b })
            {
                double v = solver.NodeVoltage(n);
                Assert.True(Math.Abs(v - 2.5) < 1e-6 || Math.Abs(v) < 1e-6, $"{v} V under a load of its own resistance");
            }

            Assert.True(solver.NodeVoltage(a) > 1 || solver.NodeVoltage(b) > 1, "neither output is high at this angle");
        }

        [Fact]
        public void APwmPinWithNothingOnItDrawsNothing()
        {
            // Averaged, its two switches stood in series over the supply: 50 mA from 5 V into nothing.
            var c = new AnalogCircuit();
            int supply = c.Node("5V"), o = c.Node("PIN");
            var feeds = c.Add(new VoltageSource("V", supply, 0, new DcWaveform(5)));
            var pin = c.Add(new DigitalPin("D", o, supply, 0) { Mode = PinMode.OutputHigh });
            c.Add(new Resistor("RL", o, 0, 1e9));
            pin.SetPwm(490, 0.5, 0);
            var solver = Settled(c, 0.1, s => s.Options.AveragePwm = true);
            Assert.Equal(2.5, solver.NodeVoltage(o), 3);
            Assert.True(Math.Abs(feeds.Current) < 1e-5, $"{feeds.Current} A into nothing");
        }

        [Fact]
        public void ABurntPinTellsNoCurrent()
        {
            // 5 V straight into 1 Ω: past what it bears. (It went on telling the current it burnt at.)
            var c = new AnalogCircuit();
            int supply = c.Node("5V"), o = c.Node("PIN");
            c.Add(new VoltageSource("V", supply, 0, new DcWaveform(5)));
            var pin = c.Add(new DigitalPin("D", o, supply, 0) { Mode = PinMode.OutputHigh });
            c.Add(new Resistor("RL", o, 0, 1));
            var solver = Settled(c, 5, s => s.Options.EnableDamage = true);
            Assert.True(pin.IsFailed, $"it still stands at {pin.Current} A");
            Assert.Equal(solver.NodeVoltage(o) / 1.0, pin.Current, 6);
        }

        [Fact]
        public void AModuleWithItsSupplyTurnedRoundGivesNothing()
        {
            // −5 V over its supply, its output on 1 kΩ: it drives nothing. (An absolute one gave its level from any supply.)
            var c = new AnalogCircuit();
            int supply = c.Node("VCC"), o = c.Node("OUT");
            c.Add(new VoltageSource("V", supply, 0, new DcWaveform(-5)));
            c.Add(new ControlledSource("S", o, supply, 0, false) { Level = 2.5 });
            c.Add(new Resistor("RL", o, 0, 1000));
            Assert.Equal(0.0, Settled(c).NodeVoltage(o), 6);
        }

        [Fact]
        public void ASensorsOutputStaysUnderItsSupply()
        {
            // a 3.3 V output on a 3 V supply gives 3 V
            var c = new AnalogCircuit();
            int supply = c.Node("VCC"), o = c.Node("OUT");
            c.Add(new VoltageSource("V", supply, 0, new DcWaveform(3)));
            c.Add(new ControlledSource("S", o, supply, 0, false) { Level = 3.3 });
            c.Add(new Resistor("RL", o, 0, 1e6));
            Assert.Equal(3.0, Settled(c).NodeVoltage(o), 3);
        }

        [Fact]
        public void ARegulatorFedBackwardsGivesNoPower()
        {
            // −6 V at its input, its output held near zero by 30 Ω: what it conducts can only be lost in it.
            var c = new AnalogCircuit();
            int i = c.Node("IN"), o = c.Node("OUT");
            c.Add(new VoltageSource("V", i, 0, new DcWaveform(-6)));
            var reg = c.Add(new LinearRegulator("U", i, 0, o, 5.0));
            c.Add(new Resistor("RL", o, 0, 30));
            var solver = Settled(c);
            double takes = Takes(solver, reg);
            Assert.True(takes >= -1e-9, $"it gives {-takes} W");
            Assert.InRange(solver.NodeVoltage(o), -6.0, 1e-3);
        }

        [Fact]
        public void AConverterShortedThroughDrawsFromItsInput()
        {
            var c = new AnalogCircuit();
            int i = c.Node("IN"), o = c.Node("OUT");
            var feeds = c.Add(new VoltageSource("V", i, 0, new DcWaveform(12)));
            var buck = c.Add(new SwitchingRegulator("U", ConverterTopology.Buck, i, 0, o) { OutputVoltage = 5 });
            var load = c.Add(new Resistor("RL", o, 0, 12));
            var solver = Settled(c);
            Assert.Equal(5.0, solver.NodeVoltage(o), 1);
            typeof(AnalogDevice).GetProperty(nameof(AnalogDevice.Failure))!.SetValue(buck, FailureMode.Short);
            for (int k = 0; k < 20; k++) solver.Step(1e-3);
            Assert.Equal(12 * 12 / 12.05, solver.NodeVoltage(o), 3);
            Assert.Equal(load.Power + CircuitBooks.HeatNow(buck), Math.Abs(feeds.Voltage * feeds.Current), 4);
        }

        [Fact]
        public void ACapacitorsSeriesResistanceTakesHalfOfWhatFillsIt()
        {
            // Charged from a fixed voltage through its own resistance: ½CV² held, ½CV² turned into heat, whatever the resistance.
            foreach (double esr in new[] { 1.0, 10.0 })
            {
                var c = new AnalogCircuit();
                int n = c.Node("N");
                var feeds = c.Add(new VoltageSource("V", n, 0, new DcWaveform(10)));
                var cap = c.Add(new Capacitor("C", n, 0, 100e-6) { SeriesResistance = esr, InitialVoltage = 0 });
                var solver = new AnalogSimulator(c);
                solver.Initialize();
                double heat = 0, dt = esr * 100e-6 / 400;
                for (int k = 0; k < 4000; k++)
                {
                    solver.Step(dt);
                    heat += CircuitBooks.HeatNow(cap) * dt;
                }

                Assert.Equal(0.5 * 100e-6 * 100, cap.Stored, 6);
                Assert.InRange(heat, 0.99 * cap.Stored, 1.01 * cap.Stored);
            }
        }

        [Fact]
        public void AStepperDriversOutputLoadedToGroundIsFedByItsSupply()
        {
            // One output of a bridge that holds its motor through 100 Ω to ground: what the load takes, the supply gives.
            var c = new AnalogCircuit();
            int vm = c.Node("VM"), a1 = c.Node("A1"), a2 = c.Node("A2"), b1 = c.Node("B1"), b2 = c.Node("B2"), vdd = c.Node("VDD");
            var feeds = c.Add(new VoltageSource("V", vm, 0, new DcWaveform(12)));
            var logic = c.Add(new VoltageSource("L", vdd, 0, new DcWaveform(5)));
            var driver = c.Add(new StepperDriver("U", StepperChip.A4988, vm, 0, a1, a2, b1, b2, vdd, 0, 0, 0, 0, 0, 0, vdd, vdd));
            var motor = c.Add(new StepperMotor("M", a1, a2, b1, b2));
            var load = c.Add(new Resistor("RL", a1, 0, 100));
            Settled(c, 0.2);
            double given = Math.Abs(feeds.Voltage * feeds.Current) + Math.Abs(logic.Voltage * logic.Current);
            Assert.True(load.Power > 0.01, $"the load takes {load.Power} W");
            Assert.InRange(given - load.Power - CircuitBooks.HeatNow(driver) - CircuitBooks.HeatNow(motor), -2e-3, 2e-3);
        }
    }
}
