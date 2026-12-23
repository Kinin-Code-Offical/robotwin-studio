using System;
using System.Windows;

namespace RobotWin.Studio.Shell
{
    /// <summary>[pencere-boyutu] Where a window beside the main one was left, in device-independent units.</summary>
    public sealed class WindowPlaceSetting
    {
        public double Left { get; set; }
        public double Top { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public bool Maximized { get; set; }
    }

    /// <summary>
    /// [pencere-boyutu] The windows opened beside the main one: none larger than its screen (at 150 % a full-HD screen has
    /// about 680 units of height, and an experiment's Run stood under its edge), and each opened again where it was left and
    /// as large as it was left. A window calls <see cref="Keep"/> once its size and least size are set.
    /// </summary>
    internal static class WindowPlace
    {
        /// <summary>Free space left round the window on a screen smaller than it (its two sides together).</summary>
        private const double Room = 24;

        /// <summary>Fits the window to its screen and keeps its place under <paramref name="id"/>.</summary>
        public static void Keep(this Window w, string id)
        {
            FitToScreen(w);
            if (Unattended.Active) return;   // pictures and checks see every window as it is designed, and leave no trace
            if (AppSettings.Current.WindowPlaces.TryGetValue(id, out var kept))
            {
                var place = Fit(kept, new Size(w.MinWidth, w.MinHeight), WindowBehavior.WorkAreaNear(Near(w)));
                w.Width = place.Width;
                w.Height = place.Height;
                if (WindowBehavior.IsOnScreen(place.Left, place.Top, place.Width))
                {
                    w.WindowStartupLocation = WindowStartupLocation.Manual;
                    w.Left = place.Left;
                    w.Top = place.Top;
                }

                if (place.Maximized && w.WindowStyle != WindowStyle.None) w.WindowState = WindowState.Maximized;
            }

            w.Closing += (_, _) => Remember(w, id);
        }

        /// <summary>A window no larger than its screen, its least size too (a window whose content sets its size: its largest).</summary>
        public static void FitToScreen(this Window w)
        {
            var area = WindowBehavior.WorkAreaNear(Near(w));
            double wide = Math.Max(320, area.Width - Room), high = Math.Max(240, area.Height - Room);
            w.MinWidth = Math.Min(w.MinWidth, wide);
            w.MinHeight = Math.Min(w.MinHeight, high);
            if (w.SizeToContent is SizeToContent.Manual or SizeToContent.Height && w.Width > wide) w.Width = wide;
            if (w.SizeToContent is SizeToContent.Manual or SizeToContent.Width && w.Height > high) w.Height = high;
            if (w.SizeToContent != SizeToContent.Manual)
            {
                w.MaxWidth = Math.Min(w.MaxWidth, wide);
                w.MaxHeight = Math.Min(w.MaxHeight, high);
            }
        }

        /// <summary>A kept place made to fit: at least the window's least size, at most the screen's room.</summary>
        internal static WindowPlaceSetting Fit(WindowPlaceSetting kept, Size least, Size area)
        {
            double Side(double v, double min, double most) => Math.Max(Math.Max(120, Math.Min(min, most)), Math.Min(double.IsFinite(v) ? v : most, most));
            return new WindowPlaceSetting
            {
                Left = kept.Left, Top = kept.Top, Maximized = kept.Maximized,
                Width = Side(kept.Width, least.Width, area.Width), Height = Side(kept.Height, least.Height, area.Height),
            };
        }

        private static Window? Near(Window w) => w.Owner ?? Application.Current?.MainWindow;

        private static void Remember(Window w, string id)
        {
            if (!w.IsLoaded) return;   // made and never shown
            var at = w.WindowState == WindowState.Normal ? new Rect(w.Left, w.Top, w.ActualWidth, w.ActualHeight) : w.RestoreBounds;
            if (at.IsEmpty || !double.IsFinite(at.Left + at.Top) || at.Width < 1 || at.Height < 1) return;
            AppSettings.Current.WindowPlaces[id] = new WindowPlaceSetting
            {
                Left = Math.Round(at.Left), Top = Math.Round(at.Top), Width = Math.Round(at.Width), Height = Math.Round(at.Height),
                Maximized = w.WindowState == WindowState.Maximized,
            };
            AppSettings.Current.Save();
        }
    }
}
