using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Branding;
using RobotWin.Studio.Pages;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Simulation;
using AutoPlacer = RobotTwin.CoreSim.Pcb.AutoPlacer;
using AutoRouter = RobotTwin.CoreSim.Pcb.AutoRouter;
using BoardDocument = RobotTwin.CoreSim.Pcb.BoardDocument;

namespace RobotWin.Studio
{
    public partial class MainWindow
    {
        // ================================================================ files

        /// <summary>[proje] Yeni proje: the dialog (a name, a place, a template); the project made opens in the explorer.</summary>
        public void NewProject() => NewProjectDialog();

        /// <summary>A new, unsaved circuit in a tab of its own (scripts, imports; the user adds one to a project instead).</summary>
        public void NewCircuitTab()
        {
            W.NewDocument();
            Navigate("schematic");
        }

        /// <summary>[code] Shows the world and runs it from the start (after code was written to one of its boards).</summary>
        public void RunWorld()
        {
            Navigate("world");
            _world.RestartSimulation();
        }

        /// <summary>[boards] Opens a board of the active world in the circuit / code pages (Pages/WorldPage.xaml.cs).</summary>
        public void OpenWorldBoard(RobotTwin.CoreSim.Sandbox.WorldObject board) => _world.OpenBoard(board);

        /// <summary>[ui-sablon-kadraj] The open world framed as it opens, and what of it is cut or blocked.</summary>
        internal List<string> WorldFramingProblems()
        {
            _world.Scene.FrameAll();
            return _world.Scene.FramingProblems();
        }

        /// <summary>[ui-sablon-kadraj] The open schematic fitted as it opens, and the parts it leaves cut.</summary>
        internal List<string> SchematicFitProblems()
        {
            _schematic.Canvas.FitToContent();
            return _schematic.Canvas.FitProblems();
        }

        public void NewWorld(WorldDocument? world = null)
        {
            W.NewWorld(world);
            Navigate("world");
        }

