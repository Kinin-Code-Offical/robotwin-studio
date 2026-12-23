using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RobotWin.Studio.Shell
{
    /// <summary>Themed modal message box. Returns the index of the button pressed (-1 when closed).</summary>
    public static class Dialog
    {
        /// <summary>
        /// [proje] A run that drives the app on its own (--journeys) cannot answer a question: while this is set, a dialog is
        /// not shown, its title goes here and it answers as if closed (no button, no text).
        /// </summary>
        internal static System.Action<string>? Unanswered { get; set; }

        public static int Show(Window owner, string title, string message, params string[] buttons) => Ask(owner, title, message, null, buttons);

        /// <summary>
        /// [b64-hata-iletileri] Something that could not be done: what happened and what to do about it, in the language in use,
        /// with the system's own words folded under it for who has to look into them.
        /// </summary>
        public static void Fail(Window? owner, string title, System.Exception ex, string? file = null) =>
            Ask(owner, title, (file != null ? file + ": " : string.Empty) + Lang.Of(ex), RobotTwin.CoreSim.SystemFault.Detail(ex), Lang.T("Tamam"));

        /// <summary>[b64-hata-iletileri] A notice's own system words, opened from it.</summary>
        public static void Detail(Window? owner, string message, string detail) => Ask(owner, Lang.T("Ayrıntı"), message, detail, true, Lang.T("Tamam"));

        private static int Ask(Window? owner, string title, string message, string? detail, params string[] buttons) => Ask(owner, title, message, detail, false, buttons);

        private static int Ask(Window? owner, string title, string message, string? detail, bool open, params string[] buttons)
        {
            if (Unanswered != null)
            {
                Unanswered(title + ": " + message);
                return -1;
            }

            int result = -1;
            var window = new Window
            {
                Owner = owner,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                ResizeMode = ResizeMode.NoResize,
                SizeToContent = SizeToContent.WidthAndHeight,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false
            };

            var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 20), MaxWidth = 460 };
            panel.Children.Add(new TextBlock { Text = title, Style = (Style)Application.Current.FindResource("Text.Title"), FontSize = Shell.TypeScale.Heading });
            panel.Children.Add(new TextBlock { Text = message, Style = (Style)Application.Current.FindResource("Text.Body"), Margin = new Thickness(0, 10, 0, detail != null ? 12 : 20) });
            if (detail != null)
            {
                var raw = new TextBox
                {
                    Text = detail, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 160, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    FontFamily = (FontFamily)Application.Current.FindResource("F.Mono"), FontSize = Shell.TypeScale.Caption
                };
                Lang.SetKeep(raw, true);   // the system's words, as they are
                panel.Children.Add(open ? raw : new Expander { Header = Lang.T("Ayrıntı"), Content = raw });
                raw.Margin = new Thickness(0, 4, 0, open ? 20 : 0);
                if (!open) ((Expander)panel.Children[^1]).Margin = new Thickness(0, 0, 0, 20);
            }

            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            // [confirm] A first button that deletes, removes, resets or writes over is never what Enter presses: the default is
            // then the last one (Vazgeç), and the destructive one, in the danger style, takes a click.
            bool destructive = buttons.Length > 1 && DestructiveLabels.IsDestructive(buttons[0]);
            Button? safe = null;
            for (int i = 0; i < buttons.Length; i++)
            {
                int index = i;
                var b = new Button
                {
                    Content = buttons[i],
                    Margin = new Thickness(8, 0, 0, 0),
                    MinWidth = 96,
                    Style = (Style)Application.Current.FindResource(i == 0 ? (destructive ? "Btn.Danger" : "Btn.Primary") : "Btn"),
                    IsDefault = destructive ? i == buttons.Length - 1 : i == 0,
                    IsCancel = i == buttons.Length - 1 && buttons.Length > 1
                };
                if (destructive && i == buttons.Length - 1) safe = b;
                b.Click += (_, _) =>
                {
                    result = index;
                    window.Close();
                };
                row.Children.Add(b);
            }

            panel.Children.Add(row);
            var card = new Border
            {
                Margin = new Thickness(20),
                Background = (Brush)Application.Current.FindResource("B.Overlay"),
                BorderBrush = (Brush)Application.Current.FindResource("B.BorderStrong"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Child = panel
            };
            card.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed) window.DragMove();
            };
            window.Content = card;
            if (safe != null) window.Loaded += (_, _) => safe.Focus();   // [confirm] the keyboard starts on Vazgeç too
            if (Unattended.Active)
            {
                // A snapshot or a benchmark has no one to answer: the message shows (it is in the picture) and nothing waits.
                window.Show();
                App.SnapshotTarget ??= detail != null ? card : null;   // [b64-hata-iletileri] the picture is of it
                return -1;
            }

            window.ShowDialog();
            return result;
        }

        /// <summary>Asks for one line of text (a file or folder name); null when cancelled (or left empty, unless <paramref name="allowEmpty"/>).</summary>
        public static string? Prompt(Window owner, string title, string message, string initial = "", bool allowEmpty = false)
        {
            if (Unanswered != null)
            {
                Unanswered(title + ": " + message);
                return null;
            }

            string? result = null;
            var window = new Window
            {
                Owner = owner,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                ResizeMode = ResizeMode.NoResize,
                SizeToContent = SizeToContent.WidthAndHeight,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false
            };

            var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 20), Width = 420 };
            panel.Children.Add(new TextBlock { Text = title, Style = (Style)Application.Current.FindResource("Text.Title"), FontSize = Shell.TypeScale.Heading });
            panel.Children.Add(new TextBlock { Text = message, Style = (Style)Application.Current.FindResource("Text.Body"), Margin = new Thickness(0, 10, 0, 8), TextWrapping = TextWrapping.Wrap });
            var box = new TextBox { Text = initial, Margin = new Thickness(0, 0, 0, 18) };
            panel.Children.Add(box);
            var ok = new Button { Content = "Tamam", MinWidth = 96, IsDefault = true, Style = (Style)Application.Current.FindResource("Btn.Primary") };
            ok.Click += (_, _) =>
            {
                result = box.Text.Trim();
                window.Close();
            };
            panel.Children.Add(ButtonRow.Of(default, ok, ButtonRow.Cancel(window.Close)));
            window.Content = new Border
            {
                Margin = new Thickness(20),
                Background = (Brush)Application.Current.FindResource("B.Overlay"),
                BorderBrush = (Brush)Application.Current.FindResource("B.BorderStrong"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Child = panel
            };
            window.Loaded += (_, _) =>
            {
                box.Focus();
                int dot = box.Text.LastIndexOf('.');
                box.Select(0, dot > 0 ? dot : box.Text.Length);
            };
            window.ShowDialog();
            return allowEmpty || !string.IsNullOrWhiteSpace(result) ? result : null;   // allowEmpty: "" is an answer, null only a cancel
        }
    }
}
