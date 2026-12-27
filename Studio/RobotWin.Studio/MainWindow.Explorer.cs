using System;
using System.IO;
using System.Linq;
using System.Windows;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio
{
    /// <summary>
    /// [l11] [proje] The project explorer, the left panel (Shell/ProjectExplorer.cs) and the way round a project: the title
    /// bar's sidebar button and Ctrl+B show or hide it (kept between sessions); folded on a narrow window and in focus mode.
    /// A project is a folder: Yeni proje makes one from a template, Proje aç opens one, and its documents are added,
    /// renamed, duplicated, exported, imported and deleted here (Shell/ProjectActions.cs). The project open last comes back
    /// at the next start.
    /// </summary>
    public partial class MainWindow
    {
        private ProjectExplorer? _explorer;
        private bool _explorerFolded;

        private void SetupExplorer()
        {
            _explorer = new ProjectExplorer(this);
            _explorer.Scanned += () => _world?.ProjectRead();   // [montaj-listesi]
            _explorer.CloseRequested += () => SetExplorerShown(false);
            ExplorerHost.Child = _explorer;
            Command("view.explorer", "Görünüm", "Proje gezgini", "Ctrl+B", () => SetExplorerShown(ExplorerHost.Visibility != Visibility.Visible));
            // [proje] the project open last, as it was left
            if (!Unattended.Active && AppSettings.Current.LastProject is { Length: > 0 } last && Directory.Exists(last)) _explorer.SetProject(last);
            FollowExplorer();
        }

        /// <summary>[proje] What a guide points at for an editor: the open circuit's view in the explorer (or the title bar's tool).</summary>
        private FrameworkElement? StageTarget(string page) => _switches.Select(s => s.Of(page)).FirstOrDefault(b => b != null)
                                                          ?? (_explorer?.PageRow(page) is { IsVisible: true } row ? row : Rail.StageElement(page));

        /// <summary>[proje] The project's folder, or null.</summary>
        public string? ProjectFolder => _explorer?.ProjectFolder;

        /// <summary>[proje] Yeni proje: a name, a place and a template; the project made opens (<paramref name="template"/> chosen).</summary>
        public void NewProjectDialog(string? template = null)
        {
            var dlg = new NewProjectWindow(this, template);
            if (dlg.ShowDialog() != true || dlg.Folder == null) return;
            OpenProject(dlg.Folder, dlg.MainDocument, dlg.Page);
        }

        /// <summary>[proje] Proje aç: a project's folder picked and shown.</summary>
        public void OpenProjectFolder()
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Lang.T("Proje aç (projenin klasörü)") };
            string root = ProjectActions.Root;
            if (Directory.Exists(root)) dlg.InitialDirectory = root;
            if (dlg.ShowDialog(this) != true) return;
            OpenProject(dlg.FolderName, null);
        }

        /// <summary>[proje] Shows a project and opens its main document (if any) on <paramref name="page"/>.</summary>
        public void OpenProject(string folder, string? main, string page = "schematic")
        {
            CloseLastProjectsWindows(folder);   // [api-yeni-proje] the last project's results go with it
            _explorer?.SetProject(folder);
            if (!Unattended.Active)
            {
                AppSettings.Current.LastProject = Path.GetFullPath(folder);
                AppSettings.Current.Save();
            }

            SetExplorerShown(true, save: false);
            if (main != null && File.Exists(main))
            {
                OpenFile(main);
                if (page == "assembly") OpenProjectAssembly(ask: false);   // a robot template's Montaj is ready: nothing to ask
                else if (page != "schematic" && page != "world") NavigateStage(page);
            }
            else
            {
                Navigate("home");
                W.Status = Lang.T("Proje açıldı") + ": " + Lang.Name(Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar)));   // the user's name as written ("Sarkaç" read "Pendulum")
            }
        }

        /// <summary>[proje] Yeni ekle: a new document of <paramref name="kind"/> saved in the project and opened (no project: one is made first).</summary>
        public void AddToProject(string kind)
        {
            if (ProjectFolder is not { } folder)
            {
                NewProjectDialog();
                if (ProjectFolder is not { } made) return;
                folder = made;
            }

            try
            {
                string path = ProjectActions.Create(folder, kind);
                _ = _explorer?.Rescan();
                OpenFile(path);
                W.Status = Lang.T("Projeye eklendi") + ": " + Path.GetFileName(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                Dialog.Fail(this, Lang.T("Belge eklenemedi"), ex);
            }
        }

        /// <summary>[proje] İçe aktar: documents from another project copied into this one (a name taken gets a number).</summary>
        public void ImportIntoProject()
        {
            if (ProjectFolder is not { } folder) return;
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = Lang.T("Projeye içe aktar"), Filter = ProjectActions.Filter, Multiselect = true };
            if (dlg.ShowDialog(this) != true) return;
            ImportFiles(dlg.FileNames);
        }

        /// <summary>[proje] Documents copied into the project (from the import dialog or dropped on the explorer).</summary>
        public void ImportFiles(string[] files)
        {
            if (ProjectFolder is not { } folder) return;
            try
            {
                var made = ProjectActions.Import(folder, files);
                _ = _explorer?.Rescan();
                W.Status = made.Count == 0 ? Lang.T("İçe aktarılacak yeni belge yok (zaten projede)")
                    : string.Format(System.Globalization.CultureInfo.CurrentCulture, Lang.T("{0} belge içe aktarıldı"), made.Count) + ": " + string.Join(", ", made.Select(Path.GetFileName));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Dialog.Fail(this, Lang.T("İçe aktarılamadı"), ex);
            }
        }

        /// <summary>[proje] Renames a document (its file and title; the project's worlds follow it). An open one with unsaved changes is saved first.</summary>
        public void RenameDocument(string path)
        {
            var open = W.FindOpen(path);
            if (open is { IsDirty: true } || _model.Holds(path) && _model.IsDirty)
            {
                Dialog.Show(this, Lang.T("Önce kaydedin"), Lang.T("Bu belgede kaydedilmemiş değişiklik var; yeniden adlandırmadan önce kaydedin."), Lang.T("Tamam"));
                return;
            }

            string? name = Dialog.Prompt(this, Lang.T("Yeniden adlandır"), Lang.T("Belgenin yeni adı"), Path.GetFileNameWithoutExtension(path));
            if (name == null) return;
            RenameDocument(path, name);
        }

        /// <summary>[proje] Renames a document to <paramref name="name"/> (its file, its title, the worlds that use it); the new path, or null.</summary>
        public string? RenameDocument(string path, string name)
        {
            var open = W.FindOpen(path);
            try
            {
                string to = ProjectActions.Rename(path, name, ProjectFolder ?? Path.GetDirectoryName(path)!);
                if (open != null)
                {
                    open.FilePath = to;
                    if (open.Kind == DocumentKind.Design && open == W.ActiveDocument) W.Project.Schematic.Title = Path.GetFileNameWithoutExtension(to);
                    if (open.PartState is Modeling.ModelEditor.State kept) kept.FilePath = to;   // [parca-sekme] a part tab not in front
                    if (Pages.ModelPage.KeptIn(open) is { } part) part.Title = Path.GetFileNameWithoutExtension(to);
                }

                if (_model.Holds(path)) _model.FollowRename(to);   // the part on the part page follows its file

                _ = _explorer?.Rescan();
                FollowExplorer();
                W.Status = Lang.T("Yeniden adlandırıldı") + ": " + Path.GetFileName(to);
                return to;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is System.Text.Json.JsonException)
            {
                if (Unattended.Active) throw;
                Dialog.Fail(this, Lang.T("Yeniden adlandırılamadı"), ex);
                return null;
            }
        }

        /// <summary>[proje] A copy of a document beside it, opened.</summary>
        public void DuplicateDocument(string path)
        {
            try
            {
                string copy = ProjectActions.Duplicate(path);
                _ = _explorer?.Rescan();
                W.Status = Lang.T("Çoğaltıldı") + ": " + Path.GetFileName(copy);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is System.Text.Json.JsonException)
            {
                Dialog.Fail(this, Lang.T("Çoğaltılamadı"), ex);
            }
        }

        /// <summary>[proje] Dışa aktar: a copy of a document to a file elsewhere (another project imports it from there).</summary>
        public void ExportDocument(string path)
        {
            string ext = Path.GetExtension(path);
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = Lang.T("Dışa aktar"), FileName = Path.GetFileName(path), DefaultExt = ext,
                Filter = Lang.Filter("RobotWin belgesi|*" + ext),
            };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                if (W.FindOpen(path) is { IsDirty: true } open && open == W.ActiveDocument) W.Save(path);   // what is on screen is what goes
                File.Copy(path, dlg.FileName, overwrite: true);
                W.Status = Lang.T("Dışa aktarıldı") + ": " + dlg.FileName;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Dialog.Fail(this, Lang.T("Dışa aktarılamadı"), ex);
            }
        }

        /// <summary>[proje] Sil: a document to the recycle bin (closed first if open), after asking.</summary>
        public void DeleteDocument(string path)
        {
            string name = Path.GetFileName(path);
            if (Dialog.Show(this, Lang.T("Belge silinsin mi?"), string.Format(System.Globalization.CultureInfo.CurrentCulture, Lang.T("{0} geri dönüşüm kutusuna gider; oradan geri alınabilir. Onu kullanan dünyalar kendi kopyalarıyla açılmaya devam eder."), name),
                    Lang.T("Sil"), Lang.T("Vazgeç")) != 0) return;
            if (W.FindOpen(path) is { } open)
            {
                CloseTab(open);
                if (W.FindOpen(path) != null) return;   // the user kept it open (unsaved changes)
            }

            try
            {
                bool shown = _model.Holds(path);
                ProjectActions.Delete(path);
                if (shown) _model.FollowDelete();   // the part page lets the deleted part go
                _ = _explorer?.Rescan();
                W.Status = Lang.T("Silindi") + ": " + name;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is OperationCanceledException)
            {
                Dialog.Fail(this, Lang.T("Silinemedi"), ex);
            }
        }

        /// <summary>The document the explorer marks and whose folder it shows: the Parça page's model there, else the open tab's file (a Montaj's project).</summary>
        private string? ExplorerActivePath()
        {
            if (_current == "model" && _model.Editor.FilePath is { } model) return model;
            // a world's board open in the circuit editors is its world's; nothing falls back on the last circuit's file
            var doc = W.ActiveDocument;
            return doc.FilePath ?? doc.OwnerWorld?.FilePath ?? doc.OwnerProject?.FilePath;
        }

        /// <summary>
        /// [gezgin-kayitsiz] The open documents that have no file: not a world's board or a project's Montaj (they are in
        /// their own document), nor the empty circuit a start keeps, unless it is what is being drawn on.
        /// </summary>
        private System.Collections.Generic.List<OpenDocument> UnsavedDocuments() =>
            W.Documents.Where(d => d.FilePath == null && !d.IsEmbedded && !d.IsMontaj
                                   && (!d.IsPristine || d == W.ActiveDocument && _current is "schematic" or "pcb" or "code")).ToList();

        /// <summary>[gezgin-kayitsiz] An open document with no file taken in hand, on one of its circuit's pages when one is asked for.</summary>
        internal void OpenUnsaved(OpenDocument doc, string? page = null)
        {
            W.Activate(doc);
            Navigate(page ?? doc.Kind switch { DocumentKind.World => "world", DocumentKind.Part => "model", _ => "schematic" });
        }

        /// <summary>[gezgin-kayitsiz] An open document's first save: where, and under what name, is asked.</summary>
        internal void SaveUnsaved(OpenDocument doc)
        {
            OpenUnsaved(doc);
            OnSave(this, new RoutedEventArgs());
        }

        /// <summary>Keeps the explorer on the open document and shown as the setting, the window's width and focus mode say.</summary>
        private void FollowExplorer()
        {
            if (_explorer == null) return;
            if (Unattended.Active && !_explorerSnapshot && !_journeying) return;   // a snapshot shows it only when asked (--fault explorer)
            if (!_explorerSnapshot)
            {
                _explorer.Follow(ExplorerActivePath());
                _explorer.FollowUnsaved(UnsavedDocuments(), W.ActiveDocument.OwnerWorld ?? W.ActiveDocument.OwnerProject ?? W.ActiveDocument);
                _explorer.PageShown();   // [proje] the open circuit's view marked
            }
            // the left panel: shown as the setting says (with nothing saved yet it offers a new project or opening one)
            bool show = _explorerSnapshot || (AppSettings.Current.ExplorerShown && !_explorerFolded && !_focusMode);
            var v = show ? Visibility.Visible : Visibility.Collapsed;
            if (ExplorerHost.Visibility != v) ExplorerHost.Visibility = v;
            RailButton.IsChecked = show;
        }

        /// <summary>Shows or hides the explorer (Proje on the rail, Ctrl+Shift+E); kept between sessions.</summary>
        public void SetExplorerShown(bool on, bool save = true)
        {
            if (save && !Unattended.Active)
            {
                AppSettings.Current.ExplorerShown = on;
                AppSettings.Current.Save();
            }

            _explorerFolded = false;
            FollowExplorer();
        }

        /// <summary>[l11] On a narrow window the explorer folds (not saved) and comes back when there is room again.</summary>
        private void FitExplorer(double room)
        {
            if (room < 1280) _explorerFolded = true;
            else if (room >= 1360) _explorerFolded = false;
            FollowExplorer();
        }

        private bool _explorerSnapshot;
        private bool _journeying;   // [proje] --journeys: the explorer works as for a user

        /// <summary>[l11] File → Open's dialog (the explorer's start when nothing is saved yet).</summary>
        public void OpenWithDialog() => OnOpen(this, new RoutedEventArgs());

        /// <summary>[snapshot] --fault new-project: the Yeni proje dialog open with a world template chosen.</summary>
        private void SnapshotNewProject()
        {
            var w = new NewProjectWindow(this, "world:servo-arm");
            w.Show();
            w.UpdateLayout();
            App.SnapshotTarget = w.Content as FrameworkElement;
        }

        /// <summary>[snapshot] --fault explorer: a folder with two robot projects, a part and a world holding both robots, one of them changed since.</summary>
        private void SnapshotExplorer()
        {
            // a project's own name in the picture (the explorer shows the folder's name as the project's)
            string dir = Path.Combine(Path.GetTempPath(), "rw-snapshots", "Depo robotları");
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                Directory.CreateDirectory(dir);
                string rover = Path.Combine(dir, "gezgin.rwproj"), arm = Path.Combine(dir, "kol.rwproj"), world = Path.Combine(dir, "depo-pisti.rwworld");
                string Q(string s) => System.Text.Json.JsonSerializer.Serialize(s);
                const string led = "{\"ops\":[{\"op\":\"add_part\",\"part\":\"bat-9v\"},{\"op\":\"add_part\",\"part\":\"resistor\",\"params\":{\"resistance\":\"470\"}},"
                    + "{\"op\":\"add_part\",\"part\":\"led5-red\"},{\"op\":\"connect\",\"a\":\"BT1.+\",\"b\":\"R1.A\"},{\"op\":\"connect\",\"a\":\"R1.B\",\"b\":\"D1.A\"},"
                    + "{\"op\":\"net\",\"pins\":[\"D1.K\",\"BT1.-\"],\"name\":\"GND\"}]}";
                static void Call(RobotTwin.CoreSim.Automation.ApiSession s, string method, string args) =>
                    s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args + "}");
                using var a = new RobotTwin.CoreSim.Automation.ApiSession();
                using var b = new RobotTwin.CoreSim.Automation.ApiSession();
                using var w = new RobotTwin.CoreSim.Automation.ApiSession();
                Call(a, "circuit.new", "{\"title\":\"Gezgin\"}");
                Call(a, "circuit.edit", led);
                Call(a, "circuit.save", "{\"path\":" + Q(rover) + "}");
                Call(b, "circuit.new", "{\"title\":\"Kol\"}");
                Call(b, "circuit.edit", led);
                Call(b, "circuit.save", "{\"path\":" + Q(arm) + "}");
                Call(w, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
                Call(w, "world.edit", "{\"ops\":[{\"op\":\"add_robot\",\"path\":" + Q(rover) + "},{\"op\":\"add_robot\",\"path\":" + Q(arm) + "}]}");
                Call(w, "world.save", "{\"path\":" + Q(world) + "}");
                Call(a, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"resistor\"}]}");   // the rover changed since: its robot is out of date
                Call(a, "circuit.save", "{\"path\":" + Q(rover) + "}");
                var part = RobotWin.Studio.Modeling.ModelEditor.NewDocument();
                part.Title = Lang.T("Şasi");
                part.Save(Path.Combine(dir, "sasi.rwmodel"));
                _explorerSnapshot = true;
                _explorer?.ShowForSnapshot(dir, world);
                FollowExplorer();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException)
            {
                W.Status = "Gezgin örneği kurulamadı: " + Lang.Of(ex);
            }
        }
    }
}
