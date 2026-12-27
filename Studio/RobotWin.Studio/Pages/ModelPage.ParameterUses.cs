using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RobotTwin.CoreSim.Modeling;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [parametre-agaci] What a parameter's value reaches, under its row: the parameters worked out from it, theirs in turn, and at the ends the
    /// parts' measures; a measure picks its part.
    /// </summary>
    public partial class ModelPage
    {
        /// <summary>The parameters whose trees stand open; the panel is built again after every change.</summary>
        private readonly HashSet<string> _openUses = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>The number of the formulas a parameter is in; opens the tree under its row. Null for one that is in none and has no comment.</summary>
        private Button? UsesButton(ModelDocument doc, ModelParameter param, Panel tree)
        {
            int uses = ModelParameters.UsesOf(doc, param.Name).Count();
            if (uses == 0 && param.Comment.Length == 0 && !_openUses.Contains(param.Name)) return null;
            var chevron = new Theme.Icon { Size = 12 };
            var count = new TextBlock { Text = uses.ToString(CultureInfo.CurrentCulture), Style = (Style)FindResource("Text.Caption"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 2, 0) };
            var both = new StackPanel { Orientation = Orientation.Horizontal };
            both.Children.Add(count);
            both.Children.Add(chevron);
            var button = new Button { Style = (Style)FindResource("Btn.Icon"), MinWidth = 30, Height = 22, Padding = new Thickness(4, 0, 2, 0), Margin = new Thickness(4, 0, 0, 0), ToolTip = "Nerede kullanılıyor", Content = both };
            void Show()
            {
                bool open = _openUses.Contains(param.Name);
                chevron.Data = Icon(open ? "I.ChevronUp" : "I.ChevronDown");
                tree.Children.Clear();
                if (!open) return;
                tree.Children.Add(CommentRow(param));
                Branch(doc, param.Name, tree, 0, new HashSet<string>(StringComparer.Ordinal));
                if (tree.Children[tree.Children.Count - 1] is FrameworkElement last) last.Margin = new Thickness(last.Margin.Left, last.Margin.Top, 0, 10);
                Lang.Translate(tree);
            }

            button.Click += (_, _) =>
            {
                if (!_openUses.Remove(param.Name)) _openUses.Add(param.Name);
                Show();
            };
            Show();
            return button;
        }

        private FrameworkElement CommentRow(ModelParameter param)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            var label = new TextBlock { Text = "Açıklama", Style = (Style)FindResource("Text.Caption"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            var box = new TextBox { Text = param.Comment, FontSize = TypeScale.Caption, Padding = new Thickness(4, 2, 4, 2) };
            void Commit()
            {
                string text = box.Text.Trim();
                if (text != param.Comment) _ed.Do("Parametre açıklaması", () => param.Comment = text);
            }

            box.LostKeyboardFocus += (_, _) => Commit();
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) Commit();
            };
            row.Children.Add(label);
            row.Children.Add(box);
            return row;
        }

        /// <summary>The uses of a parameter, each parameter's own beneath it; a name already open above (a loop) is not opened again.</summary>
        private void Branch(ModelDocument doc, string name, Panel host, int depth, HashSet<string> above)
        {
            if (!above.Add(name)) return;
            foreach (var use in ModelParameters.UsesOf(doc, name))
            {
                var part = use.Part;
                var line = new ActivatableText
                {
                    FontSize = TypeScale.Caption, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(4 + 14 * depth, 1, 0, 1), Padding = new Thickness(0, 1, 0, 1),
                    Activate = part == null ? null : () => _ed.Select(part.Id)
                };
                line.Text = part == null ? use.Key + " = " + use.Formula
                    : string.Join(" · ", new[] { part.Name, use.Feature == null ? null : Lang.T(use.Feature.Name), MeasureLabel(part, use.Feature, use.Key) }.Where(x => x != null)) + " = " + use.Formula;
                line.ToolTip = line.Text;
                line.SetResourceReference(TextBlock.ForegroundProperty, part == null ? "B.TextSecondary" : "B.Text");
                Lang.SetKeep(line, true);
                host.Children.Add(line);
                if (use.Parameter != null) Branch(doc, use.Key, host, depth + 1, above);
            }

            above.Remove(name);
        }

        /// <summary>A measure's name as its own field has it.</summary>
        private static string MeasureLabel(ModelObject part, ModelFeature? feature, string key)
        {
            var spec = feature == null ? part.Primitive : feature.Primitive;
            string? label = feature != null && MeasureNames.TryGetValue(key, out var named) ? named.Label
                : spec == null ? null
                : PrimitiveSchema.For(spec).FirstOrDefault(x => x.Key == key)?.Label
                    ?? (ModelParameters.Sketches(spec).SelectMany(s => s.Constrained?.Dimensions ?? Enumerable.Empty<SketchConstraint>()).FirstOrDefault(d => d.Id == key) is { } d ? DimensionLabel(d) : null);
            return Lang.T(label ?? key);
        }
    }
}
