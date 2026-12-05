using System;
using System.IO;
using System.Linq;
using System.Windows;
using RobotTwin.CoreSim.Modeling;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio
{
    /// <summary>
    /// [parca-sekme] A part is a document with a tab of its own, as a circuit and a world are: opening a .rwmodel (the
    /// explorer, the map, the command line, the Parça page's Open) puts it in a tab, the Parça page shows the part tab in
    /// front, and each tab keeps its part, undo and all, while another is in front. Ctrl+S, Save as, closing the tab and
    /// closing the app ask about it like any document. The Parça page asked for with no part tab open starts a new part.
    /// </summary>
    public partial class MainWindow
    {
        /// <summary>Opens a part file in its tab (the one it has, if it is open); a new, untouched part tab in front gives way to it.</summary>
        public void OpenPart(string path)
        {
            if (W.FindOpen(path) is { } open)
            {
                W.Activate(open);
                ShowDocumentPage(open);
                return;
            }

            ModelDocument read;
            try
            {
                read = ModelDocument.Load(path);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is System.Text.Json.JsonException || ex is UnauthorizedAccessException)
            {
                Dialog.Show(this, "Model açılamadı", ex.Message, "Tamam");
                return;
            }

            var blank = W.ActiveDocument.Kind == DocumentKind.Part && _model.Tab == W.ActiveDocument && _model.IsBlank ? W.ActiveDocument : null;
            var doc = new OpenDocument(DocumentKind.Part) { FilePath = path, PartState = read };
            W.Documents.Add(doc);
            W.Activate(doc);
            if (blank != null) W.Close(blank);
        }

        /// <summary>The Parça page: the part tab shown there last (or any part tab), else a new part.</summary>
        private void ShowPartPage()
        {
            var part = _model.Tab ?? W.Documents.LastOrDefault(d => d.Kind == DocumentKind.Part);
            if (part == null) W.AddPart(null);
            else if (part != W.ActiveDocument) W.Activate(part);
            else ShowDocumentPage(part);
        }

        /// <summary>
        /// The page a document is edited on, when another is showing (its tab clicked from the start page, or a part's
        /// tab while the circuit pages are in front).
        /// </summary>
        private void ShowDocumentPage(OpenDocument doc)
        {
            switch (doc.Kind)
            {
                case DocumentKind.Part:
                    _model.ShowTab(doc);
                    if (_current != "model") ShowPage("model");
                    break;
                case DocumentKind.World:
                    if (_current != "world" && _second != "world") Navigate("world");
                    break;
                default:
                    if (_current is "world" or "home" or "model" or "settings" or "library") Navigate("schematic");
                    break;
            }
        }

        /// <summary>
        /// --snapshot --fault part-tabs: parts as tabs through the real window — two part files opened each in its tab, a
        /// change kept with its undo while the other is in front, the Parça page and the circuit pages following the tab,
        /// Ctrl+S saving the part, a closed tab gone. Leaves the first part open for the picture.
        /// </summary>
        internal async void RunPartTabsCheck(string logPath)
        {
            var log = new System.Text.StringBuilder();
            int failures = 0;

            void Check(bool ok, string what)
            {
                if (!ok) failures++;
                log.AppendLine((ok ? "OK   " : "FAIL ") + what);
            }

            async System.Threading.Tasks.Task Settle()
            {
                await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
                await System.Threading.Tasks.Task.Delay(150);
            }

            try
            {
                string dir = Path.Combine(Path.GetTempPath(), "robotwin-part-tabs-e2e");
                Directory.CreateDirectory(dir);
                string a = Path.Combine(dir, "Tutucu.rwmodel"), b = Path.Combine(dir, "Kapak.rwmodel");
                new ModelDocument { Title = "Tutucu" }.Save(a);
                new ModelDocument { Title = "Kapak" }.Save(b);

                OpenFile(a);
                await Settle();
                var tabA = W.FindOpen(a);
                Check(tabA is { Kind: DocumentKind.Part } && tabA == W.ActiveDocument && _current == "model", "parça kendi sekmesinde açıldı, Parça sayfası önde");
                Check(tabA?.TabTitle == "Tutucu", "sekme dosyanın adıyla: " + tabA?.TabTitle);

                _model.Editor.AddPrimitive(PrimitiveKind.Box, new RobotTwin.CoreSim.Mechanics.Vec3(0, 0, 0));
                await Settle();
                Check(tabA?.IsDirty == true, "değişen parçanın sekmesi kaydedilmedi diyor");

                OpenFile(b);
                await Settle();
                var tabB = W.FindOpen(b);
                Check(tabB != null && tabB != tabA && tabB == W.ActiveDocument && _model.Editor.Doc.Objects.Count == 0, "ikinci parça ayrı sekmede, boş");
                Check(tabA?.IsDirty == true && tabA != null && W.Documents.Contains(tabA), "ilk parça sekmesinde kaldı, kaydedilmemiş");

                W.Activate(tabA!);
                await Settle();
                Check(_model.Holds(a) && _model.Editor.Doc.Objects.Count == 1 && _model.Editor.CanUndo, "ilk sekmeye dönünce kutu ve geri alması yerinde");
                _model.Editor.Undo();
                Check(_model.Editor.Doc.Objects.Count == 0, "geri al bu parçada çalışıyor");
                _model.Editor.Redo();
                Check(_model.Editor.Doc.Objects.Count == 1, "yinele");

                Navigate("schematic");
                await Settle();
                Check(_current == "schematic" && W.ActiveDocument.Kind == DocumentKind.Design, "devre sayfası devreyi gösteriyor");
                Navigate("model");
                await Settle();
                Check(_current == "model" && W.ActiveDocument == tabA, "Parça sayfası son parçaya döndü");

                OnSave(this, new RoutedEventArgs());
                await Settle();
                Check(tabA?.IsDirty == false && ModelDocument.Load(a).Objects.Count == 1, "Ctrl+S parçayı kaydetti");

                CloseTab(tabB!);
                await Settle();
                Check(!W.Documents.Contains(tabB!) && W.ActiveDocument == tabA, "kapatılan parça sekmesi gitti");
            }
            catch (Exception ex)
            {
                failures++;
                log.AppendLine("FAIL beklenmeyen hata: " + ex);
            }

            log.AppendLine(failures == 0 ? "TÜMÜ GEÇTİ" : failures + " HATA");
            File.WriteAllText(logPath, log.ToString());
        }

        /// <summary>Saves the part in front (Ctrl+S, Save as, a close's Save); false when it was not saved.</summary>
        private bool SavePart(OpenDocument doc, bool saveAs)
        {
            if (doc != W.ActiveDocument) W.Activate(doc);
            return _model.SaveFile(saveAs);
        }
    }
}
