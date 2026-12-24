using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Formats;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[kicad-api] A draft written as a KiCad project through the API, its schematic opened again as a draft, and its board brought back after an edit in KiCad.</summary>
    public class ApiKiCadTests
    {
        private readonly ITestOutputHelper _out;

        public ApiKiCadTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Send(ApiSession s, string method, JsonObject args) =>
            JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = args }.ToJsonString())!)!;

        private static JsonNode Ok(ApiSession s, string method, JsonObject? args = null)
        {
            var r = Send(s, method, args ?? new JsonObject());
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static string Nets(JsonNode draft) => string.Join("\n", ((JsonArray)draft["nets"]!)
            .Select(n => (string)n!["name"]! + (n["ground"]?.GetValue<bool>() == true ? " (ground)" : string.Empty) + ": " + string.Join(" ", ((JsonArray)n["pins"]!).Select(x => (string)x!).OrderBy(x => x, StringComparer.Ordinal)))
            .OrderBy(x => x, StringComparer.Ordinal));

        private static string Parts(JsonNode draft) => string.Join("\n", ((JsonArray)draft["parts"]!)
            .Select(p => $"{p!["ref"]} {p["part"]} {p["preset"]} {p["params"]?.ToJsonString()}").OrderBy(x => x, StringComparer.Ordinal));

        [Fact]
        public void ADraftGoesToKiCadAndComesBack()
        {
            string dir = Directory.CreateTempSubdirectory("rw-apikicad").FullName;
            try
            {
                using var s = new ApiSession();
                Ok(s, "circuit.new", new JsonObject { ["title"] = "LED karti" });
                var sent = Ok(s, "circuit.edit", (JsonObject)JsonNode.Parse("""
                    {"ops":[{"op":"add_part","part":"bat-9v"},{"op":"add_part","part":"resistor","params":{"resistance":"1k"}},{"op":"add_part","part":"led5-red"},
                    {"op":"connect","a":"BT1.+","b":"R1.A","net":"VBAT"},{"op":"connect","a":"R1.B","b":"D1.A","net":"LED"},{"op":"net","pins":["D1.K","BT1.-"],"name":"GND"}]}
                    """)!);
                Ok(s, "pcb.layout");
                Ok(s, "pcb.edit", (JsonObject)JsonNode.Parse("""{"ops":[{"op":"route"},{"op":"pour","net":"GND"}]}""")!);
                string zip = Path.Combine(dir, "led.zip");
                var files = ((JsonArray)Ok(s, "pcb.export_kicad", new JsonObject { ["path"] = zip })["files"]!).Select(x => (string)x!).ToList();
                ZipFile.ExtractToDirectory(zip, dir);
                Assert.All(files, f => Assert.True(File.Exists(Path.Combine(dir, f)), f));

                // half a board, and a file that is none, are refused: they would take the tracks they do not have off this one
                string pcb = Path.Combine(dir, files.Single(f => f.EndsWith(".kicad_pcb", StringComparison.Ordinal)));
                string whole = File.ReadAllText(pcb);
                foreach (var (text, why) in new[] { (whole.Substring(0, whole.Length * 2 / 3), "the file is cut off"), ("(kicad_sch (version 1))", "Not a KiCad board"), (string.Empty, "Not a KiCad file") })
                {
                    File.WriteAllText(Path.Combine(dir, "half.kicad_pcb"), text);
                    Assert.Contains(why, (string)Send(s, "pcb.import_kicad", new JsonObject { ["path"] = Path.Combine(dir, "half.kicad_pcb") })["error"]!["message"]!, StringComparison.Ordinal);
                }

                // the board as it was written: nothing to take; moved there: taken only when asked to
                var same = Ok(s, "pcb.import_kicad", new JsonObject { ["path"] = pcb });
                Assert.True(((JsonArray)same["changes"]!).Count == 0 && (int)same["applied"]! == 0, same.ToJsonString());
                var before = ((JsonArray)Ok(s, "pcb.get")["components"]!).Single(c => (string)c!["ref"]! == "R1")!;
                double x = (double)before["x"]!, y = (double)before["y"]!;
                File.WriteAllText(pcb, MovedInKiCad(File.ReadAllText(pcb), "R1", 2.5, -1));
                var would = Ok(s, "pcb.import_kicad", new JsonObject { ["path"] = pcb, ["dry_run"] = true });
                _out.WriteLine(would.ToJsonString());
                var moved = Assert.Single((JsonArray)would["changes"]!, c => (string)c!["what"]! == "moved")!;
                Assert.Contains("R1 moved", (string)moved["text"]!, StringComparison.Ordinal);
                Assert.Equal(0, (int)would["applied"]!);
                Assert.Equal(x, (double)((JsonArray)Ok(s, "pcb.get")["components"]!).Single(c => (string)c!["ref"]! == "R1")!["x"]!, 6);
                Assert.True((int)Ok(s, "pcb.import_kicad", new JsonObject { ["path"] = pcb })["applied"]! > 0);
                var after = ((JsonArray)Ok(s, "pcb.get")["components"]!).Single(c => (string)c!["ref"]! == "R1")!;
                Assert.Equal(x + 2.5, (double)after["x"]!, 3);
                Assert.Equal(y - 1, (double)after["y"]!, 3);

                // the schematic, opened as a draft of its own, is the same circuit and runs
                var back = Ok(s, "circuit.open", new JsonObject { ["path"] = Path.Combine(dir, files.Single(f => f.EndsWith(".kicad_sch", StringComparison.Ordinal))) });
                Assert.Equal(Nets(sent), Nets(back));
                Assert.Equal(Parts(sent), Parts(back));
                Assert.Equal(3, (int)back["kicad"]!["mapped"]!);
                Assert.Empty((JsonArray)back["kicad"]!["left_out"]!);
                Ok(s, "circuit.run");
                Ok(s, "sim.step", new JsonObject { ["duration"] = 0.01 });
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        [Fact]
        public void AFileThatIsNotKiCadsIsSaidSo()
        {
            string dir = Directory.CreateTempSubdirectory("rw-apikicad").FullName;
            try
            {
                using var s = new ApiSession();
                string file = Path.Combine(dir, "a.kicad_sch");
                File.WriteAllText(file, "(kicad_pcb (version 1))");
                var refused = Send(s, "circuit.open", new JsonObject { ["path"] = file });
                Assert.Contains("not a KiCad schematic", (string)refused["error"]!["message"]!, StringComparison.Ordinal);
                Assert.DoesNotContain("değil", refused.ToJsonString(), StringComparison.Ordinal);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        /// <summary>The board file with one footprint dragged, as KiCad writes it: its (at x y angle).</summary>
        private static string MovedInKiCad(string text, string reference, double dx, double dy)
        {
            int property = text.IndexOf("(property \"Reference\" \"" + reference + "\"", StringComparison.Ordinal);
            int footprint = text.LastIndexOf("(footprint ", property, StringComparison.Ordinal);
            var at = new Regex(@"\(at (-?[0-9.]+) (-?[0-9.]+)").Match(text, footprint);
            double Of(int group) => double.Parse(at.Groups[group].Value, CultureInfo.InvariantCulture);
            return text.Substring(0, at.Index) + string.Format(CultureInfo.InvariantCulture, "(at {0} {1}", Of(1) + dx, Of(2) + dy) + text.Substring(at.Index + at.Length);
        }
    }
}
