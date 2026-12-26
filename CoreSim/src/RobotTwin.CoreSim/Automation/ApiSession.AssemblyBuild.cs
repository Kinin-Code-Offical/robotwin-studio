using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [montaj-kur-api] The draft's assembly put together from its circuit, its PCB and its code, and kept up to date with them,
    /// as the app's Montaj does when it is opened; other projects brought into it and taken out again
    /// (docs/gelistirici/tasarim/montaj-kur-api.md). It is written into the draft: assembly.open shows it as a world.
    /// </summary>
    public sealed partial class ApiSession
    {
        private const string AssemblyAnswer = "{changed, added, updated, removed, renamed: [{from, to}], left: [{ref, on_pcb}], cables_added, cables_removed, board_updated, " +
            "vehicle (put on a chassis by this call), notes[], projects: [{id, title, own, form, with_pcb, path?, found}], objects, joints, cables}";

        private void AddAssemblyBuildMethods()
        {
            Add("assembly.sync", "{form?: auto|with_pcb|loose_parts, dry_run=false} → " + AssemblyAnswer + " — brings the draft's assembly up to date with its projects, or puts it " +
                "together when it has none: every part of the circuit in its place, the PCB as one board, cables along the nets; what was moved or joined by hand stays", p =>
                ChangeAssembly(p, (world, package, report) =>
                {
                    string own = package.Schematic.EnsureProjectId();
                    if (J.Str(p, "form") is { } form && world.SourceOf(own) is { } known) known.Form = FormOf(form);
                    if (world.SourceOf(own) == null) Join(report, ProjectAssembly.Add(world, package, _host.Library, FormOf(J.Str(p, "form"))));
                    foreach (var source in world.AssemblySources.ToList())
                    {
                        bool itself = string.Equals(source.ProjectId, own, StringComparison.OrdinalIgnoreCase);
                        var from = itself ? package : OtherProject(source.Path);
                        if (from != null) Join(report, ProjectAssembly.Sync(world, from, _host.Library, itself ? null : source.Path));
                    }
                }));
            Add("assembly.add", "{path, form: auto|with_pcb|loose_parts = auto, dry_run=false} → " + AssemblyAnswer + " — brings another .rwproj into the draft's assembly, beside what is there", p =>
            {
                string path = SafePath(J.ReqStr(p, "path"), ".rwproj");
                if (!File.Exists(path)) throw ApiException.Missing("file", path);
                var other = Opened(path);
                return ChangeAssembly(p, (world, package, report) =>
                {
                    if (string.Equals(other.Schematic.EnsureProjectId(), package.Schematic.EnsureProjectId(), StringComparison.OrdinalIgnoreCase))
                        throw ApiException.BadParam("path", "is the draft's own project: assembly.sync brings it in");
                    Join(report, ProjectAssembly.Add(world, other, _host.Library, FormOf(J.Str(p, "form")), path));
                });
            });
            Add("assembly.remove", "{project: string (id or title, as assembly.sync lists them), dry_run=false} → " + AssemblyAnswer + " — takes a project out of the draft's assembly: its boards, parts and cables", p =>
            {
                string name = J.ReqStr(p, "project");
                return ChangeAssembly(p, (world, package, report) =>
                {
                    var found = world.AssemblySources.Where(s => string.Equals(s.ProjectId, name, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (found.Count == 0) found = world.AssemblySources.Where(s => string.Equals(s.Title, name, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (found.Count == 0) throw ApiException.Missing("project", name);
                    if (found.Count > 1) throw ApiException.BadParam("project", $"{found.Count} projects are called '{name}': give its id");
                    int cables = world.Cables.Count;
                    report.Removed += ProjectAssembly.RemoveProject(world, found[0].ProjectId);
                    report.CablesRemoved += cables - world.Cables.Count;
                });
            });
        }

        private static AssemblyForm FormOf(string? word) => word switch
        {
            null => AssemblyForm.Auto,
            "auto" => AssemblyForm.Auto,
            "with_pcb" => AssemblyForm.WithPcb,
            "loose_parts" => AssemblyForm.LooseParts,
            _ => throw ApiException.BadParam("form", "auto, with_pcb or loose_parts")
        };

        private static string FormWord(AssemblyForm form) => form switch { AssemblyForm.WithPcb => "with_pcb", AssemblyForm.LooseParts => "loose_parts", _ => "auto" };

        /// <summary>A copy of the draft's assembly (or a new one) changed and, unless it was only asked what would change, put back.</summary>
        private JsonNode ChangeAssembly(JsonObject? p, Action<WorldDocument, ProjectPackage, AssemblyReport> change)
        {
            bool dry = J.Bool(p, "dry_run", false);
            var draft = Draft;
            var before = dry ? null : new EditState { Kind = "circuit", Package = draft.ToBytes() };
            if (!dry) Known(draft);
            var package = Known(CopyOf(draft));
            var world = draft.Montaj != null ? WorldDocument.FromBytes(draft.Montaj)
                : new WorldDocument { Title = ProjectAssembly.TitleOf(package.Schematic) + NewNames.Of(" — montaj"), IsAssembly = true, ProjectId = package.Schematic.ProjectId };
            string was = world.ToJson();   // (its file has the time it was written in it)
            world.IsAssembly = true;   // one begun with assembly.open too
            if (string.IsNullOrEmpty(world.ProjectId)) world.ProjectId = package.Schematic.ProjectId;
            var report = new AssemblyReport();
            change(world, package, report);
            if (before != null && (draft.Montaj == null || report.Changed || world.ToJson() != was))
            {
                Remember(before);   // edit.undo takes it back as any edit of the draft
                world.CarryParts(_host.Library);
                draft.Montaj = world.ToBytes();
            }

            return AssemblyJson(world, package, report);
        }

        /// <summary>The project with an id of its own and its parts with theirs: the assembly knows them by these.</summary>
        private static ProjectPackage Known(ProjectPackage package)
        {
            package.Schematic.EnsureProjectId();
            package.Schematic.EnsurePartUids();
            return package;
        }

        /// <summary>Another project of the assembly, from its file; null when there is none to read here.</summary>
        private ProjectPackage? OtherProject(string? path)
        {
            if (path == null) return null;
            try
            {
                string full = SafePath(path, ".rwproj");
                return File.Exists(full) ? Opened(full) : null;
            }
            catch (Exception ex) when (ex is ApiException || ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is JsonException)
            {
                return null;
            }
        }

        private ProjectPackage Opened(string path)
        {
            var package = Known(ProjectPackage.Load(path));
            package.RegisterParts(_host.Library);
            return package;
        }

        private static void Join(AssemblyReport all, AssemblyReport one)
        {
            all.Added += one.Added;
            all.Updated += one.Updated;
            all.Removed += one.Removed;
            all.CablesAdded += one.CablesAdded;
            all.CablesRemoved += one.CablesRemoved;
            all.BoardUpdated |= one.BoardUpdated;
            all.Vehicle |= one.Vehicle;
            all.Notes.AddRange(one.Notes);
            all.Left.AddRange(one.Left);
            all.Renamed.AddRange(one.Renamed);
        }

        private JsonObject AssemblyJson(WorldDocument world, ProjectPackage package, AssemblyReport report)
        {
            string own = package.Schematic.EnsureProjectId();
            return new JsonObject
            {
                ["changed"] = report.Changed, ["added"] = report.Added, ["updated"] = report.Updated, ["removed"] = report.Removed,
                ["renamed"] = new JsonArray(report.Renamed.Select(r => (JsonNode)new JsonObject { ["from"] = r.From, ["to"] = r.To }).ToArray()),
                ["left"] = new JsonArray(report.Left.Select(l => (JsonNode)new JsonObject { ["ref"] = l.RefDes, ["on_pcb"] = l.OnPcb }).ToArray()),
                ["cables_added"] = report.CablesAdded, ["cables_removed"] = report.CablesRemoved, ["board_updated"] = report.BoardUpdated, ["vehicle"] = report.Vehicle,
                ["notes"] = new JsonArray(report.Notes.Distinct().Select(n => (JsonNode)CatalogueEnglish.Say(n)).ToArray()),
                ["projects"] = new JsonArray(world.AssemblySources.Select(s =>
                {
                    bool itself = string.Equals(s.ProjectId, own, StringComparison.OrdinalIgnoreCase);
                    var o = new JsonObject
                    {
                        ["id"] = s.ProjectId, ["title"] = s.Title, ["own"] = itself, ["form"] = FormWord(s.Form), ["with_pcb"] = s.UsedPcb,
                        ["found"] = itself || OtherProject(s.Path) != null
                    };
                    if (s.Path != null) o["path"] = s.Path;
                    return (JsonNode)o;
                }).ToArray()),
                ["objects"] = world.Objects.Count, ["joints"] = world.Joints.Count, ["cables"] = world.Cables.Count
            };
        }
    }
}
