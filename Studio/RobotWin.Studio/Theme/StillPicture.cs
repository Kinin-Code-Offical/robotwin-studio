using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RobotWin.Studio.Theme
{
    /// <summary>
    /// [skop-hiz] The part of a drawing that is the same from one frame to the next (a grid, an instrument's screen). Drawn once more with
    /// every frame, a sheet's grid of dots was a third of what a running circuit's picture cost: WPF cuts every shape into triangles again
    /// each time. Asked for a second time it is kept as a picture, at the screen's own pixels, and laid down whole.
    /// </summary>
    internal sealed class StillPicture
    {
        /// <summary>How far past the edges the picture goes (DIPs), so that a view dragged along carries it.</summary>
        private readonly double _margin;

        private object? _key;
        private ImageSource? _picture;
        private Point _origin;
        private Rect _covers;

        public StillPicture(double margin = 0) => _margin = margin;

        /// <summary>
        /// Draws it over <paramref name="size"/>: <paramref name="draw"/> gives it over any rectangle of the view. <paramref name="key"/> is all
        /// it depends on but where the view lies, <paramref name="origin"/>.
        /// </summary>
        public void Draw(DrawingContext dc, Size size, double dpi, object key, Point origin, Action<DrawingContext, Rect> draw)
        {
            var view = new Rect(size);
            if (size.Width < 1 || size.Height < 1) return;
            if (!key.Equals(_key))
            {
                (_key, _picture) = (key, null);   // it may be changing with every frame (a zoom): drawn as it is
                draw(dc, view);
                return;
            }

            var moved = origin - _origin;
            var at = Rect.Offset(_covers, moved);
            if (_picture == null || !at.Contains(view) || !Whole(moved.X * dpi) || !Whole(moved.Y * dpi))
            {
                double m = Math.Ceiling(_margin * dpi) / dpi;
                int w = (int)Math.Ceiling((size.Width + 2 * m) * dpi), h = (int)Math.Ceiling((size.Height + 2 * m) * dpi);
                at = new Rect(-m, -m, w / dpi, h / dpi);
                var visual = new DrawingVisual();
                using (var context = visual.RenderOpen())
                {
                    context.PushTransform(new TranslateTransform(m, m));
                    draw(context, at);
                    context.Pop();
                }

                var bitmap = new RenderTargetBitmap(w, h, 96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
                bitmap.Render(visual);
                bitmap.Freeze();
                (_picture, _origin, _covers) = (bitmap, origin, at);
            }

            dc.DrawImage(_picture, at);
        }

        private static bool Whole(double pixels) => Math.Abs(pixels - Math.Round(pixels)) < 0.02;
    }

    /// <summary>
    /// [skop-hiz] When a view that follows a running simulation is drawn again. The simulation tells of itself with every frame of the
    /// screen, 165 times a second on a fast one, and a sheet and its scope were drawn that often: more than the computer could, and more
    /// than an eye can follow.
    /// </summary>
    internal sealed class LivePace
    {
        /// <summary>The least time between two drawings (s): every frame of a 60 or 75 Hz screen, every second or third of a faster one.</summary>
        private const double Least = 0.013;

        private long _last;

        public bool Due(bool running)
        {
            long now = Stopwatch.GetTimestamp();
            if (running && now - _last < Least * Stopwatch.Frequency) return false;
            _last = now;
            return true;
        }
    }
}
