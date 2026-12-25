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
    /// [zayif-besleme] Parts that pull their own supply down. A servo and a sensor's output stopped at a threshold and started again
    /// above it, at the shortest steps there are: a servo on 5 V through 10 Ω had the circuit given up in its first milliseconds.
    /// </summary>
    public class WeakSupplyTests
    {
        private readonly ITestOutputHelper _out;

        public WeakSupplyTests(ITestOutputHelper output) => _out = output;

        private static (AnalogSimulator Solver, Servo Servo, int Supply) Fed(double volts, double ohms, double farads)
        {
            var c = new AnalogCircuit();
            int source = c.Node("B"), supply = c.Node("S"), signal = c.Node("SIG");
            c.Add(new VoltageSource("V", source, 0, new DcWaveform(volts)));
            c.Add(new Resistor("R", source, supply, ohms));
            if (farads > 0) c.Add(new Capacitor("C", supply, 0, farads));
            c.Add(new VoltageSource("P", signal, 0, new PulseWaveform(0, 5, 20e-3, 2e-3)));
            var servo = c.Add(new Servo("M", supply, 0, signal));
            var solver = new AnalogSimulator(c);
            solver.Initialize();
            return (solver, servo, supply);
        }

        [Theory]
        [InlineData(5, 0.1)]
        [InlineData(5, 8)]
        [InlineData(5, 10)]
        [InlineData(5, 20)]
        [InlineData(5, 100)]
        [InlineData(3.5, 5)]
        [InlineData(3.05, 10)]
        [InlineData(2, 1)]
        public void AServoTurnsWithWhatItsSupplyGives(double volts, double ohms)
        {
            foreach (double farads in new[] { 0, 1e-7, 1e-4 })
            {
                var (solver, servo, supply) = Fed(volts, ohms, farads);
                long steps = 0;
                double turning = 0;
                for (int ms = 1; ms <= 200; ms++)
                {
                    solver.Step(1e-3);
                    steps += solver.Statistics.Substeps;
                    double v = solver.NodeVoltage(supply);
                    if (farads == 0) Assert.Equal(servo.SupplyCurrent, (volts - v) / ohms, 4);   // Kirchhoff, with what it says it takes
                    if (ms == 40) turning = v;
                }

                _out.WriteLine(FormattableString.Invariant($"{volts} V {ohms} ohm {farads} F: {steps} steps, {servo.AngleDeg:F1} deg, {turning:F3} V while it turns"));
                Assert.True(steps < 2000, steps + " steps");
                if (volts < 2.5) Assert.Equal(90.0, servo.AngleDeg);
                else Assert.True(servo.AngleDeg > 91, servo.AngleDeg + " deg");
            }
        }

        [Fact]
        public void AServoWithItsSupplyWholeTakesItsWholeCurrent()
        {
            var (solver, servo, supply) = Fed(5, 1, 0);
            for (int ms = 0; ms < 30; ms++) solver.Step(1e-3);
            Assert.Equal(servo.MovingCurrent, servo.SupplyCurrent, 9);
            Assert.Equal(5 - servo.MovingCurrent, solver.NodeVoltage(supply), 4);
        }

        /// <summary>Every ready part on random nodes among random resistors and two supplies: each such circuit is solved, and none but a supply gives power.</summary>
        [Fact]
        public void NoReadyPartStopsACircuitOrGivesPower()
        {
            var wrong = new List<string>();
            int circuits = 0;
            foreach (var preset in SpiceExportTests.Library.Presets)
            {
                var definition = SpiceExportTests.Library.Get(preset.PartId);
                if (definition.Symbol is SymbolKind.Ground or SymbolKind.PowerRail || definition.Build == null) continue;
                foreach (int seed in new[] { 0, 1, 3, 4, 16, 22 })
                {
                    var solver = ToldPowerTests.Network(preset.Id, definition, seed);
                    solver.Options.AveragePwm = true;
                    circuits++;
                    try
                    {
                        solver.Initialize();
                        for (int ms = 1; ms <= 20; ms++)
                        {
                            solver.Step(1e-3);
                            foreach (var d in solver.Circuit.Devices)
                                if (d.HeatNow < -1e-6 && !(d is VoltageSource || d is CurrentSource || d is BenchSupply || d is Battery))
                                    wrong.Add(FormattableString.Invariant($"{preset.Id}#{seed} {d.Id} gives {-d.HeatNow:G3} W at {ms} ms"));
                        }
                    }
                    catch (AnalogSimulationException e)
                    {
                        wrong.Add(preset.Id + "#" + seed + " " + e.Message);
                    }
                }
            }

            _out.WriteLine(circuits + " circuits");
            Assert.True(circuits > 1000);
            Assert.True(wrong.Count == 0, wrong.Count + " wrong:\n" + string.Join("\n", wrong.Take(12)));
        }
    }
}