        private void OnNewMenu(object sender, RoutedEventArgs e)
        {
            // [proje] a project is made from a template and opened; its documents are added to it
            var menu = new ContextMenu { PlacementTarget = NewButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            menu.Items.Add(MenuItem("Yeni proje…", "Ctrl+N", () => NewProject()));
            menu.Items.Add(MenuItem("Proje aç…", null, () => OpenProjectFolder()));
            menu.Items.Add(new Separator());
            bool project = ProjectFolder != null;
            foreach (var (kind, name, _, _) in ProjectActions.Makeable)
            {
                var k = kind;
                var item = MenuItem("Projeye yeni " + name.ToLower(System.Globalization.CultureInfo.GetCultureInfo("tr-TR")) + " ekle", k == "world" ? "Ctrl+Shift+N" : null, () => AddToProject(k));
                item.IsEnabled = project;
                menu.Items.Add(item);
            }

            var import = MenuItem("Projeye içe aktar…", null, () => ImportIntoProject());
            import.IsEnabled = project;
            menu.Items.Add(import);
            menu.IsOpen = true;
        }

        private static MenuItem MenuItem(string header, string? gesture, Action action)
        {
            var item = new MenuItem { Header = header, InputGestureText = gesture ?? string.Empty };
            item.Click += (_, _) => action();
            return item;
        }

        public void OpenFile(string path)
        {
            try
            {
                string ext = Path.GetExtension(path).ToLowerInvariant();
                UpgradeBeforeOpen(path, ext);   // [proje-donusturme] an older version's file: kept, then opened in this form (MainWindow.Upgrade.cs)
                switch (ext)
                {
                    case RobotWinFormats.PartExtension:
                    case RobotWinFormats.LibraryExtension:
                    {
                        var added = UserLibrary.Import(W.Library, path);
                        W.Status = added.Count == 0
                            ? "Bu parçalar kütüphanede zaten var: " + Path.GetFileName(path)
                            : $"{added.Count} parça kütüphaneye eklendi: " + string.Join(", ", added.Select(p => p.Name));
                        Navigate("library");
                        return;
                    }

                    case RobotWinFormats.RecordingExtension:
                    {
                        var rec = SimulationRecording.Load(path);
                        if (rec.Project != null) W.LoadPackage(rec.Project, null);
                        W.Simulation.ShowRecording(rec);
                        W.Status = $"Kayıt açıldı: {rec.Title} ({rec.Channels.Count} kanal, {rec.Events.Count} olay)";
                        RecentFiles.Add(path);
                        Navigate("schematic");
                        return;
                    }

                    case RobotTwin.CoreSim.Analysis.AnalysisResult.Extension:
                        OpenStudy(path);   // [calisma] a study opens with its world in the render window (MainWindow.Studies.cs)
                        return;

                    case WorldDocument.Extension:
                        W.OpenWorld(path);
                        Navigate("world");
                        CheckProject(quiet: true);   // [integrity]
                        return;

                    case RobotTwin.CoreSim.Modeling.ModelDocument.Extension:
                        OpenPart(path);   // [l11] [parca-sekme] a Parça document opens in a tab of its own on the Parça page
                        return;

                    case ".kicad_sch":
                        ImportKiCadSchematic(path);   // [kicad-sch]
                        return;

                    case ".fmu":
                        OpenFmu(path);   // [fmi]
                        return;

                    case ".urdf":
                    case ".xacro":
                        // [urdf] A robot description opens in a new world of its own.
                        NewWorld(WorldDocument.Empty(Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(path))));
                        _world.ImportRobot(path);
                        return;

                    default:
                        W.Open(path);
                        Navigate("schematic");
                        CheckProject(quiet: true);   // [integrity]
                        return;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is System.Text.Json.JsonException || ex is UnauthorizedAccessException || ex is FormatException)
            {
                Dialog.Fail(this, "Dosya açılamadı", ex);
            }
        }

        /// <summary>
        /// [kicad-sch] Opens a KiCad schematic (its sub-sheets from the same folder) as a new, unsaved circuit: its symbols on
        /// the simulation models, its nets as KiCad has them. What was left out or only drawn is said.
        /// </summary>
        private void ImportKiCadSchematic(string path)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
            string project = Path.ChangeExtension(path, ".kicad_pro");   // its bus aliases, when the project has some
            var result = KiCadSchematicImport.Import(File.ReadAllText(path), W.Library, f =>
            {
                string p = Path.Combine(dir, f);
                return File.Exists(p) ? File.ReadAllText(p) : null;
            }, File.Exists(project) ? File.ReadAllText(project) : null);
            if (result.Design.Root.Title.Length == 0) result.Schematic.Title = Path.GetFileNameWithoutExtension(path);
            W.Load(result.Schematic, null);
            Navigate("schematic");
            W.Status = string.Format(System.Globalization.CultureInfo.InvariantCulture, RobotWin.Studio.Shell.Lang.T("KiCad şeması açıldı: {0} parça modele eşlendi, {1} genel parça, {2} alınmadı"),
                result.Mapped, result.Generic, result.Skipped);
            var issues = result.Report.Where(l => l.StartsWith("uyarı", StringComparison.Ordinal) || l.Contains("alınmadı", StringComparison.Ordinal)).ToList();
            if (issues.Count == 0) return;
            string more = issues.Count > 12 ? "\n" + string.Format(System.Globalization.CultureInfo.InvariantCulture, RobotWin.Studio.Shell.Lang.T("… ve {0} satır daha"), issues.Count - 12) : string.Empty;
            Dialog.Show(this, "KiCad şeması içe aktarıldı",
                string.Format(System.Globalization.CultureInfo.InvariantCulture, RobotWin.Studio.Shell.Lang.T("{0} parça modele eşlendi, {1} genel parça (bacakları netleri taşır, elektriksel modeli yok), {2} parça alınmadı."),
                    result.Mapped, result.Generic, result.Skipped) + "\n\n" + string.Join("\n", issues.Take(12)) + more, "Tamam");
        }

        /// <summary>
        /// [fmi] Opens an FMU as a new, unsaved circuit with the FMU's block placed on it: the FMU is a part the project
        /// carries (not added to the library), its inputs and outputs are pins, REF is the reference to join to ground.
        /// </summary>
        private void OpenFmu(string path)
        {
            RobotTwin.CoreSim.Formats.CustomPart part;
            try
            {
                part = RobotTwin.CoreSim.Fmi.FmuImport.ToCustomPart(File.ReadAllBytes(path));
            }
            catch (Exception ex) when (ex is NotSupportedException || ex is InvalidDataException || ex is FormatException)
            {
                Dialog.Fail(this, "FMU açılamadı", ex, Path.GetFileName(path));
                return;
            }

            part.Register(W.Library);
            var package = new RobotTwin.CoreSim.Formats.ProjectPackage { Schematic = new RobotTwin.CoreSim.Design.Schematic { Title = part.Name } };
            package.Parts.Add(part);
            package.Schematic.AddPart(W.Library, part.Id, new RobotTwin.CoreSim.Design.GridPoint(0, 0));
            W.LoadPackage(package, null);
            Navigate("schematic");
            W.Status = string.Format(System.Globalization.CultureInfo.InvariantCulture, RobotWin.Studio.Shell.Lang.T("FMU açıldı: {0}"), part.Name);
        }

