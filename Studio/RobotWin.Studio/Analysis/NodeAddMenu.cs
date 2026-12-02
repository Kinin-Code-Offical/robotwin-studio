using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace RobotWin.Studio.Analysis
{
    /// <summary>
    /// [dugum] The node editors' add menu (Shift+A): a search box over the kinds, grouped; typing narrows it, the arrows
    /// move, Enter or a click adds, Esc closes. One for the measurement graph and the FBD.
    /// </summary>
    public static class NodeAddMenu
    {
        public static void Open(Popup popup, UIElement target, PlacementMode placement, IReadOnlyList<(string Group, string Label, object Tag)> items, Action<object> pick)
        {
            var search = new TextBox { Margin = new Thickness(8, 8, 8, 4), Tag = Shell.Lang.T("Ara…") };
            var list = new ListBox { MaxHeight = 360, Margin = new Thickness(4, 0, 4, 8), BorderThickness = new Thickness(0) };
            void Fill()
            {
                list.Items.Clear();
                string q = search.Text.Trim();
                foreach (var g in items.GroupBy(m => m.Group))
                {
                    var matches = g.Where(m => q.Length == 0 || Shell.Lang.T(m.Label).IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0
                                               || m.Label.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0).ToList();
                    if (matches.Count == 0) continue;
                    list.Items.Add(new ListBoxItem { Content = Shell.Lang.T(g.Key), IsEnabled = false, FontWeight = FontWeights.SemiBold, Padding = new Thickness(6, 6, 6, 2) });
                    foreach (var m in matches) list.Items.Add(new ListBoxItem { Content = Shell.Lang.T(m.Label), Tag = m.Tag, Padding = new Thickness(14, 3, 6, 3) });
                }

                list.SelectedItem = list.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag != null);
            }

            void Pick()
            {
                if (list.SelectedItem is not ListBoxItem { Tag: { } tag }) return;
                popup.IsOpen = false;
                pick(tag);
            }

            search.TextChanged += (_, _) => Fill();
            search.PreviewKeyDown += (_, e) =>
            {
                var choices = list.Items.OfType<ListBoxItem>().Where(i => i.Tag != null).ToList();
                int k = choices.IndexOf(list.SelectedItem as ListBoxItem);
                if (e.Key == Key.Enter)
                {
                    Pick();
                    e.Handled = true;
                }
                else if (e.Key == Key.Down && k + 1 < choices.Count)
                {
                    list.SelectedItem = choices[k + 1];
                    list.ScrollIntoView(list.SelectedItem);
                    e.Handled = true;
                }
                else if (e.Key == Key.Up && k > 0)
                {
                    list.SelectedItem = choices[k - 1];
                    list.ScrollIntoView(list.SelectedItem);
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    popup.IsOpen = false;
                    e.Handled = true;
                }
            };
            list.MouseUp += (_, _) => Pick();
            Fill();
            var panel = new StackPanel { Width = 260 };
            panel.Children.Add(search);
            panel.Children.Add(list);
            var box = new Border { Child = panel, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6) };
            box.SetResourceReference(Border.BackgroundProperty, "B.Raised");
            box.SetResourceReference(Border.BorderBrushProperty, "B.Border");
            popup.StaysOpen = false;
            popup.AllowsTransparency = true;
            popup.Child = box;
            popup.PlacementTarget = target;
            popup.Placement = placement;
            popup.IsOpen = true;
            search.Focus();
            Keyboard.Focus(search);
        }
    }
}
