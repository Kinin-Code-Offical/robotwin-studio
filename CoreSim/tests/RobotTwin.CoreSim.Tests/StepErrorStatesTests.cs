using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [durum-hata] A step's error is held by what each unknown is (Analog/AnalogSimulator.States.cs): what the devices
    /// integrate to the tolerance, a node that only follows to a wider absolute part. What is integrated is told from what
    /// each device does; the answers stay with the closed forms; and a node that only follows (a switched load's node
    /// between its transistor and its diode) no longer holds the pace.
    /// </summary>
    public class StepErrorStatesTests
    {
        private readonly ITestOutputHelper _out;

        public StepErrorStatesTests(ITestOutputHelper output) => _out = output;

        private static (AnalogCircuit Circuit, Inductor Coil, int A) Three()
        {
            var c = new AnalogCircuit();
            int vin = c.Node("in"), a = c.Node("a"), b = c.Node("b"), d = c.Node("d");
            c.Add(new VoltageSource("V1", vin, AnalogCircuit.Ground, 5.0));
            c.Add(new Resistor("R1", vin, a, 1e3));
            c.Add(new Capacitor("C1", a, AnalogCircuit.Ground, 1e-6));   // a: the capacitor's voltage
            c.Add(new Resistor("R2", vin, b, 1e3));
            c.Add(new Resistor("R3", b, AnalogCircuit.Ground, 1e3));     // b: follows the source
            var coil = new Inductor("L1", vin, d, 0.01) { SeriesResistance = 0.0 };
            c.Add(coil);
            c.Add(new Resistor("R4", d, AnalogCircuit.Ground, 100));     // d: follows the winding's current
            return (c, coil, a);
        }

        /// <summary>
        /// A capacitor's node and a winding's current are found to be integrated; a divider's node and the winding's terminal
        /// only follow. A probe on the divider says it looks, and its node is held as closely as the capacitor's.
        /// </summary>
        [Fact]
        public void WhatIsIntegratedIsToldFromWhatTheDevicesDo()
        {
            var (c, _, _) = Three();
            var sim = new AnalogSimulator(c);
            sim.Initialize(InitialState.Zero);
            Assert.Equal((0, 6), sim.ErrorStates);   // before the first step over time: nothing known (four nodes, the source's branch, the winding's)
            for (int i = 0; i < 10; i++) sim.Step(1e-5);
            var on = sim.ErrorStatesOn;
            _out.WriteLine($"integrated: {string.Join(", ", on.Unknowns)}; by: {string.Join(", ", on.Devices)}; {sim.ErrorStates.Integrated} of {sim.ErrorStates.Unknowns} unknowns");
            Assert.Equal(new[] { "L1#0", "a" }, on.Unknowns.OrderBy(x => x, StringComparer.Ordinal).ToArray());
            Assert.Equal(new[] { "C1", "L1" }, on.Devices.OrderBy(x => x, StringComparer.Ordinal).ToArray());

            var (c2, _, _) = Three();
            c2.Add(new RobotTwin.CoreSim.Instruments.ScopeProbeLoad("PROBE") { Node = c2.Node("b") });
            var probed = new AnalogSimulator(c2);
            probed.Initialize(InitialState.Zero);
            for (int i = 0; i < 10; i++) probed.Step(1e-5);
            Assert.Contains("b", probed.ErrorStatesOn.Unknowns);
        }

        /// <summary>
        /// The capacitor charges and the winding's current rises as their closed forms say, 5·(1 − e^(−t/RC)) and
        /// (V/R)·(1 − e^(−t·R/L)), watched on states or on every node.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void WhatIsIntegratedKeepsItsClosedForm(bool onStates)
        {
            var (c, coil, a) = Three();
            var sim = new AnalogSimulator(c, new AnalogOptions { ErrorOnStates = onStates });
            sim.Initialize(InitialState.Zero);
            int substeps = 0;
            double worstV = 0, worstI = 0;
            for (int i = 1; i <= 300; i++)
            {
                substeps += sim.Step(1e-5).Substeps;
                double t = i * 1e-5;
                worstV = Math.Max(worstV, Math.Abs(sim.NodeVoltage(a) - 5 * (1 - Math.Exp(-t / 1e-3))));
                worstI = Math.Max(worstI, Math.Abs(coil.Current - 0.05 * (1 - Math.Exp(-t / 1e-4))));
            }

            _out.WriteLine($"on states {onStates}: capacitor within {worstV * 1000:F3} mV of 5 V, winding within {worstI * 1e6:F2} µA of 50 mA, {substeps} substeps");
            Assert.True(worstV < 0.005 * 5, $"capacitor {worstV} V off");
            Assert.True(worstI < 0.005 * 0.05, $"winding {worstI} A off");
        }

        private static (double Mean, double Ripple, int Substeps, int Rejected, string HeldBy) Chopped(bool onStates)
        {
            // a 12 V supply chopped at 1 kHz, half on, into 5 mH and 4 Ω; the load's current goes round its diode while the
            // transistor is off, and the node between them goes from one rail to the other as the gate ramps (20 µs), with a
            // knee where the diode takes the current over: no edge of the source's, so the step control meets it unwarned
            var c = new AnalogCircuit();
            int vp = c.Node("v+"), mid = c.Node("mid"), sw = c.Node("sw"), gate = c.Node("gate");
            c.Add(new VoltageSource("V1", vp, AnalogCircuit.Ground, 12.0));
            var coil = new Inductor("L1", vp, mid, 5e-3) { SeriesResistance = 0.0 };
            c.Add(coil);
            c.Add(new Resistor("R1", mid, sw, 4.0));
            c.Add(new Diode("D1", sw, vp));
            c.Add(new Mosfet("Q1", sw, gate, AnalogCircuit.Ground) { Threshold = 2.0, Transconductance = 20 });
            c.Add(new VoltageSource("VG", gate, AnalogCircuit.Ground, PulseWaveform.FromDuty(0, 10, 1000, 0.5, 0, 2e-5)));
            var sim = new AnalogSimulator(c, new AnalogOptions { ErrorOnStates = onStates });
            sim.Initialize(InitialState.Zero);
            int substeps = 0, rejected = 0;
            double sum = 0, low = double.MaxValue, high = double.MinValue;
            int samples = 0;
            for (int i = 1; i <= 80; i++)   // 40 ms: 40 periods of two calls (the end of the on half, the end of the off half), the last 20 measured
            {
                var s = sim.Step(5e-4);
                substeps += s.Substeps;
                rejected += s.RejectedSteps;
                if (i <= 40) continue;
                sum += coil.Current;
                low = Math.Min(low, coil.Current);
                high = Math.Max(high, coil.Current);
                samples++;
            }

            return (sum / samples, high - low, substeps, rejected, string.Join(", ", sim.ErrorHeldBy().Select(x => $"{x.Unknown} {x.Rejected}+{x.Slowed}")));
        }

        /// <summary>
        /// A node that only follows is right wherever it is solved, however long the step: 50 mV at 1 kHz through a divider is
        /// half the source's voltage to the last digits at the end of every call. Held to a tenth of a millivolt the sine
        /// took 523 steps in 20 ms; held to its shape, 204.
        /// </summary>
        [Fact]
        public void AFollowingNodeIsRightWhereItIsSolvedAndTakesFewerSteps()
        {
            (int Substeps, double Worst) Run(bool byKind)
            {
                var c = new AnalogCircuit();
                int vin = c.Node("in"), half = c.Node("half");
                c.Add(new VoltageSource("V1", vin, AnalogCircuit.Ground, new SineWaveform(0, 0.05, 1000)));
                c.Add(new Resistor("R1", vin, half, 1e3));
                c.Add(new Resistor("R2", half, AnalogCircuit.Ground, 1e3));
                var sim = new AnalogSimulator(c, new AnalogOptions { ErrorOnStates = byKind });
                sim.Initialize(InitialState.Zero);
                int substeps = 0;
                double worst = 0;
                for (int i = 1; i <= 20; i++)
                {
                    substeps += sim.Step(1e-3).Substeps;
                    worst = Math.Max(worst, Math.Abs(sim.NodeVoltage(half) - 0.5 * sim.NodeVoltage(vin)));
                }

                return (substeps, worst);
            }

            var every = Run(false);
            var kind = Run(true);
            _out.WriteLine($"every node to 0.1 mV: {every.Substeps} substeps in 20 ms, the divider within {every.Worst:E1} V of half the source; by kind: {kind.Substeps}, within {kind.Worst:E1} V");
            Assert.True(kind.Worst < 1e-9 && every.Worst < 1e-9);
            Assert.True(kind.Substeps < 0.8 * every.Substeps, $"{kind.Substeps} substeps against {every.Substeps}");
        }

        /// <summary>
        /// A chopped load: its mean current and its ripple are the same held by kind as on every node. The node between the
        /// transistor and the diode stays watched (its knee at the supply's level costs what it did); what is new is that the
        /// coil's current is held itself, where only the node behind its resistor was.
        /// </summary>
        [Fact]
        public void AChoppedLoadKeepsItsCurrentAndItsCoilIsHeldItself()
        {
            var every = Chopped(false);
            var states = Chopped(true);
            _out.WriteLine($"every node: mean {every.Mean:F4} A, ripple {every.Ripple:F4} A, {every.Substeps} substeps ({every.Rejected} rejected); held by {every.HeldBy}");
            _out.WriteLine($"by kind:    mean {states.Mean:F4} A, ripple {states.Ripple:F4} A, {states.Substeps} substeps ({states.Rejected} rejected); held by {states.HeldBy}");
            Assert.InRange(states.Mean, 1.2, 1.6);   // half of 12 V less the diode's and the transistor's drops, over 4 Ω
            Assert.True(Math.Abs(states.Mean - every.Mean) < 0.005 * every.Mean, $"mean {states.Mean} against {every.Mean}");
            Assert.True(Math.Abs(states.Ripple - every.Ripple) < 0.02 * every.Ripple, $"ripple {states.Ripple} against {every.Ripple}");
            Assert.InRange(states.Substeps, 0.8 * every.Substeps, 1.2 * every.Substeps);
            Assert.Contains("L1#0", states.HeldBy);
            Assert.DoesNotContain("L1#0", every.HeldBy);
        }

        /// <summary>Through the API: `sim.accuracy` says how many of the circuit's unknowns are integrated, and each kind's absolute part.</summary>
        [Fact]
        public void TheApiSaysWhereTheErrorIsWatched()
        {
            using var session = new RobotTwin.CoreSim.Automation.ApiSession(new RobotTwin.CoreSim.Automation.ApiHostOptions());
            session.Call("world.load", new System.Text.Json.Nodes.JsonObject { ["example"] = "motor-wheel", ["firmware"] = false });
            session.Call("sim.step", new System.Text.Json.Nodes.JsonObject { ["duration"] = 0.05 });
            var circuit = session.Call("sim.accuracy", null)!["circuit"]!;
            _out.WriteLine(circuit.ToJsonString());
            Assert.True((bool)circuit["error_on_states"]!);
            Assert.Equal(1e-5, (double)circuit["error_abs_tol_branch"]!);
            Assert.Equal(5e-3, (double)circuit["error_abs_tol_following"]!);
            int states = (int)circuit["error_states"]!, unknowns = (int)circuit["unknowns"]!;
            Assert.InRange(states, 1, unknowns - 1);   // the motor's current and speed among them; not every node
        }
    }
}
