using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [l1-l2] A robot in a test world, linked to its project (Unity's prefab instance): a project's Montaj put in as one
    /// piece, noticed when its project changed since, brought up to date where it stands (its cables and bolts to the world
    /// kept), or let go to stand on its own (Sandbox/WorldRobots.cs).
    /// </summary>
    public partial class WorldPage
    {
        private void AddRobotFromFile()
        {
            var dlg = new OpenFileDialog { Filter = Lang.Filter("Montaj ya da proje (*.rwworld;*.rwproj)|*.rwworld;*.rwproj"), Title = Lang.T("Dünyaya montaj ekle"), Multiselect = true };
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
            foreach (var f in dlg.FileNames) AddRobotFrom(f);
        }

        /// <summary>[l6] A robot document or a project's Montaj placed in the open world (the project explorer's Dünyaya koy).</summary>
        internal void PlaceRobot(string path, System.Windows.Media.Media3D.Point3D? at = null) => AddRobotFrom(path, at);

        /// <summary>A robot document, or a project's Montaj (the one it saved, else one put together from its circuit), placed as a robot.</summary>
        private void AddRobotFrom(string path, System.Windows.Media.Media3D.Point3D? at = null)
        {
            EnsureWorld();
            RobotSource source;
            try
            {
                source = WorldRobots.SourceOfFile(path, Lib);   // [l6] a project or a robot document
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is System.Text.Json.JsonException || ex is UnauthorizedAccessException)
            {
                W.Fail(Lang.T("Montaj eklenemedi"), ex);
                return;
            }

            if (source.Montaj.Objects.Count == 0)
            {
                Notices.Show(Lang.T("Projede dünyaya konacak fiziksel bir parça yok."), NoticeKind.Warning);
                return;
            }

            WorldRobot? robot = null;
            // [montaj-proje] dropped from the explorer: where it was dropped
            bool chosen = at != null || Scene.AddAt != null;
            var pose = at is { } p ? new WorldPose { X = p.X, Y = p.Y, Z = Scene.GroundZAt(p.X, p.Y) } : NewPose();
            if (!chosen)
            {
                // [bos-yer] beside what stands there, not into it
                var scene = new SceneGeometry(Scene);
                pose = WorldRobots.FreePlace(World!, source.Montaj, Lib, pose, new AssemblyGeometry { Bounds = o => scene.GeometryOf(o) is { } g && g.Max.X > g.Min.X ? (g.Min, g.Max) : null });
                pose.Z = Scene.GroundZAt(pose.X, pose.Y);
            }

            Edit("Montaj eklendi", () => robot = WorldRobots.Place(World!, source.Montaj, path, pose, sourceHash: source.Hash));
            if (robot == null) return;
            if (WorldRobots.ObjectsOf(World!, robot.Id).FirstOrDefault() is { } first) Scene.Select(first.Id);
            W.Status = Lang.T($"'{robot.Name}' dünyaya kondu; projesine bağlı, proje değişince güncellenebilir");
        }

        /// <summary>
        /// When a world is shown: its robots whose projects changed since are named, with one click to bring them up to
        /// date; a robot whose project is gone says so once (it keeps its copy and still runs).
        /// </summary>
        private void CheckRobotLinks(WorldDocument? world)
        {
            if (world == null) return;
            CheckBoardLinks(world);
            CheckModelLinks(world);   // [l4-l5]
            if (WorldRobots.Of(world).Count == 0) return;
            var changed = WorldRobots.Of(world).Where(r => WorldRobots.StateOf(r, Lib, out _) == RobotLinkState.SourceChanged).ToList();
            var missing = WorldRobots.Of(world).Where(r => WorldRobots.StateOf(r, Lib, out _) is RobotLinkState.SourceMissing or RobotLinkState.SourceUnreadable).ToList();
            if (changed.Count == 0) Notices.Settle(_robotsNotice);   // [montaj-ortami] brought up to date since: its notice goes
            if (changed.Count > 0)
            {
                string names = string.Join(", ", changed.Select(r => r.Name));
                _robotsNotice = Notices.Show(Lang.T($"Projesi değişen montaj: {names}"), NoticeKind.Info, Lang.T("Güncelle"), () =>
                {
                    if (World != world) return false;
                    RefreshRobots(changed);
                    return true;
                });
            }

            if (missing.Count > 0)
                Notices.Show(Lang.T($"Projesi bulunamayan montaj (dünyadaki kopyası kullanılıyor): {string.Join(", ", missing.Select(r => r.Name))}"), NoticeKind.Warning);
        }

        /// <summary>[l4-l5] Parts from the Part page whose model changed since they were taken: named, one click to update where they stand.</summary>
        private void CheckModelLinks(WorldDocument world)
        {
            var stale = ModelLinks.Stale(world);
            if (stale.Count == 0) return;
            Notices.Show(Lang.T($"Modeli değişen parça: {string.Join(", ", stale.Select(o => o.Name).Take(6))}"), NoticeKind.Info, Lang.T("Güncelle"), () =>
            {
                if (World != world) return false;
                int n = 0;
                Edit(Lang.T("Parçalar modellerinden güncellendi"), () => n = ModelLinks.RefreshStale(world));
                W.Status = Lang.T($"{n} parça modelinden güncellendi; yerleri, bağlantıları ve kabloları korundu");
                return true;
            });
        }

        /// <summary>Boards placed on their own (from the Boards tab) whose projects changed since: named, one click to update.</summary>
        private void CheckBoardLinks(WorldDocument world)
        {
            var changed = WorldRobots.LinkedDesigns(world).Where(d => WorldRobots.DesignState(d, out _) == RobotLinkState.SourceChanged).ToList();
            if (changed.Count == 0) return;
            Notices.Show(Lang.T($"Projesi değişen kart: {string.Join(", ", changed.Select(d => d.Name))}"), NoticeKind.Info, Lang.T("Güncelle"), () =>
            {
                if (World != world) return false;
                RefreshBoards(changed);
                return true;
            });
        }

        /// <summary>Brings boards up to date from their projects, as one change; cables to parts gone from a board are named.</summary>
        private void RefreshBoards(System.Collections.Generic.IReadOnlyList<WorldDesign> designs)
        {
            var world = World;
            if (world == null) return;
            var dropped = new System.Collections.Generic.List<string>();
            int done = 0;
            Edit("Kart projesinden güncellendi", () =>
            {
                foreach (var d in designs)
                {
                    if (!world.Designs.Contains(d) || WorldRobots.DesignState(d, out var source) != RobotLinkState.SourceChanged || source == null) continue;
                    dropped.AddRange(WorldRobots.RefreshDesign(world, d, source));
                    done++;
                }
            });
            if (dropped.Count > 0) Notices.Show(Lang.T($"Kart güncellendi; artık olmayan parçalara giden kablolar kaldırıldı: {string.Join(", ", dropped)}"), NoticeKind.Warning);
            else if (done > 0) W.Status = Lang.T($"{done} kart projesinden güncellendi");
        }

        /// <summary>Brings robots up to date from their projects, as one change (undone in one step).</summary>
        /// <summary>
        /// [montaj-ortami] The world's copies of the assembly at <paramref name="path"/> brought up to date from it; false
        /// when the world holds none (Dünyada dene then puts one in).
        /// </summary>
        internal bool RefreshFrom(string path)
        {
            if (World is not { } world) return false;
            string full = System.IO.Path.GetFullPath(path);
            var linked = WorldRobots.Of(world).Where(r => !string.IsNullOrEmpty(r.SourcePath)
                && string.Equals(System.IO.Path.GetFullPath(r.SourcePath), full, StringComparison.OrdinalIgnoreCase)).ToList();
            if (linked.Count == 0) return false;
            RefreshRobots(linked);
            return true;
        }

        /// <summary>[montaj-ortami] The last "assembly whose project changed" notice, settled when the copies are brought up to date another way.</summary>
        private Notice? _robotsNotice;

        private void RefreshRobots(System.Collections.Generic.IReadOnlyList<WorldRobot> robots)
        {
            var world = World;
            if (world == null) return;
            int done = 0, dropped = 0;
            Edit("Montaj güncellendi", () =>
            {
                foreach (var r in robots)
                {
                    if (WorldRobots.Find(world, r.Id) is not { } robot) continue;
                    if (WorldRobots.StateOf(robot, Lib, out var source) != RobotLinkState.SourceChanged || source == null) continue;
                    var report = WorldRobots.Refresh(world, robot, source);
                    done++;
                    dropped += report.Dropped.Count;
                }
            });
            if (WorldRobots.Of(world).All(r => WorldRobots.StateOf(r, Lib, out _) != RobotLinkState.SourceChanged)) Notices.Settle(_robotsNotice);
            if (dropped > 0) Notices.Show(Lang.T($"Montaj güncellendi; parçası kalmayan {dropped} bağlantı kaldırıldı"), NoticeKind.Warning);
            else if (done > 0) W.Status = done == 1 ? Lang.T("1 montaj projesinden güncellendi") : Lang.T($"{done} montaj projesinden güncellendi");
            else W.Status = Lang.T("Montajlar projeleriyle aynı");
        }

        /// <summary>[ui-gecersiz] A compared field by its name in the inspector (a parameter by its label).</summary>
        private string FieldName(WorldObject o, string field) => field switch
        {
            "name" => Lang.T("Ad"),
            "material" => Lang.T("Malzeme"),
            "mass" => Lang.T("Kütle"),
            "static" => Lang.T("Sabit"),
            "color" => Lang.T("Renk"),
            _ when field.StartsWith("param:", StringComparison.Ordinal) =>
                Lang.T(o.PartId != null && Lib.Find(o.PartId)?.Parameters.FirstOrDefault(p => p.Key == field.Substring(6)) is { } def ? def.Label : field.Substring(6)),
            _ => field,
        };

        /// <summary>[ui-gecersiz] The robot's value of a field as it reads: a parameter it did not set is its part's default.</summary>
        private string RobotValue(WorldObject o, string field, string value)
        {
            if (value.Length > 0 || !field.StartsWith("param:", StringComparison.Ordinal) || o.PartId == null || Lib.Find(o.PartId) is not { } def) return value;
            var preset = o.PresetId != null ? Lib.FindPreset(o.PresetId) : null;
            return Lib.ResolveParameters(def, preset, new System.Collections.Generic.Dictionary<string, string>()).TryGetValue(field.Substring(6), out var d) ? d : value;
        }

        /// <summary>A compared value as the inspector shows it: a mass in grams (none: automatic), yes and no as words.</summary>
        private static string Shown(string field, string value)
        {
            if (field == "mass")
                return double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double kg)
                    ? (kg * 1000).ToString("0.#", System.Globalization.CultureInfo.CurrentCulture) + " g" : Lang.T("otomatik");
            return value.Length == 0 ? "—" : value == "true" || value == "false" ? Lang.ChoiceText(value) : value;
        }

        /// <summary>The selected object's robot in the inspector: its project, its state, update and let go.</summary>
        private void RobotSection(WorldDocument world, WorldObject o)
        {
            if (o.Robot == null && o.Kind == WorldObjectKind.Board && world.FindDesign(o.DesignId) is { } design && WorldRobots.LinkedDesigns(world).Contains(design))
            {
                var boardState = WorldRobots.DesignState(design, out _);
                if (boardState == RobotLinkState.UpToDate) return;   // nothing to say while it matches its project
                Inspector.Children.Add(Caption(Lang.T("Kaynak proje")));
                Inspector.Children.Add(new TextBlock
                {
                    Text = Lang.T(boardState == RobotLinkState.SourceChanged ? "Kartın projesi değişti" : "Kartın projesi bulunamadı (dünyadaki kopyası kullanılıyor)"),
                    Style = (Style)FindResource("Text.Body"), TextWrapping = TextWrapping.Wrap, ToolTip = design.SourcePath,
                });
                if (boardState == RobotLinkState.SourceChanged)
                    Inspector.Children.Add(Action("Projesinden güncelle", () => RefreshBoards(new[] { design }), primary: true));
                return;
            }

            if (o.Robot == null || WorldRobots.Find(world, o.Robot) is not { } robot) return;
            var state = WorldRobots.StateOf(robot, Lib, out _);
            Inspector.Children.Add(Caption(Lang.T("Montaj")));
            string text = state switch
            {
                RobotLinkState.UpToDate => $"{robot.Name} · projesiyle aynı",
                RobotLinkState.SourceChanged => $"{robot.Name} · projesi değişti",
                RobotLinkState.SourceMissing => $"{robot.Name} · projesi bulunamadı (dünyadaki kopyası kullanılıyor)",
                _ => $"{robot.Name} · projesi okunamadı",
            };
            Inspector.Children.Add(new TextBlock { Text = Lang.T(text), Style = (Style)FindResource("Text.Body"), TextWrapping = TextWrapping.Wrap, ToolTip = robot.SourcePath });
            // [ui-gecersiz] what the world changed on this part from its robot's (kept when the robot is updated)
            var changed = WorldRobots.Overrides(o);
            if (changed.Count > 0)
                Inspector.Children.Add(Note(Lang.T("Montajından farklı") + ": " + string.Join(", ", changed.Select(c => FieldName(o, c.Field) + " (" + Shown(c.Field, RobotValue(o, c.Field, c.Robot)) + " → " + Shown(c.Field, c.Now) + ")"))));
            var row = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            if (changed.Count > 0)
                row.Children.Add(Action("Kaynağa döndür", () => Edit("Montajın değerlerine döndürüldü", () => WorldRobots.Revert(o)),
                    "Bu parçanın dünyada değişen değerlerini montajındakilere döndürür"));
            if (state == RobotLinkState.SourceChanged)
                row.Children.Add(Action("Projesinden güncelle", () => RefreshRobots(new[] { robot }), primary: true));
            row.Children.Add(Action("Bağı kopar", () =>
            {
                Edit("Montajın bağı koparıldı", () => WorldRobots.Unlink(world, robot.Id));
                Notices.Show(Lang.T($"'{robot.Name}' artık projesini izlemiyor; parçaları dünyanın kendi nesneleri"), NoticeKind.Info);
            }, "Parçalar dünyada kalır ama projeyi artık izlemez"));
            row.Children.Add(Action("Montajı kaldır", () =>
            {
                int n = 0;
                Edit("Montaj kaldırıldı", () => n = WorldRobots.Remove(world, robot.Id));
                if (W.ActiveDocument is { } doc) W.OfferWorldUndo(doc, Lang.T($"'{robot.Name}' kaldırıldı ({n} nesne)"));
            }, "Montajın bütün parçalarını, eklemlerini ve kablolarını dünyadan çıkarır"));
            Inspector.Children.Add(row);
        }
    }
}
