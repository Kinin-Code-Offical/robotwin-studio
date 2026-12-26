using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ornek-dili] The ready examples read in English through the API: the names of their parts, their descriptions, their
    /// programs and what the built-in programs print; the machine is the same one in either language.
    /// </summary>
    public class ExampleTextTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;

        // the names that are the same in both languages: part numbers, brands and words English and Turkish share
        private static readonly HashSet<string> Same = new HashSet<string>(StringComparer.Ordinal)
        {
            "12 V", "5 V", "608ZZ", "LM8UU", "Arduino Uno", "Arduino Uno R3", "1S LiPo", "LiPo 2S", "2D LiDAR", "DualSense", "DualSense (pilot)", "ESC 20 A",
            "ESC M1", "ESC M2", "ESC M3", "ESC M4", "ESP32", "HC-SR04", "HPU1", "IMU", "IMU (MPU-6050)", "KNSB motor", "Modem", "Reset", "SCARA", "Servo (SG90)", "Stand",
            "18650 Li-ion 3.7 V", "4×AA NiMH 4.8 V", "LiPo 1S 3.7 V 300 mAh", "LiPo 2S 450 mAh", "LiPo 3S 850 mAh", "Motor 2212 1000KV", "8520 motor", "0.96\" OLED 128×64 (SSD1306)",
            "Mini drone", "isik",
        };

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        /// <summary>Every text of a document with where it stands, however deep it lies.</summary>
        private static void Texts(object? x, string at, List<(string At, string Text)> found, HashSet<object> seen, int depth = 0)
        {
            if (x == null || depth > 9) return;
            if (x is string s) { if (s.Length > 0) found.Add((at, s)); return; }
            var type = x.GetType();
            if (type.IsValueType || !seen.Add(x)) return;
            if (x is IDictionary pairs) { foreach (DictionaryEntry e in pairs) Texts(e.Value, at + "." + e.Key, found, seen, depth + 1); return; }
            if (x is IEnumerable list) { foreach (var e in list) Texts(e, at + "[]", found, seen, depth + 1); return; }
            if (type.Namespace?.StartsWith("RobotTwin", StringComparison.Ordinal) != true) return;
            foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                if (p.CanRead && p.GetIndexParameters().Length == 0 && (p.CanWrite || typeof(IEnumerable).IsAssignableFrom(p.PropertyType)))
                    Texts(p.GetValue(x), at + "." + p.Name, found, seen, depth + 1);
        }

        private static List<(string At, string Text)> Texts(object document)
        {
            var found = new List<(string, string)>();
            Texts(document, string.Empty, found, new HashSet<object>(ReferenceEqualityComparer.Instance));
            return found;
        }

        /// <summary>Nothing of a ready example stays Turkish but the engine's own keys (a material); a name the pack does not know is in the list above or missing from the pack.</summary>
        [Fact]
        public void EveryReadyExampleReadsInEnglish()
        {
            var left = new List<string>();
            int names = 0;
            void Look(string example, object document)
            {
                foreach (var (at, text) in Texts(document))
                {
                    if (at.EndsWith(".Material", StringComparison.Ordinal) || at.EndsWith(".flex.layer", StringComparison.Ordinal)) continue;
                    if (Regex.IsMatch(text, "[çğışÇĞİŞ]")) left.Add(example + " " + at + ": " + Regex.Match(text, ".*[çğışÇĞİŞ].*").Value.Trim());
                }
            }

            foreach (string name in WorldCatalog.Names)
            {
                var written = WorldCatalog.Build(name, Lib)!;
                var world = ExampleText.InEnglish(WorldCatalog.Build(name, Lib)!);
                Look(name, world);
                foreach (var (a, b) in written.Objects.Zip(world.Objects, (a, b) => (a.Name, b.Name)))
                {
                    names++;
                    if (a == b && CatalogueEnglish.Find(a) == null && !Same.Contains(a) && !Same.Contains(Regex.Replace(a, " [0-9]+$", string.Empty))) left.Add(name + " has no English for the name " + a);
                }
            }

            foreach (string name in new[] { "line-follower", "obstacle-avoider", "quadcopter" }) Look(name, ExampleText.InEnglish(VehicleRunner.Template(name, Lib)!));
            foreach (string name in CircuitExamples.Names) Look(name, ExampleText.InEnglish(CircuitExamples.Build(name, Lib)!));
            Assert.True(names > 300, "names looked at: " + names);
            Assert.Empty(left);
        }

        /// <summary>The names are only names: a robot arm, a PLC line, a press, a servo and a magnet that is told its target move bit for bit alike in both languages.</summary>
        [Theory]
        [InlineData("production-line", 3.0)]
        [InlineData("scara-cell", 2.0)]
        [InlineData("hydraulic-press", 2.0)]
        [InlineData("wind-lab", 1.0)]
        [InlineData("servo-arm", 0.5)]
        public void ItIsTheSameMachineInBothLanguages(string example, double seconds)
        {
            string Run(string language)
            {
                var world = WorldCatalog.Build(example, Lib)!;
                if (language == "en") ExampleText.InEnglish(world);
                using var r = new WorldRunner(world, new RunnerOptions { Seed = 3 });
                double t = 0;
                while (t < seconds - 1e-9) { r.Step(0.01); t += 0.01; }
                return string.Join("\n", world.Objects.Select(o => o.Id + " " + (r.Physics.PoseOf(o.Id) is { } p ? FormattableString.Invariant($"{p.Position.X:R} {p.Position.Y:R} {p.Position.Z:R}") : "-")));
            }

            Assert.Equal(Run("tr"), Run("en"));
        }

        /// <summary>The magnet of the wind lab draws the ball whatever the two are called: its target was kept by name, and in English it had none.</summary>
        [Fact]
        public void TheMagnetFindsItsTargetInEnglish()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"wind-lab\"}");
            string ball = (string)Ok(s, "object.list").AsArray().Single(o => (string)o!["name"]! == "Steel ball")!["id"]!;
            double At() => (double)Ok(s, "object.get_pose", "{\"id\":\"" + ball + "\"}")["position"]![0]!;
            double before = At();
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":60}");
            Assert.True(At() < before - 0.02, "the ball went from " + before + " to " + At());
            Assert.DoesNotContain(Ok(s, "events.poll").AsArray(), e => ((string?)e!["message"] ?? string.Empty).Contains("target"));
        }

        [Fact]
        public void TheApiLoadsThemInEnglishAndInTurkishWhenAsked()
        {
            using var s = new ApiSession();
            Assert.Equal("Line-following vehicle", (string)Ok(s, "world.load", "{\"example\":\"line-follower\",\"world\":false}")["title"]!);
            Assert.Equal("Çizgi izleyen araç", (string)Ok(s, "world.load", "{\"example\":\"line-follower\",\"world\":false,\"language\":\"tr\"}")["title"]!);
            string Names() => string.Join("|", Ok(s, "object.list").AsArray().Select(o => (string)o!["name"]!));

            Ok(s, "world.load", "{\"example\":\"wind-lab\",\"language\":\"tr\"}");
            Assert.Contains("Mıknatıs", Names());
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[0,0,0.5],\"name\":\"Kutu\"}]}");
            Assert.Contains("Mıknatıs", Names());   // built again for an edit: the same names
            Ok(s, "world.load", "{\"example\":\"wind-lab\"}");
            Assert.Contains("Magnet", Names());
            Assert.DoesNotContain("Mıknatıs", Names());
            Ok(s, "sim.snapshot", "{\"name\":\"a\"}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":2}");
            Ok(s, "sim.restore", "{\"id\":\"a\"}");
            Assert.Contains("Magnet", Names());

            var refused = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"world.load\",\"params\":{\"example\":\"car\",\"language\":\"de\"}}")!)!["error"]!;
            Assert.Contains("en | tr", (string)refused["message"]!);
            Assert.Contains("Magnet", Names());   // refused before anything changed
        }

        /// <summary>A built-in program prints in the language asked for: beside each build stands its English one.</summary>
        [Theory]
        [InlineData("en", "distance", "mesafe")]
        [InlineData("tr", "mesafe", "distance")]
        public void ABuiltInProgramPrintsInTheLanguage(string language, string said, string not)
        {
            var host = new ApiHostOptions();
            host.FirmwareSearchPath.Add(ReadyExampleTests.FirmwareDir());
            using var s = new ApiSession(host);
            Ok(s, "world.load", "{\"example\":\"obstacle-avoider\",\"language\":\"" + language + "\"}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":60}");
            string printed = Ok(s, "serial.read").ToJsonString();
            Assert.Contains(said, printed);
            Assert.DoesNotContain(not, printed);
        }

        /// <summary>A checkpoint file written before the examples came in English is played again in Turkish: its calls name the parts so.</summary>
        [Fact]
        public void AnOlderCheckpointFileKeepsItsTurkishNames()
        {
            string dir = Path.Combine(Path.GetTempPath(), "rw-ornek-dili-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = JsonValue.Create(Path.Combine(dir, "lab.rwstate"))!.ToJsonString();
                using var s = new ApiSession();
                Ok(s, "world.load", "{\"example\":\"wind-lab\",\"language\":\"tr\"}");
                Ok(s, "object.set_pose", "{\"id\":\"Pinpon topu\",\"velocity\":[0.1,0,0]}");
                Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":2}");
                Ok(s, "sim.checkpoint", "{\"path\":" + path + "}");
                using (var zip = System.IO.Compression.ZipFile.Open(Path.Combine(dir, "lab.rwstate"), System.IO.Compression.ZipArchiveMode.Update))
                    foreach (var name in zip.Entries.Select(e => e.FullName).Where(n => n.EndsWith(".json", StringComparison.Ordinal)).ToList())
                    {
                        var entry = zip.GetEntry(name)!;
                        JsonObject o;
                        using (var r = new StreamReader(entry.Open())) o = JsonNode.Parse(r.ReadToEnd())!.AsObject();
                        if (o["build"] is JsonObject build) build["core"] = "an older build";
                        if (o["load"] is JsonObject load) Assert.True(load.Remove("language"));
                        entry.Delete();
                        using var w = new StreamWriter(zip.CreateEntry(name).Open());
                        w.Write(o.ToJsonString());
                    }

                Assert.True((bool)Ok(s, "sim.checkpoint_restore", "{\"path\":" + path + ",\"replay\":true}")["replayed"]!);
                Assert.Contains(Ok(s, "object.list").AsArray(), o => (string)o!["name"]! == "Pinpon topu");
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }
    }
}
