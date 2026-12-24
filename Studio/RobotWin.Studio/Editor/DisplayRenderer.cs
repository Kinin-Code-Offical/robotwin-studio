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
            var (w, h) = DisplayPicture.SizeOf(frame);
            var bmp = old != null && old.PixelWidth == w && old.PixelHeight == h ? old : new WriteableBitmap(w, h, 96, 96, PixelFormats.Pbgra32, null);
            bmp.WritePixels(new Int32Rect(0, 0, w, h), DisplayPicture.Draw(frame, style), w * 4, 0);
            return bmp;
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
