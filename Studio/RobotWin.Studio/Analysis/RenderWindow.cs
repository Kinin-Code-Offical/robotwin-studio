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
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using Microsoft.Win32;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Analysis
{
    /// <summary>
    /// Render mode: a recorded stretch of the world is computed again off-screen at full accuracy —
    /// every pose, force and signal, FEM stress of every part at video frame rate, the airflow around
    /// the whole assembly and heating — and then replayed like a video in the same 3D scene: scrub the
    /// timeline, colour every part by its stress, show contact forces and the flow, click a graph to
    /// jump to that second.
    /// </summary>
    public sealed partial class RenderWindow : Window
    {
        private readonly WorldDocument _world;
        private readonly IWorldGeometry _geometry;
        private readonly WorldScene _scene;
        private readonly Playback _playback = new Playback();

        // settings
        private readonly TextBox _duration = new TextBox { Width = 70 };
        private readonly ComboBox _accuracy = new ComboBox();
        private readonly TextBox _stressFps = new TextBox { Width = 70, Text = "15" };
        private readonly StackPanel _parts = new StackPanel();
        private readonly CheckBox _stressOn = new CheckBox { Content = "Gerilme", IsChecked = true, ToolTip = null };   // [render-layout]
        private readonly CheckBox _aero = new CheckBox { Content = "Hava akışı (3B, zamanla)", IsChecked = true, ToolTip = null };
        private readonly CheckBox _tunnel = new CheckBox { Content = "Rüzgâr tüneli testi", IsChecked = false, ToolTip = null };
        private readonly TextBox _aeroSpeed = new TextBox { Width = 70, Text = "2" };
        private readonly TextBox _aeroDir = new TextBox { Width = 70, Text = "0" };
        private readonly TextBox _aeroElev = new TextBox { Width = 70, Text = "0" };
        private readonly CheckBox _thermal = new CheckBox { Content = "Isınma", IsChecked = true };
        private readonly CheckBox _stepCheck = new CheckBox { Content = "Zaman adımı denetimi", IsChecked = false, ToolTip = null };
        private readonly CheckBox _meshCheck = new CheckBox { Content = "Ağ yakınsaması denetimi", IsChecked = false, ToolTip = null };
        private readonly CheckBox _orderCheck = new CheckBox { Content = "Adım sırası denetimi", IsChecked = false, ToolTip = null };   // [order]
        private readonly CheckBox _modal = new CheckBox { Content = "Doğal frekanslar", IsChecked = false, ToolTip = null };   // [modal]
        private readonly CheckBox _bands = new CheckBox { Content = "Belirsizlik bandı", IsChecked = false, ToolTip = null };
        private readonly Button _render = new Button { Content = "Render al", Padding = new Thickness(14, 6, 14, 6) };
        private readonly ProgressBar _progress = new ProgressBar { Height = 4, Maximum = 1, Margin = new Thickness(0, 0, 0, 6) };
        private readonly TextBlock _status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        private readonly Button _csv = new Button { IsEnabled = false, ToolTip = "Tüm kanallar CSV" };
        private readonly Button _report = new Button { IsEnabled = false, ToolTip = "HTML raporu" };   // [api-rapor]
        private readonly Button _save = new Button { IsEnabled = false, ToolTip = "Kaydet (.rwanalysis)" };
        private readonly Button _open = new Button { ToolTip = "Kayıtlı render'ı aç…" };

        // timeline
        private readonly Button _play = new Button { ToolTip = "Oynat / duraklat (Boşluk)" };
        private readonly CheckBox _loop = new CheckBox { IsChecked = false, ToolTip = "Döngü: sona gelince baştan" };   // [render-layout]
        private readonly TextBlock _frameLine = new TextBlock { Foreground = Brushes.White, FontSize = 12, IsHitTestVisible = false };   // [render-layout] one line: time and frame
        private readonly Border _detailsCard = new Border { Margin = new Thickness(8), Padding = new Thickness(10, 8, 10, 8), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, MaxWidth = 620, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        private readonly CheckBox _details = new CheckBox { IsChecked = false, ToolTip = "Kare ayrıntıları" };
        private readonly ComboBox _speed = new ComboBox { Width = 72 };
        private readonly Slider _timeline = new Slider { Minimum = 0, Maximum = 1, IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center };
        private readonly ComboBox _mode = new ComboBox { Width = 210 };
        private readonly ComboBox _vibration = new ComboBox { Width = 190, Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, ToolTip = null };   // [modal] [r-cesit-2]
        private readonly ComboBox _scale = new ComboBox { Width = 190, ToolTip = null };

        // [colour-scale] the scale of the coloured result, on the view's top right
        private readonly ColorBar _colorBar = new ColorBar { Visibility = Visibility.Collapsed };
        private readonly ComboBox _unit = new ComboBox { Width = 120, ToolTip = null };
        private readonly TextBox _scaleLow = new TextBox { Width = 60, Text = "0", ToolTip = "Ölçeğin alt ucu (mavi)" };
        private readonly TextBox _scaleHigh = new TextBox { Width = 60, Text = "100", ToolTip = "Ölçeğin üst ucu (kırmızı)" };
        private readonly TextBlock _scaleUnit = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), Foreground = Brushes.White };
        private readonly StackPanel _fixedRange = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
        private readonly StackPanel _scaleControls = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        private readonly Border _scalePanel = new Border { Padding = new Thickness(10), Margin = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed };
        private bool _rangeTyped;
        private readonly CheckBox _forces = new CheckBox { IsChecked = true, ToolTip = "Kuvvetler" };
        private readonly CheckBox _air = new CheckBox { IsChecked = false, ToolTip = "Hava: akış ve duman" };
        private readonly CheckBox _vapour = new CheckBox { IsChecked = false, IsEnabled = false, ToolTip = "Buhar" };
        private readonly CheckBox _follow = new CheckBox { IsChecked = true, ToolTip = "Kamera takip" };
        private readonly TextBlock _legend = new TextBlock { Margin = new Thickness(10), Foreground = Brushes.White, FontSize = 12, IsHitTestVisible = false };

        // results
        private readonly TabControl _tabs = new TabControl();
        private readonly ListBox _channels = new ListBox { SelectionMode = SelectionMode.Multiple };
        private readonly TextBox _filter = new TextBox { Margin = new Thickness(0, 0, 0, 6) };
        private readonly LinePlot _plot = new LinePlot();
        private readonly UnifiedTimelineView _unified = new UnifiedTimelineView();   // [unified-timeline]
        private readonly List<BenchSeries> _bench = new List<BenchSeries>();
        private readonly ComboBox _benchPick = new ComboBox { MinWidth = 160, Margin = new Thickness(6, 0, 6, 0) };
        private readonly TextBlock _benchResult = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };
        private BenchComparison? _benchLast;
        private BenchSeries? _benchShown;
        private readonly LinePlot _stressPlot = new LinePlot { Title = "Parçaların en yüksek von Mises gerilmesi" };
        private readonly StackPanel _partList = new StackPanel();
        private readonly ComboBox _heatPart = new ComboBox { MinWidth = 160 };
        private readonly ThermalMap _thermalMap = new ThermalMap();   // [r-isi]
        private readonly ComboBox _heatPalette = new ComboBox { MinWidth = 130, Margin = new Thickness(6, 0, 0, 0), ToolTip = "Isı haritasının renkleri" };
        private readonly LinePlot _profilePlot = new LinePlot { Title = "Çizgi boyunca sıcaklık (A → B)", XLabel = "mm" };
        private readonly LinePlot _heatPlot = new LinePlot { Title = "Sıcaklık" };
        private readonly TextBox _log = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, BorderThickness = new Thickness(0) };

        private readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        private CancellationTokenSource? _cancel;
        private AnalysisResult? _result;
        private double _t;
        private bool _playing;
        private DateTime _lastTick;
        private double _stressMax = 1;
        private double _forceMax = 1;
        private bool _seeking;
        private bool _framed;

        /// <summary>Largest extent of the moving objects' positions at a frame (for the follow camera's distance).</summary>
        private double AssemblySize(RobotTwin.CoreSim.Analysis.Recording.ChannelStore store, int i)
        {
            Vec3 lo = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue), hi = new Vec3(double.MinValue, double.MinValue, double.MinValue);
            foreach (var o in _world.Objects)
            {
                if (o.IsStatic || AnalysisRun.RecordedPose(store, o.Id, i) is not { } pp) continue;
                double r = Math.Max(o.SizeX, Math.Max(o.SizeY, o.SizeZ)) / 2;
                lo = new Vec3(Math.Min(lo.X, pp.Position.X - r), Math.Min(lo.Y, pp.Position.Y - r), Math.Min(lo.Z, pp.Position.Z - r));
                hi = new Vec3(Math.Max(hi.X, pp.Position.X + r), Math.Max(hi.Y, pp.Position.Y + r), Math.Max(hi.Z, pp.Position.Z + r));
            }

            return hi.X >= lo.X ? Math.Max(0.15, (hi - lo).Length) : 0.5;
        }
        private static readonly ImageBrush HeatBrush = MakeHeatBrush();

        public RenderWindow(WorldDocument world, IWorldGeometry geometry, double duration, PartLibrary library, Func<WorldObject, double>? massOf)
        {
            AnalysisRun.Esp32Builder ??= RobotWin.Studio.Automation.StudioApiHost.BuildEsp32;   // ESP32 boards run their firmware in the render too
            AnalysisRun.Rp2040Builder ??= RobotWin.Studio.Automation.StudioApiHost.BuildRp2040;   // [rp2040] and Picos theirs
            AnalysisRun.AvrBuilder ??= RobotWin.Studio.Automation.StudioApiHost.BuildAvr;   // [avr-basliksiz] an Uno's sketch that came as source only
            _world = world;
            _geometry = geometry;
            Title = "Render — " + world.Title;
            Width = 1440;
            Height = 900;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Shell.WindowPlace.Keep(this, "render");
            Background = Res("B.Surface");
            Foreground = Res("B.Text");

            _scene = new WorldScene { Library = library, MassOf = massOf };
            _scene.Load(world);
            _scene.Playback = _playback;
            _scene.ReadOnly = true;   // a replay shows what was simulated: nothing in it can be moved or rewired

            // [render-layout] As the reference study found (docs/gelistirici/ARAC_ENVANTERI.md, "Render ve sonuç görüntüleme"):
            // the settings in foldable groups with the actions always at hand below them; the view with one status line, the
            // frame's details on request and the overlays as icons; the transport as one icon cluster; the tabs resizable.
            // [render-panel] the settings, the analysis tree and the results are panels (Analysis/RenderWindow.Panels.cs)
            var side = new DockPanel { Margin = new Thickness(14, 12, 10, 12) };
            var actions = BuildActions();
            DockPanel.SetDock(actions, Dock.Bottom);
            side.Children.Add(actions);
            var left = new StackPanel();
            side.Children.Add(new ScrollViewer { Content = left, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 0, 10) });
            BuildSettings(left, duration);

            var center = new Grid();
            center.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 160 });
            center.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var view = new Grid();
            view.Children.Add(_scene);
            var strip = new Border { Background = new SolidColorBrush(Color.FromArgb(0xA0, 0x10, 0x10, 0x14)), Padding = new Thickness(8, 3, 8, 3), Child = _frameLine, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8), IsHitTestVisible = false };
            view.Children.Add(strip);
            _detailsCard.Background = new SolidColorBrush(Color.FromArgb(0xB0, 0x10, 0x10, 0x14));
            _detailsCard.Child = _legend;
            _legend.Margin = new Thickness(0);
            _legend.TextWrapping = TextWrapping.Wrap;
            view.Children.Add(_detailsCard);
            view.Children.Add(BuildScalePanel());
            AttachThermalHover(view);   // [thermal] Analysis/RenderWindow.Thermal.cs
            AttachPins(view);   // [r-deger] Analysis/RenderWindow.Pins.cs
            AttachExport(view);   // [r-disari] Analysis/RenderWindow.Export.cs
            AttachCameras(view);   // [r-kamera] Analysis/RenderWindow.Cameras.cs
            AttachSectionCard(view);   // [r-kesit] Analysis/RenderWindow.Flow.cs
            AttachSensors(view);   // [r-sensor] Analysis/RenderWindow.Sensors.cs
            AttachLoading(view);   // [r-yukleme] Analysis/RenderWindow.Loading.cs
            center.Children.Add(view);
            var bar = BuildTimeline();
            Grid.SetRow(bar, 1);
            center.Children.Add(bar);
            BuildTabs();
            Content = BuildWorkspace(side, center);

            foreach (var cb in new[] { _aero, _tunnel, _thermal, _bands, _meshCheck, _modal, _stepCheck, _orderCheck, _stressOn }) cb.Foreground = Res("B.Text");
            _timer.Tick += (_, _) => Tick();
            Closed += (_, _) =>
            {
                FollowCamera(false);
                _timer.Stop();
                _cancel?.Cancel();
            };
            _frameLine.Text = "Render yok";
        }

        public AnalysisResult? Result => _result;

        internal WorldScene SceneForTest => _scene;

        /// <summary>Colour mode of the replay (0 stress, 1 none, 2 speed, 3 temperature, 4 electrical, 5 fluid pressure).</summary>
        /// <summary>[r-grafikler] The charts tab for a picture: the spectra or the time series, with the A/B cursors at a and b.</summary>
        public void ShowChartsForSnapshot(bool spectrum, double? a, double? b, bool twin = false)
        {
            _tabs.SelectedIndex = 1;
            _spectrum.IsChecked = spectrum;
            if (twin && _result != null && _channels.SelectedItems.Cast<ListBoxItem>().FirstOrDefault() is { } first && _result.Channels.Find((string)first.Tag) is { } fc)
            {
                // a second channel in another unit: the chart's right axis
                var other = _channels.Items.Cast<ListBoxItem>().FirstOrDefault(i => _result.Channels.Find((string)i.Tag) is { } c && c.Unit.Length > 0 && c.Unit != fc.Unit);
                if (other != null) other.IsSelected = true;
            }

            PlotSelected();
            _plot.MarkA = a;
            _plot.MarkB = b;
            _plot.Refresh();
        }

        /// <summary>[r-cesit] Ticks exactly these reports (snapshots, scripts): their kinds' names, e.g. Motion, Energy.</summary>
        public void SetReports(IEnumerable<string> names)
        {
            var set = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
            foreach (RobotTwin.CoreSim.Analysis.Reports.RenderReportKind k in Enum.GetValues(typeof(RobotTwin.CoreSim.Analysis.Reports.RenderReportKind)))
                ReportBox(k).IsChecked = set.Contains(k.ToString());
        }

        /// <summary>[r-cesit] Shows the result tab with this header (snapshots).</summary>
        public void ShowTab(string header)
        {
            foreach (var item in _tabs.Items.OfType<TabItem>())
                if (string.Equals(item.Header as string, header, StringComparison.OrdinalIgnoreCase) || string.Equals(item.Header as string, Shell.Lang.T(header), StringComparison.OrdinalIgnoreCase))
                    _tabs.SelectedItem = item;
        }

        /// <summary>[e-render-hiz] Turns the 3D air flow analysis on or off (snapshots, scripts).</summary>
        public void SetAirFlow(bool on) => _aero.IsChecked = on;

        /// <summary>[r-ucak] The view framed again on what moves, close up, at the shown moment (snapshots of a small flier far off).</summary>
        public void FrameMoving()
        {
            _follow.IsChecked = true;
            Seek(_t);
            if (_result == null || _result.Channels.Count == 0) return;
            // what moves at this moment, by its spread: a plane of a metre, not the field it flies over
            int i = AnalysisRun.SampleAt(_result.Channels, _t);
            var moving = _world.Objects.Where(o => !o.IsStatic)
                .Select(o => (Pose: AnalysisRun.RecordedPose(_result.Channels, o.Id, i), Speed: _result.Channels.Find("body/" + o.Id + "/v") is { } v && i < v.Count ? v[i] : 0))
                .Where(x => x.Pose != null).ToList();
            if (moving.Count == 0) return;
            // the fastest body and what is within two metres of it (the plane, not the pad left on the ground)
            var lead = moving.OrderByDescending(x => double.IsFinite(x.Speed) ? x.Speed : 0).First().Pose!.Value.Position;
            var at = moving.Select(x => x.Pose!.Value.Position).Where(p => (p - lead).Length < 2).ToList();
            var centre = new Vec3(at.Average(p => p.X), at.Average(p => p.Y), at.Average(p => p.Z));
            double spread = at.Max(p => (p - centre).Length);
            _scene.CenterOn(centre, Math.Max(0.6, (spread + 0.3) * 3));
        }

        public void SetColourMode(int mode) => _mode.SelectedIndex = Math.Max(0, Math.Min(_mode.Items.Count - 1, mode));

        /// <summary>[r-cesit-2] The stress view's field: 0 the stress, 1 the fatigue damage, 2… a mode shape.</summary>
        public void SetStressField(int field) => _vibration.SelectedIndex = Math.Max(0, Math.Min(_vibration.Items.Count - 1, field));

        /// <summary>Jumps the replay to a time (s from the start of the render).</summary>
        public void SeekTo(double t) => Seek(t);

        /// <summary>Starts rendering right away (after a recording, snapshots).</summary>
        public Task RenderNow() => Render();

        private static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

        private TextBlock Caption(string text) => new TextBlock { Text = text, Style = (Style)Application.Current.FindResource("Text.Caption"), Margin = new Thickness(0, 10, 0, 4) };

        private static FrameworkElement Row(string label, FrameworkElement input)
        {
            var g = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
            DockPanel.SetDock(input, Dock.Right);
            g.Children.Add(input);
            g.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            return g;
        }

        // ================================================================ settings

        /// <summary>[render-layout] A group of settings: a foldable header, open at the start.</summary>
        private Expander Group(string title, params FrameworkElement[] items)
        {
            var body = new StackPanel { Margin = new Thickness(2, 4, 0, 4) };
            foreach (var item in items) body.Children.Add(item);
            return new Expander { Header = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Foreground = Res("B.Text") }, Content = body, IsExpanded = true, Margin = new Thickness(0, 10, 0, 0) };
        }

        /// <summary>
        /// [render-layout] One analysis: switched on by the box in its header (as Blender's panels), its own settings folded
        /// inside and greyed while it is off.
        /// </summary>
        private FrameworkElement Analysis(CheckBox on, FrameworkElement? details = null)
        {
            if (details == null) return new Border { Child = on, Margin = new Thickness(0, 6, 0, 0) };
            details.Margin = new Thickness(20, 2, 0, 4);
            details.IsEnabled = on.IsChecked == true;
            on.Checked += (_, _) => details.IsEnabled = true;
            on.Unchecked += (_, _) => details.IsEnabled = false;
            return new Expander { Header = on, Content = details, IsExpanded = false, Margin = new Thickness(0, 6, 0, 0) };
        }

        /// <summary>
        /// [ui-yogunluk] Switched analyses: the ones that are on in sight, the rest folded under "Daha fazla" (a box switched on
        /// there stays in sight the next time the window opens).
        /// </summary>
        private FrameworkElement Fewer(params FrameworkElement[] analyses)
        {
            var shown = new StackPanel();
            var more = new StackPanel();
            foreach (var a in analyses)
            {
                var box = a is Border { Child: CheckBox b1 } ? b1 : a is Expander { Header: CheckBox b2 } ? b2 : null;
                (box?.IsChecked == true ? shown : more).Children.Add(a);
            }

            if (more.Children.Count == 0) return shown;
            shown.Children.Add(new Expander { Header = Shell.Lang.T("Daha fazla"), Content = more, IsExpanded = false, Margin = new Thickness(0, 6, 0, 0) });
            return shown;
        }

        private void BuildSettings(StackPanel left, double duration)
        {
            left.Children.Add(new TextBlock { Text = "Render", FontSize = 18 });
            _duration.Text = duration.ToString("0.###", CultureInfo.CurrentCulture);
            var record = new StackPanel();
            record.Children.Add(Row("Süre (s)", _duration));
            foreach (var a in new[] { AccuracyPreset.Auto, AccuracyPreset.Fast, AccuracyPreset.Standard, AccuracyPreset.Fine, AccuracyPreset.Reference })
                _accuracy.Items.Add(new ComboBoxItem { Content = AnalysisSettings.AccuracyName(a), Tag = a });
            Pick(AccuracyPreset.Auto);   // [hf-render] as fine as the world needs
            int ra = Array.IndexOf(Environment.GetCommandLineArgs(), "--render-accuracy");   // snapshot runs
            if (ra >= 0 && ra + 1 < Environment.GetCommandLineArgs().Length && Enum.TryParse<AccuracyPreset>(Environment.GetCommandLineArgs()[ra + 1], out var acc)) Pick(acc);
            _accuracy.MinWidth = 150;
            record.Children.Add(Row("Doğruluk", _accuracy));
            // [r-eksikler] what the recording does not hold, said before it runs (a missing curve is not a quiet signal)
            var missing = RobotTwin.CoreSim.Analysis.Recording.RecordingCoverage.NotRecorded(_world);
            if (missing.Count > 0)
            {
                var note = new TextBlock
                {
                    Text = Shell.Lang.T("Kaydedilmeyenler") + ": " + string.Join("; ", missing.Select(m => Shell.Lang.T(m))),
                    TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Margin = new Thickness(0, 6, 0, 0)
                };
                note.SetResourceReference(TextBlock.ForegroundProperty, "B.TextSecondary");
                record.Children.Add(note);
            }
            var stress = new StackPanel();
            stress.Children.Add(Row("Kare hızı (fps)", _stressFps));
            stress.Children.Add(Caption("Gerilmesi hesaplanacak parçalar"));
            // Every physical part: bodies and models, and components (servos, motors, boards) too, which carry the
            // loads of what is mounted on them. A fixed part counts when something is fastened to it.
            bool Jointed(WorldObject o) => _world.Joints.Any(j => j.ObjectA == o.Id || j.ObjectB == o.Id) || _world.MountedOn(o.Id).Any();
            foreach (var o in _world.Objects.Where(o => (o.Kind == WorldObjectKind.Body || o.Kind == WorldObjectKind.Model || o.Kind == WorldObjectKind.Component)
                                                        && !WorldPhysics.IsLiquid(o) && (!o.IsStatic || Jointed(o))))
            {
                bool on = o.Kind != WorldObjectKind.Component ? !o.IsStatic : Jointed(o);
                _parts.Children.Add(new CheckBox { Content = o.Name, Tag = o.Id, IsChecked = on, Foreground = Foreground, Margin = new Thickness(0, 1, 0, 1) });
            }
            if (_parts.Children.Count == 0)
            {
                _parts.Children.Add(new TextBlock { Text = "(gerilme taşıyan parça yok)", Style = (Style)Application.Current.FindResource("Text.Caption") });
                _stressOn.IsChecked = false;
            }

            stress.Children.Add(_parts);
            var tunnel = new StackPanel { Margin = new Thickness(18, 2, 0, 0), Visibility = Visibility.Collapsed };
            tunnel.Children.Add(Row("Hava hızı (m/s)", _aeroSpeed));
            tunnel.Children.Add(Row("Estiği yön (°)", _aeroDir));
            tunnel.Children.Add(Row("Eğim (°, + yukarı)", _aeroElev));
            _tunnel.Checked += (_, _) => tunnel.Visibility = Visibility.Visible;
            _tunnel.Unchecked += (_, _) => tunnel.Visibility = Visibility.Collapsed;
            var air = new StackPanel();
            // [e-render-hiz] The air flow took 80 % of a servo arm's render with no wind and nothing pushing air: it starts on
            // only where there is air to move (wind, a propeller, a wing), and says why it is on or off.
            var (moves, why) = AirMoves(_world);
            _aero.IsChecked = moves;
            air.Children.Add(new TextBlock { Text = why, Style = (Style)Application.Current.FindResource("Text.Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 2) });
            // the cost as measured: the air spends its accuracy's lattice budget when anything moves, whatever the recording's length
            var cost = new TextBlock { Style = (Style)Application.Current.FindResource("Text.Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
            void Cost()
            {
                var a = _accuracy.SelectedItem is ComboBoxItem { Tag: AccuracyPreset p } ? p : AccuracyPreset.Fine;
                cost.Text = Shell.Lang.T(string.Format(CultureInfo.CurrentCulture, "Bu doğrulukla tahminen ~{0} s sürer (bir şey kıpırdıyorsa).", AnalysisRun.AirSeconds(a, AirOnGpu)));
            }

            string tip = _aero.ToolTip as string ?? string.Empty;
            Cost();
            _aero.ToolTip = Shell.Lang.T(tip) + "\n" + Shell.Lang.T(why) + " " + cost.Text;   // the reason and the cost on the box too, the details folded
            _accuracy.SelectionChanged += (_, _) =>
            {
                Cost();
                _aero.ToolTip = Shell.Lang.T(tip) + "\n" + Shell.Lang.T(why) + " " + cost.Text;
            };
            air.Children.Add(cost);
            air.Children.Add(_tunnel);
            air.Children.Add(tunnel);
            left.Children.Add(Group("Kayıt", record));
            left.Children.Add(Catalogue(stress, air));   // [r-cesit] what the render gives, as a catalogue of tiles (Analysis/RenderWindow.Reports.cs)
            left.Children.Add(Group("Doğrulama", Fewer(Analysis(_stepCheck), Analysis(_orderCheck), Analysis(_meshCheck), Analysis(_bands))));   // [order] [ui-yogunluk]
            AttachEstimate(left);   // [r-arayuz] the next render's estimated time (Analysis/RenderWindow.Estimate.cs)
        }

        /// <summary>
        /// [e-render-hiz] Whether the world moves air worth solving: wind (its mean or its gusts), a propeller or a wing. The reason,
        /// for the line under the box.
        /// </summary>
        private static (bool Moves, string Why) AirMoves(WorldDocument world)
        {
            var env = world.Environment;
            double wind = Math.Sqrt(env.WindX * env.WindX + env.WindY * env.WindY + env.WindZ * env.WindZ);
            if (wind > 0.05 || env.Gust > 0.05) return (true, "Açık: dünyada rüzgâr var.");
            var pusher = world.Objects.FirstOrDefault(o => RobotTwin.CoreSim.Sandbox.ReadyParts.Of(o)?.Kind == RobotTwin.CoreSim.Sandbox.ReadyPartKind.Propeller || WorldPhysics.IsWing(o));
            if (pusher != null) return (true, "Açık: " + pusher.Name + " havayı itiyor.");
            return (false, "Kapalı: rüzgâr ve havayı iten parça yok");
        }

        /// <summary>[render-layout] Below the settings, always in reach: the progress, one status line, the render button and the files.</summary>
        private FrameworkElement BuildActions()
        {
            var panel = new StackPanel();
            panel.Children.Add(_progress);
            _status.Style = (Style)Application.Current.FindResource("Text.Caption");
            _status.Margin = new Thickness(0, 0, 0, 8);
            _status.MaxHeight = 120;
            panel.Children.Add(_status);
            _render.Style = (Style)Application.Current.FindResource("Btn.Primary");
            _render.HorizontalAlignment = HorizontalAlignment.Stretch;
            _render.Click += (_, _) =>
            {
                if (_cancel != null) _cancel.Cancel();
                else _ = Render();
            };
            panel.Children.Add(BuildSlots());   // [r-yuvalar] shown from the second result on
            panel.Children.Add(_render);
            var files = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
            foreach (var (b, icon) in new[] { (_open, "I.Folder"), (_save, "I.Save"), (_csv, "I.Export"), (_report, "I.Sheet"), (_export, "I.Picture") })
            {
                b.Style = (Style)Application.Current.FindResource("Btn.Icon");
                b.Content = new RobotWin.Studio.Theme.Icon { Data = (Geometry)Application.Current.FindResource(icon), Size = 16 };
                b.Margin = new Thickness(0, 0, 6, 0);
                files.Children.Add(b);
            }

            _csv.Click += (_, _) => ExportCsv();
            _report.Click += (_, _) => ExportReport();
            _save.Click += (_, _) => Save();
            _open.Click += (_, _) => Open();
            panel.Children.Add(files);
            return panel;
        }

        /// <summary>[k10-k14] The render's numbers, each read as typed or refused with the reason under its box.</summary>
        private bool ReadNumbers(out double duration, out double stressFps, out double aeroSpeed, out double aeroDir, out double aeroElev)
        {
            bool ok = RobotWin.Studio.Theme.NumberCheck.TryTake(_duration, out duration, "s", 0.01, 120);
            ok &= RobotWin.Studio.Theme.NumberCheck.TryTake(_stressFps, out stressFps, string.Empty, 1, 1000);
            ok &= RobotWin.Studio.Theme.NumberCheck.TryTake(_aeroSpeed, out aeroSpeed, "m/s", 0.01, 343);
            ok &= RobotWin.Studio.Theme.NumberCheck.TryTake(_aeroDir, out aeroDir, "°", -360, 360);
            ok &= RobotWin.Studio.Theme.NumberCheck.TryTake(_aeroElev, out aeroElev, "°", -90, 90);
            return ok;
        }

        /// <summary>[replay] Inputs of the recorded live run; the render feeds them back at their times.</summary>
        public RobotTwin.CoreSim.Automation.InputJournal? Inputs { get; set; }

        /// <summary>[kayit-buradan] Where the recorded run's record starts (s): the render steps to it unrecorded.</summary>
        public double StartAt { get; set; }

        private AnalysisSettings? ReadSettings()
        {
            if (!ReadNumbers(out double duration, out double stressFps, out double aeroSpeed, out double aeroDir, out double aeroElev)) return null;
            // every part ticked: the first 12 alone were taken, without a word (a drone's fourth propeller stood unsolved)
            var stress = _parts.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (string)c.Tag).ToList();
            return new AnalysisSettings
            {
                Preset = AnalysisPreset.Custom,
                Duration = duration,
                StartAt = StartAt,
                OutputRate = 200,
                Accuracy = _accuracy.SelectedItem is ComboBoxItem { Tag: AccuracyPreset a } ? a : AccuracyPreset.Fine,
                Firmware = true,
                Stress = _stressOn.IsChecked == true && stress.Count > 0,
                StressObjects = stress,
                StressInstants = Math.Max(2, (int)Math.Ceiling(duration * stressFps)),
                StressTargetCells = 700,
                Aero = _aero.IsChecked == true,
                Aero3D = true,
                AeroTunnel = _tunnel.IsChecked == true,
                AeroSpeed = aeroSpeed,
                AeroDirectionDeg = aeroDir,
                AeroElevationDeg = aeroElev,
                AeroResolution = 18,
                AeroPasses = 15,
                Thermal = _thermal.IsChecked == true,
                ThermalExtend = 0,
                ThermalFrames = Math.Max(10, (int)(duration * 10)),
                UncertaintyRuns = _bands.IsChecked == true ? 4 : 0,
                StressMeshCheck = _meshCheck.IsChecked == true,
                StressModal = _modal.IsChecked == true,
                TimeStepCheck = _stepCheck.IsChecked == true,
                OrderCheck = _orderCheck.IsChecked == true,
                Reports = SelectedReports(),   // [r-cesit]
                Inputs = Inputs
            };
        }

        private async Task Render()
        {
            var s = ReadSettings();
            if (s == null)
            {
                _status.Text = Shell.Lang.T("Bir değer okunamadı");
                return;
            }

            _cancel = new CancellationTokenSource();
            var token = _cancel.Token;
            _render.Content = "İptal et";
            _csv.IsEnabled = _report.IsEnabled = _save.IsEnabled = false;
            _status.Text = "Render başlıyor…";
            BeginLoading(s);
            string shownPhase = string.Empty;
            var phaseClock = System.Diagnostics.Stopwatch.StartNew();
            var progress = new Progress<(string Phase, double Value)>(p =>
            {
                // [render-layout] the stage's own pace says how long it still takes (its parts, named after the colon, are one stage)
                string stage = p.Phase.Split(':')[0];
                if (stage != shownPhase)
                {
                    shownPhase = stage;
                    phaseClock.Restart();
                }

                _progress.Value = p.Value;
                double elapsed = phaseClock.Elapsed.TotalSeconds;
                string left = p.Value > 0.03 && elapsed > 2 ? " · kalan ~" + Clock(elapsed * (1 - p.Value) / p.Value) : string.Empty;
                _status.Text = $"{p.Phase} · %{p.Value * 100:0}" + left;
                LoadingProgress(p.Phase, p.Value, left);
            });
            IProgress<(string, double)> report = progress;
            string lastPhase = string.Empty;
            double lastValue = -1;
            long lastTick = 0;
            void OnProgress(string phase, double v)
            {
                long now = Environment.TickCount64;
                if (phase == lastPhase && Math.Abs(v - lastValue) < 0.01 && now - lastTick < 250) return;
                lastPhase = phase;
                lastValue = v;
                lastTick = now;
                report.Report((phase, v));
            }

            // [r-simulasyon] a long render writes its record to a checkpoint as it goes (named by the world's and the settings'
            // digest); the same render started again after it was cut short carries on from there, and a finished one drops it
            if (s.CheckpointEvery <= 0 && s.Duration >= 5) s.CheckpointEvery = Math.Max(1, s.Duration / 20);
            string? checkpoint = null;
            try
            {
                string dir = Path.Combine(Shell.UserDirs.Local, "RobotWinStudio", "render-checkpoints");
                Directory.CreateDirectory(dir);
                checkpoint = Path.Combine(dir, AnalysisRun.Digest(_world, s).Substring(0, 24) + ".rwanalysis");
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                checkpoint = null;
            }

            try
            {
                bool resume = checkpoint != null && File.Exists(checkpoint);
                if (resume) _status.Text = Shell.Lang.T("Ara kayıttan sürdürülüyor…");
                var result = await Task.Run(() =>
                {
                    if (resume)
                    {
                        try
                        {
                            return AnalysisRun.Resume(_world, checkpoint!, _geometry, token, OnProgress, s.Inputs);
                        }
                        catch (Exception ex) when (ex is InvalidOperationException || ex is InvalidDataException || ex is IOException)
                        {
                            File.Delete(checkpoint!);   // not this render's, or broken: a fresh one
                        }
                    }

                    return AnalysisRun.Run(_world, s, _geometry, token, OnProgress, s.CheckpointEvery > 0 ? checkpoint : null);
                }, token);
                if (!result.Cancelled && checkpoint != null && File.Exists(checkpoint)) File.Delete(checkpoint);
                EndLoading(null, result);
                Show(result);
                NoteCosts(result);   // [r-arayuz]
            }
            catch (OperationCanceledException)
            {
                _status.Text = "İptal edildi.";
                EndLoading(null);
            }
            catch (Exception ex)   // (whatever it is: one of no known kind left the window at the share it had got to, for good)
            {
                _status.Text = "Render alınamadı: " + Shell.Lang.Of(ex);
                EndLoading(Shell.Lang.T("Render alınamadı: ") + Shell.Lang.Of(ex));
            }
            finally
            {
                _cancel = null;
                _render.Content = "Yeniden render al";
                _progress.Value = 0;
                AnalysisRun.ReturnMemory();
            }
        }

        // ================================================================ timeline

        private FrameworkElement BuildTimeline()
        {
            // [pencere-boyutu] one row where it fits; in a narrow view the colours and the overlays take a row of their own under it
            // (at 150 % on a full-HD screen nine of them lay under the settings, out of reach)
            var bar = new Grid { Margin = new Thickness(8, 6, 8, 6) };
            foreach (var w in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto }) bar.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            bar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            bar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var leftSide = new StackPanel { Orientation = Orientation.Horizontal };
            Button Transport(string icon, string tip, Action act)
            {
                var b = new Button { Style = (Style)Application.Current.FindResource("Btn.Icon"), ToolTip = tip, Margin = new Thickness(0, 0, 2, 0), Content = new RobotWin.Studio.Theme.Icon { Data = (Geometry)Application.Current.FindResource(icon), Size = 16 } };
                b.Click += (_, _) => act();
                return b;
            }

            double Frame() => 1.0 / Math.Max(1, _result?.Settings.OutputRate ?? 200);
            leftSide.Children.Add(Transport("I.SkipStart", "Başa (Home)", () => Seek(0)));
            leftSide.Children.Add(Transport("I.StepBack", "Önceki kare (←)", () => Seek(_t - Frame())));
            _play.Style = (Style)Application.Current.FindResource("Btn.Icon");
            _play.Margin = new Thickness(0, 0, 2, 0);
            _play.Content = new RobotWin.Studio.Theme.Icon { Data = (Geometry)Application.Current.FindResource("I.Play"), Size = 16 };
            _play.Click += (_, _) => TogglePlay();
            leftSide.Children.Add(_play);
            leftSide.Children.Add(Transport("I.Step", "Sonraki kare (→)", () => Seek(_t + Frame())));
            leftSide.Children.Add(Transport("I.SkipEnd", "Sona (End)", () => Seek(_result?.Channels.Duration ?? 0)));
            leftSide.Children.Add(IconToggle(_loop, "I.Loop"));
            foreach (var x in new[] { 0.05, 0.1, 0.25, 0.5, 1.0, 2.0 }) _speed.Items.Add(new ComboBoxItem { Content = "×" + x.ToString("0.##", CultureInfo.CurrentCulture), Tag = x });
            _speed.SelectedIndex = 3;
            _speed.Width = 64;
            _speed.Margin = new Thickness(8, 0, 0, 0);
            _speed.ToolTip = "Oynatma hızı";
            leftSide.Children.Add(_speed);
            bar.Children.Add(leftSide);

            var rightSide = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            foreach (var m in new[] { "Renk: gerilme (von Mises)", "Renk: yok", "Renk: hız oku", "Renk: sıcaklık", "Renk: elektrik (akım, güç)", "Renk: basınç (pnömatik, hidrolik, gaz)", "Renk: kablo gerilim düşümü", "Renk: akım yoğunluğu", "Kaldırma merkezi" }) _mode.Items.Add(m);
            _mode.SelectedIndex = 0;
            _mode.SelectionChanged += (_, _) => Seek(_t);
            _forces.Checked += (_, _) => Seek(_t);
            _forces.Unchecked += (_, _) => Seek(_t);
            _air.Checked += (_, _) => Seek(_t);
            _air.Unchecked += (_, _) => Seek(_t);
            _scene.VapourLegendShown = false;   // [vapour] the render's timeline carries the densities (the scene's box sat under its text)
            _vapour.Checked += (_, _) =>
            {
                _scene.ShowVapourDensity = true;
                Seek(_t);
            };
            _vapour.Unchecked += (_, _) =>
            {
                _scene.ShowVapourDensity = false;
                Seek(_t);
            };
            _details.Checked += (_, _) => _detailsCard.Visibility = Visibility.Visible;
            _details.Unchecked += (_, _) => _detailsCard.Visibility = Visibility.Collapsed;
            rightSide.Children.Add(_mode);
            rightSide.Children.Add(new Border { Width = 8 });
            rightSide.Children.Add(IconToggle(_forces, "I.Force"));
            rightSide.Children.Add(IconToggle(_contactsOn, "I.Spark"));   // [r-cesit-2]
            rightSide.Children.Add(IconToggle(_loadPathOn, "I.Joint"));   // [r-cesit-2] the force flow
            _loadPathOn.Checked += (_, _) => Seek(_t);
            _loadPathOn.Unchecked += (_, _) => Seek(_t);
            rightSide.Children.Add(IconToggle(_radioOn, "I.Bell"));   // [r-cesit-2] the radio links
            rightSide.Children.Add(IconToggle(_workspaceOn, "I.Zone"));   // [r-cesit-2] the arms' workspaces
            _workspaceOn.Checked += (_, _) => Seek(_t);
            _workspaceOn.Unchecked += (_, _) => Seek(_t);
            _radioOn.Checked += (_, _) => Seek(_t);
            _radioOn.Unchecked += (_, _) => Seek(_t);
            _contactsOn.Checked += (_, _) => Seek(_t);
            _contactsOn.Unchecked += (_, _) => Seek(_t);
            rightSide.Children.Add(IconToggle(_air, "I.Wind"));
            rightSide.Children.Add(IconToggle(_vapour, "I.Vapour"));
            rightSide.Children.Add(IconToggle(_streamlines, "I.Route"));   // [r-akiskan]
            rightSide.Children.Add(IconToggle(_trails, "I.Move"));   // [r-cesit] the motion's trails
            if (HasField()) rightSide.Children.Add(IconToggle(_magneticOn, "I.Magnet"));   // [render-yeni-fizik] Analysis/RenderWindow.Magnetic.cs
            _magneticOn.Checked += (_, _) => Seek(_t);
            _magneticOn.Unchecked += (_, _) => Seek(_t);
            if (HasSensors()) rightSide.Children.Add(IconToggle(_camerasOn, "I.Eye"));   // [r-kamera] [r-sensor] the cameras' pictures, the sensors' readings
            _trails.Checked += (_, _) => Seek(_t);
            _trails.Unchecked += (_, _) => Seek(_t);
            rightSide.Children.Add(IconToggle(_section, "I.Section"));
            rightSide.Children.Add(IconToggle(_meshEdges, "I.Grid"));   // [r-isi-2] the meshes under the fields
            _meshEdges.Checked += (_, _) => Seek(_t);
            _meshEdges.Unchecked += (_, _) => Seek(_t);
            rightSide.Children.Add(IconToggle(_follow, "I.Focus"));
            rightSide.Children.Add(IconToggle(_sample, "I.Probe"));   // [r-deger] the sample tool's pins
            rightSide.Children.Add(IconToggle(_details, "I.Info"));
            Grid.SetColumn(rightSide, 3);
            bar.Children.Add(rightSide);
            _timeline.Margin = new Thickness(8, 0, 12, 0);
            _timeline.ValueChanged += (_, e) =>
            {
                if (!_seeking) Seek(e.NewValue);
            };
            var at = RobotWin.Studio.Theme.SliderInput.Create(_timeline, "0.000", " s", width: 86);   // [slider-input] jump to a typed time
            at.ToolTip = "Zamana git (s): yazıp Enter";
            Grid.SetColumn(at, 2);
            bar.Children.Add(at);
            Grid.SetColumn(_timeline, 1);
            _timeline.VerticalAlignment = VerticalAlignment.Center;
            bar.Children.Add(_timeline);
            bar.SizeChanged += (_, e) =>
            {
                if (!e.WidthChanged) return;
                double asked = leftSide.DesiredSize.Width + at.DesiredSize.Width + rightSide.Children.Cast<UIElement>().Sum(c => c.DesiredSize.Width) + 180;
                bool two = asked > e.NewSize.Width;
                Grid.SetRow(rightSide, two ? 1 : 0);
                Grid.SetColumn(rightSide, two ? 0 : 3);
                Grid.SetColumnSpan(rightSide, two ? 4 : 1);
                rightSide.Margin = new Thickness(two ? 0 : 8, two ? 6 : 0, 0, 0);
            };
            PreviewKeyDown += (_, e) =>
            {
                if (_result == null) return;
                // Typing in a box (the channel search, settings) keeps its keys: Space, arrows, Home and End edit the text.
                if (e.OriginalSource is System.Windows.Controls.Primitives.TextBoxBase || e.OriginalSource is PasswordBox
                    || Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase || Keyboard.FocusedElement is ComboBox { IsEditable: true }) return;
                double frame = 1.0 / Math.Max(1, _result.Settings.OutputRate);
                if (e.Key == Key.Space) TogglePlay();
                else if (e.Key == Key.Right) Seek(_t + frame);
                else if (e.Key == Key.Left) Seek(_t - frame);
                else if (e.Key == Key.Home) Seek(0);
                else if (e.Key == Key.End) Seek(_result.Channels.Duration);
                else return;
                e.Handled = true;
            };
            return bar;
        }

        /// <summary>[render-layout] A switch drawn as an icon (the overlays, the loop), its meaning in its tooltip.</summary>
        private static CheckBox IconToggle(CheckBox box, string icon)
        {
            box.Style = (Style)Application.Current.FindResource("Toggle.Tool");
            box.Content = new RobotWin.Studio.Theme.Icon { Data = (Geometry)Application.Current.FindResource(icon), Size = 16 };
            box.Margin = new Thickness(0, 0, 2, 0);
            box.VerticalAlignment = VerticalAlignment.Center;
            return box;
        }

        /// <summary>A duration as m:ss (or h:mm:ss).</summary>
        private static string Clock(double seconds)
        {
            var t = TimeSpan.FromSeconds(Math.Max(0, Math.Round(seconds)));
            return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : t.ToString(@"m\:ss", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// [colour-scale] The colour bar with the range in its unit, and for stress the scale's choices under it:
        /// the render's highest value, the material's yield stress, or a fixed range typed in the chosen unit.
        /// </summary>
        private FrameworkElement BuildScalePanel()
        {
            foreach (var m in new[] { "Render'ın en yükseği", "Akma sınırı", "Sabit aralık", "Bu karenin en yükseği" }) _scale.Items.Add(m);   // [render-layout] short: the box is the scale's, its tooltip says so
            _scale.SelectedIndex = 0;
            foreach (var (label, factor) in new[] { ("Otomatik birim", 0.0), ("MPa", 1e6), ("kPa", 1e3), ("Pa", 1.0) }) _unit.Items.Add(new ComboBoxItem { Content = label, Tag = factor });
            _unit.SelectedIndex = 0;
            _scale.SelectionChanged += (_, _) =>
            {
                if (_scale.SelectedIndex == 2 && !_rangeTyped)
                {
                    // The fixed range starts from what the field shows now, in its unit ([r-alanlar] the field drawn last).
                    _scaleLow.Text = Fmt(_fieldShown.Low / _fieldShown.Factor);
                    _scaleHigh.Text = Fmt(_fieldShown.High / _fieldShown.Factor);
                }

                Seek(_t);
            };
            _unit.SelectionChanged += (_, _) => Seek(_t);
            foreach (var box in new[] { _scaleLow, _scaleHigh })
            {
                box.TextChanged += (_, _) =>
                {
                    if (!box.IsKeyboardFocusWithin) return;
                    _rangeTyped = true;
                    Seek(_t);
                };
            }

            _fixedRange.Children.Add(_scaleLow);
            _fixedRange.Children.Add(new TextBlock { Text = "–", Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) });
            _fixedRange.Children.Add(_scaleHigh);
            _fixedRange.Children.Add(_scaleUnit);
            _scaleControls.Children.Add(_scale);
            _unit.Margin = new Thickness(0, 6, 0, 0);
            _unit.HorizontalAlignment = HorizontalAlignment.Left;
            _scaleControls.Children.Add(_unit);
            _scaleControls.Children.Add(_fixedRange);
            AttachFieldScale(_scaleControls);   // [r-alanlar] logarithmic, threshold (Analysis/RenderWindow.Scale.cs)
            // [modal] the stress, or one of the parts' natural modes
            _vibration.Items.Add("Gerilme");
            _vibration.Items.Add("Yorulma hasarı");   // [r-cesit-2] index 1; the modes from 2
            for (int k = 1; k <= 6; k++) _vibration.Items.Add($"Kip {k}");
            _vibration.SelectedIndex = 0;
            _vibration.SelectionChanged += (_, _) => Seek(_t);
            _scaleControls.Children.Add(_vibration);
            var stack = new StackPanel();
            stack.Children.Add(_colorBar);
            stack.Children.Add(_scaleControls);
            _scalePanel.Background = new SolidColorBrush(Color.FromArgb(0xC0, 0x10, 0x10, 0x14));
            // [pencere-boyutu] in a low view it scrolls: its choices were cut off at the view's edge
            _scalePanel.Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = stack };
            return _scalePanel;
        }

        /// <summary>The stress unit chosen: its size in Pa and its name (automatic: MPa for typed values, SI prefix for labels).</summary>
        private (double Factor, string Unit) StressUnit() => _unit.SelectedItem is ComboBoxItem { Tag: double f } && f > 0 ? (f, (string)((ComboBoxItem)_unit.SelectedItem).Content) : (1e6, "MPa");

        private bool AutoUnit => _unit.SelectedIndex <= 0;

        private string StressText(double pa)
        {
            if (AutoUnit) return SiValue.Shown(pa, "Pa");
            var (f, u) = StressUnit();
            return Fmt(pa / f) + " " + u;
        }

        private static string Fmt(double v)
        {
            double a = Math.Abs(v);
            string format = a >= 100 ? "0" : a >= 10 ? "0.#" : a >= 1 ? "0.##" : "0.###";
            return v.ToString(format, CultureInfo.CurrentCulture);
        }

        private static bool TryNumber(TextBox box, out double v) => RobotWin.Studio.Theme.NumberCheck.TryTake(box, out v);   // [k10-k14]

        /// <summary>[r-alanlar] The field drawn last: its range and its unit's size, where the fixed range starts from.</summary>
        private (double Low, double High, double Factor) _fieldShown = (0, 1e6, 1e6);

        /// <summary>[r-alanlar] The stress bar: over the yield, or the range with the log and the threshold.</summary>
        private void ShowStressBar(bool yield, double low, double high, bool fixedRange, double thr)
        {
            if (yield) _colorBar.Show("von Mises / akma sınırı", 0, 1, BarPalette(LinePlot.Heat, 0, 1, double.NaN), v => v.ToString("0.##", CultureInfo.CurrentCulture), LogScale ? "logaritmik" : string.Empty, f => ValueAt(f, 0, 1));
            else _colorBar.Show("von Mises gerilmesi", low, high, BarPalette(LinePlot.Heat, low, high, thr), StressText, ScaleNote(fixedRange, thr, StressText), f => ValueAt(f, low, high));
        }

        /// <summary>The stress range the colours span (Pa): the fixed one when it is valid, else 0 to the render's highest.</summary>
        private (double Low, double High, bool Fixed) StressRange()
        {
            if (_scale.SelectedIndex == 2 && TryNumber(_scaleLow, out double lo) && TryNumber(_scaleHigh, out double hi) && hi > lo)
            {
                var (f, _) = StressUnit();
                return (lo * f, hi * f, true);
            }

            return (0, _stressMax, false);
        }

        /// <summary>Sets the stress colour scale (0 render's highest, 1 yield, 2 fixed <paramref name="low"/>–<paramref name="high"/> in <paramref name="unit"/>).</summary>
        public void SetColourScale(int scale, double low = 0, double high = 0, string? unit = null)
        {
            if (unit != null)
                for (int i = 0; i < _unit.Items.Count; i++)
                    if (_unit.Items[i] is ComboBoxItem { Content: string u } && string.Equals(u, unit, StringComparison.OrdinalIgnoreCase)) _unit.SelectedIndex = i;
            if (scale == 2 && high > low)
            {
                _rangeTyped = true;
                _scaleLow.Text = Fmt(low);
                _scaleHigh.Text = Fmt(high);
            }

            _scale.SelectedIndex = Math.Max(0, Math.Min(_scale.Items.Count - 1, scale));
            Seek(_t);
        }

        private void TogglePlay()
        {
            if (_result == null) return;
            _playing = !_playing;
            _play.Content = new RobotWin.Studio.Theme.Icon { Data = (Geometry)Application.Current.FindResource(_playing ? "I.Pause" : "I.Play"), Size = 16 };
            if (_playing)
            {
                if (_t >= _result.Channels.Duration - 1e-9) _t = 0;
                _lastTick = DateTime.Now;
                _timer.Start();
            }
            else _timer.Stop();
        }

        private void Tick()
        {
            if (_result == null || !_playing) return;
            var now = DateTime.Now;
            double dt = (now - _lastTick).TotalSeconds;
            _lastTick = now;
            double speed = _speed.SelectedItem is ComboBoxItem { Tag: double x } ? x : 1;
            double t = _t + dt * speed;
            if (t >= _result.Channels.Duration)
            {
                if (_loop.IsChecked == true) t = 0;   // [render-layout] the loop starts again
                else
                {
                    t = _result.Channels.Duration;
                    TogglePlay();
                }
            }

            Seek(t);
        }

        // ================================================================ results

        private void BuildTabs()
        {
            // [unified-timeline] the whole record on one time axis, first: what happened, the boards' code, the circuit, the motion
            _unified.TimeClicked += t => Seek(t - (_result is { } r && r.Channels.Count > 0 ? r.Channels.Time(0) : 0));
            _tabs.Items.Add(new TabItem { Header = "Zaman çizelgesi", Content = new Border { Margin = new Thickness(6), Child = _unified } });

            var graphs = new DockPanel { Margin = new Thickness(6) };
            var chans = new DockPanel { Width = 280, Margin = new Thickness(0, 0, 6, 0) };
            DockPanel.SetDock(_filter, Dock.Top);
            chans.Children.Add(_filter);
            chans.Children.Add(_channels);
            DockPanel.SetDock(chans, Dock.Left);
            graphs.Children.Add(chans);
            var benchBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            var import = new Button { Content = "Tezgâh ölçümü içe aktar (CSV)…", Padding = new Thickness(8, 2, 8, 2), ToolTip = null };
            import.Click += (_, _) => ImportBench();
            var compare = new Button { Content = "Seçili kanalla karşılaştır", Padding = new Thickness(8, 2, 8, 2) };
            compare.Click += (_, _) => CompareBench();
            benchBar.Children.Add(import);
            benchBar.Children.Add(_benchPick);
            benchBar.Children.Add(compare);
            // [r-grafikler] the selected channels' spectra instead of their time series; Shift+click measures
            _spectrum.Margin = new Thickness(12, 0, 0, 0);
            _spectrum.VerticalAlignment = VerticalAlignment.Center;
            _spectrum.Foreground = Res("B.Text");
            _spectrum.Checked += (_, _) => PlotSelected();
            _spectrum.Unchecked += (_, _) => PlotSelected();
            benchBar.Children.Add(_spectrum);
            benchBar.Children.Add(new TextBlock { Text = "Shift+tık: A/B ölçümü · sağ tık: kaldır", Style = (Style)Application.Current.FindResource("Text.Caption"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) });
            var plotArea = new DockPanel();
            DockPanel.SetDock(benchBar, Dock.Top);
            DockPanel.SetDock(_benchResult, Dock.Bottom);
            plotArea.Children.Add(benchBar);
            plotArea.Children.Add(_benchResult);
            plotArea.Children.Add(_plot);
            graphs.Children.Add(plotArea);
            _filter.TextChanged += (_, _) => FillChannels();
            _channels.SelectionChanged += (_, _) => PlotSelected();
            _plot.Seek += Seek;
            _tabs.Items.Add(new TabItem { Header = "Grafikler", Content = graphs });

            var parts = new DockPanel { Margin = new Thickness(6) };
            var list = new ScrollViewer { Content = _partList, Width = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            DockPanel.SetDock(list, Dock.Left);
            parts.Children.Add(list);
            parts.Children.Add(_stressPlot);
            _stressPlot.Seek += Seek;
            _tabs.Items.Add(new TabItem { Header = "Parçalar · gerilme", Content = parts });

            var heat = new DockPanel { Margin = new Thickness(6) };
            // [r-isi] the thermal map (palette, labelled hot and cold points, sources, a profile line) beside its two charts
            var heatLeft = new DockPanel { Width = 560, Margin = new Thickness(0, 0, 6, 0) };
            var heatBar = new StackPanel { Orientation = Orientation.Horizontal };
            heatBar.Children.Add(_heatPart);
            foreach (var name in new[] { "Gökkuşağı", "Isı kamerası", "Gri" }) _heatPalette.Items.Add(name);
            _heatPalette.SelectedIndex = 0;
            _heatPalette.SelectionChanged += (_, _) => _thermalMap.Palette = (ThermalMap.MapPalette)Math.Max(0, _heatPalette.SelectedIndex);
            heatBar.Children.Add(_heatPalette);
            // [r-isi-2] the map's film over the recording
            var heatFilm = new Button { Content = Shell.Lang.T("Film"), Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 2, 10, 2), ToolTip = Shell.Lang.T("Isı haritası filmi (GIF / MP4)") };
            var filmMenu = new ContextMenu();
            foreach (var (text, kind) in new[] { ("Hareketli GIF…", FilmKind.Gif), ("Video (MP4)…", FilmKind.Mp4) })
            {
                var mi = new MenuItem { Header = Shell.Lang.T(text) };
                mi.Click += (_, _) => _ = ExportHeatFilm(kind);
                filmMenu.Items.Add(mi);
            }

            heatFilm.Click += (_, _) =>
            {
                filmMenu.PlacementTarget = heatFilm;
                filmMenu.IsOpen = true;
            };
            heatBar.Children.Add(heatFilm);
            DockPanel.SetDock(heatBar, Dock.Top);
            heatLeft.Children.Add(heatBar);
            heatLeft.Children.Add(new Border { Background = Res("B.Base"), Child = _thermalMap, Margin = new Thickness(0, 6, 0, 0) });
            DockPanel.SetDock(heatLeft, Dock.Left);
            heat.Children.Add(heatLeft);
            var heatCharts = new Grid();
            heatCharts.RowDefinitions.Add(new RowDefinition());
            heatCharts.RowDefinitions.Add(new RowDefinition());
            Grid.SetRow(_profilePlot, 1);
            heatCharts.Children.Add(_heatPlot);
            heatCharts.Children.Add(_profilePlot);
            heat.Children.Add(heatCharts);
            _thermalMap.ProfileChanged += ShowProfile;
            _heatPart.SelectionChanged += (_, _) =>
            {
                ShowHeatPlot();
                ShowThermalMap(_t);
            };
            _heatPlot.Seek += Seek;
            _tabs.Items.Add(new TabItem { Header = "Isı", Content = heat });

            _log.FontFamily = (FontFamily)Application.Current.FindResource("F.Mono");
            _log.Background = Res("B.Base");
            _log.Foreground = Res("B.Text");
            BuildAccuracyTab();   // [d3-3] Analysis/RenderWindow.Accuracy.cs
            _tabs.Items.Add(new TabItem { Header = "Günlük", Content = _log });
        }

        /// <summary>[vapour] Ticks the vapour density box: the recorded vapour's clear part too, coloured by liquid (a snapshot's "…:vapour").</summary>
        /// <summary>How far the replay's camera stands from what it looks at (m), and the height of that (for a snapshot).</summary>
        internal void StandBack(double distance, double lookAt)
        {
            var at = _scene.ViewTarget;
            _scene.LookAt(new System.Windows.Media.Media3D.Point3D(at.X, at.Y, lookAt), distance, 0.5, 1.15);
        }

        public void ShowVapourDensity(bool on) => _vapour.IsChecked = on;

        private void Show(AnalysisResult r)
        {
            if (!_switchingSlot) AddSlot(r);   // [r-yuvalar] every result in its own slot (Analysis/RenderWindow.Slots.cs)
            _result = r;
            _words = RobotTwin.CoreSim.Analysis.Recording.ChannelEnglish.Of(r, _world, Shell.Lang.T, Shell.Lang.NameText);   // [kanal-dili]
            RecordedLoads.Keep(r, _world, _geometry);   // [fem-yukler] for the parts' strength studies
            BuildAnalysisTree();   // [analiz-calisma-alani] the results' rows
            RebindPins();   // [r-deger] the pins stay; those on a stress mesh find the same part's mesh in this result
            ShowReports(r);   // [r-cesit] the reports' tabs (Analysis/RenderWindow.Reports.cs)
            _unified.Load(r);
            _playback.Store = r.Channels;
            _playback.Liquids = r.Liquids;
            _playback.Vapour = r.Vapour;   // [vapour]
            _playback.Breaks = r.Breaks;   // [canli-kirilma]
            _vapour.IsEnabled = r.Vapour != null;
            _playback.Cables = r.Cables;
            if (r.AeroFrames.Count > 0) _air.IsChecked = true;   // the air was computed: show it
            _csv.IsEnabled = _report.IsEnabled = _save.IsEnabled = _export.IsEnabled = true;
            _status.Text = $"{r.SimulatedSeconds:0.###} s hesaplandı: {r.Channels.Count} kare × {r.Channels.Channels.Count} kanal, {r.Stress.Count} parçada {r.Stress.Sum(x => x.Frames.Count)} gerilme çözümü, {r.AeroFrames.Count} akış karesi; {r.WallSeconds:0.0} s sürdü."
                + (r.HaltReason.Length > 0 ? " Durdu: " + r.HaltReason : string.Empty)
                + (r.StepCheck is { } sc ? "\n" + StepCheckLine(sc) : string.Empty)
                + (r.OrderCheck is { } oc ? "\n" + OrderCheckLine(oc) + OrderAgainstStep(oc, r.StepCheck) : string.Empty);
            _stressMax = Math.Max(1e-9, r.Stress.Concat(r.PieceStress.Select(x => x.Stress)).SelectMany(x => x.Frames).Select(f => f.MaxVonMises).DefaultIfEmpty(0).Max());
            _stressMax = Math.Max(_stressMax, FlexStressPeak(r));   // [render] one scale with the flexible bodies (Analysis/RenderWindow.Colour.cs)
            _forceMax = Math.Max(1e-9, r.Loads.Values.SelectMany(l => l).SelectMany(l => l.Loads).Select(l => l.Force.Length).DefaultIfEmpty(0).Max());
            _timeline.Maximum = Math.Max(1e-6, r.Channels.Duration);
            FillChannels();
            foreach (var name in new[] { "scene/ke" })
            {
                var item = _channels.Items.Cast<ListBoxItem>().FirstOrDefault(i => (string)i.Tag == name);
                if (item != null) item.IsSelected = true;
            }

            if (_channels.SelectedItems.Count == 0 && _channels.Items.Count > 0) ((ListBoxItem)_channels.Items[0]).IsSelected = true;
            BuildPartList();
            _heatPart.Items.Clear();
            foreach (var th in r.Thermal) _heatPart.Items.Add(new ComboBoxItem { Content = th.Name, Tag = th });
            if (_heatPart.Items.Count > 0) _heatPart.SelectedIndex = 0;
            var log = new StringBuilder();
            string set = r.Settings.ToString();
            int last = set.LastIndexOf(", ", StringComparison.Ordinal) + 2;   // the accuracy's name after it, with a comma of its own in its number
            log.AppendLine(Shell.Lang.T(set.Substring(0, last - 2)) + ", " + Shell.Lang.T(set.Substring(last)));
            var uncertainty = Uncertainty(r);
            if (uncertainty.Count > 0)
            {
                log.AppendLine(Shell.Lang.T("Sayısal belirsizlik:"));
                foreach (var line in uncertainty) log.AppendLine("  " + Shell.Lang.T(line));
            }

            foreach (var l in r.Log) log.AppendLine(Shell.Lang.T(l));
            foreach (var st in r.Stress)
            {
                log.AppendLine($"[{st.Name}] {st.Method}, {Shell.Lang.T(st.Material)}");
                foreach (var note in st.Notes) log.AppendLine("  " + Shell.Lang.T(note));
            }

            foreach (var a in r.AeroFrames.Where(a => a.Notes.Count > 0)) log.AppendLine(Shell.Lang.T($"[akış t={a.Time:0.00} s]") + " " + string.Join(" ", a.Notes.Select(Shell.Lang.T)));
            log.AppendLine();
            foreach (var e in r.Events.Take(500)) log.AppendLine($"{e.Time,9:0.0000} s  {e.Source}: {Shell.Lang.T(e.Message)}");
            foreach (var s in r.Serial.Take(500)) log.AppendLine($"{s.Time,9:0.0000} s  [{s.Board}] {s.Text.TrimEnd()}");
            _log.Text = log.ToString();
            FillAccuracy(r);
            Seek(0);
        }

        /// <summary>[yuk-kayit] When a load given at a time is over, its repeats too (s).</summary>
        internal static double LastOf(TimedLoad l) => l.Start + Math.Max(0, l.Times - 1) * l.Every + Math.Max(0, l.Duration);

        /// <summary>[yuk-kayit] Draws one channel of the result alone in the charts; nothing before there is a result.</summary>
        private void ShowChannel(string name)
        {
            if (_result?.Channels.Find(name) == null) return;
            _filter.Text = string.Empty;
            ShowTab("Grafikler");
            _channels.SelectedItems.Clear();
            if (_channels.Items.Cast<ListBoxItem>().FirstOrDefault(i => (string)i.Tag == name) is not { } item) return;
            item.IsSelected = true;
            _channels.ScrollIntoView(item);
        }

        /// <summary>[kanal-dili] The shown result's channel names in the language in use: what is measured translated, whose it is as named.</summary>
        private RobotTwin.CoreSim.Analysis.Recording.ChannelEnglish _words = new RobotTwin.CoreSim.Analysis.Recording.ChannelEnglish(Array.Empty<string>(), Shell.Lang.T, Shell.Lang.NameText);

        private void FillChannels()
        {
            _channels.Items.Clear();
            if (_result == null) return;
            string f = _filter.Text.Trim();
            foreach (var c in _result.Channels.Channels)
            {
                if (c.Name.StartsWith("pose/", StringComparison.Ordinal)) continue;
                string label = _words.Label(c.Label) + (c.Unit.Length > 0 ? $" [{Shell.Lang.T(c.Unit)}]" : string.Empty);
                string group = _words.Group(c.Group);
                if (f.Length > 0 && (label + " " + c.Label + " " + c.Group + " " + group).IndexOf(f, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
                _channels.Items.Add(new ListBoxItem { Content = Shell.Lang.Name(label), Tag = c.Name, Foreground = Foreground, ToolTip = group });
            }
        }

        private readonly CheckBox _spectrum = new CheckBox { Content = "Frekans (FFT)", ToolTip = "Spektrum" };

        private void PlotSelected()
        {
            _plot.Series.Clear();
            _plot.Marks.Clear();
            _plot.MarkA = _plot.MarkB = null;
            if (_result == null) return;
            if (_spectrum.IsChecked == true)
            {
                PlotSpectra();
                return;
            }

            _plot.XLabel = "t (s)";
            foreach (var e in _result.Events)
            {
                // [r-grafikler] the events along the top of the chart, coloured as in the timeline
                var c = e.Kind switch
                {
                    "failure" => Color.FromRgb(0xE5, 0x48, 0x4D),
                    "warning" => Color.FromRgb(0xF5, 0x9E, 0x0B),
                    "impact" => Color.FromRgb(0xA8, 0x55, 0xF7),
                    _ => Color.FromRgb(0x8B, 0x8D, 0x98)
                };
                _plot.Marks.Add((e.Time - _result.Channels.Time(0), c));
            }
            var t = _result.Channels.TimeArray();
            int k = 0;
            foreach (ListBoxItem item in _channels.SelectedItems)
            {
                var c = _result.Channels.Find((string)item.Tag);
                if (c == null) continue;
                var band = _result.Bands.TryGetValue(c.Name, out var bb) && bb.Lo.Length == t.Length ? bb : ((double[]?)null, (double[]?)null);
                var color = LinePlot.Palette[k++ % LinePlot.Palette.Length];
                string label = _words.Label(c.Label), unit = Shell.Lang.T(c.Unit);
                _plot.Series.Add(new PlotSeries { Name = label + (band.Item1 != null ? Shell.Lang.T($" (gölge: {_result.BandRuns} tolerans koşusu)") : string.Empty), Unit = unit, X = t, Y = c.ToArray(), Lo = band.Item1, Hi = band.Item2, Color = color });
                foreach (var other in SlotSeries(c.Name, label, unit, color)) _plot.Series.Add(other);   // [r-yuvalar]
                if (DenseSeries(c.Name, label, unit, color) is { } dense) _plot.Series.Add(dense);   // [r-simulasyon]
                if (k >= 6) break;
            }

            if (_benchShown != null && _benchLast != null)
            {
                // The measurement, shifted by the found lag so it lines up with the simulation.
                _plot.Series.Add(new PlotSeries { Name = Shell.Lang.T("ölçüm: ") + _benchShown.Name, Unit = _plot.Series.FirstOrDefault()?.Unit ?? string.Empty, X = _benchShown.T.Select(x => x - _benchLast.Lag).ToArray(), Y = _benchShown.V, Color = Color.FromRgb(0xF5, 0x9E, 0x0B) });
            }

            _plot.Cursor = _t;
            _plot.Refresh();
        }

        /// <summary>[r-grafikler] The selected channels' amplitude spectra (uniform samples at the output rate).</summary>
        private void PlotSpectra()
        {
            _plot.XLabel = "f (Hz)";
            _plot.Cursor = null;
            double fs = _result!.Settings.OutputRate;
            int k = 0;
            foreach (ListBoxItem item in _channels.SelectedItems)
            {
                if (_result.Channels.Find((string)item.Tag) is not { } c || c.Count < 8) continue;
                var spec = RobotTwin.CoreSim.Analysis.Numerics.Spectral.AmplitudeSpectrum(c.ToArray(), fs);
                _plot.Series.Add(new PlotSeries { Name = _words.Label(c.Label), Unit = Shell.Lang.T(c.Unit), X = spec.Frequency, Y = spec.Amplitude, Color = LinePlot.Palette[k++ % LinePlot.Palette.Length] });
                if (k >= 6) break;
            }

            _plot.Refresh();
        }

        private void ImportBench()
        {
            var dlg = new OpenFileDialog { Filter = RobotWin.Studio.Shell.Lang.Filter("Ölçüm kaydı (*.csv;*.txt)|*.csv;*.txt|Tüm dosyalar|*.*") };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                var series = BenchComparison.ParseCsv(File.ReadAllText(dlg.FileName));
                _bench.Clear();
                _bench.AddRange(series);
                _benchPick.Items.Clear();
                foreach (var b in series) _benchPick.Items.Add(new ComboBoxItem { Content = b.Name, Tag = b });
                if (_benchPick.Items.Count > 0) _benchPick.SelectedIndex = 0;
                _benchResult.Text = $"{Path.GetFileName(dlg.FileName)}: {series.Count} sinyal, {series.FirstOrDefault()?.T.Length ?? 0} örnek, {series.FirstOrDefault()?.T.LastOrDefault() ?? 0:0.###} s";
            }
            catch (Exception ex) when (ex is IOException || ex is FormatException || ex is UnauthorizedAccessException)
            {
                _benchResult.Text = "Ölçüm okunamadı: " + Shell.Lang.Of(ex);
            }
        }

        private void CompareBench()
        {
            if (_result == null || _benchPick.SelectedItem is not ComboBoxItem { Tag: BenchSeries raw }) return;
            var item = _channels.SelectedItems.Cast<ListBoxItem>().FirstOrDefault();
            var c = item == null ? null : _result.Channels.Find((string)item.Tag);
            if (c == null)
            {
                _benchResult.Text = "Kanal seçilmedi";
                return;
            }

            // mA / mV logs against A / V channels.
            double scale = raw.Name.IndexOf("mA", StringComparison.Ordinal) >= 0 && c.Unit == "A" || raw.Name.IndexOf("mV", StringComparison.Ordinal) >= 0 && c.Unit == "V" ? 1e-3 : 1;
            var meas = new BenchSeries { Name = raw.Name, T = raw.T, V = raw.V.Select(x => x * scale).ToArray() };
            _benchLast = BenchComparison.Compare(_result.Channels.TimeArray(), c.ToArray(), meas);
            _benchShown = meas;
            _benchResult.Text = $"{_words.Label(c.Label)} ↔ {raw.Name}: " + _benchLast.Summary(Shell.Lang.T(c.Unit))
                + (Math.Abs(_benchLast.Gain - 1) > 0.15 ? $"  — gerçek parça modelden %{(_benchLast.Gain - 1) * 100:+0;-0} farklı; parça 'klon' mu, besleme gerilimi aynı mı?" : string.Empty);
            PlotSelected();
        }

        /// <summary>
        /// [uncertainty] How far the result rests on the solvers' discretisation, in one place: the time step (when checked), the
        /// stress meshes, the flow grid and the parts' tolerances, each as measured in this run.
        /// </summary>
        private static List<string> Uncertainty(AnalysisResult r)
        {
            var lines = new List<string>();
            if (r.StepCheck is { } sc) lines.Add(StepCheckLine(sc));
            if (r.OrderCheck is { } oc) lines.Add(OrderCheckLine(oc) + OrderAgainstStep(oc, r.StepCheck));
            foreach (var st in r.Stress.Where(x => double.IsFinite(x.MeshChange)))
                lines.Add($"Ağ ({st.Name}): daha ince ağda gerilme %{st.MeshChange * 100:0.#} değişiyor " + (!st.MeshSettled ? "(ağla yakınsamıyor)" : st.MeshChange > 0.10 ? "(ağa duyarlı)" : "(ağdan bağımsız)"));
            var grid = r.AeroFrames.Select(a => a.GridUncertainty).Where(double.IsFinite).DefaultIfEmpty(double.NaN).Max();
            if (double.IsFinite(grid)) lines.Add($"Akış ızgarası (GCI): sürükleme ±%{grid * 100:0.#}");
            if (r.BandRuns > 0) lines.Add($"Parça toleransları: {r.BandRuns} koşu, grafiklerde gölge");
            return lines;
        }

        /// <summary>The accuracy box on one of its choices.</summary>
        private void Pick(AccuracyPreset accuracy) =>
            _accuracy.SelectedItem = _accuracy.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag is AccuracyPreset a && a == accuracy);

        private static string StepCheckLine(StepCheck sc) => sc.Chosen ? ChosenStepLine(sc) :
            Shell.Lang.T($"Zaman adımı: ilk {sc.Seconds:0.#} s yarım adımla ({SiValue.Shown(sc.HalfStep, "s")}) yeniden: konum en çok {sc.PositionM * 1000:0.###} mm farklı")
            + (sc.PositionObject != null ? $" ({sc.PositionObject})" : string.Empty) + MostChanged(sc.WorstChannel, sc.WorstRelative) + " — "
            + Shell.Lang.T(sc.WorstRelative > 0.10 ? "adıma duyarlı: daha yüksek doğrulukla render alın" : sc.WorstRelative > 0.02 ? "adıma az duyarlı" : "adımdan bağımsız sayılır");

        /// <summary>The quantity a check changed most, each part in the language in use: a channel's name in it would cut the sentence elsewhere.</summary>
        private static string MostChanged(string? channel, double by) =>
            channel == null ? string.Empty : ", " + Shell.Lang.T($"en çok değişen büyüklük %{by * 100:0.#}") + " (" + Shell.Lang.T(channel) + ")";

        /// <summary>[hf-render] The step the render chose, and what is left between it and the coarser one it was held against.</summary>
        private static string ChosenStepLine(StepCheck sc) =>
            Shell.Lang.T($"Zaman adımı: {SiValue.Shown(sc.Step, "s")} seçildi, {SiValue.Shown(sc.HalfStep, "s")} ile karşılaştırıldı · konum farkı {sc.PositionM * 1000:0.###} mm")
            + (sc.LoadObject != null ? " · " + Shell.Lang.T($"en büyük yük farkı %{sc.LoadRelative * 100:0.#} ({sc.LoadObject})") : string.Empty)
            + (sc.Settled ? string.Empty : " — " + Shell.Lang.T("adımla yakınsamıyor"));

        /// <summary>[order] With the time-step check beside it: the order's effect on the paths as a share of the step's.</summary>
        private static string OrderAgainstStep(OrderCheck oc, StepCheck? sc) =>
            sc == null || !(sc.PositionM > 1e-9) ? string.Empty
            : " · " + Shell.Lang.T($"konumda sıranın etkisi adımınkinin %{oc.PositionM / sc.PositionM * 100:0} kadarı");

        /// <summary>[order] The order check as one line, beside the time-step check's.</summary>
        private static string OrderCheckLine(OrderCheck oc) =>
            Shell.Lang.T($"Adım sırası: ilk {oc.Seconds:0.#} s mekanik önce yeniden: konum en çok {oc.PositionM * 1000:0.###} mm farklı")
            + (oc.PositionObject != null ? $" ({oc.PositionObject})" : string.Empty) + MostChanged(oc.WorstChannel, oc.WorstRelative) + " — "
            + Shell.Lang.T(oc.WorstRelative > 0.10 ? "sıraya duyarlı: daha yüksek doğrulukla render alın" : oc.WorstRelative > 0.02 ? "sıraya az duyarlı" : "sıradan bağımsız sayılır");

        private void BuildPartList()
        {
            _partList.Children.Clear();
            _stressPlot.Series.Clear();
            if (_result == null) return;
            int k = 0;
            foreach (var st in _result.Stress.OrderBy(x => _result.Breaks?.BrokeAt(x.ObjectId) != null ? 0 : 1).ThenBy(x => x.Critical?.MinSafetyFactor ?? double.MaxValue))
            {
                var crit = st.Critical;
                // [kirilma-render] what it was pressed with up to its break says nothing of its safety: what broke it does
                double? broke = _result.Breaks?.BrokeAt(st.ObjectId);
                var breaking = broke == null ? null : _result.Events.FirstOrDefault(e => e.Code == RobotTwin.CoreSim.EventCodes.PartBroken && (e.Source == st.ObjectId || e.Source == st.Name));
                var b = new Button
                {
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(0, 0, 0, 4),
                    Padding = new Thickness(8, 4, 8, 4),
                    Content = crit == null
                        ? new TextBlock { Text = st.Name + " — " + string.Join(" ", st.Notes.Select(Shell.Lang.T)), TextWrapping = TextWrapping.Wrap }
                        : new TextBlock
                        {
                            Text = broke is { } at ? $"{st.Name} · {st.Material}\nt = {breaking?.Time ?? at:0.000} s'de kırıldı" + (breaking is { Value: > 0 } ? $": kesitte {SiValue.Shown(breaking.Value, "Pa")}" : string.Empty) + $"\nkırılmadan önce en çok σ = {SiValue.Shown(crit.MaxVonMises, "Pa")}" :
                                   $"{st.Name} · {st.Material}\nen kötü an t = {crit.Time:0.000} s: σ = {SiValue.Shown(crit.MaxVonMises, "Pa")}, emniyet {crit.MinSafetyFactor:0.#}"
                                   + (crit.MinSafetyFactor < 1 ? !crit.SplitsFirst ? "  — AKAR / KIRILIR" : st.Brittle ? "  — KIRILIR" : st.Layered ? "  — KATMANINDAN AYRILIR" : "  — LİFİ BOYUNCA YARILIR" : crit.MinSafetyFactor < 2 ? "  — sınırda" : string.Empty)
                                   + (double.IsFinite(st.MeshChange) ? $"\nağ yakınsaması: %{st.MeshChange * 100:0.#} " + (!st.MeshSettled ? "(ağla yakınsamıyor)" : st.MeshChange > 0.10 ? "(ağa duyarlı)" : "(ağdan bağımsız)") : string.Empty),
                            Foreground = broke != null || crit.MinSafetyFactor < 1 ? Brushes.OrangeRed : crit.MinSafetyFactor < 2 ? Brushes.Orange : Foreground,
                            TextWrapping = TextWrapping.Wrap
                        },
                    ToolTip = "O ana git"
                };
                if (crit != null)
                {
                    double tc = crit.Time - (_result.Channels.Count > 0 ? _result.Channels.Time(0) : 0);
                    b.Click += (_, _) => Seek(tc);
                }

                _partList.Children.Add(b);
                if (RobotTwin.CoreSim.Analysis.Export.InpExport.CanExport(st))
                {
                    var export = new Button { Content = "Dışa aktar (.inp)", Margin = new Thickness(12, 0, 0, 8), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 2, 8, 2),
                        ToolTip = null };
                    var part = st;
                    export.Click += (_, _) =>
                    {
                        var dlg = new SaveFileDialog { Filter = RobotWin.Studio.Shell.Lang.Filter("Abaqus / CalculiX girdisi (*.inp)|*.inp"), FileName = part.Name + ".inp" };
                        if (dlg.ShowDialog(this) != true) return;
                        RobotTwin.CoreSim.Analysis.Export.InpExport.Save(part, dlg.FileName);
                        _status.Text = "Dışa aktarıldı: " + dlg.FileName;
                    };
                    _partList.Children.Add(export);
                }

                if (st.Frames.Count > 0)
                {
                    double t0 = _result.Channels.Count > 0 ? _result.Channels.Time(0) : 0;
                    _stressPlot.Series.Add(new PlotSeries
                    {
                        Name = st.Name,
                        Unit = "Pa",
                        X = st.Frames.Select(f => f.Time - t0).ToArray(),
                        Y = st.Frames.Select(f => f.MaxVonMises).ToArray(),
                        Color = LinePlot.Palette[k++ % LinePlot.Palette.Length]
                    });
                }
            }

            if (_result.Stress.Count == 0) _partList.Children.Add(new TextBlock { Text = "Gerilme hesaplanmadı.", Style = (Style)Application.Current.FindResource("Text.Caption") });
            _stressPlot.Refresh();
        }

        private void ShowHeatPlot()
        {
            _heatPlot.Series.Clear();
            if (_heatPart.SelectedItem is ComboBoxItem { Tag: ThermalResult t })
            {
                var x = t.History.Select(h => h.Time).ToArray();
                _heatPlot.Series.Add(new PlotSeries { Name = "en sıcak", Unit = "°C", X = x, Y = t.History.Select(h => h.Max).ToArray(), Color = LinePlot.Palette[3] });
                _heatPlot.Series.Add(new PlotSeries { Name = "ortalama", Unit = "°C", X = x, Y = t.History.Select(h => h.Mean).ToArray(), Color = LinePlot.Palette[1] });
            }

            Seek(_t);
        }

        // ================================================================ seek + overlays

        /// <summary>[r-simulasyon] The dense sample at an absolute time when the time is inside one of its windows, else -1.</summary>
        private static int DenseIndexAt(RobotTwin.CoreSim.Analysis.Recording.ChannelStore? dense, double t)
        {
            if (dense is not { Count: > 1 }) return -1;
            double step = double.PositiveInfinity;
            for (int k = 1; k < dense.Count; k++) step = Math.Min(step, dense.Time(k) - dense.Time(k - 1));
            int lo = 0, hi = dense.Count - 1;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (dense.Time(mid) < t) lo = mid + 1;
                else hi = mid;
            }

            int best = lo;
            if (lo > 0 && Math.Abs(dense.Time(lo - 1) - t) < Math.Abs(dense.Time(lo) - t)) best = lo - 1;
            return Math.Abs(dense.Time(best) - t) <= 0.6 * step ? best : -1;
        }

        private void Seek(double t)
        {
            if (_result == null || _result.Channels.Count == 0) return;
            var store = _result.Channels;
            t = Math.Max(0, Math.Min(store.Duration, t));
            _t = t;
            int i = AnalysisRun.SampleAt(store, t);
            _playback.Index = i;
            _playback.Part = _filmDirector != null && i + 1 < store.Count ? Math.Max(0, Math.Min(1, (t + store.Time(0) - store.Time(i)) / (store.Time(i + 1) - store.Time(i)))) : 0;
            _playback.Dense = _result.Dense;
            _playback.DenseIndex = DenseIndexAt(_result.Dense, t + store.Time(0));   // [r-simulasyon] a moment inside an event's window
            _seeking = true;
            _timeline.Value = t;
            _seeking = false;
            _frameLine.Text = $"t = {t:0.000} / {store.Duration:0.000} s · kare {i + 1}/{store.Count}";   // [render-layout]
            var overlay = new Model3DGroup();
            // [golge] what explains the scene (paths, arrows, bars, streamlines, sections, points) casts no shadow; the
            // stress- and speed-coloured parts stand in for the parts and keep theirs
            var marks = new Model3DGroup();
            RobotWin.Studio.Render.Annotation.SetIsAnnotation(marks, true);
            overlay.Children.Add(marks);
            var legend = new StringBuilder();   // [render-layout] the frame's details, in the card the Info toggle opens
            var hidden = new List<string>();
            double t0 = store.Time(0);
            _stressModels.Clear();   // [r-deger] this frame's stress meshes, for the pins clicked on them
            _unified.Cursor = t + t0;
            _colorBar.Begin();

            if (_mode.SelectedIndex == 0) StressOverlay(overlay, i, t + t0, hidden, legend);
            else if (_mode.SelectedIndex == 2) SpeedOverlay(overlay, i, legend);
            else if (_mode.SelectedIndex == 8) LiftOverlay(overlay, i, legend);   // [analiz-katmanlari-kalan] each wing's centre of lift
            _scene.SetFlexPieceTints(_mode.SelectedIndex == 0 ? FlexStressTints(i, legend) : null);   // [render] Analysis/RenderWindow.Colour.cs
            _scene.SetTints(_mode.SelectedIndex == 4 ? ElectricTints(i, legend) : _mode.SelectedIndex == 5 ? PressureTints(i, legend) : null);
            // [analiz-katmanlari-kalan] the cables by their recorded voltage drop or current density (cable/<id>/drop, /current)
            _scene.CableColor = _mode.SelectedIndex switch
            {
                4 => CableCurrentColor(i, legend),
                6 => CableChannelColor(i, "drop", "Kablo gerilim düşümü", "V", (_, v) => Math.Abs(v)),
                7 => CableChannelColor(i, "current", "Akım yoğunluğu", "A/mm²", (c, v) => Math.Abs(v) / (WorldCable.CrossSection(c.Awg) * 1e6)),
                _ => null,
            };
            _scene.CableHeatSource = CableHeatAt(i);   // [render-yeni-fizik] hot wires glow, smoke, part and arc as they did
            ThermalCamera(_mode.SelectedIndex == 3, i, t, legend);   // [thermal] the models themselves coloured like a thermal camera
            if (_forces.IsChecked == true) ForceOverlay(marks, i, t + t0, legend);
            ContactsOverlay(marks, i, legend);   // [r-cesit-2] where the bodies touch, the hits between frames (Analysis/RenderWindow.Contacts.cs)
            LoadPathOverlay(marks, i, legend);   // [r-cesit-2] the force flow through the joints (Analysis/RenderWindow.LoadPath.cs)
            RadioOverlay(marks, i, legend);   // [r-cesit-2] the radio links by their loss (Analysis/RenderWindow.Radio.cs)
            WorkspaceOverlay(marks, legend);   // [r-cesit-2] where each arm can reach (Analysis/RenderWindow.Workspace.cs)
            TrailsOverlay(marks, i, legend);   // [r-cesit] the bodies' paths so far
            ShowCameras(i);   // [r-kamera] the camera sensors' pictures at this moment
            SensorsOverlay(marks, i, t + t0);   // [r-sensor] LiDAR points, line spots, every reading
            if (_air.IsChecked == true) AirOverlay(marks, t, legend);
            MagneticOverlay(marks, t + t0, legend);   // [render-yeni-fizik] the field as the run recorded it
            FlowOverlay(marks, i, t, legend);   // [r-akiskan] streamlines, a section, the liquid's pressure on the parts (Analysis/RenderWindow.Flow.cs)
            FieldOverlay(marks, i, t, legend, hidden);   // [r-esdeger] the parts' temperature, stress or the vapour on a section and as an iso-surface
            MeshOverlay(marks, i, t, legend);   // [r-isi-2] the finite elements, the heat cells, the air's lattice
            VapourScale();   // [r-esdeger] the vapour density on the window's one scale
            _scene.SetHidden(hidden);
            _scene.ShowPlayback(overlay);
            if (_follow.IsChecked == true)
            {
                // Keep the moving assembly in view: centre on the mean of everything that moves.
                Vec3 sum = Vec3.Zero;
                int count = 0;
                foreach (var o in _world.Objects)
                {
                    if (o.IsStatic || AnalysisRun.RecordedPose(store, o.Id, i) is not { } pp) continue;
                    sum += pp.Position;
                    count++;
                }

                if (count > 0) _scene.CenterOn(sum / count, _framed ? 0 : AssemblySize(store, i) * 2.2);
                _framed = true;
            }
            UpdatePins(i, t);   // [r-deger]
            _legend.Text = legend.ToString().TrimEnd();
            _details.IsEnabled = _legend.Text.Length > 0;
            _colorBar.End();
            _scalePanel.Visibility = _colorBar.Visibility;
            // [r-alanlar] the scale's boxes for every field with one: stress, temperature, cable current
            bool stressMode = _mode.SelectedIndex == 0;
            _scaleControls.Visibility = _mode.SelectedIndex is 0 or 3 or 4 or 6 or 7 ? Visibility.Visible : Visibility.Collapsed;
            _fixedRange.Visibility = _scale.SelectedIndex == 2 && (!stressMode || _vibration.SelectedIndex == 0) ? Visibility.Visible : Visibility.Collapsed;
            _vibration.Visibility = stressMode && _result?.Stress.Any(st => st.Frames.Count > 1 || st.Modal != null && st.Modal.Shapes.Count > 0) == true ? Visibility.Visible : Visibility.Collapsed;   // [modal] [r-cesit-2]
            _unit.Visibility = stressMode ? Visibility.Visible : Visibility.Collapsed;
            // [r-cesit-2] the fatigue damage has its own log scale: the stress's range, unit, log and threshold stay out of it
            bool damage = stressMode && _vibration.SelectedIndex == 1;
            _scale.Visibility = _logScale.Visibility = _thresholdRow.Visibility = damage ? Visibility.Collapsed : Visibility.Visible;
            if (damage) _unit.Visibility = _fixedRange.Visibility = Visibility.Collapsed;
            _scaleUnit.Text = _thresholdUnit.Text = stressMode ? StressUnit().Unit : _mode.SelectedIndex switch { 3 => "°C", 6 => "V", 7 => "A/mm²", _ => "A" };

            _plot.Cursor = t;
            _plot.Refresh();
            _stressPlot.Cursor = t;
            _stressPlot.Refresh();
            _heatPlot.Cursor = t;
            _heatPlot.Refresh();
            ShowThermalMap(t);
        }

        /// <summary>[r-isi] The chosen part's thermal map at the frame for time <paramref name="t"/>.</summary>
        private void ShowThermalMap(double t)
        {
            if (_heatPart.SelectedItem is ComboBoxItem { Tag: ThermalResult th } && th.Frames.Count > 0)
            {
                int f = 0;
                for (int k = 0; k < th.Times.Count; k++)
                    if (th.Times[k] <= t + 1e-9) f = k;
                _thermalMap.Show(th, f);
            }
            else _thermalMap.Show(null, 0);
        }

        /// <summary>[r-isi] The temperature along the map's line.</summary>
        private void ShowProfile()
        {
            var (mm, c) = _thermalMap.Profile();
            _profilePlot.Series.Clear();
            if (mm.Length > 1) _profilePlot.Series.Add(new PlotSeries { Name = "A → B", Unit = "°C", X = mm, Y = c, Color = LinePlot.Palette[3] });
            _profilePlot.Refresh();
        }

        private void StressOverlay(Model3DGroup g, int i, double time, List<string> hidden, StringBuilder legend)
        {
            if (_result == null || _result.Stress.Count == 0) return;
            int modeIx = _vibration.SelectedIndex - 2;   // [modal] −2: the stress, −1: the fatigue damage
            bool vib = modeIx >= 0;
            bool fatigue = _vibration.SelectedIndex == 1;   // [r-cesit-2]
            var modeLines = new List<string>();
            bool yield = _scale.SelectedIndex == 1;
            // [r-alanlar] the one stress scale of this frame, the flexible bodies' too; log; the threshold (Analysis/RenderWindow.Scale.cs)
            var scale = StressScale(i, time, out bool fixedRange);
            double low = scale.Low, high = scale.High;
            double thr = vib || fatigue ? double.NaN : Threshold(StressUnit().Factor);
            _fieldShown = (low, high, StressUnit().Factor);
            string worst = string.Empty;
            double worstRatio = -1;
            // [parca-gerilme] the whole parts where their bodies are; the pieces of what broke or bent each in its own place, round its bends
            var solved = new List<(StressResult Stress, Func<int, Vec3, Vec3>? Place)>();
            foreach (var st in _result.Stress)
            {
                if (_result.Breaks?.ChangedAt(st.ObjectId) > time + 1e-9 || _result.Breaks?.ChangedAt(st.ObjectId) == null) solved.Add((st, null));
                else if (!vib && !fatigue && PieceStress.At(_result, st.ObjectId, time + 1e-9) is { } pieces)
                {
                    hidden.Add(st.ObjectId);
                    foreach (var x in pieces)
                        if (x.Stress != null) solved.Add((x.Stress, x.Place));
                        else if (x.Drawn != null) g.Children.Add(Unsolved(x.Drawn));
                }
            }

            // [boru-gerilme] glass stays clear under its colours, and goes last: a glass of water showed no water
            bool Clear(StressResult st) => RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.RefractiveIndexOf(_world.Find(st.ObjectId)?.Material) > 1;
            foreach (var (st, place) in solved.OrderBy(x => Clear(x.Stress) ? 1 : 0))
            {
                if (st.Frames.Count == 0 || st.NodeCount == 0) continue;
                var f = st.Frames.OrderBy(x => Math.Abs(x.Time - time)).First();
                if (vib)
                {
                    if (st.Modal == null || st.Modal.Shapes.Count <= modeIx) continue;
                    f = ModeFrame(st.Modal.Shapes[modeIx], st.NodeCount, time);
                    modeLines.Add($"{st.Name}: {st.Modal.Frequencies[modeIx]:0.#} Hz");
                }

                if (fatigue)
                {
                    // the damage field on the frame's deformed shape: each node's Miner damage on the log scale
                    if (FatigueField(st) is not { } field) continue;
                    f = new StressFrame { Time = f.Time, VonMises = field.Shade, MaxVonMises = 1, MaxDisplacement = f.MaxDisplacement, Displacement = f.Displacement };
                }

                if (f.VonMises.Length < st.NodeCount) continue;
                var pose = AnalysisRun.RecordedPose(_result.Channels, st.ObjectId, i);
                if (pose == null) continue;
                var (pos, q, _) = pose.Value;
                double vlo = vib || yield ? 0 : low, vhi = vib ? 1 : yield ? Math.Max(1, st.Yield) : high;
                double Shown(int n) => yield && !vib && !fatigue ? f.UsedAt(n, st.Yield) * vhi : n < f.VonMises.Length ? f.VonMises[n] : 0;   // [katman-dayanimi] of its layers' strength, where they are nearer to parting
                double U(double v) => vib || fatigue ? TextureU(Math.Clamp(v, 0, 1)) : TextureU(Frac(v, vlo, vhi, thr));
                double maxDisp = vib ? f.MaxDisplacement : st.Frames.Max(x => x.MaxDisplacement);
                double size = 0;
                for (int n = 0; n < st.NodeCount; n++) size = Math.Max(size, st.Node(n).Length);
                double exaggerate = maxDisp > 0 ? 0.04 * size / maxDisp : 0;
                if (place != null) exaggerate = 0;   // (its nodes are the straight piece's: what it gives is not theirs)
                var centre = pos + q.Rotate(st.BodyOffset);
                var qb = q * st.BodyTurn;   // the body frame the mesh is in (a wheel stands on its edge)
                var mesh = new MeshGeometry3D();
                for (int n = 0; n < st.NodeCount; n++)
                {
                    var p = st.Node(n);
                    if (f.Displacement.Length >= 3 * st.NodeCount)
                        p += new Vec3(f.Displacement[3 * n], f.Displacement[3 * n + 1], f.Displacement[3 * n + 2]) * exaggerate;
                    var w = place != null ? place(n, p) : centre + qb.Rotate(p);
                    mesh.Positions.Add(new Point3D(w.X, w.Y, w.Z));
                    mesh.TextureCoordinates.Add(new Point(U(Shown(n)), 0.5));
                }

                int stride = st.Order == 2 ? 6 : 3;
                if (st.Method == "beam") BeamMesh(mesh, st, f, centre, q, exaggerate, n => U(Shown(n)));
                else if (st.Surface.Length < stride) continue;
                else for (int k = 0; k + stride <= st.Surface.Length; k += stride)
                {
                    int a = st.Surface[k], b = st.Surface[k + 1], c = st.Surface[k + 2];
                    if (stride == 6)
                    {
                        int ab = st.Surface[k + 3], bc = st.Surface[k + 4], ca = st.Surface[k + 5];
                        Tri(mesh, a, ab, ca);
                        Tri(mesh, ab, b, bc);
                        Tri(mesh, ca, bc, c);
                        Tri(mesh, ab, bc, ca);
                    }
                    else Tri(mesh, a, b, c);
                }

                var mat = new MaterialGroup();
                var brush = StressBrush(thr, Clear(st));
                mat.Children.Add(new DiffuseMaterial(brush));
                mat.Children.Add(new EmissiveMaterial(brush) { Color = Color.FromRgb(170, 170, 170) });
                var model = new GeometryModel3D(mesh, mat) { BackMaterial = mat };
                _stressModels[model] = st;   // [r-deger]
                g.Children.Add(model);
                hidden.Add(st.ObjectId);
                if (vib || fatigue) continue;
                double ratio = f.UsedMost(st.Yield);
                if (ratio > worstRatio)
                {
                    worstRatio = ratio;
                    worst = f.SplitsFirst
                        ? $"{st.Name}: σ = {StressText(f.MaxVonMises)} ({(st.Brittle ? "dayanımının" : st.Layered ? "katman arasının" : "lif yanının")} %{ratio * 100:0.#}'i)"
                        : $"{st.Name}: σ = {StressText(f.MaxVonMises)} (akmanın %{ratio * 100:0.#}'i)";
                }
            }

            if (fatigue)
            {
                FatigueLegend(legend);
                return;
            }

            if (vib)
            {
                legend.AppendLine($"Kip {modeIx + 1}: " + (modeLines.Count > 0 ? string.Join(" · ", modeLines) : "bu kip yok"));
                legend.AppendLine("Renk: kipin genliği; şekil büyütülmüş, oynatırken titreşir");
                _colorBar.Show("Kip genliği", 0, 1, LinePlot.Heat, v => (v * 100).ToString("0", CultureInfo.InvariantCulture) + " %");
                return;
            }

            legend.AppendLine("Renk: von Mises gerilmesi (sağdaki ölçek); deformasyon büyütülmüş");
            ShowStressBar(yield, low, high, fixedRange, thr);
            if (worst.Length > 0) legend.AppendLine("En zorlanan: " + worst);
        }

        /// <summary>[parca-gerilme] A piece whose stress was not solved (a splinter), in the field's neutral grey.</summary>
        private static GeometryModel3D Unsolved(MeshModel drawn)
        {
            var mesh = new MeshGeometry3D();
            foreach (var v in drawn.Vertices) mesh.Positions.Add(new Point3D(v.X, v.Y, v.Z));
            foreach (int k in drawn.Indices) mesh.TriangleIndices.Add(k);
            var grey = new DiffuseMaterial(new SolidColorBrush(Neutral));
            return new GeometryModel3D(mesh, grey) { BackMaterial = grey };
        }

        /// <summary>
        /// [modal] A mode shape as a frame to draw: its displacement swinging with the replay's time (half a cycle a second, so
        /// it can be followed), its colour the amplitude at each node over the largest.
        /// </summary>
        private static StressFrame ModeFrame(float[] shape, int nodes, double time)
        {
            double peak = 0;
            var amp = new float[nodes];
            for (int i = 0; i < nodes && 3 * i + 2 < shape.Length; i++)
            {
                double a = Math.Sqrt(shape[3 * i] * shape[3 * i] + shape[3 * i + 1] * shape[3 * i + 1] + shape[3 * i + 2] * shape[3 * i + 2]);
                amp[i] = (float)a;
                peak = Math.Max(peak, a);
            }

            double swing = Math.Cos(2 * Math.PI * 0.5 * time);
            for (int i = 0; i < nodes; i++) amp[i] = peak > 0 ? (float)(amp[i] / peak) : 0;
            return new StressFrame
            {
                Time = time, VonMises = amp, MaxVonMises = 1, MaxDisplacement = peak,
                Displacement = shape.Select(v => (float)(v * swing)).ToArray()
            };
        }

        /// <summary>A beam drawn with its real cross-section along the deformed axis, coloured per node.</summary>
        private static void BeamMesh(MeshGeometry3D mesh, StressResult st, StressFrame f, Vec3 centre, Quat q, double exaggerate, Func<int, double> shade)
        {
            mesh.Positions.Clear();
            mesh.TextureCoordinates.Clear();
            int n = st.NodeCount;
            if (n < 2) return;
            var axis = (st.Node(n - 1) - st.Node(0)).Normalized();
            var up = st.BeamUp - axis * st.BeamUp.Dot(axis);
            up = up.Length > 1e-9 ? up.Normalized() : (Math.Abs(axis.Z) < 0.9 ? Vec3.UnitZ : Vec3.UnitX);
            var side = axis.Cross(up);
            double hw = st.BeamWidth / 2, hh = st.BeamHeight / 2;
            var corners = new[] { side * hw + up * hh, side * -hw + up * hh, side * -hw + up * -hh, side * hw + up * -hh };
            for (int i = 0; i < n; i++)
            {
                var p = st.Node(i);
                if (f.Displacement.Length >= 3 * n) p += new Vec3(f.Displacement[3 * i], f.Displacement[3 * i + 1], f.Displacement[3 * i + 2]) * exaggerate;
                double u = shade(i);
                foreach (var c in corners)
                {
                    var w = centre + q.Rotate(p + c);
                    mesh.Positions.Add(new Point3D(w.X, w.Y, w.Z));
                    mesh.TextureCoordinates.Add(new Point(u, 0.5));
                }
            }

            for (int i = 0; i + 1 < n; i++)
            {
                for (int k = 0; k < 4; k++)
                {
                    int a = 4 * i + k, b = 4 * i + (k + 1) % 4, c = 4 * (i + 1) + (k + 1) % 4, d = 4 * (i + 1) + k;
                    Tri(mesh, a, b, c);
                    Tri(mesh, a, c, d);
                }
            }

            Tri(mesh, 0, 2, 1);
            Tri(mesh, 0, 3, 2);
            int e = 4 * (n - 1);
            Tri(mesh, e, e + 1, e + 2);
            Tri(mesh, e, e + 2, e + 3);
        }

        /// <summary>Cable colours by recorded current at frame <paramref name="i"/> (dark blue no current, red the render's peak).</summary>
        private Func<WorldCable, Color?> CableCurrentColor(int i, StringBuilder legend)
        {
            var store = _result!.Channels;
            double peak = 1e-9;
            var now = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in _world.Cables)
            {
                if (store.Find("dev/cable:" + c.Id + ":I") is not { } ch) continue;
                peak = Math.Max(peak, ch.ToArray().Where(double.IsFinite).Select(Math.Abs).DefaultIfEmpty(0).Max());
                if (i < ch.Count && double.IsFinite(ch[i])) now[c.Id] = Math.Abs(ch[i]);
            }

            var top = now.OrderByDescending(kv => kv.Value).Take(3)
                .Select(kv => (_world.Cables.FirstOrDefault(x => x.Id == kv.Key) is { } cb ? CableName(cb) : kv.Key) + " " + SiValue.Shown(kv.Value, "A"));
            // [r-alanlar] the run's, this frame's or the fixed range; log; the threshold
            var (low, high, fixedRange) = FieldRange(0, peak, 0, now.Values.DefaultIfEmpty(0).Max(), 1);
            double thr = Threshold(1);
            _fieldShown = (low, high, 1);
            legend.AppendLine($"Kablolar akımla renkli: koyu mavi {SiValue.Shown(low, "A")}, kırmızı {SiValue.Shown(high, "A")}; en yüklü: " + string.Join(", ", top));
            Color Paint(double x) => LinePlot.Heat(0.08 + 0.92 * x);
            if (now.Count > 0) _colorBar.Show("Kablo akımı", low, high, BarPalette(Paint, low, high, thr), v => SiValue.Shown(v, "A"), ScaleNote(fixedRange, thr, v => SiValue.Shown(v, "A")), f => ValueAt(f, low, high));
            return c => now.TryGetValue(c.Id, out double a) ? (Frac(a, low, high, thr) is var f && double.IsNaN(f) ? Neutral : Paint(f)) : (Color?)null;
        }

        /// <summary>
        /// [analiz-katmanlari-kalan] Cable colours by one of the analysis's cable channels at frame <paramref name="i"/>
        /// (cable/&lt;id&gt;/<paramref name="channel"/>), its value through <paramref name="value"/>: dark blue the least, red the run's peak.
        /// </summary>
        private Func<WorldCable, Color?> CableChannelColor(int i, string channel, string title, string unit, Func<WorldCable, double, double> value)
        {
            var store = _result!.Channels;
            double peak = 1e-12;
            var now = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in _world.Cables)
            {
                if (store.Find("cable/" + c.Id + "/" + channel) is not { } ch) continue;
                for (int k = 0; k < ch.Count; k++)
                    if (double.IsFinite(ch[k])) peak = Math.Max(peak, value(c, ch[k]));
                if (i < ch.Count && double.IsFinite(ch[i])) now[c.Id] = value(c, ch[i]);
            }

            var (low, high, fixedRange) = FieldRange(0, peak, 0, now.Values.DefaultIfEmpty(0).Max(), 1);
            double thr = Threshold(1);
            _fieldShown = (low, high, 1);
            string Text(double v) => unit == "V" ? SiValue.Shown(v, "V") : v.ToString(v >= 10 ? "0.#" : "0.###", CultureInfo.CurrentCulture) + " " + unit;
            Color Paint(double x) => LinePlot.Heat(0.08 + 0.92 * x);
            if (now.Count > 0) _colorBar.Show(title, low, high, BarPalette(Paint, low, high, thr), Text, ScaleNote(fixedRange, thr, Text), f => ValueAt(f, low, high));
            return c => now.TryGetValue(c.Id, out double a) ? (Frac(a, low, high, thr) is var f && double.IsNaN(f) ? Neutral : Paint(f)) : (Color?)null;
        }

        /// <summary>
        /// [analiz-katmanlari-kalan] Each wing's centre of lift at frame <paramref name="i"/> (aero/&lt;id&gt;/col-x, -y, -z in the wing's
        /// own frame) with an arrow along its normal as long as its lift, the run's largest a tenth of a metre.
        /// </summary>
        private void LiftOverlay(Model3DGroup g, int i, StringBuilder legend)
        {
            if (_result == null) return;
            var store = _result.Channels;
            var wings = _world.Objects.Where(WorldPhysics.IsWing).ToList();
            double peak = 0;
            foreach (var o in wings)
                if (store.Find("aero/" + o.Id + "/lift") is { } lc)
                    for (int k = 0; k < lc.Count; k++)
                        if (double.IsFinite(lc[k])) peak = Math.Max(peak, Math.Abs(lc[k]));
            if (peak <= 0) return;
            foreach (var o in wings)
            {
                var cx = store.Find("aero/" + o.Id + "/col-x");
                var cy = store.Find("aero/" + o.Id + "/col-y");
                var cz = store.Find("aero/" + o.Id + "/col-z");
                var lift = store.Find("aero/" + o.Id + "/lift");
                if (cx == null || cy == null || cz == null || lift == null || i >= cx.Count || i >= lift.Count || !double.IsFinite(cx[i])) continue;
                if (AnalysisRun.RecordedPose(store, o.Id, i) is not { } pose) continue;
                var at = pose.Position + pose.Orientation.Rotate(new Vec3(cx[i], cy[i], cz[i]));
                var up = pose.Orientation.Rotate(Vec3.UnitZ);
                g.Children.Add(Arrow(at, at + up * (lift[i] / peak * 0.1), Color.FromRgb(0x3B, 0x82, 0xF6), 0.0018));
            }

            legend.AppendLine(Shell.Lang.T($"Oklar: kanatların kaldırması, kaldırma merkezinde (en uzun = {peak:0.##} N)"));
        }

        /// <summary>
        /// [render-yeni-fizik] Each cable's heat at frame <paramref name="i"/> from the circuit's record (its wire's T, INS, MELT,
        /// ARC, GAP and I); null when the run recorded none.
        /// </summary>
        private Func<WorldCable, (double TempC, int Insulation, bool Melted, bool Arcing, double Gap, double Amps)?>? CableHeatAt(int i)
        {
            var store = _result!.Channels;
            if (!_world.Cables.Any(c => store.Find("dev/cable:" + c.Id + ":T") != null)) return null;
            double At(string id, string key, double fallback) =>
                store.Find("dev/cable:" + id + ":" + key) is { } ch && i < ch.Count && double.IsFinite(ch[i]) ? ch[i] : fallback;
            return c => store.Find("dev/cable:" + c.Id + ":T") == null
                ? null
                : (At(c.Id, "T", 25), (int)Math.Round(At(c.Id, "INS", 0)), At(c.Id, "MELT", 0) >= 1, At(c.Id, "ARC", 0) > 0.5, At(c.Id, "GAP", 0), Math.Abs(At(c.Id, "I", 0)));
        }

        private string CableName(WorldCable c) => $"{_world.Find(c.A.ObjectId)?.Name} {c.A.Pin} → {_world.Find(c.B.ObjectId)?.Name} {c.B.Pin}";

        /// <summary>Parts glow by the electrical power their devices dissipate at frame <paramref name="i"/>.</summary>
        private Dictionary<string, Color> ElectricTints(int i, StringBuilder legend)
        {
            var store = _result!.Channels;
            var power = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            var peak = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in store.Channels)
            {
                if (!c.Name.StartsWith("dev/", StringComparison.Ordinal) || c.Unit != "W" || c.Name.StartsWith("dev/cable:", StringComparison.Ordinal)) continue;
                string key = c.Name.Substring(4);
                int slash = key.IndexOf('/');
                string obj = slash > 0 ? key.Substring(0, slash) : key.Split(':')[0];
                if (i < c.Count && double.IsFinite(c[i])) power[obj] = (power.TryGetValue(obj, out var p) ? p : 0) + Math.Abs(c[i]);
                peak[obj] = (peak.TryGetValue(obj, out var q) ? q : 0) + c.ToArray().Where(double.IsFinite).Select(Math.Abs).DefaultIfEmpty(0).Max();
            }

            double max = Math.Max(1e-6, peak.Values.DefaultIfEmpty(0).Max());
            var tints = new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in power)
            {
                double k = Math.Min(1, kv.Value / max);
                var h = LinePlot.Heat(0.15 + 0.85 * k);
                tints[kv.Key] = Color.FromRgb((byte)(h.R * k), (byte)(h.G * k), (byte)(h.B * k));
            }

            var hot = power.OrderByDescending(kv => kv.Value).Take(3).Select(kv => (_world.Find(kv.Key)?.Name ?? kv.Key) + " " + SiValue.Shown(kv.Value, "W"));
            legend.AppendLine("Parçalar harcadığı elektrik gücüyle parlıyor; en çok: " + string.Join(", ", hot));
            return tints;
        }

        /// <summary>
        /// [analysis] Parts coloured by the fluid pressure the render recorded at frame <paramref name="i"/>: pneumatic and
        /// hydraulic cylinders by their higher chamber, compressors and hydraulic units by their tank or line, gas vessels by
        /// their inside, each against its own highest in the run (bar of air and bar of oil are worlds apart).
        /// </summary>
        private Dictionary<string, Color> PressureTints(int i, StringBuilder legend)
        {
            var store = _result!.Channels;
            var now = new Dictionary<string, double>(StringComparer.Ordinal);
            var peak = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var c in store.Channels)
            {
                if (!c.Name.StartsWith("machine/", StringComparison.Ordinal) || c.Unit != "bar") continue;
                string rest = c.Name.Substring(8);
                int slash = rest.IndexOf('/');
                if (slash <= 0) continue;
                string key = rest.Substring(slash + 1);
                if (key is not ("pa" or "pb" or "p")) continue;   // chambers, tank or line, a vessel's inside
                string obj = rest.Substring(0, slash);
                double v = i < c.Count && double.IsFinite(c[i]) ? c[i] : 0;
                now[obj] = Math.Max(now.TryGetValue(obj, out var n) ? n : 0, v);
                peak[obj] = Math.Max(peak.TryGetValue(obj, out var pk) ? pk : 0, c.ToArray().Where(double.IsFinite).DefaultIfEmpty(0).Max());
            }

            var tints = new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in now)
            {
                double k = peak[kv.Key] > 1e-9 ? Math.Max(0, Math.Min(1, kv.Value / peak[kv.Key])) : 0;
                tints[kv.Key] = LinePlot.Heat(0.08 + 0.92 * k);
            }

            if (now.Count == 0)
            {
                legend.AppendLine("Basınç kaydı yok");
                return tints;
            }

            legend.AppendLine("Renk: basınç, her parçanın renderdaki en yükseğine göre");
            foreach (var kv in now.OrderByDescending(kv => kv.Value).Take(4))
                legend.AppendLine($"{_world.Find(kv.Key)?.Name ?? kv.Key}: {kv.Value:0.0} bar (en çok {peak[kv.Key]:0.0} bar)");
            _colorBar.Show("Basınç / parçanın en yükseği", 0, 1, x => LinePlot.Heat(0.08 + 0.92 * x), v => (v * 100).ToString("0", CultureInfo.InvariantCulture) + " %");
            return tints;
        }

        private static void Tri(MeshGeometry3D m, int a, int b, int c)
        {
            m.TriangleIndices.Add(a);
            m.TriangleIndices.Add(b);
            m.TriangleIndices.Add(c);
        }

        private void SpeedOverlay(Model3DGroup g, int i, StringBuilder legend)
        {
            if (_result == null) return;
            var store = _result.Channels;
            double vmax = 0;
            foreach (var o in _world.Objects)
            {
                if (store.Find("body/" + o.Id + "/v") is { } c) vmax = Math.Max(vmax, c.ToArray().Where(double.IsFinite).DefaultIfEmpty(0).Max());
            }

            if (vmax <= 0) return;
            foreach (var o in _world.Objects)
            {
                double V(string k) => store.Find("body/" + o.Id + "/" + k) is { } c && i < c.Count ? c[i] : 0;
                var v = new Vec3(V("vx"), V("vy"), V("vz"));
                if (v.Length < vmax * 0.02 || AnalysisRun.RecordedPose(store, o.Id, i) is not { } pose) continue;
                g.Children.Add(Arrow(pose.Position, pose.Position + v / vmax * 0.08, Color.FromRgb(0x10, 0xB9, 0x81), 0.0018));
            }

            legend.AppendLine($"Oklar: parça hızları (en uzun = {vmax:0.###} m/s)");
        }

        private void ForceOverlay(Model3DGroup g, int i, double time, StringBuilder legend)
        {
            if (_result == null || _result.Loads.Count == 0) return;
            int n = 0;
            foreach (var kv in _result.Loads)
            {
                var list = kv.Value;
                if (list.Count == 0 || AnalysisRun.RecordedPose(_result.Channels, kv.Key, i) is not { } pose) continue;
                int lo = 0, hi = list.Count - 1;
                while (lo < hi)
                {
                    int mid = (lo + hi + 1) >> 1;
                    if (list[mid].Time <= time) lo = mid;
                    else hi = mid - 1;
                }

                var ls = list[lo];
                var st = _result.Stress.FirstOrDefault(x => x.ObjectId == kv.Key);
                var centre = pose.Position + pose.Orientation.Rotate(st?.BodyOffset ?? Vec3.Zero);
                var qb = pose.Orientation * (st?.BodyTurn ?? Quat.Identity);
                foreach (var (p, f, kind) in ls.Loads)
                {
                    if (f.Length < _forceMax * 0.01) continue;
                    var wp = centre + qb.Rotate(p);
                    var wf = qb.Rotate(f);
                    var color = kind == LoadSample.KindContact ? Color.FromRgb(0xF5, 0x9E, 0x0B) : Color.FromRgb(0x06, 0xB6, 0xD4);
                    g.Children.Add(Arrow(wp, wp + wf / _forceMax * 0.06, color, 0.0012));
                    n++;
                }
            }

            if (n > 0) legend.AppendLine($"Oklar: temas (turuncu) ve eklem (camgöbeği) kuvvetleri, en uzun = {SiValue.Shown(_forceMax, "N")}");
        }

        private void AirOverlay(Model3DGroup g, double t, StringBuilder legend)
        {
            if (_result == null || _result.AeroFrames.Count == 0) return;
            var a = _result.AeroFrames.OrderBy(x => Math.Abs(x.Time - t)).First();
            if (a.Tracers != null)
            {
                Smoke(g, a, legend);
                return;
            }

            // Wind tunnel: 3D streamlines through the solved flow, coloured by local speed.
            if (a.Streamlines.Count > 0)
            {
                var lines = new MeshGeometry3D();
                double radius = Math.Max(0.0005, Math.Min(0.003, a.Dx * 0.04));
                foreach (var pl in a.Streamlines) StreamTube(lines, pl, radius, a.Speed * 1.3);
                var lm = new MaterialGroup();
                lm.Children.Add(new DiffuseMaterial(HeatBrush));
                lm.Children.Add(new EmissiveMaterial(HeatBrush) { Color = Color.FromRgb(150, 150, 150) });
                g.Children.Add(new GeometryModel3D(lines, lm) { BackMaterial = lm });
            }

            // The force arrow at the middle of the assembly's cells.
            double cx = 0, cy = 0, cz = 0;
            int cn = 0;
            int nx = a.Nx, ny = a.Ny, nz = a.Nz;
            if (a.Solid.Length == nx * ny * nz)
                for (int z = 0; z < nz; z++)
                for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++)
                    if (a.Solid[(z * ny + y) * nx + x])
                    {
                        cx += x;
                        cy += y;
                        cz += z;
                        cn++;
                    }

            if (cn > 0 && a.Force.Length > 0)
            {
                var centre = a.Origin + a.AxisX * ((cx / cn + 0.5) * a.Dx) + a.AxisY * ((cy / cn + 0.5) * a.Dx) + a.AxisZ * ((cz / cn + 0.5) * a.Dx);
                g.Children.Add(Arrow(centre, centre + a.Force.Normalized() * 0.08, Color.FromRgb(0xA8, 0x55, 0xF7), 0.0025));
            }

            legend.AppendLine($"Rüzgâr tüneli (t = {a.Time:0.00} s): {a.Speed:0.##} m/s hava, montaja kuvvet {SiValue.Shown(a.Force.Length, "N")}, Cd {a.MeanCd:0.00} (mor ok); akım çizgileri: mavi yavaşlayan, sarı serbest akış, kırmızı hızlanan hava. Dünyada bu hava yoktur.");
        }

        /// <summary>
        /// [air] The real air as smoke: every particle the air carries is a short streak along its velocity, as a camera
        /// would see it in a 1/25 s exposure, coloured by speed. Still air leaves no streak.
        /// </summary>
        private void Smoke(Model3DGroup g, RobotTwin.CoreSim.Analysis.CfdResult a, StringBuilder legend)
        {
            var tr = a.Tracers!;
            int n = tr.Length / 6;
            if (n == 0)
            {
                legend.AppendLine($"Hava (t = {a.Time:0.00} s): bu anda hava durgun.");
                return;
            }

            var mesh = new MeshGeometry3D();
            double vmax = Math.Max(1e-6, a.Speed);
            double r = Math.Max(0.0008, Math.Min(0.0025, a.Dx * 0.12));
            const double exposure = 0.04;
            var pos = new Point3DCollection(n * 6);
            var uv = new PointCollection(n * 6);
            var idx = new Int32Collection(n * 18);
            for (int i = 0; i < n; i++)
            {
                var p = new Vec3(tr[6 * i], tr[6 * i + 1], tr[6 * i + 2]);
                var v = new Vec3(tr[6 * i + 3], tr[6 * i + 4], tr[6 * i + 5]);
                double sp = v.Length;
                var dir = sp > 1e-9 ? v / sp : Vec3.UnitX;
                double len = Math.Max(3 * r, sp * exposure);
                var tail = p - dir * len;
                var side = dir.AnyPerpendicular().Normalized();
                var up = dir.Cross(side).Normalized();
                double u = Math.Min(0.999, sp / vmax);
                int b0 = pos.Count;
                for (int k = 0; k < 3; k++)
                {
                    double ang = k * 2 * Math.PI / 3;
                    var off = (side * Math.Cos(ang) + up * Math.Sin(ang)) * r;
                    var h = p + off;
                    var tl = tail + off * 0.3;   // the streak thins out behind
                    pos.Add(new Point3D(h.X, h.Y, h.Z));
                    pos.Add(new Point3D(tl.X, tl.Y, tl.Z));
                    uv.Add(new Point(u, 0.5));
                    uv.Add(new Point(u, 0.5));
                }

                for (int k = 0; k < 3; k++)
                {
                    int h0 = b0 + 2 * k, t0 = h0 + 1, h1 = b0 + 2 * ((k + 1) % 3), t1 = h1 + 1;
                    idx.Add(h0);
                    idx.Add(t0);
                    idx.Add(t1);
                    idx.Add(h0);
                    idx.Add(t1);
                    idx.Add(h1);
                }
            }

            mesh.Positions = pos;
            mesh.TextureCoordinates = uv;
            mesh.TriangleIndices = idx;
            var mat = new MaterialGroup();
            mat.Children.Add(new DiffuseMaterial(HeatBrush));
            mat.Children.Add(new EmissiveMaterial(HeatBrush) { Color = Color.FromRgb(170, 170, 170) });
            g.Children.Add(new GeometryModel3D(mesh, mat) { BackMaterial = mat });
            legend.AppendLine($"Hava (t = {a.Time:0.00} s): {n} parçacık · en hızlı {vmax:0.##} m/s · kuvvet {SiValue.Shown(a.Force.Length, "N")}");
        }

        /// <summary>A thin tube along a streamline (x, y, z, speed per point), texture u = speed / max for the heat colours.</summary>
        private static void StreamTube(MeshGeometry3D mesh, float[] pl, double radius, double vmax)
        {
            int n = pl.Length / 4;
            if (n < 2) return;
            const int seg = 5;
            int b0 = mesh.Positions.Count;
            Vec3 prevSide = Vec3.UnitY;
            for (int i = 0; i < n; i++)
            {
                var p = new Vec3(pl[4 * i], pl[4 * i + 1], pl[4 * i + 2]);
                var q = new Vec3(pl[4 * Math.Min(n - 1, i + 1)], pl[4 * Math.Min(n - 1, i + 1) + 1], pl[4 * Math.Min(n - 1, i + 1) + 2]);
                var o = new Vec3(pl[4 * Math.Max(0, i - 1)], pl[4 * Math.Max(0, i - 1) + 1], pl[4 * Math.Max(0, i - 1) + 2]);
                var t = q - o;
                if (t.LengthSquared < 1e-18) t = Vec3.UnitX;
                t = t.Normalized();
                var side = prevSide - t * prevSide.Dot(t);
                if (side.LengthSquared < 1e-12) side = Math.Abs(t.Z) < 0.9 ? t.Cross(Vec3.UnitZ) : t.Cross(Vec3.UnitX);
                side = side.Normalized();
                prevSide = side;
                var up = t.Cross(side);
                double u = Math.Max(0.002, Math.Min(0.998, pl[4 * i + 3] / vmax));
                for (int k = 0; k < seg; k++)
                {
                    double ang = 2 * Math.PI * k / seg;
                    var w = p + (side * Math.Cos(ang) + up * Math.Sin(ang)) * radius;
                    mesh.Positions.Add(new Point3D(w.X, w.Y, w.Z));
                    mesh.TextureCoordinates.Add(new Point(u, 0.5));
                }
            }

            for (int i = 0; i + 1 < n; i++)
            {
                for (int k = 0; k < seg; k++)
                {
                    int a = b0 + i * seg + k, b = b0 + i * seg + (k + 1) % seg, c = b0 + (i + 1) * seg + (k + 1) % seg, d = b0 + (i + 1) * seg + k;
                    Tri(mesh, a, b, c);
                    Tri(mesh, a, c, d);
                }
            }
        }

        private static Model3D Arrow(Vec3 from, Vec3 to, Color color, double radius)
        {
            var d = to - from;
            double len = d.Length;
            var mesh = new MeshGeometry3D();
            if (len < 1e-6) return new GeometryModel3D(mesh, new DiffuseMaterial(Brushes.Transparent));
            var axis = d / len;
            var side = Math.Abs(axis.Z) < 0.9 ? axis.Cross(Vec3.UnitZ).Normalized() : axis.Cross(Vec3.UnitX).Normalized();
            var up = axis.Cross(side);
            const int seg = 8;
            double shaft = len * 0.75;
            // shaft ring at from and at shaft end, tip cone
            for (int ring = 0; ring < 3; ring++)
            {
                double along = ring == 0 ? 0 : shaft;
                double r = ring == 2 ? radius * 2.6 : radius;
                for (int k = 0; k < seg; k++)
                {
                    double ang = 2 * Math.PI * k / seg;
                    var p = from + axis * along + (side * Math.Cos(ang) + up * Math.Sin(ang)) * r;
                    mesh.Positions.Add(new Point3D(p.X, p.Y, p.Z));
                }
            }

            mesh.Positions.Add(new Point3D(to.X, to.Y, to.Z));
            int tip = seg * 3;
            for (int k = 0; k < seg; k++)
            {
                int k1 = (k + 1) % seg;
                Tri(mesh, k, k1, seg + k1);
                Tri(mesh, k, seg + k1, seg + k);
                Tri(mesh, 2 * seg + k, 2 * seg + k1, tip);
            }

            var brush = new SolidColorBrush(color);
            var mat = new MaterialGroup();
            mat.Children.Add(new DiffuseMaterial(brush));
            mat.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromRgb((byte)(color.R / 2), (byte)(color.G / 2), (byte)(color.B / 2)))));
            return new GeometryModel3D(mesh, mat) { BackMaterial = mat };
        }

        private static ImageBrush MakeHeatBrush()
        {
            var px = new byte[256 * 4];
            for (int i = 0; i < 256; i++)
            {
                var c = LinePlot.Heat(i / 255.0);
                px[4 * i] = c.B;
                px[4 * i + 1] = c.G;
                px[4 * i + 2] = c.R;
                px[4 * i + 3] = 255;
            }

            var bmp = BitmapSource.Create(256, 1, 96, 96, PixelFormats.Bgra32, null, px, 256 * 4);
            bmp.Freeze();
            var brush = new ImageBrush(bmp) { ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 1, 1) };
            brush.Freeze();
            return brush;
        }

        /// <summary>
        /// [unified-timeline] Shows a live run's own recording (its timeline, serial lines, the boards' pins and interrupts,
        /// the poses for the replay), made as it ran: at once, before a render recomputes the run with full physics.
        /// </summary>
        public void ShowLive(AnalysisResult r)
        {
            Show(r);
            _status.Text = $"Canlı koşu kaydı: {r.SimulatedSeconds:0.###} s · {r.Channels.Count} kare · {r.Serial.Count} seri satırı · {r.Logic.Count} pin izi";
        }

        /// <summary>Shows a saved render of this world (its poses are matched to the world's objects by id).</summary>
        public void ShowSaved(AnalysisResult r)
        {
            // The settings column shows what the opened render was computed with, not this window's defaults.
            var s = r.Settings;
            _duration.Text = s.Duration.ToString("0.###", CultureInfo.CurrentCulture);
            Pick(r.StepCheck is { Chosen: true } ? AccuracyPreset.Auto : s.Accuracy);
            _aero.IsChecked = s.Aero;
            _tunnel.IsChecked = s.AeroTunnel;
            _aeroSpeed.Text = s.AeroSpeed.ToString("0.##", CultureInfo.CurrentCulture);
            _aeroDir.Text = s.AeroDirectionDeg.ToString("0.#", CultureInfo.CurrentCulture);
            _aeroElev.Text = s.AeroElevationDeg.ToString("0.#", CultureInfo.CurrentCulture);
            _thermal.IsChecked = s.Thermal;
            _meshCheck.IsChecked = s.StressMeshCheck;
            _modal.IsChecked = s.StressModal;
            _stepCheck.IsChecked = s.TimeStepCheck;
            _orderCheck.IsChecked = s.OrderCheck;
            _bands.IsChecked = s.UncertaintyRuns > 0;
            foreach (var cb in _parts.Children.OfType<CheckBox>()) cb.IsChecked = s.StressObjects.Contains((string)cb.Tag);
            Show(r);
            if (!string.Equals(r.WorldTitle, _world.Title, StringComparison.Ordinal))
                _status.Text = $"Uyarı: bu render \"{r.WorldTitle}\" dünyasına ait; nesneler kimliklerine göre eşleştirildi.";
        }

        /// <summary>[calisma] The world file this window renders (the study remembers it), or null when it was never saved.</summary>
        public string? WorldPath { get; set; }

        /// <summary>[calisma] The study file the shown result came from or was saved to: Save writes back to it.</summary>
        public string? StudyPath { get; private set; }

        /// <summary>[calisma] A saved study shown (from the project explorer): its result, its settings, its file.</summary>
        public void OpenStudy(AnalysisResult result, string path)
        {
            ShowSaved(result);
            StudyPath = path;
            Title = Shell.Lang.T("Çalışma") + " · " + Path.GetFileNameWithoutExtension(path);
        }

        private void Open()
        {
            var dlg = new OpenFileDialog { Filter = RobotWin.Studio.Shell.Lang.Filter("RobotWin analizi (*.rwanalysis)|*.rwanalysis") };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                OpenStudy(AnalysisResult.Load(dlg.FileName), dlg.FileName);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is System.Text.Json.JsonException)
            {
                _status.Text = "Açılamadı: " + Shell.Lang.Of(ex);
            }
        }

        /// <summary>
        /// [calisma] The study saved as a document of the project: back to its own file when it has one, else (first time)
        /// asked where, in the project's folder beside its world; it remembers its world so it opens with it and runs again.
        /// </summary>
        private void Save()
        {
            if (_result == null) return;
            if (WorldPath != null) _result.WorldPath = WorldPath;
            string? path = StudyPath;
            if (path == null)
            {
                var dlg = new SaveFileDialog { Filter = RobotWin.Studio.Shell.Lang.Filter("RobotWin analizi (*.rwanalysis)|*.rwanalysis"), FileName = _world.Title + AnalysisResult.Extension };
                string? folder = (Owner as MainWindow)?.ProjectFolder ?? (WorldPath != null ? Path.GetDirectoryName(WorldPath) : null);
                if (folder != null && Directory.Exists(folder)) dlg.InitialDirectory = folder;
                if (dlg.ShowDialog(this) != true) return;
                path = dlg.FileName;
            }

            _result.Save(path);
            StudyPath = path;
            Title = Shell.Lang.T("Çalışma") + " · " + Path.GetFileNameWithoutExtension(path);
            _status.Text = Shell.Lang.T("Kaydedildi: ") + path;
        }

        /// <summary>Saves the shown result to a file (snapshot runs: --render-save).</summary>
        public void SaveResult(string path) => _result?.Save(path);

        /// <summary>[api-rapor] The render as one HTML page: the charts, the reports' tables and the events, opened when written.</summary>
        private void ExportReport()
        {
            if (_result == null) return;
            var dlg = new SaveFileDialog { Filter = RobotWin.Studio.Shell.Lang.Filter("HTML raporu (*.html)|*.html"), FileName = _world.Title + "-" + RobotWin.Studio.Shell.Lang.T("rapor") + ".html", DefaultExt = ".html" };
            if (dlg.ShowDialog(this) != true) return;
            WriteReport(dlg.FileName);
            _status.Text = RobotWin.Studio.Shell.Lang.T("Rapor yazıldı: ") + dlg.FileName;
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dlg.FileName) { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                // no browser for .html: the file is written all the same
            }
        }

        /// <summary>Writes the HTML report in the app's language (Turkish, or English for every other language).</summary>
        public void WriteReport(string path)
        {
            if (_result == null) return;
            File.WriteAllText(path, RobotTwin.CoreSim.Analysis.Reports.AnalysisReport.Html(_result, RobotWin.Studio.Shell.Lang.Current != "tr", Friendly), new UTF8Encoding(false));
        }

        private void ExportCsv()
        {
            if (_result == null) return;
            var dlg = new SaveFileDialog { Filter = RobotWin.Studio.Shell.Lang.Filter("CSV (*.csv)|*.csv"), FileName = _world.Title + "-render.csv" };
            if (dlg.ShowDialog(this) != true) return;
            var ch = _result.Channels;
            using var w = new StreamWriter(dlg.FileName, false, new UTF8Encoding(true));
            w.WriteLine("t [s]," + string.Join(",", ch.Channels.Select(c => $"\"{_words.Group(c.Group)} {_words.Label(c.Label)} [{Shell.Lang.T(c.Unit)}]\"")));
            for (int i = 0; i < ch.Count; i++)
                w.WriteLine(ch.Time(i).ToString("R", CultureInfo.InvariantCulture) + "," + string.Join(",", ch.Channels.Select(c => i < c.Count ? c[i].ToString("G9", CultureInfo.InvariantCulture) : string.Empty)));
            _status.Text = Shell.Lang.T("CSV yazıldı: ") + dlg.FileName;
        }

        /// <summary>Recorded poses at the current replay frame.</summary>
        private sealed class Playback : IScenePlayback
        {
            public RobotTwin.CoreSim.Analysis.Recording.ChannelStore? Store { get; set; }

            public int Index { get; set; }

            /// <summary>[r-simulasyon] The dense record, and its sample at the shown moment when the moment is in one of its windows (else -1).</summary>
            public RobotTwin.CoreSim.Analysis.Recording.ChannelStore? Dense { get; set; }

            public int DenseIndex { get; set; } = -1;

            /// <summary>[video-olay] How far from this sample to the next a film's picture is (0 … 1): what moves is drawn on its way.</summary>
            public double Part { get; set; }

            public (Vec3 Position, Quat Orientation)? PoseOf(string objectId)
            {
                if (Part > 0 && Store != null && Index + 1 < Store.Count && AnalysisRun.RecordedPose(Store, objectId, Index) is { } a && AnalysisRun.RecordedPose(Store, objectId, Index + 1) is { } b)
                {
                    var (p, q) = (a.Orientation, b.Orientation);
                    double s = p.W * q.W + p.X * q.X + p.Y * q.Y + p.Z * q.Z < 0 ? -1 : 1;
                    return (a.Position + (b.Position - a.Position) * Part,
                        new Quat(p.W + (s * q.W - p.W) * Part, p.X + (s * q.X - p.X) * Part, p.Y + (s * q.Y - p.Y) * Part, p.Z + (s * q.Z - p.Z) * Part).Normalized());
                }

                return SamplePose(objectId);
            }

            private (Vec3 Position, Quat Orientation)? SamplePose(string objectId) =>
                Dense != null && DenseIndex >= 0 && AnalysisRun.RecordedPose(Dense, objectId, DenseIndex) is { } d ? (d.Position, d.Orientation)
                : Store != null && AnalysisRun.RecordedPose(Store, objectId, Index) is { } p ? (p.Position, p.Orientation) : null;

            public double PortAngle(string objectId) =>
                Store != null && AnalysisRun.RecordedPose(Store, objectId, Index) is { } p ? p.Port : 0;

            public System.Collections.Generic.List<(Vec3 Position, Quat Orientation, double Length)>? FlexPiecesLocal(string objectId) =>
                Store != null ? AnalysisRun.RecordedFlexPieces(Store, objectId, Index) : null;   // [flex]

            /// <summary>[canli-kirilma] The shown result's parts that broke.</summary>
            public BreakTrack? Breaks { get; set; }

            public System.Collections.Generic.List<(MeshModel Mesh, Vec3 Position, Quat Orientation)>? BrokenAt(string objectId) =>
                Breaks?.At(objectId, Shown);

            /// <summary>The moment drawn, between two samples in a slow picture.</summary>
            private double Shown => Time + (Part > 0 && Store != null && Index + 1 < Store.Count ? Part * (Store.Time(Index + 1) - Store.Time(Index)) : 1e-9);

            public System.Collections.Generic.List<(System.Collections.Generic.IReadOnlyList<(Vec3 From, Vec3 To, Vec3 Out)> Lines, double Depth, Vec3 Position, Quat Orientation)>? CracksAt(string objectId) =>
                PoseOf(objectId) is { } pose ? Breaks?.CracksAt(objectId, Shown, pose) : null;   // [catlak-kayit]

            public System.Collections.Generic.IReadOnlyList<string> CrackedIds => Breaks?.CrackStages.Select(s => s.ObjectId).Distinct().ToList() ?? (System.Collections.Generic.IReadOnlyList<string>)System.Array.Empty<string>();

            public System.Collections.Generic.IReadOnlyList<string> BrokenIds => Breaks?.Stages.Select(s => s.ObjectId).Distinct().ToList() ?? (System.Collections.Generic.IReadOnlyList<string>)System.Array.Empty<string>();

            public System.Collections.Generic.List<(Vec3 Position, Quat Orientation)>? RegionPiecesLocal(string objectId) =>
                Store != null ? AnalysisRun.RecordedRegionPieces(Store, objectId, Index) : null;   // [mesh-bolge]

            public (float[] Positions, int Nx, int Ny)? ClothAt(string objectId) =>
                Store != null ? AnalysisRun.RecordedCloth(Store, objectId, Index) : null;   // [kumas-zar]

            public double Value(string channel) =>
                Store?.Find(channel) is { } c && Index >= 0 && Index < c.Count ? c[Index] : double.NaN;

            public double Time => Store != null && Index >= 0 && Index < Store.Count ? Store.Time(Index) : 0;

            private RobotTwin.CoreSim.Analysis.Recording.ChannelStore? _spawnFrom;
            private System.Collections.Generic.List<string> _spawns = new System.Collections.Generic.List<string>();

            /// <summary>[analysis] The recorded spawned parts (found once per result).</summary>
            public System.Collections.Generic.IReadOnlyList<string> SpawnIds
            {
                get
                {
                    if (Store == null) return System.Array.Empty<string>();
                    if (!ReferenceEquals(_spawnFrom, Store))
                    {
                        _spawnFrom = Store;
                        _spawns = Store.Channels.Where(c => c.Name.StartsWith("spawn/", System.StringComparison.Ordinal) && c.Name.EndsWith("/px", System.StringComparison.Ordinal))
                            .Select(c => c.Name.Substring(6, c.Name.Length - 9)).ToList();
                    }

                    return _spawns;
                }
            }

            /// <summary>[liquid] Recorded liquids of the shown result.</summary>
            public System.Collections.Generic.List<RobotTwin.CoreSim.Analysis.LiquidTrack>? Liquids { get; set; }

            /// <summary>[vapour] Recorded puffs of vapour of the shown result.</summary>
            public RobotTwin.CoreSim.Analysis.VapourTrack? Vapour { get; set; }

            public RobotTwin.CoreSim.Analysis.VapourTrack? VapourTrack => Vapour;

            public System.Collections.Generic.IReadOnlyList<RobotTwin.CoreSim.Analysis.VapourTrack.Puff>? VapourNow
            {
                get
                {
                    if (Vapour == null) return null;
                    int f = Vapour.FrameAt(Time + 1e-9);
                    return f < 0 ? null : Vapour.Frames[f];
                }
            }

            public System.Collections.Generic.IReadOnlyList<RobotTwin.CoreSim.Analysis.VapourTrack.Drop>? DropsNow => Vapour?.DropsAt(Vapour.FrameAt(Time + 1e-9));

            public System.Collections.Generic.IReadOnlyList<string> MadeLiquidIds => Liquids?.Where(l => l.ObjectId.StartsWith("condensate-", System.StringComparison.Ordinal)).Select(l => l.ObjectId).ToList() ?? new System.Collections.Generic.List<string>();

            /// <summary>[render] Recorded cable ropes of the shown result.</summary>
            public System.Collections.Generic.List<RobotTwin.CoreSim.Analysis.CableTrack>? Cables { get; set; }

            public (System.Collections.Generic.IReadOnlyList<Vec3> Points, bool PlugA, bool PlugB)? CableAt(string cableId)
            {
                if (Cables == null) return null;
                foreach (var c in Cables)
                    if (string.Equals(c.CableId, cableId, System.StringComparison.OrdinalIgnoreCase))
                        return c.At(Time + 1e-9) is { } r ? (r.Points, r.PlugA, r.PlugB) : null;
                return null;
            }

            public (float[] Positions, double Spacing, string Kind, float[]? Velocities)? LiquidAt(string objectId)
            {
                if (Liquids == null) return null;
                foreach (var l in Liquids)
                {
                    if (!string.Equals(l.ObjectId, objectId, System.StringComparison.OrdinalIgnoreCase)) continue;
                    int f = l.FrameAt(Time + 1e-9);
                    if (f < 0) return null;
                    var pos = l.Positions(f);
                    float[]? vel = null;
                    if (f > 0)
                    {
                        // Particles keep their numbers between frames: the move since the last frame is each one's velocity.
                        var prev = l.Positions(f - 1);
                        double dt = l.Times[f] - l.Times[f - 1];
                        if (prev.Length == pos.Length && dt > 0)
                        {
                            vel = new float[pos.Length];
                            for (int i = 0; i < pos.Length; i++) vel[i] = (float)((pos[i] - prev[i]) / dt);
                        }
                    }

                    return (pos, l.Spacing, l.Kind, vel);
                }

                return null;
            }
        }
    }
}
