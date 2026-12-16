using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [proje] A project is a folder, and these are the things done to its documents from the project explorer: a new
    /// document of a kind made and saved in it (a circuit with its board and code, a part, a world), one renamed (its file
    /// and its title, and every world in the project that uses it pointed at the new name), duplicated, sent to the
    /// recycle bin, exported to a file elsewhere and imported from another project. A document carried to another
    /// project this way is used there like any other: a circuit becomes a robot or a board of its worlds.
    /// </summary>
    internal static class ProjectActions
    {
        /// <summary>The projects folder's name in each language of the interface.</summary>
        private static readonly string[] RootNames = { "RobotWin Projeleri", "RobotWin Projects" };

        /// <summary>Where new projects go unless the user picks another place: Documents\RobotWin Projects, in the interface's language.</summary>
        public static string DefaultRoot => Path.Combine(UserDirs.Documents, Lang.T(RootNames[0]));

        /// <summary>
        /// The folder above the projects: the one chosen in the settings, else <see cref="DefaultRoot"/>. [klasor-dili] The default one of another
        /// language is no choice: a new project wrote it into the settings, and it stayed Turkish in an English interface.
        /// </summary>
        public static string Root => AppSettings.Current.ProjectsFolder is { Length: > 0 } f && !IsDefault(f) ? f : DefaultRoot;

        /// <summary>Every folder that holds projects: <see cref="Root"/>, and the default ones made while the interface spoke another language.</summary>
        public static IEnumerable<string> Roots =>
            new[] { Root }.Concat(RootNames.Select(n => Path.Combine(UserDirs.Documents, n)).Where(Directory.Exists)).Distinct(StringComparer.OrdinalIgnoreCase);

        private static bool IsDefault(string folder) =>
            RootNames.Any(n => string.Equals(folder.Trim().TrimEnd('\\', '/'), Path.Combine(UserDirs.Documents, n), StringComparison.OrdinalIgnoreCase));

        /// <summary>The kinds a project's explorer can make: its key, its name, its icon, its file's extension.</summary>
        public static readonly (string Kind, string Name, string Icon, string Extension)[] Makeable =
        {
            ("project", "Devre ve kart", "I.Schematic", RobotWinFormats.ProjectExtension),
            ("model", "Parça", "I.Part", ModelDocument.Extension),
            ("robot", "Montaj", "I.Assembly", WorldDocument.Extension),   // [montaj-proje] the project's, not a circuit's
            ("world", "Dünya", "I.World", WorldDocument.Extension),
        };

        /// <summary>The files a project holds, for the open and import dialogs.</summary>
        public static string Filter => Lang.Filter("RobotWin belgeleri|*" + RobotWinFormats.ProjectExtension + ";*" + ModelDocument.Extension + ";*" + WorldDocument.Extension
                                                   + "|Devre ve kart (*.rwproj)|*" + RobotWinFormats.ProjectExtension + "|Parça (*.rwmodel)|*" + ModelDocument.Extension + "|Dünya (*.rwworld)|*" + WorldDocument.Extension);

        /// <summary>A file name in <paramref name="folder"/> not taken yet: "name.ext", else "name 2.ext", "name 3.ext"…</summary>
        public static string Unique(string folder, string name, string ext)
        {
            name = Clean(name);
            string path = Path.Combine(folder, name + ext);
            for (int k = 2; File.Exists(path) || Directory.Exists(path); k++) path = Path.Combine(folder, name + " " + k + ext);
            return path;
        }

        /// <summary>A folder name under <paramref name="parent"/> not taken yet.</summary>
        public static string UniqueFolder(string parent, string name)
        {
            name = Clean(name);
            string path = Path.Combine(parent, name);
            for (int k = 2; Directory.Exists(path) || File.Exists(path); k++) path = Path.Combine(parent, name + " " + k);
            return path;
        }

        /// <summary>A name made safe for a file: the characters Windows refuses out, trimmed, never empty.</summary>
        public static string Clean(string name)
        {
            var bad = Path.GetInvalidFileNameChars();
            var s = new string((name ?? string.Empty).Select(c => bad.Contains(c) ? '-' : c).ToArray()).Trim().TrimEnd('.');
            return s.Length == 0 ? "Belge" : s;
        }

        /// <summary>A new document of <paramref name="kind"/> made and saved in <paramref name="folder"/>; its path.</summary>
        public static string Create(string folder, string kind, string? name = null)
        {
            Directory.CreateDirectory(folder);
            switch (kind)
            {
                case "project":
                {
                    string path = Unique(folder, name ?? Lang.T("Devre"), RobotWinFormats.ProjectExtension);
                    var package = new ProjectPackage();
                    package.Schematic.Title = Path.GetFileNameWithoutExtension(path);
                    package.Schematic.EnsureProjectId();   // [montaj-proje] kept in its file: read again, it is the same circuit
                    package.Save(path);
                    return path;
                }

                case "model":
                {
                    string path = Unique(folder, name ?? Lang.T("Parça"), ModelDocument.Extension);
                    var doc = RobotWin.Studio.Modeling.ModelEditor.NewDocument();
                    doc.Title = Path.GetFileNameWithoutExtension(path);
                    // [montaj-proje] an identity of its own: one taken from the path was the same for a part made where a
                    // renamed one had been ("Part" → "Taban", a new "Part" → "Kol 1"), and a Montaj took them for one part
                    doc.Uid = Guid.NewGuid().ToString("N");
                    doc.Save(path);
                    return path;
                }

                case "robot":
                {
                    // [montaj-proje] an empty Montaj of the project's own: its circuits and parts dragged in from the explorer
                    string path = Unique(folder, name ?? Lang.T("Montaj"), WorldDocument.Extension);
                    new WorldDocument { Title = Path.GetFileNameWithoutExtension(path), IsAssembly = true }.Save(path);
                    return path;
                }

                case "world":
                {
                    string path = Unique(folder, name ?? Lang.T("Dünya"), WorldDocument.Extension);
                    var world = Examples.WorldTemplates.Find("empty")?.Build() ?? new WorldDocument();
                    world.Title = Path.GetFileNameWithoutExtension(path);
                    world.Save(path);
                    return path;
                }

                default:
                    throw new ArgumentException("kind");
            }
        }

        /// <summary>
        /// Renames a document: its file and its title; every world under <paramref name="root"/> that uses it (as a robot
        /// or a board) is pointed at the new file. The new path.
        /// </summary>
        public static string Rename(string path, string newName, string root)
        {
            string ext = Path.GetExtension(path), folder = Path.GetDirectoryName(path)!;
            string clean = Clean(newName);
            string target = Path.Combine(folder, clean + ext);
            if (string.Equals(target, path, StringComparison.OrdinalIgnoreCase))
            {
                // the same file name (a change of case, or the title only): the title follows
                Retitle(path, clean);
                return path;
            }

            if (File.Exists(target)) throw new IOException(string.Format(System.Globalization.CultureInfo.CurrentCulture, Lang.T("Bu adla bir belge zaten var: {0}"), Path.GetFileName(target)));
            // a robot's link remembers what its circuit was (its hash): a new name is not a new circuit, so the worlds that
            // use it learn the renamed one's hash too and stay up to date
            string? before = ProjectMap.KindOf(path) == "project" ? SourceHash(path) : null;
            File.Move(path, target);
            Retitle(target, clean);
            string? after = before != null ? SourceHash(target) : null;
            Retarget(root, path, target, before, after, clean);
            return target;
        }

        /// <summary>A copy of a document beside it ("name 2"), its title the new name; the copy's path.</summary>
        public static string Duplicate(string path)
        {
            string folder = Path.GetDirectoryName(path)!, ext = Path.GetExtension(path);
            string copy = Unique(folder, Path.GetFileNameWithoutExtension(path), ext);
            File.Copy(path, copy);
            Retitle(copy, Path.GetFileNameWithoutExtension(copy));
            Reidentify(copy);
            return copy;
        }

        /// <summary>Sends a document to the recycle bin (it can be restored from there); a command-line run deletes its own files.</summary>
        public static void Delete(string path)
        {
            if (Unattended.Active)
            {
                File.Delete(path);   // its own scratch projects: the user's recycle bin stays the user's
                return;
            }

            Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        }

        /// <summary>Copies documents from elsewhere into the project's folder (a name taken gets a number); the new paths.</summary>
        public static List<string> Import(string folder, IEnumerable<string> files)
        {
            var made = new List<string>();
            foreach (var f in files)
            {
                if (!File.Exists(f)) continue;
                string ext = Path.GetExtension(f);
                string target = Path.Combine(folder, Path.GetFileName(f));
                if (string.Equals(Path.GetFullPath(target), Path.GetFullPath(f), StringComparison.OrdinalIgnoreCase)) continue;   // already here
                if (File.Exists(target)) target = Unique(folder, Path.GetFileNameWithoutExtension(f), ext);
                File.Copy(f, target);
                Reidentify(target);
                made.Add(target);
            }

            return made;
        }

        /// <summary>
        /// [montaj-proje] A copy is a document of its own: a circuit gets a project id, a part an identity of its own (a copy
        /// kept the original's, and a Montaj or a world holding both took them for one).
        /// </summary>
        public static void Reidentify(string path)
        {
            switch (ProjectMap.KindOf(path))
            {
                case "project":
                {
                    var p = ProjectPackage.Load(path);
                    p.Schematic.ProjectId = Guid.NewGuid().ToString("N");
                    p.Save(path);
                    return;
                }

                case "model":
                {
                    var doc = ModelDocument.Load(path);
                    doc.Uid = Guid.NewGuid().ToString("N");
                    doc.Save(path);
                    return;
                }
            }
        }

        /// <summary>Gives a saved document a new title inside it (what the explorer, the tabs and the title block show).</summary>
        public static void Retitle(string path, string title)
        {
            switch (ProjectMap.KindOf(path))
            {
                case "project":
                {
                    var p = ProjectPackage.Load(path);
                    if (p.Schematic.Title == title) return;
                    p.Schematic.Title = title;
                    p.Save(path);
                    return;
                }

                case "model":
                {
                    var m = ModelDocument.Load(path);
                    if (m.Title == title) return;
                    m.Title = title;
                    m.Save(path);
                    return;
                }

                case "world":
                {
                    var w = WorldDocument.Load(path);
                    if (w.Title == title) return;
                    w.Title = title;
                    w.Save(path);
                    return;
                }
            }
        }

        /// <summary>A circuit's robot hash (what a world's robot remembers of it).</summary>
        private static string? SourceHash(string path)
        {
            try
            {
                return WorldRobots.SourceOfFile(path, PartLibrary.Default).Hash;   // [l6] a project or a robot document
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is System.Text.Json.JsonException || ex is UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>
        /// Every world under <paramref name="root"/> that uses <paramref name="from"/> as a robot or a board now uses
        /// <paramref name="to"/>; a robot up to date with it stays so (<paramref name="oldHash"/> → <paramref name="newHash"/>),
        /// a board's copy takes the new title. How many worlds changed.
        /// </summary>
        public static int Retarget(string root, string from, string to, string? oldHash = null, string? newHash = null, string? newTitle = null)
        {
            int changed = 0;
            string a = Path.GetFullPath(from);
            foreach (var e in ProjectMap.Scan(root, PartLibrary.Default).Where(e => e.Kind == "world" && !e.Unreadable))
            {
                try
                {
                    var w = WorldDocument.Load(e.Path);
                    bool touched = false;
                    foreach (var r in w.Robots ?? new List<WorldRobot>())
                        if (!string.IsNullOrEmpty(r.SourcePath) && string.Equals(Path.GetFullPath(r.SourcePath), a, StringComparison.OrdinalIgnoreCase))
                        {
                            r.SourcePath = Path.GetFullPath(to);
                            if (oldHash != null && newHash != null && r.SourceHash == oldHash) r.SourceHash = newHash;
                            touched = true;
                        }

                    foreach (var d in w.Designs)
                        if (!string.IsNullOrEmpty(d.SourcePath) && string.Equals(Path.GetFullPath(d.SourcePath), a, StringComparison.OrdinalIgnoreCase))
                        {
                            d.SourcePath = Path.GetFullPath(to);
                            if (newTitle != null && d.Package != null) d.Package.Schematic.Title = newTitle;   // the copy is the circuit, by its new name
                            touched = true;
                        }

                    if (!touched) continue;
                    w.Save(e.Path);
                    changed++;
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is System.Text.Json.JsonException || ex is UnauthorizedAccessException)
                {
                    // an unreadable world keeps its old link: the explorer marks it
                }
            }

            return changed;
        }
    }
}
