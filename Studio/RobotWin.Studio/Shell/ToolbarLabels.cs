using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [ui-ikon-yazi] Words beside the icons of the toolbars, for someone new to the app (on in the Başlangıç workspace, a
    /// switch in Settings): every icon-only button of a horizontal bar gets the short form of its tip ("Çalıştır" from
    /// "Çalıştır (F5)"), and loses it again when switched off. Vertical tool strips keep their icons alone (they would only
    /// grow wide).
    /// </summary>
    public static class ToolbarLabels
    {
        private static readonly DependencyProperty OriginalProperty =
            DependencyProperty.RegisterAttached("ToolbarLabelsOriginal", typeof(object), typeof(ToolbarLabels), new PropertyMetadata(null));

        /// <summary>
        /// [montaj-ortami] A bar of many tools that keeps its icons alone even with the words on (the assembly's fifteen tools
        /// with their words pushed the view's buttons off the toolbar); its words stay in the tips.
        /// </summary>
        public static readonly DependencyProperty IconsOnlyProperty =
            DependencyProperty.RegisterAttached("IconsOnly", typeof(bool), typeof(ToolbarLabels), new PropertyMetadata(false));

        public static void SetIconsOnly(DependencyObject d, bool value) => d.SetValue(IconsOnlyProperty, value);

        public static bool GetIconsOnly(DependencyObject d) => (bool)d.GetValue(IconsOnlyProperty);

        /// <summary>The short label of a tip: the words before its shortcut, its colon or its first sentence's end.</summary>
        public static string Short(string tip)
        {
            string t = tip.Trim();
            foreach (var stop in new[] { " (", ":", " · ", ". ", " — ", ";" })
            {
                int i = t.IndexOf(stop, StringComparison.Ordinal);
                if (i > 0) t = t.Substring(0, i);
            }

            return t.Length > 22 ? t.Substring(0, 21).TrimEnd() + "…" : t;
        }

        /// <summary>Puts the words beside (or takes them away from) every icon-only button of the horizontal bars under <paramref name="root"/>.</summary>
        public static void Apply(DependencyObject root, bool on)
        {
            var buttons = new List<ButtonBase>();
            Collect(root, buttons);
            foreach (var b in buttons)
            {
                var original = b.GetValue(OriginalProperty);
                if (on && original == null && b.Content is FrameworkElement icon && IsIcon(icon) && b.ToolTip is string tip && tip.Trim().Length > 0 && InHorizontalBar(b))
                {
                    b.SetValue(OriginalProperty, icon);
                    b.Content = null;
                    var panel = new StackPanel { Orientation = Orientation.Horizontal };
                    panel.Children.Add(icon);
                    var label = new TextBlock { Text = Short(Lang.T(tip)), Margin = new Thickness(6, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
                    panel.Children.Add(label);
                    b.Content = panel;
                    if (b.Width > 0 && !double.IsNaN(b.Width)) b.Width = double.NaN;   // a square icon button grows to take its word
                }
                else if (!on && original is FrameworkElement back && b.Content is StackPanel panel)
                {
                    panel.Children.Remove(back);
                    b.Content = back;
                    b.ClearValue(OriginalProperty);
                }
            }
        }

        private static bool IsIcon(FrameworkElement e) => e is Theme.Icon || e is System.Windows.Shapes.Path;

        private static bool InHorizontalBar(DependencyObject b)
        {
            var parent = VisualTreeHelper.GetParent(b);
            return parent switch
            {
                StackPanel s => s.Orientation == Orientation.Horizontal,
                WrapPanel w => w.Orientation == Orientation.Horizontal,
                _ => false,
            };
        }

        private static void Collect(DependencyObject d, List<ButtonBase> into)
        {
            int n = VisualTreeHelper.GetChildrenCount(d);
            for (int i = 0; i < n; i++)
            {
                var c = VisualTreeHelper.GetChild(d, i);
                if (c is ButtonBase b)
                {
                    into.Add(b);
                    continue;   // a button's own parts are not bars
                }

                if (c is Popup || GetIconsOnly(c)) continue;
                Collect(c, into);
            }
        }
    }
}
