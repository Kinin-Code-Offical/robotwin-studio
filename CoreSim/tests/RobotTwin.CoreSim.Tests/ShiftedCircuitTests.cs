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
        private static double[]? Mean(string preset, PartDefinition part, int seed, double shift, bool eitherWay, out int forced, double megohms = 0)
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
            var compiled = CircuitCompiler.Compile(SpiceExportTests.Circuit(preset, parts.ToArray()), Lib);
            var sim = new AnalogSimulator(compiled.Circuit);
            foreach (var pin in compiled.Circuit.Devices.OfType<DigitalPin>()) pin.Mode = (PinMode)random.Next(4);
            sim.Initialize();
            var mean = new double[5];
            for (int i = 0; i < 20; i++)
            {
                sim.Step(1e-3);
                forced += sim.Statistics.ForcedSteps;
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
