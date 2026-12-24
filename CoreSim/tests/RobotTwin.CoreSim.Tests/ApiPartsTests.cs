using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [parca-al-api] Parts of other programs' libraries through the API: a subcircuit of resistors behaves as its equations say, its
    /// document opens where nobody has the library, the same file gives the same part, and nothing outside the workspace is read.
    /// </summary>
    public sealed class ApiPartsTests : IDisposable
    {
        private readonly ITestOutputHelper _out;
        private readonly string _dir = Directory.CreateTempSubdirectory("rw-api-parts").FullName;

        public ApiPartsTests(ITestOutputHelper output) => _out = output;

        public void Dispose()
        {
            try
            {
                Directory.Delete(_dir, true);
            }
            catch (IOException)
            {
            }
        }

        private static PartLibrary Catalogue()
        {
            var lib = new PartLibrary();
            StandardParts.Register(lib);
            return lib;
        }

        private ApiSession Session(PartLibrary? library = null) => new ApiSession(new ApiHostOptions { Workspace = _dir, Library = library ?? Catalogue() });

        private static JsonNode Send(ApiSession s, string method, string args) =>
            JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args + "}")!)!;

        private static JsonNode Ok(ApiSession s, string method, string args = "{}")
        {
            var r = Send(s, method, args);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static string Refused(ApiSession s, string method, string args)
        {
            var r = Send(s, method, args);
            Assert.True(r["error"] != null, method + " was taken: " + r.ToJsonString());
            return (string)r["error"]!["message"]!;
        }

        private void Write(string name, string text)
        {
            string path = Path.Combine(_dir, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }

        private static string N(double v) => v.ToString("R", CultureInfo.InvariantCulture);

        /// <summary>A 9 V battery on the part's IN and COM, and what is read at OUT.</summary>
        private static double OutOf(ApiSession s, string part)
        {
            Ok(s, "circuit.new");
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"bat-9v\",\"params\":{\"internal\":\"0\"}},{\"op\":\"add_part\",\"part\":\"" + part + "\",\"ref\":\"U1\"},"
                                  + "{\"op\":\"connect\",\"a\":\"BT1.+\",\"b\":\"U1.IN\",\"net\":\"VIN\"},{\"op\":\"net\",\"pins\":[\"U1.COM\",\"BT1.-\"],\"name\":\"GND\"},{\"op\":\"net\",\"pins\":[\"U1.OUT\"],\"name\":\"VOUT\"}]}");
            return Ratio(s);
        }

        private static double Ratio(ApiSession s)
        {
            Ok(s, "circuit.run", "{\"firmware\":false}");
            Ok(s, "sim.step", "{\"dt\":0.01}");
            return (double)Ok(s, "circuit.voltage", "{\"node\":\"VOUT\"}") / (double)Ok(s, "circuit.voltage", "{\"node\":\"VIN\"}");
        }

        /// <summary>Resistors at random between IN, OUT, COM and two nodes inside, and what they make of the voltage by the node equations.</summary>
        private static (string Text, double Ratio) Network(Random r, string name)
        {
            string[] nodes = { "COM", "IN", "OUT", "a", "b" };
            var text = new StringBuilder(".subckt " + name + " IN OUT COM\n");
            var g = new double[5, 5];
            int k = 0;
            void Put(int i, int j)
            {
                double ohm = Math.Round(100 * Math.Pow(10, 3 * r.NextDouble()));
                text.Append($"R{++k} {nodes[i]} {nodes[j]} {(r.Next(2) == 0 ? N(ohm) : N(ohm / 1000) + "k")}\n");
                g[i, j] += 1 / ohm;
                g[j, i] += 1 / ohm;
            }

            Put(1, 3);
            Put(3, 2);
            Put(2, 4);
            Put(4, 0);
            for (int extra = r.Next(5); extra > 0; extra--)
            {
                int i = r.Next(5), j = r.Next(5);
                if (i != j) Put(i, j);
            }

            text.Append(".ends\n");
            // nodes OUT, a and b: the currents into each add to nothing, IN at 1 and COM at 0
            var m = new double[3, 4];
            for (int i = 0; i < 3; i++)
            {
                for (int j = 0; j < 5; j++)
                {
                    m[i, i] += g[i + 2, j];
                    if (j >= 2) m[i, j - 2] -= g[i + 2, j];
                }

                m[i, 3] = g[i + 2, 1];
            }

            for (int c = 0; c < 3; c++)
                for (int row = 0; row < 3; row++)
                {
                    if (row == c) continue;
                    double f = m[row, c] / m[c, c];
                    for (int j = c; j < 4; j++) m[row, j] -= f * m[c, j];
                }

            return (text.ToString(), m[0, 3] / m[0, 0]);
        }

        [Fact]
        public void ASubcircuitDoesWhatItsEquationsSay()
        {
            var r = new Random(20261224);
            var ratios = new Dictionary<string, double>();
            for (int f = 0; f < 5; f++)
            {
                var file = new StringBuilder("* resistor networks\n");
                for (int i = 0; i < 4; i++)
                {
                    string name = "NET" + f + "_" + i;
                    var (text, ratio) = Network(r, name);
                    file.Append(text);
                    ratios[name] = ratio;
                }

                Write("nets/set" + f + (f % 2 == 0 ? ".lib" : ".sub"), file.ToString());
            }

            using var s = Session();
            var got = Ok(s, "parts.import", "{\"paths\":\"nets\"}");
            Assert.Equal((5, 0, 0), ((int)got["files"]!, (int)got["errors"]!, ((JsonArray)got["left_out"]!).Count));
            var parts = (JsonArray)got["parts"]!;
            Assert.Equal(20, parts.Count);
            foreach (var p in parts)
            {
                Assert.Equal("spice added subcircuit IN OUT COM", $"{p!["kind"]} {p["state"]} {p["model"]} " + string.Join(" ", ((JsonArray)p["pins"]!).Select(x => (string)x!)));
                double told = OutOf(s, (string)p["id"]!), right = ratios[(string)p["name"]!];
                Assert.True(Math.Abs(told - right) < 2e-5, $"{p["name"]}: {told} for {right}");
            }

            Assert.Equal(20, ((JsonArray)Ok(s, "parts.list", "{\"query\":\"NET\"}")).Count(x => ((string)x!["id"]!).StartsWith("spice-net", StringComparison.Ordinal) && (string)x["id"]! != (string)x["part"]!));
        }

        [Fact]
        public void ADocumentTakesItsPartsAlong()
        {
            var (text, ratio) = Network(new Random(5), "DIVIDER");
            Write("divider.lib", text);
            using (var s = Session())
            {
                Ok(s, "parts.import", "{\"paths\":\"divider.lib\",\"out\":\"mine.rwlib\"}");
                Assert.Equal(ratio, OutOf(s, "spice-divider"), 4);
                Ok(s, "circuit.save", "{\"path\":\"board.rwproj\"}");
                Ok(s, "world.load", "{\"example\":\"car\"}");
                Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"spice-divider\",\"name\":\"Bolucu\",\"position\":[0.5,0.5,0.05]}]}");
                Ok(s, "world.save", "{\"path\":\"with.rwworld\"}");
            }

            // a computer that never had the library
            using var other = Session();
            Ok(other, "circuit.new");
            Assert.Contains("spice-divider", Refused(other, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"spice-divider\"}]}"), StringComparison.Ordinal);
            foreach (string file in new[] { "board.rwproj", "with.rwworld" })
            {
                var read = Ok(other, "project.validate", "{\"path\":\"" + file + "\"}");
                Assert.True((bool)read["clean"]!, read.ToJsonString());
            }

            Ok(other, "circuit.open", "{\"path\":\"board.rwproj\"}");
            Assert.Equal(ratio, Ratio(other), 4);

            using var third = Session();
            Ok(third, "world.load", "{\"path\":\"with.rwworld\"}");
            Assert.Contains("Bolucu", Ok(third, "world.describe").ToJsonString(), StringComparison.Ordinal);

            // and the library written holds the same part
            using var fourth = Session();
            var again = Assert.Single((JsonArray)Ok(fourth, "parts.import", "{\"paths\":[\"mine.rwlib\"]}")["parts"]!)!;
            Assert.Equal("robotwin spice-divider added", $"{again["kind"]} {again["id"]} {again["state"]}");
            Assert.Equal(ratio, OutOf(fourth, "spice-divider"), 4);
        }

        [Fact]
        public void TheSameFileGivesTheSamePart()
        {
            var lib = Catalogue();
            using var s = Session(lib);
            Write("x.lib", ".subckt HALF IN OUT COM\nR1 IN OUT 1k\nR2 OUT COM 1k\n.ends\n.model D9 D(IS=1e-14 RS=0.5)\n");
            string State(string args = "{\"paths\":\"x.lib\"}") => string.Join(" ", ((JsonArray)Ok(s, "parts.import", args)["parts"]!).Select(p => $"{p!["id"]}:{p["state"]}").OrderBy(x => x, StringComparer.Ordinal));
            int before = lib.Presets.Count;
            Assert.Equal("spice-d9:added spice-half:added", State("{\"paths\":\"x.lib\",\"dry_run\":true}"));
            Assert.Equal(before, lib.Presets.Count);
            Assert.Equal("spice-d9:added spice-half:added", State());
            Assert.Equal("spice-d9:same spice-half:same", State());
            Assert.Equal(before + 2, lib.Presets.Count);
            Assert.Equal(0.5, OutOf(s, "spice-half"), 4);

            Write("x.lib", ".subckt HALF IN OUT COM\nR1 IN OUT 3k\nR2 OUT COM 1k\n.ends\n.model D9 D(IS=1e-14 RS=0.5)\n");
            Assert.Equal("spice-d9:same spice-half:replaced", State());
            Assert.Equal(before + 2, lib.Presets.Count);
            Assert.Equal(0.25, OutOf(s, "spice-half"), 4);

            // the KiCad reader names what it maps itself against the catalogue; it must not count its own
            Write("My.kicad_sym", Symbols);
            string first = State("{\"paths\":\"My.kicad_sym\"}"), second = State("{\"paths\":\"My.kicad_sym\"}");
            Assert.Equal(first.Replace("added", "same", StringComparison.Ordinal), second);
        }

        /// <summary>A resistor the program knows, and a chip it does not.</summary>
        private const string Symbols = """
            (kicad_symbol_lib (version 20231120) (generator "test")
              (symbol "R" (property "Reference" "R" (at 0 0 0)) (property "Value" "R" (at 0 0 0)) (property "Footprint" "" (at 0 0 0))
                (symbol "R_1_1" (pin passive line (at 0 3.81 270) (length 1.27) (name "~") (number "1")) (pin passive line (at 0 -3.81 90) (length 1.27) (name "~") (number "2"))))
              (symbol "CHIP" (property "Reference" "U" (at 0 0 0)) (property "Value" "CHIP" (at 0 0 0)) (property "Footprint" "My:PAD3" (at 0 0 0))
                (symbol "CHIP_1_1" (pin power_in line (at -5 2 0) (length 2) (name "VDD") (number "1")) (pin power_in line (at -5 -2 0) (length 2) (name "GND") (number "2"))
                  (pin output line (at 5 0 180) (length 2) (name "Q") (number "3")))))
            """;

        [Fact]
        public void WhatTheWindowLetsOneChooseIsAnOption()
        {
            Write("k/My.kicad_sym", Symbols);
            Write("k/My.pretty/PAD3.kicad_mod", "(footprint \"PAD3\" (layer \"F.Cu\") (pad \"A\" smd rect (at -1 0) (size 0.8 0.8) (layers \"F.Cu\")) (pad \"2\" smd rect (at 0 0) (size 0.8 0.8) (layers \"F.Cu\")) (pad \"3\" smd rect (at 1 0) (size 0.8 0.8) (layers \"F.Cu\")))");
            Write("k/two.lib", ".subckt AMP 1 2 3 4\nR1 1 2 1k\nR2 3 4 1k\n.ends\n");
            using var s = Session();
            var plain = Ok(s, "parts.import", "{\"paths\":\"k\",\"dry_run\":true}");
            Assert.Contains(((JsonArray)plain["issues"]!), i => (string)i!["severity"]! == "error" && ((string)i["message"]!).Contains("PAD3", StringComparison.Ordinal) && ((string)i["item"]!).EndsWith("CHIP", StringComparison.Ordinal));
            var got = Ok(s, "parts.import", "{\"paths\":\"k\",\"names\":[\"CHIP\",\"amp\"],\"options\":{\"CHIP\":{\"pads\":{\"1\":\"A\"}},\"AMP\":{\"footprint\":\"DIP-8\",\"pin_names\":{\"1\":\"INP\",\"4\":\"GND\"}}}}");
            _out.WriteLine(got.ToJsonString());
            Assert.Equal(0, (int)got["errors"]!);
            var parts = ((JsonArray)got["parts"]!).ToDictionary(p => (string)p!["name"]!, p => p!);
            Assert.Equal(new[] { "AMP", "CHIP" }, parts.Keys.OrderBy(x => x, StringComparer.Ordinal));
            Assert.Equal("INP 2 3 GND | DIP-8 8", string.Join(" ", ((JsonArray)parts["AMP"]["pins"]!).Select(x => (string)x!)) + $" | {parts["AMP"]["footprint"]} {parts["AMP"]["pads"]}");
            Assert.Equal("PAD3 3", $"{parts["CHIP"]["footprint"]} {parts["CHIP"]["pads"]}");
            Assert.Null(parts["CHIP"]["model"]);
            Assert.Contains("PAD3", ((JsonArray)got["footprints"]!).Select(x => (string)x!));

            Assert.Contains("did you mean 'AMP'", Refused(s, "parts.import", "{\"paths\":\"k\",\"names\":\"AMPP\"}"), StringComparison.Ordinal);
            Assert.Contains("options.AMP", Refused(s, "parts.import", "{\"paths\":\"k\",\"options\":{\"AMP\":{\"pads\":{\"1\":\"2\"}}}}"), StringComparison.Ordinal);
            Assert.Contains("'9'", Refused(s, "parts.import", "{\"paths\":\"k\",\"options\":{\"AMP\":{\"pin_names\":{\"9\":\"X\"}}}}"), StringComparison.Ordinal);
            Assert.Contains("no part files", Refused(s, "parts.import", "{\"paths\":\"k/none\"}".Replace("k/none", Empty())), StringComparison.Ordinal);
        }

        /// <summary>Two libraries with a footprint of one name: the second part gets its own, and the first keeps the one it had.</summary>
        [Fact]
        public void AFootprintsNameIsNotTakenFromAnotherPart()
        {
            string mark = "RWT" + Guid.NewGuid().ToString("N").Substring(0, 6).ToUpperInvariant();
            string Fp(string name, double pitch) => "(footprint \"" + name + "\" (layer \"F.Cu\") " + string.Join(" ", Enumerable.Range(1, 3).Select(i => $"(pad \"{i}\" smd rect (at {N(i * pitch)} 0) (size 0.4 0.8) (layers \"F.Cu\"))")) + ")";
            foreach (var (lib, pitch) in new[] { ("A", 1.0), ("B", 0.5) })
            {
                Write(lib + "/My.kicad_sym", Symbols.Replace("My:PAD3", "My:" + mark, StringComparison.Ordinal).Replace("CHIP", "CHIP" + lib, StringComparison.Ordinal));
                Write(lib + "/My.pretty/" + mark + ".kicad_mod", Fp(mark, pitch));
            }

            using var s = Session();
            double Pitch(string id)
            {
                var fp = RobotTwin.CoreSim.Pcb.FootprintLibrary.Get(id)!;
                return Math.Abs(fp.Pads[1].X - fp.Pads[0].X);
            }

            string first = (string)Assert.Single((JsonArray)Ok(s, "parts.import", "{\"paths\":\"A\",\"names\":\"CHIPA\"}")["parts"]!)!["footprint"]!;
            Assert.Equal((mark, 1.0), (first, Math.Round(Pitch(first), 6)));
            string second = (string)Assert.Single((JsonArray)Ok(s, "parts.import", "{\"paths\":\"B\",\"names\":\"CHIPB\"}")["parts"]!)!["footprint"]!;
            Assert.StartsWith(mark + "@", second, StringComparison.Ordinal);
            Assert.Equal((0.5, 1.0), (Math.Round(Pitch(second), 6), Math.Round(Pitch(first), 6)));
            Assert.Equal("same " + second, Assert.Single((JsonArray)Ok(s, "parts.import", "{\"paths\":\"B\",\"names\":\"CHIPB\"}")["parts"]!) is { } p ? p["state"] + " " + p["footprint"] : null);

            // the catalogue's own footprints keep their names too
            var dip = CustomFootprint.From(RobotTwin.CoreSim.Pcb.FootprintLibrary.Get("DIP-8")!);
            int pads = dip.Pads.Count;
            dip.Pads.RemoveAt(0);
            dip.Save(Path.Combine(_dir, "dip.rwfp"));
            string named = (string)Assert.Single((JsonArray)Ok(s, "parts.import", "{\"paths\":\"dip.rwfp\"}")["footprints"]!)!;
            Assert.StartsWith("DIP-8@", named, StringComparison.Ordinal);
            Assert.Equal((pads, pads - 1), (RobotTwin.CoreSim.Pcb.FootprintLibrary.Get("DIP-8")!.Pads.Count, RobotTwin.CoreSim.Pcb.FootprintLibrary.Get(named)!.Pads.Count));
        }

        [Fact]
        public void APartThatCannotStandLeavesTheEarlierOne()
        {
            var lib = Catalogue();
            using var s = Session(lib);
            new CustomPart { Id = "mine", Name = "Mine", BasePartId = "resistor", Parameters = { ["resistance"] = "330" } }.Save(Path.Combine(_dir, "mine.rwpart"));
            Assert.Equal("added", (string)Assert.Single((JsonArray)Ok(s, "parts.import", "{\"paths\":\"mine.rwpart\"}")["parts"]!)!["state"]!);
            new CustomPart { Id = "mine", Name = "Mine", BasePartId = "nothing-like-it" }.Save(Path.Combine(_dir, "mine.rwpart"));
            var got = Ok(s, "parts.import", "{\"paths\":\"mine.rwpart\"}");
            Assert.Contains("nothing-like-it", (string)Assert.Single((JsonArray)got["left_out"]!)!["reason"]!, StringComparison.Ordinal);
            Assert.Equal("330", lib.FindPreset("mine")!.Parameters["resistance"]);

            // one of the catalogue's own is never replaced
            string own = lib.Presets.First(p => p.PartId == "resistor" && p.Id != "mine").Id;
            new CustomPart { Id = own, Name = "Not that one", BasePartId = "led" }.Save(Path.Combine(_dir, "own.rwpart"));
            Assert.Equal("refused", (string)Assert.Single((JsonArray)Ok(s, "parts.import", "{\"paths\":\"own.rwpart\"}")["parts"]!)!["state"]!);
            Assert.Equal("resistor", lib.FindPreset(own)!.PartId);
        }

        /// <summary>A download that stopped half way: the symbols before it are taken, a footprint without all its pads is not, and both are told.</summary>
        [Fact]
        public void HalfAFileIsNotTakenForAWholeOne()
        {
            int end = Symbols.IndexOf("(name \"GND\")", StringComparison.Ordinal);
            Write("cut.kicad_sym", Symbols.Substring(0, end));
            Write("cut.pretty/PAD3.kicad_mod", "(footprint \"PAD3\" (layer \"F.Cu\") (pad \"1\" smd rect (at -1 0) (size 0.8 0.8) (layers \"F.Cu\")) (pad \"2\" smd rect (at 0 0)");
            Write("none.kicad_sym", "(kicad_symbol_lib (version 20231120) (generator \"test\"))");
            Write("none.lib", "* a comment\n");
            Directory.CreateDirectory(Path.Combine(_dir, "none.pretty"));
            using var s = Session();
            var got = Ok(s, "parts.import", "{\"paths\":\".\"}");
            _out.WriteLine(got.ToJsonString());
            Assert.Equal("R", string.Join(" ", ((JsonArray)got["parts"]!).Select(p => (string)p!["name"]!)));
            Assert.Empty((JsonArray)got["footprints"]!);
            string Told(string file) => Assert.Single((JsonArray)got["issues"]!, i => ((string?)i!["file"])?.EndsWith(file, StringComparison.Ordinal) == true)! is { } x ? x["severity"] + ": " + x["message"] : string.Empty;
            Assert.Matches("^error: the file is cut off: [0-9]+ parentheses are not closed", Told("cut.kicad_sym"));
            Assert.Matches("^error: the file is cut off: [0-9]+ parentheses are not closed", Told("PAD3.kicad_mod"));
            Assert.Equal("warning: The file has no parts.", Told("none.kicad_sym"));
            Assert.Equal("warning: The file has no parts.", Told("none.pretty"));
            Assert.StartsWith("error: no .model or .subckt", Told("none.lib"), StringComparison.Ordinal);
        }

        private string Empty()
        {
            Directory.CreateDirectory(Path.Combine(_dir, "empty"));
            return "empty";
        }

        [Fact]
        public void NothingOutsideTheWorkspaceIsRead()
        {
            string outside = Directory.CreateTempSubdirectory("rw-api-out").FullName;
            try
            {
                File.WriteAllText(Path.Combine(outside, "secret.inc"), ".subckt SECRET A B\nR1 A B 1k\n.ends\n");
                string there = Path.Combine(outside, "secret.inc").Replace('\\', '/');
                Write("a.lib", ".include \"" + there + "\"\n.include \"../" + Path.GetFileName(outside) + "/secret.inc\"\n.include inside.inc\n.subckt MINE A B\nR1 A B 1k\n.ends\n");
                Write("inside.inc", ".subckt INSIDE A B\nR1 A B 1k\n.ends\n");
                using var s = Session();
                var got = Ok(s, "parts.import", "{\"paths\":\"a.lib\"}");
                Assert.Equal("INSIDE MINE", string.Join(" ", ((JsonArray)got["parts"]!).Select(p => (string)p!["name"]!).OrderBy(x => x, StringComparer.Ordinal)));
                var missing = ((JsonArray)got["issues"]!).Where(i => ((string)i!["message"]!).Contains("secret.inc", StringComparison.Ordinal)).ToList();
                Assert.Equal(new[] { 1, 2 }, missing.Select(i => (int)i!["line"]!).OrderBy(x => x));
                Assert.Contains("workspace", Refused(s, "parts.import", "{\"paths\":\"" + there + "\"}"), StringComparison.Ordinal);
                Assert.Contains("workspace", Refused(s, "parts.import", "{\"paths\":\"a.lib\",\"out\":\"../x.rwlib\"}"), StringComparison.Ordinal);
                Assert.Contains("extension", Refused(s, "parts.import", "{\"paths\":\"a.exe\"}"), StringComparison.Ordinal);
            }
            finally
            {
                Directory.Delete(outside, true);
            }
        }

        /// <summary>Two files with a model of one name: the second is told, not dropped in silence; the same lines met twice are one.</summary>
        [Fact]
        public void ASecondModelOfANameIsTold()
        {
            Write("s/common.inc", ".model SHARED D(IS=1e-14)\n");
            Write("s/a.lib", ".include common.inc\n.subckt HALF IN OUT COM\nR1 IN OUT 1k\nR2 OUT COM 1k\n.ends\n");
            Write("s/b.lib", ".include common.inc\n.subckt half IN OUT COM\nR1 IN OUT 3k\nR2 OUT COM 1k\n.ends\n");
            using var s = Session();
            var got = Ok(s, "parts.import", "{\"paths\":[\"s/a.lib\",\"s/b.lib\"]}");
            Assert.Equal("HALF SHARED", string.Join(" ", ((JsonArray)got["parts"]!).Select(p => (string)p!["name"]!).OrderBy(x => x, StringComparer.Ordinal)));
            var told = Assert.Single((JsonArray)got["issues"]!)!;
            Assert.Equal("'half' is in a.lib too; this one was not taken. | s/b.lib 2", told["message"] + " | " + told["file"] + " " + told["line"]);
            Assert.Equal(0.5, OutOf(s, "spice-half"), 4);
        }

        [Fact]
        public void WhatCannotBeTakenIsToldWithItsReason()
        {
            Write("m.lib", "* models\n.model GOOD D(IS=1e-14)\n.model ODD SW(RON=1)\n.subckt EMPTY A B\n.ends\n");
            Write("broken.fzp", "<module><title>");
            Write("not.kicad_sym", "(kicad_pcb (version 1))");
            Write("bare.kicad_mod", "(footprint \"bare\" (layer \"F.Cu\") (pad \"1\" smd rect (at 0 0) (size 1 1) (layers \"F.Cu\")))");
            using var s = Session();
            var got = Ok(s, "parts.import", "{\"paths\":\".\"}");
            _out.WriteLine(got.ToJsonString());
            Assert.Equal("GOOD", string.Join(" ", ((JsonArray)got["parts"]!).Select(p => (string)p!["name"]!)));
            var left = ((JsonArray)got["left_out"]!).ToDictionary(p => (string)p!["name"]!, p => (string)p!["reason"]!);
            Assert.True(new[] { "ODD", "EMPTY", "broken" }.All(left.ContainsKey), string.Join(" ", left.Keys));
            Assert.All(((JsonArray)got["issues"]!).Select(i => (string)i!["message"]!).Concat(left.Values), m => Assert.DoesNotMatch("[çğışöüÇĞİŞÖÜ]", m));
            Assert.Contains((JsonArray)got["issues"]!, i => (string?)i!["file"] == "not.kicad_sym" && ((string)i["message"]!).StartsWith("Not a KiCad symbol library", StringComparison.Ordinal));
            Assert.Contains((JsonArray)got["issues"]!, i => (string?)i!["item"] == "bare" && ((string)i["message"]!).StartsWith("no courtyard", StringComparison.Ordinal));
        }
    }
}
