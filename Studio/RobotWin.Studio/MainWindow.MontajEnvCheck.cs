using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;
using RobotWin.Studio.World;

namespace RobotWin.Studio
{
    public partial class MainWindow
    {
        /// <summary>
        /// [montaj-ortami] --snapshot --fault montaj-ortam: an assembly built the way a user builds one, through the real
        /// workspace and pages. A project folder of its own; + → Montaj makes an empty assembly that opens in its own
        /// environment (Try in a world shown, Run hidden); a circuit and two parts go in as the explorer's "Montaja ekle"
        /// puts them (each part a body of its own file, the circuit once however often it is added); Try in a world puts it
        /// into the project's world once and brings it up to date the second time; the joint tool takes its target from a
        /// scene tree row; the assembly is saved, closed and opened again with the same bodies. Results go to a log beside
        /// the snapshot. Steps for the environment's interface are added as it comes.
        /// </summary>
        internal void RunMontajEnvironmentCheck(string logPath)
        {
            var log = new System.Text.StringBuilder();
            int failures = 0;
            void Check(string what, bool ok, string detail = "")
            {
                if (!ok) failures++;
                log.AppendLine((ok ? "OK   " : "FAIL ") + what + (detail.Length > 0 ? " — " + detail : string.Empty));
            }

            string folder = Path.Combine(Path.GetTempPath(), "robotwin-montaj-ortam", DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            try
            {
                Directory.CreateDirectory(folder);
                OpenProject(folder, null);
                Check("proje klasörü açık", string.Equals(ProjectFolder?.TrimEnd(Path.DirectorySeparatorChar), folder, StringComparison.OrdinalIgnoreCase), ProjectFolder ?? "yok");

                // the documents an assembly is made of: a circuit with a board, two parts with a body each
                string circuit = ProjectActions.Create(folder, "project", "Kontrol");
                var pkg = ProjectPackage.Load(circuit);
                pkg.Schematic.AddPart(W.Library, "arduino-uno", new GridPoint(0, 0));
                pkg.Save(circuit);
                string partA = ProjectActions.Create(folder, "model", "Taban");
                string partB = ProjectActions.Create(folder, "model", "Kol");
                foreach (var part in new[] { partA, partB })
                {
                    var doc = ModelDocument.Load(part);
                    ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
                    doc.Save(part);
                }

                Check("iki parçanın kimliği ayrı", ModelDocument.Load(partA).Uid != ModelDocument.Load(partB).Uid);

                // + → Montaj: an empty assembly of the project's own, in its own environment
                AddToProject("robot");
                var tab = W.ActiveDocument;
                Check("boş montaj açık", tab.World is { IsAssembly: true } && tab.World.Objects.Count == 0, tab.TabTitle);
                Check("montaj sayfası", _current == "world", _current);
                string? montajPath = tab.FilePath;
                Check("montaj projede kayıtlı", montajPath != null && File.Exists(montajPath) && WorldRobots.IsRobotFile(montajPath), montajPath ?? "yok");
                Check("montajda Dünyada dene görünür", _world.MontajBar.Visibility == Visibility.Visible && _world.TryButton.Visibility == Visibility.Visible);   // in the assembly's bar
                Check("montajda Çalıştır gizli", _world.RunButton.Visibility != Visibility.Visible);

                // Montaja ekle: the circuit (twice: once in) and the first part
                Check("devre montaja girdi", AddFileTo(tab, circuit, null), W.Status);
                int afterCircuit = tab.World!.Objects.Count;
                Check("devrenin kartı montajda", tab.World.Objects.Any(o => o.PartUid != null), afterCircuit + " nesne");
                Check("aynı devre ikinci kez girmez", !AddFileTo(tab, circuit, null) && tab.World.Objects.Count == afterCircuit, W.Status);
                Check("Taban montaja girdi", AddFileTo(tab, partA, null), W.Status);

                // Dünyada dene: into the project's world, once
                TryInWorld();
                var worldTab = W.ActiveDocument;
                Check("Dünyada dene bir dünyaya geçti", worldTab.World is { IsAssembly: false }, worldTab.TabTitle);
                Check("dünyada Çalıştır görünür", _world.RunButton.Visibility == Visibility.Visible);
                Check("dünyada Dünyada dene gizli", _world.MontajBar.Visibility != Visibility.Visible);
                bool Same(string? a, string b) => a != null && string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
                WorldRobot? Placed() => worldTab.World?.Robots?.FirstOrDefault(r => Same(r.SourcePath, montajPath!));
                int Members(WorldRobot r) => worldTab.World!.Objects.Count(o => o.Robot == r.Id);
                var first = Placed();
                Check("montaj dünyada, dosyasına bağlı", first != null, first == null ? "yok" : first.Name + " · " + first.SourcePath);
                int before = first != null ? Members(first) : 0;


                // [baska-dunya] another project's world and assembly open beside: this project's things do not go into them
                string elsewhere = folder + "-baska";
                Directory.CreateDirectory(elsewhere);
                string otherWorld = Path.Combine(elsewhere, "Baska" + WorldDocument.Extension), otherMontaj = Path.Combine(elsewhere, "Baska montaj" + WorldDocument.Extension);
                new WorldDocument { Title = "Baska" }.Save(otherWorld);
                new WorldDocument { Title = "Baska montaj", IsAssembly = true }.Save(otherMontaj);
                W.Close(worldTab);
                OpenFile(otherWorld);
                OpenFile(otherMontaj);
                var (theirs, theirMontaj) = (W.FindOpen(otherWorld)!, W.FindOpen(otherMontaj)!);
                OpenProject(folder, montajPath);
                tab = W.ActiveDocument;
                TryInWorld();
                worldTab = W.ActiveDocument;
                Check("başka projenin dünyasına girmez", theirs.World!.Objects.Count == 0 && worldTab != theirs && worldTab.World is { IsAssembly: false }, worldTab.TabTitle);
                Check("başka projenin montajına girmez", theirMontaj.World!.Objects.Count == 0);
                W.Close(theirs);
                W.Close(theirMontaj);
                Directory.Delete(elsewhere, true);

                // back in the assembly: the second part, then Dünyada dene again: the same one brought up to date
                W.Activate(tab);
                Navigate("world");
                Check("Kol montaja girdi", AddFileTo(tab, partB, null), W.Status);
                TryInWorld();
                int copies = worldTab.World?.Robots?.Count(r => Same(r.SourcePath, montajPath!)) ?? 0;
                Check("ikinci Dünyada dene kopya eklemez", copies == 1, copies + " kopya");
                var again = Placed();
                Check("ikinci Dünyada dene günceller", again != null && Members(again) == before + 1, again == null ? "yok" : $"{before} → {Members(again)} nesne");
                Check("dünyadaki montaj güncel", again != null && WorldRobots.StateOf(again, W.Library, out _) == RobotLinkState.UpToDate, again == null ? "yok" : WorldRobots.StateOf(again, W.Library, out _).ToString());
                // [montaj-ortami] in the world the assembly is one thing: a click on a part picks all its parts
                if (again != null && worldTab.World != null)
                {
                    var robotParts = WorldRobots.ObjectsOf(worldTab.World, again.Id);
                    W.Activate(worldTab);
                    Navigate("world");
                    if (robotParts.Count > 1) _world.Scene.Select(robotParts[robotParts.Count - 1].Id);
                    Check("dünyada montaj bütün seçilir", robotParts.Count > 1 && _world.Scene.SelectedAll.Count == robotParts.Count, $"{_world.Scene.SelectedAll.Count} / {robotParts.Count} parça");
                    _world.Scene.Select(null);
                }

                // the joint tool's target from the scene tree
                W.Activate(tab);
                Navigate("world");
                var bodies = tab.World.Objects.Where(o => o.ModelPath != null).ToList();
                var source = bodies.FirstOrDefault(o => Path.GetFileNameWithoutExtension(o.ModelPath!) == "Kol");
                var target = bodies.FirstOrDefault(o => Path.GetFileNameWithoutExtension(o.ModelPath!) == "Taban");
                if (source != null && target != null)
                {
                    int joints = tab.World.Joints.Count;
                    _world.Scene.Select(source.Id);
                    Private(_world, "SetTool", WorldTool.Joint);
                    Private(_world, "ClickTreeRow", target.Id);
                    var menu = OpenContextMenu();
                    var fix = menu?.Items.OfType<System.Windows.Controls.MenuItem>().FirstOrDefault(m => (m.Header?.ToString() ?? string.Empty).Contains(target.Name));
                    Check("ağaçtaki satır eklem hedefi", fix != null, menu == null ? "menü açılmadı" : string.Join(" | ", menu.Items.OfType<System.Windows.Controls.MenuItem>().Select(m => m.Header)));
                    fix?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
                    if (menu != null) menu.IsOpen = false;
                    Check("eklem kuruldu", tab.World.Joints.Count == joints + 1, $"{joints} → {tab.World.Joints.Count}");
                    Private(_world, "SetTool", WorldTool.Select);
                }
                else Check("iki parçanın gövdesi montajda", false, string.Join(", ", bodies.Select(b => b.Name)));

                // saved, closed and opened again
                string[] Bodies(WorldDocument w) => w.Objects.Where(o => o.ModelPath != null).Select(o => Path.GetFileName(o.ModelPath!)).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
                var kept = Bodies(tab.World);
                Check("iki parça ayrı gövde, her biri kendi dosyasının", kept.SequenceEqual(new[] { "Kol" + ModelDocument.Extension, "Taban" + ModelDocument.Extension }, StringComparer.OrdinalIgnoreCase), string.Join(", ", kept));
                Check("kart bir kez", tab.World.Objects.Count(o => o.PartUid != null) == 1, string.Join("; ", tab.World.Objects.Where(o => o.PartUid != null).Select(o => o.Name)));
                int count = tab.World.Objects.Count, jointCount = tab.World.Joints.Count;
                W.SaveWorld(tab, montajPath!);
                W.Close(tab);
                Check("montaj kapandı", W.FindOpen(montajPath!) == null);
                OpenFile(montajPath!);
                var reopened = W.FindOpen(montajPath!);
                Check("montaj yeniden açıldı", reopened?.World is { IsAssembly: true }, reopened?.TabTitle ?? "yok");
                Check("aynı nesneler", reopened?.World?.Objects.Count == count, $"{reopened?.World?.Objects.Count} / {count}");
                Check("eklem korundu", reopened?.World?.Joints.Count == jointCount, $"{reopened?.World?.Joints.Count} / {jointCount}");
                var keptAgain = reopened?.World != null ? Bodies(reopened.World) : Array.Empty<string>();
                Check("parçalar dosyalarıyla korundu", keptAgain.SequenceEqual(kept, StringComparer.OrdinalIgnoreCase), string.Join(", ", keptAgain));
            }
            catch (Exception ex)
            {
                Check("beklenmeyen hata", false, ex.ToString());
            }

            log.AppendLine(failures == 0 ? "TÜMÜ GEÇTİ" : failures + " HATA");
            File.WriteAllText(logPath, log.ToString());
            W.Status = failures == 0 ? "Montaj ortamı uçtan uca: tümü geçti" : $"Montaj ortamı uçtan uca: {failures} hata";
            try
            {
                Directory.Delete(folder, true);   // the check's own project: nothing of it stays behind
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        /// <summary>A page's own handler called as its control calls it (the check drives the page, it does not copy it).</summary>
        private static void Private(object target, string method, params object[] args) =>
            target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, args);

        /// <summary>The context menu open now, wherever it opened (a menu is a popup of its own).</summary>
        private static ContextMenu? OpenContextMenu()
        {
            // a pick's menu opens once the click is over (WorldPage.OpenAtPointer): let it
            Application.Current.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            foreach (PresentationSource source in PresentationSource.CurrentSources)
            {
                if (source.RootVisual is not Visual root) continue;
                var found = Find(root);
                if (found != null) return found;
            }

            return null;

            static ContextMenu? Find(DependencyObject d)
            {
                if (d is ContextMenu { IsOpen: true } menu) return menu;
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
                    if (Find(VisualTreeHelper.GetChild(d, i)) is { } hit) return hit;
                return null;
            }
        }
    }
}
