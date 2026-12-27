using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [pot-gucu] [bobin-akimi] [akac-akimi] [peltier-qmax] What a potentiometer's track, an inductor's winding, a MOSFET's drain
    /// and a Peltier module take, against their data sheets and closed forms.
    /// </summary>
    public class PassiveLimitTests
    {
        private static readonly PartLibrary Lib = SpiceExportTests.Library;
        private readonly ITestOutputHelper _out;

        public PassiveLimitTests(ITestOutputHelper output) => _out = output;

        /// <summary>The hottest place of a strip of 400 pieces that lose their heat to the air, over the rise a watt spread evenly makes.</summary>
        private static double Strip(double x, double spread, double ga, double gb, double point)
        {
            const int n = 400;
            double ds = 1.0 / n, k = spread * spread / (ds * ds);
            double[] up = new double[n], t = new double[n];
            int at = Math.Min(n - 1, (int)(x * n));
            for (int i = 0; i < n; i++)
            {
                double left = i > 0 ? k : 0, right = i < n - 1 ? k : 0, under = Math.Min(1, Math.Max(0, x * n - i));
                double heat = ga * under + gb * (1 - under) + (i == at ? point / ds : 0);
                double pivot = 1 + left + right - left * (i > 0 ? up[i - 1] : 0);
                up[i] = right / pivot;
                t[i] = (heat + left * (i > 0 ? t[i - 1] : 0)) / pivot;
            }

            for (int i = n - 2; i >= 0; i--) t[i] += up[i] * t[i + 1];
            return t.Max();
        }

        [Fact]
        public void ATracksHottestPlaceIsAStripsHottestPlace()
        {
            foreach (var preset in new[] { "pot-1k", "trimpot-10k" })
                foreach (double x in new[] { 0.02, 0.1, 0.3, 0.5, 0.77, 0.95 })
                    foreach (var (va, vb) in new[] { (5.0, 0.0), (5.0, 5.0), (0.3, 5.0), (0.0, 1.0) })
                    {
                        var c = new AnalogCircuit();
                        int a = c.Node("a"), b = c.Node("b");
                        c.Add(new VoltageSource("VA", a, 0, va) { SeriesResistance = 1e-3 });
                        c.Add(new VoltageSource("VB", b, 0, vb) { SeriesResistance = 1e-3 });
                        var made = Pot(preset);
                        var pot = c.Add(new Potentiometer("RV1", a, 0, b, made.Resistance) { Position = x, PowerRating = made.PowerRating, RiseAtRating = made.RiseAtRating, Spread = made.Spread });
                        var sim = new AnalogSimulator(c, new AnalogOptions { EnableDamage = false });
                        sim.Initialize();
                        sim.Step(1e-3);
                        double ia = va / (pot.Resistance * x + 1), ib = vb / (pot.Resistance * (1 - x) + 1);
                        double told = Strip(x, pot.Spread, ia * ia * pot.Resistance, ib * ib * pot.Resistance, ia * ia + ib * ib);
                        Assert.InRange(pot.TrackPower, told * 0.985, told * 1.015 + 1e-9);
                    }
        }

        private static Potentiometer Pot(string preset)
        {
            var sch = SpiceExportTests.Circuit("t", (preset, "", "A W B"));
            return (Potentiometer)CircuitCompiler.Compile(sch, Lib).DevicesOf("RV1").Single();
        }

        [Theory]
        [InlineData("pot-10k", 0.05, 30)]        // PTV09: full power up to 50 °C, a third of it at 70 °C
        [InlineData("trimpot-10k", 0.5, 55)]     // 3296: full power up to 70 °C, none at 125 °C
        public void ATrackAtItsRatedPowerIsAsWarmAsItsSheetDeratesIt(string preset, double watts, double rise)
        {
            double volts = Math.Sqrt(watts * 10002);
            var sch = SpiceExportTests.Circuit("t", ("dc-source", "voltage=" + volts.ToString(CultureInfo.InvariantCulture), "IN GND"), (preset, "", "IN - GND"), ("gnd", "", "GND"));
            var compiled = CircuitCompiler.Compile(sch, Lib);
            var pot = (Potentiometer)compiled.DevicesOf("RV1").Single();
            var sim = new AnalogSimulator(compiled.Circuit);
            sim.Initialize();
            for (int i = 0; i < 80; i++) sim.Step(0.5);
            _out.WriteLine($"{preset}: {pot.TrackPower:F4} W, {pot.TrackTempC:F1} °C");
            Assert.InRange(pot.TrackPower, watts * 0.99, watts * 1.01);
            Assert.InRange(pot.TrackTempC - 25, rise * 0.98, rise * 1.02);
        }

        [Fact]
        public void ATrackCarryingALoadBurnsWhereItCarriesIt()
        {
            // the wiper on 5 V, one end on the ground, the shaft two hundredths from it: 200 Ω carry 25 mA
            var sch = SpiceExportTests.Circuit("t", ("dc-source", "voltage=5", "IN GND"), ("pot-10k", "position=0.98", "TOP IN GND"), ("resistor", "resistance=10k", "TOP GND"), ("gnd", "", "GND"));
            var compiled = CircuitCompiler.Compile(sch, Lib);
            var pot = (Potentiometer)compiled.DevicesOf("RV1").Single();
            var sim = new AnalogSimulator(compiled.Circuit);
            var stress = new StressTracker();
            sim.Initialize();
            var events = new List<AnalogEvent>();
            for (int i = 0; i < 300 && !pot.IsFailed; i++)
            {
                sim.Step(0.01);
                stress.Sample(compiled.Circuit, sim.Time);
                events.AddRange(sim.DrainEvents());
            }

            var burnt = Assert.Single(events, e => e.Code == EventCodes.ResistorBurnt);
            _out.WriteLine($"{burnt.Time:F2} s: {burnt.Message} / {burnt.English}");
            sim.Step(0.1);
            var source = compiled.DevicesOf("V1").OfType<VoltageSource>().Single();
            Assert.InRange(Math.Abs(source.Current), 0.2e-3, 0.3e-3);   // only the other half and the load are left: 5 V over 19.8 kΩ
            var found = CircuitDiagnostics.Analyze(sch, Lib, compiled, sim, stress).Where(d => d.Parts.Contains("RV1")).ToList();
            foreach (var d in found) _out.WriteLine($"{d.Code}: {d.Title} · {d.Detail} · {d.Suggestion} || {d.InEnglish().Title} · {d.InEnglish().Detail} · {d.InEnglish().Suggestion}");
            Assert.Contains(found, d => d.Code == "FAILED");

            pot.Position = 0.5;
            pot.Repair();
            for (int i = 0; i < 100; i++) sim.Step(0.01);
            Assert.False(pot.IsFailed);
            Assert.InRange(Math.Abs(source.Current), 1.2e-3, 1.5e-3);
        }

        [Fact]
        public void AWiperTurnedOntoTheEndOfItsTrackBurnsItsContact()
        {
            var sch = SpiceExportTests.Circuit("t", ("dc-source", "voltage=5;rs=5", "IN GND"), ("pot-10k", "position=1", "TOP IN GND"), ("resistor", "resistance=10k", "TOP GND"), ("gnd", "", "GND"));
            var compiled = CircuitCompiler.Compile(sch, Lib);
            var pot = (Potentiometer)compiled.DevicesOf("RV1").Single();
            var sim = new AnalogSimulator(compiled.Circuit);
            sim.Initialize();
            for (int i = 0; i < 300 && !pot.IsFailed; i++) sim.Step(0.01);
            Assert.True(pot.IsFailed);
            _out.WriteLine(pot.FailureReason + " / " + pot.FailureReasonEnglish);
            sim.Step(0.1);
            Assert.True(Math.Abs(compiled.DevicesOf("V1").OfType<VoltageSource>().Single().Current) < 1e-9);
        }

        [Fact]
        public void ADividerNeverWarms()
        {
            foreach (var preset in new[] { "pot-1k", "pot-10k", "pot-100k", "trimpot-10k" })
                foreach (double x in new[] { 0.0, 0.01, 0.5, 1.0 })
                {
                    var sch = SpiceExportTests.Circuit("t", ("dc-source", "voltage=5", "IN GND"), (preset, "position=" + x.ToString(CultureInfo.InvariantCulture), "IN OUT GND"),
                        ("resistor", "resistance=100k", "OUT GND"), ("gnd", "", "GND"));
                    var compiled = CircuitCompiler.Compile(sch, Lib);
                    var pot = (Potentiometer)compiled.DevicesOf("RV1").Single();
                    var sim = new AnalogSimulator(compiled.Circuit);
                    sim.Initialize();
                    for (int i = 0; i < 40; i++) sim.Step(0.5);
                    Assert.False(pot.IsFailed);
                    Assert.True(pot.TrackTempC < 25 + 17, $"{preset} at {x}: {pot.TrackTempC:F1} °C");
                }
        }

        [Theory]
        [InlineData("ind-10u", 40)]
        [InlineData("ind-100u", 40)]
        [InlineData("ind-1m", 40)]
        [InlineData("ind-10m", 20)]
        public void AnInductorAtItsRatedCurrentIsAsWarmAsItsSheetSaysAndBurnsWhenItShould(string preset, double rise)
        {
            foreach (double times in new[] { 1.0, 4.0 })
            {
                var c = CircuitCompiler.Compile(SpiceExportTests.Circuit("t", (preset, "", "IN GND"), ("gnd", "", "GND")), Lib);
                var coil = (Inductor)c.DevicesOf("L1").Single();
                c.Circuit.Add(new CurrentSource("IX", 0, c.NodeByPin["L1.A"], coil.RatedCurrent * times));
                var sim = new AnalogSimulator(c.Circuit);
                sim.Initialize();
                if (times == 1)
                {
                    for (int i = 0; i < 300; i++) sim.Step(15);   // eight times what the heavier one takes, nine minutes
                    Assert.InRange(coil.Thermal!.TemperatureC - 25, rise * 0.95, rise * 1.05);
                    Assert.False(coil.IsFailed);
                    continue;
                }

                // sixteen times the heat, and more as its copper warms: τ·dθ/dt = G·(1 + αθ) − θ has 225 K after τ/b·ln(1 + 225·b/G), b = αG − 1, τ what its drum holds over what it sheds
                double g = 16 * coil.Thermal!.ThermalResistance * coil.RatedCurrent * coil.RatedCurrent * coil.SeriesResistance, b = 3.93e-3 * g - 1;
                double tau = preset == "ind-10m" ? 155 * 5.42e-3 * 650 : coil.Thermal.ThermalResistance * 3.0e-3 * 650;   // 5.4 and 3 g at 650 J/kgK
                double due = tau / b * Math.Log(1 + 225 * b / g);
                double at = double.NaN;
                for (int i = 0; i < 1200 && double.IsNaN(at); i++)
                {
                    sim.Step(0.5);
                    foreach (var e in sim.DrainEvents()) if (e.Code == EventCodes.InductorBurnt) at = e.Time;
                }

                _out.WriteLine($"{preset}: burnt at {at:F1} s, due at {due:F1} s; {coil.FailureReasonEnglish}");
                Assert.InRange(at, 0.995 * due - 0.6, 1.005 * due + 0.6);
            }
        }

        [Fact]
        public void EveryMosfetsRatedCurrentIsTheOneItIsSoldBy()
        {
            int seen = 0;
            foreach (var p in PartLibrary.Default.Presets.Where(p => p.PartId is "nmos" or "pmos"))
            {
                var m = Regex.Match(p.Description, @"(\d+(?:\.\d+)?) (m?)A(?![a-z])");
                Assert.True(m.Success, p.Id + ": " + p.Description);
                double said = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * (m.Groups[2].Length > 0 ? 1e-3 : 1);
                var fet = CircuitCompiler.Compile(SpiceExportTests.Circuit("t", (p.Id, "", "G D S")), Lib).DevicesOf("Q1").OfType<Mosfet>().Single();
                Assert.Equal(said, fet.MaxDrainCurrent, 9);
                seen++;
            }

            Assert.True(seen >= 8);
        }

        [Fact]
        public void APulseThroughAMosfetIsNotSaidAndALastingCurrentIs()
        {
            foreach (var (ohms, width, told) in new[] { (10.0, 5e-3, 0), (10.0, 30e-3, 1), (100.0, 30e-3, 0) })   // 2N7000: 0.2 A for as long as one likes
            {
                var sch = SpiceExportTests.Circuit("t", ("dc-source", "voltage=5", "IN GND"), ("resistor", "power=5;resistance=" + ohms.ToString(CultureInfo.InvariantCulture), "IN D"),
                    ("2n7000", "", "GATE D GND"), ("gnd", "", "GND"));
                var compiled = CircuitCompiler.Compile(sch, Lib);
                compiled.Circuit.Add(new VoltageSource("VG", compiled.NodeByPin["Q1.G"], 0, new PulseWaveform(0, 10, 1, width, 1e-3, 1e-6, 1e-6)));
                var sim = new AnalogSimulator(compiled.Circuit);
                sim.Initialize();
                var events = new List<AnalogEvent>();
                for (int i = 0; i < 50; i++) { sim.Step(1e-3); events.AddRange(sim.DrainEvents()); }
                Assert.Equal(told, events.Count(e => e.Code == EventCodes.ModelLimit));
                Assert.Equal(told, events.Count(e => e.Code == EventCodes.ModelLimitBack));
            }
        }

        /// <summary>On a bench supply, with its faces held: the sheet's current at its coldest, its voltage there, no heat over ΔTmax, Qmax over none.</summary>
        [Fact]
        public void APeltierModuleHasAllFourOfItsSheetsValues()
        {
            foreach (var (vmax, imax, dtmax, qmax, thC) in new[] { (14.4, 6.4, 66.0, 50.0, 25.0), (16.4, 6.4, 75.0, 57.0, 50.0), (15.4, 3.0, 66.0, 27.0, 50.0) })
            {
                var (s, r, k, warmer) = Peltier.FromDatasheet(vmax, imax, dtmax, qmax, thC);
                (double Volts, double Heat) At(double amps, double dt)
                {
                    var c = new AnalogCircuit();
                    int a = c.Node("a");
                    c.Add(new CurrentSource("I", a, 0, new DcWaveform(amps)));
                    var tec = new Peltier("T", a, 0, s, r, k, warmer) { HotC = thC, ColdC = thC - dt };
                    c.Add(tec);
                    var sim = new AnalogSimulator(c, new AnalogOptions());
                    sim.Initialize();
                    sim.Step(1e-3);
                    return (sim.NodeVoltage(a), tec.ColdHeat);
                }

                var cold = At(imax, dtmax);
                double most = At(imax, 0).Heat, step = 0.02 * imax;
                _out.WriteLine($"{vmax} V {imax} A {dtmax} K {qmax} W: R {r:F3} Ω, {warmer * 100:F2} %/K -> {cold.Volts:F2} V, {cold.Heat:F3} W over {dtmax} K, {most:F2} W over none");
                Assert.Equal(vmax, cold.Volts, vmax * 1e-3);
                Assert.Equal(0, cold.Heat, qmax * 1e-3);
                Assert.Equal(qmax, most, qmax * 1e-3);
                Assert.True(At(imax - step, dtmax).Heat < cold.Heat && At(imax + step, dtmax).Heat < cold.Heat, "another current cools more");
            }
        }
    }
}
