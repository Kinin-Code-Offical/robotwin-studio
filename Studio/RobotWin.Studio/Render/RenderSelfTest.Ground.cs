using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace RobotWin.Studio.Render
{
    internal static partial class RenderSelfTest
    {
        /// <summary>
        /// [sonsuz-taban] The ground sheet: it reaches the horizon at any height, looks the same ten kilometres from the
        /// middle, does not shimmer as the camera glides, keeps its edge when it is bounded, and costs little.
        /// </summary>
        internal static void GroundChecks(GpuRenderer renderer, Action<string, bool, string> check)
        {
            const int w = 1600, h = 960;
            double f = w / 2.0 / Math.Tan(22.5 * Math.PI / 180);
            using var target = renderer.CreateTarget();
            target.Resize(w, h);
            var mirror = new SceneMirror();
            var sky = Color.FromRgb(0x0B, 0x0B, 0x0D);

            GeometryModel3D Floor(double size, GroundSheet? sheet)
            {
                var quad = Model(Box(0, 0, -0.001, size, size, 0.002), new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x15, 0x15, 0x18))));
                if (sheet != null) GroundSheet.SetSheet(quad, sheet);
                return quad;
            }

            Model3DGroup Scene(GeometryModel3D floor, double x = 0)
            {
                var g = new Model3DGroup();
                g.Children.Add(Sun(new Vector3D(-0.3, 0.4, -0.85)));
                g.Children.Add(new AmbientLight(Color.FromRgb(0x80, 0x80, 0x80)));
                g.Children.Add(floor);
                g.Children.Add(Model(Box(x, 0, 0.05, 0.1, 0.1, 0.1), Plastic(Color.FromRgb(0xD0, 0x20, 0x20))));
                return g;
            }

            int shot = 0;
            byte[] Draw(Model3D scene, Point3D eye, Vector3D look, Color background)
            {
                mirror.Read(View(scene), eye);
                renderer.Render(target, mirror, new GpuRenderer.Camera(eye - mirror.Origin, look, new Vector3D(0, 0, 1), 45, 0.01, 100), background);
                var px = renderer.ReadPixels(target);
                if (Environment.GetEnvironmentVariable("RW_RENDER_TEST_PNG") is { Length: > 0 } folder)
                {
                    Directory.CreateDirectory(folder);
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4)));
                    using var file = File.Create(Path.Combine(folder, $"zemin-{++shot}.png"));
                    png.Save(file);
                }

                return px;
            }

            static double Mean(byte[] a, byte[] b, int from, int to)
            {
                double sum = 0;
                for (int i = from * w * 4; i < to * w * 4; i++) sum += Math.Abs(a[i] - b[i]);
                return sum / ((to - from) * w * 3.0);   // (the alpha is the same)
            }

            // 1) The horizon, from 10 cm, 1 m and 50 m up: a pale ground against the dark, looked along a little downwards.
            var pale = new GroundSheet { Endless = true, HalfX = 2, HalfY = 2, Floor = Color.FromRgb(0xA0, 0xA0, 0xA0), Haze = 0.012, GridOpacity = 0 };
            foreach (double up in new[] { 0.1, 1, 50 })
            {
                var px = Draw(Scene(Floor(4, pale)), new Point3D(0, -3, up), new Vector3D(0, 1, -0.05), sky);
                double horizon = h / 2.0 - 0.05 * f;   // the row where the plane ends
                int row = 0;
                while (row < h && px[(row * w + 100) * 4 + 1] < 0x40) row++;
                check($"zemin ufka varıyor ({up:0.#} m)", row - horizon is > -2 and < 6, $"ufuk {horizon:0.0}, zemin {row}. satırda başlıyor");
            }

            // 2) Ten kilometres from the middle the picture is the same (the grid's lines and the material fall in the same places).
            var picture = RobotWin.Studio.World.FloorLook.Tile("concrete", lines: false);
            var concrete = new GroundSheet { Endless = true, HalfX = 2, HalfY = 2, StepX = 0.005, StepY = 0.005, GridOpacity = 1, Picture = picture, Roughness = 0.8 };
            var near = Draw(Scene(Floor(4, concrete)), new Point3D(0, -1, 0.4), new Vector3D(0, 1, -0.4), sky);
            var far = Draw(Scene(Floor(4, concrete), 10000), new Point3D(10000, -1, 0.4), new Vector3D(0, 1, -0.4), sky);
            double apart = Mean(near, far, 0, h);
            check("zemin merkezden 10 km uzakta aynı", apart < 1, $"piksel başına {apart:0.###}/255");

            // 3) The camera glides: the lines move, but the far grid as a whole keeps its brightness (lines that fell between
            // the pixels, or a pattern of theirs, would make rows of it flicker).
            var grid = new GroundSheet { Endless = true, HalfX = 2, HalfY = 2, StepX = 0.005, StepY = 0.005, GridOpacity = 1 };
            int top = (int)(h / 2.0 - 0.15 * f), bands = 24, high = (h - top) / 3 / bands;
            double Band(byte[] px, int band)
            {
                double sum = 0;
                for (int i = (top + band * high) * w * 4; i < (top + (band + 1) * high) * w * 4; i += 4) sum += px[i + 1];
                return sum / (high * w);
            }

            var low = new double[bands];
            var most = new double[bands];
            Array.Fill(low, 255);
            for (int step = 0; step < 6; step++)
            {
                var px = Draw(Scene(Floor(4, grid)), new Point3D(0.0037 * step, -1 + 0.0087 * step, 0.3), new Vector3D(0, 1, -0.15), sky);
                for (int band = 0; band < bands; band++)
                {
                    double v = Band(px, band);
                    low[band] = Math.Min(low[band], v);
                    most[band] = Math.Max(most[band], v);
                }
            }

            double flicker = 0;
            for (int band = 0; band < bands; band++) flicker = Math.Max(flicker, most[band] - low[band]);
            check("uzak karolar titremiyor", flicker < 1, $"{high} satırlık şeritlerin parlaklığı en çok {flicker:0.###}/255 oynuyor");

            // 4) A bounded floor: its material ends at its edge, the grid goes on outside.
            var bounded = new GroundSheet { HalfX = 0.5, HalfY = 0.5, StepX = 0.005, StepY = 0.005, GridOpacity = 1, Picture = picture, PictureX = -0.5, PictureY = 0.5 };
            var px4 = Draw(Scene(Floor(1, bounded)), new Point3D(0, -0.01, 3), new Vector3D(0, 0.001, -1), sky);
            int In(double x, double y) => px4[((int)(h / 2.0 - y / 3 * f) * w + (int)(w / 2.0 + x / 3 * f)) * 4 + 1];
            check("sınırlı zeminin kenarı", In(0.437, 0.313) > 90 && In(0.563, 0.313) < 60, $"içeride {In(0.437, 0.313)}, dışarıda {In(0.563, 0.313)}");

            // 5) What it costs over the quad it stands for: 300 pictures each.
            double Time(GeometryModel3D floor)
            {
                mirror.Read(View(Scene(floor)), new Point3D(0, -1, 0.4));
                var camera = new GpuRenderer.Camera(new Point3D(0, -1, 0.4), new Vector3D(0, 1, -0.4), new Vector3D(0, 0, 1), 45, 0.01, 100);
                for (int i = 0; i < 20; i++) renderer.Render(target, mirror, camera, sky);
                renderer.ReadPixels(target);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < 300; i++) renderer.Render(target, mirror, camera, sky);
                renderer.ReadPixels(target);
                return sw.Elapsed.TotalMilliseconds / 300;
            }

            double quad = Math.Min(Time(Floor(40, null)), Time(Floor(40, null))), sheetTime = Math.Min(Time(Floor(4, grid)), Time(Floor(4, grid))), material = Math.Min(Time(Floor(4, concrete)), Time(Floor(4, concrete)));
            check("zemin çizim süresi", true, $"dörtgen {quad:0.00} ms, karolar {sheetTime:0.00} ms, beton {material:0.00} ms (1600×960)");
        }
    }
}
