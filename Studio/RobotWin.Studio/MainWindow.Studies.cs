using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio
{
    /// <summary>
    /// [calisma] An analysis is a document of the project, not a window that forgets: a study (.rwanalysis) keeps its run,
    /// its settings and its world. From the project explorer it opens with its world in the render window (and saves back to
    /// itself there), and runs again on its world as it now is: one study, or every study of the project one after another
    /// (a render queue), each written back to its file, off the window's thread.
    /// </summary>
    public partial class MainWindow
    {
        private bool _studiesRunning;

        /// <summary>A study opened: its world first (when it is another), then the render window with the study in it.</summary>
        public void OpenStudy(string path)
        {
            var result = AnalysisResult.Load(path);
            string? world = result.WorldFileFor(path);
            if (world != null && !string.Equals(W.FilePath, world, StringComparison.OrdinalIgnoreCase)) W.OpenWorld(world);
            else if (world == null && W.ActiveWorld == null)
            {
                Dialog.Show(this, "Çalışmanın dünyası bulunamadı",
                    Lang.T($"\"{Path.GetFileName(path)}\" çalışmasının dünyası ({(result.WorldPath.Length > 0 ? Path.GetFileName(result.WorldPath) : result.WorldTitle)}) yok. Bir dünya açıp çalışmayı yeniden açın."), "Tamam");
                return;
            }

            Navigate("world");
            var window = _world.OpenRender(result.Settings.Duration > 0 ? result.Settings.Duration : 2);
            window?.OpenStudy(result, path);
            RecentFiles.Add(path);
        }

        /// <summary>
        /// The studies run again, one after another, each on its world as it now is with the settings it was made with, and
        /// written back to its file; the status bar says which is running and how they went.
        /// </summary>
        public async Task RunStudiesAgain(IReadOnlyList<string> paths)
        {
            if (paths.Count == 0) return;
            if (_studiesRunning)
            {
                W.Status = Lang.T("Çalışmalar zaten koşuyor.");
                return;
            }

            _studiesRunning = true;
            var failed = new List<string>();
            try
            {
                for (int i = 0; i < paths.Count; i++)
                {
                    string path = paths[i], name = Path.GetFileNameWithoutExtension(path);
                    W.Status = Lang.T($"Çalışma koşuyor ({i + 1}/{paths.Count}): {name}");
                    try
                    {
                        await Task.Run(() =>
                        {
                            var old = AnalysisResult.Load(path);
                            string world = old.WorldFileFor(path) ?? throw new FileNotFoundException(Lang.T("dünyası yok"));
                            var doc = WorldDocument.Load(world);
                            var fresh = AnalysisRun.Run(doc, old.Settings);
                            fresh.WorldPath = world;
                            fresh.Save(path);
                        });
                    }
                    catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is InvalidOperationException
                                                   || ex is System.Text.Json.JsonException || ex is ArgumentException)
                    {
                        failed.Add(name + ": " + ex.Message);
                    }
                }
            }
            finally
            {
                _studiesRunning = false;
            }

            int ok = paths.Count - failed.Count;
            W.Status = failed.Count == 0
                ? Lang.T($"{ok} çalışma yeniden koştu ve kaydedildi.")
                : Lang.T($"{ok} çalışma koştu, {failed.Count} koşamadı: ") + string.Join(" · ", failed);
        }
    }
}
