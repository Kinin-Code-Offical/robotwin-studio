using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Theme;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [tolerans-zinciri] The assembly's chains of dimensions beside the view: the gap between two faces as a scale (worst case,
    /// ±3σ and the limits), its figures, and every dimension of the chain with its tolerance, edited in its cell. The dimension
    /// pointed at is drawn on the parts. A chain is known by its id, so undo and redo change what is shown, not the window.
    /// </summary>
    internal sealed class ToleranceWindow : Window
    {
        private sealed class Row
        {
            public string Key = string.Empty;
            public Border Back = new Border();
            public TextBlock Name = Cell(), Nominal = Cell(), Deviations = Cell(), Share = Cell();
            public TextBox Tolerance = new TextBox { Margin = new Thickness(0, 2, 8, 2) };
            public Border Bar = new Border { Height = 6, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        }

        private const double BarWidth = 72;

        private readonly WorldPage _page;
        private readonly Button _others;
        private readonly ComboBox _grade = new ComboBox { Width = 130, HorizontalAlignment = HorizontalAlignment.Left };
        private readonly TextBox _name = new TextBox { Width = 300, FontWeight = FontWeights.SemiBold };
        private readonly TextBox _least = new TextBox { Width = 76 }, _most = new TextBox { Width = 76 }, _temperature = new TextBox { Width = 76 };
        private readonly GapScale _scale = new GapScale { Height = 62, Margin = new Thickness(0, 4, 0, 4) };
        private readonly StackPanel _figures = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        private readonly TextBlock _why = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 16, 0, 16), Visibility = Visibility.Collapsed };
        private readonly Grid _table = new Grid();
        private readonly ScrollViewer _scroll;
        private readonly Button _export, _delete;
        private readonly List<Row> _rows = new List<Row>();
        private string _id = string.Empty;
        private bool _quiet;
        private ToleranceLoop? _loop;
        private ToleranceStack? _stack;

        private static T R<T>(string key) => (T)Application.Current.FindResource(key);

        public ToleranceWindow(WorldPage page)
        {
            _page = page;
            Title = Lang.T("Tolerans zinciri");
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            Width = 800;
            Height = 520;
            MinWidth = 700;
            MinHeight = 380;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            WindowPlace.Keep(this, "tolerance");
            ShowInTaskbar = false;
            FontFamily = R<FontFamily>("F.Ui");
            SetResourceReference(ForegroundProperty, "B.Text");

            var root = new DockPanel { Margin = new Thickness(20, 16, 20, 16) };
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            var close = Tool("I.Close", "Kapat", Close);
            close.IsCancel = true;
            _export = Tool("I.Export", "Dışa aktar", Export);
            _delete = Tool("I.Delete", "Zinciri sil", Remove);
            var add = Tool("I.Plus", "Zincir ekle", _page.PickChain);
            foreach (var b in new[] { close, _export, _delete, add })
            {
                DockPanel.SetDock(b, Dock.Right);
                head.Children.Add(b);
            }

            // the chain's name, and beside it the others when there are more
            var named = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
            System.Windows.Automation.AutomationProperties.SetName(_name, Lang.T("Ad"));
            _others = Tool("I.ChevronDown", "Zincirler", Others);
            named.Children.Add(_name);
            named.Children.Add(_others);
            head.Children.Add(named);
            DockPanel.SetDock(head, Dock.Top);
            root.Children.Add(head);

            foreach (var (tag, label) in new[] { ("f", "İnce (f)"), ("m", "Orta (m)"), ("c", "Kaba (c)"), ("v", "Çok kaba (v)") }) _grade.Items.Add(new ComboBoxItem { Tag = tag, Content = label });
            var settings = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            settings.Children.Add(Field("Genel tolerans (ISO 2768)", _grade));
            settings.Children.Add(Field("Alt sınır (mm)", _least));
            settings.Children.Add(Field("Üst sınır (mm)", _most));
            settings.Children.Add(Field("Sıcaklık (°C)", _temperature));
            DockPanel.SetDock(settings, Dock.Top);
            root.Children.Add(settings);
            DockPanel.SetDock(_scale, Dock.Top);
            root.Children.Add(_scale);
            DockPanel.SetDock(_figures, Dock.Top);
            root.Children.Add(_figures);
            DockPanel.SetDock(_why, Dock.Top);
            root.Children.Add(_why);

            foreach (var w in new[] { new GridLength(1, GridUnitType.Star), new GridLength(90), new GridLength(130), new GridLength(140), new GridLength(BarWidth + 8), new GridLength(56) })
                _table.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            _scroll = new ScrollViewer { Content = _table, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            root.Children.Add(_scroll);
            Content = CardWindow.Card(this, root);
            SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "B.Text");

            _grade.SelectionChanged += (_, _) =>
            {
                if (!_quiet && _grade.SelectedItem is ComboBoxItem { Tag: string g } && Chain is { } c && c.Grade != g) _page.EditChain(_id, x => x.Grade = g);
            };
            Commits(_name, () =>
            {
                string n = _name.Text.Trim();
                if (Chain is { } c && n.Length > 0 && n != c.Name) _page.EditChain(_id, x => x.Name = n);
            });
            Commits(_least, TakeLimits);
            Commits(_most, TakeLimits);
            Commits(_temperature, () =>
            {
                if (Chain is not { } c || !Number(_temperature, -273.15, 2000, out double? t) || t == c.TemperatureC) return;
                _page.EditChain(_id, x => x.TemperatureC = t);
            });
            PreviewKeyDown += (_, e) =>
            {
                // undo and redo are the assembly's here too, unless a text is being typed
                if (Keyboard.Modifiers != ModifierKeys.Control || Keyboard.FocusedElement is TextBox { CanUndo: true } || e.Key is not (Key.Z or Key.Y)) return;
                if (e.Key == Key.Z) Workspace.Current.Undo();
                else Workspace.Current.Redo();
                e.Handled = true;
            };
        }

        private ToleranceChain? Chain => _page.ChainOf(_id);

        /// <summary>How many dimensions the chain shows, its worst case (m) and its figures in words: for the checks.</summary>
        internal int Dimensions => _rows.Count;

        internal (double Min, double Max) Worst => _stack?.WorstCase ?? (double.NaN, double.NaN);

        internal string Said => string.Join(" · ", _figures.Children.OfType<StackPanel>().Select(p => string.Join(" ", p.Children.OfType<TextBlock>().Select(t => t.Text))));

        /// <summary>For the checks: a tolerance typed into the first dimension that has it from this mate or part.</summary>
        internal void Type(string key, string text)
        {
            var row = _rows.First(r => r.Key.StartsWith(key, StringComparison.Ordinal));
            row.Tolerance.Text = text;
            Take(row);
        }

        internal void Limits(string least, string most)
        {
            (_least.Text, _most.Text) = (least, most);
            TakeLimits();
        }

        internal void Point(int row) => Show(_rows[row], true);

        /// <summary>Shows a chain.</summary>
        public void Pick(string id)
        {
            _id = id;
            Refresh();
        }

        /// <summary>The world changed: the chains, the picked one's dimensions as the parts stand now, and its figures.</summary>
        public void Refresh()
        {
            var chains = _page.Chains;
            if (chains.Count == 0)
            {
                Close();
                return;
            }

            if (chains.All(c => c.Id != _id)) _id = chains[0].Id;
            var chain = Chain!;
            _quiet = true;
            try
            {
                _others.Visibility = chains.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
                _grade.SelectedIndex = ToleranceText.General.ToList().IndexOf(chain.Grade);
                Put(_name, chain.Name);
                Put(_least, Mm(chain.Least));
                Put(_most, Mm(chain.Most));
                Put(_temperature, chain.TemperatureC?.ToString("0.##", CultureInfo.CurrentCulture) ?? string.Empty);
            }
            finally
            {
                _quiet = false;
            }

            var (loop, why) = _page.LoopOf(chain);
            _loop = loop;
            _stack = null;
            string? wrong = loop == null ? Lang.Event(why!.Value.Text, why.Value.English) : null;
            if (loop != null)
                try
                {
                    _stack = loop.Stack(_page.ChainWorld!, chain);
                }
                catch (ArgumentException)
                {
                    wrong = Lang.T("Bir ölçünün toleransı yok");
                }

            Rows(chain);
            Figures(chain);
            _why.Text = wrong ?? string.Empty;
            _why.Visibility = wrong == null ? Visibility.Collapsed : Visibility.Visible;
            _scale.Visibility = _figures.Visibility = _stack == null ? Visibility.Collapsed : Visibility.Visible;
            _scroll.Visibility = loop == null ? Visibility.Collapsed : Visibility.Visible;
            _export.IsEnabled = _stack != null;
            if (loop != null && IsVisible) _page.ShowDimension(loop, null);
        }

        private void Figures(ToleranceChain chain)
        {
            _figures.Children.Clear();
            if (_stack == null) return;
            _scale.Set(_stack, chain);
            foreach (var f in ToleranceReport.Figures(chain, _stack, Lang.T, CultureInfo.CurrentCulture))
            {
                if (f[0] == Lang.T("Alt sınır") || f[0] == Lang.T("Üst sınır") || f[0] == Lang.T("Sıcaklık")) continue;   // the boxes above say these
                var p = new StackPanel { Margin = new Thickness(0, 0, 28, 0) };
                var name = new TextBlock { Text = f[0], Style = R<Style>("Text.Caption") };
                var value = new TextBlock { Text = f[1], Style = R<Style>("Text.Body"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 0) };
                Lang.SetKeep(name, true);
                Lang.SetKeep(value, true);
                p.Children.Add(name);
                p.Children.Add(value);
                _figures.Children.Add(p);
            }
        }

        private void Rows(ToleranceChain chain)
        {
            var links = _loop?.Links ?? Array.Empty<ToleranceLink>();
            if (!_rows.Select(r => r.Key).SequenceEqual(links.Select(l => l.Key)))
            {
                _table.Children.Clear();
                _table.RowDefinitions.Clear();
                _rows.Clear();
                _table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                string[] heads = { "Ölçü", "Anma (mm)", "Tolerans", "Sapma (mm)", "Pay" };
                for (int c = 0; c < heads.Length; c++) At(new TextBlock { Text = heads[c], Style = R<Style>("Text.Caption"), Margin = new Thickness(0, 0, 8, 4) }, 0, c);
                foreach (var l in links) AddRow(l.Key);
            }

            for (int i = 0; i < links.Count; i++)
            {
                var (row, link) = (_rows[i], links[i]);
                bool own = chain.Own.ContainsKey(link.Key);
                row.Name.Text = ToleranceReport.NameOf(_page.ChainWorld!, link, Lang.T);
                row.Name.ToolTip = null;
                row.Nominal.Text = (link.Direction < 0 ? "−" : "+") + (link.Length * 1000).ToString("0.###", CultureInfo.CurrentCulture);
                Put(row.Tolerance, own ? chain.Own[link.Key] : link.Fixed != null ? string.Empty : chain.Grade);
                row.Tolerance.SetResourceReference(ForegroundProperty, own ? "B.Text" : "B.TextMuted");   // the chain's own class, until the dimension has one
                try
                {
                    var (lower, upper) = ToleranceLoop.Limits(link, chain);
                    row.Deviations.Text = ToleranceReport.Deviations(lower, upper, CultureInfo.CurrentCulture);
                    row.Deviations.ClearValue(TextBlock.ForegroundProperty);
                }
                catch (ArgumentException)
                {
                    row.Deviations.Text = Lang.T("Değeri yok");
                    row.Deviations.SetResourceReference(TextBlock.ForegroundProperty, "B.Danger");
                }

                double share = _stack == null ? 0 : _stack.ShareOf(_stack.Dimensions[i]);
                row.Bar.Width = share * BarWidth;
                row.Share.Text = _stack == null ? string.Empty : ToleranceReport.Percent(share, CultureInfo.CurrentCulture);
            }
        }

        private void AddRow(string key)
        {
            var row = new Row { Key = key };
            _rows.Add(row);
            int at = _table.RowDefinitions.Count;
            _table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            row.Back.CornerRadius = new CornerRadius(4);
            row.Back.Margin = new Thickness(-6, 0, 0, 0);
            Grid.SetColumnSpan(row.Back, _table.ColumnDefinitions.Count);
            At(row.Back, at, 0);
            row.Bar.SetResourceReference(Border.BackgroundProperty, "B.Accent");
            foreach (var t in new[] { row.Name, row.Nominal, row.Deviations, row.Share }) Lang.SetKeep(t, true);
            At(row.Name, at, 0);
            At(row.Nominal, at, 1);
            At(row.Tolerance, at, 2);
            At(row.Deviations, at, 3);
            At(row.Bar, at, 4);
            At(row.Share, at, 5);
            System.Windows.Automation.AutomationProperties.SetName(row.Tolerance, Lang.T("Tolerans"));
            _checks[row.Tolerance] = NumberCheck.Attach(row.Tolerance, t => Reads(row, t));
            Commits(row.Tolerance, () => Take(row));
            row.Tolerance.GotKeyboardFocus += (_, _) => Show(row, true);
            row.Tolerance.LostKeyboardFocus += (_, _) => Show(row, false);
            foreach (var e in new FrameworkElement[] { row.Back, row.Name, row.Nominal, row.Tolerance, row.Deviations, row.Bar, row.Share })
            {
                e.MouseEnter += (_, _) => Show(row, true);
                e.MouseLeave += (_, _) => Show(row, false);
            }
        }

        private readonly Dictionary<TextBox, NumberCheck> _checks = new Dictionary<TextBox, NumberCheck>();

        /// <summary>A row pointed at: its dimension drawn on the parts; none: the whole gap.</summary>
        private void Show(Row row, bool on)
        {
            foreach (var r in _rows) r.Back.Background = Brushes.Transparent;
            if (on) row.Back.SetResourceReference(Border.BackgroundProperty, "B.Selection");
            if (_loop is { } loop) _page.ShowDimension(loop, on ? loop.Links.FirstOrDefault(l => l.Key == row.Key) : null);
        }

        private double SizeOf(Row row) => _loop?.Links.FirstOrDefault(l => l.Key == row.Key)?.Length ?? 0;

        /// <summary>How a typed tolerance reads at the dimension's size, or why it cannot be taken.</summary>
        private (string Note, bool Ok) Reads(Row row, string text)
        {
            try
            {
                var (lower, upper) = ToleranceText.Read(text, SizeOf(row));
                return ("= " + ToleranceReport.Deviations(lower, upper, CultureInfo.CurrentCulture) + " mm", true);
            }
            catch (ArgumentException)
            {
                return (Lang.T(ToleranceText.General.Contains(text.Trim()) ? "Bu ölçüde değeri yok" : "Yazılışı: f, m, c, v · H7, g6 · ±0,1 · +0,1/−0,05"), false);
            }
        }

        private void Take(Row row)
        {
            if (Chain is not { } chain) return;
            string t = row.Tolerance.Text.Trim(), was = row.Tolerance.Tag as string ?? string.Empty;
            if (t == was) return;
            if (!_checks[row.Tolerance].Taken())
            {
                Put(row.Tolerance, was);
                return;
            }

            _page.EditChain(_id, x =>
            {
                if (t.Length == 0 || t == x.Grade) x.Own.Remove(row.Key);
                else x.Own[row.Key] = t;
            });
        }

        private void TakeLimits()
        {
            if (Chain is not { } chain || !Number(_least, -1e6, 1e6, out double? least) || !Number(_most, -1e6, 1e6, out double? most)) return;
            var (l, m) = (least / 1000, most / 1000);
            if (Same(l, chain.Least) && Same(m, chain.Most)) return;
            if (l > m) (l, m) = (m, l);
            _page.EditChain(_id, x => (x.Least, x.Most) = (l, m));

            static bool Same(double? a, double? b) => a == null ? b == null : b != null && Math.Abs(a.Value - b.Value) < 1e-12;
        }

        /// <summary>A box that may stand empty: false when what is typed cannot be taken.</summary>
        private static bool Number(TextBox box, double min, double max, out double? value)
        {
            value = null;
            if (box.Text.Trim().Length == 0) return true;
            if (!NumberCheck.TryTake(box, out double v, string.Empty, min, max)) return false;
            value = v;
            return true;
        }

        /// <summary>The assembly's chains, to pick another.</summary>
        private void Others()
        {
            var menu = new ContextMenu { PlacementTarget = _name, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (var c in _page.Chains)
            {
                string id = c.Id;
                var item = new MenuItem { Header = new TextBlock { Text = c.Name }, IsChecked = id == _id };
                Lang.SetKeep(item, true);
                item.Click += (_, _) => Pick(id);
                menu.Items.Add(item);
            }

            menu.IsOpen = true;
        }

        private void Remove()
        {
            if (Chain is { } chain) _page.RemoveChain(chain);
        }

        private void Export()
        {
            if (Chain is not { } chain || _loop is not { } loop || _stack is not { } stack || _page.ChainWorld is not { } world) return;
            string name = string.Concat(chain.Name.Split(System.IO.Path.GetInvalidFileNameChars())).Replace(' ', '-');
            var dlg = new SaveFileDialog { Filter = Lang.Filter("PDF belgesi (*.pdf)|*.pdf|CSV dosyası (*.csv)|*.csv"), FileName = name + ".pdf", DefaultExt = ".pdf" };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                if (dlg.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) SafeFile.WriteAllText(dlg.FileName, ToleranceReport.Csv(world, chain, loop, stack, Lang.T));
                else SafeFile.WriteAllBytes(dlg.FileName, ToleranceReport.Pdf(world, chain, loop, stack, Lang.T, Lang.Culture));
                Workspace.Current.Status = string.Format(CultureInfo.CurrentCulture, Lang.T("Dışa aktarıldı: {0}"), dlg.FileName);
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                Workspace.Current.Status = Lang.T("Kaydedilemedi: " + Lang.Of(ex));
            }
        }

        // ------------------------------------------------------------------ building

        private static Button Tool(string icon, string name, Action click)
        {
            var b = new Button { Style = R<Style>("Btn.Icon"), Margin = new Thickness(4, 0, 0, 0), ToolTip = Lang.T(name), Content = new Icon { Data = R<Geometry>(icon), Size = 16 } };
            System.Windows.Automation.AutomationProperties.SetName(b, Lang.T(name));
            b.Click += (_, _) => click();
            return b;
        }

        private static FrameworkElement Field(string label, Control box)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 12, 6) };
            sp.Children.Add(new TextBlock { Text = label, Style = R<Style>("Text.Caption"), Margin = new Thickness(0, 0, 0, 2) });
            sp.Children.Add(box);
            System.Windows.Automation.AutomationProperties.SetName(box, Lang.T(label));
            return sp;
        }

        private static TextBlock Cell() => new TextBlock { Style = R<Style>("Text.Body"), Margin = new Thickness(0, 4, 8, 4), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };

        private void At(UIElement e, int row, int col)
        {
            Grid.SetRow(e, row);
            Grid.SetColumn(e, col);
            _table.Children.Add(e);
        }

        /// <summary>A box taken with Enter or by leaving it; Escape puts back what it showed.</summary>
        private void Commits(TextBox box, Action take)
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
                else if (e.Key == Key.Escape && box.Tag is string shown && box.Text != shown)
                {
                    box.Text = shown;
                    box.SelectAll();
                    e.Handled = true;
                }
            };
        }

        private void Put(TextBox box, string text)
        {
            box.Tag = text;
            if (box.Text == text) return;
            if (_checks.TryGetValue(box, out var check)) check.SetQuietly(text);
            else box.Text = text;
        }

        private static string Mm(double? m) => m == null ? string.Empty : (m.Value * 1000).ToString("0.####", CultureInfo.CurrentCulture);
    }

    /// <summary>[tolerans-zinciri] The gap to scale: its worst case as a band, ±3σ inside it, its limits as lines, the nominal as a mark; what falls outside a limit in the fault colour.</summary>
    internal sealed class GapScale : FrameworkElement
    {
        private ToleranceStack? _stack;
        private double? _least, _most;

        public void Set(ToleranceStack stack, ToleranceChain chain)
        {
            (_stack, _least, _most) = (stack, chain.Least, chain.Most);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (_stack is not { } stack || ActualWidth < 60) return;
            var worst = stack.WorstCase;
            double sigma = 3 * stack.Sigma;
            double lo = Math.Min(worst.Min, _least ?? worst.Min), hi = Math.Max(worst.Max, _most ?? worst.Max);
            double room = Math.Max(hi - lo, 1e-9);
            const double side = 44, top = 22, high = 14;
            double X(double v) => side + (v - lo) / room * (ActualWidth - 2 * side);
            Brush B(string key) => (Brush)FindResource(key);
            void Band(double a, double b, Brush brush)
            {
                if (b > a) dc.DrawRectangle(brush, null, new Rect(X(a), top, Math.Max(1, X(b) - X(a)), high));
            }

            Band(worst.Min, worst.Max, B("B.BorderStrong"));
            Band(Math.Max(worst.Min, stack.Mean - sigma), Math.Min(worst.Max, stack.Mean + sigma), B("B.Accent"));
            if (_least is { } least) Band(worst.Min, Math.Min(least, worst.Max), B("B.Danger"));
            if (_most is { } most) Band(Math.Max(most, worst.Min), worst.Max, B("B.Danger"));

            var line = new Pen(B("B.Text"), 1.5);
            var limit = new Pen(B("B.Danger"), 1.5);
            foreach (var (v, pen) in new (double?, Pen)[] { (stack.Nominal, line), (_least, limit), (_most, limit) })
                if (v is { } at) dc.DrawLine(pen, new Point(X(at), top - 4), new Point(X(at), top + high + 4));

            void Text(double v, double y, Brush brush)
            {
                var t = new FormattedText((v * 1000).ToString("0.###", CultureInfo.CurrentCulture), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface((FontFamily)FindResource("F.Ui"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), TypeScale.Caption, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                dc.DrawText(t, new Point(Math.Max(0, Math.Min(ActualWidth - t.Width, X(v) - t.Width / 2)), y));
            }

            if (_least is { } l) Text(l, 0, B("B.TextSecondary"));
            if (_most is { } m) Text(m, 0, B("B.TextSecondary"));
            Text(worst.Min, top + high + 6, B("B.TextMuted"));
            Text(worst.Max, top + high + 6, B("B.TextMuted"));
            if (X(worst.Max) - X(worst.Min) > 140) Text(stack.Nominal, top + high + 6, B("B.Text"));
        }
    }
}
