using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using RobotTwin.CoreSim.Industrial;

namespace RobotWin.Studio.Pages
{
    /// <summary>[plc] The ladder editor in a window of its own (the PLC's inspector opens it): <see cref="LadderEditor"/> with Save and Close.</summary>
    public sealed class LadderWindow : Window
    {
        private readonly LadderEditor _editor;
        internal LadderEditor Editor => _editor;

        public LadderWindow(LdProgram ladder, Action<LdProgram> save, Func<string, double>? live, string title,
            Func<(string Text, string Kind)>? status = null, Action? restart = null)
        {
            Title = "Merdiven diyagramı — " + title;
            Width = 1180;
            Height = 820;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Shell.WindowPlace.Keep(this, "ladder");
            Background = (Brush)Application.Current.FindResource("B.Surface");
            Foreground = (Brush)Application.Current.FindResource("B.Text");
            _editor = new LadderEditor(ladder, live, embedded: false) { SaveRequested = save, CloseRequested = Close, Status = status, Restart = restart };
            Content = _editor;
            // [k4-k5] closing with unsaved changes asks, as the other editors do
            Closing += (_, e) =>
            {
                if (!_editor.Dirty) return;
                int r = RobotWin.Studio.Shell.Dialog.Show(this, "Kaydedilmemiş merdiven", $"'{title}' merdivenindeki değişiklikler kaydedilsin mi?", "Kaydet", "Kaydetme", "Vazgeç");
                if (r == 0) _editor.SaveNow();
                else if (r != 1) e.Cancel = true;
            };
        }
    }

    /// <summary>
    /// [plc] The ladder editor: the PLC's variables on the left, its rungs as grids in the middle (seven columns of contacts and
    /// blocks, the coils on the right, rows for parallel branches joined by vertical links), the selected cell's operand
    /// below. The program is checked as it is drawn; while the world runs, the contacts and coils that pass power are lit.
    /// Embedded in the PLC workspace (World/PlcWorkspace.cs) it leaves the variables, the check and saving to the workspace.
    /// </summary>
    public sealed class LadderEditor : DockPanel
    {
        private const int LogicColumns = LdProgram.CoilColumn, CoilColumn = LdProgram.CoilColumn;
        private const double CellW = 96, CellH = 56, Rail = 14;

