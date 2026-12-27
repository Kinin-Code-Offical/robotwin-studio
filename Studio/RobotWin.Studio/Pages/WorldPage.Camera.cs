using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using Microsoft.Win32;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [d15-8] The view's camera menu: a picture of the view at a high resolution (drawn again at that size, not enlarged),
    /// a video of the live run as it plays (an MP4 at the view's size, 30 frames a second, until it is stopped), and camera
    /// views kept with the world, to go back to the same framing for every picture.
    /// </summary>
    public partial class WorldPage
    {
        private Mp4Writer? _videoRecording;
        private DispatcherTimer? _recordTimer;
        private Stopwatch? _recordClock;
        private string? _recordPath;
        private int _recordFrames;

        private void OnCameraMenu(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu { PlacementTarget = sender as UIElement, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            MenuItem Item(string text, Action act, bool enabled = true)
            {
                var mi = new MenuItem { Header = Lang.T(text), IsEnabled = enabled };
                mi.Click += (_, _) => act();
                return mi;
            }

            var (vw, vh) = Scene.ViewPixels;
            var picture = new MenuItem { Header = Lang.T("Görüntü kaydet") };
            picture.Items.Add(Item(string.Format(CultureInfo.InvariantCulture, Lang.T("Görünüm boyutunda ({0} × {1})"), vw, vh), () => SavePicture(vw, vh)));
            picture.Items.Add(Item("Full HD (1920 × 1080)", () => SavePicture(1920, 1080)));
            picture.Items.Add(Item("4K (3840 × 2160)", () => SavePicture(3840, 2160)));
            picture.Items.Add(Item(string.Format(CultureInfo.InvariantCulture, Lang.T("Görünümün iki katı ({0} × {1})"), vw * 2, vh * 2), () => SavePicture(vw * 2, vh * 2)));
            menu.Items.Add(picture);
            // [belge-goruntu-kalan] the selected part's technical drawing and the whole as an exploded view with its parts list
            var selected = Scene.Selected is { } sel ? World?.Find(sel) : null;
            menu.Items.Add(Item("Teknik resim…", () => SaveDrawing(selected!), selected != null && selected.Kind != WorldObjectKind.Empty));
            menu.Items.Add(Item("Montaj resmi (PDF)…", SaveAssemblyDrawing, World?.Objects.Any(o => o.Kind != WorldObjectKind.Empty) == true));
            menu.Items.Add(_videoRecording == null
                ? Item("Videoya kaydet (MP4)…", StartRecording)
                : Item(string.Format(CultureInfo.CurrentCulture, Lang.T("Kaydı durdur ({0:0} s)"), _recordClock?.Elapsed.TotalSeconds ?? 0), StopRecording));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Görünümü kaydet…", SaveCameraView, World != null));
            var views = World?.CameraViews ?? new System.Collections.Generic.List<WorldCameraView>();
            foreach (var v in views)
            {
                var view = v;
                menu.Items.Add(Item("→ " + view.Name, () => GoToCameraView(view)));
            }

            if (views.Count > 0)
            {
                var remove = new MenuItem { Header = Lang.T("Kayıtlı görünümü sil") };
                foreach (var v in views)
                {
                    var view = v;
                    remove.Items.Add(Item(view.Name, () => Edit(Lang.T("Kamera görünümü silindi: ") + view.Name, () =>
                    {
                        World!.CameraViews!.Remove(view);
                        if (World.CameraViews.Count == 0) World.CameraViews = null;
                    })));
                }

                menu.Items.Add(remove);
            }

            menu.IsOpen = true;
        }

        /// <summary>
        /// [belge-goruntu-kalan] A part on an A4 sheet as doc.render's drawing gives it: three first-angle views and an isometric
        /// one, hidden lines dashed, its sizes, title block and an ISO scale.
        /// </summary>
        private async void SaveDrawing(WorldObject o)
        {
            if (World is not { } world) return;
            string name = string.Concat(o.Name.Split(Path.GetInvalidFileNameChars())).Replace(' ', '-');
            var dlg = new SaveFileDialog { Filter = Lang.Filter(PartDrawings.Pdf + "|" + PartDrawings.Dxf), FileName = name + ".pdf", DefaultExt = ".pdf" };
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
            var geometry = new CapturedGeometry(world, Scene.GeometryOf, Scene.CableLength, Scene.CablePinsOf);
            if (RobotTwin.CoreSim.Automation.WorldDrawing.SurfaceOf(o, geometry) is not { } surface)
            {
                W.Status = Lang.T("Çizilecek yüzeyi yok: ") + o.Name;
                return;
            }

            W.Status = Lang.T("Teknik resim çiziliyor…");
            await WriteDrawing(dlg.FileName, () => PartDrawings.Bytes(dlg.FileName, dlg.FilterIndex - 2, o.Name, surface,
                o.Kind == WorldObjectKind.Body || o.Kind == WorldObjectKind.Model ? o.Material : "-", o.MassKg ?? geometry.GeometryOf(o).MassKg), "Teknik resim kaydedildi: {0}");
        }

        /// <summary>[belge-goruntu-kalan] The world's parts as an exploded isometric view with balloons and a parts list (doc.render's assembly).</summary>
        private async void SaveAssemblyDrawing()
        {
            if (World is not { } world) return;
            var dlg = new SaveFileDialog { Filter = Lang.Filter("PDF belgesi (*.pdf)|*.pdf"), FileName = PictureName(".pdf"), DefaultExt = ".pdf" };
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
            var geometry = new CapturedGeometry(world, Scene.GeometryOf, Scene.CableLength, Scene.CablePinsOf);
            var objects = world.Objects.Where(o => o.Kind != WorldObjectKind.Empty && RobotTwin.CoreSim.Automation.WorldDrawing.SurfaceOf(o, geometry) is { } m && (m.Bounds.Max - m.Bounds.Min).Length < 20).ToList();
            if (objects.Count == 0)
            {
                W.Status = Lang.T("Çizilecek parça yok");
                return;
            }

            string title = world.Title is { Length: > 0 } t ? t : Lang.T("Montaj");
            W.Status = Lang.T("Montaj resmi çiziliyor…");
            await WriteDrawing(dlg.FileName, () =>
            {
                var offsets = RobotTwin.CoreSim.Sandbox.ExplodedView.Offsets(world, RobotTwin.CoreSim.Sandbox.ExplodedView.Auto(world, geometry, RobotTwin.CoreSim.Sandbox.ExplodeLayout.Radial,
                    new RobotTwin.CoreSim.Mechanics.Vec3(0, 0, 1), only: objects.Select(o => o.Id).ToList()), 1, geometry);
                return RobotTwin.CoreSim.Automation.WorldDrawing.Assembly(title, objects, geometry, offsets).Plot.Pdf();
            }, "Montaj resmi kaydedildi: {0}");
        }

        /// <summary>Draws away from the UI thread and writes the PDF; the status line says where it went or why it did not.</summary>
        private async System.Threading.Tasks.Task WriteDrawing(string path, Func<byte[]> draw, string done)
        {
            try
            {
                var bytes = await System.Threading.Tasks.Task.Run(draw);
                await File.WriteAllBytesAsync(path, bytes);
                W.Status = string.Format(CultureInfo.CurrentCulture, Lang.T(done), Path.GetFileName(path));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is ArgumentException)
            {
                Dialog.Fail(Window.GetWindow(this), Lang.T("Kaydedilemedi"), ex);
            }
        }

        private void SaveCameraView()
        {
            if (World is not { } world) return;
            string suggested = Lang.T("Görünüm") + " " + ((world.CameraViews?.Count ?? 0) + 1).ToString(CultureInfo.InvariantCulture);
            string? name = Dialog.Prompt(Window.GetWindow(this), Lang.T("Görünümü kaydet"), Lang.T("Ad"), suggested);
            if (string.IsNullOrWhiteSpace(name)) return;
            var cam = Scene.Camera;
            var view = new WorldCameraView { Name = name.Trim(), Target = new[] { cam.Target.X, cam.Target.Y, cam.Target.Z }, Distance = cam.Distance, Yaw = cam.Yaw, Pitch = cam.Pitch };
            Scene.KeepFollowed(view);   // [kamera-takip] saved while it follows: it follows again
            Edit(Lang.T("Kamera görünümü kaydedildi: ") + view.Name, () =>
            {
                world.CameraViews ??= new System.Collections.Generic.List<WorldCameraView>();
                world.CameraViews.RemoveAll(x => x.Name == view.Name);
                world.CameraViews.Add(view);
            });
        }

        private void GoToCameraView(WorldCameraView v)
        {
            if (v.Target is not { Length: 3 } t) return;
            if (v.Follow is { } followed && World?.Find(followed) != null)
            {
                // [kamera-takip] a view that follows a part: on that part where it is now, and it goes on following it
                Scene.Select(followed);
                Scene.FollowMode = v.Turn ? FollowMode.Behind : FollowMode.Place;
                Scene.Camera = Scene.FollowedView(v);
                SetFollow(true);
            }
            else
            {
                Scene.Camera = (new Point3D(t[0], t[1], t[2]), v.Distance, v.Yaw, v.Pitch);
            }

            W.Status = Lang.T("Kamera görünümü: ") + v.Name;
        }

        private string PictureName(string ext)
        {
            string title = string.Concat((World?.Title is { Length: > 0 } t ? t : RobotWin.Studio.Shell.Lang.T("dünya")).Split(Path.GetInvalidFileNameChars())).Replace(' ', '-');
            return title + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ext;
        }

        /// <summary>The view at <paramref name="width"/> × <paramref name="height"/> into a PNG the user names.</summary>
        private void SavePicture(int width, int height)
        {
            var dlg = new SaveFileDialog { Filter = Lang.Filter("PNG resmi (*.png)|*.png"), FileName = PictureName(".png"), DefaultExt = ".png" };
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
            SavePictureTo(dlg.FileName, width, height);
        }

        internal bool SavePictureTo(string path, int width, int height)
        {
            var bmp = Scene.CaptureFrame(width, height);
            if (bmp == null)
            {
                W.Status = Lang.T("Görüntü alınamadı: görünüm henüz çizilmedi");
                return false;
            }

            try
            {
                File.WriteAllBytes(path, Branding.Logo.EncodePng(bmp));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Dialog.Fail(Window.GetWindow(this), Lang.T("Kaydedilemedi"), ex);
                return false;
            }

            W.Status = string.Format(CultureInfo.CurrentCulture, Lang.T("Görüntü kaydedildi: {0} ({1} × {2})"), Path.GetFileName(path), bmp.PixelWidth, bmp.PixelHeight);
            return true;
        }

        /// <summary>An MP4 of the view from now until it is stopped: its size (even, at most 1920 wide), 30 frames a second of wall time.</summary>
        private void StartRecording()
        {
            var dlg = new SaveFileDialog { Filter = Lang.Filter("MP4 video (*.mp4)|*.mp4"), FileName = PictureName(".mp4"), DefaultExt = ".mp4" };
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
            StartRecordingTo(dlg.FileName);
        }

        internal void StartRecordingTo(string path)
        {
            var (vw, vh) = Scene.ViewPixels;
            double k = vw > 1920 ? 1920.0 / vw : 1;
            int w = (int)(vw * k) & ~1, h = (int)(vh * k) & ~1;
            if (w < 16 || h < 16) return;
            try
            {
                _videoRecording = new Mp4Writer(path, w, h, 30);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Runtime.InteropServices.COMException || ex is InvalidOperationException)
            {
                Dialog.Fail(Window.GetWindow(this), Lang.T("Kayıt başlatılamadı"), ex);
                _videoRecording = null;
                return;
            }

            _recordPath = path;
            _recordFrames = 0;
            _recordClock = Stopwatch.StartNew();
            _recordTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(1000.0 / 30) };
            var px = new byte[w * h * 4];
            _recordTimer.Tick += (_, _) =>
            {
                if (_videoRecording == null) return;
                // as many frames as the wall clock asks: a slow frame is repeated, so the video keeps real time
                int due = (int)(_recordClock!.Elapsed.TotalSeconds * 30) + 1 - _recordFrames;
                if (due <= 0) return;
                if (Scene.CaptureFrame(w, h) is not { } frame) return;
                new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0).CopyPixels(px, w * 4, 0);
                for (int i = 0; i < Math.Min(due, 30); i++)
                {
                    _videoRecording.Write(px);
                    _recordFrames++;
                }

                W.Status = string.Format(CultureInfo.CurrentCulture, Lang.T("● Video kaydı {0:0} s"), _recordClock.Elapsed.TotalSeconds);
            };
            _recordTimer.Start();
            Unloaded -= StopRecordingOnUnload;
            Unloaded += StopRecordingOnUnload;
            W.Status = Lang.T("● Video kaydı başladı: kamera menüsünden durdurun");
        }

        private void StopRecordingOnUnload(object? sender, RoutedEventArgs e) => StopRecording();

        internal void StopRecording()
        {
            if (_videoRecording == null) return;
            _recordTimer?.Stop();
            _recordTimer = null;
            double seconds = _recordFrames / 30.0;
            try
            {
                _videoRecording.Dispose();
            }
            finally
            {
                _videoRecording = null;
            }

            W.Status = string.Format(CultureInfo.CurrentCulture, Lang.T("Video kaydedildi: {0} ({1} kare, {2:0.#} s)"), Path.GetFileName(_recordPath), _recordFrames, seconds);
        }
    }
}
