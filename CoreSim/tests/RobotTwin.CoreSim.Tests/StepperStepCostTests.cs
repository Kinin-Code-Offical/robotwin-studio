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
    /// [verilen-hiz] [surucu-integral] [adim-basi] What a stepper motor turned by the bodies costs the circuit, and what it says: one solve a step, few
    /// steps taken again, and the currents those of a solution a hundred times as fine. And what an edge costs that bends nothing [kenar-tempo].
    /// </summary>
    public class StepperStepCostTests
    {
        private readonly ITestOutputHelper _out;

        public StepperStepCostTests(ITestOutputHelper output) => _out = output;

        /// <summary>An A4988 at 1 A on 12 V behind 50 mΩ, stepped at a rate; the rotor follows the commanded position with a ripple, given every millisecond as the bodies do.</summary>
        private static (AnalogSimulator Sim, StepperMotor Motor, StepperDriver Driver, VoltageSource Supply, List<(double A, double B)> Currents, StepStatistics Sum) Turned(
            double rate, double seconds, Action<AnalogOptions>? set = null, StepperChip chip = StepperChip.A4988)
        {
            var c = new AnalogCircuit();
            int src = c.Node("src"), vmot = c.Node("vmot"), vdd = c.Node("vdd"), step = c.Node("step"), dir = c.Node("dir"), en = c.Node("en");
            int ms1 = c.Node("ms1"), ms2 = c.Node("ms2"), ms3 = c.Node("ms3"), slp = c.Node("slp"), rst = c.Node("rst");
            int a1 = c.Node("a1"), a2 = c.Node("a2"), b1 = c.Node("b1"), b2 = c.Node("b2");
            var supply = c.Add(new VoltageSource("VM", src, 0, 12.0));
            c.Add(new Resistor("RW", src, vmot, 0.05));
            c.Add(new VoltageSource("VD", vdd, 0, 5.0));
            c.Add(new VoltageSource("VS", step, 0, new PulseWaveform(0, 5, 1 / rate, 5e-6, 0.002)));
            c.Add(new VoltageSource("VDIR", dir, 0, 5.0));
            foreach (var (name, pin) in new[] { ("RST", rst), ("SLP", slp) }) c.Add(new Resistor("W" + name, vdd, pin, 0.05));   // [surucu-uyku]
            var driver = c.Add(new StepperDriver("U1", chip, vmot, 0, a1, a2, b1, b2, chip == StepperChip.Drv8825 ? -1 : vdd, step, dir, en, ms1, ms2,
                chip == StepperChip.Tmc2209 ? -1 : ms3, chip == StepperChip.Tmc2209 ? -1 : slp, chip == StepperChip.Tmc2209 ? -1 : rst) { CurrentLimit = 1.0 });
            var motor = c.Add(new StepperMotor("M1", a1, a2, b1, b2) { MechanicallyDriven = true });
            var options = new AnalogOptions { MaxStep = 2e-4 };
            set?.Invoke(options);
            var sim = new AnalogSimulator(c, options);
            sim.Initialize();
            double perStep = Math.PI / 100, speed = rate * perStep;   // full steps of 1.8°
            var currents = new List<(double, double)>();
            var sum = new StepStatistics();
            int n = (int)Math.Round(seconds / 1e-3);
            for (int k = 0; k < n; k++)
            {
                // half a step behind what is commanded (it holds the first position at half a step), and a swing at 180 Hz on it
                double t = k * 1e-3, w = 2 * Math.PI * 180, on = t >= 0.002 ? 1 : 0;
                motor.Drive(on * speed * (t - 0.002) + 0.1 * perStep * Math.Sin(w * t), on * speed + 0.1 * perStep * w * Math.Cos(w * t));
                for (int part = 0; part < 20; part++)
                {
                    var s = sim.Step(5e-5);
                    sum.Substeps += s.Substeps;
                    sum.RejectedSteps += s.RejectedSteps;
                    sum.NewtonIterations += s.NewtonIterations;
                    currents.Add((motor.CurrentA, motor.CurrentB));
                }
            }

            return (sim, motor, driver, supply, currents, sum);
        }

        [Theory]
        [InlineData(StepperChip.A4988, 800)]
        [InlineData(StepperChip.Drv8825, 400)]
        [InlineData(StepperChip.Tmc2209, 1600)]
        public void AShaftTheBodiesTurnIsSolvedOnceAStepAndSaysWhatAFineSolutionSays(StepperChip chip, double rate)
        {
            var usual = Turned(rate, 0.1, chip: chip);
            var fine = Turned(rate, 0.1, o => { o.MaxStep = 5e-7; o.ErrorRelTol = 1e-4; }, chip);
            double worst = 0, square = 0;
            for (int k = 0; k < usual.Currents.Count; k++)
            {
                double d = Math.Max(Math.Abs(usual.Currents[k].A - fine.Currents[k].A), Math.Abs(usual.Currents[k].B - fine.Currents[k].B));
                worst = Math.Max(worst, d);
                square += d * d;
            }

            double rms = Math.Sqrt(square / usual.Currents.Count);
            _out.WriteLine($"{chip} {rate}/s, 0.1 s: {usual.Sum.Substeps} adım, {usual.Sum.RejectedSteps} ret, {usual.Sum.NewtonIterations} çözüm; ince {fine.Sum.Substeps} adım; akım farkı en çok {worst * 1000:0.0} mA, etkin {rms * 1000:0.00} mA; {usual.Driver.Steps} adım komutu");
            Assert.InRange(usual.Driver.Steps, (int)(rate * 0.1) - 4, (int)(rate * 0.1) + 1);
            Assert.True(usual.Sum.NewtonIterations < 1.15 * (usual.Sum.Substeps + usual.Sum.RejectedSteps), "one solve a step");
            Assert.True(usual.Sum.RejectedSteps < 0.12 * usual.Sum.Substeps, "few steps taken again");
            Assert.True(worst < 0.02 && rms < 0.004, "the currents of the fine solution");
        }

        [Fact]
        public void WhatTheDriverDrawsIsWhatItsWindingsAndSwitchesTake()
        {
            // over whole electrical turns at a steady speed the windings' stored energy comes back: what came in at VMOT is the copper, the switches, and the shaft
            var (sim, motor, driver, _, _, _) = Turned(800, 0.05);
            double drawn = 0, taken = 0, speed = 800 * Math.PI / 100, start = motor.Angle, last = sim.Time, before = double.NaN, spent = 0;
            int at = sim.Circuit.TryGetNode("vmot", out int node) ? node : throw new InvalidOperationException();
            sim.SubstepAccepted += t =>
            {
                double v = sim.NodeVoltage(at), h = t - last;
                double came = v * (12 - v) / 0.05, went = (motor.CurrentA * motor.CurrentA + motor.CurrentB * motor.CurrentB) * motor.HotResistance + motor.Torque * speed + driver.HeatNow;
                if (!double.IsNaN(before))
                {
                    drawn += 0.5 * (came + before) * h;
                    taken += 0.5 * (went + spent) * h;
                }

                (before, spent, last) = (came, went, t);
            };
            for (int k = 0; k < 2000; k++)   // 100 ms: 80 full steps, 20 electrical turns
            {
                if (k % 20 == 0) motor.Drive(start + speed * k * 5e-5, speed);
                sim.Step(5e-5);
            }

            _out.WriteLine($"100 ms: beslemeden {drawn * 1000:0.00} mJ, sargı, mil ve sürücü {taken * 1000:0.00} mJ");
            Assert.InRange(drawn, taken * 0.99, taken * 1.01);
        }

        [Fact]
        public void AnEdgeThatBendsNothingCostsTwoShortSteps()
        {
            // a pin that lights a lamp's resistor beside a motor running steadily on the same supply rail's ground: its edges bend no current and no voltage
            // that is integrated
            var c = new AnalogCircuit();
            int vcc = c.Node("vcc"), lit = c.Node("lit"), m = c.Node("m"), pin = c.Node("pin");
            c.Add(new VoltageSource("V", vcc, 0, 5.0));
            c.Add(new Resistor("RS", vcc, m, 0.5));
            var motor = c.Add(new DcMotor("M", m, 0));
            var d = c.Add(new DigitalPin("D", pin, vcc, 0) { Mode = PinMode.OutputLow });
            c.Add(new Resistor("RL", pin, lit, 330));
            c.Add(new Resistor("RG", lit, 0, 100));
            c.Add(new Resistor("RM", lit, m, 1e6));   // one part with the motor
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 2e-4 });
            sim.Initialize();
            sim.Step(0.5);
            const int Edges = 200;
            for (int k = 0; k < Edges; k++) d.Schedule(sim.Time + (k + 1) * 1e-3 + 3.3e-5, k % 2 == 0 ? PinMode.OutputHigh : PinMode.OutputLow);
            int steps = 0, again = 0;
            for (int k = 0; k < Edges + 1; k++)
            {
                var s = sim.Step(1e-3);
                steps += s.Substeps;
                again += s.RejectedSteps;
            }

            // a millisecond is five steps of 0.2 ms, one of them cut in two by the edge
            double each = (steps - 5.0 * (Edges + 1)) / Edges;
            _out.WriteLine($"{Edges} kenar: {steps} adım, {again} ret, kenar başına {each:0.00} adım fazla; motor {motor.Current * 1000:0} mA");
            Assert.InRange(each, 0, 4.2);
            Assert.True(again < 0.1 * Edges);
        }
    }
}
