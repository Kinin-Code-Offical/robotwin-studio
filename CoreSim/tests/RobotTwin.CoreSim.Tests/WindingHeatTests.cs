using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [role-bobini] [sargi-bakir] [yanan-bobin] A relay's coil and an inductor's winding warm, their copper's resistance rises, and
    /// they give way: a 5 V relay stood 24 V for two minutes without a word.
    /// </summary>
    public class WindingHeatTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public WindingHeatTests(ITestOutputHelper output) => _out = output;

        private static (AnalogSimulator Sim, CompiledCircuit Compiled, Relay Relay, Schematic Sheet) On(double volts, double ambientC = 25, string preset = "relay-srd-05")
        {
            var sheet = SpiceExportTests.Circuit("t", ("dc-source", FormattableString.Invariant($"voltage={volts};rs=0.01"), "P GND"), (preset, "", "P GND - - -"), ("gnd", "", "GND"));
            var compiled = CircuitCompiler.Compile(sheet, SpiceExportTests.Library, new CompileOptions { AmbientC = ambientC });
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { AmbientTempC = ambientC, MaxStep = 0.5, QuietMaxStep = 0.5, EnableDamage = true });
            sim.Initialize();
            return (sim, compiled, compiled.Circuit.Devices.OfType<Relay>().Single(), sheet);
        }

        /// <summary>
        /// Panasonic's JS, a relay of the same size and coil power, measured inside the coil at 26 °C with 5 A in its contacts: 29 K at the rated
        /// voltage and 48 K at half as much again, 2.4 K of either from the contacts (10 A give 7.3 K more).
        /// </summary>
        [Theory]
        [InlineData(1.0, 26.6)]
        [InlineData(1.5, 45.6)]
        public void ACoilWarmsAsItsMakersMeasured(double times, double kelvin)
        {
            foreach (var (preset, rated) in new[] { ("relay-srd-05", 5.0), ("relay-srd-12", 12.0), ("relay-srd-03", 3.0) })
            {
                var (sim, _, relay, _) = On(times * rated, 26, preset);
                sim.Step(1500);
                double rise = relay.Thermal!.TemperatureC - 26, cold = times * rated / relay.CoilResistance;
                _out.WriteLine($"{preset} at {100 * times:0} %: {rise:0.0} K (measured {kelvin} K), {1000 * relay.CoilCurrent:0.0} mA instead of {1000 * cold:0.0}");
                Assert.InRange(rise, 0.88 * kelvin, 1.12 * kelvin);
                Assert.Equal(cold / (1 + 3.93e-3 * (rise + 1)), relay.CoilCurrent, 2e-3 * cold);
            }
        }

        /// <summary>Its pull-in voltage rises with its copper: the same maker's curve says 22 % from 20 °C to 80 °C.</summary>
        [Fact]
        public void AHotRelayPullsInLater()
        {
            double PullsAt(double ambient, double warmed)
            {
                double from = 2, to = 8;
                for (int k = 0; k < 14; k++)
                {
                    double at = 0.5 * (from + to);
                    var (sim, _, relay, _) = On(at, ambient);
                    if (warmed > 0) relay.Thermal!.Set(warmed);
                    sim.Step(0.1);
                    if (relay.Energized) to = at;
                    else from = at;
                }

                return to;
            }

            double cold = PullsAt(20, 0), hot = PullsAt(80, 0), worked = PullsAt(25, 50);
            _out.WriteLine($"pulls in at {cold:0.00} V at 20 °C, {hot:0.00} V at 80 °C (+{100 * (hot / cold - 1):0} %), {worked:0.00} V with its coil at 50 °C");
            Assert.InRange(hot / cold, 1.20, 1.26);
            Assert.InRange(worked / cold, 1.10, 1.13);
        }

        /// <summary>Songle lets 130 % of the rated voltage stand on its coil: under it nothing is said, over it fault finding tells.</summary>
        [Theory]
        [InlineData("relay-srd-05", 5.0, false)]
        [InlineData("relay-srd-05", 6.4, false)]
        [InlineData("relay-srd-05", 7.5, true)]
        [InlineData("relay-srd-05", 12.0, true)]
        [InlineData("relay-srd-12", 12.0, false)]
        [InlineData("relay-srd-03", 5.0, true)]
        public void TooMuchOnItsCoilIsToldOf(string preset, double volts, bool told)
        {
            var (sim, compiled, relay, sheet) = On(volts, 25, preset);
            var stress = new StressTracker();
            for (int k = 0; k < 300; k++)
            {
                sim.Step(0.1);
                stress.Sample(compiled.Circuit, sim.Time);
            }

            var found = CircuitDiagnostics.Analyze(sheet, SpiceExportTests.Library, compiled, sim, stress);
            _out.WriteLine(string.Join("\n", found.Select(f => f.Code + " " + f.TitleEnglish + " | " + f.DetailEnglish + " | " + f.Suggestion)));
            Assert.Equal(told, found.Any(f => f.Code == "OVER_RATING" && f.Suggestion.Contains("sarılmış", StringComparison.Ordinal)));
            Assert.False(relay.IsFailed);
        }

        /// <summary>24 V on a 5 V coil: its enamel gives way within minutes, it lets go, and fault finding says why. A new one pulls in again.</summary>
        [Fact]
        public void ACoilOnFarTooMuchBurns()
        {
            var (sim, compiled, relay, sheet) = On(24);
            var stress = new StressTracker();
            double at = double.NaN;
            bool pulled = false;
            for (int k = 0; k < 3000 && double.IsNaN(at); k++)
            {
                sim.Step(0.1);
                stress.Sample(compiled.Circuit, sim.Time);
                pulled |= relay.Energized;
                foreach (var e in sim.DrainEvents())
                    if (e.Code == EventCodes.RelayCoilBurnt) (at, _) = (e.Time, Say(e.Message + " | " + e.English));
            }

            Assert.True(pulled);
            Assert.InRange(at, 20, 200);
            sim.Step(0.1);
            Assert.True(relay.IsFailed);
            Assert.False(relay.Energized);
            var why = CircuitDiagnostics.Analyze(sheet, SpiceExportTests.Library, compiled, sim, stress).Single(f => f.Code == "FAILED");
            _out.WriteLine($"{at:0} s: {why.TitleEnglish} | {why.DetailEnglish} | {why.Suggestion}");
            Assert.Contains("wound for 5 V", why.DetailEnglish);
            relay.Repair();
            sim.Step(0.05);
            Assert.False(relay.IsFailed);
            Assert.True(relay.Energized);
            Assert.InRange(relay.Thermal!.TemperatureC, 24, 35);
        }

        /// <summary>12 V on it: past what it may have, hot, but its enamel holds.</summary>
        [Fact]
        public void TwelveVoltsLeaveItHotButWhole()
        {
            var (sim, _, relay, _) = On(12);
            sim.Step(1800);
            _out.WriteLine($"{relay.Thermal!.TemperatureC:0} °C");
            Assert.False(relay.IsFailed);
            Assert.InRange(relay.Thermal.TemperatureC, 110, 150);
        }

        /// <summary>
        /// An inductor on a voltage settles where the heat of its hot copper balances what it gives off: R grows by 0.393 % a kelvin, solved
        /// here by itself. The current falls with it.
        /// </summary>
        [Fact]
        public void AnInductorsCopperGrowsWithItsHeat()
        {
            var c = new AnalogCircuit();
            int p = c.Node("p");
            c.Add(new VoltageSource("V1", p, 0, 0.5));
            var coil = c.Add(new Inductor("L1", p, 0, 100e-6) { SeriesResistance = 0.28, RatedCurrent = 1.1, ThermalResistance = 102 });
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 0.5, QuietMaxStep = 0.5 });
            sim.Initialize();
            sim.Step(1);
            double first = coil.Current;
            sim.Step(2000);
            double t = 0;
            for (int k = 0; k < 200; k++) t = 102 * 0.5 * 0.5 / (0.28 * (1 + 3.93e-3 * t));
            _out.WriteLine($"{first:0.000} A at first, {coil.Current:0.000} A at {coil.Thermal!.TemperatureC:0.0} °C; by hand {0.5 / (0.28 * (1 + 3.93e-3 * t)):0.000} A at {25 + t:0.0} °C");
            Assert.Equal(25 + t, coil.Thermal.TemperatureC, 0.3);
            Assert.Equal(0.5 / (0.28 * (1 + 3.93e-3 * t)), coil.Current, 1e-3);
            Assert.InRange(first, 1.77, 1.79);
        }

        /// <summary>What burns warms its surroundings with no more than the circuit gave it: the step it gave way in it told 1.7·10¹⁴ W.</summary>
        [Fact]
        public void ABurningInductorGivesOffWhatItTook()
        {
            var c = new AnalogCircuit();
            int p = c.Node("p");
            c.Add(new VoltageSource("V1", p, 0, 5.0) { SeriesResistance = 0.1 });
            var coil = c.Add(new Inductor("L1", p, 0, 100e-6) { SeriesResistance = 0.28, RatedCurrent = 1.1, ThermalResistance = 102 });
            var sim = new AnalogSimulator(c, new AnalogOptions { EnableDamage = true });
            sim.Initialize();
            double most = 0;
            for (int k = 0; k < 6000 && !coil.IsFailed; k++)
            {
                sim.Step(1e-2);
                most = Math.Max(most, coil.HeatNow);
            }

            Assert.True(coil.IsFailed);
            sim.Step(1e-2);
            most = Math.Max(most, coil.HeatNow);
            _out.WriteLine($"burnt after {sim.Time:0.0} s, at most {most:0.0} W");
            Assert.InRange(most, 40, 5.0 * 5.0 / 0.38);
        }

        /// <summary>The same in a world: its body is as hot as its winding was, not a star.</summary>
        [Fact]
        public void InAWorldItsBodyStaysOnEarth()
        {
            var w = new WorldDocument();
            var cell = w.AddComponent(Lib, "bat-18650", new WorldPose { X = 0, Y = 0, Z = 0.02 });
            var coil = w.AddComponent(Lib, "ind-100u", new WorldPose { X = 0.12, Y = 0, Z = 0.02 });
            foreach (var o in new[] { cell, coil }) o.IsStatic = true;
            w.Connect(new CableEnd { ObjectId = cell.Id, Pin = "+" }, new CableEnd { ObjectId = coil.Id, Pin = "A" });
            w.Connect(new CableEnd { ObjectId = cell.Id, Pin = "-" }, new CableEnd { ObjectId = coil.Id, Pin = "B" });
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            double most = 0;
            bool burnt = false;
            for (int k = 0; k < 400 && !(burnt && k % 10 == 0); k++)
            {
                for (int m = 0; m < 10; m++) r.Step(0.01);
                most = Math.Max(most, r.Physics!.TemperatureOf(coil.Id));
                burnt |= r.DrainEvents().Any(e => e.Code == EventCodes.InductorBurnt);
            }

            _out.WriteLine($"burnt {burnt} at {r.Time:0.0} s, its body at most {most:0} °C");
            Assert.True(burnt);
            Assert.InRange(most, 30, 260);
        }

        /// <summary>
        /// The same relay standing in a world warms as it does on the bench, and gives off what it takes: what of its heat its body and its
        /// surroundings carry is the world's, the rest is its coil's.
        /// </summary>
        [Fact]
        public void ARelayInAWorldWarmsAsOnTheBench()
        {
            var w = new WorldDocument();
            var psu = w.AddComponent(Lib, "psu-5v", new WorldPose { X = 0, Y = 0, Z = 0.05 });
            var relay = w.AddComponent(Lib, "relay-srd-05", new WorldPose { X = 0.25, Y = 0, Z = 0.02 });
            foreach (var o in new[] { psu, relay }) o.IsStatic = true;
            w.Connect(new CableEnd { ObjectId = psu.Id, Pin = "+" }, new CableEnd { ObjectId = relay.Id, Pin = "COIL1" });
            w.Connect(new CableEnd { ObjectId = psu.Id, Pin = "-" }, new CableEnd { ObjectId = relay.Id, Pin = "COIL2" });
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var coil = r.Compiled!.Circuit.Devices.OfType<Relay>().Single();
            for (int k = 0; k < 9000; k++) r.Step(0.02);
            var (sim, _, bench, _) = On(5, r.Simulator!.Options.AmbientTempC);
            sim.Step(180);
            double room = r.Simulator.Options.AmbientTempC, rise = coil.Thermal!.TemperatureC - room, asBench = bench.Thermal!.TemperatureC - room;
            _out.WriteLine($"after three minutes in a room of {room} °C: coil +{rise:0.0} K in the world, +{asBench:0.0} K on the bench; its body {r.Physics!.TemperatureOf(relay.Id):0.0} °C");
            Assert.True(coil.Energized);
            Assert.InRange(rise, 0.8 * asBench, 1.2 * asBench);
        }

        private int Say(string line)
        {
            _out.WriteLine(line);
            return 0;
        }
    }
}
