using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Mechanics;

namespace RobotWin.Studio.Analysis
{
    /// <summary>
    /// [r-disari] The replay out of the window, as it is shown (the colours, the overlays, the pins, the frame's line): the
    /// frame on screen as a PNG for a report, every frame as a numbered PNG sequence (for a video editor or ffmpeg), a
    /// looping GIF, or an H.264 MP4 video written by Windows' own encoder (Shell/Mp4Writer.cs). The frames step at the
    /// chosen playback speed, so ×0.1 gives a ten times slower film of a fast moment.
    /// </summary>
    public sealed partial class RenderWindow
    {
        private readonly Button _export = new Button { IsEnabled = false, ToolTip = "Resim ve video" };

        /// <summary>What the frames become.</summary>
        private enum FilmKind
        {
            Png,
            Gif,
            Mp4
        }
        private FrameworkElement? _viewForExport;
        private FrameworkElement? _captureTarget;   // [r-isi-2] another view to film (the heat map), else the 3D view
        private bool _exporting;
        private FilmDirector? _filmDirector;   // [video-olay] the film being made goes in to the breaks and blows

        /// <summary>The picture menu on the button beside the files.</summary>
        private void AttachExport(FrameworkElement view)
        {
            _viewForExport = view;
            var menu = new ContextMenu();
            MenuItem Item(string text, Action act)
            {
                var mi = new MenuItem { Header = text };
                mi.Click += (_, _) => act();
                menu.Items.Add(mi);
                return mi;
            }

            Item("Bu kare (PNG)…", SaveFramePng);
            Item("Bütün kareler (PNG dizisi)…", () => _ = ExportFrames(FilmKind.Png));
            Item("Hareketli GIF…", () => _ = ExportFrames(FilmKind.Gif));
            Item("Video (MP4)…", () => _ = ExportFrames(FilmKind.Mp4));
            var near = Item("Yakın planlı video (MP4)…", () => _ = ExportFrames(FilmKind.Mp4, closeups: true));   // [video-olay]
            menu.Opened += (_, _) => near.IsEnabled = FilmMoments(1).Count > 0;
            _export.ContextMenu = menu;
            _export.Click += (_, _) =>
            {
                menu.PlacementTarget = _export;
                menu.IsOpen = true;
            };
        }

        /// <summary>The view as drawn now, at its pixels (scaled down to at most <paramref name="maxWidth"/> wide).</summary>
        private BitmapSource CaptureView(int maxWidth = int.MaxValue)
        {
            var v = _captureTarget ?? _viewForExport!;
            // the picture is the result, not the window: the scale's own controls and the mouse hint stay out of it
            var controls = _scaleControls.Visibility;
            _scaleControls.Visibility = Visibility.Collapsed;
            bool hint = _scene.HintShown;
            _scene.HintShown = false;
            v.UpdateLayout();
            var dpi = VisualTreeHelper.GetDpi(v);
            var rtb = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(v.ActualWidth * dpi.DpiScaleX)), Math.Max(1, (int)Math.Ceiling(v.ActualHeight * dpi.DpiScaleY)),
                96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
            rtb.Render(v);
            _scaleControls.Visibility = controls;
            _scene.HintShown = hint;
            BitmapSource b = rtb;
            if (rtb.PixelWidth > maxWidth)
            {
                double k = (double)maxWidth / rtb.PixelWidth;
                b = new TransformedBitmap(rtb, new ScaleTransform(k, k));
            }

            b.Freeze();
            return b;
        }

