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
        // ================================================================ inspector

        /// <summary>The inspector: its sections, then each made a component card (Pages/WorldPage.Components.cs).</summary>
        private System.Windows.Threading.DispatcherTimer? _inspectorLate;

        /// <summary>
        /// [ui-tik-kaybi] Built again while the mouse is down in it, or a list or a menu of it is open, the inspector waits for that to be
        /// over: a value typed and another control clicked took the value as the box lost the keyboard, and the click then fell on a
        /// control that was gone.
        /// </summary>
        private bool InspectorWaits()
        {
            static bool Busy() => Mouse.LeftButton == MouseButtonState.Pressed || Mouse.Captured is FrameworkElement { IsVisible: true };
            if (App.IsSnapshot || !Busy() || !Inspector.IsMouseOver && !Inspector.IsKeyboardFocusWithin) return false;
            if (_inspectorLate != null) return true;
            _inspectorLate = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(40) };
            _inspectorLate.Tick += (_, _) =>
            {
                if (Busy()) return;
                _inspectorLate.Stop();
                _inspectorLate = null;
                BuildInspector();
            };
            _inspectorLate.Start();
            return true;
        }

        private void BuildInspector()
        {
            // [k16] built again for the same object, the inspector keeps its place: the scroll, and the field the keyboard is in
            // (a value typed and Tab pressed lands in the next field, where before the focus fell out of the inspector)
            if (InspectorWaits()) return;
            string? shownFor = Scene.Selected ?? (_loadPick != null ? "load " + _loadPick : null);
            bool same = shownFor != null && shownFor == _inspectorFor;
            int field = same ? FocusedInspectorField() : -1;
            double offset = InspectorPane.VerticalOffset;
            BuildInspectorSections();
            CardifyInspector();   // [components]
            _inspectorFor = shownFor;
            // a button of the old inspector (Add component, Remove) is gone with it: the page takes the keys, so Ctrl+D or
            // Ctrl+Z works at once
            Dispatcher.BeginInvoke(new Action(_main.RefocusPage), System.Windows.Threading.DispatcherPriority.Input);
            if (!same)
            {
                InspectorPane.ScrollToTop();   // another object starts at its name, not at the last one's scroll (its cables, say)
                return;
            }

            InspectorPane.ScrollToVerticalOffset(offset);
            if (field >= 0)
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    var fields = InspectorFields();
                    if (field >= fields.Count) return;
                    if (Keyboard.FocusedElement is DependencyObject there && fields.Any(f => ReferenceEquals(f, there))) return;   // the person is in another already
                    fields[field].Focus();
                    if (fields[field] is TextBox box) box.SelectAll();
                }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        /// <summary>
        /// [k16] --snapshot --fault inspector-tab: a value typed into the selected object's first text field and Tab pressed, as
        /// a person would; the status line then says where the keyboard landed after the inspector was built again.
        /// </summary>
        /// <summary>[fir-secim] --fault select-brush: the terrain course, a stroke of the selection brush across its middle.</summary>
        public void SnapshotSelectBrush() =>
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (WorldTemplates.Find("arazi-parkuru") is { } course)
                {
                    _main.NewWorld(course.Build());
                    OnShown();
                    Scene.FrameAll();
                }

                Scene.UpdateLayout();
                Scene.BrushStrokeFraction(0.3, 0.55, 0.7, 0.45);
                BuildInspector();
            }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);

        /// <summary>[baglantilar] --fault joint-highlight: the first joint between two parts, its part selected and the joint shown.</summary>
        public void SnapshotJointHighlight() =>
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (World?.Joints.Count is null or 0 && WorldTemplates.Find("servo-arm") is { } arm)
                {
                    _main.NewWorld(arm.Build());   // a world with joints: the servo arm on its horn
                    OnShown();
                    Scene.FrameAll();
                }

                if (World?.Joints.FirstOrDefault(j => j.ObjectB != null && World.Find(j.ObjectA) != null) is not { } joint) return;
                Scene.Select(joint.ObjectA);
                Scene.HighlightJoint(joint.Id);
                BuildInspector();
                if (FindText(Inspector, "Mekanik bağlantılar") is { } caption) caption.BringIntoView();
            }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);

        public void SnapshotInspectorTab()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var fields = InspectorFields();
                int first = fields.FindIndex(f => f is TextBox);
                if (first < 0 || first + 1 >= fields.Count) return;
                var box = (TextBox)fields[first];
                box.Focus();
                box.Text += "1";
                box.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    int now = FocusedInspectorField();
                    W.Status = $"[k16] alan {first + 1} düzenlendi, Tab: odak {(now >= 0 ? (now + 1).ToString(CultureInfo.InvariantCulture) + ". alanda" : "denetçinin dışında")}";
                }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        /// <summary>[k16] Whose inspector is shown (the selected object's id), so a rebuild for the same one keeps its place.</summary>
        private string? _inspectorFor;

        /// <summary>[k16] The inspector's fields in order: text boxes, lists and switches that can take the keyboard.</summary>
        private List<Control> InspectorFields()
        {
            var list = new List<Control>();
            void Walk(DependencyObject d)
            {
                int n = VisualTreeHelper.GetChildrenCount(d);
                for (int i = 0; i < n; i++)
                {
                    var c = VisualTreeHelper.GetChild(d, i);
                    if (c is TextBox or ComboBox or System.Windows.Controls.Primitives.ToggleButton && c is Control ctl)
                    {
                        if (ctl.IsVisible && ctl.Focusable && ctl.IsEnabled) list.Add(ctl);
                        if (c is TextBox or ComboBox) continue;   // their own parts are not fields
                    }

                    Walk(c);
                }
            }

            Walk(Inspector);
            return list;
        }

        /// <summary>[k16] The field the keyboard is in, as its place among <see cref="InspectorFields"/>; -1 when it is elsewhere.</summary>
        private int FocusedInspectorField()
        {
            if (Keyboard.FocusedElement is not DependencyObject focused) return -1;
            var fields = InspectorFields();
            for (var d = focused; d != null; d = VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d))
            {
                int i = d is Control c ? fields.IndexOf(c) : -1;
                if (i >= 0) return i;
                if (ReferenceEquals(d, Inspector)) break;
            }

            return -1;
        }

        private void BuildInspectorSections()
        {
            Inspector.Children.Clear();
            _inspected = World?.Find(Scene.Selected);
            var world = World;
            if (world == null) return;
            _diagValues = null;
            if (_armTip != null && Scene.Selected != _armTip) ForgetArm();   // [kin] Pages/WorldPage.Kinematics.cs
            if (Scene.SelectedCable is { } cableId && world.Cables.FirstOrDefault(x => x.Id == cableId) is { } cable)
            {
                BuildCableDiagnostics(world, cable);
                return;
            }

            if (_terrainMode && Scene.Selected == null)
            {
                BuildTerrainPanel(world);   // [dunya-duzenleme] Arazi mode: the ground's panel (Pages/WorldPage.TerrainPanel.cs)
                return;
            }

            var o = world.Find(Scene.Selected);
            if (o == null)
            {
                if (LoadCard(world)) return;   // [yuk-cizelgesi] a picked clip of the timeline (Pages/WorldPage.Loads.cs)
                if (RopeCard(world)) return;   // [ip-cizim] a picked rope row (Pages/WorldPage.Ropes.cs)
                if (EnvironmentCard(world)) return;   // [ui-agac-ortam] a picked light, wind, gravity or camera row
                BuildWorldSummary(world);
                return;
            }

            if (SelectedAssembly() is { } assembly)
            {
                AssemblyCard(world, assembly);   // [montaj-ortami] a world's assembly is edited whole (Pages/WorldPage.AssemblyUnit.cs)
                return;
            }

            var name = new TextBox { Text = o.Name, FontSize = TitleSize };
            name.LostFocus += (_, _) =>
            {
                if (name.Text.Trim().Length > 0 && name.Text != o.Name)
                {
                    Shell.Lang.UserName(name.Text);   // [lang] shown as written ("Kol 2" stood as "Arm 2")
                    Edit("Ad değişti", () => o.Name = name.Text.Trim());
                }
            };
            Inspector.Children.Add(ActiveHeader(o, name));   // [active] Unity's checkbox before the name (Pages/WorldPage.Active.cs)
            Inspector.Children.Add(Note(KindText(o)));
            Inspector.Children.Add(TagLayerRow(world, o));   // [layers] Unity's Tag and Layer (Pages/WorldPage.Layers.cs)
            MultiSelectNote();   // [multiselect]
            RobotSection(world, o);   // [l1-l2] the robot it came with, linked to its project (Pages/WorldPage.Robots.cs)
            if (WorldPhysics.IsLiquid(o))
            {
                LiquidSection(world, o);   // [liquid] Pages/WorldPage.Liquids.cs
                HeatSection(world, o);   // [fir-isi] a liquid's starting temperature
                return;
            }

            // What the object is for comes first (a robot's pendant, a switch, a wing's linkage, a shell's fit check);
            // features a body can be given (vessel, parachute, own air settings, behaviours) only when it has them,
            // the rest under "Özellik ekle" further down (Pages/WorldPage.Features.cs).
            CellSection(world, o);   // [arm] teach pendant / tool / conveyor / light curtain (Pages/WorldPage.Cell.cs)
            WingSection(world, o);   // [linkage] servo, horn, control horn, pushrod (Pages/WorldPage.Wings.cs)
            KinematicsSection(world, o);   // [kin] servo-driven arm: angles, tip, inverse kinematics, reach (Pages/WorldPage.Kinematics.cs)
            VehicleSection(world, o);   // [mobile] a chassis on driven wheels: wheel speeds, slip, odometry (Pages/WorldPage.Vehicle.cs)
            ShellSection(world, o);   // [shell] fit check first, then wall, cable holes, lid, X-ray / exploded (Pages/WorldPage.Shells.cs)
            if (IsSwitchPart(o)) LaunchSection(world, o);   // [launch] a switch on a countdown or by hand

            if (o.Kind == WorldObjectKind.Board) BoardSection(world, o);
            SketchPlaceNotes(o);   // [k25] where a running board's code runs

            Inspector.Children.Add(Caption("Konum ve yön"));
            Inspector.Children.Add(Vector3Row("Konum (mm) X · Y · Z", o.Pose.X * 1000, o.Pose.Y * 1000, o.Pose.Z * 1000, (x, y, z) =>
                Edit("Konum değişti", () => world.MoveAssembly(o, x / 1000 - o.Pose.X, y / 1000 - o.Pose.Y,
                    (world.Terrain != null ? OverGround(world, o.Pose, x, y, z) : Math.Max(0, z / 1000)) - o.Pose.Z))));
            Inspector.Children.Add(Vector3Row("Dönme (°) X · Y · Z", o.Pose.Roll, o.Pose.Pitch, o.Pose.Yaw, (r, p, yw) =>
                Edit("Yön değişti", () => TurnTo(world, o, r, p, yw))));   // [gizmo] what is mounted on it turns too

            if (o.Kind == WorldObjectKind.Empty)
            {
                LightSection(o);   // [isik] a scene light is an empty that carries a light (Pages/WorldPage.Light.cs)
                EmptySection(world, o);   // [empty] a place and a parent: nothing physical (Pages/WorldPage.Empty.cs)
                EditorSection(world, o);
                Inspector.Children.Add(Caption("İşlemler"));
                Inspector.Children.Add(Action("Çoğalt (Ctrl+D)", Duplicate));
                Inspector.Children.Add(Action("Sil (Del)", Delete));
                return;
            }

            Inspector.Children.Add(Caption("Fizik"));
            var st = new CheckBox { Content = "Yerinde sabit", IsChecked = o.IsStatic, Style = (Style)FindResource("Switch"), Margin = new Thickness(0, 0, 0, 6) };
            st.Click += (_, _) => Edit("Sabitlik değişti", () => o.IsStatic = st.IsChecked == true);
            Inspector.Children.Add(st);
            // [montaj-ici] the parts joined to it do not collide with one another, however many joints apart
            var team = WorldPhysics.AssemblyOf(world, o);
            if (team.Count > 1)
            {
                var quiet = new CheckBox { Content = "Montaj kendine çarpmasın", IsChecked = team.Any(WorldPhysics.AssemblyQuiet), Style = (Style)FindResource("Switch"), Margin = new Thickness(0, 0, 0, 6) };
                quiet.Click += (_, _) => Edit(quiet.IsChecked == true ? "Montaj kendine çarpmıyor" : "Montaj kendine çarpıyor", () =>
                {
                    foreach (var m in team)
                    {
                        if (quiet.IsChecked == true) m.Parameters[WorldPhysics.AssemblyCollisionKey] = "off";
                        else m.Parameters.Remove(WorldPhysics.AssemblyCollisionKey);
                    }
                });
                Inspector.Children.Add(quiet);
            }
            if (o.Mesh != null)
            {
                // [carpisma-sekli] how a part with a model of its own collides, when it is told
                var shape = new ComboBox { Margin = new Thickness(0, 0, 0, 6) };
                string told = WorldPhysics.CollisionShapeOf(o);
                foreach (var (tag, shown) in new[] { ("", "Çarpışma: kendiliğinden"), ("none", "Çarpışma: yok"), ("hull", "Çarpışma: dış zarf"), ("box", "Çarpışma: kutu"), ("pieces", "Çarpışma: parçalı") })
                    shape.Items.Add(new ComboBoxItem { Content = shown, Tag = tag, IsSelected = tag == told });
                shape.SelectionChanged += (_, _) =>
                {
                    if (shape.SelectedItem is not ComboBoxItem it || (string)it.Tag == WorldPhysics.CollisionShapeOf(o)) return;
                    Edit("Çarpışma şekli değişti", () =>
                    {
                        if (((string)it.Tag).Length == 0) o.Parameters.Remove(WorldPhysics.CollisionShapeKey);
                        else o.Parameters[WorldPhysics.CollisionShapeKey] = (string)it.Tag;
                    });
                };
                Inspector.Children.Add(shape);
            }
            if (o.Kind == WorldObjectKind.Body || o.Kind == WorldObjectKind.Model)
            {
                var mat = new ComboBox { Margin = new Thickness(0, 0, 0, 6) };
                // The entry that is simulated: "steel" (a URDF's, a script's) is ÇELİK, an unknown name PLA.
                string simulated = RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For(o.Material).Name;
                // [malzeme-editor] the project's own materials first, by their names
                foreach (var pm in world.Materials ?? new List<RobotTwin.CoreSim.Analysis.Fem.ProjectMaterial>())
                    mat.Items.Add(new ComboBoxItem { Content = pm.Name, Tag = pm.Name, IsSelected = pm.Name == simulated });
                // [montaj-ortami] the materials by their names ("Yapı çeliği S235", not ÇELİK), the key in Tag
                foreach (var m in RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.Names)
                    mat.Items.Add(new ComboBoxItem { Content = Lang.T(RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For(m).Name), Tag = m, IsSelected = RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For(m).Name == simulated });   // [lang] the value in Tag: the shown name may be translated
                mat.SelectionChanged += (_, _) =>
                {
                    if (mat.SelectedItem is ComboBoxItem it && it.Tag is string m && RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For(m).Name != RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For(o.Material).Name)
                        Edit("Malzeme değişti", () =>
                        {
                            bool follows = MassFollows(world, o);
                            o.Material = m;
                            if (!Printed(m)) o.Infill = 1;   // a metal, wood or glass part is solid: infill is a print's
                            if (follows) o.MassKg = null;   // its mass came with its part or its old material: it follows the new one
                        });
                };
                Inspector.Children.Add(Labeled("Malzeme", mat));
                Inspector.Children.Add(MaterialTable(o.Material ?? "PLA"));   // [surface] a table of its numbers (Pages/WorldPage.Surface.cs); a row opens the material editor
                if (Printed(o.Material))
                    Inspector.Children.Add(NumberField("Doluluk (%)", o.Infill * 100, v => Edit("Doluluk değişti", () =>
                    {
                        bool follows = MassFollows(world, o);
                        o.Infill = v / 100;
                        if (follows) o.MassKg = null;
                    }), 5, 100, "0"));
            }

            // the mass it has: the one typed, else the one its material and size give (the box read 0 then); a typed one is
            // marked so that a change of material keeps it (0 gives the mass back to the material)
            Inspector.Children.Add(NumberField("Kütle (g)", EstimateMass(world, o), v => Edit("Kütle değişti", () =>
            {
                o.MassKg = v <= 0 ? null : v / 1000;
                if (v > 0) o.Parameters[MassTypedKey] = "true";
                else o.Parameters.Remove(MassTypedKey);
            }), 0, 1e6, "0.#"));
            Inspector.Children.Add(Note("Otomatik kütle: " + EstimateMass(world, o, typed: false).ToString("0.#", CultureInfo.CurrentCulture) + " g"));
            RigidbodyFields(o);   // [d10-3] the collision shape against the model is in there too   // [rigidbody] damping and frozen axes (Pages/WorldPage.Rigidbody.cs)

            if (o.Kind == WorldObjectKind.Body)
            {
                Inspector.Children.Add(Caption("Boyut"));
                Inspector.Children.Add(Vector3Row(o.Shape == "wheel" || o.Shape == "cylinder" ? "Çap · — · uzunluk (mm)" : "X · Y · Z (mm)", o.SizeX * 1000, o.SizeY * 1000, o.SizeZ * 1000, (x, y, z) =>
                    Edit("Boyut değişti", () =>
                    {
                        o.SizeX = Math.Max(0.001, x / 1000);
                        o.SizeY = Math.Max(0.001, y / 1000);
                        o.SizeZ = Math.Max(0.0005, z / 1000);
                    })));
            }

            SurfaceSection(o);   // [surface] colour swatches, finish (look + emissivity)

            if (o.Kind == WorldObjectKind.Component) ComponentSection(o);
            PidSection(world, o);   // [pid] a motor's speed loop: the PID tuner (Pages/WorldPage.Pid.cs)
            ReadySection(world, o);   // [objs]
            DriveSection(world, o);   // [drive] Pages/WorldPage.Drive.cs
            RadioSection(world, o);   // [radio] controller pairing, USB plug, IR keys, ESP32 radio
            GasSection(world, o);   // [gas] contents, nozzle, valve, grain, burst pressure, live readout (Pages/WorldPage.Gas.cs)
            if (!IsSwitchPart(o)) LaunchSection(world, o);   // [launch] parachute
            HeatSection(world, o);   // [fir-isi] starting temperature, heat source, thermostat (Pages/WorldPage.HeatSource.cs)
            ConstantForceSection(o);   // [cforce] Unity's Constant Force (Pages/WorldPage.ConstantForce.cs)
            LightSection(o);   // [isik] Pages/WorldPage.Light.cs
            Air3DSection(o);   // [d3-8] its own 3D air, both ways (Pages/WorldPage.Air3D.cs)
            MagnetSection(o);   // [cf-manyetik] a permanent magnet (Pages/WorldPage.Air3D.cs)
            ClothSection(o);   // [kumas-zar] a cloth or sheet (Pages/WorldPage.Air3D.cs)
            OpenWaterSection(o);   // [f-acik-su] open water (Pages/WorldPage.Air3D.cs)
            TriggerSection(o);   // [trigger] Unity's Is Trigger (Pages/WorldPage.Trigger.cs)
            FlexibleSection(o);   // [flex] a beam that bends (Pages/WorldPage.Flex.cs)
            HingeSection(o);   // [canli-mentese] thin bands a box folds at (Pages/WorldPage.Hinge.cs)
            ConstraintSections(world, o);   // [constraints] Unity's aim, position, rotation, parent constraints (Pages/WorldPage.Constraints.cs)
            SdkSection(world, o);   // [sdk] its own air settings, behaviours, live forces
            FaultSection(o);   // [fault] the part's fault scenario, when it has one
            FeaturesSection(world, o);   // "Özellik ekle ▾"
            PortSection(world, o);
            CablesSection(world, o);
            JointsSection(world, o);
            HeatLinksSection(world, o);   // [baglantilar] the heat paths through its joints (Pages/WorldPage.HeatLinks.cs)
            MatesSection(world, o);   // [mate] Pages/WorldPage.Mates.cs
            LiveSection(o);

            EditorSection(world, o); // [terrain] hide / lock / group / prop size
            Inspector.Children.Add(Caption("İşlemler"));
            Inspector.Children.Add(Action("Çoğalt (Ctrl+D)", Duplicate));
            Inspector.Children.Add(Action("Desenle çoğalt…", ShowPatternDialog));   // [pattern] Pages/WorldPage.Pattern.cs
            Inspector.Children.Add(Action("Sil (Del)", Delete));
        }

        /// <summary>
        /// [assembly] A Montaj's projects (each with or without its PCB, or taken out), adding projects, bringing it up
        /// to date, and the environment to try the robot in.
        /// </summary>
        private void MontajSources(WorldDocument world)
        {
            if (Window.GetWindow(this) is not MainWindow mw || W.ActiveDocument is not { World: { IsAssembly: true } } tab) return;
            bool own = tab.OwnerProject == null;   // [montaj-proje] the project's own Montaj: no circuit is its home
            Inspector.Children.Add(Caption("Montajdaki projeler"));
            foreach (var src in world.AssemblySources.ToList())
            {
                var box = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
                string where = src.Path != null ? " · " + System.IO.Path.GetFileName(src.Path) : " · bu proje";
                box.Children.Add(new TextBlock { Text = src.Title + where, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
                var form = new ComboBox { Margin = new Thickness(0, 4, 0, 0), ToolTip = "Bu projenin devresi montaja nasıl gelir" };
                foreach (var (f, text) in new[]
                         {
                             (AssemblyForm.Auto, "Otomatik (PCB varsa PCB'li)"),
                             (AssemblyForm.WithPcb, "PCB'li: lehimli kart + ayrı parçalar"),
                             (AssemblyForm.LooseParts, "PCB'siz: her parça ayrı")
                         })
                    form.Items.Add(new ComboBoxItem { Content = text, Tag = f });
                form.SelectedIndex = (int)src.Form;
                var source = src;
                form.SelectionChanged += (_, _) =>
                {
                    if (form.SelectedItem is ComboBoxItem { Tag: AssemblyForm f }) mw.SetMontajForm(tab, source, f);
                };
                box.Children.Add(form);
                if (own || src.ProjectId != world.ProjectId)
                    box.Children.Add(Action("Montajdan çıkar", () => mw.RemoveProjectFromMontaj(tab, source)));
                Inspector.Children.Add(box);
            }

            var more = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            if (own)
            {
                // [montaj-proje] the project's circuits and parts, each a click away (or dragged from the explorer)
                Button? add = null;
                add = Action("+ Ekle", () =>
                {
                    var menu = new ContextMenu { PlacementTarget = add, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
                    foreach (var (title, path, part) in mw.ProjectSources())
                    {
                        var p = path;
                        var item = new MenuItem { Header = title, Icon = new Theme.Icon { Data = (Geometry)FindResource(part ? "I.Part" : "I.Schematic"), Size = 14 } };
                        Shell.Lang.SetKeep(item, true);   // the project's own names
                        item.Click += (_, _) => mw.AddFileTo(tab, p, null);
                        menu.Items.Add(item);
                    }

                    if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = Shell.Lang.T("Projede devre ya da parça yok"), IsEnabled = false });
                    menu.IsOpen = true;
                });
                more.Children.Add(add);
            }
            else more.Children.Add(Action("+ Proje ekle", () => mw.AddProjectsToMontaj(tab)));
            more.Children.Add(Action("Projeden güncelle", () => mw.SyncMontaj(tab, quiet: false)));
            Inspector.Children.Add(more);

            // [montaj-ortami] no environment to try it in here: an assembly is tried in a world (Dünyada dene)
        }

        private void BuildWorldSummary(WorldDocument world)
        {
            // the assembly's name without the " — montaj" its document carries (the page's badge says it is one)
            string title = world.IsAssembly && world.Title.EndsWith(" — montaj", StringComparison.Ordinal) ? world.Title.Substring(0, world.Title.Length - 9) : world.Title;
            // (the world's own name, as it was written: one that is also a phrase of the interface was shown translated here and as written in the explorer)
            Inspector.Children.Add(new TextBlock { Text = Lang.Name(title), FontSize = TitleSize, Margin = new Thickness(0, 0, 0, 4), TextWrapping = TextWrapping.Wrap });
            string? N(int n) => n > 0 ? n.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
            Inspector.Children.Add(InfoTable(("Nesne", world.Objects.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("Kart tasarımı", N(world.Designs.Count)),
                ("Kablo", N(world.Cables.Count)), ("Mekanik bağlantı", N(world.Joints.Count))));
            // [ui-sade] no how-to paragraphs: the guide has them, the empty states and "?" point to it
            if (world.IsAssembly) MontajSources(world);   // [assembly] which circuits, how
            FrictionPairsSection(world);   // [surtunme-ayrinti] Pages/WorldPage.FrictionPairs.cs
            MaterialsButton();   // [malzeme-editor] Pages/WorldPage.Materials.cs
            // [ui-montaj-baglanti] no list of the objects here: the scene tree is that list
        }

        private string KindText(WorldObject o)
        {
            switch (o.Kind)
            {
                case WorldObjectKind.Board:
                    var d = World?.FindDesign(o.DesignId);
                    return "Kart · " + (d?.Name ?? "?") + (d != null ? $" · {d.Package.Schematic.Parts.Count} parça" : string.Empty);
                case WorldObjectKind.Component:
                    var preset = o.PresetId != null ? Lib.FindPreset(o.PresetId) : null;
                    var def = o.PartId != null ? Lib.Find(o.PartId) : null;
                    return "Parça · " + (preset?.Name ?? def?.Name ?? o.PartId) + (def != null ? " · " + def.Category : string.Empty);
                case WorldObjectKind.Model:
                    // [montaj-ortami] its part's file by name and its material by its name (it read "Box · ALUMINIUM")
                    return "3D model · " + Lang.Name(!string.IsNullOrEmpty(o.ModelPath) ? Path.GetFileNameWithoutExtension(o.ModelPath) : o.MeshName ?? "?") + " · " + Lang.T(RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For(o.Material).Name);
                case WorldObjectKind.Empty:
                    return "Boş nesne · " + (World?.MountedOn(o.Id).Count ?? 0) + " alt nesne";   // [empty]
                default:
                    return ReadyKind(o) ?? DriveKind(o) ?? "Mekanik · " + Shell.ShapeNames.Of(o.Shape) + " · " + Lang.T(RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For(o.Material).Name);   // [objs] [drive]
            }
        }

        private FrameworkElement Labeled(string label, FrameworkElement control, string? robotValue = null)
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            // Labels wrap instead of being cut off ("Kilitlenme akımı (A)" no longer loses its unit).
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(118) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var caption = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("B.TextSecondary"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 6, 0), ToolTip = label };
            if (robotValue != null)
            {
                // [ui-gecersiz] changed in the world from its robot's: bold, dotted, the robot's value in the tip
                caption.FontWeight = FontWeights.SemiBold;
                caption.Foreground = (Brush)FindResource("B.Text");
                caption.TextDecorations = new TextDecorationCollection { new TextDecoration { Location = TextDecorationLocation.Underline, Pen = new Pen((Brush)FindResource("B.Accent"), 1) { DashStyle = DashStyles.Dot } } };
                caption.ToolTip = Shell.Lang.T($"Montajında: {(robotValue.Length > 0 ? robotValue : "—")} · Montaj kartındaki Kaynağa döndür geri alır");
            }

            grid.Children.Add(caption);
            Grid.SetColumn(control, 1);
            grid.Children.Add(control);
            return grid;
        }

        private FrameworkElement Vector3Row(string label, double a, double b, double c, Action<double, double, double> set, string format = "0.##")
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
            sp.Children.Add(new TextBlock { Text = label, Foreground = (Brush)FindResource("B.TextSecondary"), Margin = new Thickness(0, 0, 0, 3) });
            var grid = new UniformGrid { Columns = 3 };
            var exact = new[] { a, b, c };
            // a value that rounds to nothing reads 0, not "-0" (a part turned by a robot's placement, -1e-17 m)
            string Shown(double v) => v.ToString(format, CultureInfo.CurrentCulture) is { } s && s.StartsWith("-", StringComparison.Ordinal) && s.Trim('-', '0', '.', ',').Length == 0 ? s.Substring(1) : v.ToString(format, CultureInfo.CurrentCulture);
            // each box names its axis on hover too (the three read alike)
            var boxes = exact.Select((v, i) => new TextBox { Text = Shown(v), Margin = new Thickness(0, 0, 4, 0), HorizontalContentAlignment = HorizontalAlignment.Right, ToolTip = "XYZ"[i].ToString() }).ToArray();
            // [k10-k14] each a number box from the start: the first click takes the box and its whole value (a click after
            // picking the object in the scene tree left the caret out, and the typed digits went nowhere)
            foreach (var bx in boxes) Theme.NumberCheck.Of(bx);
            var shown = boxes.Select(x => x.Text).ToArray();
            void Apply()
            {
                var vals = new double[3];
                for (int i = 0; i < 3; i++)
                {
                    if (boxes[i].Text == shown[i])
                    {
                        vals[i] = exact[i];   // an untouched box keeps the exact value, not the rounded one it shows
                        continue;
                    }

                    if (!Theme.NumberCheck.TryTake(boxes[i], out vals[i])) return;   // [k10-k14] the reason under the box
                }

                if (Math.Abs(vals[0] - a) > 1e-9 || Math.Abs(vals[1] - b) > 1e-9 || Math.Abs(vals[2] - c) > 1e-9) set(vals[0], vals[1], vals[2]);
            }

            foreach (var box in boxes)
            {
                box.LostFocus += (_, _) => Apply();
                box.KeyDown += (_, e) =>
                {
                    if (e.Key == Key.Enter) Apply();
                };
                grid.Children.Add(box);
            }

            sp.Children.Add(grid);
            return sp;
        }

        /// <summary>
        /// [k25] While the world runs, where each of this object's sketches runs: the event log said it once at the start,
        /// the board's own inspector says it as long as it runs.
        /// </summary>
        private void SketchPlaceNotes(WorldObject o)
        {
            foreach (var (refDes, where) in _session.SketchPlaces(o.Id))
            {
                string text = where switch
                {
                    "sandbox" => "{0}: çizim korumalı alanda çalışıyor (kendi süreci; ağ, dosyalarınız ve öbür programlar ona kapalı)",
                    "process" => "{0}: çizim kendi sürecinde çalışıyor (bellek sınırı, alt süreç yok); korumalı alan bu bilgisayarda kurulamadı",
                    "emulator" => "{0}: çizim öykünücüde çalışıyor (çipin kendi komutları, uygulamanın kodu değil)",
                    _ => "{0}: çizim uygulamanın içinde çalışıyor ve uygulamanın yetkileriyle çalışır: yalnız güvendiğiniz kodu çalıştırın"
                };
                var note = Note(string.Format(System.Globalization.CultureInfo.InvariantCulture, text, refDes));
                if (where == "app") note.SetResourceReference(TextBlock.ForegroundProperty, "B.Warning");
                Inspector.Children.Add(note);
            }
        }

        private void BoardSection(WorldDocument world, WorldObject o)
        {
            var d = world.FindDesign(o.DesignId);
            if (d == null) return;
            Inspector.Children.Add(Action("Kartı düzenle (devre · PCB · kod)", () => EditBoard(o), primary: true));
            Inspector.Children.Add(Action("Kartın kodunu yaz", () => _main.OpenWorldBoard(o.Id, "code")));
            var fw = d.Package.Firmware;
            if (fw.Count > 0) Inspector.Children.Add(Note("Yazılım: " + string.Join(", ", fw.Select(f => f.BoardRefDes + " · " + f.FileName + (f.IsBuildCurrent ? " (derli)" : " (derlenmemiş)")))));
            int copies = world.Objects.Count(x => x.DesignId == d.Id);
            if (copies > 1) Inspector.Children.Add(Note($"{copies} kart bu tasarımı paylaşıyor"));
            Inspector.Children.Add(Action("Ayrı proje dosyası olarak dışa aktar…", () =>
            {
                var dlg = new SaveFileDialog { Filter = RobotWin.Studio.Shell.Lang.Filter("RobotWin projesi (*.rwproj)|*.rwproj"), FileName = d.Name, DefaultExt = ".rwproj" };
                if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
                d.Package.Save(dlg.FileName);
                W.Status = "Kart dışa aktarıldı: " + Path.GetFileName(dlg.FileName);
            }));
        }

        /// <summary>
        /// [boards] Opens a board of the active world in the circuit, PCB and code pages: a board design directly, a plain
        /// Arduino / ESP32 component after turning it into a one-board design (its built-in program becomes editable code).
        /// </summary>
        /// <summary>[proje] The world's boards: designs and plain Arduino / ESP32 / Pico boards, by name.</summary>
        public System.Collections.Generic.IReadOnlyList<(string Id, string Name)> Boards()
        {
            if (World is not { } world) return Array.Empty<(string, string)>();
            return world.Objects.Where(o => o.Kind == WorldObjectKind.Board || (o.PartId != null && Lib.Find(o.PartId)?.Symbol == SymbolKind.Board))
                .Select(o => (o.Id, string.IsNullOrEmpty(o.Name) ? o.Id : o.Name)).ToList();
        }

        /// <summary>[proje-gezinme] The selected object, when it is one of these boards.</summary>
        public string? SelectedBoard(System.Collections.Generic.IEnumerable<string> boards) =>
            Scene.Selected is { } id && boards.Contains(id) ? id : null;

        /// <summary>[proje] Opens a board of the world by its id (as <see cref="OpenBoard(WorldObject)"/>); false when there is none.</summary>
        public bool OpenBoard(string id)
        {
            if (World?.Find(id) is not { } o) return false;
            OpenBoard(o);
            return true;
        }

        public void OpenBoard(WorldObject o)
        {
            if (o.Kind == WorldObjectKind.Board)
            {
                EditBoard(o);
                return;
            }

            if (o.PartId != null && Lib.Find(o.PartId)?.Symbol == SymbolKind.Board) ConvertToBoard(o);
        }

        private void EditBoard(WorldObject o)
        {
            var worldDoc = W.ActiveDocument;
            var d = World?.FindDesign(o.DesignId);
            if (d == null || worldDoc.Kind != DocumentKind.World) return;
            if (World!.IsAssembly && d.Package.Schematic.ProjectId is { Length: > 0 } pid)
            {
                // [assembly] A Montaj's board is its project: edit the project; the Montaj takes the changes when opened.
                var project = W.Documents.FirstOrDefault(x => x.Kind == DocumentKind.Design && !x.IsEmbedded && x.Package.Schematic.ProjectId == pid);
                var src = World.SourceOf(pid);
                if (project == null && src?.Path != null && System.IO.File.Exists(src.Path))
                {
                    W.Open(src.Path);
                    project = W.Documents.FirstOrDefault(x => x.Kind == DocumentKind.Design && x.Package.Schematic.ProjectId == pid);
                }

                if (project != null)
                {
                    W.Activate(project);
                    _main.Navigate("schematic");
                    W.Status = $"'{d.Name}' projesi açıldı: değişiklikler Montaj'a, Montaj açılınca gelir";
                    return;
                }
            }

            W.EditWorldDesign(worldDoc, d);
            _main.Navigate("schematic");
        }

        private void ComponentSection(WorldObject o)
        {
            var def = o.PartId != null ? Lib.Find(o.PartId) : null;
            if (def == null) return;
            var preset = o.PresetId != null ? Lib.FindPreset(o.PresetId) : null;
            var resolved = Lib.ResolveParameters(def, preset, o.Parameters);
            Inspector.Children.Add(Caption("Parametreler"));
            foreach (var p in def.Parameters)
            {
                // [uncluttered] a setting that only matters while another is on (the OPC UA port while OPC UA is on)
                if (p.ShownWhen is { } when)
                {
                    string other = resolved.TryGetValue(when.Key, out var ov) ? ov : def.Parameters.FirstOrDefault(x => x.Key == when.Key)?.DefaultValue ?? string.Empty;
                    if (other.Trim() != when.Value) continue;
                }

                string current = resolved.TryGetValue(p.Key, out var v) ? v : p.DefaultValue;
                string key = p.Key;
                FrameworkElement editor;
                if (p.IsYesNo)
                {
                    // [ui-anahtar] a yes/no setting is a switch, not a list reading "false" and "true"
                    var sw = new CheckBox { IsChecked = current.Trim().Equals("true", StringComparison.OrdinalIgnoreCase), Style = (Style)FindResource("Switch"), VerticalAlignment = VerticalAlignment.Center };
                    sw.Click += (_, _) =>
                    {
                        string c = sw.IsChecked == true ? "true" : "false";
                        if (!c.Equals(current, StringComparison.OrdinalIgnoreCase)) Edit(p.Label + " değişti", () => o.Parameters[key] = c);
                    };
                    editor = sw;
                }
                else if (p.Choices != null && Theme.Segmented.Suits(p.Choices.Select(Shell.Lang.ChoiceText).ToList()))
                {
                    // [ui-segment] two or three short choices side by side, not behind a drop-down
                    var seg = new Theme.Segmented(p.Choices.Select(c => (c, Shell.Lang.ChoiceText(c))), current);
                    seg.Changed += c =>
                    {
                        if (c != current) Edit(p.Label + " değişti", () => o.Parameters[key] = c);
                    };
                    editor = seg;
                }
                else if (p.Choices != null && p.Choices.Length > 0)
                {
                    var cb = new ComboBox();
                    foreach (var c in p.Choices) cb.Items.Add(new ComboBoxItem { Content = Shell.Lang.ChoiceText(c), Tag = c, IsSelected = c == current });   // [lang] the value in Tag
                    cb.SelectionChanged += (_, _) =>
                    {
                        if (cb.SelectedItem is ComboBoxItem it && it.Tag is string c && c != current) Edit(p.Label + " değişti", () => o.Parameters[key] = c);
                    };
                    editor = cb;
                }
                else if (SchematicPage.IsQuantity(p))
                {
                    // [k10-k14] read as the circuit's inspector reads it, refused with the reason under the box
                    var tb = new TextBox { Text = Theme.NumberText.Shown(current), ToolTip = string.IsNullOrEmpty(p.Unit) ? null : p.Unit };
                    var check = SchematicPage.QuantityCheck(tb, p);
                    void Take()
                    {
                        string typed = Theme.NumberText.Stored(tb.Text);
                        if (typed == current) return;
                        var r = check.Take();
                        if (r.Ok) Edit(p.Label + " değişti", () => o.Parameters[key] = Theme.NumberText.Quantity(typed, r.Value));
                        else check.SetQuietly(Theme.NumberText.Shown(current));
                    }

                    tb.LostFocus += (_, _) => Take();
                    tb.KeyDown += (_, e) =>
                    {
                        if (e.Key == Key.Enter) Take();
                    };
                    editor = tb;
                }
                else
                {
                    var tb = new TextBox { Text = current, ToolTip = string.IsNullOrEmpty(p.Unit) ? null : p.Unit };
                    tb.LostFocus += (_, _) =>
                    {
                        if (tb.Text != current) Edit(p.Label + " değişti", () => o.Parameters[key] = tb.Text);
                    };
                    editor = tb;
                }

                string? robotValue = o.RobotBase is { } robotBase && o.Parameters.ContainsKey(key)
                                     && !string.Equals(robotBase.TryGetValue("param:" + key, out var rb) ? rb : string.Empty, o.Parameters[key], StringComparison.Ordinal)
                    ? RobotValue(o, "param:" + key, rb ?? string.Empty) : null;   // [ui-gecersiz]
                Inspector.Children.Add(Labeled(p.Label + (string.IsNullOrEmpty(p.Unit) ? string.Empty : $" ({p.Unit})"), editor, robotValue));
            }

            if (def.Symbol == SymbolKind.Board)
            {
                // [proje-gezinme] its code as it stands; its circuit (it becomes a board design for that)
                Inspector.Children.Add(Action("Kodu aç", () => _main.OpenWorldBoard(o.Id, "code"), primary: true));
                Inspector.Children.Add(Action("Devreyi aç", () => _main.OpenWorldBoard(o.Id, "schematic")));
            }
        }

        /// <summary>A free-standing Arduino/ESP32 becomes a one-part design that can carry code and extra circuitry.</summary>
        private void ConvertToBoard(WorldObject o)
        {
            var world = World!;
            var def = Lib.Find(o.PartId!)!;
            var pkg = new ProjectPackage { Schematic = new Schematic { Title = o.Name } };
            var part = pkg.Schematic.AddPart(Lib, o.PresetId ?? o.PartId!, new GridPoint(0, 0));
            foreach (var kv in o.Parameters) part.Parameters[kv.Key] = kv.Value;
            Edit($"{o.Name} kart tasarımına dönüştü", () =>
            {
                var d = world.AddDesign(pkg);
                // Cables keep working: "D9" on the component becomes "U1.D9" on the board.
                foreach (var c in world.Cables)
                {
                    if (c.A.ObjectId == o.Id) c.A.Pin = part.RefDes + "." + c.A.Pin;
                    if (c.B.ObjectId == o.Id) c.B.Pin = part.RefDes + "." + c.B.Pin;
                }

                o.Kind = WorldObjectKind.Board;
                o.DesignId = d.Id;
                o.PartId = null;
                o.PresetId = null;
                o.Material = "FR4";
            });
            EditBoard(o);   // the page asked for is the caller's to show
        }

        private void PortSection(WorldDocument world, WorldObject o)
        {
            if (Scene.PortOf(o.Id) is not { } pf) return;
            var attached = world.Joints.Where(j => j.ObjectB == o.Id && j.PortB == pf.Name).Select(j => world.Find(j.ObjectA)?.Name).Where(n => n != null).ToList();
            Inspector.Children.Add(Caption(pf.Label));
            Inspector.Children.Add(Note(attached.Count == 0
                ? $"{pf.Label} boşta."
                : $"{pf.Label} üzerinde takılı: {string.Join(", ", attached)}."));   // no suffix to fit the label ("kolu" takes "-na", "mili" "-ne")
        }

        private void CablesSection(WorldDocument world, WorldObject o)
        {
            var cables = world.Cables.Where(c => c.A.ObjectId == o.Id || c.B.ObjectId == o.Id).ToList();
            var pins = Scene.PinsOf(o.Id);
            Inspector.Children.Add(Caption($"Kablolar ({cables.Count}) · {pins.Count} bağlanabilir pin"));
            if (cables.Count == 0)
            {
                Inspector.Children.Add(Note(pins.Count == 0 ? "Elektrik bağlantısı yok" : "Kablo yok"));
                return;
            }

            foreach (var c in cables)
            {
                bool isA = c.A.ObjectId == o.Id;
                var mine = isA ? c.A : c.B;
                var other = isA ? c.B : c.A;
                var otherObj = world.Find(other.ObjectId);
                // [ui-dar] a cable a block of its own: its ends and the delete on one line, its values as a table, its gauge
                // and length under them; side by side with the values, a narrow panel broke the values a letter a line
                var grid = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
                var sp = new StackPanel();
                var dot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 0, 6, 0) };
                try
                {
                    dot.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c.Color));
                }
                catch (FormatException)
                {
                    dot.Fill = Brushes.Orange;   // [palette] a cable's insulation when its colour cannot be read
                }

                var line = new DockPanel();
                dot.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(dot, Dock.Left);
                line.Children.Add(dot);
                var del = new Button { Style = (Style)FindResource("Btn.Icon"), Width = 26, Height = 26, ToolTip = "Kabloyu sök", Content = new Theme.Icon { Data = (Geometry)FindResource("I.Delete"), Size = 13 } };
                DockPanel.SetDock(del, Dock.Right);
                line.Children.Add(del);
                line.Children.Add(new TextBlock { Text = Lang.Name($"{mine.Pin} → {(otherObj != null ? Lang.NameText(otherObj.Name) : "?")} {other.Pin}"), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
                sp.Children.Add(line);
                var (span, len, verdict, bad) = CableFit(c);
                double drop = CableDrop(c);
                // [baglantilar] while it runs, the current the cable carries (its drop over its resistance)
                double ohm = drop > 0 ? _session.CableElectrical(c).Resistance : 0;
                string current = ohm > 1e-9 ? $" · akım {SiValue.Shown(drop / ohm, "A")}" : string.Empty;
                sp.Children.Add(InfoTable(("Kesit", $"AWG {c.Awg:0}"), ("Uzunluk", $"{len * 100:0} cm"), ("Uçlar arası", $"{span * 100:0} cm"),
                    ("Direnç", $"{WorldCable.Resistance(c.Awg, len) * 1000:0.#} mΩ"), ("Düşüm", drop > 0 ? SiValue.Shown(drop, "V") : null),
                    ("Akım", drop > 0 && ohm > 1e-9 ? SiValue.Shown(drop / ohm, "A") : null), ("En çok", $"{WorldCable.Ampacity(c.Awg):0.#} A")));
                sp.Children.Add(new TextBlock { Text = verdict, Style = (Style)FindResource("Text.Caption"), Foreground = bad ? DangerBrush : (Brush)FindResource("B.TextSecondary") });
                // [baglantilar] a click on the row shows the cable in the scene
                string cableId = c.Id;
                sp.Background = Brushes.Transparent;
                sp.Cursor = Cursors.Hand;
                sp.MouseLeftButtonUp += (_, _) => Scene.SelectCable(cableId);
                grid.Children.Add(sp);
                var awg = new ComboBox { Width = 64, Margin = new Thickness(0, 0, 4, 0), ToolTip = "Kablo kesiti (AWG)" };
                foreach (var g in new[] { 30, 28, 26, 24, 22, 20, 18, 16, 14, 12 }) awg.Items.Add(new ComboBoxItem { Content = g.ToString(CultureInfo.InvariantCulture), Tag = (double)g, IsSelected = Math.Abs(g - c.Awg) < 0.5 });
                var cable = c;
                awg.SelectionChanged += (_, _) =>
                {
                    if (awg.SelectedItem is ComboBoxItem it && Math.Abs((double)it.Tag - cable.Awg) > 0.1) Edit("Kablo kesiti değişti", () => cable.Awg = (double)it.Tag);
                };
                var sizes = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 2, 0, 0) };
                sizes.Children.Add(awg);
                sizes.Children.Add(JumperLengthBox(cable));
                grid.Children.Add(sizes);
                del.Click += (_, _) => Edit("Kablo söküldü", () => world.Cables.Remove(cable));
                Inspector.Children.Add(grid);
            }
        }

        private void JointsSection(WorldDocument world, WorldObject o)
        {
            var joints = world.Joints.Where(j => j.ObjectA == o.Id || j.ObjectB == o.Id).ToList();
            Inspector.Children.Add(Caption($"Mekanik bağlantılar ({joints.Count})"));
            var couplings = new HashSet<WorldCoupling>();
            foreach (var j in joints)
            {
                var other = world.Find(j.ObjectA == o.Id ? j.ObjectB : j.ObjectA);
                string kind = j.Kind switch
                {
                    WorldJointKind.Hinge => "menteşe",
                    WorldJointKind.Slider => "kızak",
                    WorldJointKind.Character => "karakter",
                    WorldJointKind.Configurable => "yapılandırılabilir",
                    _ => "sabit"
                };
                string port = j.ObjectA == o.Id && !string.IsNullOrEmpty(j.PortB) ? (Scene.PortOf(j.ObjectB!)?.Label ?? j.PortB) : string.Empty;
                var grid = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                var joint = j;
                var del = new Button { Style = (Style)FindResource("Btn.Icon"), Width = 26, Height = 26, ToolTip = "Bağlantıyı çöz", Content = new Theme.Icon { Data = (Geometry)FindResource("I.Delete"), Size = 13 } };
                del.Click += (_, _) => Edit("Bağlantı çözüldü", () =>
                {
                    world.Joints.Remove(joint);
                    world.PruneCouplings();   // [couple] its gears go with it
                });
                DockPanel.SetDock(del, Dock.Right);
                grid.Children.Add(del);
                grid.Children.Add(new TextBlock
                {
                    Text = (j.ObjectA == o.Id ? "→ " : "← ") + (other != null ? Lang.Name(other.Name) : Lang.T("zemin")) + (port.Length > 0 ? " · " + Lang.T(port) : string.Empty) + " (" + Lang.T(kind) + ")",   // [montaj-ortami] the user's names as written
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    FontWeight = Scene.HighlightedJoint == j.Id ? FontWeights.SemiBold : FontWeights.Normal,
                });
                // [baglantilar] a click on the row shows the joint in the scene (again: hides it)
                grid.Background = Brushes.Transparent;
                grid.Cursor = Cursors.Hand;
                grid.ToolTip = null;
                grid.MouseLeftButtonUp += (_, _) =>   // the remove button handles its own click
                {
                    Scene.HighlightJoint(Scene.HighlightedJoint == joint.Id ? null : joint.Id);
                    BuildInspector();
                };
                Inspector.Children.Add(grid);
                if (j.Kind == WorldJointKind.Fixed && string.IsNullOrEmpty(j.PortB)) FasteningRow(j);   // [fasten] Pages/WorldPage.Surface.cs
                if (j.Driven && j.ObjectA == o.Id) DriveRow(j);   // [drive] an imported robot's axis
                if (j.Axial && j.ObjectA == o.Id) CouplingRows(world, j, couplings);   // [couple] Pages/WorldPage.Couplings.cs
                if (j.SixAxis && j.ObjectA == o.Id) SixAxisRows(j);   // [d6] Pages/WorldPage.SixAxis.cs
                if (j.Sprung && j.ObjectA == o.Id) SpringRows(j);   // [spring] Pages/WorldPage.Couplings.cs
                if (j.Bearing != null && j.ObjectA == o.Id) BearingRows(j);   // [bearing] Pages/WorldPage.Couplings.cs
                if (j.Axial && j.ObjectA == o.Id && string.IsNullOrEmpty(j.PortB)) JointFrameRows(j);   // [montaj-ortami] its axis and point (Pages/WorldPage.JointFrame.cs)
                if (j.ObjectA == o.Id && j.MimicOf == null) JointLimitRows(j);   // [break] limits, break force and torque (Pages/WorldPage.JointLimits.cs)
            }

            Inspector.Children.Add(Action("Başka bir nesneye bağla (B)", () => SetTool(WorldTool.Joint)));
        }

        /// <summary>
        /// [drive] The motor of a hinge or slider (an imported robot's axis): where it holds the part (° or mm) or how fast it
        /// turns it; while running the motor follows at once, stopped it is the part's starting command.
        /// </summary>
        private void DriveRow(WorldJoint j)
        {
            bool hinge = j.Kind == WorldJointKind.Hinge, speed = j.Drive == WorldJoint.DriveSpeedMode;
            double scale = hinge ? 1 : 1000;   // a slider's travel and speed in mm
            string unit = speed ? (hinge ? "°/s" : "mm/s") : hinge ? "°" : "mm";
            double min = double.MinValue, max = double.MaxValue;
            if (!speed && j.Lower is { } lo && j.Upper is { } hi)
            {
                min = lo * scale;
                max = hi * scale;
            }

            if (j.MimicOf != null)
            {
                // [urdf] A mimic joint follows its master: it has no target of its own.
                var master = World?.Joints.FirstOrDefault(x => x.Id == j.MimicOf);
                string factor = j.MimicFactor is { } f ? $" × {f.ToString("0.###", CultureInfo.CurrentCulture)}" : string.Empty;
                string offset = j.MimicOffset != 0 ? $" + {(j.MimicOffset * (hinge ? 180 / Math.PI : 1000)).ToString("0.##", CultureInfo.CurrentCulture)} {(hinge ? "°" : "mm")}" : string.Empty;
                Inspector.Children.Add(Note("İzlediği eklem: " + (master?.RosName ?? j.MimicOf) + factor + offset));
                return;
            }

            string label = (speed ? "Motor hızı" : "Motor hedefi") + " (" + unit + ")";
            Inspector.Children.Add(NumberField(label, j.DriveTarget * scale, v =>
            {
                double value = v / scale;
                Edit("Motor hedefi değişti", () => j.DriveTarget = value);
                _session.Physics?.SetJointTarget(j.Id, value);   // a running world: at once
            }, min, max, "0.#"));
            string force = j.DriveForce > 0 ? j.DriveForce.ToString("0.#", CultureInfo.CurrentCulture) + (hinge ? " N·m" : " N") : (hinge ? "10 N·m" : "200 N");
            Inspector.Children.Add(new TextBlock
            {
                Text = "Tork sınırı " + force + (min > double.MinValue ? $" · aralık {min:0.#} … {max:0.#} {unit}" : string.Empty),
                Foreground = (Brush)FindResource("B.TextSecondary"),
                FontSize = (double)FindResource("T.Caption"),
                Margin = new Thickness(0, 0, 0, 6)
            });
        }

        private TextBlock? _live;

        private void LiveSection(WorldObject o)
        {
            RealValuesSection(o);
            Inspector.Children.Add(Caption("Canlı ölçüm"));
            _live = new TextBlock { FontFamily = (FontFamily)FindResource("F.Mono"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("B.TextSecondary") };
            Inspector.Children.Add(_live);
            UpdateLive();
        }

        private void UpdateLive()
        {
            if (_live == null) return;
            var world = World;
            var o = world?.Find(Scene.Selected);
            if (o == null || _session.State == SimState.Stopped || _session.Circuit == null)
            {
                _live.Text = "Simülasyon durdu";
                return;
            }

            var lines = new List<string>();
            double t = _session.Temperature(o);
            if (!double.IsNaN(t)) lines.Add($"En sıcak parça : {t:0.0} °C");
            if (_session.Physics is { } ph && ph.MaterialOf(o.Id) is { } mat)   // [thermal]
            {
                double tb = ph.TemperatureOf(o.Id);
                // Two shapes, not one with an optional tail: a pattern with two holes side by side cut "%100" into "10" and "0".
                double stiff = mat.ModulusFactor(tb) * 100;
                lines.Add(double.IsNaN(mat.GlassTransition)
                    ? $"Gövde sıcaklığı: {tb:0.0} °C · {mat.Name}: {ph.MaterialStateOf(o.Id)} (sertlik %{stiff:0})"
                    : $"Gövde sıcaklığı: {tb:0.0} °C · {mat.Name}: {ph.MaterialStateOf(o.Id)} (sertlik %{stiff:0}, camsı geçiş {mat.GlassTransition:0} °C)");
                double q = ph.HeatOf(o.Id);
                if (q > 0.001) lines.Add($"Üretilen ısı   : {SiValue.Shown(q, "W")}");
            }
            if (_session.FaultOf(o.Id) is { } fault) lines.Add($"DURUM          : ARIZALI · {fault.AreaName}: {fault.Message}");   // [u8]
            if (o.Kind == WorldObjectKind.Component)
            {
                var r = _session.Circuit.ComponentRef(o.Id);
                foreach (var d in r != null ? _session.Circuit.Compiled.DevicesOf(r) : Array.Empty<RobotTwin.CoreSim.Analog.AnalogDevice>())
                {
                    switch (d)
                    {
                        case Servo s:
                            lines.Add($"Servo açısı    : {s.AngleDeg:0.0}° (hedef {(double.IsNaN(s.TargetAngleDeg) ? "—" : s.TargetAngleDeg.ToString("0.0", CultureInfo.CurrentCulture) + "°")})");
                            lines.Add($"Darbe          : {s.PulseWidth * 1e6:0} µs · akım {s.SupplyCurrent * 1000:0} mA");
                            break;
                        case DcMotor m:
                            lines.Add($"Motor          : {m.OutputRpm:0} rpm · {m.Current * 1000:0} mA · {m.Voltage:0.00} V");
                            lines.Add($"Tork (çıkış)   : {m.OutputTorque * 100:0.00} N·cm · sargı {m.Thermal.TemperatureC:0} °C");
                            break;
                    }
                }
            }

            ReadyLive(o, lines);   // [objs] propeller thrust, roller load, light flux
            WingLive(o, lines);   // [linkage] deflection, lift, pushrod and servo load (Pages/WorldPage.Wings.cs)
            CouplingLive(o, lines);   // [couple] gear, belt and screw loads (Pages/WorldPage.Couplings.cs)
            foreach (var pin in Scene.PinsOf(o.Id).Take(16))
            {
                double v = _session.Voltage(new CableEnd { ObjectId = o.Id, Pin = pin.Pin });
                if (!double.IsNaN(v)) lines.Add($"{pin.Pin,-14} : {SiValue.Shown(v, "V")}");
            }

            _live.Text = Shell.Lang.T(string.Join("\n", lines));   // [lang] line by line
        }

        /// <summary>[montaj-ortami] A 3D-printed material (infill means something for it); a metal, wood or glass part is solid.</summary>
        private static bool Printed(string? material) =>
            RobotTwin.CoreSim.Modeling.ModelMaterials.All.Any(x => x.Printed && string.Equals(x.Name, material ?? "PLA", StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// [montaj-ortami] Whether the object's mass follows its material: none typed, one that came with its part's file (its
        /// part's material then), or one equal to what its old material gave. A mass the user typed stays.
        /// </summary>
        private const string MassTypedKey = "massTyped";

        private bool MassFollows(WorldDocument world, WorldObject o)
        {
            if (o.MassKg is not { } kg) return true;
            if (o.Parameters.TryGetValue(MassTypedKey, out var typedMark) && typedMark == "true") return false;   // typed in the inspector: it stays
            if (!string.IsNullOrEmpty(o.ModelPath)) return true;
            double auto = EstimateMass(world, o, typed: false);
            return Math.Abs(kg * 1000 - auto) <= 0.01 * Math.Max(1, auto);
        }

        private double EstimateMass(WorldDocument world, WorldObject o, bool typed = true)
        {
            if (typed && o.MassKg is { } m) return m * 1000;
            // the physics' own rule (WorldGeometry): a print's walls plus its infill, any other material solid
            double density = o.Material == "KAUÇUK" ? RobotTwin.CoreSim.Mechanics.MechatronicSystem.DensityOf("ABS") : RobotTwin.CoreSim.Mechanics.MechatronicSystem.EffectiveDensity(o.Material, o.Infill);
            switch (o.Kind)
            {
                case WorldObjectKind.Body:
                    double v = o.Shape switch
                    {
                        "cylinder" => Math.PI * o.SizeX * o.SizeX / 4 * o.SizeZ,
                        "wheel" => Math.PI * o.SizeX * o.SizeX / 4 * o.SizeZ * 0.55,
                        "sphere" => Math.PI / 6 * o.SizeX * o.SizeX * o.SizeX,
                        _ => RobotTwin.CoreSim.Sandbox.WorldPhysics.MaterialVolume(o)   // [shell] hollow bodies weigh their walls
                    };
                    return v * density * 1000;
                case WorldObjectKind.Model when o.Mesh != null:
                    try
                    {
                        var mesh = MeshModel.FromEmbedded(o.Mesh);
                        return Math.Abs(RobotTwin.CoreSim.Mechanics.MassProperties.FromMesh(mesh, density).Mass) * 1000;
                    }
                    catch (FormatException)
                    {
                        return 0;
                    }

                case WorldObjectKind.Component:
                    return AssemblyEstimates.ComponentMass(o) * 1000;
                case WorldObjectKind.Board:
                    var b = world.FindDesign(o.DesignId)?.Package.Schematic.Board;
                    double area = b != null ? b.Width * b.Height * 1e-6 : 0.003;
                    return (area * 0.0016 * 1850 + (world.FindDesign(o.DesignId)?.Package.Schematic.Parts.Count ?? 0) * 0.0008) * 1000;
                default:
                    return 0;
            }
        }
    }
}
