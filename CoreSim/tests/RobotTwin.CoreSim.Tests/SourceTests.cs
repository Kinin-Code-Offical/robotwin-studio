using System;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [fir-sivi] [fir-isi] What comes into a world from outside it: a liquid that keeps flowing (a tap, a hose, a leak) and a
    /// body's own heater or thermostat. Each gives what it is set to, and the energy books close with it.
    /// </summary>
    public class SourceTests
    {
        private readonly ITestOutputHelper _out;

        public SourceTests(ITestOutputHelper output) => _out = output;

        private static WorldPhysics Build(WorldDocument w) =>
            WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);

        private static (WorldDocument World, WorldObject Tap) Tap(double litresPerMinute, double max)
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 25;
            var tray = w.AddBody("box", 0.2, 0.2, 0.01, new WorldPose { Z = 0 }, "PLA");
            tray.IsStatic = true;
            var tap = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { Z = 0.12 }, "PLA");
            tap.Parameters["liquid"] = "water";
            tap.Parameters["liquid.spacing"] = "0.004";
            tap.Parameters["liquid.flow"] = litresPerMinute.ToString(System.Globalization.CultureInfo.InvariantCulture);
            tap.Parameters["liquid.flow.dir"] = "-z";
            tap.Parameters["liquid.empty"] = "true";
            tap.Parameters["temperature"] = "60";
            if (max > 0) tap.Parameters["liquid.flow.max"] = max.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return (w, tap);
        }

        [Fact]
        public void ATapPoursWhatItIsSetToAndTheBooksClose()
        {
            var (w, tap) = Tap(1.0, 0);
            var p = Build(w);
            var water = p.Liquids.Single();
            Assert.Equal(0, water.Body.Count);   // it starts empty: only what flows
            p.Energy.Reset();
            p.EnergyBalance();
            for (int i = 0; i < 3000; i++) p.Advance(1e-3, null);
            double emitted = p.LiquidSourceEmitted(tap.Id), expected = 1.0 / 1000 / 60 * 3;
            double layer = 25 * water.Body.Mass / water.Body.RestDensity;
            var heat = p.EnergyBalance().Single(x => x.Account == EnergyAccount.Thermal);
            var booked = p.Energy.Sites.Where(x => x.Site == "sıvı kaynağı" && x.To == EnergyAccount.Thermal).Sum(x => x.Joules);
            _out.WriteLine($"3 s at 1 L/min: {emitted * 1e6:F2} mL (the flow's {expected * 1e6:F2}; a layer {layer * 1e6:F2} mL), {water.Body.Count} particles, " +
                           $"{water.Body.TotalMass * 1000:F2} g at {water.Temperature:F2} °C; its warmth booked {booked:F2} J; heat books short {heat.Unaccounted:F4} J of {heat.In:F2} J in");
            Assert.InRange(emitted, expected - layer, expected + 1e-12);
            Assert.InRange(water.Body.TotalMass, 0.999 * emitted * 983.2, 1.001 * emitted * 983.2);   // its volume's mass at 60 °C water's density
            Assert.True(water.Temperature > 30 && water.Temperature < 60, "it came at 60 °C and gave its warmth to the tray and the air");
            Assert.True(Math.Abs(heat.Unaccounted) < 0.01 * heat.In, "the heat it brought is in the books");
            Assert.InRange(booked, 0.99 * 4181 * water.Body.TotalMass * 35, 1.01 * 4186 * water.Body.TotalMass * 35);
        }

        [Fact]
        public void ATapStopsAtItsMaximum()
        {
            var (w, tap) = Tap(2.0, 0.02);
            var p = Build(w);
            var water = p.Liquids.Single();
            for (int i = 0; i < 2000; i++) p.Advance(1e-3, null);
            double emitted = p.LiquidSourceEmitted(tap.Id), layer = 25 * water.Body.Mass / water.Body.RestDensity;
            _out.WriteLine($"2 s at 2 L/min with 20 mL at most: {emitted * 1e6:F2} mL");
            Assert.InRange(emitted, 20e-6 - layer / 2, 20e-6 + layer / 2);
        }

        private static (WorldPhysics P, WorldObject Block) Block(double watts, double hold)
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 25;
            var block = w.AddBody("box", 0.01, 0.01, 0.01, new WorldPose { Z = 0.5 }, "ÇELİK");
            block.IsStatic = true;
            block.MassKg = 7850 * 1e-6;
            if (watts != 0) block.Parameters["heat.w"] = watts.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!double.IsNaN(hold)) block.Parameters["heat.hold"] = hold.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return (Build(w), block);
        }

        [Fact]
        public void AHeaterPutsItsWattsIn()
        {
            var (p, block) = Block(1, double.NaN);
            p.Energy.Reset();
            p.EnergyBalance();
            for (int i = 0; i < 2000; i++) p.Advance(0.01, null);
            var heat = p.EnergyBalance().Single(x => x.Account == EnergyAccount.Thermal);
            double booked = p.Energy.Sites.Where(x => x.Site == "ısı kaynağı").Sum(x => x.To == EnergyAccount.Thermal ? x.Joules : -x.Joules);
            double t = p.TemperatureOf(block.Id);
            _out.WriteLine($"1 W for 20 s into 7.85 g of steel: {t:F2} °C, the source booked {booked:F3} J (20), it now puts in {p.HeatSourcePower(block.Id):F2} W; heat books short {heat.Unaccounted:F5} J");
            Assert.InRange(booked, 19.99, 20.01);
            Assert.InRange(t, 25 + 0.8 * 20 / (0.00785 * 520), 25 + 20 / (0.00785 * 440));   // most of its heat is in it, the air took a little
            Assert.True(Math.Abs(heat.Unaccounted) < 0.002 * heat.In, "what it put in is in the block or went to the air");
        }

        [Theory]
        [InlineData(50, 30)]    // a thermostat able to hold it
        [InlineData(50, 0.02)]  // too weak: it heats all it can and falls short
        [InlineData(10, 30)]    // below the room: it cools
        [InlineData(50, 0)]     // no limit given
        public void AThermostatHoldsItsSetting(double hold, double watts)
        {
            var (p, block) = Block(watts, hold);
            p.Energy.Reset();
            p.EnergyBalance();
            for (int i = 0; i < 3000; i++) p.Advance(0.01, null);
            var heat = p.EnergyBalance().Single(x => x.Account == EnergyAccount.Thermal);
            double t = p.TemperatureOf(block.Id), power = p.HeatSourcePower(block.Id);
            _out.WriteLine($"held at {hold} °C, at most {watts} W: {t:F3} °C after 30 s, putting in {power:F3} W; heat books short {heat.Unaccounted:F4} J of {heat.In + heat.Out:F2} J moved");
            Assert.True(Math.Abs(heat.Unaccounted) < 0.002 * (heat.In + heat.Out), "the books close");
            if (watts > 0 && watts < 0.1)
            {
                Assert.InRange(power, watts - 1e-9, watts + 1e-9);   // all it has
                Assert.True(t < hold - 5, "it falls short of its setting");
                return;
            }

            Assert.InRange(t, hold - 0.01, hold + 0.01);
            if (hold < 25) Assert.True(power < 0, "it takes heat out to hold the block under the room");
            else Assert.InRange(power, 0.005, watts > 0 ? watts : 100);   // what the block loses to the air at its setting
        }
    }
}
