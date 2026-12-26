using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[ai-proje-uretim] One thing that keeps a document from opening whole and editable in the app.</summary>
    public sealed class ProjectDocumentIssue
    {
        public string Document { get; set; } = string.Empty;

        /// <summary>error (the app cannot open or edit it as made) or warning (it opens, but something is missing).</summary>
        public string Severity { get; set; } = "error";

        /// <summary>unreadable, unknown_part, broken_link, missing_file, missing_field, out_of_date, erc, no_firmware.</summary>
        public string Code { get; set; } = string.Empty;

        public string Subject { get; set; } = string.Empty;
        public string Detail { get; set; } = string.Empty;
    }

    /// <summary>
    /// [ai-proje-uretim] Opens a project's documents with the same loaders as the app and lists what would not open whole:
    /// files that do not read, parts the library does not know (the app shows them as empty boxes it cannot edit), joints,
    /// cables and sensors that point at no object, linked files that are not there or have changed, parts without the fields
    /// the app needs, and the circuit's electrical-rule errors.
    /// </summary>
    public static class ProjectValidator
    {
        /// <param name="reachable">whether a file a document names may be opened (an API session's workspace); null: every one</param>
        public static List<ProjectDocumentIssue> Validate(string path, PartLibrary library, int depth = 3, Func<string?, bool>? reachable = null)
        {
            var issues = new List<ProjectDocumentIssue>();
            foreach (var file in Files(path, depth))
            {
                string kind = ProjectMap.KindOf(file) ?? "other";
                void Add(string severity, string code, string subject, string detail) =>
                    issues.Add(new ProjectDocumentIssue { Document = file, Severity = severity, Code = code, Subject = subject, Detail = detail });
                try
                {
                    switch (kind)
                    {
                        case "project":
                            Project(ProjectPackage.Load(file), library, Add);
                            break;
                        case "world":
                            World(WorldDocument.Load(file), file, library, Add, reachable ?? (_ => true));
                            break;
                        case "part":
                            Part(CustomPart.Load(file), Add);
                            break;
                        case "model":
                            Modeling.ModelDocument.Load(file);
                            break;
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is JsonException || ex is UnauthorizedAccessException
                                           || ex is NotSupportedException || ex is FormatException || ex is ArgumentException || ex is InvalidOperationException)
                {
                    Add("error", "unreadable", Path.GetFileName(file), Told.Of(ex).English);
                }
            }

            return issues;
        }

        private static IEnumerable<string> Files(string path, int depth)
        {
            if (File.Exists(path))
            {
                yield return Path.GetFullPath(path);
                yield break;
            }

            if (!Directory.Exists(path)) throw new FileNotFoundException("no such file or folder", path);
            var pending = new Queue<(string Dir, int Level)>();
            pending.Enqueue((Path.GetFullPath(path), 0));
            while (pending.Count > 0)
            {
                var (dir, level) = pending.Dequeue();
                foreach (var f in Directory.GetFiles(dir).OrderBy(x => x, StringComparer.Ordinal))
                    if (ProjectMap.KindOf(f) is "project" or "world" or "part" or "model") yield return f;
                if (level < depth)
                    foreach (var d in Directory.GetDirectories(dir).OrderBy(x => x, StringComparer.Ordinal)) pending.Enqueue((d, level + 1));
            }
        }

        private static void Project(ProjectPackage project, PartLibrary library, Action<string, string, string, string> add)
        {
            var custom = Brought(project.Parts);
            bool unknown = false;
            foreach (var part in project.Schematic.Parts)
            {
                if (string.IsNullOrWhiteSpace(part.RefDes)) add("error", "missing_field", part.PartId, "a part without a reference (R1, U2 …)");
                if (library.Find(part.PartId) != null || custom.Contains(part.PartId)) continue;
                unknown = true;
                add("error", "unknown_part", part.RefDes, "'" + part.PartId + "' is not in the library nor among the project's own parts: the app shows an empty box it cannot edit");
            }

            foreach (var c in new[] { project.Schematic.Board }.Concat(project.Schematic.ExtraBoards.Select(b => b.Document)).Where(b => b != null).SelectMany(b => b!.WithoutFootprint()))
                add("error", "unknown_footprint", c.RefDes, "'" + c.FootprintId + "' is not a footprint known here nor among the project's own: the part has no pads or holes on the board");

            foreach (var dup in project.Schematic.Parts.Where(p => !string.IsNullOrWhiteSpace(p.RefDes)).GroupBy(p => p.RefDes, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                add("error", "duplicate", dup.Key, dup.Count() + " parts share this reference");

            foreach (var part in project.Schematic.Parts)
            {
                var def = library.Find(part.PartId);
                if (def == null || def.Symbol != SymbolKind.Board) continue;
                if (project.FirmwareFor(part.RefDes) == null) add("warning", "no_firmware", part.RefDes, "a programmable part with no sketch");
            }

            if (unknown || custom.Count > 0) return;   // the rules want every part known
            // [sema-api] with the severities and the accepted markers its owner set, as the Circuit page counts them
            foreach (var v in ErcPolicy.Apply(project.Schematic, ElectricalRulesChecker.Check(project.Schematic, library)).Shown.Where(v => v.Severity == ErcSeverity.Error))
                add("error", "erc", v.RefDes ?? v.Net ?? v.Code, v.Code + ": " + v.English);
        }

        /// <summary>The parts a document brings, by what a part placed from them names: their own id, or the definition they come with.</summary>
        private static HashSet<string> Brought(IEnumerable<CustomPart> parts) =>
            new HashSet<string>(parts.SelectMany(p => p.Definition != null || p.Module != null ? new[] { p.Id, p.BasePartId } : new[] { p.Id }), StringComparer.OrdinalIgnoreCase);

        private static void World(WorldDocument world, string file, PartLibrary library, Action<string, string, string, string> add, Func<string?, bool> reachable)
        {
            var custom = Brought(world.Parts.Concat(world.Designs.SelectMany(d => d.Package.Parts)));
            var ids = new HashSet<string>(world.Objects.Select(o => o.Id), StringComparer.Ordinal);
            foreach (var o in world.Objects)
            {
                if (o.PartId != null && o.Kind == WorldObjectKind.Component && library.Find(o.PartId) == null && !custom.Contains(o.PartId) && o.Robot == null)
                    add("error", "unknown_part", o.Name, "'" + o.PartId + "' is not in the library");
                if (string.IsNullOrEmpty(o.ModelPath)) continue;
                if (!reachable(Resolve(file, o.ModelPath!))) add("warning", "outside_workspace", o.Name, "its model " + o.ModelPath + " is outside the API's workspace: not looked at");
                else if (!File.Exists(Resolve(file, o.ModelPath!)))
                    add("error", "missing_file", o.Name, "its model " + o.ModelPath + " is not there");
            }

            foreach (var j in world.Joints)
            {
                if (!ids.Contains(j.ObjectA)) add("error", "broken_link", j.RosName, "joint on " + j.ObjectA + ", which is no object of the world");
                if (j.ObjectB != null && !ids.Contains(j.ObjectB)) add("error", "broken_link", j.RosName, "joint on " + j.ObjectB + ", which is no object of the world");
            }

            foreach (var c in world.Cables)
                foreach (var end in new[] { c.A, c.B })
                    if (!string.IsNullOrEmpty(end.ObjectId) && !ids.Contains(end.ObjectId))
                        add("error", "broken_link", string.IsNullOrEmpty(c.Name) ? c.Id : c.Name, "cable end on " + end + ", which is no object of the world");

            foreach (var s in world.Sensors ?? new List<System.Text.Json.Nodes.JsonObject>())
            {
                string? on = (string?)s["object"];
                if (on != null && !ids.Contains(on) && world.Objects.All(o => o.Name != on))
                    add("error", "broken_link", (string?)s["name"] ?? "sensor", "a sensor on " + on + ", which is no object of the world");
            }

            foreach (var (material, parts) in WorldPhysics.UnknownMaterials(world))
                foreach (var o in parts) add("warning", "unknown_material", o.Name, "its material '" + material + "' is neither in the library nor among the project's own: it runs as PLA");

            foreach (var r in WorldRobots.Of(world))
            {
                if (!reachable(r.SourcePath))
                {
                    add("warning", "outside_workspace", r.Name, "its project " + r.SourcePath + " is outside the API's workspace: not looked at");
                    continue;
                }

                var state = WorldRobots.StateOf(r, library, out _);
                if (state == RobotLinkState.SourceMissing) add("error", "missing_file", r.Name, "its project " + r.SourcePath + " is not there");
                else if (state == RobotLinkState.SourceChanged) add("warning", "out_of_date", r.Name, "its project " + r.SourcePath + " has changed since it was placed");
                else if (state == RobotLinkState.SourceUnreadable) add("error", "unreadable", r.Name, "its project " + r.SourcePath + " does not read");
            }
        }

        private static void Part(CustomPart part, Action<string, string, string, string> add)
        {
            if (string.IsNullOrWhiteSpace(part.Id)) add("error", "missing_field", part.Name, "a part without an id");
            if (string.IsNullOrWhiteSpace(part.Name)) add("error", "missing_field", part.Id, "a part without a name");
            if (string.IsNullOrWhiteSpace(part.BasePartId) && part.Definition == null && part.Module == null)
                add("error", "missing_field", part.Id, "a part with neither a base part nor its own drawing");
        }

        private static string Resolve(string document, string path) =>
            Path.IsPathRooted(path) ? path : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(document) ?? ".", path));
    }
}
