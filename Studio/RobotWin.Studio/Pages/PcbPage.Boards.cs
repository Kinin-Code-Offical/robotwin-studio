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
    /// and the harnesses between them. The page shows one board at a time; its layout is the schematic's main Board or one of
    /// its ExtraBoards (Design/MultiBoard.cs).
    /// </summary>
    public partial class PcbPage
    {
        private string? _boardName;   // null: the main board
        private ComboBox? _boardPicker;
        private Button? _harnessButton;
        private bool _pickingBoard;

        /// <summary>The board shown, as it stands (null when it has no layout yet).</summary>
        private BoardDocument? ShownBoard => MultiBoard.IsMain(W.Schematic, _boardName)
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
                _boardName = MultiBoard.IsMain(W.Schematic, name) ? null : name;
                ClearDrc();
                Canvas.Board = Board;
                BringUpToDate(false);
                UpdatePanel();
                Dispatcher.BeginInvoke(new Action(Canvas.Fit), System.Windows.Threading.DispatcherPriority.Loaded);
            };
            _harnessButton = new Button { Content = Shell.Lang.T("Demetler"), Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(8, 2, 8, 2) };
            _harnessButton.SetResourceReference(StyleProperty, "Btn.Ghost");
            _harnessButton.Click += (_, _) => new HarnessWindow(W.Schematic, W.Library, (status, change) => Edit(status, change)) { Owner = Window.GetWindow(this) }.ShowDialog();
            int at = Math.Min(3, ToolbarLeft.Children.Count);   // after undo, redo and their divider
            ToolbarLeft.Children.Insert(at, _harnessButton);
            ToolbarLeft.Children.Insert(at, _boardPicker);
            RefreshBoardPicker();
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
            if (_boardPicker == null || _harnessButton == null) return;
            var names = MultiBoard.Names(W.Schematic);
            bool multi = names.Count > 1 || W.Schematic.Harnesses.Count > 0;
            _boardPicker.Visibility = _harnessButton.Visibility = multi ? Visibility.Visible : Visibility.Collapsed;
            if (_boardName != null && !names.Contains(_boardName, StringComparer.OrdinalIgnoreCase)) _boardName = null;   // its last part moved away
            _pickingBoard = true;
            var items = names.Select(n => new ComboBoxItem { Content = Shell.Lang.T(n), Tag = n }).ToList();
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
            var root = new StackPanel { Margin = new Thickness(16) };
            root.SetResourceReference(Panel.BackgroundProperty, "B.Surface");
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
            Content = root;
            Fill();
        }

        /// <summary>The schematic's connectors, with the board each is on.</summary>
        private List<string> Connectors() => _s.Parts
            .Where(p => _library.Find(p.PartId)?.Symbol == SymbolKind.Connector)
            .Select(p => p.RefDes).OrderBy(r => r, Annotator.NaturalComparer).ToList();

        private string Label(string refDes) => _s.FindPart(refDes) is { } p ? $"{refDes}  —  {Shell.Lang.T(MultiBoard.BoardOf(_s, p))}" : refDes;

        private void Fill()
        {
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
