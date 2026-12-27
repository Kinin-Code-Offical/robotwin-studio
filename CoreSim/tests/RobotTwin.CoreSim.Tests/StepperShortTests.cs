using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[surucu-kilidi] A stepper driver with a shorted output: an A4988 and a DRV8825 lock themselves off as their sheets say, until they are reset.</summary>
    public class StepperShortTests
    {
        private readonly ITestOutputHelper _out;

        public StepperShortTests(ITestOutputHelper output) => _out = output;

        private sealed class Bench
        {
            public AnalogSimulator Sim = null!;
            public StepperDriver Driver = null!;
            public StepperMotor Motor = null!;
            public VoltageSource Reset = null!, Enable = null!;
            public Resistor Load = null!;
            public List<AnalogEvent> Events = new List<AnalogEvent>();

            public void Run(double seconds)
            {
                for (int k = 0; k < Math.Round(seconds * 1e3); k++) Sim.Step(1e-3);
                Events.AddRange(Sim.DrainEvents());
            }

            public int Told => Events.Count(e => e.Code == EventCodes.DriverShortShutdown);
        }

        /// <summary>A driver at 12 V turning a NEMA 17 at 400 steps a second, with a resistance from one of its outputs (0–3) to ground, to its supply or to the phase's other output.</summary>
        private static Bench On(StepperChip chip, int output, string to, double ohms, double volts = 12, double winding = 1.5, bool motor = true)
        {
            var c = new AnalogCircuit();
            int vm = c.Node("vm"), logic = c.Node("logic"), step = c.Node("step"), reset = c.Node("reset"), enable = c.Node("enable");
            int[] o = { c.Node("a1"), c.Node("a2"), c.Node("b1"), c.Node("b2") };
            var b = new Bench();
            c.Add(new VoltageSource("V1", vm, 0, volts));
            c.Add(new VoltageSource("V2", logic, 0, 5.0));
            c.Add(new VoltageSource("V3", step, 0, new PulseWaveform(0, 5, 2.5e-3, 1.25e-3, 2e-3, 1e-6, 1e-6)));
            b.Reset = c.Add(new VoltageSource("V4", reset, 0, 5.0));
            b.Enable = c.Add(new VoltageSource("V5", enable, 0, 0.0));
            if (motor) b.Motor = c.Add(new StepperMotor("M1", o[0], o[1], o[2], o[3]) { Resistance = winding });
            int end = to == "ground" ? 0 : to == "supply" ? vm : o[output ^ 1];
            b.Load = c.Add(new Resistor("RL", o[output], end, ohms));
            bool tmc = chip == StepperChip.Tmc2209;
            b.Driver = c.Add(new StepperDriver("U1", chip, vm, 0, o[0], o[1], o[2], o[3], chip == StepperChip.Drv8825 ? -1 : logic, step, 0, enable, 0, 0,
                tmc ? -1 : 0, tmc ? -1 : reset, tmc ? -1 : reset) { CurrentLimit = 1.0 });
            b.Sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 2e-4 });
            b.Sim.Initialize();
            return b;
        }

        /// <summary>Off within the first millisecond, cold, told once; reset with the short still there it locks again, and without it the motor turns.</summary>
        [Theory]
        [InlineData(StepperChip.A4988, 0, "ground", 0.05)]
        [InlineData(StepperChip.A4988, 1, "ground", 0.05)]
        [InlineData(StepperChip.A4988, 3, "ground", 3.0)]
        [InlineData(StepperChip.Drv8825, 0, "ground", 0.05)]
        [InlineData(StepperChip.Drv8825, 2, "supply", 0.05)]
        [InlineData(StepperChip.Drv8825, 3, "supply", 2.0)]
        [InlineData(StepperChip.Drv8825, 0, "phase", 0.05)]
        [InlineData(StepperChip.Drv8825, 2, "phase", 2.0)]
        public void AShortedOutputLocksItOffUntilItIsReset(StepperChip chip, int output, string to, double ohms)
        {
            var b = On(chip, output, to, ohms);
            b.Run(0.003);
            Assert.True(b.Driver.Latched);
            Assert.Equal(to == "ground" ? OutputShort.ToGround : to == "supply" ? OutputShort.ToSupply : OutputShort.AcrossPhase, b.Driver.Short);
            Assert.Equal(to == "phase" ? output & 2 : output, b.Driver.ShortedOutput);
            b.Run(0.5);
            _out.WriteLine(Invariant($"{chip} output {output} to {to} over {ohms} ohm: {b.Driver.Thermal.TemperatureC:0.0} °C after {b.Sim.Time:0.00} s, {b.Driver.Steps} steps, load {b.Load.Current:0.0000} A"));
            Assert.True(b.Driver.Latched);
            Assert.Equal(1, b.Told);
            Assert.InRange(b.Driver.Thermal.TemperatureC, 25, 26);
            Assert.InRange(Math.Abs(b.Load.Current), 0, 1e-3);

            Again(b);
            Assert.True(b.Driver.Latched);
            Assert.Equal(2, b.Told);

            b.Load.Resistance = 1e9;
            Again(b);
            double from = b.Motor.FullSteps;
            b.Run(0.25);
            _out.WriteLine(Invariant($"  the short gone, reset: {b.Motor.FullSteps - from:0.0} steps in 0.25 s"));
            Assert.False(b.Driver.Latched);
            Assert.Equal(OutputShort.None, b.Driver.Short);
            Assert.Equal(2, b.Told);
            Assert.InRange(Math.Abs(b.Motor.FullSteps - from), 98, 102);
        }

        private static void Again(Bench b)
        {
            b.Reset.Waveform = new DcWaveform(0);
            b.Run(0.002);
            b.Reset.Waveform = new DcWaveform(5);
            b.Run(0.01);
        }

        /// <summary>What an A4988's current regulator chops, and what a TMC2209 would do (no figure for its limit was found), is told of; the bridges go on.</summary>
        [Theory]
        [InlineData(StepperChip.A4988, "supply")]
        [InlineData(StepperChip.A4988, "phase")]
        [InlineData(StepperChip.Tmc2209, "ground")]
        [InlineData(StepperChip.Tmc2209, "supply")]
        public void AShortItRidesThroughIsTold(StepperChip chip, string to)
        {
            var b = On(chip, 0, to, 0.05);
            b.Run(0.05);
            Assert.Equal(to == "ground" ? OutputShort.ToGround : to == "supply" ? OutputShort.ToSupply : OutputShort.AcrossPhase, b.Driver.Short);
            Assert.False(b.Driver.Latched);
            Assert.True(b.Driver.Enabled);
            b.Load.Resistance = 1e9;
            b.Run(0.05);
            if (to != "phase") Assert.Equal(OutputShort.None, b.Driver.Short);
        }

        /// <summary>A DRV8825 and an A4988 with anything from a wire to 10 kΩ at one output, at 9 to 24 V, holding and stepping, winding within the supply's reach and beyond it: locked off exactly where a switch would carry more than its trip.</summary>
        [Fact]
        public void OnlyWhatWouldTripASwitchLocksIt()
        {
            var random = new Random(5);
            var wrong = new List<string>();
            int locked = 0, cases = 0;
            for (int n = 0; n < 160; n++)
            {
                var chip = random.Next(2) == 0 ? StepperChip.A4988 : StepperChip.Drv8825;
                int output = random.Next(4);
                string to = chip == StepperChip.A4988 || random.Next(2) == 0 ? "ground" : "supply";
                double ohms = Math.Pow(10, random.NextDouble() * 6 - 2), volts = 9 + 15 * random.NextDouble(), winding = Math.Pow(10, random.NextDouble() * 2 - 0.3);
                var b = On(chip, output, to, ohms, volts, winding);
                double carries = volts / (0.5 * b.Driver.OnResistance + ohms) / b.Driver.OverCurrentTrip;
                if (carries > 0.9 && carries < 1.1) continue;
                b.Run(0.06);
                cases++;
                if (b.Driver.Latched) locked++;
                if (b.Driver.Latched != carries > 1 || b.Driver.Latched && b.Driver.ShortedOutput != output)
                    wrong.Add(Invariant($"{n}: {chip} output {output} to {to} over {ohms:G3} ohm at {volts:0.0} V, winding {winding:G3} ohm: locked {b.Driver.Latched} at output {b.Driver.ShortedOutput}, a switch carries {carries:G3} of its trip"));
            }

            _out.WriteLine($"{cases} loads, {locked} locked it");
            Assert.True(wrong.Count == 0, wrong.Count + " wrong:\n" + string.Join("\n", wrong.Take(12)));
            Assert.InRange(locked, 30, cases - 30);
        }

        /// <summary>A capacitor at the outputs takes its charge in less than the chip waits.</summary>
        [Theory]
        [InlineData("ground")]
        [InlineData("phase")]
        public void ASnubberIsNoShort(string to)
        {
            var b = On(StepperChip.Drv8825, 0, to, 1e9);
            b.Sim.Circuit.Add(new Capacitor("C1", b.Load.A, b.Load.B, 47e-9));
            b.Sim.Initialize();
            b.Run(0.1);
            Assert.False(b.Driver.Latched);
            Assert.Equal(OutputShort.None, b.Driver.Short);
            Assert.InRange(Math.Abs(b.Motor.FullSteps), 35, 45);
        }

        /// <summary>Switched off, its outputs float: a grounded one takes nothing. It took 1.2 A, and the driver that was off warmed itself with 7 W.</summary>
        [Theory]
        [InlineData(StepperChip.A4988)]
        [InlineData(StepperChip.Drv8825)]
        [InlineData(StepperChip.Tmc2209)]
        public void SwitchedOffAGroundedOutputTakesNothing(StepperChip chip)
        {
            var b = On(chip, 0, "ground", 0.05);
            b.Enable.Waveform = new DcWaveform(5);
            b.Sim.Initialize();
            b.Run(0.5);
            _out.WriteLine(Invariant($"{chip}, off: {b.Load.Current * 1e6:0.0} uA into ground, {b.Driver.Thermal.TemperatureC:0.00} °C"));
            Assert.False(b.Driver.Enabled);
            Assert.InRange(Math.Abs(b.Load.Current), 0, 1e-4);
            Assert.InRange(b.Driver.Thermal.TemperatureC, 25, 25.5);
        }

        /// <summary>Off, its outputs are its switches' body diodes: nothing goes in or out between ground and its supply, and a voltage above that is let into it.</summary>
        [Theory]
        [InlineData(6.0, 0.0)]
        [InlineData(12.6, 0.0)]
        [InlineData(15.0, 0.209)]      // (15 − 12.7) / (10.9 + 0.1)
        [InlineData(-0.6, 0.0)]
        [InlineData(-3.0, -0.209)]     // (−3 + 0.7) / 11
        public void SwitchedOffItsOutputsAreItsBodyDiodes(double volts, double amps)
        {
            var c = new AnalogCircuit();
            int vm = c.Node("vm"), vdd = c.Node("vdd"), s = c.Node("s"), a = c.Node("a"), a2 = c.Node("a2"), b = c.Node("b"), b2 = c.Node("b2");
            var supply = c.Add(new VoltageSource("VM", vm, 0, 12.0));
            c.Add(new VoltageSource("VDD", vdd, 0, 5.0));
            var pushed = c.Add(new VoltageSource("VS", s, 0, volts));
            c.Add(new Resistor("R", s, a, 10.9));
            var driver = c.Add(new StepperDriver("U1", StepperChip.A4988, vm, 0, a, a2, b, b2, vdd, 0, 0, vdd, 0, 0, 0, vdd, vdd));   // EN high
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize();
            for (int i = 0; i < 50; i++) sim.Step(1e-3);
            Assert.InRange(pushed.Current, amps - 2e-3, amps + 2e-3);
            double given = pushed.Voltage * pushed.Current + supply.Voltage * supply.Current, r = pushed.Current * pushed.Current * 10.9;
            _out.WriteLine($"{pushed.Current:F4} A, {given - r:F4} W into the driver, it tells {CircuitBooks.HeatNow(driver):F4} W");
            Assert.InRange(given - r - CircuitBooks.HeatNow(driver) + 5 * 8e-3, -5e-3, 5e-3);   // (its logic is fed by VDD)
        }

        /// <summary>The diagnosis names the output before the run where the drawing says it, and in the run where only the current does.</summary>
        [Theory]
        [InlineData("a4988", "1A", "ground", true)]
        [InlineData("a4988", "2B", "supply", false)]
        [InlineData("drv8825", "B1", "ground", true)]
        [InlineData("drv8825", "A2", "supply", true)]
        [InlineData("drv8825", "A1", "phase", true)]
        [InlineData("tmc2209", "A2", "ground", false)]
        public void TheDiagnosisNamesTheOutput(string preset, string pin, string to, bool locks)
        {
            var lib = PartLibrary.Default;
            string[] outputs = preset == "a4988" ? new[] { "1A", "1B", "2A", "2B" } : new[] { "A1", "A2", "B1", "B2" };
            string vm = preset == "tmc2209" ? "VM" : "VMOT", vdd = preset == "tmc2209" ? "VIO" : "VDD", far = outputs[Array.IndexOf(outputs, pin) ^ 1];
            (List<Diagnosis> Still, List<Diagnosis> Run, StepperDriver Driver) Of(double ohms)
            {
                var sch = new Schematic();
                var u = sch.AddPart(lib, preset, new GridPoint(0, 0));
                var m = sch.AddPart(lib, "nema17-17hs4401", new GridPoint(40, 0));
                var v = sch.AddPart(lib, "psu-12v", new GridPoint(-60, 0));
                var l = sch.AddPart(lib, "psu-5v", new GridPoint(-60, 40));
                void Tie(SchematicPart part, string name, string net) => ToleranceAndSourceTests.Tie(sch, part, name, net);
                Tie(v, "+", "VM"); Tie(v, "-", "GND"); Tie(l, "+", "VCC"); Tie(l, "-", "GND");
                Tie(u, vm, "VM"); Tie(u, "GND", "GND"); Tie(u, "GND2", "GND"); Tie(u, "EN", "GND"); Tie(u, "STEP", "GND"); Tie(u, "DIR", "GND");
                if (preset != "drv8825") Tie(u, vdd, "VCC");
                if (preset != "tmc2209") { Tie(u, "SLP", "VCC"); Tie(u, "RST", "VCC"); }
                string target = to == "ground" ? "GND" : to == "supply" ? "VM" : "N" + far;
                foreach (var (lead, output) in new[] { "A+", "A-", "B+", "B-" }.Zip(outputs, (a, b) => (a, b)))
                {
                    string net = ohms == 0 && output == pin ? target : "N" + output;
                    Tie(m, lead, net);
                    Tie(u, output, net);
                }

                if (ohms > 0)
                {
                    var r = sch.AddPart(lib, "resistor", new GridPoint(40, 40));
                    r.Parameters["resistance"] = ohms.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    r.Parameters["power"] = "50";
                    Tie(r, "A", "N" + pin);
                    Tie(r, "B", target);
                }

                var compiled = CircuitCompiler.Compile(sch, lib);
                var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
                sim.Initialize();
                var still = CircuitDiagnostics.Analyze(sch, lib).ToList();
                for (int k = 0; k < 20; k++) sim.Step(1e-3);
                return (still, CircuitDiagnostics.Analyze(sch, lib, compiled, sim, new StressTracker(), 25).ToList(), compiled.DevicesOf(u.RefDes).OfType<StepperDriver>().Single());
            }

            void Named(IEnumerable<Diagnosis> found)
            {
                var d = Assert.Single(found, f => f.Code == "DRIVER_SHORT");
                _out.WriteLine(d.TitleEnglish + " | " + d.DetailEnglish + " | " + d.Title + " | " + d.Detail);
                Assert.Contains(pin, d.TitleEnglish);
                Assert.Contains(to == "ground" ? "to ground" : to == "supply" ? "its supply" : far, d.TitleEnglish);
                Assert.Equal(locks, d.DetailEnglish!.Contains("keeps them off"));
            }

            var (_, run, driver) = Of(0.05);
            Named(run);
            Assert.Equal(locks, driver.Latched);
            var (still, joined, _) = Of(0);
            if (to == "phase") Assert.DoesNotContain(joined, f => f.Code == "DRIVER_SHORT");   // PINS_JOINED says it
            else { Named(still); Named(joined); }
            Assert.DoesNotContain(Of(1e5).Run, f => f.Code == "DRIVER_SHORT");
        }
    }
}
