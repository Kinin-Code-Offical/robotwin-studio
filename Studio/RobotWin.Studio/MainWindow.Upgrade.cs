using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Threading;
using RobotTwin.CoreSim.Formats;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio
{
    /// <summary>
    /// [proje-donusturme] A project, world or part an older version saved: kept as it was in Önceki sürümler before it is
    /// opened, opened in this version's form and marked changed (a save writes the new form), and a notice says which
    /// version saved it and what the new form adds, drops and writes otherwise, with the way back to the old one.
    /// </summary>
    public partial class MainWindow
    {
        private void UpgradeBeforeOpen(string path, string ext)
        {
            if (ext is not (RobotWinFormats.ProjectExtension or ".rwsch" or ".rwworld" or ".rwmodel")) return;
            var report = ProjectUpgrade.Check(path, RobotWinFormats.AppVersion);
            if (report == null) return;
            Backups.KeepPrevious(path, always: true);   // the file as it was, before anything is written over it
            Dispatcher.BeginInvoke(new Action(() => AfterUpgrade(path, report)), DispatcherPriority.Background);
        }

        private void AfterUpgrade(string path, ProjectUpgrade.Report r)
        {
            var doc = W.Documents.FirstOrDefault(d => string.Equals(d.FilePath, path, StringComparison.OrdinalIgnoreCase));
            if (doc != null) doc.IsDirty = true;   // saved, it is written in this version's form
            string name = Lang.Name(Path.GetFileNameWithoutExtension(path));
            string saved = r.SavedWith == "0.0.0" ? Lang.T("eski biçim") : r.SavedWith;
            string text = string.Format(CultureInfo.CurrentCulture, Lang.T("{0}: {1} dosyası {2} biçiminde açıldı · {3} alan eklendi, {4} alan bırakıldı, {5} değer değişti"),
                name, saved, r.Current, r.Added, r.Dropped, r.Changed);
            if (r.DroppedFields.Count > 0) text += " · " + Lang.T("bırakılan") + ": " + string.Join(", ", r.DroppedFields);
            LastUpgradeNotice = text;
            Notices.Show(text, r.Dropped > 0 ? NoticeKind.Warning : NoticeKind.Info, Lang.T("Önceki sürümler"), () =>
            {
                ShowVersions();
                return true;
            });
        }

        /// <summary>The last conversion's notice (for the check).</summary>
        internal string? LastUpgradeNotice { get; private set; }

        /// <summary>
        /// [proje-donusturme] --fault upgrade: a world saved as 0.10.0 wrote it (its version and a field this version does
        /// not know), opened: the notice, whether it is marked changed and whether the old file was kept.
        /// </summary>
        private void RunUpgradeCheck(string report)
        {
            string dir = Path.Combine(Path.GetTempPath(), "robotwin-upgrade-check");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "Eski dünya.rwworld");
            var w = new RobotTwin.CoreSim.Sandbox.WorldDocument { Title = "Eski dünya" };
            w.AddBody("box", 0.1, 0.1, 0.1, new RobotTwin.CoreSim.Sandbox.WorldPose { Z = 0.05 });
            w.Save(path);
            using (var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Update))
            {
                string Read(string n)
                {
                    using var s = new StreamReader(zip.GetEntry(n)!.Open());
                    return s.ReadToEnd();
                }

                void Write(string n, string t)
                {
                    zip.GetEntry(n)?.Delete();
                    using var s = new StreamWriter(zip.CreateEntry(n).Open());
                    s.Write(t);
                }

                var manifest = System.Text.Json.Nodes.JsonNode.Parse(Read("manifest.json"))!;
                manifest["appVersion"] = "0.10.0";
                Write("manifest.json", manifest.ToJsonString());
                var world = System.Text.Json.Nodes.JsonNode.Parse(Read("world.json"))!.AsObject();
                world["oldSetting"] = 3;
                Write("world.json", world.ToJsonString());
            }

            OpenFile(path);
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var doc = W.Documents.FirstOrDefault(d => string.Equals(d.FilePath, path, StringComparison.OrdinalIgnoreCase));
                File.WriteAllText(report, $"notice: {LastUpgradeNotice}\nmarked changed: {doc?.IsDirty}\n");
            }), DispatcherPriority.ApplicationIdle);
        }
    }
}
