using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [montaj-ortami] The mate panel: the two picks, the relations that fit them (the likely one first and chosen), its
    /// distance or angle to type, Ters çevir for the other alignment, Ekle and Vazgeç; Enter adds, Esc closes. Before, a
    /// menu at the pointer offered the relations with their values fixed where the parts stood.
    /// </summary>
    public partial class WorldPage
    {
        private Border? _matePanel;

        private void CloseMatePanel()
        {
            if (_matePanel != null) Scene.Children.Remove(_matePanel);
            _matePanel = null;
        }

        private void ShowMatePanel(WorldDocument world, MateFeature a, MateFeature b)
        {
            CloseMatePanel();
            var (pa, da) = Where(world, a);
            var (pb, db) = Where(world, b);
            double distance = (pb - pa).Dot(da), angle = Math.Acos(Math.Max(-1, Math.Min(1, da.Dot(db)))) * 180 / Math.PI;
            var likely = WorldMates.Likely(a.Kind, da, b.Kind, db);
            if (likely is { } lk && !WorldMates.Fits(lk, a.Kind, b.Kind)) likely = null;
            var kinds = new List<(MateKind Kind, string Name)>
            {
                (MateKind.Mate, "Yüz yüze"), (MateKind.Flush, "Aynı hiza"), (MateKind.Concentric, "Eş eksenli"), (MateKind.Parallel, "Paralel"),
                (MateKind.Perpendicular, "Dik"), (MateKind.Gear, "Dişli"), (MateKind.Distance, "Mesafe"), (MateKind.Angle, "Açı"),
                (MateKind.LimitDistance, "Sınırlı mesafe"), (MateKind.LimitAngle, "Sınırlı açı"), (MateKind.Symmetric, "Simetrik…"), (MateKind.Width, "Genişlik…"),
            }.Where(k => WorldMates.Fits(k.Kind, a.Kind, b.Kind)).OrderBy(k => k.Kind == likely ? 0 : 1).ToList();
            if (kinds.Count == 0)
            {
                W.Status = "Bu ikisi arasında kurulabilecek ilişki yok";
                return;
            }

            var chosen = kinds[0].Kind;
            var root = new StackPanel { Width = 300 };
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var close = new Button { Width = 22, Height = 22, ToolTip = Lang.T("Vazgeç"), Content = new Theme.Icon { Data = (Geometry)FindResource("I.Close"), Size = 11 } };
            close.SetResourceReference(StyleProperty, "Btn.Icon");
            close.Click += (_, _) => CloseMatePanel();
            DockPanel.SetDock(close, Dock.Right);
            head.Children.Add(close);
            head.Children.Add(new TextBlock { Text = Lang.T("Bağ"), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            root.Children.Add(head);

            // the two picks
            foreach (var (n, f) in new[] { ("1", a), ("2", b) })
            {
                var pick = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
                var badge = new TextBlock { Text = n, Width = 16, FontWeight = FontWeights.SemiBold };
                badge.SetResourceReference(TextBlock.ForegroundProperty, "B.TextMuted");
                pick.Children.Add(badge);
                var what = new TextBlock { Text = Lang.Name(world.Find(f.Object)?.Name ?? f.Object) + " · " + Lang.T(FeatureName(f)), TextTrimming = TextTrimming.CharacterEllipsis };
                what.SetResourceReference(TextBlock.ForegroundProperty, "B.TextSecondary");
                pick.Children.Add(what);
                root.Children.Add(pick);
            }

            // the relations, the likely one first and chosen
            var types = new WrapPanel { Margin = new Thickness(0, 8, 0, 4) };
            var valueRow = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
            var valueBox = new TextBox { Width = 90, HorizontalContentAlignment = HorizontalAlignment.Right };
            var unit = new TextBlock { Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            unit.SetResourceReference(TextBlock.ForegroundProperty, "B.TextMuted");
            var valueLabel = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Width = 90 };
            valueRow.Children.Add(valueLabel);
            valueRow.Children.Add(valueBox);
            valueRow.Children.Add(unit);
            var flip = new CheckBox { Content = Lang.T("Ters çevir"), Margin = new Thickness(0, 6, 0, 0) };
            flip.SetResourceReference(StyleProperty, "Switch");
            void Shape()
            {
                bool length = chosen is MateKind.Distance or MateKind.LimitDistance, turn = chosen is MateKind.Angle or MateKind.LimitAngle;
                valueRow.Visibility = length || turn ? Visibility.Visible : Visibility.Collapsed;
                valueLabel.Text = Lang.T(length ? "Mesafe" : "Açı");
                unit.Text = length ? "mm" : "°";
                valueBox.Text = (length ? distance * 1000 : angle).ToString("0.##", CultureInfo.CurrentCulture);
                flip.Visibility = chosen is MateKind.Mate or MateKind.Flush or MateKind.Concentric or MateKind.Parallel or MateKind.Distance or MateKind.Angle ? Visibility.Visible : Visibility.Collapsed;
            }

            foreach (var (kind, name) in kinds)
            {
                var chip = new RadioButton { Content = Lang.T(name), GroupName = "mate-kind", IsChecked = kind == chosen, Margin = new Thickness(0, 0, 4, 4) };
                chip.SetResourceReference(StyleProperty, "Chip");
                if (kind == likely) chip.ToolTip = Lang.T("önerilen");
                var k = kind;
                chip.Checked += (_, _) =>
                {
                    chosen = k;
                    Shape();
                };
                types.Children.Add(chip);
            }

            root.Children.Add(types);
            root.Children.Add(valueRow);
            root.Children.Add(flip);
            Shape();

            void Add()
            {
                CloseMatePanel();
                if (chosen is MateKind.Symmetric or MateKind.Width)
                {
                    _matePending = (chosen, new List<MateFeature> { a, b });
                    W.Status = chosen == MateKind.Symmetric ? "Simetrik: simetri düzlemi" : "Genişlik: oluğun öbür yüzü";
                    return;
                }

                double typed = double.TryParse(valueBox.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var v) ? v : chosen is MateKind.Distance or MateKind.LimitDistance ? distance * 1000 : angle;
                var second = b.Clone();
                if (flip.IsChecked == true && flip.Visibility == Visibility.Visible)
                {
                    second.DX = -second.DX;   // the other alignment: the second pick's direction turned round
                    second.DY = -second.DY;
                    second.DZ = -second.DZ;
                }

                switch (chosen)
                {
                    case MateKind.Distance:
                        AddMate(world, chosen, a, second, Math.Round(typed / 1000, 6));
                        break;
                    case MateKind.Angle:
                        AddMate(world, chosen, a, second, Math.Round(typed, 2));
                        break;
                    case MateKind.LimitDistance:
                        AddMate(world, chosen, a, second, Math.Round(typed / 1000 - 0.01, 6), Math.Round(typed / 1000 + 0.01, 6));
                        break;
                    case MateKind.LimitAngle:
                        AddMate(world, chosen, a, second, Math.Round(Math.Max(0, typed - 15), 2), Math.Round(Math.Min(180, typed + 15), 2));
                        break;
                    case MateKind.Gear:
                        AddMate(world, chosen, a, second, 20, 20);   // the teeth are set in the inspector
                        break;
                    default:
                        AddMate(world, chosen, a, second, 0);
                        break;
                }
            }

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            var cancel = new Button { Content = Lang.T("Vazgeç"), Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 6, 0) };
            cancel.SetResourceReference(StyleProperty, "Btn.Ghost");
            cancel.Click += (_, _) => CloseMatePanel();
            var ok = new Button { Content = Lang.T("Ekle"), Padding = new Thickness(14, 3, 14, 3), IsDefault = true };
            ok.SetResourceReference(StyleProperty, "Btn.Primary");
            ok.Click += (_, _) => Add();
            buttons.Children.Add(cancel);
            buttons.Children.Add(ok);
            root.Children.Add(buttons);
            _matePanel = new Border
            {
                Child = root, Padding = new Thickness(12, 10, 12, 12), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(60, 56, 0, 0), Tag = (Action)Add,
            };
            _matePanel.SetResourceReference(Border.BackgroundProperty, "B.Overlay");
            _matePanel.SetResourceReference(Border.BorderBrushProperty, "B.BorderStrong");
            _matePanel.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    CloseMatePanel();
                    e.Handled = true;
                }
                else if (e.Key == Key.Enter)
                {
                    Add();
                    e.Handled = true;
                }
            };
            Panel.SetZIndex(_matePanel, 960);
            Scene.Children.Add(_matePanel);
            Dispatcher.BeginInvoke(new Action(() => (types.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true))?.Focus()), System.Windows.Threading.DispatcherPriority.Input);
        }

        /// <summary>
        /// [montaj-ortami] --fault mate-panel: the hub's side and the shaft's side picked; the panel's relations (the likely
        /// one first), then Ekle: the shaft on the hub's axis. And a dragged block on a flush mate keeps its height.
        /// </summary>
        private string MatePanelSnapshot()
        {
            var w = new WorldDocument { Title = "Bağ paneli", IsAssembly = true };
            var hub = w.AddBody("cylinder", 0.03, 0.03, 0.03, new WorldPose { X = -0.08, Z = 0.02 });
            hub.Name = "Göbek";
            hub.IsStatic = true;
            var shaft = w.AddBody("cylinder", 0.008, 0.008, 0.12, new WorldPose { X = -0.05, Y = -0.05, Z = 0.09, Roll = 30, Yaw = 20 });
            shaft.Name = "Mil";
            var table = w.AddBody("box", 0.3, 0.2, 0.02, new WorldPose { X = 0.1 });
            table.Name = "Masa";
            table.IsStatic = true;
            var block = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = 0.12, Z = 0.12 });
            block.Name = "Blok";
            _main.NewWorld(w);
            OnShown();
            var world = World!;
            var lines = new List<string>();
            var a = Feature(world.Find(hub.Id)!, hub.Pose.ToWorld(new Vec3(0, -0.015, 0.015)), new Vec3(0, -1, 0));
            var b = Feature(world.Find(shaft.Id)!, shaft.Pose.ToWorld(new Vec3(0.004, 0, 0.06)), new Vec3(1, 0, 0));
            ShowMatePanel(world, a, b);
            var chips = Descendants(_matePanel!).OfType<RadioButton>().Select(r => r.Content as string).ToList();
            lines.Add("relations: " + string.Join(", ", chips));
            (_matePanel!.Tag as Action)?.Invoke();
            lines.Add($"mates {world.Mates?.Count ?? 0}, panel {(_matePanel == null ? "closed" : "open")}");
            // a block flush on the table's top keeps its height when dragged
            var top = Feature(world.Find(table.Id)!, table.Pose.ToWorld(new Vec3(0, 0, 0.01)), new Vec3(0, 0, 1));
            var under = Feature(world.Find(block.Id)!, block.Pose.ToWorld(new Vec3(0, 0, -0.025)), new Vec3(0, 0, -1));
            AddMate(world, MateKind.Mate, top, under, 0);
            double z = block.Pose.Z;
            bool handled = MateDrag(block.Id, new Vec3(block.Pose.X + 0.03, block.Pose.Y, block.Pose.Z + 0.05));
            lines.Add(string.Format(CultureInfo.InvariantCulture, "drag handled {0}: z {1:0.0000} -> {2:0.0000}, x {3:0.0000}", handled, z, block.Pose.Z, block.Pose.X));
            return string.Join("\n", lines);
        }

        /// <summary>
        /// [montaj-ortami] A part with mates dragged: it moves only along what its mates leave free (towards where the
        /// pointer would put it), the parts mated to it following. False when it has no mates (the drag goes on as before).
        /// </summary>
        private bool MateDrag(string id, Vec3 target)
        {
            var world = World;
            if (world?.Mates is not { Count: > 0 } mates || !mates.Any(m => m.A.Object == id || m.B.Object == id || m.C?.Object == id || m.D?.Object == id)) return false;
            MateSolver.Drag(world, id, target);
            return true;
        }
    }
}
