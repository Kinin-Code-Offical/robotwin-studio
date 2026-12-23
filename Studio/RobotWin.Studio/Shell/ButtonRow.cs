using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [b60-pencere-duzeni] The buttons under a window or a panel, in one order everywhere: what it does, what else it can do,
    /// and Vazgeç last. (Half of the windows had Vazgeç first: who pressed the right one by habit went on in one window and
    /// gave up in the next.)
    /// </summary>
    public static class ButtonRow
    {
        /// <summary>The way out of a window that changes nothing: Esc presses it too, unless it sits in a panel of the page.</summary>
        public static Button Cancel(Action? leave = null, bool escape = true)
        {
            var b = new Button { Content = Lang.T("Vazgeç"), IsCancel = escape, Tag = LastPlace };
            b.SetResourceReference(FrameworkElement.StyleProperty, "Btn");
            if (leave != null) b.Click += (_, _) => leave();
            return b;
        }

        /// <summary>The buttons in the order given, Vazgeç last whatever its place in the list.</summary>
        public static StackPanel Of(Thickness margin, params Button?[] buttons)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = margin };
            foreach (var b in buttons.Where(b => b != null).OrderBy(b => ReferenceEquals(b!.Tag, LastPlace) ? 1 : 0))
            {
                b!.Margin = new Thickness(row.Children.Count == 0 ? 0 : 8, 0, 0, 0);
                if (b.MinWidth == 0) b.MinWidth = 88;
                row.Children.Add(b);
            }

            return row;
        }

        private static readonly object LastPlace = new object();
    }
}
