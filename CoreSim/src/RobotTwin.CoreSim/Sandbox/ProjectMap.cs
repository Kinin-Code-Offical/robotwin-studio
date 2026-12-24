using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[l10] [l11] One use of a project in a world: as a robot (its Montaj) or as a board placed on its own.</summary>
    public sealed class ProjectUse
    {
        /// <summary>The world (.rwworld) the project is used in.</summary>
        public string World { get; set; } = string.Empty;

        /// <summary>The project (.rwproj) used.</summary>
        public string Project { get; set; } = string.Empty;

        /// <summary>"robot" or "board".</summary>
        public string As { get; set; } = string.Empty;

        /// <summary>Its name in the world.</summary>
        public string Name { get; set; } = string.Empty;

        public RobotLinkState State { get; set; }
    }

    /// <summary>[l11] A document of a project folder, what it is and where it is used.</summary>
    public sealed class ProjectMapEntry
    {
        public string Path { get; set; } = string.Empty;

        /// <summary>project, model (a Parça document), world, part (a library part), library, analysis, recording.</summary>
        public string Kind { get; set; } = string.Empty;

        public string Title { get; set; } = string.Empty;

        public DateTime Modified { get; set; }

        /// <summary>It could not be read (another program's file with the extension, a file being written, a newer format).</summary>
        public bool Unreadable { get; set; }

        /// <summary>A project: the worlds it is in. A world: nothing.</summary>
        public List<ProjectUse> UsedIn { get; } = new List<ProjectUse>();

        /// <summary>A world: the projects it holds as robots and boards. A project: nothing.</summary>
        public List<ProjectUse> Uses { get; } = new List<ProjectUse>();
    }

    /// <summary>
    /// [l10] [l11] A project folder as a map: its circuits and robots (.rwproj), worlds, parts, libraries, analyses and
    /// recordings, and which world uses which project (as a robot or a board) and whether that use is up to date. So a
    /// circuit's users are seen before it is changed, and a world's sources at a glance.
    /// </summary>
    public static class ProjectMap
    {
        private static readonly (string Extension, string Kind)[] Kinds =
        {
            (RobotWinFormats.ProjectExtension, "project"), (Modeling.ModelDocument.Extension, "model"), (RobotWinFormats.WorldExtension, "world"), (RobotWinFormats.PartExtension, "part"),
            (RobotWinFormats.LibraryExtension, "library"), (".rwanalysis", "analysis"), (RobotWinFormats.RecordingExtension, "recording"),
        };

        /// <summary>The kind of a RobotWin file by its extension; null for any other file.</summary>
        public static string? KindOf(string path)
        {
            string ext = System.IO.Path.GetExtension(path);
            foreach (var (e, kind) in Kinds)
                if (string.Equals(ext, e, StringComparison.OrdinalIgnoreCase)) return kind;
            return null;
        }

        /// <summary>
        /// The folder's RobotWin documents (its subfolders to <paramref name="depth"/> levels; hidden folders, build output and
        /// backups left out), at most <paramref name="max"/>, and every world's robots and boards against their projects.
        /// </summary>
        /// <param name="reachable">whether a file a document names may be opened (an API session's workspace); null: every one</param>
        public static List<ProjectMapEntry> Scan(string folder, PartLibrary library, int depth = 3, int max = 500, Func<string?, bool>? reachable = null)
        {
            var files = new List<string>();
            Collect(System.IO.Path.GetFullPath(folder), depth, max, files);
            var entries = files.Select(f => Read(f)).ToList();
            var byPath = entries.ToDictionary(e => Key(e.Path), StringComparer.Ordinal);
            foreach (var world in entries.Where(e => e.Kind == "world" && !e.Unreadable))
            {
                if (WorldRobots.IsRobotFile(world.Path)) world.Kind = "robot";   // [l6] a Montaj of its own: a robot document
                foreach (var use in UsesOf(world.Path, library, reachable))
                {
                    world.Uses.Add(use);
                    if (byPath.TryGetValue(Key(use.Project), out var project)) project.UsedIn.Add(use);
                }
            }

            return entries.OrderBy(e => Rank(e.Kind)).ThenBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>[l10] Where a project is used among some worlds (a project folder's, the recent ones): each robot and board.</summary>
        public static List<ProjectUse> WhereUsed(string projectPath, IEnumerable<string> worldPaths, PartLibrary library)
        {
            string key = Key(projectPath);
            return worldPaths.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase)
                .SelectMany(w => UsesOf(w, library)).Where(u => Key(u.Project) == key).ToList();
        }

        /// <summary>The projects a world holds as robots and boards placed on their own, each with its state.</summary>
        /// <param name="reachable">whether a file a document names may be opened; null: every one</param>
        public static List<ProjectUse> UsesOf(string worldPath, PartLibrary library, Func<string?, bool>? reachable = null)
        {
            var uses = new List<ProjectUse>();
            WorldDocument world;
            try
            {
                world = WorldDocument.Load(worldPath);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is JsonException || ex is UnauthorizedAccessException || ex is NotSupportedException)
            {
                return uses;
            }

            string full = System.IO.Path.GetFullPath(worldPath);
            bool Open(string? path) => reachable?.Invoke(path) ?? true;
            foreach (var r in WorldRobots.Of(world))
                uses.Add(new ProjectUse { World = full, Project = r.SourcePath, As = "robot", Name = r.Name, State = Open(r.SourcePath) ? WorldRobots.StateOf(r, library, out _) : RobotLinkState.OutsideWorkspace });
            foreach (var d in WorldRobots.LinkedDesigns(world))
                uses.Add(new ProjectUse { World = full, Project = System.IO.Path.GetFullPath(d.SourcePath!), As = "board", Name = d.Name, State = Open(d.SourcePath) ? WorldRobots.DesignState(d, out _) : RobotLinkState.OutsideWorkspace });
            // [montaj-ortami] an assembly's circuits (read from their files), and the parts a world or an assembly holds
            // (a circuit in an assembly read "not used")
            if (world.IsAssembly)
                foreach (var s in world.AssemblySources.Where(s => !string.IsNullOrEmpty(s.Path)))
                    uses.Add(new ProjectUse { World = full, Project = System.IO.Path.GetFullPath(s.Path!), As = "assembly", Name = s.Title, State = RobotLinkState.UpToDate });
            foreach (var path in world.Objects.Where(o => !string.IsNullOrEmpty(o.ModelPath)).Select(o => o.ModelPath!).Distinct(StringComparer.OrdinalIgnoreCase))
                uses.Add(new ProjectUse { World = full, Project = System.IO.Path.GetFullPath(path), As = world.IsAssembly ? "assembly" : "part", Name = System.IO.Path.GetFileNameWithoutExtension(path), State = RobotLinkState.UpToDate });
            return uses;
        }

        private static ProjectMapEntry Read(string path)
        {
            var e = new ProjectMapEntry
            {
                Path = path, Kind = KindOf(path) ?? "other", Title = System.IO.Path.GetFileNameWithoutExtension(path),
                Modified = File.GetLastWriteTimeUtc(path),
            };
            try
            {
                if (e.Kind == "project")
                {
                    var (info, _) = ProjectPackage.Peek(path);
                    if (!string.IsNullOrWhiteSpace(info.Title)) e.Title = info.Title;
                }
                else if (e.Kind == "world" || e.Kind == "analysis" || e.Kind == "model")
                {
                    using var zip = PackedEntry.Open(path);
                    if (zip.GetEntry("manifest.json") is { } m)
                    {
                        using var reader = new StringReader(PackedEntry.Text(m));
                        var info = JsonSerializer.Deserialize<Manifest>(reader.ReadToEnd(), RobotWinFormats.Json);
                        if (!string.IsNullOrWhiteSpace(info?.Title)) e.Title = info!.Title;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is JsonException || ex is UnauthorizedAccessException || ex is NotSupportedException)
            {
                e.Unreadable = true;
            }

            return e;
        }

        private static void Collect(string folder, int depth, int max, List<string> files)
        {
            if (files.Count >= max || !Directory.Exists(folder)) return;
            try
            {
                foreach (var f in Directory.EnumerateFiles(folder).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    if (files.Count >= max) return;
                    if (KindOf(f) != null) files.Add(System.IO.Path.GetFullPath(f));
                }

                if (depth <= 0) return;
                foreach (var d in Directory.EnumerateDirectories(folder).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                {
                    string name = System.IO.Path.GetFileName(d);
                    if (name.StartsWith(".", StringComparison.Ordinal) || Skipped.Contains(name)) continue;
                    Collect(d, depth - 1, max, files);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // a folder that cannot be listed is left out
            }
        }

        private static readonly HashSet<string> Skipped = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "bin", "obj", "builds", "node_modules", "Yedekler", "backups", "__pycache__" };

        private static int Rank(string kind) => kind switch
        {
            "project" => 0,
            "robot" => 1,   // [l6]
            "model" => 1,
            "world" => 2,
            "part" => 3,
            "library" => 4,
            "analysis" => 5,
            "recording" => 6,
            _ => 7,
        };

        private static string Key(string path)
        {
            string full = System.IO.Path.GetFullPath(path);
            return System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows) ? full.ToUpperInvariant() : full;
        }
    }
}
