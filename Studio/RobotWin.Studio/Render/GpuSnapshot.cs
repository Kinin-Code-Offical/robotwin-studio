using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace RobotWin.Studio.Render
{
    /// <summary>
    /// [render] A 3D view that is not on screen (a model gallery's tile, a picture for the documents) drawn by our own GPU
    /// renderer, offscreen, as the world and part views draw: its lights, shadows and materials, in a fraction of the time
    /// WPF's software bitmap takes. One renderer serves every picture; WPF draws only when Direct3D 11 cannot start.
    /// </summary>
    internal static class GpuSnapshot
    {
        private static GpuRenderer? _gpu;
        private static bool _tried;
        private static readonly object Gate = new object();

        /// <summary>The view through its perspective camera at <paramref name="width"/> × <paramref name="height"/>, or null (no GPU, another camera).</summary>
        public static BitmapSource? Draw(Viewport3D view, int width, int height, Color background)
        {
            if (view.Camera is not PerspectiveCamera cam || width <= 0 || height <= 0) return null;
            lock (Gate)
            {
                if (!_tried)
                {
                    _tried = true;
                    _gpu = GpuRenderer.CreateOffscreen(out _);
                }

                if (_gpu == null) return null;
                try
                {
                    return DrawWith(_gpu, view, width, height, background);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    _gpu = null;   // a lost device or a driver failure: WPF from here on
                    return null;
                }
            }
        }

        /// <summary>
        /// [ilk-acilis-kontrol] The graphics card our renderer draws on (the pictures' offscreen one, started here when no
        /// picture has been drawn yet), or null when Direct3D 11 does not start and WPF draws.
        /// </summary>
        internal static string? Card
        {
            get
            {
                lock (Gate)
                {
                    if (!_tried)
                    {
                        _tried = true;
                        _gpu = GpuRenderer.CreateOffscreen(out _);
                    }

                    return _gpu?.CardName is { Length: > 0 } name ? name : _gpu != null ? "WARP" : null;
                }
            }
        }

        /// <summary>[d15-1] The view drawn by a given renderer (the compatibility run's cards); throws when the card fails.</summary>
        internal static BitmapSource? DrawWith(GpuRenderer gpu, Viewport3D view, int width, int height, Color background)
        {
            if (view.Camera is not PerspectiveCamera cam || width <= 0 || height <= 0) return null;
            using var target = gpu.CreateTarget();
            target.Resize(width, height);
            var mirror = new SceneMirror();
            mirror.Read(view, cam.Position);
            gpu.Render(target, mirror, new GpuRenderer.Camera(cam.Position - mirror.Origin, cam.LookDirection, cam.UpDirection, cam.FieldOfView, cam.NearPlaneDistance, cam.FarPlaneDistance), background);
            var pixels = gpu.ReadPixels(target);
            for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;   // opaque: the background is drawn, not left clear
            var bmp = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
            bmp.Freeze();
            return bmp;
        }

        /// <summary>The view as a picture drawn on the GPU, or the view itself (WPF draws it) when that cannot be.</summary>
        public static UIElement Picture(Viewport3D view, int width, int height, Color background) =>
            Draw(view, width, height, background) is { } bmp ? new Image { Source = bmp, Width = width, Height = height, Stretch = Stretch.None } : view;
    }
}
