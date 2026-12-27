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
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [kapak] A template's cover is what it makes, drawn from it. A robot example's robot and a world template's scene are in
    /// 3D, framed from the same three-quarter view; they are drawn once, when the app is built (--make-covers Branding\Covers),
    /// and carried inside it. [b54-devre-kapaklari] A circuit with no body is its own drawing, in the theme's colours, made
    /// when it is first shown: its parts and cables strewn on a dark floor did not say which circuit it was.
    /// </summary>
    internal static class TemplateCovers
    {
        public const int Width = 480, Height = 270;

        private static readonly Dictionary<string, BitmapSource?> Kept = new Dictionary<string, BitmapSource?>(StringComparer.Ordinal);

        /// <summary>The cover's file and resource name for a template key ("example:led-button" → "example-led-button.jpg").</summary>
        public static string NameOf(string key) => ProjectActions.Clean(key.Replace(':', '-')) + ".jpg";

        public static BitmapSource? OfExample(Examples.ExampleProject ex, Schematic? circuit = null) =>
            Carried("example:" + ex.Id) ?? Sheet(ex.Id, circuit ?? ex.Build(), Width, Height, cover: true);

        public static BitmapSource? OfWorld(Examples.WorldTemplate t) => Carried("world:" + t.Id);

        /// <summary>A template's cover by its key, or null (the card keeps its icon).</summary>
        public static BitmapSource? Get(string key) =>
            Examples.ExampleProjects.All.FirstOrDefault(x => "example:" + x.Id == key) is { } ex ? OfExample(ex) : Carried(key);

        /// <summary>[kart-resmi] A template's cover as the picture a file carries (preview.png): a project made from it shows on the start page before it is first saved.</summary>
        public static byte[]? Preview(string key)
        {
            if (Get(key) is not { } cover) return null;
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(cover));
            using var ms = new MemoryStream();
            png.Save(ms);
            return ms.ToArray();
        }

        private static readonly Dictionary<string, BitmapSource?> Sheets = new Dictionary<string, BitmapSource?>(StringComparer.Ordinal);

        static TemplateCovers() => Themes.Changed += Sheets.Clear;   // drawn again in the new theme's colours

        /// <summary>A circuit drawn as its page shows it (the whole sheet, no grid) to fit a box; a cover is what is drawn, as large as its box takes, in the middle.</summary>
        public static BitmapSource? Sheet(string id, Schematic circuit, double boxWidth, double boxHeight, bool cover = false)
        {
            string key = FormattableString.Invariant($"{Lang.Current}|{id}@{boxWidth}x{boxHeight}");
            if (Sheets.TryGetValue(key, out var kept)) return kept;
            BitmapSource? bmp = null;
            try
            {
                var canvas = new Editor.SchematicCanvas(live: false) { Document = circuit };
                canvas.RenderSheet(out var full, 20, clearBackground: true);
                if (full.Width >= 1 && full.Height >= 1)
                {
                    double fit = Math.Min(boxWidth / full.Width, boxHeight / full.Height);
                    var drawing = canvas.RenderSheet(out var box, 20 * (cover ? fit : Math.Min(1, fit)), clearBackground: true);
                    var dv = new DrawingVisual();
                    using (var dc = dv.RenderOpen())
                    {
                        if (cover)
                        {
                            var ink = drawing.Bounds;
                            box = new Size(boxWidth, boxHeight);
                            double grow = Math.Min(boxWidth * 0.9 / ink.Width, boxHeight * 0.86 / ink.Height);
                            dc.PushTransform(new MatrixTransform(grow, 0, 0, grow, boxWidth / 2 - grow * (ink.X + ink.Width / 2), boxHeight / 2 - grow * (ink.Y + ink.Height / 2)));
                        }

                        dc.DrawDrawing(drawing);
                    }

                    // twice the pixels: sharp at large display scales, the same size on screen
                    var rtb = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(box.Width * 2)), Math.Max(1, (int)Math.Ceiling(box.Height * 2)), 192, 192, PixelFormats.Pbgra32);
                    rtb.Render(dv);
                    rtb.Freeze();
                    bmp = rtb;
                }
            }
            catch (Exception e) when (e is InvalidOperationException || e is ArgumentException || e is KeyNotFoundException)
            {
                bmp = null;   // the card keeps its icon
            }

            Sheets[key] = bmp;
            return bmp;
        }

        /// <summary>--selftest: every example has a cover, carried in 3D only when it has a body. Empty when that holds, else the first that does not.</summary>
        internal static string Check()
        {
            foreach (var ex in Examples.ExampleProjects.All)
            {
                var montaj = WorldRobots.SourceOf(new ProjectPackage { Schematic = ex.Build() }, Workspace.Current.Library).Montaj;
                bool body = montaj != null && montaj.Objects.Any(o => o.Kind == WorldObjectKind.Body);
                if (body != (Carried("example:" + ex.Id) != null)) return ex.Id + (body ? ": no 3D cover" : ": a 3D cover, and it has no body");
                if (OfExample(ex) == null) return ex.Id + ": no cover";
            }

            return string.Empty;
        }

        /// <summary>The cover carried in the app for a template key, or null.</summary>
        private static BitmapSource? Carried(string key)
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

        private static void WriteJpeg(BitmapSource picture, string path, Color paper)
        {
            var dv = new DrawingVisual();
            var box = new Rect(0, 0, picture.PixelWidth, picture.PixelHeight);
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(paper), null, box);
                dc.DrawImage(picture, box);
            }

            var flat = new RenderTargetBitmap(picture.PixelWidth, picture.PixelHeight, 96, 96, PixelFormats.Pbgra32);
            flat.Render(dv);
            var jpg = new JpegBitmapEncoder { QualityLevel = 88 };
            jpg.Frames.Add(BitmapFrame.Create(flat));
            using var f = File.Create(path);
            jpg.Save(f);
        }

        /// <summary>
        /// --make-covers folder: every template's cover drawn and written as a JPEG into <paramref name="folder"/> (the app's
        /// Branding\Covers, carried as resources), one after another with the window idle in between; a line each in the
        /// report (its time, or why it has none). <paramref name="site"/> gets every template's cover, the circuits' drawings
        /// too (the site's gallery). The count of templates without a cover.
        /// </summary>
        public static async Task<int> MakeAll(string folder, string reportPath, string? site = null)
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
                    if (key.StartsWith("example:", StringComparison.Ordinal) && (world == null || world.Objects.All(o => o.Kind != WorldObjectKind.Body)))
                    {
                        File.Delete(Path.Combine(folder, NameOf(key)));   // [b54-devre-kapaklari] a circuit with no body is drawn from its sheet
                        report.AppendLine("şema");
                        if (site != null && Get(key) is { } sheet) WriteJpeg(sheet, Path.Combine(site, NameOf(key)), bg);
                        continue;
                    }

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

                    WriteJpeg(cover, Path.Combine(folder, NameOf(key)), bg);
                    if (site != null) File.Copy(Path.Combine(folder, NameOf(key)), Path.Combine(site, NameOf(key)), true);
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
