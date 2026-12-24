using System;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RobotTwin.CoreSim.Firmware.Devices;

namespace RobotWin.Studio.Editor
{
    /// <summary>
    /// Pictures of live display modules (SSD1306 OLED, HD44780 character LCD) as
    /// bitmaps with visible dot structure, cached per device until its content changes.
    /// </summary>
    public static class DisplayRenderer
    {
        private sealed class Cache
        {
            public int Version = -1;
            public string Style = string.Empty;
            public WriteableBitmap? Bitmap;
        }

        private static readonly ConditionalWeakTable<object, Cache> Caches = new ConditionalWeakTable<object, Cache>();

        /// <summary>Bitmap pixels a dot takes, the last of them its gap to the next.</summary>
        private const int Dot = 3;

        /// <summary>An OLED's picture in its pixels' colour ("white", "blue", "yellow-blue").</summary>
        public static BitmapSource Oled(Ssd1306 oled, string color) => Of(oled, oled.Version, color);

        /// <summary>A character display's picture before its backlight ("blue", "green").</summary>
        public static BitmapSource Lcd(Pcf8574Lcd lcd, string backlight) => Of(lcd, lcd.Version, backlight);

        private static BitmapSource Of(object device, int version, string style)
        {
            var cache = Caches.GetOrCreateValue(device);
            if (cache.Bitmap != null && cache.Version == version && cache.Style == style) return cache.Bitmap;
            (cache.Bitmap, cache.Version, cache.Style) = (Draw(DisplayFrame.Of(device)!, style, cache.Bitmap), version, style);
            return cache.Bitmap;
        }

        /// <summary>Draws what a display shows, into <paramref name="old"/> when that is as large.</summary>
        public static WriteableBitmap Draw(DisplayFrame frame, string style, WriteableBitmap? old = null)
        {
            var (w, h) = frame.Kind == DisplayKind.Graphic ? (frame.Width * Dot, frame.Height * Dot)
                : ((frame.Width / DisplayFrame.CellWidth * (DisplayFrame.CellWidth + 1) + 1) * Dot, (frame.Height / DisplayFrame.CellHeight * (DisplayFrame.CellHeight + 1) + 1) * Dot);
            var bmp = old != null && old.PixelWidth == w && old.PixelHeight == h ? old : new WriteableBitmap(w, h, 96, 96, PixelFormats.Pbgra32, null);
            var pixels = new int[w * h];
            if (frame.Kind == DisplayKind.Graphic) DrawPanel(frame, style, pixels, w);
            else DrawCells(frame, style == "green", pixels, w);
            bmp.WritePixels(new Int32Rect(0, 0, w, h), pixels, w * 4, 0);
            return bmp;
        }

        /// <summary>Pixels that shine themselves, each with a dim edge.</summary>
        private static void DrawPanel(DisplayFrame frame, string color, int[] pixels, int w)
        {
            double contrast = 0.55 + 0.45 * frame.Light;
            int off = Opaque(0x050506);
            for (int y = 0; y < frame.Height; y++)
            {
                uint colour = Scale(color switch
                {
                    "blue" => 0x5AB8FF,
                    "yellow-blue" => y < 16 ? 0xFFD23Cu : 0x5AB8FFu,
                    _ => 0xEEF4FF
                }, contrast);
                int lit = Opaque(colour), edge = Opaque(Scale(colour, 0.45));
                for (int x = 0; x < frame.Width; x++)
                {
                    bool on = frame[x, y];
                    for (int dy = 0; dy < Dot; dy++)
                        for (int dx = 0; dx < Dot; dx++)
                            pixels[(y * Dot + dy) * w + x * Dot + dx] = !on ? off : dx == Dot - 1 || dy == Dot - 1 ? edge : lit;
                }
            }
        }

        /// <summary>Character cells a dot apart on the backlight's ground.</summary>
        private static void DrawCells(DisplayFrame frame, bool green, int[] pixels, int w)
        {
            bool light = frame.Light > 0;
            int ground = Opaque(green ? (light ? 0x9CC43Au : 0x4A5A22u) : (light ? 0x2F63E0u : 0x12204Au));
            int clear = Opaque(green ? (light ? 0x92B935u : 0x45531Fu) : (light ? 0x3A6EEAu : 0x172756u));
            int dark = Opaque(green ? 0x1C2710u : (light ? 0xEAF2FFu : 0x6A7BA8u));
            Array.Fill(pixels, ground);
            for (int y = 0; y < frame.Height; y++)
            {
                for (int x = 0; x < frame.Width; x++)
                {
                    int px = (1 + x + x / DisplayFrame.CellWidth) * Dot, py = (1 + y + y / DisplayFrame.CellHeight) * Dot, colour = frame[x, y] ? dark : clear;
                    for (int dy = 0; dy < Dot - 1; dy++)
                        for (int dx = 0; dx < Dot - 1; dx++) pixels[(py + dy) * w + px + dx] = colour;
                }
            }
        }

        private static int Opaque(uint rgb) => unchecked((int)(0xFF000000 | rgb));

        private static uint Scale(uint rgb, double k)
        {
            uint r = (uint)Math.Min(255, ((rgb >> 16) & 0xFF) * k);
            uint g = (uint)Math.Min(255, ((rgb >> 8) & 0xFF) * k);
            uint b = (uint)Math.Min(255, (rgb & 0xFF) * k);
            return (r << 16) | (g << 8) | b;
        }

        /// <summary>Draws a bitmap into a rect without smoothing (crisp dots at any zoom).</summary>
        public static void DrawCrisp(DrawingContext dc, BitmapSource bitmap, Rect rect)
        {
            var group = new DrawingGroup();
            RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.NearestNeighbor);
            group.Children.Add(new ImageDrawing(bitmap, rect));
            dc.DrawDrawing(group);
        }
    }
}
