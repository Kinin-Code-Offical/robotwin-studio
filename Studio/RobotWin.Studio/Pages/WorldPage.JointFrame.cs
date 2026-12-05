using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [montaj-ortami] A hinge's or a slider's axis and point. Made with the joint tool on a part with no output (a bearing,
    /// a frame), a hinge took the world's up and the moving part's origin, so a pendulum turned about a vertical line and
    /// never swung, with nowhere to change it. Now a hinge turns about the moving part's own round axis or its thinnest
    /// side (a bar swings in its flat), at the middle of a small holder (a bearing, a pin) or else at the part's end
    /// nearest its holder; a slider runs along the part's longest side. The inspector shows the axis (X, Y, Z) and the
    /// point (mm) to set them.
    /// </summary>
    public partial class WorldPage
    {
        /// <summary>The axis and point a new hinge or slider between two parts takes (world, m).</summary>
        private (Vec3 Axis, Vec3 Anchor) MovingJointFrame(WorldObject child, WorldObject parent, WorldJointKind kind)
        {
            var gc = Scene.GeometryOf(child);
            var gp = Scene.GeometryOf(parent);
            var halfC = (gc.Max - gc.Min) * 0.5;
            var halfP = (gp.Max - gp.Min) * 0.5;
            var qc = child.Pose.Orientation;
            var centreC = child.Pose.Position + qc.Rotate((gc.Min + gc.Max) * 0.5);
            var centreP = parent.Pose.Position + parent.Pose.Orientation.Rotate((gp.Min + gp.Max) * 0.5);
            var sides = new[] { (Vec3.UnitX, halfC.X), (Vec3.UnitY, halfC.Y), (Vec3.UnitZ, halfC.Z) };
            var longest = sides.OrderByDescending(s => s.Item2).First();
            var longDir = qc.Rotate(longest.Item1).Normalized();
            if (kind == WorldJointKind.Slider) return (longDir, centreC);

            Vec3 axis = OwnAxis(child, halfC) is { } own ? qc.Rotate(own).Normalized()
                : OwnAxis(parent, halfP) is { } held ? parent.Pose.Orientation.Rotate(held).Normalized()
                : Vec3.UnitZ;
            double bigC = Math.Max(halfC.X, Math.Max(halfC.Y, halfC.Z)), bigP = Math.Max(halfP.X, Math.Max(halfP.Y, halfP.Z));
            Vec3 anchor;
            if (bigP <= bigC / 3)
            {
                anchor = centreP;   // a bearing or a pin: it turns in its middle
            }
            else
            {
                var e1 = centreC + longDir * longest.Item2;
                var e2 = centreC - longDir * longest.Item2;
                anchor = (e1 - centreP).Length <= (e2 - centreP).Length ? e1 : e2;
            }

            return (axis, anchor);
        }

        /// <summary>The inspector's rows of a hinge or a slider of this part: its axis (X, Y, Z) and its point (mm).</summary>
        private void JointFrameRows(WorldJoint j)
        {
            var axis = new Vec3(j.AxisX, j.AxisY, j.AxisZ);
            var row = new DockPanel { Margin = new Thickness(8, 0, 0, 4) };
            row.Children.Add(new TextBlock { Text = "Eksen", Foreground = (Brush)FindResource("B.TextSecondary"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            foreach (var (name, v) in new[] { ("X", Vec3.UnitX), ("Y", Vec3.UnitY), ("Z", Vec3.UnitZ) })
            {
                bool on = axis.Length > 1e-9 && Math.Abs(Math.Abs(axis.Normalized().Dot(v)) - 1) < 1e-6;
                var b = new ToggleButton { Content = name, IsChecked = on, Style = (Style)FindResource("Toggle.Tool"), Width = 28, Margin = new Thickness(2, 0, 0, 0) };
                Lang.SetKeep(b, true);
                var dir = v;
                b.Click += (_, _) => Edit(Lang.T("Eklemin ekseni") + ": " + name, () =>
                {
                    j.AxisX = dir.X;
                    j.AxisY = dir.Y;
                    j.AxisZ = dir.Z;
                });
                buttons.Children.Add(b);
            }

            DockPanel.SetDock(buttons, Dock.Right);
            row.Children.Insert(0, buttons);
            if (axis.Length > 1e-9) row.ToolTip = string.Format(CultureInfo.CurrentCulture, "{0:0.###}, {1:0.###}, {2:0.###}", j.AxisX, j.AxisY, j.AxisZ);
            Inspector.Children.Add(row);
            var point = Vector3Row("Nokta (mm) X · Y · Z", j.AnchorX * 1000, j.AnchorY * 1000, j.AnchorZ * 1000, (x, y, z) => Edit(Lang.T("Eklemin noktası değişti"), () =>
            {
                j.AnchorX = x / 1000;
                j.AnchorY = y / 1000;
                j.AnchorZ = z / 1000;
            }));
            if (point is FrameworkElement fe) fe.Margin = new Thickness(8, 0, 0, 6);
            Inspector.Children.Add(point);
        }

        /// <summary>
        /// --snapshot --page world --fault hinge-frame: the pendulum template's hinge taken away and made again with the
        /// joint tool's Hinge, as a user does: it turns about the bar's flat side (y) at the bearing's middle, as the
        /// template's; the world is saved beside the picture (to run it headless), the bar shown in the inspector.
        /// </summary>
        private void HingeFrameSnapshot()
        {
            var w = Examples.WorldTemplates.Find("sarkac")!.Build();
            var hinge = w.Joints.First(j => j.Kind == WorldJointKind.Hinge);
            var want = new Vec3(hinge.AnchorX, hinge.AnchorY, hinge.AnchorZ);
            w.Joints.Remove(hinge);
            _main.NewWorld(w);
            OnShown();
            var world = World!;
            var arm = world.Find(hinge.ObjectA)!;
            var bearing = world.Find(hinge.ObjectB!)!;
            Scene.Select(arm.Id);
            MakeJoint(arm.Id, bearing.Id, WorldJointKind.Hinge, string.Empty);
            var made = world.Joints.FirstOrDefault(j => j.Kind == WorldJointKind.Hinge && j.ObjectA == arm.Id);
            var log = new System.Text.StringBuilder();
            int failures = 0;
            void Check(string what, bool ok, string detail)
            {
                if (!ok) failures++;
                log.AppendLine((ok ? "OK   " : "FAIL ") + what + " — " + detail);
            }

            Check("menteşe kuruldu", made != null, made == null ? "yok" : made.Id);
            if (made != null)
            {
                Check("eksen lamanın ince yanı (y)", Math.Abs(Math.Abs(made.AxisY) - 1) < 1e-6, string.Format(CultureInfo.InvariantCulture, "({0:0.###}, {1:0.###}, {2:0.###})", made.AxisX, made.AxisY, made.AxisZ));
                var at = new Vec3(made.AnchorX, made.AnchorY, made.AnchorZ);
                Check("nokta yatağın ortası", (at - want).Length < 0.001, string.Format(CultureInfo.InvariantCulture, "({0:0.#}, {1:0.#}, {2:0.#}) mm, şablon ({3:0.#}, {4:0.#}, {5:0.#}) mm", at.X * 1000, at.Y * 1000, at.Z * 1000, want.X * 1000, want.Y * 1000, want.Z * 1000));
            }

            Scene.Select(arm.Id);
            BuildInspector();
            log.AppendLine(failures == 0 ? "TÜMÜ GEÇTİ" : failures + " HATA");
            if (App.SnapshotPath != null)
            {
                System.IO.File.WriteAllText(System.IO.Path.ChangeExtension(App.SnapshotPath, ".txt"), log.ToString());
                world.Save(System.IO.Path.ChangeExtension(App.SnapshotPath, WorldDocument.Extension));
            }
        }
    }
}