        private readonly LdProgram _ladder;
        private readonly Func<string, double>? _live;   // a running PLC's variable values, by name
        private readonly bool _embedded;
        private readonly TextBox _declarations;
        private readonly StackPanel _rungs = new StackPanel();
        private readonly TextBlock _check = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        private readonly TextBox _operand = new TextBox { Width = 150 };
        private readonly TextBox _param = new TextBox { Width = 110 };
        private readonly TextBox _reset = new TextBox { Width = 110 };
        private readonly TextBlock _selectedText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        private readonly TextBox _generated = new TextBox { IsReadOnly = true, AcceptsReturn = true, Height = 150, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        private readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        private (int Rung, int Row, int Col)? _selected;

        // [b50-kucuk-duzenleyiciler] a rung picked by its heading, and what the common keys and the right-click menu do on it
        // or on the picked cell; the arrow keys go from cell to cell and from rung to rung
        private const string CellFormat = "RobotWin.Ladder.Cell", RungFormat = "RobotWin.Ladder.Rung";
        private int? _rung;
        private readonly List<(string Text, LdKind Kind)> _elements = new List<(string, LdKind)>();
        private FrameworkElement? _spot;   // the picked cell or heading as drawn, for the keyboard
        internal Shell.EditCommands Commands { get; }
        private bool _loading;
        private readonly List<StackPanel> _rungPanels = new List<StackPanel>();
        private string _litKey = string.Empty;
        private bool _powerless;   // [u16-k18] a PLC in STOP or FAULT: nothing in its rungs passes power

        // [u16-k18] the PLC's state over the rungs: RUN, STOP or FAULT with its reason, and a restart
        private readonly Border _band = new Border { Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(10, 6, 10, 2), CornerRadius = new CornerRadius(3), Visibility = Visibility.Collapsed };
        private readonly Ellipse _stateDot = new Ellipse { Width = 9, Height = 9, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _stateText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        private readonly Button _restartButton = new Button { Content = "Yeniden başlat", ToolTip = null, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(10, 0, 0, 0), Visibility = Visibility.Collapsed };

        /// <summary>[u16-k18] The PLC's state while the world runs: a text and its kind (run, stop, fault, idle).</summary>
        public Func<(string Text, string Kind)>? Status { get; set; }

        /// <summary>[u16-k18] Restarts the PLC (STOP → RUN, its fault cleared).</summary>
        public Action? Restart { get; set; }

        /// <summary>Save and load into the PLC (the window's button); the workspace saves on its own.</summary>
        public Action<LdProgram>? SaveRequested { get; set; }

        public Action? CloseRequested { get; set; }

        /// <summary>[plc-workspace] The ladder or its variables changed (to mark the workspace unsaved and check it again).</summary>
        public event Action? Changed;

        /// <summary>[plc-workspace] The program as drawn.</summary>
        public LdProgram Ladder => _ladder;

        // [k4-k5] Undo and redo: every change (a cell, a rung, a comment, the variables) is a state of the whole ladder;
        // typing within a moment is one step. Ctrl+Z / Ctrl+Y outside a text box, and the toolbar's arrows.
        private readonly List<string> _history = new List<string>();
        private int _at = -1;
        private bool _restoring;
        private DateTime _lastRecord = DateTime.MinValue;
        private string _saved = string.Empty;

        private string Current()
        {
            if (_declarations != null) _ladder.Declarations = _declarations.Text.Replace("\r", string.Empty);
            return _ladder.Save();
        }

        /// <summary>[k4-k5] Changed since it was opened or last saved.</summary>
        public bool Dirty => Current() != _saved;

        private void Record()
        {
            if (_restoring) return;
            string now = Current();
            if (_at >= 0 && _history[_at] == now) return;
            if (_at < _history.Count - 1) _history.RemoveRange(_at + 1, _history.Count - _at - 1);
            bool together = (DateTime.UtcNow - _lastRecord).TotalMilliseconds < 700 && _at > 0;
            if (together) _history[_at] = now;   // a burst of typing is one step
            else
            {
                _history.Add(now);
                _at = _history.Count - 1;
                if (_history.Count > 200)
                {
                    _history.RemoveAt(0);
                    _at--;
                }
            }

            _lastRecord = DateTime.UtcNow;
        }

        public void Undo() => Restore(_at - 1);

        public void Redo() => Restore(_at + 1);

        private void Restore(int index)
        {
            if (index < 0 || index >= _history.Count || index == _at) return;
            _at = index;
            var p = LdProgram.Load(_history[index]);
            _restoring = true;
            try
            {
                _ladder.Rungs.Clear();
                _ladder.Rungs.AddRange(p.Rungs);
                _ladder.Declarations = p.Declarations;
                _loading = true;
                if (_declarations != null) _declarations.Text = p.Declarations.Replace("\n", Environment.NewLine);
                _loading = false;
                _selected = null;
                _rung = null;
                Redraw();
                Changed?.Invoke();
            }
            finally
            {
                _restoring = false;
                _lastRecord = DateTime.MinValue;
            }
        }

        /// <summary>[k4-k5] Saves as the window's button does (the close question's "Save").</summary>
        public void SaveNow()
        {
            _ladder.Declarations = _declarations!.Text.Replace("\r", string.Empty);
            SaveRequested?.Invoke(_ladder);
            _saved = Current();
        }

        public LadderEditor(LdProgram ladder, Func<string, double>? live, bool embedded)
        {
            _ladder = ladder;
            _live = live;
            _embedded = embedded;
            if (_ladder.Rungs.Count == 0) _ladder.Rungs.Add(new LdRung());
            Commands = new Shell.EditCommands
            {
                Any = () => _rung != null || Selected is { Kind: not LdKind.Empty },
                Copy = Copy,
                Paste = Paste,
                CanPaste = () => Shell.EditClipboard.Has(RungFormat) || (_selected != null && Shell.EditClipboard.Has(CellFormat)),
                Duplicate = Duplicate,
                CanDuplicate = () => _rung != null || (Selected is { } c && _ladder.Rungs[_selected!.Value.Rung].Beside(c) != null),
                Delete = Delete,
                Own = OwnItems
            };
            _rungs.PreviewKeyDown += OnRungKey;

            var root = this;
            Background = Res("B.Surface");

            // Toolbar: the elements, placed on the selected cell.
            var tools = new WrapPanel { Margin = new Thickness(10, 8, 10, 4) };
            void Tool(string text, string tip, Action click, LdKind? kind = null)
            {
                if (kind is { } k) _elements.Add((text, k));
                var b = new Button { Content = text, ToolTip = tip, Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 4, 4), FontFamily = Mono() };
                b.Click += (_, _) => click();
                tools.Children.Add(b);
            }

            Tool("─[ ]─", "Normalde açık kontak: değişkeni TRUE iken güç geçer", () => Place(LdKind.Contact), LdKind.Contact);
            Tool("─[/]─", "Normalde kapalı kontak: değişkeni FALSE iken güç geçer", () => Place(LdKind.ContactNot), LdKind.ContactNot);
            Tool("─[P]─", "Yükselen kenar: değişken TRUE olduğu tarama boyunca geçer", () => Place(LdKind.ContactRise), LdKind.ContactRise);
            Tool("─[N]─", "Düşen kenar: değişken FALSE olduğu tarama boyunca geçer", () => Place(LdKind.ContactFall), LdKind.ContactFall);
            Tool("[ ≥ ]", "Karşılaştırma: 'Seviye' ve '>= 50' gibi bir koşul tutarken geçer", () => Place(LdKind.Compare), LdKind.Compare);
            Tool("TON", "Gecikmeli açan zamanlayıcı: güç PT süresi sürünce çıkış açılır", () => Place(LdKind.Ton), LdKind.Ton);
            Tool("TOF", "Gecikmeli kapanan zamanlayıcı", () => Place(LdKind.Tof), LdKind.Tof);
            Tool("TP", "Darbe: güç gelince PT süresince açık", () => Place(LdKind.Tp), LdKind.Tp);
            Tool("CTU", "Yukarı sayıcı: her güç gelişinde sayar, PV'ye varınca çıkış açılır; R ile sıfırlanır", () => Place(LdKind.Ctu), LdKind.Ctu);
            Tool("───", "Tel: gücü olduğu gibi geçirir", () => Place(LdKind.Wire), LdKind.Wire);
            Tool("─( )─", "Bobin: değişken basamağın gücünü alır", () => Place(LdKind.Coil), LdKind.Coil);
            Tool("─(/)─", "Ters bobin", () => Place(LdKind.CoilNot), LdKind.CoilNot);
            Tool("─(S)─", "Set bobini: güç gelince TRUE olur ve kalır", () => Place(LdKind.Set), LdKind.Set);
            Tool("─(R)─", "Reset bobini: güç gelince FALSE olur", () => Place(LdKind.Reset), LdKind.Reset);
            Tool("│ bağ", "Seçili hücrenin sağından alt satıra dikey bağ (paralel kol): aç / kapat", ToggleLink);
            Tool("Sil", "Seçili hücreyi boşaltır", () => Place(LdKind.Empty));
            foreach (var (icon, tip, act) in new (string, string, Action)[] { ("I.Undo", "Geri al (Ctrl+Z)", Undo), ("I.Redo", "Yinele (Ctrl+Y)", Redo) })
            {
                var b = new Button { Style = (Style)Application.Current.FindResource("Btn.Icon"), ToolTip = tip, Margin = new Thickness(6, 0, 0, 4), Content = new RobotWin.Studio.Theme.Icon { Data = (Geometry)Application.Current.FindResource(icon), Size = 16 } };
                b.Click += (_, _) => act();
                tools.Children.Add(b);
            }

            PreviewKeyDown += (_, e) =>
            {
                if (Keyboard.FocusedElement is TextBox || (Keyboard.Modifiers & ModifierKeys.Control) == 0) return;   // a text box keeps its own undo
                if (e.Key == Key.Z && (Keyboard.Modifiers & ModifierKeys.Shift) == 0) Undo();
                else if (e.Key == Key.Y || (e.Key == Key.Z && (Keyboard.Modifiers & ModifierKeys.Shift) != 0)) Redo();
                else return;
                e.Handled = true;
            };
            DockPanel.SetDock(tools, Dock.Top);
            root.Children.Add(tools);
            var bandRow = new DockPanel();
            DockPanel.SetDock(_restartButton, Dock.Right);
            bandRow.Children.Add(_restartButton);
            bandRow.Children.Add(_stateDot);
            bandRow.Children.Add(_stateText);
            _band.Child = bandRow;
            _band.Background = Res("B.Raised");
            _stateText.Foreground = Res("B.Text");
            _restartButton.Click += (_, _) =>
            {
                Restart?.Invoke();
                LiveTick();
            };
            DockPanel.SetDock(_band, Dock.Top);
            root.Children.Add(_band);

            // Selected cell's operand.
            var props = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 10, 6) };
            props.Children.Add(_selectedText);
            props.Children.Add(Label("Değişken"));
            props.Children.Add(_operand);
            props.Children.Add(Label("Parametre"));
            props.Children.Add(_param);
            props.Children.Add(Label("Sıfırla (CTU)"));
            props.Children.Add(_reset);
            _operand.TextChanged += (_, _) => Edit(c => c.Operand = _operand.Text.Trim());
            _param.TextChanged += (_, _) => Edit(c => c.Param = _param.Text.Trim());
            _reset.TextChanged += (_, _) => Edit(c => c.Reset = _reset.Text.Trim());
            foreach (var box in new[] { _operand, _param, _reset })
                box.KeyDown += (_, e) =>
                {
                    if (e.Key is not (Key.Enter or Key.Escape)) return;
                    ToSpot();   // back to the cell, for the arrows
                    e.Handled = true;
                };
            DockPanel.SetDock(props, Dock.Top);
            root.Children.Add(props);

