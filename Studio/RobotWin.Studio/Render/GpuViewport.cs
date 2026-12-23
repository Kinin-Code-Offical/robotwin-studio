using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace RobotWin.Studio.Render
{
    /// <summary>
    /// [render] Shows a WPF 3D view drawn by our GPU renderer. It reads the view's models and camera each frame
    /// (<see cref="Draw"/>), draws them on the GPU and shows the picture through a D3DImage; the WPF view stays where it
    /// is, unseen, so picking, dragging and every scene builder work on it as before. [perf] Two surfaces, each with its own
    /// D3DImage: a frame is drawn into one while the other, finished a frame ago, is shown, so the interface does not wait
    /// for the GPU (WPF composes the surface from another device and may only be given a complete one); each image keeps
    /// its surface, and the two pictures lie one over the other: only which one is opaque changes (changing an Image's
    /// source made WPF lay the page out again every frame). The picture is one frame behind.
    /// </summary>
    internal sealed class GpuViewport : Grid
    {
        private readonly D3DImage[] _images = { new D3DImage(), new D3DImage() };
        private readonly Image[] _pictures = new Image[2];
        private int _shownPicture;
        private readonly IntPtr[] _imageSurface = new IntPtr[2];
        private readonly SceneMirror _mirror = new SceneMirror();
        private readonly Viewport3D _source;
        private readonly GpuRenderer.Target?[] _targets = new GpuRenderer.Target?[2];
        private int _drawInto;
        private int _waiting = -1;
        private GpuRenderer? _renderer;
        private bool _setBuffer = true;
        private int _lastFrame;
        private bool _lastFrameValid;

        /// <summary>[per-render] The frame the render thread is drawing for this view (null: none); the mirror is its until done.</summary>
        private GpuRenderer.FrameJob? _job;

        /// <summary>[perf] Frames left as they were because nothing in them changed (for the performance overlay).</summary>
        public long SkippedFrames { get; private set; }

        public GpuViewport(Viewport3D source)
        {
            _source = source;
            IsHitTestVisible = false;
            for (int i = 0; i < 2; i++)
            {
                _pictures[i] = new Image { Source = _images[i], Stretch = Stretch.Fill, IsHitTestVisible = false, SnapsToDevicePixels = true, Opacity = i == 0 ? 1 : 0 };
                RenderOptions.SetBitmapScalingMode(_pictures[i], BitmapScalingMode.NearestNeighbor);
                Children.Add(_pictures[i]);
            }

            // After the screen was locked or the display changed, the surface must be handed over again.
            foreach (var image in _images) image.IsFrontBufferAvailableChanged += (_, _) => _setBuffer = true;
        }

        /// <summary>The colour behind everything.</summary>
        public Color Clear { get; set; } = Colors.Transparent;

        /// <summary>How far ahead the view's camera looks (its orbit distance), when the view knows; the sun's shadow is sharpest there.</summary>
        public Func<double>? FocusDistance { get; set; }

        /// <summary>Things drawn last frame (for the performance overlay).</summary>
        public int LastItems { get; private set; }

        /// <summary>Raised once when the GPU stopped working (the device was lost for good): the view should go back to WPF.</summary>
        public event Action<string>? Failed;

        /// <summary>How many of the screen's pixels a unit of this view takes, across and down.</summary>
        private (double X, double Y) PixelsPerUnit()
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            var m = PresentationSource.FromVisual(this)?.RootVisual is Visual root && !ReferenceEquals(root, this) && TransformToAncestor(root) is MatrixTransform t ? t.Matrix : Matrix.Identity;
            return (dpi.DpiScaleX * Math.Sqrt(m.M11 * m.M11 + m.M12 * m.M12), dpi.DpiScaleY * Math.Sqrt(m.M21 * m.M21 + m.M22 * m.M22));
        }

        /// <summary>Draws the view now; false when it could not (hidden, no size, no GPU).</summary>
        public bool Draw()
        {
            if (!IsVisible || !_images[0].IsFrontBufferAvailable || !_images[1].IsFrontBufferAvailable) return false;
            if (_source.Camera is not ProjectionCamera camera || camera is not (PerspectiveCamera or OrthographicCamera)) return false;
            if (!_source.IsVisible) return false;
            // The size of the view it stands in for (an Image takes its size from its picture, which has none at first), in the
            // screen's own pixels: [uiscale] the interface's scale is on it besides the monitor's. Drawn at another size, the
            // picture was stretched a pixel at a time and every edge came out in steps.
            var (sx, sy) = PixelsPerUnit();
            int w = (int)Math.Round(_source.ActualWidth * sx), h = (int)Math.Round(_source.ActualHeight * sy);
            if (w < 2 || h < 2) return false;
            var window = Window.GetWindow(this);
            if (window == null) return false;
            var renderer = GpuRenderer.Get(new WindowInteropHelper(window).EnsureHandle());
            if (renderer == null)
            {
                Failed?.Invoke(GpuRenderer.Failure ?? "GPU");
                return false;
            }

            if (!ReferenceEquals(renderer, _renderer))
            {
                foreach (var t in _targets) t?.Dispose();
                Array.Clear(_targets, 0, 2);
                _waiting = -1;
                _renderer = renderer;
            }

            if (_job != null)
            {
                // [per-render] the render thread is still on the last frame: the one before stays on screen, nothing is read
                if (!_job.Done) return true;
                var job = _job;
                _job = null;
                renderer.Finish(job);
                if (job.Error != null)
                {
                    // the render thread failed: the views draw on the UI thread from now on, as before (a failure there
                    // goes back to WPF's own drawing)
                    GpuRenderer.RenderThreadAllowed = false;
                    _lastFrameValid = false;
                    foreach (var t in _targets) t?.Dispose();
                    Array.Clear(_targets, 0, 2);
                    _waiting = -1;
                    return false;
                }

                _waiting = job.Slot;   // finished: it goes on screen below
            }

            var target = _targets[_drawInto] ??= renderer.CreateTarget();
            using (Shell.Perf.Measure("3B sahne okuma")) _mirror.Read(_source, camera.Transform is { } eyeTurn && !eyeTurn.Value.IsIdentity ? eyeTurn.Value.Transform(camera.Position) : camera.Position);
            LastItems = _mirror.Items.Count;
            // [perf] Nothing in the picture changed (the same things where they were, the same camera, lights, size and
            // meshes): the frame on screen stays. The GPU does nothing, the UI thread does not wait for it, and WPF has
            // nothing to compose; a still world costs next to nothing.
            int frame = Signature(renderer, camera, w, h);
            if (_lastFrameValid && frame == _lastFrame && !_setBuffer)
            {
                SkippedFrames++;
                if (_waiting >= 0) Present(renderer);   // the last drawn frame still goes on screen
                return true;
            }
            using var timing = Shell.Perf.Measure("GPU çizim");
            try
            {
                // the frame drawn last time is finished by now (waited for only if the GPU is behind): it goes on screen
                if (_waiting >= 0) Present(renderer);
                target.Resize(w, h);
                var cam = Camera(camera, _mirror.Origin);
                if (FocusDistance?.Invoke() is double focus && focus > 0) cam = cam with { Focus = (float)focus };
                if (renderer.Threaded)
                {
                    // [per-render] recorded and finished on the render thread; shown at the next frame once done
                    _job = renderer.Queue(target, _mirror, cam, Clear, _drawInto);
                }
                else
                {
                    renderer.Render(target, _mirror, cam, Clear, wait: false);
                    _waiting = _drawInto;
                }

                _drawInto = 1 - _drawInto;   // the next frame goes into the other surface while this one is shown
                _lastFrame = frame;
                _lastFrameValid = true;
                return true;
            }
            catch (Exception ex) when (ex is SharpGen.Runtime.SharpGenException || ex is COMException || ex is InvalidOperationException)
            {
                _lastFrameValid = false;
                foreach (var t in _targets) t?.Dispose();
                Array.Clear(_targets, 0, 2);
                _waiting = -1;
                Failed?.Invoke(Shell.Lang.Of(ex));
                return false;
            }
        }

        /// <summary>[perf] Puts the waiting frame on screen once the GPU has finished it: its image takes the new picture and is shown.</summary>
        private void Present(GpuRenderer renderer)
        {
            int slot = _waiting;
            _waiting = -1;
            var frame = _targets[slot]!;
            var image = _images[slot];
            if (!renderer.Threaded) renderer.WaitFinished();   // [per-render] a threaded frame was waited for on its thread
            image.Lock();
            try
            {
                if (frame.Surface != _imageSurface[slot] || _setBuffer)
                {
                    // Software fallback on: a remote desktop or a picture of the window (RenderTargetBitmap) still shows it.
                    image.SetBackBuffer(D3DResourceType.IDirect3DSurface9, frame.Surface, true);
                    _imageSurface[slot] = frame.Surface;
                    if (_setBuffer) _imageSurface[1 - slot] = IntPtr.Zero;   // the other image takes its surface again too
                    _setBuffer = false;
                }

                image.AddDirtyRect(new Int32Rect(0, 0, frame.Width, frame.Height));
            }
            finally
            {
                image.Unlock();
            }

            if (_shownPicture != slot)
            {
                _pictures[slot].Opacity = 1;
                _pictures[1 - slot].Opacity = 0;
                _shownPicture = slot;
            }
        }

        /// <summary>
        /// [perf] Everything the frame is drawn from, as one number: the size, the background, the camera and the focus, the
        /// quality profile, every item's mesh, place, side and material (its pictures by reference), the lights, and how
        /// many of the renderer's meshes and pictures have changed so far (WPF tells it).
        /// </summary>
        private int Signature(GpuRenderer renderer, ProjectionCamera camera, int w, int h)
        {
            var hc = new HashCode();
            hc.Add(w);
            hc.Add(h);
            hc.Add(Clear);
            hc.Add(renderer.Changes);
            hc.Add(GpuRenderer.QualityVersion);
            hc.Add(RuntimeHelpers.GetHashCode(renderer));
            hc.Add(camera.Position);
            hc.Add(camera.LookDirection);
            hc.Add(camera.UpDirection);
            hc.Add(camera.NearPlaneDistance);
            hc.Add(camera.FarPlaneDistance);
            hc.Add(camera is PerspectiveCamera p ? p.FieldOfView : ((OrthographicCamera)camera).Width);
            hc.Add(camera.Transform?.Value ?? Matrix3D.Identity);
            hc.Add(FocusDistance?.Invoke() ?? 0);
            foreach (var it in _mirror.Items)
            {
                hc.Add(RuntimeHelpers.GetHashCode(it.Mesh));
                hc.Add(it.World);
                hc.Add(it.Back);
                var m = it.Material;
                hc.Add(m.BaseColor);
                hc.Add(m.Emissive);
                hc.Add(m.GlowTint);
                hc.Add(m.Roughness);
                hc.Add(m.Metallic);
                hc.Add(m.Unlit);
                hc.Add(m.Overlay);
                AddMap(ref hc, m.Albedo);
                AddMap(ref hc, m.Glow);
            }

            foreach (var s in _mirror.Suns)
            {
                hc.Add(s.Direction);
                hc.Add(s.Color);
            }

            foreach (var l in _mirror.Lamps)
            {
                hc.Add(l.Position);
                hc.Add(l.Color);
                hc.Add(l.Range);
                hc.Add(l.Attenuation);
                hc.Add(l.Direction);
                hc.Add(l.CosInner);
                hc.Add(l.CosOuter);
                hc.Add(l.Spot);
            }

            hc.Add(_mirror.Ambient);
            hc.Add(_mirror.Ground != null ? RuntimeHelpers.GetHashCode(_mirror.Ground) : 0);   // (never changed: another one when it does)
            foreach (var m in _mirror.Media)
            {
                // [buhar-hacim]
                hc.Add(m.Now != null ? RuntimeHelpers.GetHashCode(m.Now) : 0);
                hc.Add(m.Before != null ? RuntimeHelpers.GetHashCode(m.Before) : 0);
                hc.Add(m.Blend);
                hc.Add(m.Time);
            }

            return hc.ToHashCode();
        }

        private static void AddMap(ref HashCode hc, TextureMap? map)
        {
            if (map is not { } t)
            {
                hc.Add(0);
                return;
            }

            hc.Add(RuntimeHelpers.GetHashCode(t.Image));
            hc.Add(t.UvRect);
            hc.Add(t.Relative);
            hc.Add(t.Tile);
        }

        private static GpuRenderer.Camera Camera(ProjectionCamera c, Vector3D origin)
        {
            var position = c.Position;
            var look = c.LookDirection;
            var up = c.UpDirection;
            if (c.Transform is { } t && !t.Value.IsIdentity)
            {
                var m = t.Value;
                position = m.Transform(position);
                look = m.Transform(look);
                up = m.Transform(up);
            }

            position -= origin;   // [sonsuz-taban] as the scene's places are (SceneMirror.Origin)
            return c is OrthographicCamera o
                ? GpuRenderer.Camera.Ortho(position, look, up, o.Width, o.NearPlaneDistance, o.FarPlaneDistance)
                : new GpuRenderer.Camera(position, look, up, ((PerspectiveCamera)c).FieldOfView, c.NearPlaneDistance, c.FarPlaneDistance);
        }
    }
}
