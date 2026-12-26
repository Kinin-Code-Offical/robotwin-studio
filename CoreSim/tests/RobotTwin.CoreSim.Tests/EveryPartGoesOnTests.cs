using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [her-parca-surer] Every part of the library in a run brought back from a checkpoint: it goes on to the bit as the run went on
    /// from there. Each part is an island of its own among resistors and supplies picked at random, many of them in one circuit.
    /// </summary>
    public class EveryPartGoesOnTests
    {
        private const int Together = 48;
        private static readonly PartLibrary Lib = SpiceExportTests.Library;
        private readonly ITestOutputHelper _out;

        public EveryPartGoesOnTests(ITestOutputHelper output) => _out = output;

        private static List<(string Id, PartDefinition Part)> All() => Lib.Presets.Select(p => (p.Id, Lib.Get(p.PartId)))
            .Where(p => !(p.Item2.Symbol is SymbolKind.Ground or SymbolKind.PowerRail) && p.Item2.Build != null).OrderBy(p => p.Id, StringComparer.Ordinal).ToList();

        public static IEnumerable<object[]> Groups() => Enumerable.Range(0, (All().Count + Together - 1) / Together).Select(g => new object[] { g });

        [Theory]
        [MemberData(nameof(Groups))]
        public void ARunBroughtBackGoesOnToTheBit(int group)
        {
            var parts = new List<(string, string, string)>();
            var of = All().Skip(group * Together).Take(Together).ToList();
            for (int k = 0; k < of.Count; k++)
            {
                var random = new Random(group * 1000 + k + 500);
                string R() => (100 * Math.Pow(100, random.NextDouble())).ToString("R", CultureInfo.InvariantCulture);
                string N(int n) => n <= 1 ? "GND" : "I" + k + "N" + n;
                var at = of[k].Part.Pins.Select(p => p.Name.StartsWith("GND", StringComparison.Ordinal) ? "GND" : N(1 + random.Next(5))).ToArray();
                for (int n = 2; n <= 5; n++) parts.Add(("resistor", "resistance=" + R(), N(n) + " " + N(n - 1)));
                parts.Add(("dc-source", "rs=200;voltage=" + (3 + random.NextDouble() * 5).ToString("R", CultureInfo.InvariantCulture), N(3) + " GND"));
                parts.Add(("siggen-sine", "frequency=137;amplitude=3;offset=3", N(5) + " GND"));   // so that nothing comes to rest
                parts.Add((of[k].Id, "", string.Join(" ", at)));
            }

            string dir = Path.Combine(Path.GetTempPath(), "robotwin-surer-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "all.rwproj");
                new ProjectPackage { Schematic = SpiceExportTests.Circuit("all", parts.ToArray()) }.Save(path);
                using var s = new ApiSession();
                s.Call("circuit.open", new JsonObject { ["path"] = path });
                s.Call("circuit.run", new JsonObject { ["seed"] = 3 });
                double[] Volts() => s.Runner!.Compiled.NodeByPin.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => s.Runner!.Simulator.NodeVoltage(p.Value)).ToArray();
                void Step() => s.Call("sim.step", new JsonObject { ["dt"] = 0.002, ["steps"] = 10 });
                JsonNode Mark(string name) => s.Call("sim.checkpoint", new JsonObject { ["name"] = name })!;
                Step();
                bool replayed = (bool)Mark("at")["replayed"]!;
                var zero = Volts();
                Step();
                var one = Volts();
                Mark("a");
                s.Call("sim.checkpoint_restore", new JsonObject { ["id"] = "at" });
                Step();
                var two = Volts();
                Mark("b");
                var names = s.Runner!.Compiled.NodeByPin.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
                var other = names.Where((_, i) => BitConverter.DoubleToInt64Bits(one[i]) != BitConverter.DoubleToInt64Bits(two[i])).ToList();
                var diff = s.Call("sim.checkpoint_diff", new JsonObject { ["a"] = "a", ["b"] = "b" })!;
                int moved = names.Where((_, i) => Math.Abs(one[i] - zero[i]) > 1e-6).Count();
                _out.WriteLine($"{of[0].Id} … {of[^1].Id}: {of.Count} parts, {names.Length} pins, {moved} moved, replayed {replayed}; pins that went on otherwise: {string.Join(" ", other.Take(12))}");
                if (!(bool)diff["equal"]!)
                    foreach (var kv in diff["parts"]!.AsObject().Where(kv => !(bool)kv.Value!["equal"]!)) _out.WriteLine("  " + kv.Key + ": " + kv.Value!.ToJsonString());
                Assert.False(replayed);
                Assert.True(moved > names.Length / 3);
                Assert.Empty(other);
                Assert.True((bool)diff["equal"]!);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }
    }
}
