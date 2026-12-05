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
            menu.IsOpen = true;
        }

        /// <summary>
        /// [mount] Puts a part onto a horn / shaft the way it is screwed on in reality: its face lies flat on the output
        /// (just above the pivot along the axis) and, for a long part such as an arm, one end is over the pivot so the arm
        /// reaches out from it, on the side where the part already was; a compact part is centred on it. Its orientation
        /// is kept. Whatever is mounted on the part comes along.
        /// </summary>
        private void SnapToPort(string childId, string parentId, PortFrame pf)
        {
            var world = World;
            var child = world?.Find(childId);
            var parent = world?.Find(parentId);
            if (world == null || child == null || parent == null) return;
            var qp = parent.Pose.Orientation;
            var pivot = new Vec3(parent.Pose.X, parent.Pose.Y, parent.Pose.Z) + qp.Rotate(ToVec(pf.Pivot));
            var axis = qp.Rotate(ToVec(pf.Axis)).Normalized();
            var g = Scene.GeometryOf(child);
            var qc = child.Pose.Orientation;
            var centreLocal = (g.Min + g.Max) * 0.5;
            var half = (g.Max - g.Min) * 0.5;
            // The child's own axes in the world and its half sizes along them.
            var axes = new[] { (qc.Rotate(Vec3.UnitX), half.X), (qc.Rotate(Vec3.UnitY), half.Y), (qc.Rotate(Vec3.UnitZ), half.Z) };
            // Thickness along the output axis: the part rests on the pivot plane.
            double along = axes.Sum(a => Math.Abs(a.Item1.Dot(axis)) * a.Item2);
            // The longest of its axes across the output axis: an arm reaches out along it.
            var across = axes.Select(a => (Dir: (a.Item1 - axis * a.Item1.Dot(axis)), a.Item2)).Where(a => a.Dir.Length > 0.7).OrderByDescending(a => a.Item2).ToList();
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
            if (Math.Abs(dx) + Math.Abs(dy) + Math.Abs(dz) < 1e-6) return;
            Edit($"{child.Name}, {parent.Name} {pf.Label.ToLowerInvariant()}ne oturtuldu", () =>
            {
                world.MoveAssembly(child, dx, dy, dz);
            });
        }

        private void MakeJoint(string childId, string parentId, WorldJointKind kind, string port)
        {
            if (TryAttachReady(childId, parentId, kind, port)) return;   // [objs] snaps a ready wheel / propeller onto the shaft
            var world = World!;
            var child = world.Find(childId)!;
            var parent = world.Find(parentId)!;
            Edit($"{child.Name} → {parent.Name} bağlandı", () =>
            {
                world.Joints.RemoveAll(j => j.ObjectA == childId && j.Kind == WorldJointKind.Fixed && kind == WorldJointKind.Fixed);
                var pf = Scene.PortOf(parentId);
                var made = new WorldJoint
                {
                    Id = world.NextId("J"),
                    Kind = kind,
                    ObjectA = childId,
                    ObjectB = parentId,
                    PortB = port,
                    AnchorX = child.Pose.X,
                    AnchorY = child.Pose.Y,
                    AnchorZ = child.Pose.Z,
                    AxisX = pf?.Axis.X ?? 0,
                    AxisY = pf?.Axis.Y ?? 0,
                    AxisZ = pf?.Axis.Z ?? 1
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