        /// <summary>Saves the current run (probes, log, serial, trajectory, project) as a .rwsim recording.</summary>
        public void SaveRecording()
        {
            var sim = W.Simulation;
            if (sim.Time <= 0 && sim.Probes.Count == 0)
            {
                Dialog.Show(this, "Kayıt yok", "Simülasyon kaydı yok", "Tamam");
                return;
            }

            var dlg = new SaveFileDialog
            {
                Filter = RobotWin.Studio.Shell.Lang.Filter("Simülasyon kaydı (*.rwsim)|*.rwsim"),
                Title = RobotWin.Studio.Shell.Lang.T("Simülasyon kaydını kaydet"),
                FileName = (string.IsNullOrWhiteSpace(W.Schematic.Title) ? "kayit" : W.Schematic.Title) + " " + DateTime.Now.ToString("yyyy-MM-dd HH.mm"),
                DefaultExt = RobotWinFormats.RecordingExtension
            };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                sim.CreateRecording().Save(dlg.FileName);
                W.Status = "Kayıt kaydedildi: " + Path.GetFileName(dlg.FileName);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Dialog.Fail(this, "Kaydedilemedi", ex);
            }
        }

        /// <summary>PNG preview of the schematic for the project file.</summary>
        /// <summary>
        /// [home] The circuit as a picture for its file: the whole sheet drawn from the design (no grid, selection or zoom of
        /// the moment) on a clear background, 640 × 400 at most; the start page's card puts its colour behind it.
        /// </summary>
        private byte[]? RenderPreview()
        {
            if (W.Schematic.Parts.Count == 0) return null;
            // Drawn at about the card's own size, so the lines keep their width instead of thinning out when shrunk.
            _schematic.Canvas.RenderSheet(out var full, 20, clearBackground: true);
            if (full.Width < 1 || full.Height < 1) return null;
            double ppu = 20 * Math.Min(1, Math.Min(320 / full.Width, 200 / full.Height));
            var drawing = _schematic.Canvas.RenderSheet(out var size, ppu, clearBackground: true);
            int w = Math.Max(1, (int)Math.Ceiling(size.Width)), h = Math.Max(1, (int)Math.Ceiling(size.Height));
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen()) dc.DrawDrawing(drawing);

