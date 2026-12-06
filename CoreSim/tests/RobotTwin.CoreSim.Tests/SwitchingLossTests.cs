using System;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [anahtarlama-kaybi] An averaged PWM stage loses ½·V·I·(tr + tf) each period, the hard-switching estimate a data sheet's
    /// switching times give (DRV8833: tR 180 ns, tF 160 ns at 5 V into 16 Ω): the supply pays for it, the switch heats with
    /// it, and the stage's efficiency is what the load gets of what the supply gives. Its frequency is that of the pin
    /// driving its input, of the edges it sees there, or its own; fully on or off it does not switch.
    /// </summary>
    [Trait("Category", "Analog")]
    public class SwitchingLossTests
    {
        private readonly ITestOutputHelper _out;

        public SwitchingLossTests(ITestOutputHelper output) => _out = output;

        private const double Vin = 12, Rload = 4, Rds = 0.36, Tsw = 340e-9;

        private static (AnalogSimulator Sim, AveragedPwmDriver Driver, VoltageSource Supply, AnalogCircuit Circuit) Stage(Action<AnalogCircuit, AveragedPwmDriver, int>? wire = null)
        {
            var c = new AnalogCircuit();
            int vin = c.Node("vin"), output = c.Node("out"), ctl = c.Node("ctl");
            var supply = c.Add(new VoltageSource("VIN", vin, 0, Vin));
            var d = c.Add(new AveragedPwmDriver("U1", vin, output, 0) { Resistance = Rds, CurrentRating = 5, ThermalResistance = 60, TransitionTime = Tsw });
            c.Add(new Resistor("RL", output, 0, Rload));
            wire?.Invoke(c, d, ctl);
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-5 });
            sim.Initialize();
            return (sim, d, supply, c);
        }

        [Fact]
        public void TheLossIsHalfVITimesTheEdgesAndTheSupplyPaysForIt()
        {
            var (sim, d, supply, _) = Stage();
            d.Duty = 0.5;
            d.SwitchingFrequency = 20e3;
            for (int i = 0; i < 2000; i++) sim.Step(1e-4);   // 0.2 s: the electrical side settled

            double iOut = d.OutputCurrent, expected = 0.5 * Vin * Math.Abs(iOut) * Tsw * 20e3;
            double pOut = d.OutputVoltage * iOut, pIn = Vin * Math.Abs(supply.Current);
            double conduction = iOut * iOut * Rds;
            _out.WriteLine($"I {iOut:0.0000} A, switching {d.SwitchingLoss * 1e3:0.000} mW (½VI(tr+tf)f {expected * 1e3:0.000} mW), conduction {conduction * 1e3:0.0} mW");
            _out.WriteLine($"in {pIn:0.0000} W, out {pOut:0.0000} W, efficiency {d.Efficiency:0.00000} (1 − losses/in {1 - (conduction + expected) / pIn:0.00000})");
            Assert.Equal(20e3, d.SwitchingFrequencyNow);
            Assert.Equal(expected, d.SwitchingLoss, 9);
            Assert.Equal(pIn, d.InputPower, 6);   // the supply gives the load, the resistance and the switching
            Assert.Equal(pOut + conduction + d.SwitchingLoss, pIn, 6);
            Assert.Equal(1 - (conduction + expected) / pIn, d.Efficiency, 6);

            // ten times the frequency, ten times the loss; fully on, none
            d.SwitchingFrequency = 200e3;
            sim.Step(1e-4);
            sim.Step(1e-4);
            Assert.Equal(10 * expected, d.SwitchingLoss, 8);
            d.Duty = 1;
            sim.Step(1e-4);
            sim.Step(1e-4);
            Assert.Equal(0, d.SwitchingLoss);
            Assert.Equal(0, d.SwitchingFrequencyNow);
        }

        [Fact]
        public void TheSwitchWarmsWithItsSwitchingLoss()
        {
            double Settled(double f)
            {
                var (sim, d, _, _) = Stage();
                d.Duty = 0.5;
                d.SwitchingFrequency = f;
                d.TransitionTime = 3e-6;   // a slow (bipolar) bridge: switching at 100 kHz outweighs its conduction
                for (int i = 0; i < 1000; i++) sim.Step(0.05);   // 50 s, 17 thermal time constants (60 K/W · 0.05 J/K)
                double expected = 25 + 60 * (d.OutputCurrent * d.OutputCurrent * Rds + d.SwitchingLoss);
                _out.WriteLine($"{f / 1e3:0} kHz: {d.Thermal.TemperatureC:0.000} °C (25 + R_th·(P_cond + P_sw) {expected:0.000} °C), P_sw {d.SwitchingLoss:0.000} W");
                Assert.Equal(expected, d.Thermal.TemperatureC, 2);
                return d.Thermal.TemperatureC;
            }

            double slow = Settled(1e3), fast = Settled(100e3);
            Assert.True(fast - slow > 5, $"{slow} → {fast}");
        }

        [Fact]
        public void ItSwitchesAtThePinsFrequencyOrTheEdgesItSees()
        {
            // a microcontroller's PWM pin on the input: its frequency, both while it toggles and when the pin is averaged
            var (sim, d, _, _) = Stage((c, drv, ctl) =>
            {
                int v5 = c.Node("v5");
                c.Add(new VoltageSource("V5", v5, 0, 5));
                var pin = c.Add(new DigitalPin("PWM", ctl, v5, 0));
                pin.SetPwm(490, 0.5, 0);
                drv.ControlNode = ctl;
            });
            for (int i = 0; i < 400; i++) sim.Step(1e-4);
            _out.WriteLine($"pin: {d.SwitchingFrequencyNow} Hz, duty {d.Duty:0.000}, loss {d.SwitchingLoss * 1e6:0.00} µW");
            Assert.Equal(490, d.SwitchingFrequencyNow);
            Assert.Equal(0.5 * Vin * Math.Abs(d.OutputCurrent) * Tsw * 490, d.SwitchingLoss, 9);

            // a square wave from anything else: the period between its rising edges
            var (sim2, d2, _, _) = Stage((c, drv, ctl) =>
            {
                c.Add(new VoltageSource("GEN", ctl, 0, new PulseWaveform(0, 5, 1 / 5e3, 0.5 / 5e3, 0, 1e-7, 1e-7)));
                drv.ControlNode = ctl;
            });
            for (int i = 0; i < 400; i++) sim2.Step(1e-5);
            _out.WriteLine($"edges: {d2.SwitchingFrequencyNow:0.0} Hz");
            Assert.InRange(d2.SwitchingFrequencyNow, 4990, 5010);
        }
    }
}
