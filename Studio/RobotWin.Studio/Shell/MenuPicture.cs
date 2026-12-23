using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RobotWin.Studio.Shell
{
    /// <summary>--snapshot: an editor window with its right-click menu drawn over it (a real menu is a window of its own and is not in the picture).</summary>
    internal static class MenuPicture
    {
        public static void Over(Window w, EditCommands commands, Point at)
        {
            var menu = commands.Menu();
            MenuOrder.Arrange(menu);
            var items = menu.Items.Cast<object>().ToList();
            menu.Items.Clear();
            var host = new StackPanel();
            foreach (var item in items) host.Children.Add((UIElement)item);
            var card = new Border
            {
                Background = (Brush)w.FindResource("B.Overlay"), BorderBrush = (Brush)w.FindResource("B.BorderStrong"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
                Padding = new Thickness(4), Child = host, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(at.X, at.Y, 0, 0)
            };
            var content = (UIElement)w.Content;
            w.Content = null;
            w.Content = new Grid { Children = { content, card } };
            w.UpdateLayout();
        }
    }
}