            // Bottom: check, generated text, save (the workspace has its own check and save).
            var bottom = new StackPanel { Margin = new Thickness(10, 4, 10, 10), Visibility = embedded ? Visibility.Collapsed : Visibility.Visible };
            bottom.Children.Add(_check);
            bottom.Children.Add(new Expander { Header = "Oluşan Yapısal Metin", Content = _generated, Margin = new Thickness(0, 6, 0, 0) });
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            var saveButton = new Button { Content = "Kaydet ve PLC'ye yükle", Padding = new Thickness(12, 6, 12, 6), Style = (Style)Application.Current.FindResource("Btn.Primary") };
            saveButton.Click += (_, _) => SaveNow();
            var close = new Button { Content = "Kapat", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(6, 0, 0, 0) };
            close.Click += (_, _) => CloseRequested?.Invoke();
            buttons.Children.Add(saveButton);
            buttons.Children.Add(close);
            bottom.Children.Add(buttons);
            DockPanel.SetDock(bottom, Dock.Bottom);
            root.Children.Add(bottom);

            // Left: declarations (in the workspace: its Variables tab).
            var left = new DockPanel { Width = 300, Margin = new Thickness(10, 0, 6, 0), Visibility = embedded ? Visibility.Collapsed : Visibility.Visible };
            var leftTitle = new TextBlock { Text = "Değişkenler (VAR … END_VAR)", Margin = new Thickness(0, 0, 0, 4) };
            DockPanel.SetDock(leftTitle, Dock.Top);
            left.Children.Add(leftTitle);
            _declarations = new TextBox
            {
                Text = (_ladder.Declarations.Length > 0 ? _ladder.Declarations : "VAR\n    Start AT %IX0.0 : BOOL;\n    Stop AT %IX0.1 : BOOL;\n    Motor AT %QX0.0 : BOOL;\nEND_VAR").Replace("\n", Environment.NewLine),
                AcceptsReturn = true,
                FontFamily = Mono(),
                FontSize = 12,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalContentAlignment = VerticalAlignment.Top
            };
            _declarations.TextChanged += (_, _) =>
            {
                if (_loading) return;
                _ladder.Declarations = _declarations.Text.Replace("\r", string.Empty);
                Check();
                Changed?.Invoke();
            };
            left.Children.Add(_declarations);
            DockPanel.SetDock(left, Dock.Left);
            root.Children.Add(left);

