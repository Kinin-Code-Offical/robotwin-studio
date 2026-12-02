using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RobotWin.Studio.Branding
{
    /// <summary>
    /// The RobotWin mark, drawn in a single colour: a ring holding a two-joint
    /// linkage (base joint, arm, elbow) whose elbow continues as a PCB trace
    /// that bends 45° into a via.
    /// </summary>
    public static class Logo
    {
        public static readonly Color Ink = Color.FromRgb(0xED, 0xED, 0xEF);
        public static readonly Color Hole = Color.FromRgb(0x0E, 0x0E, 0x10);

        private static DrawingImage? _image;

        /// <summary>The mark on a transparent background (100×100 design units).</summary>
        public static DrawingImage Image => _image ??= CreateImage();

        private static DrawingImage CreateImage()
        {
            var group = new DrawingGroup();
            using (var dc = group.Open()) Draw(dc, Ink, Hole);
            group.Freeze();
            var image = new DrawingImage(group);
            image.Freeze();
            return image;
        }

        /// <summary>The golden ratio φ; every proportion of the mark is a power of it.</summary>
        public const double Phi = 1.6180339887498949;

        private static double P(int n) => Math.Pow(Phi, n);

        /// <summary>
        /// Draws the mark on a 100×100 field. Golden-ratio construction:
        /// ring radius R = 42, ring stroke R/φ⁵; arm width R/φ⁴, trace width R/φ⁵;
        /// base joint radius R/φ³ → elbow R/φ⁴ → via R/φ⁵ (each 1/φ of the previous);
        /// base joint centre at (−R/φ², +R/φ²) and elbow at (+R/φ³, −R/φ³) from the ring centre;
        /// trace legs R/φ³ then R/φ⁴; holes are 1/φ² of their pads.
        /// </summary>
        public static void Draw(DrawingContext dc, Color ink, Color hole)
        {
            var inkBrush = new SolidColorBrush(ink);
            var holeBrush = new SolidColorBrush(hole);
            inkBrush.Freeze();
            holeBrush.Freeze();
            Pen Stroke(double w)
            {
                var p = new Pen(inkBrush, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                p.Freeze();
                return p;
            }

            const double c = 50, R = 42;
            double ring = R / P(5), arm = R / P(4), trace = R / P(5);
            double rBase = R / P(3), rElbow = R / P(4), rVia = R / P(5);
            var center = new Point(c, c);
            var basePoint = new Point(c - R / P(2), c + R / P(2));
            var elbow = new Point(c + R / P(3), c - R / P(3));
            double d = Math.Sqrt(0.5);
            var bend = new Point(elbow.X + R / P(3), elbow.Y);
            var end = new Point(bend.X + d * R / P(4), bend.Y + d * R / P(4));
            var via = new Point(end.X + d * rVia, end.Y + d * rVia);

            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 100, 100));
            dc.DrawEllipse(null, Stroke(ring), center, R, R);

            var t = new StreamGeometry();
            using (var g = t.Open())
            {
                g.BeginFigure(elbow, false, false);
                g.LineTo(bend, true, true);
                g.LineTo(end, true, true);
            }

            t.Freeze();
            dc.DrawGeometry(null, Stroke(trace), t);
            dc.DrawEllipse(holeBrush, Stroke(trace / Phi), via, rVia, rVia);
            dc.DrawEllipse(inkBrush, null, via, rVia / P(2), rVia / P(2));

            dc.DrawLine(Stroke(arm), basePoint, elbow);
            dc.DrawEllipse(holeBrush, Stroke(arm * 0.9), basePoint, rBase, rBase);
            dc.DrawEllipse(inkBrush, null, basePoint, rBase / P(2), rBase / P(2));
            dc.DrawEllipse(inkBrush, null, elbow, rElbow * Phi, rElbow * Phi);
            dc.DrawEllipse(holeBrush, null, elbow, rElbow * Phi / P(2), rElbow * Phi / P(2));
        }

        private static Geometry? _shape;

        /// <summary>
        /// [logo] The mark as one shape on the 100×100 field, its holes cut through: it sits bare on any background and
        /// takes any fill (the text colour in the app, so it reads in every theme). Built in the order <see cref="Draw"/> paints.
        /// </summary>
        public static Geometry Shape => _shape ??= BuildShape();

        private static Geometry BuildShape()
        {
            const double tol = 0.005;
            Geometry acc = Geometry.Empty;
            void Ink(Geometry g) => acc = Geometry.Combine(acc, g, GeometryCombineMode.Union, null, tol, ToleranceType.Absolute);
            void Cut(Geometry g) => acc = Geometry.Combine(acc, g, GeometryCombineMode.Exclude, null, tol, ToleranceType.Absolute);
            static Geometry Disc(Point p, double r) => new EllipseGeometry(p, r, r);
            static Geometry Stroke(Geometry g, double w) =>
                g.GetWidenedPathGeometry(new Pen(Brushes.Black, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, tol, ToleranceType.Absolute);

            const double c = 50, R = 42;
            double ring = R / P(5), arm = R / P(4), trace = R / P(5);
            double rBase = R / P(3), rElbow = R / P(4), rVia = R / P(5);
            var center = new Point(c, c);
            var basePoint = new Point(c - R / P(2), c + R / P(2));
            var elbow = new Point(c + R / P(3), c - R / P(3));
            double d = Math.Sqrt(0.5);
            var bend = new Point(elbow.X + R / P(3), elbow.Y);
            var end = new Point(bend.X + d * R / P(4), bend.Y + d * R / P(4));
            var via = new Point(end.X + d * rVia, end.Y + d * rVia);

            Ink(Stroke(Disc(center, R), ring));
            var t = new StreamGeometry();
            using (var g = t.Open())
            {
                g.BeginFigure(elbow, false, false);
                g.LineTo(bend, true, true);
                g.LineTo(end, true, true);
            }

            Ink(Stroke(t, trace));
            Cut(Disc(via, rVia));
            Ink(Stroke(Disc(via, rVia), trace / Phi));
            Ink(Disc(via, rVia / P(2)));
            Ink(Stroke(new LineGeometry(basePoint, elbow), arm));
            Cut(Disc(basePoint, rBase));
            Ink(Stroke(Disc(basePoint, rBase), arm * 0.9));
            Ink(Disc(basePoint, rBase / P(2)));
            Ink(Disc(elbow, rElbow * Phi));
            Cut(Disc(elbow, rElbow * Phi / P(2)));
            acc.Freeze();
            return acc;
        }

        /// <summary>[logo] The bare mark for a window or page: the shape in the theme's text colour, no tile behind it.</summary>
        public static System.Windows.Shapes.Path Mark(double size)
        {
            var path = new System.Windows.Shapes.Path { Data = Shape, Stretch = Stretch.Uniform, Width = size, Height = size, SnapsToDevicePixels = false };
            path.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "B.Text");
            return path;
        }

        /// <summary>Badge colour behind the icon's mark: flat near-black.</summary>
        public static readonly Color TileColor = Color.FromRgb(0x1C, 0x1C, 0x1F);

        /// <summary>
        /// The icon (window, taskbar, files, site): the light mark with the ring's own disc filled dark, so it reads on a
        /// light or dark taskbar. Round, the mark's outline; never a box.
        /// </summary>
        public static BitmapSource Render(int size)
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                const double outer = 42 + 42 / 11.09017 / 2;   // ring radius plus half its stroke (R/φ⁵ = R/11.09)
                double k = size / (2 * (outer + 0.5));
                dc.PushTransform(new TranslateTransform(size / 2.0, size / 2.0));
                dc.PushTransform(new ScaleTransform(k, k));
                dc.PushTransform(new TranslateTransform(-50, -50));
                var tile = new SolidColorBrush(TileColor);
                tile.Freeze();
                dc.DrawEllipse(tile, null, new Point(50, 50), outer, outer);
                var ink = new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF4));
                ink.Freeze();
                dc.DrawGeometry(ink, null, Shape);
                dc.Pop();
                dc.Pop();
                dc.Pop();
            }

            var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(visual);
            bmp.Freeze();
            return bmp;
        }

        public static byte[] EncodePng(BitmapSource bitmap)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            return ms.ToArray();
        }

        /// <summary>Writes a multi-resolution .ico (PNG-compressed frames).</summary>
        public static void WriteIco(string path, params int[] sizes)
        {
            if (sizes.Length == 0) sizes = new[] { 16, 24, 32, 48, 64, 128, 256 };
            var frames = new List<byte[]>();
            foreach (int size in sizes) frames.Add(EncodePng(Render(size)));

            using var fs = File.Create(path);
            using var w = new BinaryWriter(fs);
            w.Write((ushort)0);
            w.Write((ushort)1);
            w.Write((ushort)frames.Count);
            int offset = 6 + 16 * frames.Count;
            for (int i = 0; i < frames.Count; i++)
            {
                int s = sizes[i];
                w.Write((byte)(s >= 256 ? 0 : s));
                w.Write((byte)(s >= 256 ? 0 : s));
                w.Write((byte)0);
                w.Write((byte)0);
                w.Write((ushort)1);
                w.Write((ushort)32);
                w.Write(frames[i].Length);
                w.Write(offset);
                offset += frames[i].Length;
            }

            foreach (var frame in frames) w.Write(frame);
        }

        public static void Export(string directory)
        {
            Directory.CreateDirectory(directory);
            foreach (int size in new[] { 32, 64, 128, 256, 512, 1024 })
            {
                File.WriteAllBytes(Path.Combine(directory, $"robotwin-logo-{size}.png"), EncodePng(Render(size)));
            }

            WriteIco(Path.Combine(directory, "robotwin.ico"));

            // File-type icons, plus a preview sheet (256 / 48 / 32 / 16 px per type).
            var types = Shell.FileIcons.Extensions;
            foreach (var ext in types)
            {
                File.WriteAllBytes(Path.Combine(directory, $"filetype{ext}-256.png"), EncodePng(Shell.FileIcons.Render(ext, 256)));
            }

            // The sheet: each icon (dark and light sheet) on a dark and on a light background, 128 / 48 / 32 / 16 px.
            const int cell = 220, band = 210;
            var backs = new[] { Color.FromRgb(0x20, 0x20, 0x23), Color.FromRgb(0xF3, 0xF3, 0xF3) };
            var sheet = new DrawingVisual();
            using (var dc = sheet.RenderOpen())
            {
                for (int row = 0; row < 4; row++)
                {
                    bool darkSheet = row >= 2;
                    double y = row * band;
                    dc.DrawRectangle(new SolidColorBrush(backs[row % 2]), null, new Rect(0, y, cell * types.Length, band));
                    for (int i = 0; i < types.Length; i++)
                    {
                        double x = i * cell;
                        dc.DrawImage(Shell.FileIcons.Render(types[i], 128, darkSheet), new Rect(x + 46, y + 10, 128, 128));
                        dc.DrawImage(Shell.FileIcons.Render(types[i], 48, darkSheet), new Rect(x + 30, y + 150, 48, 48));
                        dc.DrawImage(Shell.FileIcons.Render(types[i], 32, darkSheet), new Rect(x + 100, y + 158, 32, 32));
                        dc.DrawImage(Shell.FileIcons.Render(types[i], 16, darkSheet), new Rect(x + 160, y + 166, 16, 16));
                    }
                }
            }

            var bmp = new RenderTargetBitmap(cell * types.Length, band * 4, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(sheet);
            File.WriteAllBytes(Path.Combine(directory, "filetypes-sheet.png"), EncodePng(bmp));
        }
    }
}
