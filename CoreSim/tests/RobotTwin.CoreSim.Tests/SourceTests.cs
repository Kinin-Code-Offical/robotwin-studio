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

        /// <summary>
        /// [h-sivi-kaynak] A small source with a limit gives its limit, whatever its particles' size: the last layer is given
        /// partly (whole layers only gave 6 mL as 5.6 at 2 mm and 6.4 at 4 mm, and from a wide face as 4).
        /// </summary>
        [Theory]
        [InlineData(0.002)]
        [InlineData(0.003)]
        [InlineData(0.004)]
        public void ASmallSourceGivesItsLimit(double spacing)
        {
            var (w, tap) = Tap(0.2, 0.006);
            tap.Parameters["liquid.spacing"] = spacing.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var p = Build(w);
            var water = p.Liquids.Single();
            double cell = water.Body.Mass / water.Body.RestDensity;
            for (int i = 0; i < 2500; i++) p.Advance(1e-3, null);
            double emitted = p.LiquidSourceEmitted(tap.Id);
            _out.WriteLine($"{spacing * 1000:F0} mm: {emitted * 1e6:F3} mL of 6 mL (a particle {cell * 1e6:F4} mL), {water.Body.Count} particles, {water.Body.TotalMass * 1000:F3} g");
            ValidationRecord.Row("liquid.source-" + (spacing * 1000).ToString("F0", System.Globalization.CultureInfo.InvariantCulture), 6, emitted * 1e6, "mL", 3, 2);
            Assert.InRange(emitted, 6e-6 - cell / 2, 6e-6 + cell / 2);
            Assert.InRange(water.Body.TotalMass, 0.999 * emitted * 983.2, 1.001 * emitted * 983.2);   // its volume's mass at 60 °C
        }

        /// <summary>
        /// [h-sivi-kaynak] A source's flow as measured over its window (ten of its layers) is its set flow while it pours, and
        /// nothing a window after it stopped at its limit.
        /// </summary>
        [Fact]
        public void ASourcesMeasuredFlowIsItsSetFlow()
        {
            var (w, tap) = Tap(1.0, 0.03);
            var p = Build(w);
            (double Measured, double Set, double Emitted, double Max, double Window)? pouring = null;
            for (int i = 0; i < 3500; i++)
            {
                p.Advance(1e-3, null);
                if (i == 1499) pouring = p.LiquidSourceFlow(tap.Id);
            }

            var f = pouring!.Value;
            var done = p.LiquidSourceFlow(tap.Id)!.Value;
            _out.WriteLine($"at 1.5 s {f.Measured * 6e4:F4} L/min over {f.Window:F2} s (set {f.Set * 6e4:F2}); at 3.5 s {done.Measured * 6e4:F4} L/min, {done.Emitted * 1e6:F2} mL of 30");
            ValidationRecord.Row("liquid.source-flow", 1.0, f.Measured * 6e4, "L/min", 4, 2);
            Assert.InRange(f.Measured, 0.9 * f.Set, 1.1 * f.Set);   // within a layer of its window's ten
            Assert.Equal(0, done.Measured);
        }
    }
}
