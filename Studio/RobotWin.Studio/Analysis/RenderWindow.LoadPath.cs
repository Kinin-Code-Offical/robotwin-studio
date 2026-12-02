using System;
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
    /// [r-cesit-2] The force flow: how the load goes through the joints. Each working joint of the shown frame is a bar from
    /// the body before it to its anchor and on to the body after it, as thick and as warm as the force it carries is against
    /// the run's largest, with a ball at the anchor and an arrow of the force on the body after it; a joint to the ground
    /// starts at its anchor. The legend names the most loaded joint, its force and its torque. From the recording's joint
    /// track (AnalysisResult.Joints).
    /// </summary>
    public sealed partial class RenderWindow
    {
        private readonly CheckBox _loadPathOn = new CheckBox { IsChecked = false, ToolTip = "Kuvvet akışı: yükün eklemlerden geçişi; çubuğun kalınlığı ve rengi eklemin taşıdığı kuvvet" };

        private JointTrack? _loadPeakOf;
        private double _loadPeak;
        private object? _xrayOf;   // the scene's world the parts were made see-through for

        /// <summary>The force flow's view on or off (snapshots, scripts).</summary>
        public void SetLoadPath(bool on) => _loadPathOn.IsChecked = on;

        private void LoadPathOverlay(Model3DGroup g, int i, StringBuilder legend)
        {
            if (_loadPathOn.IsChecked != true || _result?.Joints is not { } track || track.Frames.Count == 0)
            {
                if (_xrayOf != null)
                {
                    _scene.SetXRay(false);
                    _xrayOf = null;
                }

                return;
            }

            // the load runs through the parts' insides: every part see-through while the flow shows
            if (!ReferenceEquals(_xrayOf, _scene.World))
            {
                _scene.SetXRay(true, everything: true);
                _xrayOf = _scene.World;
            }

            double now = _result.Channels.Time(i);
            int f = 0;
            for (int k = 0; k < track.Times.Count; k++)
                if (track.Times[k] <= now + 1e-9) f = k;
            if (_loadPeakOf != track)
            {
                _loadPeak = track.Peak;
                _loadPeakOf = track;
            }

            double peak = Math.Max(1e-9, _loadPeak);
            // the bars' size from how far the joints spread (an arm on a desk with a board beside it: the arm's size, not the desk's)
            var anchors = track.Frames[f].Select(l => l.Anchor).ToList();
            double spread = anchors.Count < 2 ? 0 : anchors.Max(a => anchors.Max(b => (a - b).Length));
            double size = Math.Max(0.002, Math.Min(0.012, Math.Max(SceneSpan() * 0.006, spread * 0.035)));
            var bars = new MeshGeometry3D[5];
            for (int k = 0; k < bars.Length; k++) bars[k] = new MeshGeometry3D();
            var balls = new MeshGeometry3D();
            int carrying = 0;
            JointTrack.Load? most = null;
            foreach (var l in track.Frames[f])
            {
                double force = l.Force.Length;
                if (force < peak * 1e-3) continue;
                carrying++;
                if (most == null || force > most.Value.Force.Length) most = l;
                double share = Math.Min(1, force / peak);
                double r = size * (0.25 + 0.75 * Math.Sqrt(share));
                // five bands of warmth, one mesh each: a joint's bar in the colour of its share of the largest load
                var bar = bars[Math.Min(bars.Length - 1, (int)(share * bars.Length))];
                if (l.Parent.Length > 0 && PlaceOf(l.Parent, i) is { } from) Rod(bar, from, l.Anchor, r);
                if (PlaceOf(l.Child, i) is { } to) Rod(bar, l.Anchor, to, r);
                Ball(balls, l.Anchor, r * 1.8);
                if (share >= 0.05) g.Children.Add(Arrow(l.Anchor, l.Anchor + l.Force / peak * (size * 12), LinePlot.Heat(share), size * 0.18));
            }

            for (int k = 0; k < bars.Length; k++)
                if (bars[k].Positions.Count > 0)
                {
                    var m = new DiffuseMaterial(new SolidColorBrush(LinePlot.Heat((k + 0.5) / bars.Length)));
                    g.Children.Add(new GeometryModel3D(bars[k], m) { BackMaterial = m });
                }

            if (balls.Positions.Count > 0) g.Children.Add(new GeometryModel3D(balls, new DiffuseMaterial(new SolidColorBrush(LinePlot.Heat(0.75)))));
            var line = new StringBuilder(Shell.Lang.T("Kuvvet akışı") + ": " + carrying + " " + Shell.Lang.T("eklem yük taşıyor") + ", " + Shell.Lang.T("koşunun en büyük eklem kuvveti") + " " + SiValue.Format(peak, "N"));
            if (most is { } top)
                line.Append(" · " + Shell.Lang.T("en yüklü") + " " + JointName(top) + " " + SiValue.Format(top.Force.Length, "N") + ", " + SiValue.Format(top.Torque.Length, "N·m"));
            legend.AppendLine(line.ToString());
        }

        /// <summary>A joint's name: the Montaj joint's, or the two bodies it joins.</summary>
        private string JointName(JointTrack.Load l)
        {
            if (_world.Joints.FirstOrDefault(j => string.Equals(j.Id, l.Joint, StringComparison.OrdinalIgnoreCase)) is { } wj && !string.IsNullOrEmpty(wj.Name)) return wj.Name;
            return (l.Parent.Length > 0 ? NameOfBody(l.Parent) : Shell.Lang.T("zemin")) + " – " + NameOfBody(l.Child);
        }

        /// <summary>Where a body was at frame <paramref name="i"/>: its own recorded place, its part's, or where its part stands.</summary>
        private Vec3? PlaceOf(string body, int i)
        {
            if (_result == null) return null;
            if (AnalysisRun.RecordedPose(_result.Channels, body, i) is { } p) return p.Position;
            var part = _world.Find(body) ?? _world.Objects.FirstOrDefault(x => body.StartsWith(x.Id, StringComparison.OrdinalIgnoreCase));
            if (part == null) return null;
            if (AnalysisRun.RecordedPose(_result.Channels, part.Id, i) is { } q) return q.Position;
            return part.Pose.Position;
        }

        /// <summary>A round bar from <paramref name="a"/> to <paramref name="b"/>, <paramref name="r"/> thick (eight sides).</summary>
        private static void Rod(MeshGeometry3D m, Vec3 a, Vec3 b, double r)
        {
            var d = b - a;
            double len = d.Length;
            if (len < 1e-6) return;
            var axis = d / len;
            var u = axis.AnyPerpendicular().Normalized();
            var v = axis.Cross(u);
            const int sides = 8;
            int start = m.Positions.Count;
            for (int k = 0; k < sides; k++)
            {
                double t = 2 * Math.PI * k / sides;
                var off = u * (Math.Cos(t) * r) + v * (Math.Sin(t) * r);
                m.Positions.Add(new Point3D(a.X + off.X, a.Y + off.Y, a.Z + off.Z));
                m.Positions.Add(new Point3D(b.X + off.X, b.Y + off.Y, b.Z + off.Z));
            }

            for (int k = 0; k < sides; k++)
            {
                int k0 = start + 2 * k, k1 = start + 2 * ((k + 1) % sides);
                m.TriangleIndices.Add(k0);
                m.TriangleIndices.Add(k1);
                m.TriangleIndices.Add(k0 + 1);
                m.TriangleIndices.Add(k1);
                m.TriangleIndices.Add(k1 + 1);
                m.TriangleIndices.Add(k0 + 1);
            }
        }
    }
}
