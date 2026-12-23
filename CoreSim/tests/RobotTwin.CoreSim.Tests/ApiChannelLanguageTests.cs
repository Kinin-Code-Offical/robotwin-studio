using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[kanal-dili] What an analysis recorded has an English name beside the app's: what is measured is translated, whose it is stays as it was named.</summary>
    public class ApiChannelLanguageTests
    {
        private static readonly Regex Turkish = new Regex("[ğüşıöçĞÜŞİÖÇ]");

        private readonly ITestOutputHelper _out;

        public ApiChannelLanguageTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!;
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        /// <summary>Every channel and every group of every ready-made world.</summary>
        [Fact]
        public void EveryChannelOfTheReadyWorldsHasItsEnglish()
        {
            var lacking = new ConcurrentDictionary<string, string>();
            int read = 0;
            Parallel.ForEach(Partitioner.Create(WorldCatalog.Names.ToList(), EnumerablePartitionerOptions.NoBuffering), new ParallelOptions { MaxDegreeOfParallelism = 4 }, world =>
            {
                using var s = new ApiSession();
                Ok(s, "world.load", "{\"example\":\"" + world + "\",\"world\":true,\"firmware\":false}");
                var names = new HashSet<string>(Ok(s, "world.describe")["objects"]!.AsArray().Select(o => (string)o!["name"]!), StringComparer.Ordinal);
                var run = Ok(s, "analysis.run", "{\"seconds\":0.02,\"accuracy\":\"fast\"}");
                var split = names.Where(n => n.Contains('/') || n.Contains(" · ")).OrderByDescending(n => n.Length).ToList();   // a name with a separator in it
                void Look(string english, string between, string was)
                {
                    foreach (string part in split.Aggregate(english, (t, n) => t.Replace(n, "")).Split(between))
                        if (!names.Contains(part) && Turkish.IsMatch(names.OrderByDescending(n => n.Length).Aggregate(part, (t, n) => n.Length > 2 ? t.Replace(n, "") : t))) lacking.TryAdd(part, world + ": " + was);
                }

                foreach (var g in run["groups"]!.AsArray()) Look((string)g!, "/", (string)g!);
                foreach (var c in Ok(s, "analysis.channels").AsArray())
                {
                    Look((string)c!["label_en"]!, " · ", (string)c["label"]!);
                    if (((string)c["unit"]!).Contains("dk")) lacking.TryAdd((string)c["unit"]!, world + ": " + (string)c["name"]!);   // "dev/dk", "L/dk": the minute
                    Look((string)c["group_en"]!, "/", (string)c["group"]!);
                    System.Threading.Interlocked.Increment(ref read);
                }

                foreach (var e in Ok(s, "analysis.events").AsArray()) Look((string)e!["source"]!, "/", (string)e["source"]!);
            });
            _out.WriteLine(read + " channels read");
            foreach (var l in lacking.OrderBy(l => l.Key, StringComparer.Ordinal)) _out.WriteLine("LACKS " + l.Key + "   (" + l.Value + ")");
            Assert.True(read > 5000, "only " + read + " channels");
            Assert.Empty(lacking);
        }

        /// <summary>The names the recorders write in their source, those of parts no ready-made world has (a satellite receiver, a living hinge) too.</summary>
        [Fact]
        public void EveryNameTheRecordersWriteHasItsEnglish()
        {
            string dir = AppContext.BaseDirectory;
            while (dir.Length > 3 && !File.Exists(Path.Combine(dir, "CHANGELOG.md"))) dir = Path.GetDirectoryName(dir)!;
            string analysis = Path.Combine(dir, "CoreSim", "src", "RobotTwin.CoreSim", "Analysis");
            var names = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (string file in Directory.GetFiles(Path.Combine(analysis, "Recording"), "WorldProbe*.cs").Append(Path.Combine(analysis, "AnalysisRun.Render.cs")))
            {
                string code = File.ReadAllText(file);
                void Take(string pattern, string before = "")
                {
                    foreach (Match m in Regex.Matches(code, pattern)) names.TryAdd(before + m.Groups[1].Value.Trim(), Path.GetFileName(file));
                }

                Take(@"\b(?:S|C|P|Chute)\(""[a-z0-9_-]+"", ""([^""]{3,})""");   // S("fix", "konum geçerli", …
                Take(@"(?:Name|name) \+ "" · ([^""]*[^"" ])""");   // o.Name + " · itki"
                Take(@"\bn \+ ""([^""]+)""", "3. ");   // one channel of several: "3. yansıma"
                Take(@"\bname \+ ""([^"" ·][^""]*)""", "menteşe 2 ");   // a hinge's
                Take(@"""([A-ZÇĞİÖŞÜ][^""/{]*)/[^""{]*""");   // a group, "Uçuş/Pervaneler"
                Take(@"""[A-ZÇĞİÖŞÜ][^""/{]*/([^""/{&]+)""");
            }

            var lacking = names.Where(n => n.Key.Count(char.IsLetter) > 2 && CatalogueEnglish.Say(n.Key) == n.Key).ToList();
            _out.WriteLine(names.Count + " names read");
            foreach (var n in lacking) _out.WriteLine("LACKS " + n.Key + "   (" + n.Value + ")");
            Assert.True(names.Count > 100, "only " + names.Count + " names were found");
            Assert.Empty(lacking);
        }

        /// <summary>The report a program asks for is in English to its last table, the channels in it too.</summary>
        [Fact]
        public void TheReportNamesItsChannelsInEnglish()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"z-axis\",\"world\":true,\"firmware\":false}");
            var names = Ok(s, "world.describe")["objects"]!.AsArray().Select(o => (string)o!["name"]!).OrderByDescending(n => n.Length).ToList();
            Ok(s, "analysis.run", "{\"seconds\":0.02,\"accuracy\":\"fast\"}");
            string path = Path.Combine(Path.GetTempPath(), "rw-kanal-dili-" + Guid.NewGuid().ToString("N") + ".html");
            try
            {
                Ok(s, "report.build", new JsonObject { ["path"] = path, ["sections"] = new JsonArray("measurements", "plots"), ["plots"] = new JsonArray("dev/O4/M1:RPM") }.ToJsonString());
                string text = System.Net.WebUtility.HtmlDecode(Regex.Replace(File.ReadAllText(path), "<style.*?</style>|<[^>]+>", " ", RegexOptions.Singleline));
                foreach (string n in names) text = text.Replace(n, "");
                var left = Regex.Matches(text, @"[\w/]*[ğüşıöçĞÜŞİÖÇ][\w/]*|dev/dk").Select(m => m.Value).Distinct().ToList();
                _out.WriteLine("left: " + string.Join(", ", left));
                Assert.Contains("rpm", text);
                Assert.Empty(left);
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>A channel is found by its group's English too, and an object keeps the name it was given.</summary>
        [Fact]
        public void AGroupIsFoundByItsEnglishName()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"car\",\"world\":true,\"firmware\":false}");
            Ok(s, "analysis.run", "{\"seconds\":0.02,\"accuracy\":\"fast\"}");
            var all = Ok(s, "analysis.channels").AsArray();
            var one = all.First(c => ((string)c!["group"]!).StartsWith("Gövdeler/", StringComparison.Ordinal))!;
            string turkish = (string)one["group"]!, english = (string)one["group_en"]!;
            _out.WriteLine($"{one["label"]} = {one["label_en"]}; {turkish} = {english}");
            Assert.StartsWith("Bodies/", english);
            Assert.Equal(turkish.Substring("Gövdeler/".Length), english.Substring("Bodies/".Length));
            JsonArray Of(string group) => Ok(s, "analysis.channels", new JsonObject { ["group"] = group }.ToJsonString()).AsArray();
            Assert.Equal(Of("Gövdeler").Select(c => (string)c!["name"]!), Of("Bodies").Select(c => (string)c!["name"]!));
        }
    }
}
