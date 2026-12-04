using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [cold-cell] A cell's chemistry slows with its temperature (from the test session: an 18650 into 2 Ω gave 4.0967 V
    /// and 0.050 Ω at −10, 25 and 45 °C alike). Its resistances follow Arrhenius (a lithium-ion cell's DC resistance
    /// roughly doubles at 0 °C and triples to quadruples at −10 °C), the charge it can deliver shrinks in the cold, and its
    /// own heating feeds back: a cold pack sags, warms under load and recovers.
    /// </summary>
    public class ColdCellTests
    {
        private readonly ITestOutputHelper _out;

        public ColdCellTests(ITestOutputHelper output) => _out = output;

        private static (Battery Cell, AnalogSimulator Sim) Cell(double roomC, double loadOhm, double soc = 1.0)
        {
            var c = new AnalogCircuit();
            int p = c.Node("p");
            var bat = c.Add(new Battery("B1", p, 0, BatteryChemistry.LithiumIon, 1, capacityAh: 3.0) { InitialStateOfCharge = soc });
            c.Add(new Resistor("RL", p, 0, loadOhm));
            var sim = new AnalogSimulator(c, new AnalogOptions { AmbientTempC = roomC, MaxStep = 1e-2 });
            sim.Initialize();
            return (bat, sim);
        }

        [Fact]
        public void AColdCellsResistanceRisesAsArrheniusSays()
        {
            double R(double room)
            {
                var (cell, sim) = Cell(room, 2.0);
                sim.Step(0.1);
                _out.WriteLine($"{room,4} °C: cell {cell.Thermal.TemperatureC:F2} °C, R_int {cell.SeriesResistance * 1000:F1} mΩ, {cell.Voltage:F4} V into 2 Ω");
                return cell.SeriesResistance;
            }

            double cold = R(-10), zero = R(0), room = R(25), warm = R(45);
            Assert.InRange(zero / room, 1.8, 2.6);   // ×2 at 0 °C
            Assert.InRange(cold / room, 3.0, 4.0);   // ×3–4 at −10 °C
            ValidationRecord.Cells("heat.cell-resistance", ValidationRecord.Cell.Of("~2; 3–4; 0,6–0,8", "~2; 3–4; 0.6–0.8"),   // [d21-1b]
                ValidationRecord.Text("{0}; {1}; {2}", "{0}; {1}; {2}", ValidationRecord.Num(zero / room, "0.00"), ValidationRecord.Num(cold / room, "0.00"), ValidationRecord.Num(warm / room, "0.00")),
                ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));
            Assert.InRange(warm / room, 0.55, 0.8);
        }

        [Fact]
        public void AColdPackSagsThenWarmsUnderLoadAndRecovers()
        {
            var (cell, sim) = Cell(-10, 0.5);   // about 7 A from a 3 Ah cell in a −10 °C room
            sim.Step(0.1);
            double r0 = cell.SeriesResistance, v0 = cell.Voltage, t0 = cell.Thermal.TemperatureC;
            sim.Step(300);
            double r1 = cell.SeriesResistance, t1 = cell.Thermal.TemperatureC;
            _out.WriteLine($"cold start: {t0:F1} °C, {r0 * 1000:F1} mΩ, {v0:F3} V; after 5 min under 7 A: {t1:F1} °C, {r1 * 1000:F1} mΩ, {cell.Voltage:F3} V (SOC {cell.StateOfCharge:P0})");
            Assert.True(t1 > t0 + 5, "its own I²R warms it");
            ValidationRecord.Cells("heat.cell-warms", ValidationRecord.Cell.Of("ısınır; düşer", "warms; falls"),   // [d21-1b]
                ValidationRecord.Text("{0} K; {1}", "{0} K; {1}", ValidationRecord.Num(t1 - t0, "+0.0"), ValidationRecord.Num(r1 / r0, "0.00")), ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));
            Assert.True(r1 < 0.8 * r0, "its resistance falls as it warms");
        }

        [Fact]
        public void ColdHoldsBackTheLastOfTheChargeAndWarmthGivesItBack()
        {
            // 15 % left: at 25 °C it delivers; at −10 °C it can deliver 82 % of its charge, so the last 18 % is held back
            var (warm, warmSim) = Cell(25, 10, soc: 0.15);
            warmSim.Step(1);
            var (cold, coldSim) = Cell(-10, 10, soc: 0.15);
            coldSim.Step(1);
            _out.WriteLine($"15 % left into 10 Ω: at 25 °C {warm.Voltage:F3} V, at −10 °C {cold.Voltage:F3} V (it can deliver {cold.AvailableFraction:P0} of its charge there)");
            Assert.True(warm.Voltage > 3.4);
            double held = cold.Voltage;   // [d21-1b]
            Assert.True(cold.Voltage < 0.1, "the cold cell cannot deliver what is left");
            Assert.Equal(0.15, cold.StateOfCharge, 3);   // the charge is still in it

            cold.Thermal.Set(25);   // warmed (in a world, by its heat network)
            coldSim.Step(1);
            _out.WriteLine($"warmed to 25 °C: {cold.Voltage:F3} V");
            ValidationRecord.Cells("heat.cell-cutoff", ValidationRecord.Cell.Of("verir; keser; verir", "delivers; cuts; delivers"),   // [d21-1b]
                ValidationRecord.Text("{0} V; {1} V; {2} V", "{0} V; {1} V; {2} V", ValidationRecord.Num(warm.Voltage, "0.000"), ValidationRecord.Num(held, "0.000"), ValidationRecord.Num(cold.Voltage, "0.000")),
                ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));
            Assert.True(cold.Voltage > 3.4, "warmed, it gives its charge back");
        }
    }
}
