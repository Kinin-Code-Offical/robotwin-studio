using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [montaj-ortami] An assembly put into a world is one thing there, as a component is in a CAD assembly: one row in the
    /// tree (its parts under it), picked whole by a click on any of its parts, moved and turned whole, its inspector the
    /// assembly's (its place, its file, open it, update it, remove it) and not its parts' — they are edited in the assembly
    /// itself. Before, its parts stood in the world's tree one by one and each could be moved and edited apart.
    /// </summary>
    public partial class WorldPage
    {
        /// <summary>The parts that go with an object as one (a world's assembly), the leading one first; null when it goes alone.</summary>
        private IReadOnlyList<string>? AssemblyGroup(string id)
        {
            var world = World;
            if (world == null || world.IsAssembly || world.Find(id) is not { Robot: { } robotId } || WorldRobots.Find(world, robotId) == null) return null;
            var parts = WorldRobots.ObjectsOf(world, robotId);
            if (parts.Count < 2) return null;
            return new[] { LeadOf(world, parts).Id }.Concat(parts.Select(x => x.Id)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>The part the others hang on: not mounted on another of them, a fixed one first.</summary>
        private static WorldObject LeadOf(WorldDocument world, List<WorldObject> parts)
        {
            var ids = new HashSet<string>(parts.Select(x => x.Id), StringComparer.OrdinalIgnoreCase);
            string? Parent(WorldObject x) => world.Joints.FirstOrDefault(j => string.Equals(j.ObjectA, x.Id, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(j.ObjectB))?.ObjectB;
            return parts.Where(x => Parent(x) is not { } p || !ids.Contains(p)).OrderByDescending(x => x.IsStatic).FirstOrDefault() ?? parts[0];
        }

        /// <summary>The world's assembly selected now (all its parts and nothing else), or null.</summary>
        private WorldRobot? SelectedAssembly()
        {
            var world = World;
            if (world == null || world.IsAssembly || world.Find(Scene.Selected) is not { Robot: { } robotId } || WorldRobots.Find(world, robotId) is not { } robot) return null;
            var parts = WorldRobots.ObjectsOf(world, robotId).Select(x => x.Id);
            var picked = new HashSet<string>(Scene.SelectedAll, StringComparer.OrdinalIgnoreCase);
            return picked.SetEquals(parts) ? robot : null;
        }

        /// <summary>The assembly's inspector: its name, its place (moving it whole), its file and what can be done with it.</summary>
        private void AssemblyCard(WorldDocument world, WorldRobot robot)
        {
            var parts = WorldRobots.ObjectsOf(world, robot.Id);
            var lead = LeadOf(world, parts);
            Inspector.Children.Add(new TextBlock { Text = Lang.Name(robot.Name), FontSize = TitleSize, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = robot.SourcePath });
            Inspector.Children.Add(Note(Lang.T("Montaj") + " · " + Lang.T($"{parts.Count} parça")));
            Inspector.Children.Add(Caption("Konum ve yön"));
            Inspector.Children.Add(Vector3Row("Konum", "mm", lead.Pose.X * 1000, lead.Pose.Y * 1000, lead.Pose.Z * 1000, (x, y, z) =>
                Edit(Lang.T("Montaj taşındı"), () => MoveWhole(world, parts, lead, x / 1000 - lead.Pose.X, y / 1000 - lead.Pose.Y, OverGround(world, lead.Pose, x, y, z) - lead.Pose.Z))));
            if (!string.IsNullOrEmpty(robot.SourcePath) && System.IO.File.Exists(robot.SourcePath))
            {
                string path = robot.SourcePath!;
                Inspector.Children.Add(Action("Montajı aç", () => _main.OpenFile(path), primary: true));
            }

            RobotSection(world, lead);   // its state against its file: update, unlink, remove (Pages/WorldPage.Robots.cs)
        }

        /// <summary>
        /// The height (m) a move typed in mm lands at: a Z left as it was keeps the clearance over the ground, so on a terrain
        /// the thing rides over the hills to the new X / Y instead of staying at its old height inside a hill or above a hollow.
        /// </summary>
        private static double OverGround(WorldDocument world, WorldPose from, double xMm, double yMm, double zMm)
        {
            double z = zMm / 1000;
            if (world.Terrain == null || Math.Abs(z - from.Z) > 1e-9) return z;
            return z + WorldBuilding.GroundZ(world, xMm / 1000, yMm / 1000) - WorldBuilding.GroundZ(world, from.X, from.Y);
        }

        /// <summary>Moves an assembly's parts by as much, each once (a part riding on another of them goes with it).</summary>
        private static void MoveWhole(WorldDocument world, List<WorldObject> parts, WorldObject lead, double dx, double dy, double dz)
        {
            var ids = new HashSet<string>(parts.Select(x => x.Id), StringComparer.OrdinalIgnoreCase);
            var moved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in new[] { lead }.Concat(parts.Where(x => x != lead)))
            {
                if (moved.Contains(p.Id)) continue;
                world.MoveAssembly(p, dx, dy, dz);
                moved.Add(p.Id);
                foreach (var m in world.MountedOn(p.Id)) moved.Add(m.Id);
            }
        }

        /// <summary>The tree's row of a world's assembly, its parts under it when open (a click on any picks the whole).</summary>
        private void AssemblyRow(WorldDocument world, WorldRobot robot, List<WorldObject> roots, ILookup<string, WorldObject> children, Dictionary<string, (string Parent, string Port)> parent)
        {
            var parts = WorldRobots.ObjectsOf(world, robot.Id);
            if (parts.Count == 0) return;
            var lead = LeadOf(world, parts);
            string key = "§robot:" + robot.Id;
            bool open = !_collapsed.Contains(key) && _openAssemblies.Contains(robot.Id);
            var state = WorldRobots.StateOf(robot, Lib, out _);
            (string Text, string Kind)? chip = state switch
            {
                RobotLinkState.UpToDate => (Lang.T("projesiyle aynı"), "run"),
                RobotLinkState.SourceChanged => (Lang.T("projesi değişti"), "stop"),
                _ => (Lang.T("projesi bulunamadı"), "fault")
            };
            bool picked = SelectedAssembly()?.Id == robot.Id;
            var row = TreeRow(0, Kind.Assembly, Lang.Name(robot.Name), Lang.T("Montaj") + " · " + Lang.T($"{parts.Count} parça"), true, open, null, chip,
                () => ClickTreeRow(lead.Id), () =>
                {
                    if (!_openAssemblies.Remove(robot.Id)) _openAssemblies.Add(robot.Id);
                    BuildPalette();
                }, picked, parts);
            row.ContextMenu = AssemblyMenu(world, robot, state, open);
            _treeRows[key] = row;
            row.MouseRightButtonDown += (_, e) =>
            {
                if (SelectedAssembly()?.Id == robot.Id) return;
                // the whole picked, as a left click does; that builds the tree again, so the new row's menu is opened
                ClickTreeRow(lead.Id);
                e.Handled = true;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_treeRows.TryGetValue(key, out var now) && now.ContextMenu is { } m && now.IsVisible)
                    {
                        m.PlacementTarget = now;
                        m.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
                        m.IsOpen = true;
                    }
                }), System.Windows.Threading.DispatcherPriority.Loaded);
            };
            TreePanel.Children.Add(row);
            if (!open) return;
            foreach (var r in roots.OrderBy(x => Rank(x.Kind)).ThenBy(x => x.Name, StringComparer.CurrentCulture)) AddNode(r, 1, children, parent);
        }

        /// <summary>The right-click menu of a world's assembly row: its file, its link to it, the view, and taking it out.</summary>
        private ContextMenu AssemblyMenu(WorldDocument world, WorldRobot robot, RobotLinkState state, bool open)
        {
            var menu = new ContextMenu();
            menu.Items.Add(MenuEntry(open ? "Alt nesneleri gizle" : "Alt nesneleri göster", null, () =>
            {
                if (!_openAssemblies.Remove(robot.Id)) _openAssemblies.Add(robot.Id);
                BuildPalette();
            }));
            menu.Items.Add(new Separator());
            string? path = robot.SourcePath;
            menu.Items.Add(MenuEntry("Montajı aç", null, () => _main.OpenFile(path!), !string.IsNullOrEmpty(path) && System.IO.File.Exists(path)));
            menu.Items.Add(MenuEntry("Projesinden güncelle", null, () => RefreshRobots(new[] { robot }), state == RobotLinkState.SourceChanged));
            menu.Items.Add(MenuEntry("Ekrana sığdır", "F", () => Scene.FrameCurrent()));
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuEntry("Bağı kopar", null, () =>
            {
                Edit("Montajın bağı koparıldı", () => WorldRobots.Unlink(world, robot.Id));
                Notices.Show(Lang.T($"'{robot.Name}' artık projesini izlemiyor; parçaları dünyanın kendi nesneleri"), NoticeKind.Info);
            }));
            menu.Items.Add(MenuEntry("Montajı kaldır", null, () =>
            {
                int n = 0;
                Edit("Montaj kaldırıldı", () => n = WorldRobots.Remove(world, robot.Id));
                if (W.ActiveDocument is { } doc) W.OfferWorldUndo(doc, Lang.T($"'{robot.Name}' kaldırıldı ({n} nesne)"));
            }));
            return menu;
        }

        /// <summary>Whether two objects are parts of one assembly put into a (non-assembly) world: what joins them is the assembly's.</summary>
        private static bool InsideAssembly(WorldDocument world, string a, string? b)
        {
            if (world.IsAssembly || string.IsNullOrEmpty(b)) return false;
            var x = world.Find(a);
            var y = world.Find(b!);
            return x?.Robot != null && string.Equals(x.Robot, y?.Robot, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// A world's Montajlar tab: the project's assemblies, a click puts one in (as Try in a world does); one from another
        /// file too. A world takes assemblies; circuits and parts are put together in an assembly (Kartlar and Parçalar are its).
        /// </summary>
        private void BuildAssembliesPalette()
        {
            var list = _main.ProjectAssemblies().ToList();
            _assembliesShown = string.Join("|", list);
            Palette.Children.Add(Caption("Projenin montajları"));
            if (list.Count == 0) Palette.Children.Add(Note(Lang.T("Projede montaj yok")));
            foreach (var (title, path) in list)
            {
                string file = path;
                Palette.Children.Add(Row(Lang.Name(title), Lang.T("Montaj"), () => _main.AddFileTo(W.ActiveDocument, file, null), file));
            }

            Palette.Children.Add(Action("Dosyadan montaj ekle…", AddAssemblyFromFile));
        }

        private string _assembliesShown = string.Empty;

        /// <summary>
        /// [montaj-listesi] The project's folder was read again. A world opened with its project was shown before the project was known,
        /// and its Montajlar tab went on saying that there were none.
        /// </summary>
        internal void ProjectRead()
        {
            if (TabBoards.IsChecked == true && World?.IsAssembly == false && _assembliesShown != string.Join("|", _main.ProjectAssemblies())) BuildLibrary();
        }

        /// <summary>An assembly from a file picked, put into the world.</summary>
        private void AddAssemblyFromFile()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = Lang.Filter("RobotWin montajı (*.rwworld)|*.rwworld"), Title = Lang.T("Dosyadan montaj ekle…") };
            if (_main.ProjectFolder is { } folder && System.IO.Directory.Exists(folder)) dlg.InitialDirectory = folder;
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
            if (!WorldRobots.IsRobotFile(dlg.FileName))
            {
                W.Status = Lang.T("Bu dosya bir montaj değil");
                return;
            }

            _main.AddFileTo(W.ActiveDocument, dlg.FileName, null);
        }

        /// <summary>The world's assemblies whose parts are shown under their row (closed at first: one row each).</summary>
        private readonly HashSet<string> _openAssemblies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// --snapshot --page world --fault world-assembly: the pendulum saved as an assembly and put into a new world, as Try
        /// in a world does; a click on its ball picks the whole assembly, its row and card shown.
        /// </summary>
        private void WorldAssemblySnapshot()
        {
            var montaj = Examples.WorldTemplates.Find("sarkac")!.Build();
            montaj.IsAssembly = true;
            montaj.Title = "Sarkaç";
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "robotwin-world-assembly");
            System.IO.Directory.CreateDirectory(dir);
            string path = System.IO.Path.Combine(dir, "Sarkaç" + WorldDocument.Extension);
            montaj.Save(path);
            _main.NewWorld(new WorldDocument { Title = "Deney" });
            OnShown();
            PlaceRobot(path, null);
            var world = World!;
            var log = new System.Text.StringBuilder();
            int failures = 0;
            void Check(string what, bool ok, string detail)
            {
                if (!ok) failures++;
                log.AppendLine((ok ? "OK   " : "FAIL ") + what + " — " + detail);
            }

            var robot = WorldRobots.Of(world).FirstOrDefault();
            var parts = robot == null ? new List<WorldObject>() : WorldRobots.ObjectsOf(world, robot.Id);
            Check("montaj dünyada", robot != null && parts.Count > 1, parts.Count + " parça");
            var ball = parts.FirstOrDefault(o => o.Shape == "sphere") ?? parts.LastOrDefault();
            if (ball != null) Scene.Select(ball.Id);
            Check("bir parçaya tıklamak bütün montajı seçer", Scene.SelectedAll.Count == parts.Count && SelectedAssembly() != null, Scene.SelectedAll.Count + " / " + parts.Count);
            var lead = parts.Count > 0 ? LeadOf(world, parts) : null;
            Check("öncü parça yatak", lead != null && lead.IsStatic, lead?.Name ?? "yok");
            if (lead != null)
            {
                var before = parts.Select(o => (o, o.Pose.X)).ToList();
                Edit("Montaj taşındı", () => MoveWhole(world, parts, lead, 0.05, 0, 0));
                Check("bütün taşınır", before.All(b => Math.Abs(b.o.Pose.X - b.X - 0.05) < 1e-9), string.Join(", ", before.Select(b => (b.o.Pose.X - b.X) * 1000 + " mm")));
                W.Undo();
            }

            Scene.FrameAll();
            BuildPalette();
            BuildInspector();
            log.AppendLine(failures == 0 ? "TÜMÜ GEÇTİ" : failures + " HATA");
            if (App.SnapshotPath != null) System.IO.File.WriteAllText(System.IO.Path.ChangeExtension(App.SnapshotPath, ".txt"), log.ToString());
        }
    }
}
