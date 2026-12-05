using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;

namespace RobotWin.Studio
{
    public partial class MainWindow
    {
        /// <summary>
        /// [api-yeni-proje] Another project opened: the last one's render and experiment windows go with it. They stayed open
        /// over the new project with the old one's analysis, render and experiment results (an outside tester's 0.12.0 run).
        /// </summary>
        private void CloseLastProjectsWindows(string next)
        {
            string? was = ProjectFolder;
            if (was != null && string.Equals(Path.GetFullPath(was).TrimEnd('\\', '/'), Path.GetFullPath(next).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)) return;
            foreach (var w in OwnedWindows.Cast<Window>().Where(x => x is Analysis.RenderWindow || x is World.ExperimentWindow).ToList())
                w.Close();
        }

        /// <summary>[api-yeni-proje] --check new-project-results: a world's render and experiment windows close when another project opens.</summary>
        internal async void RunNewProjectResultsCheck(string logPath)
        {
            var log = new StringBuilder();
            int failures = 0;

            void Check(bool ok, string what)
            {
                if (!ok) failures++;
                log.AppendLine((ok ? "OK   " : "FAIL ") + what);
            }

            string folder = Path.Combine(Path.GetTempPath(), "rw-new-project-" + Guid.NewGuid().ToString("N"));
            try
            {
                var template = Examples.WorldTemplates.Find("sarkac") ?? throw new InvalidOperationException("sarkac şablonu yok");
                NewWorld(template.Build());
                Navigate("world");
                await Task.Delay(500);
                var render = _world.OpenAnalysis();
                var experiment = _world.OpenExperiment();
                Check(render != null && experiment != null, "eski dünyanın render ve deney pencereleri açıldı");
                int before = OwnedWindows.Cast<Window>().Count(x => x is Analysis.RenderWindow || x is World.ExperimentWindow);
                Directory.CreateDirectory(folder);
                OpenProject(folder, null);
                await Task.Delay(500);
                int after = OwnedWindows.Cast<Window>().Count(x => x is Analysis.RenderWindow || x is World.ExperimentWindow);
                Check(before >= 2 && after == 0, $"yeni proje açılınca kapandılar ({before} → {after})");
            }
            catch (Exception ex)
            {
                Check(false, "beklenmeyen hata: " + ex.Message);
            }
            finally
            {
                log.AppendLine(failures == 0 ? "SONUÇ: geçti" : $"SONUÇ: {failures} hata");
                File.WriteAllText(logPath, log.ToString());
                try
                {
                    Directory.Delete(folder, true);
                }
                catch (IOException)
                {
                }

                Application.Current.Shutdown(failures);
            }
        }
    }
}
