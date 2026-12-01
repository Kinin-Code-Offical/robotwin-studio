using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox.Sensing;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Analysis
{
    /// <summary>
    /// [r-kamera] The world's camera sensors in the replay: each one's picture of the scene as it stood at that moment (its
    /// lens where the recording put its object, its field of view and frame shape), in the view's corner, frame by frame.
    /// </summary>
    public sealed partial class RenderWindow
    {
        private readonly CheckBox _camerasOn = new CheckBox { IsChecked = true, ToolTip = "Sensörler: kameraların görüntüsü, LiDAR taramaları, çizgi sensörlerinin lekeleri ve her sensörün bu andaki okuması" };
        private readonly StackPanel _cameraPanel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8), IsHitTestVisible = false, Visibility = Visibility.Collapsed };   // shown with a result
        private IReadOnlyList<WorldSensing.CameraInfo>? _cameraInfo;
        private readonly Dictionary<string, Image> _cameraImages = new Dictionary<string, Image>();

        /// <summary>Widest picture drawn in the corner (the sensor's own frame is drawn at most this wide).</summary>
        private const int CameraPreviewWidth = 320;

        private void AttachCameras(Grid view)
        {
            _cameraInfo = WorldSensing.CamerasIn(_world);
            if (_cameraInfo.Count == 0) return;
            foreach (var cam in _cameraInfo.Take(3))
            {
                double aspect = cam.Height > 0 ? cam.Width / (double)cam.Height : 4.0 / 3;
                var img = new Image { Width = CameraPreviewWidth, Height = CameraPreviewWidth / aspect, Stretch = Stretch.Fill };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                _cameraImages[cam.Object.Id] = img;
                var head = new TextBlock
                {
                    Text = string.Format(CultureInfo.InvariantCulture, "{0} · {1}×{2} · {3:0}°", cam.Object.Name, cam.Width, cam.Height, cam.HorizontalFovDeg),
                    Foreground = Brushes.White, FontSize = 11.5, Margin = new Thickness(6, 3, 6, 3),
                };
                var box = new StackPanel();
                box.Children.Add(head);
                box.Children.Add(img);
                _cameraPanel.Children.Add(new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(0xD0, 0x10, 0x10, 0x14)), BorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x3C, 0x45)),
                    BorderThickness = new Thickness(1), Child = box, Margin = new Thickness(0, 6, 0, 0),
                });
            }

            view.Children.Add(_cameraPanel);
            _camerasOn.Checked += (_, _) => Seek(_t);
            _camerasOn.Unchecked += (_, _) => Seek(_t);
        }

        /// <summary>Each camera's picture at replay frame <paramref name="i"/>.</summary>
        private void ShowCameras(int i)
        {
            if (_cameraInfo == null || _cameraInfo.Count == 0) return;
            bool on = _camerasOn.IsChecked == true && _result != null;
            _cameraPanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (!on) return;
            foreach (var cam in _cameraInfo)
            {
                if (!_cameraImages.TryGetValue(cam.Object.Id, out var img)) continue;
                var pose = _result!.Channels.Count > 0 ? AnalysisRun.RecordedPose(_result.Channels, cam.Object.Id, i) : null;
                var (pos, q) = pose is { } p ? (p.Position, p.Orientation) : (cam.Object.Pose.Position, cam.Object.Pose.Orientation);
                var lens = pos + q.Rotate(cam.Lens);
                var forward = q.Rotate(Vec3.UnitX);
                var up = q.Rotate(Vec3.UnitZ);
                int w = Math.Min(CameraPreviewWidth, Math.Max(16, cam.Width));
                int h = Math.Max(12, (int)Math.Round(w * cam.Height / (double)Math.Max(1, cam.Width)));
                var px = _scene.RenderView(w, h, lens + forward * 0.001, forward, up, cam.HorizontalFovDeg);
                if (px.Length < w * h * 4) continue;
                var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
                bmp.Freeze();
                img.Source = bmp;
            }
        }
    }
}
