using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using RobotTwin.CoreSim.Formats;
using RobotWin.Studio.Branding;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// Registers the RobotWin file types for the current Windows user (HKCU, no
    /// administrator rights): Explorer then shows their icons and opens them with
    /// this application on double-click. Only runs when the user asks for it.
    /// </summary>
    public static class FileAssociations
    {
        private const string Classes = @"Software\Classes\";

        public static string IconFolder { get; } =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RobotWinStudio", "Icons");

        private static string ExePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "RobotWinStudio.exe");

        /// <summary>True when every type points at this executable.</summary>
        public static bool IsRegistered()
        {
            foreach (var t in RobotWinFormats.All)
            {
                using var key = Registry.CurrentUser.OpenSubKey(Classes + t.ProgId + @"\shell\open\command");
                var cmd = key?.GetValue(null) as string;
                if (cmd == null || cmd.IndexOf(ExePath, StringComparison.OrdinalIgnoreCase) < 0) return false;
            }

            return true;
        }

        public static void Register()
        {
            Directory.CreateDirectory(IconFolder);
            foreach (var t in RobotWinFormats.All)
            {
                string icon = Path.Combine(IconFolder, t.ProgId + ".ico");
                FileIcons.WriteIco(icon, t.Extension);
                using (var ext = Registry.CurrentUser.CreateSubKey(Classes + t.Extension))
                {
                    ext.SetValue(null, t.ProgId);
                    ext.SetValue("Content Type", "application/x-" + t.Format.Replace('.', '-'));
                    using var open = ext.CreateSubKey("OpenWithProgids");
                    open.SetValue(t.ProgId, Array.Empty<byte>(), RegistryValueKind.None);
                }

                using (var prog = Registry.CurrentUser.CreateSubKey(Classes + t.ProgId))
                {
                    prog.SetValue(null, t.Description);
                    prog.SetValue("FriendlyTypeName", t.Description);
                    using (var di = prog.CreateSubKey("DefaultIcon")) di.SetValue(null, "\"" + icon + "\"");
                    using (var cmd = prog.CreateSubKey(@"shell\open\command")) cmd.SetValue(null, $"\"{ExePath}\" \"%1\"");
                    using (var verb = prog.CreateSubKey(@"shell\open")) verb.SetValue(null, "RobotWin Studio ile aç");
                }
            }

            Notify();
        }

        public static void Unregister()
        {
            foreach (var t in RobotWinFormats.All)
            {
                using (var ext = Registry.CurrentUser.OpenSubKey(Classes + t.Extension, true))
                {
                    if (ext != null && string.Equals(ext.GetValue(null) as string, t.ProgId, StringComparison.Ordinal))
                    {
                        Registry.CurrentUser.DeleteSubKeyTree(Classes + t.Extension, false);
                    }
                }

                Registry.CurrentUser.DeleteSubKeyTree(Classes + t.ProgId, false);
            }

            Notify();
        }

        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(int eventId, int flags, IntPtr item1, IntPtr item2);

        private static void Notify() => SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); // SHCNE_ASSOCCHANGED
    }

    /// <summary>
    /// [fileicons] Document icons for the RobotWin file types: a sheet with the type's symbol, in a single ink. No words: the
    /// symbol alone tells the type, in any language. The symbols are Lucide icons (ISC licence, THIRD_PARTY_NOTICES.md).
    /// </summary>
    public static class FileIcons
    {
        /// <summary>The type's symbol: a Lucide icon on its 24 grid, drawn with 2-unit round strokes.</summary>
        private static string Glyph(string extension) => extension.ToLowerInvariant() switch
        {
            RobotWinFormats.ProjectExtension => "M 6 14 l 1.5 -2.9 A 2 2 0 0 1 9.24 10 H 20 a 2 2 0 0 1 1.94 2.5 l -1.54 6 a 2 2 0 0 1 -1.95 1.5 H 4 a 2 2 0 0 1 -2 -2 V 5 a 2 2 0 0 1 2 -2 h 3.9 a 2 2 0 0 1 1.69 .9 l .81 1.2 a 2 2 0 0 0 1.67 .9 H 18 a 2 2 0 0 1 2 2 v 2",
            RobotWinFormats.WorldExtension => "M 21.54 15 H 17 a 2 2 0 0 0 -2 2 v 4.54 M 7 3.34 V 5 a 3 3 0 0 0 3 3 a 2 2 0 0 1 2 2 c 0 1.1 .9 2 2 2 a 2 2 0 0 0 2 -2 c 0 -1.1 .9 -2 2 -2 h 3.17 M 11 21.95 V 18 a 2 2 0 0 0 -2 -2 a 2 2 0 0 1 -2 -2 v -1 a 2 2 0 0 0 -2 -2 H 2.05 M 2 12 A 10 10 0 1 0 22 12 A 10 10 0 1 0 2 12 Z",
            RobotWinFormats.PartExtension => "M 6 4 H 18 A 2 2 0 0 1 20 6 V 18 A 2 2 0 0 1 18 20 H 6 A 2 2 0 0 1 4 18 V 6 A 2 2 0 0 1 6 4 Z M 10 9 H 14 A 1 1 0 0 1 15 10 V 14 A 1 1 0 0 1 14 15 H 10 A 1 1 0 0 1 9 14 V 10 A 1 1 0 0 1 10 9 Z M 15 2 v 2 M 15 20 v 2 M 2 15 h 2 M 2 9 h 2 M 20 15 h 2 M 20 9 h 2 M 9 2 v 2 M 9 20 v 2",
            RobotWinFormats.LibraryExtension => "M 4 3 H 10 A 1 1 0 0 1 11 4 V 20 A 1 1 0 0 1 10 21 H 4 A 1 1 0 0 1 3 20 V 4 A 1 1 0 0 1 4 3 Z M 7 3 v 18 M 20.4 18.9 c .2 .5 -.1 1.1 -.6 1.3 l -1.9 .7 c -.5 .2 -1.1 -.1 -1.3 -.6 L 11.1 5.1 c -.2 -.5 .1 -1.1 .6 -1.3 l 1.9 -.7 c .5 -.2 1.1 .1 1.3 .6 Z",
            RobotWinFormats.RecordingExtension => "M 22 12 h -2.48 a 2 2 0 0 0 -1.93 1.46 l -2.35 8.36 a .25 .25 0 0 1 -.48 0 L 9.24 2.18 a .25 .25 0 0 0 -.48 0 l -2.35 8.36 A 2 2 0 0 1 4.49 12 H 2",
            ".rwfp" => "M 5 3 H 19 A 2 2 0 0 1 21 5 V 19 A 2 2 0 0 1 19 21 H 5 A 2 2 0 0 1 3 19 V 5 A 2 2 0 0 1 5 3 Z M 11 9 h 4 a 2 2 0 0 0 2 -2 V 3 M 7 9 A 2 2 0 1 0 11 9 A 2 2 0 1 0 7 9 Z M 7 21 v -4 a 2 2 0 0 1 2 -2 h 4 M 13 15 A 2 2 0 1 0 17 15 A 2 2 0 1 0 13 15 Z",
            ".rwmodel" => "M 21 8 a 2 2 0 0 0 -1 -1.73 l -7 -4 a 2 2 0 0 0 -2 0 l -7 4 A 2 2 0 0 0 3 8 v 8 a 2 2 0 0 0 1 1.73 l 7 4 a 2 2 0 0 0 2 0 l 7 -4 A 2 2 0 0 0 21 16 Z M 3.3 7 l 8.7 5 8.7 -5 M 12 22 V 12",
            _ => "M 6 4 H 14 L 18 8 V 20 H 6 Z"
        };

        /// <summary>Every icon this app draws (registered types plus editor-only ones).</summary>
        public static readonly string[] Extensions =
        {
            RobotWinFormats.ProjectExtension, RobotWinFormats.WorldExtension, RobotWinFormats.PartExtension,
            RobotWinFormats.LibraryExtension, RobotWinFormats.RecordingExtension, ".rwfp", ".rwmodel"
        };

        /// <summary>
        /// Document icon: a sheet with softened corners and a folded corner, its edge mid-grey so it reads on a light or a dark
        /// background, and the type's symbol centred in the lower part: a light sheet with dark ink, or (<paramref name="dark"/>) the reverse.
        /// Small sizes fill the cell and thicken the strokes.
        /// </summary>
        public static BitmapSource Render(string extension, int size, bool dark = false)
        {
            bool small = size <= 32, light = !dark;
            var paperColor = light ? Color.FromRgb(0xF4, 0xF4, 0xF6) : Logo.TileColor;
            var foldColor = light ? Color.FromRgb(0xD6, 0xD6, 0xDC) : Color.FromRgb(0x3A, 0x3A, 0x40);
            var edgeColor = light ? Color.FromRgb(0x8A, 0x8A, 0x92) : Color.FromRgb(0x5A, 0x5A, 0x62);
            var inkColor = light ? Logo.TileColor : Logo.Ink;
            var dv = new DrawingVisual();
            using (var g = dv.RenderOpen())
            {
                double s = size / 64.0;
                g.PushTransform(new ScaleTransform(s, s));
                double h = small ? 62 : 58, w = small ? 54 : 46, x0 = 32 - w / 2, y0 = 32 - h / 2, fold = small ? 14 : 13, r = small ? 4 : 3.5;
                var sheet = new StreamGeometry();
                using (var c = sheet.Open())
                {
                    var corner = new Size(r, r);
                    c.BeginFigure(new Point(x0 + r, y0), true, true);
                    c.LineTo(new Point(x0 + w - fold, y0), true, true);
                    c.LineTo(new Point(x0 + w, y0 + fold), true, true);
                    c.LineTo(new Point(x0 + w, y0 + h - r), true, true);
                    c.ArcTo(new Point(x0 + w - r, y0 + h), corner, 0, false, SweepDirection.Clockwise, true, true);
                    c.LineTo(new Point(x0 + r, y0 + h), true, true);
                    c.ArcTo(new Point(x0, y0 + h - r), corner, 0, false, SweepDirection.Clockwise, true, true);
                    c.LineTo(new Point(x0, y0 + r), true, true);
                    c.ArcTo(new Point(x0 + r, y0), corner, 0, false, SweepDirection.Clockwise, true, true);
                }

                sheet.Freeze();
                var edge = new Pen(new SolidColorBrush(edgeColor), small ? 2.4 : 1.6) { LineJoin = PenLineJoin.Round };
                g.DrawGeometry(new SolidColorBrush(paperColor), edge, sheet);
                var dog = new StreamGeometry();
                using (var c = dog.Open())
                {
                    c.BeginFigure(new Point(x0 + w - fold, y0), true, true);
                    c.LineTo(new Point(x0 + w - fold, y0 + fold - r), true, true);
                    c.ArcTo(new Point(x0 + w - fold + r, y0 + fold), new Size(r, r), 0, false, SweepDirection.Counterclockwise, true, true);
                    c.LineTo(new Point(x0 + w, y0 + fold), true, true);
                }

                dog.Freeze();
                g.DrawGeometry(new SolidColorBrush(foldColor), edge, dog);

                double gs = small ? 40 : 28, gy = y0 + h / 2 + (small ? 3 : 5);
                var geo = Geometry.Parse(Glyph(extension)).Clone();
                geo.Transform = new MatrixTransform(gs / 24, 0, 0, gs / 24, 32 - gs / 2, gy - gs / 2);
                var ink = new Pen(new SolidColorBrush(inkColor), small ? 4.6 : 2.6)
                {
                    StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round
                };
                g.DrawGeometry(null, ink, geo);
                g.Pop();
            }

            var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(dv);
            bmp.Freeze();
            return bmp;
        }

        /// <summary>Multi-size .ico (PNG-compressed entries, Vista+ format).</summary>
        public static void WriteIco(string path, string extension)
        {
            int[] sizes = { 16, 24, 32, 48, 64, 128, 256 };
            var images = new byte[sizes.Length][];
            for (int i = 0; i < sizes.Length; i++) images[i] = Logo.EncodePng(Render(extension, sizes[i]));
            using var fs = File.Create(path);
            using var w = new BinaryWriter(fs);
            w.Write((short)0);
            w.Write((short)1);
            w.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                w.Write((byte)0);
                w.Write((byte)0);
                w.Write((short)1);
                w.Write((short)32);
                w.Write(images[i].Length);
                w.Write(offset);
                offset += images[i].Length;
            }

            foreach (var img in images) w.Write(img);
        }
    }
}
