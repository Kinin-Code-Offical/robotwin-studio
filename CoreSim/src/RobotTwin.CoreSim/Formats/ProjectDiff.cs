using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>
    /// [d16-9] A RobotWin file (.rwproj, .rwworld, .rwanalysis: a ZIP of JSON and text) as stable text, for git's textconv:
    /// every entry by name, JSON indented, a sketch and a HEX as they are, a picture or other binary as its size and SHA-256,
    /// and the save time left out, so two saves of the same project read the same and a change reads as the lines it changed.
    /// </summary>
    public static class ProjectText
    {
        private static readonly JsonSerializerOptions Indented = new JsonSerializerOptions
        {
            WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        private static readonly string[] TextExtensions = { ".json", ".ino", ".hex", ".ihex", ".c", ".cpp", ".h", ".hpp", ".txt", ".md", ".csv", ".py", ".st", ".xml", ".kicad_sch", ".kicad_pcb" };

        public static string Canonical(string path) => Canonical(File.ReadAllBytes(path));

        public static string Canonical(byte[] data)
        {
            if (!IsZip(data)) return Json(Encoding.UTF8.GetString(data), false);   // a project saved before packages: JSON
            using var ms = new MemoryStream(data, writable: false);
            using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
            var sb = new StringBuilder();
            foreach (var entry in zip.Entries.Where(e => e.FullName.Length > 0 && !e.FullName.EndsWith("/", StringComparison.Ordinal))
                         .OrderBy(e => e.FullName, StringComparer.Ordinal))
            {
                byte[] bytes;
                using (var s = entry.Open())
                using (var copy = new MemoryStream())
                {
                    s.CopyTo(copy);
                    bytes = copy.ToArray();
                }

                sb.Append("=== ").Append(entry.FullName).Append(" ===\n");
                string ext = Path.GetExtension(entry.FullName).ToLowerInvariant();
                if (IsZip(bytes))
                {
                    // a file inside the file (the Montaj's world): its own entries, indented by their path
                    foreach (var line in Canonical(bytes).Split('\n').Where(l => l.Length > 0)) sb.Append("  ").Append(line).Append('\n');
                }
                else if (TextExtensions.Contains(ext) && LooksLikeText(bytes))
                {
                    string text = Encoding.UTF8.GetString(bytes).TrimStart('﻿').Replace("\r\n", "\n");
                    sb.Append(ext == ".json" ? Json(text, entry.FullName.EndsWith("manifest.json", StringComparison.OrdinalIgnoreCase)) : text);
                    if (sb.Length > 0 && sb[sb.Length - 1] != '\n') sb.Append('\n');
                }
                else
                {
                    sb.Append("(binary, ").Append(bytes.Length.ToString(CultureInfo.InvariantCulture)).Append(" bytes, sha256 ").Append(Sha256(bytes)).Append(")\n");
                }
            }

            return sb.ToString();
        }

        private static bool IsZip(byte[] b) => b.Length >= 4 && b[0] == 0x50 && b[1] == 0x4B && b[2] == 0x03 && b[3] == 0x04;

        private static bool LooksLikeText(byte[] b) => !b.Take(8192).Contains((byte)0);

        internal static string Sha256(byte[] b)
        {
            using var sha = SHA256.Create();
            return string.Concat(sha.ComputeHash(b).Select(x => x.ToString("x2", CultureInfo.InvariantCulture)));
        }

        /// <summary>JSON indented, keys in their own order; a manifest without its save time; text that is not JSON as it is.</summary>
        private static string Json(string text, bool manifest)
        {
            JsonNode? node;
            try
            {
                node = JsonNode.Parse(text);
            }
            catch (JsonException)
            {
                return text.Replace("\r\n", "\n") + "\n";
            }

            if (manifest && node is JsonObject m)
                foreach (var key in m.Select(kv => kv.Key).Where(k => k.Equals("modified", StringComparison.OrdinalIgnoreCase)).ToList()) m.Remove(key);
            return (node?.ToJsonString(Indented) ?? "null").Replace("\r\n", "\n") + "\n";
        }
    }

    /// <summary>[d16-9] One difference between two versions of a project or a world.</summary>
    public sealed class ProjectChange
    {
        public ProjectChange(string kind, string subject, string detail, string? turkish = null)
        {
            Kind = kind;
            Subject = subject;
            Detail = detail;
            Turkish = turkish ?? detail;
        }

        /// <summary>part_added, part_removed, part_changed, net_added, net_removed, net_changed, firmware_added, firmware_removed,
        /// firmware_changed, object_added, object_removed, object_changed, cable_added, cable_removed, title_changed, entry_changed.</summary>
        public string Kind { get; }

        public string Subject { get; }
        public string Detail { get; }

        /// <summary>[b56-arayuz-kucukler] <see cref="Detail"/> in Turkish.</summary>
        public string Turkish { get; }

        public override string ToString() => Kind + " " + Subject + (Detail.Length > 0 ? ": " + Detail : string.Empty);
    }

    /// <summary>[b56-arayuz-kucukler] What two schematics have that the other has not, for a drawing of each: parts, wires and labels.</summary>
    public sealed class SchematicMarks
    {
        /// <summary>Of the old one, not in the new one.</summary>
        public List<object> Removed { get; } = new List<object>();

        /// <summary>Of the new one, not in the old one.</summary>
        public List<object> Added { get; } = new List<object>();

        /// <summary>The parts in both that are not the same: as they were, as they are.</summary>
        public List<(SchematicPart Old, SchematicPart New)> Changed { get; } = new List<(SchematicPart, SchematicPart)>();

        public bool Any => Removed.Count + Added.Count + Changed.Count > 0;
    }

    /// <summary>
    /// [d16-9] What changed between two versions of a project (.rwproj: its parts, their values, the nets, the boards' code,
    /// the board, the assembly) or of a world (.rwworld: its objects, where they are, their values, the cables), in the
    /// project's own words rather than as lines of JSON.
    /// </summary>
    public static class ProjectDiff
    {
        public static List<ProjectChange> Compare(string a, string b, PartLibrary library)
        {
            bool world = a.EndsWith(WorldDocument.Extension, StringComparison.OrdinalIgnoreCase);
            if (world != b.EndsWith(WorldDocument.Extension, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("a world and a project are not two versions of one file");
            return world ? Worlds(WorldDocument.Load(a), WorldDocument.Load(b)) : Projects(ProjectPackage.Load(a), ProjectPackage.Load(b), library);
        }

        private static string N(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

        /// <summary>What an object's line says, in both languages.</summary>
        private sealed class Said
        {
            private readonly List<string> _english = new List<string>(), _turkish = new List<string>();

            public void Add(string english, string? turkish = null)
            {
                _english.Add(english);
                _turkish.Add(turkish ?? english);
            }

            public void AddRange(IEnumerable<string> both)
            {
                foreach (string x in both) Add(x);
            }

            public bool Any => _english.Count > 0;

            public ProjectChange Of(string kind, string subject) => new ProjectChange(kind, subject, string.Join("; ", _english), string.Join("; ", _turkish));
        }

        private static IEnumerable<string> Params(IReadOnlyDictionary<string, string> a, IReadOnlyDictionary<string, string> b)
        {
            foreach (var key in a.Keys.Union(b.Keys, StringComparer.OrdinalIgnoreCase).OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
            {
                a.TryGetValue(key, out var x);
                b.TryGetValue(key, out var y);
                if (x == y) continue;
                yield return key + " " + (x ?? "–") + " → " + (y ?? "–");
            }
        }

        /// <summary>[b56-arayuz-kucukler] A part's changed values: one not written on the part is its kind's own, and Turkish has the value's name and unit.</summary>
        private static void Values(Said what, SchematicPart old, SchematicPart now, PartLibrary library)
        {
            foreach (var (key, was, value) in Values(old, now, library))
            {
                var def = library.Find(now.PartId)?.Parameters.FirstOrDefault(d => string.Equals(d.Key, key, StringComparison.OrdinalIgnoreCase));
                what.Add(key + " " + was + " → " + value, (def?.Label ?? key) + " " + was + " → " + value + (def?.Unit.Any(char.IsLetter) == true ? " " + def.Unit : string.Empty));
            }
        }

        private static IEnumerable<(string Key, string Was, string Is)> Values(SchematicPart old, SchematicPart now, PartLibrary library)
        {
            string Of(SchematicPart p, string key) =>
                p.Parameters.TryGetValue(key, out var own) ? own
                : p.PresetId != null && library.FindPreset(p.PresetId)?.Parameters.TryGetValue(key, out var preset) == true ? preset
                : library.Find(p.PartId)?.Parameters.FirstOrDefault(d => string.Equals(d.Key, key, StringComparison.OrdinalIgnoreCase))?.DefaultValue ?? "–";
            foreach (var key in old.Parameters.Keys.Union(now.Parameters.Keys, StringComparer.OrdinalIgnoreCase).OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
            {
                old.Parameters.TryGetValue(key, out var x);
                now.Parameters.TryGetValue(key, out var y);
                if (x == y) continue;
                string was = Of(old, key), value = Of(now, key);
                if (was != value) yield return (key, was, value);   // its kind's own value written on it changes nothing
            }
        }

        // ------------------------------------------------------------------ projects

        /// <summary>The parts of the new schematic with what each was in the old one: the same part by its identity (it survives a rename), then by its
        /// designator (files from before identities). <paramref name="left"/>: the old ones that are gone.</summary>
        private static Dictionary<SchematicPart, SchematicPart> Match(Schematic sa, Schematic sb, out List<SchematicPart> left)
        {
            var match = new Dictionary<SchematicPart, SchematicPart>();
            var rest = left = new List<SchematicPart>(sa.Parts);
            foreach (var p in sb.Parts.Where(p => p.Uid.Length > 0))
                if (rest.FirstOrDefault(x => x.Uid == p.Uid) is { } old)
                {
                    match[p] = old;
                    rest.Remove(old);
                }

            foreach (var p in sb.Parts.Where(p => !match.ContainsKey(p)))
                if (rest.FirstOrDefault(x => string.Equals(x.RefDes, p.RefDes, StringComparison.OrdinalIgnoreCase)) is { } old)
                {
                    match[p] = old;
                    rest.Remove(old);
                }

            return match;
        }

        /// <summary>[b56-arayuz-kucukler] What to mark on the drawings of two versions of a schematic. A wire is its path on its sheet, a label its name and place.</summary>
        public static SchematicMarks Marks(Schematic a, Schematic b, PartLibrary library)
        {
            var marks = new SchematicMarks();
            var match = Match(a, b, out var gone);
            foreach (var both in match)
            {
                SchematicPart now = both.Key, was = both.Value;
                if (was.RefDes != now.RefDes || was.PartId != now.PartId || was.PresetId != now.PresetId || !was.Position.Equals(now.Position) || was.Rotation != now.Rotation
                    || was.Mirror != now.Mirror || Values(was, now, library).Any()) marks.Changed.Add((was, now));
            }

            marks.Removed.AddRange(gone);
            marks.Added.AddRange(b.Parts.Where(p => !match.ContainsKey(p)));

            static string Path(SchematicWire w)
            {
                var points = w.Points.Select(p => N(p.X) + "," + N(p.Y)).ToList();
                string there = string.Join(" ", points);
                points.Reverse();
                string back = string.Join(" ", points);   // drawn from its other end it is the same wire
                return w.Sheet + ":" + (string.CompareOrdinal(there, back) < 0 ? there : back);
            }

            static string Tag(NetLabel l) => l.Sheet + ":" + l.Name + "@" + N(l.Position.X) + "," + N(l.Position.Y);

            void Apart<T>(IEnumerable<T> old, IEnumerable<T> now, Func<T, string> key) where T : class
            {
                var before = new HashSet<string>(old.Select(key), StringComparer.Ordinal);
                var after = new HashSet<string>(now.Select(key), StringComparer.Ordinal);
                marks.Removed.AddRange(old.Where(x => !after.Contains(key(x))));
                marks.Added.AddRange(now.Where(x => !before.Contains(key(x))));
            }

            Apart(a.Wires, b.Wires, Path);
            Apart(a.Labels, b.Labels, Tag);
            return marks;
        }

        public static List<ProjectChange> Projects(ProjectPackage a, ProjectPackage b, PartLibrary library)
        {
            var changes = new List<ProjectChange>();
            Schematic sa = a.Schematic, sb = b.Schematic;
            if (sa.Title != sb.Title) changes.Add(new ProjectChange("title_changed", sb.Title, sa.Title + " → " + sb.Title));

            var match = Match(sa, sb, out var left);   // new → old
            foreach (var p in left) changes.Add(new ProjectChange("part_removed", p.RefDes, p.PresetId ?? p.PartId));
            foreach (var p in sb.Parts)
            {
                if (!match.TryGetValue(p, out var old))
                {
                    changes.Add(new ProjectChange("part_added", p.RefDes, p.PresetId ?? p.PartId));
                    continue;
                }

                var what = new Said();
                if (old.RefDes != p.RefDes) what.Add("renamed from " + old.RefDes, "önceki adı " + old.RefDes);
                if (old.PartId != p.PartId || old.PresetId != p.PresetId) what.Add((old.PresetId ?? old.PartId) + " → " + (p.PresetId ?? p.PartId));
                Values(what, old, p, library);
                string boardWas = Design.MultiBoard.BoardOf(sa, old), boardIs = Design.MultiBoard.BoardOf(sb, p);   // [kart-secimi]
                if (boardWas != boardIs && !(Design.MultiBoard.IsMain(sa, boardWas) && Design.MultiBoard.IsMain(sb, boardIs))) what.Add("board " + boardWas + " → " + boardIs, "kart " + boardWas + " → " + boardIs);
                if (!old.Position.Equals(p.Position) || old.Rotation != p.Rotation || old.Mirror != p.Mirror)
                {
                    bool turned = old.Rotation != p.Rotation;
                    string way = "(" + N(old.Position.X) + ", " + N(old.Position.Y) + ") → (" + N(p.Position.X) + ", " + N(p.Position.Y) + ")", turn = old.Rotation + "° → " + p.Rotation + "°";
                    what.Add("moved " + way + (turned ? ", turned " + turn : string.Empty), "taşındı " + way + (turned ? ", döndürüldü " + turn : string.Empty));
                }

                if (what.Any) changes.Add(what.Of("part_changed", p.RefDes));
            }

            changes.AddRange(Nets(sa, sb, library, match));

            // the boards' code, by board
            foreach (var f in a.Firmware.Where(f => b.FirmwareFor(f.BoardRefDes) == null && !b.Firmware.Any(x => x.BoardUid != null && x.BoardUid == f.BoardUid)))
                changes.Add(new ProjectChange("firmware_removed", f.BoardRefDes, f.FileName));
            foreach (var f in b.Firmware)
            {
                var old = a.Firmware.FirstOrDefault(x => x.BoardUid != null && x.BoardUid == f.BoardUid) ?? a.FirmwareFor(f.BoardRefDes);
                if (old == null)
                {
                    changes.Add(new ProjectChange("firmware_added", f.BoardRefDes, f.FileName));
                    continue;
                }

                var what = new Said();
                if (old.FileName != f.FileName) what.Add(old.FileName + " → " + f.FileName);
                if (old.Source != f.Source)
                {
                    var (plus, minus) = Lines(old.Source, f.Source);
                    what.Add("sketch +" + plus + " −" + minus + " lines", "çizim +" + plus + " −" + minus + " satır");
                }

                if (old.Hex != f.Hex) what.Add(f.Hex == null ? "built code removed" : old.Hex == null ? "built" : "built again", f.Hex == null ? "derlenmiş kod silindi" : old.Hex == null ? "derlendi" : "yeniden derlendi");
                if (old.Target != f.Target) what.Add(old.Target + " → " + f.Target);
                if (what.Any) changes.Add(what.Of("firmware_changed", f.BoardRefDes));
            }

            // what has no words of its own here: compared as its text
            void Entry(string name, object? x, object? y)
            {
                string tx = x == null ? string.Empty : JsonSerializer.Serialize(x, x.GetType());
                string ty = y == null ? string.Empty : JsonSerializer.Serialize(y, y.GetType());
                if (tx != ty) changes.Add(new ProjectChange("entry_changed", name, tx.Length == 0 ? "added" : ty.Length == 0 ? "removed" : "changed", tx.Length == 0 ? "eklendi" : ty.Length == 0 ? "silindi" : "değişti"));
            }

            Entry("pcb", sa.Board, sb.Board);
            // [kart-secimi] the other boards, each by its name, and what joins them
            foreach (string name in sa.ExtraBoards.Concat(sb.ExtraBoards).Select(x => x.Name).Distinct(StringComparer.OrdinalIgnoreCase))
                Entry("pcb " + name, Design.MultiBoard.Existing(sa, name), Design.MultiBoard.Existing(sb, name));
            Entry("harnesses", sa.Harnesses.Count > 0 ? sa.Harnesses : null, sb.Harnesses.Count > 0 ? sb.Harnesses : null);
            Entry("assembly", sa.Assembly, sb.Assembly);
            Entry("library", a.Parts.Count > 0 ? a.Parts : null, b.Parts.Count > 0 ? b.Parts : null);
            Entry("settings", a.Settings, b.Settings);
            Entry("montaj", a.Montaj != null ? ProjectText.Sha256(a.Montaj) : null, b.Montaj != null ? ProjectText.Sha256(b.Montaj) : null);
            return changes;
        }

        /// <summary>Lines added and taken away (as multisets: a moved line counts as neither).</summary>
        private static (int Plus, int Minus) Lines(string a, string b)
        {
            var count = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var l in a.Replace("\r\n", "\n").Split('\n')) count[l] = (count.TryGetValue(l, out int n) ? n : 0) + 1;
            int plus = 0;
            foreach (var l in b.Replace("\r\n", "\n").Split('\n'))
            {
                if (count.TryGetValue(l, out int n) && n > 0) count[l] = n - 1;
                else plus++;
            }

            return (plus, count.Values.Sum());
        }

        /// <summary>
        /// The nets that joined, split or changed: each net of the new version paired with the old one it shares the most pins
        /// with; the pins it gained and lost (by the parts' identities, named as they are now). A pin on no net is not a net.
        /// </summary>
        private static IEnumerable<ProjectChange> Nets(Schematic sa, Schematic sb, PartLibrary library, Dictionary<SchematicPart, SchematicPart> match)
        {
            // one key for a part in both versions: its place in the new one, or in the old one when it is gone
            var keyNew = sb.Parts.Select((p, i) => (p, i)).GroupBy(x => x.p.RefDes, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => "n" + g.First().i, StringComparer.OrdinalIgnoreCase);
            var oldToNew = match.ToDictionary(kv => kv.Value, kv => kv.Key);
            var keyOld = sa.Parts.Select((p, i) => (p, i)).GroupBy(x => x.p.RefDes, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => oldToNew.TryGetValue(g.First().p, out var now) ? "n" + sb.Parts.IndexOf(now) : "o" + g.First().i, StringComparer.OrdinalIgnoreCase);
            var shown = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < sa.Parts.Count; i++) shown["o" + i] = sa.Parts[i].RefDes;
            for (int i = 0; i < sb.Parts.Count; i++) shown["n" + i] = sb.Parts[i].RefDes;

            List<(string Name, HashSet<string> Pins)> Of(Schematic s, Dictionary<string, string> keys)
            {
                var list = new List<(string, HashSet<string>)>();
                foreach (var net in s.BuildNetlist(library).Nets)
                {
                    var pins = new HashSet<string>(net.Connections.Select(c => (keys.TryGetValue(c.RefDes, out var k) ? k : c.RefDes) + "." + c.Pin), StringComparer.OrdinalIgnoreCase);
                    if (pins.Count > 1 || !net.IsAutoNamed) list.Add((net.Name, pins));
                }

                return list;
            }

            var olds = Of(sa, keyOld);
            var news = Of(sb, keyNew);
            string Show(string pin)
            {
                int dot = pin.IndexOf('.');
                string part = pin.Substring(0, dot);
                return (shown.TryGetValue(part, out var r) ? r : part) + pin.Substring(dot);
            }

            var used = new HashSet<int>();
            foreach (var (name, pins) in news)
            {
                int best = -1, overlap = 0;
                for (int i = 0; i < olds.Count; i++)
                {
                    if (used.Contains(i)) continue;
                    int n = olds[i].Pins.Count(pins.Contains);
                    if (n > overlap || (n == overlap && n > 0 && string.Equals(olds[i].Name, name, StringComparison.OrdinalIgnoreCase)))
                    {
                        overlap = n;
                        best = i;
                    }
                }

                if (best < 0)
                {
                    yield return new ProjectChange("net_added", name, string.Join(", ", pins.Select(Show).OrderBy(x => x, Annotator.NaturalComparer)));
                    continue;
                }

                used.Add(best);
                var gained = pins.Where(p => !olds[best].Pins.Contains(p)).Select(Show).OrderBy(x => x, Annotator.NaturalComparer).ToList();
                var lost = olds[best].Pins.Where(p => !pins.Contains(p)).Select(Show).OrderBy(x => x, Annotator.NaturalComparer).ToList();
                var what = new Said();
                if (!string.Equals(olds[best].Name, name, StringComparison.Ordinal)) what.Add("was " + olds[best].Name, "önceki adı " + olds[best].Name);
                if (gained.Count > 0) what.Add("+ " + string.Join(", ", gained));
                if (lost.Count > 0) what.Add("− " + string.Join(", ", lost));
                if (what.Any) yield return what.Of("net_changed", name);
            }

            for (int i = 0; i < olds.Count; i++)
                if (!used.Contains(i)) yield return new ProjectChange("net_removed", olds[i].Name, string.Join(", ", olds[i].Pins.Select(Show).OrderBy(x => x, Annotator.NaturalComparer)));
        }

        // ------------------------------------------------------------------ worlds

        public static List<ProjectChange> Worlds(WorldDocument a, WorldDocument b)
        {
            var changes = new List<ProjectChange>();
            if (a.Title != b.Title) changes.Add(new ProjectChange("title_changed", b.Title, a.Title + " → " + b.Title));
            var before = a.Objects.GroupBy(o => o.Id).ToDictionary(g => g.Key, g => g.First());
            var after = b.Objects.GroupBy(o => o.Id).ToDictionary(g => g.Key, g => g.First());
            string Label(WorldObject o) => o.Name.Length > 0 ? o.Name + " (" + o.Id + ")" : o.Id;
            foreach (var o in a.Objects.Where(o => !after.ContainsKey(o.Id))) changes.Add(new ProjectChange("object_removed", Label(o), o.PresetId ?? o.PartId ?? o.Shape));
            foreach (var o in b.Objects)
            {
                if (!before.TryGetValue(o.Id, out var old))
                {
                    changes.Add(new ProjectChange("object_added", Label(o), o.PresetId ?? o.PartId ?? o.Shape));
                    continue;
                }

                var what = new Said();
                if (old.Name != o.Name) what.Add("renamed from " + old.Name, "önceki adı " + old.Name);
                if (old.PartId != o.PartId || old.PresetId != o.PresetId) what.Add((old.PresetId ?? old.PartId) + " → " + (o.PresetId ?? o.PartId));
                WorldPose p = old.Pose, q = o.Pose;
                if (Math.Abs(p.X - q.X) > 1e-9 || Math.Abs(p.Y - q.Y) > 1e-9 || Math.Abs(p.Z - q.Z) > 1e-9)
                {
                    string way = "(" + N(p.X) + ", " + N(p.Y) + ", " + N(p.Z) + ") → (" + N(q.X) + ", " + N(q.Y) + ", " + N(q.Z) + ") m";
                    what.Add("moved " + way, "taşındı " + way);
                }

                if (Math.Abs(p.Roll - q.Roll) > 1e-9 || Math.Abs(p.Pitch - q.Pitch) > 1e-9 || Math.Abs(p.Yaw - q.Yaw) > 1e-9)
                {
                    string way = "(" + N(p.Roll) + ", " + N(p.Pitch) + ", " + N(p.Yaw) + ") → (" + N(q.Roll) + ", " + N(q.Pitch) + ", " + N(q.Yaw) + ")";
                    what.Add("turned " + way, "döndürüldü " + way);
                }

                if (old.Shape != o.Shape || old.SizeX != o.SizeX || old.SizeY != o.SizeY || old.SizeZ != o.SizeZ)
                {
                    string way = N(old.SizeX) + " × " + N(old.SizeY) + " × " + N(old.SizeZ) + " → " + N(o.SizeX) + " × " + N(o.SizeY) + " × " + N(o.SizeZ) + " m";
                    what.Add("size " + way, "boyut " + way);
                }

                if (old.Material != o.Material) what.Add("material " + old.Material + " → " + o.Material, "malzeme " + old.Material + " → " + o.Material);
                string Mass(string auto) => (old.MassKg is double m0 ? N(m0) : auto) + " → " + (o.MassKg is double m1 ? N(m1) : auto) + " kg";
                if (old.MassKg != o.MassKg) what.Add("mass " + Mass("auto"), "kütle " + Mass("otomatik"));
                if (old.IsStatic != o.IsStatic) what.Add(o.IsStatic ? "fixed" : "free", o.IsStatic ? "yerinde sabit" : "serbest");
                what.AddRange(Params(old.Parameters, o.Parameters));
                if ((old.Firmware?.Source ?? string.Empty) != (o.Firmware?.Source ?? string.Empty))
                {
                    var (plus, minus) = Lines(old.Firmware?.Source ?? string.Empty, o.Firmware?.Source ?? string.Empty);
                    what.Add("sketch +" + plus + " −" + minus + " lines", "çizim +" + plus + " −" + minus + " satır");
                }

                if (what.Any) changes.Add(what.Of("object_changed", Label(o)));
            }

            string Ends(WorldCable c) => string.Join(" – ", new[] { c.A.ToString(), c.B.ToString() }.OrderBy(x => x, StringComparer.Ordinal));
            var oldCables = new HashSet<string>(a.Cables.Select(Ends), StringComparer.Ordinal);
            var newCables = new HashSet<string>(b.Cables.Select(Ends), StringComparer.Ordinal);
            foreach (var c in a.Cables.Where(c => !newCables.Contains(Ends(c)))) changes.Add(new ProjectChange("cable_removed", Ends(c), c.Name));
            foreach (var c in b.Cables.Where(c => !oldCables.Contains(Ends(c)))) changes.Add(new ProjectChange("cable_added", Ends(c), c.Name + ", AWG " + N(c.Awg)));
            return changes;
        }
    }
}
