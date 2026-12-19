using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [men-ozel] Each right-click menu as the user wants it: the items used most pinned to its top, the ones never used out
    /// of the way under "Gizlenenler" (still there, and still found by typing), both set from the menu's own last row,
    /// "Menüyü düzenle…". An item is known by its words, so pinning "Kopyala" pins it in every menu that has it; kept in
    /// the settings and saved with a workspace. Menus of fewer than three items are left as they are.
    /// </summary>
    public static class MenuCustom
    {
        /// <summary>The rows this adds (the separators, "Gizlenenler", "Menüyü düzenle…"), told apart from the page's own.</summary>
        private static readonly ConditionalWeakTable<object, object> Ours = new ConditionalWeakTable<object, object>();

        private static T Mine<T>(T item) where T : class
        {
            Ours.AddOrUpdate(item, item);
            return item;
        }

        private static bool IsMine(object item) => Ours.TryGetValue(item, out _);

        /// <summary>[montaj-ortami] The tag of a menu's icon row: it stays on top, above the pinned items.</summary>
        public const string TopTag = "menu-top";

        /// <summary>An item's key: its Turkish words (the settings do not change with the language).</summary>
        public static string KeyOf(MenuItem item)
        {
            string shown = MenuOrder.HeaderOf(item);
            return Lang.Source(shown) ?? shown;
        }

        /// <summary>Takes this class's rows out and puts the hidden items back where the page had them (at the end).</summary>
        public static void Restore(ItemsControl menu)
        {
            var items = menu.Items.Cast<object>().ToList();
            if (!items.Any(IsMine)) return;
            var back = new List<object>();
            foreach (var x in items)
            {
                if (!IsMine(x)) back.Add(x);
                else if (x is MenuItem hidden && hidden.Items.Count > 0)
                {
                    var kids = hidden.Items.Cast<object>().ToList();
                    hidden.Items.Clear();
                    back.AddRange(kids);
                }
            }

            menu.Items.Clear();
            foreach (var x in back) menu.Items.Add(x);
        }

        /// <summary>Pinned items first (in the order pinned), hidden ones under "Gizlenenler", the edit row last.</summary>
        public static void Apply(ItemsControl menu)
        {
            var items = menu.Items.Cast<object>().ToList();
            var named = items.OfType<MenuItem>().Where(m => KeyOf(m).Length > 0).ToList();
            if (named.Count < 3 || menu is not ContextMenu) return;
            var s = AppSettings.Current;
            var pinned = named.Where(m => s.MenuPinned.Contains(KeyOf(m))).OrderBy(m => s.MenuPinned.IndexOf(KeyOf(m))).ToList();
            var hidden = named.Where(m => s.MenuHidden.Contains(KeyOf(m)) && !pinned.Contains(m)).ToList();
            var top = items.Where(x => x is FrameworkElement { Tag: TopTag }).ToList();
            var rest = items.Where(x => !pinned.Contains(x) && !hidden.Contains(x) && !top.Contains(x)).ToList();
            var arranged = new List<object>(top);
            if (top.Count > 0 && pinned.Count > 0) arranged.Add(Mine(new Separator()));
            arranged.AddRange(pinned);
            if (pinned.Count > 0) arranged.Add(Mine(new Separator()));
            arranged.AddRange(rest);
            menu.Items.Clear();
            if (hidden.Count > 0)
            {
                var under = Mine(new MenuItem { Header = Lang.T($"Gizlenenler ({hidden.Count})") });
                foreach (var h in hidden) under.Items.Add(h);
                arranged.Add(Mine(new Separator()));
                arranged.Add(under);
            }

            var keys = named.Select(KeyOf).Distinct().ToList();
            var edit = Mine(new MenuItem { Header = Lang.T("Menüyü düzenle…"), ToolTip = null });
            edit.Click += (_, _) => Edit(keys);
            arranged.Add(Mine(new Separator()));
            arranged.Add(edit);
            // no two separators in a row, none at the ends
            var clean = new List<object>();
            foreach (var x in arranged)
            {
                if (x is Separator && (clean.Count == 0 || clean[clean.Count - 1] is Separator)) continue;
                clean.Add(x);
            }

            foreach (var x in clean) menu.Items.Add(x);
        }

        /// <summary>The menu's items, each with "En üstte" and "Görünsün", saved on Tamam.</summary>
        public static void Edit(IReadOnlyList<string> keys)
        {
            var s = AppSettings.Current;
            var pin = new Dictionary<string, CheckBox>();
            var show = new Dictionary<string, CheckBox>();
            var rows = EditRows(keys, s, pin, show);
            ShowEdit(keys, s, pin, show, rows);
        }

        /// <summary>The window's table: a heading row, then each item with its two boxes.</summary>
        internal static Grid EditRows(IReadOnlyList<string> keys, AppSettings s, Dictionary<string, CheckBox> pin, Dictionary<string, CheckBox> show)
        {
            var rows = new Grid { Margin = new Thickness(0, 10, 0, 16) };
            rows.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rows.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            rows.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            void Cell(UIElement e, int row, int col)
            {
                Grid.SetRow(e, row);
                Grid.SetColumn(e, col);
                rows.Children.Add(e);
            }

            rows.RowDefinitions.Add(new RowDefinition());
            Cell(Caption("Öğe"), 0, 0);
            Cell(Caption("En üstte", true), 0, 1);
            Cell(Caption("Görünsün", true), 0, 2);
            for (int i = 0; i < keys.Count; i++)
            {
                string key = keys[i];
                rows.RowDefinitions.Add(new RowDefinition());
                var name = new TextBlock { Text = Lang.T(key), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 16, 2), MaxWidth = 280, TextTrimming = TextTrimming.CharacterEllipsis };
                name.SetResourceReference(TextBlock.ForegroundProperty, "B.Text");
                Cell(name, i + 1, 0);
                var p = new CheckBox { IsChecked = s.MenuPinned.Contains(key), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(8, 2, 8, 2) };
                System.Windows.Automation.AutomationProperties.SetName(p, Lang.T("En üstte") + ": " + Lang.T(key));
                var v = new CheckBox { IsChecked = !s.MenuHidden.Contains(key), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(8, 2, 8, 2) };
                System.Windows.Automation.AutomationProperties.SetName(v, Lang.T("Görünsün") + ": " + Lang.T(key));
                pin[key] = p;
                show[key] = v;
                Cell(p, i + 1, 1);
                Cell(v, i + 1, 2);
            }

            return rows;
        }

        private static void ShowEdit(IReadOnlyList<string> keys, AppSettings s, Dictionary<string, CheckBox> pin, Dictionary<string, CheckBox> show, Grid rows)
        {
            var owner = Application.Current?.MainWindow;
            var window = new Window
            {
                Owner = owner, WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize,
                SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen, ShowInTaskbar = false,
            };
            var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 20), MinWidth = 360 };
            var title = new TextBlock { Text = Lang.T("Menüyü düzenle"), FontSize = TypeScale.Heading };
            title.SetResourceReference(FrameworkElement.StyleProperty, "Text.Title");
            panel.Children.Add(title);
            panel.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var ok = new Button { Content = Lang.T("Tamam"), MinWidth = 96, IsDefault = true };
            ok.SetResourceReference(FrameworkElement.StyleProperty, "Btn.Primary");
            var cancel = new Button { Content = Lang.T("Vazgeç"), MinWidth = 96, IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
            cancel.SetResourceReference(FrameworkElement.StyleProperty, "Btn");
            ok.Click += (_, _) =>
            {
                foreach (var key in keys)
                {
                    s.MenuPinned.Remove(key);
                    s.MenuHidden.Remove(key);
                    if (pin[key].IsChecked == true) s.MenuPinned.Add(key);
                    else if (show[key].IsChecked != true) s.MenuHidden.Add(key);
                }

                s.Save();
                window.Close();
            };
            cancel.Click += (_, _) => window.Close();
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            panel.Children.Add(buttons);
            window.Content = CardWindow.Card(window, panel);   // [siniflar] the dialogs' one card
            if (Unattended.Active)
            {
                window.Show();   // a snapshot shows it and waits for no one
                return;
            }

            window.ShowDialog();
        }

        private static TextBlock Caption(string text, bool overBoxes = false)
        {
            // (a column of check boxes: its heading over their middle, with their room either side: the two headings ran together)
            var t = new TextBlock { Text = Lang.T(text), Margin = new Thickness(overBoxes ? 8 : 0, 4, overBoxes ? 8 : 0, 4), HorizontalAlignment = overBoxes ? HorizontalAlignment.Center : HorizontalAlignment.Left };
            t.SetResourceReference(FrameworkElement.StyleProperty, "Text.Caption");
            return t;
        }
    }
}
