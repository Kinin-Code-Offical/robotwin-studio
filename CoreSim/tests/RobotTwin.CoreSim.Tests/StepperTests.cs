using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [stepper] An A4988 driving a 17HS4401 from STEP pulses: a step is 1.8°, microsteps divide it, the rotor holds up to
    /// K·I and slips beyond, and started too fast it stalls instead of following.
    /// </summary>
    public class StepperTests
    {
        private readonly ITestOutputHelper _out;

        public StepperTests(ITestOutputHelper output) => _out = output;

        private sealed class Rig
        {
            public AnalogSimulator Sim = null!;
            public StepperMotor Motor = null!;
            public StepperDriver Driver = null!;
        }

        /// <summary>12 V on VMOT, 5 V logic, 2 µs STEP pulses at a rate (none at 0), MS pins high for 1/16.</summary>
        private static Rig Build(double stepRate, bool sixteenth = false, double currentLimit = 1.0, bool forward = true, StepperChip chip = StepperChip.A4988,
            double disableAt = double.NaN, int wiring = 0)
        {
            var c = new AnalogCircuit();
            int vmot = c.Node("vmot"), vdd = c.Node("vdd"), step = c.Node("step"), dir = c.Node("dir"), en = c.Node("en");
            int ms1 = c.Node("ms1"), ms2 = c.Node("ms2"), ms3 = c.Node("ms3"), slp = c.Node("slp"), rst = c.Node("rst");
            int a1 = c.Node("a1"), a2 = c.Node("a2"), b1 = c.Node("b1"), b2 = c.Node("b2");
            c.Add(new VoltageSource("VM", vmot, 0, 12.0));
            c.Add(new VoltageSource("VD", vdd, 0, 5.0));
            c.Add(new VoltageSource("VS", step, 0, stepRate > 0 ? new PulseWaveform(0, 5, 1 / stepRate, 2e-6, 0.002) : (Waveform)0.0));
            c.Add(new VoltageSource("VDIR", dir, 0, forward ? 5.0 : 0.0));
            foreach (var (name, pin) in new[] { ("RST", rst), ("SLP", slp) }) c.Add(new Resistor("W" + name, vdd, pin, 0.05));   // [surucu-uyku]
            if (!double.IsNaN(disableAt))
                c.Add(new VoltageSource("VEN", en, 0, new PiecewiseLinearWaveform(new[] { (0.0, 0.0), (disableAt, 0.0), (disableAt + 1e-6, 5.0) })));
            if (sixteenth)
            {
                c.Add(new VoltageSource("VMS1", ms1, 0, 5.0));
                c.Add(new VoltageSource("VMS2", ms2, 0, 5.0));
                c.Add(new VoltageSource("VMS3", ms3, 0, 5.0));
            }

            var driver = c.Add(new StepperDriver("U1", chip, vmot, 0, a1, a2, b1, b2, chip == StepperChip.Drv8825 ? -1 : vdd, step, dir, en, ms1, ms2,
                chip == StepperChip.Tmc2209 ? -1 : ms3, chip == StepperChip.Tmc2209 ? -1 : slp, chip == StepperChip.Tmc2209 ? -1 : rst) { CurrentLimit = currentLimit });
            // [adim-kaybi] its windings the other way round, on each other's outputs, or both, over wires of their own
            int[] leads = wiring switch { 1 => new[] { a2, a1, b1, b2 }, 2 => new[] { b1, b2, a1, a2 }, 3 => new[] { b2, b1, a1, a2 }, _ => new[] { a1, a2, b1, b2 } };
            for (int k = 0; k < 4 && wiring > 0; k++)
            {
                int end = c.Node("lead" + k);
                c.Add(new Resistor("W" + k, leads[k], end, 0.05));
                leads[k] = end;
            }

            var motor = c.Add(new StepperMotor("M1", leads[0], leads[1], leads[2], leads[3]) { Resistance = 1.5, Inductance = 2.8e-3, TorqueConstant = 0.40 / (Math.Sqrt(2) * 1.7), DetentTorque = 0.022, Inertia = 54e-7 });
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 5e-5 });
            sim.Initialize();
            return new Rig { Sim = sim, Motor = motor, Driver = driver };
        }

        private static void Run(Rig r, double seconds)
        {
            double until = r.Sim.Time + seconds;
            while (r.Sim.Time < until - 1e-9) r.Sim.Step(Math.Min(0.005, until - r.Sim.Time));
        }

        [Fact]
        public void TwoHundredFullStepsTurnItOnce()
        {
            // 100 full steps a second, below the rotor's resonance (200 a second rings it: see the next test)
            var r = Build(100);
            Run(r, 2.0);
            _out.WriteLine($"2 s, 100 adım/s: sürücü {r.Driver.Steps} adım saydı, mil {r.Motor.FullSteps:0.00} tam adım ({r.Motor.Angle * 180 / Math.PI:0.0}°), faz akımları {r.Motor.CurrentA:0.00} / {r.Motor.CurrentB:0.00} A");
            Assert.InRange(r.Driver.Steps, 199, 200);
            Assert.InRange(r.Motor.FullSteps, 198.5, 201.5);   // a turn, less the lag of the last step
            Assert.InRange(Math.Sqrt(r.Motor.CurrentA * r.Motor.CurrentA + r.Motor.CurrentB * r.Motor.CurrentB), 0.9, 1.1);   // the current limit, shared by the phases
        }

        [Fact]
        public void FullStepsAtItsResonanceLoseStepsWhereSixteenthsDoNot()
        {
            // Held at 1 A the unloaded rotor is a spring of N·K·I = 50 × 0.166 × 1 = 8.3 N·m/rad on 5.4e-6 kg·m²: it rings at
            // √(k/J)/2π ≈ 197 Hz. Full steps at that rate kick it in time with its swing and it loses steps, as a bare NEMA 17
            // does between 100 and 300 full steps a second; 1/16 steps at the same speed move it by 1/16 of the swing and it
            // follows. Both far from the resonance follow. How many are lost at one rate is chaos: a step a second more or less, or a finer
            // step of the solver, makes it 1 or 80, so what is judged is the loss over the rates about the resonance.
            var lost = new double[9];
            Parallel.For(0, lost.Length, i =>
            {
                double rate = 192 + 2 * i;
                var full = Build(rate);
                Run(full, 1.0);
                lost[i] = rate - full.Motor.FullSteps;
            });
            var micro = Build(3200, sixteenth: true);
            Run(micro, 1.0);
            var slow = Build(120);   // (at 150 a second it slips or not by the moment its first step comes)
            Run(slow, 1.0);
            var fast = Build(300);
            Run(fast, 1.0);
            _out.WriteLine($"1 s: tam adım 192–208/s kayıp {string.Join(" ", lost.Select(l => l.ToString("0.0")))}, 1/16 3200/s mil {micro.Motor.FullSteps:0.00}, tam adım 120/s {slow.Motor.FullSteps:0.00}, 300/s {fast.Motor.FullSteps:0.00}");
            Assert.True(lost.Sum() > 60, "full steps at its resonance lose steps");
            Assert.InRange(micro.Motor.FullSteps, 198, 201.5);
            Assert.InRange(slow.Motor.FullSteps, 118.5, 121.5);
            Assert.InRange(fast.Motor.FullSteps, 298.5, 301.5);
        }

        /// <summary>
        /// [adim-kaybi] What the motor says it has lost is what the driver counted less what the shaft turned, for forty motors driven at
        /// random: slow and fast, whole steps and sixteenths, weak and strong currents, free, rubbed and dragged, either way, its
        /// windings on either output and either way round. Nothing said that a motor had lost any.
        /// </summary>
        [Fact]
        public void TheStepsItLosesAreCounted()
        {
            var lines = new string[40];
            int slipped = 0, kept = 0;
            Parallel.For(0, lines.Length, i =>
            {
                var random = new Random(7100 + i);
                double rate = 60 * Math.Pow(50, random.NextDouble()), current = 0.3 + 1.05 * random.NextDouble(), load = random.Next(2) == 0 ? 0 : 0.25 * random.NextDouble();
                bool fine = random.Next(3) == 0, forward = random.Next(2) == 0;
                var r = Build(rate * (fine ? 16 : 1), fine, current, forward, wiring: i % 4);
                var (home, way) = new[] { (0, 1), (2, -1), (1, -1), (1, 1) }[i % 4];   // (full steps) where its field stands at the driver's 0, and which way it turns
                if (i % 3 == 0) r.Motor.LoadTorque = 0.3 * load;   // (a load that hangs on it: it runs away with the shaft once that has slipped)
                else r.Motor.CoulombFriction += load;
                Run(r, i % 3 == 0 ? 0.1 : 0.4);
                r.Sim.Circuit.Devices.OfType<VoltageSource>().Single(v => v.Id == "VS").Waveform = 0.0;
                r.Motor.LoadTorque = 0;
                r.Motor.CoulombFriction = 0.005;
                Run(r, 0.6);
                // at rest: the driver's place (half a step on from its home) less the shaft's
                double off = home + way * (r.Driver.Position / (double)StepperDriver.Resolution + 0.5) - r.Motor.FullSteps;
                lines[i] = FormattableString.Invariant($"{rate,6:0}/s{(fine ? " 1/16" : "")} {current:0.00} A {load:0.00} N·m {(forward ? "+" : "-")} wired {i % 4}: off {off:0.00}, told {r.Motor.LostSteps}, slipped {r.Motor.SlippedSteps}");
                Assert.True(Math.Abs(off - r.Motor.LostSteps) < 1.9, lines[i]);
                Assert.True(r.Motor.SlippedSteps >= Math.Abs(r.Motor.LostSteps), lines[i]);
                if (r.Motor.SlippedSteps > 0) Interlocked.Increment(ref slipped);
                else Interlocked.Increment(ref kept);
            });
            foreach (string line in lines) _out.WriteLine(line);
            Assert.True(slipped > 8 && kept > 8, $"{slipped} slipped, {kept} followed");
        }

        /// <summary>[adim-kaybi] Driven by no such chip, its field is where its currents put it: 100 steps a second from two sine currents, followed freely and not at all with more friction than they can turn.</summary>
        [Theory]
        [InlineData(0.005, 0)]
        [InlineData(0.3, 1)]
        public void AFieldWithoutAChipIsKnownByItsCurrents(double friction, int lost)
        {
            var c = new AnalogCircuit();
            int a = c.Node("a"), b = c.Node("b");
            c.Add(new CurrentSource("IA", a, 0, new SineWaveform(0, 1, 25, phaseDegrees: 90)));
            c.Add(new CurrentSource("IB", b, 0, new SineWaveform(0, 1, 25)));
            var motor = c.Add(new StepperMotor("M1", a, 0, b, 0) { Resistance = 1.5, Inductance = 2.8e-3, TorqueConstant = 0.166, DetentTorque = 0.022, Inertia = 54e-7, CoulombFriction = friction });
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 5e-5 });
            sim.Initialize();
            for (int i = 0; i < 100; i++) sim.Step(0.005);
            sim.Step(0.0001);
            _out.WriteLine($"friction {friction}: the field went 50.0 steps, the shaft {motor.FullSteps:0.00}, told {motor.LostSteps}");
            Assert.InRange(motor.FullSteps, lost > 0 ? -1 : 48.5, lost > 0 ? 1 : 51.5);
            Assert.InRange(motor.LostSteps, 48 * lost, 52 * lost);
        }

        /// <summary>[adim-kaybi] Switched off, its shaft is turned by hand: no step of the driver's is lost, and switched on again it holds where it stands.</summary>
        [Fact]
        public void TurnedByHandWhileSwitchedOffItLosesNone()
        {
            var r = Build(0, disableAt: 0.05);
            Run(r, 0.1);
            r.Motor.CoulombFriction = 0.05;
            r.Motor.LoadTorque = -0.1;   // more than the magnets' 0.022 N·m and the hand's own rubbing
            Run(r, 0.02);
            r.Motor.LoadTorque = 0;
            Run(r, 0.1);
            double by = r.Motor.FullSteps;
            Assert.True(by > 8, $"{by}");
            Assert.Equal(0, r.Motor.Rpm, 6);
            r.Sim.Circuit.Devices.OfType<VoltageSource>().Single(v => v.Id == "VEN").Waveform = 0.0;
            Run(r, 0.3);
            _out.WriteLine($"turned to {by:0.00}, on again it stands at {r.Motor.FullSteps:0.00}, told {r.Motor.LostSteps}, slipped {r.Motor.SlippedSteps}");
            Assert.InRange(r.Motor.FullSteps, by - 2.1, by + 2.1);
            Assert.Equal((0, 0), (r.Motor.LostSteps, r.Motor.SlippedSteps));
            r.Motor.LoadTorque = -0.6;   // now it is pulled over the top
            Run(r, 0.02);
            r.Motor.LoadTorque = 0;
            Run(r, 0.3);
            Assert.Equal(Math.Round((r.Motor.FullSteps - by) / 4) * -4, r.Motor.LostSteps);
            Assert.True(r.Motor.LostSteps < 0);
        }

        [Fact]
        public void HeldStillItSettlesAtAnyStepSize()
        {
            // Holding at the home position (45° electrical) it swings half a step and stops there, whether the solver takes
            // 50 µs or 1 ms steps: its angle is solved inside the step, not frozen at the step's predicted middle, which at
            // ω·h ≈ 2 put energy in every swing and rang it at ±300 rpm for ever.
            foreach (double maxStep in new[] { 5e-5, 1e-3 })
            {
                var c = new AnalogCircuit();
                int vmot = c.Node("vmot"), vdd = c.Node("vdd"), a1 = c.Node("a1"), a2 = c.Node("a2"), b1 = c.Node("b1"), b2 = c.Node("b2");
                c.Add(new VoltageSource("VM", vmot, 0, 12.0));
                c.Add(new VoltageSource("VD", vdd, 0, 5.0));
                int step = c.Node("step"), dir = c.Node("dir"), en = c.Node("en"), ms1 = c.Node("ms1"), ms2 = c.Node("ms2"), ms3 = c.Node("ms3");
                int slp = c.Node("slp"), rst = c.Node("rst");
                c.Add(new VoltageSource("VSLP", slp, 0, 5.0));
                c.Add(new VoltageSource("VRST", rst, 0, 5.0));
                var driver = c.Add(new StepperDriver("U1", StepperChip.A4988, vmot, 0, a1, a2, b1, b2, vdd, step, dir, en, ms1, ms2, ms3, slp, rst) { CurrentLimit = 1.0 });
                var motor = c.Add(new StepperMotor("M1", a1, a2, b1, b2) { Resistance = 1.5, Inductance = 2.8e-3, TorqueConstant = 0.40 / (Math.Sqrt(2) * 1.7), DetentTorque = 0.022, Inertia = 54e-7 });
                var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = maxStep });
                sim.Initialize();
                double peak = 0;
                while (sim.Time < 0.5 - 1e-9)
                {
                    sim.Step(Math.Min(1e-3, 0.5 - sim.Time));
                    if (sim.Time > 0.2) peak = Math.Max(peak, Math.Abs(motor.Rpm));
                }

                _out.WriteLine($"en büyük adım {maxStep * 1000:0.##} ms: 0,2–0,5 s arası en çok {peak:0.000} rpm, mil {motor.FullSteps:0.0000} tam adım, fazlar {motor.CurrentA:0.000} / {motor.CurrentB:0.000} A");
                Assert.True(driver.Enabled);
                Assert.True(peak < 0.5, $"still swinging at {peak:0.0} rpm with {maxStep * 1000} ms steps");
                Assert.InRange(motor.FullSteps, 0.45, 0.55);
                Assert.InRange(motor.CurrentA, 0.69, 0.72);
                Assert.InRange(motor.CurrentB, 0.69, 0.72);
            }
        }

        [Fact]
        public void SixteenthStepsDivideAStepAndReverseWithDir()
        {
            var r = Build(3200, sixteenth: true);
            Run(r, 0.5);
            _out.WriteLine($"1/16 adım, 3200 darbe/s, 0,5 s: {r.Motor.FullSteps:0.00} tam adım");
            Assert.Equal(16, r.Driver.Microsteps);
            Assert.InRange(r.Motor.FullSteps, 98, 101.5);   // half a turn
            var back = Build(3200, sixteenth: true, forward: false);
            Run(back, 0.5);
            Assert.InRange(back.Motor.FullSteps, -101, -98);
        }

        [Fact]
        public void ADrv8825StepsInThirtySecondsWithItsOwnLogic()
        {
            // M0–M2 all high: 1/32; 6400 pulses a second is a turn a second. No VDD: the chip makes its own 3.3 V.
            var r = Build(6400, sixteenth: true, chip: StepperChip.Drv8825);
            Run(r, 0.5);
            _out.WriteLine($"DRV8825 1/{r.Driver.Microsteps}: 0,5 s'de {r.Motor.FullSteps:0.00} tam adım");
            Assert.Equal(32, r.Driver.Microsteps);
            Assert.InRange(r.Motor.FullSteps, 98, 101.5);
        }

        [Fact]
        public void ATmc2209InterpolatesBetweenStepsToA256th()
        {
            // MS1, MS2 high: 1/16, each step spread over the interval between pulses (MicroPlyer).
            var r = Build(1600, sixteenth: true, chip: StepperChip.Tmc2209);
            Run(r, 0.5);
            Assert.Equal(16, r.Driver.Microsteps);
            double now = r.Sim.Time, period = 1.0 / 1600;
            // Between two pulses the translator is part of the way to the next position, not sitting on it.
            double before = r.Driver.PositionAt(now), later = r.Driver.PositionAt(now + period / 2);
            _out.WriteLine($"TMC2209 1/16: 0,5 s'de {r.Motor.FullSteps:0.00} tam adım; konum {before:0.0} → yarım aralık sonra {later:0.0} (1/256 adım)");
            Assert.InRange(r.Motor.FullSteps, 48, 51.5);   // a quarter turn
            Assert.True(r.Driver.PositionAt(now) != r.Driver.Position || later > before, "it moves between pulses");
        }

        [Fact]
        public void SwitchedOffItsWindingCurrentDecaysIntoTheSupply()
        {
            // Holding at the current limit, then EN high: the bridge lets go, the windings push their current on through the
            // body diodes against VMOT. It falls to zero in L·i/(VMOT + 1.4 V) ≈ 0.2 ms, not in one step, and the voltage
            // across a winding stays at the supply's, not the kilovolts an instant cut would make.
            var r = Build(0, disableAt: 0.05);
            Run(r, 0.0499);
            double held = Math.Max(Math.Abs(r.Motor.CurrentA), Math.Abs(r.Motor.CurrentB));
            double heldA = r.Motor.CurrentA, heldB = r.Motor.CurrentB;
            double peak = 0, zeroAt = double.NaN, supplyIn = 0, reversed = 0;
            var vm = r.Sim.Circuit.Devices.OfType<VoltageSource>().Single(v => v.Id == "VM");
            r.Sim.SubstepAccepted = t =>
            {
                peak = Math.Max(peak, Math.Max(Math.Abs(r.Sim.NodeVoltage(r.Motor.A1) - r.Sim.NodeVoltage(r.Motor.A2)), Math.Abs(r.Sim.NodeVoltage(r.Motor.B1) - r.Sim.NodeVoltage(r.Motor.B2))));
                if (double.IsNaN(zeroAt) && t > 0.05 && Math.Abs(r.Motor.CurrentA) < 0.01 && Math.Abs(r.Motor.CurrentB) < 0.01) zeroAt = t;
                supplyIn = Math.Min(supplyIn, vm.Current);
                // [sifira-inis] the diodes let nothing through the other way: the current ends at zero, not past it
                if (t > 0.05) reversed = Math.Max(reversed, Math.Max(-r.Motor.CurrentA * Math.Sign(heldA), -r.Motor.CurrentB * Math.Sign(heldB)));
            };
            Run(r, 0.003);
            _out.WriteLine($"tutma {held:0.00} A; EN HIGH sonrası akım {(zeroAt - 0.05) * 1000:0.000} ms'de sıfır, sargıda en çok {peak:0.0} V, kaynağa geri en çok {-supplyIn * 1000:0} mA, ters yöne en çok {reversed * 1000:0.00} mA");
            Assert.InRange(held, 0.65, 1.05);
            Assert.False(r.Driver.Enabled);
            Assert.InRange(zeroAt - 0.05, 0.1e-3, 0.4e-3);   // L·i/(VMOT + 1.4)
            Assert.InRange(peak, 12, 15);   // the supply and two diode drops
            Assert.True(reversed < 2e-3, $"the current went {reversed * 1000:0.0} mA past zero");   // (10.6 mA, and 9 V the wrong way across the winding, while the instant was not told ahead)
            Assert.True(supplyIn < -0.1, "the winding's energy goes back into VMOT");
        }

        [Fact]
        public void ItHoldsUpToItsTorqueAndSlipsBeyond()
        {
            // At 1 A the peak torque is K·I = 0.166 N·m.
            var held = Build(0);
            Run(held, 0.1);
            double rest = held.Motor.Angle;
            held.Motor.LoadTorque = 0.10;
            Run(held, 0.5);
            double deflection = (held.Motor.Angle - rest) * 180 / Math.PI;
            var slips = Build(0);
            Run(slips, 0.1);
            slips.Motor.LoadTorque = 0.25;
            Run(slips, 0.5);
            _out.WriteLine($"0,10 N·m: {deflection:0.00}° sapma; 0,25 N·m: {slips.Motor.Angle * 180 / Math.PI:0} ° döndü");
            Assert.InRange(Math.Abs(deflection), 0.3, 1.0);   // asin(0.10/0.166)/50 ≈ 0.74°
            Assert.True(Math.Abs(slips.Motor.Angle) > 1.0, "beyond its holding torque the load turns it");
        }

        /// <summary>
        /// [adim-durma] With no current the magnets and the bearings hold a load together, T_detent + T_c, standing still, and let it
        /// run past that. Its dry friction was a curve through zero speed: it held nothing, and a load of nine tenths of that crept over the magnets' top and ran away.
        /// </summary>
        [Theory]
        [InlineData(0.0, 1e-3)]
        [InlineData(0.02, 1e-3)]
        [InlineData(0.02, 5e-5)]
        public void WithoutCurrentItHoldsWhatItsMagnetsAndItsBearingsHold(double detent, double maxStep)
        {
            var c = new AnalogCircuit();
            int a1 = c.Node("a1"), a2 = c.Node("a2"), b1 = c.Node("b1"), b2 = c.Node("b2");
            foreach (int node in new[] { a1, a2, b1, b2 }) c.Add(new Resistor("R" + node, node, 0, 1e6));
            var motor = c.Add(new StepperMotor("M1", a1, a2, b1, b2) { DetentTorque = detent });
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = maxStep });
            sim.Initialize();
            double most = detent + motor.CoulombFriction;

            // the load comes slowly, so that none of what it is asked for is for speeding up
            for (int i = 0; i < 1000; i++)
            {
                motor.LoadTorque = 0.98 * most * i / 1000;
                sim.Step(1e-3);
            }

            double at = motor.Angle, moved = 0;
            for (int i = 0; i < 2000; i++)
            {
                sim.Step(1e-3);
                moved = Math.Max(moved, Math.Abs(motor.Angle - at));
            }

            double speed = motor.AngularVelocity;
            motor.LoadTorque = 1.03 * most;
            for (int i = 0; i < 2000; i++) sim.Step(1e-3);
            _out.WriteLine($"detent {detent * 1e3:F0} mN·m, steps of {maxStep * 1e3} ms: under {0.98 * most * 1e3:F2} mN·m it moves {moved * 180 / Math.PI:E1}° in 2 s, under {1.03 * most * 1e3:F2} mN·m it goes at {motor.Rpm:F0} rpm");
            Assert.Equal(0, speed);
            Assert.True(moved < 2e-4, $"it crept {moved * 180 / Math.PI}°");
            Assert.True(Math.Abs(motor.Rpm) > 50, "past what holds it, it runs");
        }

        /// <summary>
        /// [uyanma] A load put on a motor that stands, in one call of 5 ms and in fifty: the same swing. A circuit at rest steps up to 10 ms at
        /// once, and the step that woke it was kept: the rotor's swing of a few milliseconds in one, and it held 3 % more than it does.
        /// </summary>
        [Fact]
        public void ALoadPutOnAtRestMovesItTheSameHoweverLongTheCall()
        {
            double Swing(int calls)
            {
                var r = Build(0);
                Run(r, 0.2);
                double rest = r.Motor.Angle;
                r.Motor.LoadTorque = 0.05;
                for (int i = 0; i < calls; i++) r.Sim.Step(0.005 / calls);
                return (r.Motor.Angle - rest) * 180 / Math.PI;
            }

            double one = Swing(1), fifty = Swing(50);
            _out.WriteLine($"5 ms after 50 mN·m came on: {one:F4}° in one call, {fifty:F4}° in fifty");
            Assert.True(Math.Abs(fifty) > 0.1);
            Assert.InRange(one, fifty - 0.01 * Math.Abs(fifty), fifty + 0.01 * Math.Abs(fifty));
        }

        /// <summary>
        /// [validation] Where a held stepper starts losing steps. The windings pull the rotor back with K·I·sin(N·θ) (N rotor
        /// teeth, θ its lag) and the magnets' detent adds or takes up to its own peak. A load raised slowly is held until
        /// it passes the curve's peak: K·I ± T_detent. A load put on all at once is lost earlier, because the rotor
        /// overshoots its new rest: with no damping it just reaches the unstable point when the work of the load equals
        /// the spring's, K·I·(1 − cos x) = T·x at x = π − asin(T / K·I), which gives T = 0.7245·K·I. The magnets' part of the
        /// spring, the bearings' dry friction all the way and where in that friction it stood before go into the same balance.
        /// </summary>
        [Fact]
        public void ItLosesStepsAtThePullOutTorqueTheoryGives()
        {
            double kI = 0.40 / (Math.Sqrt(2) * 1.7) * 1.0, detent = 0.022;

            // a load put on at once: the threshold by bisection
            bool Slips(double load)
            {
                var r = Build(0);
                Run(r, 0.1);
                double rest = r.Motor.FullSteps;
                r.Motor.LoadTorque = load;
                Run(r, 0.3);
                return Math.Abs(r.Motor.FullSteps - rest) > 2;   // a held motor lags a fraction of a step; a slipping one runs away
            }

            double holds = 0.10, slips = 0.30;
            Assert.False(Slips(holds));
            Assert.True(Slips(slips));
            for (int k = 0; k < 7; k++)
            {
                double mid = (holds + slips) / 2;
                if (Slips(mid)) slips = mid;
                else holds = mid;
            }

            double sudden = (holds + slips) / 2;
            var still = Build(0);
            Run(still, 0.1);
            double friction = still.Motor.CoulombFriction, from = (0.5 - still.Motor.FullSteps) * Math.PI / 2;   // electrical, toward where the load pulls
            bool Passes(double load)
            {
                double Spring(double x) => -kI * Math.Cos(x) + detent / 4 * Math.Cos(4 * x);
                for (double x = from + 1e-3; x < Math.PI; x += 1e-3)
                    if ((load - friction) * (x - from) < Spring(x) - Spring(from)) return false;
                return true;
            }

            double energy = 0.1;
            for (double lo = 0.05, hi = 0.3, k = 0; k < 40; k++)
            {
                energy = (lo + hi) / 2;
                if (Passes(energy)) hi = energy;
                else lo = energy;
            }

            // a load raised slowly (0.1 N·m a second): where the rotor runs away
            var ramp = Build(0);
            Run(ramp, 0.1);
            double start = ramp.Motor.FullSteps, slowPullOut = double.NaN;
            while (ramp.Sim.Time < 2.2 && double.IsNaN(slowPullOut))
            {
                ramp.Motor.LoadTorque = 0.1 * (ramp.Sim.Time - 0.1);
                Run(ramp, 0.002);
                if (Math.Abs(ramp.Motor.FullSteps - start) > 1) slowPullOut = ramp.Motor.LoadTorque;
            }

            _out.WriteLine($"sudden load: pull-out {sudden:0.0000} N·m (holds {holds:0.0000}, slips {slips:0.0000}); energy method {energy:0.0000} N·m ({(sudden / energy - 1) * 100:0.0} %), from {from * 180 / Math.PI:0.0}° electrical");
            _out.WriteLine($"slow load: pull-out {slowPullOut:0.0000} N·m; K·I {kI:0.0000} N·m ± detent {detent:0.000} → {kI - detent:0.000}–{kI + detent:0.000}");
            ValidationRecord.Row("el.stepper-sudden", energy, sudden, "N·m", 4, 1);   // [d21-1b]
            ValidationRecord.Cells("el.stepper-slow", ValidationRecord.Text("{0}–{1} N·m", "{0}–{1} N·m", ValidationRecord.Num(kI - detent, "0.000"), ValidationRecord.Num(kI + detent, "0.000")),
                new ValidationRecord.Cell(slowPullOut, "0.0000", "N·m"), ValidationRecord.Cell.Of("—"),
                slowPullOut >= kI - detent && slowPullOut <= kI + detent ? ValidationRecord.Cell.Of("aralıkta", "in range") : ValidationRecord.Cell.Of("aralık dışında", "outside the range"));
            Assert.InRange(sudden / energy, 0.98, 1.05);   // the bearings' drag and the driver's current, which gives a little under a pull, only raise it
            Assert.InRange(slowPullOut, kI - detent, kI + detent);
        }

        /// <summary>A driver set to 1 A on two loads that are no windings (ohm, henry), behind a supply of 12 V with a resistance: what it drew on average and at most (A), how often its bridges opened, the solver's steps.</summary>
        private static (double Mean, double Most, int Opened, int Steps, StepperDriver Driver) OnLoads(StepperChip chip, double supplyOhm, double ohm, double henry, double seconds = 0.04)
        {
            var c = new AnalogCircuit();
            int v = c.Node("v"), vm = c.Node("vm"), logic = c.Node("logic"), step = c.Node("step"), a1 = c.Node("a1"), a2 = c.Node("a2"), b1 = c.Node("b1"), b2 = c.Node("b2");
            c.Add(new VoltageSource("V1", v, 0, new PulseWaveform(0, 12, 1, 0.9, 1e-3, 1e-3, 1e-3)));
            c.Add(new Resistor("RS", v, vm, supplyOhm));
            c.Add(new Capacitor("CB", vm, 0, 100e-6) { SeriesResistance = 0.1 });
            c.Add(new VoltageSource("V2", logic, 0, 5.0));
            c.Add(new VoltageSource("V3", step, 0, new PulseWaveform(0, 5, 2e-3, 1e-3, 5e-3, 1e-6, 1e-6)));
            foreach (var (from, to, name) in new[] { (a1, a2, "A"), (b1, b2, "B") })
                if (henry > 0) c.Add(new Inductor("L" + name, from, to, henry) { SeriesResistance = ohm });
                else c.Add(new Resistor("R" + name, from, to, ohm));
            bool tmc = chip == StepperChip.Tmc2209;
            var d = c.Add(new StepperDriver("U1", chip, vm, 0, a1, a2, b1, b2, chip == StepperChip.Drv8825 ? -1 : logic, step, 0, 0, 0, 0, tmc ? -1 : 0, tmc ? -1 : logic, tmc ? -1 : logic) { CurrentLimit = 1.0 });
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 2e-4 });
            sim.Initialize(InitialState.OperatingPoint);
            double charge = 0, most = 0, time = 0;
            int steps = 0, opened = 0;
            bool was = false;
            sim.StepTaken += (devices, h, _, _) =>
            {
                steps++;
                if (d.Enabled && !was) opened++;
                was = d.Enabled;
                if (sim.Time < 0.01 || !devices.Contains(d)) return;
                double amperes = Math.Sqrt(d.Phase1Current * d.Phase1Current + d.Phase2Current * d.Phase2Current);
                (charge, time, most) = (charge + amperes * h, time + h, Math.Max(most, amperes));
            };
            for (int k = 0; k < seconds * 1e3 - 0.5 && steps < 100000; k++) sim.Step(1e-3);
            return (charge / time, most, opened, steps, d);
        }

        /// <summary>
        /// [surucu-kisa] A driver set to 1 A gives 1 A into a short, a heater and a small coil as into a winding. Where nothing holds the
        /// current it was thrown from full on one way to full on the other at every step of the solver: 26 to 39 A into a short, 6.5 A into 2 Ω.
        /// </summary>
        [Theory]
        [InlineData(StepperChip.A4988, 0.02, 0.05, 0.0)]
        [InlineData(StepperChip.A4988, 2.0, 2.0, 0.0)]
        [InlineData(StepperChip.A4988, 0.02, 0.1, 20e-6)]
        [InlineData(StepperChip.Drv8825, 0.02, 5.0, 0.0)]
        [InlineData(StepperChip.Drv8825, 2.0, 4.0, 0.0)]   // (over 3 A through a switch it locks itself off: StepperShortTests)
        [InlineData(StepperChip.Tmc2209, 0.02, 0.05, 0.0)]
        [InlineData(StepperChip.Tmc2209, 2.0, 2.0, 0.0)]
        public void ADriverHoldsItsCurrentWhereNoWindingDoes(StepperChip chip, double supplyOhm, double ohm, double henry)
        {
            var (mean, most, opened, steps, _) = OnLoads(chip, supplyOhm, ohm, henry);
            _out.WriteLine(FormattableString.Invariant($"{chip}, {ohm} ohm {1e6 * henry} uH behind {supplyOhm} ohm: {mean:0.0000} A, at most {most:0.0000}; opened {opened} times, {steps} steps"));
            Assert.InRange(mean, 0.99, 1.01);
            Assert.InRange(most, 0.99, 1.02);
            Assert.Equal(1, opened);
            Assert.InRange(steps, 1, 5000);
        }

        /// <summary>
        /// [surucu-uyanma] A supply too weak for its driver: it falls below what the chip runs from, the bridges close, the supply is back, and only
        /// once the charge pump has filled do they open again. They went off and on in the same instant, up to 200 000 times in 40 ms.
        /// </summary>
        [Theory]
        [InlineData(StepperChip.A4988)]
        [InlineData(StepperChip.Drv8825)]
        [InlineData(StepperChip.Tmc2209)]
        public void AWeakSupplyLocksItsDriverOutForAMillisecondAtATime(StepperChip chip)
        {
            var (mean, _, opened, steps, d) = OnLoads(chip, 60, chip == StepperChip.Drv8825 ? 5 : 2, 0);
            _out.WriteLine(FormattableString.Invariant($"{chip}: {mean:0.000} A, opened {opened} times, {d.Lockouts} lockouts, {steps} steps"));
            Assert.InRange(opened, 5, 40);   // at most one a millisecond
            Assert.InRange(d.Lockouts, opened - 1, opened);
            Assert.InRange(mean, 0.05, 0.6);
            Assert.InRange(steps, 1, 5000);
        }

        [Fact]
        public void StartedTooFastItStallsInsteadOfFollowing()
        {
            // 2400 full steps a second (12 turns a second) from standstill, no ramp: the rotor cannot keep up.
            var r = Build(2400);
            Run(r, 0.25);
            _out.WriteLine($"2400 adım/s rampasız: sürücü {r.Driver.Steps} adım, mil {r.Motor.FullSteps:0.0} tam adım");
            Assert.True(r.Driver.Steps > 590);
            Assert.True(Math.Abs(r.Motor.FullSteps) < 0.5 * r.Driver.Steps, "it loses steps");
        }
    }
}
