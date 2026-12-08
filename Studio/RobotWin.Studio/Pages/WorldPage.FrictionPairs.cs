using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;
using SM = RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [surtunme-ayrinti] A world's own friction between two materials (WorldDocument.FrictionPairs, the physics' Stribeck
    /// curve): with nothing picked, the inspector lists the pairs, each with its two materials, static and kinetic
    /// friction, the Stribeck speed and exponent and a viscous term; a pair is added and removed there.
    /// </summary>
    public partial class WorldPage
    {
        private void FrictionPairsSection(WorldDocument world)
        {
            var pairs = world.FrictionPairs;
            if (pairs is { Count: > 0 })
            {
                Inspector.Children.Add(Caption("Sürtünme çiftleri"));
                foreach (var pair in pairs.ToList()) FrictionPairRows(world, pair);
            }

            var add = new Button { Content = Lang.T("Sürtünme çifti ekle"), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 8, 0, 0) };
            add.SetResourceReference(StyleProperty, "Btn.Ghost");
            add.Click += (_, _) => Edit("Sürtünme çifti eklendi", () =>
            {
                world.FrictionPairs ??= new List<FrictionPair>();
                world.FrictionPairs.Add(new FrictionPair { A = "ÇELİK", B = "AHŞAP", StaticFriction = 0.5, KineticFriction = 0.4 });
            });
            Inspector.Children.Add(add);
        }

        private void FrictionPairRows(WorldDocument world, FrictionPair pair)
        {
            ComboBox Material(string current, Action<string> set)
            {
                var box = new ComboBox { MinWidth = 110 };
                string shown = SM.For(current).Name;
                foreach (var m in SM.Names)
                    box.Items.Add(new ComboBoxItem { Content = Lang.T(SM.For(m).Name), Tag = m, IsSelected = SM.For(m).Name == shown });
                box.SelectionChanged += (_, _) =>
                {
                    if (box.SelectedItem is ComboBoxItem { Tag: string m } && SM.For(m).Name != SM.For(current).Name) Edit("Sürtünme çifti değişti", () => set(m));
                };
                return box;
            }

            var head = new DockPanel { Margin = new Thickness(0, 6, 0, 4) };
            var remove = new Button { Width = 24, Height = 24, ToolTip = Lang.T("Çifti sil"), Content = new Theme.Icon { Data = (Geometry)FindResource("I.Delete"), Size = 12 } };
            remove.SetResourceReference(StyleProperty, "Btn.Icon");
            remove.Click += (_, _) => Edit("Sürtünme çifti silindi", () =>
            {
                world.FrictionPairs!.Remove(pair);
                if (world.FrictionPairs.Count == 0) world.FrictionPairs = null;
            });
            DockPanel.SetDock(remove, Dock.Right);
            head.Children.Add(remove);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Material(pair.A, m => pair.A = m));
            var dash = new TextBlock { Text = "–", Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            dash.SetResourceReference(TextBlock.ForegroundProperty, "B.TextMuted");
            row.Children.Add(dash);
            row.Children.Add(Material(pair.B, m => pair.B = m));
            head.Children.Add(row);
            Inspector.Children.Add(head);
            // [dr-sifir-surtunme] an unset value shows the material table's; typing one (0 too) sets it
            var table = RobotTwin.CoreSim.Sandbox.WorldPhysics.TablePair(pair.A, pair.B);
            Inspector.Children.Add(NumberField("Statik μs", pair.StaticFriction ?? table.StaticFriction, v => Edit("Sürtünme değişti", () => pair.StaticFriction = v), 0, 5, "0.###"));
            Inspector.Children.Add(NumberField("Kinetik μk", pair.KineticFriction ?? table.KineticFriction, v => Edit("Sürtünme değişti", () => pair.KineticFriction = v), 0, 5, "0.###"));
            Inspector.Children.Add(NumberField("Stribeck hızı (m/s)", pair.StribeckSpeed, v => Edit("Sürtünme değişti", () => pair.StribeckSpeed = v), 0, 10, "0.####"));
            Inspector.Children.Add(NumberField("Stribeck üssü", pair.StribeckExponent, v => Edit("Sürtünme değişti", () => pair.StribeckExponent = v), 0, 10, "0.##"));
            Inspector.Children.Add(NumberField("Viskoz (s/m)", pair.Viscous, v => Edit("Sürtünme değişti", () => pair.Viscous = v), 0, 100, "0.####"));
        }

        /// <summary>
        /// [em-alan] --fault magnetic-field: two N42 discs side by side, the world run a moment with the field shown; how many
        /// lines and whether the strength map is drawn.
        /// </summary>
        private async void MagneticFieldSnapshot()
        {
            var w = new WorldDocument { Title = Lang.T("Manyetik alan") };
            foreach (var (x, name) in new[] { (-0.03, "N42 a"), (0.03, "N42 b") })
            {
                var disc = w.AddBody("cylinder", 0.02, 0.02, 0.01, new WorldPose { X = x, Z = 0.06 }, "PLA");
                disc.Name = name;
                disc.IsStatic = true;
                disc.Parameters[WorldPhysics.MagnetKey] = "N42";
            }

            _main.NewWorld(w);
            OnShown();
            Scene.FrameAll();
            Scene.ShowMagneticField = true;
            ToggleRun();
            await System.Threading.Tasks.Task.Delay(1500);
            if (_session.Physics is { } physics) Scene.RefreshMagneticField(physics);
            string report = $"lines {Scene.FieldLinesShown}, map {Scene.FieldMapShown}";
            if (App.SnapshotPath != null) System.IO.File.WriteAllText(System.IO.Path.ChangeExtension(App.SnapshotPath, ".txt"), report);
        }

        /// <summary>[surtunme-ayrinti] --fault friction-pairs: a pair added from the inspector's button and its μk set.</summary>
        internal string FrictionPairsSnapshot()
        {
            var world = World!;
            Scene.Select(null);
            BuildInspector();
            var add = Descendants(InspectorPane).OfType<Button>().FirstOrDefault(b => b.Content as string == Lang.T("Sürtünme çifti ekle"));
            add?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            var p = world.FrictionPairs?.FirstOrDefault();
            if (p != null) Edit("Sürtünme değişti", () => p.KineticFriction = 0.33);
            BuildInspector();
            return $"pairs {world.FrictionPairs?.Count ?? 0}: {p?.A}–{p?.B} μs {p?.StaticFriction} μk {p?.KineticFriction}";
        }
    }
}