            // Middle: the rungs.
            var middle = new DockPanel();
            var addRung = new Button { Content = "+ Basamak", Padding = new Thickness(10, 3, 10, 3), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
            addRung.Click += (_, _) =>
            {
                _ladder.Rungs.Add(new LdRung());
                Redraw();
                Changed?.Invoke();
            };
            DockPanel.SetDock(addRung, Dock.Bottom);
            middle.Children.Add(addRung);
            middle.Children.Add(new ScrollViewer { Content = _rungs, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto });
            root.Children.Add(middle);

            Redraw();
            Changed += Record;   // [k4-k5] every change, one state of the history
            Record();
            _saved = _history[0];
            if (_live != null)
            {
                // lit while shown: the timer lives with the editor in its window or tab. [u16-k18] A tick redraws the rungs'
                // drawings only when what is lit changed, and never their headers: the comment being typed keeps its focus,
                // and a stopped world costs nothing (every 150 ms it rebuilt every rung and compiled the program again).
                Simulation.SimThread.OnTick(_timer, LiveTick);
                Loaded += (_, _) => _timer.Start();
                Unloaded += (_, _) => _timer.Stop();
            }
        }

        /// <summary>[plc-workspace] The variables changed outside (the workspace's table): the hidden text follows.</summary>
        public void ReloadDeclarations()
        {
            _loading = true;
            _declarations.Text = _ladder.Declarations.Replace("\n", Environment.NewLine);
            _loading = false;
            Check();
        }

        /// <summary>[plc-workspace] A block from the workspace's library on the selected cell (false: the ladder has no such block, or no cell is selected).</summary>
        public bool PlaceBlock(string name)
        {
            var kind = KindOf(name);
            if (kind == null || _selected == null) return false;
            Place(kind.Value);
            return true;
        }

        private static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

        private static FontFamily Mono() => (FontFamily)Application.Current.FindResource("F.Mono");

        private static string RungName(int k) => $"{Shell.Lang.T("Basamak", "ladder")} {k + 1}";   // the terrain's step is another word

