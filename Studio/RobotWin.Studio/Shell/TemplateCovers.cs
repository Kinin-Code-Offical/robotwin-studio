using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [kapak] A template's cover is what it makes, drawn from it: a circuit example's board in 3D with its parts on it (its
    /// display, its LEDs, its chips), a robot example's robot, a world template's scene, each framed from the same three-quarter
    /// view and drawn by the GPU renderer, so no two look alike and each says what it is. They are drawn once, when the app
    /// is built (--make-covers Branding\Covers), and carried inside it: the start page only reads them, it never waits for one.
    /// </summary>
    internal static class TemplateCovers
    {
        public const int Width = 480, Height = 270;

        private static readonly Dictionary<string, BitmapSource?> Kept = new Dictionary<string, BitmapSource?>(StringComparer.Ordinal);

        /// <summary>The cover's file and resource name for a template key ("example:led-button" → "example-led-button.jpg").</summary>
        public static string NameOf(string key) => ProjectActions.Clean(key.Replace(':', '-')) + ".jpg";

        public static BitmapSource? OfExample(Examples.ExampleProject ex) => Get("example:" + ex.Id);

        public static BitmapSource? OfWorld(Examples.WorldTemplate t) => Get("world:" + t.Id);

        /// <summary>The cover carried in the app for a template key, or null (the card keeps its drawing or its icon).</summary>
        public static BitmapSource? Get(string key)
        {
            if (Kept.TryGetValue(key, out var kept)) return kept;
            BitmapSource? cover = null;
            try
            {
                using var stream = typeof(TemplateCovers).Assembly.GetManifestResourceStream("RobotWin.Studio.Covers." + NameOf(key));
                if (stream != null)
                {
                    var img = new BitmapImage();
                    img.BeginInit();
                    img.CacheOption = BitmapCacheOption.OnLoad;
                    img.StreamSource = stream;
                    img.EndInit();
                    img.Freeze();
                    cover = img;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is NotSupportedException || ex is InvalidOperationException)
            {
                cover = null;
            }

            Kept[key] = cover;
            return cover;
        }

        /// <summary>Every template that has a cover: its key and how to build what it makes.</summary>
        private static IEnumerable<(string Key, Func<WorldDocument?> Make)> All()
        {
            foreach (var ex in Examples.ExampleProjects.All)
            {
                var x = ex;
                yield return ("example:" + x.Id, () => WorldRobots.SourceOf(new ProjectPackage { Schematic = x.Build() }, Workspace.Current.Library).Montaj);
            }

            foreach (var t in Examples.WorldTemplates.All)
            {
                var w = t;
                yield return ("world:" + w.Id, () => w.Build());
            }
        }

        /// <summary>
        /// --make-covers folder: every template's cover drawn and written as a JPEG into <paramref name="folder"/> (the app's
        /// Branding\Covers, carried as resources), one after another with the window idle in between; a line each in the
        /// report (its time, or why it has none). The count of templates without a cover.
        /// </summary>
        public static async Task<int> MakeAll(string folder, string reportPath)
        {
            Directory.CreateDirectory(folder);
            var report = new StringBuilder();
            int missing = 0;
            var scene = new RobotWin.Studio.World.WorldScene { Library = Workspace.Current.Library };
            var bg = (Application.Current.TryFindResource("B.Canvas") as SolidColorBrush)?.Color ?? Colors.Black;   // the canvas the cards sit on
            foreach (var (key, make) in All())
            {
                var sw = Stopwatch.StartNew();
                report.Append(key + ": ");
                File.WriteAllText(reportPath, report.ToString());   // as it goes: a hang shows where
                try
                {
                    var world = make();
                    if (world == null || world.Objects.Count == 0)
                    {
                        missing++;
                        report.AppendLine("boş");
                        continue;
                    }

                    world.RoomLight = Math.Max(world.RoomLight, 0.75);   // a dark room's template still shows what is in it
                    scene.Load(world);
                    var cover = scene.RenderCover(Width, Height, bg);
                    scene.Load(null);
                    if (cover == null)
                    {
                        missing++;
                        report.AppendLine("çizilemedi");
                        continue;
                    }

                    var jpg = new JpegBitmapEncoder { QualityLevel = 88 };
                    jpg.Frames.Add(BitmapFrame.Create(cover));
                    using (var f = File.Create(Path.Combine(folder, NameOf(key)))) jpg.Save(f);
                    report.AppendLine($"{sw.ElapsedMilliseconds} ms");
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is IOException || ex is InvalidDataException || ex is NullReferenceException)
                {
                    missing++;
                    report.AppendLine("HATA " + ex.GetType().Name + ": " + ex.Message);
                }

                await Application.Current.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
            }

            report.AppendLine($"sonuç: {missing} şablonun kapağı yok");
            File.WriteAllText(reportPath, report.ToString());

            // [site] the templates as the start page lists them, for the site's gallery (tools: docs/_data/templates.yml)
            var list = NewProjectWindow.Templates().Where(x => x.Template.Key != "empty").Select(x => new
            {
                key = x.Template.Key, file = NameOf(x.Template.Key), heading = x.Heading, title = x.Template.Title,
                description = x.Template.Description, page = x.Template.Page
            });
            File.WriteAllText(reportPath + ".templates.json", System.Text.Json.JsonSerializer.Serialize(list, new System.Text.Json.JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            return missing;
        }
    }
}
