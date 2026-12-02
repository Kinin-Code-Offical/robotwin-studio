using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;

namespace RobotWin.Studio.Analysis
{
    /// <summary>
    /// [r-cesit-2] Where the bodies touch, in 3D: each contact of the shown frame as a dot on its point, as big as its force
    /// is against the run's hardest, with an arrow of the force on the body; each body's hardest impact since the frame
    /// before as a red ring (kept by the physics step by step, so a hit shorter than a frame shows). From the recording's
    /// contact track (AnalysisResult.Contacts).
    /// </summary>
    public sealed partial class RenderWindow
    {
        private readonly CheckBox _contactsOn = new CheckBox { IsChecked = false, ToolTip = "Temaslar: gövdelerin değdiği noktalar, kuvvetleriyle; kareler arasındaki en sert darbeler kırmızı halkayla" };

        /// <summary>The contacts' view on or off (snapshots, scripts).</summary>
        public void SetContacts(bool on) => _contactsOn.IsChecked = on;

        private void ContactsOverlay(Model3DGroup g, int i, StringBuilder legend)
        {
            if (_contactsOn.IsChecked != true || _result?.Contacts is not { } track || track.Frames.Count == 0) return;
            double now = _result.Channels.Time(i);
            int f = 0;
            for (int k = 0; k < track.Times.Count; k++)
                if (track.Times[k] <= now + 1e-9) f = k;
            var frame = track.Frames[f];
            if (_contactPeakOf != track)
            {
                // the contacts on their own scale, the impacts on theirs: a landing's peak is far over any resting push
                _contactPeak = track.Frames.SelectMany(x => x).Where(x => x.Impact == 0).Select(x => x.Force.Length).DefaultIfEmpty(0).Max();
                _impactPeak = track.Frames.SelectMany(x => x).Select(x => (double)x.Impact).DefaultIfEmpty(0).Max();
                _contactPeakOf = track;
            }

            double peak = Math.Max(1e-9, _contactPeak), impactPeak = Math.Max(1e-9, _impactPeak);
            // the dots' size from the scene's: a robot on a desk and a crane do not want the same millimetres
            double size = Math.Max(0.002, Math.Min(0.012, SceneSpan() * 0.006));
            var dots = new MeshGeometry3D();
            var rings = new MeshGeometry3D();
            int touches = 0;
            string hardest = string.Empty;
            double hardestForce = 0;
            foreach (var t in frame)
            {
                if (t.Impact > 0)
                {
                    double r = size * (1.2 + 1.8 * Math.Sqrt(Math.Min(1, t.Impact / impactPeak)));
                    Ring(rings, t.Point, r, size * 0.25);
                    if (t.Impact > hardestForce)
                    {
                        hardestForce = t.Impact;
                        hardest = NameOfBody(t.A);
                    }

                    continue;
                }

                double force = t.Force.Length;
                if (force < peak * 1e-4) continue;
                touches++;
                Ball(dots, t.Point, size * (0.4 + 0.8 * Math.Sqrt(Math.Min(1, force / peak))));
                if (force >= peak * 0.02) g.Children.Add(Arrow(t.Point, t.Point + t.Force / peak * (size * 12), Color.FromRgb(0xF5, 0x9E, 0x0B), size * 0.18));
            }

            if (dots.Positions.Count > 0)
            {
                var m = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B)));
                g.Children.Add(new GeometryModel3D(dots, m));
            }

            if (rings.Positions.Count > 0)
            {
                var m = new MaterialGroup();
                m.Children.Add(new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44))));
                m.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromRgb(0x80, 0x10, 0x10))));
                g.Children.Add(new GeometryModel3D(rings, m) { BackMaterial = m });
            }

            var line = new StringBuilder(Shell.Lang.T("Temaslar") + ": " + touches + " " + Shell.Lang.T("nokta") + ", " + Shell.Lang.T("koşunun en büyük temas kuvveti") + " " + SiValue.Format(peak, "N"));
            if (hardestForce > 0) line.Append(" · " + Shell.Lang.T("darbe") + " " + hardest + " " + SiValue.Format(hardestForce, "N") + " (" + Shell.Lang.T("kareler arasındaki tepe") + ")");
            legend.AppendLine(line.ToString());
        }

        private ContactTrack? _contactPeakOf;
        private double _contactPeak, _impactPeak;

        /// <summary>A body's part name (a part's pieces are its own bodies: their id starts with the part's).</summary>
        private string NameOfBody(string id)
        {
            if (_world.Find(id) is { } o) return o.Name;
            var part = _world.Objects.FirstOrDefault(x => id.StartsWith(x.Id, StringComparison.OrdinalIgnoreCase));
            return part?.Name ?? id;
        }

        /// <summary>The scene's size (m): the span of the parts' recorded places at the first frame, at least 10 cm.</summary>
        private double SceneSpan()
        {
            if (_result == null) return 1;
            var min = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue);
            var max = new Vec3(double.MinValue, double.MinValue, double.MinValue);
            foreach (var o in _world.Objects)
                if (AnalysisRun.RecordedPose(_result.Channels, o.Id, 0) is { } p)
                {
                    min = new Vec3(Math.Min(min.X, p.Position.X), Math.Min(min.Y, p.Position.Y), Math.Min(min.Z, p.Position.Z));
                    max = new Vec3(Math.Max(max.X, p.Position.X), Math.Max(max.Y, p.Position.Y), Math.Max(max.Z, p.Position.Z));
                }

            return min.X <= max.X ? Math.Max(0.1, (max - min).Length) : 1;
        }

        /// <summary>A small ball (an octahedron refined once: enough for a dot).</summary>
        private static void Ball(MeshGeometry3D m, Vec3 c, double r)
        {
            int b = m.Positions.Count;
            var v = new List<Vec3> { Vec3.UnitX, -Vec3.UnitX, Vec3.UnitY, -Vec3.UnitY, Vec3.UnitZ, -Vec3.UnitZ };
            int[] faces = { 0, 2, 4, 2, 1, 4, 1, 3, 4, 3, 0, 4, 2, 0, 5, 1, 2, 5, 3, 1, 5, 0, 3, 5 };
            foreach (var p in v) m.Positions.Add(new Point3D(c.X + p.X * r, c.Y + p.Y * r, c.Z + p.Z * r));
            foreach (int k in faces) m.TriangleIndices.Add(b + k);
        }

        /// <summary>A flat ring round a point, facing up, <paramref name="r"/> across its middle and <paramref name="w"/> wide.</summary>
        private static void Ring(MeshGeometry3D m, Vec3 c, double r, double w)
        {
            const int seg = 20;
            int b = m.Positions.Count;
            for (int k = 0; k <= seg; k++)
            {
                double a = 2 * Math.PI * k / seg, cs = Math.Cos(a), sn = Math.Sin(a);
                m.Positions.Add(new Point3D(c.X + cs * (r - w / 2), c.Y + sn * (r - w / 2), c.Z + 0.0005));
                m.Positions.Add(new Point3D(c.X + cs * (r + w / 2), c.Y + sn * (r + w / 2), c.Z + 0.0005));
            }

            for (int k = 0; k < seg; k++)
            {
                int p = b + 2 * k;
                m.TriangleIndices.Add(p);
                m.TriangleIndices.Add(p + 1);
                m.TriangleIndices.Add(p + 3);
                m.TriangleIndices.Add(p);
                m.TriangleIndices.Add(p + 3);
                m.TriangleIndices.Add(p + 2);
            }
        }
    }
}
