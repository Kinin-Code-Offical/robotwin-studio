using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [mate] An assembly's mates: the Bağ tool (H) picks faces, edges, axes or points on two parts and holds them in a relation
    /// (Pages/WorldPage.MatePanel.cs, Sandbox/WorldMates.cs); the inspector lists a part's mates with their offsets and the
    /// freedom they leave. A dragged part takes the parts mated to it along.
    /// </summary>
    public partial class WorldPage
    {
        /// <summary>What the last mate change came to (shown under the part's mates).</summary>
        private MateResult? _mateResult;

        private static string FeatureName(MateFeature f) => f.Kind switch
        {
            MateFeatureKind.Axis => "ekseni",
            MateFeatureKind.Point => "noktası",
            _ => "yüzü"
        };

        private static string MateName(MateKind k) => k switch
        {
            MateKind.Mate => "Yüz yüze",
            MateKind.Flush => "Aynı hiza",
            MateKind.Concentric => "Eş eksenli",
            MateKind.Coincident => "Çakışık",
            MateKind.Parallel => "Paralel",
            MateKind.Perpendicular => "Dik",
            MateKind.Distance => "Mesafe",
            MateKind.LimitDistance => "Mesafe sınırı",
            MateKind.LimitAngle => "Açı sınırı",
            MateKind.Symmetric => "Simetrik",
            MateKind.Width => "Genişlik",
            MateKind.Gear => "Dişli",
            _ => "Açı"
        };

        /// <summary>Where a feature is now in the world: its point and direction.</summary>
        private static (Vec3 P, Vec3 D) Where(WorldDocument w, MateFeature f)
        {
            var o = w.Find(f.Object)!;
            return (o.Pose.ToWorld(f.Origin), o.Pose.Orientation.Rotate(f.Direction).Normalized());
        }

        private void AddMate(WorldDocument world, MateKind kind, MateFeature a, MateFeature b, double value, double value2 = 0, MateFeature? c = null, MateFeature? d = null)
        {
            // Tried on a copy first: a contradicting mate leaves no step in the undo history.
            var trial = WorldDocument.FromJson(world.ToJson());
            var (_, tried) = WorldMates.Add(trial, kind, a.Clone(), b.Clone(), value, value2, c?.Clone(), d?.Clone());
            if (tried.State == MateState.Conflicting)
            {
                _mateResult = tried;
                W.Status = $"{MateName(kind)} eklenmedi: öteki bağlarla çelişiyor" + Names(trial, tried.Culprits);
                return;
            }

            MateResult? r = null;
            Edit(MateName(kind), () => r = WorldMates.Add(world, kind, a, b, value, value2, c, d).Result);
            _mateResult = r;
            if (r != null) W.Status = MateName(kind) + ": " + Describe(world, r, b.Object);
        }

        /// <summary>
        /// [palette] Checks every mate of the world on a copy (nothing moves): placed, how much freedom is left, or which mates
        /// repeat or contradict each other; said in the status bar.
        /// </summary>
        public void CheckMates()
        {
            if (World == null) return;
            int count = World.Mates?.Count ?? 0;
            if (count == 0)
            {
                W.Status = Shell.Lang.T("Bağ yok") + " (H)";
                return;
            }

            var copy = WorldDocument.FromJson(World.ToJson());
            var r = WorldMates.Solve(copy, explain: true);
            W.Status = $"Bağlar ({count}): " + Describe(copy, r);
        }

        /// <summary>After a drag: the mated parts follow the dragged one (and a fully placed one goes back). True when anything moved.</summary>
        private bool ResolveMates()
        {
            if (World?.Mates == null) return false;
            var before = World.Objects.ToDictionary(o => o.Id, o => (o.Pose.X, o.Pose.Y, o.Pose.Z, o.Pose.Roll, o.Pose.Pitch, o.Pose.Yaw));
            _mateResult = WorldMates.Solve(World, explain: false);
            return World.Objects.Any(o => before.TryGetValue(o.Id, out var p) && p != (o.Pose.X, o.Pose.Y, o.Pose.Z, o.Pose.Roll, o.Pose.Pitch, o.Pose.Yaw));
        }

        private static string Names(WorldDocument w, IEnumerable<string> ids)
        {
            var names = ids.Select(id => w.Mates?.FirstOrDefault(m => m.Id == id)).Where(m => m != null).Select(m => Label(w, m!)).ToList();
            return names.Count == 0 ? "" : ": " + string.Join(" · ", names);
        }

        private static string Label(WorldDocument w, WorldMate m) =>
            $"{MateName(m.Kind)} ({w.Find(m.A.Object)?.Name ?? m.A.Object} – {w.Find(m.B.Object)?.Name ?? m.B.Object})";

        /// <summary>The result in words; with a part, the freedom of the parts mated with it.</summary>
        private static string Describe(WorldDocument w, MateResult r, string? part = null)
        {
            int freedom = part != null && r.FreedomOf(part) is { } f ? f : r.Freedom;
            return r.State switch
            {
                MateState.Redundant => "başka bağları tekrarlıyor" + Names(w, r.Culprits),
                MateState.Conflicting => "bağlar çelişiyor" + Names(w, r.Culprits),
                _ when freedom == 0 => "parçalar tam yerleşti",
                _ => freedom == 1 ? "1 serbestlik kaldı" : $"{freedom} serbestlik kaldı"
            };
        }

        /// <summary>
        /// [montaj-ortami] A shaft in its hole: how it fits (clearance, transition, interference, by how much), read from
        /// the parts' meshes, and whether it can be where the mates put it (a blind hole's end, a shaft wider than its
        /// hole); a pair pressed in on purpose is marked so, and its interference is no longer reported.
        /// </summary>
        private void FitRows(WorldDocument world, WorldMate mate)
        {
            FitResult fit;
            try
            {
                var scene = new SceneGeometry(Scene);
                fit = AssemblyFit.Of(world, mate, new AssemblyGeometry { Body = scene.GeometryOf });
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException)
            {
                return;
            }

            // two holes on one axis, a boss under a hole: no shaft in it, nothing to say of a fit
            if (fit.Unknown && !mate.PressFit) return;
            if (!fit.Unknown)
            {
                string kind = fit.Kind switch { FitKind.Clearance => "Boşluklu", FitKind.Transition => "Geçiş", _ => "Sıkı" };
                string text = Shell.Lang.T(kind) + $" · {fit.AmountM * 1000:0.###} mm · Ø{fit.ShaftDiameterM * 1000:0.##} / Ø{fit.HoleDiameterM * 1000:0.##}";
                var line = Note(text);
                if (fit.Kind == FitKind.Interference && !mate.PressFit) line.SetResourceReference(TextBlock.ForegroundProperty, "B.Danger");
                else if (fit.Kind == FitKind.Clearance) line.SetResourceReference(TextBlock.ForegroundProperty, "B.Success");
                Inspector.Children.Add(line);
            }

            if (!fit.Unknown && !fit.ThroughOk && fit.Reason != null)
            {
                var why = Note(Shell.Lang.Current == "tr" ? fit.Reason : fit.ReasonEnglish ?? fit.Reason);
                why.SetResourceReference(TextBlock.ForegroundProperty, "B.Danger");
                Inspector.Children.Add(why);
            }

            var pressed = new CheckBox { Content = Shell.Lang.T("Bilerek sıkı geçme"), IsChecked = mate.PressFit, Style = (Style)FindResource("Switch"), Margin = new Thickness(0, 2, 0, 6) };
            pressed.Click += (_, _) => Edit(pressed.IsChecked == true ? "Sıkı geçme" : "Sıkı geçme kaldırıldı", () => mate.PressFit = pressed.IsChecked == true);
            Inspector.Children.Add(pressed);
        }

        /// <summary>The part's mates: each with its offset or angle to set, and a button to remove it; the freedom left.</summary>
        private void MatesSection(WorldDocument world, WorldObject o)
        {
            var mates = WorldMates.Of(world, o.Id).ToList();
            if (mates.Count == 0) return;
            Inspector.Children.Add(Caption($"Bağlar ({mates.Count})"));
            foreach (var m in mates)
            {
                var mate = m;
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                var del = new Button { Style = (Style)FindResource("Btn.Icon"), Width = 26, Height = 26, ToolTip = "Bağı sil", Content = new Theme.Icon { Data = (Geometry)FindResource("I.Delete"), Size = 13 } };
                del.Click += (_, _) => Edit("Bağ silindi", () =>
                {
                    world.Mates?.Remove(mate);
                    if (world.Mates is { Count: 0 }) world.Mates = null;
                    _mateResult = null;
                });
                DockPanel.SetDock(del, Dock.Right);
                row.Children.Add(del);
                var change = new Button { Style = (Style)FindResource("Btn.Icon"), Width = 26, Height = 26, ToolTip = "Bağı düzenle", Content = new Theme.Icon { Data = (Geometry)FindResource("I.Edit"), Size = 13 } };
                change.Click += (_, _) => EditMate(mate);   // [bag-duzenle] Pages/WorldPage.MatePanel.cs
                DockPanel.SetDock(change, Dock.Right);
                row.Children.Add(change);
                row.Children.Add(new TextBlock { Text = Label(world, mate), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                Inspector.Children.Add(row);
                if (mate.Kind is MateKind.Mate or MateKind.Flush or MateKind.Distance)
                    Inspector.Children.Add(NumberField("Öteleme (mm)", mate.Value * 1000, v => SetMateValue(world, mate, v / 1000), -1e5, 1e5, "0.###"));
                else if (mate.Kind == MateKind.Width)   // [mate-adv] SolidWorks' width by dimension: off the middle
                    Inspector.Children.Add(NumberField("Ortadan kayma (mm)", mate.Value * 1000, v => SetMateValue(world, mate, v / 1000), -1e5, 1e5, "0.###"));
                else if (mate.Kind == MateKind.Angle)
                    Inspector.Children.Add(NumberField("Açı (°)", mate.Value, v => SetMateValue(world, mate, v), 0, 180, "0.##"));
                else if (mate.Kind == MateKind.LimitDistance)   // [mate-limit] both ends
                {
                    Inspector.Children.Add(NumberField("Alt sınır (mm)", mate.Value * 1000, v => SetMateValue(world, mate, v / 1000), -1e5, 1e5, "0.###"));
                    Inspector.Children.Add(NumberField("Üst sınır (mm)", mate.Value2 * 1000, v => SetMateValue(world, mate, v / 1000, second: true), -1e5, 1e5, "0.###"));
                }
                else if (mate.Kind == MateKind.LimitAngle)
                {
                    Inspector.Children.Add(NumberField("Alt sınır (°)", mate.Value, v => SetMateValue(world, mate, v), 0, 180, "0.##"));
                    Inspector.Children.Add(NumberField("Üst sınır (°)", mate.Value2, v => SetMateValue(world, mate, v, second: true), 0, 180, "0.##"));
                }
                else if (mate.Kind == MateKind.Concentric) FitRows(world, mate);
                else if (mate.Kind == MateKind.Gear)
                {
                    Inspector.Children.Add(NumberField("Diş sayısı (ilk)", mate.Value, v => SetMateValue(world, mate, v), 1, 10000, "0"));
                    Inspector.Children.Add(NumberField("Diş sayısı (ikinci)", mate.Value2, v => SetMateValue(world, mate, v, second: true), 1, 10000, "0"));
                }
            }

            if (_mateResult != null) Inspector.Children.Add(Note(Describe(world, _mateResult, o.Id)));
            // [mate] What the mates leave becomes the joint the physics holds the part with.
            var (joint, why) = WorldMates.JointFor(world, o.Id);
            if (joint != null)
            {
                bool joined = world.Joints.Any(x => (x.ObjectA == o.Id && x.ObjectB == joint.ObjectB) || (x.ObjectB == o.Id && x.ObjectA == joint.ObjectB));
                string kind = joint.Kind switch { WorldJointKind.Hinge => "menteşe", WorldJointKind.Slider => "kızak", _ => "sabit" };
                if (!joined)
                    Inspector.Children.Add(Action($"Bağlardan eklem kur ({kind})", () => Edit($"{o.Name}: {kind} eklem kuruldu", () => world.Joints.Add(joint))));
            }
            else if (why != null) Inspector.Children.Add(Note("Eklem: " + why));

            Inspector.Children.Add(Action("Bağ ekle (H)", () => SetTool(WorldTool.Mate)));
        }

        /// <summary>
        /// [mate] The snapshot "mate": a block and a shaft placed by picking on screen as a user does (the table's top and
        /// the block's top, level 50 mm apart; the hub's round side and the shaft's, on one axis), the picks and the
        /// result in ROBOTWIN_SNAPSHOT_LOG.
        /// </summary>
        /// <summary>
        /// [mate-adv] The snapshot "mate-width": a tab dropped crooked between two walls, centred in the groove by a width
        /// mate and set on the floor by a flush one; a second block mirrored to the first across the middle plane.
        /// </summary>
        private void MateWidthSnapshot()
        {
            var w = new WorldDocument { Title = "Genişlik ve simetrik", IsAssembly = true };
            var floor = w.AddBody("box", 0.3, 0.2, 0.02, new WorldPose());
            floor.Name = "Taban";
            floor.Color = "#8A8F98";
            floor.IsStatic = true;
            var left = w.AddBody("box", 0.3, 0.02, 0.02, new WorldPose { Y = -0.04, Z = 0.02 });
            left.Name = "Sol duvar";
            left.IsStatic = true;
            var right = w.AddBody("box", 0.3, 0.02, 0.02, new WorldPose { Y = 0.04, Z = 0.02 });
            right.Name = "Sağ duvar";
            right.IsStatic = true;
            var tab = w.AddBody("box", 0.04, 0.03, 0.04, new WorldPose { X = 0.06, Y = 0.012, Z = 0.06, Yaw = 14 });
            tab.Name = "Tırnak";
            tab.Color = "#3B82C4";
            var twin = w.AddBody("box", 0.04, 0.03, 0.04, new WorldPose { X = -0.02, Y = -0.01, Z = 0.09, Yaw = -20 });
            twin.Name = "İkiz";
            twin.Color = "#2F9E6E";
            _main.NewWorld(w);
            OnShown();
            var world = World!;
            MateFeature F(WorldObject o, double x, double y, double z, double nx, double ny, double nz) =>
                new MateFeature { Object = o.Id, Kind = MateFeatureKind.Plane, X = x, Y = y, Z = z, DX = nx, DY = ny, DZ = nz };
            AddMate(world, MateKind.Width, F(left, 0, 0.01, 0, 0, 1, 0), F(tab, 0, -0.015, 0, 0, -1, 0), 0, 0, F(right, 0, -0.01, 0, 0, -1, 0), F(tab, 0, 0.015, 0, 0, 1, 0));
            AddMate(world, MateKind.Flush, F(floor, 0, 0, 0.01, 0, 0, 1), F(tab, 0, 0, 0.02, 0, 0, 1), 0.04);
            // the twin: the tab's left face mirrored across the plane x = 0 (the floor's middle), standing on the floor too
            AddMate(world, MateKind.Flush, F(floor, 0, 0, 0.01, 0, 0, 1), F(twin, 0, 0, 0.02, 0, 0, 1), 0.04);
            AddMate(world, MateKind.Symmetric, F(tab, -0.02, 0, 0, -1, 0, 0), F(twin, 0.02, 0, 0, 1, 0, 0), 0, 0, F(floor, 0, 0, 0, 1, 0, 0));
            Scene.FrameAll();
            Scene.Select(tab.Id);
            BuildInspector();
        }

        private void MateSnapshot()
        {
            var w = new WorldDocument { Title = "Bağlar", IsAssembly = true };
            var table = w.AddBody("box", 0.3, 0.2, 0.02, new WorldPose());
            table.Name = "Masa";
            table.IsStatic = true;
            var block = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = 0.06, Y = 0.03, Z = 0.12, Roll = 18, Pitch = 9, Yaw = 25 });
            block.Name = "Blok";
            var hub = w.AddBody("cylinder", 0.03, 0.03, 0.03, new WorldPose { X = -0.08, Y = 0.0, Z = 0.02 });
            hub.Name = "Göbek";
            hub.IsStatic = true;
            var shaft = w.AddBody("cylinder", 0.008, 0.008, 0.12, new WorldPose { X = -0.05, Y = -0.05, Z = 0.09, Roll = 30, Yaw = 20 });
            shaft.Name = "Mil";
            _main.NewWorld(w);
            OnShown();
            Scene.FrameAll();
            Scene.UpdateLayout();
            var world = World!;
            var log = new System.Text.StringBuilder();
            MateFeature? Pick(WorldObject o, Vec3 local, string what)
            {
                var at = o.Pose.ToWorld(local);
                if (Scene.ScreenOf(new Point3D(at.X, at.Y, at.Z)) is not { } screen || Scene.SpotAt(screen) is not { } hit)
                {
                    log.AppendLine($"{what}: ekranda bulunamadı");
                    return null;
                }

                var f = hit.Spot.Of(hit.Id);
                log.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0}: {1} {2} ({3:0.0000},{4:0.0000},{5:0.0000}) [beklenen nokta ({6:0.0000},{7:0.0000},{8:0.0000})]",
                    what, world.Find(hit.Id)?.Name, FeatureName(f), hit.Hit.X, hit.Hit.Y, hit.Hit.Z, at.X, at.Y, at.Z));
                return f;
            }

            var tableTop = Pick(table, new Vec3(0.09, -0.06, 0.02), "masanın üstü");
            var blockTop = Pick(block, new Vec3(0, 0, 0.05), "bloğun üstü");
            if (tableTop != null && blockTop != null) AddMate(world, MateKind.Flush, tableTop, blockTop, 0.05);
            log.AppendLine(string.Format(CultureInfo.InvariantCulture, "blok: ({0:0.0000},{1:0.0000},{2:0.0000}) r {3:0.##} p {4:0.##} y {5:0.##} · {6}",
                block.Pose.X, block.Pose.Y, block.Pose.Z, block.Pose.Roll, block.Pose.Pitch, block.Pose.Yaw, _mateResult == null ? "-" : Describe(world, _mateResult, block.Id)));
            var hubSide = Pick(hub, new Vec3(0, -0.015, 0.015), "göbeğin yanı");
            var shaftSide = Pick(shaft, new Vec3(0.004, 0, 0.06), "milin yanı");
            if (hubSide != null && shaftSide != null) AddMate(world, MateKind.Concentric, hubSide, shaftSide, 0);
            log.AppendLine(string.Format(CultureInfo.InvariantCulture, "mil: ({0:0.0000},{1:0.0000},{2:0.0000}) r {3:0.##} p {4:0.##} · {5}",
                shaft.Pose.X, shaft.Pose.Y, shaft.Pose.Z, shaft.Pose.Roll, shaft.Pose.Pitch, _mateResult == null ? "-" : Describe(world, _mateResult, shaft.Id)));
            Scene.Select(block.Id);
            BuildInspector();
            if (Environment.GetEnvironmentVariable("ROBOTWIN_SNAPSHOT_LOG") is { Length: > 0 } path) System.IO.File.AppendAllText(path, log.ToString());
        }

        /// <summary>A mate's offset or angle set: the parts follow; a value the other mates contradict is refused.</summary>
        private void SetMateValue(WorldDocument world, WorldMate mate, double value, bool second = false)
        {
            var trial = WorldDocument.FromJson(world.ToJson());
            var copy = trial.Mates!.First(m => m.Id == mate.Id);
            if (second) copy.Value2 = value;   // [mate-limit] a limit's other end
            else copy.Value = value;
            var tried = WorldMates.Solve(trial);
            if (tried.State == MateState.Conflicting)
            {
                W.Status = $"{MateName(mate.Kind)} değişmedi: öteki bağlarla çelişiyor" + Names(trial, tried.Culprits);
                BuildInspector();
                return;
            }

            Edit(MateName(mate.Kind) + " değişti", () =>
            {
                if (second) mate.Value2 = value;
                else mate.Value = value;
                _mateResult = WorldMates.Solve(world);
            });
        }
    }
}
