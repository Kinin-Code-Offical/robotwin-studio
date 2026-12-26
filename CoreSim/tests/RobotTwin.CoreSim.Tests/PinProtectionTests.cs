using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [pin-koruma] A chip's pin conducts outside its supply through the protection its data sheet tells of: an AVR's into its supply, a
    /// five-volt tolerant or fault tolerant pad not at all until it gives way, every one under its ground. A pin took any voltage before: 12 V on
    /// an ESP32's input was read as a clean high.
    /// </summary>
    public class PinProtectionTests
    {
        /// <summary>A pin on <paramref name="supply"/> volts, given <paramref name="volts"/> through <paramref name="ohms"/>.</summary>
        private static (AnalogSimulator Sim, DigitalPin Pin, VoltageSource Rail) Bench(PinProtection? guard, double volts, double ohms, double supply = 5, bool damage = false)
        {
            var c = new AnalogCircuit();
            int vcc = c.Node("vcc"), pin = c.Node("pin"), src = c.Node("src");
            var rail = c.Add(new VoltageSource("VCC", vcc, 0, supply));
            c.Add(new VoltageSource("V1", src, 0, volts));
            c.Add(new Resistor("R1", src, pin, ohms));
            var p = c.Add(new DigitalPin("U1.D2", pin, vcc, 0) { Protection = guard });
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-4, EnableDamage = damage });
            sim.Initialize();
            sim.Step(0.03);
            return (sim, p, rail);
        }

        public static TheoryData<string, double, double, double, double, bool> Cases => new TheoryData<string, double, double, double, double, bool>
        {
            // chip, its supply, the source and its resistance, the voltage the pin comes to, whether it is more than the pin may take
            { "avr", 5.0, 5.0, 100.0, 5.0, false },
            { "avr", 5.0, 12.0, 1e6, 5.6, false },      // 6.4 µA: harmless, as in a zero-crossing detector
            { "avr", 5.0, 12.0, 1e3, 5.7255, true },    // (12 − 5.6) / 1020 = 6.27 mA
            { "avr", 5.0, -12.0, 1e3, -0.8235, true },   // (12 − 0.6) / 1020 = 11.2 mA
            { "gp26", 3.3, 5.0, 330.0, 3.9629, true },  // (5 − 3.9) / 350 = 3.14 mA
            { "gp0", 3.3, 5.0, 330.0, 5.0, true },      // IOVDD + 0.5 V
            { "gp0", 3.3, 3.6, 330.0, 3.6, false },
            { "esp32", 3.3, 5.0, 330.0, 5.0, true },    // VDD + 0.3 V
            { "esp32", 3.3, 3.3, 330.0, 3.3, false },
            { "esp32", 3.3, 12.0, 1e3, 6.1176, true },  // gives way at 6 V: (12 − 6) / 1020
            { "ft", 3.3, 5.0, 330.0, 5.0, false },
            { "ft", 0.0, 5.0, 330.0, 5.0, false },
            { "stm32", 3.3, 5.0, 1e3, 3.9216, false },  // 1.08 mA of the 5 allowed
            { "stm32", 3.3, 5.0, 100.0, 4.0833, true }  // 9.2 mA
        };

        private static PinProtection Of(string chip) => chip switch
        {
            "avr" => PinProtection.Avr,
            "gp26" => PinProtection.Rp2040Analog,
            "gp0" => PinProtection.Rp2040Digital,
            "esp32" => PinProtection.Esp32,
            "ft" => PinProtection.Stm32FiveVolt,
            _ => PinProtection.Stm32
        };

        [Theory]
        [MemberData(nameof(Cases))]
        public void APinConductsOutsideItsSupplyAsItsDataSheetSays(string chip, double supply, double volts, double ohms, double comesTo, bool tooMuch)
        {
            var (_, pin, rail) = Bench(Of(chip), volts, ohms, supply);
            Assert.Equal(comesTo, pin.Voltage, 2);
            double amps = (volts - pin.Voltage) / ohms;   // what the source gives flows into the pin
            Assert.Equal(-amps, pin.Current, 1e-7);   // but for its leakage
            bool intoRail = Of(chip).ToSupply && volts > supply;
            if (intoRail) Assert.Equal(-amps, rail.Current, 1e-7);
            Assert.Equal(Math.Abs(amps * (intoRail ? pin.Voltage - supply : pin.Voltage)), pin.HeatNow, 5);
            Assert.Equal(tooMuch, Math.Max(pin.OverTime, pin.UnderTime) > 0.02);
            Assert.Equal(tooMuch && volts > 0, pin.OverTime > 0);
        }

        /// <summary>A signal into a board that is off feeds it through the pin's diode; into a fault tolerant pad it does not.</summary>
        [Fact]
        public void ASignalFeedsABoardThatIsOff()
        {
            foreach (var (guard, fed) in new[] { (PinProtection.Avr, 4.33), (PinProtection.Rp2040Digital, 0.0) })
            {
                var c = new AnalogCircuit();
                int vcc = c.Node("vcc"), pin = c.Node("pin");
                c.Add(new Resistor("RL", vcc, 0, 1e3));
                c.Add(new Capacitor("C1", vcc, 0, 10e-6));
                c.Add(new VoltageSource("V1", pin, 0, 5));
                c.Add(new DigitalPin("U1.D2", pin, vcc, 0) { Protection = guard });
                var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-4 });
                sim.Initialize();
                sim.Step(0.05);
                Assert.Equal(fed, sim.NodeVoltage(vcc), 1);
            }
        }

        /// <summary>Twelve volts straight on a pin burn it; through ten kilohms they don't.</summary>
        [Fact]
        public void TwelveVoltsStraightOnAPinBurnIt()
        {
            foreach (var guard in new[] { PinProtection.Avr, PinProtection.Esp32, PinProtection.Rp2040Digital, PinProtection.Stm32FiveVolt, PinProtection.Stm32 })
            {
                double supply = guard == PinProtection.Avr ? 5 : 3.3;
                var burnt = Bench(guard, 12, 1, supply, damage: true).Pin;
                Assert.Equal(FailureMode.Open, burnt.Failure);
                Assert.Contains("koruma diyodundan geçen", burnt.FailureReason);
                Assert.False(Bench(guard, 12, 10e3, supply, damage: true).Pin.IsFailed);
                Assert.False(Bench(guard, 5, 1, 5, damage: true).Pin.IsFailed);
            }
        }

        /// <summary>A sine around the ground through a megohm is cut to the diodes' voltage both ways, without a step more than the steps' own.</summary>
        [Fact]
        public void ASineIsCutAtBothRails()
        {
            var c = new AnalogCircuit();
            int vcc = c.Node("vcc"), pin = c.Node("pin"), src = c.Node("src");
            c.Add(new VoltageSource("VCC", vcc, 0, 5));
            c.Add(new VoltageSource("V1", src, 0, new SineWaveform(0, 325, 50)));
            c.Add(new Resistor("R1", src, pin, 1e6));
            var p = c.Add(new DigitalPin("U1.D2", pin, vcc, 0) { Protection = PinProtection.Avr });
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-5 });
            sim.Initialize();
            double least = 0, most = 0;
            int turns = 0;
            bool was = p.DigitalValue;
            for (int i = 0; i < 4000; i++)
            {
                sim.Step(1e-5);
                if (i < 10) continue;
                (least, most) = (Math.Min(least, p.Voltage), Math.Max(most, p.Voltage));
                if (p.DigitalValue != was) turns++;
                was = p.DigitalValue;
            }

            Assert.InRange(least, -1.75, -0.6);   // a step late at most: the sine climbs 1 V in one
            Assert.InRange(most, 5.6, 6.75);
            Assert.InRange(turns, 3, 5);          // two periods
            Assert.Equal(0, p.OverTime + p.UnderTime);
        }
    }
}
