using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [constraints] Unity's constraint cards: Aim, Position, Rotation and Parent constraint. Each picks its source from
    /// the scene and, like Unity's Activate, keeps the offset the part has from it then; the part is placed from its
    /// source after every edit (CoreSim Sandbox/WorldConstraints.cs, applied in Workspace.CommitWorldChange). A run moves
    /// parts by physics alone, so the card says so.
    /// </summary>
    public partial class WorldPage
    {
        /// <summary>
        /// [constraints] The snapshot "constraints": a camera that keeps looking at a cart and a flag that keeps above it,
        /// the cart then moved and turned; both followed it.
        /// </summary>
        private void ConstraintSnapshot()
        {
            var w = new WorldDocument { Title = "Kısıtlar" };
            var floor = w.AddBody("box", 0.8, 0.6, 0.01, new WorldPose { Z = -0.005 });
            floor.Name = "Zemin";
            floor.IsStatic = true;
            floor.Color = "#8A8F98";
            var cart = w.AddBody("box", 0.12, 0.08, 0.04, new WorldPose { X = 0.25, Y = 0.1, Z = 0.02 });
            cart.Name = "Araba";
            cart.Color = "#3B82C4";
            var camera = w.AddBody("box", 0.07, 0.03, 0.03, new WorldPose { X = -0.25, Y = -0.18, Z = 0.25 });
            camera.Name = "Kamera";
            camera.IsStatic = true;
            camera.Color = "#2A2D34";
            var flag = w.AddBody("box", 0.01, 0.01, 0.1, new WorldPose { X = 0.25, Y = 0.1, Z = 0.1 });
            flag.Name = "Bayrak";
            flag.Color = "#E87A2C";
            WorldConstraints.AddAim(camera, cart);
            WorldConstraints.AddPosition(flag, cart);
            cart.Pose.X = 0.05;
            cart.Pose.Y = 0.2;
            cart.Pose.Yaw = 30;
            WorldConstraints.Apply(w);
            _main.NewWorld(w);
            OnShown();
            Scene.FrameAll();
            Scene.Select(camera.Id);
            BuildInspector();
            InspectorPane.UpdateLayout();
            // the constraint card at the top of the inspector (the cards are rebuilt around their titles, so it is found by its title)
            string title = Shell.Lang.T(ConstraintTitle(WorldConstraints.AimKey));
            TextBlock? Find(DependencyObject at)
            {
                for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(at); i++)
                {
                    var child = System.Windows.Media.VisualTreeHelper.GetChild(at, i);
                    if (child is TextBlock tb && tb.Text == title) return tb;
                    if (Find(child) is { } found) return found;
                }

                return null;
            }

            if (Find(Inspector) is { } card)
            {
                var top = card.TransformToAncestor(Inspector).Transform(new Point(0, 0)).Y;
                InspectorPane.ScrollToVerticalOffset(Math.Max(0, top - 16));
            }
        }

        /// <summary>
        /// [kisit-sec] For the journeys: a constraint's source picked in the view as by hand. Beside every part the pick goes on, the part
        /// that carries the constraint is not taken, Esc leaves it, and a click on a part makes it the source. What went wrong, or nothing.
        /// </summary>
        internal string ConstraintPickCheck()
        {
            ConstraintSnapshot();
            var w = World!;
            var camera = w.Objects.First(o => o.Name == "Kamera");
            var flag = w.Objects.First(o => o.Name == "Bayrak");
            Scene.Select(camera.Id);
            BuildInspector();
            InspectorPane.UpdateLayout();
            var wrong = new System.Collections.Generic.List<string>();
            var button = Descendants(Inspector).OfType<System.Windows.Controls.Primitives.ToggleButton>().FirstOrDefault(b => System.Windows.Automation.AutomationProperties.GetName(b) == Shell.Lang.T("Sahneden seç"));
            if (button == null) return "FAIL no button that picks the source in the view";
            void Press()
            {
                button.IsChecked = button.IsChecked != true;
                button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            }

            Point At(WorldObject o) => Scene.ScreenOf(new System.Windows.Media.Media3D.Point3D(o.Pose.X, o.Pose.Y, o.Pose.Z)) ?? new Point(-1, -1);
            Press();
            if (!Scene.PickingPart) wrong.Add("the button does not start the pick");
            Scene.PartPickDown(new Point(1, 1));
            if (!Scene.PickingPart) wrong.Add("a click beside every part ended the pick");
            Scene.PartPickMove(At(camera));
            if (Scene.PartUnderPick != null) wrong.Add("the part itself can be taken as its source");
            if (!Scene.LeaveSurfacePick() || Scene.PickingPart || button.IsChecked == true) wrong.Add("Esc does not leave the pick");
            Press();
            Scene.PartPickMove(At(flag));
            if (Scene.PartUnderPick != flag.Id) wrong.Add("the part under the pointer is not marked");
            Scene.PartPickDown(At(flag));
            string source = camera.Parameters.TryGetValue(WorldConstraints.AimKey, out var s) ? s : "";
            if (source != flag.Id) wrong.Add("the click did not make the part the source: " + source);
            if (Scene.PickingPart || Scene.Selected != camera.Id) wrong.Add("after the pick the part is not selected any more");
            return string.Join("\n", wrong.Select(x => "FAIL " + x));
        }

        private static System.Collections.Generic.IEnumerable<DependencyObject> Descendants(DependencyObject root)
        {
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
                yield return child;
                foreach (var d in Descendants(child)) yield return d;
            }
        }

        private static string ConstraintTitle(string key) => key switch
        {
            WorldConstraints.AimKey => "Hedefe bak kısıtı",
            WorldConstraints.PositionKey => "Konum kısıtı",
            WorldConstraints.RotationKey => "Dönüş kısıtı",
            _ => "Üst nesne kısıtı"
        };

        /// <summary>The "Kısıtlar" group of Add Component: the constraints the part does not carry yet.</summary>
        private MenuItem? ConstraintMenu(WorldObject o)
        {
            var group = new MenuItem { Header = "Kısıtlar" };
            void Item(string key)
            {
                if (WorldComponents.Has(o, key)) return;
                var mi = new MenuItem { Header = ConstraintTitle(key) };
                mi.Click += (_, _) =>
                {
                    Edit(ConstraintTitle(key) + " eklendi", () =>
                    {
                        o.Parameters[key] = "";   // no source yet: chosen on its card
                        if (key == WorldConstraints.AimKey) o.Parameters[WorldConstraints.AimAxisKey] = "+X";
                    });
                    BuildInspector();
                };
                group.Items.Add(mi);
            }

            foreach (string key in new[] { WorldConstraints.AimKey, WorldConstraints.PositionKey, WorldConstraints.RotationKey, WorldConstraints.ParentKey }) Item(key);
            return group.Items.Count > 0 ? group : null;
        }

        private void ConstraintSections(WorldDocument world, WorldObject o)
        {
            foreach (var key in WorldConstraints.Keys)
            {
                if (!WorldComponents.Has(o, key)) continue;
                string title = ConstraintTitle(key);
                void Remove()
                {
                    foreach (var k in WorldConstraints.KeysOf(key)) o.Parameters.Remove(k);
                    WorldComponents.ForgetOff(o, key);
                }

                if (OffCard(o, key, title, title + " kaldırıldı", Remove)) continue;
                var head = FeatureHeader(title, title + " kaldırıldı", Remove, toggle: key);
                Inspector.Children.Add(head);
                SourceRow(world, o, key);
                var source = world.Find(o.Parameters.TryGetValue(key, out var id) ? id : null);
                if (key == WorldConstraints.AimKey) AimAxisRow(o);
                if (key == WorldConstraints.PositionKey && source != null) PositionRows(o);
                if (key == WorldConstraints.RotationKey && source != null)
                {
                    var r = WorldConstraints.TryVector(o.Parameters.TryGetValue(WorldConstraints.RotationOffsetKey, out var s) ? s : null) ?? Vec3.Zero;
                    Inspector.Children.Add(Vector3Row("Açı farkı", "°", r.X, r.Y, r.Z, (x, y, z) => Edit("Açı farkı değişti", () =>
                        o.Parameters[WorldConstraints.RotationOffsetKey] = WorldConstraints.Text(new Vec3(x, y, z)))));
                }

                if (source != null && key != WorldConstraints.AimKey)
                    Inspector.Children.Add(Action("Şimdiki yerini koru", () => Edit(title + ": yeri korundu", () => Activate(o, key, source)),
                        "Parçanın kaynağa göre şimdiki yeri ve açısı yeni fark olur."));
                if (source == null) Inspector.Children.Add(Note("Kaynak seçilmedi"));
            }
        }

        private static void Activate(WorldObject o, string key, WorldObject source)
        {
            switch (key)
            {
                case WorldConstraints.PositionKey:
                    WorldConstraints.AddPosition(o, source, o.Parameters.TryGetValue(WorldConstraints.PositionAxesKey, out var axes) ? axes : "xyz");
                    break;
                case WorldConstraints.RotationKey:
                    WorldConstraints.AddRotation(o, source);
                    break;
                case WorldConstraints.ParentKey:
                    WorldConstraints.AddParent(o, source);
                    break;
                default:
                    WorldConstraints.AddAim(o, source, o.Parameters.TryGetValue(WorldConstraints.AimAxisKey, out var ax) ? ax : "+X");
                    break;
            }
        }

        private void SourceRow(WorldDocument world, WorldObject o, string key)
        {
            var combo = new ComboBox { Margin = new Thickness(0, 0, 0, 6) };
            combo.Items.Add(new ComboBoxItem { Content = Shell.Lang.T("(kaynak yok)"), Tag = "" });
            string current = o.Parameters.TryGetValue(key, out var id) ? id : "";
            foreach (var s in world.Objects.Where(s => WorldConstraints.CanUse(world, o, s)))
            {
                var item = new ComboBoxItem { Content = s.Name, Tag = s.Id };
                combo.Items.Add(item);
                if (string.Equals(s.Id, current, StringComparison.OrdinalIgnoreCase)) combo.SelectedItem = item;
            }

            combo.SelectedItem ??= combo.Items[0];
            void Take(string pick)
            {
                if (string.Equals(pick, current, StringComparison.OrdinalIgnoreCase)) return;
                Edit(ConstraintTitle(key) + ": kaynak seçildi", () =>
                {
                    if (world.Find(pick) is { } source) Activate(o, key, source);
                    else o.Parameters[key] = "";
                });
                BuildInspector();
            }

            combo.SelectionChanged += (_, _) => Take((combo.SelectedItem as ComboBoxItem)?.Tag as string ?? "");
            // [kisit-sec] the source clicked in the view: a list of every part's name is no help among a hundred of them
            var pipette = IconButton<System.Windows.Controls.Primitives.ToggleButton>("I.Pipette", "Sahneden seç", 26, 15);
            pipette.Margin = new Thickness(4, 0, 0, 6);
            pipette.Click += (_, _) =>
            {
                if (pipette.IsChecked != true) Scene.CancelPointPick();
                else
                    Scene.PickPart(id => world.Find(id) is { } s && WorldConstraints.CanUse(world, o, s), id =>
                    {
                        pipette.IsChecked = false;
                        Take(id);
                    }, () => pipette.IsChecked = false);
                Scene.Focus();
            };
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            var label = new TextBlock { Text = Shell.Lang.T("Kaynak"), Width = 90, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(label, Dock.Left);
            row.Children.Add(label);
            DockPanel.SetDock(pipette, Dock.Right);
            row.Children.Add(pipette);
            row.Children.Add(combo);
            Inspector.Children.Add(row);
        }

        private void AimAxisRow(WorldObject o)
        {
            var combo = new ComboBox { Margin = new Thickness(0, 0, 0, 6), ToolTip = null };
            string current = o.Parameters.TryGetValue(WorldConstraints.AimAxisKey, out var a) ? a : "+X";
            foreach (var ax in WorldConstraints.Axes) combo.Items.Add(ax);
            combo.SelectedItem = WorldConstraints.Axes.Contains(current) ? current : "+X";
            combo.SelectionChanged += (_, _) =>
            {
                if (combo.SelectedItem is string pick && pick != current) Edit("Bakan eksen değişti", () => o.Parameters[WorldConstraints.AimAxisKey] = pick);
            };
            var row = new DockPanel();
            var label = new TextBlock { Text = Shell.Lang.T("Bakan eksen"), Width = 90, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(label, Dock.Left);
            row.Children.Add(label);
            row.Children.Add(combo);
            Inspector.Children.Add(row);
        }

        private void PositionRows(WorldObject o)
        {
            string axes = o.Parameters.TryGetValue(WorldConstraints.PositionAxesKey, out var s) ? s.ToLowerInvariant() : "xyz";
            var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            row.Children.Add(new TextBlock { Text = Shell.Lang.T("İzlenen eksenler"), Width = 110, VerticalAlignment = VerticalAlignment.Center });
            foreach (char c in "xyz")
            {
                char axis = c;
                var box = new CheckBox { Content = char.ToUpperInvariant(axis).ToString(), IsChecked = axes.Contains(axis), Margin = new Thickness(0, 0, 12, 0) };
                box.Click += (_, _) => Edit("İzlenen eksenler değişti", () =>
                {
                    string now = string.Concat("xyz".Where(k => k == axis ? box.IsChecked == true : axes.Contains(k)));
                    o.Parameters[WorldConstraints.PositionAxesKey] = now;
                });
                row.Children.Add(box);
            }

            Inspector.Children.Add(row);
            var off = WorldConstraints.TryVector(o.Parameters.TryGetValue(WorldConstraints.PositionOffsetKey, out var t) ? t : null) ?? Vec3.Zero;
            Inspector.Children.Add(Vector3Row("Uzaklık", "mm", off.X * 1000, off.Y * 1000, off.Z * 1000, (x, y, z) => Edit("Uzaklık değişti", () =>
                o.Parameters[WorldConstraints.PositionOffsetKey] = WorldConstraints.Text(new Vec3(x, y, z) / 1000))));
        }
    }
}
