using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [theme-boxes] Controls the theme has no style for, so that Windows draws them its own way: white boxes on a dark page, whose text
    /// the contrast check finds readable. Told with --contrast-report.
    /// </summary>
    internal static class ThemeAudit
    {
        public static List<string> Find(DependencyObject root, string page, string theme)
        {
            var found = new List<string>();
            Walk(root, page, theme, found);
            return found;
        }

        private static void Walk(DependencyObject d, string page, string theme, List<string> found)
        {
            if (d is UIElement { IsVisible: false }) return;
            if (d is Control c && Drawn(c) && c.ActualWidth > 0 && DependencyPropertyHelper.GetValueSource(c, Control.TemplateProperty).BaseValueSource == BaseValueSource.DefaultStyle)
                found.Add($"{page}\t{theme}\t0\tWindows\t{Where(c)}\t{c.GetType().Name}");
            int n = VisualTreeHelper.GetChildrenCount(d);
            for (int i = 0; i < n; i++) Walk(VisualTreeHelper.GetChild(d, i), page, theme, found);
        }

        /// <summary>The kinds whose own look is seen: a box, a button, a bar (a list or a scroll viewer is only what is in it, a splitter only the colour the page gives it).</summary>
        private static bool Drawn(Control c) => c is ButtonBase or TextBoxBase or PasswordBox or ComboBox or ComboBoxItem or Slider or ProgressBar or ScrollBar or Expander or TabItem
            or ListBoxItem or MenuItem or ContextMenu or ToolTip or TreeViewItem or GroupBox or DatePicker or DataGridCell;

        private static string Where(DependencyObject c)
        {
            var parts = new List<string>();
            for (var p = c; p != null && parts.Count < 6; p = VisualTreeHelper.GetParent(p))
                if (p is FrameworkElement fe && (fe.Name.Length > 0 || parts.Count == 0 || p is UserControl)) parts.Add(fe.GetType().Name + (fe.Name.Length > 0 ? "#" + fe.Name : string.Empty));
            return string.Join(" < ", parts);
        }
    }
}
