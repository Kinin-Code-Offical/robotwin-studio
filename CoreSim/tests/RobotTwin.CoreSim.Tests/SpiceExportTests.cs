using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Libraries;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [spice-aygit] A circuit written as a SPICE netlist is the circuit that is simulated here. The voltages of
    /// <see cref="TheSameCircuitsInNgspice"/> are ngspice's own, of the very files this exporter wrote.
    /// </summary>
    public class SpiceExportTests
    {
        internal static readonly PartLibrary Library = PartLibrary.Default;

        private readonly ITestOutputHelper _out;

        public SpiceExportTests(ITestOutputHelper output) => _out = output;

        /// <summary>Parts by their preset, their parameters ("a=1;b=2") and the nets of their pins in order.</summary>
        internal static Schematic Circuit(string title, params (string Preset, string Parameters, string Nets)[] parts)
        {
            var circuit = new Schematic { Title = title };
            for (int i = 0; i < parts.Length; i++)
            {
                var part = circuit.AddPart(Library, parts[i].Preset, new GridPoint(20 * i, 0));
                foreach (var pair in parts[i].Parameters.Split(';', StringSplitOptions.RemoveEmptyEntries)) part.Parameters[pair.Split('=')[0]] = pair.Split('=')[1];
                var pins = circuit.PinPositions(Library).Where(p => p.Part == part).ToList();
                var nets = parts[i].Nets.Split(' ');
                Assert.Equal(pins.Count, nets.Length);
                for (int k = 0; k < pins.Count; k++) if (nets[k] != "-") circuit.Labels.Add(new NetLabel { Name = nets[k], Position = pins[k].Position });
            }

            return circuit;
        }

        internal static Dictionary<string, double> Solve(Schematic circuit)
        {
            var compiled = CircuitCompiler.Compile(circuit, Library);
            var solver = new AnalogSimulator(compiled.Circuit);
            solver.Initialize();
            Assert.True(solver.SolveOperatingPoint());
            return compiled.NodeByNet.ToDictionary(n => n.Key, n => solver.NodeVoltage(n.Value));
        }

        /// <summary>The netlist read back by our own SPICE reader, solved: the voltages of the named nets.</summary>
        private static Dictionary<string, double> SolveText(string netlist, IReadOnlyList<string> nets)
        {
            var parsed = SpiceParser.Parse(".subckt whole " + string.Join(" ", nets) + "\n" +
                string.Join("\n", netlist.Split('\n').Skip(1).Where(l => !l.StartsWith(".op", StringComparison.Ordinal) && !l.StartsWith(".tran", StringComparison.Ordinal) && l != ".end")) + "\n.ends\n", "t.cir");
            var circuit = new AnalogCircuit();
            var log = new ImportLog();
            var nodes = nets.Select(circuit.Node).ToList();
            SpiceCircuitBuilder.Build(parsed, "whole", circuit, "X", nodes, null, d => circuit.Add(d), log);
            foreach (var coil in circuit.Devices.OfType<Inductor>()) coil.SeriesResistance = 0;   // the reader's own milliohm, which keeps loops of coils solvable
            Assert.True(log.WarningCount + log.ErrorCount == 0, netlist + string.Join("\n", log.Issues.Select(i => i.Message)));
            var solver = new AnalogSimulator(circuit);
            solver.Initialize();
            Assert.True(solver.SolveOperatingPoint());
            return nets.Zip(nodes, (n, k) => (n, solver.NodeVoltage(k))).ToDictionary(x => x.n, x => x.Item2);
        }

        /// <summary>Behavioural sources and switches: our reader has none, ngspice's voltages stand for them.</summary>
        private static bool Behavioural(string netlist) => netlist.Split('\n').Any(l => l.Length > 0 && (l[0] == 'B' || l[0] == 'S'));

        [Fact]
        public void EveryPartIsWrittenAsItIsSimulated()
        {
            // a heater, a bare wire, a warm fuse, a breaker and a pack behind its protection board used to be written as something else
            int parts = 0, circuits = 0;
            var left = new List<string>();
            foreach (var preset in Library.Presets)
            {
                var definition = Library.Get(preset.PartId);
                if (definition.Symbol is SymbolKind.Ground or SymbolKind.PowerRail || definition.Build == null || definition.Pins.Count > 5) continue;
                for (int seed = 0; seed < 3; seed++)
                {
                    var random = new Random(seed * 1000 + parts);
                    string R() => (50 * Math.Pow(2000, random.NextDouble())).ToString("R", CultureInfo.InvariantCulture);
                    string V() => (random.NextDouble() * 20 - 6).ToString("R", CultureInfo.InvariantCulture);
                    var at = new[] { "GND", "N1", "N2", "N3", "N4" }.OrderBy(_ => random.Next()).Take(definition.Pins.Count);
                    var circuit = Circuit(preset.Id,
                        ("resistor", "resistance=" + R(), "N1 GND"), ("resistor", "resistance=" + R(), "N2 N1"), ("resistor", "resistance=" + R(), "N3 GND"),
                        ("resistor", "resistance=" + R(), "N4 N3"), ("resistor", "resistance=" + R(), "N2 N4"),
                        ("dc-source", "rs=1;voltage=" + V(), "N1 GND"), ("dc-source", "rs=1;voltage=" + V(), "N3 GND"), (preset.Id, "", string.Join(" ", at)));
                    string text = SpiceExporter.ExportSpice(circuit, Library, out var missing);
                    if (missing.Count > 0)
                    {
                        left.Add(preset.Id);
                        break;
                    }

                    if (Behavioural(text)) break;
                    if (seed == 0) parts++;
                    circuits++;
                    var here = Solve(circuit);
                    var there = SolveText(text, new[] { "N1", "N2", "N3", "N4" });
                    foreach (var (net, volts) in there)
                        Assert.True(Math.Abs(volts - here[net]) < 1e-4 + 2e-4 * Math.Abs(volts), FormattableString.Invariant($"{preset.Id}: {net} is {here[net]:G6} V here and {volts:G6} V from its netlist\n{text}"));
                }
            }

            _out.WriteLine($"{parts} parts in {circuits} circuits; left out: {string.Join(" ", left)}");
            Assert.True(parts > 90, $"only {parts} parts");
        }

        /// <summary>ngspice-46's operating point (reltol 1e-6) of each circuit (47's of the chargers), from the file written here.</summary>
        public static TheoryData<string> Named => new TheoryData<string> { "regulator", "amplifier", "relay", "pack", "chargers", "mosfets" };

        private static (Schematic Circuit, string Volts) Reference(string name) => name switch
        {
            "regulator" => (Circuit(name, ("dc-source", "voltage=12;rs=0.1", "VIN GND"), ("lm7805", "", "VIN GND V5"), ("resistor", "resistance=47", "V5 GND"),
                ("resistor", "resistance=330", "V5 A"), ("led5-red", "", "A GND"), ("ams1117-3v3", "", "V5 GND V3"), ("resistor", "resistance=22", "V3 GND")), "A=1.921659 V3=3.297003 V5=4.997859 VIN=11.97274"),
            "amplifier" => (Circuit(name, ("dc-source", "voltage=5;rs=0.1", "VCC GND"), ("resistor", "resistance=24k", "VCC IN"), ("resistor", "resistance=1k", "IN GND"),
                ("lm358", "", "FB IN OUT VCC GND"), ("resistor", "resistance=10k", "OUT FB"), ("resistor", "resistance=1k", "FB GND"), ("resistor", "resistance=2.2k", "OUT GND"),
                ("lm358", "", "IN OUT HIGH VCC GND")), "FB=0.199969 HIGH=3.49979 IN=0.1999916 OUT=2.199659 VCC=4.99979"),
            "relay" => (Circuit(name, ("dc-source", "voltage=5;rs=0.1", "VCC GND"), ("resistor", "resistance=1k", "VCC B"), ("2n3904", "", "B C GND"), ("1n4148", "", "C VCC"),
                ("relay-srd-05", "", "VCC C NO COM NC"), ("dc-source", "voltage=12;rs=0.1", "COM GND"), ("resistor", "resistance=100", "NO GND"), ("resistor", "resistance=100", "NC GND")), "B=0.7992255 C=0.1058693 COM=11.98802 NC=0 NO=11.98203 VCC=4.9926"),
            "pack" => (Circuit(name, ("bat-2s-usbc", "soc=0.5", "BAT GND"), ("heater-12v-40w", "", "BAT X"), ("resistor", "resistance=10", "X GND"), ("bare-wire-nichrome", "", "X GND")), "BAT=7.387994 X=2.011872"),
            // [usb-sarj] two packs that charge and feed a load, an AA that feeds one, and a flat cell's trickle
            "chargers" => (Circuit(name, ("bat-2s-usbc", "soc=0.5;usb=true", "TWO GND"), ("resistor", "resistance=16", "TWO GND"), ("bat-4aa-usbc", "soc=0.5;usb=true", "FOUR GND"), ("resistor", "resistance=6", "FOUR GND"),
                ("bat-aa-usbc", "soc=0.5", "ONE GND"), ("resistor", "resistance=1.5", "ONE GND"), ("bat-18650-usbc", "soc=0.0005;usb=true", "FLAT GND")), "FLAT=0.7737200 FOUR=5.950413 ONE=1.451613 TWO=7.727252"),
            _ => (Circuit(name, ("dc-source", "voltage=12;rs=0.05", "VCC GND"), ("resistor", "resistance=4.7", "VCC D"), ("dc-source", "voltage=5;rs=50", "G GND"), ("irlz44n", "", "G D GND"),
                ("resistor", "resistance=100k", "P GND"), ("ao3401", "", "P VCC Q"), ("resistor", "resistance=220", "Q GND"), ("bs170", "", "G VCC S"), ("resistor", "resistance=47k", "S GND")), "D=0.05161476 G=5 P=0 Q=11.87049 S=2.867633 VCC=11.87156")
        };

        [Theory]
        [MemberData(nameof(Named))]
        public void TheSameCircuitsInNgspice(string name)
        {
            var (circuit, volts) = Reference(name);
            string text = SpiceExporter.ExportSpice(circuit, Library, out var left);
            Assert.Empty(left);
            // to solve them in ngspice again: the files as they are written now
            if (Environment.GetEnvironmentVariable("ROBOTWIN_SPICE_DIR") is { Length: > 0 } folder) File.WriteAllText(Path.Combine(folder, name + ".cir"), text);
            var here = Solve(circuit);
            _out.WriteLine(string.Join(" ", here.Select(n => FormattableString.Invariant($"{n.Key}={n.Value:G7}"))));
            foreach (var pair in volts.Split(' '))
            {
                double expected = double.Parse(pair.Split('=')[1], CultureInfo.InvariantCulture), got = here[pair.Split('=')[0]];
                Assert.True(Math.Abs(got - expected) < 2e-5 + 1e-4 * Math.Abs(expected), FormattableString.Invariant($"{pair} V in ngspice, {got:G7} V here\n{text}"));
            }
        }

        /// <summary>
        /// [role-gecis] The written relay's contacts change as far apart as the model's: its armature's level climbs as 1 − e^(−t/τ) to
        /// the thresholds in the file, or falls as e^(−t/τ). (ngspice-47 solved the file with its coil switched on and off:
        /// 1.400 ms from the one contact to the other as it pulls, 1.414 ms as it lets go.)
        /// </summary>
        [Fact]
        public void AWrittenRelaysContactFliesFromSideToSide()
        {
            string text = SpiceExporter.ExportSpice(Reference("relay").Circuit, Library, out _);
            (double Shut, double Open) Level(string contact)
            {
                string model = text.Split('\n').Single(l => l.StartsWith(".model", StringComparison.Ordinal) && l.Contains(contact + " SW("));
                double Of(string name) => double.Parse(model.Split(new[] { ' ', '(', ')' }).Single(w => w.StartsWith(name + "=", StringComparison.Ordinal)).Split('=')[1], CultureInfo.InvariantCulture);
                return (Of("VT") + Of("VH"), Of("VT") - Of("VH"));
            }

            const double Tau = 8e-3, Flight = 1.4e-3;
            var (no, nc) = (Level("_NO"), Level("_NC"));   // NC's level is the armature's turned round
            Assert.Equal(Tau, -Tau * Math.Log(1 - no.Shut), 8);
            Assert.Equal(Tau - Flight, -Tau * Math.Log(1 + nc.Open), 8);
            Assert.Equal(Tau - Flight, -Tau * Math.Log(no.Open), 8);
            Assert.Equal(Tau, -Tau * Math.Log(-nc.Shut), 8);
        }

        [Fact]
        public void AnIslandWithoutAGroundIsReferredToNodeZero()
        {
            string text = SpiceExporter.ExportSpice(Circuit("a battery on its own", ("bat-9v", "", "P M"), ("resistor", "resistance=1k", "P M")), Library, out var left);
            Assert.Empty(left);
            Assert.Contains("* No ground net; reference: M -> node 0", text);
            Assert.Contains(text.Split('\n'), l => l == "R1 P 0 1000");
        }

        [Fact]
        public void TheApiWritesIt()
        {
            string folder = Directory.CreateTempSubdirectory("rw-spice").FullName;
            try
            {
                using var session = new ApiSession();
                JsonNode Ok(string method, string args)
                {
                    var answer = JsonNode.Parse(session.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = JsonNode.Parse(args) }.ToJsonString())!)!;
                    Assert.True(answer["error"] == null, method + ": " + answer["error"]?.ToJsonString());
                    return answer["result"]!;
                }

                Ok("circuit.new", """{"title":"motor"}""");
                Ok("circuit.edit", """
                    {"ops":[{"op":"add_part","part":"bat-9v"},{"op":"add_part","part":"resistor","params":{"resistance":"1k"}},{"op":"add_part","part":"motor-tt"},
                    {"op":"connect","a":"BT1.+","b":"R1.A","net":"VBAT"},{"op":"connect","a":"R1.B","b":"M1.A","net":"M"},{"op":"net","pins":["M1.B","BT1.-"],"name":"GND"}]}
                    """);
                var given = Ok("circuit.export_spice", "{}");
                Assert.Contains("R1 VBAT M 1000", (string)given["netlist"]!);
                Assert.Equal("M1", (string)given["left_out"]![0]!);
                string path = Path.Combine(folder, "motor.cir");
                var written = Ok("circuit.export_spice", new JsonObject { ["path"] = path }.ToJsonString());
                Assert.Equal(path, (string)written["path"]!);
                Assert.Null(written["netlist"]);
                Assert.Equal((string)given["netlist"]!, File.ReadAllText(path));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }
    }
}
