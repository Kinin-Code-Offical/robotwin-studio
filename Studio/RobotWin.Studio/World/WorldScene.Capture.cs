using System;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [d15-8] The view as a picture of any size: drawn again at that size, not enlarged, by our own GPU renderer offscreen
    /// (its lights, shadows and materials), or by WPF at the matching resolution where Direct3D 11 cannot start; and the
    /// camera's place, to keep and to go back to.
    /// </summary>
    public sealed partial class WorldScene
    {
        /// <summary>The view drawn at <paramref name="width"/> × <paramref name="height"/> pixels through its camera; null before it is laid out.</summary>
        public BitmapSource? CaptureFrame(int width, int height)
        {
            if (_view.ActualWidth < 2 || _view.ActualHeight < 2 || width < 2 || height < 2) return null;
            var background = (Background as SolidColorBrush)?.Color ?? Colors.Black;
            if (Render.GpuSnapshot.Draw(_view, width, height, background) is { } gpu) return gpu;
            // WPF: the 3D drawn again at the picture's own resolution (the DPI scaled to it), over the view's background
            double sx = width / _view.ActualWidth, sy = height / _view.ActualHeight;
            var rtb = new RenderTargetBitmap(width, height, 96 * sx, 96 * sy, PixelFormats.Pbgra32);
            var back = new DrawingVisual();
            using (var dc = back.RenderOpen()) dc.DrawRectangle(new SolidColorBrush(background), null, new System.Windows.Rect(0, 0, _view.ActualWidth, _view.ActualHeight));
            rtb.Render(back);
            rtb.Render(_view);
            rtb.Freeze();
            return rtb;
        }

        /// <summary>The view's size in pixels on screen.</summary>
        public (int Width, int Height) ViewPixels
        {
            get
            {
                var dpi = VisualTreeHelper.GetDpi(_view);
                return ((int)Math.Round(_view.ActualWidth * dpi.DpiScaleX), (int)Math.Round(_view.ActualHeight * dpi.DpiScaleY));
            }
        }

        /// <summary>The camera's angle across (°).</summary>
        public double FieldOfView => _camera.FieldOfView;

        /// <summary>Where the camera looks from: the point it looks at (m), how far back, its turn and tilt (rad).</summary>
        public (Point3D Target, double Distance, double Yaw, double Pitch) Camera
        {
            get => (_target, _distance, _yaw, _pitch);
            set
            {
                (_target, _distance, _yaw, _pitch) = value;
                UpdateCamera();
            }
        }
    }
}
