using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [b62-kutu-karsitligi] How a selected row looks, for rows made in code: the accent's tint with a 2 px line at its left, as the list
    /// and tree styles draw it (Theme/Controls.xaml). A grey a shade off the panel (1.19–1.32:1) told nobody which row it was.
    /// </summary>
    internal static class SelectedRow
    {
        /// <summary>What the line is named by, for the contrast check too.</summary>
        public const string LineName = "SelectedLine";

        /// <summary>Paints a row as selected, or as <paramref name="otherwise"/> (a token) says.</summary>
        public static void Paint(Grid row, bool on, string otherwise = "B.Transparent")
        {
            row.SetResourceReference(Panel.BackgroundProperty, on ? "B.Selection" : otherwise);
            Line(row, on, default);
        }

        /// <summary>The same for a row in a border with room round it (its child a grid).</summary>
        public static void Paint(Border row, bool on, string otherwise = "B.Transparent")
        {
            row.SetResourceReference(Border.BackgroundProperty, on ? "B.Selection" : otherwise);
            if (row.Child is Grid grid) Line(grid, on, row.Padding);
        }

        private static void Line(Grid row, bool on, Thickness room)
        {
            var line = row.Children.OfType<Border>().FirstOrDefault(b => b.Name == LineName);
            if (line == null)
            {
                if (!on) return;
                line = new Border { Name = LineName, Width = 2, CornerRadius = new CornerRadius(1), HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false, Margin = new Thickness(-room.Left, 2 - room.Top, 0, 2 - room.Bottom) };
                line.SetResourceReference(Border.BackgroundProperty, "B.AccentText");
                Grid.SetColumnSpan(line, 99);
                Grid.SetRowSpan(line, 99);
                row.Children.Add(line);
            }

            line.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
