using System;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [pil-yaslanma] A cell's ageing against its ratings and its laws: each chemistry at 80 % after its rated full cycles,
    /// a year on the shelf at 25 °C its rated loss (nearly twice it at 35 °C, held full more), the laws carried through
    /// changing steps exactly, its resistance half as much again at 80 %, and an aged pack giving a load 80 % of a new one's
    /// charge.
    /// </summary>
    public class BatteryAgeingTests
    {
        private readonly ITestOutputHelper _out;

        public BatteryAgeingTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(BatteryChemistry.LithiumIon, 500)]
        [InlineData(BatteryChemistry.LiFePO4, 2000)]
        [InlineData(BatteryChemistry.NiMH, 500)]
        [InlineData(BatteryChemistry.LeadAcid, 300)]
        public void EachChemistryIsAtEightyPerCentAfterItsRatedCycles(BatteryChemistry chemistry, double cycles)
        {
            var a = new BatteryAgeing(chemistry);
            a.Start(0, cycles);
            Assert.InRange(a.Health, 0.8 - 1e-12, 0.8 + 1e-12);
            Assert.InRange(a.ResistanceGrowth, 1.5 - 1e-12, 1.5 + 1e-12);
            var half = new BatteryAgeing(chemistry);
            half.Start(0, cycles / 4);
            bool root = BatteryAgeing.Ratings(chemistry).Root;
            // a quarter of the cycles: (√(N/4 + N0) − √N0)/(√(N + N0) − √N0) of the wear for a √N law counted from its
            // formation (lithium), a quarter for a linear one
            double n0 = BatteryAgeing.FormationCycles;
            double share = root ? (Math.Sqrt(cycles / 4 + n0) - Math.Sqrt(n0)) / (Math.Sqrt(cycles + n0) - Math.Sqrt(n0)) : 0.25;
            Assert.InRange(1 - half.Health, 0.2 * share - 1e-12, 0.2 * share + 1e-12);
            // half-deep cycles wear √½ as much each
            var shallow = new BatteryAgeing(chemistry);
            shallow.Start(0, cycles, depth: 0.5);
            Assert.InRange(1 - shallow.Health, 0.2 * Math.Sqrt(0.5) * (1 - 1e-12), 0.2 * Math.Sqrt(0.5) * (1 + 1e-12));
        }

        [Fact]
        public void AYearOnTheShelfIsItsRatedLossFasterWarmAndFull()
        {
            var a = new BatteryAgeing(BatteryChemistry.LithiumIon);
            a.Start(365, 0);
            var warm = new BatteryAgeing(BatteryChemistry.LithiumIon);
            warm.Start(365, 0, tempC: 35);
            var full = new BatteryAgeing(BatteryChemistry.LithiumIon);
            full.Start(365, 0, soc: 1);
            _out.WriteLine($"a year at 25 °C half full: {(1 - a.Health) * 100:F2} %; at 35 °C {(1 - warm.Health) * 100:F2} %; at 25 °C full {(1 - full.Health) * 100:F2} %");
            Assert.InRange(1 - a.Health, 0.025 - 1e-12, 0.025 + 1e-12);
            Assert.InRange((1 - warm.Health) / (1 - a.Health), 1.8, 2.1);   // about twice per 10 K
            Assert.InRange((1 - full.Health) / (1 - a.Health), 1.74, 1.76);   // held full: 1 + 1.5·0.5
            // t^0.75: four years lose 4^0.75 ≈ 2.83 times one
            var four = new BatteryAgeing(BatteryChemistry.LithiumIon);
            four.Start(4 * 365, 0);
            Assert.InRange((1 - four.Health) / (1 - a.Health), Math.Pow(4, 0.75) - 1e-9, Math.Pow(4, 0.75) + 1e-9);
        }

        /// <summary>Lived in a thousand small steps under the same conditions it ages as in one: the laws are carried by their equivalent time.</summary>
        [Fact]
        public void TheLawsAreCarriedThroughSmallSteps()
        {
            var once = new BatteryAgeing(BatteryChemistry.LiFePO4);
            once.Advance(200, 30, 0.7, 300, 0.8);
            var steps = new BatteryAgeing(BatteryChemistry.LiFePO4);
            for (int i = 0; i < 1000; i++) steps.Advance(0.2, 30, 0.7, 0.3, 0.8);
            Assert.InRange(steps.CalendarFade, once.CalendarFade * (1 - 1e-9), once.CalendarFade * (1 + 1e-9));
            Assert.InRange(steps.CycleFade, once.CycleFade * (1 - 1e-9), once.CycleFade * (1 + 1e-9));
        }

        /// <summary>A 0.01 Ah lithium cell into 10 Ω until it is flat: aged 500 full cycles it gives 80 % of the charge a new one gives, at a lower voltage.</summary>
        [Fact]
        public void AnAgedPackGivesALoadLessChargeAtALowerVoltage()
        {
            (double Ah, double Volts) Drain(double cycles)
            {
                var c = new AnalogCircuit();
                int p = c.Node("p");
                var bat = c.Add(new Battery("B1", p, 0, BatteryChemistry.LithiumIon, 1, capacityAh: 0.01));
                bat.Ageing.Start(0, cycles);
                c.Add(new Resistor("RL", p, 0, 10));
                var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 0.5 });
                sim.Initialize();
                double ah = 0, first = double.NaN;
                for (int i = 0; i < 400_000 && bat.StateOfCharge > 0; i++)
                {
                    sim.Step(0.5);
                    if (double.IsNaN(first)) first = bat.Voltage;
                    ah += Math.Max(0, bat.Current) * 0.5 / 3600;
                }

                return (ah, first);
            }

            var fresh = Drain(0);
            var aged = Drain(500);
            _out.WriteLine($"new: {fresh.Ah * 1000:F3} mAh at {fresh.Volts:F4} V first; 500 cycles: {aged.Ah * 1000:F3} mAh at {aged.Volts:F4} V");
            Assert.InRange(aged.Ah / fresh.Ah, 0.79, 0.81);
            Assert.True(aged.Volts < fresh.Volts, "its grown resistance drops more under the load");
        }
    }
}
