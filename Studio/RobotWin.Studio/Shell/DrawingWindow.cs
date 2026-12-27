using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotWin.Studio.Theme;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [kesit-gorunus] A part's technical drawing before it is saved: the sheet as it goes out, sections and details laid on
    /// it by the mouse and set by number beside it, and the file it is saved as. What it is left with is kept with the part by whoever opened it.
    /// </summary>
    internal sealed class DrawingWindow : Window
    {
        /// <summary>One section's or detail's line in the list beside the sheet.</summary>
        private sealed class Row
        {
            public Border Back = new Border { CornerRadius = new CornerRadius(4), Margin = new Thickness(-6, 0, -4, 0) };
            public ComboBox First = new ComboBox { Margin = new Thickness(0, 2, 8, 2) }, Scale = new ComboBox { Margin = new Thickness(0, 2, 8, 2) };
            public TextBox X = Box(), Y = Box(), R = Box();
            public ToggleButton? Flip;
        }

        private static readonly (string Name, string Title)[] MainViews = { ("front", "Önden"), ("top", "Üstten"), ("left", "Soldan") };
        private static readonly double[] DetailScales = { 100, 50, 20, 10, 5, 2, 1, 0.5, 0.2, 0.1 };

        private readonly SheetDrawer _drawer;
        private readonly SheetCanvas _canvas;
        private readonly string _name;
        private readonly List<SheetSetup> _undo = new List<SheetSetup>(), _redo = new List<SheetSetup>();
        private readonly ToggleButton _upright, _level, _detail, _hidden;
        private readonly Button _back, _again, _export;
        private readonly TextBlock _sheet = new TextBlock { Style = R<Style>("Text.Caption"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        private readonly TextBlock _missing = new TextBlock { Style = R<Style>("Text.Caption"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        private readonly ProgressBar _busy = new ProgressBar { Height = 2, IsIndeterminate = true, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed };
        private readonly Grid _cuts = new Grid(), _details = new Grid { Margin = new Thickness(0, 16, 0, 0) };
        private readonly ScrollViewer _side;
        private readonly List<Row> _rows = new List<Row>();
        private WorldDrawing.PartDrawing? _drawing;
        private SheetSetup? _wanted;
        private bool _drawingNow, _quiet;

        private static T R<T>(string key) => (T)Application.Current.FindResource(key);

        public DrawingWindow(Window? owner, string name, MeshModel mesh, string material, double massKg, SheetSetup? setup)
        {
            _name = name;
            Setup = setup?.Clone() ?? new SheetSetup();
            _drawer = new SheetDrawer(name, mesh, material, massKg);
            _canvas = new SheetCanvas(_drawer);
            CardWindow.Chrome(this, owner, "Teknik resim");
            SizeToContent = SizeToContent.Manual;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            Width = 1240;
            Height = 800;
            MinWidth = 760;
            MinHeight = 480;
            WindowPlace.Keep(this, "drawing");

            var root = new DockPanel { Margin = new Thickness(20, 16, 20, 20) };
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            var close = Tool("I.Close", "Kapat", Close);
            close.IsCancel = true;
            _export = Tool("I.Export", "Dışa aktar", Export);
            foreach (var b in new[] { close, _export })
            {
                DockPanel.SetDock(b, Dock.Right);
                head.Children.Add(b);
            }

            var bar = new StackPanel { Orientation = Orientation.Horizontal };
            _upright = Pick("I.CutUpright", "Dikey kesit", SheetTool.Upright);
            _level = Pick("I.CutLevel", "Yatay kesit", SheetTool.Level);
            _detail = Pick("I.DetailView", "Ayrıntı", SheetTool.Detail);
            _hidden = Toggle("I.HiddenLines", "Gizli çizgiler");
            _hidden.Click += (_, _) => Change(s => s.Hidden = _hidden.IsChecked == true);
            _back = Tool("I.Undo", "Geri al", Undo);
            _again = Tool("I.Redo", "Yinele", Redo);
            foreach (var b in new FrameworkElement[] { _upright, _level, _detail, Gap(), _hidden, Tool("I.ZoomFit", "Sığdır", _canvas.Fit), Gap(), _back, _again }) bar.Children.Add(b);
            DockPanel.SetDock(bar, Dock.Right);
            bar.Margin = new Thickness(0, 0, 16, 0);
            head.Children.Add(bar);

            var named = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
            var title = new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, Style = R<Style>("Text.Body"), VerticalAlignment = VerticalAlignment.Center, MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis };
            foreach (var t in new[] { title, _sheet, _missing }) Lang.SetKeep(t, true);
            _missing.SetResourceReference(TextBlock.ForegroundProperty, "B.Warning");
            named.Children.Add(title);
            named.Children.Add(_sheet);
            named.Children.Add(_missing);
            head.Children.Add(named);
            DockPanel.SetDock(head, Dock.Top);
            root.Children.Add(head);

            foreach (double w in new double[] { 28, 72, 84, 32 }) _cuts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
            _cuts.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            foreach (double w in new double[] { 28, 88, 62, 62, 62, 112 }) _details.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
            _details.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var lists = new StackPanel { Margin = new Thickness(16, 0, 8, 0) };
            lists.Children.Add(_cuts);
            lists.Children.Add(_details);
            _side = new ScrollViewer { Content = lists, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            DockPanel.SetDock(_side, Dock.Right);
            root.Children.Add(_side);
            var paper = new Border { CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Child = new Grid { Children = { _canvas, _busy } } };
            paper.SetResourceReference(Border.BorderBrushProperty, "B.Border");
            root.Children.Add(paper);
            Content = CardWindow.Card(this, root);
            SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "B.Text");

            _canvas.Cut += s => Change(x => x.Sections.Add(s), Setup.Sections.Count);
            _canvas.Circled += d => Change(x => x.Details.Add(d), Setup.Sections.Count + Setup.Details.Count);
            _canvas.CutMoved += (k, s) => Change(x => x.Sections[k] = s, k);
            _canvas.CircleMoved += (k, d) => Change(x => x.Details[k - x.Sections.Count] = d, k);
            _canvas.Picked += Select;
            PreviewKeyDown += Keys;
            Sync();
            Redraw();
        }

        /// <summary>What the sheet shows now.</summary>
        public SheetSetup Setup { get; private set; }

        /// <summary>For the checks: the sheet as drawn, once it is what the setup asks for.</summary>
        internal WorldDrawing.PartDrawing? Drawn => _drawingNow || _wanted != null ? null : _drawing;

        internal SheetCanvas Canvas => _canvas;

        internal int Rows => _rows.Count;

        /// <summary>For the checks: a number typed into a line's first, second or third box.</summary>
        internal void Type(int row, int box, string text)
        {
            var r = _rows[row];
            var b = box == 0 ? r.X : box == 1 ? r.Y : r.R;
            b.Text = text;
            Take(row);
        }

        internal void Take(SheetTool tool) => Use(tool);

        internal void Press(Key key) => Pressed(key, ModifierKeys.None);

        // ------------------------------------------------------------------ the setup

        /// <summary>One change of the sheet: undone in one step, drawn anew; <paramref name="select"/> is picked after it.</summary>
        private void Change(Action<SheetSetup> change, int? select = null)
        {
            if (_quiet) return;
            var next = Setup.Clone();
            change(next);
            if (next.Same(Setup)) return;
            _undo.Add(Setup);
            _redo.Clear();
            Become(next, select);
        }

        private void Become(SheetSetup next, int? select)
        {
            Setup = next;
            Use(SheetTool.Select);
            int count = next.Sections.Count + next.Details.Count;
            _canvas.Selected = select ?? (_canvas.Selected < count ? _canvas.Selected : -1);
            Sync();
            Redraw();
        }

        private void Undo() => Step(_undo, _redo);

        private void Redo() => Step(_redo, _undo);

        private void Step(List<SheetSetup> from, List<SheetSetup> to)
        {
            if (from.Count == 0) return;
            to.Add(Setup);
            var next = from[from.Count - 1];
            from.RemoveAt(from.Count - 1);
            Become(next, null);
        }

        private void Remove(int k)
        {
            if (k < 0) return;
            _canvas.Selected = -1;
            Change(s =>
            {
                if (k < s.Sections.Count) s.RemoveSection(k);
                else s.Details.RemoveAt(k - s.Sections.Count);
            }, -1);
        }

        private void Select(int k)
        {
            _canvas.Selected = k;
            for (int i = 0; i < _rows.Count; i++) Lit(i);
            if (k >= 0 && k < _rows.Count) _rows[k].Back.BringIntoView();
        }

        private void Lit(int row)
        {
            if (row == _canvas.Selected) _rows[row].Back.SetResourceReference(Border.BackgroundProperty, "B.Selection");
            else _rows[row].Back.Background = Brushes.Transparent;
        }

        /// <summary>Draws the setup away from the window's thread; what changes meanwhile is drawn after it, only the last of it.</summary>
        private async void Redraw()
        {
            _wanted = Setup;
            if (_drawingNow) return;
            _drawingNow = true;
            var wait = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            wait.Tick += (_, _) => _busy.Visibility = Visibility.Visible;
            wait.Start();
            try
            {
                while (_wanted is { } setup)
                {
                    _wanted = null;
                    var made = await Task.Run(() => _drawer.Draw(setup));
                    _drawing = made;
                    _canvas.Show(made, setup);
                    _sheet.Text = made.SheetName + " · " + WorldDrawing.ScaleText(made.Scale);
                    _missing.Text = made.LeftOut.Count > 0 ? Lang.T("Çizilemedi: ") + string.Join(", ", made.LeftOut) : string.Empty;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or ArithmeticException)
            {
                _wanted = null;
                _missing.Text = Lang.T("Çizilemedi: ") + Lang.Of(ex);
            }
            finally
            {
                wait.Stop();
                _busy.Visibility = Visibility.Collapsed;
                _drawingNow = false;
                _export.IsEnabled = _drawing != null;
            }
        }

        // ------------------------------------------------------------------ the tools

        private void Use(SheetTool tool)
        {
            _canvas.Tool = tool;
            (_upright.IsChecked, _level.IsChecked, _detail.IsChecked) = (tool == SheetTool.Upright, tool == SheetTool.Level, tool == SheetTool.Detail);
        }

        private void Keys(object sender, KeyEventArgs e)
        {
            if (Keyboard.FocusedElement is TextBox { CanUndo: true } && Keyboard.Modifiers == ModifierKeys.Control) return;
            if (Keyboard.FocusedElement is TextBox && e.Key is Key.Delete or Key.Enter) return;
            if (Keyboard.FocusedElement is TextBox && e.Key == Key.Escape && _canvas.Tool == SheetTool.Select) return;
            e.Handled = Pressed(e.Key, Keyboard.Modifiers);
        }

        private bool Pressed(Key key, ModifierKeys with)
        {
            if (with == ModifierKeys.Control && key == Key.Z) Undo();
            else if (with == ModifierKeys.Control && key == Key.Y || with == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.Z) Redo();
            else if (with != ModifierKeys.None) return false;
            else if (key == Key.Delete && _canvas.Selected >= 0) Remove(_canvas.Selected);
            else if (key == Key.Escape && _canvas.Tool != SheetTool.Select) Use(SheetTool.Select);
            else if (key == Key.Escape && _canvas.Selected >= 0) Select(-1);
            else if (key == Key.Enter && _canvas.Tool != SheetTool.Select) LayInTheMiddle();
            else return false;
            return true;
        }

        /// <summary>The picked tool from the keyboard: a section through the part's middle, a detail at the top view's middle; its place is typed then.</summary>
        private void LayInTheMiddle()
        {
            if (_drawing is not { } d) return;
            var tool = _canvas.Tool;
            if (tool == SheetTool.Detail)
                Change(s => s.Details.Add(new SheetDetail { View = "top", XMm = Short(d.WidthMm / 2), YMm = Short(d.DepthMm / 2), RadiusMm = Short(Math.Max(d.WidthMm, d.DepthMm) / 8) }), Setup.Sections.Count + Setup.Details.Count);
            else
                Change(s => s.Sections.Add(tool == SheetTool.Upright ? new SheetSection { Axis = "x", AtMm = Short(d.WidthMm / 2) } : new SheetSection { Axis = "y", AtMm = Short(d.DepthMm / 2) }), Setup.Sections.Count);

            static double Short(double mm) => Math.Round(mm, 4);
        }

        private void Export()
        {
            if (_drawing == null) return;
            string file = string.Concat(_name.Split(Path.GetInvalidFileNameChars())).Replace(' ', '-');
            var dlg = new SaveFileDialog { Filter = Lang.Filter(PartDrawings.Pdf + "|" + PartDrawings.Svg + "|" + PartDrawings.Dxf), FileName = file + ".pdf", DefaultExt = ".pdf" };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                SafeFile.WriteAllBytes(dlg.FileName, Bytes(dlg.FileName, dlg.FilterIndex - 3));
                Workspace.Current.Status = string.Format(CultureInfo.CurrentCulture, Lang.T("Teknik resim kaydedildi: {0}"), Path.GetFileName(dlg.FileName));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Dialog.Fail(this, "Kaydedilemedi", ex);
            }
        }

        internal byte[] Bytes(string path, int view) => Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".dxf" => WorldDrawing.Dxf(_drawer.Mesh, PartDrawings.View(view)).Bytes(),
            ".svg" => Encoding.UTF8.GetBytes(_drawing!.Plot.Svg()),
            _ => _drawing!.Plot.Pdf()
        };

        // ------------------------------------------------------------------ the list

        private void Sync()
        {
            _quiet = true;
            try
            {
                _hidden.IsChecked = Setup.Hidden;
                _back.IsEnabled = _undo.Count > 0;
                _again.IsEnabled = _redo.Count > 0;
                _side.Visibility = Setup.Sections.Count + Setup.Details.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                int sections = _rows.Count(r => r.Flip != null);
                if (sections != Setup.Sections.Count || _rows.Count - sections != Setup.Details.Count) Lines();
                for (int k = 0; k < _rows.Count; k++)
                {
                    var row = _rows[k];
                    if (k < Setup.Sections.Count)
                    {
                        var s = Setup.Sections[k];
                        Choose(row.First, s.Axis);
                        Put(row.X, s.AtMm);
                        row.Flip!.IsChecked = s.Flip;
                    }
                    else
                    {
                        var d = Setup.Details[k - Setup.Sections.Count];
                        Choose(row.First, d.View);
                        Put(row.X, d.XMm);
                        Put(row.Y, d.YMm);
                        Put(row.R, d.RadiusMm);
                        if (d.Scale is double own && row.Scale.Items.OfType<ComboBoxItem>().All(i => !own.Equals(i.Tag))) row.Scale.Items.Add(new ComboBoxItem { Tag = own, Content = WorldDrawing.ScaleText(own) });
                        Choose(row.Scale, d.Scale);
                    }

                    Lit(k);
                }
            }
            finally
            {
                _quiet = false;
            }

            static void Choose(ComboBox box, object? tag) => box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => Equals(i.Tag, tag));
        }

        /// <summary>The list's lines made anew, one for each section and each detail.</summary>
        private void Lines()
        {
            _rows.Clear();
            Head(_cuts, Setup.Sections.Count, "Eksen", "Yer (mm)");
            for (int k = 0; k < Setup.Sections.Count; k++)
            {
                int at = k;
                var row = new Row();
                foreach (string axis in new[] { "x", "y", "z" }) row.First.Items.Add(new ComboBoxItem { Tag = axis, Content = axis.ToUpperInvariant() });
                row.First.SelectionChanged += (_, _) =>
                {
                    if (row.First.SelectedItem is ComboBoxItem { Tag: string axis }) Change(s => Turn(s.Sections[at], axis), at);
                };
                row.Flip = Toggle("I.FlipSide", "Öbür yandan bak");
                row.Flip.Click += (_, _) => Change(s => s.Sections[at].Flip = row.Flip.IsChecked == true, at);
                Line(_cuts, row, at, (row.First, 1, "Eksen"), (row.X, 2, "Yer (mm)"), (row.Flip, 3, null));
            }

            Head(_details, Setup.Details.Count, "Görünüş", "X (mm)", "Y (mm)", "R (mm)", "Ölçek");
            for (int k = 0; k < Setup.Details.Count; k++)
            {
                int i = k, at = Setup.Sections.Count + k;
                var row = new Row();
                foreach (var (name, title) in MainViews) row.First.Items.Add(new ComboBoxItem { Tag = name, Content = title });
                for (int s = 0; s < Setup.Sections.Count; s++) row.First.Items.Add(new ComboBoxItem { Tag = SheetSetup.Letter(s), Content = SheetSetup.Letter(s) + "–" + SheetSetup.Letter(s) });
                row.First.SelectionChanged += (_, _) =>
                {
                    if (row.First.SelectedItem is ComboBoxItem { Tag: string view }) Change(s => s.Details[i].View = view, at);
                };
                row.Scale.Items.Add(new ComboBoxItem { Content = "Otomatik" });
                foreach (double s in DetailScales) row.Scale.Items.Add(new ComboBoxItem { Tag = s, Content = WorldDrawing.ScaleText(s) });
                row.Scale.SelectionChanged += (_, _) =>
                {
                    if (row.Scale.SelectedItem is ComboBoxItem c) Change(s => s.Details[i].Scale = c.Tag as double?, at);
                };
                Line(_details, row, at, (row.First, 1, "Görünüş"), (row.X, 2, "X (mm)"), (row.Y, 3, "Y (mm)"), (row.R, 4, "R (mm)"), (row.Scale, 5, "Ölçek"));
            }

            Lang.Translate(_side);
        }

        /// <summary>A section turned to another axis: through the part's middle where its place is not on it.</summary>
        private void Turn(SheetSection s, string axis)
        {
            s.Axis = axis;
            if (s.AtMm >= _drawer.Along(axis)) s.AtMm = Math.Round(_drawer.Along(axis) / 2, 4);
        }

        private static void Head(Grid table, int lines, params string[] names)
        {
            table.Children.Clear();
            table.RowDefinitions.Clear();
            table.Visibility = lines > 0 ? Visibility.Visible : Visibility.Collapsed;
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int c = 0; c < names.Length; c++) At(table, new TextBlock { Text = names[c], Style = R<Style>("Text.Caption"), Margin = new Thickness(0, 0, 8, 4) }, 0, c + 1);
        }

        private void Line(Grid table, Row row, int number, params (Control Box, int Column, string? Name)[] boxes)
        {
            _rows.Add(row);
            int at = table.RowDefinitions.Count;
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetColumnSpan(row.Back, table.ColumnDefinitions.Count);
            At(table, row.Back, at, 0);
            var letter = new TextBlock { Text = SheetSetup.Letter(number), Style = R<Style>("Text.Body"), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            Lang.SetKeep(letter, true);
            At(table, letter, at, 0);
            var delete = Tool("I.Delete", "Sil", () => Remove(number));
            At(table, delete, at, table.ColumnDefinitions.Count - 1);
            foreach (var (box, column, name) in boxes)
            {
                At(table, box, at, column);
                if (name != null) System.Windows.Automation.AutomationProperties.SetName(box, SheetSetup.Letter(number) + " " + Lang.T(name));
                if (box is TextBox t) Commits(t, () => Take(number));
            }

            foreach (var e in table.Children.OfType<FrameworkElement>().Where(e => Grid.GetRow(e) == at))
            {
                e.PreviewMouseLeftButtonDown += (_, _) => Select(number);
                e.GotKeyboardFocus += (_, _) => Select(number);
            }
        }

        /// <summary>A line's numbers as they are typed; one that cannot be is refused with why, and what was there comes back.</summary>
        private void Take(int k)
        {
            if (_quiet || k >= _rows.Count) return;
            var row = _rows[k];
            if (k < Setup.Sections.Count)
            {
                if (!Typed(row.X)) return;
                double size = _drawer.Along(Setup.Sections[k].Axis);
                if (NumberCheck.TryTake(row.X, out double at, string.Empty, 0.001, Math.Round(size - 0.001, 3))) Change(s => s.Sections[k].AtMm = at, k);
                return;
            }

            if (!Typed(row.X) && !Typed(row.Y) && !Typed(row.R)) return;
            if (NumberCheck.TryTake(row.X, out double x, string.Empty, -1e5, 1e5) && NumberCheck.TryTake(row.Y, out double y, string.Empty, -1e5, 1e5) && NumberCheck.TryTake(row.R, out double r, string.Empty, 0.01, 1e5))
                Change(s =>
                {
                    var d = s.Details[k - s.Sections.Count];
                    var was = Setup.Details[k - s.Sections.Count];
                    (d.XMm, d.YMm, d.RadiusMm) = (Typed(row.X) ? x : was.XMm, Typed(row.Y) ? y : was.YMm, Typed(row.R) ? r : was.RadiusMm);
                }, k);
        }

        private static bool Typed(TextBox box) => box.Text != box.Tag as string;

        // ------------------------------------------------------------------ building

        private static TextBox Box() => new TextBox { Margin = new Thickness(0, 2, 8, 2) };

        private static FrameworkElement Gap() => new FrameworkElement { Width = 12 };

        private static Button Tool(string icon, string name, Action click)
        {
            var b = new Button { Style = R<Style>("Btn.Icon"), Margin = new Thickness(4, 0, 0, 0), ToolTip = Lang.T(name), Content = new Icon { Data = R<Geometry>(icon), Size = 16 } };
            System.Windows.Automation.AutomationProperties.SetName(b, Lang.T(name));
            b.Click += (_, _) => click();
            return b;
        }

        private static ToggleButton Toggle(string icon, string name)
        {
            var b = new ToggleButton { Style = R<Style>("Toggle.Tool"), Margin = new Thickness(4, 0, 0, 0), ToolTip = Lang.T(name), Content = new Icon { Data = R<Geometry>(icon), Size = 16 } };
            System.Windows.Automation.AutomationProperties.SetName(b, Lang.T(name));
            return b;
        }

        private ToggleButton Pick(string icon, string name, SheetTool tool)
        {
            var b = Toggle(icon, name);
            b.Click += (_, _) => Use(b.IsChecked == true ? tool : SheetTool.Select);
            return b;
        }

        private static void At(Grid table, UIElement e, int row, int column)
        {
            Grid.SetRow(e, row);
            Grid.SetColumn(e, column);
            table.Children.Add(e);
        }

        /// <summary>A box taken with Enter or by leaving it; Escape puts back what it showed.</summary>
        private static void Commits(TextBox box, Action take)
        {
            box.LostKeyboardFocus += (_, _) => take();
            box.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    take();
                    box.SelectAll();
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape && Typed(box))
                {
                    box.Text = box.Tag as string ?? string.Empty;
                    box.SelectAll();
                    e.Handled = true;
                }
            };
        }

        private static void Put(TextBox box, double mm)
        {
            string text = mm.ToString("0.####", CultureInfo.CurrentCulture);
            box.Tag = text;
            if (box.Text != text) box.Text = text;
        }
    }
}
