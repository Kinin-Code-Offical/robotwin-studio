using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Pcb;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [cok-kart] A project of several boards on the PCB page: a picker of the boards (shown only when there is more than one)
    /// and the harnesses between them. [b48-ikinci-kart] A board is made, renamed and taken out here, and parts go to another one. The page shows one board at a time; its layout is the schematic's main Board or one of
    /// its ExtraBoards (Design/MultiBoard.cs).
    /// </summary>
    public partial class PcbPage
    {
        private string? _boardName;   // null: the main board
        private ComboBox? _boardPicker;
        private bool _pickingBoard;

        /// <summary>What can be done with the boards: in the … list, the picker's right-click menu and the command palette.</summary>
        private (string Label, Action Do, Func<bool> Can)[] BoardCommands => new (string, Action, Func<bool>)[]
        {
            ("Yeni kart…", NewBoard, () => true),
            ("Kartı yeniden adlandır…", RenameBoard, () => Several),
            ("Kartı kaldır", RemoveBoard, () => Several && !MultiBoard.IsMain(W.Schematic, _boardName)),
            ("Demetler…", ShowHarnesses, () => Several),
        };

        private bool Several => MultiBoard.IsMulti(W.Schematic) || W.Schematic.Harnesses.Count > 0;

        private string BoardLabel(string name) => BoardLabel(W.Schematic, name);

        /// <summary>A board's name as it is read: the project's own word as it was written, or the interface's for a main board nobody named.</summary>
        internal static string BoardLabel(Schematic s, string name) =>
            string.IsNullOrWhiteSpace(s.MainBoardName) && MultiBoard.IsMain(s, name) ? Shell.Lang.T(name) : Shell.Lang.Name(name);

        internal void NewBoard()
        {
            if (AskBoardName("Yeni kart", string.Empty) is not { } name) return;
            Edit($"Kart eklendi: {Shell.Lang.Name(name)}", () => W.Schematic.ExtraBoards.Add(new ExtraBoard { Name = name }));
            ShowBoard(name);
        }

        internal void RenameBoard()
        {
            bool main = MultiBoard.IsMain(W.Schematic, _boardName);
            string was = Shell.Lang.Unmarked(BoardLabel(main ? MultiBoard.MainName(W.Schematic) : _boardName!));
            if (AskBoardName("Kartı yeniden adlandır", was) is not { } name || name == was) return;
            Edit($"Kartın adı: {Shell.Lang.Name(was)} → {Shell.Lang.Name(name)}", () => MultiBoard.Rename(W.Schematic, _boardName, name));
            if (!main) _boardName = name;
            RefreshBoardPicker();
        }

        /// <summary>The board shown goes; its parts are the main board's from then on.</summary>
        internal void RemoveBoard()
        {
            if (MultiBoard.IsMain(W.Schematic, _boardName))
            {
                W.Status = "Ana kart kaldırılamaz";
                return;
            }

            string gone = _boardName!;
            Edit($"Kart kaldırıldı: {Shell.Lang.Name(gone)}", () => MultiBoard.Remove(W.Schematic, gone));
            ShowBoard(null);
        }

        internal void ShowHarnesses() =>
            new HarnessWindow(W.Schematic, W.Library, (status, change) => Edit(status, change)) { Owner = Window.GetWindow(this) }.ShowDialog();

        /// <summary>A name no other board has, or null when it was given up.</summary>
        private string? AskBoardName(string title, string was)
        {
            if (Window.GetWindow(this) is not { } owner) return null;
            string typed = was;
            while (Shell.Dialog.Prompt(owner, title, "Kartın adı", typed) is { } name)
            {
                typed = name.Trim();
                if (typed.Length == 0) return null;
                if (string.Equals(typed, was, StringComparison.OrdinalIgnoreCase) || !MultiBoard.Names(W.Schematic).Any(n => string.Equals(n, typed, StringComparison.OrdinalIgnoreCase) || string.Equals(Shell.Lang.Unmarked(BoardLabel(n)), typed, StringComparison.OrdinalIgnoreCase))) return typed;
                Shell.Dialog.Show(owner, title, Shell.Lang.T($"'{Shell.Lang.Name(typed)}' adlı bir kart zaten var"), "Tamam");
            }

            return null;
        }

        /// <summary>The boards the picked parts can go to, for the canvas's right-click menu.</summary>
        private MenuItem BoardsMenu(IReadOnlyList<BoardComponent> parts)
        {
            var refs = parts.Select(c => c.RefDes).ToList();
            var menu = new MenuItem { Header = "Karta taşı" };
            string shown = MultiBoard.IsMain(W.Schematic, _boardName) ? MultiBoard.MainName(W.Schematic) : _boardName!;
            foreach (string name in MultiBoard.Names(W.Schematic).Where(n => !string.Equals(n, shown, StringComparison.OrdinalIgnoreCase)))
            {
                var item = new MenuItem { Header = BoardLabel(name) };
                item.Click += (_, _) => MoveToBoard(refs, name);
                menu.Items.Add(item);
            }

            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            var fresh = new MenuItem { Header = "Yeni kart…" };
            fresh.Click += (_, _) =>
            {
                if (AskBoardName("Yeni kart", string.Empty) is { } name) MoveToBoard(refs, name);
            };
            menu.Items.Add(fresh);
            return menu;
        }

        /// <summary>Parts leave the board shown for another: their footprints and what was routed to them go from this one in the same undo step.</summary>
        internal void MoveToBoard(IReadOnlyCollection<string> refs, string name)
        {
            var board = Board;
            string? to = MultiBoard.IsMain(W.Schematic, name) ? null : name.Trim();
            var names = new HashSet<string>(refs, StringComparer.OrdinalIgnoreCase);
            Edit(to == null ? "Ana karta taşındı" : $"Karta taşındı: {Shell.Lang.Name(to)}", () =>
            {
                foreach (var p in W.Schematic.Parts.Where(p => names.Contains(p.RefDes))) p.BoardName = to;
                BoardDocument.Synchronize(W.Schematic, W.Library, board);
            });
            RefreshBoardPicker();
        }

        /// <summary>Puts the board a part sits on on the screen; its footprint there, or null when it has none yet.</summary>
        internal BoardComponent? ShowBoardOf(string refDes)
        {
            if (W.Schematic.FindPart(refDes) is { } part && !MultiBoard.IsOn(W.Schematic, part, _boardName)) ShowBoard(MultiBoard.BoardOf(W.Schematic, part));
            return ShownBoard?.Components.FirstOrDefault(c => string.Equals(c.RefDes, refDes, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Puts a board on the screen (null: the main one).</summary>
        private void ShowBoard(string? name)
        {
            _boardName = MultiBoard.IsMain(W.Schematic, name) ? null : name;
            RefreshBoardPicker();
            ClearDrc();
            Canvas.Board = Board;
            BringUpToDate(false);
            UpdatePanel();
            Dispatcher.BeginInvoke(new Action(Canvas.Fit), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private readonly List<(Button Button, Func<bool> Can)> _boardButtons = new List<(Button, Func<bool>)>();

        /// <summary>The boards' commands at the end of the … list.</summary>
        private void AddBoardCommands(Panel list)
        {
            _boardButtons.Clear();
            list.Children.Add(Shell.PageOverlays.Divider(Orientation.Vertical, stretch: true));
            foreach (var (label, act, can) in BoardCommands)
            {
                var b = new Button { Content = label, Style = (Style)FindResource("Btn.Ghost"), HorizontalContentAlignment = HorizontalAlignment.Left, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 2) };
                b.Click += (_, _) =>
                {
                    OverflowPopup.IsOpen = false;
                    act();
                };
                _boardButtons.Add((b, can));
                list.Children.Add(b);
            }
        }

        /// <summary>The boards' commands as they are now: what a project of one board has no use for is not shown.</summary>
        private void RefreshBoardCommands()
        {
            foreach (var (b, can) in _boardButtons) b.Visibility = can() ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>The board shown, as it stands (null when it has no layout yet).</summary>
        internal BoardDocument? ShownBoard => MultiBoard.IsMain(W.Schematic, _boardName)
            ? W.Schematic.Board
            : W.Schematic.ExtraBoards.FirstOrDefault(b => string.Equals(b.Name, _boardName, StringComparison.OrdinalIgnoreCase))?.Document;

        /// <summary>A board other than the main one, made the first time it is shown.</summary>
        private BoardDocument ExtraBoard()
        {
            var s = W.Schematic;
            var extra = s.ExtraBoards.FirstOrDefault(b => string.Equals(b.Name, _boardName, StringComparison.OrdinalIgnoreCase));
            if (extra == null) s.ExtraBoards.Add(extra = new ExtraBoard { Name = _boardName!.Trim() });
            if (extra.Document == null)
            {
                var board = BoardDocument.Synchronize(s, W.Library, new BoardDocument { Name = extra.Name });
                SizeBoardToContent(board);
                AutoPlacer.Place(board);
                extra.Document = board;
            }

            return extra.Document;
        }

        private void BuildBoardPicker()
        {
            _boardPicker = new ComboBox { Width = 150, Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
            _boardPicker.SelectionChanged += (_, _) =>
            {
                if (_pickingBoard || (_boardPicker.SelectedItem as ComboBoxItem)?.Tag is not string name) return;
                ShowBoard(name);
            };
            _boardPicker.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, Shell.Lang.T("Kart"));
            _boardPicker.ContextMenu = new ContextMenu();
            _boardPicker.ContextMenuOpening += (_, _) =>
            {
                _boardPicker.ContextMenu.Items.Clear();
                foreach (var (label, act, can) in BoardCommands)
                {
                    if (!can()) continue;
                    var item = new MenuItem { Header = label };
                    item.Click += (_, _) => act();
                    _boardPicker.ContextMenu.Items.Add(item);
                }
            };
            Canvas.BoardsMenu = BoardsMenu;
            OverflowPopup.Opened += (_, _) => RefreshBoardCommands();
            int at = Math.Min(3, ToolbarLeft.Children.Count);   // after undo, redo and their divider
            ToolbarLeft.Children.Insert(at, _boardPicker);
            RefreshBoardPicker();
        }

        /// <summary>
        /// [snapshot] --fault pcb-boards, on the front-panel example: a part goes to a new board and what follows is checked: where the
        /// footprints are, the board renamed and removed, and every step undone. What was found goes beside the picture (.txt).
        /// </summary>
        internal void SnapshotBoardEdits()
        {
            if (_boardPicker == null) BuildBoardPicker();
            var log = new System.Text.StringBuilder();
            int wrong = 0;
            void Check(string what, bool ok, string found)
            {
                if (!ok) wrong++;
                log.AppendLine((ok ? "OK   " : "FAIL ") + what + ": " + found);
            }

            string On(string? board) => string.Join(" ", (MultiBoard.Existing(W.Schematic, board)?.Components ?? new List<BoardComponent>()).Select(c => c.RefDes).OrderBy(r => r, StringComparer.Ordinal));
            string Boards() => string.Join(" | ", MultiBoard.Names(W.Schematic));
            string main = On(null), names = Boards();
            var part = Board.Components.First(c => W.Library.Find(W.Schematic.FindPart(c.RefDes)!.PartId)?.Symbol != SymbolKind.Connector);
            string moved = part.RefDes;
            Canvas.Select(part);
            Check("the menu names the other boards", BoardsMenu(new[] { part }).Items.OfType<MenuItem>().Count() == 2, string.Join(", ", BoardsMenu(new[] { part }).Items.OfType<MenuItem>().Select(i => i.Header)));

            MoveToBoard(new[] { moved }, "Arka");
            Check("it leaves this board", !On(null).Split(' ').Contains(moved), On(null));
            Check("the routes left have a pad of their net", Board.Tracks.All(t => Board.Pads().Any(p => p.Net == t.Net)), Board.Tracks.Count + " tracks");
            ShowBoard("Arka");
            Check("it is on the new one", On("Arka") == moved, On("Arka"));
            MultiBoard.Rename(W.Schematic, "Arka", "Arka panel");
            _boardName = "Arka panel";
            RefreshBoardPicker();
            Check("the picker has the new name", (_boardPicker!.SelectedItem as ComboBoxItem)?.Tag as string == "Arka panel" && On("Arka panel") == moved, Boards());
            RemoveBoard();
            Check("removed, its part is back on the main board", On(null) == main && MultiBoard.IsMain(W.Schematic, _boardName), On(null) + " / " + Boards());
            for (int i = 0; i < 2; i++) W.Undo();
            string there = W.Schematic.Parts.First(p => !MultiBoard.IsOn(W.Schematic, p, null)).RefDes;
            Check("a part looked up opens its board", ShowBoardOf(there) != null && !MultiBoard.IsMain(W.Schematic, _boardName), there + " on " + _boardName);
            Check("undone", On(null) == main && Boards() == names, On(null) + " / " + Boards());
            log.AppendLine(wrong == 0 ? "PASS" : wrong + " FAIL");
            if (App.SnapshotPath != null) System.IO.File.WriteAllText(System.IO.Path.ChangeExtension(App.SnapshotPath, ".txt"), log.ToString());
        }

        /// <summary>[snapshot] --fault pcb-panel: the second board shown; pcb-harnesses: the harness window open over the page.</summary>
        internal void SnapshotBoards(bool harnesses)
        {
            if (_boardPicker == null) BuildBoardPicker();
            if (harnesses)
            {
                var w = new HarnessWindow(W.Schematic, W.Library, (status, change) => Edit(status, change)) { Owner = Window.GetWindow(this) };
                w.Show();
                w.UpdateLayout();
                App.SnapshotTarget = w.Content as FrameworkElement;
                return;
            }

            var names = MultiBoard.Names(W.Schematic);
            if (names.Count > 1 && _boardPicker!.ItemsSource is List<ComboBoxItem> items) _boardPicker.SelectedItem = items[1];
        }

        /// <summary>The picker's boards as the schematic has them now; hidden for a project of one board.</summary>
        private void RefreshBoardPicker()
        {
            if (_boardPicker == null) return;
            var names = MultiBoard.Names(W.Schematic);
            _boardPicker.Visibility = Several ? Visibility.Visible : Visibility.Collapsed;
            if (_boardName != null && !names.Contains(_boardName, StringComparer.OrdinalIgnoreCase)) _boardName = null;   // its last part moved away
            _pickingBoard = true;
            var items = names.Select(n => new ComboBoxItem { Content = BoardLabel(n), Tag = n }).ToList();
            _boardPicker.ItemsSource = items;
            _boardPicker.SelectedItem = items.FirstOrDefault(i => MultiBoard.IsMain(W.Schematic, _boardName) ? MultiBoard.IsMain(W.Schematic, (string)i.Tag) : string.Equals((string)i.Tag, _boardName, StringComparison.OrdinalIgnoreCase));
            _pickingBoard = false;
        }
    }

    /// <summary>[cok-kart] The harnesses between the boards: each a connector on one board, one on another, pin for pin.</summary>
    internal sealed class HarnessWindow : Window
    {
        private readonly Schematic _s;
        private readonly PartLibrary _library;
        private readonly Action<string, Action> _edit;
        private readonly StackPanel _rows = new StackPanel();

        public HarnessWindow(Schematic s, PartLibrary library, Action<string, Action> edit)
        {
            _s = s;
            _library = library;
            _edit = edit;
            Title = Shell.Lang.T("Kartlar arası demetler");
            FontFamily = (System.Windows.Media.FontFamily)Application.Current.FindResource("F.Ui");
            Width = 1000;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            SetResourceReference(BackgroundProperty, "B.Surface");
            SetResourceReference(ForegroundProperty, "B.Text");
            var root = new StackPanel();
            var frame = new Border { Padding = new Thickness(16), Child = root };
            frame.SetResourceReference(Border.BackgroundProperty, "B.Surface");
            root.Children.Add(_rows);
            var add = new Button { Content = Shell.Lang.T("Demet ekle"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(10, 3, 10, 3) };
            add.SetResourceReference(StyleProperty, "Btn.Ghost");
            add.Click += (_, _) =>
            {
                var c = Connectors();
                _edit("Demet eklendi", () => _s.Harnesses.Add(new BoardHarness
                {
                    Name = "W" + (_s.Harnesses.Count + 1).ToString(CultureInfo.InvariantCulture),
                    A = c.FirstOrDefault() ?? string.Empty,
                    B = c.Skip(1).FirstOrDefault() ?? string.Empty
                }));
                Fill();
            };
            root.Children.Add(add);
            var close = new Button { Content = Shell.Lang.T("Kapat"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), Padding = new Thickness(14, 4, 14, 4), IsCancel = true };
            close.SetResourceReference(StyleProperty, "Btn.Primary");
            root.Children.Add(close);
            Content = frame;
            Fill();
        }

        /// <summary>The schematic's connectors, with the board each is on.</summary>
        private List<string> Connectors() => _s.Parts
            .Where(p => _library.Find(p.PartId)?.Symbol == SymbolKind.Connector)
            .Select(p => p.RefDes).OrderBy(r => r, Annotator.NaturalComparer).ToList();

        private string Label(string refDes) => _s.FindPart(refDes) is { } p ? $"{refDes}  —  {PcbPage.BoardLabel(_s, MultiBoard.BoardOf(_s, p))}" : refDes;

        private void Fill()
        {
            if (Theme.FieldFocus.Waits(_rows, Fill)) return;   // [ui-tik-kaybi]
            _rows.Children.Clear();
            var connectors = Connectors();
            foreach (var h in _s.Harnesses.ToList())
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
                var name = new TextBox { Text = h.Name, Width = 70, Margin = new Thickness(0, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center };
                name.LostFocus += (_, _) => { if (name.Text != h.Name) _edit("Demetin adı", () => h.Name = name.Text.Trim()); };
                ComboBox End(string value, Action<string> set)
                {
                    var items = connectors.Contains(value) || value.Length == 0 ? connectors : connectors.Append(value).ToList();
                    var box = new ComboBox { Width = 200, Margin = new Thickness(0, 0, 8, 0), ItemsSource = items.Select(Label).ToList() };
                    box.SelectedIndex = items.IndexOf(value);
                    box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0 && items[box.SelectedIndex] != value) _edit("Demetin ucu", () => set(items[box.SelectedIndex])); };
                    return box;
                }

                row.Children.Add(name);
                row.Children.Add(End(h.A, v => h.A = v));
                row.Children.Add(new TextBlock { Text = "⇄", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
                row.Children.Add(End(h.B, v => h.B = v));
                var reversed = new CheckBox { Content = Shell.Lang.T("Ters"), IsChecked = h.Reversed, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
                reversed.SetResourceReference(StyleProperty, "Switch");
                reversed.Click += (_, _) => _edit("Demetin yönü", () => h.Reversed = reversed.IsChecked == true);
                row.Children.Add(reversed);
                var length = new TextBox { Text = h.LengthMm.ToString("0", CultureInfo.InvariantCulture), Width = 60, VerticalContentAlignment = VerticalAlignment.Center };
                length.LostFocus += (_, _) =>
                {
                    if (double.TryParse(length.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double mm) && mm > 0 && Math.Abs(mm - h.LengthMm) > 1e-9)
                        _edit("Demetin uzunluğu", () => h.LengthMm = mm);
                };
                row.Children.Add(length);
                row.Children.Add(new TextBlock { Text = "mm", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 8, 0) });
                var remove = new Button { Content = Shell.Lang.T("Kaldır"), Padding = new Thickness(8, 2, 8, 2) };
                remove.SetResourceReference(StyleProperty, "Btn.Ghost");
                remove.Click += (_, _) =>
                {
                    _edit("Demet kaldırıldı", () => _s.Harnesses.Remove(h));
                    Fill();
                };
                row.Children.Add(remove);
                _rows.Children.Add(row);
            }
        }
    }
}
