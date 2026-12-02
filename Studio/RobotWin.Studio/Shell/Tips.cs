using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [u18] A paragraph that explains rather than shows is not on the page: the panel it belongs to has a "?" in its
    /// header that lists the explanations of what it shows now; outside a panel (a settings card, the library's detail) a
    /// small "?" stands in its place. Labels, units, values, states, warnings and what is true only now (a running world,
    /// an empty list) stay plain notes.
    /// </summary>
    public static class Tips
    {
        /// <summary>Set on a panel's body: its explanations go to its header's "?" (Shell/DockManager.cs).</summary>
        public static readonly DependencyProperty HostsTipsProperty =
            DependencyProperty.RegisterAttached("HostsTips", typeof(bool), typeof(Tips), new PropertyMetadata(false));

        public static void SetHostsTips(DependencyObject d, bool value) => d.SetValue(HostsTipsProperty, value);

        public static bool GetHostsTips(DependencyObject d) => (bool)d.GetValue(HostsTipsProperty);

        /// <summary>Explanations came or went (a palette or an inspector built again): the panels' "?" are counted again.</summary>
        public static event Action? Changed;

        internal static void RaiseChanged() => Changed?.Invoke();

        /// <summary>The explanation's place on the page: nothing in a panel (its header's "?" has it), a small "?" elsewhere.</summary>
        public static FrameworkElement Wrap(string page, string text, FrameworkElement shown) => new TipMarker(Lang.T(text));

        /// <summary>The explanations inside an element (a panel's body), in their order.</summary>
        public static List<string> Within(DependencyObject root)
        {
            var found = new List<string>();
            void Walk(DependencyObject d)
            {
                if (d is TipMarker m)
                {
                    found.Add(m.Text);
                    return;
                }

                int n = VisualTreeHelper.GetChildrenCount(d);
                for (int i = 0; i < n; i++) Walk(VisualTreeHelper.GetChild(d, i));
            }

            Walk(root);
            return found;
        }

        /// <summary>Opens the explanations under a "?" (click away or Esc closes them).</summary>
        public static void Open(FrameworkElement target, IReadOnlyList<string> texts)
        {
            if (texts.Count == 0) return;
            var list = new StackPanel { MaxWidth = 380, Margin = new Thickness(14, 10, 14, 10) };
            foreach (var t in texts)
            {
                var tb = new TextBlock { Text = t, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, list.Children.Count == 0 ? 0 : 8, 0, 0) };
                tb.SetResourceReference(TextBlock.ForegroundProperty, "B.Text");
                list.Children.Add(tb);
            }

            var card = new Border { Child = new ScrollViewer { Content = list, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8) };
            card.SetResourceReference(Border.BackgroundProperty, "B.Overlay");
            card.SetResourceReference(Border.BorderBrushProperty, "B.BorderStrong");
            var pop = new Popup { Child = card, PlacementTarget = target, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true };
            card.KeyDown += (_, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Escape) pop.IsOpen = false;
            };
            pop.IsOpen = true;
        }
    }

    /// <summary>[u18] Where an explanation was: collapsed inside a panel (its header's "?" lists it), a small "?" elsewhere.</summary>
    public sealed class TipMarker : ContentControl
    {
        public TipMarker(string text)
        {
            Text = text;
            Focusable = false;
            var icon = new Theme.Icon { Size = 12 };
            icon.SetResourceReference(Theme.Icon.DataProperty, "I.Help");
            var b = new Button { Width = 22, Height = 22, HorizontalAlignment = HorizontalAlignment.Right, Content = icon, ToolTip = text };
            b.SetResourceReference(StyleProperty, "Btn.Icon");
            System.Windows.Automation.AutomationProperties.SetName(b, Lang.T("Açıklama"));
            b.Click += (_, _) => Tips.Open(b, new[] { Text });
            Content = b;
            Loaded += (_, _) =>
            {
                Visibility = InPanel() ? Visibility.Collapsed : Visibility.Visible;
                Tips.RaiseChanged();
            };
            Unloaded += (_, _) => Tips.RaiseChanged();
        }

        public string Text { get; }

        private bool InPanel()
        {
            for (DependencyObject? d = VisualTreeHelper.GetParent(this); d != null; d = VisualTreeHelper.GetParent(d))
                if (Tips.GetHostsTips(d)) return true;
            return false;
        }
    }
}
