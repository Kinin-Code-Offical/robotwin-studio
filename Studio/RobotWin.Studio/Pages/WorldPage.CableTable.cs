using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Examples;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Simulation;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Pages
{
    public partial class WorldPage
    {
        // ================================================================ cables and joints

        private static string CableColor(string a, string b)
        {
            string s = (a + " " + b).ToUpperInvariant();
            if (s.Contains("GND") || s.EndsWith(" -", StringComparison.Ordinal) || s.StartsWith("- ", StringComparison.Ordinal) || s.Contains(".-") || s.Contains("V-")) return "#1F1F23";
            if (s.Contains("5V") || s.Contains("VCC") || s.Contains("V+") || s.Contains("VIN") || s.Contains("+") || s.Contains("3V3") || s.Contains("VBAT")) return "#E5484D";
            if (s.Contains("SDA")) return "#3E7CC8";
            if (s.Contains("SCL")) return "#F2D04B";
            return "#F2A33B";
        }

        private void AddCable(CableEnd a, CableEnd b)
        {
            var world = World;
            if (world == null) return;
            if (world.Cables.Any(c => (c.A.ToString() == a.ToString() && c.B.ToString() == b.ToString()) || (c.A.ToString() == b.ToString() && c.B.ToString() == a.ToString())))
            {
                W.Status = "Bu iki pin zaten kabloyla bağlı";
                return;
            }

            var oa = world.Find(a.ObjectId);
            var ob = world.Find(b.ObjectId);
            bool power = oa?.PartId == "dc-motor" || ob?.PartId == "dc-motor" || oa?.PartId == "battery" || ob?.PartId == "battery";
            Edit($"Kablo: {oa?.Name} {a.Pin} → {ob?.Name} {b.Pin}", () => world.Connect(a, b, power ? 22 : 24, CableColor(a.Pin, b.Pin)));
        }

        private void OnJointTarget(string targetId)
        {
            var world = World;
            if (world == null) return;
            var source = Scene.Selected;
            if (source == null)
            {
                Scene.Select(targetId);
                W.Status = "Takılacak nesne seçildi";
                return;
            }

            if (source == targetId)
            {
                W.Status = "Bir nesne kendine bağlanamaz";
                return;
            }

            var target = world.Find(targetId)!;
            var menu = new ContextMenu();
            var port = Scene.PortOf(targetId);
            if (port is { } pf)
            {
                // [mount] Usually wanted: the part's end sits on the horn / shaft, flat against it, and turns with it.
                // [no-explanations] what it does in a few words, in the language in use (it stood in Turkish with a sentence)
                string at = Lang.Name(target.Name) + " · " + Lang.T(pf.Label) + ": ";
                var snapItem = new MenuItem { Header = at + Lang.T("ucunu oturt"), FontWeight = FontWeights.SemiBold };
                Lang.SetKeep(snapItem, true);
                snapItem.Click += (_, _) =>
                {
                    SnapToPort(source, targetId, pf);
                    MakeJoint(source, targetId, WorldJointKind.Fixed, pf.Name);
                };
                menu.Items.Add(snapItem);
                var portItem = new MenuItem { Header = at + Lang.T("olduğu yerde sabitle") };
                Lang.SetKeep(portItem, true);
                portItem.Click += (_, _) => MakeJoint(source, targetId, WorldJointKind.Fixed, pf.Name);
                menu.Items.Add(portItem);
            }

            // [no-explanations] the joints by their names; what each does is in the docs
            var fixedItem = new MenuItem { Header = Lang.Name(target.Name) + " · " + Lang.T("gövdesine sabitle") };
            Lang.SetKeep(fixedItem, true);
            fixedItem.Click += (_, _) => MakeJoint(source, targetId, WorldJointKind.Fixed, string.Empty);
            menu.Items.Add(fixedItem);
            var hinge = new MenuItem { Header = "Menteşe" };
            hinge.Click += (_, _) => MakeJoint(source, targetId, WorldJointKind.Hinge, string.Empty);
            menu.Items.Add(hinge);
            var slider = new MenuItem { Header = "Kızak" };
            slider.Click += (_, _) => MakeJoint(source, targetId, WorldJointKind.Slider, string.Empty);
            menu.Items.Add(slider);
            // [d6] Unity's character and configurable joints
            var character = new MenuItem { Header = "Karakter eklemi" };
            character.Click += (_, _) => MakeJoint(source, targetId, WorldJointKind.Character, string.Empty);
            menu.Items.Add(character);
            var configurable = new MenuItem { Header = "Yapılandırılabilir eklem" };
            configurable.Click += (_, _) => MakeJoint(source, targetId, WorldJointKind.Configurable, string.Empty);
            menu.Items.Add(configurable);
            OpenAtPointer(menu);
        }

        /// <summary>
        /// A menu a pick brings up (a joint's or a mate's), opened at the pointer once the click that picked is over: opened
        /// inside the click (the view's mouse-down, a tree row's mouse-up) it lost the mouse to it, and its first choice
        /// was ignored.
        /// </summary>
        private void OpenAtPointer(ContextMenu menu, Action? opened = null)
        {
            menu.PlacementTarget = this;
            menu.Placement = PlacementMode.MousePoint;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                menu.IsOpen = true;
                opened?.Invoke();
            }), System.Windows.Threading.DispatcherPriority.Background);
        }

        /// <summary>
        /// [mount] Puts a part onto a horn / shaft the way it is screwed on in reality: its face lies flat on the output
        /// (just above the pivot along the axis) and, for a long part such as an arm, one end is over the pivot so the arm
        /// reaches out from it, on the side where the part already was; a compact part is centred on it. [montaj-ortami]
        /// A part is first turned so its own axis runs along the output's: a wheel's or a gear's turning axis, a plate's
        /// thinnest side (a wheel lying flat beside a motor stayed flat, its shaft horizontal, and never turned). An arm
        /// already flat on a horn is not turned. Whatever is mounted on the part comes along, as one undo step.
        /// </summary>
        private void SnapToPort(string childId, string parentId, PortFrame pf)
        {
            var world = World;
            var child = world?.Find(childId);
            var parent = world?.Find(parentId);
            if (world == null || child == null || parent == null) return;
            Edit($"{child.Name}, {parent.Name} {pf.Label.ToLowerInvariant()}ne oturtuldu", () => SeatOnPort(world, child, parent, pf));
        }

        /// <summary>The part's own axis to lay along an output: a round part's turning axis, else a plate's thinnest side; null for a block.</summary>
        private static Vec3? OwnAxis(WorldObject o, Vec3 half)
        {
            if (WorldMates.AxisOf(o) is { } axis) return axis.Direction.Normalized();
            var sizes = new[] { (Vec3.UnitX, half.X), (Vec3.UnitY, half.Y), (Vec3.UnitZ, half.Z) };
            for (int k = 0; k < 3; k++)
            {
                // round: the other two sides alike (a wheel 65 × 65 × 26 turns about its 26)
                var (s1, s2) = (sizes[(k + 1) % 3].Item2, sizes[(k + 2) % 3].Item2);
                if (Math.Abs(s1 - s2) <= 0.05 * Math.Max(s1, s2) && Math.Abs(sizes[k].Item2 - s1) > 0.15 * s1) return sizes[k].Item1;
            }

            var thin = sizes.OrderBy(x => x.Item2).ToList();
            return thin[0].Item2 < 0.6 * thin[1].Item2 ? thin[0].Item1 : null;   // a plate lies flat on it
        }

        private void SeatOnPort(WorldDocument world, WorldObject child, WorldObject parent, PortFrame pf)
        {
            var qp = parent.Pose.Orientation;
            var pivot = new Vec3(parent.Pose.X, parent.Pose.Y, parent.Pose.Z) + qp.Rotate(ToVec(pf.Pivot));
            var axis = qp.Rotate(ToVec(pf.Axis)).Normalized();
            var g = Scene.GeometryOf(child);
            var centreLocal = (g.Min + g.Max) * 0.5;
            var half = (g.Max - g.Min) * 0.5;

            // turned first: its own axis along the output's (the nearer way round)
            if (OwnAxis(child, half) is { } own)
            {
                var a = child.Pose.Orientation.Rotate(own).Normalized();
                var want = a.Dot(axis) >= 0 ? axis : -axis;
                double angle = Math.Acos(Math.Max(-1, Math.Min(1, a.Dot(want))));
                if (angle > 2 * Math.PI / 180)
                {
                    var turnAxis = a.Cross(want);
                    if (turnAxis.Length < 1e-9) turnAxis = Math.Abs(a.Dot(Vec3.UnitX)) < 0.9 ? a.Cross(Vec3.UnitX) : a.Cross(Vec3.UnitY);
                    var middle = new Vec3(child.Pose.X, child.Pose.Y, child.Pose.Z) + child.Pose.Orientation.Rotate(centreLocal);
                    world.RotateAssembly(child, Quat.FromAxisAngle(turnAxis.Normalized(), angle), middle);
                }
            }

            var qc = child.Pose.Orientation;
            // The child's own axes in the world and its half sizes along them.
            var axes = new[] { (qc.Rotate(Vec3.UnitX), half.X), (qc.Rotate(Vec3.UnitY), half.Y), (qc.Rotate(Vec3.UnitZ), half.Z) };
            // Thickness along the output axis: the part rests on the pivot plane.
            double along = axes.Sum(x => Math.Abs(x.Item1.Dot(axis)) * x.Item2);
            // The longest of its axes across the output axis: an arm reaches out along it.
            var across = axes.Select(x => (Dir: (x.Item1 - axis * x.Item1.Dot(axis)), x.Item2)).Where(x => x.Dir.Length > 0.7).OrderByDescending(x => x.Item2).ToList();
            var centreNow = new Vec3(child.Pose.X, child.Pose.Y, child.Pose.Z) + qc.Rotate(centreLocal);
            var centre = pivot + axis * (along + 0.0002);
            if (across.Count >= 2 && across[0].Item2 > 1.6 * across[1].Item2)
            {
                var d = across[0].Dir.Normalized();
                if ((centreNow - pivot).Dot(d) < 0) d = -d;
                double reach = Math.Max(0, across[0].Item2 - Math.Min(across[1].Item2, 0.008));   // the end overlaps the horn by up to 8 mm
                centre += d * reach;
            }

            var target = centre - qc.Rotate(centreLocal);
            double dx = target.X - child.Pose.X, dy = target.Y - child.Pose.Y, dz = target.Z - child.Pose.Z;
            if (Math.Abs(dx) + Math.Abs(dy) + Math.Abs(dz) >= 1e-6) world.MoveAssembly(child, dx, dy, dz);
        }

        private void MakeJoint(string childId, string parentId, WorldJointKind kind, string port)
        {
            if (TryAttachReady(childId, parentId, kind, port)) return;   // [objs] snaps a ready wheel / propeller onto the shaft
            var world = World!;
            var child = world.Find(childId)!;
            var parent = world.Find(parentId)!;
            // [montaj-ortami] a part is fixed to one part: an earlier fixing of it gives way, and the status says so
            var replaced = kind == WorldJointKind.Fixed
                ? world.Joints.Where(j => j.ObjectA == childId && j.Kind == WorldJointKind.Fixed && j.ObjectB != parentId).Select(j => world.Find(j.ObjectB ?? string.Empty)?.Name).Where(n => n != null).ToList()
                : new List<string?>();
            var portFrame = Scene.PortOf(parentId);
            // [montaj-ortami] a hinge or a slider on a part with no output: the moving part's own axis and pivot, not the world's up
            (Vec3 Axis, Vec3 Anchor)? frame = portFrame == null && kind is WorldJointKind.Hinge or WorldJointKind.Slider ? MovingJointFrame(child, parent, kind) : null;
            string status = Lang.Name(child.Name) + " → " + Lang.Name(parent.Name) + " " + Lang.T("bağlandı");
            if (replaced.Count > 0) status += " · " + string.Join(", ", replaced.Select(n => Lang.Name(n!))) + " " + Lang.T("bağı çözüldü");
            Edit(status, () =>
            {
                world.Joints.RemoveAll(j => j.ObjectA == childId && j.Kind == WorldJointKind.Fixed && kind == WorldJointKind.Fixed);
                var pf = portFrame;
                var made = new WorldJoint
                {
                    Id = world.NextId("J"),
                    Kind = kind,
                    ObjectA = childId,
                    ObjectB = parentId,
                    PortB = port,
                    AnchorX = frame?.Anchor.X ?? child.Pose.X,
                    AnchorY = frame?.Anchor.Y ?? child.Pose.Y,
                    AnchorZ = frame?.Anchor.Z ?? child.Pose.Z,
                    AxisX = frame?.Axis.X ?? pf?.Axis.X ?? 0,
                    AxisY = frame?.Axis.Y ?? pf?.Axis.Y ?? 0,
                    AxisZ = frame?.Axis.Z ?? pf?.Axis.Z ?? 1
                };
                if (kind == WorldJointKind.Character)
                {
                    // [d6] Unity's defaults: twist −20° … 70°, swings 40°
                    made.Lower = WorldPhysics.CharacterLowTwist;
                    made.Upper = WorldPhysics.CharacterHighTwist;
                    made.SwingLimit1 = made.SwingLimit2 = WorldPhysics.CharacterSwing;
                }
                else if (kind == WorldJointKind.Configurable)
                {
                    // [d6] as Unity makes one: every axis free until set
                    made.MotionX = made.MotionY = made.MotionZ = AxisMotion.Free;
                    made.AngularMotionX = made.AngularMotionY = made.AngularMotionZ = AxisMotion.Free;
                }

                world.Joints.Add(made);
            });
            SetTool(WorldTool.Select);
            Scene.Select(childId);
        }
    }
}
