using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [sema-api] A design's alternatives, its electrical rules, its parts list, its numbering, its net classes, notes and drawings
    /// through the API: what is set is read back, acts, and is all there is (a second draft built from the readings is the same).
    /// </summary>
    public class ApiDesignTests : IDisposable
    {
        private static PartLibrary Lib => PartLibrary.Default;
        private readonly ITestOutputHelper _out;
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "rw-sema-" + Guid.NewGuid().ToString("N"));

        public ApiDesignTests(ITestOutputHelper output)
        {
            _out = output;
            Directory.CreateDirectory(_dir);
        }

        public void Dispose() => Directory.Delete(_dir, true);

        private static JsonObject Raw(ApiSession s, string method, JsonNode? p = null) =>
            (JsonObject)JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = p ?? new JsonObject() }.ToJsonString())!)!;

        private static JsonNode? Call(ApiSession s, string method, string p = "{}")
        {
            var r = Raw(s, method, JsonNode.Parse(p));
            Assert.True(r["error"] == null, method + " " + p + ": " + r["error"]?.ToJsonString());
            return r["result"];
        }

        private static JsonArray Edit(ApiSession s, params string[] ops) => (JsonArray)Call(s, "circuit.edit", "{\"ops\":[" + string.Join(",", ops) + "]}")!["results"]!;

        private static string Refused(ApiSession s, string op)
        {
            var r = Raw(s, "circuit.edit", JsonNode.Parse("{\"ops\":[" + op + "]}"));
            Assert.True(r["error"] != null, op + " was taken");
            return (string)r["error"]!["message"]!;
        }

        private Schematic Saved(ApiSession s)
        {
            string path = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".rwproj");
            Call(s, "circuit.save", new JsonObject { ["path"] = path }.ToJsonString());
            return ProjectPackage.Load(path).Schematic;
        }

        private static ApiSession Divider()
        {
            var s = new ApiSession();
            Call(s, "circuit.new", "{\"title\":\"divider\"}");
            Edit(s, "{\"op\":\"add_part\",\"part\":\"dc-source\",\"params\":{\"voltage\":10,\"rs\":0}}", "{\"op\":\"add_part\",\"part\":\"resistor\",\"params\":{\"resistance\":\"1k\"}}",
                "{\"op\":\"add_part\",\"part\":\"resistor\",\"params\":{\"resistance\":\"1k\"}}", "{\"op\":\"add_part\",\"part\":\"resistor\",\"params\":{\"resistance\":\"2k\"}}");
            var pins = (JsonArray)Call(s, "circuit.netlist")!["parts"]!;
            string[] Of(string r) => ((JsonObject)pins.Single(p => (string)p!["ref"]! == r)!["pins"]!).Select(x => r + "." + x.Key).ToArray();
            Edit(s, Net("IN", Of("V1")[0], Of("R1")[0]), Net("OUT", Of("R1")[1], Of("R2")[0], Of("R3")[0]), Net("GND", Of("V1")[1], Of("R2")[1], Of("R3")[1]));
            return s;
        }

        private static string Net(string name, params string[] pins) => "{\"op\":\"net\",\"name\":\"" + name + "\",\"pins\":[" + string.Join(",", pins.Select(p => "\"" + p + "\"")) + "]}";

        private static double Out(ApiSession s)
        {
            var r = Call(s, "circuit.dc_sweep", "{\"source\":\"V1\",\"from\":0,\"to\":10,\"points\":2,\"nets\":[\"OUT\"]}")!;
            return (double)r["nets"]!["OUT"]![1]!;
        }

        [Fact]
        public void AnAlternativeIsMadeChosenAndCompared()
        {
            using var s = Divider();
            Assert.Null((string?)Call(s, "circuit.netlist")!["variant"]);
            Assert.Equal(4.0, Out(s), 3);
            Edit(s, "{\"op\":\"variant\",\"name\":\"light\",\"note\":\"no load\"}", "{\"op\":\"fit\",\"variant\":\"light\",\"ref\":\"R3\",\"fitted\":false}",
                "{\"op\":\"fit\",\"variant\":\"light\",\"ref\":\"R2\",\"params\":{\"resistance\":\"3k\"}}");
            Assert.Equal(4.0, Out(s), 3);   // made, not chosen
            Edit(s, "{\"op\":\"use_variant\",\"name\":\"LIGHT\"}");
            Assert.Equal(7.5, Out(s), 3);
            Assert.Equal("light", (string)Call(s, "circuit.netlist")!["variant"]!);
            var all = Call(s, "circuit.variants")!;
            Assert.Equal("{\"active\":\"light\",\"variants\":[{\"name\":\"light\",\"note\":\"no load\",\"parts\":[{\"ref\":\"R2\",\"fitted\":true,\"params\":{\"resistance\":\"3k\"}},{\"ref\":\"R3\",\"fitted\":false}]}]}", all.ToJsonString());

            // a copy of it, with the load back; then the chosen one renamed: it stays chosen
            Edit(s, "{\"op\":\"variant\",\"name\":\"loaded\",\"copy_of\":\"light\",\"note\":null}", "{\"op\":\"fit\",\"variant\":\"loaded\",\"ref\":\"R3\",\"fitted\":true}", "{\"op\":\"variant\",\"name\":\"light\",\"new_name\":\"bare\"}");
            var rows = (JsonArray)Call(s, "circuit.compare_variants", "{\"seconds\":0.01,\"net\":\"out\"}")!["results"]!;
            _out.WriteLine(rows.ToJsonString());
            Assert.Equal(new[] { null, "bare", "loaded" }, rows.Select(r => (string?)r!["name"]));
            Assert.Equal(new[] { 4.0, 7.5, 10 * 1200.0 / 2200.0 }, rows.Select(r => Math.Round((double)r!["net_v"]!, 4)).ToArray(), new Near(2e-3));
            Assert.Equal(new[] { 4, 3, 4 }, rows.Select(r => (int)r!["parts"]!));
            Assert.Equal("bare", (string)Call(s, "circuit.variants")!["active"]!);

            // its parts list, and one asked for by name
            Assert.Equal("bare", (string)Call(s, "circuit.bom")!["variant"]!);
            string Refs(string p) => string.Join(" ", ((JsonArray)Call(s, "circuit.bom", p)!["lines"]!).SelectMany(l => ((JsonArray)l!["refs"]!).Select(x => (string)x!)));
            Assert.DoesNotContain("R3", Refs("{}"));
            Assert.Contains("R3", Refs("{\"variant\":\"loaded\"}"));

            Edit(s, "{\"op\":\"remove_variant\",\"name\":\"bare\"}");
            Assert.Null((string?)Call(s, "circuit.variants")!["active"]);
            Assert.Equal(4.0, Out(s), 3);
            Edit(s, "{\"op\":\"use_variant\",\"name\":\"loaded\"}", "{\"op\":\"use_variant\"}");
            Assert.Null((string?)Call(s, "circuit.variants")!["active"]);

            Assert.Contains("did you mean 'loaded'", Refused(s, "{\"op\":\"use_variant\",\"name\":\"loadd\"}"));
            Assert.Contains("is taken", Refused(s, "{\"op\":\"variant\",\"name\":\"x\"},{\"op\":\"variant\",\"name\":\"x\",\"new_name\":\"Loaded\"}"));
            Assert.Contains("none is chosen", Refused(s, "{\"op\":\"fit\",\"ref\":\"R1\",\"fitted\":false}"));
            Assert.Contains("net 'outt' not found", Raw(s, "circuit.compare_variants", JsonNode.Parse("{\"net\":\"outt\"}"))["error"]!["message"]!.ToString().ToLowerInvariant());
        }

        private sealed class Near : IEqualityComparer<double>
        {
            private readonly double _by;
            public Near(double by) => _by = by;
            public bool Equals(double a, double b) => Math.Abs(a - b) <= _by;
            public int GetHashCode(double x) => 0;
        }

        /// <summary>A ready part in a part's place brings its own values, whatever the drawn part's were; one whose pins differ is refused.</summary>
        [Fact]
        public void AnotherPartInAnAlternativeBringsItsOwnValues()
        {
            using var s = Divider();
            var ready = Lib.Presets.First(p => p.PartId == "resistor" && SiValue.TryParse(p.Parameters.TryGetValue("resistance", out var r) ? r : string.Empty, out double ohm) && ohm > 3000 && ohm < 20000);
            SiValue.TryParse(ready.Parameters["resistance"], out double value);
            Edit(s, "{\"op\":\"variant\",\"name\":\"ready\"}", "{\"op\":\"use_variant\",\"name\":\"ready\"}", "{\"op\":\"fit\",\"ref\":\"R3\",\"fitted\":false}", "{\"op\":\"fit\",\"ref\":\"R2\",\"part\":\"" + ready.Id + "\"}");
            _out.WriteLine(ready.Id + " " + value + " " + Out(s));
            Assert.Equal(10 * value / (value + 1000), Out(s), 3);
            Edit(s, "{\"op\":\"fit\",\"ref\":\"R2\",\"params\":{\"resistance\":\"3k\"}}");   // its own value again, over the ready part's
            Assert.Equal(7.5, Out(s), 3);
            Edit(s, "{\"op\":\"fit\",\"ref\":\"R2\",\"part\":null,\"params\":{\"resistance\":null}}");
            Assert.Equal(5.0, Out(s), 3);
            Edit(s, "{\"op\":\"fit\",\"ref\":\"R3\",\"reset\":true}");
            Assert.Empty((JsonArray)Call(s, "circuit.variants")!["variants"]![0]!["parts"]!);
            Assert.Contains("has not R2's pins", Refused(s, "{\"op\":\"fit\",\"ref\":\"R2\",\"part\":\"npn\"}"));
            Assert.Contains("did you mean", Refused(s, "{\"op\":\"fit\",\"ref\":\"R2\",\"params\":{\"resistence\":\"3k\"}}"));
        }

        /// <summary>The check says what its owner decided: a severity set, a marker accepted, a pin left open on purpose; all of it in English.</summary>
        [Fact]
        public void TheElectricalRulesFollowTheDesignsOwner()
        {
            using var s = new ApiSession();
            Call(s, "circuit.new");
            Edit(s, "{\"op\":\"add_part\",\"part\":\"arduino-uno\"}", "{\"op\":\"add_part\",\"part\":\"resistor\"}", "{\"op\":\"add_part\",\"part\":\"resistor\"}");
            var first = Call(s, "circuit.erc")!;
            _out.WriteLine(first.ToJsonString().Substring(0, 1500));
            var open = ((JsonArray)first["violations"]!).Where(v => (string)v!["rule"]! == "pin-unconnected" && ((string?)v["ref"])?.StartsWith("R", StringComparison.Ordinal) == true).ToList();
            Assert.Equal(4, open.Count);
            Assert.DoesNotContain((JsonArray)first["violations"]!, v => Turkish((string)v!["message"]!));
            int warnings = (int)first["warnings"]!;

            Edit(s, "{\"op\":\"accept\",\"rule\":\"pin-unconnected\",\"ref\":\"R1\",\"comment\":\"spare\"}");
            var accepted = Call(s, "circuit.erc")!;
            Assert.Equal(warnings - 2, (int)accepted["warnings"]!);
            Assert.Equal(new[] { "spare", "spare" }, ((JsonArray)accepted["accepted"]!).Select(x => (string)x!["comment"]!));
            Edit(s, "{\"op\":\"severity\",\"rule\":\"pin-unconnected\",\"severity\":\"error\"}");
            Assert.True((int)Call(s, "circuit.erc")!["errors"]! > 0);
            Assert.Contains((JsonArray)Call(s, "circuit.netlist")!["erc"]!, v => (string)v!["severity"]! == "error" && (string)v["code"]! == "pin-unconnected");
            Assert.DoesNotContain((JsonArray)Call(s, "circuit.netlist")!["erc"]!, v => (string?)v!["ref"] == "R1");
            Edit(s, "{\"op\":\"severity\",\"rule\":\"pin-unconnected\",\"severity\":\"ignore\"}");
            var ignored = Call(s, "circuit.erc")!;
            Assert.True((int)ignored["ignored"]!["pin-unconnected"]! > 0);
            Assert.DoesNotContain((JsonArray)ignored["violations"]!, v => (string)v!["rule"]! == "pin-unconnected");
            Assert.Equal("ignore", (string)((JsonArray)ignored["checks"]!).Single(c => (string)c!["rule"]! == "pin-unconnected")!["severity"]!);
            Edit(s, "{\"op\":\"severity\",\"rule\":\"pin-unconnected\",\"severity\":\"default\"}", "{\"op\":\"accept\",\"rule\":\"pin-unconnected\",\"ref\":\"R1\",\"remove\":true}");
            Assert.Equal(first.ToJsonString(), Call(s, "circuit.erc")!.ToJsonString());

            // a pin left open on purpose; joined to something later, its flag goes
            string pin = "R1." + Lib.Find("resistor")!.Pins[0].Name, other = "R2." + Lib.Find("resistor")!.Pins[0].Name;
            Edit(s, "{\"op\":\"no_connect\",\"pin\":\"" + pin + "\"}");
            Assert.Equal(warnings - 1, (int)Call(s, "circuit.erc")!["warnings"]!);
            Assert.Equal(pin, (string)Call(s, "circuit.drawings")!["no_connects"]![0]!["pin"]!);
            Edit(s, "{\"op\":\"connect\",\"a\":\"" + pin + "\",\"b\":\"" + other + "\"}");
            Assert.Empty((JsonArray)Call(s, "circuit.drawings")!["no_connects"]!);
            Assert.Contains("disconnect it first", Refused(s, "{\"op\":\"no_connect\",\"pin\":\"" + pin + "\"}"));

            // a flag where no pin is, left by a part that moved away: told by its place and taken off by it
            var doc = Saved(s);
            doc.NoConnects.Add(new NoConnectFlag { Position = new GridPoint(-50, -50) });
            Open(s, doc);
            var stray = Call(s, "circuit.drawings")!["no_connects"]![0]!;
            Assert.Equal((null, -50.0), ((string?)stray["pin"], (double)stray["x"]!));
            Assert.Contains("a pin", Refused(s, "{\"op\":\"no_connect\",\"x\":-50,\"y\":-50}"));
            Edit(s, "{\"op\":\"no_connect\",\"x\":-50,\"y\":-50,\"on\":false}");
            Assert.Empty((JsonArray)Call(s, "circuit.drawings")!["no_connects"]!);
            Assert.Contains("did you mean 'pin-unconnected'", Refused(s, "{\"op\":\"severity\",\"rule\":\"pin-unconected\",\"severity\":\"error\"}"));
            Assert.Contains("no such marker", Refused(s, "{\"op\":\"accept\",\"rule\":\"output-conflict\"}"));
        }

        /// <summary>Every rule the check has can be set, and every one of its sentences has its English.</summary>
        [Fact]
        public void EveryRuleOfTheCheckIsInItsList()
        {
            string? root = AppContext.BaseDirectory;
            while (root != null && !File.Exists(Path.Combine(root, "CHANGELOG.md"))) root = Path.GetDirectoryName(root);
            string design = Path.Combine(root!, "CoreSim", "src", "RobotTwin.CoreSim", "Design");
            var told = new[] { "Erc.cs", "MultiBoard.cs" }.SelectMany(f => Regex.Matches(File.ReadAllText(Path.Combine(design, f)), "new ErcViolation\\((?:[^\"]*?)\"([a-z-]+)\"").Select(m => m.Groups[1].Value)).Distinct().OrderBy(x => x).ToList();
            Assert.True(told.Count > 20, told.Count + " rules read");
            Assert.Equal(told, ErcRuleCatalog.Rules.Select(r => r.Code).OrderBy(x => x));
            using var s = new ApiSession();
            Call(s, "circuit.new");
            var left = ((JsonArray)Call(s, "circuit.erc")!["checks"]!).Select(c => (string)c!["about"]!).Where(Turkish).ToList();
            var sentences = new[] { "Erc.cs", "MultiBoard.cs" }.SelectMany(f => Sentences(File.ReadAllText(Path.Combine(design, f)))).Distinct().ToList();
            _out.WriteLine(string.Join("\n", sentences.Select(x => x + " => " + CatalogueEnglish.Say(x))));
            Assert.True(sentences.Count > 25, sentences.Count + " sentences read");
            left.AddRange(sentences.Where(x => Turkish(CatalogueEnglish.Say(x))));
            Assert.True(left.Count == 0, string.Join("\n", left));
        }

        /// <summary>The check's sentences as its source has them, a name in place of each of their holes.</summary>
        private static IEnumerable<string> Sentences(string source)
        {
            for (int at = source.IndexOf("new ErcViolation(", StringComparison.Ordinal); at >= 0; at = source.IndexOf("new ErcViolation(", at + 1, StringComparison.Ordinal))
            {
                int end = source.IndexOf("));", at, StringComparison.Ordinal);
                string whole = string.Empty;
                for (int i = at; i < end; i++)
                {
                    if (source[i] != '"') continue;
                    var text = new System.Text.StringBuilder();
                    bool holes = source[i - 1] == '$';
                    for (i++; source[i] != '"'; i++)
                    {
                        if (source[i] == '\\') text.Append(source[++i]);
                        else if (holes && (source[i] == '{' || source[i] == '}') && source[i + 1] == source[i]) text.Append(source[i++]);
                        else if (holes && source[i] == '{')
                        {
                            for (int depth = 1; depth > 0;)
                            {
                                i++;
                                if (source[i] == '"') for (i++; source[i] != '"'; i++) { }
                                else depth += source[i] == '{' ? 1 : source[i] == '}' ? -1 : 0;
                            }

                            text.Append("X1");
                        }
                        else text.Append(source[i]);
                    }

                    string part = text.ToString();
                    whole = part.StartsWith(" (", StringComparison.Ordinal) ? whole + part : part.StartsWith(".", StringComparison.Ordinal) ? whole.Split(" (kul")[0] + part : part;
                    if (whole.Contains(' ') && whole.EndsWith(".", StringComparison.Ordinal)) yield return whole;
                }
            }
        }

        /// <summary>
        /// [api-metin] Two of the rules' messages were half Turkish ("connected directly toprağa", "R1: Direnç '4k7x' does not read"),
        /// and a project read back from its file was told in Turkish altogether.
        /// </summary>
        [Fact]
        public void TheRulesSayEveryWordInEnglish()
        {
            using var s = new ApiSession();
            Call(s, "circuit.new");
            Edit(s, "{\"op\":\"add_part\",\"part\":\"lm358\",\"ref\":\"U1\"}", "{\"op\":\"net\",\"pins\":[\"U1.OUT\"],\"name\":\"GND\"}");
            var erc = (JsonArray)Call(s, "circuit.erc")!["violations"]!;
            Assert.Contains(erc, v => (string)v!["message"]! == "Output U1.OUT connected directly to ground — output short circuit.");
        }

        private static bool Turkish(string text) => text.IndexOfAny("çğışöüÇĞİŞÖÜ".ToCharArray()) >= 0;

        [Fact]
        public void ThePartsListIsSourcedCostedAndWritten()
        {
            using var s = Divider();
            var refs = (JsonArray)Edit(s, "{\"op\":\"source\",\"ref\":\"R2\",\"manufacturer\":\"Yageo\",\"mpn\":\"RC0805-1K\",\"supplier\":\"LCSC\",\"supplier_pn\":\"C17513\",\"unit_price\":0.01,\"minimum_order\":100}",
                "{\"op\":\"bom\",\"currency\":\"EUR\",\"boards\":20}")[0]!;
            Assert.Equal(new[] { "R1", "R2" }, refs.Select(x => (string)x!));   // one line: the same resistor
            var bom = Call(s, "circuit.bom")!;
            _out.WriteLine(bom.ToJsonString());
            var line = ((JsonArray)bom["lines"]!).Single(l => ((JsonArray)l!["refs"]!).Any(x => (string)x! == "R1"))!;
            Assert.Equal((20, "EUR", 100, 1.0, 1.0, 0.05), ((int)bom["boards"]!, (string)bom["currency"]!, (int)line["order"]!, (double)line["cost"]!, (double)bom["total"]!, (double)bom["per_board"]!));
            Assert.Equal(200, (int)((JsonArray)Call(s, "circuit.bom", "{\"boards\":100}")!["lines"]!).Single(l => ((JsonArray)l!["refs"]!).Count == 2)!["order"]!);
            foreach (string format in new[] { "csv", "jlcpcb", "digikey", "mouser" })
            {
                var file = Call(s, "circuit.bom", "{\"format\":\"" + format + "\"}")!;
                string text = (string)file["text"]!;
                _out.WriteLine(format + ": " + file.ToJsonString());
                Assert.False(Turkish(text), text);
                Assert.Equal(format == "csv" ? 2 : format == "jlcpcb" ? 1 : 0, (int)file["lines"]!);   // (the bench's source is not bought)
                Assert.Equal(format is "csv" or "jlcpcb", text.Contains("C17513"));
                Assert.Equal(format == "csv" ? 0 : format == "jlcpcb" ? 1 : 3, ((JsonArray)file["left_out"]!).Count);
            }

            string path = Path.Combine(_dir, "bom.csv");
            Call(s, "circuit.bom", new JsonObject { ["format"] = "csv", ["path"] = path }.ToJsonString());
            Assert.StartsWith("Reference,", File.ReadAllText(path));
            Edit(s, "{\"op\":\"source\",\"ref\":\"R1\",\"remove\":true}");
            Assert.Equal(0.0, (double)Call(s, "circuit.bom")!["total"]!);
        }

        /// <summary>Parts without a number, three of one name: numbered as they lie, and their code, board and harnesses follow.</summary>
        [Fact]
        public void PartsAreNumberedAndWhatNamesThemFollows()
        {
            var sch = new Schematic { Title = "numbers" };
            SchematicPart Put(string id, string refDes, double x, double y)
            {
                var part = sch.AddPart(Lib, id, new GridPoint(x, y));
                part.RefDes = refDes;
                return part;
            }

            Put("resistor", "R?", 40, 0);
            Put("resistor", "R?", 20, 0);
            Put("resistor", "R7", 0, 0);
            Put("arduino-uno", "U9", 0, 60);
            Put("arduino-uno", "U?", 60, 60);
            var pkg = new ProjectPackage().WithSchematic(sch);
            pkg.Firmware.Add(new FirmwareSource { BoardRefDes = "U9", FileName = "a.ino", Source = "void setup(){} void loop(){}" });
            string path = Path.Combine(_dir, "n.rwproj");
            pkg.Save(path);
            using var s = new ApiSession();
            Call(s, "circuit.open", new JsonObject { ["path"] = path }.ToJsonString());
            var some = (JsonArray)Edit(s, "{\"op\":\"annotate\"}")[0]!;
            _out.WriteLine(some.ToJsonString());
            Assert.Equal(new[] { "R?>R1", "R?>R2", "U?>U1" }, some.Select(c => c!["ref"] + ">" + c["new_ref"]).OrderBy(x => x, StringComparer.Ordinal));
            Edit(s, "{\"op\":\"annotate\",\"reset\":true,\"order\":\"columns\"}");
            var doc = Saved(s);
            Assert.Equal("R1 R2 R3", string.Join(" ", doc.Parts.Where(p => p.PartId == "resistor").OrderBy(p => p.Position.X).Select(p => p.RefDes)));
            Assert.Equal("U1", (string)Call(s, "circuit.netlist")!["firmware"]![0]!["board"]!);
        }

        [Fact]
        public void NotesDrawingsAndNetClassesAreSetReadAndTakenOff()
        {
            using var s = Divider();
            var at = Edit(s, "{\"op\":\"title\",\"title\":\"Divider, rev B\"}", "{\"op\":\"note\",\"text\":\"Load\\nstage\",\"x\":3,\"y\":-8,\"size\":2,\"boxed\":true,\"bold\":true}", "{\"op\":\"draw\",\"shape\":\"rectangle\",\"points\":[[-4,-6],[60,14]],\"dashed\":true,\"width\":0.3}",
                "{\"op\":\"draw\",\"shape\":\"table\",\"points\":[[0,20]],\"cells\":[[\"net\",\"V\"],[\"OUT\",4]]}", "{\"op\":\"net_class\",\"net\":\"out\",\"class\":\"Signal\"}");
            Assert.Equal("[\"Divider, rev B\",0,0,1,\"OUT\"]", at.ToJsonString());
            var d = Call(s, "circuit.drawings")!;
            _out.WriteLine(d.ToJsonString());
            Assert.Equal("{\"index\":0,\"text\":\"Load\\nstage\",\"x\":3,\"y\":-8,\"size\":2,\"boxed\":true,\"bold\":true}", d["notes"]![0]!.ToJsonString());
            Assert.Equal("[[\"net\",\"V\"],[\"OUT\",\"4\"]]", d["drawings"]![1]!["cells"]!.ToJsonString());
            Assert.Equal("{\"OUT\":\"Signal\"}", d["net_classes"]!.ToJsonString());
            Call(s, "pcb.layout");
            Assert.Contains((JsonArray)Call(s, "pcb.settings")!["net_classes"]!, c => (string)c!["name"]! == "Signal" && ((JsonArray)c["nets"]!).Any(n => (string)n! == "OUT"));

            Edit(s, "{\"op\":\"net_class\",\"net\":\"OUT\",\"class\":\"Power\"}", "{\"op\":\"note\",\"index\":0,\"text\":\"Load\"}", "{\"op\":\"draw\",\"index\":0,\"points\":[[-5,-6],[60,14]]}");
            Assert.Equal("{\"OUT\":\"Power\"}", Call(s, "circuit.drawings")!["net_classes"]!.ToJsonString());
            Edit(s, "{\"op\":\"net_class\",\"net\":\"OUT\",\"class\":null}", "{\"op\":\"remove\",\"notes\":[0],\"drawings\":[1,0]}");
            var none = Call(s, "circuit.drawings")!;
            Assert.Equal("[][]{}", none["notes"]!.ToJsonString() + none["drawings"]!.ToJsonString() + none["net_classes"]!.ToJsonString());
            // a rule area gives the nets in it their class
            Edit(s, "{\"op\":\"draw\",\"shape\":\"rule_area\",\"points\":[[-1000,-1000],[1000,1000]],\"net_class\":\"All\"}");
            Assert.Equal(new[] { "All", "All", "All" }, ((JsonObject)Call(s, "circuit.drawings")!["net_classes"]!).Select(x => (string)x.Value!));
            Assert.Contains("'net_class'", Refused(s, "{\"op\":\"draw\",\"shape\":\"rule_area\",\"points\":[[0,0],[1,1]]}"));
            Assert.Contains("takes 3", Refused(s, "{\"op\":\"draw\",\"shape\":\"arc\",\"points\":[[0,0],[1,1]]}"));
            Assert.Contains("only a table", Refused(s, "{\"op\":\"draw\",\"shape\":\"line\",\"points\":[[0,0],[1,1]],\"cells\":[[1]]}"));
            Assert.Contains("0 to 0", Refused(s, "{\"op\":\"remove\",\"drawings\":[1]}"));
        }

        /// <summary>
        /// A run brought back leaves the circuit's draft alone: its sweeps are not made again, and its tolerances stay as they are now.
        /// </summary>
        [Fact]
        public void ARestoreLeavesTheDraftAndItsStudiesAlone()
        {
            using var s = Divider();
            Call(s, "world.load", "{\"example\":\"line-follower\"}");
            Call(s, "circuit.tolerances", "{\"mode\":\"realistic\",\"seed\":3}");
            Call(s, "circuit.param_sweep", "{\"ref\":\"R2\",\"param\":\"resistance\",\"from\":100,\"to\":10000,\"points\":2001}");
            Call(s, "circuit.monte_carlo", "{\"net\":\"OUT\",\"runs\":20}");
            Call(s, "circuit.bom", new JsonObject { ["format"] = "csv", ["path"] = Path.Combine(_dir, "b.csv") }.ToJsonString());
            Call(s, "sim.step", "{\"dt\":0.01}");
            Call(s, "sim.snapshot", "{\"name\":\"a\"}");
            Call(s, "circuit.tolerances", "{\"mode\":\"nominal\"}");
            File.WriteAllText(Path.Combine(_dir, "b.csv"), "what the user made of it since");
            var w = System.Diagnostics.Stopwatch.StartNew();
            Call(s, "sim.restore", "{\"id\":\"a\"}");
            _out.WriteLine("restored in " + w.ElapsedMilliseconds + " ms");
            Assert.Equal("nominal", (string)Call(s, "circuit.tolerances")!["mode"]!);
            Assert.Equal("what the user made of it since", File.ReadAllText(Path.Combine(_dir, "b.csv")));
            var made = ((JsonObject)Call(s, "methods")!).Select(kv => kv.Key).Where(ApiSession.Journaled).ToList();
            _out.WriteLine("made again on a restore: " + string.Join(" ", made));
            // (but for the calls of that family that work the run itself)
            Assert.DoesNotContain(made, m => m is not ("circuit.repair" or "circuit.energy") && m.Split('.')[0] is "circuit" or "part" or "assembly" or "pcb" or "model" or "analysis");
        }

        // ------------------------------------------------------------------ random designs

        private static readonly string[] Junk = { "null", "-1", "1e300", "0.5", "\"\"", "\"zzz\"", "[]", "{}", "[1,2]", "[[1]]", "true", "\"R1\"", "99999", "[null]", "[\"R1\",null]" };

        /// <summary>
        /// Random edits, some of them wrong, on random drawings. A refused one changes nothing and says why; none touches the circuit
        /// itself; and the drawing without its alternatives, markers, sources, notes and drawings gets them all back from what the API tells.
        /// </summary>
        [Fact]
        public void ADesignIsBuiltAgainFromWhatTheApiTells()
        {
            int scale = int.TryParse(Environment.GetEnvironmentVariable("ROBOTWIN_HUNT"), out int n) ? n : 1;
            var tally = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var wrong = new List<string>();
            for (int seed = 1; seed <= 12 * scale; seed++) Hunt(seed, tally, wrong);
            _out.WriteLine(string.Join("\n", tally.Select(x => x.Value + " " + x.Key)));
            Assert.True(wrong.Count == 0, wrong.Count + " wrong:\n" + string.Join("\n", wrong.Take(scale > 1 ? 400 : 12)));
        }

        private void Hunt(int seed, SortedDictionary<string, int> tally, List<string> wrong)
        {
            var r = new Random(seed);
            void Count(string what) => tally[what] = tally.TryGetValue(what, out int c) ? c + 1 : 1;
            var doc = ApiWiredCircuitTests.Drawn(r, Lib);
            if (r.Next(3) == 0) doc.AddPart(Lib, "arduino-uno", new GridPoint(0, 90));
            if (r.Next(3) == 0) foreach (var part in doc.Parts.Where(_ => r.Next(4) == 0)) part.RefDes = part.RefDes.TrimEnd("0123456789".ToCharArray()) + "?";
            using var s = new ApiSession();
            Open(s, doc);
            if (r.Next(2) == 0) Raw(s, "pcb.layout");
            var now = Saved(s);
            string Wires() => ((JsonNode)Call(s, "circuit.netlist")!["nets"]!).ToJsonString();
            string wires = Wires();
            for (int k = 0; k < 40; k++)
            {
                string op = RandomOp(r, s, now);
                var o = (JsonObject)JsonNode.Parse(op)!;
                string kind = (string)o["op"]!;
                bool spoiled = r.Next(4) == 0;
                if (spoiled)
                {
                    var keys = o.Select(x => x.Key).Where(x => x != "op").ToList();
                    if (keys.Count > 0 && r.Next(3) == 0) o.Remove(keys[r.Next(keys.Count)]);
                    else if (keys.Count > 0) o[keys[r.Next(keys.Count)]] = JsonNode.Parse(Junk[r.Next(Junk.Length)]);
                    op = o.ToJsonString();
                }

                var answer = Raw(s, "circuit.edit", JsonNode.Parse("{\"ops\":[" + op + "]}"));
                var then = Saved(s);
                string at = "seed " + seed + " step " + k + " " + op;
                if (answer["error"] is { } error)
                {
                    Count(kind + (spoiled ? " spoiled, refused" : " refused: " + Regex.Replace((string)error["message"]!, "'[^']*'|[A-Z]+[0-9?]+(\\.\\S+)?|[0-9.]+", "#")));
                    if ((int)error["code"]! == -32603 || ((string)error["message"]!).Contains("Exception")) wrong.Add("internal error, " + at + ": " + error["message"]);
                    if (then.ToJson() != now.ToJson()) wrong.Add("a refused edit changed the draft, " + at + ": " + error["message"]);
                    continue;
                }

                Count(kind + (spoiled ? " spoiled, taken" : " taken"));
                string after = Wires();
                if (kind != "annotate" && after != wires) wrong.Add("the nets changed, " + at);
                if (kind == "annotate")
                {
                    string Of(Schematic d) => string.Join(";", d.BuildNetlist(Lib).Nets.Select(x => string.Join(" ", x.Connections.Select(c => d.FindPart(c.RefDes)!.Uid + "." + c.Pin).OrderBy(z => z, StringComparer.Ordinal))).OrderBy(z => z, StringComparer.Ordinal));
                    bool unique = now.Parts.Select(x => x.RefDes).Distinct().Count() == now.Parts.Count;
                    if (then.Parts.Select(x => x.RefDes).Distinct().Count() != then.Parts.Count && (o["power_symbols"] is null || (bool)o["power_symbols"]!)) wrong.Add("two parts of one name, " + at);
                    if (unique && Of(now) != Of(then)) wrong.Add("numbering changed the circuit, " + at);
                    if (unique && now.Board != null)
                        for (int i = 0; i < now.Board.Components.Count; i++)
                            if (now.FindPart(now.Board.Components[i].RefDes)?.Uid != then.FindPart(then.Board!.Components[i].RefDes)?.Uid) wrong.Add("a footprint left its part, " + at);
                }

                (now, wires) = (then, after);
            }

            // the same drawing without them, and all of them again from what the API tells
            var bare = Schematic.FromJson(now.ToJson());
            bare.Variants.Clear();
            bare.ActiveVariant = null;
            bare.ErcSeverities.Clear();
            bare.ErcExclusions.Clear();
            bare.Sourcing.Clear();
            bare.NoConnects.Clear();
            bare.Notes.Clear();
            bare.Shapes.Clear();
            bare.Labels.RemoveAll(l => l.IsDirective);
            (bare.Title, bare.BomCurrency, bare.BomBoards) = ("x", "USD", 1);
            if (bare.Parts.Select(x => x.RefDes).Distinct().Count() != bare.Parts.Count) return;   // two parts of one name are told apart by numbering them
            using var b = new ApiSession();
            Open(b, bare);
            var problems = new List<string>();
            void Put(JsonObject op)
            {
                var answer = Raw(b, "circuit.edit", new JsonObject { ["ops"] = new JsonArray(op) });
                if (answer["error"] is { } e) problems.Add(op.ToJsonString() + ": " + e["message"]);
            }

            JsonObject Op(string kind, JsonNode? row, params string[] skip)
            {
                var o = new JsonObject { ["op"] = kind };
                foreach (var kv in (JsonObject)row!) if (!skip.Contains(kv.Key) && kv.Value != null) o[kv.Key] = JsonNode.Parse(kv.Value.ToJsonString());
                return o;
            }

            var drawn = Call(s, "circuit.drawings")!;
            Put(new JsonObject { ["op"] = "title", ["title"] = (string)drawn["title"]! });
            foreach (var x in (JsonArray)drawn["notes"]!) Put(Op("note", x, "index"));
            foreach (var x in (JsonArray)drawn["drawings"]!) Put(Op("draw", x, "index"));
            foreach (var x in ((JsonArray)drawn["no_connects"]!).Where(x => x!["pin"] != null)) Put(new JsonObject { ["op"] = "no_connect", ["pin"] = (string)x!["pin"]! });
            var given = (JsonObject)Call(b, "circuit.drawings")!["net_classes"]!;
            foreach (var x in (JsonObject)drawn["net_classes"]!) if ((string?)given[x.Key] != (string)x.Value!) Put(new JsonObject { ["op"] = "net_class", ["net"] = x.Key, ["class"] = (string)x.Value! });
            var all = Call(s, "circuit.variants")!;
            foreach (var v in (JsonArray)all["variants"]!)
            {
                Put(new JsonObject { ["op"] = "variant", ["name"] = (string)v!["name"]!, ["note"] = (string?)v["note"] });
                foreach (var x in (JsonArray)v["parts"]!)
                {
                    var fit = Op("fit", x);
                    fit["variant"] = (string)v["name"]!;
                    Put(fit);
                }
            }

            var names = ((JsonArray)all["variants"]!).Select(v => (string?)v!["name"]).Prepend(null).ToList();
            string Bom(ApiSession of, string? v) => Call(of, "circuit.bom", new JsonObject { ["variant"] = v }.ToJsonString())!.ToJsonString();
            Put(new JsonObject { ["op"] = "bom", ["currency"] = JsonNode.Parse(Bom(s, null))!["currency"]!.DeepClone(), ["boards"] = JsonNode.Parse(Bom(s, null))!["boards"]!.DeepClone() });
            foreach (string? v in names)
            {
                Put(new JsonObject { ["op"] = "use_variant", ["name"] = v });
                foreach (var l in (JsonArray)JsonNode.Parse(Bom(s, v))!["lines"]!)
                {
                    var o = Op("source", l, "refs", "quantity", "value", "name", "part", "footprint", "order", "cost");
                    o["ref"] = (string)l!["refs"]![0]!;
                    Put(o);
                }
            }

            Put(new JsonObject { ["op"] = "use_variant", ["name"] = (string?)all["active"] });
            var erc = Call(s, "circuit.erc")!;
            foreach (var x in (JsonArray)erc["accepted"]!) Put(Op("accept", x, "severity", "message", "sheet"));
            foreach (var x in (JsonArray)erc["checks"]!) if ((string)x!["severity"]! != "default") Put(Op("severity", x, "about", "default"));

            foreach (string method in new[] { "circuit.drawings", "circuit.variants", "circuit.erc", "circuit.netlist" })
            {
                string x = Text(Call(s, method)!), y = Text(Call(b, method)!);
                if (x != y) problems.Add(method + ":\n" + Apart(x, y));
            }

            foreach (string? v in names) if (Bom(s, v) != Bom(b, v)) problems.Add("bom of " + v + ":\n" + Apart(Bom(s, v), Bom(b, v)));
            Schematic A = Saved(s), B = Saved(b);
            string Kept(Schematic d) => System.Text.Json.JsonSerializer.Serialize(new { d.Title, d.Notes, d.Shapes, Variants = d.Variants.Select(v => new { v.Name, v.Note, Parts = v.Parts.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => new { x.Key, x.Value.NotFitted, x.Value.PartId, x.Value.PresetId, Values = x.Value.Parameters.OrderBy(y => y.Key, StringComparer.Ordinal).ToList() }).ToList() }).ToList(), d.ActiveVariant, d.BomCurrency, d.BomBoards, Severities = d.ErcSeverities.OrderBy(x => x.Key).ToList(), d.Parts });
            if (Kept(A) != Kept(B)) problems.Add("the drafts differ:\n" + Apart(Kept(A), Kept(B)));
            Count(problems.Count == 0 ? "~ built again" : "~ NOT built again");
            wrong.AddRange(problems.Select(p => "seed " + seed + " again: " + p));

            // (flags are listed in the order they were put; the drawing has some on a sheet's pin, which no edit puts there)
            string Text(JsonNode x)
            {
                if (x["no_connects"] is JsonArray flags) x["no_connects"] = new JsonArray(flags.Where(f => f!["pin"] != null).OrderBy(f => f!.ToJsonString(), StringComparer.Ordinal).Select(f => f!.DeepClone()).ToArray());
                return x.ToJsonString();
            }
        }

        private static string Apart(string a, string b)
        {
            int i = 0;
            while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
            i = Math.Max(0, i - 80);
            return "  " + a.Substring(i, Math.Min(260, a.Length - i)) + "\n  " + b.Substring(i, Math.Min(260, b.Length - i));
        }

        private void Open(ApiSession s, Schematic doc)
        {
            string path = Path.Combine(_dir, "open.rwproj");
            new ProjectPackage().WithSchematic(doc).Save(path);
            Call(s, "circuit.open", new JsonObject { ["path"] = path }.ToJsonString());
        }

        private static string RandomOp(Random r, ApiSession s, Schematic d)
        {
            T Any<T>(IReadOnlyList<T> x) => x[r.Next(x.Count)];
            double Num(double most) => Math.Round((r.NextDouble() - 0.3) * most, r.Next(3));
            string? Variant() => d.Variants.Count == 0 || r.Next(8) == 0 ? "none" : Any(d.Variants).Name;
            string? Sheet() => d.Sheets.Count == 0 || r.Next(2) == 0 ? null : d.Sheets[0].Name;
            string Words() => Any(new[] { "spare", "No load, 5 V", "ışık \"A\"", "C&K / 100nF", "two\nlines", "x" });
            var parts = d.Parts.Where(p => Lib.Find(p.PartId)!.Symbol is not (SymbolKind.Ground or SymbolKind.PowerRail)).ToList();
            var part = parts.Count == 0 ? d.Parts[0] : Any(parts);
            var def = Lib.Find(part.PartId)!;
            var o = new JsonObject();
            switch (r.Next(16))
            {
                case 0:
                    o["op"] = "title";
                    o["title"] = Words().Replace("\n", " ");
                    break;
                case 1:
                case 2:
                    o["op"] = "variant";
                    o["name"] = r.Next(3) == 0 ? Variant() : Any(new[] { "Lite", "Full", "EU", "Rev B" });
                    if (r.Next(3) == 0) o["note"] = r.Next(4) == 0 ? null : Words();
                    if (d.Variants.Count > 0 && r.Next(3) == 0) o[Variants.Find(d, (string)o["name"]!) == null ? "copy_of" : "new_name"] = Variants.Find(d, (string)o["name"]!) == null ? Variant() : Any(new[] { "Lite 2", "Full", "Other" });
                    break;
                case 3:
                    o["op"] = r.Next(4) == 0 ? "remove_variant" : "use_variant";
                    o["name"] = r.Next(4) == 0 ? null : Variant();
                    break;
                case 4:
                case 5:
                case 6:
                    o["op"] = "fit";
                    if (r.Next(3) > 0) o["variant"] = Variant();
                    if (r.Next(5) == 0) o["refs"] = new JsonArray(Enumerable.Range(0, 1 + r.Next(3)).Select(_ => (JsonNode?)Any(d.Parts).RefDes).ToArray());
                    else o["ref"] = part.RefDes;
                    if (r.Next(3) == 0) o["fitted"] = r.Next(2) == 0;
                    if (r.Next(3) == 0) o["part"] = r.Next(5) == 0 ? null : r.Next(6) == 0 ? Any(Lib.Presets).Id : Any(Lib.Presets.Where(x => x.PartId == part.PartId).Select(x => x.Id).Append(part.PartId).ToList());
                    if (r.Next(2) == 0 && def.Parameters.Count > 0) o["params"] = new JsonObject { [Any(def.Parameters).Key] = r.Next(6) == 0 ? null : Any(new[] { "1k", "2k2", "10u", "5", "0.5", "1" }) };
                    if (r.Next(8) == 0) o["reset"] = true;
                    break;
                case 7:
                    o["op"] = "severity";
                    o["rule"] = Any(ErcRuleCatalog.Rules).Code;
                    o["severity"] = Any(new[] { "default", "error", "warning", "info", "ignore" });
                    break;
                case 8:
                case 9:
                {
                    var erc = Call(s, "circuit.erc")!;
                    bool take = r.Next(3) == 0 && ((JsonArray)erc["accepted"]!).Count > 0;
                    var list = (JsonArray)erc[take ? "accepted" : "violations"]!;
                    o["op"] = "accept";
                    o["rule"] = list.Count == 0 ? "wire-dangling" : null;
                    if (list.Count > 0)
                    {
                        var v = list[r.Next(list.Count)]!;
                        o["rule"] = (string)v["rule"]!;
                        if (v["ref"] != null && r.Next(3) > 0) o["ref"] = (string)v["ref"]!;
                        if (v["net"] != null && r.Next(3) > 0) o["net"] = (string)v["net"]!;
                    }

                    if (take) o["remove"] = true;
                    else if (r.Next(2) == 0) o["comment"] = Words();
                    break;
                }

                case 10:
                    o["op"] = "no_connect";
                    o["pin"] = part.RefDes + "." + (def.Pins.Count == 0 ? "1" : Any(def.Pins).Name);
                    if (r.Next(3) == 0) o["on"] = r.Next(3) == 0;
                    break;
                case 11:
                    if (r.Next(4) == 0)
                    {
                        o["op"] = "bom";
                        o["currency"] = Any(new[] { "EUR", "TRY", "USD" });
                        o["boards"] = 1 + r.Next(500);
                        break;
                    }

                    o["op"] = "source";
                    o["ref"] = part.RefDes;
                    foreach (string key in new[] { "manufacturer", "mpn", "supplier", "supplier_pn" }) if (r.Next(2) == 0) o[key] = Any(new[] { "Yageo", "LCSC", "Digi-Key", "C17513", "a,b \"c\"" });
                    if (r.Next(2) == 0) o["unit_price"] = Math.Round(r.NextDouble() * 3, 3);
                    if (r.Next(3) == 0) o["minimum_order"] = 1 + r.Next(200);
                    if (r.Next(6) == 0) o["remove"] = true;
                    break;
                case 12:
                    o["op"] = "annotate";
                    if (r.Next(2) == 0) o["order"] = Any(new[] { "rows", "columns" });
                    if (r.Next(2) == 0) o["reset"] = r.Next(2) == 0;
                    if (r.Next(3) == 0) o["power_symbols"] = r.Next(2) == 0;
                    break;
                case 13:
                {
                    var nets = d.BuildNetlist(Lib).Nets;
                    o["op"] = "net_class";
                    o["net"] = nets.Count == 0 ? "x" : Any(nets).Name;
                    o["class"] = r.Next(4) == 0 ? null : Any(new[] { "Power", "Signal", "HV 1" });
                    break;
                }

                case 14:
                    if (d.Notes.Count + d.Shapes.Count > 0 && r.Next(4) == 0)
                    {
                        o["op"] = "remove";
                        if (d.Notes.Count > 0) o["notes"] = new JsonArray(r.Next(d.Notes.Count));
                        if (d.Shapes.Count > 0) o["drawings"] = new JsonArray(r.Next(d.Shapes.Count), r.Next(d.Shapes.Count));
                        break;
                    }

                    o["op"] = "note";
                    if (d.Notes.Count > 0 && r.Next(2) == 0) o["index"] = r.Next(d.Notes.Count);
                    if (o["index"] == null || r.Next(2) == 0) (o["text"], o["x"], o["y"]) = (Words(), Num(100), Num(100));
                    if (r.Next(2) == 0) o["size"] = Math.Round(0.5 + r.NextDouble() * 4, 1);
                    if (r.Next(2) == 0) o["boxed"] = r.Next(2) == 0;
                    if (r.Next(2) == 0) o["bold"] = r.Next(2) == 0;
                    if (r.Next(2) == 0) o["sheet"] = Sheet();
                    break;
                default:
                {
                    o["op"] = "draw";
                    if (d.Shapes.Count > 0 && r.Next(2) == 0) o["index"] = r.Next(d.Shapes.Count);
                    var there = o["index"] is { } i ? d.Shapes[(int)i] : null;
                    string shape = there?.Kind switch
                    {
                        SheetShapeKind.Line => "line", SheetShapeKind.Rectangle => "rectangle", SheetShapeKind.Circle => "circle", SheetShapeKind.Arc => "arc", SheetShapeKind.Bezier => "curve",
                        SheetShapeKind.Table => "table", SheetShapeKind.RuleArea => "rule_area", _ => Any(new[] { "line", "rectangle", "circle", "arc", "curve", "table", "rule_area" })
                    };
                    if (there == null) o["shape"] = shape;
                    int points = shape switch { "line" => 2 + r.Next(4), "arc" => 3, "curve" => 4, "table" => 1, _ => 2 };
                    if (there == null || r.Next(2) == 0) o["points"] = new JsonArray(Enumerable.Range(0, points).Select(_ => (JsonNode)new JsonArray(Num(100), Num(100))).ToArray());
                    if (r.Next(2) == 0) o["width"] = Math.Round(0.05 + r.NextDouble(), 2);
                    if (r.Next(2) == 0) o["dashed"] = r.Next(2) == 0;
                    if (shape is "rectangle" or "circle" && r.Next(2) == 0) o["filled"] = r.Next(2) == 0;
                    if (shape == "rule_area" && (there == null || r.Next(2) == 0)) o["net_class"] = Any(new[] { "Area", "Area 2" });   // (no net's own class: the readings tell which it is)
                    if (shape == "table" && (there == null || r.Next(2) == 0))
                        o["cells"] = new JsonArray(Enumerable.Range(0, 1 + r.Next(3)).Select(_ => (JsonNode)new JsonArray(Enumerable.Range(0, 1 + r.Next(3)).Select(__ => (JsonNode)Words()).ToArray())).ToArray());
                    if (shape == "table" && r.Next(2) == 0) o["text_size"] = Math.Round(r.NextDouble() * 3, 1);
                    if (r.Next(2) == 0) o["sheet"] = Sheet();
                    break;
                }
            }

            return o.ToJsonString();
        }

        /// <summary>A project's check counts the errors its owner has not accepted.</summary>
        [Fact]
        public void AnAcceptedMarkerIsNoErrorOfTheProject()
        {
            using var s = new ApiSession();
            Call(s, "circuit.new");
            Edit(s, "{\"op\":\"add_part\",\"part\":\"resistor\"}", "{\"op\":\"severity\",\"rule\":\"pin-unconnected\",\"severity\":\"error\"}");
            string path = Path.Combine(_dir, "v.rwproj");
            int Errors()
            {
                Call(s, "circuit.save", new JsonObject { ["path"] = path }.ToJsonString());
                var r = Call(s, "project.validate", new JsonObject { ["path"] = path }.ToJsonString())!;
                return r.ToJsonString().Split("pin-unconnected").Length - 1;
            }

            Assert.Equal(2, Errors());
            Edit(s, "{\"op\":\"accept\",\"rule\":\"pin-unconnected\"}");
            Assert.Equal(0, Errors());
        }
    }
}
