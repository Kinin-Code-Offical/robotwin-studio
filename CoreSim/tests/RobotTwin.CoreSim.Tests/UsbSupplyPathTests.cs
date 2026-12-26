using System;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[usb-yolu] Which supply feeds an Arduino's 5 V line, by the boards' own schematics: the Uno lets the USB go above 6.6 V on VIN, the Nano has a diode after it.</summary>
    [Trait("Category", "Analog")]
    public class UsbSupplyPathTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public UsbSupplyPathTests(ITestOutputHelper output) => _out = output;

        /// <summary>A board with a load on its 5 V pin, on USB, and with a supply on VIN behind a resistance (0 V: none).</summary>
        private static (AnalogSimulator Sim, CompiledCircuit Compiled, string Board, VoltageSource? Vin) Powered(string board, double vin, double load, double inside = 0.1)
        {
            var sch = new Schematic();
            var u = sch.AddPart(Lib, board, new GridPoint(0, 0));
            ToleranceAndSourceTests.Tie(sch, u, "5V", "RAIL");
            ToleranceAndSourceTests.Tie(sch, u, "GND1", "GND");
            var r = sch.AddPart(Lib, "resistor", new GridPoint(30, 0));
            r.Parameters["resistance"] = load.ToString(CultureInfo.InvariantCulture);
            r.Parameters["power"] = "10";
            ToleranceAndSourceTests.Tie(sch, r, "A", "RAIL");
            ToleranceAndSourceTests.Tie(sch, r, "B", "GND");
            SchematicPart? v = null;
            if (vin > 0)
            {
                v = sch.AddPart(Lib, "dc-source", new GridPoint(60, 0));
                v.Parameters["voltage"] = vin.ToString(CultureInfo.InvariantCulture);
                ToleranceAndSourceTests.Tie(sch, v, "+", "VIN");
                ToleranceAndSourceTests.Tie(sch, v, "-", "GND");
                ToleranceAndSourceTests.Tie(sch, u, "VIN", "VIN");
            }

            var compiled = CircuitCompiler.Compile(sch, Lib);
            var source = v == null ? null : compiled.DevicesOf(v.RefDes).OfType<VoltageSource>().Single();
            if (source != null) source.SeriesResistance = inside;
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize();
            for (int i = 0; i < 500; i++) sim.Step(1e-3);
            return (sim, compiled, u.RefDes, source);
        }

        private static double Usb(CompiledCircuit c, string board) => c.DevicesOf(board).OfType<ResettableFuse>().Single().Current;

        [Theory]
        [InlineData(0, true)]
        [InlineData(5, true)]      // too little to take over: the board stays on USB
        [InlineData(6.4, true)]
        [InlineData(6.8, false)]
        [InlineData(9, false)]
        [InlineData(12, false)]
        public void AnUnoLetsTheUsbGoWhenVinIsThere(double vin, bool onUsb)
        {
            var (sim, c, u, source) = Powered("arduino-uno", vin, 50);
            double usb = Usb(c, u), rail = c.PinVoltage(sim, u, "5V"), fromVin = source == null ? 0 : Math.Abs(source.Current);
            _out.WriteLine($"VIN {vin} V: 5V line {rail:F3} V, USB {usb * 1000:F1} mA, VIN {fromVin * 1000:F1} mA");
            Assert.Equal(onUsb, c.DevicesOf(u).OfType<SupplySelector>().Single().UsbFeeds);
            if (vin == 6.4)
            {
                Assert.InRange(rail, 4.95, 5.01);   // both are let in: the regulator's is the higher, and carries nearly all
                Assert.InRange(fromVin, 0.1, 0.2);
                Assert.InRange(usb, 0, 0.02);
            }
            else if (onUsb)
            {
                Assert.InRange(usb, 0.1, 0.2);
                Assert.InRange(rail, 4.85, 4.95);   // the fuse's and the transistor's drop
            }
            else
            {
                Assert.InRange(usb, -1e-4, 1e-4);
                Assert.InRange(fromVin, 0.1, 0.2);
                Assert.InRange(rail, 4.95, 5.01);
            }
        }

        [Fact]
        public void ANanoOnUsbHasItsDiodesDropOnItsFiveVoltLine()
        {
            var (sim, c, u, _) = Powered("arduino-nano", 0, 50);
            double rail = c.PinVoltage(sim, u, "5V"), usb = Usb(c, u);
            _out.WriteLine($"on USB {rail:F3} V, {usb * 1000:F1} mA");
            Assert.InRange(rail, 4.55, 4.7);
            Assert.InRange(usb, 0.09, 0.15);

            // with a supply on VIN the regulator's five volts are above what the diode lets through
            var (sim2, c2, u2, _) = Powered("arduino-nano", 9, 50);
            Assert.InRange(c2.PinVoltage(sim2, u2, "5V"), 4.95, 5.01);
            Assert.InRange(Usb(c2, u2), -1e-3, 2e-3);
        }

        /// <summary>The Nano's 3V3 pin is its USB chip's, good for 50 mA; the Uno's has a regulator of its own.</summary>
        [Theory]
        [InlineData("arduino-uno", 100, 3.29, 3.31)]
        [InlineData("arduino-nano", 100, 3.29, 3.31)]
        [InlineData("arduino-uno", 33, 3.29, 3.31)]
        [InlineData("arduino-nano", 33, 1.6, 1.7)]     // it asks for 100 mA and gets fifty
        public void TheThreeVoltPinGivesWhatItsSourceCan(string board, double load, double least, double most)
        {
            var sch = new Schematic();
            var u = sch.AddPart(Lib, board, new GridPoint(0, 0));
            ToleranceAndSourceTests.Tie(sch, u, "3V3", "V3");
            ToleranceAndSourceTests.Tie(sch, u, "GND1", "GND");
            var r = sch.AddPart(Lib, "resistor", new GridPoint(30, 0));
            r.Parameters["resistance"] = load.ToString(CultureInfo.InvariantCulture);
            r.Parameters["power"] = "10";
            ToleranceAndSourceTests.Tie(sch, r, "A", "V3");
            ToleranceAndSourceTests.Tie(sch, r, "B", "GND");
            var compiled = CircuitCompiler.Compile(sch, Lib);
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize();
            for (int i = 0; i < 100; i++) sim.Step(1e-3);
            Assert.InRange(compiled.PinVoltage(sim, u.RefDes, "3V3"), least, most);
        }

        /// <summary>Twelve volts on the 5V pin burn the chip; neither board lets them into the USB port.</summary>
        [Theory]
        [InlineData("arduino-uno")]
        [InlineData("arduino-nano")]
        public void TooMuchOnTheFiveVoltPinDoesNotReachTheUsb(string board)
        {
            var sch = new Schematic();
            var u = sch.AddPart(Lib, board, new GridPoint(0, 0));
            var v = sch.AddPart(Lib, "dc-source", new GridPoint(30, 0));
            v.Parameters["voltage"] = "12";
            foreach (var (part, pin, net) in new[] { (u, "5V", "RAIL"), (u, "GND1", "GND"), (v, "+", "RAIL"), (v, "-", "GND") }) ToleranceAndSourceTests.Tie(sch, part, pin, net);
            var compiled = CircuitCompiler.Compile(sch, Lib);
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize();
            double most = 0;
            for (int i = 0; i < 500; i++)
            {
                sim.Step(1e-3);
                if (i >= 20) most = Math.Max(most, Math.Abs(Usb(compiled, u.RefDes)));   // its gate takes a few milliseconds
            }

            _out.WriteLine($"{board}: at most {most * 1000:F3} mA into the USB");
            Assert.InRange(most, 0, 1e-3);
            Assert.True(compiled.DevicesOf(u.RefDes).OfType<ChipLoad>().Single().IsFailed);
        }

        /// <summary>Its diode has a name of its own: "D1" is the board's TX pin, and with something on that pin the whole board went unmodelled.</summary>
        [Fact]
        public void ANanosDiodeDoesNotTakeItsPinsName()
        {
            var sch = new Schematic();
            var u = sch.AddPart(Lib, "arduino-nano", new GridPoint(0, 0));
            ToleranceAndSourceTests.Tie(sch, u, "D1", "TX");
            ToleranceAndSourceTests.Tie(sch, u, "GND1", "GND");
            var r = sch.AddPart(Lib, "resistor", new GridPoint(30, 0));
            ToleranceAndSourceTests.Tie(sch, r, "A", "TX");
            ToleranceAndSourceTests.Tie(sch, r, "B", "GND");
            Assert.Empty(CircuitCompiler.Compile(sch, Lib).Warnings);
        }

        /// <summary>A tired 9 V battery falls under the threshold as it is given the load: the two share it and the line stays where it is.</summary>
        [Fact]
        public void ASupplyThatSagsToTheThresholdSharesTheLoadWithoutChattering()
        {
            var (sim, c, u, source) = Powered("arduino-uno", 7.2, 25, inside: 5);
            double least = 10, most = 0, usbLeast = 10, usbMost = 0;
            for (int i = 0; i < 1000; i++)
            {
                sim.Step(1e-3);
                double v = c.PinVoltage(sim, u, "5V"), usb = Usb(c, u);
                (least, most, usbLeast, usbMost) = (Math.Min(least, v), Math.Max(most, v), Math.Min(usbLeast, usb), Math.Max(usbMost, usb));
            }

            _out.WriteLine($"5V line {least:F3}…{most:F3} V, USB {usbLeast * 1000:F0}…{usbMost * 1000:F0} mA, VIN {c.PinVoltage(sim, u, "VIN"):F3} V");
            Assert.True(most - least < 0.02 && usbMost - usbLeast < 0.02);
        }

        [Fact]
        public void TheUsbComesBackWhenVinGoes()
        {
            var (sim, c, u, source) = Powered("arduino-uno", 9, 50);
            source!.SeriesResistance = 1e9;   // its plug pulled
            double least = 10;
            for (int i = 0; i < 2000; i++)
            {
                sim.Step(1e-4);
                least = Math.Min(least, c.PinVoltage(sim, u, "5V"));
            }

            _out.WriteLine($"least {least:F2} V, then {c.PinVoltage(sim, u, "5V"):F3} V");
            Assert.InRange(least, 3.9, 5);          // its body diode holds the line until the channel opens
            Assert.InRange(c.PinVoltage(sim, u, "5V"), 4.85, 4.95);
        }
    }
}
