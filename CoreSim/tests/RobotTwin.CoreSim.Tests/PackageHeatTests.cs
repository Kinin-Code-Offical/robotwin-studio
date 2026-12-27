using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [paket-isi] A part warms as fast as its package lets it: against the transient thermal impedance its data sheet draws, on a
    /// bench as in a world.
    /// </summary>
    public class PackageHeatTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;

        private static List<string> Pins(string preset) => Lib.Get(Lib.FindPreset(preset)!.PartId)!.Pins.Select(p => p.Name).ToList();

        /// <summary>The temperature model of the part's hottest device, laid as the compiler lays it.</summary>
        private static ThermalState HeatOf(string preset)
        {
            var sch = SpiceExportTests.Circuit("x", (preset, "", string.Join(" ", Pins(preset).Select((_, i) => i == 0 ? "P" : "GND"))), ("psu-5v", "voltage=0", "P GND"));
            var compiled = CircuitCompiler.Compile(sch, Lib);
            new AnalogSimulator(compiled.Circuit, new AnalogOptions()).Initialize();
            return compiled.DevicesOf(sch.Parts[0].RefDes).Select(ThermalState.Of).OfType<ThermalState>().OrderByDescending(t => t.InnerResistance).First();
        }

        public static TheoryData<string, double, double, double> Sheets()
        {
            var rows = new TheoryData<string, double, double, double>();
            void Sheet(string preset, double within, params double[] curve)
            {
                for (int i = 0; i < curve.Length; i += 2) rows.Add(preset, curve[i], curve[i + 1], within);
            }

            // Vishay 1N4001–1N4007, fig. 7
            Sheet("1n4007", 0.05, 0.01, 1.0, 0.1, 4.7, 1, 20, 2, 27, 5, 36.5);
            // Vishay BZX55, fig. 9 (leads of 4 mm)
            Sheet("bzx55c5v1", 0.12, 1e-4, 8.5, 1e-3, 30, 3e-3, 50, 0.01, 63, 0.1, 83, 1, 130, 3, 185);
            // onsemi 2N7000, fig. 16
            Sheet("2n7000", 0.05, 1e-4, 3.9, 1e-3, 11.25, 0.01, 26.6, 0.1, 47, 1, 87.5, 10, 175, 60, 291, 100, 312);
            // International Rectifier IRFZ44N, fig. 11: over its tab, which has not warmed yet
            Sheet("irfz44n", 0.05, 1e-4, 0.13, 1e-3, 0.5, 0.01, 1.3, 0.1, 1.55);
            // onsemi TIP31, fig. 4, the same way
            Sheet("tip31c", 0.12, 1e-4, 0.097, 1e-3, 0.31, 0.01, 0.97, 0.1, 2.2);
            return rows;
        }

        /// <summary>A watt for so long raises the junction as far as the sheet says.</summary>
        [Theory]
        [MemberData(nameof(Sheets))]
        public void AJunctionWarmsAsItsSheetDraws(string preset, double seconds, double kelvin, double within)
        {
            var heat = HeatOf(preset);
            heat.Reset(0);
            for (int i = 0; i < 1000; i++) heat.Advance(1, seconds / 1000, 0);
            Assert.InRange(heat.TemperatureC, kelvin * (1 - within), kelvin * (1 + within));
        }

        /// <summary>Its poles are solved, not stepped: a second taken at once is as warm as a thousand milliseconds.</summary>
        [Theory]
        [InlineData("1n4007")]
        [InlineData("bzx55c5v1")]
        [InlineData("ao3400")]
        [InlineData("tip31c")]
        [InlineData("led5-red")]
        [InlineData("res-100")]
        public void OneLongStepIsManyShortOnes(string preset)
        {
            var (once, often) = (HeatOf(preset), HeatOf(preset));
            once.Advance(0.3, 1, 25);
            for (int i = 0; i < 100000; i++) often.Advance(0.3, 1e-5, 25);
            Assert.True(once.TemperatureC > 25.5);
            Assert.Equal(once.TemperatureC, often.TemperatureC, 1e-5);
        }

        /// <summary>Heat that comes at once warms it as much as the same heat over a step too short to lose any.</summary>
        [Theory]
        [InlineData("1n4007")]
        [InlineData("2n7000")]
        [InlineData("res-100")]
        public void ABurstIsAShortStep(string preset)
        {
            var (burst, step) = (HeatOf(preset), HeatOf(preset));
            burst.Take(1e-4);
            step.Advance(1e-4 / 1e-9, 1e-9, 25);
            Assert.True(burst.TemperatureC > 25);
            Assert.Equal(step.TemperatureC - 25, burst.TemperatureC - 25, 1e-4 * (burst.TemperatureC - 25));
        }

        /// <summary>However long it runs, it ends at its sheet's whole resistance, as before.</summary>
        [Theory]
        [InlineData("1n4007", 80.0)]
        [InlineData("2n7000", 312.0)]
        [InlineData("lm7805", 65.0)]
        [InlineData("tip31c", 62.5)]
        [InlineData("bat54", 500.0)]
        [InlineData("bzx55c5v1", 300.0)]
        [InlineData("1n4733a", 110.0)]
        public void InTheEndItIsAsWarmAsItsSheetSays(string preset, double kelvinPerWatt)
        {
            var heat = HeatOf(preset);
            heat.Reset(25);
            heat.Advance(0.1, 1e5, 25);
            Assert.Equal(25 + 0.1 * kelvinPerWatt, heat.TemperatureC, 0.01);
            Assert.InRange(heat.InnerResistance, 0.01, 0.9 * kelvinPerWatt + 1e-9);
            Assert.Equal(kelvinPerWatt, heat.InnerResistance + heat.OuterResistance, 1e-9);
        }

        private static CircuitRunner Bench(string preset, string set, double volts, string plus, string minus)
        {
            var sch = SpiceExportTests.Circuit("x", (preset, set, string.Join(" ", Pins(preset).Select(n => n == plus ? "P" : n == minus ? "GND" : "-"))),
                ("psu-12v", "voltage=" + volts.ToString(CultureInfo.InvariantCulture), "P GND"));
            var r = new CircuitRunner(sch, null, new RunnerOptions { Clock = 0, Firmware = false }, 25);
            return r;
        }

        private static double Hottest(IEnumerable<AnalogDevice> devices) => devices.Max(d => ThermalState.Of(d)?.TemperatureC ?? 25);

        /// <summary>
        /// The short-time overload a resistor is tested with (IEC 60115-1, 4.13): 2.5 times the voltage its power allows, five seconds. It
        /// stands it, and it burns when that goes on.
        /// </summary>
        [Fact]
        public void AResistorStandsItsShortTimeOverload()
        {
            using var r = Bench("res-100", "", 2.5 * Math.Sqrt(0.25 * 100), "A", "B");
            var me = r.Compiled!.DevicesOf(r.Schematic.Parts[0].RefDes).ToList();
            for (int i = 0; i < 50; i++) r.Step(0.1);
            Assert.DoesNotContain(me, d => d.IsFailed);
            Assert.InRange(Hottest(me), 35, 70);
            for (int i = 0; i < 600 && !me[0].IsFailed; i++) r.Step(0.1);
            Assert.Contains(me, d => d.IsFailed);
            Assert.InRange(r.Time, 15, 60);
        }

        /// <summary>The same part on the same supply is as warm on a bench as in a world, and burns there when it burns here.</summary>
        [Theory]
        [InlineData("heater-24v-40w", 24, "A", "B")]
        [InlineData("heater-pad-12v-10w", 12, "A", "B")]
        [InlineData("electromagnet-p20-12v", 12, "+", "-")]
        [InlineData("solenoid-valve-12v", 12, "+", "-")]
        [InlineData("solenoid-b12-6v", 6, "+", "-")]
        [InlineData("coil-500", 5, "1", "2")]
        [InlineData("res-100", 5, "A", "B")]
        [InlineData("res-1R-1W", 3, "A", "B")]
        [InlineData("led-strip-12v", 12, "+", "-")]
        [InlineData("1n5408", 0.85, "A", "K")]
        public void ItIsAsWarmOnABenchAsInAWorld(string preset, double volts, string plus, string minus)
        {
            const double seconds = 40;
            using var bench = Bench(preset, "", volts, plus, minus);
            for (int i = 0; i < seconds * 2; i++) bench.Step(0.5);
            var here = bench.Compiled!.DevicesOf(bench.Schematic.Parts[0].RefDes).ToList();

            var w = new WorldDocument();
            w.Environment.AmbientC = 25;
            var o = w.AddComponent(Lib, preset, new WorldPose { Z = 0.3 });
            var psu = w.AddComponent(Lib, "psu-12v", new WorldPose { X = -0.3, Z = 0.3 });
            o.IsStatic = psu.IsStatic = true;
            psu.Parameters["voltage"] = volts.ToString(CultureInfo.InvariantCulture);
            w.Connect(new CableEnd { ObjectId = psu.Id, Pin = "+" }, new CableEnd { ObjectId = o.Id, Pin = plus }, 14);
            w.Connect(new CableEnd { ObjectId = psu.Id, Pin = "-" }, new CableEnd { ObjectId = o.Id, Pin = minus }, 14);
            using var r = new WorldRunner(w, new RunnerOptions { Clock = 0, Firmware = false });
            for (int i = 0; i < seconds * 2; i++) r.Step(0.5);
            var there = r.Compiled!.DevicesOf(r.Circuit!.ComponentRef(o.Id)!).ToList();

            double warm = Hottest(here) - 25, warmThere = Hottest(there) - 25;
            Assert.Equal(here.Any(d => d.IsFailed), there.Any(d => d.IsFailed));
            Assert.True(warm > 2, $"{preset} {warm} K");
            Assert.InRange(warmThere, 0.88 * warm - 0.5, 1.12 * warm + 0.5);
        }

        /// <summary>So it is on a design's board lying in a world: its body stands on the board, which is another. A 10 Ω resistor on 12 V stayed as cool as its board.</summary>
        [Theory]
        [InlineData("res-100", 5, "A", "B")]
        [InlineData("res-1R-1W", 3, "A", "B")]
        [InlineData("res-100", 12, "A", "B")]
        [InlineData("1n5408", 0.85, "A", "K")]
        [InlineData("ind-1m", 3, "A", "B")]
        public void ItIsAsWarmOnABoardInAWorldAsOnABench(string preset, double volts, string plus, string minus)
        {
            const double seconds = 40;
            using var bench = Bench(preset, "", volts, plus, minus);
            for (int i = 0; i < seconds * 2; i++) bench.Step(0.5);
            string me = bench.Schematic.Parts[0].RefDes;
            var here = bench.Compiled!.DevicesOf(me).ToList();

            var w = new WorldDocument();
            w.Environment.AmbientC = 25;
            w.Designs.Add(new WorldDesign { Id = "d1", Name = "Board", Package = new Formats.ProjectPackage { Schematic = bench.Schematic } });
            w.Objects.Add(new WorldObject { Id = "O1", Name = "Board", Kind = WorldObjectKind.Board, DesignId = "d1", IsStatic = true, Pose = new WorldPose { Z = 0.3 } });
            using var r = new WorldRunner(w, new RunnerOptions { Clock = 0, Firmware = false });
            for (int i = 0; i < seconds * 2; i++) r.Step(0.5);
            var there = r.Compiled!.DevicesOf("O1/" + me).ToList();

            double warm = Hottest(here) - 25, warmThere = Hottest(there) - 25;
            Assert.Equal(here.Any(d => d.IsFailed), there.Any(d => d.IsFailed));
            Assert.True(warm > 2, $"{preset} {warm} K");
            Assert.InRange(warmThere, 0.78 * warm - 0.5, 1.12 * warm + 3);   // (its board, a part of its way to the air, warms for minutes)
        }
    }
}
