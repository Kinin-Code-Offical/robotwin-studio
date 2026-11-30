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

namespace RobotWin.Studio.Analysis
{
    /// <summary>
    /// [r-disari] The replay out of the window, as it is shown (the colours, the overlays, the pins, the frame's line): the
    /// frame on screen as a PNG for a report, every frame as a numbered PNG sequence (for a video editor or ffmpeg), or a
    /// looping GIF. The frames step at the chosen playback speed, so ×0.1 gives a ten times slower film of a fast moment.
    /// </summary>
    public sealed partial class RenderWindow
    {
        private readonly Button _export = new Button { IsEnabled = false, ToolTip = "Resim ve video: bu kare (PNG), bütün kareler (PNG dizisi) ya da hareketli GIF; görünümde açık olanlarla" };
        private FrameworkElement? _viewForExport;
        private bool _exporting;

        /// <summary>The picture menu on the button beside the files.</summary>
        private void AttachExport(FrameworkElement view)
        {
            _viewForExport = view;
            var menu = new ContextMenu();
            void Item(string text, Action act)
            {
                var mi = new MenuItem { Header = text };
                mi.Click += (_, _) => act();
                menu.Items.Add(mi);
            }

            Item("Bu kare (PNG)…", SaveFramePng);
            Item("Bütün kareler (PNG dizisi)…", () => _ = ExportFrames(gif: false));
            Item("Hareketli GIF…", () => _ = ExportFrames(gif: true));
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
            var v = _viewForExport!;
            // the picture is the result, not the window: the scale's own controls stay out of it
            var controls = _scaleControls.Visibility;
            _scaleControls.Visibility = Visibility.Collapsed;
            v.UpdateLayout();
            var dpi = VisualTreeHelper.GetDpi(v);
            var rtb = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(v.ActualWidth * dpi.DpiScaleX)), Math.Max(1, (int)Math.Ceiling(v.ActualHeight * dpi.DpiScaleY)),
                96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
            rtb.Render(v);
            _scaleControls.Visibility = controls;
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
            var dlg = new SaveFileDialog { Filter = Shell.Lang.Filter("PNG resmi (*.png)|*.png"), FileName = Name("kare") + ".png", DefaultExt = ".png" };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                SavePng(CaptureView(), dlg.FileName);
                _status.Text = Shell.Lang.T("Kaydedildi: " + Path.GetFileName(dlg.FileName));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                _status.Text = Shell.Lang.T("Kaydedilemedi: " + ex.Message);
            }
        }

        /// <summary>A file name from the world's title and the shown time.</summary>
        private string Name(string what)
        {
            string title = string.Concat((_world.Title.Length > 0 ? _world.Title : "render").Split(Path.GetInvalidFileNameChars())).Replace(' ', '-');
            return $"{title}-{what}-{_t.ToString("0.000", CultureInfo.InvariantCulture).Replace('.', '_')}s";
        }

        /// <summary>
        /// Every frame of the recording from the start at the playback speed: a numbered PNG for each, or one looping GIF
        /// (20 frames a second, at most 300, 960 px wide at most). The replay goes back to where it was.
        /// </summary>
        private async Task ExportFrames(bool gif)
        {
            if (_result == null || _exporting || _result.Channels.Count == 0) return;
            string? target = _exportTarget;   // a script's path, or the user's choice
            if (target == null)
            {
                var dlg = gif
                    ? new SaveFileDialog { Filter = Shell.Lang.Filter("Hareketli GIF (*.gif)|*.gif"), FileName = Name("film") + ".gif", DefaultExt = ".gif" }
                    : new SaveFileDialog { Filter = Shell.Lang.Filter("PNG resmi (*.png)|*.png"), FileName = Name("kare") + "-0001.png", DefaultExt = ".png", Title = Shell.Lang.T("Karelerin klasörü (adlar numaralanır)") };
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

            double step = speed / fps;   // simulated seconds a frame
            double back = _t;
            bool wasPlaying = _timer.IsEnabled;
            if (wasPlaying) TogglePlay();
            _exporting = true;
            _export.IsEnabled = false;
            var frames = new List<byte[]>();
            int w = 0, h = 0;
            string folder = Path.GetDirectoryName(target) ?? ".";
            string stem = Path.GetFileNameWithoutExtension(target);
            if (stem.EndsWith("-0001", StringComparison.Ordinal)) stem = stem.Substring(0, stem.Length - 5);
            try
            {
                for (int k = 0; k < n; k++)
                {
                    Seek(Math.Min(duration, k * step));
                    await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);   // the scene drawn at this frame
                    await Task.Delay(15);
                    var shot = CaptureView(gif ? 960 : int.MaxValue);
                    if (gif)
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
                    Shell.GifWriter.Write(fs, w, h, frames, (int)Math.Round(1000 / fps));
                }

                _status.Text = gif
                    ? Shell.Lang.T(string.Format(CultureInfo.CurrentCulture, "GIF kaydedildi: {0} ({1} kare)", Path.GetFileName(target), n))
                    : Shell.Lang.T(string.Format(CultureInfo.CurrentCulture, "{0} kare kaydedildi: {1}", n, folder));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                _status.Text = Shell.Lang.T("Kaydedilemedi: " + ex.Message);
            }
            finally
            {
                _exporting = false;
                _export.IsEnabled = _result != null;
                Seek(back);
                if (wasPlaying) TogglePlay();
            }
        }

        /// <summary>A GIF or a PNG sequence of the recording to a path, for snapshots and scripts (--render-export).</summary>
        public Task ExportForSnapshot(string path, bool gif) => ExportFramesTo(path, gif);

        private async Task ExportFramesTo(string path, bool gif)
        {
            // the same as the menu's, with the path given
            _exportTarget = path;
            try
            {
                await ExportFrames(gif);
            }
            finally
            {
                _exportTarget = null;
            }
        }

        private string? _exportTarget;
    }
}
