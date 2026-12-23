using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Recording;
using RobotTwin.CoreSim.Design;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Analysis
{
    /// <summary>
    /// [r-sensor] Every sensor in the replay as it measured: a LiDAR's scan as points where its beams hit, each line sensor
    /// channel's spot on the floor tinted by what it saw, and a card with every sensor's reading at that moment (IMU, compass,
    /// GPS, encoder, camera, LiDAR, line sensors), read from the recording's "sense/…" channels. The cameras' pictures are
    /// beside it (Analysis/RenderWindow.Cameras.cs); one button shows them all.
    /// </summary>
    public sealed partial class RenderWindow
    {
        private readonly TextBlock _sensorText = new TextBlock { Foreground = Brushes.White, FontSize = 11.5, FontFamily = new FontFamily("Consolas"), TextWrapping = TextWrapping.Wrap };
        private readonly Border _sensorCard = new Border { Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8, 44, 236, 8), Padding = new Thickness(8, 6, 8, 6), IsHitTestVisible = false };
        private static readonly DiffuseMaterial LidarHit = Frozen3D(Color.FromRgb(0xFF, 0x3B, 0x30));
        private static readonly EmissiveMaterial LidarRay = FrozenGlow(Color.FromArgb(0x55, 0xFF, 0x3B, 0x30));

        private static EmissiveMaterial FrozenGlow(Color c)
        {
            var m = new EmissiveMaterial(new SolidColorBrush(c));
            m.Freeze();
            return m;
        }

        private static DiffuseMaterial Frozen3D(Color c)
        {
            var m = new DiffuseMaterial(new SolidColorBrush(c));
            m.Freeze();
            return m;
        }

        /// <summary>Has the world a sensor the replay can show (a camera, a LiDAR, a line sensor, a GPS, a compass, an encoder motor)?</summary>
        private bool HasSensors() => _world.Objects.Any(o => o.PartId is { } p && (SensingParts.IsLineSensor(p) || p == SensingParts.CameraId || p == SensingParts.LidarId
            || p == SensingParts.GpsId || p == SensingParts.CompassId || p == SensingParts.EncoderMotorId || p.Contains("mpu", StringComparison.OrdinalIgnoreCase)));

        private void AttachSensors(Grid view)
        {
            _sensorCard.Background = new SolidColorBrush(Color.FromArgb(0xC8, 0x10, 0x10, 0x14));
            _sensorCard.Child = _sensorText;
            view.Children.Add(_sensorCard);
        }

        /// <summary>The sensors at replay frame <paramref name="i"/>: points and spots in the scene, the readings on the card.</summary>
        private void SensorsOverlay(Model3DGroup g, int i, double time)
        {
            bool on = _camerasOn.IsChecked == true && _result != null;
            var store = _result?.Channels;
            if (!on || store == null || store.Count == 0)
            {
                _sensorCard.Visibility = Visibility.Collapsed;
                return;
            }

            // a LiDAR's scan nearest this moment: a dot where each beam hit, a thin line from the sensor to a few of them
            foreach (var track in _result!.Lidars)
            {
                int f = track.At(time);
                if (f < 0) continue;
                var fr = track.Frames[f];
                var mesh = new MeshGeometry3D();
                var rays = new MeshGeometry3D();
                var o = new Point3D(fr[0], fr[1], fr[2]);
                int n = 0;
                for (int k = 3; k + 2 < fr.Length; k += 3)
                {
                    if (float.IsNaN(fr[k])) continue;
                    Dot(mesh, fr[k], fr[k + 1], fr[k + 2], 0.006);
                    // a faint ray from the head to every eighth hit: the scan's plane, at the head's height, shows
                    if (n++ % 8 == 0) Ray(rays, o, new Point3D(fr[k], fr[k + 1], fr[k + 2]), 0.0008);
                }

                if (rays.Positions.Count > 0) g.Children.Add(new GeometryModel3D(rays, LidarRay) { BackMaterial = LidarRay });
                if (mesh.Positions.Count > 0) g.Children.Add(new GeometryModel3D(mesh, LidarHit) { BackMaterial = LidarHit });
            }

            // each line-sensor channel's spot on the floor, grey by what it saw (white floor light, black tape dark)
            var spots = new Dictionary<string, (double X, double Y, double Z, double R)>();
            foreach (var c in store.Channels.Where(c => c.Name.StartsWith("sense/", StringComparison.Ordinal) && c.Name.EndsWith("_x", StringComparison.Ordinal)))
            {
                string stem = c.Name.Substring(0, c.Name.Length - 2);
                if (store.Find(stem + "_y") is not { } cy || store.Find(stem + "_z") is not { } cz || store.Find(stem) is not { } refl) continue;
                if (i >= c.Count || i >= cy.Count || i >= cz.Count || i >= refl.Count || !double.IsFinite(c[i])) continue;
                spots[stem] = (c[i], cy[i], cz[i], refl[i]);
            }

            foreach (var (_, (x, y, z, r)) in spots)
            {
                byte v = (byte)Math.Round(255 * Math.Max(0, Math.Min(1, double.IsFinite(r) ? r : 0)));
                var mat = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(v, v, (byte)Math.Min(255, v + 40))));
                var mesh = new MeshGeometry3D();
                Dot(mesh, x, y, z + 0.001, 0.004);
                g.Children.Add(new GeometryModel3D(mesh, mat) { BackMaterial = mat });
            }

            // the card: every sensor's reading now, by sensor
            var text = new StringBuilder();
            foreach (var group in store.Channels.Where(c => c.Name.StartsWith("sense/", StringComparison.Ordinal) && !IsSpot(c.Name))
                         .GroupBy(c => c.Group).OrderBy(gr => gr.Key, StringComparer.CurrentCulture))
            {
                string who = group.Key.StartsWith("Sensörler/", StringComparison.Ordinal) ? group.Key.Substring(10) : group.Key;
                var parts = group.Where(c => i < c.Count && double.IsFinite(c[i])).Take(8)
                    .Select(c => Lang.T(Short(c.Label, who)) + " " + c[i].ToString(Math.Abs(c[i]) >= 100 ? "0" : "0.###", CultureInfo.CurrentCulture) + (c.Unit.Length > 0 ? " " + Lang.T(c.Unit) : string.Empty)).ToList();
                if (parts.Count == 0) continue;
                text.Append(who).Append(": ").AppendLine(string.Join(" · ", parts));
            }

            _sensorText.Text = text.ToString().TrimEnd();
            _sensorCard.Visibility = _sensorText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private static bool IsSpot(string name) => name.EndsWith("_x", StringComparison.Ordinal) || name.EndsWith("_y", StringComparison.Ordinal) || name.EndsWith("_z", StringComparison.Ordinal);

        /// <summary>A channel's label without its sensor's name in front ("Pusula · yön" → "yön").</summary>
        private static string Short(string label, string who) => label.StartsWith(who + " · ", StringComparison.Ordinal) ? label.Substring(who.Length + 3) : label;

        /// <summary>A thin flat strip from <paramref name="a"/> to <paramref name="b"/> lying in their level plane.</summary>
        private static void Ray(MeshGeometry3D mesh, Point3D a, Point3D b, double halfWidth)
        {
            var d = b - a;
            var side = Vector3D.CrossProduct(d, new Vector3D(0, 0, 1));
            if (side.Length < 1e-9) return;
            side.Normalize();
            side *= halfWidth;
            int i = mesh.Positions.Count;
            mesh.Positions.Add(a + side);
            mesh.Positions.Add(a - side);
            mesh.Positions.Add(b - side);
            mesh.Positions.Add(b + side);
            foreach (int k in new[] { 0, 1, 2, 0, 2, 3 }) mesh.TriangleIndices.Add(i + k);
        }

        /// <summary>A small flat diamond (eight triangles) round a point: cheap enough for a scan's hundreds.</summary>
        private static void Dot(MeshGeometry3D mesh, double x, double y, double z, double r)
        {
            int b = mesh.Positions.Count;
            mesh.Positions.Add(new Point3D(x + r, y, z));
            mesh.Positions.Add(new Point3D(x - r, y, z));
            mesh.Positions.Add(new Point3D(x, y + r, z));
            mesh.Positions.Add(new Point3D(x, y - r, z));
            mesh.Positions.Add(new Point3D(x, y, z + r));
            mesh.Positions.Add(new Point3D(x, y, z - r));
            int[] tri = { 0, 2, 4, 2, 1, 4, 1, 3, 4, 3, 0, 4, 2, 0, 5, 1, 2, 5, 3, 1, 5, 0, 3, 5 };
            foreach (int k in tri) mesh.TriangleIndices.Add(b + k);
        }
    }
}
