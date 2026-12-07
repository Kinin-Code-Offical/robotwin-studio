using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Editor
{
    /// <summary>
    /// [kod-bul-degistir] Find and replace in the open file (docs/gelistirici/tasarim/kod-bul-degistir.md): a thin bar at the
    /// editor's top right; Ctrl+F finds, Ctrl+H replaces too, F3 / Shift+F3 the next and previous match (the last search, with
    /// the bar closed too), Esc closes it. Every match is filled under the code, the current one darker, and marked along the
    /// right edge; the search itself is <see cref="CodeSearch"/>.
    /// </summary>
    public sealed partial class CodeEditor
    {
        private Border? _findBar;
        private TextBox? _findBox, _replaceBox;
        private ToggleButton? _caseToggle, _wordToggle, _regexToggle;
        private TextBlock? _findCount;
        private FrameworkElement? _replaceRow;
        private DispatcherTimer? _findTimer;
        private List<(int Start, int Length)> _matches = new List<(int, int)>();
        private int _current = -1;
        private bool _matchesCut;

        private CodeQuery Query => new CodeQuery(_findBox?.Text ?? string.Empty, _caseToggle?.IsChecked == true, _wordToggle?.IsChecked == true, _regexToggle?.IsChecked == true);

        private bool FindOpen => _findBar?.Visibility == Visibility.Visible;

        /// <summary>Ctrl+F / Ctrl+H / F3 / Shift+F3 / Esc, as the user may have moved them (Settings › Shortcuts).</summary>
        private bool FindKey(KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            var mods = Keyboard.Modifiers;
            if (!Shortcuts.Translate(PageShortcuts.Code, ref key, ref mods)) return false;
            if (key == Key.F && mods == ModifierKeys.Control) return OpenFind(false);
            if (key == Key.H && mods == ModifierKeys.Control) return OpenFind(true);
            if (key == Key.F3 && (mods == ModifierKeys.None || mods == ModifierKeys.Shift))
            {
                if (string.IsNullOrEmpty(_findBox?.Text)) return OpenFind(false);
                Step(mods == ModifierKeys.Shift);
                return true;
            }

            if (key == Key.Escape && FindOpen && mods == ModifierKeys.None && !_listPopup.IsOpen && !_sigPopup.IsOpen)   // an open list closes first
            {
                CloseFind();
                return true;
            }

            return false;
        }

        private bool OpenFind(bool replace)
        {
            BuildFindBar();
            _findBar!.Visibility = Visibility.Visible;
            _replaceRow!.Visibility = replace ? Visibility.Visible : Visibility.Collapsed;
            // a selection on one line is what is looked for
            string selected = _box.SelectedText;
            if (selected.Length > 0 && selected.IndexOf('\n') < 0) _findBox!.Text = selected;
            _findBox!.Focus();
            _findBox.SelectAll();
            Recount(true);
            return true;
        }

        private void CloseFind()
        {
            if (_findBar == null) return;
            _findBar.Visibility = Visibility.Collapsed;
            _matches.Clear();
            _current = -1;
            Redraw();
            _box.Focus();
        }

        private void BuildFindBar()
        {
            if (_findBar != null) return;
            ToggleButton Toggle(string text, string tip)
            {
                var t = new ToggleButton { Content = text, ToolTip = Lang.T(tip), MinWidth = 26, Height = 24, Margin = new Thickness(2, 0, 0, 0), Padding = new Thickness(4, 0, 4, 0), FontFamily = new FontFamily("Cascadia Mono, Consolas") };
                t.SetResourceReference(StyleProperty, "Toggle.Tool");
                t.Click += (_, _) => Recount(true);
                return t;
            }

            Button IconButton(string icon, string tip, Action act)
            {
                var b = new Button { ToolTip = Lang.T(tip), Width = 24, Height = 24, Margin = new Thickness(2, 0, 0, 0), Content = new Theme.Icon { Data = (Geometry)FindResource(icon), Size = 12 } };
                b.SetResourceReference(StyleProperty, "Btn.Icon");
                b.Click += (_, _) => act();
                return b;
            }

            Button TextButton(string text, Action act)
            {
                var b = new Button { Content = Lang.T(text), Height = 24, Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(8, 0, 8, 0) };
                b.SetResourceReference(StyleProperty, "Btn.Ghost");
                b.Click += (_, _) => act();
                return b;
            }

            _findBox = new TextBox { Width = 200, Height = 24, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = Lang.T("Bul (Ctrl+F)") };
            _findBox.TextChanged += (_, _) => Recount(true);
            _findBox.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    Step(Keyboard.Modifiers == ModifierKeys.Shift);
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    CloseFind();
                    e.Handled = true;
                }
            };
            _caseToggle = Toggle("Aa", "Büyük/küçük harf");
            _wordToggle = Toggle("ab", "Tam sözcük");
            _regexToggle = Toggle(".*", "Düzenli ifade");
            _findCount = new TextBlock { MinWidth = 56, Margin = new Thickness(8, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right, Typography = { NumeralAlignment = FontNumeralAlignment.Tabular } };
            _findCount.SetResourceReference(TextBlock.ForegroundProperty, "B.TextSecondary");

            var findRow = new StackPanel { Orientation = Orientation.Horizontal };
            findRow.Children.Add(_findBox);
            findRow.Children.Add(_caseToggle);
            findRow.Children.Add(_wordToggle);
            findRow.Children.Add(_regexToggle);
            findRow.Children.Add(_findCount);
            findRow.Children.Add(IconButton("I.ChevronUp", "Önceki (Shift+F3)", () => Step(true)));
            findRow.Children.Add(IconButton("I.ChevronDown", "Sonraki (F3)", () => Step(false)));
            findRow.Children.Add(IconButton("I.Close", "Kapat (Esc)", CloseFind));

            _replaceBox = new TextBox { Width = 200, Height = 24, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = Lang.T("Değiştir (Ctrl+H)") };
            _replaceBox.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    ReplaceCurrent();
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    CloseFind();
                    e.Handled = true;
                }
            };
            var replaceRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            replaceRow.Children.Add(_replaceBox);
            replaceRow.Children.Add(TextButton("Değiştir", ReplaceCurrent));
            replaceRow.Children.Add(TextButton("Tümünü değiştir", ReplaceAll));
            _replaceRow = replaceRow;

            var rows = new StackPanel();
            rows.Children.Add(findRow);
            rows.Children.Add(replaceRow);
            _findBar = new Border
            {
                Child = rows,
                Padding = new Thickness(6),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 4, 22, 0),   // clear of the code's scroll bar
                Visibility = Visibility.Collapsed,
            };
            _findBar.SetResourceReference(Border.BackgroundProperty, "B.Raised");
            _findBar.SetResourceReference(Border.BorderBrushProperty, "B.Border");
            Panel.SetZIndex(_findBar, 10);
            SetColumn(_findBar, 1);
            Children.Add(_findBar);
            _findTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            _findTimer.Tick += (_, _) =>
            {
                _findTimer.Stop();
                Recount(false);
            };
        }

        /// <summary>The code changed while the bar is open: the matches are counted again a moment later (typing stays quick).</summary>
        private void FindTextChanged()
        {
            if (!FindOpen || _findTimer == null) return;
            _findTimer.Stop();
            _findTimer.Start();
        }

        /// <summary>The matches of the search now; <paramref name="jump"/> goes to the first one at or after the caret.</summary>
        private void Recount(bool jump)
        {
            if (_findBox == null) return;
            _matches = CodeSearch.Find(_box.Text, Query, out _matchesCut, out var error);
            bool bad = error != null;
            if (bad) _findBox.SetResourceReference(Control.BorderBrushProperty, "B.Warning");
            else _findBox.ClearValue(Control.BorderBrushProperty);
            _findBox.ToolTip = Lang.T(bad ? "Geçersiz düzenli ifade" : "Bul (Ctrl+F)");
            if (jump)
            {
                _current = CodeSearch.Next(_matches, _box.SelectionStart, false);
                if (_current >= 0) Reveal(_matches[_current]);
            }
            else if (_current >= _matches.Count) _current = _matches.Count - 1;

            ShowCount();
            Redraw();
        }

        private void ShowCount()
        {
            if (_findCount == null) return;
            var culture = CultureInfo.CurrentCulture;
            string total = _matches.Count.ToString("N0", culture) + (_matchesCut ? "+" : string.Empty);
            _findCount.Text = _matches.Count == 0 ? "0" : (_current + 1).ToString(culture) + " / " + total;
            if (_matches.Count == 0 && !string.IsNullOrEmpty(_findBox?.Text)) _findCount.SetResourceReference(TextBlock.ForegroundProperty, "B.Warning");
            else _findCount.SetResourceReference(TextBlock.ForegroundProperty, "B.TextSecondary");
        }

        /// <summary>The next (or previous) match from the caret, wrapping round.</summary>
        private void Step(bool back)
        {
            if (_findBox == null) return;
            if (_matches.Count == 0) Recount(false);
            if (_matches.Count == 0) return;
            int from = back ? _box.SelectionStart : _box.SelectionStart + Math.Max(1, _box.SelectionLength);
            _current = CodeSearch.Next(_matches, from, back);
            Reveal(_matches[_current]);
            ShowCount();
            Redraw();
        }

        /// <summary>The match selected in the code and scrolled into view (the find box keeps the keyboard).</summary>
        private void Reveal((int Start, int Length) m)
        {
            _box.Select(m.Start, m.Length);
            int line = _box.GetLineIndexFromCharacterIndex(m.Start);
            if (line >= 0) RevealLine(line + 1);
        }

        private void ReplaceCurrent()
        {
            if (_replaceBox == null || _box.IsReadOnly) return;
            if (_matches.Count == 0) Recount(true);
            if (_current < 0 || _current >= _matches.Count) return;
            var m = _matches[_current];
            string with = CodeSearch.Replacement(_box.Text, m, Query, _replaceBox.Text);
            _box.Select(m.Start, m.Length);
            _box.SelectedText = with;   // one undo step
            _box.Select(m.Start + with.Length, 0);
            Recount(false);
            if (_matches.Count > 0) Step(false);
        }

        private void ReplaceAll()
        {
            if (_replaceBox == null || _box.IsReadOnly) return;
            var (text, count) = CodeSearch.ReplaceAll(_box.Text, Query, _replaceBox.Text);
            if (count == 0) return;
            int caret = Math.Min(_box.CaretIndex, text.Length);
            _box.BeginChange();   // all of them one undo step
            _box.SelectAll();
            _box.SelectedText = text;
            _box.EndChange();
            _box.Select(caret, 0);
            Workspace.Current.Status = Lang.T($"{count} değiştirildi");
            Recount(false);
        }

        /// <summary>Under the code: every match filled, the current one darker; along the right edge, where they are in the file.</summary>
        private void DrawMatches(DrawingContext dc, Point origin, double lh, double cw, int first, int last, double width, double height)
        {
            if (!FindOpen || _matches.Count == 0) return;
            var accent = Shell.CanvasColors.Accent;
            var all = new SolidColorBrush(Color.FromArgb(0x48, accent.R, accent.G, accent.B));
            var now = new SolidColorBrush(Color.FromArgb(0xA0, accent.R, accent.G, accent.B));
            var mark = new SolidColorBrush(Color.FromArgb(0xC0, accent.R, accent.G, accent.B));
            int lines = Math.Max(1, _box.LineCount);
            for (int i = 0; i < _matches.Count; i++)
            {
                var (start, length) = _matches[i];
                int line = _box.GetLineIndexFromCharacterIndex(start);
                if (line < 0) continue;
                // where it is in the file, on the right edge
                dc.DrawRectangle(mark, null, new Rect(width - 4, height * line / lines, 4, 2));
                if (line < first || line > last) continue;
                int column = start - _box.GetCharacterIndexFromLineIndex(line);
                int onLine = Math.Min(length, Math.Max(1, _box.GetLineLength(line) - column));
                dc.DrawRectangle(i == _current ? now : all, null, new Rect(origin.X + column * cw, origin.Y + line * lh, onLine * cw, lh));
            }
        }
    }
}
