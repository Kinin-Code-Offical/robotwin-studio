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
    /// [sayfa-api] Sub-sheets through the API: a design of several sheets built from nothing, and random edits of random designs. What
    /// joins the pins is the judge: a sheet, a sheet's pin or a part moved, renamed or put on another sheet leaves every net as it was;
    /// one taken off parts what it joined and nothing else.
    /// </summary>
    public class ApiSheetTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public ApiSheetTests(ITestOutputHelper output) => _out = output;

        private static JsonObject Send(ApiSession s, string method, JsonObject? p = null) =>
            JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = p ?? new JsonObject() }.ToJsonString())!)!.AsObject();

        private static JsonNode Ok(ApiSession s, string method, JsonObject? p = null)
        {
            var r = Send(s, method, p);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static JsonObject Ops(string ops) => new JsonObject { ["ops"] = JsonNode.Parse(ops) };

        private static string Refused(ApiSession s, string ops)
        {
            string before = Ok(s, "circuit.netlist").ToJsonString();
            var r = Send(s, "circuit.edit", Ops(ops));
            Assert.True(r["error"] != null, "taken: " + ops);
            Assert.Equal(before, Ok(s, "circuit.netlist").ToJsonString());
            return (string)r["error"]!["message"]!;
        }

        private static Schematic SavedOf(ApiSession s)
        {
            string file = Path.Combine(Path.GetTempPath(), "rw-sayfa-" + Guid.NewGuid().ToString("N") + ".rwproj");
            Ok(s, "circuit.save", new JsonObject { ["path"] = file });
            try
            {
                return ProjectPackage.Load(file).Schematic;
            }
            finally
            {
                File.Delete(file);
            }
        }

        private static List<string> Groups(Schematic doc, Func<string, bool>? keep = null) => doc.BuildNetlist(Lib).Nets.Select(n => n.Connections.Select(c => c.ToString()).Where(p => keep == null || keep(p)).OrderBy(p => p, StringComparer.Ordinal).ToList())
            .Where(g => g.Count > 0).Select(g => string.Join(" ", g)).OrderBy(g => g, StringComparer.Ordinal).ToList();

        /// <summary>A divider whose lower half is on a sub-sheet, below a pin; its middle is read there.</summary>
        private const string Divider = @"[
            {""op"":""add_part"",""part"":""bat-9v"",""ref"":""BT1""}, {""op"":""add_part"",""part"":""resistor"",""ref"":""R1"",""params"":{""resistance"":1000}}, {""op"":""add_part"",""part"":""gnd"",""ref"":""G1""},
            {""op"":""connect"",""a"":""BT1.+"",""b"":""R1.A"",""net"":""VIN""}, {""op"":""connect"",""a"":""BT1.-"",""b"":""G1.GND""},
            {""op"":""sheet"",""name"":""Lower""},
            {""op"":""add_part"",""part"":""resistor"",""ref"":""R2"",""sheet"":""Lower"",""params"":{""resistance"":2000}}, {""op"":""add_part"",""part"":""gnd"",""ref"":""G2"",""sheet"":""Lower""},
            {""op"":""connect"",""a"":""R2.B"",""b"":""G2.GND""},
            {""op"":""sheet_pin"",""sheet"":""Lower"",""name"":""IN"",""inside"":[""R2.A""]},
            {""op"":""connect"",""a"":""R1.B"",""b"":""Lower.IN"",""net"":""MID""}]";

        [Fact]
        public void ADesignOfTwoSheetsIsBuiltAndRuns()
        {
            using var s = new ApiSession();
            Ok(s, "circuit.new");
            var r = Ok(s, "circuit.edit", Ops(Divider));
            var sheet = r["sheets"]!.AsArray().Single()!;
            Assert.Equal("Lower", (string)sheet["name"]!);
            Assert.Equal("/Lower/", (string)sheet["path"]!);
            Assert.Equal(new[] { "R2", "G2" }, sheet["parts"]!.AsArray().Select(x => (string)x!));
            var pin = sheet["pins"]!.AsArray().Single()!;
            Assert.Equal("input", (string)pin["shape"]!);
            Assert.Equal("MID", (string)pin["net"]!);
            Assert.Equal("Lower", (string)r["parts"]!.AsArray().Single(p => (string)p!["ref"]! == "R2")!["sheet"]!);
            Assert.False(r["parts"]!.AsArray().Single(p => (string)p!["ref"]! == "R1")!.AsObject().ContainsKey("sheet"));
            Assert.DoesNotContain(r["erc"]!.AsArray(), v => ((string)v!["code"]!).Contains("sheet") || ((string)v["code"]!).Contains("hier"));

            Ok(s, "circuit.run");
            Ok(s, "sim.step", new JsonObject { ["duration"] = 0.01 });
            double vin = (double)Ok(s, "circuit.voltage", new JsonObject { ["node"] = "VIN" })!, mid = (double)Ok(s, "circuit.voltage", new JsonObject { ["node"] = "MID" })!;
            Assert.True(vin > 8);
            Assert.Equal(vin * 2 / 3, mid, 4);   // (the two resistors warm each a little)

            // the same joined through a KiCad project's files
            var doc = SavedOf(s);
            var files = Pcb.KiCadExporter.GenerateProject(doc, Lib, Pcb.BoardDocument.Synchronize(doc, Lib), "two");
            Assert.Contains("two/Lower.kicad_sch", files.Keys);
            var back = KiCadSchematicImport.Import(files["two/two.kicad_sch"], Lib, name => files.TryGetValue("two/" + Path.GetFileName(name), out var t) ? t : null).Schematic;
            Assert.Equal(Groups(doc), Groups(back));
        }

        [Fact]
        public void ASheetsPinIsRenamedMovedAndTakenOff()
        {
            using var s = new ApiSession();
            Ok(s, "circuit.new");
            var was = Ok(s, "circuit.edit", Ops(Divider));
            var r = Ok(s, "circuit.edit", Ops(@"[{""op"":""sheet_pin"",""sheet"":""lower"",""name"":""in"",""new_name"":""TOP"",""shape"":""bidirectional"",""x"":1000,""y"":3},
                {""op"":""sheet"",""name"":""Lower"",""new_name"":""Alt taraf"",""width"":20,""height"":10}]"));
            var pin = r["sheets"]![0]!["pins"]!.AsArray().Single()!;
            Assert.Equal(new[] { "TOP", "bidirectional", "MID" }, new[] { (string)pin["name"]!, (string)pin["shape"]!, (string)pin["net"]! });
            Assert.Equal((double)r["sheets"]![0]!["x"]! + 20, (double)pin["x"]!);   // on the right edge, wherever that is now
            Assert.Equal(was["nets"]!.ToJsonString(), r["nets"]!.ToJsonString());
            Assert.All(SavedOf(s).Labels.Where(l => l.Hierarchical), l => Assert.Equal(("TOP", LabelShape.Bidirectional), (l.Name, l.Shape)));

            r = Ok(s, "circuit.edit", Ops(@"[{""op"":""disconnect"",""pin"":""Alt taraf.TOP""}]"));
            Assert.NotEqual("MID", (string?)r["sheets"]![0]!["pins"]![0]!["net"]);
            Assert.Contains(r["erc"]!.AsArray(), v => (string?)v!["ref"] == "R1" || (string?)v["net"] == "MID");
            r = Ok(s, "circuit.edit", Ops(@"[{""op"":""net"",""pin"":""Alt taraf.TOP"",""name"":""MID""}]"));
            Assert.Equal(new[] { "R1.B", "R2.A" }, r["nets"]!.AsArray().Single(x => (string)x!["name"]! == "MID")!["pins"]!.AsArray().Select(x => (string)x!));

            r = Ok(s, "circuit.edit", Ops(@"[{""op"":""sheet_pin"",""sheet"":""Alt taraf"",""name"":""TOP"",""remove"":true}]"));
            Assert.Empty(r["sheets"]![0]!["pins"]!.AsArray());
            Assert.DoesNotContain(SavedOf(s).Labels, l => l.Hierarchical);
            r = Ok(s, "circuit.edit", Ops(@"[{""op"":""remove_sheet"",""name"":""Alt taraf""}]"));
            Assert.Equal(new[] { "R2", "G2" }, r["results"]![0]!["parts"]!.AsArray().Select(x => (string)x!));
            Assert.Equal(3, r["parts"]!.AsArray().Count);
            Ok(s, "edit.undo");
            Assert.Equal(5, Ok(s, "circuit.netlist")["parts"]!.AsArray().Count);
        }

        [Fact]
        public void WhatCannotBeIsRefused()
        {
            using var s = new ApiSession();
            Ok(s, "circuit.new");
            Ok(s, "circuit.edit", Ops(Divider));
            Ok(s, "circuit.edit", Ops(@"[{""op"":""sheet"",""name"":""Inner"",""sheet"":""Lower""},{""op"":""sheet_pin"",""sheet"":""Lower"",""name"":""OUT"",""shape"":""output""}]"));
            Assert.Contains("on a sheet below it", Refused(s, @"[{""op"":""sheet"",""name"":""Lower"",""sheet"":""Inner""}]"));
            Assert.Contains("another sheet's name", Refused(s, @"[{""op"":""sheet"",""name"":""Inner"",""new_name"":""LOWER""}]"));
            Assert.Contains("another pin of Lower", Refused(s, @"[{""op"":""sheet_pin"",""sheet"":""Lower"",""name"":""OUT"",""new_name"":""in""}]"));
            Assert.Contains("not on the sheet Lower", Refused(s, @"[{""op"":""sheet_pin"",""sheet"":""Lower"",""name"":""OUT"",""inside"":[""R1.A""]}]"));
            Assert.Contains("short", Refused(s, @"[{""op"":""net"",""pin"":""Lower.OUT"",""name"":""5V""},{""op"":""sheet_pin"",""sheet"":""Lower"",""name"":""OUT"",""inside"":[""R2.B""]}]"));
            Assert.Contains("its pins: IN, OUT", Refused(s, @"[{""op"":""connect"",""a"":""R1.A"",""b"":""Lower.X""}]"));
            Assert.Contains("Lower", Refused(s, @"[{""op"":""add_part"",""part"":""resistor"",""sheet"":""Lowr""}]"));
            Assert.Contains("past that edge", Refused(s, @"[{""op"":""sheet_pin"",""sheet"":""Lower"",""name"":""IN"",""y"":7},{""op"":""sheet"",""name"":""Lower"",""height"":3}]"));
            Assert.Contains("would sit on", Refused(s, @"[{""op"":""sheet_pin"",""sheet"":""Lower"",""name"":""IN2"",""x"":0,""y"":1}]"));
        }

        /// <summary>
        /// A label that leads a net out of its sheet, or ties two names, goes to another of the net's pins when the pin it stood on leaves:
        /// it went with the pin, and the rest of the net was cut off from the sheet above.
        /// </summary>
        [Theory]
        [InlineData(@"{""op"":""remove"",""ref"":""R2""}")]
        [InlineData(@"{""op"":""disconnect"",""pin"":""R2.A""}")]
        [InlineData(@"{""op"":""set"",""ref"":""R2"",""sheet"":null}")]
        public void TheRestOfANetIsStillLedOutWhenThePinThatCarriedItsLabelLeaves(string op)
        {
            using var s = new ApiSession();
            Ok(s, "circuit.new");
            Ok(s, "circuit.edit", Ops(Divider));
            Ok(s, "circuit.edit", Ops(@"[{""op"":""add_part"",""part"":""resistor"",""ref"":""R3"",""sheet"":""Lower""},{""op"":""connect"",""a"":""R3.A"",""b"":""R2.A""}]"));
            var r = Ok(s, "circuit.edit", Ops("[" + op + "]"));
            var mid = r["nets"]!.AsArray().Single(n => (string)n!["name"]! == "MID")!["pins"]!.AsArray().Select(x => (string)x!).ToList();
            Assert.Contains("R1.B", mid);
            Assert.Contains("R3.A", mid);
        }

        /// <summary>A random design of the wired hunt's kind with its sub-sheet, a sheet below or beside that, and a pin or two more.</summary>
        private static Schematic Design(Random r)
        {
            Schematic doc;
            do doc = ApiWiredCircuitTests.Drawn(r, Lib);
            while (doc.Sheets.Count == 0);
            var sub = doc.Sheets[0];
            var inner = new SchematicSheet { Uid = "inner", Name = "Inner", Sheet = r.Next(2) == 0 ? sub.Uid : null, Position = new GridPoint(90, 40), Pins = { new SheetPin { Name = "A", Position = new GridPoint(90, 42) } } };
            doc.Sheets.Add(inner);
            sub.Pins.Add(new SheetPin { Name = "OUT", Position = new GridPoint(102, 5), Shape = LabelShape.Output });
            for (int i = 0; i < 3; i++) doc.AddPart(Lib, "resistor", new GridPoint(i * 18, 0)).Sheet = inner.Uid;
            var pins = doc.PinPositions(Lib).ToList();
            void Port(SchematicSheet h, string name)
            {
                var inside = pins.Where(x => x.Part.Sheet == h.Uid).ToList();
                doc.Labels.Add(new NetLabel { Name = name, Position = inside[r.Next(inside.Count)].Position, Sheet = h.Uid, Hierarchical = true });
            }

            Port(inner, "A");
            if (r.Next(2) == 0) Port(inner, "A");
            if (r.Next(2) == 0) Port(sub, "OUT");
            foreach (var (h, at) in new[] { (inner, new GridPoint(90, 42)), (sub, new GridPoint(102, 5)) })
            {
                var beside = pins.Where(x => x.Part.Sheet == h.Sheet).ToList();
                if (beside.Count == 0 || r.Next(4) == 0) continue;
                var w = new SchematicWire { Points = { at }, Sheet = h.Sheet };
                w.Points.AddRange(SchematicEditing.Route(at, beside[r.Next(beside.Count)].Position, WireMode.Orthogonal, r.Next(2) == 0));
                doc.Wires.Add(w);
            }

            return doc;
        }

        private static int Scale => int.TryParse(Environment.GetEnvironmentVariable("ROBOTWIN_HUNT"), out int n) ? n : 1;

        [Fact]
        public void RandomEditsOfRandomSheetsJoinAndPartWhatTheySay()
        {
            string file = Path.Combine(Path.GetTempPath(), "rw-sayfa-" + Guid.NewGuid().ToString("N") + ".rwproj");
            var tally = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var example = new SortedDictionary<string, string>(StringComparer.Ordinal);
            var wrong = new List<string>();
            try
            {
                for (int seed = 1; seed <= 40 * Scale; seed++)
                {
                    var r = new Random(seed);
                    new ProjectPackage().WithSchematic(Design(r)).Save(file);
                    for (int t = 0; t < 22; t++)
                    {
                        var doc = ProjectPackage.Load(file).Schematic;   // what the judge changes
                        using var s = new ApiSession();
                        var before = Ok(s, "circuit.open", new JsonObject { ["path"] = file });
                        var h = doc.Sheets[r.Next(2)];
                        var port = h.Pins[r.Next(h.Pins.Count)];
                        var part = doc.Parts[r.Next(doc.Parts.Count)];
                        var all = doc.BuildNetlist(Lib);
                        var pins = all.Nets.SelectMany(n => n.Connections).Select(c => c.ToString()).ToList();
                        string who = h.Name + "." + port.Name, pin = pins[r.Next(pins.Count)];
                        JsonObject op;
                        string kind;
                        Func<List<string>> want = () => WiredEditing.Members(doc, Lib);   // most leave everything as it was
                        Func<Schematic, List<string>> has = d => WiredEditing.Members(d, Lib);
                        bool shorts = false;
                        // the port led apart: outside nothing of it is left, inside all of it
                        void Apart() => port.Position = new GridPoint(5000, 5000);
                        switch (t % 11)
                        {
                            case 0:
                            {
                                var to = new[] { null, "Sub", "Inner" }.Where(x => x != (part.Sheet == null ? null : doc.FindSheet(part.Sheet)!.Name)).ToList();
                                (kind, op) = ("a part to another sheet", new JsonObject { ["op"] = "set", ["ref"] = part.RefDes, ["sheet"] = to[r.Next(to.Count)] });
                                break;
                            }
                            case 1:
                                (kind, op) = ("a sheet moved", new JsonObject { ["op"] = "sheet", ["name"] = h.Name, ["x"] = h.Position.X + r.Next(-6, 7), ["y"] = h.Position.Y + r.Next(-6, 7) });
                                break;
                            case 2:
                                (kind, op) = ("a sheet sized", new JsonObject { ["op"] = "sheet", ["name"] = h.Name, ["width"] = 8 + r.Next(12), ["height"] = 6 + r.Next(12) });
                                break;
                            case 3:
                                (kind, op) = ("a sheet on another", new JsonObject { ["op"] = "sheet", ["name"] = "Inner", ["sheet"] = doc.Sheets[1].Sheet == null ? "Sub" : null });
                                break;
                            case 4:
                                (kind, op) = ("a pin moved", new JsonObject { ["op"] = "sheet_pin", ["sheet"] = h.Name, ["name"] = port.Name, ["x"] = h.Position.X + r.Next(13), ["y"] = h.Position.Y + r.Next(9) });
                                break;
                            case 5:
                                (kind, op) = ("a pin renamed", new JsonObject { ["op"] = "sheet_pin", ["sheet"] = h.Name, ["name"] = port.Name, ["new_name"] = new[] { "5V", "SIG", "N1", "Q" }[r.Next(4)] });
                                port.Name = (string)op["new_name"]!;
                                foreach (var l in doc.Labels.Where(l => l.Hierarchical && l.Sheet == h.Uid && l.Name == (string)op["name"]!)) l.Name = port.Name;
                                break;
                            case 6:
                                (kind, op) = ("a pin taken off", new JsonObject { ["op"] = "sheet_pin", ["sheet"] = h.Name, ["name"] = port.Name, ["remove"] = true });
                                Apart();
                                (want, has) = (() => Groups(doc), d => Groups(d));
                                break;
                            case 7:
                                (kind, op) = ("a pin set free", new JsonObject { ["op"] = "disconnect", ["pin"] = who });
                                Apart();
                                break;
                            case 8:
                            {
                                string? Own(Net? n) => n != null && !n.IsAutoNamed && !n.IsPortNamed && !System.Text.RegularExpressions.Regex.IsMatch(n.Name, @"^(/.*/)?N\d+$") ? n.Name : null;
                                var (a, b) = (all.SheetPinNets[port], all.NetOf(pin.Split('.')[0], pin.Split('.')[1]));
                                shorts = Own(a) != null && Own(b) != null && Own(a) != Own(b);
                                (kind, op) = ("a pin joined", new JsonObject { ["op"] = "connect", ["a"] = who, ["b"] = pin });
                                var was = WiredEditing.Members(doc, Lib);
                                string me = h.Uid + "/" + port.Name;
                                want = () =>
                                {
                                    var one = was.Where(g => g.Split(' ').Any(x => x == me || x == pin)).ToList();
                                    return was.Except(one).Append(string.Join(" ", one.SelectMany(g => g.Split(' ')).OrderBy(x => x, StringComparer.Ordinal))).OrderBy(g => g, StringComparer.Ordinal).ToList();
                                };
                                break;
                            }
                            case 9:
                            {
                                (kind, op) = ("a sheet taken off", new JsonObject { ["op"] = "remove_sheet", ["name"] = h.Name });
                                doc.RemoveSheet(h);
                                (want, has) = (() => Groups(doc), d => Groups(d));
                                break;
                            }
                            default:
                                (kind, op) = ("a part taken out", new JsonObject { ["op"] = "remove", ["ref"] = part.RefDes });
                                if (Lib.Get(part.PartId).Symbol is SymbolKind.Ground or SymbolKind.PowerRail) continue;   // what it joined by its name goes with it
                                (want, has) = (() => Groups(doc, p => !p.StartsWith(part.RefDes + ".", StringComparison.Ordinal)), d => Groups(d));
                                break;
                        }

                        string text = "seed " + seed + " " + op.ToJsonString();
                        void Count(string what, string? about = null)
                        {
                            tally[kind + ": " + what] = tally.TryGetValue(kind + ": " + what, out int c) ? c + 1 : 1;
                            if (about != null) example.TryAdd(kind + ": " + what, about);
                            if (what.StartsWith("WRONG", StringComparison.Ordinal)) wrong.Add(kind + " " + about);
                        }

                        var answer = Send(s, "circuit.edit", new JsonObject { ["ops"] = new JsonArray(op.DeepClone()) });
                        if (answer["error"] != null)
                        {
                            Assert.NotEqual("internal", (string?)answer["error"]!["data"]?["reason"]);
                            Assert.Equal(before.ToJsonString(), Ok(s, "circuit.netlist").ToJsonString());
                            Count(shorts ? "refused (a short)" : "refused", text + " " + answer["error"]!["message"]);
                            continue;
                        }

                        var (now, should) = (has(SavedOf(s)), want());
                        if (shorts) Count("WRONG (a short)", text);
                        else if (now.SequenceEqual(should)) Count("right");
                        else Count("WRONG", text + "\n    want " + string.Join(" | ", should.Except(now)) + "\n    now  " + string.Join(" | ", now.Except(should)));
                    }
                }
            }
            finally
            {
                File.Delete(file);
            }

            foreach (var kv in tally) _out.WriteLine(kv.Key + " " + kv.Value.ToString(CultureInfo.InvariantCulture) + (example.TryGetValue(kv.Key, out var e) ? "   " + e : ""));
            Assert.True(wrong.Count == 0, wrong.Count + " wrong:\n" + string.Join("\n", wrong.Take(6)));
        }
    }
}
