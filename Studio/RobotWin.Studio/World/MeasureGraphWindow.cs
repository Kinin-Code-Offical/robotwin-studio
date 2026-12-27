using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using RobotTwin.CoreSim.Automation;
using RobotWin.Studio.Analysis;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [olcum-grafigi] An experiment metric's measurement graph in the node editor: channels through filters, a derivative,
    /// an integral, arithmetic and thresholds, reduced (RMS, mean, a spectrum's peak, an edge's time) into the criterion
    /// whose value the metric is. The settings of the node picked are at the right; what is wrong with the graph under it;
    /// "Dene" runs the experiment once and writes each link's value on it. The graph is the experiment file's, so the
    /// headless runner and the API measure the same.
    /// </summary>
    internal sealed class MeasureGraphWindow : Window
    {
        private MeasureGraph _graph;
        private readonly SnapshotUndo<MeasureGraph> _history;   // [dugum-geri-al]
        private readonly List<string> _sources;
        private readonly Func<MeasureGraph, MeasureResult>? _trial;
        private readonly NodeCanvas _canvas = new NodeCanvas();
        private readonly LinePlot _plot = new LinePlot { Title = "İzler", XLabel = "t (s)", Height = 190, Margin = new Thickness(8, 6, 8, 4), Visibility = Visibility.Collapsed };
        private readonly StackPanel _settings = new StackPanel { Margin = new Thickness(14, 12, 14, 12) };
        private readonly TextBlock _problems = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 12, 0) };
        private readonly Button _try;
        private readonly Button _ok;
        private readonly Popup _add = new Popup { StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.MousePoint };
        private Point _addAt;
        private MeasureResult? _result;

        private static T R<T>(string key) => (T)Application.Current.FindResource(key);

        private static string T(string s) => Shell.Lang.T(s);

        /// <summary>The add menu: its label, the kind, the settings it starts with.</summary>
        private static readonly (string Label, string Group, string Kind, string? Key, string? Value)[] Menu =
        {
            ("Kanal", "Kanal", "channel", null, null),
            ("Alçak geçiren süzgeç", "İşlem", "lowpass", null, null),
            ("Yüksek geçiren süzgeç", "İşlem", "highpass", null, null),
            ("Türev", "İşlem", "derivative", null, null),
            ("İntegral", "İşlem", "integral", null, null),
            ("Ölçek", "İşlem", "scale", null, null),
            ("Mutlak değer", "İşlem", "abs", null, null),
            ("İki kanal (A − B, A × B …)", "İşlem", "math", null, null),
            ("Eşik", "İşlem", "threshold", null, null),
            ("RMS", "Özet", "reduce", "how", "rms"),
            ("Ortalama", "Özet", "reduce", "how", "mean"),
            ("En büyük", "Özet", "reduce", "how", "max"),
            ("En küçük", "Özet", "reduce", "how", "min"),
            ("Aralık", "Özet", "reduce", "how", "range"),
            ("Son değer", "Özet", "reduce", "how", "final"),
            ("Periyot", "Özet", "reduce", "how", "period"),
            ("FFT tepe frekansı", "Özet", "fft", "what", "peak_hz"),
            ("FFT tepe genliği", "Özet", "fft", "what", "peak_amplitude"),
            ("İlk yükseliş", "Özet", "edge", "what", "first_rise"),
            ("İlk düşüş", "Özet", "edge", "what", "first_fall"),
            ("Yükseliş sayısı", "Özet", "edge", "what", "rises"),
            ("Yüksekte kalma süresi", "Özet", "edge", "what", "high_time"),
            ("Doluluk oranı", "Özet", "edge", "what", "duty"),
            ("Ölçüt", "Çıkış", "criterion", null, null),
            ("İz", "Çıkış", "trace", null, null),
        };

        private static readonly Dictionary<string, string> ChoiceLabels = new Dictionary<string, string>
        {
            ["rms"] = "RMS", ["mean"] = "Ortalama", ["min"] = "En küçük", ["max"] = "En büyük", ["range"] = "Aralık", ["final"] = "Son değer", ["period"] = "Periyot",
            ["peak_hz"] = "Tepe frekansı (Hz)", ["peak_amplitude"] = "Tepe genliği",
            ["first_rise"] = "İlk yükseliş (s)", ["first_fall"] = "İlk düşüş (s)", ["rises"] = "Yükseliş sayısı", ["high_time"] = "Yüksekte kalma (s)", ["duty"] = "Doluluk oranı",
            ["+"] = "A + B", ["-"] = "A − B", ["*"] = "A × B", ["/"] = "A ÷ B",
        };

        /// <summary>A setting as its node's line shows it, its value in place of {0}.</summary>
        private static readonly Dictionary<string, string> LineLabels = new Dictionary<string, string>
        {
            ["fc"] = "fc = {0} Hz", ["gain"] = "× {0}", ["offset"] = "+ {0}", ["level"] = "eşik {0}", ["hysteresis"] = "histerezis {0}",
            ["min_hz"] = "f ≥ {0} Hz", ["accept"] = "kabul {0}",
        };

        private static readonly Dictionary<string, string> SettingLabels = new Dictionary<string, string>
        {
            ["source"] = "Kaynak", ["fc"] = "Köşe frekansı (Hz)", ["gain"] = "Kazanç", ["offset"] = "Kayma", ["op"] = "İşlem", ["level"] = "Eşik",
            ["hysteresis"] = "Histerezis", ["how"] = "Özet", ["what"] = "Ne", ["min_hz"] = "En düşük frekans (Hz)", ["name"] = "Ad", ["accept"] = "Kabul ölçütü",
        };

        public MeasureGraphWindow(Window? owner, MeasureGraph graph, List<string> sources, Func<MeasureGraph, MeasureResult>? trial, string title)
        {
            Owner = owner;
            _graph = graph.Copy();
            _history = new SnapshotUndo<MeasureGraph>(() => _graph.Copy(), g =>
            {
                _graph = g.Copy();
                ShowGraph();
            });
            _history.Keys(this);
            Closing += (_, e) =>
            {
                if (DialogResult == true) return;
                Keyboard.ClearFocus();   // what is being typed in a setting counts
                if (!_history.MayClose(this, "Ölçüm grafiği", _ok!.IsEnabled ? "Uygula" : null, () =>
                {
                    DialogResult = true;
                    return true;
                })) e.Cancel = true;
            };
            _sources = sources;
            _trial = trial;
            Title = T("Ölçüm grafiği") + " — " + title;
            Width = 1180;
            Height = 700;
            MinWidth = 760;
            MinHeight = 460;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Shell.WindowPlace.Keep(this, "measure-graph");
            ShowInTaskbar = false;
            FontFamily = R<FontFamily>("F.Ui");
            SetResourceReference(BackgroundProperty, "B.Surface");
            SetResourceReference(ForegroundProperty, "B.Text");

            var root = new DockPanel();
            root.SetResourceReference(Panel.BackgroundProperty, "B.Surface");   // the picture of it too
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 10, 12, 10) };
            var add = new Button { Content = T("Düğüm ekle"), Style = R<Style>("Btn.Ghost"), Margin = new Thickness(0, 0, 8, 0), ToolTip = T("Arayarak bir düğüm ekler (tuvalde Shift+A ya da çift tık)") };
            add.Click += (_, _) => OpenAdd(new Point(_canvas.ActualWidth / 2, _canvas.ActualHeight / 2), add);
            var fit = new Button { Content = T("Sığdır"), Style = R<Style>("Btn.Ghost"), Margin = new Thickness(0, 0, 8, 0), ToolTip = T("Bütün düğümler görünsün (F)") };
            fit.Click += (_, _) => _canvas.FitAll();
            _try = new Button { Content = T("Dene"), Style = R<Style>("Btn.Ghost"), IsEnabled = trial != null, ToolTip = T("Deneyi bir kez çalıştırır ve her bağın değerini üstüne yazar") };
            _try.Click += async (_, _) => await TryAsync();
            bar.Children.Add(_history.Buttons());
            bar.Children.Add(add);
            bar.Children.Add(fit);
            bar.Children.Add(_try);
            DockPanel.SetDock(bar, Dock.Top);
            root.Children.Add(bar);

            var foot = new DockPanel { Margin = new Thickness(12, 8, 12, 12) };
            _ok = new Button { Content = T("Tamam"), Style = R<Style>("Btn.Primary"), MinWidth = 96, IsDefault = true };
            _ok.Click += (_, _) => DialogResult = true;
            var row = Shell.ButtonRow.Of(default, _ok, Shell.ButtonRow.Cancel());
            DockPanel.SetDock(row, Dock.Right);
            foot.Children.Add(row);
            _problems.Style = R<Style>("Text.Caption");
            foot.Children.Add(_problems);
            DockPanel.SetDock(foot, Dock.Bottom);
            root.Children.Add(foot);

            var side = new Border { Width = 280, BorderThickness = new Thickness(1, 0, 0, 0), Child = new ScrollViewer { Content = _settings, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
            side.SetResourceReference(Border.BorderBrushProperty, "B.Border");
            DockPanel.SetDock(side, Dock.Right);
            root.Children.Add(side);
            // [olcum-grafigi] the trace nodes' signals after "Dene", on the shared plot under the canvas
            DockPanel.SetDock(_plot, Dock.Bottom);
            root.Children.Add(_plot);
            var frame = new Border { BorderThickness = new Thickness(0, 1, 0, 1), Child = _canvas };
            frame.SetResourceReference(Border.BorderBrushProperty, "B.Border");
            root.Children.Add(frame);
            Content = root;

            _canvas.TypeNames = new[] { T("sinyal"), T("0/1 sinyali"), T("sayı") };
            _canvas.Connect = (from, _, to, input) =>
            {
                try
                {
                    _graph.Connect(from, to, input);
                    Changed();
                    return null;
                }
                catch (ArgumentException ex)
                {
                    return Shell.Lang.Of(ex);
                }
            };
            _canvas.Unlinked += (to, input) =>
            {
                _graph.Links.RemoveAll(l => l.To == to && l.Input == input);
                Changed();
            };
            _canvas.Moved += moved =>
            {
                bool any = false;
                foreach (var (id, x, y) in moved)
                {
                    if (_graph.Node(id) is not { } n || (n.X == x && n.Y == y)) continue;
                    n.X = x;
                    n.Y = y;
                    any = true;
                }

                if (any) _history.Changed();
            };
            _canvas.DeleteRequested += Remove;
            // [b50-kucuk-duzenleyiciler] copied nodes keep the links between them
            _canvas.ClipFormat = "RobotWin.MeasureGraph";
            _canvas.CopyOf = ids => _graph.Part(ids).ToJson();
            _canvas.PasteOf = (text, at) =>
            {
                var part = MeasureGraph.FromJson(text);
                if (part.Nodes.Count == 0) return Array.Empty<string>();
                var p = at ?? new Point(part.Nodes.Min(n => n.X) + 24, part.Nodes.Min(n => n.Y) + 48);
                var made = _graph.Insert(part, p.X, p.Y);
                Changed();
                return made;
            };
            _canvas.AddRequested += at => OpenAdd(at, null);
            _canvas.SelectionChanged += ShowSettings;
            _canvas.ValueOf = (id, _) => _result == null ? null : Format(_result.ValueOf(id));
            Loaded += (_, _) =>
            {
                Rebuild();
                _canvas.FitAll();
                _canvas.Focus();
            };
            ShowGraph();
        }

        /// <summary>The graph as it was left, when the window was closed with Tamam.</summary>
        public MeasureGraph Graph => _graph;

        private static string Format(double v)
        {
            if (double.IsNaN(v)) return "—";
            double a = Math.Abs(v);
            return (a != 0 && (a >= 1e5 || a < 1e-3) ? v.ToString("0.###e0", CultureInfo.CurrentCulture) : v.ToString("0.####", CultureInfo.CurrentCulture));
        }

        /// <summary>The canvas drawn again from the graph, keeping the selection.</summary>
        private void Rebuild()
        {
            _canvas.Nodes.Clear();
            _canvas.Links.Clear();
            foreach (var n in _graph.Nodes)
            {
                var kind = MeasureGraph.KindOf(n.Kind);
                if (kind == null) continue;
                var item = new NodeItem { Id = n.Id, Title = TitleOf(n, kind), X = n.X, Y = n.Y };
                if (kind.Output is { } ot) item.Outputs.Add(("out", T(ot == MeasurePortType.Number ? "sayı" : ot == MeasurePortType.Logic ? "0/1" : "sinyal"), (int)ot));
                foreach (var (key, type) in kind.Inputs) item.Inputs.Add((key, key == "in" ? T("giriş") : key.ToUpperInvariant(), (int)type));
                foreach (var s in kind.Settings)
                {
                    if (s == "how" || s == "what") continue;   // already in the title
                    string v = n.Param(s);
                    if (v.Length == 0) continue;
                    item.Lines.Add(s == "source" || s == "name" ? v : s == "op" ? (ChoiceLabels.TryGetValue(v, out var l) ? l : v)
                        : LineLabels.TryGetValue(s, out var head) ? string.Format(CultureInfo.InvariantCulture, T(head), Shell.Lang.Numbers(Theme.NumberText.Shown(v))) : v);
                }

                if (_result != null && n.Kind == "criterion" && _result.Criteria.FirstOrDefault(c => c.Node == n.Id) is { Node: not null } c && c.Holds is bool holds)
                    item.Lines.Add(T(holds ? "geçti" : "kaldı") + ": " + Format(c.Value));
                _canvas.Nodes.Add(item);
            }

            foreach (var l in _graph.Links) _canvas.Links.Add((l.From, "out", l.To, l.Input));
            _canvas.KeepPicked();
            _canvas.InvalidateVisual();
            _plot.Series.Clear();
            int k = 0;
            foreach (var (_, name, series) in _result?.Traces ?? new List<(string, string, MeasureSeries)>())
                _plot.Series.Add(new PlotSeries { Name = name, X = series.T, Y = series.V, Color = LinePlot.Palette[k++ % LinePlot.Palette.Length] });
            _plot.Visibility = _plot.Series.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            _plot.View = null;
            _plot.Refresh();
            if (_result != null) Dispatcher.BeginInvoke(new Action(_canvas.FitAll), System.Windows.Threading.DispatcherPriority.Loaded);   // the plot took some of its height
        }

        private static string TitleOf(MeasureNode n, MeasureKind kind) => kind.Key switch
        {
            "reduce" => T(ChoiceLabels.TryGetValue(n.Param("how", "rms"), out var a) ? a : kind.Label),
            "fft" => "FFT · " + T(ChoiceLabels.TryGetValue(n.Param("what", "peak_hz"), out var b) ? b : ""),
            "edge" => T(ChoiceLabels.TryGetValue(n.Param("what", "first_rise"), out var c) ? c : kind.Label),
            _ => T(kind.Label)
        };

        private void Changed()
        {
            _history.Changed();
            ShowGraph();
        }

        /// <summary>The graph is another than what is shown: the canvas, the settings, the problems, the old values (they were the old graph's).</summary>
        private void ShowGraph()
        {
            _result = null;
            Rebuild();
            var problems = _graph.Problems();
            int ends = _graph.Nodes.Count(n => n.Kind == "criterion");
            if (ends != 1) problems.Insert(0, ends == 0 ? ("Ölçüt düğümü yok", "No Criterion node") : ("Tek bir Ölçüt düğümü olmalı.", "There must be one Criterion node."));
            _problems.Text = problems.Count == 0 ? T("Grafik tamam.") : string.Join("\n", problems.Take(4).Select(Shell.Lang.Of)) + (problems.Count > 4 ? "\n…" : "");
            _problems.SetResourceReference(TextBlock.ForegroundProperty, problems.Count == 0 ? "B.TextSecondary" : "B.Warning");
            _ok.IsEnabled = problems.Count == 0;
            if (_trial != null) _try.IsEnabled = problems.Count == 0;
            ShowSettings();
        }

        private void Remove(IReadOnlyCollection<string> ids)
        {
            foreach (string id in ids) _graph.Remove(id);
            _canvas.Select(null);
            Changed();
        }

        private void ShowSettings()
        {
            if (Theme.FieldFocus.Waits(_settings, ShowSettings)) return;   // [ui-tik-kaybi]
            _settings.Children.Clear();
            if (_canvas.Picked.Count > 1)
            {
                _settings.Children.Add(new TextBlock { Text = string.Format(CultureInfo.CurrentCulture, T("{0} düğüm seçili"), _canvas.Picked.Count), Style = R<Style>("Text.Title"), FontSize = 15 });
                return;
            }

            var n = _canvas.Selected != null ? _graph.Node(_canvas.Selected) : null;
            var kind = n != null ? MeasureGraph.KindOf(n.Kind) : null;
            if (n == null || kind == null)
            {
                _settings.Children.Add(new TextBlock { Text = T("Düğüm seçilmedi"), TextWrapping = TextWrapping.Wrap, Style = R<Style>("Text.Caption") });
                return;
            }

            _settings.Children.Add(new TextBlock { Text = TitleOf(n, kind), Style = R<Style>("Text.Title"), FontSize = 15, Margin = new Thickness(0, 0, 0, 2) });
            _settings.Children.Add(new TextBlock { Text = n.Id, Style = R<Style>("Text.Caption"), Margin = new Thickness(0, 0, 0, 10) });
            foreach (var s in kind.Settings)
            {
                _settings.Children.Add(new TextBlock { Text = T(SettingLabels.TryGetValue(s, out var l) ? l : s), Margin = new Thickness(0, 0, 0, 3) });
                string key = MeasureGraph.Choices.ContainsKey(s + ":" + kind.Key) ? s + ":" + kind.Key : s;
                string setting = s;
                if (MeasureGraph.Choices.TryGetValue(key, out var options))
                {
                    var box = new ComboBox { Margin = new Thickness(0, 0, 0, 10) };
                    foreach (var o in options) box.Items.Add(new ComboBoxItem { Content = T(ChoiceLabels.TryGetValue(o, out var cl) ? cl : o), Tag = o });
                    box.SelectedItem = box.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == n.Param(s, options[0]));
                    box.SelectionChanged += (_, _) =>
                    {
                        if (box.SelectedItem is ComboBoxItem { Tag: string v }) Set(n, setting, v);
                    };
                    _settings.Children.Add(box);
                }
                else if (s == "source")
                {
                    var box = new ComboBox { IsEditable = true, ItemsSource = _sources, Text = n.Param(s), Margin = new Thickness(0, 0, 0, 10),
                        ToolTip = T("nesne.x, node:…, machine:nesne.büyüklük, pin:kart.pin") };
                    box.LostKeyboardFocus += (_, _) => Set(n, setting, box.Text.Trim());
                    box.SelectionChanged += (_, _) =>
                    {
                        if (box.SelectedItem is string v) Set(n, setting, v);
                    };
                    _settings.Children.Add(box);
                }
                else
                {
                    var box = new TextBox { Text = Theme.NumberText.Shown(n.Param(s)), Margin = new Thickness(0, 0, 0, 10),
                        ToolTip = s == "accept" ? T("Kabul ölçütü") : null };
                    box.LostKeyboardFocus += (_, _) => Set(n, setting, Theme.NumberText.Stored(box.Text));
                    box.KeyDown += (_, e) =>
                    {
                        if (e.Key == Key.Enter) Set(n, setting, Theme.NumberText.Stored(box.Text));
                    };
                    _settings.Children.Add(box);
                }
            }

            var remove = new Button { Content = T("Düğümü sil"), Style = R<Style>("Btn.Ghost"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
            remove.Click += (_, _) => Remove(new[] { n.Id });
            _settings.Children.Add(remove);
        }

        private void Set(MeasureNode n, string key, string value)
        {
            if (n.Param(key) == value) return;
            n.Params[key] = value;
            _history.Changed();
            Dispatcher.BeginInvoke(new Action(ShowGraph));   // after the box that changed has let go of its events
        }

        /// <summary>The add menu at <paramref name="at"/> (the canvas's own coordinates): type to narrow it, Enter or a click adds.</summary>
        private void OpenAdd(Point at, UIElement? from)
        {
            _addAt = from != null ? _canvas.ToGraph(new Point(_canvas.ActualWidth / 2 - 100, _canvas.ActualHeight / 2 - 40)) : at;
            var items = Menu.Select(m => (m.Group, m.Label, (object)m)).ToList();
            NodeAddMenu.Open(_add, from ?? _canvas, from != null ? PlacementMode.Bottom : PlacementMode.MousePoint, items, tag =>
            {
                var m = ((string Label, string Group, string Kind, string? Key, string? Value))tag;
                var settings = new Dictionary<string, string>();
                if (m.Key != null) settings[m.Key] = m.Value!;
                if (m.Kind == "channel" && _sources.Count > 0) settings["source"] = _sources[0];
                var node = _graph.Add(m.Kind, Math.Round(_addAt.X / 4) * 4, Math.Round(_addAt.Y / 4) * 4, settings);
                Changed();
                _canvas.Select(node.Id);
                _canvas.Focus();
            });
        }

        private async Task TryAsync()
        {
            if (_trial == null) return;
            _try.IsEnabled = false;
            _problems.Text = T("Deney bir kez çalışıyor…");
            try
            {
                var copy = _graph.Copy();
                _result = await Task.Run(() => _trial(copy));
                Rebuild();
                var c = _result.Criteria.FirstOrDefault();
                _problems.Text = c.Node == null ? T("Denendi.")
                    : $"{T("Denendi")}: {c.Name} = {Format(c.Value)}" + (c.Holds is bool h ? " · " + T(h ? "geçti" : "kaldı") + " (" + Shell.Lang.Numbers(c.Accept) + ")" : string.Empty);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is ApiException)
            {
                _problems.Text = T("Denenemedi: ") + Shell.Lang.Of(ex);
            }
            finally
            {
                _try.IsEnabled = true;
            }
        }

        /// <summary>[dugum-geri-al] For the self-test: a node deleted with its links comes back by undo, goes by redo.</summary>
        internal NodeCanvas Canvas => _canvas;

        internal bool UndoHolds()
        {
            int nodes = _graph.Nodes.Count, links = _graph.Links.Count;
            string id = _graph.Links[0].To;
            _canvas.Select(id);
            _graph.Remove(id);
            _canvas.Select(null);
            Changed();
            bool gone = _graph.Nodes.Count == nodes - 1 && _graph.Links.Count < links && _history.Dirty;
            _history.Undo();
            bool back = _graph.Nodes.Count == nodes && _graph.Links.Count == links && _canvas.Nodes.Count == nodes && _canvas.Links.Count == links && !_history.Dirty;
            _history.Redo();
            return gone && back && _graph.Node(id) == null && _canvas.Nodes.Count == nodes - 1;
        }

        /// <summary>For the picture: the graph tried and its criterion picked.</summary>
        internal void TryForSnapshot()
        {
            if (_trial == null) return;
            _result = _trial(_graph.Copy());
            Rebuild();
            var c = _result.Criteria.FirstOrDefault();
            if (c.Node != null)
            {
                _canvas.Select(c.Node);
                _problems.Text = $"{T("Denendi")}: {c.Name} = {Format(c.Value)}" + (c.Holds is bool h ? " · " + T(h ? "geçti" : "kaldı") + " (" + c.Accept + ")" : string.Empty);
            }
        }
    }
}
