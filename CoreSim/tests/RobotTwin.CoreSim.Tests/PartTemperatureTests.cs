using System;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [isi-etken] Electrical parts at their own temperature against their manufacturers' curves and their classes' limits:
    /// an LED's light (Broadcom Moonstone, AV02-0129EN figures 8 and 17, read off the charts) and its forward voltage's
    /// drift in a circuit (figures 7 and 16), ceramic capacitors within their EIA classes, an aluminium electrolytic's ESR
    /// within the usual low-temperature impedance ratios, clocks within their sources' stability, a tuning fork's day.
    /// </summary>
    public class PartTemperatureTests
    {
        private readonly ITestOutputHelper _out;

        public PartTemperatureTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData("red", 50, 0.80)]
        [InlineData("red", 75, 0.62)]
        [InlineData("red", 100, 0.50)]
        [InlineData("amber", 50, 0.67)]
        [InlineData("amber", 75, 0.45)]
        [InlineData("amber", 100, 0.30)]
        [InlineData("green", 110, 0.87)]
        [InlineData("blue", 100, 1.00)]
        public void AnLedsLightFallsWithItsJunctionsHeatAsItsDatasheetSays(string color, double tj, double read)
        {
            double light = TemperatureEffects.LedLight(tj, TemperatureEffects.LedT0(color, 2.0));
            _out.WriteLine($"{color} at {tj} °C: {light:F3} of its light at 25 °C (datasheet chart {read:F2})");
            if (tj == 75) ValidationRecord.Row("isi.led-" + color, read * 100, light * 100, "%", 1, 1);
            Assert.InRange(light, read - 0.03, read + 0.03);   // the chart reads to a couple of per cent
        }

        [Theory]
        [InlineData(2.0, -1.8e-3)]
        [InlineData(3.2, -2.0e-3)]
        public void AnLedsForwardVoltageDriftsAsItsDatasheetSays(double vf, double tempco)
        {
            double At(double ambient)
            {
                var c = new AnalogCircuit();
                int a = c.Node("a");
                c.Add(new CurrentSource("I1", a, AnalogCircuit.Ground, new DcWaveform(0.02)));
                c.Add(new Led("D1", a, AnalogCircuit.Ground, vf, 0.02));
                var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-3, AmbientTempC = ambient });
                sim.Initialize(InitialState.OperatingPoint);
                sim.Step(5);   // its junction settles at its own heating above the ambient
                return sim.NodeVoltage("a");
            }

            double cold = At(25), hot = At(75), slope = (hot - cold) / 50;
            _out.WriteLine($"Vf {vf} V LED at 20 mA: {cold:F4} V at 25 °C, {hot:F4} V at 75 °C: {slope * 1000:F2} mV/K (datasheet {tempco * 1000:F1})");
            ValidationRecord.Row(vf < 2.6 ? "isi.led-vf-alingap" : "isi.led-vf-ingan", tempco * 1000, slope * 1000, "mV/K", 2, 1);
            Assert.InRange(slope, tempco * 1.15, tempco * 0.85);
        }

        [Fact]
        public void CapacitorsStayWithinTheirClassesAndAnElectrolyticsEsrWithinItsRatios()
        {
            for (double t = -55; t <= 125; t += 5)
                Assert.InRange(TemperatureEffects.CapacitanceFactor("X7R", t), 0.85, 1.15);
            for (double t = -55; t <= 85; t += 5)
                Assert.InRange(TemperatureEffects.CapacitanceFactor("X5R", t), 0.85, 1.15);
            for (double t = -30; t <= 85; t += 5)
                Assert.InRange(TemperatureEffects.CapacitanceFactor("Y5V", t), 0.18, 1.22);
            Assert.Equal(1.0, TemperatureEffects.CapacitanceFactor("C0G", -40), 9);
            double z25 = TemperatureEffects.EsrFactor("electrolytic", -25) / TemperatureEffects.EsrFactor("electrolytic", 20);
            double z40 = TemperatureEffects.EsrFactor("electrolytic", -40) / TemperatureEffects.EsrFactor("electrolytic", 20);
            _out.WriteLine($"X7R at −55/125 °C: {TemperatureEffects.CapacitanceFactor("X7R", -55):F3}/{TemperatureEffects.CapacitanceFactor("X7R", 125):F3}; electrolytic Z(−25)/Z(20) {z25:F2}, Z(−40)/Z(20) {z40:F2}");
            Assert.True(z25 <= 4 && z40 <= 8, "within the usual low-temperature ratios");
            // in a circuit: a 100 µF electrolytic's RC at −40 °C is its value's there
            var c = new AnalogCircuit();
            int top = c.Node("top"), mid = c.Node("mid");
            c.Add(new VoltageSource("V1", top, AnalogCircuit.Ground, new DcWaveform(1)));
            c.Add(new Resistor("R1", top, mid, 1000));
            var cap = c.Add(new Capacitor("C1", mid, AnalogCircuit.Ground, 100e-6) { Dielectric = "electrolytic", BodyTempC = -40 });
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-4 });
            sim.Initialize();
            sim.Step(0.1);
            double tau = 0.1 / -Math.Log(1 - sim.NodeVoltage("mid"));
            _out.WriteLine($"RC at −40 °C: {tau * 1000:F2} ms (its value there {cap.EffectiveCapacitance * 1e6:F1} µF: {cap.EffectiveCapacitance * 1000 * 1000:F2} ms)");
            ValidationRecord.Row("isi.electrolytic-cold", cap.EffectiveCapacitance * 1000 * 1000, tau * 1000, "ms", 2, 2);
            Assert.InRange(tau, 0.98 * cap.EffectiveCapacitance * 1000, 1.02 * cap.EffectiveCapacitance * 1000);
        }

        [Fact]
        public void ClocksDriftWithinTheirSourcesStability()
        {
            for (double t = -20; t <= 80; t += 5)
                Assert.InRange(TemperatureEffects.ClockError(ClockSource.CeramicResonator, t), -0.002, 0.002);   // Murata CSTCE: ±0.2 %
            double worst = 0;
            for (double t = -20; t <= 70; t += 1) worst = Math.Max(worst, Math.Abs(TemperatureEffects.ClockError(ClockSource.AtCutCrystal, t)));
            Assert.True(worst <= 10e-6, $"an AT-cut crystal within ±10 ppm: {worst * 1e6:F1}");
            // a 32.768 kHz tuning fork at −10 and +60 °C: −0.034 ppm/K²·35² = −41.7 ppm, 3.6 s a day slow
            double day = TemperatureEffects.ClockError(ClockSource.TuningFork, -10) * 86400;
            _out.WriteLine($"tuning fork at −10 °C: {day:F2} s a day; AT-cut worst {worst * 1e6:F1} ppm; resonator at 80 °C {TemperatureEffects.ClockError(ClockSource.CeramicResonator, 80) * 100:F3} %");
            ValidationRecord.Row("isi.tuning-fork", -0.034e-6 * 35 * 35 * 86400, day, "s/gün", 2, 1, "s/day");
            Assert.InRange(day, -3.61, -3.59);
            Assert.Equal(day, TemperatureEffects.ClockError(ClockSource.TuningFork, 60) * 86400, 9);
        }

        [Fact]
        public void ALiquidCrystalDisplayAnswersSlowerInTheCold()
        {
            double zero = TemperatureEffects.LcdResponseFactor(0), cold = TemperatureEffects.LcdResponseFactor(-20);
            _out.WriteLine($"LCD response at 0 °C ×{zero:F1}, at −20 °C ×{cold:F1}");
            Assert.InRange(zero, 3, 6);
            Assert.InRange(cold, 10, 25);
            Assert.Equal(1.0, TemperatureEffects.LcdResponseFactor(25), 9);
        }
    }
}
