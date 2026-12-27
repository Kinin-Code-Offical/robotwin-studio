using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [bridge] Motor drivers against their datasheets (YOL_HARITASI d7-3). The L298N's bipolar bridge drops its saturation
    /// (typically 1.35 + 1.2 V at 1 A, 2.0 + 1.7 V at 2 A, both transistors); the DRV8833 follows its truth table: one input
    /// high drives, both low coast, both high brake; PWM with the other input low is fast decay (coasting between the
    /// pulses), with it high slow decay (braking between them).
    /// </summary>
    public class MotorDriverTests
    {
        private readonly ITestOutputHelper _out;

        public MotorDriverTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => PartLibrary.Default;

        private static void Tie(Schematic sch, SchematicPart part, string pin, string net) => ToleranceAndSourceTests.Tie(sch, part, pin, net);

        private static SchematicPart Add(Schematic sch, string preset, double x, double y = 0) => sch.AddPart(Lib, preset, new GridPoint(x, y));

        private static SchematicPart Source(Schematic sch, double volts, string net, double x)
        {
            var s = Add(sch, "psu-5v", x, 40);
            s.Parameters["voltage"] = volts.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Tie(sch, s, "+", net);
            Tie(sch, s, "-", "GND");
            return s;
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        public void AnL298nDropsItsDatasheetSaturation(int loads)
        {
            var sch = new Schematic();
            var vm = Add(sch, "psu-12v", 0);
            Tie(sch, vm, "+", "VM");
            Tie(sch, vm, "-", "GND");
            Source(sch, 5, "IN", 20);
            var drv = Add(sch, "l298n-ch", 40);
            Tie(sch, drv, "VM", "VM");
            Tie(sch, drv, "PWM", "IN");
            Tie(sch, drv, "OUT", "OUT");
            Tie(sch, drv, "GND", "GND");
            for (int k = 0; k < loads; k++)
            {
                var r = Add(sch, "res-10R-2W", 60 + 20 * k);
                Tie(sch, r, "A", "OUT");
                Tie(sch, r, "B", "GND");
            }

            var compiled = CircuitCompiler.Compile(sch, Lib);
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize();
            while (sim.Time < 0.05) sim.Step(1e-3);
            var d = compiled.DevicesOf(drv.RefDes).OfType<AveragedPwmDriver>().Single();
            double drop = sim.NodeVoltage("VM") - sim.NodeVoltage("OUT"), i = d.OutputCurrent;
            // the datasheet's typical total saturation, between its 1 A and 2 A points
            double sheet = 2.55 + (3.7 - 2.55) * (i - 1);
            _out.WriteLine($"L298N, {loads} × 10 Ω: {i:F3} A, drop {drop:F3} V (datasheet typical {sheet:F3} V)");
            _out.WriteLine($"  VM {sim.NodeVoltage("VM"):F3} V, OUT {sim.NodeVoltage("OUT"):F3} V, IN {sim.NodeVoltage("IN"):F3} V, duty {d.Duty:F3}, R {d.Resistance}, Vsat {d.SaturationVoltage}, share {d.Conduction}");
            ValidationRecord.Gather("el.l298n", loads, 2, (Drop: drop, Sheet: sheet), r =>   // [d21-1b] 10 Ω, then 5 Ω
                ValidationRecord.Cells("el.l298n", ValidationRecord.Nums("0.000", "V", " / ", r[0].Sheet, r[1].Sheet), ValidationRecord.Nums("0.000", "V", " / ", r[0].Drop, r[1].Drop),
                    ValidationRecord.Nums("+0.000", "V", " / ", r[0].Drop - r[0].Sheet, r[1].Drop - r[1].Sheet), ValidationRecord.Cell.Of("—")));
            Assert.InRange(drop, sheet - 0.1, sheet + 0.1);
        }

        private (double Speed, AnalogSimulator Sim, DcMotor Motor) Drv8833(double in1, double in2, double seconds, Action<AnalogSimulator, SchematicPart, SchematicPart>? midway = null)
        {
            var sch = new Schematic();
            var vm = Add(sch, "psu-5v", 0);
            vm.Parameters["voltage"] = "6";
            Tie(sch, vm, "+", "VM");
            Tie(sch, vm, "-", "GND");
            var a = Source(sch, in1, "IN1", 20);
            var b = Source(sch, in2, "IN2", 40);
            var drv = Add(sch, "drv8833", 60);
            Tie(sch, drv, "VM", "VM");
            Tie(sch, drv, "GND", "GND");
            Tie(sch, drv, "AIN1", "IN1");
            Tie(sch, drv, "AIN2", "IN2");
            Tie(sch, drv, "BIN1", "GND");
            Tie(sch, drv, "BIN2", "GND");
            Tie(sch, drv, "AOUT1", "M1");
            Tie(sch, drv, "AOUT2", "M2");
            var motor = Add(sch, "motor-tt", 80);
            Tie(sch, motor, "A", "M1");
            Tie(sch, motor, "B", "M2");
            var compiled = CircuitCompiler.Compile(sch, Lib);
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize();
            var m = compiled.DevicesOf(motor.RefDes).OfType<DcMotor>().Single();
            while (sim.Time < seconds - 1e-9) sim.Step(1e-3);
            return (m.AngularVelocity, sim, m);
        }

        [Fact]
        public void ADrv8833DrivesCoastsAndBrakesAsItsTruthTableSays()
        {
            // full speed forward and backward, then the same motor let go (both low) against stopped (both high)
            var (forward, _, _) = Drv8833(3.3, 0, 1.0);
            var (backward, _, _) = Drv8833(0, 3.3, 1.0);
            var (idle, _, _) = Drv8833(0, 0, 1.0);
            _out.WriteLine($"forward {forward:F1} rad/s, backward {backward:F1}, both inputs low from rest {idle:F3}");
            Assert.True(forward > 100 && backward < -100, "it drives both ways");
            Assert.InRange(backward / forward, -1.01, -0.99);
            Assert.Equal(0, idle, 6);

            double Stop(double in1, double in2)
            {
                // run forward 1 s, then switch to the given inputs and see how far the speed falls in 50 ms
                var sch = new Schematic();
                var vm = Add(sch, "psu-5v", 0);
                vm.Parameters["voltage"] = "6";
                Tie(sch, vm, "+", "VM");
                Tie(sch, vm, "-", "GND");
                var a = Source(sch, 3.3, "IN1", 20);
                var b = Source(sch, 0, "IN2", 40);
                var drv = Add(sch, "drv8833", 60);
                foreach (var (pin, net) in new[] { ("VM", "VM"), ("GND", "GND"), ("AIN1", "IN1"), ("AIN2", "IN2"), ("BIN1", "GND"), ("BIN2", "GND"), ("AOUT1", "M1"), ("AOUT2", "M2") }) Tie(sch, drv, pin, net);
                var motor = Add(sch, "motor-tt", 80);
                Tie(sch, motor, "A", "M1");
                Tie(sch, motor, "B", "M2");
                var compiled = CircuitCompiler.Compile(sch, Lib);
                var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
                sim.Initialize();
                var m = compiled.DevicesOf(motor.RefDes).OfType<DcMotor>().Single();
                while (sim.Time < 1.0 - 1e-9) sim.Step(1e-3);
                double w0 = m.AngularVelocity;
                SetSource(compiled, a, in1);
                SetSource(compiled, b, in2);
                while (sim.Time < 1.05 - 1e-9) sim.Step(1e-3);
                return m.AngularVelocity / w0;
            }

            double coast = Stop(0, 0), brake = Stop(3.3, 3.3);
            _out.WriteLine($"50 ms after letting go: coasting at {coast * 100:F1} % of its speed, braked to {brake * 100:F1} %");
            ValidationRecord.Cells("el.drv-coast", ValidationRecord.Cell.Of("boşta döner / durur", "coasts on / stops"),   // [d21-1b]
                ValidationRecord.Text("{0} / {1}", "{0} / {1}", ValidationRecord.Pct(coast * 100, "0"), ValidationRecord.Pct(brake * 100, "0.0")), ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));
            Assert.True(coast > 0.5, "both inputs low: it coasts on");
            Assert.True(brake < 0.5 * coast, "both inputs high: it brakes, far faster than it coasts");
        }

        private static void SetSource(CompiledCircuit compiled, SchematicPart part, double volts)
        {
            foreach (var s in compiled.DevicesOf(part.RefDes).OfType<VoltageSource>()) s.Waveform = new DcWaveform(volts);
        }

        [Fact]
        public void HalfDutySlowDecayHalvesTheSpeedAndFastDecayRunsFaster()
        {
            // 50 % PWM (the inputs' averaged level) at no load: slow decay (the other input high) averages the supply, so the
            // motor runs near half its full speed; fast decay (the other low) lets the current fall to zero between pulses
            // (analogWrite's hundreds of hertz on a small motor), so it runs faster than half
            var (full, _, _) = Drv8833(3.3, 0, 1.0);
            var (slow, _, _) = Drv8833(3.3, 1, 1.0);   // IN1 high, IN2 50 % (2 V is high): forward, slow decay, on half the time
            var (fast, _, _) = Drv8833(1, 0, 1.0);    // IN1 50 %, IN2 low: forward, fast decay
            _out.WriteLine($"full {full:F1} rad/s; half duty slow decay {slow:F1} ({slow / full * 100:F1} %), fast decay {fast:F1} ({fast / full * 100:F1} %)");
            ValidationRecord.Cells("el.drv-decay", ValidationRecord.Cell.Of("≈ %50 / daha hızlı", "≈ 50 % / faster"),   // [d21-1b]
                ValidationRecord.Text("{0} / {1}", "{0} / {1}", ValidationRecord.Pct(slow / full * 100, "0.0"), ValidationRecord.Pct(fast / full * 100, "0.0")), ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));
            Assert.InRange(slow / full, 0.42, 0.55);
            Assert.True(fast > slow * 1.2, "fast decay runs a lightly loaded motor faster than slow decay");
        }

        /// <summary>
        /// [surucu-mantik] A chip reads a 3.3 V board's pin as high just as a 5 V one's (L298N: from 2.3 V, TB6612FNG: from 0.7 of its logic
        /// supply, DRV8833: from 2 V), and the fast mode's mean of the pulses as the pulses. A TB6612FNG gave an ESP32's full PWM two
        /// thirds of the supply (126 rpm for 197), a DRV8833 a Uno's half in the fast mode three quarters.
        /// </summary>
        [Theory]
        [InlineData("drv8833")]
        [InlineData("tb6612-ch")]
        [InlineData("l298n-ch")]
        public void AThreeVoltBoardAndTheFastModeGetTheSameShare(string part)
        {
            (double Share, double Rpm) Run(double vcc, double duty, bool averaged)
            {
                var sch = new Schematic();
                Source(sch, 6, "VM", 0);
                Source(sch, vcc, "VCC", 20);
                var drv = Add(sch, part, 60);
                var motor = Add(sch, "motor-tt", 90);
                bool two = part == "drv8833";
                foreach (var (pin, net) in two
                    ? new[] { ("VM", "VM"), ("GND", "GND"), ("AIN1", "IN"), ("AIN2", "GND"), ("BIN1", "GND"), ("BIN2", "GND"), ("AOUT1", "M1"), ("AOUT2", "M2") }
                    : new[] { ("VM", "VM"), ("GND", "GND"), ("PWM", "IN"), ("OUT", "M1") }) Tie(sch, drv, pin, net);
                Tie(sch, motor, "A", "M1");
                Tie(sch, motor, "B", two ? "M2" : "GND");
                var c = CircuitCompiler.Compile(sch, Lib).Circuit;
                var p = c.Add(new DigitalPin("D9", c.Node("IN"), c.Node("VCC"), c.Node("GND")));
                p.Mode = duty < 1 ? PinMode.OutputLow : PinMode.OutputHigh;
                if (duty < 1) p.SetPwm(977, duty, 0);
                var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-3, AveragePwm = averaged });
                sim.Initialize();
                for (int k = 0; k < 400; k++) sim.Step(1e-3);
                var d = c.Devices.OfType<AveragedPwmDriver>().First();
                return (d.Duty * d.Conduction, c.Devices.OfType<DcMotor>().Single().OutputRpm);
            }

            foreach (double duty in new[] { 0.25, 0.5, 0.75, 1.0 })
            {
                var five = Run(5, duty, false);
                Assert.InRange(five.Share, duty - 0.003, duty + 0.003);
                foreach (var (vcc, averaged) in new[] { (3.3, false), (3.3, true), (5.0, true) })
                {
                    var other = Run(vcc, duty, averaged);
                    _out.WriteLine($"{part}, duty {duty}: {vcc} V{(averaged ? ", averaged" : "")}: {other.Share:F3}, {other.Rpm:F1} rpm; 5 V pulses {five.Share:F3}, {five.Rpm:F1} rpm");
                    Assert.InRange(other.Share, five.Share - 0.003, five.Share + 0.003);
                    Assert.InRange(other.Rpm, five.Rpm - 1, five.Rpm + 1);
                }
            }
        }

        /// <summary>[darbe-payi] A held rotor (4 Ω, 1 mH) on a DRV8833 whose IN1 a pin drives through 220 Ω, or a steady source.</summary>
        private static (double Mean, double Swing, int Steps, int Rejected) HeldRotor(double duty, bool pwm)
        {
            var sch = new Schematic();
            Source(sch, 6, "VM", 0);
            Source(sch, 3.3, "VCC", 20);
            if (!pwm) Source(sch, 2 * duty, "IN1", 40);   // 2 V is high
            var drv = Add(sch, "drv8833", 60);
            foreach (var (pin, net) in new[] { ("VM", "VM"), ("GND", "GND"), ("AIN1", "IN1"), ("AIN2", "GND"), ("BIN1", "GND"), ("BIN2", "GND"), ("AOUT1", "M1"), ("AOUT2", "M2") }) Tie(sch, drv, pin, net);
            var c = CircuitCompiler.Compile(sch, Lib).Circuit;
            var winding = c.Add(new Resistor("RW", c.Node("M1"), c.Node("mid"), 4));
            c.Add(new Inductor("LW", c.Node("mid"), c.Node("M2"), 1e-3));
            if (pwm)
            {
                var p = c.Add(new DigitalPin("D9", c.Node("D9"), c.Node("VCC"), c.Node("GND")));
                c.Add(new Resistor("RS", c.Node("D9"), c.Node("IN1"), 220));
                p.Mode = PinMode.OutputLow;
                p.SetPwm(977, duty, 0);
            }

            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize();
            for (int k = 0; k < 100; k++) sim.Step(1e-3);
            double charge = 0, seconds = 0, least = double.PositiveInfinity, most = double.NegativeInfinity;
            int steps = 0, rejected = 0;
            sim.StepTaken = (_, h, _, _) =>
            {
                double i = winding.Current;
                charge += i * h;
                seconds += h;
                least = Math.Min(least, i);
                most = Math.Max(most, i);
            };
            for (int k = 0; k < 100; k++)
            {
                var s = sim.Step(1e-3);
                steps += s.Substeps;
                rejected += s.RejectedSteps;
            }

            return (charge / seconds, most - least, steps, rejected);
        }

        [Theory]
        [InlineData(0.25)]
        [InlineData(0.5)]
        [InlineData(0.8)]
        public void APinsPwmGivesTheMotorItsDutysShareWithoutARippleOfItsOwn(double duty)
        {
            // The averaged driver's outputs are the average over a pulse: there is no pulse in the motor's current. Its input's edges
            // filtered over 2 ms swung the share up and down with every pulse, and the current with it.
            var steady = HeldRotor(duty, pwm: false);
            var pulsed = HeldRotor(duty, pwm: true);
            _out.WriteLine($"duty {duty}: steady level {steady.Mean:F4} A; PWM {pulsed.Mean:F4} A, swing {pulsed.Swing * 1e3:F2} mA, {pulsed.Steps} steps and {pulsed.Rejected} rejected in 0.1 s");
            Assert.InRange(pulsed.Mean / steady.Mean, 0.995, 1.005);
            Assert.True(pulsed.Swing < 0.01 * steady.Mean, $"the current swings by {pulsed.Swing / steady.Mean:P1}");
            Assert.True(pulsed.Rejected < 10, $"{pulsed.Rejected} steps taken again");
        }
    }
}
