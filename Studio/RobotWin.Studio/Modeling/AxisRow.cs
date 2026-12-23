using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Modeling
{
    /// <summary>
    /// [b55-tek-ad] A vector on one row, the same on every page: its name, then a field per axis with the axis's letter in front (dragged
    /// to scrub). The unit stands beside the name: three boxes on a panel's width have no room for it. A name too long for the row stands
    /// above it.
    /// </summary>
    public sealed class AxisRow : Grid
    {
        private const double LabelWidth = 82, Gap = 4;

        private readonly string _name;
        private readonly TextBlock _label = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly IReadOnlyList<NumberField> _fields;

        public AxisRow(string name, IReadOnlyList<NumberField> fields)
        {
            _name = name;
            _fields = fields;
            Margin = new Thickness(0, 0, 0, 4);
            foreach (var f in fields) f.ShowUnit = false;
            _label.Text = Label;
            _label.Foreground = (Brush)Application.Current.FindResource("B.TextSecondary");
            _label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            bool above = _label.DesiredSize.Width > LabelWidth;
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(above ? 0 : LabelWidth) });
            foreach (var _ in fields) ColumnDefinitions.Add(new ColumnDefinition());
            if (above)
            {
                RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                SetColumnSpan(_label, fields.Count + 1);
                _label.Margin = new Thickness(0, 2, 0, 3);
            }

            Children.Add(_label);
            for (int i = 0; i < fields.Count; i++)
            {
                var f = fields[i];
                f.Margin = new Thickness(i == 0 ? 0 : Gap, 0, 0, 0);
                f.ColumnDefinitions[0].Width = GridLength.Auto;
                f.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star);
                var letter = f.Children.OfType<TextBlock>().First();
                letter.Margin = new Thickness(0, 0, Gap, 0);
                var box = f.Children.OfType<TextBox>().First();
                box.Padding = new Thickness(3, 2, 3, 2);
                AutomationProperties.SetName(box, name + " " + letter.Text);
                SetColumn(f, i + 1);
                if (above) SetRow(f, 1);
                Children.Add(f);
            }

            EventHandler follow = (_, _) => _label.Text = Label;
            Loaded += (_, _) => LengthUnits.Changed += follow;
            Unloaded += (_, _) => LengthUnits.Changed -= follow;
        }

        /// <summary>The name with the unit the boxes are in (the chosen one for a length).</summary>
        private string Label => _fields[0].ShownUnit is { Length: > 0 } unit ? _name + " (" + unit + ")" : _name;
    }
}
