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
using RobotTwin.CoreSim.Robotics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Analysis
{
    /// <summary>
    /// [r-cesit-2] Where each arm can reach, as a cloud of the tip's places over its joints' travel: an industrial arm part
    /// (its flange over its six axes' limits, from where it stands at the start) and an arm built of servos and links in the
    /// world (the chain's tip over its servos' travel, WorldArm.Reach). Coloured by height, with the nearest and farthest
    /// reach from its first axis in the details.
    /// </summary>
    public sealed partial class RenderWindow
    {
        private readonly CheckBox _workspaceOn = new CheckBox { IsChecked = false, ToolTip = "Çalışma alanı: her kolun ucunun eklemlerinin hareket sınırları içinde erişebildiği yerler, yüksekliğe göre renkli" };
        private (AnalysisResult? Of, Model3DGroup Model, string Legend)? _workspace;

        /// <summary>The arms' workspaces on or off (snapshots, scripts).</summary>
        public void SetWorkspace(bool on) => _workspaceOn.IsChecked = on;

        private void WorkspaceOverlay(Model3DGroup g, StringBuilder legend)
        {
            if (_workspaceOn.IsChecked != true || _result == null) return;
            if (_workspace is not { } w || !ReferenceEquals(w.Of, _result))
            {
                var (model, text) = BuildWorkspace();
                _workspace = w = (_result, model, text);
            }

            g.Children.Add(w.Model);
            if (w.Legend.Length > 0) legend.AppendLine(w.Legend);
        }

        private (Model3DGroup, string) BuildWorkspace()
        {
            var clouds = new List<(string Name, List<Vec3> Points, Vec3 Axis0, Vec3 Axis0Dir)>();
            var rng = new Random(7);
            foreach (var o in _world.Objects.Where(o => o.PartId == CellParts.ArmId))
            {
                // an industrial arm part: its own model's flange over its axes' limits, where it stands at the start
                var arm = CellGeometry.ModelOf(o);
                if (arm.Joints.Count == 0 || AnalysisRun.RecordedPose(_result!.Channels, o.Id, 0) is not { } pose) continue;
                var q = new double[arm.Joints.Count];
                var pts = new List<Vec3>(2400);
                for (int k = 0; k < 2400; k++)
                {
                    for (int j = 0; j < q.Length; j++)
                    {
                        var s = arm.Joints[j];
                        double lo = Math.Max(s.Min, -Math.PI * 2), hi = Math.Min(s.Max, Math.PI * 2);
                        q[j] = lo + rng.NextDouble() * (hi - lo);
                    }

                    pts.Add(pose.Position + pose.Orientation.Rotate(ArmKinematics.Forward(arm, q).P));
                }

                var axis = arm.Joints[0];
                clouds.Add((o.Name, pts, pose.Position + pose.Orientation.Rotate(axis.Point), pose.Orientation.Rotate(axis.Axis)));
            }

            // arms of servos and links: the longest chains (a chain inside a longer one is the same arm)
            var chains = new List<WorldArm>();
            foreach (var o in _world.Objects)
            {
                if (o.PartId == CellParts.ArmId) continue;
                WorldArm? arm;
                try
                {
                    arm = WorldArm.Build(_world, _scene.GeometryOf, o.Id);
                }
                catch (InvalidOperationException)
                {
                    continue;
                }

                if (arm == null || arm.ActuatedCount < 2) continue;
                chains.Add(arm);
            }

            foreach (var arm in chains.Where(a => !chains.Any(b => b != a && b.Path.Count > a.Path.Count && a.Path.All(b.Path.Contains))))
            {
                var reach = arm.Reach(new double[arm.Axes.Count], 1600);
                if (reach.Points.Count < 2) continue;
                var first = arm.Axes.First(x => x.Actuated).Spec;
                clouds.Add((_world.Find(arm.Path[^1])?.Name ?? arm.Path[^1], reach.Points, first.Point, first.Axis));
            }

            var group = new Model3DGroup();
            if (clouds.Count == 0) return (group, Shell.Lang.T("Çalışma alanı: dünyada eklemleri sürülen bir kol yok"));
            double zLo = clouds.SelectMany(c => c.Points).Min(p => p.Z), zHi = Math.Max(zLo + 1e-6, clouds.SelectMany(c => c.Points).Max(p => p.Z));
            var lines = new List<string>();
            foreach (var (name, pts, axis0, dir) in clouds)
            {
                // dots coloured by height, one mesh per band of colour
                var span = pts.Aggregate((Min: new Vec3(double.MaxValue, double.MaxValue, double.MaxValue), Max: new Vec3(double.MinValue, double.MinValue, double.MinValue)),
                    (a, p) => (new Vec3(Math.Min(a.Min.X, p.X), Math.Min(a.Min.Y, p.Y), Math.Min(a.Min.Z, p.Z)), new Vec3(Math.Max(a.Max.X, p.X), Math.Max(a.Max.Y, p.Y), Math.Max(a.Max.Z, p.Z))));
                double r = Math.Max(0.0006, Math.Min(0.006, (span.Max - span.Min).Length * 0.0025));
                var bands = new MeshGeometry3D[8];
                for (int k = 0; k < bands.Length; k++) bands[k] = new MeshGeometry3D();
                double near = double.MaxValue, far = 0;
                var d = dir.Length > 1e-9 ? dir.Normalized() : Vec3.UnitZ;
                foreach (var p in pts)
                {
                    int band = Math.Min(bands.Length - 1, (int)((p.Z - zLo) / (zHi - zLo) * bands.Length));
                    Ball(bands[band], p, r);
                    var off = p - axis0;
                    double radial = (off - d * off.Dot(d)).Length;
                    near = Math.Min(near, radial);
                    far = Math.Max(far, radial);
                }

                for (int k = 0; k < bands.Length; k++)
                {
                    if (bands[k].Positions.Count == 0) continue;
                    var c = LinePlot.Heat((k + 0.5) / bands.Length);
                    var m = new DiffuseMaterial(new SolidColorBrush(Color.FromArgb(0xC8, c.R, c.G, c.B)));
                    bands[k].Freeze();
                    group.Children.Add(new GeometryModel3D(bands[k], m));
                }

                lines.Add(name + " " + SiValue.Format(near, "m") + " … " + SiValue.Format(far, "m"));
            }

            group.Freeze();
            return (group, Shell.Lang.T("Çalışma alanı (ilk eksenden uzaklık)") + ": " + string.Join(" · ", lines));
        }
    }
}
