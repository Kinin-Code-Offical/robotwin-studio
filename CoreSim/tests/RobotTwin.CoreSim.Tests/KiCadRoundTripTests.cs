using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Pcb;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[kicad-kimlik] [kicad-ayna] A circuit written as a KiCad schematic and read back is the circuit that went out: its parts, what is set on them, and which pins meet.</summary>
    public class KiCadRoundTripTests
    {
        private static readonly string[] Names = { "A", "B", "SDA", "SCL", "+5V", "VCC", "GND", "net 1", "çıkış", "D0", "x/y", "a", "OUT\"1" };

        private readonly ITestOutputHelper _out;

        public KiCadRoundTripTests(ITestOutputHelper output) => _out = output;

        private static bool OnlyNamesANet(PartLibrary library, SchematicPart part) => library.Get(part.PartId).Symbol is SymbolKind.Ground or SymbolKind.PowerRail;

        private static KiCadSchematicImportResult ThereAndBack(Schematic circuit, PartLibrary library, Func<string, string>? edit = null)
        {
            edit ??= x => x;
            var files = circuit.Sheets.ToDictionary(x => KiCadExporter.SheetFileName(circuit, x), x => edit(KiCadExporter.ExportSchematic(circuit, library, "p", x.Uid)));
            return KiCadSchematicImport.Import(edit(KiCadExporter.ExportSchematic(circuit, library, "p", null)), library, f => files.TryGetValue(f, out var text) ? text : null);
        }

        /// <summary>Which pins meet, as text: every net of two or more pins, without the symbols that only name one.</summary>
        private static string Joined(IEnumerable<IEnumerable<string>> nets) =>
            string.Join("\n", nets.Select(n => n.Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList()).Where(n => n.Count > 1).Select(n => string.Join(" ", n)).OrderBy(x => x, StringComparer.Ordinal));

        private static string Joined(Schematic circuit, PartLibrary library)
        {
            var left = circuit.Parts.Where(p => OnlyNamesANet(library, p)).Select(p => p.RefDes).ToHashSet();
            return Joined(circuit.BuildNetlist(library).Nets.Select(n => n.Connections.Where(c => !left.Contains(c.RefDes)).Select(c => c.RefDes + "." + c.Pin)));
        }

        private static string Parts(Schematic circuit, PartLibrary library) =>
            string.Join("\n", circuit.Parts.Where(p => !OnlyNamesANet(library, p)).OrderBy(p => p.RefDes, StringComparer.Ordinal)
                .Select(p => $"{p.RefDes} {p.PartId} {p.PresetId} {p.Rotation} {p.Mirror} {string.Join("; ", p.Parameters.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + "=" + x.Value))}"));

        /// <summary>A drawing of random parts, turned and mirrored, joined by random wires and names, on up to four sheets.</summary>
        private static Schematic Random(int seed, PartLibrary library, bool sheets)
        {
            var random = new Random(seed);
            var circuit = new Schematic { Title = "t" + seed };
            var places = new List<string?> { null };
            for (int k = sheets ? random.Next(1, 4) : 0; k > 0; k--)
            {
                var sheet = new SchematicSheet { Name = "Sayfa " + places.Count, Sheet = places[random.Next(places.Count)], Position = new GridPoint(100 + 20 * places.Count, 10) };
                for (int i = 0; i < 2; i++) sheet.Pins.Add(new SheetPin { Name = Names[random.Next(Names.Length)] + i, Position = new GridPoint(sheet.Position.X, sheet.Position.Y + 1 + 2 * i) });
                circuit.Sheets.Add(sheet);
                places.Add(sheet.Uid);
                foreach (var pin in sheet.Pins) circuit.Labels.Add(new NetLabel { Name = pin.Name, Hierarchical = true, Sheet = sheet.Uid, Position = new GridPoint(2 * circuit.Labels.Count, -20) });
            }

            int parts = random.Next(3, 13);
            for (int i = 0; i < parts; i++)
            {
                var part = circuit.AddPart(library, library.Presets[random.Next(library.Presets.Count)].Id, new GridPoint(random.Next(0, 60), random.Next(0, 40)), 90 * random.Next(4));
                part.Mirror = random.Next(3) == 0;
                part.Sheet = places[random.Next(places.Count)];
                if (random.Next(3) == 0) part.Parameters["not"] = "a=1; \"b\" ç\\d";
            }

            var points = circuit.PinPositions(library).Select(x => (x.Part.Sheet, x.Position)).ToList();
            foreach (var sheet in circuit.Sheets)
            foreach (var pin in sheet.Pins)
                for (int i = 0; i < 4; i++) points.Add((sheet.Sheet, pin.Position));
            foreach (var label in circuit.Labels)
                for (int i = 0; i < 4; i++) points.Add((label.Sheet, label.Position));

            for (int i = 0; i < parts * 2 && points.Count > 0; i++)
            {
                var a = points[random.Next(points.Count)];
                var there = points.Where(x => x.Sheet == a.Sheet).ToList();
                var b = there[random.Next(there.Count)];
                if (a.Position.Equals(b.Position)) continue;
                var corner = random.Next(2) == 0 ? new GridPoint(a.Position.X, b.Position.Y) : new GridPoint(b.Position.X, a.Position.Y);
                circuit.AddWire(new[] { a.Position, corner, b.Position }.Distinct().ToArray()).Sheet = a.Sheet;
            }

            for (int i = random.Next(0, 8); i > 0 && points.Count > 0; i--)
            {
                var (sheet, at) = points[random.Next(points.Count)];
                circuit.Labels.Add(new NetLabel { Name = Names[random.Next(Names.Length)], Position = at, Sheet = sheet, Global = random.Next(4) == 0 });
            }

            return circuit;
        }

        [Fact]
        public void EveryPartOfTheCatalogueComesBackAsItself()
        {
            var library = PartLibrary.Default;
            int parts = 0;
            foreach (var preset in library.Presets)
            {
                var circuit = new Schematic();
                var part = circuit.AddPart(library, preset.Id, new GridPoint(10, 10));
                if (OnlyNamesANet(library, part)) continue;
                parts++;
                Assert.Equal(Parts(circuit, library), Parts(ThereAndBack(circuit, library).Schematic, library));
            }

            _out.WriteLine($"{parts} parts");
            Assert.True(parts > 300, $"only {parts} parts");
        }

        [Fact]
        public void RandomCircuitsComeBackAsTheyWere()
        {
            var library = PartLibrary.Default;
            for (int seed = 0; seed < 150; seed++)
            {
                var circuit = Random(seed, library, seed % 3 == 2);
                var back = ThereAndBack(circuit, library);
                Assert.True(Parts(circuit, library) == Parts(back.Schematic, library), $"seed {seed}: the parts differ\n{Parts(circuit, library)}\n\n{Parts(back.Schematic, library)}");
                var left = circuit.Parts.Where(p => OnlyNamesANet(library, p)).Select(p => p.RefDes).ToHashSet();
                string sent = Joined(circuit, library);
                string read = Joined(back.Design.Nets.Select(n => n.Nodes.Where(x => !left.Contains(x.Reference)).Select(x => x.Reference + "." + x.PinName)));
                Assert.True(sent == read, $"seed {seed}: the file joins other pins\n{sent}\n\n{read}");
                string returned = Joined(back.Schematic, library);
                Assert.True(sent == returned, $"seed {seed}: the imported circuit joins other pins\n{sent}\n\n{returned}");
            }
        }

        /// <summary>A diode, a transistor and an op-amp each stand all eight ways, each pin on a net of its own: KiCad mirrors after turning, we before.</summary>
        private static Schematic EveryWay(PartLibrary library)
        {
            var circuit = new Schematic();
            int row = 0;
            foreach (string part in new[] { "diode", "npn", "opamp" })
            {
                for (int way = 0; way < 8; way++)
                {
                    var one = circuit.AddPart(library, library.Presets.First(p => p.PartId == part).Id, new GridPoint(20 + 30 * way, 20 + 30 * row), 90 * (way % 4));
                    one.Mirror = way >= 4;
                    foreach (var (_, pin, at) in circuit.PinPositions(library).Where(x => x.Part == one).Select(x => (x.Part, x.Pin, x.Position)).ToList())
                        circuit.Labels.Add(new NetLabel { Name = one.RefDes + "_" + pin.Name.Replace('+', 'P').Replace('-', 'N'), Position = at });
                }

                row++;
            }

            return circuit;
        }

        [Fact]
        public void AMirroredPartGoesOutTheWayItStands()
        {
            var library = PartLibrary.Default;
            var circuit = EveryWay(library);
            var design = KiCadSchematicImport.Read(KiCadExporter.ExportSchematic(circuit, library, "p"), _ => null);
            int pins = 0;
            foreach (var net in circuit.BuildNetlist(library).Nets)
            foreach (var c in net.Connections)
            {
                pins++;
                Assert.Contains(design.Nets.Single(n => n.Name.TrimStart('/') == net.Name).Nodes, x => x.Reference == c.RefDes && x.PinName == c.Pin);
            }

            Assert.True(pins >= 8 * (2 + 3 + 3), $"{pins} pins");
        }

        [KiCadFact]
        public void KiCadItselfJoinsTheSamePinsOfAMirroredPart()
        {
            var library = PartLibrary.Default;
            var circuit = EveryWay(library);
            string dir = Directory.CreateTempSubdirectory("robotwin-kicad-way").FullName;
            try
            {
                File.WriteAllText(Path.Combine(dir, "p.kicad_sch"), KiCadExporter.ExportSchematic(circuit, library, "p"));
                using (var p = Process.Start(new ProcessStartInfo(KiCadSchematicImportTests.KiCadCli!, $"sch export netlist --format kicadsexpr -o \"{Path.Combine(dir, "p.net")}\" \"{Path.Combine(dir, "p.kicad_sch")}\"")
                       { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!)
                {
                    p.StandardOutput.ReadToEnd();
                    p.WaitForExit(120000);
                }

                var nets = SExpression.Parse(File.ReadAllText(Path.Combine(dir, "p.net"))).Child("nets")!.Children("net").ToList();
                foreach (var net in circuit.BuildNetlist(library).Nets)
                foreach (var c in net.Connections)
                {
                    var theirs = nets.Single(n => (n.ChildText("name") ?? string.Empty).TrimStart('/') == net.Name);
                    // KiCad says "K_1" for a pin whose name others may share
                    Assert.Contains(theirs.Children("node"), n => n.ChildText("ref") == c.RefDes && (n.ChildText("pinfunction") is { } name && (name == c.Pin || name == c.Pin + "_" + n.ChildText("pin"))));
                }
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        [Fact]
        public void WhatWasChangedInKiCadIsTakenOver()
        {
            var library = PartLibrary.Default;
            var circuit = new Schematic();
            var part = circuit.AddPart(library, library.Presets.First(p => p.PartId == "resistor").Id, new GridPoint(10, 10));
            string value = circuit.ResolveParameters(library, part)["resistance"];
            var back = ThereAndBack(circuit, library, text => text.Replace($"(property \"Value\" \"{value}\"", "(property \"Value\" \"123\""));
            var changed = back.Schematic.FindPart(part.RefDes)!;
            Assert.Equal(part.PresetId, changed.PresetId);
            Assert.Equal("123", back.Schematic.ResolveParameters(library, changed)["resistance"]);
            Assert.Contains(back.Report, x => x.Contains("123", StringComparison.Ordinal));
        }

        /// <summary>[kicad-parite] What KiCad's check of a board against its schematic compares: each footprint's symbol, by its place among the sheets, and its description; a part of another board is not of this one.</summary>
        [Fact]
        public void TheBoardFileNamesItsSymbols()
        {
            var library = PartLibrary.Default;
            var circuit = new Schematic { Title = "two boards" };
            var sheet = new SchematicSheet { Name = "Motor", Position = new GridPoint(60, 10) };
            circuit.Sheets.Add(sheet);
            string resistor = library.Presets.First(p => p.PartId == "resistor").Id;
            var here = circuit.AddPart(library, resistor, new GridPoint(10, 10));
            var below = circuit.AddPart(library, resistor, new GridPoint(10, 10));
            below.Sheet = sheet.Uid;
            var elsewhere = circuit.AddPart(library, resistor, new GridPoint(30, 10));
            elsewhere.BoardName = "Front panel";

            var files = KiCadExporter.GenerateProject(circuit, library, BoardDocument.Synchronize(circuit, library), "p");
            var root = SExpression.Parse(files["p/p.kicad_sch"]);
            var sub = SExpression.Parse(files["p/" + KiCadExporter.SheetFileName(circuit, sheet)]);
            var symbols = new Dictionary<string, (string Path, string Description, bool OnBoard)>();
            foreach (var (file, path) in new[] { (root, "/"), (sub, "/" + root.Child("sheet")!.ChildText("uuid") + "/") })
            foreach (var symbol in file.Children("symbol"))
                symbols[Field(symbol, "Reference")] = (path + symbol.ChildText("uuid"), Field(symbol, "Description"), symbol.ChildText("on_board") == "yes");
            var footprints = SExpression.Parse(files["p/p.kicad_pcb"]).Children("footprint").ToDictionary(f => Field(f, "Reference"));

            Assert.Equal(new[] { here.RefDes, below.RefDes }.OrderBy(x => x), footprints.Keys.OrderBy(x => x));
            Assert.False(symbols[elsewhere.RefDes].OnBoard);
            foreach (var (reference, footprint) in footprints)
            {
                Assert.True(symbols[reference].OnBoard);
                Assert.Equal(symbols[reference].Path, footprint.ChildText("path"));
                Assert.Equal(symbols[reference].Description, Field(footprint, "Description"));
            }

            static string Field(SExpression node, string name) => node.Children("property").Single(p => p.Text(1) == name).Text(2)!;
        }

        [Fact]
        public void ADrawingKeepsItsLayout()
        {
            var library = PartLibrary.Default;
            var circuit = new Schematic();
            var random = new Random(4);
            for (int i = 0; i < 20; i++)
            {
                string id = new[] { "resistor", "diode", "npn", "opamp" }[i % 4];
                circuit.AddPart(library, library.Presets.First(p => p.PartId == id).Id, new GridPoint(40 * (i % 5) + random.Next(8), 30 * (i / 5) + random.Next(6)));
            }

            // our own drawing: every part where it was
            var own = ThereAndBack(circuit, library).Schematic;
            var first = circuit.Parts[0];
            var firstBack = own.FindPart(first.RefDes)!;
            foreach (var part in circuit.Parts)
            {
                var there = own.FindPart(part.RefDes)!;
                Assert.Equal(part.Position.X - first.Position.X, there.Position.X - firstBack.Position.X, 6);
                Assert.Equal(part.Position.Y - first.Position.Y, there.Position.Y - firstBack.Position.Y, 6);
            }

            // a drawing of another hand (without our fields): larger, as our symbols are, and in the same proportions
            var other = ThereAndBack(circuit, library, text => Regex.Replace(text, "\\(property \"RobotWin\\.", "(property \"Other.")).Schematic;
            var ratios = new List<double>();
            foreach (var a in circuit.Parts)
            foreach (var b in circuit.Parts)
            {
                if (string.CompareOrdinal(a.RefDes, b.RefDes) >= 0 || other.FindPart(a.RefDes) is not { } p || other.FindPart(b.RefDes) is not { } q) continue;
                ratios.Add(Distance(p.Position, q.Position) / Distance(a.Position, b.Position));
            }

            _out.WriteLine($"{ratios.Count} distances, {ratios.Min():0.00}–{ratios.Max():0.00} times as far");
            Assert.True(ratios.Count > 100, $"{ratios.Count} distances");
            Assert.True(ratios.Max() / ratios.Min() < 1.15, $"{ratios.Min():0.00}–{ratios.Max():0.00} times as far");
        }

        private static double Distance(GridPoint a, GridPoint b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
    }
}
