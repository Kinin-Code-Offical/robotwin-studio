using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [surface] Material, colour and surface finish of a world part: every material the physics knows with
    /// its numbers (density, stiffness, strength, heat), a colour picked from swatches or typed, and a finish
    /// that changes both the look (texture at real size, shine) and the thermal emissivity.
    /// </summary>
    public partial class WorldPage
    {
        private static readonly (string Name, string Hex)[] Swatches =
        {
            ("Beyaz", "#F2F2EE"), ("Açık gri", "#B8BCC4"), ("Koyu gri", "#4A4D55"), ("Siyah", "#1E1E22"),
            ("Kırmızı", "#E5484D"), ("Turuncu", "#F2A33B"), ("Sarı", "#F2C230"), ("Yeşil", "#3BA55C"),
            ("Mavi", "#3B82C4"), ("Lacivert", "#24407A"), ("Mor", "#7C5CC4"), ("Kraft", "#C9A56E")
        };

        /// <summary>
        /// A material's numbers as a table, a property a row (its name on the left, its value and unit on the right), in two
        /// groups: mechanical and thermal. They used to run on in one line.
        /// </summary>
        private UIElement MaterialTable(string name)
        {
            var m = StructuralMaterial.For(name);
            string F(double v, string f) => v.ToString(f, RobotWin.Studio.Shell.Lang.Culture);
            var host = new StackPanel { Margin = new Thickness(0, 2, 0, 8) };
            host.Children.Add(new TextBlock { Text = m.Name, Style = (Style)FindResource("Text.Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });

            void Group(string title) => host.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("Text.Overline"), Margin = new Thickness(0, 4, 0, 2) });

            void Row(string label, string value, string tab = "ss")
            {
                var row = new RobotWin.Studio.Shell.ActivatableDock { Activate = () => OpenMaterialEditor(name, tab), Margin = new Thickness(0, 0, 0, 2), Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand };   // [malzeme-editor] the editor at that property
                var v = new TextBlock { Text = value, Style = (Style)FindResource("Text.Mono"), HorizontalAlignment = HorizontalAlignment.Right };
                DockPanel.SetDock(v, Dock.Right);
                row.Children.Add(v);
                row.Children.Add(new TextBlock { Text = label, Style = (Style)FindResource("Text.Caption"), TextTrimming = TextTrimming.CharacterEllipsis });
                host.Children.Add(row);
            }

            Group("Mekanik");
            Row("Yoğunluk", $"{F(m.Density, "0")} kg/m³");
            Row("Elastisite modülü", $"{F(m.E / 1e9, "0.##")} GPa");
            Row("Poisson oranı", F(m.Nu, "0.###"));
            if (!(m.Crushes > 0)) Row("Akma dayanımı", $"{F(m.Yield / 1e6, "0.#")} MPa");
            Row("Çekme dayanımı", $"{F(m.Ultimate / 1e6, "0.#")} MPa");
            if (m.Crushes > 0) Row("Basma dayanımı", $"{F(m.Crushes / 1e6, "0")} MPa");   // [gevrek-olcut]
            Row("Kopma uzaması", $"%{F(m.Elongation * 100, "0.#")}");
            if (m.Elongation > 3 * m.Yield / m.E) Row("Pekleşme modülü", $"{F(m.Hardening / 1e6, "0")} MPa");   // a brittle one breaks before it hardens
            Row("Yorulma dayanımı", $"{F(m.FatigueStrength / 1e6, "0.#")} MPa", "sn");
            Group("Isıl");
            Row("Isı iletimi", $"{F(m.Conductivity, "0.###")} W/m·K", "t");
            Row("Özgül ısı", $"{F(m.SpecificHeat, "0")} J/kg·K", "t");
            Row("Isıl genleşme", $"{F(m.Alpha * 1e6, "0.#")} µm/m·K", "t");
            Row("Işınım (ε)", F(m.Emissivity, "0.##"), "t");
            if (!double.IsNaN(m.GlassTransition)) Row("Camsı geçiş", $"{F(m.GlassTransition, "0")} °C", "t");
            if (!double.IsNaN(m.MeltingPoint)) Row("Erime / bozunma", $"{F(m.MeltingPoint, "0")} °C", "t");
            return host;
        }

        /// <summary>[fasten] How a fixed joint is fastened: its strength, heat path and softening come with it.</summary>
        private void FasteningRow(WorldJoint j)
        {
            var combo = new ComboBox { Margin = new Thickness(14, 0, 0, 2) };
            foreach (var f in Fastening.All) combo.Items.Add(new ComboBoxItem { Content = f.Name, Tag = f.Id, IsSelected = string.Equals(f.Id, j.Fastening, StringComparison.OrdinalIgnoreCase) });
            if (combo.SelectedIndex < 0) combo.SelectedIndex = 0;
            combo.SelectionChanged += (_, _) =>
            {
                if (combo.SelectedItem is ComboBoxItem it && it.Tag is string id && id != j.Fastening) Edit("Bağlantı türü: " + it.Content, () => j.Fastening = id);
            };
            Inspector.Children.Add(combo);
            var spec = Fastening.For(j.Fastening);
            if (spec.Id == "vida-somun")
            {
                // [on-yuk] the tightening torque per screw (VDI 2230: the preload it gives); 0, as far as the screw or the parts allow
                var torque = NumberField("Sıkma torku (N·m)", j.TighteningTorque, v => Edit("Sıkma torku", () => j.TighteningTorque = v), 0, 100, "0.##");
                torque.ToolTip = "0: vidanın ya da parçanın izin verdiği en yüksek";
                Inspector.Children.Add(torque);
            }

            string soft = double.IsNaN(spec.SoftenC) ? string.Empty : $"{spec.SoftenC:0} °C'den sonra zayıflar, {spec.FailC:0} °C'de bırakır.";
            string after = soft.Length > 0 ? "\n" + RobotWin.Studio.Shell.Lang.T(soft) : string.Empty;
            if (spec.Id == "vida-somun")
            {
                // [on-yuk] the preload this torque gives and the most the screw or the softer part takes, as the physics clamps it
                // (WorldPhysics.KeepBoltLife); the fixed note said about 1 kN whatever the torque and the parts
                var mats = new[] { j.ObjectA, j.ObjectB }.Select(id => id == null ? null : World?.Find(id)).Where(x => x != null)
                    .Select(x => StructuralMaterial.For(x!.Material)).ToList();
                var softer = mats.OrderBy(m => Math.Max(m.Yield, m.Crushes)).FirstOrDefault();
                var bolt = softer != null ? new BoltedJoint { PartModulus = softer.E, PartYield = Math.Max(softer.Yield, softer.Crushes) } : new BoltedJoint();
                double limit = Math.Min(bolt.ScrewLimit, bolt.BearingLimit);
                double preload = j.TighteningTorque > 0 ? bolt.PreloadFor(j.TighteningTorque) : limit;
                Inspector.Children.Add(new TextBlock
                {
                    Text = RobotWin.Studio.Shell.Lang.T($"Ön yük {RobotTwin.CoreSim.Design.SiValue.Shown(preload, "N")} · en çok {RobotTwin.CoreSim.Design.SiValue.Shown(limit, "N")}") + after,
                    Style = (Style)FindResource("Text.Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 0, 0, 6),
                });
            }
            else if (spec.Sticks && World is { } world && WorldPhysics.GlueBetween(world, j, Scene.GeometryOf) is { } face)
            {
                // [yapisma] the face the two parts share and what it bears pulled straight off; prised by a lever it lets go of less
                Inspector.Children.Add(new TextBlock
                {
                    Text = RobotWin.Studio.Shell.Lang.T($"Yapışan yüz {(face.Area * 1e4).ToString("0.##", RobotWin.Studio.Shell.Lang.Culture)} cm² · düz çekişte en çok {RobotTwin.CoreSim.Design.SiValue.Shown(face.Straight, "N")}") + after,
                    Style = (Style)FindResource("Text.Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 0, 0, 6),
                });
            }
            else if (spec.Id.Length > 0) Inspector.Children.Add(new TextBlock { Text = RobotWin.Studio.Shell.Lang.T(spec.Note) + after, Style = (Style)FindResource("Text.Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 0, 0, 6) });
        }

        private void SurfaceSection(WorldObject o)
        {
            if (o.Kind != WorldObjectKind.Body && o.Kind != WorldObjectKind.Model) return;
            Inspector.Children.Add(Caption("Görünüş ve yüzey"));

            // Colour: swatches (flat), a hex box, back to the material's own colour.
            var current = o.Color ?? string.Empty;
            var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            foreach (var (name, hex) in Swatches)
            {
                var col = (Color)ColorConverter.ConvertFromString(hex);
                bool on = string.Equals(current, hex, StringComparison.OrdinalIgnoreCase);
                var sw = new Button
                {
                    Width = 22,
                    Height = 22,
                    Margin = new Thickness(0, 0, 4, 4),
                    ToolTip = name + " " + hex,
                    Padding = new Thickness(0),
                    BorderThickness = new Thickness(on ? 2 : 1),
                    BorderBrush = on ? (Brush)FindResource("B.Accent") : (Brush)FindResource("B.Border"),
                    Content = new Rectangle { Width = 16, Height = 16, Fill = new SolidColorBrush(col) }
                };
                sw.Click += (_, _) => Edit("Renk: " + name, () => o.Color = hex);
                row.Children.Add(sw);
            }

            var reset = new Button { Content = "Malzeme rengi", Height = 22, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 0, 4, 4), ToolTip = "Rengi sıfırla" };
            reset.Click += (_, _) => Edit("Renk: malzeme rengi", () => o.Color = null);
            row.Children.Add(reset);
            Inspector.Children.Add(row);
            var color = new TextBox { Text = current, Tag = "#RRGGBB" };
            color.LostFocus += (_, _) =>
            {
                string c = color.Text.Trim();
                if (c == current) return;
                if (c.Length > 0)
                {
                    try
                    {
                        ColorConverter.ConvertFromString(c);
                    }
                    catch (FormatException)
                    {
                        color.Text = current;
                        return;
                    }
                }

                Edit("Renk değişti", () => o.Color = c.Length == 0 ? null : c);
            };
            Inspector.Children.Add(Labeled("Renk kodu", color));

            // Finish: look and thermal emissivity together.
            var finishes = SurfaceFinish.All.Select(f => (f.Id, f.Name)).ToArray();
            Inspector.Children.Add(Choice(o, "surface", "Yüzey", finishes, string.Empty));
            var mat = StructuralMaterial.For(o.Material);
            var finish = SurfaceFinish.For(o.Parameters.TryGetValue("surface", out var s) ? s : null);
            double eps = SurfaceFinish.EmissivityOf(o, mat.Emissivity);
            // [no-explanations] the value only; what it is used for is in the docs
            Inspector.Children.Add(Note(RobotWin.Studio.Shell.Lang.T("Isıl ışınım") + $" ε = {eps.ToString("0.##", RobotWin.Studio.Shell.Lang.Culture)}"));
        }
    }
}