        private static TextBlock Label(string text) => new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0) };

        private LdCell? Selected => _selected is { } s && s.Rung < _ladder.Rungs.Count ? _ladder.Rungs[s.Rung].At(s.Row, s.Col) : null;

        private void Edit(Action<LdCell> change)
        {
            if (_loading || Selected is not { } cell) return;
            change(cell);
            Redraw(keepFocus: true);
            Changed?.Invoke();
        }

        /// <summary>Puts an element on the selected cell: a coil goes to the coil column, the rest to the logic columns.</summary>
        private void Place(LdKind kind)
        {
            if (_selected is not { } s) return;
            var rung = _ladder.Rungs[s.Rung];
            bool coil = kind is LdKind.Coil or LdKind.CoilNot or LdKind.Set or LdKind.Reset;
            int col = coil ? CoilColumn : Math.Min(s.Col, LogicColumns - 1);
            var cell = rung.At(s.Row, col);
            if (kind == LdKind.Empty)
            {
                if (cell != null) rung.Cells.Remove(cell);
            }
            else
            {
                if (cell == null)
                {
                    cell = new LdCell { Row = s.Row, Col = col };
                    rung.Cells.Add(cell);
                }

                cell.Kind = kind;
                // A coil at the row's end: the empty cells before it become wire, as an editor draws them.
                if (coil)
                {
                    int lastLogic = rung.Cells.Where(c => c.Row == s.Row && c.Col < CoilColumn && c.Kind != LdKind.Empty).Select(c => c.Col).DefaultIfEmpty(-1).Max();
                    for (int c = lastLogic + 1; c < CoilColumn; c++)
                        if (rung.At(s.Row, c) == null && lastLogic >= 0) rung.Cells.Add(new LdCell { Row = s.Row, Col = c, Kind = LdKind.Wire });
                }
            }

            _selected = (s.Rung, s.Row, col);
            Redraw();
            ToSpot();
            Changed?.Invoke();
        }

        // ---- [b50-kucuk-duzenleyiciler] the picked rung or cell: copy, paste, duplicate, delete, the menu, the arrows

        private void Copy()
        {
            if (_rung is { } k) Shell.EditClipboard.Put(RungFormat, _ladder.Part(new[] { _ladder.Rungs[k] }).Save());
            else if (Selected is { } cell) Shell.EditClipboard.Put(CellFormat, _ladder.Part(cell).Save());
        }

        private void Paste()
        {
            if (Shell.EditClipboard.Get(RungFormat) is { } rung) PutRung(rung, (_rung ?? _selected?.Rung ?? _ladder.Rungs.Count - 1) + 1);
            else if (_selected is { } s && Shell.EditClipboard.Get(CellFormat) is { } cell && _ladder.Put(_ladder.Rungs[s.Rung], s.Row, s.Col, LdProgram.Load(cell)) is { } put)
                Done((s.Rung, put.Row, put.Col), null);
        }

        private void PutRung(string text, int at)
        {
            var part = LdProgram.Load(text);
            if (part.Rungs.Count == 0) return;
            _ladder.Insert(at, part);
            Done(null, at);
        }

        private void Duplicate()
        {
            if (_rung is { } k) PutRung(_ladder.Part(new[] { _ladder.Rungs[k] }).Save(), k + 1);
            else if (_selected is { } s && Selected is { } cell && _ladder.Duplicate(_ladder.Rungs[s.Rung], cell) is { } made) Done((s.Rung, made.Row, made.Col), null);
        }

        private void Delete()
        {
            if (_rung is { } k)
            {
                _ladder.Rungs.RemoveAt(k);
                if (_ladder.Rungs.Count == 0) _ladder.Rungs.Add(new LdRung());
                Done(null, Math.Min(k, _ladder.Rungs.Count - 1));
            }
            else Place(LdKind.Empty);
        }

        /// <summary>The ladder changed by a command: what it made is picked, and the variables it brought are in the text.</summary>
        private void Done((int Rung, int Row, int Col)? cell, int? rung)
        {
            _selected = cell;
            _rung = rung;
            if (_declarations.Text.Replace("\r", string.Empty) != _ladder.Declarations && _ladder.Declarations.Length > 0)
            {
                _loading = true;
                _declarations.Text = _ladder.Declarations.Replace("\n", Environment.NewLine);
                _loading = false;
            }

            Redraw();
            ToSpot();
            Changed?.Invoke();
        }

        /// <summary>[plc-kitaplik] The cell a block of the library is, or null for one that a ladder has no cell for.</summary>
        internal static LdKind? KindOf(string block) => block switch
        {
            "TON" => LdKind.Ton,
            "TOF" => LdKind.Tof,
            "TP" => LdKind.Tp,
            "CTU" => LdKind.Ctu,
            "R_TRIG" => LdKind.ContactRise,
            "F_TRIG" => LdKind.ContactFall,
            _ => null,
        };

        /// <summary>[plc-kitaplik] Goes to a rung by its number (1 the first).</summary>
        public void ShowRung(int number)
        {
            if (number >= 1 && number <= _ladder.Rungs.Count) Pick(null, number - 1);
        }

        /// <summary>--selftest: the picked rung's number, 0 for none.</summary>
        internal int PickedRung => (_rung ?? _selected?.Rung ?? -1) + 1;

        /// <summary>--selftest and --snapshot: a cell or a rung picked.</summary>
        internal void PickForCheck((int Rung, int Row, int Col)? cell, int? rung) => Pick(cell, rung);

        private void Pick((int Rung, int Row, int Col)? cell, int? rung)
        {
            _selected = cell;
            _rung = rung;
            Redraw(keepFocus: true);
            ToSpot();
        }

        /// <summary>The keyboard on the picked cell or heading.</summary>
        private void ToSpot()
        {
            if (_spot is not { } spot || !IsLoaded) return;
            spot.Focus();
            spot.BringIntoView();
        }

        private void MoveRung(int k, int by)
        {
            int to = k + by;
            if (to < 0 || to >= _ladder.Rungs.Count) return;
            var rung = _ladder.Rungs[k];
            _ladder.Rungs.RemoveAt(k);
            _ladder.Rungs.Insert(to, rung);
            Done(null, to);
        }

        private void AddRow(int k)
        {
            var rung = _ladder.Rungs[k];
            rung.Cells.Add(new LdCell { Row = rung.Rows, Col = 0, Kind = LdKind.Empty });
            Done((k, rung.Rows - 1, 0), null);
        }

        private void OwnItems(ContextMenu m)
        {
            if ((_rung ?? _selected?.Rung) is not { } k) return;
            void RungItems(ItemsControl into)
            {
                into.Items.Add(Shell.EditCommands.Item("Satır ekle", () => AddRow(k)));
                into.Items.Add(Shell.EditCommands.Item("Yukarı taşı", () => MoveRung(k, -1), null, k > 0));
                into.Items.Add(Shell.EditCommands.Item("Aşağı taşı", () => MoveRung(k, 1), null, k < _ladder.Rungs.Count - 1));
            }

            if (_rung != null)
            {
                RungItems(m);
                return;
            }

            var place = new MenuItem { Header = Shell.Lang.T("Yerleştir") };
            foreach (var (text, kind) in _elements) place.Items.Add(Shell.EditCommands.Item(text, () => Place(kind)));
            m.Items.Add(place);
            var link = Shell.EditCommands.Item("Dikey bağ", ToggleLink);
            link.IsChecked = Selected?.LinkDown == true;
            m.Items.Add(link);
            var rung = new MenuItem { Header = Shell.Lang.T("Basamak", "ladder") };
            rung.Items.Add(Shell.EditCommands.Item("Basamağı kopyala", () => Shell.EditClipboard.Put(RungFormat, _ladder.Part(new[] { _ladder.Rungs[k] }).Save())));
            rung.Items.Add(Shell.EditCommands.Item("Basamağı çoğalt", () => PutRung(_ladder.Part(new[] { _ladder.Rungs[k] }).Save(), k + 1)));
            rung.Items.Add(Shell.EditCommands.Item("Basamağı sil", () =>
            {
                _rung = k;
                Delete();
            }));
            rung.Items.Add(new Separator());
            RungItems(rung);
            m.Items.Add(rung);
        }

        private void OnRungKey(object sender, KeyEventArgs e)
        {
            if (Shell.EditCommands.Typing) return;
            Commands.OnKey(_spot ?? this, e);
            if (e.Handled || Keyboard.Modifiers != ModifierKeys.None) return;
            if (e.Key == Key.Enter && ReferenceEquals(Keyboard.FocusedElement, _spot) && Selected is { Kind: not (LdKind.Empty or LdKind.Wire) })
            {
                _operand.Focus();
                _operand.SelectAll();
                e.Handled = true;
                return;
            }

            if (Next(e.Key) is not { } to) return;
            if (to.Row < 0) Pick(null, to.Rung);
            else Pick((to.Rung, to.Row, to.Col), null);
            e.Handled = true;
        }

        /// <summary>Where an arrow key goes from the picked cell or heading (row −1: a rung's heading); null when it stays.</summary>
        private (int Rung, int Row, int Col)? Next(Key key)
        {
            int Rows(int k) => Math.Max(1, _ladder.Rungs[k].Rows);
            if (_rung is { } r)
            {
                if (key == Key.Down) return (r, 0, 0);
                return key == Key.Up && r > 0 ? (r - 1, Rows(r - 1) - 1, 0) : null;
            }

            if (_selected is not { } s) return null;
            switch (key)
            {
                case Key.Left: return s.Col > 0 ? (s.Rung, s.Row, s.Col - 1) : null;
                case Key.Right: return s.Col < CoilColumn ? (s.Rung, s.Row, s.Col + 1) : null;
                case Key.Up: return s.Row > 0 ? (s.Rung, s.Row - 1, s.Col) : s.Col == 0 ? (s.Rung, -1, 0) : s.Rung > 0 ? (s.Rung - 1, Rows(s.Rung - 1) - 1, s.Col) : null;
                case Key.Down: return s.Row < Rows(s.Rung) - 1 ? (s.Rung, s.Row + 1, s.Col) : s.Rung < _ladder.Rungs.Count - 1 ? (s.Rung + 1, 0, s.Col) : null;
                default: return null;
            }
        }

        private void ToggleLink()
        {
            if (Selected is { } cell)
            {
                cell.LinkDown = !cell.LinkDown;
                var rung = _ladder.Rungs[_selected!.Value.Rung];
                if (cell.LinkDown && rung.Rows <= cell.Row + 1) rung.Cells.Add(new LdCell { Row = cell.Row + 1, Col = 0, Kind = LdKind.Empty });   // make room for the branch
                Redraw();
                Changed?.Invoke();
            }
            else if (_selected is { } s)
            {
                _ladder.Rungs[s.Rung].Cells.Add(new LdCell { Row = s.Row, Col = s.Col, Kind = LdKind.Wire, LinkDown = true });
                Redraw();
                Changed?.Invoke();
            }
        }

        private void Check()
        {
            _generated.Text = _ladder.ToStructuredText(out _).Replace("\n", Environment.NewLine);
            var program = _ladder.Compile(out var problems);
            _check.Text = program != null ? $"Merdiven geçerli: {_ladder.Rungs.Count} basamak." : string.Join("\n", problems.Take(4).Select(Shell.Lang.Of));
            _check.Foreground = Res(program != null ? "B.Success" : "B.Danger");
        }

        /// <summary>[u16-k18] The state band, and the rungs' drawings when what passes power changed.</summary>
        private void LiveTick()
        {
            if (Status is { } status)
            {
                var (text, kind) = status();
                _band.Visibility = Visibility.Visible;
                _stateText.Text = Shell.Lang.T(text);
                _stateDot.Fill = Res(kind switch { "run" => "B.Success", "fault" => "B.Danger", "stop" => "B.Warning", _ => "B.TextSecondary" });
                _restartButton.Visibility = (kind is "fault" or "stop") && Restart != null ? Visibility.Visible : Visibility.Collapsed;
                _powerless = kind != "run";   // a stopped PLC's last values are not power: its contacts go dark
            }

            string key = LitKey();
            if (key == _litKey) return;
            _litKey = key;
            for (int k = 0; k < _rungPanels.Count && k < _ladder.Rungs.Count; k++)
                if (_rungPanels[k].Children.Count > 1) _rungPanels[k].Children[1] = RungCanvas(k);
        }

        /// <summary>Which cells pass power now, as one string to compare tick to tick.</summary>
        private string LitKey()
        {
            if (_live == null) return string.Empty;
            var sb = new System.Text.StringBuilder();
            foreach (var rung in _ladder.Rungs)
            {
                foreach (var cell in rung.Cells) sb.Append(Passes(cell) ? '1' : '0');
                sb.Append('|');
            }

            return sb.ToString();
        }

        private void Redraw(bool keepFocus = false)
        {
            _rungs.Children.Clear();
            _rungPanels.Clear();
            _spot = null;
            for (int k = 0; k < _ladder.Rungs.Count; k++)
            {
                var view = RungView(k);
                _rungPanels.Add(view);
                _rungs.Children.Add(view);
            }

            _litKey = LitKey();
            if (!keepFocus) Check();
            _loading = true;
            var cell = Selected;
            _selectedText.Text = _selected is { } s ? $"Basamak {s.Rung + 1} · satır {s.Row + 1} · sütun {s.Col + 1}" : _rung is { } picked ? RungName(picked) : "Seçim yok";
            if (!_operand.IsKeyboardFocusWithin) _operand.Text = cell?.Operand ?? string.Empty;
            if (!_param.IsKeyboardFocusWithin) _param.Text = cell?.Param ?? string.Empty;
            if (!_reset.IsKeyboardFocusWithin) _reset.Text = cell?.Reset ?? string.Empty;
            _loading = false;
            if (keepFocus) Check();
        }

        private StackPanel RungView(int k)
        {
            var rung = _ladder.Rungs[k];
            var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 2) };
            var name = new Shell.ActivatableBorder
            {
                Chosen = _rung == k, Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 0, 6, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand,
                BorderThickness = new Thickness(2), BorderBrush = _rung == k ? Res("B.Accent") : Brushes.Transparent, CornerRadius = new CornerRadius(3),
                Child = new TextBlock { Text = RungName(k), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center },
                Activate = () => Pick(null, k)
            };
            name.Describe(RungName(k));
            name.MouseRightButtonUp += (_, e) =>
            {
                Pick(null, k);
                Commands.Open(this);
                e.Handled = true;
            };
            if (_rung == k) _spot = name;
            head.Children.Add(name);
            var comment = new TextBox { Text = rung.Comment, Width = 320, ToolTip = "Basamağın açıklaması" };
            comment.TextChanged += (_, _) =>
            {
                rung.Comment = comment.Text;
                Changed?.Invoke();
            };
            head.Children.Add(comment);
            void HeadButton(string text, string tip, Action click)
            {
                var b = new Button { Content = text, ToolTip = tip, Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(4, 0, 0, 0) };
                b.Click += (_, _) => click();
                head.Children.Add(b);
            }

            HeadButton("+ Satır", "Paralel kol için bir satır ekler", () => AddRow(k));
            HeadButton("↑", "Basamağı yukarı taşır", () => MoveRung(k, -1));
            HeadButton("↓", "Basamağı aşağı taşır", () => MoveRung(k, 1));
            HeadButton("Sil", "Basamağı siler", () =>
            {
                _rung = k;
                Delete();
            });
            panel.Children.Add(head);
            panel.Children.Add(RungCanvas(k));
            return panel;
        }

        /// <summary>A rung's grid: its cells drawn, lit where they pass power, each clickable to select it.</summary>
        private Canvas RungCanvas(int k)
        {
            var rung = _ladder.Rungs[k];
            int rows = Math.Max(1, rung.Rows);
            double width = Rail * 2 + CellW * (CoilColumn + 1), height = CellH * rows;
            var canvas = new Canvas { Width = width, Height = height, Background = Res("B.Raised"), ClipToBounds = true };
            var line = Res("B.TextSecondary");
            var lit = Res("B.Success");   // [d14-1] a rung that carries power, in the theme's green
            canvas.Children.Add(new Rectangle { Width = 3, Height = height, Fill = Res("B.Text") });
            var right = new Rectangle { Width = 3, Height = height, Fill = Res("B.Text") };
            Canvas.SetLeft(right, width - 3);
            canvas.Children.Add(right);
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c <= CoilColumn; c++)
                {
                    double x = Rail + c * CellW, y = r * CellH;
                    var cell = rung.At(r, c);
                    bool selected = _selected is { } s && s.Rung == k && s.Row == r && s.Col == c;
                    var hit = new Shell.ActivatableBorder
                    {
                        Chosen = selected,
                        Width = CellW,
                        Height = CellH,
                        Background = Brushes.Transparent,
                        BorderBrush = selected ? Res("B.Accent") : Brushes.Transparent,
                        BorderThickness = new Thickness(selected ? 2 : 0),
                        Cursor = Cursors.Hand,
                        ToolTip = c == CoilColumn ? "Bobin sütunu" : null
                    };
                    int rr = r, cc = c;
                    hit.Describe($"{r + 1}.{c + 1}" + (cell is { Kind: not LdKind.Empty } ? $" {cell.Kind} {cell.Operand}" : string.Empty));
                    hit.Activate = () => Pick((k, rr, cc), null);
                    hit.MouseRightButtonUp += (_, e) =>
                    {
                        Pick((k, rr, cc), null);
                        Commands.Open(this);
                        e.Handled = true;
                    };
                    if (selected) _spot = hit;
                    if (cell != null) Draw(canvas, cell, x, y, Passes(cell) ? lit : line);
                    if (cell?.LinkDown == true)
                    {
                        var link = new Line { X1 = x + CellW, Y1 = y + CellH / 2, X2 = x + CellW, Y2 = y + CellH * 1.5, Stroke = line, StrokeThickness = 2 };
                        canvas.Children.Add(link);
                    }

                    Canvas.SetLeft(hit, x);
                    Canvas.SetTop(hit, y);
                    canvas.Children.Add(hit);
                }

                // The rail's connection to the row's first cell, and the last coil's to the right rail.
                if (rung.At(r, 0) is { Kind: not LdKind.Empty })
                    canvas.Children.Add(new Line { X1 = 3, Y1 = r * CellH + CellH / 2, X2 = Rail, Y2 = r * CellH + CellH / 2, Stroke = line, StrokeThickness = 2 });
                if (rung.At(r, CoilColumn) is { Kind: not LdKind.Empty })
                    canvas.Children.Add(new Line { X1 = Rail + (CoilColumn + 1) * CellW, Y1 = r * CellH + CellH / 2, X2 = width - 3, Y2 = r * CellH + CellH / 2, Stroke = line, StrokeThickness = 2 });
            }

            return Shell.ArrowGroup.Attach(canvas);   // [b63-klavye] the arrow keys go between the cells, Enter picks one
        }

        /// <summary>While the world runs: a contact that passes, a block whose output is on, a coil that is TRUE.</summary>
        private bool Passes(LdCell cell)
        {
            if (_live == null || _powerless || cell.Operand.Length == 0) return false;
            double v = _live(cell.Kind is LdKind.Ton or LdKind.Tof or LdKind.Tp or LdKind.Ctu ? cell.Operand + ".Q" : cell.Operand);
            if (double.IsNaN(v)) return false;
            return cell.Kind switch
            {
                LdKind.ContactNot => v == 0,
                LdKind.CoilNot => v == 0,
                LdKind.Wire or LdKind.Empty or LdKind.Compare or LdKind.ContactRise or LdKind.ContactFall => false,
                _ => v != 0
            };
        }

        private static void Draw(Canvas canvas, LdCell cell, double x, double y, Brush stroke)
        {
            double mid = y + CellH / 2;
            void Wire(double x1, double x2) => canvas.Children.Add(new Line { X1 = x1, Y1 = mid, X2 = x2, Y2 = mid, Stroke = stroke, StrokeThickness = 2 });
            void Text(string text, double cx, double cy, double size = 11, FontWeight? weight = null)
            {
                var t = new TextBlock { Text = text, FontSize = size, Foreground = stroke, FontFamily = Mono(), FontWeight = weight ?? FontWeights.Normal };
                Shell.Lang.SetKeep(t, true);   // the program's own names: the coil "Lamba" stood as "Lamp"
                t.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(t, cx - t.DesiredSize.Width / 2);
                Canvas.SetTop(t, cy - t.DesiredSize.Height / 2);
                canvas.Children.Add(t);
            }

            double cx0 = x + CellW / 2;
            switch (cell.Kind)
            {
                case LdKind.Empty:
                    return;
                case LdKind.Wire:
                    Wire(x, x + CellW);
                    return;
                case LdKind.Contact:
                case LdKind.ContactNot:
                case LdKind.ContactRise:
                case LdKind.ContactFall:
                    Wire(x, cx0 - 9);
                    Wire(cx0 + 9, x + CellW);
                    canvas.Children.Add(new Line { X1 = cx0 - 9, Y1 = mid - 11, X2 = cx0 - 9, Y2 = mid + 11, Stroke = stroke, StrokeThickness = 2 });
                    canvas.Children.Add(new Line { X1 = cx0 + 9, Y1 = mid - 11, X2 = cx0 + 9, Y2 = mid + 11, Stroke = stroke, StrokeThickness = 2 });
                    if (cell.Kind == LdKind.ContactNot) canvas.Children.Add(new Line { X1 = cx0 - 7, Y1 = mid + 9, X2 = cx0 + 7, Y2 = mid - 9, Stroke = stroke, StrokeThickness = 2 });
                    if (cell.Kind == LdKind.ContactRise) Text("P", cx0, mid);
                    if (cell.Kind == LdKind.ContactFall) Text("N", cx0, mid);
                    Text(cell.Operand, cx0, y + 9);
                    return;
                case LdKind.Coil:
                case LdKind.CoilNot:
                case LdKind.Set:
                case LdKind.Reset:
                    Wire(x, cx0 - 12);
                    Wire(cx0 + 12, x + CellW);
                    canvas.Children.Add(new Ellipse { Width = 24, Height = 24, Stroke = stroke, StrokeThickness = 2 });
                    Canvas.SetLeft(canvas.Children[canvas.Children.Count - 1], cx0 - 12);
                    Canvas.SetTop(canvas.Children[canvas.Children.Count - 1], mid - 12);
                    Text(cell.Kind switch { LdKind.CoilNot => "/", LdKind.Set => "S", LdKind.Reset => "R", _ => string.Empty }, cx0, mid);
                    Text(cell.Operand, cx0, y + 9);
                    return;
                default:
                {
                    // A block (or a comparison): a box with its type, instance and parameter.
                    Wire(x, x + 14);
                    Wire(x + CellW - 14, x + CellW);
                    var box = new Rectangle { Width = CellW - 28, Height = CellH - 12, Stroke = stroke, StrokeThickness = 2 };
                    Canvas.SetLeft(box, x + 14);
                    Canvas.SetTop(box, y + 6);
                    canvas.Children.Add(box);
                    string type = cell.Kind switch { LdKind.Ton => "TON", LdKind.Tof => "TOF", LdKind.Tp => "TP", LdKind.Ctu => "CTU", _ => "CMP" };
                    Text(type, cx0, y + 16, 10, FontWeights.SemiBold);
                    Text(cell.Kind == LdKind.Compare ? cell.Operand + " " + cell.Param : cell.Operand, cx0, mid + 2, 10);
                    if (cell.Kind != LdKind.Compare) Text(cell.Param, cx0, y + CellH - 14, 10);
                    return;
                }
            }
        }
    }
}
