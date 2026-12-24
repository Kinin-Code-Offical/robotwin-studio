using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace RobotWin.Studio.Editor
{
    /// <summary>A compiler message attached to a line of the source.</summary>
    public sealed class CodeDiagnostic
    {
        public CodeDiagnostic(int line, int column, bool isError, string message, string? file = null)
        {
            Line = line;
            Column = column;
            IsError = isError;
            Message = message;
            File = string.IsNullOrEmpty(file) ? "sketch.ino" : file!;
        }

        /// <summary>[code] The sketch file it is about ("sketch.ino" is the main one, "src/motor.cpp" …).</summary>
        public string File { get; }

        /// <summary>1-based line.</summary>
        public int Line { get; }

        public int Column { get; }
        public bool IsError { get; }
        public string Message { get; }
        public override string ToString() => $"{(IsError ? "Hata" : "Uyarı")} · {(File == "sketch.ino" ? string.Empty : File + " · ")}satır {Line}: {Message}";
    }

    /// <summary>
    /// Arduino/C++ source editor: a plain TextBox for editing (caret, selection,
    /// undo, clipboard, IME) with its glyphs made transparent, over a layer that
    /// draws the same text with syntax colours, plus a line-number gutter with
    /// error markers. Monospaced font so columns line up exactly.
    /// </summary>
    public sealed partial class CodeEditor : Grid
    {
        private readonly TextBox _box;
        private readonly HighlightLayer _layer;
        private readonly Gutter _gutter;
        private List<CodeDiagnostic> _diagnostics = new List<CodeDiagnostic>();

        public CodeEditor()
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
            ColumnDefinitions.Add(new ColumnDefinition());
            Background = new SolidColorBrush(Shell.CanvasColors.Paper);

            _box = new TextBox
            {
                AcceptsReturn = true,
                AcceptsTab = false,
                TextWrapping = TextWrapping.NoWrap,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                FontSize = 13.5,
                Foreground = Brushes.Transparent,
                CaretBrush = new SolidColorBrush(Shell.CanvasColors.Text),
                SelectionBrush = new SolidColorBrush(Shell.CanvasColors.Accent),
                SelectionOpacity = 0.3,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(6, 6, 6, 6),
                // The theme centres single-line inputs vertically; code starts at the top.
                VerticalContentAlignment = VerticalAlignment.Top,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                IsUndoEnabled = true,
                UndoLimit = 500
            };
            _box.Template = PlainTemplate();
            Shell.WhileShown.Theme(this, () =>
            {
                // [theme] the paper, the caret and the colours of the code follow the theme
                Background = new SolidColorBrush(Shell.CanvasColors.Paper);
                _box.CaretBrush = new SolidColorBrush(Shell.CanvasColors.Text);
                _box.SelectionBrush = new SolidColorBrush(Shell.CanvasColors.Accent);
                _layer?.InvalidateVisual();
                _gutter?.InvalidateVisual();
            });
            _layer = new HighlightLayer(this) { IsHitTestVisible = false };
            _gutter = new Gutter(this);
            SetColumn(_layer, 1);
            SetColumn(_box, 1);
            Children.Add(_gutter);
            Children.Add(_layer);
            Children.Add(_box);

            _box.TextChanged += (_, _) =>
            {
                FindTextChanged();   // [kod-bul-degistir] the open search counts again
                Redraw();
                TextChanged?.Invoke(this, EventArgs.Empty);
            };
            // [kod-bul-degistir] Ctrl+F, Ctrl+H, F3, Shift+F3, Esc: on the editor, so the find bar's boxes take them too
            PreviewKeyDown += (_, e) =>
            {
                if (!e.Handled && FindKey(e)) e.Handled = true;
            };
            _box.SelectionChanged += (_, _) => Redraw();
            _box.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => Redraw()));
            _box.PreviewKeyDown += OnKey;
            _box.PreviewTextInput += OnCloseBrace;
            _box.SizeChanged += (_, _) => Redraw();
            InitCompletion();   // [code] Editor/CodeEditor.Completion.cs
            // the TextBox's own menu was the system's (light in a dark theme, only cut, copy and paste): the editor's own,
            // its keys as the user set them
            _box.ContextMenu = new ContextMenu();
            _box.ContextMenuOpening += (_, _) => FillMenu(_box.ContextMenu);
        }

        private void FillMenu(ContextMenu menu)
        {
            menu.Items.Clear();
            string Keys(string id, string fallback) => Shell.Shortcuts.All.FirstOrDefault(c => c.Id == id)?.Keys ?? fallback;
            void Add(string header, string keys, Action click, bool enabled = true, bool ownFocus = false)
            {
                var m = new MenuItem { Header = header, InputGestureText = keys, IsEnabled = enabled };
                m.Click += (_, _) =>
                {
                    if (!ownFocus)
                    {
                        click();
                        _box.Focus();
                        return;
                    }

                    // the find bar takes the keys: after the menu has given them back to the code, not before
                    Dispatcher.BeginInvoke(click, System.Windows.Threading.DispatcherPriority.Input);
                };
                menu.Items.Add(m);
            }

            bool selected = _box.SelectionLength > 0;
            Add("Geri al", "Ctrl+Z", () => _box.Undo(), _box.CanUndo);
            Add("Yinele", "Ctrl+Y", () => _box.Redo(), _box.CanRedo);
            menu.Items.Add(new Separator());
            Add("Kes", "Ctrl+X", () => _box.Cut(), selected && !_box.IsReadOnly);
            Add("Kopyala", "Ctrl+C", () => _box.Copy(), selected);
            Add("Yapıştır", "Ctrl+V", () => _box.Paste(), !_box.IsReadOnly && Clipboard.ContainsText());
            Add("Tümünü seç", "Ctrl+A", () => _box.SelectAll());
            menu.Items.Add(new Separator());
            Add("Bul", Keys("kod.bul", "Ctrl+F"), () => OpenFind(false), ownFocus: true);
            Add("Bul ve değiştir", Keys("kod.degistir", "Ctrl+H"), () => OpenFind(true), !_box.IsReadOnly, ownFocus: true);
            menu.Items.Add(new Separator());
            Add("Yorum satırı yap / kaldır", "Ctrl+/", ToggleComment, !_box.IsReadOnly);
        }

        public event EventHandler? TextChanged;

        // ------------------------------------------------------------------ [debug] breakpoints and the stopped line

        private List<(int Line, bool Active)> _breakpoints = new List<(int, bool)>();
        private int _executionLine;

        /// <summary>A click in the line-number gutter (1-based line): the code page toggles a breakpoint there.</summary>
        public event Action<int>? GutterClicked;

        /// <summary>Breakpoint marks (1-based lines); an inactive one (no code there) is drawn hollow.</summary>
        public void SetBreakpoints(IEnumerable<(int Line, bool Active)> marks)
        {
            _breakpoints = marks.ToList();
            _gutter.InvalidateVisual();
        }

        /// <summary>The line a stopped program is at (1-based; 0 = none), marked with an arrow and a band.</summary>
        public int ExecutionLine
        {
            get => _executionLine;
            set
            {
                if (_executionLine == value) return;
                _executionLine = value;
                Redraw();
            }
        }

        /// <summary>Scrolls a line into view without moving the caret.</summary>
        public void RevealLine(int line)
        {
            if (line < 1) return;
            int count = _box.LineCount;
            if (count <= 0) return;
            int first = _box.GetFirstVisibleLineIndex(), last = _box.GetLastVisibleLineIndex();
            int index = Math.Min(count - 1, line - 1);
            if (first >= 0 && index >= first + 2 && index <= last - 2) return;
            _box.ScrollToLine(Math.Max(0, index - 6));
            Redraw();
        }

        public string Text
        {
            get => _box.Text;
            set
            {
                _box.Text = value ?? string.Empty;
                _box.CaretIndex = 0;
                _box.ScrollToHome();
            }
        }

        public bool IsReadOnly
        {
            get => _box.IsReadOnly;
            set => _box.IsReadOnly = value;
        }

        internal TextBox Box => _box;

        public IReadOnlyList<CodeDiagnostic> Diagnostics
        {
            get => _diagnostics;
            set
            {
                _diagnostics = value?.ToList() ?? new List<CodeDiagnostic>();
                Redraw();
            }
        }

        /// <summary>1-based caret line, counted from the text itself (valid before the TextBox has laid out).</summary>
        public int CaretLine
        {
            get
            {
                string text = _box.Text;
                int end = Math.Min(_box.CaretIndex, text.Length), line = 1;
                for (int i = 0; i < end; i++)
                {
                    if (text[i] == '\n') line++;
                }

                return line;
            }
        }

        public int CaretColumn
        {
            get
            {
                string text = _box.Text;
                int caret = Math.Min(_box.CaretIndex, text.Length);
                int lineStart = caret > 0 ? text.LastIndexOf('\n', caret - 1) + 1 : 0;
                return caret - lineStart + 1;
            }
        }

        public new void Focus() => _box.Focus();

        public void GoTo(int line, int column = 1)
        {
            line = Math.Max(1, Math.Min(line, Math.Max(1, _box.LineCount)));
            int start = _box.GetCharacterIndexFromLineIndex(line - 1);
            if (start < 0) return;
            int len = _box.GetLineLength(line - 1);
            _box.Focus();
            _box.CaretIndex = start + Math.Max(0, Math.Min(column - 1, len));
            double lh = _box.FontFamily.LineSpacing * _box.FontSize;
            _box.ScrollToVerticalOffset(Math.Max(0, (line - 1) * lh - _box.ActualHeight / 3));
            Redraw();
        }

        private bool _redrawQueued;

        /// <summary>Repaints after the TextBox has finished its own layout (line metrics are then valid).</summary>
        private void Redraw()
        {
            if (_redrawQueued) return;
            _redrawQueued = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _redrawQueued = false;
                _lines = null;
                _layer.InvalidateVisual();
                _gutter.InvalidateVisual();
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private string[]? _lines;

        /// <summary>Source split into lines (cached until the next edit).</summary>
        internal string[] Lines => _lines ??= _box.Text.Split('\n');

        private static ControlTemplate PlainTemplate()
        {
            var t = new ControlTemplate(typeof(TextBox));
            var sv = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
            sv.SetValue(ScrollViewer.FocusVisualStyleProperty, null);
            sv.SetValue(Control.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            t.VisualTree = sv;
            return t;
        }

        // ------------------------------------------------------------------ editing helpers

        private void OnKey(object sender, KeyEventArgs e)
        {
            var box = _box;
            if (CompletionKey(e)) return;   // [code] the completion list takes arrows, Enter, Tab, Esc while it is open
            if (e.Key == Key.Tab)
            {
                if (Keyboard.Modifiers == ModifierKeys.Shift) Outdent();
                else if (box.SelectionLength > 0 && box.SelectedText.Contains('\n')) IndentSelection();
                else box.SelectedText = "  ";
                if (box.SelectionLength > 0 && !box.SelectedText.Contains('\n')) box.Select(box.SelectionStart + box.SelectionLength, 0);
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
            {
                int line = box.GetLineIndexFromCharacterIndex(box.CaretIndex);
                int start = box.GetCharacterIndexFromLineIndex(line);
                string before = box.Text.Substring(start, box.CaretIndex - start);
                string indent = new string(before.TakeWhile(c => c == ' ' || c == '\t').ToArray());
                if (before.TrimEnd().EndsWith("{", StringComparison.Ordinal)) indent += "  ";
                Insert("\n" + indent);
                e.Handled = true;
                return;
            }

            if (e.Key == Key.OemQuestion && Keyboard.Modifiers == ModifierKeys.Control || e.Key == Key.Divide && Keyboard.Modifiers == ModifierKeys.Control
                || CtrlWithChar(e, '/'))   // the layout's own '/': Ctrl+Shift+7 on a Turkish keyboard (its '/' key place is 'ö')
            {
                ToggleComment();
                e.Handled = true;
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern short VkKeyScanW(char ch);

        /// <summary>Ctrl with the keys that type <paramref name="ch"/> on the keyboard layout in use (Shift+7 for '/' in Turkish Q).</summary>
        private static bool CtrlWithChar(KeyEventArgs e, char ch)
        {
            short scan = VkKeyScanW(ch);
            if (scan == -1) return false;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (KeyInterop.VirtualKeyFromKey(key) != (scan & 0xff)) return false;
            int shifts = (scan >> 8) & 0xff;
            if ((shifts & 6) != 0) return false;   // a character behind Ctrl or AltGr has no Ctrl chord of its own
            var want = ModifierKeys.Control | ((shifts & 1) != 0 ? ModifierKeys.Shift : ModifierKeys.None);
            return Keyboard.Modifiers == want;
        }

        /// <summary>
        /// '}' typed on a whitespace-only line pulls the indentation back one level. Taken from the typed character, not
        /// the key: on a Turkish keyboard '}' is AltGr+0, and the key it was bound to (Shift+]) is another character there.
        /// </summary>
        private void OnCloseBrace(object sender, TextCompositionEventArgs e)
        {
            var box = _box;
            if (e.Text != "}" || box.SelectionLength != 0) return;
            int line = box.GetLineIndexFromCharacterIndex(box.CaretIndex);
            int start = box.GetCharacterIndexFromLineIndex(line);
            if (line < 0 || start < 0) return;
            string before = box.Text.Substring(start, box.CaretIndex - start);
            if (before.Length < 2 || before.Trim().Length != 0) return;
            box.Select(box.CaretIndex - 2, 2);
            box.SelectedText = "}";
            box.Select(box.SelectionStart + 1, 0);
            e.Handled = true;
        }

        private void Insert(string text)
        {
            int at = _box.SelectionStart;
            _box.SelectedText = text;
            _box.Select(at + text.Length, 0);
        }

        private (int First, int Last) SelectedLines()
        {
            int a = _box.GetLineIndexFromCharacterIndex(_box.SelectionStart);
            int endChar = Math.Max(_box.SelectionStart, _box.SelectionStart + _box.SelectionLength - 1);
            int b = _box.GetLineIndexFromCharacterIndex(endChar);
            return (a, Math.Max(a, b));
        }

        private void EditLines(Func<string, string> change)
        {
            var (first, last) = SelectedLines();
            int start = _box.GetCharacterIndexFromLineIndex(first);
            int end = _box.GetCharacterIndexFromLineIndex(last) + _box.GetLineLength(last);
            string block = _box.Text.Substring(start, end - start);
            var lines = block.Split('\n');
            string result = string.Join("\n", lines.Select(l => l.Length == 0 || l == "\r" ? l : change(l)));
            _box.Select(start, end - start);
            _box.SelectedText = result;
            _box.Select(start, result.Length);
        }

        private void IndentSelection() => EditLines(l => "  " + l);

        private void Outdent() => EditLines(l => l.StartsWith("  ", StringComparison.Ordinal) ? l.Substring(2) : l.TrimStart(' '));

        private void ToggleComment()
        {
            var (first, last) = SelectedLines();
            bool allCommented = true;
            for (int i = first; i <= last; i++)
            {
                string line = _box.GetLineText(i);
                if (line.Trim().Length > 0 && !line.TrimStart().StartsWith("//", StringComparison.Ordinal)) allCommented = false;
            }

            if (_box.SelectionLength == 0)
            {
                int start = _box.GetCharacterIndexFromLineIndex(first);
                _box.Select(start, _box.GetLineLength(first));
            }

            EditLines(l =>
            {
                if (!allCommented) return "// " + l;
                int i = l.IndexOf("//", StringComparison.Ordinal);
                if (i < 0) return l;
                int cut = i + 2 < l.Length && l[i + 2] == ' ' ? 3 : 2;
                return l.Remove(i, cut);
            });
        }

        // ------------------------------------------------------------------ layout helpers

        /// <summary>
        /// Where line 0 starts (may be above the view when scrolled), the line height
        /// and the character advance, in TextBox coordinates.
        /// </summary>
        internal (Point Origin, double LineHeight, double CharWidth, int First, int Last) Metrics()
        {
            var tf = new Typeface(_box.FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            var ft = new FormattedText("M", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, _box.FontSize, Brushes.White,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            double lh = _box.FontFamily.LineSpacing * _box.FontSize;
            int lineCount = Lines.Length;
            int first = Math.Max(0, _box.GetFirstVisibleLineIndex());
            first = Math.Min(first, Math.Max(0, lineCount - 1));
            Point origin;
            int firstChar = first < _box.LineCount ? _box.GetCharacterIndexFromLineIndex(first) : -1;
            var r = firstChar >= 0 ? _box.GetRectFromCharacterIndex(firstChar) : Rect.Empty;
            if (!r.IsEmpty && !double.IsInfinity(r.Top) && !double.IsNaN(r.Top))
            {
                origin = new Point(r.Left, r.Top - first * lh);
            }
            else
            {
                origin = new Point(_box.Padding.Left + 2 - _box.HorizontalOffset, _box.Padding.Top - _box.VerticalOffset);
            }

            int visible = (int)Math.Ceiling(Math.Max(0, _box.ActualHeight) / lh) + 1;
            int last = Math.Min(lineCount - 1, first + visible);
            return (origin, lh, ft.WidthIncludingTrailingWhitespace, first, last);
        }

        // ------------------------------------------------------------------ syntax colouring

        private sealed class HighlightLayer : FrameworkElement
        {
            private readonly CodeEditor _owner;

            public HighlightLayer(CodeEditor owner)
            {
                _owner = owner;
            }

            protected override void OnRender(DrawingContext dc)
            {
                var box = _owner._box;
                dc.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight)));
                if (box.ActualWidth <= 0)
                {
                    dc.Pop();
                    return;
                }

                var (origin, lh, cw, first, last) = _owner.Metrics();
                var lines = _owner.Lines;

                // Current line and error lines
                int caretLine = box.GetLineIndexFromCharacterIndex(box.CaretIndex);
                if (caretLine >= first && caretLine <= last && box.SelectionLength == 0)
                {
                    dc.DrawRectangle(new SolidColorBrush(Shell.CanvasColors.CodeLine), null, new Rect(0, origin.Y + caretLine * lh, ActualWidth, lh));
                }

                // [debug] the line a stopped program is about to run
                int exec = _owner._executionLine - 1;
                if (exec >= first && exec <= last)
                {
                    dc.DrawRectangle(new SolidColorBrush(Shell.CanvasColors.RunningLine), null, new Rect(0, origin.Y + exec * lh, ActualWidth, lh));
                }

                foreach (var d in _owner._diagnostics)
                {
                    int li = d.Line - 1;
                    if (li < first || li > last) continue;
                    var color = d.IsError ? Shell.CanvasColors.ErrorLine : Shell.CanvasColors.WarningLine;
                    dc.DrawRectangle(new SolidColorBrush(color), null, new Rect(0, origin.Y + li * lh, ActualWidth, lh));
                }

                _owner.DrawMatches(dc, origin, lh, cw, first, last, ActualWidth, ActualHeight);   // [kod-bul-degistir]

                var typeface = new Typeface(box.FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
                double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
                int firstIndex = 0;
                for (int k = 0; k < first && k < lines.Length; k++) firstIndex += lines[k].Length + 1;
                bool inBlock = CppLexer.BlockCommentStateBefore(box.Text, firstIndex);
                for (int i = first; i <= last && i < lines.Length; i++)
                {
                    string line = lines[i].TrimEnd('\r');
                    if (line.Length == 0) continue;
                    var ft = new FormattedText(line, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, box.FontSize, CppLexer.Default, dip);
                    foreach (var (start, length, brush) in CppLexer.Tokens(line, ref inBlock)) ft.SetForegroundBrush(brush, start, length);
                    dc.DrawText(ft, new Point(origin.X, origin.Y + i * lh + (lh - ft.Height) / 2));
                }

                // Squiggle under the reported column
                foreach (var d in _owner._diagnostics.Where(x => x.Column > 0))
                {
                    int li = d.Line - 1;
                    if (li < first || li > last) continue;
                    double x0 = origin.X + (d.Column - 1) * cw, y = origin.Y + (li + 1) * lh - 2;
                    var pen = new Pen(new SolidColorBrush(d.IsError ? Color.FromRgb(0xE5, 0x48, 0x4D) : Color.FromRgb(0xD4, 0xA8, 0x4B)), 1);
                    var geo = new StreamGeometry();
                    using (var g = geo.Open())
                    {
                        g.BeginFigure(new Point(x0, y), false, false);
                        for (int k = 1; k <= 12; k++) g.LineTo(new Point(x0 + k * 2.5, y + (k % 2 == 0 ? 0 : 2)), true, false);
                    }

                    dc.DrawGeometry(null, pen, geo);
                }

                dc.Pop();
            }
        }

        private sealed class Gutter : FrameworkElement
        {
            private readonly CodeEditor _owner;

            public Gutter(CodeEditor owner)
            {
                _owner = owner;
                ClipToBounds = true;
                Cursor = System.Windows.Input.Cursors.Hand;
                ToolTip = "Kesme noktası";
            }

            protected override void OnMouseLeftButtonDown(System.Windows.Input.MouseButtonEventArgs e)
            {
                base.OnMouseLeftButtonDown(e);
                var (origin, lh, _, _, _) = _owner.Metrics();
                if (lh <= 0) return;
                int line = (int)Math.Floor((e.GetPosition(this).Y - origin.Y) / lh) + 1;
                if (line < 1 || line > _owner.Lines.Length) return;
                _owner.GutterClicked?.Invoke(line);
                e.Handled = true;
            }

            protected override void OnRender(DrawingContext dc)
            {
                dc.DrawRectangle(new SolidColorBrush(Shell.CanvasColors.Paper), null, new Rect(0, 0, ActualWidth, ActualHeight));
                dc.DrawLine(new Pen(new SolidColorBrush(Shell.CanvasColors.GutterBorder), 1), new Point(ActualWidth - 0.5, 0), new Point(ActualWidth - 0.5, ActualHeight));
                var box = _owner._box;
                var (origin, lh, _, first, last) = _owner.Metrics();
                int caret = box.GetLineIndexFromCharacterIndex(box.CaretIndex);
                var tf = new Typeface(box.FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
                double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
                var errors = _owner._diagnostics.GroupBy(d => d.Line).ToDictionary(g => g.Key, g => g.Any(x => x.IsError));
                var marks = _owner._breakpoints.GroupBy(b => b.Line).ToDictionary(g => g.Key, g => g.Any(x => x.Active));
                var red = new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D));
                for (int i = first; i <= last; i++)
                {
                    double y = origin.Y + i * lh;
                    var brush = i == caret ? new SolidColorBrush(Shell.CanvasColors.GutterCurrent) : new SolidColorBrush(Shell.CanvasColors.GutterText);
                    var ft = new FormattedText((i + 1).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, box.FontSize * 0.9, brush, dip);
                    dc.DrawText(ft, new Point(ActualWidth - 10 - ft.Width, y + (lh - ft.Height) / 2));
                    if (marks.TryGetValue(i + 1, out bool active))
                    {
                        // [debug] a breakpoint: filled where the program can stop, a ring where the line has no code
                        if (active) dc.DrawEllipse(red, null, new Point(10, y + lh / 2), 5, 5);
                        else dc.DrawEllipse(null, new Pen(red, 1.5), new Point(10, y + lh / 2), 4.25, 4.25);
                    }
                    else if (errors.TryGetValue(i + 1, out bool isError))
                    {
                        var c = isError ? Color.FromRgb(0xE5, 0x48, 0x4D) : Color.FromRgb(0xD4, 0xA8, 0x4B);
                        dc.DrawEllipse(new SolidColorBrush(c), null, new Point(8, y + lh / 2), 3.5, 3.5);
                    }

                    if (i + 1 == _owner._executionLine)
                    {
                        // [debug] the stopped program's line: a yellow arrow over the mark
                        double cy = y + lh / 2;
                        var arrow = new StreamGeometry();
                        using (var g = arrow.Open())
                        {
                            g.BeginFigure(new Point(3, cy - 4), true, true);
                            g.LineTo(new Point(10, cy - 4), true, false);
                            g.LineTo(new Point(16, cy), true, false);
                            g.LineTo(new Point(10, cy + 4), true, false);
                            g.LineTo(new Point(3, cy + 4), true, false);
                        }

                        dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(0xF2, 0xC1, 0x4B)), new Pen(new SolidColorBrush(Shell.CanvasColors.Paper), 1), arrow);
                    }
                }
            }
        }
    }

    /// <summary>Tiny C/C++/Arduino tokenizer for colouring (keywords, types, API, literals, comments, preprocessor).</summary>
    public static class CppLexer
    {
        private static SolidColorBrush B(uint rgb)
        {
            var b = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
            b.Freeze();
            return b;
        }

        // [theme] Two sets of syntax colours: the dark one, and one for light themes with the same roles in darker, still
        // distinct tones (keyword purple, type blue, API teal, constant and number orange, string green, comment grey).
        private static readonly SolidColorBrush[] DarkSet =
            { B(0xD8D8DE), B(0xC792EA), B(0x6E9BFF), B(0x5BC0BE), B(0xE5A06B), B(0xE5A06B), B(0x9CCC65), B(0x6C6C74), B(0xD4A84B) };

        private static readonly SolidColorBrush[] LightSet =
            { B(0x24292F), B(0x8250DF), B(0x0550AE), B(0x0F7173), B(0xB35900), B(0xB35900), B(0x2E7D32), B(0x8A8A92), B(0x9A6700) };

        private static SolidColorBrush[]? _set;
        private static (Color, Color, bool) _setFor;

        /// <summary>[kontrast-tam] The theme's set, each colour as far from the page and the caret's line as small text needs.</summary>
        private static SolidColorBrush[] Set
        {
            get
            {
                var now = (Shell.CanvasColors.Paper, Shell.CanvasColors.CodeLine, Shell.CanvasColors.Light);
                if (_set == null || _setFor != now)
                {
                    _set = Array.ConvertAll(now.Light ? LightSet : DarkSet, b =>
                    {
                        var c = new SolidColorBrush(Shell.CanvasColors.OnCode(b.Color));
                        c.Freeze();
                        return c;
                    });
                    _setFor = now;
                }

                return _set;
            }
        }

        public static SolidColorBrush Default => Set[0];
        private static SolidColorBrush Keyword => Set[1];
        private static SolidColorBrush Type => Set[2];
        private static SolidColorBrush Api => Set[3];
        private static SolidColorBrush Constant => Set[4];
        private static SolidColorBrush Number => Set[5];
        private static SolidColorBrush Str => Set[6];
        private static SolidColorBrush Comment => Set[7];
        private static SolidColorBrush Preproc => Set[8];

        private static readonly HashSet<string> Keywords = new HashSet<string>
        {
            "if", "else", "for", "while", "do", "switch", "case", "break", "continue", "return", "default", "goto", "sizeof",
            "new", "delete", "class", "struct", "enum", "union", "public", "private", "protected", "virtual", "override",
            "template", "typename", "namespace", "using", "operator", "this", "typedef", "static", "const", "volatile",
            "extern", "inline", "constexpr", "auto", "register", "PROGMEM"
        };

        private static readonly HashSet<string> Types = new HashSet<string>
        {
            "void", "int", "long", "short", "float", "double", "char", "bool", "boolean", "byte", "word", "unsigned", "signed",
            "uint8_t", "uint16_t", "uint32_t", "uint64_t", "int8_t", "int16_t", "int32_t", "int64_t", "size_t", "String",
            "Servo", "TwoWire", "HardwareSerial", "Print", "Stream", "WiFiClass", "File"
        };

        private static readonly HashSet<string> ApiNames = new HashSet<string>
        {
            "setup", "loop", "pinMode", "digitalWrite", "digitalRead", "analogRead", "analogWrite", "analogReference",
            "delay", "delayMicroseconds", "millis", "micros", "pulseIn", "pulseInLong", "shiftOut", "shiftIn", "tone", "noTone",
            "attachInterrupt", "detachInterrupt", "digitalPinToInterrupt", "interrupts", "noInterrupts", "map", "constrain",
            "min", "max", "abs", "pow", "sqrt", "sin", "cos", "random", "randomSeed", "bitRead", "bitWrite", "bitSet", "bitClear",
            "highByte", "lowByte", "Serial", "Serial1", "Serial2", "Wire", "SPI", "EEPROM", "WiFi", "ESP", "ledcSetup",
            "ledcAttachPin", "ledcWrite", "ledcAttach", "dacWrite", "touchRead", "begin", "print", "println", "printf",
            "available", "read", "write", "beginTransmission", "endTransmission", "requestFrom", "attach", "snprintf", "memset", "memcpy"
        };

        private static readonly HashSet<string> Constants = new HashSet<string>
        {
            "HIGH", "LOW", "INPUT", "OUTPUT", "INPUT_PULLUP", "INPUT_PULLDOWN", "LED_BUILTIN", "true", "false", "NULL", "nullptr",
            "RISING", "FALLING", "CHANGE", "A0", "A1", "A2", "A3", "A4", "A5", "A6", "A7", "DEC", "HEX", "BIN", "OCT", "F"
        };

        /// <summary>Whether position <paramref name="index"/> lies inside a /* … */ comment.</summary>
        public static bool BlockCommentStateBefore(string text, int index)
        {
            bool inBlock = false, inString = false, inLine = false;
            char quote = '"';
            for (int i = 0; i < index && i < text.Length; i++)
            {
                char c = text[i];
                char n = i + 1 < text.Length ? text[i + 1] : '\0';
                if (inLine)
                {
                    if (c == '\n') inLine = false;
                    continue;
                }

                if (inBlock)
                {
                    if (c == '*' && n == '/')
                    {
                        inBlock = false;
                        i++;
                    }

                    continue;
                }

                if (inString)
                {
                    if (c == '\\') i++;
                    else if (c == quote || c == '\n') inString = false;
                    continue;
                }

                if (c == '/' && n == '/') inLine = true;
                else if (c == '/' && n == '*')
                {
                    inBlock = true;
                    i++;
                }
                else if (c == '"' || c == '\'')
                {
                    inString = true;
                    quote = c;
                }
            }

            return inBlock;
        }

        public static IEnumerable<(int Start, int Length, Brush Brush)> Tokens(string line, ref bool inBlock)
        {
            var result = new List<(int, int, Brush)>();
            int i = 0;
            if (inBlock)
            {
                int end = line.IndexOf("*/", StringComparison.Ordinal);
                if (end < 0)
                {
                    result.Add((0, line.Length, Comment));
                    return result;
                }

                result.Add((0, end + 2, Comment));
                i = end + 2;
                inBlock = false;
            }

            string trimmed = line.TrimStart();
            if (trimmed.StartsWith("#", StringComparison.Ordinal))
            {
                int start = line.Length - trimmed.Length;
                int word = start + 1;
                while (word < line.Length && char.IsLetter(line[word])) word++;
                result.Add((start, word - start, Preproc));
                i = Math.Max(i, word);
            }

            while (i < line.Length)
            {
                char c = line[i];
                if (c == '/' && i + 1 < line.Length && line[i + 1] == '/')
                {
                    result.Add((i, line.Length - i, Comment));
                    break;
                }

                if (c == '/' && i + 1 < line.Length && line[i + 1] == '*')
                {
                    int end = line.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    if (end < 0)
                    {
                        result.Add((i, line.Length - i, Comment));
                        inBlock = true;
                        break;
                    }

                    result.Add((i, end + 2 - i, Comment));
                    i = end + 2;
                    continue;
                }

                if (c == '"' || c == '\'' || c == '<' && trimmed.StartsWith("#include", StringComparison.Ordinal))
                {
                    char close = c == '<' ? '>' : c;
                    int j = i + 1;
                    while (j < line.Length && line[j] != close)
                    {
                        if (line[j] == '\\') j++;
                        j++;
                    }

                    int len = Math.Min(line.Length, j + 1) - i;
                    result.Add((i, len, Str));
                    i += len;
                    continue;
                }

                if (char.IsDigit(c) || c == '.' && i + 1 < line.Length && char.IsDigit(line[i + 1]))
                {
                    int j = i + 1;
                    while (j < line.Length && (char.IsLetterOrDigit(line[j]) || line[j] == '.' || line[j] == '\'')) j++;
                    result.Add((i, j - i, Number));
                    i = j;
                    continue;
                }

                if (char.IsLetter(c) || c == '_')
                {
                    int j = i + 1;
                    while (j < line.Length && (char.IsLetterOrDigit(line[j]) || line[j] == '_')) j++;
                    string w = line.Substring(i, j - i);
                    Brush? b = Keywords.Contains(w) ? Keyword : Types.Contains(w) ? Type : Constants.Contains(w) ? Constant : ApiNames.Contains(w) ? Api : null;
                    if (b != null) result.Add((i, j - i, b));
                    i = j;
                    continue;
                }

                i++;
            }

            return result;
        }
    }
}
