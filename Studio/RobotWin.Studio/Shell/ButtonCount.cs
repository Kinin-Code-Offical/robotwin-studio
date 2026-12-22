using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [b19-yogunluk] The icon buttons a page shows at once: those of its bars and tool strips, whatever is selected or open in its
    /// panels left out. A bar grows a button at a time and nobody sees it happen; the layout report writes the number and
    /// tools/scripts/layout_check.py holds each page to its limit.
    /// </summary>
    public static class ButtonCount
    {
        public static IReadOnlyList<string> Of(DependencyObject page)
        {
            var found = new List<string>();
            Walk(page, found);
            return found;
        }

        private static void Walk(DependencyObject d, List<string> found)
        {
            if (d is UIElement { IsVisible: false } or UIElement { Opacity: <= 0.01 }) return;
            if (d is SelectionBar || d is FrameworkElement { Name: var name } && Panels.Contains(name)) return;
            if (d is ButtonBase b && b.TemplatedParent == null)
            {
                if (b.ActualWidth > 1 && Has<Theme.Icon>(b, _ => true) && !Has<TextBlock>(b, t => t.Text.Any(char.IsLetter)))
                    found.Add(AutomationProperties.GetName(b) is { Length: > 0 } said ? said : b.ToolTip as string ?? b.Name);
                return;
            }

            if (d is not Visual) return;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Walk(VisualTreeHelper.GetChild(d, i), found);
        }

        /// <summary>The docked panels, and the bottom's strip of tabs.</summary>
        private static readonly HashSet<string> Panels = new HashSet<string>(StringComparer.Ordinal) { DockManager.FrameName, "BottomArea" };

        private static bool Has<T>(DependencyObject d, Func<T, bool> which) where T : FrameworkElement
        {
            if (d is T t && t.IsVisible && which(t)) return true;
            if (d is not Visual) return false;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
                if (Has(VisualTreeHelper.GetChild(d, i), which)) return true;
            return false;
        }
    }
}
