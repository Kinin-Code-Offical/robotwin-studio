using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [men-arama] [men-bos] A menu searched by typing: a box over every item of a menu (its submenus flattened, each with
    /// where it sits, "Oluştur › Parça › Motor"), matched word by word as the command palette does (Turkish letters folded,
    /// the English too). Down and Up move, Enter runs, Escape closes. Every long right-click menu of the app turns into it
    /// when a letter is typed while it is open, and a page's Add menu opens as one (Shift+A, a right-click on empty room).
    /// </summary>
    public static class SearchMenu
    {
        /// <summary>A menu that has at least this many items turns into a search when typed into.</summary>
        public const int LongMenu = 8;

        /// <summary>The items of a menu, submenus flattened: (where it sits, the item).</summary>
        public static List<PaletteCommand> From(ItemsControl menu)
        {
            var list = new List<PaletteCommand>();
            void Walk(ItemsControl items, string path)
            {
                foreach (var it in items.Items.OfType<MenuItem>())
                {
                    if (!it.IsEnabled || it.Visibility != Visibility.Visible) continue;
                    string head = HeaderText(it);
                    if (head.Length == 0) continue;
                    if (it.Items.Count > 0)
                    {
                        Walk(it, path.Length == 0 ? head : path + " › " + head);
                        continue;
                    }

                    var item = it;
                    list.Add(new PaletteCommand(path, head, () => Run(item), it.InputGestureText, it.ToolTip as string));
                }
            }

            Walk(menu, string.Empty);
            return list;
        }

        /// <summary>Opens the search at the mouse over <paramref name="entries"/>, the box holding <paramref name="typed"/>.</summary>
        public static Popup Show(UIElement target, IReadOnlyList<PaletteCommand> entries, string typed = "", string? heading = null)
        {
            var popup = new Popup { PlacementTarget = target, Placement = PlacementMode.MousePoint, StaysOpen = false, AllowsTransparency = true };
            var search = new TextBox { Text = typed, Margin = new Thickness(8, 8, 8, 6) };
            System.Windows.Automation.AutomationProperties.SetName(search, Lang.T("Ara"));
            var list = new StackPanel();
            var scroll = new ScrollViewer { Content = list, MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var root = new StackPanel { Width = 340 };
            if (heading != null)
            {
                var title = new TextBlock { Text = Lang.T(heading), Margin = new Thickness(10, 8, 10, 0), FontWeight = FontWeights.SemiBold };
                root.Children.Add(title);
            }

            root.Children.Add(search);
            root.Children.Add(scroll);
            var frame = new Border { Child = root, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(0, 0, 0, 6) };
            frame.SetResourceReference(Border.BackgroundProperty, "B.Overlay");
            frame.SetResourceReference(Border.BorderBrushProperty, "B.BorderStrong");
            popup.Child = frame;
            var shown = new List<PaletteCommand>();
            int selected = 0;

            void Paint()
            {
                for (int i = 0; i < list.Children.Count; i++)
                    if (list.Children[i] is Border row)
                    {
                        if (i == selected) row.SetResourceReference(Border.BackgroundProperty, "B.Hover");
                        else row.Background = Brushes.Transparent;
                    }
            }

            void Take(PaletteCommand c)
            {
                popup.IsOpen = false;
                c.Run();
            }

            void Fill()
            {
                list.Children.Clear();
                shown.Clear();
                string q = search.Text.Trim();
                IEnumerable<PaletteCommand> found = q.Length == 0
                    ? entries
                    : entries.Select(c => (c, s: Math.Max(PaletteMatch.WordScore(c, q, null), PaletteMatch.Score(c.Title, q))))
                        .Where(x => x.s >= 0).OrderByDescending(x => x.s).Select(x => x.c);
                foreach (var c in found.Take(200))
                {
                    var cmd = c;
                    var text = new StackPanel { Margin = new Thickness(10, 4, 10, 4) };
                    text.Children.Add(new TextBlock { Text = Lang.T(c.Title), TextTrimming = TextTrimming.CharacterEllipsis });
                    if (c.Group.Length > 0)
                    {
                        var where = new TextBlock { Text = string.Join(" › ", c.Group.Split(new[] { " › " }, StringSplitOptions.None).Select(Lang.T)), TextTrimming = TextTrimming.CharacterEllipsis };
                        where.SetResourceReference(FrameworkElement.StyleProperty, "Text.Caption");
                        text.Children.Add(where);
                    }

                    var row = new Border { Child = text, Cursor = Cursors.Hand, CornerRadius = new CornerRadius(6), Margin = new Thickness(4, 0, 4, 0), Background = Brushes.Transparent };
                    if (c.Detail.Length > 0) row.ToolTip = Lang.T(c.Detail);
                    int index = list.Children.Count;
                    row.MouseEnter += (_, _) =>
                    {
                        selected = index;
                        Paint();
                    };
                    row.MouseLeftButtonUp += (_, _) => Take(cmd);
                    list.Children.Add(row);
                    shown.Add(c);
                }

                if (shown.Count == 0)
                {
                    var none = new TextBlock { Text = Lang.T("Eşleşen öğe yok"), Margin = new Thickness(12, 4, 12, 4) };
                    none.SetResourceReference(FrameworkElement.StyleProperty, "Text.Caption");
                    list.Children.Add(none);
                }

                selected = 0;
                Paint();
            }

            search.TextChanged += (_, _) => Fill();
            search.PreviewKeyDown += (_, e) =>
            {
                switch (e.Key)
                {
                    case Key.Down when shown.Count > 0:
                        selected = (selected + 1) % shown.Count;
                        Paint();
                        (list.Children[selected] as FrameworkElement)?.BringIntoView();
                        e.Handled = true;
                        break;
                    case Key.Up when shown.Count > 0:
                        selected = (selected - 1 + shown.Count) % shown.Count;
                        Paint();
                        (list.Children[selected] as FrameworkElement)?.BringIntoView();
                        e.Handled = true;
                        break;
                    case Key.Enter when shown.Count > 0:
                        Take(shown[Math.Min(selected, shown.Count - 1)]);
                        e.Handled = true;
                        break;
                    case Key.Escape:
                        popup.IsOpen = false;
                        e.Handled = true;
                        break;
                }
            };
            Fill();
            popup.Opened += (_, _) =>
            {
                search.Focus();
                Keyboard.Focus(search);
                search.CaretIndex = search.Text.Length;
            };
            popup.IsOpen = true;
            return popup;
        }

        /// <summary>Every right-click menu of the app: a letter typed into a long one turns it into its search.</summary>
        public static void RegisterEverywhere() =>
            EventManager.RegisterClassHandler(typeof(ContextMenu), UIElement.PreviewTextInputEvent, new TextCompositionEventHandler(OnMenuText));

        private static void OnMenuText(object sender, TextCompositionEventArgs e)
        {
            if (sender is not ContextMenu menu || string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0]) || char.IsWhiteSpace(e.Text[0])) return;
            var entries = From(menu);
            if (entries.Count < LongMenu) return;
            // an item's access key (_Kaydet) still presses it
            char typed = char.ToLowerInvariant(e.Text[0]);
            if (menu.Items.OfType<MenuItem>().Any(it => it.Header is string h && h.IndexOf('_') is int u && u >= 0 && u + 1 < h.Length && char.ToLowerInvariant(h[u + 1]) == typed)) return;
            var target = menu.PlacementTarget ?? (UIElement?)Application.Current?.MainWindow;
            if (target == null) return;
            e.Handled = true;
            menu.IsOpen = false;
            Show(target, entries, e.Text);
        }

        private static string HeaderText(MenuItem it) => (FirstText(it.Header) ?? string.Empty).Replace("_", string.Empty).Trim();

        /// <summary>The text of a header that is a string, a text block or a panel holding one (an icon and a label).</summary>
        private static string? FirstText(object? header) => header switch
        {
            string s => s,
            TextBlock t => t.Text,
            AccessText a => a.Text,
            ContentControl c => FirstText(c.Content),
            Decorator d => FirstText(d.Child),
            Panel p => p.Children.Cast<object>().Select(FirstText).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)),
            _ => null,
        };

        private static void Run(MenuItem it)
        {
            if (it.Command is { } command)
            {
                if (command.CanExecute(it.CommandParameter)) command.Execute(it.CommandParameter);
                return;
            }

            if (it.IsCheckable) it.IsChecked = !it.IsChecked;
            it.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, it));
        }
    }
}
