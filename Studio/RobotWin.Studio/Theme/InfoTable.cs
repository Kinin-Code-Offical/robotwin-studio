using System.Windows;
using System.Windows.Controls;

namespace RobotWin.Studio.Theme
{
    /// <summary>
    /// Facts as a small table, a row each: the name on the left in the caption face, the value on the right in the mono face.
    /// A row whose value is null is left out. Facts strung on one line with dots ("12 nesne · 0 kart tasarımı · 18 kablo")
    /// read as a sentence and hid their zeros; every panel shows its facts this way instead.
    /// </summary>
    public static class InfoTable
    {
        public static StackPanel Build(params (string Label, string? Value)[] rows)
        {
            var host = new StackPanel { Margin = new Thickness(0, 2, 0, 8) };
            var caption = Application.Current?.TryFindResource("Text.Caption") as Style;
            var mono = Application.Current?.TryFindResource("Text.Mono") as Style;
            foreach (var (label, value) in rows)
            {
                if (value == null) continue;
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
                var v = new TextBlock { Text = value, Style = mono, HorizontalAlignment = HorizontalAlignment.Right, TextAlignment = TextAlignment.Right, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 0, 0, 0) };
                DockPanel.SetDock(v, Dock.Right);
                row.Children.Add(v);
                row.Children.Add(new TextBlock { Text = label, Style = caption, TextTrimming = TextTrimming.CharacterEllipsis });
                host.Children.Add(row);
            }

            return host;
        }

        /// <summary>A count as a value, or null (the row left out) when it is zero.</summary>
        public static string? Count(int n) => n > 0 ? n.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
    }
}
