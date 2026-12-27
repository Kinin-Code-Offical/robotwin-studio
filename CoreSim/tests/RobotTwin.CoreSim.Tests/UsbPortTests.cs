using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[usb-portu] A computer's USB port: a switch that holds 1 A, reports it after 8 ms and is turned on again 100 ms later.</summary>
    public class UsbPortTests
    {
        private readonly ITestOutputHelper _out;

        public UsbPortTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => PartLibrary.Default;

        /// <summary>A port, a load and, if given, a capacitor beside it.</summary>
        private static (AnalogSimulator Sim, UsbPort Port, Resistor Load) Bench(double ohms, double farads = 0, double maxStep = 1e-3)
        {
            var c = new AnalogCircuit();
            int v = c.Node("v");
            var port = new UsbPort("USB", v, 0) { SeriesResistance = 0.2 };
            var load = new Resistor("R", v, 0, ohms);
            c.Add(port);
            c.Add(load);
            if (farads > 0) c.Add(new Capacitor("C", v, 0, farads));
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = maxStep });
            sim.Initialize();
            return (sim, port, load);
        }

        /// <summary>5 V behind 0.2 Ω up to an ampere: 4.8 Ω is where it begins to limit.</summary>
        [Theory]
        [InlineData(1000.0)]
        [InlineData(10.0)]
        [InlineData(4.9)]
        public void BelowItsLimitItIsTheSourceItWas(double ohms)
        {
            var (sim, port, load) = Bench(ohms);
            for (int i = 0; i < 1000; i++) sim.Step(1e-3);
            Assert.Equal(5.0 / (ohms + 0.2), load.Current, 6);
            Assert.False(port.Cuts);
            Assert.Empty(sim.DrainEvents());
        }

        /// <summary>1 A for 8 ms, nothing for 100 ms, as long as the short is there; whatever steps it is run with.</summary>
        [Theory]
        [InlineData(0.01, 1e-3, 1e-3)]
        [InlineData(4.5, 1e-3, 1e-3)]
        [InlineData(0.01, 1e-2, 5e-2)]
        [InlineData(0.01, 5e-5, 5e-5)]
        [InlineData(1.0, 3.7e-4, 1.3e-3)]
        public void OverItItIsCutAndTriedAgain(double ohms, double maxStep, double slice)
        {
            var (sim, port, load) = Bench(ohms, 0, maxStep);
            double charge = 0, most = 0, now = 0;
            var cuts = new List<double>();
            bool was = false;
            sim.StepTaken += (_, h, _, _) =>
            {
                now += h;
                if (now <= 1.08 + 1e-9) charge += load.Current * h;
                most = Math.Max(most, load.Current);
                if (port.IsOff && !was && now < 1.08) cuts.Add(now);
                was = port.IsOff;
            };
            while (sim.Time < 1.08 - 1e-9) sim.Step(slice);
            _out.WriteLine($"{charge / 1.08 * 1000:F1} mA mean, most {most:F4} A, {cuts.Count} cuts");
            Assert.InRange(most, 1 - 1e-6, 1 + 1e-6);
            Assert.InRange(charge, 0.0792, 0.0808);          // ten times 8 ms of an ampere
            Assert.Equal(10, cuts.Count);
            for (int i = 1; i < cuts.Count; i++) Assert.InRange(cuts[i] - cuts[i - 1], 0.108 - 1e-6, 0.108 + 1e-6);
            Assert.True(port.Cuts);
            var e = Assert.Single(sim.DrainEvents());         // told once, not nine times a second
            Assert.Equal(EventCodes.UsbPortOff, e.Code);
            _out.WriteLine(e.Message + " | " + e.English);

            load.Resistance = 50;                             // the short is gone
            for (int i = 0; i < 700; i++) sim.Step(1e-3);
            Assert.Equal(5.0 / 50.2, load.Current, 6);
            Assert.False(port.Cuts);
            Assert.Equal(EventCodes.UsbPortOn, Assert.Single(sim.DrainEvents()).Code);
        }

        /// <summary>A motor's start or a small capacitor is over before the switch reports it; a large capacitor is filled in two goes.</summary>
        [Theory]
        [InlineData(1000e-6, false)]   // 5 ms at an ampere
        [InlineData(3300e-6, true)]    // 16 ms
        public void ACapacitorIsFilledAtOneAmpere(double farads, bool cut)
        {
            var (sim, port, load) = Bench(1e4, farads);
            for (int i = 0; i < 4; i++) sim.Step(1e-3);
            Assert.InRange(load.Voltage, 0.97 * 4e-3 / farads, 1.01 * 4e-3 / farads);
            for (int i = 0; i < 400; i++) sim.Step(1e-3);
            Assert.InRange(load.Voltage, 4.99, 5.0);
            Assert.Equal(cut ? 1 : 0, sim.DrainEvents().Count(e => e.Code == EventCodes.UsbPortOff));
        }

        /// <summary>Random loads switched on and off: never over its limit, off only after 8 ms of it, and what the load gets is what the port gives.</summary>
        [Fact]
        public void ItNeverGivesMoreThanItsLimit()
        {
            var random = new Random(3);
            for (int seed = 0; seed < 60; seed++)
            {
                var (sim, port, load) = Bench(20, random.Next(2) == 0 ? 0 : 1e-6 * Math.Pow(10, 3 * random.NextDouble()));
                double limited = 0;
                bool was = false;
                sim.StepTaken += (_, h, _, _) =>
                {
                    Assert.True(port.Current <= 1 + 1e-6, $"{port.Current} A");
                    if (port.IsOff && !was) Assert.InRange(limited + h, UsbPort.Reports - 1e-6, UsbPort.Reports + 2e-3);
                    limited = !port.IsOff && port.Current > 1 - 1e-6 ? limited + h : 0;
                    was = port.IsOff;
                };
                for (int i = 0; i < 40; i++)
                {
                    load.Resistance = Math.Pow(10, 3 * random.NextDouble() - 1);
                    double run = Math.Pow(10, 2 * random.NextDouble() - 3);
                    while (run > 0) { sim.Step(1e-3); run -= 1e-3; }
                }

                Assert.DoesNotContain(sim.DrainEvents(), e => e.Code is EventCodes.SolverNotConverged or EventCodes.SolverStopped);
            }
        }

        /// <summary>Six volts from the other side go back into the port, as into the computer's own 5 V: it is no diode.</summary>
        [Fact]
        public void CurrentGoesBackIntoIt()
        {
            var c = new AnalogCircuit();
            int v = c.Node("v"), s = c.Node("s");
            var port = new UsbPort("USB", v, 0) { SeriesResistance = 0.2 };
            c.Add(port);
            c.Add(new VoltageSource("V", s, 0, 6.0));
            c.Add(new Resistor("R", s, v, 0.3));
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize();
            for (int i = 0; i < 100; i++) sim.Step(1e-3);
            Assert.Equal(-2.0, port.Current, 6);
            Assert.False(port.Cuts);
        }

        public static TheoryData<string, string, double> Boards() => new TheoryData<string, string, double>
        {
            { "arduino-uno", "5V", 0 }, { "arduino-nano", "5V", 0 }, { "esp32-devkit-v1", "VIN", 0.5 }, { "esp32-devkitc", "5V", 0.5 },
            { "stm32-bluepill", "5V", 0.5 }, { "stm32-nucleo-f401re", "5V", 0.5 }, { "rpi-pico", "VBUS", 0.5 }, { "rpi-pico-w", "VBUS", 0.5 }
        };

        private static (CompiledCircuit Compiled, AnalogSimulator Sim, Schematic Sheet, string Board, List<Diagnosis> Told) Loaded(string board, string pin, double ohms, double seconds)
        {
            var sch = new Schematic();
            var u = sch.AddPart(Lib, board, new GridPoint(0, 0));
            var r = sch.AddPart(Lib, "resistor", new GridPoint(60, 0));
            r.Parameters["resistance"] = ohms.ToString(CultureInfo.InvariantCulture);
            r.Parameters["power"] = "50";
            string ground = Lib.Find(u.PartId)!.Pins.First(p => p.Name.StartsWith("GND", StringComparison.Ordinal)).Name;
            ToleranceAndSourceTests.Tie(sch, u, pin, "LOAD");
            ToleranceAndSourceTests.Tie(sch, u, ground, "GND");
            ToleranceAndSourceTests.Tie(sch, r, "A", "LOAD");
            ToleranceAndSourceTests.Tie(sch, r, "B", "GND");
            var compiled = CircuitCompiler.Compile(sch, Lib);
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize();
            var stress = new StressTracker();
            while (sim.Time < seconds)
            {
                sim.Step(5e-3);
                stress.Look(sim, 25);
            }

            return (compiled, sim, sch, u.RefDes, CircuitDiagnostics.Analyze(sch, Lib, compiled, sim, stress, 25).ToList());
        }

        /// <summary>Every board: half an ohm on its 5 V is cut and told of; a light load is not; a lasting 0.7 A is told of where the board has no fuse of its own.</summary>
        [Theory]
        [MemberData(nameof(Boards))]
        public void AShortedBoardTurnsThePortOff(string board, string pin, double rated)
        {
            var (compiled, sim, _, u, told) = Loaded(board, pin, 0.5, 0.5);
            var port = compiled.DevicesOf(u).OfType<UsbPort>().Single();
            Assert.Equal(rated, port.RatedCurrent);
            var d = Assert.Single(told, x => x.Code == "USB_PORT_OFF");
            _out.WriteLine($"{d.InEnglish().Title} | {d.InEnglish().Detail} | {d.InEnglish().Suggestion} | {d.Title} | {d.Detail}");
            Assert.Single(sim.DrainEvents(), e => e.Code == EventCodes.UsbPortOff);

            Assert.DoesNotContain(Loaded(board, pin, 100, 0.5).Told, x => x.Code is "USB_PORT_OFF" or "SUPPLY_SHORT" || x.InEnglish().Title.Contains("USB port"));
            if (rated == 0) return;
            var over = Loaded(board, pin, 6.8, 12).Told;
            foreach (var x in over) _out.WriteLine($"{x.Code}: {x.InEnglish().Title} | {x.InEnglish().Detail} | {x.InEnglish().Suggestion}");
            Assert.DoesNotContain(over, x => x.Code == "USB_PORT_OFF");
            Assert.Contains(over, x => x.Code == "OVER_RATING" && x.InEnglish().Title.Contains("USB port"));
        }

        /// <summary>Any supply pin of a board on any of its ground pins is seen in the drawing.</summary>
        [Theory]
        [InlineData("arduino-uno", "5V", "GND1")]
        [InlineData("arduino-uno", "3V3", "GND2")]
        [InlineData("stm32-nucleo-f401re", "U5V", "GND4")]
        [InlineData("stm32-nucleo-f401re", "3V3", "AGND")]
        [InlineData("rpi-pico", "VBUS", "GND")]
        [InlineData("rpi-pico", "VSYS", "AGND")]
        [InlineData("esp32-devkitc", "3V3", "")]
        public void ASupplyPinOnTheGroundIsTold(string board, string pin, string ground)
        {
            List<Diagnosis> Of(string second)
            {
                var sch = new Schematic();
                var u = sch.AddPart(Lib, board, new GridPoint(0, 0));
                string first = Lib.Find(u.PartId)!.Pins.First(p => p.Name.StartsWith("GND", StringComparison.Ordinal)).Name;
                ToleranceAndSourceTests.Tie(sch, u, first, "GND");
                if (ground.Length == 0) ground = first;
                if (ground != first) ToleranceAndSourceTests.Tie(sch, u, ground, "GG");
                ToleranceAndSourceTests.Tie(sch, u, second, ground != first ? "GG" : "GND");
                return CircuitDiagnostics.Analyze(sch, Lib).Where(d => d.Code == "SUPPLY_SHORT").ToList();
            }

            var d = Assert.Single(Of(pin));
            _out.WriteLine(d.Title + " | " + d.Detail + " | " + d.InEnglish().Detail);
            Assert.StartsWith("U1", d.Title);
            Assert.Contains(pin == "5V" ? "5 V" : pin == "3V3" ? "3.3 V" : pin, d.InEnglish().Detail);
        }

        /// <summary>The "USB 5 V" source has the port's limit; a fixed supply has none until it is given one; a USB-C battery's charger is no computer.</summary>
        [Fact]
        public void TheLibrarysSourcesTakeALimit()
        {
            var sch = new Schematic();
            var usb = sch.AddPart(Lib, "usb-5v", new GridPoint(0, 0));
            var psu = sch.AddPart(Lib, "psu-12v", new GridPoint(40, 0));
            var two = sch.AddPart(Lib, "psu-12v", new GridPoint(80, 0));
            two.Parameters["ilimit"] = "2.5";
            var compiled = CircuitCompiler.Compile(sch, Lib);
            Assert.Equal(1.0, compiled.DevicesOf(usb.RefDes).OfType<UsbPort>().Single().CurrentLimit);
            Assert.IsType<VoltageSource>(compiled.DevicesOf(psu.RefDes).Single());
            Assert.Equal(2.5, compiled.DevicesOf(two.RefDes).OfType<UsbPort>().Single().CurrentLimit);
            foreach (var preset in Lib.Presets.Where(p => Lib.Find(p.PartId)?.Symbol == SymbolKind.Battery))
            {
                var one = new Schematic();
                one.AddPart(Lib, preset.Id, new GridPoint(0, 0)).Parameters["usb"] = "true";
                Assert.Empty(CircuitCompiler.Compile(one, Lib).Circuit.Devices.OfType<UsbPort>());
            }
        }
    }
}
