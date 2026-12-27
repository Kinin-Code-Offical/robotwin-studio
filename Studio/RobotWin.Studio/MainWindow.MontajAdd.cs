using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio
{
    /// <summary>
    /// [montaj-proje] A Montaj is the project's own document that puts its circuits and parts together: made empty with
    /// + → Montaj, filled by dragging circuits and parts from the explorer onto it, or with their Montaja ekle. A world
    /// takes them too: a part as a body, a circuit or a Montaj as a robot linked to its file.
    /// </summary>
    public partial class MainWindow
    {
        /// <summary>The explorer's drag format: a project document's path.</summary>
        public const string ProjectFileFormat = "RobotWin.ProjectFile";

        /// <summary>Montaja ekle: the document into the Montaj in hand, else the project's open or saved one, else a new one.</summary>
        public void AddToMontaj(string path)
        {
            var tab = MontajForAdding();
            if (tab == null) return;
            if (AddFileTo(tab, path, null))
            {
                W.Activate(tab);
                if (_current != "world") Navigate("world");
            }
        }

        /// <summary>Dünyaya ekle: the document into the world in hand, else the project's open or saved one, else a new one.</summary>
        public void AddToWorld(string path)
        {
            var tab = WorldForAdding();
            if (tab == null) return;
            W.Activate(tab);
            if (_current != "world") Navigate("world");
            AddFileTo(tab, path, null);
        }

        /// <summary>
        /// [montaj-ortami] Dünyada dene: the assembly in hand saved and put into a world of the project (the one open, the
        /// project's, else a new one) as a group linked to its file; a world that already holds it brings it up to date.
        /// </summary>
        public void TryInWorld()
        {
            var tab = W.ActiveDocument;
            if (tab.World is not { IsAssembly: true }) return;
            string? path;
            if (tab.IsMontaj)
            {
                // a circuit's own assembly (made before assemblies were documents): saved with its circuit, placed from it
                if (!SaveMontajProject(tab, saveAs: false)) return;
                path = tab.OwnerProject?.FilePath;
            }
            else
            {
                if (tab.FilePath == null || tab.IsDirty) OnSave(this, new RoutedEventArgs());
                if (tab.FilePath == null || tab.IsDirty) return;   // not saved (cancelled)
                path = tab.FilePath;
            }

            if (path == null) return;
            var world = WorldForAdding();
            if (world == null) return;
            W.Activate(world);
            if (_current != "world") Navigate("world");
            if (!_world.RefreshFrom(path)) AddFileTo(world, path, null);
        }

        /// <summary>
        /// A project document put into a Montaj or a world (dropped at <paramref name="at"/> on the floor, metres, when
        /// given): a circuit's parts and cables into a Montaj (linked to the circuit: they follow it), a part's bodies
        /// (linked to its file: they follow its saves), a circuit or a Montaj into a world as a robot. False when nothing
        /// was added (said in the status).
        /// </summary>
        public bool AddFileTo(OpenDocument tab, string path, Point3D? at)
        {
            if (tab.World is not { } world) return false;
            string ext = Path.GetExtension(path).ToLowerInvariant();
            string name = Path.GetFileNameWithoutExtension(path);
            try
            {
                if (ext == ModelDocument.Extension) return AddPartFile(tab, world, path, at);
                if (world.IsAssembly && ext == RobotWinFormats.ProjectExtension) return AddCircuitFile(tab, world, path, at);
                if (!world.IsAssembly && (ext == RobotWinFormats.ProjectExtension || WorldRobots.IsRobotFile(path)))
                {
                    // a circuit or a Montaj in a world: a robot linked to its file
                    W.Activate(tab);
                    if (_current != "world") Navigate("world");
                    _world.PlaceRobot(path, at);
                    return true;
                }

                W.Status = Lang.T(world.IsAssembly ? "Montaja yalnız devre ve parça eklenir" : "Dünyaya yalnız parça, devre ve montaj eklenir") + ": " + Lang.Name(name);
                return false;
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is System.Text.Json.JsonException || ex is UnauthorizedAccessException)
            {
                W.Fail(Lang.T("Eklenemedi") + ": " + Path.GetFileName(path) + " · " + Lang.Of(ex));
                return false;
            }
        }

        /// <summary>A circuit's parts and cables into a Montaj, the circuit read from its open tab or its file.</summary>
        private bool AddCircuitFile(OpenDocument tab, WorldDocument world, string path, Point3D? at)
        {
            W.FlushActiveDesign();
            var open = W.FindOpen(path);
            var package = open == null ? ProjectPackage.Load(path) : open == W.DesignDocument ? W.Project : open.Package;
            bool hadId = !string.IsNullOrEmpty(package.Schematic.ProjectId);
            string pid = package.Schematic.EnsureProjectId();
            if (!hadId && open == null) package.Save(path);   // an identity kept in its file: read again, it is the same circuit
            string full = Path.GetFullPath(path);
            bool already = world.SourceOf(pid) != null || world.AssemblySources.Any(s => s.Path != null && string.Equals(Path.GetFullPath(s.Path), full, StringComparison.OrdinalIgnoreCase));
            if (already)
            {
                // a circuit without a stored identity got a new one each time it was read, and went in twice
                W.Status = Lang.T("Bu devre zaten montajda") + ": " + Lang.Name(Path.GetFileNameWithoutExtension(path));
                return false;
            }

            string summary = string.Empty;
            bool done = W.EditWorld(tab, () =>
            {
                var before = new HashSet<string>(world.Objects.Select(o => o.Id));
                var r = RobotTwin.CoreSim.Sandbox.ProjectAssembly.Add(world, package, W.Library, AssemblyForm.Auto, path, MontajGeometry());
                // a Montaj of its own reads every circuit from its file (it is no circuit's)
                if (world.SourceOf(pid) is { } source && source.Path == null && tab.OwnerProject == null) source.Path = path;
                summary = string.Join(", ", r.Lines().Select(Lang.T));   // line by line: the pack has each
                PlaceAt(world, world.Objects.Where(o => !before.Contains(o.Id)).ToList(), at);
                return true;
            });
            if (done) W.Status = Lang.T("Montaja eklendi") + ": " + Lang.Name(Path.GetFileNameWithoutExtension(path)) + (summary.Length > 0 ? " · " + summary : string.Empty);
            return done;
        }

        /// <summary>
        /// A part document's parts into a Montaj or a world, each a body of its own linked to the file (a save of the part
        /// updates it where it stands); one already in is brought up to date instead.
        /// </summary>
        private bool AddPartFile(OpenDocument tab, WorldDocument world, string path, Point3D? at)
        {
            // the part as it is on the part page when it is open there (saved or not), else as its file has it
            var doc = _model.Holds(path) ? _model.Editor.Doc : ModelDocument.Load(path);
            if (_model.Holds(path)) _model.Editor.FlushEditMesh();
            doc.EnsureUid(path);
            if (SharesIdentity(path, doc.Uid))
            {
                // made before parts had identities of their own: another part of the project is known by the same one
                // (a Montaj took Taban, Kol 1 and Kol 2 for one part). This one gets its own, kept in its file.
                doc.Uid = Guid.NewGuid().ToString("N");
                if (!_model.Holds(path)) doc.Save(path);
                else if (!_model.IsDirty) _model.SaveFile(saveAs: false);
            }

            var roots = doc.Objects.Where(o => o.ParentId == null && o.Visible).ToList();
            if (roots.Count == 0)
            {
                W.Status = Lang.T("Parçada eklenecek gövde yok") + ": " + Lang.Name(Path.GetFileNameWithoutExtension(path));
                return false;
            }

            int added = 0, updated = 0;
            bool done = W.EditWorld(tab, () =>
            {
                var fresh = new List<WorldObject>();
                foreach (var root in roots)
                {
                    if (ModelLinks.PartOf(doc, root) is not { } part) continue;
                    string key = ModelLinks.KeyOf(doc, root);
                    var wo = world.Objects.FirstOrDefault(o => o.ModelSource == key);
                    if (wo != null)
                    {
                        updated++;
                    }
                    else
                    {
                        // a part of one body is called what its document is called ("Tekerlek", not its "Cylinder")
                        string bodyName = roots.Count == 1 ? Path.GetFileNameWithoutExtension(path) : root.Name;
                        Lang.UserName(bodyName);
                        wo = world.AddModel(part.Mesh, bodyName, new WorldPose { X = part.Frame.X, Y = part.Frame.Y, Z = part.Frame.Z }, part.Material);
                        wo.ModelSource = key;
                        fresh.Add(wo);
                        added++;
                    }

                    ModelLinks.Apply(wo, part, root.Name, path);
                }

                if (fresh.Count == 0) return updated > 0;
                if (at == null) RobotTwin.CoreSim.Sandbox.ProjectAssembly.MoveBeside(world, W.Library, fresh, MontajGeometry());
                else PlaceAt(world, fresh, at);
                return true;
            });
            string what = Lang.Name(Path.GetFileNameWithoutExtension(path));
            if (done) W.Status = (added > 0 ? Lang.T(world.IsAssembly ? "Montaja eklendi" : "Dünyaya eklendi") : Lang.T("Güncellendi")) + ": " + what;
            return done;
        }

        /// <summary>Whether another part file beside <paramref name="path"/> (or one the open worlds hold) has the identity <paramref name="uid"/>.</summary>
        private bool SharesIdentity(string path, string uid)
        {
            string full = Path.GetFullPath(path);
            // a world's body of this identity taken from another file
            foreach (var d in W.Documents.Where(d => d.World != null))
                if (d.World!.Objects.Any(o => o.ModelSource != null && o.ModelSource.StartsWith(uid + "/", StringComparison.Ordinal)
                                               && !string.IsNullOrEmpty(o.ModelPath) && !string.Equals(o.ModelPath, full, StringComparison.OrdinalIgnoreCase)))
                    return true;
            string? dir = Path.GetDirectoryName(full);
            if (dir == null) return false;
            foreach (var f in Directory.EnumerateFiles(dir, "*" + ModelDocument.Extension))
            {
                if (string.Equals(Path.GetFullPath(f), full, StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    if (ModelDocument.Load(f).Uid == uid) return true;
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is System.Text.Json.JsonException || ex is UnauthorizedAccessException)
                {
                    // unreadable: not this part's twin
                }
            }

            return false;
        }

        /// <summary>New objects moved together so the middle of their footprint stands where they were dropped, on the floor.</summary>
        private void PlaceAt(WorldDocument world, List<WorldObject> objects, Point3D? at)
        {
            if (at is not { } p || objects.Count == 0) return;
            if (RobotTwin.CoreSim.Sandbox.ProjectAssembly.Extent(world, W.Library, objects, MontajGeometry()) is not { } box) return;
            double dx = p.X - (box.Min.X + box.Max.X) / 2, dy = p.Y - (box.Min.Y + box.Max.Y) / 2, dz = -box.Min.Z;
            foreach (var o in objects)
            {
                o.Pose.X += dx;
                o.Pose.Y += dy;
                o.Pose.Z += dz;
            }
        }

        /// <summary>[baska-dunya] A document this project's things may go into: its own, or one not saved anywhere yet. Another project's open world took them.</summary>
        private bool MayTake(OpenDocument d)
        {
            string? path = d.FilePath ?? d.OwnerProject?.FilePath;
            return path == null || ProjectFolder == null || InProject(path);
        }

        /// <summary>The Montaj to add to: the one in hand, an open one, the project's saved one (opened), else a new one.</summary>
        private OpenDocument? MontajForAdding()
        {
            if (W.ActiveDocument.World is { IsAssembly: true }) return W.ActiveDocument;
            var open = W.Documents.FirstOrDefault(d => d.World is { IsAssembly: true } && d.OwnerProject == null && InProject(d.FilePath))
                       ?? W.Documents.FirstOrDefault(d => d.World is { IsAssembly: true } && MayTake(d));
            if (open != null) return open;
            if (ProjectFolder is { } folder)
            {
                var saved = Directory.EnumerateFiles(folder, "*" + WorldDocument.Extension).FirstOrDefault(WorldRobots.IsRobotFile);
                if (saved != null)
                {
                    OpenFile(saved);
                    return W.FindOpen(saved);
                }
            }

            AddToProject("robot");   // a new, empty Montaj in the project
            return W.ActiveDocument.World is { IsAssembly: true } ? W.ActiveDocument : null;
        }

        /// <summary>The world to add to: the one in hand, an open one, the project's saved one (opened), else a new one.</summary>
        private OpenDocument? WorldForAdding()
        {
            if (W.ActiveDocument.World is { IsAssembly: false }) return W.ActiveDocument;
            var open = W.Documents.FirstOrDefault(d => d.World is { IsAssembly: false } && !d.IsEmbedded && InProject(d.FilePath))
                       ?? W.Documents.FirstOrDefault(d => d.World is { IsAssembly: false } && !d.IsEmbedded && MayTake(d));
            if (open != null) return open;
            if (ProjectFolder is { } folder)
            {
                var saved = Directory.EnumerateFiles(folder, "*" + WorldDocument.Extension).FirstOrDefault(f => !WorldRobots.IsRobotFile(f));
                if (saved != null)
                {
                    OpenFile(saved);
                    return W.FindOpen(saved);
                }
            }

            AddToProject("world");
            return W.ActiveDocument.World is { IsAssembly: false } ? W.ActiveDocument : null;
        }

        /// <summary>The project's circuits and parts (title, file, whether a part), for a Montaj's + Ekle.</summary>
        public IEnumerable<(string Title, string Path, bool Part)> ProjectSources()
        {
            if (ProjectFolder is not { } folder || !Directory.Exists(folder)) yield break;
            foreach (var f in Directory.EnumerateFiles(folder, "*" + RobotWinFormats.ProjectExtension).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                yield return (Path.GetFileNameWithoutExtension(f), f, false);
            foreach (var f in Directory.EnumerateFiles(folder, "*" + ModelDocument.Extension).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                yield return (Path.GetFileNameWithoutExtension(f), f, true);
        }

        /// <summary>[montaj-ortami] The project's assemblies (title, file), for a world's Montajlar tab.</summary>
        public IEnumerable<(string Title, string Path)> ProjectAssemblies()
        {
            if (ProjectFolder is not { } folder || !Directory.Exists(folder)) yield break;
            foreach (var f in Directory.EnumerateFiles(folder, "*" + WorldDocument.Extension).Where(WorldRobots.IsRobotFile).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                yield return (Path.GetFileNameWithoutExtension(f), f);
        }

        private bool InProject(string? path) =>
            path != null && ProjectFolder is { } folder && string.Equals(Path.GetDirectoryName(Path.GetFullPath(path))?.TrimEnd('\\'), Path.GetFullPath(folder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
    }
}
