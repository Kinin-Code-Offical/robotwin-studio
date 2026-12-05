using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotWin.Studio.Modeling;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [history] SolidWorks' FeatureManager for a part, in the inspector: its base and the features after it (cuts, joins,
    /// intersections, holes), each with a box to suppress it, up / down, edit (the tool's own parameters and place, a
    /// hole's size, kind and depth), give the tool back as an object, and delete. The part is rebuilt from them each
    /// time (CoreSim Modeling/ModelFeatures.cs).
    /// </summary>
    public partial class ModelPage
    {
        /// <summary>The feature open for editing: its part and its place in the list.</summary>
        private (string Id, int Index)? _openFeature;

        private void FeatureHistorySection(ModelObject o)
        {
            var list = o.Features;
            if (list == null || list.Count == 0) return;
            Section("Özellik geçmişi", $"{list.Count} özellik");
            // [props-tabs] the base as the history's first row, as a CAD timeline starts from it; what it means on hover
            var baseRow = new TextBlock
            {
                Text = "◆ " + Shell.Lang.T(o.Primitive != null ? PrimitiveSchema.Name(o.Primitive.Kind) : "Düzenlenebilir ağ"), Margin = new Thickness(4, 0, 0, 4), FontSize = 12,
                ToolTip = Shell.Lang.T("Taban")
            };
            baseRow.SetResourceReference(TextBlock.ForegroundProperty, "B.TextSecondary");
            Props.Children.Add(baseRow);
            var notes = o.FeatureNotes;   // [d10-7] why a feature did nothing or failed
            for (int i = 0; i < list.Count; i++)
            {
                int index = i;
                var f = list[i];
                string? note = i < notes.Count ? notes[i] : null;
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
                var on = new CheckBox { IsChecked = !f.Suppressed, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), ToolTip = Shell.Lang.T("Etkin") };
                on.Click += (_, _) => _ed.Do(f.Suppressed ? "Özellik etkinleştirildi" : "Özellik bastırıldı", () => f.Suppressed = on.IsChecked != true);
                DockPanel.SetDock(on, Dock.Left);
                row.Children.Add(on);
                bool open = _openFeature == (o.Id, index);
                // [props-tabs] the row's actions behind one ⋯ (four text buttons stood on every row); a click on its name opens it
                var more = new Button { Width = 24, Height = 22, Cursor = System.Windows.Input.Cursors.Arrow, ToolTip = Shell.Lang.T("Özellik menüsü"), Content = new Theme.Icon { Data = (Geometry)FindResource("I.More"), Size = 12 } };
                more.SetResourceReference(StyleProperty, "Btn.Icon");
                DockPanel.SetDock(more, Dock.Right);
                more.Click += (_, _) =>
                {
                    var menu = new ContextMenu { PlacementTarget = more };
                    MenuItem Item(string text, Action click, bool enabled = true)
                    {
                        var mi = new MenuItem { Header = Shell.Lang.T(text), IsEnabled = enabled };
                        mi.Click += (_, _) => click();
                        menu.Items.Add(mi);
                        return mi;
                    }

                    Item(open ? "Kapat" : "Düzenle", () =>
                    {
                        _openFeature = open ? null : (o.Id, index);
                        BuildProperties();
                    });
                    Item("Yukarı al", () => _ed.Do("Özellik yukarı alındı", () => ModelFeatures.Move(o, index, -1)), index > 0);
                    Item("Aşağı al", () => _ed.Do("Özellik aşağı alındı", () => ModelFeatures.Move(o, index, 1)), index < list.Count - 1);
                    menu.Items.Add(new Separator());
                    if (f.Kind is not (FeatureKind.Hole or FeatureKind.Rib or FeatureKind.Bevel))
                        Item("Aracı ayır", () => _ed.Do("Araç geri alındı", () =>
                        {
                            var t = ModelFeatures.Extract(_ed.Doc, o, index);
                            _openFeature = null;
                            if (t != null) _ed.Select(t.Id);
                        }, ModelChange.All));
                    Item("Sil", () => _ed.Do("Özellik silindi", () =>
                    {
                        ModelFeatures.Remove(o, index);
                        _openFeature = null;
                    }, ModelChange.All));
                    menu.IsOpen = true;
                };
                row.Children.Add(more);
                var name = new TextBlock { Text = (index + 1) + ". " + Shell.Lang.T(f.Name), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = Shell.Lang.T(f.Name) };
                name.MouseLeftButtonUp += (_, _) =>
                {
                    _openFeature = open ? null : (o.Id, index);
                    BuildProperties();
                };
                if (open) name.FontWeight = FontWeights.SemiBold;
                if (f.Suppressed)
                {
                    name.SetResourceReference(TextBlock.ForegroundProperty, "B.TextMuted");
                    name.TextDecorations = TextDecorations.Strikethrough;
                }
                else if (o.RollbackAt is int rolled && index >= rolled)
                {
                    name.SetResourceReference(TextBlock.ForegroundProperty, "B.TextMuted");   // [ui-cad-gecmis] after the rollback bar: waiting
                    name.ToolTip = Shell.Lang.T("Geri sarma çubuğundan sonra");
                }
                else if (note != null)
                {
                    // [d10-7] K33: a feature that failed or did nothing is marked, its reason on hover and under it
                    name.Text = "⚠ " + name.Text;
                    name.SetResourceReference(TextBlock.ForegroundProperty, "B.Warning");
                    name.ToolTip = Shell.Lang.T(note);
                }

                row.Children.Add(name);
                Props.Children.Add(row);
                if (note != null && !f.Suppressed)
                {
                    var why = new TextBlock { Text = Shell.Lang.T(note), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(26, 0, 0, 4), Style = (Style)FindResource("Text.Caption") };
                    why.SetResourceReference(TextBlock.ForegroundProperty, "B.Warning");
                    Props.Children.Add(why);
                }

                if (open) FeatureEditor(f);
            }

            var bake = SmallButton("Geçmişi ağa uygula", _ed.ConvertToMesh, "Taban ve özellikler tek bir düzenlenebilir ağ olur; parametreler kaybolur");
            bake.Margin = new Thickness(0, 6, 0, 0);
            bake.HorizontalAlignment = HorizontalAlignment.Left;
            Props.Children.Add(bake);
        }

        /// <summary>Scrolls the properties to a section by its title (for the snapshots).</summary>
        private void ScrollPropsTo(string title)
        {
            if (_ed.Mode != EditorMode.Edit) ShowPropsTab(Environment.GetEnvironmentVariable("ROBOTWIN_PROPS_TAB") is { Length: > 0 } shown ? shown : TabOf(title));   // [props-tabs] the section's category first (a picture may ask for another)
            if (Props.Parent is not ScrollViewer scroll) return;
            Props.UpdateLayout();
            string text = Shell.Lang.T(title);
            TextBlock? Find(DependencyObject at)
            {
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
                {
                    var child = VisualTreeHelper.GetChild(at, i);
                    if (child is TextBlock tb && tb.Text == text) return tb;
                    if (Find(child) is { } found) return found;
                }

                return null;
            }

            if (Find(Props) is { } head) scroll.ScrollToVerticalOffset(Math.Max(0, head.TransformToAncestor(Props).Transform(new Point(0, 0)).Y - 10));
        }

        private void FeatureEditor(ModelFeature f)
        {
            var host = new StackPanel { Margin = new Thickness(22, 2, 0, 8) };
            Props.Children.Add(host);
            if (f.Primitive is { } spec)
            {
                foreach (var p in PrimitiveSchema.For(spec))
                {
                    var ps = p;
                    double step = ps.Integer ? 1 : ps.Unit == "°" ? 5 : 0.5;
                    Num(host, ps.Label, spec.Get(ps.Key), ps.Unit, v => spec.Set(ps.Key, ps.Clamp(v)), ps.Label, true, step, 3, ps.Min, ps.Max, ps.Integer);
                }
            }

            if (f.Drill is { } drill)
            {
                host.Children.Add(new TextBlock { Text = Shell.Lang.T("Ölçü"), Margin = new Thickness(0, 2, 0, 2) });   // [d10-7] K33: the boxes say what they are
                var size = new ComboBox { Margin = new Thickness(0, 0, 0, 4), ToolTip = null };
                foreach (var s in HoleWizard.Sizes) size.Items.Add(s.Name);
                size.SelectedItem = drill.Size;
                size.SelectionChanged += (_, _) =>
                {
                    if (size.SelectedItem is string pick && pick != drill.Size) _ed.Do("Delik ölçüsü değişti", () =>
                    {
                        drill.Size = pick;
                        f.Name = "Delik: " + HoleWizard.Describe(drill);
                    });
                };
                host.Children.Add(size);
                host.Children.Add(new TextBlock { Text = Shell.Lang.T("Tür"), Margin = new Thickness(0, 2, 0, 2) });
                var kind = new ComboBox { Margin = new Thickness(0, 0, 0, 4), ToolTip = null };
                foreach (var (type, label) in HoleTypes) kind.Items.Add(new ComboBoxItem { Content = Shell.Lang.T(label), Tag = type });
                kind.SelectedItem = kind.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (HoleType)i.Tag == drill.Type);
                kind.SelectionChanged += (_, _) =>
                {
                    if (kind.SelectedItem is ComboBoxItem { Tag: HoleType pick } && pick != drill.Type) _ed.Do("Delik türü değişti", () =>
                    {
                        drill.Type = pick;
                        f.Name = "Delik: " + HoleWizard.Describe(drill);
                    });
                };
                host.Children.Add(kind);
                Num(host, "Derinlik", drill.Depth, "mm", v =>
                {
                    drill.Depth = Math.Max(0, v);
                    f.Name = "Delik: " + HoleWizard.Describe(drill);
                }, "Delik derinliği", true, 0.5, 2, 0, 1e5);
            }

            if (f.Kind == FeatureKind.Bevel)
            {
                // [d10-6] a chamfer's or a fillet's size and segments (1: a chamfer)
                int edges = (f.Edges?.Length ?? 0) / 6;
                Num(host, "Genişlik", f.Width, "mm", v =>
                {
                    f.Width = Math.Max(0.01, v);
                    f.Name = ModelFeatures.BevelName(f.Width, f.Segments, edges);
                }, "Kenar değişti", true, 0.1, 3, 0.01, 1e4);
                Num(host, "Bölüm sayısı", f.Segments, "", v =>
                {
                    f.Segments = Math.Max(1, Math.Min(64, (int)Math.Round(v)));
                    f.Name = ModelFeatures.BevelName(f.Width, f.Segments, edges);
                }, "Kenar değişti", true, 1, 0, 1, 64);
                return;
            }

            if (f.Rib is { Length: 9 } r)
            {
                // [rib] its line's two ends and its thickness, in the part's frame
                string[] names = { "Başlangıç X", "Başlangıç Y", "Başlangıç Z", "Bitiş X", "Bitiş Y", "Bitiş Z" };
                for (int i = 0; i < 6; i++)
                {
                    int k = i;
                    Num(host, names[i], r[k], "mm", v => r[k] = v, "Kaburga değişti", true, 0.5, 3);
                }

                Num(host, "Kalınlık", f.Thickness, "mm", v => f.Thickness = Math.Max(0.01, v), "Kaburga kalınlığı", true, 0.5, 2, 0.01, 1e4);
                return;
            }

            // its place in the part's frame
            var m = f.Matrix ??= new[] { 1.0, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0 };
            Num(host, "Konum X", m[9], "mm", v => m[9] = v, "Özellik taşındı", true, 0.5, 3);
            Num(host, "Konum Y", m[10], "mm", v => m[10] = v, "Özellik taşındı", true, 0.5, 3);
            Num(host, "Konum Z", m[11], "mm", v => m[11] = v, "Özellik taşındı", true, 0.5, 3);
        }
    }
}