        private static void SavePng(BitmapSource b, string path)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(b));
            using var fs = File.Create(path);
            enc.Save(fs);
        }

        private void SaveFramePng()
        {
            if (_result == null) return;
            var dlg = new SaveFileDialog { Filter = Shell.Lang.Filter("PNG resmi (*.png)|*.png"), FileName = ExportName("kare") + ".png", DefaultExt = ".png" };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                SavePng(CaptureView(), dlg.FileName);
                _status.Text = Shell.Lang.T("Kaydedildi: " + Path.GetFileName(dlg.FileName));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                _status.Text = Shell.Lang.T("Kaydedilemedi: " + Shell.Lang.Of(ex));
            }
        }

        /// <summary>A file name from the world's title and the shown time.</summary>
        private string ExportName(string what)
        {
            string title = string.Concat((_world.Title.Length > 0 ? _world.Title : "render").Split(Path.GetInvalidFileNameChars())).Replace(' ', '-');
            return $"{title}-{Shell.Lang.T(what)}-{_t.ToString("0.000", CultureInfo.InvariantCulture).Replace('.', '_')}s";
        }

        /// <summary>
        /// Every frame of the recording from the start at the playback speed: a numbered PNG for each, one looping GIF
        /// (20 frames a second, at most 300, 960 px wide at most), or an MP4 (30 frames a second, at most 1920 px wide, an
        /// even size as H.264 wants). The replay goes back to where it was.
        /// </summary>
        private async Task ExportFrames(FilmKind kind, bool closeups = false)
        {
            bool gif = kind == FilmKind.Gif, mp4 = kind == FilmKind.Mp4;
            if (_result == null || _exporting || _result.Channels.Count == 0) return;
            string? target = _exportTarget;   // a script's path, or the user's choice
            if (target == null)
            {
                var dlg = gif
                    ? new SaveFileDialog { Filter = Shell.Lang.Filter("Hareketli GIF (*.gif)|*.gif"), FileName = ExportName("film") + ".gif", DefaultExt = ".gif" }
                    : mp4
                    ? new SaveFileDialog { Filter = Shell.Lang.Filter("MP4 video (*.mp4)|*.mp4"), FileName = ExportName("film") + ".mp4", DefaultExt = ".mp4" }
                    : new SaveFileDialog { Filter = Shell.Lang.Filter("PNG resmi (*.png)|*.png"), FileName = ExportName("kare") + "-0001.png", DefaultExt = ".png", Title = Shell.Lang.T("Karelerin klasörü (adlar numaralanır)") };
                if (dlg.ShowDialog(this) != true) return;
                target = dlg.FileName;
            }

            double speed = _speed.SelectedItem is ComboBoxItem { Tag: double sp } && sp > 0 ? sp : 1;
            double fps = gif ? 20 : 30;
            double duration = _result.Channels.Duration;
            int n = Math.Max(1, (int)Math.Ceiling(duration / speed * fps) + 1);
            if (gif && n > 300)
            {
                fps *= 300.0 / n;   // a long recording: fewer frames a second, the same pace
                n = 300;
            }
            else if (mp4 && n > 9000)
            {
                fps *= 9000.0 / n;   // five minutes of film at most
                n = 9000;
            }

            // [video-olay] in to the recording's breaks and blows, slower the nearer, from the view as it is now
            var camera = _scene.Camera;
            double start = _result.Channels.Time(0);
            RecordedWorld? stood = null;
            if (closeups && FilmMoments(speed) is { Count: > 0 } moments)
            {
                stood = new RecordedWorld(_world, _result);
                _filmDirector = new FilmDirector(_result, stood.At, moments, start, start + duration, speed, fps);
                var along = Forward(camera.Yaw, camera.Pitch);
                var looked = new Vec3(camera.Target.X, camera.Target.Y, camera.Target.Z);
                var (across, down) = _scene.ViewPixels;
                _filmDirector.Frame(looked - along * camera.Distance, looked, Math.Tan(_scene.FieldOfView * Math.PI / 360) * Math.Min(1, down / (double)Math.Max(1, across)));
                n = Math.Min(9000, _filmDirector.Times.Count);
            }

            double step = speed / fps;   // simulated seconds a frame
            double back = _t;
            bool wasPlaying = _timer.IsEnabled;
            if (wasPlaying) TogglePlay();
            _exporting = true;
            _export.IsEnabled = false;
            var frames = new List<byte[]>();
            int w = 0, h = 0;
            Shell.Mp4Writer? video = null;
            string folder = Path.GetDirectoryName(target) ?? ".";
            string stem = Path.GetFileNameWithoutExtension(target);
            if (stem.EndsWith("-0001", StringComparison.Ordinal)) stem = stem.Substring(0, stem.Length - 5);
            try
            {
                for (int k = 0; k < n; k++)
                {
                    double now = _filmDirector != null ? _filmDirector.Times[k] - start : Math.Min(duration, k * step);
                    Seek(now);
                    if (_filmDirector != null)
                    {
                        var (eye, at) = _filmDirector.Look(now + start);
                        var way = at - eye;
                        _scene.Camera = (new System.Windows.Media.Media3D.Point3D(at.X, at.Y, at.Z), way.Length, Math.Atan2(way.Y, way.X), -Math.Asin(Math.Max(-1, Math.Min(1, way.Z / way.Length))));
                        _frameLine.Text += string.Format(CultureInfo.CurrentCulture, " · ×{0:0.###}", _filmDirector.Rate(now + start));
                    }

                    await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);   // the scene drawn at this frame
                    await Task.Delay(15);
                    var shot = CaptureView(gif ? 960 : mp4 ? 1920 : int.MaxValue);
                    if (mp4)
                    {
                        if (video == null)
                        {
                            // H.264 wants an even size: the first frame's, rounded down; every frame is drawn at it
                            w = shot.PixelWidth & ~1;
                            h = shot.PixelHeight & ~1;
                            video = new Shell.Mp4Writer(target, w, h, fps);
                        }

                        video.Write(Pixels(shot, w, h));
                    }
                    else if (gif)
                    {
                        w = shot.PixelWidth;
                        h = shot.PixelHeight;
                        var px = new byte[w * h * 4];
                        new FormatConvertedBitmap(shot, PixelFormats.Bgra32, null, 0).CopyPixels(px, w * 4, 0);
                        frames.Add(px);
                    }
                    else
                    {
                        SavePng(shot, Path.Combine(folder, $"{stem}-{k + 1:0000}.png"));
                    }

                    _status.Text = Shell.Lang.T(string.Format(CultureInfo.CurrentCulture, "Dışa aktarılıyor: kare {0}/{1}", k + 1, n));
                }

                if (gif)
                {
                    using var fs = File.Create(target);
                    RobotTwin.CoreSim.Analysis.Reports.GifWriter.Write(fs, w, h, frames, (int)Math.Round(1000 / fps));
                }

                video?.Dispose();
                video = null;
                _status.Text = gif
                    ? Shell.Lang.T(string.Format(CultureInfo.CurrentCulture, "GIF kaydedildi: {0} ({1} kare)", Path.GetFileName(target), n))
                    : mp4
                    ? Shell.Lang.T(string.Format(CultureInfo.CurrentCulture, "Video kaydedildi: {0} ({1} kare, {2:0.#} s)", Path.GetFileName(target), n, n / fps))
                    : Shell.Lang.T(string.Format(CultureInfo.CurrentCulture, "{0} kare kaydedildi: {1}", n, folder));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException || ex is System.Runtime.InteropServices.COMException)
            {
                _status.Text = Shell.Lang.T("Kaydedilemedi: " + Shell.Lang.Of(ex));
            }
            finally
            {
                try
                {
                    video?.Dispose();
                }
                catch (System.Runtime.InteropServices.COMException)
                {
                    // the file is left as far as it got
                }

                if (_filmDirector != null) _scene.Camera = camera;
                _filmDirector = null;
                stood?.Dispose();
                _exporting = false;
                _export.IsEnabled = _result != null;
                Seek(back);
                if (wasPlaying) TogglePlay();
            }
        }

        /// <summary>
        /// [r-isi-2] The heat map's film: the map of the part chosen in the Heat tab as it warms and cools over the recording
        /// (its scale fixed for the whole run, its hot and cold points and its line), as a GIF or an MP4.
        /// </summary>
        private async Task ExportHeatFilm(FilmKind kind)
        {
            ShowTab("Isı");
            UpdateLayout();
            _captureTarget = _thermalMap;
            try
            {
                await ExportFrames(kind);
            }
            finally
            {
                _captureTarget = null;
            }
        }

        /// <summary>[r-isi-2] The heat map's film to a path (.gif or .mp4), for snapshots and scripts (--render-heat-film).</summary>
        public async Task HeatFilmForSnapshot(string path)
        {
            _exportTarget = path;
            try
            {
                await ExportHeatFilm(path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) ? FilmKind.Mp4 : FilmKind.Gif);
            }
            finally
            {
                _exportTarget = null;
            }
        }

        /// <summary>[video-olay] The shown recording's moments worth a close look, three at most.</summary>
        private List<FilmMoment> FilmMoments(double speed) =>
            _result is { Channels.Count: > 1 } r ? FilmDirector.MomentsOf(r, _world, double.NegativeInfinity, double.PositiveInfinity, 3, null, FilmDirector.Apart(speed)) : new List<FilmMoment>();

        private static Vec3 Forward(double yaw, double pitch) => new Vec3(Math.Cos(pitch) * Math.Cos(yaw), Math.Cos(pitch) * Math.Sin(yaw), -Math.Sin(pitch));

        /// <summary>A GIF, an MP4 or a PNG sequence of the recording to a path (by its extension), for snapshots and scripts (--render-export; --render-closeups).</summary>
        public Task ExportForSnapshot(string path, bool closeups = false) =>
            ExportFramesTo(path, path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase) ? FilmKind.Gif : path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) ? FilmKind.Mp4 : FilmKind.Png, closeups);

        private async Task ExportFramesTo(string path, FilmKind kind, bool closeups)
        {
            // the same as the menu's, with the path given
            _exportTarget = path;
            try
            {
                await ExportFrames(kind, closeups);
            }
            finally
            {
                _exportTarget = null;
            }
        }

        private string? _exportTarget;

        /// <summary>A frame's BGRA pixels at exactly <paramref name="w"/> × <paramref name="h"/> (scaled when the view changed size).</summary>
        private static byte[] Pixels(BitmapSource shot, int w, int h)
        {
            BitmapSource b = shot;
            if (shot.PixelWidth != w || shot.PixelHeight != h)
                b = new TransformedBitmap(shot, new ScaleTransform((double)w / shot.PixelWidth, (double)h / shot.PixelHeight));
            var px = new byte[w * h * 4];
            var converted = new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0);
            if (converted.PixelWidth == w && converted.PixelHeight == h)
            {
                converted.CopyPixels(px, w * 4, 0);
            }
            else
            {
                // rounding left it a pixel off: the part that fits
                int cw = Math.Min(w, converted.PixelWidth), ch = Math.Min(h, converted.PixelHeight);
                converted.CopyPixels(new Int32Rect(0, 0, cw, ch), px, w * 4, 0);
            }

            return px;
        }
    }
}
