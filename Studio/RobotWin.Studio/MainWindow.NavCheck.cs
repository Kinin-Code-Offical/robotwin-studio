using System;
using System.IO;
using System.Linq;
using System.Windows;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio
{
    public partial class MainWindow
    {
        /// <summary>
        /// [proje-gezinme] --snapshot --fault nav-e2e: the project's ways through the real workspace and pages. A world
        /// template opened: its board under it, its code without converting it, its PCB, the empty circuit no tab, no
        /// Montaj for a world; then a circuit file: its views open that circuit, its code its own boards only. Results go to
        /// a log beside the snapshot.
        /// </summary>
        internal void RunNavigationCheck(string logPath)
        {
            var log = new System.Text.StringBuilder();
            int failures = 0;
            void Check(string what, bool ok, string detail = "")
            {
                if (!ok) failures++;
                log.AppendLine((ok ? "OK   " : "FAIL ") + what + (detail.Length > 0 ? " — " + detail : string.Empty));
            }

            try
            {
                // a world template
                var built = Examples.WorldTemplates.All.First(t => t.Id == "servo-arm").Build();
                NewWorld(built);
                Navigate("world");
                var worldDoc = W.ActiveDocument;
                Check("şablon dünyası etkin", worldDoc.Kind == DocumentKind.World && worldDoc.World != null);
                int tabs = Tabs.Items.Count;
                bool phantom = W.Documents.Any(d => d.IsPristine);
                Check("boş devre sekmede yok", !phantom || tabs == W.Documents.Count - W.Documents.Count(d => d.IsPristine), $"{tabs} sekme, {W.Documents.Count} belge");
                var boards = ActiveWorldBoards();
                Check("dünyanın kartı gezginde", boards.Count >= 1, string.Join(", ", boards.Select(b => b.Name)));
                string board = boards.Count > 0 ? boards[0].Id : string.Empty;

                // [gorunum-dugmeleri] the bar's buttons, wherever there is a circuit to look at
                string Views(string page) => string.Join(" ", ViewsInHand(page));
                Check("kartlı dünyada düğmeler", Views("world") == "world schematic pcb code" && _world.Views.Visibility == Visibility.Visible, Views("world"));

                Navigate("code");
                var obj = worldDoc.World!.Find(board);
                Check("kod sayfası açık", _current == "code", _current);
                Check("düz kart dönüştürülmedi", obj != null && obj.Kind != RobotTwin.CoreSim.Sandbox.WorldObjectKind.Board);
                var keys = _code.TargetKeys();
                Check("kod sayfası yalnız dünyanın kartları", keys.Count > 0 && keys.All(k => k.StartsWith("w:", StringComparison.Ordinal) || k.StartsWith("d:", StringComparison.Ordinal)), string.Join(", ", keys));
                Check("açık kod o kartın", OpenWorldBoardId() == board, OpenWorldBoardId() ?? "yok");

                Navigate("assembly");
                Check("dünya için montaj açılmadı", _current == "code" && !W.ActiveDocument.IsMontaj, _current);

                Navigate("pcb");
                Check("PCB sayfası açık", _current == "pcb", _current);
                Check("PCB dünyanın kartının", W.ActiveDocument.OwnerWorld == worldDoc, W.ActiveDocument.TabTitle);
                Check("kartın düğmeleri dünyasıyla", Views("pcb") == "world schematic pcb code" && _pcb.Views.Visibility == Visibility.Visible, Views("pcb"));
                ShowView("world");
                Check("Dünya düğmesi kendi dünyasına", _current == "world" && W.ActiveDocument == worldDoc, _current);
                ShowView("pcb");
                Check("ve geri kartına", _current == "pcb" && W.ActiveDocument.OwnerWorld == worldDoc, _current);
                Check("gezgin kartı biliyor", OpenWorldBoardId() == board, OpenWorldBoardId() ?? "yok");
                Check("gezgin dünyayı izliyor", string.Equals(ExplorerActivePath(), worldDoc.FilePath, StringComparison.OrdinalIgnoreCase) || worldDoc.FilePath == null, ExplorerActivePath() ?? "yok");
                keys = _code.TargetKeys();
                Check("kart tasarımı olunca da kodu bir kez", keys.Count(k => k.Contains(board)) == 1 && !keys.Any(k => k.StartsWith("p:", StringComparison.Ordinal)), string.Join(", ", keys));

                Navigate("schematic");
                Check("şema aynı kartın", _current == "schematic" && W.ActiveDocument.OwnerWorld == worldDoc, W.ActiveDocument.TabTitle);

                // a circuit file of its own
                string dir = Path.Combine(Path.GetTempPath(), "robotwin-nav-e2e");
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "devre" + RobotTwin.CoreSim.Formats.RobotWinFormats.ProjectExtension);
                var pkg = new RobotTwin.CoreSim.Formats.ProjectPackage { Schematic = new RobotTwin.CoreSim.Design.Schematic { Title = "Gezinme devresi" } };
                pkg.Schematic.AddPart(W.Library, "arduino-uno", new RobotTwin.CoreSim.Design.GridPoint(0, 0));
                pkg.Save(path);
                OpenCircuitView(path, "pcb");
                Check("devrenin PCB'si o devrenin", _current == "pcb" && W.ActiveDocument.Kind == DocumentKind.Design && !W.ActiveDocument.IsEmbedded
                                                    && string.Equals(W.ActiveDocument.FilePath, path, StringComparison.OrdinalIgnoreCase), W.ActiveDocument.TabTitle);
                OpenCircuitView(path, "code");
                keys = _code.TargetKeys();
                Check("devrenin kodu yalnız kendi kartları", keys.Count == 1 && keys[0].StartsWith("p:", StringComparison.Ordinal), string.Join(", ", keys));
                OpenCircuitView(path, "schematic");
                Check("devrenin düğmeleri", Views("schematic") == "schematic pcb code" && _schematic.Views.Visibility == Visibility.Visible, Views("schematic"));
                if (W.Schematic.Parts.FirstOrDefault() is { } unoPart)
                {
                    var go = _schematic.Canvas.BuildContextMenu(unoPart).Items.OfType<System.Windows.Controls.MenuItem>().Where(m => Equals(m.Header, Lang.T("Git"))).ToList();
                    string places = go.Count == 1 ? string.Join(" ", go[0].Items.OfType<System.Windows.Controls.MenuItem>().Select(m => m.Header)) : go.Count + " menü";
                    Check("parçanın Git menüsü", places == string.Join(" ", new[] { "PCB", "Kod", "Montaj" }.Select(t => Lang.T(t))), places);
                }

                ShowPartCode(keys.Count > 0 ? keys[0].Substring(2) : "U1");
                Check("şemadaki kartın kodu açılır", _current == "code" && _code.TargetKeys().Count == 1, _current);

                // back to the world's board from the explorer while the circuit is in hand
                W.Activate(worldDoc);
                OpenWorldBoard(board, "code");
                Check("dünyanın kartına geri dönülür", _current == "code" && OpenWorldBoardId() == board, OpenWorldBoardId() ?? "yok");
            }
            catch (Exception ex)
            {
                Check("beklenmeyen hata", false, ex.ToString());
            }

            log.AppendLine(failures == 0 ? "TÜMÜ GEÇTİ" : failures + " HATA");
            File.WriteAllText(logPath, log.ToString());
            W.Status = failures == 0 ? "Gezinme uçtan uca: tümü geçti" : $"Gezinme uçtan uca: {failures} hata";
        }
    }
}
