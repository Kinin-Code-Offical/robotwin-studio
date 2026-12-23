using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace RobotWin.Studio.Pcb
{
    /// <summary>Small themed form builders shared by the PCB page and its dialogs.</summary>
    internal static class PcbForms
    {
        public static T Res<T>(string key) where T : class => (T)Application.Current.FindResource(key);

        public static Style S(string key) => Res<Style>(key);

        public static Brush B(string key) => Res<Brush>(key);

        public static TextBlock Overline(string text, double top = 16) =>
            new TextBlock { Text = text, Style = S("Text.Overline"), Margin = new Thickness(0, top, 0, 6) };

        public static TextBlock Caption(string text, double top = 2) =>
            new TextBlock { Text = text, Style = S("Text.Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 2) };

        public static TextBlock Body(string text) => new TextBlock { Text = text, Style = S("Text.Body") };

        /// <summary>[k10-k14] A typed number read the app's one way (<see cref="RobotTwin.CoreSim.Design.NumberInput"/>).</summary>
        public static bool TryParse(string text, out double v)
        {
            var r = RobotTwin.CoreSim.Design.NumberInput.Read(text);
            v = r.Ok ? r.Value : 0;
            return r.Ok;
        }

        /// <summary>A number as a field shows it, with the language's decimal separator (a point or a comma is read in either).</summary>
        public static string Fmt(double v) => v.ToString("0.####", CultureInfo.CurrentCulture);

        /// <summary>A label on the left and an editor on the right (fixed editor width).</summary>
        public static Grid Row(string label, UIElement editor, double editorWidth = 96, string? tip = null)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(editorWidth) });
            var tb = new TextBlock { Text = label, Style = S("Text.Body"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
            if (tip != null) tb.ToolTip = tip;
            row.Children.Add(tb);
            Grid.SetColumn(editor, 1);
            row.Children.Add(editor);
            return row;
        }

        /// <summary>A number box that commits on Enter or focus loss when the value is valid and changed.</summary>
        public static TextBox Number(double value, Action<double> commit, double min = 0, double max = double.MaxValue, bool allowZero = false)
        {
            var box = new TextBox { Text = Fmt(value) };
            double current = value;
            // [k10-k14] outside the range or unreadable: refused with the reason under the box
            var check = RobotWin.Studio.Theme.NumberCheck.Attach(box, string.Empty, t =>
            {
                var r = RobotTwin.CoreSim.Design.NumberInput.Read(t, string.Empty, min, max);
                return r.Ok && !allowZero && r.Value <= min
                    ? new RobotTwin.CoreSim.Design.NumberRead(min == 0 ? RobotTwin.CoreSim.Design.NumberProblem.NotPositive : RobotTwin.CoreSim.Design.NumberProblem.BelowMin, min)
                    : r;
            });
            void Commit()
            {
                if (box.Text.Trim() == Fmt(current)) return;
                var r = check.Take();
                if (r.Ok && Math.Abs(r.Value - current) > 1e-12)
                {
                    current = r.Value;
                    commit(r.Value);
                }

                check.SetQuietly(Fmt(current));
            }

            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) Commit();
            };
            box.LostKeyboardFocus += (_, _) => Commit();
            return box;
        }

        /// <summary>
        /// [b60-pencere-duzeni] A rule that follows another until it is given a value of its own: it shows the other's, faint,
        /// where a 0 said "the same" to who knew. Emptied, set to 0 or to the other's value it follows again;
        /// <paramref name="refresh"/> shows both anew (the other changed, or <paramref name="own"/> was set from outside).
        /// </summary>
        public static TextBox Following(Func<double> own, Func<double> other, Action<double> commit, double max, out Action refresh)
        {
            var box = new TextBox();
            var check = RobotWin.Studio.Theme.NumberCheck.Attach(box, string.Empty,
                t => t.Trim().Length == 0 ? new RobotTwin.CoreSim.Design.NumberRead(0) : RobotTwin.CoreSim.Design.NumberInput.Read(t, string.Empty, 0, max));
            void Show()
            {
                check.SetQuietly(Fmt(own() > 0 ? own() : other()));
                box.SetResourceReference(Control.ForegroundProperty, own() > 0 ? "B.Text" : "B.TextMuted");
            }

            void Commit()
            {
                var r = check.Take();
                if (r.Ok) commit(Math.Abs(r.Value - other()) < 1e-9 ? 0 : r.Value);
                Show();
            }

            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) Commit();
            };
            box.LostKeyboardFocus += (_, _) => Commit();
            Show();
            refresh = Show;
            return box;
        }

        public static TextBox Text(string value, Action<string> commit)
        {
            var box = new TextBox { Text = value };
            string current = value;
            void Commit()
            {
                if (box.Text != current)
                {
                    current = box.Text;
                    commit(box.Text);
                }
            }

            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) Commit();
            };
            box.LostKeyboardFocus += (_, _) => Commit();
            return box;
        }

        public static ComboBox Combo<T>(IEnumerable<T> items, T selected, Action<T> changed, Func<T, string>? label = null)
        {
            var box = new ComboBox();
            int index = 0, i = 0;
            foreach (var item in items)
            {
                box.Items.Add(new ComboBoxItem { Content = label != null ? label(item) : item?.ToString(), Tag = item });
                if (EqualityComparer<T>.Default.Equals(item, selected)) index = i;
                i++;
            }

            box.SelectedIndex = box.Items.Count > 0 ? index : -1;
            box.SelectionChanged += (_, _) =>
            {
                if (box.SelectedItem is ComboBoxItem ci && ci.Tag is T t) changed(t);
            };
            return box;
        }

        public static CheckBox Switch(string label, bool value, Action<bool> changed)
        {
            var cb = new CheckBox { Content = label, IsChecked = value, Style = S("Switch"), Margin = new Thickness(0, 4, 0, 4) };
            cb.Click += (_, _) => changed(cb.IsChecked == true);
            return cb;
        }

        public static Button Button(string text, RoutedEventHandler click, bool primary = false, string? tip = null)
        {
            var b = new Button { Content = text, Style = S(primary ? "Btn.Primary" : "Btn"), Margin = new Thickness(0, 0, 6, 0), ToolTip = tip };
            b.Click += click;
            return b;
        }

        public static WrapPanel Buttons(params UIElement[] items)
        {
            var p = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
            foreach (var i in items)
            {
                if (i is FrameworkElement fe) fe.Margin = new Thickness(0, 0, 6, 6);
                p.Children.Add(i);
            }

            return p;
        }

        public static ToggleButton Chip(string text, bool on, RoutedEventHandler click)
        {
            var t = new ToggleButton { Content = text, IsChecked = on, Style = S("Chip"), Margin = new Thickness(0, 0, 4, 0) };
            t.Click += click;
            return t;
        }

        /// <summary>A themed modal window with a content panel and OK/Cancel buttons.</summary>
        public static Window MakeDialog(Window? owner, string title, double width, UIElement content, out Button ok, string okText = "Tamam", string? extraText = null, Action? extra = null, bool withCancel = true)
        {
            var w = new Window
            {
                Title = title,
                Owner = owner,
                Width = width,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                Background = B("B.Surface"),
                Foreground = B("B.Text")
            };
            RobotWin.Studio.Shell.WindowPlace.FitToScreen(w);
            var root = new DockPanel { Margin = new Thickness(20, 16, 20, 18) };
            Button? more = null;
            if (extraText != null && extra != null)
            {
                more = new Button { Content = extraText, Style = S("Btn.Danger") };
                more.Click += (_, _) => extra();
            }

            ok = new Button { Content = okText, Style = S("Btn.Primary"), IsDefault = true, Padding = new Thickness(14, 6, 14, 6) };
            // an information window has only its close button
            var buttons = RobotWin.Studio.Shell.ButtonRow.Of(new Thickness(0, 16, 0, 0), ok, more, withCancel ? RobotWin.Studio.Shell.ButtonRow.Cancel() : null);
            DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(buttons);
            root.Children.Add(content);
            w.Content = root;
            return w;
        }
    }
}