            var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(dv);
            return Logo.EncodePng(bmp);
        }

        private void OnOpen(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog { Filter = RobotWin.Studio.Shell.Lang.Filter(OpenFilter), Title = RobotWin.Studio.Shell.Lang.T("Aç"), Multiselect = true };
            // the open project's folder, else the projects folder (the profile's when one is in use), not the system's Documents
            string start = ProjectFolder ?? ProjectActions.Root;
            if (Directory.Exists(start)) dlg.InitialDirectory = start;
            if (dlg.ShowDialog(this) != true) return;
            foreach (var f in dlg.FileNames) OpenFile(f);
        }

        private void OnSave(object sender, RoutedEventArgs e)
        {
            // [proje] on the part page Ctrl+S (or File › Save) saves the part shown there: with the focus in its side
            // panels the key came here and saved the circuit while the part stayed unsaved
            var doc = W.ActiveDocument;
            if (doc.Kind == DocumentKind.Part)
            {
                SavePart(doc, saveAs: false);
                return;
            }

            if (doc.IsMontaj)
            {
                SaveMontajProject(doc, saveAs: false);   // [assembly] a Montaj is saved inside its project
                return;
            }

            if (doc.IsEmbedded)
            {
                W.SaveEmbedded();
                return;
            }

            if (W.FilePath == null) SaveAs();
            else Save(W.FilePath);
        }

        /// <summary>File › Save as (Ctrl+Shift+S): the part on the part page, else the document in hand.</summary>
        private void SaveAsCommand()
        {
            if (W.ActiveDocument.Kind == DocumentKind.Part) SavePart(W.ActiveDocument, saveAs: true);
            else SaveAs();
        }

        private bool SaveAs()
        {
            var doc = W.ActiveDocument;
            if (doc.Kind == DocumentKind.Part) return SavePart(doc, saveAs: true);   // [parca-sekme]
            if (doc.IsMontaj) return SaveMontajProject(doc, saveAs: true);   // [assembly]
            if (doc.IsEmbedded)
            {
                // "Save as" on a board inside a world exports it as a stand-alone project.
                var export = new SaveFileDialog { Filter = RobotWin.Studio.Shell.Lang.Filter(ProjectFilter), Title = RobotWin.Studio.Shell.Lang.T("Kartı ayrı proje olarak kaydet"), FileName = doc.Package.Schematic.Title, DefaultExt = ".rwproj" };
                if (export.ShowDialog(this) != true) return false;
                W.FlushActiveDesign();
                try
                {
                    RobotWin.Studio.Libraries.LibraryManager.EmbedUsedParts(doc.Package);
                    doc.Package.Save(export.FileName);
                    W.Status = "Kart ayrı proje olarak kaydedildi: " + Path.GetFileName(export.FileName);
                    return true;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    Dialog.Fail(this, "Kaydedilemedi", ex);
                    return false;
                }
            }

            bool world = doc.Kind == DocumentKind.World;
            var dlg = new SaveFileDialog
            {
                Filter = RobotWin.Studio.Shell.Lang.Filter(world ? WorldFilter : ProjectFilter),
                Title = RobotWin.Studio.Shell.Lang.T("Farklı kaydet"),
                FileName = doc.BaseTitle,
                DefaultExt = world ? WorldDocument.Extension : ".rwproj",
                InitialDirectory = SaveFolder(doc)   // a new file goes where the projects are, not to the bare Documents
            };
            return dlg.ShowDialog(this) == true && Save(dlg.FileName);
        }

        /// <summary>
        /// Where Save As opens: beside the file when it has one, else the app's projects folder (Documents\RobotWin Projects,
        /// made if it is missing; under ROBOTWIN_PROFILE when one is set).
        /// </summary>
        private static string? SaveFolder(RobotWin.Studio.Shell.OpenDocument doc)
        {
            if (!string.IsNullOrEmpty(doc.FilePath) && Path.GetDirectoryName(doc.FilePath) is { Length: > 0 } beside && Directory.Exists(beside)) return beside;
            try
            {
                var root = RobotWin.Studio.Shell.ProjectActions.DefaultRoot;
                Directory.CreateDirectory(root);
                return root;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return null;
            }
        }

        private bool Save(string path)
        {
            try
            {
                W.Save(path);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Dialog.Fail(this, "Kaydedilemedi", ex);
                return false;
            }
        }

        /// <summary>Asks what to do with the active tab's unsaved changes. Returns false if the user cancelled.</summary>
        public bool ConfirmDiscard() => ConfirmDiscard(W.ActiveDocument);

        public bool ConfirmDiscard(OpenDocument doc)
        {
            bool dirty = doc.IsDirty || (doc.Kind == DocumentKind.World && W.Documents.Any(d => d.OwnerWorld == doc && d.IsDirty));
            if (!dirty || doc.IsEmbedded || doc.IsMontaj) return true;   // a Montaj is kept in its project, which asks
            if (doc != W.ActiveDocument) W.Activate(doc);
            var answer = Dialog.Show(this, "Kaydedilmemiş değişiklikler",
                $"'{doc.BaseTitle}' içinde kaydedilmemiş değişiklikler var.", "Kaydet", "Kaydetme", "Vazgeç");
            if (answer == 0) return doc.Kind == DocumentKind.Part ? SavePart(doc, saveAs: false) : doc.FilePath != null ? Save(doc.FilePath) : SaveAs();
            return answer == 1;
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!_forceClose)
            {
                // [malzeme-sor] the editors first, while what they save still goes into a document that is asked about
                foreach (var w in OwnedWindows.Cast<Window>().Where(x => x is LadderWindow or FbdWindow or MaterialEditorWindow or World.PlcWorkspace or World.ExperimentWindow).ToList())
                {
                    w.Close();
                    if (!OwnedWindows.Cast<Window>().Contains(w)) continue;
                    if (w is World.ExperimentWindow { Closes: true }) w.Closed += (_, _) => Dispatcher.BeginInvoke(new Action(Close));   // once its runs have stopped
                    e.Cancel = true;
                    return;
                }

                // [parca-sekme] a part is a tab too: asked about with the others
                foreach (var doc in W.Documents.Where(d => !d.IsEmbedded).ToList())
                {
                    if (!ConfirmDiscard(doc))
                    {
                        e.Cancel = true;
                        return;
                    }
                }

                if (!_code.ConfirmUnsaved())   // [b61-kod-dosyasi] code files on disk
                {
                    e.Cancel = true;
                    return;
                }
            }

            _code.DropDrafts();

            W.Simulation.Stop();
            _world.StopSimulation();
            foreach (var w in _detached.Values.ToList()) w.Close();
            AppSettings.Current.WindowMaximized = WindowState == WindowState.Maximized && !_fullScreen;
            // Normal-state bounds even when closed maximised or minimised, so the next start opens where it was.
            var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            if (!bounds.IsEmpty && bounds.Width > 400 && bounds.Height > 300)
            {
                AppSettings.Current.WindowWidth = bounds.Width;
                AppSettings.Current.WindowHeight = bounds.Height;
                AppSettings.Current.WindowLeft = bounds.Left;
                AppSettings.Current.WindowTop = bounds.Top;
            }

            AppSettings.Current.Save();
            base.OnClosing(e);
        }

        public void ForceClose()
        {
            _forceClose = true;
            Close();
        }

        /// <summary>
        /// [keys] --snapshot --fault keys: the page keys move and come back (the schematic's wire tool to K, the PCB's route
        /// to Ctrl+R, a clash between two schematic tools), in memory only. Results go to a log.
        /// </summary>
        private void RunKeysCheck(string logPath)
        {
            var log = new System.Text.StringBuilder();
            int failures = 0;
            void Check(string what, bool ok)
            {
                if (!ok) failures++;
                log.AppendLine((ok ? "OK   " : "FAIL ") + what);
            }

            (bool Ok, string Key) Press(string page, Key key, ModifierKeys mods = ModifierKeys.None)
            {
                bool ok = Shortcuts.Translate(page, ref key, ref mods);
                return (ok, Shortcuts.Format(key, mods));
            }

            Check("varsayılan: W kablo aracına gider", Press(PageShortcuts.Schematic, Key.W) == (true, "W"));
            Shortcuts.Set("devre.kablo", "K");
            Check("kablo K'ye taşındı: K, W olarak gider", Press(PageShortcuts.Schematic, Key.K) == (true, "W"));
            Check("eski W artık bir şey yapmaz", !Press(PageShortcuts.Schematic, Key.W).Ok);
            Check("başka tuşlar olduğu gibi (R döndür)", Press(PageShortcuts.Schematic, Key.R) == (true, "R"));
            Check("PCB sayfası etkilenmez (W yol genişliği)", Press(PageShortcuts.Pcb, Key.W) == (true, "W"));
            // [tus-ipucu] what the menus, the button tips and the command list say is the key in use
            Check("menü: W yerine K yazar", Shortcuts.Shown(PageShortcuts.Schematic, "W") == "K");
            Check("menü: başka sayfada W kalır", Shortcuts.Shown(PageShortcuts.Pcb, "W") == "W");
            Check("ipucu: Kablo (W) → Kablo (K)", Shortcuts.ShownTip(PageShortcuts.Schematic, "Kablo (W)") == "Kablo (K)");
            Check("ipucu: iki tuştan yalnız taşınan değişir", Shortcuts.ShownTip(PageShortcuts.Schematic, "Kablo  (W · F2)") == "Kablo  (K · F2)");
            Check("ipucu: tuş olmayan ayraç kalır", Shortcuts.ShownTip(PageShortcuts.Schematic, "Uzunluk (mm)") == "Uzunluk (mm)");
            Shortcuts.Set("devre.kablo", string.Empty);
            Check("tuşu kaldırılan komutun ipucunda ayraç kalmaz", Shortcuts.ShownTip(PageShortcuts.Schematic, "Kablo (W)") == "Kablo");
            Shortcuts.Set("devre.kablo", "K");
            var row = new System.Windows.Controls.MenuItem { Header = "Kablo", InputGestureText = "W", Style = (Style)FindResource(typeof(System.Windows.Controls.MenuItem)) };
            Check("menü satırı: sayfası bilinmeyen satır da öndeki sayfanın tuşunu yazar", ShownKeys.PageOf(row) == ShortcutPage);
            // [pencere-boyutu] a kept place made to fit the screen it opens on
            var fit = WindowPlace.Fit(new WindowPlaceSetting { Width = 1500, Height = 1000, Left = 40, Top = 30 }, new Size(900, 700), new Size(1280, 680));
            Check($"pencere ekrana sığar ({fit.Width:0} × {fit.Height:0})", fit is { Width: 1280, Height: 680, Left: 40, Top: 30 });
            fit = WindowPlace.Fit(new WindowPlaceSetting { Width = 200, Height = double.NaN }, new Size(900, 500), new Size(1920, 1040));
            Check($"pencere en küçük boyunun altına inmez ({fit.Width:0} × {fit.Height:0})", fit is { Width: 900, Height: 1040 });
            Shortcuts.Set("pcb.rota", "Ctrl+R");
            Check("PCB rota Ctrl+R'ye taşındı: X olarak gider", Press(PageShortcuts.Pcb, Key.R, ModifierKeys.Control) == (true, "X"));
            Shortcuts.Set("dunya.kablo", "Ctrl+K");
            Check("Dünya: kablo aracı Ctrl+K'ye taşındı, K olarak gider", Press(PageShortcuts.World, Key.K, ModifierKeys.Control) == (true, "K"));
            Shortcuts.Reset("dunya.kablo");
            foreach (var (page, key, mods, what) in new[]
                     {
                         (PageShortcuts.World, Key.K, ModifierKeys.Control, "Dünya: Ctrl+K palet"), (PageShortcuts.World, Key.B, ModifierKeys.Control, "Dünya: Ctrl+B gezgin"),
                         (PageShortcuts.Model, Key.K, ModifierKeys.Control, "Parça: Ctrl+K palet"), (PageShortcuts.Model, Key.W, ModifierKeys.Control, "Parça: Ctrl+W sekme"),
                         (PageShortcuts.Model, Key.D1, ModifierKeys.Control, "Parça: Ctrl+1 ilk sekme"), (PageShortcuts.Pcb, Key.D2, ModifierKeys.Alt, "PCB: Alt+2"),
                         (PageShortcuts.Schematic, Key.F1, ModifierKeys.None, "Devre: F1 kılavuz")
                     })
                Check(what + " pencereye kalır", Shortcuts.WindowOwns(page, key, mods));
            Check("Dünya: K kablo aracınındır", !Shortcuts.WindowOwns(PageShortcuts.World, Key.K, ModifierKeys.None));
            Check("PCB: Ctrl+B dolguları boşaltır", !Shortcuts.WindowOwns(PageShortcuts.Pcb, Key.B, ModifierKeys.Control));
            Check("Kod: F11 işlevin içine girer", !Shortcuts.WindowOwns(PageShortcuts.Code, Key.F11, ModifierKeys.None));
            foreach (var c in Shortcuts.All.Where(c => !c.IsChanged && Shortcuts.Clashes(c).Any()))
                Check("varsayılan tuş iki komutta: " + c.Title + " " + c.Keys + " / " + string.Join(", ", Shortcuts.Clashes(c).Select(x => x.Title)), false);
            Shortcuts.Set("devre.etiket", "K");
            var wire = Shortcuts.All.First(c => c.Id == "devre.kablo");
            Check("iki araç aynı tuşta: çakışma bildirilir", Shortcuts.Clashes(wire).Any(c => c.Id == "devre.etiket"));
            Check("başka sayfanın aynı tuşu çakışma sayılmaz", !Shortcuts.Clashes(wire).Any(c => c.Page != PageShortcuts.Schematic));
            Shortcuts.Reset("devre.kablo");
            Shortcuts.Reset("devre.etiket");
            Shortcuts.Reset("pcb.rota");
            Check("sıfırlayınca W yine kablo", Press(PageShortcuts.Schematic, Key.W) == (true, "W"));
            Check("sıfırlayınca K bir şey değildir (olduğu gibi geçer)", Press(PageShortcuts.Schematic, Key.K) == (true, "K"));
            Check("pencere bağlamalarında sayfa tuşu yok", !InputBindings.OfType<KeyBinding>().Any(b => b.Modifiers == ModifierKeys.None && b.Key == Key.W));
            log.AppendLine(failures == 0 ? "TÜMÜ GEÇTİ" : failures + " HATA");
            File.WriteAllText(logPath, log.ToString());
        }

        /// <summary>[lang] Closes as usual (asking about unsaved work) and, once closed, starts the studio again.</summary>
        public void Restart()
        {
            Close();
            if (IsVisible) return;   // the user chose to stay
            if (Environment.ProcessPath is not { } exe) return;
            var next = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "--restarted") { UseShellExecute = true });
            // the new window comes to the front: Windows lets a process take the foreground only when the one holding it allows
            // it, and without this the window behind the app (a folder, a browser) came up and the app opened under it
            if (next != null) AllowSetForegroundWindow(next.Id);
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool AllowSetForegroundWindow(int processId);
    }
}
