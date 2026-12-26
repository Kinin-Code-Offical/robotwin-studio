using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [experiment] The experiment designer for the open world (CoreSim Automation/Experiment.cs): factors and their values,
    /// metrics and how each is reduced, repeats and seeds; runs it in the background with the app's own solvers and
    /// shows every combination's mean and 95 % confidence interval, the files written to Documents\RobotWin\Deneyler.
    /// [deney-durdur] A run is paused and goes on; stopped, or closed while it runs, it keeps and writes the runs it had made,
    /// and started again unchanged it takes them as they are. The definition is undone step by step and asked about on closing.
    /// </summary>
    internal sealed class ExperimentWindow : Window
    {
        private readonly Func<WorldDocument> _open;   // the world as it is now (an undo gives its document a new one)
        private WorldDocument _world => _open();
        private readonly TextBox _name = new TextBox { Text = "Deney" };
        private readonly TextBox _duration = new TextBox { Text = "5" };
        private readonly TextBox _interval = new TextBox { Text = "10" };
        private readonly TextBox _repeats = new TextBox { Text = "3" };
        private readonly TextBox _seed = new TextBox { Text = "1" };

        // [d20-21] a campaign: every combination (the grid), or so many runs drawn at random or by Latin hypercube
        private readonly ComboBox _sampling = new ComboBox { Width = 150, ItemsSource = new[] { "Izgara", "Rastgele", "Latin hiperküp" }, SelectedIndex = 0 };
        private readonly TextBox _samples = new TextBox { Text = "100" };
        private readonly CheckBox _parallel = new CheckBox { Content = "Çekirdeklerde yan yana", IsChecked = true };
        private static readonly string[] SamplingKeys = { "grid", "random", "latin" };
        private readonly CheckBox _tolerances = new CheckBox { Content = "Parça toleransları" };
        private readonly CheckBox _firmware = new CheckBox { Content = "Kart yazılımları çalışsın", IsChecked = true };
        private readonly StackPanel _factors = new StackPanel();
        private readonly StackPanel _metrics = new StackPanel();
        private readonly ProgressBar _progress = new ProgressBar { Height = 6, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
        private readonly TextBlock _status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        private readonly TextBox _report = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.NoWrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, MinHeight = 160 };
        private readonly Button _run;
        private readonly Button _pause;
        private readonly Button _openFolder;
        private readonly List<string> _targets;
        private readonly List<string> _sources;
        private CancellationTokenSource? _cancel;
        private ExperimentControl? _control;
        private readonly ExperimentRunCache _done = new ExperimentRunCache();   // the runs made in this window: not made again
        private (int Done, int Total) _at;
        private bool _closeWhenStopped;
        private readonly Shell.SnapshotUndo<Form> _history;
        private string _formKey;
        private bool _showing;
        private string? _folder;
        private string? _outRoot;   // the snapshot's run writes to the temp folder, never to the user's documents

        private static T R<T>(string key) => (T)Application.Current.FindResource(key);

        public ExperimentWindow(Window owner, Func<WorldDocument> open)
        {
            _open = open;
            var world = open();
            Owner = owner;
            Title = "Deney";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            Width = 980;
            Height = 760;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Shell.WindowPlace.Keep(this, "experiment");
            ShowInTaskbar = false;
            FontFamily = R<FontFamily>("F.Ui");
            SetResourceReference(ForegroundProperty, "B.Text");
            _report.FontFamily = R<FontFamily>("F.Mono");
            _status.Style = R<Style>("Text.Caption");
            foreach (var c in new[] { _tolerances, _firmware, _parallel }) c.Style = R<Style>("Switch");

            _targets = Targets(world);
            _sources = Sources(world);
            _name.Text = world.Title;

            var root = new DockPanel { Margin = new Thickness(22, 18, 22, 16) };
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10), Background = Brushes.Transparent };
            // [ui-sade] no paragraph on what the window does
            head.Children.Add(new TextBlock
            {
                Text = "Deney: parametre taraması", Style = R<Style>("Text.Title"), FontSize = 18
            });
            head.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };
            DockPanel.SetDock(head, Dock.Top);
            root.Children.Add(head);

            var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            var close = new Button { Content = "Kapat", Style = R<Style>("Btn.Ghost"), MinWidth = 96, IsCancel = true };
            close.Click += (_, _) => Close();
            _run = new Button { Content = "Çalıştır", Style = R<Style>("Btn.Primary"), MinWidth = 110, Margin = new Thickness(8, 0, 0, 0) };
            _run.Click += async (_, _) => await RunOrCancel();
            _openFolder = new Button { Content = "Klasörü aç", Style = R<Style>("Btn.Ghost"), Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 8, 0) };
            _openFolder.Click += (_, _) =>
            {
                if (_folder != null && Directory.Exists(_folder)) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = _folder, UseShellExecute = true });
            };
            _pause = new Button { Content = "Duraklat", Style = R<Style>("Btn.Ghost"), MinWidth = 96, Visibility = Visibility.Collapsed, Margin = new Thickness(8, 0, 0, 0) };
            _pause.Click += (_, _) => PauseOrGoOn();
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(_openFolder);
            buttons.Children.Add(close);
            buttons.Children.Add(_pause);
            buttons.Children.Add(_run);
            DockPanel.SetDock(buttons, Dock.Right);
            footer.Children.Add(buttons);
            var load = new Button { Content = "Deney aç…", Style = R<Style>("Btn.Ghost"), Margin = new Thickness(0, 0, 8, 0) };
            load.Click += (_, _) => LoadSpec();
            var save = new Button { Content = "Deneyi kaydet…", Style = R<Style>("Btn.Ghost") };
            save.Click += (_, _) => SaveSpec();
            var files = new StackPanel { Orientation = Orientation.Horizontal };
            files.Children.Add(load);
            files.Children.Add(save);
            footer.Children.Add(files);
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);

            var body = new StackPanel();
            var settings = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            settings.Children.Add(Field("Ad", _name, 220));
            settings.Children.Add(Field("Süre (s)", _duration, 80));
            settings.Children.Add(Field("Örnekleme (ms)", _interval, 90));
            settings.Children.Add(Field("Tekrar", _repeats, 70));
            settings.Children.Add(Field("İlk tohum", _seed, 70));
            var sampling = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
            sampling.Children.Add(new TextBlock { Text = "Deney planı", Style = R<Style>("Text.Caption"), Margin = new Thickness(0, 0, 0, 2) });
            sampling.Children.Add(_sampling);
            settings.Children.Add(sampling);
            var samples = Field("Örnek", _samples, 80);
            settings.Children.Add(samples);
            void SamplingChanged()
            {
                samples.Visibility = _sampling.SelectedIndex > 0 ? Visibility.Visible : Visibility.Collapsed;   // a grid has no sample count
            }

            _sampling.SelectionChanged += (_, _) => SamplingChanged();
            SamplingChanged();
            body.Children.Add(settings);
            var switches = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            _tolerances.Margin = new Thickness(0, 0, 18, 0);
            switches.Children.Add(_tolerances);
            _firmware.Margin = new Thickness(0, 0, 18, 0);
            switches.Children.Add(_firmware);
            switches.Children.Add(_parallel);
            body.Children.Add(switches);

            // [ui-sade] no line on the values. syntax
            body.Children.Add(new TextBlock { Text = "Etkenler", Style = R<Style>("Text.Overline"), Margin = new Thickness(0, 4, 0, 4) });
            body.Children.Add(_factors);
            var addFactor = new Button { Content = "Etken ekle", Style = R<Style>("Btn.Ghost"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 10) };
            addFactor.Click += (_, _) => AddFactor(new ExperimentFactor { Target = _targets.FirstOrDefault() ?? "environment.AmbientC", Values = { "25" } });
            body.Children.Add(addFactor);

            body.Children.Add(new TextBlock { Text = "Ölçütler", Style = R<Style>("Text.Overline"), Margin = new Thickness(0, 4, 0, 4) });
            body.Children.Add(_metrics);
            var addMetric = new Button { Content = "Ölçüt ekle", Style = R<Style>("Btn.Ghost"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 10) };
            addMetric.Click += (_, _) => AddMetric(new ExperimentMetric { Source = _sources.FirstOrDefault() ?? "", Reduce = "final" });
            body.Children.Add(addMetric);

            body.Children.Add(new TextBlock { Text = "Sonuç", Style = R<Style>("Text.Overline"), Margin = new Thickness(0, 4, 0, 4) });
            body.Children.Add(_report);
            body.Children.Add(_progress);
            body.Children.Add(_status);
            root.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

            Content = new Border
            {
                Margin = new Thickness(20), Background = R<Brush>("B.Overlay"), BorderBrush = R<Brush>("B.BorderStrong"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14), Child = root
            };
            SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "B.Text");

            // A first factor and metric to start from: the air's temperature, and the first moving thing's travel.
            AddFactor(new ExperimentFactor { Target = "environment.AmbientC", Values = { "0", "25", "40" } });
            AddMetric(new ExperimentMetric { Source = _sources.FirstOrDefault(s => s.EndsWith(".distance", StringComparison.Ordinal)) ?? _sources.FirstOrDefault() ?? "", Reduce = "final" });

            _formKey = Read().Key();
            _history = new Shell.SnapshotUndo<Form>(Read, f =>
            {
                Show(f);
                _formKey = Read().Key();
            });
            Shell.SnapshotUndoWindow.Keys(_history, this);
            var steps = Shell.SnapshotUndoWindow.Buttons(_history);
            DockPanel.SetDock(steps, Dock.Right);
            head.Children.Insert(0, steps);
            // every edit of the form ends in one of these three, the rows' own buttons too
            body.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => Edited()));
            body.AddHandler(System.Windows.Controls.Primitives.Selector.SelectionChangedEvent, new SelectionChangedEventHandler((_, _) => Edited()));
            body.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler((_, _) => Edited()), true);
            Closing += OnClosingWindow;
        }

        // ------------------------------------------------------------------ the form's own history

        /// <summary>[deney-durdur] The definition as it stands in the boxes, half-typed values too.</summary>
        private sealed class Form
        {
            public string[] Texts = Array.Empty<string>();
            public int Sampling;
            public bool[] On = Array.Empty<bool>();
            public List<(string Target, string Values)> Factors = new List<(string, string)>();
            public List<ExperimentMetric> Metrics = new List<ExperimentMetric>();

            public string Key() => string.Join("\u0001", Texts.Append(Sampling.ToString(CultureInfo.InvariantCulture)).Concat(On.Select(x => x ? "1" : "0"))
                .Concat(Factors.Select(f => f.Target + "\u0002" + f.Values)).Append("\u0003").Concat(Metrics.Select(m => System.Text.Json.JsonSerializer.Serialize(m))));
        }

        private TextBox[] TextFields => new[] { _name, _duration, _interval, _repeats, _seed, _samples };

        private CheckBox[] Switches => new[] { _tolerances, _firmware, _parallel };

        private Form Read() => new Form
        {
            Texts = TextFields.Select(b => b.Text).ToArray(), Sampling = _sampling.SelectedIndex, On = Switches.Select(c => c.IsChecked == true).ToArray(),
            Factors = _factors.Children.OfType<FrameworkElement>().Select(r => ((Func<(string, string)>)r.Tag)()).ToList(),
            Metrics = _metrics.Children.OfType<FrameworkElement>().Select(r => ((Func<ExperimentMetric>)r.Tag)()).ToList(),
        };

        private void Show(Form f)
        {
            _showing = true;
            for (int i = 0; i < f.Texts.Length; i++) TextFields[i].Text = f.Texts[i];
            for (int i = 0; i < f.On.Length; i++) Switches[i].IsChecked = f.On[i];
            _sampling.SelectedIndex = f.Sampling;
            _factors.Children.Clear();
            _metrics.Children.Clear();
            foreach (var (target, values) in f.Factors) AddFactor(target, values);
            foreach (var m in f.Metrics) AddMetric(m);
            _showing = false;
        }

        private void Edited()
        {
            if (_showing) return;
            string key = Read().Key();
            if (key == _formKey) return;   // a list filling its box, a result shown: nothing of the definition
            _formKey = key;
            _history.Changed();
        }

        private void OnClosingWindow(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_cancel != null)
            {
                int pick = Shell.Dialog.Show(this, Shell.Lang.T("Deney sürüyor"), Shell.Lang.T($"{_at.Done} / {_at.Total} koşu bitti; biten koşular kaydedilir."),
                    Shell.Lang.T("Durdur ve kapat"), Shell.Lang.T("Vazgeç"));
                if (pick != 0)
                {
                    e.Cancel = true;
                    return;
                }

                if (_cancel != null)   // it may have ended while the question stood
                {
                    e.Cancel = true;
                    _closeWhenStopped = true;
                    _cancel.Cancel();
                    return;
                }
            }

            if (!Shell.SnapshotUndoWindow.MayClose(_history, this, "Deney", "Deneyi kaydet…", SaveSpec)) e.Cancel = true;
        }

        /// <summary>[deney-durdur] It is stopping and will close by itself.</summary>
        internal bool Closes => _closeWhenStopped;

        private void PauseOrGoOn()
        {
            if (_control is not { } c) return;
            if (c.Paused) c.Resume();
            else c.Pause();
            _pause.Content = Shell.Lang.T(c.Paused ? "Sürdür" : "Duraklat");
            ShowProgress();
        }

        private void ShowProgress()
        {
            if (_at.Total <= 0) return;
            _progress.Maximum = _at.Total;
            _progress.Value = _at.Done;
            _status.Text = (_control?.Paused == true ? Shell.Lang.T("Duraklatıldı") + " · " : string.Empty)
                           + Shell.Lang.T(string.Format(CultureInfo.InvariantCulture, "{0} / {1} koşu", _at.Done, _at.Total));
        }

        /// <summary>The snapshot "…:experiment run": a one-second run of three temperatures, two seeds each.</summary>
        internal void RunForSnapshot()
        {
            _duration.Text = "1";
            _repeats.Text = "2";
            _outRoot = Path.Combine(Path.GetTempPath(), "robotwin-experiment-snapshot");
            _ = RunOrCancel();
        }

        private static FrameworkElement Field(string label, TextBox box, double width)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
            sp.Children.Add(new TextBlock { Text = label, Style = R<Style>("Text.Caption"), Margin = new Thickness(0, 0, 0, 2) });
            box.Width = width;
            sp.Children.Add(box);
            return sp;
        }

        /// <summary>What a factor can set in this world.</summary>
        private static List<string> Targets(WorldDocument w)
        {
            var list = new List<string> { "environment.AmbientC", "environment.Gravity", "environment.Friction", "environment.WindX", "environment.WindY", "environment.Gust", "environment.WallHeight" };
            var lib = PartLibrary.Default;
            foreach (var o in w.Objects)
            {
                string n = string.IsNullOrWhiteSpace(o.Name) ? o.Id : o.Name;
                list.AddRange(new[] { n + ".x", n + ".y", n + ".z", n + ".yaw", n + ".mass" });
                if (o.PartId != null && lib.Find(o.PartId) is { } def)
                    list.AddRange(def.Parameters.Select(p => n + "." + p.Key));
            }

            return list.Distinct().ToList();
        }

        /// <summary>What a metric can read in this world.</summary>
        private static List<string> Sources(WorldDocument w)
        {
            var list = new List<string>();
            foreach (var o in w.Objects.Where(o => !o.IsStatic))
            {
                string n = string.IsNullOrWhiteSpace(o.Name) ? o.Id : o.Name;
                list.AddRange(new[] { "distance", "x", "y", "z", "cx", "cy", "cz", "speed", "roll", "pitch", "yaw", "tilt", "temperature" }.Select(k => n + "." + k));
            }

            return list;
        }

        private void AddFactor(ExperimentFactor f) => AddFactor(f.Target, ValuesOf(f));

        private static string ValuesOf(ExperimentFactor f) => f.Values.Count > 0 ? string.Join("; ", f.Values)
                : f.From is double a && f.To is double b ? string.Format(CultureInfo.InvariantCulture, "{0}..{1}/{2}", a, b, f.Steps)
                    + (string.Equals(f.Distribution, "uniform", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(f.Distribution) ? "" : " " + f.Distribution) : "";

        private void AddFactor(string of, string values)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            var target = Choice(_targets, of);
            var box = new TextBox { Text = values, Margin = new Thickness(8, 0, 8, 0) };
            var remove = new Button { Content = "Kaldır", Style = R<Style>("Btn.Ghost"), Padding = new Thickness(8, 2, 8, 2) };
            remove.Click += (_, _) => _factors.Children.Remove(row);
            DockPanel.SetDock(target, Dock.Left);
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(target);
            row.Children.Add(remove);
            row.Children.Add(box);
            row.Tag = (Func<(string, string)>)(() => (target.SelectedItem as string ?? "", box.Text));
            _factors.Children.Add(row);
        }

        private void AddMetric(ExperimentMetric m)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            var source = Choice(_sources, m.Source);
            // [experiment] a source can be typed too: the API's names (machine:Silindir.x, pin:U1.D13) are not in the list
            source.IsEditable = true;
            var reduce = new ComboBox { Width = 110, Margin = new Thickness(8, 0, 0, 0), ItemsSource = new[] { "final", "mean", "min", "max", "rms", "range" }, SelectedItem = m.Reduce };
            var accept = new TextBox { Text = m.Accept ?? "", Width = 90, Margin = new Thickness(8, 0, 0, 0) };
            var name = new TextBox { Text = m.Name, Margin = new Thickness(8, 0, 8, 0) };
            var remove = new Button { Content = "Kaldır", Style = R<Style>("Btn.Ghost"), Padding = new Thickness(8, 2, 8, 2) };
            remove.Click += (_, _) => _metrics.Children.Remove(row);
            // [olcum-grafigi] the metric measured through a node graph instead of a source and a reduction
            MeasureGraph? graph = m.Graph?.Copy();
            var graphButton = new Button { Style = R<Style>("Btn.Ghost"), Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 6, 0) };
            var graphNote = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Width = 300, Style = R<Style>("Text.Caption") };
            void ShowGraph()
            {
                bool on = graph != null;
                graphButton.Content = on ? "Grafiği düzenle…" : "Grafik…";
                source.Visibility = reduce.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
                graphNote.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                if (graph != null)
                    graphNote.Text = Shell.Lang.T("Ölçüm grafiği") + " · " + string.Join(" → ", graph.Nodes.Where(x => x.Kind == "channel").Select(x => x.Param("source")).Take(2));
            }

            graphButton.Click += (_, _) =>
            {
                var start = graph ?? StarterGraph((source.Text ?? "").Trim(), reduce.SelectedItem as string ?? "final", accept.Text.Trim(), name.Text.Trim());
                var editor = OpenGraph(start, string.IsNullOrWhiteSpace(name.Text) ? (source.Text ?? "") : name.Text.Trim());
                if (editor.ShowDialog() == true)
                {
                    graph = editor.Graph;
                    if (graph.Nodes.FirstOrDefault(x => x.Kind == "criterion")?.Param("accept") is { Length: > 0 } a) accept.Text = a;
                    ShowGraph();
                }
            };
            ShowGraph();
            DockPanel.SetDock(source, Dock.Left);
            DockPanel.SetDock(reduce, Dock.Left);
            DockPanel.SetDock(graphNote, Dock.Left);
            DockPanel.SetDock(accept, Dock.Left);
            DockPanel.SetDock(remove, Dock.Right);
            DockPanel.SetDock(graphButton, Dock.Right);
            row.Children.Add(source);
            row.Children.Add(reduce);
            row.Children.Add(graphNote);
            row.Children.Add(accept);
            row.Children.Add(remove);
            row.Children.Add(graphButton);
            row.Children.Add(name);
            row.Tag = (Func<ExperimentMetric>)(() => new ExperimentMetric
            {
                Source = graph != null ? "" : (source.Text ?? "").Trim(), Reduce = reduce.SelectedItem as string ?? "final", Name = name.Text.Trim(),
                Accept = string.IsNullOrWhiteSpace(accept.Text) ? null : accept.Text.Trim(), Graph = graph?.Copy()
            });
            _metrics.Children.Add(row);
        }

        /// <summary>[olcum-grafigi] A metric's source and reduction as a graph to start from: channel → reduction → criterion.</summary>
        private static MeasureGraph StarterGraph(string source, string reduce, string accept, string name)
        {
            var g = new MeasureGraph();
            var ch = g.Add("channel", 0, 0, new Dictionary<string, string> { ["source"] = source });
            bool simple = new[] { "final", "mean", "min", "max", "rms", "range", "period" }.Contains(reduce);
            var red = g.Add("reduce", 280, 0, new Dictionary<string, string> { ["how"] = simple ? reduce : "final" });
            var end = g.Add("criterion", 560, 0, new Dictionary<string, string> { ["name"] = name, ["accept"] = accept });
            g.Connect(ch.Id, red.Id);
            g.Connect(red.Id, end.Id);
            return g;
        }

        private MeasureGraphWindow OpenGraph(MeasureGraph graph, string title) =>
            new MeasureGraphWindow(this, graph, _sources, g => ExperimentRunner.Trial(_world, Spec(), g), title);

        /// <summary>[olcum-grafigi] For the picture: the first metric's graph (or one made from it) in the editor, tried once.</summary>
        internal FrameworkElement? GraphForSnapshot(MeasureGraph graph)
        {
            var editor = OpenGraph(graph, "Snapshot");
            editor.Show();
            editor.UpdateLayout();
            editor.TryForSnapshot();
            return editor.Content as FrameworkElement;
        }

        /// <summary>
        /// A pick from what this world offers, with <paramref name="value"/> selected; a value the list lacks (a spec from
        /// another world, a node) joins the list first.
        /// </summary>
        private static ComboBox Choice(List<string> options, string value)
        {
            if (value.Length > 0 && !options.Contains(value)) options.Insert(0, value);
            return new ComboBox { Width = 300, ItemsSource = options.ToList(), SelectedItem = value.Length > 0 ? value : options.FirstOrDefault() };
        }

        /// <summary>"9.81; 1.62" as values, "0.5..1.5/3" as a range of three.</summary>
        private static ExperimentFactor ParseFactor(string target, string text)
        {
            var f = new ExperimentFactor { Target = target.Trim() };
            string t = text.Trim();
            // [d20-21] "0.001..10 log", "9..11/3 normal": the distribution a campaign draws from
            foreach (var d in new[] { "log", "normal", "uniform" })
                if (t.EndsWith(" " + d, StringComparison.OrdinalIgnoreCase))
                {
                    f.Distribution = d;
                    t = t.Substring(0, t.Length - d.Length - 1).TrimEnd();
                    break;
                }

            int dots = t.IndexOf("..", StringComparison.Ordinal);
            if (dots > 0)
            {
                string rest = t.Substring(dots + 2);
                int slash = rest.IndexOf('/');
                f.From = Num(t.Substring(0, dots));
                f.To = Num(slash >= 0 ? rest.Substring(0, slash) : rest);
                f.Steps = slash >= 0 && int.TryParse(rest.Substring(slash + 1).Trim(), out int n) ? Math.Max(1, n) : 3;
            }
            else
            {
                f.Values.AddRange(t.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(v => v.Trim()).Where(v => v.Length > 0));
            }

            return f;
        }

        private static double Num(string s) => double.Parse(s.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture);

        private ExperimentSpec Spec()
        {
            var spec = new ExperimentSpec
            {
                Name = string.IsNullOrWhiteSpace(_name.Text) ? "Deney" : _name.Text.Trim(),
                Duration = Num(_duration.Text),
                SampleInterval = Num(_interval.Text) / 1000,
                Repeats = Math.Max(1, (int)Num(_repeats.Text)),
                Seed = (int)Num(_seed.Text),
                Tolerances = _tolerances.IsChecked == true,
                Firmware = _firmware.IsChecked == true,
                Sampling = SamplingKeys[Math.Max(0, _sampling.SelectedIndex)],
                Samples = Math.Max(1, (int)Num(_samples.Text)),
                Parallel = _parallel.IsChecked == true
            };
            spec.Factors.AddRange(_factors.Children.OfType<FrameworkElement>().Select(r => ((Func<(string Target, string Values)>)r.Tag)())
                .Select(f => ParseFactor(f.Target, f.Values)).Where(f => f.Target.Length > 0));
            spec.Metrics.AddRange(_metrics.Children.OfType<FrameworkElement>().Select(r => ((Func<ExperimentMetric>)r.Tag)()).Where(m => m.Source.Length > 0 || m.Graph != null));
            return spec;
        }

        private void Show(ExperimentSpec spec)
        {
            var inv = CultureInfo.InvariantCulture;
            _name.Text = spec.Name;
            _duration.Text = spec.Duration.ToString("0.###", inv);
            _interval.Text = (spec.SampleInterval * 1000).ToString("0.###", inv);
            _repeats.Text = spec.Repeats.ToString(inv);
            _seed.Text = spec.Seed.ToString(inv);
            _tolerances.IsChecked = spec.Tolerances;
            _firmware.IsChecked = spec.Firmware;
            _sampling.SelectedIndex = Math.Max(0, Array.IndexOf(SamplingKeys, (spec.Sampling ?? "grid").ToLowerInvariant()));
            _samples.Text = spec.Samples.ToString(inv);
            _parallel.IsChecked = spec.Parallel;
            _factors.Children.Clear();
            _metrics.Children.Clear();
            foreach (var f in spec.Factors) AddFactor(f);
            foreach (var m in spec.Metrics) AddMetric(m);
        }

        private void LoadSpec()
        {
            if (!Shell.SnapshotUndoWindow.MayClose(_history, this, "Deney", "Deneyi kaydet…", SaveSpec, "Kaydetmeden aç")) return;
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Deney (*.json)|*.json" };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                Show(ExperimentSpec.FromJson(File.ReadAllText(dlg.FileName)));
                _formKey = Read().Key();
                _history.Reset();
            }
            catch (Exception ex) when (ex is IOException || ex is System.Text.Json.JsonException || ex is UnauthorizedAccessException)
            {
                _status.Text = Shell.Lang.T("Deney açılamadı: " + Shell.Lang.Of(ex));
            }
        }

        private bool SaveSpec()
        {
            var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "Deney (*.json)|*.json", FileName = (_name.Text.Trim().Length > 0 ? _name.Text.Trim() : RobotWin.Studio.Shell.Lang.T("deney")) + ".json" };
            if (dlg.ShowDialog(this) != true) return false;
            try
            {
                File.WriteAllText(dlg.FileName, Spec().ToJson(), new UTF8Encoding(false));
                _status.Text = Shell.Lang.T("Kaydedildi: " + dlg.FileName);
                _history.MarkSaved();
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is FormatException || ex is UnauthorizedAccessException)
            {
                _status.Text = Shell.Lang.T("Kaydedilemedi: " + Shell.Lang.Of(ex));
                return false;
            }
        }

        private async Task RunOrCancel()
        {
            if (_cancel != null)
            {
                _cancel.Cancel();
                return;
            }

            ExperimentSpec spec;
            try
            {
                spec = Spec();
            }
            catch (FormatException)
            {
                _status.Text = Shell.Lang.T("Süre, örnekleme, tekrar ve tohum sayı olmalı.");
                return;
            }

            _cancel = new CancellationTokenSource();
            _control = new ExperimentControl { KeepFinished = true, Cache = _done };
            _at = default;
            _run.Content = Shell.Lang.T("Durdur");
            _pause.Content = Shell.Lang.T("Duraklat");
            _pause.Visibility = Visibility.Visible;
            _progress.Visibility = Visibility.Visible;
            _progress.Value = 0;
            _report.Text = "";
            _status.Text = Shell.Lang.T("Çalışıyor…");
            var progress = new Progress<(int Done, int Total)>(p =>
            {
                if (p.Done > _at.Done) _at = p;   // runs side by side tell in any order
                ShowProgress();
            });
            var world = _world.Rehydrate(_world.ToJson());   // as it is now: edited while the runs go on, they and the file kept with them do not follow
            string form = _formKey;
            var token = _cancel.Token;
            var control = _control;
            try
            {
                ExperimentRunner.Esp32Builder ??= Automation.StudioApiHost.BuildEsp32;   // the boards run their code in every run
                ExperimentRunner.AvrBuilder ??= Automation.StudioApiHost.BuildAvr;   // [avr-basliksiz]
                ExperimentRunner.Rp2040Builder ??= Automation.StudioApiHost.BuildRp2040;
                var result = await Task.Run(() => ExperimentRunner.Run(spec, world, progress, token, control));
                _report.Text = Shell.Lang.T(Summary(result));
                Save(result, world);
                if (_folder != null && form == _formKey) _history.MarkSaved();   // experiment.json beside the results
            }
            catch (OperationCanceledException)
            {
                _status.Text = Shell.Lang.T("Durduruldu.");
            }
            catch (ExperimentSpecException ex)
            {
                // [experiment] every problem of the definition at once, before any run
                _status.Text = Shell.Lang.T(string.Format(CultureInfo.InvariantCulture, "Deney tanımında {0} sorun var; hiçbir koşu başlamadı.", ex.Problems.Count));
                _report.Text = Shell.Lang.Of(ex);
            }
            catch (ArgumentException ex)
            {
                _status.Text = Shell.Lang.Of(ex);
            }
            finally
            {
                _cancel.Dispose();
                _cancel = null;
                _control = null;
                _run.Content = Shell.Lang.T("Çalıştır");
                _pause.Visibility = Visibility.Collapsed;
                _progress.Visibility = Visibility.Collapsed;
            }

            if (!_closeWhenStopped) return;
            _closeWhenStopped = false;
            Close();
        }

        /// <summary>Each metric, each combination: mean ± 95 % CI (n).</summary>
        private static string Summary(ExperimentResult r)
        {
            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            for (int m = 0; m < r.Metrics.Count; m++)
            {
                sb.Append(r.Metrics[m]).Append('\n');
                for (int c = 0; c < r.Combinations.Count; c++)
                {
                    var s = r.StatOf(c, m);
                    string levels = r.Factors.Count == 0 ? "—" : string.Join(" · ", r.Factors.Select((f, i) => f + " = " + r.Combinations[c][i]));
                    sb.Append("  ").Append(levels).Append(": ").Append(s.Mean.ToString("G5", inv));
                    if (s.N > 1) sb.Append(" ± ").Append(s.Ci95.ToString("G3", inv));
                    sb.Append(" (n ").Append(s.N).Append(")\n");
                }
            }

            int failed = r.Runs.Count(x => x.Error.Length > 0);
            if (failed > 0) sb.Append('\n').Append(failed).Append(" koşu hata verdi: ").Append(r.Runs.First(x => x.Error.Length > 0).Error).Append('\n');
            if (r.HasCriteria)
            {
                // [experiment-accept] the verdict, and the first runs that missed and by what
                sb.Append('\n').Append(r.AcceptedRuns).Append(" / ").Append(r.Runs.Count).Append(" koşu kabul ölçütlerini karşıladı.\n");
                foreach (var x in r.Runs.Where(x => x.Error.Length == 0 && x.Accepted == false).Take(5))
                    sb.Append("  ").Append(x.Combination + 1).Append('/').Append(x.Seed).Append(": ").Append(x.Missed).Append('\n');
            }

            return sb.ToString();
        }

        private void Save(ExperimentResult r, WorldDocument world)
        {
            _folder = null;
            string stem = string.Concat(r.Spec.Name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
            string folder = Path.Combine(_outRoot ?? Path.Combine(RobotWin.Studio.Shell.UserDirs.Documents, "RobotWin", Shell.Lang.T("Deneyler")),
                stem + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
            try
            {
                Directory.CreateDirectory(folder);
                var utf8 = new UTF8Encoding(false);
                File.WriteAllText(Path.Combine(folder, "runs.csv"), r.RunsCsv(), utf8);
                File.WriteAllText(Path.Combine(folder, "summary.csv"), r.SummaryCsv(), utf8);
                File.WriteAllText(Path.Combine(folder, "report.md"), r.Markdown(world.Title), utf8);
                File.WriteAllText(Path.Combine(folder, "experiment.json"), r.Spec.ToJson(), utf8);
                RobotWin.Studio.Libraries.LibraryManager.EmbedUsedParts(world);
                world.Save(Path.Combine(folder, "world" + WorldDocument.Extension));   // the world as run, to repeat it
                _folder = folder;
                _openFolder.Visibility = Visibility.Visible;
                _status.Text = (r.Stopped ? Shell.Lang.T("Durduruldu") + " · " : string.Empty) + Shell.Lang.T($"{r.Runs.Count} koşu, {r.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.CurrentCulture)} s: {folder}");
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                _status.Text = Shell.Lang.T("Sonuç yazılamadı: " + Shell.Lang.Of(ex));
            }
        }
    }
}
