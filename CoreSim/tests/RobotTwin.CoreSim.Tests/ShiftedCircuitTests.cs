using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[ters-besleme] Every part of the library among resistors and supplies picked at random, some of them the wrong way round.</summary>
    public class ShiftedCircuitTests
    {
        private static PartLibrary Lib => SpiceExportTests.Library;
        private readonly ITestOutputHelper _out;

        public ShiftedCircuitTests(ITestOutputHelper output) => _out = output;

        private static IEnumerable<(string Preset, PartDefinition Part)> Parts() =>
            Lib.Presets.Select(p => (p.Id, Part: Lib.Get(p.PartId))).Where(p => !(p.Part.Symbol is SymbolKind.Ground or SymbolKind.PowerRail) && p.Part.Build != null);

        /// <summary>
        /// The nets' mean voltages from the circuit's own ground over the last ten of twenty milliseconds, that ground so many volts over the simulator's;
        /// null where one net holds an op-amp's three pins (it has two answers).
        /// </summary>
        private static double[]? Mean(string preset, PartDefinition part, int seed, double shift, bool eitherWay, out int forced, double megohms = 0, string? beside = null, bool damage = true, Action<int>? steps = null, int runsBefore = 0)
        {
            var random = new Random(seed * 1000 + preset.Length);
            string R() => (100 * Math.Pow(100, random.NextDouble())).ToString("R", CultureInfo.InvariantCulture);
            string V() => (eitherWay ? random.NextDouble() * 16 - 6 : 3 + random.NextDouble() * 5).ToString("R", CultureInfo.InvariantCulture);
            var at = part.Pins.Select(p => "N" + (1 + random.Next(5))).ToArray();
            for (int i = 0; i < at.Length; i++) if (part.Pins[i].Name.StartsWith("GND", StringComparison.Ordinal)) at[i] = "N1";
            forced = 0;
            if (part.Id == "opamp" && at.Where((n, i) => part.Pins[i].Name is "IN+" or "IN-" or "OUT").Distinct().Count() == 1) return null;
            var parts = new List<(string, string, string)>
            {
                ("resistor", "resistance=" + R(), "N2 N1"), ("resistor", "resistance=" + R(), "N3 N2"), ("resistor", "resistance=" + R(), "N4 N3"), ("resistor", "resistance=" + R(), "N5 N4"),
                ("dc-source", "rs=1;voltage=" + V(), "N3 N1"), ("dc-source", "rs=1;voltage=" + V(), "N5 N1"),
                ("dc-source", "rs=0;voltage=" + shift.ToString(CultureInfo.InvariantCulture), "N1 GND"),
                (preset, "", string.Join(" ", at))
            };
            if (megohms > 0) parts.Add(("resistor", "resistance=" + (1e6 * megohms).ToString(CultureInfo.InvariantCulture), "N3 N1"));
            if (beside != null)
            {
                // another circuit in the drawing, with a part of its own: it shares nothing with this one but the ground
                var other = Lib.Get(Lib.FindPreset(beside)!.PartId);
                var dice = new Random(seed * 77 + beside.Length);
                string Q() => (100 * Math.Pow(100, dice.NextDouble())).ToString("R", CultureInfo.InvariantCulture);
                string U() => (3 + dice.NextDouble() * 5).ToString("R", CultureInfo.InvariantCulture);
                string on = string.Join(" ", other.Pins.Select(p => p.Name.StartsWith("GND", StringComparison.Ordinal) ? "GND" : "M" + (1 + dice.Next(4))));
                parts.AddRange(new[]
                {
                    ("resistor", "resistance=" + Q(), "M1 GND"), ("resistor", "resistance=" + Q(), "M2 M1"), ("resistor", "resistance=" + Q(), "M3 M2"),
                    ("resistor", "resistance=" + Q(), "M4 M3"), ("dc-source", "rs=1;voltage=" + U(), "M2 GND"), ("dc-source", "rs=1;voltage=" + U(), "M4 GND"), (beside, "", on)
                });
            }

            var sch = SpiceExportTests.Circuit(preset, parts.ToArray());
            var compiled = CircuitCompiler.Compile(sch, Lib);
            var sim = new AnalogSimulator(compiled.Circuit);
            sim.Options.EnableDamage = damage;
            string its = sch.Parts[7].RefDes;
            foreach (var pin in compiled.Circuit.Devices.OfType<DigitalPin>())
                pin.Mode = beside == null || pin.Id.StartsWith(its, StringComparison.Ordinal) ? (PinMode)random.Next(4) : PinMode.OutputHigh;
            for (int run = 0; run < runsBefore; run++)
            {
                sim.Initialize();
                for (int i = 0; i < 20; i++) sim.Step(1e-3);
            }

            sim.Initialize();
            var mean = new double[5];
            for (int i = 0; i < 20; i++)
            {
                sim.Step(1e-3);
                forced += sim.Statistics.ForcedSteps;
                steps?.Invoke(sim.Statistics.Substeps);
                if (i < 10) continue;
                int n = 0;
                foreach (string pin in new[] { "R1.B", "R1.A", "R2.A", "R3.A", "R4.A" }) mean[n++] += (sim.NodeVoltage(compiled.NodeByPin[pin]) - shift) / 10;
            }

            return mean;
        }

        /// <summary>
        /// No circuit is given up, and no step of one is taken unsolved. (A module's output that dies with its supply looks for the share of it by strides that
        /// halved at each turn and never grew again; a diode turning on and off beside it left them a hundredth of the way.)
        /// </summary>
        [Fact]
        public void EveryCircuitIsSolved()
        {
            var wrong = new List<string>();
            int runs = 0;
            foreach (var (preset, part) in Parts())
                for (int seed = 100; seed < 160; seed++)
                {
                    runs++;
                    int forced = 0;
                    try
                    {
                        Mean(preset, part, seed, seed % 3 == 0 ? 7.3 : 0, true, out forced);
                    }
                    catch (AnalogSimulationException e)
                    {
                        wrong.Add($"{preset} #{seed}: {e.Message}");
                    }

                    if (forced > 0) wrong.Add($"{preset} #{seed}: {forced} steps taken unsolved");
                }

            _out.WriteLine(runs + " circuits");
            Assert.True(wrong.Count == 0, wrong.Count + " wrong:\n" + string.Join("\n", wrong));
        }

        /// <summary>
        /// [zayif-surucu] Of half a million more random circuits, those no step was short enough for: a motor driver whose own switching pulls its weak
        /// supply down (it took nothing there, and all of it again in the next step), one that woke the moment its supply was back, a regulator at its
        /// limit on an output held above its target, one whose weak input lies on its drop-out's short slope, and a module whose circuit has no way to stand with its supply on from the start.
        /// </summary>
        [Fact]
        public void APartOnAWeakSupplyIsSolved()
        {
            var wrong = new List<string>();
            foreach (var (preset, seed) in new[]
            {
                ("tb6612fng", 379), ("tb6612fng", 1098), ("tb6612fng", 1538), ("drv8833", 14), ("drv8833", 1193), ("drv8833", 1992), ("l298n", 409), ("l298n", 480),
                ("l298n", 1873), ("l298n", 5101), ("esc-20a", 2989), ("modbus-io-8di8do", 246), ("modbus-rtu-io-8di8do", 271), ("ams1117-3v3", 967), ("ams1117-3v3", 2453)
            }) Try(preset, seed, null);
            foreach (var (other, seed) in new[] { ("tb6612fng", 2), ("l298n", 973), ("l298n", 1058), ("l298n", 1458), ("l298n", 1482), ("ams1117-3v3", 1269), ("ams1117-3v3", 9357), ("ld1117v33", 1990) }) Try("res-10000", seed, other);
            Assert.True(wrong.Count == 0, wrong.Count + " wrong:\n" + string.Join("\n", wrong));

            void Try(string preset, int seed, string? beside)
            {
                try
                {
                    Mean(preset, Lib.Get(Lib.FindPreset(preset)!.PartId), seed, 0, true, out int forced, 0, beside);
                    if (forced > 0) wrong.Add($"{beside ?? preset} #{seed}: {forced} steps taken unsolved");
                }
                catch (AnalogSimulationException e)
                {
                    wrong.Add($"{beside ?? preset} #{seed}: {e.Message}");
                }
            }
        }

        /// <summary>
        /// A circuit is the same with another one in the drawing, which shares nothing with it but the ground. (Nothing burns: the moment a part does is
        /// known to a step, and the other circuit's steps are not this one's.)
        /// </summary>
        [Fact]
        public void ACircuitDoesNotKnowWhatElseIsDrawn()
        {
            var wrong = new List<string>();
            int runs = 0, cycling = 0;
            var all = Parts().ToList();
            var pick = new Random(5);
            foreach (var (preset, part) in all)
                for (int seed = 0; seed < 8; seed++)
                {
                    bool eitherWay = seed % 2 == 1;
                    string other = all[pick.Next(all.Count)].Preset;
                    int busiest = 0;
                    if (!(Mean(preset, part, seed, 0, eitherWay, out _, 0, null, false, n => busiest = Math.Max(busiest, n)) is { } here)) continue;
                    double[] there = Mean(preset, part, seed, 0, eitherWay, out _, 0, other, false)!;
                    runs++;
                    double Apart(double[] a) => a.Zip(here, (x, y) => Math.Abs(x - y)).Max();
                    double apart = Apart(there);
                    if (apart < 0.01 + 0.005 * here.Max(Math.Abs)) continue;   // a lamp warms by whole steps, and the other circuit's are shorter
                    // a chip whose output is on its own input swings by itself, thousands of times in a millisecond
                    if (busiest > 2000 || new[] { 1.0, 2.0, 3.0, 5.0 }.Any(m => Apart(Mean(preset, part, seed, 0, eitherWay, out _, m, null, false)!) > 0.2 * apart)) cycling++;
                    else wrong.Add(FormattableString.Invariant($"{preset} #{seed} beside {other}: {apart:F3} V apart"));
                }

            _out.WriteLine($"{runs} circuits, {cycling} going on and off");
            Assert.True(runs > 2500 && cycling < 12, $"{runs} circuits, {cycling} going on and off");
            Assert.True(wrong.Count == 0, wrong.Count + " wrong:\n" + string.Join("\n", wrong));
        }

        /// <summary>
        /// [yeniden-basla] A circuit started again runs as it did the first time: a bridge kept the share, the inputs' levels and the current's way of the
        /// run before (its outputs a volt or two off), a pin its level, a breaker that had tripped stayed off.
        /// </summary>
        [Fact]
        public void ACircuitStartedAgainIsNew()
        {
            var wrong = new List<string>();
            int runs = 0, cycling = 0;
            foreach (var (preset, part) in Parts())
                for (int seed = 12; seed < 20; seed++)
                {
                    int busiest = 0;
                    if (!(Mean(preset, part, seed, 0, seed % 2 == 1, out _, 0, null, false, n => busiest = Math.Max(busiest, n)) is { } first)) continue;
                    double[] again = Mean(preset, part, seed, 0, seed % 2 == 1, out _, 0, null, false, null, 1)!;
                    runs++;
                    double apart = again.Zip(first, (x, y) => Math.Abs(x - y)).Max();
                    if (apart < 1e-6) continue;
                    if (busiest > 2000) cycling++;
                    else wrong.Add(FormattableString.Invariant($"{preset} #{seed}: {apart:E2} V apart"));
                }

            _out.WriteLine($"{runs} circuits, {cycling} going on and off");
            Assert.True(runs > 2500 && cycling < 12, $"{runs} circuits, {cycling} going on and off");
            Assert.True(wrong.Count == 0, wrong.Count + " wrong:\n" + string.Join("\n", wrong));
        }

        /// <summary>
        /// The whole circuit 7.3 V over the simulator's ground, or 11 V under it: the same circuit. Where the part goes on and off by itself some megohms
        /// tell as much apart, and the case says nothing.
        /// </summary>
        [Fact]
        public void ACircuitDoesNotKnowWhereItsGroundStands()
        {
            var wrong = new List<string>();
            int runs = 0, cycling = 0;
            foreach (var (preset, part) in Parts())
                for (int seed = 0; seed < 6; seed++)
                {
                    if (!(Mean(preset, part, seed, 0, false, out _) is { } here)) continue;
                    foreach (double shift in new[] { 7.3, -11.0 })
                    {
                        var there = Mean(preset, part, seed, shift, false, out _)!;
                        runs++;
                        double Apart(double[] a) => a.Zip(here, (x, y) => Math.Abs(x - y)).Max();
                        double apart = Apart(there);
                        if (apart < 0.005) continue;
                        if (new[] { 1.0, 2.0, 3.0, 5.0 }.Any(m => Apart(Mean(preset, part, seed, 0, false, out _, m)!) > 0.2 * apart)) cycling++;
                        else wrong.Add(FormattableString.Invariant($"{preset} #{seed}, {shift} V: {apart:F3} V apart"));
                    }
                }

            _out.WriteLine($"{runs} circuits, {cycling} going on and off");
            Assert.True(runs > 4000 && cycling < 12, $"{runs} circuits, {cycling} going on and off");
            Assert.True(wrong.Count == 0, wrong.Count + " wrong:\n" + string.Join("\n", wrong));
        }
    }
}
