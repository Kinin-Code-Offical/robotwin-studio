using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[regulator-geri] A 1117 or an LDO lets current back from its output into an input that is lower, a 78xx does not.</summary>
    [Trait("Category", "Analog")]
    public class RegulatorBackPathTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public RegulatorBackPathTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(0.0)]
        [InlineData(100.0)]
        public void AnUnoOnUsbHasFourVoltsOnItsVinPin(double load)
        {
            var sch = new Schematic();
            var u = sch.AddPart(Lib, "arduino-uno", new GridPoint(0, 0));
            ToleranceAndSourceTests.Tie(sch, u, "GND1", "GND");
            ToleranceAndSourceTests.Tie(sch, u, "VIN", "VIN");
            var r = sch.AddPart(Lib, "resistor", new GridPoint(30, 0));
            r.Parameters["resistance"] = load > 0 ? "100" : "1000000";
            r.Parameters["power"] = "1";
            ToleranceAndSourceTests.Tie(sch, r, "A", "VIN");
            ToleranceAndSourceTests.Tie(sch, r, "B", "GND");
            var compiled = CircuitCompiler.Compile(sch, Lib);
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize();
            for (int i = 0; i < 200; i++) sim.Step(1e-3);
            var regulator = compiled.DevicesOf(u.RefDes).OfType<LinearRegulator>().Single(d => d.OutputVoltage > 4);
            double vin = compiled.PinVoltage(sim, u.RefDes, "VIN"), rail = compiled.PinVoltage(sim, u.RefDes, "5V");
            _out.WriteLine($"5V {rail:F3} V, VIN {vin:F3} V, back {regulator.BackCurrent * 1000:F2} mA");
            // the diode's drop below the line, what it carries: the load's current and the regulator's own
            double carries = vin * (5e-3 / 12 + (load > 0 ? 1 / load : 1e-6));
            Assert.Equal(carries, regulator.BackCurrent, 4);
            Assert.Equal(rail - 0.7 - 0.1 * carries, vin, 4);
            Assert.InRange(vin, 4.1, 4.4);
            Assert.True(compiled.DevicesOf(u.RefDes).OfType<SupplySelector>().Single().UsbFeeds);   // far from enough to take over
        }

        [Theory]
        [InlineData("lm7805", 5.0, false)]
        [InlineData("ams1117-5v0", 5.0, true)]
        [InlineData("mcp1700-3v3", 3.3, true)]
        public void ARegulatorFedFromBehindPassesItOnOrNot(string preset, double volts, bool passes)
        {
            var sch = new Schematic();
            var u = sch.AddPart(Lib, preset, new GridPoint(0, 0));
            var v = sch.AddPart(Lib, "dc-source", new GridPoint(30, 0));
            v.Parameters["voltage"] = volts.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var r = sch.AddPart(Lib, "resistor", new GridPoint(60, 0));
            r.Parameters["resistance"] = "1000";
            foreach (var (part, pin, net) in new[] { (u, "OUT", "OUT"), (u, "IN", "IN"), (u, "GND", "GND"), (v, "+", "OUT"), (v, "-", "GND"), (r, "A", "IN"), (r, "B", "GND") })
                ToleranceAndSourceTests.Tie(sch, part, pin, net);
            var compiled = CircuitCompiler.Compile(sch, Lib);
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize();
            for (int i = 0; i < 100; i++) sim.Step(1e-3);
            double back = compiled.PinVoltage(sim, u.RefDes, "IN");
            _out.WriteLine($"{preset}: IN {back:F3} V");
            if (passes) Assert.InRange(back, volts - 0.72, volts - 0.69);
            else Assert.InRange(back, -0.01, 0.01);
        }

        /// <summary>Its output on a stiff supply and its input on the ground: ten amperes and more go through it, and it burns out. It ran on at 100,000 °C.</summary>
        [Fact]
        public void FedTheWrongWayRoundItBurnsOut()
        {
            var sch = new Schematic();
            var u = sch.AddPart(Lib, "ams1117-3v3", new GridPoint(0, 0));
            var v = sch.AddPart(Lib, "dc-source", new GridPoint(30, 0));
            v.Parameters["voltage"] = "5";
            foreach (var (part, pin, net) in new[] { (u, "OUT", "V"), (u, "IN", "GND"), (u, "GND", "GND"), (v, "+", "V"), (v, "-", "GND") }) ToleranceAndSourceTests.Tie(sch, part, pin, net);
            var compiled = CircuitCompiler.Compile(sch, Lib);
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize();
            for (int i = 0; i < 3000; i++) sim.Step(1e-3);
            var regulator = compiled.DevicesOf(u.RefDes).OfType<LinearRegulator>().Single();
            Assert.Equal(FailureMode.Open, regulator.Failure);
            Assert.Equal(0, regulator.BackCurrent);
            Assert.InRange(regulator.Thermal!.TemperatureC, 25, 300);
            Assert.Contains(sim.DrainEvents(), e => e.Code == EventCodes.RegulatorBurnt);
        }

        /// <summary>
        /// [diyot-kapali] An Uno's VIN shorted to ground takes its 5 V line down through its regulator's diode, and the USB port turns off. Nothing
        /// feeds the board then: the diode stayed on with 0.36 A coming out of it backwards, 0.24 W out of nothing.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ABoardWhoseUsbPortIsOffIsFedByNoDiode(bool shorted)
        {
            var sch = new Schematic();
            var u = sch.AddPart(Lib, "arduino-uno", new GridPoint(0, 0));
            foreach (var pin in shorted ? new[] { "GND1", "VIN", "3V3" } : new[] { "GND1", "VIN" }) ToleranceAndSourceTests.Tie(sch, u, pin, "GND");
            var compiled = CircuitCompiler.Compile(sch, Lib);
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize();
            var port = compiled.DevicesOf(u.RefDes).OfType<UsbPort>().Single();
            var regulator = compiled.DevicesOf(u.RefDes).OfType<LinearRegulator>().Single(d => d.OutputVoltage > 4);
            int looked = 0;
            double most = 0;
            for (int i = 0; i < 100; i++)
            {
                sim.Step(1e-3);
                if (!port.IsOff || i < 50) continue;
                looked++;
                most = Math.Max(most, Math.Abs(compiled.PinVoltage(sim, u.RefDes, "5V")));
                Assert.InRange(regulator.BackCurrent, 0, 1e-3);
            }

            _out.WriteLine($"{looked} ms off, at most {most:F4} V");
            Assert.InRange(looked, 20, 50);
            Assert.InRange(most, 0, 0.05);
        }

        /// <summary>... and so when its USB cable is pulled out: the line stood at −0.56 V and the regulator told of 0.84 W, solved at half a minute for 50 ms.</summary>
        [Fact]
        public void ABoardWhoseCableIsPulledOutFallsToNought()
        {
            var sch = new Schematic();
            var u = sch.AddPart(Lib, "arduino-uno", new GridPoint(0, 0));
            u.Parameters["usb"] = "cable";
            u.Parameters["usbplugged"] = "true";
            foreach (var pin in new[] { "GND1", "VIN", "3V3" }) ToleranceAndSourceTests.Tie(sch, u, pin, "GND");
            var compiled = CircuitCompiler.Compile(sch, Lib);
            compiled.DevicesOf(u.RefDes).OfType<UsbPort>().Single().CurrentLimit = 1000;   // the port on until then
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize();
            var regulator = compiled.DevicesOf(u.RefDes).OfType<LinearRegulator>().Single(d => d.OutputVoltage > 4);
            for (int i = 0; i < 20; i++) sim.Step(1e-3);
            Assert.InRange(compiled.PinVoltage(sim, u.RefDes, "5V"), 0.7, 1.2);   // held up by its diode
            compiled.DevicesOf(u.RefDes).OfType<Switch>().Single().Closed = false;
            for (int i = 0; i < 20; i++) sim.Step(1e-3);
            Assert.InRange(compiled.PinVoltage(sim, u.RefDes, "5V"), -0.01, 0.01);
            Assert.InRange(regulator.Power, -1e-4, 1e-4);
        }

        /// <summary>A battery switched onto VIN of a board that feeds it from behind: the diode lets go within the step, and the 5 V line sees nothing of it.</summary>
        [Theory]
        [InlineData(1e-3)]
        [InlineData(1e-5)]
        public void ASupplySwitchedOntoVinDoesNotKickTheFiveVoltLine(double step)
        {
            var sch = new Schematic();
            var u = sch.AddPart(Lib, "arduino-uno", new GridPoint(0, 0));
            var v = sch.AddPart(Lib, "dc-source", new GridPoint(30, 0));
            v.Parameters["voltage"] = "12";
            foreach (var (part, pin, net) in new[] { (u, "GND1", "GND"), (u, "VIN", "VIN"), (v, "+", "VIN"), (v, "-", "GND") }) ToleranceAndSourceTests.Tie(sch, part, pin, net);
            var compiled = CircuitCompiler.Compile(sch, Lib);
            var source = compiled.DevicesOf(v.RefDes).OfType<VoltageSource>().Single();
            source.Waveform = new PulseWaveform(0, 12, 0.02, 0.01, 0.01, 1e-6, 1e-6);
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = step });
            sim.Initialize();
            double most = 0;
            for (int i = 0; i < 100; i++)
            {
                sim.Step(1e-3);
                most = Math.Max(most, compiled.PinVoltage(sim, u.RefDes, "5V"));
            }

            Assert.InRange(most, 4.9, 5.05);
            Assert.DoesNotContain(sim.DrainEvents(), e => e.Kind == AnalogEventKind.Failure);
        }
    }
}
