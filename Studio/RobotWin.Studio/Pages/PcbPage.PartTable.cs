using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Pcb;
using RobotWin.Studio.Shell;
using static RobotWin.Studio.Pcb.PcbForms;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [parca-tablosu] The board's parts in one table: name, value, footprint, place, angle, side and lock, each cell edited where it is. What is
    /// typed in a picked row goes to every picked row it can go to, one step to undo; a value is the schematic part's, so both pages have it.
    /// The rows picked are the parts picked on the board.
    /// </summary>
    public partial class PcbPage
    {
        private Window? _partTable;
        private PartRows? _partRows;

        /// <summary>A list that makes a row's cells when the row comes into view (a board of a thousand parts opens as fast as one of ten).</summary>
        internal sealed class PartRows : ListBox
        {
            public Func<string, UIElement> Row { get; init; } = _ => new Grid();

            public PartRows() => SetResourceReference(StyleProperty, typeof(ListBox));   // (a kind of list has no look of its own)

            protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
            {
                base.PrepareContainerForItemOverride(element, item);
                if (element is ListBoxItem row) row.Content = Row((string)item);
            }
        }

        private static readonly (string Head, double Width, Func<BoardComponent, object> Key)[] PartColumns =
        {
            ("Ad", 64, c => c.RefDes), ("Değer", 116, c => c.Value), ("Ayak izi", 0, c => c.FootprintId), ("X", 76, c => c.X), ("Y", 76, c => c.Y),
            ("Açı", 78, c => c.Rotation), ("Yüz", 78, c => (int)c.Side), ("Kilit", 44, c => c.Locked ? 0 : 1)
        };

        private static Grid PartGrid()
        {
            var grid = new Grid();
            foreach (var (_, width, _) in PartColumns) grid.ColumnDefinitions.Add(width > 0 ? new ColumnDefinition { Width = new GridLength(width) } : new ColumnDefinition());
            return grid;
        }

        private static void Put(Grid grid, int column, FrameworkElement cell)
        {
            cell.Margin = new Thickness(0, 0, 6, 0);
            cell.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(cell, column);
            grid.Children.Add(cell);
        }

        private void OnPartTable(object sender, RoutedEventArgs e) => ShowPartTable();

        public void ShowPartTable()
        {
            if (_partTable != null)
            {
                _partTable.Activate();
                return;
            }

            if (Board.Components.Count == 0)
            {
                W.Status = Lang.T("Kartta parça yok");
                return;
            }

            int sort = 0;
            bool down = false, picking = false;
            string looked = string.Empty;
            var search = new TextBox { Tag = "Parça, değer ya da ayak izi", Width = 240, HorizontalAlignment = HorizontalAlignment.Left };
            var count = new TextBlock { Style = S("Text.Caption"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            var rows = new PartRows { Row = PartRow, SelectionMode = SelectionMode.Extended, BorderThickness = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Stretch };
            ScrollViewer.SetHorizontalScrollBarVisibility(rows, ScrollBarVisibility.Disabled);
            KeyboardNavigation.SetTabNavigation(rows, KeyboardNavigationMode.Continue);
            System.Windows.Automation.AutomationProperties.SetName(rows, Lang.T("Parça tablosu"));
            var heads = PartGrid();
            var marks = new List<ActivatableText>();

            void Count() => count.Text = rows.SelectedItems.Count > 0
                ? Lang.T($"{rows.Items.Count} parça · {rows.SelectedItems.Count} seçili") : Lang.T($"{rows.Items.Count} parça");

            void Fill()
            {
                var key = PartColumns[sort].Key;
                bool Fits(BoardComponent c) => looked.Length == 0 || new[] { c.RefDes, c.Value, ShownValue(c), c.FootprintId }.Any(t => t.Contains(looked, StringComparison.CurrentCultureIgnoreCase));
                var found = Board.Components.Where(Fits).ToList();
                IEnumerable<BoardComponent> ordered = key(new BoardComponent()) is string
                    ? found.OrderBy(c => (string)key(c), Annotator.NaturalComparer) : found.OrderBy(key).ThenBy(c => c.RefDes, Annotator.NaturalComparer);
                if (sort == 1) ordered = found.OrderBy(c => Annotator.Prefix(c.RefDes), StringComparer.OrdinalIgnoreCase).ThenBy(c => SiValue.TryParse(c.Value, out double v) ? v : double.MaxValue).ThenBy(c => c.Value, Annotator.NaturalComparer);
                if (down) ordered = ordered.Reverse();
                var names = ordered.Select(c => c.RefDes).ToList();
                if (!names.SequenceEqual(rows.Items.Cast<string>()))
                {
                    picking = true;
                    var kept = rows.SelectedItems.Cast<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
                    rows.Items.Clear();
                    foreach (string name in names) rows.Items.Add(name);
                    foreach (string name in names)
                        if (kept.Contains(name)) rows.SelectedItems.Add(name);
                    picking = false;
                }

                for (int i = 0; i < marks.Count; i++) marks[i].Text = Lang.T(PartColumns[i].Head) + (i != sort ? string.Empty : down ? " ↓" : " ↑");
                Count();
            }

            // the rows that stand made show what the board has now
            void Refresh()
            {
                Fill();
                foreach (string name in rows.Items)
                    if (rows.ItemContainerGenerator.ContainerFromItem(name) is ListBoxItem { Content: Grid { Tag: Action show } }) show();
            }

            void PickOnBoard()
            {
                if (picking) return;
                picking = true;
                foreach (string name in rows.Items.Cast<string>().ToList())
                {
                    bool on = Canvas.SelectionItems.OfType<BoardComponent>().Any(c => c.RefDes == name);
                    if (on != rows.SelectedItems.Contains(name))
                        if (on) rows.SelectedItems.Add(name);
                        else rows.SelectedItems.Remove(name);
                }

                picking = false;
                Count();
            }

            for (int i = 0; i < PartColumns.Length; i++)
            {
                int column = i;
                var head = new ActivatableText { Style = S("Text.Overline"), Activate = () =>
                {
                    (down, sort) = (sort == column && !down, column);
                    Fill();
                } };
                marks.Add(head);
                Put(heads, i, head);
            }

            heads.Margin = new Thickness(10, 12, 10, 4);
            search.TextChanged += (_, _) =>
            {
                looked = search.Text.Trim();
                Fill();
            };
            rows.SelectionChanged += (_, _) =>
            {
                Count();
                if (picking) return;
                picking = true;
                Canvas.SetSelection(rows.SelectedItems.Cast<string>().Select(n => Board.Find(n)).Where(c => c != null)!);
                picking = false;
            };
            var top = new Grid();
            top.Children.Add(search);
            top.Children.Add(count);
            var root = new DockPanel { Margin = new Thickness(16, 14, 16, 14) };
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(heads, Dock.Top);
            root.Children.Add(top);
            root.Children.Add(heads);
            root.Children.Add(rows);
            _partRows = rows;
            _partTable = new Window
            {
                Title = Lang.T("Parça tablosu"), Owner = Window.GetWindow(this), Width = 820, Height = Math.Min(640, 190 + 38 * Board.Components.Count), MinWidth = 640, MinHeight = 260,
                ShowInTaskbar = false, WindowStyle = WindowStyle.ToolWindow, Content = root, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowActivated = !Unattended.Active
            };
            _partTable.SetResourceReference(BackgroundProperty, "B.Surface");
            _partTable.SetResourceReference(ForegroundProperty, "B.Text");
            WindowPlace.FitToScreen(_partTable);
            EventHandler changed = (_, _) => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_partTable != null) Refresh();
            }), System.Windows.Threading.DispatcherPriority.Background);
            EventHandler picked = (_, _) => PickOnBoard();
            W.DocumentChanged += changed;
            Canvas.SelectionChanged += picked;
            _partTable.Closed += (_, _) =>
            {
                W.DocumentChanged -= changed;
                Canvas.SelectionChanged -= picked;
                (_partTable, _partRows) = (null, null);
            };
            _partTable.PreviewKeyDown += (_, e) =>
            {
                if (e.Key != Key.Escape || e.OriginalSource is TextBox) return;
                e.Handled = true;
                _partTable?.Close();
            };
            Lang.Translate(root);
            Fill();
            PickOnBoard();
            _partTable.Show();
            if (Unattended.Active)
            {
                _partTable.UpdateLayout();
                App.SnapshotTarget = VisualTreeHelper.GetChildrenCount(_partTable) > 0 ? VisualTreeHelper.GetChild(_partTable, 0) as FrameworkElement : root;
            }
        }

        /// <summary>The parts an edit made in a part's row goes to: the picked ones where its row is picked, else itself.</summary>
        private List<BoardComponent> EditedWith(string refDes)
        {
            var names = _partRows != null && _partRows.SelectedItems.Contains(refDes) ? _partRows.SelectedItems.Cast<string>() : new[] { refDes };
            return names.Select(n => Board.Find(n)).Where(c => c != null).Select(c => c!).ToList();
        }

        private UIElement PartRow(string refDes)
        {
            var grid = PartGrid();
            var shows = new List<Action<BoardComponent>>();
            void Show()
            {
                if (Board.Find(refDes) is { } c)
                    foreach (var show in shows) show(c);
            }

            // place, angle, side: a locked part keeps them
            void Move(Action<BoardComponent> change)
            {
                var parts = EditedWith(refDes).Where(c => !c.Locked).ToList();
                if (parts.Count == 0) return;
                Canvas.TransformComponents(parts, () => parts.ForEach(change), parts.Count == 1 ? $"{parts[0].RefDes} taşındı" : $"{parts.Count} parça taşındı");
            }

            var name = new TextBlock { Style = S("Text.Body"), FontWeight = FontWeights.SemiBold, Text = refDes };
            Lang.SetKeep(name, true);
            Put(grid, 0, name);
            Put(grid, 1, ValueCell(refDes, shows, Show));

            var footprint = new Button { Style = S("Btn.Ghost"), HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(6, 3, 6, 3), HorizontalAlignment = HorizontalAlignment.Stretch };
            var footprintName = new TextBlock { Style = S("Text.Mono"), FontSize = TypeScale.Body, TextTrimming = TextTrimming.CharacterEllipsis };
            Lang.SetKeep(footprintName, true);
            footprint.Content = footprintName;
            footprint.Click += (_, _) =>
            {
                if (Board.Find(refDes) is { } c) PickFootprint(c, EditedWith(refDes));
            };
            shows.Add(c =>
            {
                var missing = MissingPads(c);
                footprintName.Text = missing == null ? c.FootprintId + " · " + Lang.T("kütüphanede yok") : missing.Count > 0 ? c.FootprintId + " · " + Lang.T("pedi olmayan pin") + ": " + string.Join(", ", missing) : c.FootprintId;
                footprintName.SetResourceReference(TextBlock.ForegroundProperty, missing is { Count: 0 } ? "B.Text" : "B.Danger");
                footprint.ToolTip = missing is { Count: 0 } ? null : footprintName.Text;
            });
            Put(grid, 2, footprint);

            foreach (var (column, read, write) in new (int, Func<BoardComponent, double>, Action<BoardComponent, double>)[] { (3, c => c.X, (c, v) => c.X = v), (4, c => c.Y, (c, v) => c.Y = v) })
            {
                var box = TypedCell(c => Fmt(read(c)), text =>
                {
                    var typed = NumberInput.Read(text, "mm", -1e4, 1e4);
                    if (!typed.Ok) return Theme.NumberCheck.Message(typed, text, "mm");
                    Move(c => write(c, typed.Value));
                    return null;
                }, refDes, shows, Show);
                shows.Add(c => box.IsEnabled = !c.Locked);
                Put(grid, column, box);
            }

            Put(grid, 5, PickCell(new[] { 0, 90, 180, 270 }, v => v + "°", c => ((c.Rotation % 360) + 360) % 360, v => Move(c => c.Rotation = v), refDes, shows));
            Put(grid, 6, PickCell(new[] { CopperLayer.Top, CopperLayer.Bottom }, v => Lang.T(v == CopperLayer.Top ? "Üst" : "Alt"), c => c.Side, v => Move(c => c.Side = v), refDes, shows));

            var locked = new CheckBox { HorizontalAlignment = HorizontalAlignment.Left };
            System.Windows.Automation.AutomationProperties.SetName(locked, Lang.T("Kilitli"));
            locked.Click += (_, _) =>
            {
                bool on = locked.IsChecked == true;
                var parts = EditedWith(refDes);
                Canvas.TransformComponents(parts, () => parts.ForEach(c => c.Locked = on), string.Join(", ", parts.Select(c => c.RefDes)) + (on ? " kilitlendi" : " kilidi açıldı"));
            };
            shows.Add(c => locked.IsChecked = c.Locked);
            Put(grid, 7, locked);

            grid.Tag = (Action)Show;
            Show();
            return grid;
        }

        /// <summary>A cell typed in: taken on Enter or on leaving it; what it can't take is told, and the cell shows the board's own again.</summary>
        private TextBox TypedCell(Func<BoardComponent, string> read, Func<string, string?> commit, string refDes, List<Action<BoardComponent>> shows, Action again)
        {
            var box = new TextBox { MinWidth = 0 };
            string Now() => Board.Find(refDes) is { } c ? read(c) : string.Empty;
            void Commit()
            {
                string typed = box.Text.Trim();
                if (typed.Length == 0 || typed == Now())
                {
                    box.Text = Now();
                    return;
                }

                if (commit(typed) is { } wrong) W.Status = wrong;
                again();
            }

            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) Commit();
                else if (e.Key == Key.Escape) box.Text = Now();
                else return;
                box.SelectAll();
                e.Handled = true;
            };
            box.LostKeyboardFocus += (_, _) => Commit();
            shows.Add(c => box.Text = read(c));
            return box;
        }

        private static ComboBox PickCell<T>(IReadOnlyList<T> choices, Func<T, string> label, Func<BoardComponent, T> read, Action<T> commit, string refDes, List<Action<BoardComponent>> shows)
        {
            var box = new ComboBox { MinWidth = 0 };
            foreach (var choice in choices) box.Items.Add(new ComboBoxItem { Content = label(choice), Tag = choice });
            bool showing = false;
            box.SelectionChanged += (_, _) =>
            {
                if (!showing && box.SelectedItem is ComboBoxItem { Tag: T picked }) commit(picked);
            };
            shows.Add(c =>
            {
                showing = true;
                box.SelectedIndex = choices.ToList().FindIndex(x => EqualityComparer<T>.Default.Equals(x, read(c)));
                box.IsEnabled = !c.Locked;
                showing = false;
            });
            return box;
        }

        private (SchematicPart Part, PartDefinition Def)? PartOf(string refDes) =>
            W.Schematic.FindPart(refDes) is { } part && W.Library.Find(part.PartId) is { } def ? (part, def) : null;

        /// <summary>A part's value as the sheet prints it ("10kΩ").</summary>
        private string ShownValue(BoardComponent c) =>
            PartOf(c.RefDes) is { } own && Editor.SchematicCanvas.ValueText(own.Def, W.Schematic.ResolveParameters(W.Library, own.Part)) is { Length: > 0 } shown ? shown : c.Value;

        /// <summary>The value's cell: typed, picked from the part's own list, or only shown where the part has none to set.</summary>
        private FrameworkElement ValueCell(string refDes, List<Action<BoardComponent>> shows, Action again)
        {
            var own = PartOf(refDes);
            string? key = own?.Def.ValueKey;
            var param = own?.Def.Parameters.FirstOrDefault(p => p.Key == key);
            if (own == null || string.IsNullOrEmpty(key))
            {
                var text = new TextBlock { Style = S("Text.Caption"), TextTrimming = TextTrimming.CharacterEllipsis };
                shows.Add(c => text.Text = Lang.T(ShownValue(c)));
                return text;
            }

            if (param?.Choices is { Length: > 0 } choices)
                return PickCell(choices, c => Lang.T(Editor.SchematicCanvas.ValueText(own.Value.Def, new Dictionary<string, string> { [key] = c })), _ => W.Schematic.ResolveParameters(W.Library, own.Value.Part).TryGetValue(key, out var now)
                    ? choices.FirstOrDefault(c => string.Equals(c, now, StringComparison.OrdinalIgnoreCase)) ?? string.Empty : string.Empty, v => SetValue(refDes, v), refDes, shows);

            return TypedCell(ShownValue, text =>
            {
                if (param != null && SchematicPage.IsQuantity(param))
                {
                    var typed = NumberInput.Read(text, param.Unit, SchematicPage.QuantityMin(param.Unit));
                    if (!typed.Ok) return Theme.NumberCheck.Message(typed, text, param.Unit);
                    text = Theme.NumberText.Quantity(text, typed.Value);
                }

                SetValue(refDes, text);
                return null;
            }, refDes, shows, again);
        }

        /// <summary>Writes a value to the schematic's part, and to the picked ones it is a value for too.</summary>
        internal int SetValue(string refDes, string value)
        {
            if (PartOf(refDes) is not { } own) return 0;
            var parts = EditedWith(refDes).Select(c => PartOf(c.RefDes)).Where(p => p != null && PartValues.ShareValue(own.Def, p.Value.Def)).Select(p => p!.Value).ToList();
            if (parts.Count == 0) return 0;
            var board = Board;
            Edit(parts.Count == 1 ? $"{parts[0].Part.RefDes} değeri: {value}" : $"{parts.Count} parçanın değeri: {value}", () =>
            {
                foreach (var (part, def) in parts) part.Parameters[def.ValueKey!] = value;
                BoardDocument.Synchronize(W.Schematic, W.Library, board);
            });
            return parts.Count;
        }

        /// <summary>The pins a part's footprint has no pad for; null where the library has no such footprint.</summary>
        private List<string>? MissingPads(BoardComponent comp, string? footprint = null)
        {
            if (FootprintLibrary.Get(footprint ?? comp.FootprintId) is not { } fp) return null;
            return PartOf(comp.RefDes) is not { } own ? new List<string>()
                : own.Def.Pins.Select(p => own.Def.ResolvePad(p, W.Schematic.ResolveParameters(W.Library, own.Part))).Where(p => fp.FindPad(p) == null).Distinct().ToList();
        }
    }
}
