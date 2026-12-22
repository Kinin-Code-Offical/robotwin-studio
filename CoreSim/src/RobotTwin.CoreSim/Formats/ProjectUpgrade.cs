using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>
    /// [proje-donusturme] A document an older version saved: which version it was, and what this version's form of it
    /// changes. Its main JSON is read and written again the way this version writes it, and the two are compared field by
    /// field: the fields this version adds, the ones it does not keep (what the old file had and this version does not
    /// know) and the values it writes otherwise. Nothing is written over: the new form goes to a temporary file.
    /// </summary>
    public static class ProjectUpgrade
    {
        /// <summary>What a conversion changes.</summary>
        public sealed class Report
        {
            public string SavedWith { get; set; } = string.Empty;
            public string Current { get; set; } = string.Empty;
            public int Added { get; set; }
            public int Dropped { get; set; }
            public int Changed { get; set; }

            /// <summary>A few of the fields (their path without indices) each way, for the notice.</summary>
            public List<string> AddedFields { get; } = new List<string>();
            public List<string> DroppedFields { get; } = new List<string>();
        }

        /// <summary>The version that saved a document: its manifest's; "0.0.0" for a file from before the ZIP form; null when unreadable.</summary>
        public static string? SavedWith(string path)
        {
            try
            {
                if (!RobotWinFormats.IsZip(path)) return "0.0.0";
                using var zip = ZipFile.OpenRead(path);
                var text = RobotWinFormats.ReadText(zip, "manifest.json");
                if (text == null) return null;
                return JsonSerializer.Deserialize<Manifest>(text, RobotWinFormats.Json)?.AppVersion;
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is JsonException || ex is UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>Whether version <paramref name="saved"/> is older than <paramref name="current"/> (major, minor, patch; anything after them ignored).</summary>
        public static bool IsOlder(string saved, string current) => Compare(Parse(saved), Parse(current)) < 0;

        private static int[] Parse(string v)
        {
            var parts = Regex.Matches(v ?? string.Empty, @"\d+").Cast<Match>().Take(3).Select(m => int.TryParse(m.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 0).ToList();
            while (parts.Count < 3) parts.Add(0);
            return parts.ToArray();
        }

        private static int Compare(int[] a, int[] b)
        {
            for (int i = 0; i < 3; i++)
                if (a[i] != b[i])
                    return a[i].CompareTo(b[i]);
            return 0;
        }

        /// <summary>
        /// The conversion of a document saved by an older version than <paramref name="current"/>; null when it is not older,
        /// is not a project, world or part, or this version would write it just as it is (nothing is converted then: the file
        /// is not kept aside, marked changed or spoken of). One that cannot be read comes back with no counts.
        /// </summary>
        public static Report? Check(string path, string current)
        {
            string? saved = SavedWith(path);
            if (saved == null || !IsOlder(saved, current)) return null;
            string ext = Path.GetExtension(path).ToLowerInvariant();
            string entry = ext switch
            {
                RobotWinFormats.ProjectExtension or ".rwsch" => "schematic.json",
                WorldDocument.Extension => "world.json",
                ModelDocument.Extension => "model.json",
                _ => string.Empty
            };
            if (entry.Length == 0) return null;
            string tmp = Path.Combine(Path.GetTempPath(), "robotwin-upgrade-" + Guid.NewGuid().ToString("N") + ext);
            try
            {
                var old = RobotWinFormats.IsZip(path) ? Leaves(path, entry) : Flatten(JsonNode.Parse(File.ReadAllText(path)));
                switch (entry)
                {
                    case "schematic.json":
                        ProjectPackage.Load(path).Save(tmp);
                        break;
                    case "world.json":
                        WorldDocument.Load(path).Save(tmp);
                        break;
                    default:
                        ModelDocument.Load(path).Save(tmp);
                        break;
                }

                var report = new Report { SavedWith = saved, Current = current };
                var now = Leaves(tmp, entry);
                foreach (var kv in now)
                {
                    if (!old.TryGetValue(kv.Key, out var was)) report.Added++;
                    else if (was != kv.Value) report.Changed++;
                }

                foreach (var key in old.Keys)
                    if (!now.ContainsKey(key))
                        report.Dropped++;
                if (report.Added + report.Dropped + report.Changed == 0) return null;
                report.AddedFields.AddRange(Names(now.Keys.Where(k => !old.ContainsKey(k))));
                report.DroppedFields.AddRange(Names(old.Keys.Where(k => !now.ContainsKey(k))));
                return report;
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is JsonException || ex is UnauthorizedAccessException || ex is NotSupportedException)
            {
                return new Report { SavedWith = saved, Current = current };
            }
            finally
            {
                try
                {
                    if (File.Exists(tmp)) File.Delete(tmp);
                }
                catch (IOException)
                {
                }
            }
        }

        /// <summary>The leaves of every JSON document in a package but its manifest: the main one's by their own path, another's after its name.</summary>
        private static Dictionary<string, string> Leaves(string path, string main)
        {
            var all = new Dictionary<string, string>(StringComparer.Ordinal);
            using var zip = ZipFile.OpenRead(path);
            foreach (var e in zip.Entries)
            {
                if (!e.FullName.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || e.FullName == "manifest.json") continue;
                if (RobotWinFormats.ReadText(zip, e.FullName) is not { } text) continue;
                string before = e.FullName == main ? string.Empty : e.FullName + ".";
                foreach (var kv in Flatten(JsonNode.Parse(text))) all[before + kv.Key] = kv.Value;
            }

            return all;
        }

        /// <summary>Every leaf of a JSON tree by its path ("objects[3].pose.x"), its value as JSON text; at most 400 000 leaves.</summary>
        private static Dictionary<string, string> Flatten(JsonNode? root)
        {
            var leaves = new Dictionary<string, string>(StringComparer.Ordinal);
            void Walk(JsonNode? n, string at)
            {
                if (leaves.Count >= 400_000) return;
                switch (n)
                {
                    case JsonObject o:
                        foreach (var kv in o) Walk(kv.Value, at.Length == 0 ? kv.Key : at + "." + kv.Key);
                        break;
                    case JsonArray a:
                        for (int i = 0; i < a.Count; i++) Walk(a[i], at + "[" + i.ToString(CultureInfo.InvariantCulture) + "]");
                        break;
                    default:
                        leaves[at] = n?.ToJsonString() ?? "null";
                        break;
                }
            }

            Walk(root, string.Empty);
            return leaves;
        }

        /// <summary>The fields' names without their indices ("objects[].pose.x"), each once, the first five.</summary>
        private static IEnumerable<string> Names(IEnumerable<string> paths) =>
            paths.Select(p => Regex.Replace(p, @"\[\d+\]", "[]")).Distinct(StringComparer.Ordinal).Take(5);
    }
}
