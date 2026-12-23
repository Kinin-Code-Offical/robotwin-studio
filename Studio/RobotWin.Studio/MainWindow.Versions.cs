using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio
{
    /// <summary>
    /// [versions] Dosya → Önceki sürümler: the active document's autosaves and its versions before each save (the backup
    /// folder), each opened as a copy or brought back in its place. Bringing one back keeps the version it replaces, so it
    /// can be undone the same way.
    /// </summary>
    public partial class MainWindow
    {
        public void ShowVersions()
        {
            var doc = W.ActiveDocument;
            if (doc.Kind == DocumentKind.Design) W.FlushActiveDesign();
            bool own = doc.FilePath != null && !doc.IsEmbedded && !doc.IsMontaj;
            string ext = doc.Kind == DocumentKind.World ? WorldDocument.Extension : doc.Kind == DocumentKind.Part ? RobotTwin.CoreSim.Modeling.ModelDocument.Extension : RobotWinFormats.ProjectExtension;
            string name = own ? Path.GetFileNameWithoutExtension(doc.FilePath!) : doc.BaseTitle;
            var window = new VersionsWindow(this, name, Backups.VersionsOf(own ? Backups.KeyOf(doc.FilePath, doc.BaseTitle, doc.BackupId) : doc.BackupKey, ext), own && File.Exists(doc.FilePath));
            if (App.IsSnapshot)
            {
                window.ShowActivated = false;
                window.Show();
                window.UpdateLayout();
                App.SnapshotTarget = VisualTreeHelper.GetChildrenCount(window) > 0 ? VisualTreeHelper.GetChild(window, 0) as FrameworkElement : null;
                return;
            }

            window.ShowDialog();
        }

        /// <summary>[l11] The project map of the open document's folder (else the documents folder): what is there and what uses what.</summary>
        public void ShowProjectMap()
        {
            string? path = W.ActiveDocument.FilePath ?? W.FilePath;
            string folder = path != null && Path.GetDirectoryName(Path.GetFullPath(path)) is { } dir ? dir : RobotWin.Studio.Shell.UserDirs.Documents;
            var window = new ProjectMapWindow(this, folder);
            if (App.IsSnapshot)
            {
                window.ShowActivated = false;
                window.Show();
                window.UpdateLayout();
                App.SnapshotTarget = VisualTreeHelper.GetChildrenCount(window) > 0 ? VisualTreeHelper.GetChild(window, 0) as FrameworkElement : null;
                return;
            }

            window.Show();
        }

        /// <summary>A version in a tab of its own, unsaved (its name says when it is from), beside the document.</summary>
        internal void OpenVersionCopy(BackupVersion v)
        {
            string label = " (" + v.Time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + ")";
            try
            {
                if (string.Equals(v.File.Extension, WorldDocument.Extension, StringComparison.OrdinalIgnoreCase))
                {
                    var world = WorldDocument.Load(v.File.FullName);
                    world.Title = (string.IsNullOrWhiteSpace(world.Title) ? "Dünya" : world.Title) + label;
                    W.NewWorld(world, null);
                    Navigate("world");
                }
                else
                {
                    var package = ProjectPackage.Load(v.File.FullName);
                    package.Schematic.Title = (string.IsNullOrWhiteSpace(package.Schematic.Title) ? "Proje" : package.Schematic.Title) + label;
                    W.LoadPackage(package, null);
                    Navigate("schematic");
                }

                W.Status = "Önceki sürüm kopya olarak açıldı: " + v.File.Name;
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is System.Text.Json.JsonException || ex is UnauthorizedAccessException)
            {
                Dialog.Fail(this, "Açılamadı", ex);
            }
        }

        /// <summary>[d16-9] A version beside the active document's saved file (Shell/VersionCompareWindow.cs).</summary>
        internal void CompareVersion(BackupVersion v)
        {
            string? path = W.ActiveDocument.FilePath;
            if (path == null || !File.Exists(path)) return;
            var window = new VersionCompareWindow(this, v.File.FullName, path, VersionsWindow.When(v.Time), Lang.T("Kaydedilmiş hâli"));
            if (App.IsSnapshot)
            {
                window.ShowActivated = false;
                window.Show();
                window.UpdateLayout();
                App.SnapshotTarget = VisualTreeHelper.GetChildrenCount(window) > 0 ? VisualTreeHelper.GetChild(window, 0) as FrameworkElement : null;
                return;
            }

            window.ShowDialog();
        }

        /// <summary>The active document's file goes back to this version (asked first); the version it replaces is kept.</summary>
        internal bool RestoreVersion(BackupVersion v)
        {
            var doc = W.ActiveDocument;
            string? path = doc.FilePath;
            if (path == null || doc.IsEmbedded || doc.IsMontaj) return false;
            string when = VersionsWindow.When(v.Time);
            string message = $"{Path.GetFileName(path)}, {when} hâline döner. Şu anki hâli de önceki sürüm olarak saklanır: bu adım da aynı yoldan geri alınabilir." +
                             (doc.IsDirty ? "\n\nSekmedeki kaydedilmemiş değişiklikler kaybolur." : string.Empty);
            // [ui-geri-al] asked only when unsaved changes would be lost; otherwise done at once, the notice taking it back
            if (doc.IsDirty && Dialog.Show(this, "Bu sürüm geri yüklensin mi?", message, "Geri yükle", "Vazgeç") != 0) return false;
            byte[] now;
            try
            {
                now = File.ReadAllBytes(path);
                Backups.KeepPrevious(path, always: true);
                File.Copy(v.File.FullName, path, true);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Dialog.Fail(this, "Geri yüklenemedi", ex);
                return false;
            }

            W.Close(doc);
            OpenFile(path);
            W.Status = $"{Path.GetFileName(path)}: {when} sürümü geri yüklendi (önceki hâli yedeklerde).";
            Notices.Show(Lang.T($"{Path.GetFileName(path)}: {when} sürümü geri yüklendi"), NoticeKind.Info, Lang.T("Geri al"), () =>
            {
                if (W.Documents.FirstOrDefault(d => string.Equals(d.FilePath, path, StringComparison.OrdinalIgnoreCase)) is { IsDirty: true }) return false;   // written on since
                try
                {
                    File.WriteAllBytes(path, now);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    return false;
                }

                if (W.Documents.FirstOrDefault(d => string.Equals(d.FilePath, path, StringComparison.OrdinalIgnoreCase)) is { } open) W.Close(open);
                OpenFile(path);
                return true;
            });
            return true;
        }

        /// <summary>
        /// --snapshot --fault versions-demo: the open example saved into a folder of its own with a few earlier versions
        /// beside it (that folder is the backup folder for this run only), and the window on them.
        /// </summary>
        private void LoadVersionsDemo(bool compare = false)
        {
            string dir = Path.Combine(Path.GetTempPath(), "robotwin-versions-demo");
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                Directory.CreateDirectory(dir);
                AppSettings.Current.BackupFolder = dir;   // a snapshot never saves the settings
                W.FlushActiveDesign();
                var doc = W.DesignDocument;
                string name = Backups.SafeName(string.IsNullOrWhiteSpace(doc.Package.Schematic.Title) ? "Proje" : doc.Package.Schematic.Title);
                string file = Path.Combine(dir, name + RobotWinFormats.ProjectExtension);
                doc.Package.Save(file);
                doc.FilePath = file;
                var now = DateTime.Now;
                foreach (var (ago, before) in new[] { (TimeSpan.FromMinutes(25), true), (TimeSpan.FromMinutes(131), false), (TimeSpan.FromHours(26), true), (TimeSpan.FromDays(3), false) })
                {
                    var t = now - ago;
                    string stamp = t.ToString(before ? "yyyyMMdd-HHmmss" : "yyyyMMdd-HHmm", CultureInfo.InvariantCulture);
                    File.Copy(file, Path.Combine(dir, Backups.KeyOf(file, name, string.Empty) + "-" + (before ? Lang.T("önceki") + "-" : string.Empty) + stamp + RobotWinFormats.ProjectExtension), true);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return;
            }

            if (compare)
            {
                // [d16-9] "versions-compare": the saved file changed since its oldest copy, the two compared: a motor taken out with
                // its wires and ground, a servo added in its place, a pack of another size
                var doc = W.DesignDocument;
                var sch = doc.Package.Schematic;
                var pins = sch.PinPositions(W.Library).ToList();
                if (sch.FindPart("M2") is { } motor)
                {
                    var ends = pins.Where(p => p.Part == motor).Select(p => p.Position).ToList();
                    var wires = sch.Wires.Where(w => w.Points.Count > 0 && ends.Any(e => e.Equals(w.Points[0]) || e.Equals(w.Points[^1]))).ToList();
                    ends.AddRange(wires.SelectMany(w => new[] { w.Points[0], w.Points[^1] }));
                    sch.Wires.RemoveAll(wires.Contains);
                    sch.Labels.RemoveAll(l => ends.Any(e => e.Equals(l.Position)));
                    sch.Parts.RemoveAll(p => p == motor || (p.RefDes.StartsWith("#", StringComparison.Ordinal) && pins.Any(q => q.Part == p && ends.Any(e => e.Equals(q.Position)))));
                    sch.AddPart(W.Library, "servo-sg90", motor.Position).RefDes = "M3";
                }

                if (sch.FindPart("BT1") is { } pack) pack.Parameters["capacity"] = "3";
                doc.Package.Save(doc.FilePath!);
                var active = W.ActiveDocument;
                var oldest = Backups.VersionsOf(Backups.KeyOf(active.FilePath, active.BaseTitle, active.BackupId), RobotWinFormats.ProjectExtension).LastOrDefault();
                if (oldest != null) CompareVersion(oldest);
                return;
            }

            ShowVersions();
        }
    }
}
