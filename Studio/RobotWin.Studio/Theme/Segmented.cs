using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace RobotWin.Studio.Theme
{
    /// <summary>
    /// [ui-segment] A few short choices side by side in one frame, the chosen one filled (a segmented control), where a
    /// drop-down hid two or three options behind a click: every choice is seen at once. Flat, the tool toggles' look.
    /// </summary>
    public sealed class Segmented : Border
    {
        private readonly List<ToggleButton> _buttons = new List<ToggleButton>();

        public Segmented(IEnumerable<(string Value, string Label)> options, string selected)
            : this(options.Select(o => (o.Value, o.Label, (string?)null)), selected)
        {
        }

        /// <summary>Choices as icons (a resource key each): the word is the tooltip and the name read out.</summary>
        public Segmented(IEnumerable<(string Value, string Label, string? Icon)> options, string selected)
        {
            Value = selected;
            SetResourceReference(BorderBrushProperty, "B.Border");
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(6);
            Padding = new Thickness(2);
            HorizontalAlignment = HorizontalAlignment.Stretch;
            var row = new UniformGrid { Rows = 1 };
            Child = row;
            foreach (var (value, label, icon) in options)
            {
                var b = new ToggleButton { IsChecked = string.Equals(value, selected, StringComparison.OrdinalIgnoreCase), Tag = value, Height = 24 };
                b.SetResourceReference(StyleProperty, "Toggle.Tool");
                if (icon != null && Application.Current?.TryFindResource(icon) is System.Windows.Media.Geometry data)
                {
                    b.Content = new Icon { Data = data, Size = 15 };
                    b.Width = 28;
                    b.ToolTip = label;
                    row.HorizontalAlignment = HorizontalAlignment.Left;
                }
                else
                {
                    b.Content = label;
                    b.Padding = new Thickness(8, 0, 8, 0);
                    b.Width = double.NaN;   // the tool style's square, widened to its word
                }

                AutomationProperties.SetName(b, Shell.Lang.T(label));
                b.Click += (_, _) => Choose(value);
                _buttons.Add(b);
                row.Children.Add(b);
            }
        }

        /// <summary>The value of the chosen option.</summary>
        public string Value { get; private set; }

        /// <summary>Raised when another option is chosen (its value).</summary>
        public event Action<string>? Changed;

        /// <summary>Chooses an option as a click would (raises <see cref="Changed"/> when it is another).</summary>
        public void Select(string value) => Choose(value);

        private void Choose(string value)
        {
            foreach (var b in _buttons) b.IsChecked = string.Equals((string)b.Tag, value, StringComparison.OrdinalIgnoreCase);
            if (string.Equals(Value, value, StringComparison.OrdinalIgnoreCase)) return;
            Value = value;
            Changed?.Invoke(value);
        }

        /// <summary>
        /// Whether a list of choices reads better as segments: two or three whose words fit whole in <paramref name="room"/>.
        /// [secim-kirpik] "Reflektör" and "Karşılıklı" were cut in the middle of a word; such ones stay a list.
        /// </summary>
        public static bool Suits(IReadOnlyList<string> labels, double room)
        {
            if (labels.Count is not (2 or 3) || labels.Any(l => l.Length > 12)) return false;
            var row = new Segmented(labels.Select(l => (l, l)), labels[0]);
            row.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return row.DesiredSize.Width <= room;
        }
    }
}
