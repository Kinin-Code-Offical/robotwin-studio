using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Robotics;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Simulation;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [arm] Robot cell on the world page: the "Robot hücresi" palette, the teach pendant of an
    /// arm (run/pause/step/stop, speed override, joint and Cartesian jog, teaching points,
    /// program editor), tool/conveyor/light-curtain panels and their live readouts.
    /// WorldPage.xaml.cs only calls <see cref="CellPalette"/>, <see cref="CellSection"/> and <see cref="UpdateCellLive"/>.
    /// </summary>
    public partial class WorldPage
    {
        private TextBlock? _cellStatus;
        private string? _cellObject;
        private double _jogStep = 5;


        // ================================================================ palette

        private void CellPalette()
        {
            Palette.Children.Add(Caption("Robot hücresi"));
            Palette.Children.Add(Tip("Endüstriyel kollar, tutucular, konveyör, ışık perdesi, palet ve çit. Bir kol seçiliyken eklenen tutucu/vantuz otomatik olarak kolun flanşına takılır."));
            foreach (var p in Lib.Presets.Where(x => x.Category == CellParts.Category))
            {
                var id = p.Id;
                Palette.Children.Add(PresetRow(p.Name, null, id, () => AddCellPart(id)));
            }

            Palette.Children.Add(Action("Hazır şablon: Fabrika hücresi", () => _main.NewWorld(FactoryCell.Build()),
                "Konveyör + 6 eksenli kol + vakum + palet + ışık perdesi + çit, programı yüklü ve kablolu.", primary: false));
        }

        private void AddCellPart(string presetId)
        {
            EnsureWorld();
            var world = World!;
            var preset = Lib.FindPreset(presetId);
            if (preset == null) return;
            var selected = world.Find(Scene.Selected);
            WorldObject? added = null;
            Edit("Eklendi", () =>
            {
                var pose = NewPose();
                if (preset.PartId == CellParts.ArmId && selected?.PartId == CellParts.PedestalId)
                {
                    // On top of the selected pedestal.
                    var h = CellGeometry.For(selected)!;
                    pose = new WorldPose { X = selected.Pose.X, Y = selected.Pose.Y, Z = selected.Pose.Z + h.Max.Z, Yaw = selected.Pose.Yaw };
                }

                added = world.AddComponent(Lib, presetId, pose);
                added.Name = Shell.Lang.T(added.Name);   // [lang]
                Examples.WorldTemplate.Program(added);
                added.IsStatic = !CellParts.IsTool(preset.PartId);
                if (CellParts.IsTool(preset.PartId) && selected?.PartId == CellParts.ArmId)
                {
                    world.Joints.RemoveAll(j => j.ObjectB == selected.Id && j.PortB == "flange");
                    world.Joints.Add(new WorldJoint { Id = world.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = added.Id, ObjectB = selected.Id, PortB = "flange" });
                    CellGeometry.SeatTools(world, selected);
                }
            });
            if (added != null)
            {
                Scene.Select(added.Id);
                W.Status = $"{added.Name} eklendi";
            }
        }

        // ================================================================ inspector

        private void CellSection(WorldDocument world, WorldObject o)
        {
            _cellStatus = null;
            _cellObject = null;
            if (o.Kind != WorldObjectKind.Component || !CellParts.IsCellPart(o.PartId)) return;
            _cellObject = o.Id;
            switch (o.PartId)
            {
                case CellParts.ArmId:
                    ArmPendant(world, o);
                    break;
                case CellParts.GripperId:
                case CellParts.VacuumId:
                    ToolPanel(world, o);
                    break;
                case CellParts.ConveyorId:
                    ConveyorPanel(o);
                    break;
                case CellParts.CurtainId:
                    CurtainPanel(o);
                    break;
                case CellParts.ModbusIoId:
                    Inspector.Children.Add(Caption(ParamsOf(o).TryGetValue("bus", out var mbBus) && mbBus.Trim() == "rtu" ? "Modbus RTU" : "Modbus TCP"));
                    StatusBlock();
                    break;
                case CellParts.PhotoId:
                    Inspector.Children.Add(Caption("Fotoelektrik sensör"));
                    StatusBlock();
                    break;
                case CellParts.LimitId:
                    Inspector.Children.Add(Caption("Sınır anahtarı"));
                    StatusBlock();
                    break;
                case CellParts.CylinderId:
                    Inspector.Children.Add(Caption("Pnömatik silindir"));
                    StatusBlock();
                    break;
                case CellParts.RotaryId:   // [d9-8]
                    Inspector.Children.Add(Caption("Döner aktüatör"));
                    StatusBlock();
                    break;
                case CellParts.CompressorId:
                    Inspector.Children.Add(Caption("Kompresör"));
                    StatusBlock();
                    break;
                case CellParts.HydraulicCylinderId:
                    Inspector.Children.Add(Caption("Hidrolik silindir"));
                    StatusBlock();
                    break;
                case CellParts.HydraulicUnitId:
                    Inspector.Children.Add(Caption("Hidrolik ünite"));
                    StatusBlock();
                    break;
                case CellParts.PlcId:
                    PlcPanel(o);   // [plc] Pages/WorldPage.Plc.cs
                    break;
                default:
                    return;
            }

            UpdateCellLive();
        }

        private TextBlock StatusBlock()
        {
            var t = new TextBlock
            {
                FontFamily = (FontFamily)FindResource("F.Mono"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)FindResource("B.Text"),
                Margin = new Thickness(0, 2, 0, 8)
            };
            var border = new Border
            {
                Background = (Brush)FindResource("B.Raised"),
                BorderBrush = (Brush)FindResource("B.Border"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 6, 8, 2),
                Margin = new Thickness(0, 0, 0, 8),
                Child = t
            };
            Inspector.Children.Add(border);
            _cellStatus = t;
            return t;
        }

        private Button Small(string text, Action click, string? tip = null, bool primary = false)
        {
            var b = new Button { Content = text, Margin = new Thickness(0, 0, 4, 4), Padding = new Thickness(8, 3, 8, 3), ToolTip = tip, MinWidth = 34 };
            if (primary) b.Style = (Style)FindResource("Btn.Primary");
            b.Click += (_, _) => click();
            return b;
        }

        private ArmReading? LiveArm(string id) => _session.Engine?.Arms.Of(id);

        private void ArmPendant(WorldDocument world, WorldObject o)
        {
            var model = CellGeometry.ModelOf(o);
            Inspector.Children.Add(Caption("Öğretme paneli"));
            Inspector.Children.Add(Note($"{model.Name} · erişim {model.Reach * 1000:0} mm · anma yükü {model.RatedPayload:0.##} kg"));
            StatusBlock();

            // ---- tool on the flange
            var mount = world.Joints.FirstOrDefault(j => j.ObjectB == o.Id && j.PortB == "flange");
            var tool = mount != null ? world.Find(mount.ObjectA) : null;
            if (tool == null)
            {
                Inspector.Children.Add(Note("Flanşta takım yok."));
                foreach (var t in world.Objects.Where(x => CellParts.IsTool(x.PartId) && !world.Joints.Any(j => j.ObjectA == x.Id)))
                {
                    var tt = t;
                    Inspector.Children.Add(Action($"'{t.Name}' takımını flanşa tak", () => Edit($"{tt.Name} flanşa takıldı", () =>
                    {
                        world.Joints.Add(new WorldJoint { Id = world.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = tt.Id, ObjectB = o.Id, PortB = "flange" });
                        CellGeometry.SeatTools(world, o);
                    })));
                }
            }

            // ---- program control
            var run = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
            run.Children.Add(Small("▶ Başlat", () =>
            {
                void Start()
                {
                    _session.Engine?.Arms.Start(o.Id);
                    UpdateCellLive();
                }

                if (_session.State == SimState.Stopped) Run(Start);
                else Start();
            }, null, true));
            run.Children.Add(Small("⏸ Duraklat", () => _session.Engine?.Arms.Pause(o.Id)));
            run.Children.Add(Small("Adım", () =>
            {
                if (_session.State == SimState.Stopped) Run(() => _session.Engine?.Arms.Step(o.Id));
                else _session.Engine?.Arms.Step(o.Id);
            }));
            run.Children.Add(Small("■ Durdur", () => _session.Engine?.Arms.Stop(o.Id)));
            run.Children.Add(Small("Sıfırla", () => _session.Engine?.Arms.Reset(o.Id)));
            Inspector.Children.Add(run);

            var loop = new CheckBox { Content = "Döngü", IsChecked = CellParts.Flag(ParamsOf(o), "loop", true), Style = (Style)FindResource("Switch"), Margin = new Thickness(0, 2, 0, 6) };
            loop.Click += (_, _) =>
            {
                bool v = loop.IsChecked == true;
                if (_session.Engine is { } engine) engine.Arms.SetLoop(o.Id, v);
                else Edit("Döngü değişti", () => o.Parameters["loop"] = v ? "true" : "false");
            };
            Inspector.Children.Add(loop);

            var speed = new Slider { Minimum = 1, Maximum = 100, Value = CellParts.Num(ParamsOf(o), "override", 100), TickFrequency = 5, IsSnapToTickEnabled = true, Margin = new Thickness(0, 0, 0, 2) };
            var speedText = new TextBlock { Text = $"Hız ayarı: %{speed.Value:0}", Foreground = (Brush)FindResource("B.TextSecondary") };
            speed.ValueChanged += (_, _) =>
            {
                speedText.Text = $"Hız ayarı: %{speed.Value:0}";
                _session.Engine?.Arms.SetOverride(o.Id, speed.Value / 100);
            };
            speed.PreviewMouseUp += (_, _) =>
            {
                if (LiveArm(o.Id) == null) Edit("Hız ayarı değişti", () => o.Parameters["override"] = speed.Value.ToString("0", Inv));
            };
            Inspector.Children.Add(speedText);
            var speedRow = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            var speedBox = RobotWin.Studio.Theme.SliderInput.Create(speed, "0", " %", committed: () =>   // [slider-input]
            {
                if (LiveArm(o.Id) == null) Edit("Hız ayarı değişti", () => o.Parameters["override"] = speed.Value.ToString("0", Inv));
            }, width: 64);
            DockPanel.SetDock(speedBox, Dock.Right);
            speedRow.Children.Add(speedBox);
            speed.Margin = new Thickness(0);
            speed.VerticalAlignment = VerticalAlignment.Center;
            speedRow.Children.Add(speed);
            Inspector.Children.Add(speedRow);

            // ---- jog
            Inspector.Children.Add(Caption("Elle hareket (jog)"));
            var step = new ComboBox { Margin = new Thickness(0, 0, 0, 6) };
            foreach (var (label, value) in new[] { ("İnce · 1° / 1 mm", 1.0), ("Orta · 5° / 10 mm", 5.0), ("Kaba · 15° / 50 mm", 15.0) })
            {
                step.Items.Add(new ComboBoxItem { Content = label, Tag = value, IsSelected = Math.Abs(value - _jogStep) < 1e-9 });
            }

            step.SelectionChanged += (_, _) =>
            {
                if (step.SelectedItem is ComboBoxItem it) _jogStep = (double)it.Tag;
            };
            Inspector.Children.Add(Labeled("Adım", step));
            var joints = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 4) };
            for (int i = 0; i < model.Dof; i++)
            {
                int k = i;
                var spec = model.Joints[i];
                var cell = new Grid { Margin = new Thickness(0, 0, i % 3 == 2 ? 0 : 6, 0) };   // the two buttons share what the name leaves: in a narrow panel neither is cut
                foreach (var width in new[] { new GridLength(20), new GridLength(1, GridUnitType.Star), new GridLength(1, GridUnitType.Star) }) cell.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
                cell.Children.Add(new TextBlock { Text = spec.Name, Margin = new Thickness(0, 0, 0, 4), VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("B.TextSecondary") });
                Key(1, "−", -1, $"{spec.Name} eksi yönde");
                Key(2, "+", +1, $"{spec.Name} artı yönde");
                joints.Children.Add(cell);

                void Key(int column, string sign, double way, string tip)
                {
                    var key = Small(sign, () => JogJoint(o, k, way), tip);
                    key.MinWidth = 0;
                    key.Padding = new Thickness(0, 3, 0, 3);
                    if (column == 2) key.Margin = new Thickness(0, 0, 0, 4);
                    Grid.SetColumn(key, column);
                    cell.Children.Add(key);
                }
            }

            Inspector.Children.Add(joints);
            var cart = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 6) };
            foreach (var (label, d, rz) in new[]
            {
                ("X−", new Vec3(-1, 0, 0), 0.0), ("X+", new Vec3(1, 0, 0), 0.0), ("Y−", new Vec3(0, -1, 0), 0.0), ("Y+", new Vec3(0, 1, 0), 0.0),
                ("Z−", new Vec3(0, 0, -1), 0.0), ("Z+", new Vec3(0, 0, 1), 0.0), ("Rz−", Vec3.Zero, -1.0), ("Rz+", Vec3.Zero, 1.0)
            })
            {
                var dd = d;
                double rr = rz;
                cart.Children.Add(Small(label, () => JogCartesian(o, dd, rr)));
            }

            Inspector.Children.Add(cart);
            var toolRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            toolRow.Children.Add(Small("Kavra / vakum aç", () => _session.Engine?.Arms.SetTool(o.Id, true)));
            toolRow.Children.Add(Small("Bırak", () => _session.Engine?.Arms.SetTool(o.Id, false)));
            toolRow.Children.Add(Small("Başlangıç pozuna dön", () => _session.Engine?.Arms.MoveJ(o.Id, CellGeometry.StartJoints(o), 0.3)));
            Inspector.Children.Add(toolRow);

            // ---- teach points
            Inspector.Children.Add(Caption("Nokta öğret"));
            o.Parameters.TryGetValue("points", out var pointsText);
            var name = new TextBox { Text = ArmProgram.NextPointName(pointsText), Margin = new Thickness(0, 0, 0, 4) };
            Inspector.Children.Add(Labeled("Nokta adı", name));
            var teach = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
            teach.Children.Add(Small("Eksen konumunu kaydet", () => TeachPoint(o, name.Text, false), "J(...) : eksen açıları"));
            teach.Children.Add(Small("TCP'yi kaydet (kartezyen)", () => TeachPoint(o, name.Text, true), "C(x, y, z, rx, ry, rz) : taban ekseninde mm ve derece"));
            teach.Children.Add(Small("Noktaya git", () => GoToPoint(o, name.Text)));
            Inspector.Children.Add(teach);

            // ---- program
            Inspector.Children.Add(Caption("Program"));
            var points = Editor(pointsText ?? string.Empty, 90);
            o.Parameters.TryGetValue("program", out var programText);
            var program = Editor(programText ?? string.Empty, 200);
            Inspector.Children.Add(new TextBlock { Text = "Noktalar", Foreground = (Brush)FindResource("B.TextSecondary"), Margin = new Thickness(0, 0, 0, 2) });
            Inspector.Children.Add(points);
            Inspector.Children.Add(new TextBlock { Text = "Komutlar", Foreground = (Brush)FindResource("B.TextSecondary"), Margin = new Thickness(0, 6, 0, 2) });
            Inspector.Children.Add(program);
            var check = Note(string.Empty);
            void Validate()
            {
                var parsed = ArmProgram.Parse(program.Text, points.Text, model);
                check.Text = parsed.Errors.Count == 0
                    ? $"Program geçerli: {parsed.Instructions.Count} komut, {parsed.Points.Count} nokta."
                    : string.Join("\n", parsed.Errors.Take(6));
                check.Foreground = (Brush)FindResource(parsed.Errors.Count == 0 ? "B.Success" : "B.Danger");
            }

            Validate();
            var progRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
            progRow.Children.Add(Small("Programı kaydet", () =>
            {
                Edit("Robot programı kaydedildi", () =>
                {
                    o.Parameters["program"] = program.Text.Replace("\r", string.Empty);
                    o.Parameters["points"] = points.Text.Replace("\r", string.Empty);
                });
                _session.Engine?.Arms.Load(o.Id, program.Text, points.Text);
            }, null, true));
            progRow.Children.Add(Small("Doğrula", Validate));
            Inspector.Children.Add(progRow);
            Inspector.Children.Add(check);
        }

        private TextBox Editor(string text, double height) => new TextBox
        {
            Text = text.Replace("\n", Environment.NewLine),
            AcceptsReturn = true,
            AcceptsTab = false,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = (FontFamily)FindResource("F.Mono"),
            FontSize = 12,
            Height = height,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalContentAlignment = VerticalAlignment.Top
        };

        private static Dictionary<string, string> ParamsOf(WorldObject o)
        {
            var def = o.PartId != null ? Lib.Find(o.PartId) : null;
            if (def == null) return new Dictionary<string, string>(o.Parameters, StringComparer.OrdinalIgnoreCase);
            var preset = o.PresetId != null ? Lib.FindPreset(o.PresetId) : null;
            return Lib.ResolveParameters(def, preset, o.Parameters);
        }

        private void JogJoint(WorldObject o, int joint, double sign)
        {
            var model = CellGeometry.ModelOf(o);
            var spec = model.Joints[joint];
            double delta = spec.IsPrismatic ? sign * Math.Max(1, _jogStep * (_jogStep >= 15 ? 50.0 / 15 : _jogStep >= 5 ? 2 : 1)) / 1000 : sign * _jogStep * Math.PI / 180;
            if (_session.Engine is { } engine)
            {
                engine.Arms.JogJoint(o.Id, joint, delta);
                return;
            }

            var q = CellGeometry.StartJoints(o);
            q[joint] = Math.Max(spec.Min, Math.Min(spec.Max, q[joint] + delta));
            SetStartPose(o, q, $"{spec.Name} {spec.ToDisplay(q[joint]):0.#}{spec.Unit}");
        }

        private void JogCartesian(WorldObject o, Vec3 dir, double rz)
        {
            double mm = _jogStep >= 15 ? 50 : _jogStep >= 5 ? 10 : 1;
            var delta = dir * (mm / 1000);
            double rot = rz * _jogStep * Math.PI / 180;
            if (_session.Engine is { } engine)
            {
                engine.Arms.JogCartesian(o.Id, delta, rot);
                return;
            }

            var model = CellGeometry.ModelOf(o);
            var tool = ToolTcp(o);
            var q = CellGeometry.StartJoints(o);
            var tcp = ArmKinematics.Forward(model, q, tool);
            var target = new Transform3(tcp.P + delta, rot != 0 ? (tcp.Q * Quat.FromAxisAngle(Vec3.UnitZ, rot)).Normalized() : tcp.Q);
            var ik = ArmKinematics.Inverse(model, target, q, tool);
            if (!ik.Success)
            {
                W.Status = "Jog yapılamadı: " + ik.Message;
                return;
            }

            SetStartPose(o, ik.Joints, $"TCP {target.P.X * 1000:0}, {target.P.Y * 1000:0}, {target.P.Z * 1000:0} mm" + (ik.NearSingular ? " · tekilliğe yakın!" : string.Empty));
        }

        private Transform3 ToolTcp(WorldObject arm)
        {
            var world = World!;
            var mount = world.Joints.FirstOrDefault(j => j.ObjectB == arm.Id && j.PortB == "flange");
            return ToolGeometry.Tcp(mount != null ? world.Find(mount.ObjectA)?.PartId : null);
        }

        private void SetStartPose(WorldObject o, IReadOnlyList<double> q, string status)
        {
            var model = CellGeometry.ModelOf(o);
            Edit("Kol başlangıç pozu: " + status, () =>
            {
                o.Parameters["q0"] = ArmProgram.FormatJoints(model, q);
                CellGeometry.SeatTools(World!, o);
            });
        }

        private void TeachPoint(WorldObject o, string name, bool cartesian)
        {
            name = (name ?? string.Empty).Trim();
            if (name.Length == 0 || name.Contains('=') || name.Contains(' '))
            {
                W.Status = "Geçersiz nokta adı";
                return;
            }

            var model = CellGeometry.ModelOf(o);
            var a = LiveArm(o.Id);
            var q = a != null ? a.Reference.ToArray() : CellGeometry.StartJoints(o);
            var pt = new ArmPoint { Name = name };
            if (cartesian) pt.Pose = ArmKinematics.Forward(model, q, a?.ToolFrame ?? ToolTcp(o));
            else pt.Joints = q;
            o.Parameters.TryGetValue("points", out var points);
            Edit($"Nokta {name} kaydedildi", () => o.Parameters["points"] = ArmProgram.SetPoint(points, pt, model));
            W.Status = ArmProgram.FormatPoint(pt, model);
        }

        private void GoToPoint(WorldObject o, string name)
        {
            var a = LiveArm(o.Id);
            if (a == null)
            {
                W.Status = "Noktaya gitmek için dünyayı çalıştırın";
                return;
            }

            o.Parameters.TryGetValue("points", out var points);
            var parsed = ArmProgram.Parse(string.Empty, points, a.Model);
            if (!parsed.Points.TryGetValue(name.Trim(), out var pt))
            {
                W.Status = $"'{name}' noktası yok";
                return;
            }

            if (pt.Joints != null) _session.Engine?.Arms.MoveJ(o.Id, pt.Joints, 0.3);
            else if (pt.Pose is { } pose)
            {
                var ik = ArmKinematics.Inverse(a.Model, pose, a.Reference, a.ToolFrame);
                if (ik.Success) _session.Engine?.Arms.MoveJ(o.Id, ik.Joints, 0.3);
                else W.Status = "Noktaya gidilemiyor: " + ik.Message;
            }
        }

        private void ToolPanel(WorldDocument world, WorldObject o)
        {
            var p = ParamsOf(o);
            Inspector.Children.Add(Caption(o.PartId == CellParts.GripperId ? "Paralel tutucu" : "Vakum vantuz"));
            var mount = world.Joints.FirstOrDefault(j => j.ObjectA == o.Id && j.PortB == "flange");
            var arm = mount != null ? world.Find(mount.ObjectB) : null;
            if (o.PartId == CellParts.GripperId)
            {
                double force = CellParts.Num(p, "force", 80), stroke = CellParts.Num(p, "stroke", 60);
                Inspector.Children.Add(Note($"Strok {stroke:0} mm · parmak {force:0} N · tutma ≈ {2 * force * 0.65 / 9.81:0.#} kg"));
            }
            else
            {
                double d = CellParts.Num(p, "diameter", 50) / 1000, kpa = CellParts.Num(p, "vacuum", 65);
                int cups = (int)Math.Max(1, CellParts.Num(p, "cups", 1));
                double hold = 0.8 * kpa * 1000 * Math.PI * d * d / 4 * cups;
                Inspector.Children.Add(Note($"{cups} × Ø{d * 1000:0} mm · −{kpa:0} kPa · tutma ≈ {hold:0} N ({hold / 9.81 / 1.5:0.#} kg, ×1.5 pay)"));
            }

            Inspector.Children.Add(Note(arm != null ? $"Kol: {arm.Name}" : "Kola takılı değil"));
            StatusBlock();
        }

        private void ConveyorPanel(WorldObject o)
        {
            Inspector.Children.Add(Caption("Konveyör"));
            StatusBlock();
            var row = new WrapPanel();
            row.Children.Add(Small("Bandı başlat", () => _session.SetConveyor(o.Id, true)));
            row.Children.Add(Small("Bandı durdur", () => _session.SetConveyor(o.Id, false)));
            Inspector.Children.Add(row);
        }

        private void CurtainPanel(WorldObject o)
        {
            Inspector.Children.Add(Caption("Güvenlik ışık perdesi"));
            StatusBlock();
            Inspector.Children.Add(Small("Test: perdeye el sok (2 s)", () => _session.InterruptCurtain(o.Id, 2.0)));
        }

        // ================================================================ live readout

        private void UpdateCellLive()
        {
            if (_cellStatus == null || _cellObject == null) return;
            var world = World;
            var o = world?.Find(_cellObject);
            if (o == null)
            {
                _cellStatus = null;
                return;
            }

            var engine = _session.Engine;
            var sb = new StringBuilder();
            switch (o.PartId)
            {
                case CellParts.ArmId:
                    ArmStatus(o, engine?.Arms.Of(o.Id), sb);
                    break;
                case CellParts.GripperId:
                case CellParts.VacuumId:
                {
                    var t = engine?.ToolOf(o.Id);
                    if (t == null) sb.Append("Simülasyon durdu");
                    else if (t.IsVacuum)
                    {
                        sb.AppendLine($"Komut      : {(t.Command ? "VAKUM AÇIK" : "kapalı")}");
                        sb.AppendLine($"Vakum      : {Kpa(t.Pressure)} · tutma {t.HoldForce:0} N");
                        if (t.Ejector)   // [pneu] what its air lets it reach, and what it has blown
                            sb.AppendLine($"Ejektör    : en çok {t.VacuumTarget:0} kPa · {t.AirUsed:0.0} NL" + (t.AirSource != null ? $" · {t.AirSource} tankından" : string.Empty));
                        sb.AppendLine($"Durum      : {(t.Holding ? "parça tutuluyor" : t.Touching ? "sızdırmazlık var, basınç yükseliyor" : "boşta")}");
                        sb.Append($"Yük        : {t.Load:0} N · körük {t.CupTravel * 1000:0.0} mm");
                    }
                    else
                    {
                        double gap = (ToolGeometry.FingerMinGap + t.Stroke - t.FingerTravel) * 1000;
                        sb.AppendLine($"Komut      : {(t.Command ? "KAPAT" : "aç")}");
                        sb.AppendLine($"Açıklık    : {gap:0.0} mm");
                        sb.Append($"Durum      : {(t.Holding ? "parça kavrandı" : t.Command ? "kapanıyor / boş" : "açık")}");
                    }

                    break;
                }

                case CellParts.ConveyorId:
                {
                    var cv = engine?.ConveyorOf(o.Id);
                    if (cv == null) sb.Append("Simülasyon durdu");
                    else
                    {
                        var p = ParamsOf(o);
                        sb.AppendLine($"Bant       : {(cv.Running ? "çalışıyor" : "durdu")} · {CellParts.Num(p, "speed", 0.2):0.00} m/s");
                        sb.AppendLine($"Fotosel    : {(cv.SensorOn ? "PARÇA VAR" : "boş")}");
                        sb.Append($"Besleyici  : {cv.Parts} parça sahnede");
                    }

                    break;
                }

                case CellParts.CurtainId:
                {
                    var lc = engine?.CurtainOf(o.Id);
                    sb.Append(lc == null ? "Simülasyon durdu" : lc.Blocked ? $"KESİLDİ · {lc.Cut} / {lc.Beams} ışın · OSSD düşük" : $"Serbest · {lc.Beams} ışın · OSSD yüksek");
                    break;
                }

                case CellParts.ModbusIoId:
                    ModbusStatus(o, engine?.ModbusOf(o.Id), sb);   // [modbus] Pages/WorldPage.Modbus.cs
                    break;
                case CellParts.PhotoId:
                {
                    var ph = engine?.PhotoOf(o.Id);
                    if (ph == null)
                    {
                        sb.Append("Simülasyon durdu");
                    }
                    else
                    {
                        sb.AppendLine($"Cisim      : {(ph.Present ? "VAR" : "yok")}" + (double.IsNaN(ph.Distance) ? string.Empty : $" · ışık {ph.Distance * 1000:0} mm'de"));
                        sb.Append($"OUT        : {(ph.Output ? "yüksek" : "düşük")}");
                    }

                    break;
                }

                case CellParts.PlcId:
                    PlcStatus(engine?.Plcs.Of(o.Id), sb);
                    break;
                case CellParts.CompressorId:
                {
                    var c = engine?.CompressorOf(o.Id);
                    if (c == null)
                    {
                        sb.Append("Simülasyon durdu");
                    }
                    else
                    {
                        sb.AppendLine($"Tank       : {(c.Pressure - 101325) / 1e5:0.00} bar");
                        sb.AppendLine($"Motor      : " + (c.Running ? "ÇALIŞIYOR" : "duruyor") + $" · %{c.Duty * 100:0}");
                        sb.AppendLine($"Devreye    : {c.Starts} kez");
                        sb.AppendLine($"Basılan    : {c.AirPumped:0.0} NL");
                        sb.Append($"Çekilen    : {c.AirDrawn:0.0} NL");
                    }

                    break;
                }

                case CellParts.CylinderId:
                case CellParts.RotaryId:   // [d9-8]
                {
                    var cy = engine?.CylinderOf(o.Id);
                    if (cy == null)
                    {
                        sb.Append("Simülasyon durdu");
                    }
                    else
                    {
                        sb.AppendLine($"Bobin      : {(cy.Energised ? "ENERJİLİ" : "enerjisiz")}");
                        if (cy.Rotary) sb.AppendLine($"Açı        : {cy.TableAngle * 180 / Math.PI:0.0}°" + (cy.Extended ? " · sonda" : cy.Retracted ? " · başta" : string.Empty));
                        else sb.AppendLine($"Konum      : {cy.Position * 1000:0.0} mm · {cy.Speed:0.00} m/s" + (cy.Extended ? " · ileride" : cy.Retracted ? " · geride" : string.Empty));
                        if (cy.SingleActing) sb.AppendLine($"Yay        : {cy.SpringForce:0.0} N (tek etkili, 3/2 valf)");
                        sb.AppendLine($"Basınç     : A {(cy.PressureA - 101325) / 1e5:0.00} bar · B {(cy.PressureB - 101325) / 1e5:0.00} bar");
                        sb.AppendLine($"Kuvvet     : {cy.Force:0} N");
                        sb.AppendLine($"Besleme    : {(cy.SupplyPressure - 101325) / 1e5:0.00} bar" + (cy.Source != null ? $" · {cy.Source} tankından" : string.Empty) + (cy.Bistable ? " · çift bobinli valf" : string.Empty));
                        sb.Append($"Hava       : {cy.AirUsed:0.00} NL");
                    }

                    break;
                }

                case CellParts.HydraulicUnitId:   // [hydr]
                {
                    var u = engine?.HydraulicUnitOf(o.Id);
                    if (u == null)
                    {
                        sb.Append("Simülasyon durdu");
                    }
                    else
                    {
                        sb.AppendLine($"Hat        : {u.Pressure / 1e5:0.0} bar (emniyet {u.ActiveRelief / 1e5:0} bar)" + (u.Running ? string.Empty : " · MOTOR DURDU"));
                        sb.AppendLine($"Pompa      : {u.PumpFlow * 60000:0.0} L/dk · emniyetten dönen {u.ReliefFlow * 60000:0.0} L/dk");
                        sb.AppendLine($"Motor      : {u.MotorWatts / 1000:0.00} kW");
                        sb.Append($"Yağ        : {u.OilTemperature:0.0} °C");
                    }

                    break;
                }

                case CellParts.HydraulicCylinderId:   // [hydr]
                {
                    var hc = engine?.HydraulicCylinderOf(o.Id);
                    if (hc == null)
                    {
                        sb.Append("Simülasyon durdu");
                    }
                    else
                    {
                        sb.AppendLine($"Valf       : {(hc.Spool > 0 ? "İLERİ (SOLA)" : hc.Spool < 0 ? "GERİ (SOLB)" : "orta (kapalı)")}");
                        sb.AppendLine($"Konum      : {hc.Position * 1000:0.0} mm · {hc.Speed:0.000} m/s" + (hc.Extended ? " · ileride" : hc.Retracted ? " · geride" : string.Empty));
                        sb.AppendLine($"Basınç     : A {hc.PressureA / 1e5:0.0} bar · B {hc.PressureB / 1e5:0.0} bar");
                        sb.AppendLine($"Kuvvet     : {hc.Force:0} N");
                        sb.Append($"Debi       : {hc.Flow * 60000:0.0} L/dk" + (hc.Unit != null ? $" · {hc.Unit} ünitesinden" : string.Empty));
                    }

                    break;
                }

                case CellParts.LimitId:
                {
                    var ls = engine?.LimitOf(o.Id);
                    sb.Append(ls == null ? "Simülasyon durdu" : ls.Pressed ? $"BASILI · makara {ls.Travel * 1000:0.0} mm · C–NO kapalı" : $"Serbest · makara {ls.Travel * 1000:0.0} mm · C–NC kapalı");
                    break;
                }
            }

            _cellStatus.Text = Shell.Lang.T(sb.ToString().TrimEnd());   // [lang] line by line
        }

        private void ArmStatus(WorldObject o, ArmReading? arm, StringBuilder sb)
        {
            var model = arm?.Model ?? CellGeometry.ModelOf(o);
            if (arm == null)
            {
                var q0 = CellGeometry.StartJoints(o);
                var tcp0 = ArmKinematics.Forward(model, q0, ToolTcp(o));
                sb.AppendLine("Durum  dünya durdu · başlangıç pozu");
                AppendTcp(sb, tcp0);
                for (int i = 0; i < model.Dof; i++)
                {
                    var s = model.Joints[i];
                    sb.AppendLine($"{s.Name,-3}{s.ToDisplay(q0[i]),7:0.0}{s.Unit,-2} [{s.ToDisplay(s.Min):0} … {s.ToDisplay(s.Max):0}]");
                }

                return;
            }

            string state = arm.State switch
            {
                ArmState.Idle => "hazır",
                ArmState.Moving => "hareket (elle)",
                ArmState.Running => "PROGRAM ÇALIŞIYOR",
                ArmState.Paused => "duraklatıldı",
                ArmState.SafetyStop => "GÜVENLİK DURDURMASI",
                _ => "ARIZA"
            };
            sb.AppendLine($"Durum  {state}");
            sb.AppendLine($"Döngü  {arm.Cycles}" + (arm.PalletCount > 1 ? $" · palet {arm.PalletIndex + 1}/{arm.PalletCount}" : string.Empty) + $" · %{arm.Override * 100:0} hız");
            // [robot-control] the cycle time and how hard the drives work on the current move (slowed when a drive would exceed its peak torque)
            if (arm.LastCycleTime > 0) sb.AppendLine($"Çevrim {arm.LastCycleTime.ToString("0.00", CultureInfo.CurrentCulture)} s");
            if (arm.Torque.Axis >= 0) sb.AppendLine($"Tork   %{arm.Torque.Ratio * 100:0} ({model.Joints[arm.Torque.Axis].Name})" + (arm.Torque.Slowed > 1.001 ? $" · tork için %{(1 - 1 / arm.Torque.Slowed) * 100:0} yavaşlatıldı" : string.Empty) + (arm.PayloadKg > 0 ? $" · yük {arm.PayloadKg.ToString("0.###", CultureInfo.CurrentCulture)} kg" : string.Empty));
            // [deflection] how far the tool sags as the drives wind up under the weight, and how much of it the load adds
            var (sag, fromLoad) = ArmDynamics.Deflection(model, arm.Measured, arm.PayloadKg, arm.ToolFrame);
            sb.AppendLine(string.Format(CultureInfo.CurrentCulture, "Sapma  {0:0.000} mm", sag.Length * 1000) + (arm.PayloadKg > 0 ? string.Format(CultureInfo.CurrentCulture, " · yükten {0:0.000} mm", fromLoad.Length * 1000) : string.Empty));
            if (arm.State == ArmState.Fault) sb.AppendLine("Arıza  " + arm.Fault);
            else if (arm.Instruction is { } ins) sb.AppendLine($"Satır  {ins.Line}: {ins.Text}");
            if (arm.PathWarning.Length > 0 && arm.State != ArmState.Fault) sb.AppendLine("Yol    " + arm.PathWarning);   // [pathcheck] what this move would hit
            AppendTcp(sb, arm.Tcp);
            var q = arm.Measured;
            for (int i = 0; i < model.Dof; i++)
            {
                var s = model.Joints[i];
                double load = arm.JointLoad[i];
                int bars = (int)Math.Round(Math.Min(1, load) * 10);
                sb.AppendLine($"{s.Name,-3}{s.ToDisplay(q[i]),7:0.0}{s.Unit,-2} {new string('█', bars)}{new string('·', 10 - bars)} {Shell.Lang.Percent(load * 100, "0")}");   // [lang] "1%" in English
            }

            var di = string.Concat(arm.DigitalIn.Take(4).Select(b => b ? '1' : '0'));
            var dout = string.Concat(arm.DigitalOut.Take(4).Select(b => b ? '1' : '0'));
            sb.AppendLine($"G/Ç    DI {di} · DO {dout}");
            sb.AppendLine($"Devre  güvenlik {(arm.SafetyOk ? "tamam" : "AÇIK")}");
            if (arm.Tool is { } t)
            {
                sb.Append(t.IsVacuum ? $"Takım  vakum {Kpa(t.Pressure)} · {(t.Holding ? "tutuyor" : "boş")}" : $"Takım  tutucu {(t.Command ? "kapalı" : "açık")} · {(t.Holding ? "parça var" : "boş")}");
            }
        }

        private static string Kpa(double p) => p < 0.5 ? "0 kPa" : "−" + p.ToString("0", Inv) + " kPa";

        private static void AppendTcp(StringBuilder sb, Transform3 tcp)
        {
            var (r, p, y) = tcp.ToRpy();
            double d = 180 / Math.PI;
            sb.AppendLine(string.Format(Inv, "TCP    {0:0.0}, {1:0.0}, {2:0.0} mm", tcp.P.X * 1000 + 0.0, tcp.P.Y * 1000 + 0.0, tcp.P.Z * 1000 + 0.0));
            sb.AppendLine(string.Format(Inv, "       rx {0:0} · ry {1:0} · rz {2:0}°", Math.Round(r * d) + 0.0, Math.Round(p * d) + 0.0, Math.Round(y * d) + 0.0));
        }
    }
}
