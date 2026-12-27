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
    /// <summary>[pnp-cikis] The 24 V outputs of a PLC, an I/O module and industrial sensors: they only give, hold their current, turn off too hot and try again.</summary>
    public class PnpOutputTests
    {
        private readonly ITestOutputHelper _out;

        public PnpOutputTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => PartLibrary.Default;

        private sealed class Bench
        {
            public Bench(params AnalogDevice[] load) : this(1e-3, load) { }

            public Bench(double maxStep, params AnalogDevice[] load)
            {
                int vs = 1;
                Circuit.Node("vs");
                Circuit.Node("out");
                if (load.Any(d => d is Inductor || d is VoltageSource)) Circuit.Node("beyond");
                Circuit.Add(new VoltageSource("V", vs, 0, 24) { SeriesResistance = 0.05 });
                Output = Circuit.Add(new DigitalPin("Q", 2, vs, 0) { Mode = PinMode.OutputLow, DriveResistance = 1, AbsoluteMaxCurrent = 0.5, HighSide = new HighSide() });
                foreach (var d in load) Circuit.Add(d);
                Sim = new AnalogSimulator(Circuit, new AnalogOptions { MaxStep = maxStep });
                Sim.Initialize();
                Books.Follow(Sim);
            }

            public readonly AnalogCircuit Circuit = new AnalogCircuit();
            public readonly DigitalPin Output;
            public readonly AnalogSimulator Sim;
            public readonly CircuitBooks Books = new CircuitBooks();

            public void Run(double seconds, double slice = 1e-3)
            {
                for (int i = 0, n = (int)Math.Round(seconds / slice); i < n; i++) Sim.Step(slice);
            }

            public double Lost()
            {
                var all = Books.All().ToList();
                return all.Sum(r => r.Given) - all.Sum(r => r.Heat) - all.Sum(r => r.Work) - all.Sum(r => r.Held);
            }
        }

        [Fact]
        public void OnItGivesThroughAnOhmAndOffItIsFree()
        {
            var b = new Bench(new Resistor("R", 2, 0, 100));
            b.Run(0.01);
            Assert.InRange(b.Output.Voltage, -1e-6, 1e-3);
            b.Output.Mode = PinMode.OutputHigh;
            b.Run(0.05);
            Assert.Equal(24 * 100 / 101.05, b.Output.Voltage, 2);
            Assert.False(b.Output.HighSide!.Cuts);
            Assert.InRange(b.Lost(), -1e-9, 1e-9);

            // nothing on it: a volt at most, two microamperes at most into ground
            var free = new Bench(new Resistor("UP", 1, 2, 1e9));
            free.Run(0.01);
            Assert.InRange(free.Output.Voltage, 0, 1);

            // pulled up from elsewhere it lets go of the line, where an output that sinks would hold it down
            var up = new Bench(new VoltageSource("V5", 3, 0, 5), new Resistor("RUP", 3, 2, 10e3));
            up.Run(0.01);
            Assert.InRange(up.Output.Voltage, 4.8, 5);
        }

        /// <summary>Two sensors on one input: high when either is, and nothing between them. They burnt each other out at 8 A.</summary>
        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void SeveralOutputsMayShareAnInput(bool first, bool second)
        {
            var other = new DigitalPin("Q2", 2, 1, 0) { Mode = second ? PinMode.OutputHigh : PinMode.OutputLow, DriveResistance = 1, AbsoluteMaxCurrent = 0.5, HighSide = new HighSide() };
            var b = new Bench(new Resistor("RIN", 2, 0, 10e3), other);
            b.Output.Mode = first ? PinMode.OutputHigh : PinMode.OutputLow;
            b.Run(0.1);
            Assert.InRange(b.Output.Voltage, first || second ? 23.9 : 0, first || second ? 24 : 0.05);
            Assert.InRange(Math.Abs(b.Output.Current) + Math.Abs(other.Current), 0, 5e-3);
            Assert.False(b.Output.IsFailed || other.IsFailed);
            Assert.Empty(b.Sim.DrainEvents());
        }

        /// <summary>Into a short it holds 1.1 A, 26 W in it: the sheet's curve has it 155 K hotter after some 12 ms.</summary>
        [Theory]
        [InlineData(1e-3, 1e-3)]
        [InlineData(5e-5, 5e-5)]
        [InlineData(1e-3, 1e-2)]
        public void AShortIsHeldAndCutWhenItsChipIsTooHot(double maxStep, double slice)
        {
            var b = new Bench(maxStep, new Resistor("R", 2, 0, 0.1));
            double most = 0, now = 0, first = double.NaN, hottest = 0, charge = 0;
            int cuts = 0;
            bool was = false;
            b.Sim.StepTaken += (_, h, _, _) =>
            {
                now += h;
                most = Math.Max(most, b.Output.Current);
                hottest = Math.Max(hottest, b.Output.HighSide!.Thermal.TemperatureC);
                charge += b.Output.Current * h;
                if (b.Output.HighSide!.IsOff && !was)
                {
                    cuts++;
                    if (double.IsNaN(first)) first = now;
                }

                was = b.Output.HighSide!.IsOff;
            };
            b.Output.Mode = PinMode.OutputHigh;
            b.Run(1.0, slice);
            _out.WriteLine($"most {most:F4} A, first cut {first * 1000:F2} ms, {cuts} cuts, hottest {hottest:F1} °C, mean {charge * 1000:F0} mA, lost {b.Lost():E1} J");
            Assert.InRange(most, 1.1 - 1e-3, 1.1 + 1e-3);
            Assert.InRange(first, 0.0105, 0.0130);   // the page's 5.9 K/W is at 11.8 ms
            Assert.InRange(hottest, 179.99, 180.1);
            Assert.InRange(b.Output.HighSide!.Thermal.TemperatureC, 158, 182);
            Assert.True(cuts > 20);
            Assert.InRange(b.Lost(), -1e-6, 1e-6);
            Assert.False(b.Output.IsFailed);
            Assert.True(b.Output.HighSide.Cuts);
            Assert.Equal("output_off", Assert.Single(b.Sim.DrainEvents()).Code);   // told once, not at every try
        }

        [Fact]
        public void WithTheShortGoneItFeedsItsLoadAgain()
        {
            var load = new Resistor("R", 2, 0, 0.1);
            var b = new Bench(load);
            b.Output.Mode = PinMode.OutputHigh;
            b.Run(0.3);
            b.Sim.DrainEvents();
            load.Resistance = 100;
            b.Run(0.45);
            Assert.True(b.Output.HighSide!.Cuts);
            Assert.InRange(b.Output.Voltage, 23.7, 23.8);
            b.Run(0.2);
            Assert.False(b.Output.HighSide.Cuts);
            Assert.Equal("output_on", Assert.Single(b.Sim.DrainEvents()).Code);
        }

        /// <summary>L di/dt = Vs − 50 − i(R + 1 Ω): from I₀ to nothing in L/(R + 1)·ln(1 + I₀(R + 1)/26).</summary>
        [Theory]
        [InlineData(0.5, 48.0)]
        [InlineData(0.05, 60.0)]
        [InlineData(2.0, 100.0)]
        public void ACoilsCurrentDiesFiftyVoltsUnderTheSupply(double henry, double ohms)
        {
            var coil = new Inductor("L", 3, 0, henry);
            var b = new Bench(2e-5, new Resistor("RL", 2, 3, ohms), coil);
            b.Output.Mode = PinMode.OutputHigh;
            b.Run(8 * henry / ohms, 1e-3);
            double i0 = coil.Current, least = 0, gone = double.NaN, now = 0;
            b.Sim.StepTaken += (_, h, _, _) =>
            {
                now += h;
                least = Math.Min(least, b.Output.Voltage);
                if (double.IsNaN(gone) && Math.Abs(coil.Current) < 0.01 * i0) gone = now;
            };
            b.Output.Mode = PinMode.OutputLow;
            b.Run(4 * henry / ohms, 1e-4);
            double r = ohms + 1, vc = 26, until = henry / r * Math.Log((vc + i0 * r) / (vc + 0.01 * i0 * r));
            _out.WriteLine($"I0 {i0:F4} A, down to {least:F2} V, gone after {gone * 1e3:F3} ms, {until * 1e3:F3} by the formula, lost {b.Lost():E1} J");
            Assert.InRange(i0, 23.9 / (ohms + 1.1), 24.1 / (ohms + 1));
            Assert.InRange(least, -26 - i0 - 0.1, -26 + 0.1);
            Assert.InRange(gone / until, 0.98, 1.02);
            Assert.InRange(Math.Abs(b.Lost()), 0, 5e-3 * 0.5 * henry * i0 * i0 + 1e-6);
        }

        /// <summary>A voltage above its supply comes back through its body diode; it is not made nor held up.</summary>
        [Theory]
        [InlineData(23.0, 0.0)]
        [InlineData(24.0, 0.0)]
        [InlineData(30.0, -0.5)]
        public void WhatIsPutOnItFromOutsideGoesBackOnlyOverItsSupply(double volts, double about)
        {
            var b = new Bench(new VoltageSource("VX", 3, 0, volts), new Resistor("RX", 3, 2, 10));
            b.Run(0.05);
            _out.WriteLine($"{b.Output.Voltage:F2} V, {b.Output.Current:F4} A");
            Assert.InRange(b.Output.Current, about - 0.05, about + 1e-4);
            Assert.InRange(b.Lost(), -1e-9, 1e-9);
        }

        /// <summary>The three in a world: two sensors on one input of an I/O module, then the output shorted.</summary>
        [Fact]
        public void InAWorldSensorsShareAnInputAndAShortIsTold()
        {
            var w = new WorldDocument();
            var a = w.AddComponent(Lib, "photo-diffuse-300", new WorldPose { Z = 0.1 });
            var other = w.AddComponent(Lib, "photo-diffuse-300", new WorldPose { X = 2, Z = 0.1 });
            var io = w.AddComponent(Lib, "modbus-io-8di8do", new WorldPose { X = 4, Z = 0.1 });
            a.Parameters["logic"] = CellParts.PhotoOnAbsent;
            io.Parameters["port"] = "0";
            foreach (var o in w.Objects) o.IsStatic = true;
            CableEnd E(WorldObject o, string pin) => new CableEnd { ObjectId = o.Id, Pin = pin };
            w.Connect(E(a, "OUT"), E(io, "DI1"));
            w.Connect(E(other, "OUT"), E(io, "DI1"));
            w.Connect(E(a, "GND"), E(io, "GND"));
            w.Connect(E(other, "GND"), E(io, "GND"));
            using (var r = new WorldRunner(w, new RunnerOptions { Firmware = false, Clock = 0 }))
            {
                r.Step(0.3);
                var di = r.Compiled!.Device<DigitalPin>(r.Circuit!.ComponentRef(io.Id) + ".DI1")!;
                Assert.InRange(di.Voltage, 23.5, 24);
                Assert.DoesNotContain(r.Compiled.Circuit.Devices, d => d.IsFailed);
                Assert.DoesNotContain(r.Diagnose(), d => d.Severity == DiagnosisSeverity.Error);
            }

            var load = w.AddComponent(Lib, "res-100", new WorldPose { X = 1, Z = 0.1 });
            load.IsStatic = true;
            load.Parameters["resistance"] = "0.1";
            load.Parameters["power"] = "50";
            w.Connect(E(a, "OUT"), E(load, "A"));
            w.Connect(E(a, "GND"), E(load, "B"));
            using (var r = new WorldRunner(w, new RunnerOptions { Firmware = false, Clock = 0 }))
            {
                r.Step(0.3);
                var told = Assert.Single(r.Diagnose(), d => d.Code == "OUTPUT_OFF");
                Assert.Contains("OUT", told.TitleEnglish);
                Assert.Contains(r.DrainEvents(), e => e.Code == "output_off");
                Assert.DoesNotContain(r.Compiled!.Circuit.Devices, d => d.IsFailed);
                foreach (var row in r.Physics!.EnergyBalance()) Assert.InRange(Math.Abs(row.Unaccounted), 0, 1e-3);
            }
        }

        /// <summary>A lasting current over the half ampere it is made for is told; a lamp's cold filament is not.</summary>
        [Fact]
        public void ALastingOverloadIsTold()
        {
            IReadOnlyList<Diagnosis> Told(double ohms)
            {
                var w = new WorldDocument();
                var a = w.AddComponent(Lib, "photo-diffuse-300", new WorldPose { Z = 0.1 });
                a.Parameters["logic"] = CellParts.PhotoOnAbsent;
                var load = w.AddComponent(Lib, "res-100", new WorldPose { X = 1, Z = 0.1 });
                a.IsStatic = load.IsStatic = true;
                load.Parameters["resistance"] = ohms.ToString(System.Globalization.CultureInfo.InvariantCulture);
                load.Parameters["power"] = "50";
                w.Connect(new CableEnd { ObjectId = a.Id, Pin = "OUT" }, new CableEnd { ObjectId = load.Id, Pin = "A" });
                w.Connect(new CableEnd { ObjectId = a.Id, Pin = "GND" }, new CableEnd { ObjectId = load.Id, Pin = "B" });
                using var r = new WorldRunner(w, new RunnerOptions { Firmware = false, Clock = 0 });
                r.Step(1.0);
                return r.Diagnose();
            }

            Assert.Contains(Told(30), d => d.Code == "OVER_RATING" && d.Suggestion.Contains("röle"));
            Assert.DoesNotContain(Told(100), d => d.Severity != DiagnosisSeverity.Info);
        }

        /// <summary>An analog output is its voltage behind 10 Ω up to 24 mA, whichever way that flows, and 24 mA beyond.</summary>
        [Theory]
        [InlineData(10.0, 0.0, 1000.0)]
        [InlineData(10.0, 0.0, 500.0)]
        [InlineData(10.0, 0.0, 300.0)]
        [InlineData(10.0, 0.0, 1.0)]
        [InlineData(2.0, 9.0, 1000.0)]
        [InlineData(2.0, 9.0, 10.0)]
        public void AnAnalogOutputGivesNoMoreThanItsLimit(double level, double beyond, double ohms)
        {
            var c = new AnalogCircuit();
            int supply = c.Node("s"), pin = c.Node("ao"), far = c.Node("far");
            c.Add(new VoltageSource("VS", supply, 0, 24) { SeriesResistance = 0.1 });
            c.Add(new VoltageSource("VX", far, 0, beyond));
            c.Add(new Resistor("R", pin, far, ohms));
            var output = c.Add(new ControlledSource("AO", pin, supply, 0, false) { Level = level, OutputResistance = 10, SupplyCurrent = 1e-3, CurrentLimit = 0.024 });
            var sim = new AnalogSimulator(c);
            sim.Initialize();
            var books = new CircuitBooks();
            books.Follow(sim);
            for (int i = 0; i < 50; i++) sim.Step(1e-3);
            double free = (level - beyond) / (ohms + 10), wants = Math.Max(-0.024, Math.Min(0.024, free));
            _out.WriteLine($"{output.Current * 1000:F3} mA, {sim.NodeVoltage("ao"):F3} V");
            Assert.Equal(wants, output.Current, 6);
            Assert.Equal(beyond + wants * ohms, sim.NodeVoltage("ao"), 4);
            var all = books.All().ToList();
            Assert.InRange(all.Sum(r => r.Given) - all.Sum(r => r.Heat), -1e-9, 1e-9);
        }

        /// <summary>At 5 V an output drives a microcontroller's input: both ways, as before.</summary>
        [Fact]
        public void AtFiveVoltsItDrivesBothWays()
        {
            foreach (string volts in new[] { "5", "24" })
            {
                var w = new WorldDocument();
                var a = w.AddComponent(Lib, "photo-diffuse-300", new WorldPose { Z = 0.1 });
                a.Parameters["io_v"] = volts;
                a.IsStatic = true;
                using var r = new WorldRunner(w, new RunnerOptions { Firmware = false, Clock = 0 });
                var pin = r.Compiled!.Device<DigitalPin>(r.Circuit!.ComponentRef(a.Id) + ".OUT")!;
                Assert.Equal(volts == "24", pin.HighSide != null);
            }
        }
    }
}
