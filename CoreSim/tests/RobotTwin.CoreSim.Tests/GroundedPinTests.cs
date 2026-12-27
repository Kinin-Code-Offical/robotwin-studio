using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[topraktaki-uc] A pin on the circuit's own ground (node 0) is a pin like any other, not one the part has not.</summary>
    public class GroundedPinTests
    {
        private static PartLibrary Lib => SpiceExportTests.Library;
        private readonly ITestOutputHelper _out;

        public GroundedPinTests(ITestOutputHelper output) => _out = output;

        /// <summary>
        /// A part whose own ground stands somewhere else than the circuit's, among resistors and three supplies, one pin on the ground: bare (0), or on a
        /// wire of so many ohms. The nets' mean voltages over the last ten of twenty milliseconds, null for a circuit no real one could settle.
        /// </summary>
        private static double[]? Mean(string preset, PartDefinition part, int grounded, int seed, double ohms, out bool moves)
        {
            moves = false;
            var random = new Random(seed * 1000 + preset.Length);
            string R() => (100 * Math.Pow(100, random.NextDouble())).ToString("R", CultureInfo.InvariantCulture);
            string V(double from) => (from + random.NextDouble() * 5).ToString("R", CultureInfo.InvariantCulture);
            var nets = new[] { "N1", "N2", "N3", "N4", "N5" };
            var at = part.Pins.Select(p => nets[random.Next(nets.Length)]).ToArray();
            for (int i = 0; i < at.Length; i++) if (part.Pins[i].Name.StartsWith("GND", StringComparison.Ordinal)) at[i] = "N1";
            at[grounded] = ohms > 0 ? "WIRE" : "GND";
            var parts = new List<(string, string, string)>
            {
                ("resistor", "resistance=" + R(), "N1 GND"), ("resistor", "resistance=" + R(), "N2 N1"), ("resistor", "resistance=" + R(), "N3 N2"),
                ("resistor", "resistance=" + R(), "N4 N3"), ("resistor", "resistance=" + R(), "N5 N4"),
                ("dc-source", "rs=1;voltage=" + V(-5), "N1 GND"), ("dc-source", "rs=1;voltage=" + V(3), "N3 N1"), ("dc-source", "rs=1;voltage=" + V(3), "N5 N1"),
                (preset, "", string.Join(" ", at))
            };
            if (ohms > 0) parts.Add(("resistor", "resistance=" + ohms.ToString(CultureInfo.InvariantCulture), "WIRE GND"));
            var compiled = CircuitCompiler.Compile(SpiceExportTests.Circuit(preset, parts.ToArray()), Lib);
            var sim = new AnalogSimulator(compiled.Circuit);
            try
            {
                sim.Initialize();
                double[] mean = new double[nets.Length], least = nets.Select(_ => double.MaxValue).ToArray(), most = nets.Select(_ => double.MinValue).ToArray();
                for (int i = 0; i < 20; i++)
                {
                    sim.Step(1e-3);
                    if (i >= 10) for (int n = 0; n < nets.Length; n++) if (compiled.Circuit.TryGetNode(nets[n], out int node))   // (a part may join two of them)
                    {
                        double v = sim.NodeVoltage(node);
                        mean[n] += v / 10;
                        (least[n], most[n]) = (Math.Min(least[n], v), Math.Max(most[n], v));
                        if (most[n] - least[n] > 0.02) moves = true;
                    }
                }

                return mean;
            }
            catch (AnalogSimulationException)
            {
                return null;
            }
        }

        /// <summary>
        /// Every pin of every part, on the ground bare and through a tenth of a milliohm: the same circuit. Where the part goes on and off by itself
        /// (its supply falling below its lockout as it draws, a driver that tries again after its overcurrent), its voltages still move after ten
        /// milliseconds or a wire of two tenths tells as much apart, and the case says nothing.
        /// </summary>
        [Fact]
        public void EveryPinOnTheGroundIsAsOnAWireToIt()
        {
            int runs = 0, cycling = 0;
            var wrong = new List<string>();
            foreach (var preset in Lib.Presets)
            {
                var part = Lib.Get(preset.PartId);
                if (part.Symbol is SymbolKind.Ground or SymbolKind.PowerRail || part.Build == null) continue;
                for (int pin = 0; pin < part.Pins.Count; pin++)
                    for (int seed = 0; seed < 2; seed++)
                    {
                        if (!(Mean(preset.Id, part, pin, seed, 0, out bool moves) is { } bare) || !(Mean(preset.Id, part, pin, seed, 1e-4, out bool also) is { } wired)) continue;
                        runs++;
                        double Apart(double[] a, double[] b) => a.Zip(b, (x, y) => Math.Abs(x - y)).Max();
                        double apart = Apart(bare, wired);
                        if (apart < 0.02) continue;
                        if (moves || also || new[] { 2e-4, 3e-4, 5e-4, 7e-4 }.Any(r => Mean(preset.Id, part, pin, seed, r, out _) is { } other && Apart(wired, other) > 0.2 * apart)) cycling++;
                        else wrong.Add(FormattableString.Invariant($"{preset.Id} {part.Pins[pin].Name} #{seed}: {string.Join(" ", bare.Select(v => v.ToString("F3", CultureInfo.InvariantCulture)))} V bare, {string.Join(" ", wired.Select(v => v.ToString("F3", CultureInfo.InvariantCulture)))} V on a wire"));
                    }
            }

            _out.WriteLine($"{runs} circuits, {cycling} going on and off");
            Assert.True(runs > 2500 && cycling < 30, $"{runs} circuits, {cycling} going on and off");
            Assert.True(wrong.Count == 0, wrong.Count + " wrong:\n" + string.Join("\n", wrong));
        }

        /// <summary>A driver told to sleep, held in reset or without logic supply by a wire to the ground stands still.</summary>
        [Theory]
        [InlineData("a4988", "SLP")]
        [InlineData("a4988", "RST")]
        [InlineData("a4988", "VDD")]
        [InlineData("tmc2209", "VIO")]
        [InlineData("drv8825", "SLP")]
        [InlineData("drv8825", "RST")]
        [InlineData("tmc2209", "")]
        public void ADriversPinOnTheGroundStopsIt(string preset, string grounded)
        {
            var part = Lib.Get(Lib.FindPreset(preset)!.PartId);
            string At(string pin) => pin == grounded ? "GND" : pin switch { "VDD" or "VIO" or "SLP" or "RST" => "LOGIC", "VMOT" or "VM" => "MOTOR", "GND" or "GND2" or "EN" => "GND", _ => "X" + pin };
            var compiled = CircuitCompiler.Compile(SpiceExportTests.Circuit(preset, ("dc-source", "voltage=5", "LOGIC GND"), ("dc-source", "voltage=12", "MOTOR GND"),
                (preset, "", string.Join(" ", part.Pins.Select(p => At(p.Name))))), Lib);
            var sim = new AnalogSimulator(compiled.Circuit);
            sim.Initialize();
            for (int i = 0; i < 5; i++) sim.Step(1e-3);
            Assert.Equal(grounded.Length == 0, compiled.Circuit.Devices.OfType<StepperDriver>().Single().Enabled);
        }

        /// <summary>A Pico with its GP0 on the ground is still a Pico: its other pins keep their names, and a module on GP4 and GP5 its bus.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ABoardWithItsFirstPinOnTheGroundIsStillThatBoard(bool grounded)
        {
            var sch = new Schematic();
            var pico = sch.AddPart(Lib, "rpi-pico", new GridPoint(0, 0));
            ToleranceAndSourceTests.Tie(sch, pico, "GND", "GND");
            if (grounded) ToleranceAndSourceTests.Tie(sch, pico, "GP0", "GND");
            using var r = new CircuitRunner(sch, new ProjectPackage { Schematic = sch }, new RunnerOptions());
            var name = typeof(SimRunner).GetMethod("GpioPin", BindingFlags.NonPublic | BindingFlags.Instance)!;
            Assert.Equal("GP5", name.Invoke(r, new object[] { pico.RefDes, 5 }));
        }
    }
}
