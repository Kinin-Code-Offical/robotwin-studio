using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Examples;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Simulation;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// "Dünya" page: an open sandbox. Place any number of designed boards, catalogue
    /// parts, mechanical bodies and imported models; wire pins with cables, join bodies
    /// with joints and run everything together.
    /// </summary>
    public partial class WorldPage : UserControl
    {

        private readonly MainWindow _main;
        private readonly WorldSession _session = new WorldSession(PartLibrary.Default);

        /// <summary>State and time of the world simulation (for the navigation rail).</summary>
        public (Simulation.SimState State, double Time) SimulationState => (_session.State, _session.Time);

        /// <summary>[perf] Where the last press of Run went (circuit, operating point, firmware, physics, cables, sensors).</summary>
        public string StartProfile => _session.LastStartProfile;

        private System.Collections.Generic.Dictionary<string, double>? _solverMark;
        private double _solverMarkSim;

        /// <summary>[perf] From now on <see cref="SolverProfile"/> counts only what comes after (--bench's warm-up left out).</summary>
        public void MarkSolvers()
        {
            var costs = new System.Collections.Generic.List<(string Name, double Seconds)>();
            ((Shell.ISolverCosts)_session).Costs(costs);
            _solverMark = new System.Collections.Generic.Dictionary<string, double>();
            foreach (var (name, seconds) in costs) _solverMark[name] = _solverMark.TryGetValue(name, out double s0) ? s0 + seconds : seconds;
            _solverMarkSim = ((Shell.ISolverCosts)_session).SimulatedSeconds;
        }

        /// <summary>[bigscene] The world's solvers since the run began (or the last <see cref="MarkSolvers"/>): milliseconds per simulated second and share (for --bench).</summary>
        public string SolverProfile()
        {
            var costs = new System.Collections.Generic.List<(string Name, double Seconds)>();
            ((Shell.ISolverCosts)_session).Costs(costs);
            double sim = ((Shell.ISolverCosts)_session).SimulatedSeconds;
            if (_solverMark != null)
            {
                for (int i = 0; i < costs.Count; i++)
                    if (_solverMark.TryGetValue(costs[i].Name, out double before))
                        costs[i] = (costs[i].Name, Math.Max(0, costs[i].Seconds - before));
                sim -= _solverMarkSim;
            }

            double total = costs.Sum(c => c.Seconds);
            if (sim <= 0 || total <= 0) return "—";
            string parts = _session.Simulator is { } circuit ? $" · devre {circuit.PartCount} parçada" + (circuit.Rejoins > 0 ? $", {circuit.Rejoins} birleşme" : string.Empty) : string.Empty;   // [split]
            return string.Join(" · ", costs.Where(c => c.Seconds > 0).OrderByDescending(c => c.Seconds)
                .Select(c => string.Format(CultureInfo.InvariantCulture, "{0} {1:0} ms/s ({2:0}%)", c.Name, c.Seconds * 1000 / sim, 100 * c.Seconds / total))) + parts;
        }

        /// <summary>[perf] Simulated time of the run (for --bench).</summary>
        public double SimTime
        {
            get
            {
                using (Simulation.SimThread.Hold()) return _session.Time;
            }
        }
        private WorldDocument? _shown;
        private long _serialShown;
        private DateTime _lastPanels = DateTime.MinValue;

        public WorldPage(MainWindow main)
        {
            _main = main;
            InitializeComponent();
            Scene.Session = _session;
            _session.CablePins = Scene.CablePinsOf;   // [phys] cables become ropes in the running world
            _session.CableSeed = Scene.CableSeedOf;   // [phys]
            Scene.MassOf = o => W.ActiveWorld is { } w ? EstimateMass(w, o) / 1000.0 : 0.01;
            ApplyGridSettings();   // [grid] steps, snapping and the floor grid (Pages/WorldPage.GridSnap.cs)
            ApplyOverlaySettings();   // [overlays] Pages/WorldPage.Overlays.cs
            InitOverlayPanels();
            Scene.CableSelectionChanged += _ =>
            {
                BuildInspector();
                if (DockShowing("cables", DockCables)) BuildCableTable();
            };
            Scene.MiniBarAction += OnMiniBar;   // [men-mini] the toolbar beside the selection
            Scene.SelectionChanged += _ =>
            {
                BuildInspector();
                if (TabScene.IsChecked == true) BuildPalette();
                // [crossprobe] a circuit part picked in the Montaj is picked in its circuit and on its PCB too
                if (!_crossSelecting && Scene.World?.Find(Scene.Selected ?? string.Empty) is { } o && (o.PartUid != null || o.ProjectRef != null))
                    CrossProbe.SelectPart(this, o.PartUid, RefDesOf(o));
            };
            CrossProbe.PartSelected += (sender, _) =>
            {
                if (ReferenceEquals(sender, this)) return;
                if (!IsVisible) _revealCross = true;   // shown later: brought into view then
                FollowCrossSelection();
            };
            IsVisibleChanged += (_, _) =>
            {
                if (IsVisible) Dispatcher.BeginInvoke(new Action(FollowCrossSelection), System.Windows.Threading.DispatcherPriority.Background);
            };
            Scene.BeginEdit += () => W.BeginWorldChange();
            Scene.EmptyRightClick += ShowAddSearch;   // [men-bos] a right-click on empty room: the Add menu
            Scene.TapeDrawn += OnTapeDrawn;
            Scene.LiquidFillRequested += OnLiquidFill;   // [fir-sivi] Pages/WorldPage.PaintBrushes.cs
            Scene.LiquidPourRequested += OnLiquidPour;
            Scene.HeatPainted += OnHeatPainted;   // [fir-isi]   // [fir-serit] a tape drawn with the track brush (Pages/WorldPage.Sense.cs)
            Scene.BrushChanged += () =>
            {
                if (TabEnv.IsChecked == true) BuildPalette();   // [fir-ortak] the strength or the width set from the wheel, shown
            };
            Scene.EditCommitted += msg => Commit(msg, rebuild: ResolveMates());   // [mate] a dragged part takes its mated parts along
            Scene.CableRequested += AddCable;
            Scene.JointTargetPicked += OnJointTarget;
            Scene.MateFacePicked += OnMateFace;   // [mate] Pages/WorldPage.Mates.cs
            Simulation.EventLogView.Bind(LogList, _session.Log, id => Scene.Select(id));   // [u8] coloured, filtered, grouped; a failure's row selects its object
            _session.Updated += (_, _) => OnSimUpdated();
            Shell.Themes.Changed += () => ShowMode(World);   // [theme] the badge's ink follows the theme
            _session.StateChanged += (_, _) => Dispatcher.BeginInvoke(new Action(UpdateRunButton));
            // [nvs] the boards' flash went into the world when it stopped: the document has changed, as the device has
            _session.FlashKept += () => Dispatcher.BeginInvoke(new Action(() => Shell.Workspace.Current.MarkProjectChanged()));
            _session.Failure += (obj, msg) => Dispatcher.BeginInvoke(new Action(() =>
            {
                Scene.Burst(obj);
                W.Status = $"Arıza: {_session.FaultOf(obj)?.Name ?? W.ActiveWorld?.Find(obj)?.Name ?? obj} — {msg}";
            }));
            _session.FaultsChanged += () =>
            {
                // [u8] the marks and the Problems list follow the run's faults
                if (TabScene.IsChecked == true) BuildPalette();
                Shell.ProblemsHub.Notify();
            };
            W.ActiveDocumentChanged += (_, _) =>
            {
                if (IsVisible) OnShown();
            };
            W.WorldChanged += (_, _) =>
            {
                if (W.ActiveWorld != null && W.ActiveWorld == _shown && !_terrainQuiet && !_hmiQuiet) Refresh(); // [terrain] strokes do not rebuild the scene; [hmi] nor do panel edits
                if (!_hmiQuiet) _hmiDesigner?.Rebind(W.ActiveWorld);   // [hmi-designer] an undo hands it the world as it is now
                if (_dockHmi != null && DockShowing("hmi", _dockHmi)) BuildHmiPanel();   // [hmi] the panel as it is now
            };
            AppSettings.Changed += (_, _) => ApplyGridSettings();
            PreviewKeyDown += OnKeys;
            PreviewKeyUp += (_, e) =>
            {
                // [men-pasta] the view pie does its lit item when Z is let go
                if (e.Key == Key.Z && _pie?.IsOpen == true)
                {
                    _pie.Close(true);
                    e.Handled = true;
                }
            };
            BuildPalette();
            UpdateRunButton();
            InitRadio();   // [radio] Pages/WorldPage.Radio.cs
            InitReady();   // [objs] Pages/WorldPage.Ready.cs
            InitSense();   // [sense] Pages/WorldPage.Sense.cs
            InitSdk();   // [sdk] Pages/WorldPage.Sdk.cs
            InitTerrain(); // [terrain] Pages/WorldPage.Terrain.cs
            InitLayout();  // [dock] Pages/WorldPage.Layout.cs (after the sensors tab exists)
            InitGizmo();   // [gizmo] Pages/WorldPage.Gizmo.cs
        }

        private static Workspace W => Workspace.Current;
        private static PartLibrary Lib => PartLibrary.Default;
        private WorldDocument? World => W.ActiveWorld;

        /// <summary>[tokens] A value near its limit (the theme's warning colour; a failed one is <see cref="DangerBrush"/>).</summary>
        private Brush WarningBrush => (Brush)FindResource("B.Warning");

        /// <summary>[tokens] The inspector's heading size (the theme's subtitle step).</summary>
        private double TitleSize => (double)FindResource("T.Subtitle");

        /// <summary>[crossprobe] Selecting what another page selected (it is not announced back).</summary>
        private bool _crossSelecting;

        /// <summary>[crossprobe] A part was picked on another page while this one was out of sight.</summary>
        private bool _revealCross;

        /// <summary>[crossprobe] The designator a Montaj object stands for ("project id/RefDes" → RefDes).</summary>
        private static string? RefDesOf(WorldObject o) =>
            string.IsNullOrEmpty(o.ProjectRef) ? null : o.ProjectRef!.Substring(o.ProjectRef.LastIndexOf('/') + 1);

        /// <summary>
        /// [crossprobe] The part picked in the circuit or on the PCB, picked in the Montaj too when it is there as an object
        /// of its own (by its identity; a part soldered on a board is in the board). The view stays where it is.
        /// </summary>
        /// <summary>
        /// [l8-l9] The boards in the world whose design has the part picked across the pages, with its designator there:
        /// matched by the part's identity only, so an unrelated board's R1 is never taken for the project's.
        /// </summary>
        private List<(string ObjectId, string RefDes)> BoardCopiesOf(WorldDocument world)
        {
            var found = new List<(string, string)>();
            string? uid = CrossProbe.SelectedUid;
            if (string.IsNullOrEmpty(uid)) return found;
            foreach (var board in world.Objects.Where(x => x.Kind == WorldObjectKind.Board))
            {
                var part = world.FindDesign(board.DesignId)?.Package.Schematic.Parts.FirstOrDefault(p => p.Uid == uid);
                if (part != null) found.Add((board.Id, part.RefDes));
            }

            return found;
        }

        private void FollowCrossSelection()
        {
            if (Scene.World is not { } world || (CrossProbe.SelectedUid == null && CrossProbe.SelectedRefDes == null)) return;
            var o = world.Objects.FirstOrDefault(x => (x.PartUid != null || x.ProjectRef != null) && CrossProbe.IsSelected(x.PartUid, RefDesOf(x)));
            var onBoards = BoardCopiesOf(world);   // [l8-l9] the part on the boards that carry it (a test world's copies)
            Scene.HighlightBoardParts(onBoards);
            if (o == null && onBoards.Count > 0) o = world.Find(onBoards[0].ObjectId);
            if (o == null) return;
            if (!string.Equals(Scene.Selected, o.Id, StringComparison.OrdinalIgnoreCase))
            {
                _crossSelecting = true;
                try
                {
                    Scene.Select(o.Id);
                }
                finally
                {
                    _crossSelecting = false;
                }
            }

            // [crossprobe] back on this page after the part was picked elsewhere: into view if it is off the screen
            if (IsVisible && _revealCross)
            {
                _revealCross = false;
                Scene.RevealSelected();
            }
        }

        // ================================================================ document

        public void OnShown()
        {
            var world = World;
            NoWorld.Visibility = world == null ? Visibility.Visible : Visibility.Collapsed;
            ShowMode(world);
            if (world == _shown) return;
            StopSimulation();
            _shown = world;
            Scene.Load(world);
            BuildPalette();
            CheckRobotLinks(world);   // [l1-l2] robots whose projects changed since (Pages/WorldPage.Robots.cs)
            BuildInspector();
            if (DockShowing("cables", DockCables)) BuildCableTable();   // [dock] the cable table may be open on a side or in a window
            UpdateRunButton();
            RefreshCollisionView();   // [hull]
        }

        /// <summary>[k16] Where the last refresh after a change went (ms): the scene, the collision view, the palette, the inspector.</summary>
        internal string LastRefreshProfile { get; private set; } = string.Empty;

        /// <summary>After any change of the world document.</summary>
        private void Refresh()
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            double Lap()
            {
                double ms = clock.Elapsed.TotalMilliseconds;
                clock.Restart();
                return ms;
            }

            Scene.Rebuild();
            double scene = Lap();
            RefreshCollisionView();   // [hull] the parts moved or changed: rebuild their bodies
            double collision = Lap();
            bool treeAsShown = TabScene.IsChecked == true && _sceneTreeShown != 0 && _sceneTreeShown == SceneTreeSignature();   // [k16] its rows would show the same
            if (!treeAsShown && (TabScene.IsChecked == true || TabBoards.IsChecked == true || TabEnv.IsChecked == true || TabSdk.IsChecked == true)) BuildPalette();   // [sdk]
            double palette = Lap();
            BuildInspector();
            LastRefreshProfile = string.Format(System.Globalization.CultureInfo.InvariantCulture, "sahne {0:F0} · çarpışma {1:F0} · palet {2:F0} · denetçi {3:F0} ms", scene, collision, palette, Lap());
        }

        private Shell.PieMenu? _pie;
        private bool _pieHooked;

        /// <summary>
        /// [men-pasta] The World's pie, held on Z: the views (top, front, right), framing all or the selection, and the move,
        /// turn and scale handles.
        /// </summary>
        private void OpenViewPie(Point? force = null)
        {
            // the views on the four directions (top up, right to the right, front down, framing all to the left), the handles
            // and framing the selection on the diagonals
            _pie ??= new Shell.PieMenu(Scene)
                .Add("Üstten", () => Scene.TopView())
                .Add("Seçiliyi sığdır", () =>
                {
                    if (Scene.Selected != null) Scene.FrameSelected();
                    else Scene.FrameAll();
                })
                .Add("Sağdan", () => Scene.ViewFrom(Math.PI, 0.05))
                .Add("Döndür", () => PickGizmo(RobotWin.Studio.World.GizmoMode.Rotate))
                .Add("Önden", () => Scene.ViewFrom(Math.PI / 2, 0.05))
                .Add("Ölçekle", () => PickGizmo(RobotWin.Studio.World.GizmoMode.Scale))
                .Add("Hepsini sığdır", () => Scene.FrameAll())
                .Add("Taşı", () => PickGizmo(RobotWin.Studio.World.GizmoMode.Move));
            if (force is null && !Scene.IsMouseOver) return;   // round the pointer, over the view
            if (!_pieHooked)
            {
                _pie.Closed += () => Scene.SelectionChromeHidden = false;
                _pieHooked = true;
            }

            Scene.SelectionChromeHidden = true;   // the selection's label and toolbar would sit under its items
            _pie.Open(force ?? Mouse.GetPosition(Scene));
        }

        /// <summary>[l8-l9] --fault board-cross: the default world's LED board, its first LED picked as on the circuit page.</summary>
        public void SnapshotBoardCross() =>
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (World is not { } world) return;
                foreach (var board in world.Objects.Where(x => x.Kind == WorldObjectKind.Board))
                {
                    var led = world.FindDesign(board.DesignId)?.Package.Schematic.Parts.FirstOrDefault(p => p.RefDes.StartsWith("D", StringComparison.Ordinal) && p.Uid.Length > 0);
                    if (led == null) continue;
                    CrossProbe.SelectPart(null, led.Uid, led.RefDes);
                    FollowCrossSelection();
                    Scene.FrameSelected();
                    W.Status = $"[l8-l9] {led.RefDes}: {Scene.LitBoardParts.Count} kartta yanıyor";
                    return;
                }
            }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);

        /// <summary>[men-pasta] --fault pie: the view pie open in the middle of the view, the pointer toward "Sağdan".</summary>
        public void SnapshotPie() =>
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _pie = null;
                _pieHooked = false;
                OpenViewPie(force: new Point(Scene.ActualWidth / 2, Scene.ActualHeight / 2));
                _pie?.LightToward(new Vector(60, 0));
            }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);

        /// <summary>[men-mini] The selection's mini toolbar: each button as its key does.</summary>
        private void OnMiniBar(string action)
        {
            var o = World?.Find(Scene.Selected);
            if (o == null) return;
            switch (action)
            {
                case "frame":
                    Scene.FrameSelected();
                    break;
                case "duplicate":
                    Duplicate();
                    break;
                case "fix":
                    var all = Scene.SelectedAll.Select(id => World!.Find(id)).Where(x => x != null).Select(x => x!).ToList();
                    bool fix = !o.IsStatic;
                    Edit(fix ? $"{all.Count} nesne sabitlendi" : $"{all.Count} nesne serbest bırakıldı", () =>
                    {
                        foreach (var x in all) x.IsStatic = fix;
                    });
                    break;
                case "active":
                    ToggleActive(o);
                    break;
                case "joint":
                    SetTool(WorldTool.Joint);
                    break;
                case "delete":
                    Delete();
                    break;
            }
        }

        /// <summary>[k16] The refresh an edit makes, timed (the bench's "düzenleme" line).</summary>
        internal (double Ms, string Profile) RefreshForBench()
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Refresh();
            return (clock.Elapsed.TotalMilliseconds, LastRefreshProfile + " | " + Scene.LastLoadProfile);
        }

        private void Commit(string status, bool rebuild = true)
        {
            W.CommitWorldChange(status);   // raises WorldChanged → Refresh()
            if (!rebuild) BuildInspector();
        }

        private void Edit(string status, Action change)
        {
            if (World == null) return;
            W.BeginWorldChange();
            change();
            Commit(status);
        }

        public void StopSimulation()
        {
            _liveRecording?.Cancel();   // [unified-timeline] a recording stopped before it ended is dropped
            _liveRecording = null;
            _session.Stop();
            Scene.ClearEffects();
            UpdateRunButton();
            RefreshCollisionView();   // [hull] back to the bodies a run would build
        }

        private void OnNewWorld(object sender, RoutedEventArgs e) => _main.NewWorld();

        private void OnOpenWorld(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog { Filter = RobotWin.Studio.Shell.Lang.Filter("RobotWin dünyası (*.rwworld)|*.rwworld"), Title = RobotWin.Studio.Shell.Lang.T("Dünya aç") };
            if (dlg.ShowDialog(Window.GetWindow(this)) == true) _main.OpenFile(dlg.FileName);
        }

        /// <summary>Puts the current circuit project into a new world as its first board.</summary>
        private void OnWorldFromDesign(object sender, RoutedEventArgs e)
        {
            W.FlushActiveDesign();
            var pkg = W.Project;
            var world = new WorldDocument { Title = (string.IsNullOrWhiteSpace(pkg.Schematic.Title) ? "Devre" : pkg.Schematic.Title) + " dünyası" };
            world.AddBoard(world.AddDesign(pkg, W.FilePath), new WorldPose());
            _main.NewWorld(world);
        }

        // ================================================================ palette

        private void OnPaletteTab(object sender, RoutedEventArgs e)
        {
            if (SearchBox.Text.Length > 0) SearchBox.Text = string.Empty;   // [tree-search] each tab starts unfiltered (this rebuilds)
            else BuildPalette();
        }

        private void OnSearch(object sender, TextChangedEventArgs e) => BuildPalette();

        private void BuildPalette()
        {
            _sceneTreeShown = 0;   // [k16] set again by the scene tree when it is the one shown
            Palette.Children.Clear();
            Palette.ContextMenu = null;   // [hierarchy] the scene tab sets its own
            SearchRow.Visibility = TabParts.IsChecked == true || TabScene.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;   // [tree-search] the scene tab searches too
            string hint = TabScene.IsChecked == true ? "Sahnede ara (t: etiket, l: katman)" : "Parça ara (servo, motor, pil, sensör…)";
            SearchBox.Tag = Shell.Lang.T(hint);
            // [ui-review] the hint fits the box; what a search reads is in the tooltip
            SearchBox.ToolTip = Shell.Lang.T(TabScene.IsChecked == true ? "Ada ya da türe göre arar; t: ile etikete, l: ile katmana göre süzer (t:robot, l:engeller)" : "Parçanın adına, numarasına ve açıklamasına göre arar");
            if (TerrainPalette()) return; // [terrain] Arazi tab
            if (TabScene.IsChecked == true) BuildScenePalette();
            else if (TabBoards.IsChecked == true) BuildBoardsPalette();
            else if (TabParts.IsChecked == true) BuildPartsPalette();
            else if (TabMech.IsChecked == true) BuildMechPalette();
            else if (TabSdk.IsChecked == true) BuildSdkPalette();   // [sdk]
            else BuildEnvironmentPalette();
        }

        private TextBlock Caption(string text, double top = 12) => new TextBlock { Text = text, Style = (Style)FindResource("Text.Overline"), Margin = top == 12 ? (Thickness)FindResource("Gap.Section") : new Thickness(0, top, 0, 6) };   // [d14-1]

        private TextBlock Note(string text) => new TextBlock { Text = text, Style = (Style)FindResource("Text.Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6) };

        /// <summary>
        /// [u18] A paragraph that explains rather than shows: read once, put away with its × for good (Settings → Bring back
        /// the explanations returns them). The palette's standing explanations are these; data and warnings stay notes.
        /// </summary>
        private FrameworkElement Tip(string text) => Shell.Tips.Wrap("world", text, Note(text));

        private Button Action(string text, Action click, string? tip = null, bool primary = false)
        {
            var b = new Button { Content = text, Margin = new Thickness(0, 0, 0, 6), HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 5, 10, 5), ToolTip = tip };
            if (primary) b.Style = (Style)FindResource("Btn.Primary");
            b.Click += (_, _) => click();
            return b;
        }

        private FrameworkElement Row(string title, string? subtitle, Action click, string? tip = null)
        {
            var border = new Border { Padding = new Thickness(8, 6, 8, 6), CornerRadius = new CornerRadius(6), Cursor = Cursors.Hand, Background = Brushes.Transparent, ToolTip = tip };
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis });
            if (!string.IsNullOrEmpty(subtitle)) sp.Children.Add(new TextBlock { Text = subtitle, Style = (Style)FindResource("Text.Caption"), TextTrimming = TextTrimming.CharacterEllipsis });
            border.Child = sp;
            border.MouseEnter += (_, _) => border.Background = (Brush)FindResource("B.Hover");
            border.MouseLeave += (_, _) => border.Background = Brushes.Transparent;
            border.MouseLeftButtonUp += (_, _) => click();
            return border;
        }

        private void BuildBoardsPalette()
        {
            var world = World;
            Palette.Children.Add(Tip("Kendi tasarladığınız kartlar (devre + PCB + kod) bu dünyaya ayrı nesneler olarak girer. Aynı kartı istediğiniz kadar yerleştirebilirsiniz."));
            if (world != null && world.Designs.Count > 0 && !world.IsAssembly)   // [assembly] a Montaj's boards are its projects
            {
                Palette.Children.Add(Caption("Bu dünyadaki kartlar"));
                foreach (var d in world.Designs)
                {
                    int count = world.Objects.Count(o => o.DesignId == d.Id);
                    var sch = d.Package.Schematic;
                    var design = d;
                    Palette.Children.Add(Row(d.Name, $"{sch.Parts.Count} parça · {count} adet yerleşik · tıklayın: bir tane daha koy", () => PlaceDesign(design),
                        "Sağdaki panelden 'Kartı düzenle' ile devresini, PCB'sini ve kodunu açabilirsiniz."));
                }
            }

            Palette.Children.Add(Caption("Kart ekle"));
            bool montaj = world?.IsAssembly == true;
            if (montaj && W.ActiveDocument is { IsMontaj: true } montajTab)
            {
                // [assembly] In a Montaj a project comes in as itself (with or without its PCB) and follows its project.
                Palette.Children.Add(Action("Montaja proje ekle… (PCB'li ya da PCB'siz)", () => _main.AddProjectsToMontaj(montajTab),
                    "Açık bir projeyi ya da bir proje dosyasını bu montaja ekler; montaj o projeyi izler"));
            }

            var open = W.Documents.Where(d => d.Kind == DocumentKind.Design && !d.IsEmbedded && !montaj).ToList();
            foreach (var doc in open)
            {
                var d = doc;
                if (d == W.DesignDocument) W.FlushActiveDesign();
                Palette.Children.Add(Row("Açık sekmeden: " + d.BaseTitle, $"{d.Package.Schematic.Parts.Count} parça", () => AddDesignFrom(d.Package, d.FilePath)));
            }

            if (!montaj) Palette.Children.Add(Action("Proje dosyasından kart ekle (.rwproj)…", AddDesignFromFile));
            if (!montaj)
            {
                // [l1-l2] the whole robot (its Montaj: board, parts, chassis, joints, cables), linked to its project
                Palette.Children.Add(Caption("Robot ekle"));
                foreach (var doc in open.Where(d => d.FilePath != null))
                {
                    var d = doc;
                    Palette.Children.Add(Row("Açık sekmeden robot: " + d.BaseTitle, "Montajı projesine bağlı olarak konur", () => AddRobotFrom(d.FilePath!)));
                }

                Palette.Children.Add(Action("Proje dosyasından robot ekle (.rwproj)…", AddRobotFromFile,
                    "Projenin montajını (kart, parçalar, şasi, eklemler, kablolar) tek parça olarak koyar; proje değişince güncellenebilir"));
            }

            Palette.Children.Add(Action("Yeni boş kart tasarla", NewEmptyBoard, "Boş bir kart oluşturur ve devre sekmesinde açar; çizdikçe dünyadaki kart güncellenir."));
            Palette.Children.Add(Caption("Hazır modül kartları"));
            foreach (var id in new[] { "arduino-uno", "arduino-nano", "esp32-devkit-v1", "esp32-devkitc", "fc-brushed" })
            {
                var preset = Lib.FindPreset(id);
                if (preset == null) continue;
                Palette.Children.Add(Row(preset.Name, preset.Description, () => AddComponent(id)));
            }

            RadioPalette();   // [radio]
        }

        private void BuildPartsPalette()
        {
            string q = SearchBox.Text.Trim();
            if (q.Length == 0) ReadyLightsPalette();   // [objs] lights and room light
            var order = new[] { "Geliştirme", "Elektromekanik", "Güç", "Sensör", "Ekran", "Anahtarlama" };
            int Rank(string cat)
            {
                for (int i = 0; i < order.Length; i++)
                {
                    if (cat.StartsWith(order[i], StringComparison.OrdinalIgnoreCase)) return i;
                }

                return order.Length;
            }

            var groups = Lib.Presets
                .Where(p => q.Length == 0 || Shell.Lang.Searchable(p.Name, p.Description, p.Category).Contains(Shell.Lang.Fold(q), StringComparison.Ordinal))   // [lang] both languages
                .GroupBy(p => p.Category)
                .OrderBy(g => Rank(g.Key)).ThenBy(g => g.Key, StringComparer.CurrentCulture);
            int shown = 0;
            foreach (var g in groups)
            {
                Palette.Children.Add(Caption(g.Key, shown == 0 ? 0 : 12));
                foreach (var p in g.Take(q.Length == 0 ? 40 : 200))
                {
                    var id = p.Id;
                    Palette.Children.Add(Row(p.Name, p.Description, () => AddComponent(id)));
                    shown++;
                }
            }

            if (shown == 0) Palette.Children.Add(Tip("Eşleşen parça yok."));
        }

        private void BuildMechPalette()
        {
            Palette.Children.Add(Tip("Gövde, şase, kol, tekerlek ve platform parçaları. Malzeme ve dolulukla kütlesi hesaplanır; servo koluna, motor miline veya birbirine bağlanabilir."));
            Palette.Children.Add(Caption("Temel şekiller"));
            Palette.Children.Add(Row("Kutu", "100 × 60 × 40 mm", () => AddBody("box", 0.1, 0.06, 0.04)));
            Palette.Children.Add(Row("Plaka / şase", "200 × 150 × 3 mm", () => AddBody("plate", 0.2, 0.15, 0.003)));
            Palette.Children.Add(Row("Kol / çubuk", "120 × 18 × 3 mm", () => AddBody("box", 0.12, 0.018, 0.003)));
            Palette.Children.Add(Row("Silindir", "Ø 40 × 60 mm", () => AddBody("cylinder", 0.04, 0.04, 0.06)));
            Palette.Children.Add(Row("Tekerlek", "Ø 65 × 26 mm kauçuk lastik", () => AddBody("wheel", 0.065, 0.026, 0.026)));
            Palette.Children.Add(Row("Küre / bilye", "Ø 40 mm", () => AddBody("sphere", 0.04, 0.04, 0.04)));
            ShellPalette();   // [shell] hollow bodies with lids (Pages/WorldPage.Shells.cs)
            GasPalette();   // [gas] pressure vessels, motors, fins (Pages/WorldPage.Gas.cs)
            LiquidPalette();   // [liquid] water, oil, honey; a glass (Pages/WorldPage.Liquids.cs)
            LiquidBrushPalette();   // [fir-sivi] Pages/WorldPage.PaintBrushes.cs
            Palette.Children.Add(Caption("Uçuş yüzeyleri (gerçek kaldırma, sürükleme, moment)"));
            Palette.Children.Add(Row("Kanat", "1000 mm açıklık, 150 mm veter, Clark Y", () => AddBody("wing", 0.15, 1.0, 0.012, o => { o.Material = "AHŞAP"; o.MassKg = 0.08; o.Name = World!.UniqueName("Kanat"); o.Parameters["airfoil"] = "clarky"; o.Parameters["incidence"] = "2"; o.Parameters["control"] = "aileron"; })));
            Palette.Children.Add(Row("Yatay kuyruk + irtifa dümeni", "300 × 80 mm, NACA 0012", () => AddBody("wing", 0.08, 0.30, 0.006, o => { o.Material = "AHŞAP"; o.MassKg = 0.015; o.Name = World!.UniqueName("Yatay kuyruk"); o.Parameters["airfoil"] = "naca0012"; o.Parameters["incidence"] = "-2"; o.Parameters["control"] = "elevator"; o.Parameters["control.chord"] = "0.35"; })));
            Palette.Children.Add(Row("Dikey kuyruk + yön dümeni", "100 × 80 mm, NACA 0012", () => AddBody("wing", 0.08, 0.10, 0.006, o => { o.Material = "AHŞAP"; o.MassKg = 0.008; o.Name = World!.UniqueName("Dikey kuyruk"); o.Parameters["airfoil"] = "naca0012"; o.Parameters["symmetric"] = "false"; o.Parameters["control"] = "rudder"; })));
            Palette.Children.Add(Row("Masa / sabit zemin", "600 × 400 × 20 mm, sabit", () =>
            {
                AddBody("box", 0.6, 0.4, 0.02, o => { o.IsStatic = true; o.Material = "AHŞAP"; o.Name = World!.UniqueName("Masa"); });
            }));
            ReadyMechPalette();   // [objs] ready wheels, casters, propellers
            DrivePalette();   // [drive] gears, pulleys, bearings, shafts, lead screws (Pages/WorldPage.Drive.cs)
            Palette.Children.Add(Caption("Dışarıdan model"));
            Palette.Children.Add(Action("3D model ya da robot içe aktar (STL, OBJ, PLY, DAE, STEP, IGES, URDF)…", ImportModel,
                "Her şekil kullanılabilir; kütle, ağırlık merkezi ve atalet malzemeden hesaplanır. Bir robot tanımı (URDF ya da xacro) parçaları, eklemleri, sınırları ve motorlarıyla gelir."));
            CellPalette();   // [arm] robot cell parts (Pages/WorldPage.Cell.cs)
        }

        private void BuildEnvironmentPalette()
        {
            var world = World;
            if (world == null) return;
            var env = world.Environment;
            Palette.Children.Add(Caption("Dünya", 0));
            var title = new TextBox { Text = world.Title, Margin = new Thickness(0, 0, 0, 8) };
            title.LostFocus += (_, _) =>
            {
                if (title.Text != world.Title) Edit("Dünya adı değişti", () => world.Title = title.Text);
            };
            Palette.Children.Add(title);

            Palette.Children.Add(Caption("Yerçekimi"));
            var g = new ComboBox { Margin = new Thickness(0, 0, 0, 8) };
            foreach (var (name, value) in new[] { ("Dünya · 9.81 m/s²", 9.81), ("Ay · 1.62 m/s²", 1.62), ("Mars · 3.71 m/s²", 3.71), ("Jüpiter · 24.8 m/s²", 24.79), ("Sıfır yerçekimi", 0.0) })
            {
                var item = new ComboBoxItem { Content = name, Tag = value };
                if (Math.Abs(env.Gravity - value) < 1e-3) item.IsSelected = true;
                g.Items.Add(item);
            }

            g.SelectionChanged += (_, _) =>
            {
                if (g.SelectedItem is ComboBoxItem it && Math.Abs((double)it.Tag - env.Gravity) > 1e-6) Edit("Yerçekimi değişti", () => env.Gravity = (double)it.Tag);
            };
            Palette.Children.Add(g);

            Palette.Children.Add(NumberField("Ortam sıcaklığı (°C)", env.AmbientC, v => Edit("Ortam sıcaklığı değişti", () => env.AmbientC = v), -40, 125));
            Palette.Children.Add(NumberField("Zemin genişliği (m)", env.Width, v => Edit("Zemin boyutu değişti", () => env.Width = v), 0.3, 50));
            Palette.Children.Add(NumberField("Zemin derinliği (m)", env.Depth, v => Edit("Zemin boyutu değişti", () => env.Depth = v), 0.3, 50));
            Palette.Children.Add(NumberField("Zemin sürtünmesi (μ)", env.Friction, v => Edit("Zemin sürtünmesi değişti", () => env.Friction = v), 0.02, 2));
            var walls = new CheckBox { Content = "Çevre duvarları", IsChecked = env.Walls, Style = (Style)FindResource("Switch"), Margin = new Thickness(0, 6, 0, 8) };
            walls.Click += (_, _) => Edit("Duvarlar değişti", () => env.Walls = walls.IsChecked == true);
            Palette.Children.Add(walls);
            if (env.Walls) Palette.Children.Add(NumberField("Duvar yüksekliği (m)", env.WallHeight, v => Edit("Duvar yüksekliği değişti", () => env.WallHeight = v), 0.01, 5));
            Palette.Children.Add(Action("Engel ekle (200 × 200 × 150 mm)", () => Edit("Engel eklendi", () =>
            {
                var p = Scene.DropPoint();
                env.Obstacles.Add(new WorldObstacle { X = p.X + 0.3, Y = p.Y });
            })));
            if (env.Obstacles.Count > 0) Palette.Children.Add(Action($"Engelleri temizle ({env.Obstacles.Count})", () => Edit("Engeller silindi", () => env.Obstacles.Clear())));
            ScatterPalette(world);   // [fir-sacma] Pages/WorldPage.Scatter.cs
            HeatBrushPalette();   // [fir-isi] Pages/WorldPage.PaintBrushes.cs
            SenseEnvironmentPalette(world);   // [sense] light, floor, tapes, GPS origin
            SdkEnvironmentPalette(world);   // [sdk] atmosphere, wind, aerodynamics, force fields
            RosPalette();   // [ros] Pages/WorldPage.Ros.cs
        }

        private FrameworkElement NumberField(string label, double value, Action<double> set, double min = double.MinValue, double max = double.MaxValue, string format = "0.###")
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            var caption = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("B.TextSecondary"), TextWrapping = TextWrapping.Wrap, Background = Brushes.Transparent };
            grid.Children.Add(caption);
            var box = new TextBox { Text = value.ToString(format, CultureInfo.InvariantCulture), HorizontalContentAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(box, 1);
            grid.Children.Add(box);
            // [k10-k14] the label's unit ("Zemin genişliği (m)") may be typed after the value; outside the range is refused with the reason
            var unit = System.Text.RegularExpressions.Regex.Match(label, @"\(([^()]+)\)\s*$");
            bool isUnit = unit.Success && unit.Groups[1].Value.Length <= 8 && !unit.Groups[1].Value.Any(c => char.IsDigit(c) || char.IsWhiteSpace(c) || c == '=');
            var check = Theme.NumberCheck.Attach(box, isUnit ? unit.Groups[1].Value : string.Empty,
                min <= double.MinValue ? double.NegativeInfinity : min, max >= double.MaxValue ? double.PositiveInfinity : max);
            void Apply()
            {
                string shown = value.ToString(format, CultureInfo.InvariantCulture);
                if (box.Text.Trim() == shown) return;
                var r = check.Take();
                if (r.Ok && Math.Abs(r.Value - value) > 1e-12)
                {
                    value = r.Value;
                    check.SetQuietly(value.ToString(format, CultureInfo.InvariantCulture));
                    set(r.Value);
                }
                else
                {
                    check.SetQuietly(shown);
                }
            }

            box.LostFocus += (_, _) => Apply();
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) Apply();
            };
            // [ui-sayi] the label dragged sideways changes the value (Shift finer, Ctrl coarser), set once when let go
            Theme.NumberScrub.Attach(caption, box, () => value, v =>
            {
                value = v;
                check.SetQuietly(v.ToString(format, CultureInfo.InvariantCulture));
                set(v);
            }, min <= double.MinValue ? double.NegativeInfinity : min, max >= double.MaxValue ? double.PositiveInfinity : max, format);
            caption.ToolTip = Shell.Lang.T("Sürükleyin: değeri değiştirir (Shift ince, Ctrl kaba) · tıklayın: yazın (25,4*2, 4k7, birimiyle)");
            return grid;
        }

        // ================================================================ adding things

        private WorldPose NewPose()
        {
            var p = Scene.DropPoint();
            // Keep new objects from landing exactly on top of each other.
            double x = p.X, y = p.Y;
            var world = World!;
            for (int i = 0; i < 20 && world.Objects.Any(o => Math.Abs(o.Pose.X - x) < 0.03 && Math.Abs(o.Pose.Y - y) < 0.03 && o.Pose.Z < 0.01); i++) x += 0.06;
            return new WorldPose { X = x, Y = y, Z = Scene.GroundZAt(x, y) }; // [terrain] on the terrain
        }

        private void EnsureWorld()
        {
            if (World == null) _main.NewWorld();
        }

        public void AddComponent(string presetId)
        {
            EnsureWorld();
            WorldObject? added = null;
            Edit("Eklendi", () =>
            {
                added = World!.AddComponent(Lib, presetId, NewPose());
                added.Name = Shell.Lang.T(added.Name);   // [lang] the world's own name, in the language in use
            });
            if (added != null)
            {
                Scene.Select(added.Id);
                W.Status = $"{added.Name} dünyaya eklendi · pinlerini Kablo aracıyla bağlayın";
            }
        }

        private void AddBody(string shape, double sx, double sy, double sz, Action<WorldObject>? tweak = null)
        {
            EnsureWorld();
            WorldObject? added = null;
            Edit("Eklendi", () =>
            {
                added = World!.AddBody(shape, sx, sy, sz, NewPose());
                tweak?.Invoke(added);
                added.Name = Shell.Lang.T(added.Name);   // [lang]
            });
            if (added != null) Scene.Select(added.Id);
        }

        private void PlaceDesign(WorldDesign design)
        {
            WorldObject? added = null;
            Edit("Kart yerleştirildi", () => added = World!.AddBoard(design, NewPose()));
            if (added != null) Scene.Select(added.Id);
        }

        private void AddDesignFrom(ProjectPackage package, string? path)
        {
            EnsureWorld();
            WorldObject? added = null;
            Edit("Kart eklendi", () =>
            {
                var d = World!.AddDesign(package, path);
                added = World.AddBoard(d, NewPose());
            });
            if (added != null)
            {
                Scene.Select(added.Id);
                W.Status = $"'{added.Name}' kartı dünyaya kopyalandı (dünya kendi kopyasını tutar; 'Kartı düzenle' ile değiştirin)";
            }
        }

        private void AddDesignFromFile()
        {
            var dlg = new OpenFileDialog { Filter = RobotWin.Studio.Shell.Lang.Filter("RobotWin projesi (*.rwproj)|*.rwproj"), Title = RobotWin.Studio.Shell.Lang.T("Dünyaya kart ekle"), Multiselect = true };
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
            foreach (var f in dlg.FileNames)
            {
                try
                {
                    AddDesignFrom(ProjectPackage.Load(f), f);
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is System.Text.Json.JsonException)
                {
                    Dialog.Show(Window.GetWindow(this), "Kart eklenemedi", ex.Message, "Tamam");
                }
            }
        }

        private void NewEmptyBoard()
        {
            EnsureWorld();
            var pkg = new ProjectPackage { Schematic = new Schematic { Title = World!.UniqueName("Yeni kart") } };
            var s = pkg.Schematic;
            s.AddPart(Lib, "hdr-1x4", new GridPoint(0, 0));
            WorldObject? added = null;
            Edit("Yeni kart", () =>
            {
                var d = World.AddDesign(pkg);
                added = World.AddBoard(d, NewPose());
            });
            if (added != null) EditBoard(added);
        }

        private void ImportModel()
        {
            var dlg = new OpenFileDialog
            {
                Filter = RobotWin.Studio.Shell.Lang.Filter("3D model, CAD ve robot (*.stl;*.obj;*.ply;*.dae;*.step;*.stp;*.iges;*.igs;*.urdf;*.xacro)|*.stl;*.obj;*.ply;*.dae;*.step;*.stp;*.iges;*.igs;*.urdf;*.xacro|Robot tanımı (*.urdf;*.xacro)|*.urdf;*.xacro"),
                Title = RobotWin.Studio.Shell.Lang.T("3D model içe aktar")
            };
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
            if (IsRobotDescription(dlg.FileName))
            {
                ImportRobot(dlg.FileName);
                return;
            }

            try
            {
                // [occt] STEP / IGES through the Open CASCADE bridge, every body at its placement and in its colours
                // [d10-2] STL, OBJ and PLY carry no unit: asked, with the size it gives and a warning when it is unusual
                var mesh = Shell.MeshImportUnits.Load(Window.GetWindow(this), dlg.FileName);
                if (mesh == null) return;
                EnsureWorld();
                WorldObject? added = null;
                Edit("Model eklendi", () => added = World!.AddModel(mesh, Path.GetFileName(dlg.FileName), NewPose()));
                if (added != null)
                {
                    Scene.Select(added.Id);
                    var b = mesh.Bounds;
                    W.Status = $"{Path.GetFileName(dlg.FileName)}: {mesh.TriangleCount} üçgen, {(b.Max.X - b.Min.X) * 1000:F0} × {(b.Max.Y - b.Min.Y) * 1000:F0} × {(b.Max.Z - b.Min.Z) * 1000:F0} mm";
                }
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is FormatException || ex is NotSupportedException)
            {
                Dialog.Show(Window.GetWindow(this), "Model okunamadı", ex.Message, "Tamam");
            }
        }

        private static bool IsRobotDescription(string path) =>
            path.EndsWith(".urdf", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".xacro", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// [urdf] A robot description (ROS URDF or xacro) into the world: its links as parts, its joints as hinges and sliders
        /// with their limits and motors (Formats/UrdfImport.cs). What could not be read is listed afterwards.
        /// </summary>
        /// <summary>[urdf] --snapshot with a robot file: the kinematics options (--arm, --arm-target, --arm-preview …) on it too.</summary>
        public void RobotSnapshot() => KinematicsSnapshot();

        public void ImportRobot(string path, bool quiet = false)
        {
            EnsureWorld();
            RobotTwin.CoreSim.Formats.UrdfImportResult? result = null;
            try
            {
                Edit("Robot eklendi", () => result = RobotTwin.CoreSim.Formats.UrdfImport.Import(path, World!, new RobotTwin.CoreSim.Formats.UrdfImportOptions { Placement = NewPose() }));
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is System.Xml.XmlException || ex is FormatException || ex is NotSupportedException)
            {
                Dialog.Show(Window.GetWindow(this), "Robot tanımı okunamadı", ex.Message, "Tamam");
                return;
            }

            if (result == null) return;
            if (result.Objects.Count > 0) Scene.Select(result.Objects[0].Id);
            Scene.FrameAll();
            W.Status = Lang.T(result.Summary);
            if (result.Notes.Count > 0 && !quiet)
            {
                // Translated line by line: the report is made of the import's own sentences.
                var shown = result.Notes.Take(12).Select(Lang.T).ToList();
                if (result.Notes.Count > 12) shown.Add(Lang.T($"… ve {result.Notes.Count - 12} not daha"));
                Dialog.Show(Window.GetWindow(this), "Robot içe aktarıldı", Lang.T(result.Summary) + ".\n\n" + string.Join("\n", shown), "Tamam");
            }
        }

        // ================================================================ cables and joints

        private static string CableColor(string a, string b)
        {
            string s = (a + " " + b).ToUpperInvariant();
            if (s.Contains("GND") || s.EndsWith(" -", StringComparison.Ordinal) || s.StartsWith("- ", StringComparison.Ordinal) || s.Contains(".-") || s.Contains("V-")) return "#1F1F23";
            if (s.Contains("5V") || s.Contains("VCC") || s.Contains("V+") || s.Contains("VIN") || s.Contains("+") || s.Contains("3V3") || s.Contains("VBAT")) return "#E5484D";
            if (s.Contains("SDA")) return "#3E7CC8";
            if (s.Contains("SCL")) return "#F2D04B";
            return "#F2A33B";
        }

        private void AddCable(CableEnd a, CableEnd b)
        {
            var world = World;
            if (world == null) return;
            if (world.Cables.Any(c => (c.A.ToString() == a.ToString() && c.B.ToString() == b.ToString()) || (c.A.ToString() == b.ToString() && c.B.ToString() == a.ToString())))
            {
                W.Status = "Bu iki pin zaten kabloyla bağlı";
                return;
            }

            var oa = world.Find(a.ObjectId);
            var ob = world.Find(b.ObjectId);
            bool power = oa?.PartId == "dc-motor" || ob?.PartId == "dc-motor" || oa?.PartId == "battery" || ob?.PartId == "battery";
            Edit($"Kablo: {oa?.Name} {a.Pin} → {ob?.Name} {b.Pin}", () => world.Connect(a, b, power ? 22 : 24, CableColor(a.Pin, b.Pin)));
        }

        private void OnJointTarget(string targetId)
        {
            var world = World;
            if (world == null) return;
            var source = Scene.Selected;
            if (source == null)
            {
                Scene.Select(targetId);
                W.Status = "Takılacak nesne seçildi; şimdi takılacağı yeri tıklayın";
                return;
            }

            if (source == targetId)
            {
                W.Status = "Bir nesne kendine bağlanamaz";
                return;
            }

            var target = world.Find(targetId)!;
            var menu = new ContextMenu();
            var port = Scene.PortOf(targetId);
            if (port is { } pf)
            {
                // [mount] Usually wanted: the part's end sits on the horn / shaft, flat against it, and turns with it.
                var snapItem = new MenuItem { Header = $"{target.Name} · {pf.Label}ne tak: ucu {pf.Label.ToLowerInvariant()}ne oturur, birlikte döner", FontWeight = FontWeights.SemiBold };
                snapItem.Click += (_, _) =>
                {
                    SnapToPort(source, targetId, pf);
                    MakeJoint(source, targetId, WorldJointKind.Fixed, pf.Name);
                };
                menu.Items.Add(snapItem);
                var portItem = new MenuItem { Header = $"{target.Name} · {pf.Label}ne olduğu yerde sabitle (birlikte döner)" };
                portItem.Click += (_, _) => MakeJoint(source, targetId, WorldJointKind.Fixed, pf.Name);
                menu.Items.Add(portItem);
            }

            var fixedItem = new MenuItem { Header = $"{target.Name} gövdesine sabitle (vida / yapıştırıcı)" };
            fixedItem.Click += (_, _) => MakeJoint(source, targetId, WorldJointKind.Fixed, string.Empty);
            menu.Items.Add(fixedItem);
            var hinge = new MenuItem { Header = "Menteşe ile bağla (serbest döner)" };
            hinge.Click += (_, _) => MakeJoint(source, targetId, WorldJointKind.Hinge, string.Empty);
            menu.Items.Add(hinge);
            var slider = new MenuItem { Header = "Kızakla bağla (doğrusal kayar)" };
            slider.Click += (_, _) => MakeJoint(source, targetId, WorldJointKind.Slider, string.Empty);
            menu.Items.Add(slider);
            // [d6] Unity's character and configurable joints
            var character = new MenuItem { Header = "Karakter eklemiyle bağla (omuz / kalça: sınırlı burulur ve salınır)" };
            character.Click += (_, _) => MakeJoint(source, targetId, WorldJointKind.Character, string.Empty);
            menu.Items.Add(character);
            var configurable = new MenuItem { Header = "Yapılandırılabilir eklemle bağla (her eksen kilitli / sınırlı / serbest)" };
            configurable.Click += (_, _) => MakeJoint(source, targetId, WorldJointKind.Configurable, string.Empty);
            menu.Items.Add(configurable);
            menu.IsOpen = true;
        }

        /// <summary>
        /// [mount] Puts a part onto a horn / shaft the way it is screwed on in reality: its face lies flat on the output
        /// (just above the pivot along the axis) and, for a long part such as an arm, one end is over the pivot so the arm
        /// reaches out from it, on the side where the part already was; a compact part is centred on it. Its orientation
        /// is kept. Whatever is mounted on the part comes along.
        /// </summary>
        private void SnapToPort(string childId, string parentId, PortFrame pf)
        {
            var world = World;
            var child = world?.Find(childId);
            var parent = world?.Find(parentId);
            if (world == null || child == null || parent == null) return;
            var qp = parent.Pose.Orientation;
            var pivot = new Vec3(parent.Pose.X, parent.Pose.Y, parent.Pose.Z) + qp.Rotate(ToVec(pf.Pivot));
            var axis = qp.Rotate(ToVec(pf.Axis)).Normalized();
            var g = Scene.GeometryOf(child);
            var qc = child.Pose.Orientation;
            var centreLocal = (g.Min + g.Max) * 0.5;
            var half = (g.Max - g.Min) * 0.5;
            // The child's own axes in the world and its half sizes along them.
            var axes = new[] { (qc.Rotate(Vec3.UnitX), half.X), (qc.Rotate(Vec3.UnitY), half.Y), (qc.Rotate(Vec3.UnitZ), half.Z) };
            // Thickness along the output axis: the part rests on the pivot plane.
            double along = axes.Sum(a => Math.Abs(a.Item1.Dot(axis)) * a.Item2);
            // The longest of its axes across the output axis: an arm reaches out along it.
            var across = axes.Select(a => (Dir: (a.Item1 - axis * a.Item1.Dot(axis)), a.Item2)).Where(a => a.Dir.Length > 0.7).OrderByDescending(a => a.Item2).ToList();
            var centreNow = new Vec3(child.Pose.X, child.Pose.Y, child.Pose.Z) + qc.Rotate(centreLocal);
            var centre = pivot + axis * (along + 0.0002);
            if (across.Count >= 2 && across[0].Item2 > 1.6 * across[1].Item2)
            {
                var d = across[0].Dir.Normalized();
                if ((centreNow - pivot).Dot(d) < 0) d = -d;
                double reach = Math.Max(0, across[0].Item2 - Math.Min(across[1].Item2, 0.008));   // the end overlaps the horn by up to 8 mm
                centre += d * reach;
            }

            var target = centre - qc.Rotate(centreLocal);
            double dx = target.X - child.Pose.X, dy = target.Y - child.Pose.Y, dz = target.Z - child.Pose.Z;
            if (Math.Abs(dx) + Math.Abs(dy) + Math.Abs(dz) < 1e-6) return;
            Edit($"{child.Name}, {parent.Name} {pf.Label.ToLowerInvariant()}ne oturtuldu", () =>
            {
                world.MoveAssembly(child, dx, dy, dz);
            });
        }

        private void MakeJoint(string childId, string parentId, WorldJointKind kind, string port)
        {
            if (TryAttachReady(childId, parentId, kind, port)) return;   // [objs] snaps a ready wheel / propeller onto the shaft
            var world = World!;
            var child = world.Find(childId)!;
            var parent = world.Find(parentId)!;
            Edit($"{child.Name} → {parent.Name} bağlandı", () =>
            {
                world.Joints.RemoveAll(j => j.ObjectA == childId && j.Kind == WorldJointKind.Fixed && kind == WorldJointKind.Fixed);
                var pf = Scene.PortOf(parentId);
                var made = new WorldJoint
                {
                    Id = world.NextId("J"),
                    Kind = kind,
                    ObjectA = childId,
                    ObjectB = parentId,
                    PortB = port,
                    AnchorX = child.Pose.X,
                    AnchorY = child.Pose.Y,
                    AnchorZ = child.Pose.Z,
                    AxisX = pf?.Axis.X ?? 0,
                    AxisY = pf?.Axis.Y ?? 0,
                    AxisZ = pf?.Axis.Z ?? 1
                };
                if (kind == WorldJointKind.Character)
                {
                    // [d6] Unity's defaults: twist −20° … 70°, swings 40°
                    made.Lower = WorldPhysics.CharacterLowTwist;
                    made.Upper = WorldPhysics.CharacterHighTwist;
                    made.SwingLimit1 = made.SwingLimit2 = WorldPhysics.CharacterSwing;
                }
                else if (kind == WorldJointKind.Configurable)
                {
                    // [d6] as Unity makes one: every axis free until set
                    made.MotionX = made.MotionY = made.MotionZ = AxisMotion.Free;
                    made.AngularMotionX = made.AngularMotionY = made.AngularMotionZ = AxisMotion.Free;
                }

                world.Joints.Add(made);
            });
            SetTool(WorldTool.Select);
            Scene.Select(childId);
        }

        // ================================================================ inspector

        /// <summary>The inspector: its sections, then each made a component card (Pages/WorldPage.Components.cs).</summary>
        private void BuildInspector()
        {
            // [k16] built again for the same object, the inspector keeps its place: the scroll, and the field the keyboard is in
            // (a value typed and Tab pressed lands in the next field, where before the focus fell out of the inspector)
            string? shownFor = Scene.Selected;
            bool same = shownFor != null && shownFor == _inspectorFor;
            int field = same ? FocusedInspectorField() : -1;
            double offset = InspectorPane.VerticalOffset;
            BuildInspectorSections();
            CardifyInspector();   // [components]
            _inspectorFor = shownFor;
            if (!same) return;
            InspectorPane.ScrollToVerticalOffset(offset);
            if (field >= 0)
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    var fields = InspectorFields();
                    if (field >= fields.Count) return;
                    fields[field].Focus();
                    if (fields[field] is TextBox box) box.SelectAll();
                }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        /// <summary>
        /// [k16] --snapshot --fault inspector-tab: a value typed into the selected object's first text field and Tab pressed, as
        /// a person would; the status line then says where the keyboard landed after the inspector was built again.
        /// </summary>
        /// <summary>[fir-secim] --fault select-brush: the terrain course, a stroke of the selection brush across its middle.</summary>
        public void SnapshotSelectBrush() =>
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (WorldTemplates.Find("arazi-parkuru") is { } course)
                {
                    _main.NewWorld(course.Build());
                    OnShown();
                    Scene.FrameAll();
                }

                Scene.UpdateLayout();
                Scene.BrushStrokeFraction(0.3, 0.55, 0.7, 0.45);
                BuildInspector();
            }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);

        /// <summary>[baglantilar] --fault joint-highlight: the first joint between two parts, its part selected and the joint shown.</summary>
        public void SnapshotJointHighlight() =>
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (World?.Joints.Count is null or 0 && WorldTemplates.Find("servo-arm") is { } arm)
                {
                    _main.NewWorld(arm.Build());   // a world with joints: the servo arm on its horn
                    OnShown();
                    Scene.FrameAll();
                }

                if (World?.Joints.FirstOrDefault(j => j.ObjectB != null && World.Find(j.ObjectA) != null) is not { } joint) return;
                Scene.Select(joint.ObjectA);
                Scene.HighlightJoint(joint.Id);
                BuildInspector();
                if (FindText(Inspector, "Mekanik bağlantılar") is { } caption) caption.BringIntoView();
            }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);

        public void SnapshotInspectorTab()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var fields = InspectorFields();
                int first = fields.FindIndex(f => f is TextBox);
                if (first < 0 || first + 1 >= fields.Count) return;
                var box = (TextBox)fields[first];
                box.Focus();
                box.Text += "1";
                box.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    int now = FocusedInspectorField();
                    W.Status = $"[k16] alan {first + 1} düzenlendi, Tab: odak {(now >= 0 ? (now + 1).ToString(CultureInfo.InvariantCulture) + ". alanda" : "denetçinin dışında")}";
                }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        /// <summary>[k16] Whose inspector is shown (the selected object's id), so a rebuild for the same one keeps its place.</summary>
        private string? _inspectorFor;

        /// <summary>[k16] The inspector's fields in order: text boxes, lists and switches that can take the keyboard.</summary>
        private List<Control> InspectorFields()
        {
            var list = new List<Control>();
            void Walk(DependencyObject d)
            {
                int n = VisualTreeHelper.GetChildrenCount(d);
                for (int i = 0; i < n; i++)
                {
                    var c = VisualTreeHelper.GetChild(d, i);
                    if (c is TextBox or ComboBox or System.Windows.Controls.Primitives.ToggleButton && c is Control ctl)
                    {
                        if (ctl.IsVisible && ctl.Focusable && ctl.IsEnabled) list.Add(ctl);
                        if (c is TextBox or ComboBox) continue;   // their own parts are not fields
                    }

                    Walk(c);
                }
            }

            Walk(Inspector);
            return list;
        }

        /// <summary>[k16] The field the keyboard is in, as its place among <see cref="InspectorFields"/>; -1 when it is elsewhere.</summary>
        private int FocusedInspectorField()
        {
            if (Keyboard.FocusedElement is not DependencyObject focused) return -1;
            var fields = InspectorFields();
            for (var d = focused; d != null; d = VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d))
            {
                int i = d is Control c ? fields.IndexOf(c) : -1;
                if (i >= 0) return i;
                if (ReferenceEquals(d, Inspector)) break;
            }

            return -1;
        }

        private void BuildInspectorSections()
        {
            Inspector.Children.Clear();
            _inspected = World?.Find(Scene.Selected);
            var world = World;
            if (world == null) return;
            _diagValues = null;
            if (_armTip != null && Scene.Selected != _armTip) ForgetArm();   // [kin] Pages/WorldPage.Kinematics.cs
            if (Scene.SelectedCable is { } cableId && world.Cables.FirstOrDefault(x => x.Id == cableId) is { } cable)
            {
                BuildCableDiagnostics(world, cable);
                return;
            }

            var o = world.Find(Scene.Selected);
            if (o == null)
            {
                BuildWorldSummary(world);
                return;
            }

            var name = new TextBox { Text = o.Name, FontSize = TitleSize };
            name.LostFocus += (_, _) =>
            {
                if (name.Text.Trim().Length > 0 && name.Text != o.Name) Edit("Ad değişti", () => o.Name = name.Text.Trim());
            };
            Inspector.Children.Add(ActiveHeader(o, name));   // [active] Unity's checkbox before the name (Pages/WorldPage.Active.cs)
            Inspector.Children.Add(Note(KindText(o)));
            Inspector.Children.Add(TagLayerRow(world, o));   // [layers] Unity's Tag and Layer (Pages/WorldPage.Layers.cs)
            MultiSelectNote();   // [multiselect]
            RobotSection(world, o);   // [l1-l2] the robot it came with, linked to its project (Pages/WorldPage.Robots.cs)
            if (WorldPhysics.IsLiquid(o))
            {
                LiquidSection(world, o);   // [liquid] Pages/WorldPage.Liquids.cs
                HeatSection(world, o);   // [fir-isi] a liquid's starting temperature
                return;
            }

            // What the object is for comes first (a robot's pendant, a switch, a wing's linkage, a shell's fit check);
            // features a body can be given (vessel, parachute, own air settings, behaviours) only when it has them,
            // the rest under "Özellik ekle" further down (Pages/WorldPage.Features.cs).
            CellSection(world, o);   // [arm] teach pendant / tool / conveyor / light curtain (Pages/WorldPage.Cell.cs)
            WingSection(world, o);   // [linkage] servo, horn, control horn, pushrod (Pages/WorldPage.Wings.cs)
            KinematicsSection(world, o);   // [kin] servo-driven arm: angles, tip, inverse kinematics, reach (Pages/WorldPage.Kinematics.cs)
            VehicleSection(world, o);   // [mobile] a chassis on driven wheels: wheel speeds, slip, odometry (Pages/WorldPage.Vehicle.cs)
            ShellSection(world, o);   // [shell] fit check first, then wall, cable holes, lid, X-ray / exploded (Pages/WorldPage.Shells.cs)
            if (IsSwitchPart(o)) LaunchSection(world, o);   // [launch] a switch on a countdown or by hand

            if (o.Kind == WorldObjectKind.Board) BoardSection(world, o);
            SketchPlaceNotes(o);   // [k25] where a running board's code runs

            Inspector.Children.Add(Caption("Konum ve yön"));
            Inspector.Children.Add(Vector3Row("Konum (mm) X · Y · Z", o.Pose.X * 1000, o.Pose.Y * 1000, o.Pose.Z * 1000, (x, y, z) =>
                Edit("Konum değişti", () => world.MoveAssembly(o, x / 1000 - o.Pose.X, y / 1000 - o.Pose.Y, Math.Max(0, z / 1000) - o.Pose.Z))));
            Inspector.Children.Add(Vector3Row("Dönme (°) X · Y · Z", o.Pose.Roll, o.Pose.Pitch, o.Pose.Yaw, (r, p, yw) =>
                Edit("Yön değişti", () => TurnTo(world, o, r, p, yw))));   // [gizmo] what is mounted on it turns too

            if (o.Kind == WorldObjectKind.Empty)
            {
                EmptySection(world, o);   // [empty] a place and a parent: nothing physical (Pages/WorldPage.Empty.cs)
                EditorSection(world, o);
                Inspector.Children.Add(Caption("İşlemler"));
                Inspector.Children.Add(Action("Çoğalt (Ctrl+D)", Duplicate));
                Inspector.Children.Add(Action("Sil (Del)", Delete));
                return;
            }

            Inspector.Children.Add(Caption("Fizik"));
            var st = new CheckBox { Content = "Sabit (zemine/masaya sabitlenmiş)", IsChecked = o.IsStatic, Style = (Style)FindResource("Switch"), Margin = new Thickness(0, 0, 0, 6) };
            st.Click += (_, _) => Edit("Sabitlik değişti", () => o.IsStatic = st.IsChecked == true);
            Inspector.Children.Add(st);
            if (o.Kind == WorldObjectKind.Body || o.Kind == WorldObjectKind.Model)
            {
                var mat = new ComboBox { Margin = new Thickness(0, 0, 0, 6) };
                // The entry that is simulated: "steel" (a URDF's, a script's) is ÇELİK, an unknown name PLA.
                string simulated = RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For(o.Material).Name;
                foreach (var m in RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.Names)
                    mat.Items.Add(new ComboBoxItem { Content = m, Tag = m, IsSelected = RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For(m).Name == simulated });   // [lang] the value in Tag: the shown name may be translated
                mat.SelectionChanged += (_, _) =>
                {
                    if (mat.SelectedItem is ComboBoxItem it && it.Tag is string m && RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For(m).Name != RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For(o.Material).Name)
                        Edit("Malzeme değişti", () => o.Material = m);
                };
                Inspector.Children.Add(Labeled("Malzeme", mat));
                Inspector.Children.Add(Note(MaterialCard(o.Material ?? "PLA")));   // [surface] Pages/WorldPage.Surface.cs
                Inspector.Children.Add(NumberField("Doluluk (%)", o.Infill * 100, v => Edit("Doluluk değişti", () => o.Infill = v / 100), 5, 100, "0"));
            }

            Inspector.Children.Add(NumberField("Kütle (g, 0 = otomatik)", (o.MassKg ?? 0) * 1000, v => Edit("Kütle değişti", () => o.MassKg = v <= 0 ? null : v / 1000), 0, 1e6, "0.#"));
            Inspector.Children.Add(Note("Otomatik kütle: " + EstimateMass(world, o).ToString("0.#", CultureInfo.InvariantCulture) + " g"));
            RigidbodyFields(o);   // [d10-3] the collision shape against the model is in there too   // [rigidbody] damping and frozen axes (Pages/WorldPage.Rigidbody.cs)

            if (o.Kind == WorldObjectKind.Body)
            {
                Inspector.Children.Add(Caption("Boyut"));
                Inspector.Children.Add(Vector3Row(o.Shape == "wheel" || o.Shape == "cylinder" ? "Çap · — · uzunluk (mm)" : "X · Y · Z (mm)", o.SizeX * 1000, o.SizeY * 1000, o.SizeZ * 1000, (x, y, z) =>
                    Edit("Boyut değişti", () =>
                    {
                        o.SizeX = Math.Max(0.001, x / 1000);
                        o.SizeY = Math.Max(0.001, y / 1000);
                        o.SizeZ = Math.Max(0.0005, z / 1000);
                    })));
            }

            SurfaceSection(o);   // [surface] colour swatches, finish (look + emissivity)

            if (o.Kind == WorldObjectKind.Component) ComponentSection(o);
            PidSection(world, o);   // [pid] a motor's speed loop: the PID tuner (Pages/WorldPage.Pid.cs)
            ReadySection(world, o);   // [objs]
            DriveSection(world, o);   // [drive] Pages/WorldPage.Drive.cs
            RadioSection(world, o);   // [radio] controller pairing, USB plug, IR keys, ESP32 radio
            GasSection(world, o);   // [gas] contents, nozzle, valve, grain, burst pressure, live readout (Pages/WorldPage.Gas.cs)
            if (!IsSwitchPart(o)) LaunchSection(world, o);   // [launch] parachute
            HeatSection(world, o);   // [fir-isi] starting temperature, heat source, thermostat (Pages/WorldPage.HeatSource.cs)
            ConstantForceSection(o);   // [cforce] Unity's Constant Force (Pages/WorldPage.ConstantForce.cs)
            TriggerSection(o);   // [trigger] Unity's Is Trigger (Pages/WorldPage.Trigger.cs)
            FlexibleSection(o);   // [flex] a beam that bends (Pages/WorldPage.Flex.cs)
            HingeSection(o);   // [canli-mentese] thin bands a box folds at (Pages/WorldPage.Hinge.cs)
            ConstraintSections(world, o);   // [constraints] Unity's aim, position, rotation, parent constraints (Pages/WorldPage.Constraints.cs)
            SdkSection(world, o);   // [sdk] its own air settings, behaviours, live forces
            FaultSection(o);   // [fault] the part's fault scenario, when it has one
            FeaturesSection(world, o);   // "Özellik ekle ▾"
            PortSection(world, o);
            CablesSection(world, o);
            JointsSection(world, o);
            HeatLinksSection(world, o);   // [baglantilar] the heat paths through its joints (Pages/WorldPage.HeatLinks.cs)
            MatesSection(world, o);   // [mate] Pages/WorldPage.Mates.cs
            LiveSection(o);

            EditorSection(world, o); // [terrain] hide / lock / group / prop size
            Inspector.Children.Add(Caption("İşlemler"));
            Inspector.Children.Add(Action("Çoğalt (Ctrl+D)", Duplicate));
            Inspector.Children.Add(Action("Desenle çoğalt…", ShowPatternDialog));   // [pattern] Pages/WorldPage.Pattern.cs
            Inspector.Children.Add(Action("Sil (Del)", Delete));
        }

        /// <summary>
        /// [assembly] A Montaj's projects (each with or without its PCB, or taken out), adding projects, bringing it up
        /// to date, and the environment to try the robot in.
        /// </summary>
        private void MontajSources(WorldDocument world)
        {
            if (Window.GetWindow(this) is not MainWindow mw || W.ActiveDocument is not { IsMontaj: true } tab) return;
            Inspector.Children.Add(Caption("Montajdaki projeler"));
            foreach (var src in world.AssemblySources.ToList())
            {
                var box = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
                string where = src.Path != null ? " · " + System.IO.Path.GetFileName(src.Path) : " · bu proje";
                box.Children.Add(new TextBlock { Text = src.Title + where, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
                var form = new ComboBox { Margin = new Thickness(0, 4, 0, 0), ToolTip = "Bu projenin devresi montaja nasıl gelir" };
                foreach (var (f, text) in new[]
                         {
                             (AssemblyForm.Auto, "Otomatik (PCB varsa PCB'li)"),
                             (AssemblyForm.WithPcb, "PCB'li: lehimli kart + ayrı parçalar"),
                             (AssemblyForm.LooseParts, "PCB'siz: her parça ayrı")
                         })
                    form.Items.Add(new ComboBoxItem { Content = text, Tag = f });
                form.SelectedIndex = (int)src.Form;
                var source = src;
                form.SelectionChanged += (_, _) =>
                {
                    if (form.SelectedItem is ComboBoxItem { Tag: AssemblyForm f }) mw.SetMontajForm(tab, source, f);
                };
                box.Children.Add(form);
                if (src.ProjectId != world.ProjectId)
                    box.Children.Add(Action("Montajdan çıkar", () => mw.RemoveProjectFromMontaj(tab, source)));
                Inspector.Children.Add(box);
            }

            var more = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            more.Children.Add(Action("+ Proje ekle", () => mw.AddProjectsToMontaj(tab), "Başka bir projenin devresini bu montaja ekler (açık sekmeden ya da dosyadan)"));
            more.Children.Add(Action("Projeden güncelle", () => mw.SyncMontaj(tab, quiet: false), "Devre, PCB ve koddaki değişiklikleri getirir (montaj açılınca kendiliğinden de yapılır)"));
            Inspector.Children.Add(more);

            Inspector.Children.Add(Caption("Denemek için ortam"));
            var env = new ComboBox { ToolTip = "Robot, montajıyla birlikte bu ortamın başlangıç noktasına taşınır" };
            foreach (var (key, name) in new[] { ("", "Atölye (düz masa)"), ("empty", "Boş zemin"), ("oval", "Oval çizgi pisti"), ("eight", "Sekiz çizgi pisti"), ("obstacles", "Engelli alan"), ("ramps", "Rampalı alan") })
                env.Items.Add(new ComboBoxItem { Content = name, Tag = key });
            env.SelectedIndex = -1;
            env.Text = world.Environment.Name;
            env.SelectionChanged += (_, _) =>
            {
                if (env.SelectedItem is not ComboBoxItem { Tag: string key }) return;
                Edit("Ortam: " + ((ComboBoxItem)env.SelectedItem).Content, () =>
                {
                    var spec = key.Length == 0
                        ? new RobotTwin.CoreSim.Mechanics.WorldSpec { Name = "Atölye", Width = 4, Depth = 3, Walls = false, Track = "none" }
                        : RobotTwin.CoreSim.Mechanics.WorldSpec.FromPreset(key);
                    if (key.Length > 0) spec.Name = RobotTwin.CoreSim.Mechanics.Arena.Create(key).Name;
                    spec.Gravity = world.Environment.Gravity;
                    spec.AmbientC = world.Environment.AmbientC;
                    world.Environment = spec;
                    // The whole robot to the arena's start (the oval's straight, the eight's heading …), as it is put together.
                    RobotTwin.CoreSim.Sandbox.ProjectAssembly.MoveToStart(world, Lib, RobotTwin.CoreSim.Sandbox.ProjectAssembly.ArenaStart(key));
                });
            };
            Inspector.Children.Add(new TextBlock { Text = "Şu an: " + world.Environment.Name, Style = (Style)FindResource("Text.Caption"), Margin = new Thickness(0, 0, 0, 4) });
            Inspector.Children.Add(env);
        }

        private void BuildWorldSummary(WorldDocument world)
        {
            Inspector.Children.Add(new TextBlock { Text = world.Title, FontSize = TitleSize, Margin = new Thickness(0, 0, 0, 4), TextWrapping = TextWrapping.Wrap });
            Inspector.Children.Add(Note($"{world.Objects.Count} nesne · {world.Designs.Count} kart tasarımı · {world.Cables.Count} kablo · {world.Joints.Count} mekanik bağlantı"));
            if (world.IsAssembly)
            {
                // [assembly] What Montaj is for, in the order it is done.
                Inspector.Children.Add(Caption("Montaj nasıl yapılır"));
                Inspector.Children.Add(Note("Montaj, robotun bütün parçalarının bir araya geldiği yerdir: projelerin kartları ve parçaları ile Parça sayfasında modellediğiniz gövde, braket ve tekerlekler. Projeyle birlikte kaydedilir; açılınca devre, PCB ve kod değişiklikleri buraya gelir."));
                Inspector.Children.Add(Note("1. Projelerin kartları, motorları, pilleri ve sensörleri gerçek 3B parçalar olarak kablolarıyla kuruldu (araç projeleri şase ve tekerlekleriyle)."));
                Inspector.Children.Add(Note("2. Gövde ve braketleri Parça sayfasında modelleyin, 'Montaja gönder' deyin: her parça ayrı bir gövde olarak gelir. Değiştirip yeniden gönderince yerinde güncellenir."));
                Inspector.Children.Add(Note("3. Bağla aracı (B): bir parçayı seçin, takılacağı yere tıklayın (başka bir parça, servo kolu, motor mili). Sağ tık menüsünde menteşe gibi hareketli bağlantılar var."));
                Inspector.Children.Add(Note("4. Kablo aracı (K) ile kendi kablolarınızı çekin; projelerin kabloları devreyi izler."));
                Inspector.Children.Add(Note("5. Çalıştırın: kartların yazılımı, devre ve mekanik birlikte, gerçek fizikle çalışır."));
                var go = new WrapPanel { Margin = new Thickness(0, 4, 0, 8) };
                go.Children.Add(Action("Parça sayfasına git", () => (Window.GetWindow(this) as MainWindow)?.Navigate("model")));
                go.Children.Add(Action("Devre'ye git", () => (Window.GetWindow(this) as MainWindow)?.Navigate("schematic")));
                Inspector.Children.Add(go);
                MontajSources(world);   // [assembly] which projects, how; the environment to try it in
            }
            else
            {
                Inspector.Children.Add(Caption("Nasıl kullanılır"));
            Inspector.Children.Add(Note("1. Soldaki paletten kartlarınızı, parçaları (servo, motor, pil, sensör, ekran…), mekanik gövdeleri veya kendi 3D modelinizi ekleyin."));
            Inspector.Children.Add(Note("2. Nesneleri sürükleyerek yerleştirin; Shift ile yükseltin, R ile döndürün."));
            Inspector.Children.Add(Note("3. Kablo aracı (K) ile iki pine tıklayın: kablolar gerçek bakır direnci taşır, aşırı akımda ısınıp yanar."));
            Inspector.Children.Add(Note("4. Bağla aracı (B) ile bir nesneyi servo koluna, motor miline veya başka bir gövdeye takın."));
            Inspector.Children.Add(Note("5. 'Dünyayı çalıştır': bütün kartların yazılımları, tüm devre ve hareketli parçalar birlikte çalışır."));
            }

            Inspector.Children.Add(Caption("Nesneler"));
            foreach (var o in world.Objects)
            {
                var id = o.Id;
                Inspector.Children.Add(Row(o.Name, KindText(o), () =>
                {
                    Scene.Select(id);
                    Scene.FrameSelected();
                }));
            }
        }

        private string KindText(WorldObject o)
        {
            switch (o.Kind)
            {
                case WorldObjectKind.Board:
                    var d = World?.FindDesign(o.DesignId);
                    return "Kart · " + (d?.Name ?? "?") + (d != null ? $" · {d.Package.Schematic.Parts.Count} parça" : string.Empty);
                case WorldObjectKind.Component:
                    var preset = o.PresetId != null ? Lib.FindPreset(o.PresetId) : null;
                    var def = o.PartId != null ? Lib.Find(o.PartId) : null;
                    return "Parça · " + (preset?.Name ?? def?.Name ?? o.PartId) + (def != null ? " · " + def.Category : string.Empty);
                case WorldObjectKind.Model:
                    return "3D model · " + (o.MeshName ?? "?") + " · " + o.Material;
                case WorldObjectKind.Empty:
                    return "Boş nesne · " + (World?.MountedOn(o.Id).Count ?? 0) + " alt nesne";   // [empty]
                default:
                    return ReadyKind(o) ?? DriveKind(o) ?? "Mekanik · " + o.Shape + " · " + o.Material;   // [objs] [drive]
            }
        }

        private FrameworkElement Labeled(string label, FrameworkElement control, string? robotValue = null)
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            // Labels wrap instead of being cut off ("Kilitlenme akımı (A)" no longer loses its unit).
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(118) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var caption = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("B.TextSecondary"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 6, 0), ToolTip = label };
            if (robotValue != null)
            {
                // [ui-gecersiz] changed in the world from its robot's: bold, dotted, the robot's value in the tip
                caption.FontWeight = FontWeights.SemiBold;
                caption.Foreground = (Brush)FindResource("B.Text");
                caption.TextDecorations = new TextDecorationCollection { new TextDecoration { Location = TextDecorationLocation.Underline, Pen = new Pen((Brush)FindResource("B.Accent"), 1) { DashStyle = DashStyles.Dot } } };
                caption.ToolTip = Shell.Lang.T($"Robotunda: {(robotValue.Length > 0 ? robotValue : "—")} · Robot kartındaki Kaynağa döndür geri alır");
            }

            grid.Children.Add(caption);
            Grid.SetColumn(control, 1);
            grid.Children.Add(control);
            return grid;
        }

        private FrameworkElement Vector3Row(string label, double a, double b, double c, Action<double, double, double> set, string format = "0.##")
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
            sp.Children.Add(new TextBlock { Text = label, Foreground = (Brush)FindResource("B.TextSecondary"), Margin = new Thickness(0, 0, 0, 3) });
            var grid = new UniformGrid { Columns = 3 };
            var exact = new[] { a, b, c };
            // a value that rounds to nothing reads 0, not "-0" (a part turned by a robot's placement, -1e-17 m)
            string Shown(double v) => v.ToString(format, CultureInfo.InvariantCulture) is { } s && s.StartsWith("-", StringComparison.Ordinal) && s.Trim('-', '0', '.') .Length == 0 ? s.Substring(1) : v.ToString(format, CultureInfo.InvariantCulture);
            // each box names its axis on hover too (the three read alike)
            var boxes = exact.Select((v, i) => new TextBox { Text = Shown(v), Margin = new Thickness(0, 0, 4, 0), HorizontalContentAlignment = HorizontalAlignment.Right, ToolTip = "XYZ"[i].ToString() }).ToArray();
            var shown = boxes.Select(x => x.Text).ToArray();
            void Apply()
            {
                var vals = new double[3];
                for (int i = 0; i < 3; i++)
                {
                    if (boxes[i].Text == shown[i])
                    {
                        vals[i] = exact[i];   // an untouched box keeps the exact value, not the rounded one it shows
                        continue;
                    }

                    if (!Theme.NumberCheck.TryTake(boxes[i], out vals[i])) return;   // [k10-k14] the reason under the box
                }

                if (Math.Abs(vals[0] - a) > 1e-9 || Math.Abs(vals[1] - b) > 1e-9 || Math.Abs(vals[2] - c) > 1e-9) set(vals[0], vals[1], vals[2]);
            }

            foreach (var box in boxes)
            {
                box.LostFocus += (_, _) => Apply();
                box.KeyDown += (_, e) =>
                {
                    if (e.Key == Key.Enter) Apply();
                };
                grid.Children.Add(box);
            }

            sp.Children.Add(grid);
            return sp;
        }

        /// <summary>
        /// [k25] While the world runs, where each of this object's sketches runs: the event log said it once at the start,
        /// the board's own inspector says it as long as it runs.
        /// </summary>
        private void SketchPlaceNotes(WorldObject o)
        {
            foreach (var (refDes, where) in _session.SketchPlaces(o.Id))
            {
                string text = where switch
                {
                    "sandbox" => "{0}: çizim korumalı alanda çalışıyor (kendi süreci; ağ, dosyalarınız ve öbür programlar ona kapalı)",
                    "process" => "{0}: çizim kendi sürecinde çalışıyor (bellek sınırı, alt süreç yok); korumalı alan bu bilgisayarda kurulamadı",
                    "emulator" => "{0}: çizim öykünücüde çalışıyor (çipin kendi komutları, uygulamanın kodu değil)",
                    _ => "{0}: çizim uygulamanın içinde çalışıyor ve uygulamanın yetkileriyle çalışır: yalnız güvendiğiniz kodu çalıştırın"
                };
                var note = Note(string.Format(System.Globalization.CultureInfo.InvariantCulture, text, refDes));
                if (where == "app") note.SetResourceReference(TextBlock.ForegroundProperty, "B.Warning");
                Inspector.Children.Add(note);
            }
        }

        private void BoardSection(WorldDocument world, WorldObject o)
        {
            var d = world.FindDesign(o.DesignId);
            if (d == null) return;
            Inspector.Children.Add(Action("Kartı düzenle (devre · PCB · kod)", () => EditBoard(o), "Kart kendi sekmesinde açılır; yaptığınız her değişiklik bu dünyadaki tüm kopyalarına işlenir.", primary: true));
            Inspector.Children.Add(Action("Kartın kodunu yaz", () =>
            {
                EditBoard(o);
                _main.Navigate("code");
            }));
            var fw = d.Package.Firmware;
            if (fw.Count > 0) Inspector.Children.Add(Note("Yazılım: " + string.Join(", ", fw.Select(f => f.BoardRefDes + " · " + f.FileName + (f.IsBuildCurrent ? " (derli)" : " (derlenmemiş)")))));
            int copies = world.Objects.Count(x => x.DesignId == d.Id);
            if (copies > 1) Inspector.Children.Add(Note($"Bu tasarımdan dünyada {copies} kart var; hepsi aynı devreyi paylaşır."));
            Inspector.Children.Add(Action("Ayrı proje dosyası olarak dışa aktar…", () =>
            {
                var dlg = new SaveFileDialog { Filter = RobotWin.Studio.Shell.Lang.Filter("RobotWin projesi (*.rwproj)|*.rwproj"), FileName = d.Name, DefaultExt = ".rwproj" };
                if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
                d.Package.Save(dlg.FileName);
                W.Status = "Kart dışa aktarıldı: " + Path.GetFileName(dlg.FileName);
            }));
        }

        /// <summary>
        /// [boards] Opens a board of the active world in the circuit, PCB and code pages: a board design directly, a plain
        /// Arduino / ESP32 component after turning it into a one-board design (its built-in program becomes editable code).
        /// </summary>
        public void OpenBoard(WorldObject o)
        {
            if (o.Kind == WorldObjectKind.Board)
            {
                EditBoard(o);
                return;
            }

            if (o.PartId != null && Lib.Find(o.PartId)?.Symbol == SymbolKind.Board) ConvertToBoard(o);
        }

        private void EditBoard(WorldObject o)
        {
            var worldDoc = W.ActiveDocument;
            var d = World?.FindDesign(o.DesignId);
            if (d == null || worldDoc.Kind != DocumentKind.World) return;
            if (World!.IsAssembly && d.Package.Schematic.ProjectId is { Length: > 0 } pid)
            {
                // [assembly] A Montaj's board is its project: edit the project; the Montaj takes the changes when opened.
                var project = W.Documents.FirstOrDefault(x => x.Kind == DocumentKind.Design && !x.IsEmbedded && x.Package.Schematic.ProjectId == pid);
                var src = World.SourceOf(pid);
                if (project == null && src?.Path != null && System.IO.File.Exists(src.Path))
                {
                    W.Open(src.Path);
                    project = W.Documents.FirstOrDefault(x => x.Kind == DocumentKind.Design && x.Package.Schematic.ProjectId == pid);
                }

                if (project != null)
                {
                    W.Activate(project);
                    _main.Navigate("schematic");
                    W.Status = $"'{d.Name}' projesi açıldı: değişiklikler Montaj'a, Montaj açılınca gelir";
                    return;
                }
            }

            W.EditWorldDesign(worldDoc, d);
            _main.Navigate("schematic");
        }

        private void ComponentSection(WorldObject o)
        {
            var def = o.PartId != null ? Lib.Find(o.PartId) : null;
            if (def == null) return;
            var preset = o.PresetId != null ? Lib.FindPreset(o.PresetId) : null;
            var resolved = Lib.ResolveParameters(def, preset, o.Parameters);
            Inspector.Children.Add(Caption("Parametreler"));
            foreach (var p in def.Parameters)
            {
                // [uncluttered] a setting that only matters while another is on (the OPC UA port while OPC UA is on)
                if (p.ShownWhen is { } when)
                {
                    string other = resolved.TryGetValue(when.Key, out var ov) ? ov : def.Parameters.FirstOrDefault(x => x.Key == when.Key)?.DefaultValue ?? string.Empty;
                    if (other.Trim() != when.Value) continue;
                }

                string current = resolved.TryGetValue(p.Key, out var v) ? v : p.DefaultValue;
                string key = p.Key;
                FrameworkElement editor;
                if (p.IsYesNo)
                {
                    // [ui-anahtar] a yes/no setting is a switch, not a list reading "false" and "true"
                    var sw = new CheckBox { IsChecked = current.Trim().Equals("true", StringComparison.OrdinalIgnoreCase), Style = (Style)FindResource("Switch"), VerticalAlignment = VerticalAlignment.Center };
                    sw.Click += (_, _) =>
                    {
                        string c = sw.IsChecked == true ? "true" : "false";
                        if (!c.Equals(current, StringComparison.OrdinalIgnoreCase)) Edit(p.Label + " değişti", () => o.Parameters[key] = c);
                    };
                    editor = sw;
                }
                else if (p.Choices != null && Theme.Segmented.Suits(p.Choices.Select(Shell.Lang.ChoiceText).ToList()))
                {
                    // [ui-segment] two or three short choices side by side, not behind a drop-down
                    var seg = new Theme.Segmented(p.Choices.Select(c => (c, Shell.Lang.ChoiceText(c))), current);
                    seg.Changed += c =>
                    {
                        if (c != current) Edit(p.Label + " değişti", () => o.Parameters[key] = c);
                    };
                    editor = seg;
                }
                else if (p.Choices != null && p.Choices.Length > 0)
                {
                    var cb = new ComboBox();
                    foreach (var c in p.Choices) cb.Items.Add(new ComboBoxItem { Content = Shell.Lang.ChoiceText(c), Tag = c, IsSelected = c == current });   // [lang] the value in Tag
                    cb.SelectionChanged += (_, _) =>
                    {
                        if (cb.SelectedItem is ComboBoxItem it && it.Tag is string c && c != current) Edit(p.Label + " değişti", () => o.Parameters[key] = c);
                    };
                    editor = cb;
                }
                else
                {
                    var tb = new TextBox { Text = current, ToolTip = string.IsNullOrEmpty(p.Unit) ? null : p.Unit };
                    tb.LostFocus += (_, _) =>
                    {
                        if (tb.Text != current) Edit(p.Label + " değişti", () => o.Parameters[key] = tb.Text);
                    };
                    editor = tb;
                }

                string? robotValue = o.RobotBase is { } robotBase && o.Parameters.ContainsKey(key)
                                     && !string.Equals(robotBase.TryGetValue("param:" + key, out var rb) ? rb : string.Empty, o.Parameters[key], StringComparison.Ordinal)
                    ? RobotValue(o, "param:" + key, rb ?? string.Empty) : null;   // [ui-gecersiz]
                Inspector.Children.Add(Labeled(p.Label + (string.IsNullOrEmpty(p.Unit) ? string.Empty : $" ({p.Unit})"), editor, robotValue));
            }

            if (def.Symbol == SymbolKind.Board)
            {
                Inspector.Children.Add(Note("Bu kart tek parça olarak duruyor. Kodunu yazmak ve üstüne devre eklemek için kart tasarımına dönüştürün."));
                Inspector.Children.Add(Action("Kart tasarımına dönüştür ve kodunu aç", () => ConvertToBoard(o), primary: true));
            }
        }

        /// <summary>A free-standing Arduino/ESP32 becomes a one-part design that can carry code and extra circuitry.</summary>
        private void ConvertToBoard(WorldObject o)
        {
            var world = World!;
            var def = Lib.Find(o.PartId!)!;
            var pkg = new ProjectPackage { Schematic = new Schematic { Title = o.Name } };
            var part = pkg.Schematic.AddPart(Lib, o.PresetId ?? o.PartId!, new GridPoint(0, 0));
            foreach (var kv in o.Parameters) part.Parameters[kv.Key] = kv.Value;
            Edit($"{o.Name} kart tasarımına dönüştü", () =>
            {
                var d = world.AddDesign(pkg);
                // Cables keep working: "D9" on the component becomes "U1.D9" on the board.
                foreach (var c in world.Cables)
                {
                    if (c.A.ObjectId == o.Id) c.A.Pin = part.RefDes + "." + c.A.Pin;
                    if (c.B.ObjectId == o.Id) c.B.Pin = part.RefDes + "." + c.B.Pin;
                }

                o.Kind = WorldObjectKind.Board;
                o.DesignId = d.Id;
                o.PartId = null;
                o.PresetId = null;
                o.Material = "FR4";
            });
            EditBoard(o);
            _main.Navigate("code");
        }

        private void PortSection(WorldDocument world, WorldObject o)
        {
            if (Scene.PortOf(o.Id) is not { } pf) return;
            var attached = world.Joints.Where(j => j.ObjectB == o.Id && j.PortB == pf.Name).Select(j => world.Find(j.ObjectA)?.Name).Where(n => n != null).ToList();
            Inspector.Children.Add(Caption(pf.Label));
            Inspector.Children.Add(Note(attached.Count == 0
                ? $"{pf.Label} boşta. Bir kolu, tekerleği veya başka bir parçayı buraya takmak için o parçayı seçin, Bağla aracıyla bu nesneyi tıklayın."
                : $"{pf.Label} üzerinde takılı: {string.Join(", ", attached)} — simülasyonda birlikte dönerler."));   // no suffix to fit the label ("kolu" takes "-na", "mili" "-ne")
        }

        private void CablesSection(WorldDocument world, WorldObject o)
        {
            var cables = world.Cables.Where(c => c.A.ObjectId == o.Id || c.B.ObjectId == o.Id).ToList();
            var pins = Scene.PinsOf(o.Id);
            Inspector.Children.Add(Caption($"Kablolar ({cables.Count}) · {pins.Count} bağlanabilir pin"));
            if (cables.Count == 0)
            {
                Inspector.Children.Add(Note(pins.Count == 0 ? "Bu nesnede elektrik bağlantısı yok." : "Pinleri bağlamak için Kablo aracını (K) seçin, sarı noktalara tıklayın."));
                return;
            }

            foreach (var c in cables)
            {
                bool isA = c.A.ObjectId == o.Id;
                var mine = isA ? c.A : c.B;
                var other = isA ? c.B : c.A;
                var otherObj = world.Find(other.ObjectId);
                var grid = new Grid { Margin = new Thickness(0, 0, 0, 4) };
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var sp = new StackPanel();
                var dot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 0, 6, 0) };
                try
                {
                    dot.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c.Color));
                }
                catch (FormatException)
                {
                    dot.Fill = Brushes.Orange;   // [palette] a cable's insulation when its colour cannot be read
                }

                var line = new StackPanel { Orientation = Orientation.Horizontal };
                line.Children.Add(dot);
                line.Children.Add(new TextBlock { Text = $"{mine.Pin} → {otherObj?.Name} {other.Pin}", TextTrimming = TextTrimming.CharacterEllipsis });
                sp.Children.Add(line);
                var (span, len, verdict, bad) = CableFit(c);
                double drop = CableDrop(c);
                // [baglantilar] while it runs, the current the cable carries (its drop over its resistance)
                double ohm = drop > 0 ? _session.CableElectrical(c).Resistance : 0;
                string current = ohm > 1e-9 ? $" · akım {SiValue.Format(drop / ohm, "A")}" : string.Empty;
                sp.Children.Add(new TextBlock
                {
                    Text = $"AWG {c.Awg:0} · {len * 100:0} cm (uçlar arası {span * 100:0} cm, {verdict}) · {WorldCable.Resistance(c.Awg, len) * 1000:0.#} mΩ"
                        + (drop > 0 ? $" · düşüm {SiValue.Format(drop, "V")}{current}" : string.Empty) + $" · en çok {WorldCable.Ampacity(c.Awg):0.#} A",
                    Style = (Style)FindResource("Text.Caption"),
                    TextWrapping = TextWrapping.Wrap
                });
                if (bad) ((TextBlock)sp.Children[sp.Children.Count - 1]).Foreground = DangerBrush;
                // [baglantilar] a click on the row shows the cable in the scene
                string cableId = c.Id;
                sp.Background = Brushes.Transparent;
                sp.Cursor = Cursors.Hand;
                sp.ToolTip = Shell.Lang.T("Tıklayın: kablo sahnede vurgulanır");
                sp.MouseLeftButtonUp += (_, _) => Scene.SelectCable(cableId);
                grid.Children.Add(sp);
                var awg = new ComboBox { Width = 64, Margin = new Thickness(4, 0, 4, 0), ToolTip = "Kablo kesiti (AWG)" };
                foreach (var g in new[] { 30, 28, 26, 24, 22, 20, 18, 16, 14, 12 }) awg.Items.Add(new ComboBoxItem { Content = g.ToString(CultureInfo.InvariantCulture), Tag = (double)g, IsSelected = Math.Abs(g - c.Awg) < 0.5 });
                var cable = c;
                awg.SelectionChanged += (_, _) =>
                {
                    if (awg.SelectedItem is ComboBoxItem it && Math.Abs((double)it.Tag - cable.Awg) > 0.1) Edit("Kablo kesiti değişti", () => cable.Awg = (double)it.Tag);
                };
                var sizes = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                sizes.Children.Add(awg);
                sizes.Children.Add(JumperLengthBox(cable));
                Grid.SetColumn(sizes, 1);
                grid.Children.Add(sizes);
                var del = new Button { Style = (Style)FindResource("Btn.Icon"), Width = 26, Height = 26, ToolTip = "Kabloyu sök", Content = new Theme.Icon { Data = (Geometry)FindResource("I.Delete"), Size = 13 } };
                del.Click += (_, _) => Edit("Kablo söküldü", () => world.Cables.Remove(cable));
                Grid.SetColumn(del, 2);
                grid.Children.Add(del);
                Inspector.Children.Add(grid);
            }
        }

        private void JointsSection(WorldDocument world, WorldObject o)
        {
            var joints = world.Joints.Where(j => j.ObjectA == o.Id || j.ObjectB == o.Id).ToList();
            Inspector.Children.Add(Caption($"Mekanik bağlantılar ({joints.Count})"));
            var couplings = new HashSet<WorldCoupling>();
            foreach (var j in joints)
            {
                var other = world.Find(j.ObjectA == o.Id ? j.ObjectB : j.ObjectA);
                string kind = j.Kind switch
                {
                    WorldJointKind.Hinge => "menteşe",
                    WorldJointKind.Slider => "kızak",
                    WorldJointKind.Character => "karakter",
                    WorldJointKind.Configurable => "yapılandırılabilir",
                    _ => "sabit"
                };
                string port = j.ObjectA == o.Id && !string.IsNullOrEmpty(j.PortB) ? (Scene.PortOf(j.ObjectB!)?.Label ?? j.PortB) : string.Empty;
                var grid = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                var joint = j;
                var del = new Button { Style = (Style)FindResource("Btn.Icon"), Width = 26, Height = 26, ToolTip = "Bağlantıyı çöz", Content = new Theme.Icon { Data = (Geometry)FindResource("I.Delete"), Size = 13 } };
                del.Click += (_, _) => Edit("Bağlantı çözüldü", () =>
                {
                    world.Joints.Remove(joint);
                    world.PruneCouplings();   // [couple] its gears go with it
                });
                DockPanel.SetDock(del, Dock.Right);
                grid.Children.Add(del);
                grid.Children.Add(new TextBlock
                {
                    Text = (j.ObjectA == o.Id ? "→ " : "← ") + (other?.Name ?? "zemin") + (port.Length > 0 ? " · " + port : string.Empty) + " (" + kind + ")",
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    FontWeight = Scene.HighlightedJoint == j.Id ? FontWeights.SemiBold : FontWeights.Normal,
                });
                // [baglantilar] a click on the row shows the joint in the scene (again: hides it)
                grid.Background = Brushes.Transparent;
                grid.Cursor = Cursors.Hand;
                grid.ToolTip = Shell.Lang.T("Tıklayın: bağlantı sahnede vurgulanır (noktası, ekseni ve öteki parça)");
                grid.MouseLeftButtonUp += (_, _) =>   // the remove button handles its own click
                {
                    Scene.HighlightJoint(Scene.HighlightedJoint == joint.Id ? null : joint.Id);
                    BuildInspector();
                };
                Inspector.Children.Add(grid);
                if (j.Kind == WorldJointKind.Fixed && string.IsNullOrEmpty(j.PortB)) FasteningRow(j);   // [fasten] Pages/WorldPage.Surface.cs
                if (j.Driven && j.ObjectA == o.Id) DriveRow(j);   // [drive] an imported robot's axis
                if (j.Axial && j.ObjectA == o.Id) CouplingRows(world, j, couplings);   // [couple] Pages/WorldPage.Couplings.cs
                if (j.SixAxis && j.ObjectA == o.Id) SixAxisRows(j);   // [d6] Pages/WorldPage.SixAxis.cs
                if (j.Sprung && j.ObjectA == o.Id) SpringRows(j);   // [spring] Pages/WorldPage.Couplings.cs
                if (j.Bearing != null && j.ObjectA == o.Id) BearingRows(j);   // [bearing] Pages/WorldPage.Couplings.cs
                if (j.ObjectA == o.Id && j.MimicOf == null) JointLimitRows(j);   // [break] limits, break force and torque (Pages/WorldPage.JointLimits.cs)
            }

            Inspector.Children.Add(Action("Başka bir nesneye bağla (B)", () => SetTool(WorldTool.Joint)));
        }

        /// <summary>
        /// [drive] The motor of a hinge or slider (an imported robot's axis): where it holds the part (° or mm) or how fast it
        /// turns it; while running the motor follows at once, stopped it is the part's starting command.
        /// </summary>
        private void DriveRow(WorldJoint j)
        {
            bool hinge = j.Kind == WorldJointKind.Hinge, speed = j.Drive == WorldJoint.DriveSpeedMode;
            double scale = hinge ? 1 : 1000;   // a slider's travel and speed in mm
            string unit = speed ? (hinge ? "°/s" : "mm/s") : hinge ? "°" : "mm";
            double min = double.MinValue, max = double.MaxValue;
            if (!speed && j.Lower is { } lo && j.Upper is { } hi)
            {
                min = lo * scale;
                max = hi * scale;
            }

            if (j.MimicOf != null)
            {
                // [urdf] A mimic joint follows its master: it has no target of its own.
                var master = World?.Joints.FirstOrDefault(x => x.Id == j.MimicOf);
                string factor = j.MimicFactor is { } f ? $" × {f.ToString("0.###", CultureInfo.InvariantCulture)}" : string.Empty;
                string offset = j.MimicOffset != 0 ? $" + {(j.MimicOffset * (hinge ? 180 / Math.PI : 1000)).ToString("0.##", CultureInfo.InvariantCulture)} {(hinge ? "°" : "mm")}" : string.Empty;
                Inspector.Children.Add(Note("İzlediği eklem: " + (master?.RosName ?? j.MimicOf) + factor + offset));
                return;
            }

            string label = (speed ? "Motor hızı" : "Motor hedefi") + " (" + unit + ")";
            Inspector.Children.Add(NumberField(label, j.DriveTarget * scale, v =>
            {
                double value = v / scale;
                Edit("Motor hedefi değişti", () => j.DriveTarget = value);
                _session.Physics?.SetJointTarget(j.Id, value);   // a running world: at once
            }, min, max, "0.#"));
            string force = j.DriveForce > 0 ? j.DriveForce.ToString("0.#", CultureInfo.InvariantCulture) + (hinge ? " N·m" : " N") : (hinge ? "10 N·m" : "200 N");
            Inspector.Children.Add(new TextBlock
            {
                Text = "Tork sınırı " + force + (min > double.MinValue ? $" · aralık {min:0.#} … {max:0.#} {unit}" : string.Empty),
                Foreground = (Brush)FindResource("B.TextSecondary"),
                FontSize = (double)FindResource("T.Caption"),
                Margin = new Thickness(0, 0, 0, 6)
            });
        }

        private TextBlock? _live;

        private void LiveSection(WorldObject o)
        {
            RealValuesSection(o);
            Inspector.Children.Add(Caption("Canlı ölçüm"));
            _live = new TextBlock { FontFamily = (FontFamily)FindResource("F.Mono"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("B.TextSecondary") };
            Inspector.Children.Add(_live);
            UpdateLive();
        }

        private void UpdateLive()
        {
            if (_live == null) return;
            var world = World;
            var o = world?.Find(Scene.Selected);
            if (o == null || _session.State == SimState.Stopped || _session.Circuit == null)
            {
                _live.Text = "Simülasyon çalışırken burada sıcaklık, akım, açı ve gerilimler görünür.";
                return;
            }

            var lines = new List<string>();
            double t = _session.Temperature(o);
            if (!double.IsNaN(t)) lines.Add($"En sıcak parça : {t:0.0} °C");
            if (_session.Physics is { } ph && ph.MaterialOf(o.Id) is { } mat)   // [thermal]
            {
                double tb = ph.TemperatureOf(o.Id);
                // Two shapes, not one with an optional tail: a pattern with two holes side by side cut "%100" into "10" and "0".
                double stiff = mat.ModulusFactor(tb) * 100;
                lines.Add(double.IsNaN(mat.GlassTransition)
                    ? $"Gövde sıcaklığı: {tb:0.0} °C · {mat.Name}: {ph.MaterialStateOf(o.Id)} (sertlik %{stiff:0})"
                    : $"Gövde sıcaklığı: {tb:0.0} °C · {mat.Name}: {ph.MaterialStateOf(o.Id)} (sertlik %{stiff:0}, camsı geçiş {mat.GlassTransition:0} °C)");
                double q = ph.HeatOf(o.Id);
                if (q > 0.001) lines.Add($"Üretilen ısı   : {SiValue.Format(q, "W")}");
            }
            if (_session.FaultOf(o.Id) is { } fault) lines.Add($"DURUM          : ARIZALI · {fault.AreaName}: {fault.Message}");   // [u8]
            if (o.Kind == WorldObjectKind.Component)
            {
                var r = _session.Circuit.ComponentRef(o.Id);
                foreach (var d in r != null ? _session.Circuit.Compiled.DevicesOf(r) : Array.Empty<RobotTwin.CoreSim.Analog.AnalogDevice>())
                {
                    switch (d)
                    {
                        case Servo s:
                            lines.Add($"Servo açısı    : {s.AngleDeg:0.0}° (hedef {(double.IsNaN(s.TargetAngleDeg) ? "—" : s.TargetAngleDeg.ToString("0.0", CultureInfo.InvariantCulture) + "°")})");
                            lines.Add($"Darbe          : {s.PulseWidth * 1e6:0} µs · akım {s.SupplyCurrent * 1000:0} mA");
                            break;
                        case DcMotor m:
                            lines.Add($"Motor          : {m.OutputRpm:0} rpm · {m.Current * 1000:0} mA · {m.Voltage:0.00} V");
                            lines.Add($"Tork (çıkış)   : {m.OutputTorque * 100:0.00} N·cm · sargı {m.Thermal.TemperatureC:0} °C");
                            break;
                    }
                }
            }

            ReadyLive(o, lines);   // [objs] propeller thrust, roller load, light flux
            WingLive(o, lines);   // [linkage] deflection, lift, pushrod and servo load (Pages/WorldPage.Wings.cs)
            CouplingLive(o, lines);   // [couple] gear, belt and screw loads (Pages/WorldPage.Couplings.cs)
            foreach (var pin in Scene.PinsOf(o.Id).Take(16))
            {
                double v = _session.Voltage(new CableEnd { ObjectId = o.Id, Pin = pin.Pin });
                if (!double.IsNaN(v)) lines.Add($"{pin.Pin,-14} : {SiValue.Format(v, "V")}");
            }

            _live.Text = Shell.Lang.T(string.Join("\n", lines));   // [lang] line by line
        }

        private double EstimateMass(WorldDocument world, WorldObject o)
        {
            if (o.MassKg is { } m) return m * 1000;
            double density = RobotTwin.CoreSim.Mechanics.MechatronicSystem.DensityOf(o.Material == "KAUÇUK" ? "ABS" : o.Material) * Math.Max(0.05, o.Infill);
            switch (o.Kind)
            {
                case WorldObjectKind.Body:
                    double v = o.Shape switch
                    {
                        "cylinder" => Math.PI * o.SizeX * o.SizeX / 4 * o.SizeZ,
                        "wheel" => Math.PI * o.SizeX * o.SizeX / 4 * o.SizeZ * 0.55,
                        "sphere" => Math.PI / 6 * o.SizeX * o.SizeX * o.SizeX,
                        _ => RobotTwin.CoreSim.Sandbox.WorldPhysics.MaterialVolume(o)   // [shell] hollow bodies weigh their walls
                    };
                    return v * density * 1000;
                case WorldObjectKind.Model when o.Mesh != null:
                    try
                    {
                        var mesh = MeshModel.FromEmbedded(o.Mesh);
                        return Math.Abs(RobotTwin.CoreSim.Mechanics.MassProperties.FromMesh(mesh, density).Mass) * 1000;
                    }
                    catch (FormatException)
                    {
                        return 0;
                    }

                case WorldObjectKind.Component:
                    return AssemblyEstimates.ComponentMass(o) * 1000;
                case WorldObjectKind.Board:
                    var b = world.FindDesign(o.DesignId)?.Package.Schematic.Board;
                    double area = b != null ? b.Width * b.Height * 1e-6 : 0.003;
                    return (area * 0.0016 * 1850 + (world.FindDesign(o.DesignId)?.Package.Schematic.Parts.Count ?? 0) * 0.0008) * 1000;
                default:
                    return 0;
            }
        }

        // ================================================================ toolbar

        private void OnTool(object sender, RoutedEventArgs e)
        {
            var tool = (string)((FrameworkElement)sender).Tag switch { "Cable" => WorldTool.Cable, "Joint" => WorldTool.Joint, "Mate" => WorldTool.Mate, _ => WorldTool.Select };
            SetTool(tool);
        }

        private void SetTool(WorldTool tool)
        {
            Scene.Tool = tool;
            ToolSelect.IsChecked = tool == WorldTool.Select;
            ToolCable.IsChecked = tool is WorldTool.Cable or WorldTool.Joint or WorldTool.Mate;   // [toolbar] the connect group
            if (tool is WorldTool.Cable or WorldTool.Joint or WorldTool.Mate) Theme.ToolFlyout.Select(ToolCable, tool.ToString());
            if (tool != WorldTool.Mate)
            {
                _mateFirst = null;   // [mate] a half-made pair is dropped
                _matePending = null;   // [mate-adv] and a symmetric or width mate waiting for its plane or faces
            }
            if (tool == WorldTool.Joint && Scene.Selected == null) W.Status = "Önce takılacak nesneyi seçin, sonra takılacağı yeri tıklayın";
        }

        private void OnRotate(object sender, RoutedEventArgs e) => Rotate(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -RotateStepNow : RotateStepNow);

        /// <summary>[grid] The rotate step of the Grid and Snap window (15° when it is 0).</summary>
        private double RotateStepNow => Scene.RotateStep > 0 ? Scene.RotateStep : 15;

        private void Rotate(double degrees)
        {
            var o = World?.Find(Scene.Selected);
            if (o == null) return;
            int mounted = World!.MountedOn(o.Id).Count;
            Edit(mounted > 0 ? $"{o.Name} ve üstündeki {mounted} parça döndürüldü" : $"{o.Name} döndürüldü", () => World.RotateAssembly(o, degrees));
        }

        private void OnDuplicate(object sender, RoutedEventArgs e) => Duplicate();

        private void Duplicate()
        {
            var world = World;
            var o = world?.Find(Scene.Selected);
            if (world == null || o == null) return;
            // [hierarchy] with what is mounted on it, the joints, cables and mates among them; [multiselect] the whole selection
            var ids = SelectionIds();
            var fragment = WorldFragment.Take(world, ids);
            List<WorldObject> copies = new List<WorldObject>();
            Edit(ids.Count > 1 ? $"{ids.Count} nesne çoğaltıldı" : $"{o.Name} çoğaltıldı", () => copies = fragment.PasteInto(world, new RobotTwin.CoreSim.Mechanics.Vec3(0.05, 0, 0)).ToList());
            if (copies.Count > 0) Scene.SelectMany(copies.Select(c => c.Id).ToList());
        }

        private void OnDelete(object sender, RoutedEventArgs e) => Delete();

        private void Delete()
        {
            var world = World;
            var o = world?.Find(Scene.Selected);
            if (world == null || o == null) return;
            var ids = SelectionIds();
            if (ids.Count > 1)
            {
                // [multiselect] every selected one that may go (a locked one stays), with what is mounted on it
                var gone = ids.Where(id => world.Find(id) is { } x && !DeleteBlocked(x)).ToList();
                if (gone.Count == 0) return;
                Edit($"{gone.Count} nesne silindi", () => WorldFragment.RemoveFrom(world, gone));
                Scene.Select(null);
                return;
            }

            if (DeleteBlocked(o)) return; // [terrain] locked
            int mounted = world.MountedOn(o.Id).Count;
            // [hierarchy] as Unity: what is mounted on it goes with it (the menu also deletes it alone)
            Edit(mounted > 0 ? $"{o.Name} ve takılı {mounted} parça silindi" : $"{o.Name} silindi", () => WorldFragment.RemoveFrom(world, new[] { o.Id }));
            Scene.Select(null);
        }

        private void OnUndo(object sender, RoutedEventArgs e)
        {
            if (!TerrainUndoRedo(false)) W.Undo(); // [terrain] terrain strokes in the Arazi tab
        }

        private void OnRedo(object sender, RoutedEventArgs e)
        {
            if (!TerrainUndoRedo(true)) W.Redo(); // [terrain]
        }

        private void OnTop(object sender, RoutedEventArgs e) => Scene.TopView();

        private void OnFollow(object sender, RoutedEventArgs e)
        {
            Scene.Follow = FollowToggle.IsChecked == true;
            W.Status = Scene.Follow ? "Kamera seçili nesneyi takip ediyor" : "Kamera takibi kapalı";
        }

        private void OnFit(object sender, RoutedEventArgs e) => Scene.FrameAll();

        private void OnKeys(object sender, KeyEventArgs e)
        {
            if (e.OriginalSource is TextBox) return;
            if (TerrainKeys(e)) // [terrain] Arazi tab keys
            {
                e.Handled = true;
                return;
            }

            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            var mods = Keyboard.Modifiers;
            // [keys] a key the user moved a tool to becomes the tool's own key; the tool's old key does nothing
            if (!Shell.Shortcuts.Translate(Shell.PageShortcuts.World, ref key, ref mods))
            {
                e.Handled = true;
                return;
            }

            bool ctrl = mods.HasFlag(ModifierKeys.Control);
            switch (key)
            {
                case Key.Delete:
                    Delete();
                    break;
                case Key.N when mods == (ModifierKeys.Control | ModifierKeys.Alt):   // [empty] Unity's Create Empty (Ctrl+Shift+N is New world here)
                    CreateEmpty();
                    break;
                case Key.N when mods == (ModifierKeys.Alt | ModifierKeys.Shift):   // [empty] Create Empty Child
                    CreateEmptyChild();
                    break;
                case Key.G when mods == (ModifierKeys.Control | ModifierKeys.Shift):   // [empty] Create Empty Parent
                    CreateEmptyParent();
                    break;
                case Key.A when mods == ModifierKeys.Control:   // [multiselect] Unity's Select All
                    SelectAllObjects();
                    break;
                case Key.I when mods == ModifierKeys.Control:   // [multiselect] Unity's Select Invert
                    InvertSelection();
                    break;
                case Key.C when mods == ModifierKeys.None && Scene.Tool == RobotWin.Studio.World.WorldTool.Select && !Scene.TapeBrushOn:   // [fir-secim] the selection brush
                    Scene.SelectBrushOn = !Scene.SelectBrushOn;
                    break;
                case Key.OemOpenBrackets when Scene.SelectBrushOn:   // [fir-secim] the selection brush's size, as the others'
                case Key.OemCloseBrackets when Scene.SelectBrushOn:
                    Scene.SelectBrushRadius = Math.Max(8, Math.Min(300, Scene.SelectBrushRadius * (e.Key == Key.OemOpenBrackets ? 1 / 1.25 : 1.25)));
                    Scene.SelectBrushOn = true;   // the circle and the hint again, at the new size
                    break;
                case Key.OemOpenBrackets when Scene.HeatBrushOn:   // [fir-isi] the heat brush's size, as the others'
                case Key.OemCloseBrackets when Scene.HeatBrushOn:
                    Scene.HeatBrushRadius = Math.Max(8, Math.Min(300, Scene.HeatBrushRadius * (e.Key == Key.OemOpenBrackets ? 1 / 1.25 : 1.25)));
                    Scene.HeatBrushOn = true;   // the circle and the hint again, at the new size
                    break;
                case Key.OemOpenBrackets when Scene.TapeBrushOn:   // [fir-ortak] the track brush's width, as the terrain brush's radius
                case Key.OemCloseBrackets when Scene.TapeBrushOn:
                    Scene.TapeWidth = Math.Max(0.005, Math.Min(0.1, Scene.TapeWidth * (e.Key == Key.OemOpenBrackets ? 1 / 1.25 : 1.25)));
                    Scene.TapeBrushOn = true;   // the hint again, with the new width
                    W.Status = Shell.Lang.T($"Pist fırçası: {Scene.TapeWidth * 1000:0} mm bant");
                    break;
                case Key.A when mods == ModifierKeys.Shift:   // [men-bos] the Add menu, searched by typing
                    ShowAddSearch();
                    break;
                case Key.A when mods == (ModifierKeys.Alt | ModifierKeys.Shift):   // [active] Unity's Toggle Active State
                    ToggleActive(World?.Find(Scene.Selected));
                    break;
                case Key.E when ctrl:   // the 15° turn (R is Unity's scale handle now)
                    Rotate(mods.HasFlag(ModifierKeys.Shift) ? -RotateStepNow : RotateStepNow);
                    break;
                case Key.W when !ctrl:   // [gizmo] Unity's handles
                    PickGizmo(GizmoMode.Move);
                    break;
                case Key.E:
                    PickGizmo(GizmoMode.Rotate);
                    break;
                case Key.R when !ctrl:
                    PickGizmo(GizmoMode.Scale);
                    break;
                case Key.Q when !ctrl:
                    PickGizmo(GizmoMode.None);
                    break;
                case Key.D when ctrl:
                    Duplicate();
                    break;
                case Key.C when ctrl:   // [hierarchy] the clipboard
                    CopySelection();
                    break;
                case Key.X when ctrl:
                    CutSelection();
                    break;
                case Key.V when ctrl:
                    PasteClipboard(mods.HasFlag(ModifierKeys.Shift));
                    break;
                case Key.F2:
                    StartRename(Scene.Selected);
                    break;
                case Key.F when ctrl && mods.HasFlag(ModifierKeys.Alt):
                    MoveToView();
                    break;
                case Key.F when ctrl && mods.HasFlag(ModifierKeys.Shift):   // [align-view] Unity's Align With View
                    AlignWithView();
                    break;
                case Key.Z when mods == ModifierKeys.None && !e.IsRepeat:   // [men-pasta] held: the view and tool pie round the pointer
                    OpenViewPie();
                    break;
                case Key.Z when ctrl:
                    W.Undo();
                    break;
                case Key.Y when ctrl:
                    W.Redo();
                    break;
                case Key.Y:
                    PickGizmo(GizmoMode.All);
                    break;
                case Key.T when !ctrl:   // [rect] Unity's Rect Tool
                    PickGizmo(GizmoMode.Rect);
                    break;
                case Key.F when mods == ModifierKeys.Shift:   // Unity's Shift+F: the camera keeps the selection framed
                    FollowToggle.IsChecked = FollowToggle.IsChecked != true;
                    OnFollow(this, new RoutedEventArgs());
                    break;
                case Key.K:
                    SetTool(WorldTool.Cable);
                    break;
                case Key.B:
                    SetTool(WorldTool.Joint);
                    break;
                case Key.H when !ctrl:
                    SetTool(WorldTool.Mate);
                    break;
                case Key.Escape:
                    if (_pie?.IsOpen == true)
                    {
                        _pie.Close(false);   // [men-pasta] Esc closes the pie, nothing else
                        break;
                    }

                    Scene.CancelTool();
                    SetTool(WorldTool.Select);
                    break;
                case Key.F when !ctrl:
                    if (Scene.Selected != null) Scene.FrameSelected();
                    else Scene.FrameAll();
                    break;
                case Key.Oem3 when !ctrl:   // [overlays] Unity's ` : the overlay menu
                    ShowOverlayMenu(OverlayButton);
                    break;
                case Key.R when ctrl:
                    OnRecord(this, new RoutedEventArgs());
                    break;
                case Key.F5:
                    if (mods.HasFlag(ModifierKeys.Shift)) StopSimulation();
                    else if (ctrl) OpenAnalysis();
                    else Run();
                    break;
                default:
                    return;
            }

            e.Handled = true;
        }

        // ================================================================ simulation

        private void OnRun(object sender, RoutedEventArgs e) => Run();

        /// <summary>Parts of the active world that start inside each other (for --overlap-report and checks).</summary>
        public System.Collections.Generic.IReadOnlyList<string> OverlapReport()
        {
            var world = World;
            if (world == null) return System.Array.Empty<string>();
            var physics = RobotTwin.CoreSim.Sandbox.WorldPhysics.Build(world, Scene.GeometryOf, null);
            var lines = physics.FindInterpenetrations(0.001).Select(o => $"{world.Find(o.A)?.Name ?? o.A} ↔ {world.Find(o.B)?.Name ?? o.B}: {o.Depth * 1000:F1} mm").ToList();
            lines.AddRange(physics.JoinedOverlaps().Select(i => "bağlı: " + i.Message));   // [audit]
            // [shell] fit problems, and where each part of a shelled world really is (pose, collision box)
            lines.AddRange(physics.ShellFit(world).Select(i => "sığma: " + i.Message));
            if (world.Objects.Any(RobotTwin.CoreSim.Sandbox.WorldPhysics.IsShell))
                foreach (var o in world.Objects)
                {
                    var g = Scene.GeometryOf(o);
                    var at = physics.PoseOf(o.Id)?.Position;
                    lines.Add(FormattableString.Invariant($"geo {o.Name}: poz ({o.Pose.X * 1000:F1}, {o.Pose.Y * 1000:F1}, {o.Pose.Z * 1000:F1}) dön ({o.Pose.Roll:F0}, {o.Pose.Pitch:F0}, {o.Pose.Yaw:F0}) kutu [{g.Min.X * 1000:F1}..{g.Max.X * 1000:F1}, {g.Min.Y * 1000:F1}..{g.Max.Y * 1000:F1}, {g.Min.Z * 1000:F1}..{g.Max.Z * 1000:F1}] gövde {(at is { } a ? FormattableString.Invariant($"({a.X * 1000:F1}, {a.Y * 1000:F1}, {a.Z * 1000:F1})") : "-")}"));
                }

            return lines;
        }

        /// <summary>Run / pause / resume the world simulation (menu bar).</summary>
        public void ToggleRun() => Run();

        /// <summary>[code] Starts the world from the beginning (new code was written to one of its boards).</summary>
        public void RestartSimulation()
        {
            if (_session.State != Simulation.SimState.Stopped) StopSimulation();
            Run();
        }

        /// <summary>The running world's event log (--lang-missing checks every entry, shown or not).</summary>
        public System.Collections.Generic.IEnumerable<Simulation.SimLogEntry> SessionLog => _session.Log;

        /// <summary>A snapshot's world, run with --simulate and paused, goes on live (--perf: the solvers' costs show).</summary>
        public void ResumeForSnapshot()
        {
            if (_session.State != SimState.Paused) return;
            _session.Resume();
            UpdateRunButton();
        }

        /// <summary>[k17] The world's sketches are being built before its start (a second press waits for it).</summary>
        private bool _prebuilding;

        private async void Run()
        {
            var world = World;
            if (world == null || _prebuilding) return;
            switch (_session.State)
            {
                case SimState.Running:
                    _session.Pause();
                    break;
                case SimState.Paused:
                    _session.Resume();
                    break;
                default:
                    W.FlushActiveDesign();
                    Scene.ClearEffects();
                    AssembleDriveOnStart(world);   // [drive] parts placed as in a machine are joined as one
                    // [trust] C# scripts of a world that came from elsewhere run only once the user trusts it
                    if (!Shell.CodeTrust.Confirm(Window.GetWindow(this), W.ActiveDocument.FilePath, Shell.CodeTrust.CodeIn(world)))
                    {
                        W.Status = "Simülasyon başlamadı: dosyadaki kod onaylanmadı";
                        return;
                    }

                    Shell.CodeTrust.BeforeRun(W.ActiveDocument.FilePath);   // [isolation] an untrusted file's sketches never run unsandboxed

                    // [k17] Sketches not built yet are built first, off the window's thread, with the progress in the status bar:
                    // the start then finds them built. (A snapshot or a script keeps the start in step with its call.)
                    var unbuilt = Shell.Unattended.Active ? new System.Collections.Generic.List<(string Where, string Source, bool Rp2040)>() : _session.UnbuiltSketches(world, Scene.CableLength);
                    if (unbuilt.Count > 0)
                    {
                        _prebuilding = true;
                        try
                        {
                            for (int k = 0; k < unbuilt.Count; k++)
                            {
                                var (where, source, rp2040) = unbuilt[k];
                                W.Status = $"Çizim derleniyor: {where} ({k + 1}/{unbuilt.Count})…";
                                await System.Threading.Tasks.Task.Run(() => RobotWin.Studio.Firmware.ArduinoCompiler.CompileEsp32(source, rp2040));
                            }
                        }
                        finally
                        {
                            _prebuilding = false;
                        }

                        if (World != world || _session.State != SimState.Stopped) return;   // another world, or started meanwhile
                    }

                    if (!_session.Start(world, Scene.CableLength, Scene.GeometryOf, out var message))
                    {
                        W.Status = message;
                        return;
                    }

                    LogDriveReport();
                    NoteRunInputs();   // [d19-9] the values the run had to replace, in the problems list

                    _serialShown = 0;
                    SerialView.Clear();
                    W.Status = $"Dünya çalışıyor: {world.Objects.Count} nesne, {world.Cables.Count} kablo, {_session.Circuit?.Programmables.Count ?? 0} programlı kart";
                    break;
            }

            UpdateRunButton();
        }

        private void OnStep(object sender, RoutedEventArgs e)
        {
            if (_session.State == SimState.Stopped) Run();
            if (_session.State == SimState.Running) _session.Pause();
            _session.StepOnce(0.01);
            UpdateRunButton();
        }

        private void OnStop(object sender, RoutedEventArgs e) => StopSimulation();

        /// <summary>
        /// [ui-split] The run button's arrow: the main work stays one click (Run), its other ways under the arrow — step by
        /// step, recorded (played back at full physics), measured in the analysis window, stopped back to the start.
        /// </summary>
        private void OnRunMore(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu { PlacementTarget = RunMore, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            MenuItem Item(string header, string keys, Action act)
            {
                var m = new MenuItem { Header = header, InputGestureText = keys };
                m.Click += (_, _) => act();
                return m;
            }

            menu.Items.Add(Item(_session.State == SimState.Running ? "Duraklat" : "Çalıştır", "F5", Run));
            menu.Items.Add(Item("Adım adım (10 ms ilerlet)", "", () => OnStep(this, new RoutedEventArgs())));
            menu.Items.Add(Item("Kayıtla çalıştır", "Ctrl+R", () => OnRecord(this, new RoutedEventArgs())));
            menu.Items.Add(Item("Analiz penceresinde çalıştır", "Ctrl+F5", () => OpenAnalysis()));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Durdur ve başa dön", "Shift+F5", StopSimulation));
            menu.IsOpen = true;
        }

        /// <summary>[learning] Stops the world as the stop button does (the learning path's check, between its steps).</summary>
        internal void StopForCheck() => StopSimulation();

        private void OnSpeed(object sender, SelectionChangedEventArgs e)
        {
            if (SpeedBox?.SelectedItem is ComboBoxItem item) _session.Speed = double.Parse((string)item.Tag, CultureInfo.InvariantCulture);
        }

        /// <summary>[assembly] The badge left of the tools: MONTAJ (a project's robot, orange) or DÜNYA (a test world, teal).</summary>
        private void ShowMode(WorldDocument? world)
        {
            bool montaj = world?.IsAssembly == true;
            var accent = montaj ? Shell.StageColors.Assembly : Shell.StageColors.World;   // [d14-1]
            var ink = Shell.Themes.Readable(accent, "Base");   // [theme] teal and orange read 1.9–2.2:1 on the light themes
            ModeIcon.Data = (Geometry)FindResource(montaj ? "I.Assembly" : "I.World");
            ModeIcon.Foreground = new SolidColorBrush(ink);
            ModeText.Text = montaj ? "MONTAJ" : "DÜNYA";
            ModeText.Foreground = new SolidColorBrush(ink);
            string title = world?.Title ?? string.Empty;
            if (montaj && title.EndsWith(" — montaj", StringComparison.Ordinal)) title = title.Substring(0, title.Length - 9);
            ModeTitle.Text = string.Empty;   // the tab shows the name; the badge stays short so the tools keep their room
            ModeTitle.Visibility = Visibility.Collapsed;
            ModeBadge.BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, accent.R, accent.G, accent.B));
            ModeBadge.Background = new SolidColorBrush(Color.FromArgb(0x1A, accent.R, accent.G, accent.B));
            ModeBadge.ToolTip = montaj
                ? $"'{title}' projesinin montajı: robotun kendisi. Projeyle birlikte kaydedilir; devre, PCB ve kod değişiklikleri açılınca gelir."
                : $"'{title}' bir dünya: robotları ve nesneleri bir ortamda denediğiniz ayrı bir belge.";
            RunButton.ToolTip = montaj ? "Montajı simüle et / duraklat (F5): kartların yazılımı, devre ve mekanik birlikte" : "Dünyayı simüle et / duraklat (F5)";
        }

        private void UpdateRunButton()
        {
            bool running = _session.State == SimState.Running;
            RunIcon.Data = (Geometry)FindResource(running ? "I.Pause" : "I.Play");
            RunText.Text = running ? "Duraklat" : _session.State == SimState.Paused ? "Devam" : World?.IsAssembly == true ? "Montajı çalıştır" : "Dünyayı çalıştır";
            RunButton.ToolTip = RobotWin.Studio.Shell.Lang.T(RunText.Text) + " (F5)";   // [toolbar] an icon: its word is the tooltip
            SimStatus.Text = _session.State == SimState.Stopped ? string.Empty : $"t = {SiValue.Format(_session.Time, "s")}";
            ArmRunStateChanged();   // [kin]
        }

        private void OnSimUpdated()
        {
            UpdateVehicleOdometry();   // [mobile] every frame: the encoders' change, whatever the panels' rate
            var now = DateTime.Now;
            // Running, the panels follow at most every 120 ms; paused or stepped, at once, so they show the state it stopped in.
            if (_session.State == SimState.Running && (now - _lastPanels).TotalMilliseconds < 120) return;
            _lastPanels = now;
            if (_rosStatus != null && _rosStatus.IsLoaded) _rosStatus.Text = RosStatusText();   // [ros] traffic, joints
            SimStatus.Text = $"t = {SiValue.Format(_session.Time, "s")}" + (_session.RealtimeFactor < 0.9 * _session.Speed ? $" · gerçek zamanın {_session.RealtimeFactor:P0}'i" : string.Empty);
            UpdateSerial();
            UpdateLive();
            UpdateRadioLive();   // [radio]
            UpdateGasLive();   // [gas]
            UpdateTriggerLive();   // [trigger]
            UpdateFlexLive();   // [flex]
            UpdateHingeLive();   // [canli-mentese]
            UpdateHeatLinksLive();   // [baglantilar]
            UpdateHeatSourceLive();   // [fir-isi]
            UpdateLiquidSourceLive();   // [fir-sivi]
            UpdateCellLive();   // [arm]
            UpdateArmLive();   // [kin]
            UpdateVehicleLive();   // [mobile]
            UpdateSdkLive();   // [sdk]
            RecordCableHistory();
            UpdateCableDiagnostics();
            UpdateThermalView();   // [thermal] Pages/WorldPage.Thermal.cs
            UpdateCollisionView();   // [hull] Pages/WorldPage.Collision.cs
            if (DockShowing("cables", DockCables)) BuildCableTable();
        }

        private void UpdateSerial()
        {
            long total = _session.SerialTotal;
            if (total < _serialShown) _serialShown = 0;
            if (total == _serialShown) return;
            string text = _session.SerialText;
            long fresh = total - _serialShown;
            if (_serialShown == 0 || fresh >= text.Length) SerialView.Text = text;
            else SerialView.AppendText(text.Substring(text.Length - (int)fresh));
            _serialShown = total;
            if (SerialView.Text.Length > 60000) SerialView.Text = SerialView.Text.Substring(SerialView.Text.Length - 40000);
            SerialView.ScrollToEnd();
        }

        private void OnSerialSend(object sender, RoutedEventArgs e)
        {
            if (SerialInput.Text.Length == 0) return;
            _session.SendSerial(SerialInput.Text + "\n");
            SerialInput.Clear();
        }

        private void OnSerialKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) OnSerialSend(sender, e);
        }

        /// <summary>A bottom tab was picked: the dock manager shows it (and refreshes it through its Shown event).</summary>
        private void OnDockTab(object sender, RoutedEventArgs e) => _dock?.SyncTabs();   // [dock] Pages/WorldPage.Layout.cs


        /// <summary>
        /// [lang] A command-line selector (--arm, --frame, --pid, --vehicle): the object's name begins with it, as given
        /// or in the language in use (an example made in English names its parts in English).
        /// </summary>
        private static bool NamedLike(WorldObject o, string name) =>
            o.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase) || o.Name.StartsWith(Shell.Lang.T(name), StringComparison.OrdinalIgnoreCase)
            || Shell.Lang.Source(o.Name) is { } tr && tr.StartsWith(name, StringComparison.OrdinalIgnoreCase);

        // ================================================================ snapshot hook

        /// <summary>--snapshot --page world --fault &lt;template id&gt; [--simulate s]: loads a world template and runs it.</summary>
        /// <summary>Snapshot of a saved world (already opened): <paramref name="select"/> selected, run for <paramref name="simulate"/> s.</summary>
        /// <summary>Scrolls the inspector so the first of its rows that shows <paramref name="text"/> is at the top.</summary>
        private void ScrollInspectorTo(string text)
        {
            Inspector.UpdateLayout();
            static bool Shows(object node, string text) => node switch
            {
                TextBlock t => t.Text.Contains(text, StringComparison.Ordinal),
                DependencyObject d => LogicalTreeHelper.GetChildren(d).Cast<object>().Any(c => Shows(c, text)),
                _ => false
            };
            var row = Inspector.Children.OfType<FrameworkElement>().FirstOrDefault(e => Shows(e, text));
            DependencyObject? up = Inspector;
            while (up != null && up is not ScrollViewer) up = VisualTreeHelper.GetParent(up);
            if (row != null && up is ScrollViewer sv) sv.ScrollToVerticalOffset(row.TransformToAncestor(Inspector).Transform(new Point(0, 0)).Y);
        }

        public void PrepareSavedWorldSnapshot(string? select, string? simulate)
        {
            OnShown();
            Scene.FrameAll();
            if (select != null && World?.Objects.FirstOrDefault(o => o.Name == select) is { } chosen) Scene.Select(chosen.Id);
            if (simulate != null && double.TryParse(simulate, NumberStyles.Float, CultureInfo.InvariantCulture, out double secs))
            {
                Run();
                _session.Pause();
                for (int i = 0; i < Math.Max(1, (int)(secs / 0.01)); i++) _session.StepOnce(0.01);
                UpdateRunButton();
                OnSimUpdated();
            }

            AnalysisSnapshot();   // [r-kamera] --analysis on a saved world as on a template

            // ROBOTWIN_INSPECT=<text>: the inspector scrolled to the section that holds that text.
            if (Environment.GetEnvironmentVariable("ROBOTWIN_INSPECT") is { Length: > 0 } inspect) ScrollInspectorTo(inspect);

            // [hmi] ROBOTWIN_DOCK=hmi: that bottom tab in view.
            if (Environment.GetEnvironmentVariable("ROBOTWIN_DOCK") == "hmi" && _dockHmi != null)
            {
                RevealDock("hmi", _dockHmi);
                BuildHmiPanel();
                foreach (var refresh in _hmiRefresh) refresh();
            }

            // [plc] ROBOTWIN_LADDER=1: the selected ladder PLC's editor, live, is the picture.
            if (Environment.GetEnvironmentVariable("ROBOTWIN_LADDER") == "1" && select != null && World?.Objects.FirstOrDefault(o => o.Name == select) is { } plc)
            {
                var ladder = RobotTwin.CoreSim.Industrial.LdProgram.Load(plc.Parameters.TryGetValue("ladder", out var json) ? json : string.Empty);
                var editor = new LadderWindow(ladder, _ => { }, name => _session.Physics?.PlcOf(plc.Id)?.Program?.Read(name) ?? double.NaN, plc.Name,
                    () => PlcBand(plc.Id), () => _session.Physics?.RestartPlc(plc.Id)) { Owner = Window.GetWindow(this) };
                editor.Show();
                App.SnapshotTarget = editor.Content as FrameworkElement;
            }

            ExperimentSnapshot();
            CameraSnapshot();
        }

        /// <summary>
        /// [d15-8] ROBOTWIN_CAMERA_TEST=folder: the camera menu's work done once, as a check: a 4K picture of the view and a
        /// two-second video of it, into that folder.
        /// </summary>
        private void CameraSnapshot()
        {
            if (Environment.GetEnvironmentVariable("ROBOTWIN_CAMERA_TEST") is not { Length: > 0 } dir) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                SavePictureTo(System.IO.Path.Combine(dir, "view-4k.png"), 3840, 2160);
                StartRecordingTo(System.IO.Path.Combine(dir, "view.mp4"));
                var stop = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                stop.Tick += (_, _) =>
                {
                    stop.Stop();
                    StopRecording();
                };
                stop.Start();
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        /// <summary>[experiment] ROBOTWIN_EXPERIMENT=1: the experiment designer on this world is the picture; =run also runs a short one.</summary>
        private void ExperimentSnapshot()
        {
            if (Environment.GetEnvironmentVariable("ROBOTWIN_EXPERIMENT") is { Length: > 0 } experiment && OpenExperiment() is RobotWin.Studio.World.ExperimentWindow designer)
            {
                if (experiment == "run") designer.RunForSnapshot();
                App.SnapshotTarget = designer.Content as FrameworkElement;
                // [olcum-grafigi] =graph: a motor's current through a low-pass and RMS to its criterion, and the spectrum's peak
                if (experiment == "graph" && designer.GraphForSnapshot(SnapshotGraph()) is { } graph) App.SnapshotTarget = graph;
            }
        }

        /// <summary>[olcum-grafigi] The picture's graph: a swinging body's x, its drift taken off, its swing's frequency judged and drawn.</summary>
        private RobotTwin.CoreSim.Automation.MeasureGraph SnapshotGraph()
        {
            var moving = World?.Objects.Where(o => !o.IsStatic).ToList() ?? new List<WorldObject>();
            var body = moving.FirstOrDefault(o => o.Shape == "sphere") ?? moving.FirstOrDefault();   // the bob
            var g = new RobotTwin.CoreSim.Automation.MeasureGraph();
            var ch = g.Add("channel", 0, 60, new Dictionary<string, string> { ["source"] = (body?.Name ?? "Top") + ".x" });
            var hp = g.Add("highpass", 260, 60, new Dictionary<string, string> { ["fc"] = "0.1" });
            var fft = g.Add("fft", 520, 0, new Dictionary<string, string> { ["what"] = "peak_hz", ["min_hz"] = "0.2" });
            var end = g.Add("criterion", 780, 0, new Dictionary<string, string> { ["name"] = Shell.Lang.T("Salınım frekansı"), ["accept"] = "0.5 … 1.5" });
            var trace = g.Add("trace", 520, 180, new Dictionary<string, string> { ["name"] = Shell.Lang.T("Salınım") });
            g.Connect(ch.Id, hp.Id);
            g.Connect(hp.Id, fft.Id);
            g.Connect(fft.Id, end.Id);
            g.Connect(hp.Id, trace.Id);
            return g;
        }

        /// <summary>
        /// [gif] A snapshot's paused world stepped on by <paramref name="seconds"/> of simulated time, as --simulate steps it,
        /// for the next frame of a moving picture.
        /// </summary>
        public void SnapshotAdvance(double seconds)
        {
            // [gif] "…:clean": nothing picked, no gizmo or label over the robot (a selection can come late, from the other pages)
            if (_snapshotModes.Contains("clean") && Scene.Selected != null) Scene.Select(null);
            if (_session.State == SimState.Stopped || seconds <= 0) return;
            for (int i = 0; i < Math.Max(1, (int)Math.Round(seconds / 0.01)); i++)
            {
                if (_snapshotModes.Contains("fly")) PlaneSnapshotPilot(_session.Time);   // [ps5plane]
                _session.StepOnce(0.01);
                UpdateVehicleOdometry();   // [mobile]
                Scene.PlumeTick();   // [gas]
            }

            OnSimUpdated();
        }

        public void PrepareSnapshot(string? template, string? simulate)
        {
            if (template == "mate")
            {
                MateSnapshot();   // [mate] Pages/WorldPage.Mates.cs
                return;
            }

            if (template == "look-at")
            {
                // [look-at] a distance sensor's +X turned, as a Ctrl+Shift click with the rotate handle would, to a box's top
                var w = new WorldDocument { Title = "Bakışla döndür" };
                var floor = w.AddBody("box", 0.6, 0.4, 0.01, new WorldPose { Z = -0.005 });
                floor.Name = "Zemin";
                floor.IsStatic = true;
                floor.Color = "#8A8F98";
                var sensor = w.AddBody("box", 0.06, 0.025, 0.02, new WorldPose { X = -0.18, Y = -0.08, Z = 0.12 });
                sensor.Name = "Sensör";
                sensor.IsStatic = true;
                sensor.Color = "#2A2D34";
                var box = w.AddBody("box", 0.06, 0.06, 0.06, new WorldPose { X = 0.15, Y = 0.1, Z = 0.03 });
                box.Name = "Hedef kutu";
                box.Color = "#E87A2C";
                _main.NewWorld(w);
                OnShown();
                Scene.FrameAll();
                Scene.Select(sensor.Id);
                PickGizmo(RobotWin.Studio.World.GizmoMode.Rotate);
                Scene.UpdateLayout();
                Scene.TurnSelectedTowardPart(box.Id);
                BuildInspector();
                return;
            }

            if (template == "constraints")
            {
                ConstraintSnapshot();   // [constraints]
                return;
            }

            if (template == "mate-width")
            {
                MateWidthSnapshot();   // [mate-adv]
                return;
            }

            template = SenseSnapshotTemplate(template);   // [sense] "id:studio:sensors…" view modes
            template = ParseTerrainSnapshot(template); // [terrain] "+arazi", "+boya", "+yakın"
            string? selectFirst = null;
            if (template == "heat-fin")
            {
                // [r-esdeger] --fault heat-fin: a heated steel block and the aluminium fin it warms, its field inside it
                _main.NewWorld(HeatFinWorld());
                template = null;
            }

            if (template == "regions")
            {
                // [mesh-bolge] --fault regions [--simulate 1]: a lidded box on its 0.2 mm polypropylene band, the box held
                var w = RegionsSnapshotWorld();
                _main.NewWorld(w);
                selectFirst = w.Objects[0].Id;
                template = null;
            }

            // a world file named on the command line is the picture's; without one, a template's
            bool opened = template == null && World != null && World.Objects.Count > 0;
            if (!opened)
            {
                var t = WorldTemplates.Find(template ?? "servo-arm") ?? WorldTemplates.All[1];
                if (World == null || World.Title != t.Build().Title) _main.NewWorld(t.Build());
            }
            SnapshotParameters();   // "…:set.nozzle=3"
            OnShown();
            Scene.FrameAll();
            if (opened && World is { Robots: { Count: > 0 } robots } shown && WorldRobots.ObjectsOf(shown, robots[0].Id).FirstOrDefault() is { } robotPart)
                Scene.Select(robotPart.Id);   // [l1-l2] a world with a robot: its card in the picture
            if (selectFirst != null)
            {
                Scene.Select(selectFirst);
                Scene.FrameSelected();
            }
            HmiSnapshotSetup();   // [hmi-designer] "…:hmi" / "…:hmi-designer": a PLC and a panel to show
            if (simulate != null && double.TryParse(simulate, NumberStyles.Float, CultureInfo.InvariantCulture, out double secs))
            {
                PlaneSnapshotSetup();   // [ps5plane]
                SensorLogSnapshotBegin();   // [sensorlog] "…:csv"
                VehicleSnapshotBegin();   // [mobile] --vehicle <name>: the chassis selected from the start, odometry on
                Run();
                _session.Pause();
                for (int i = 0; i < Math.Max(1, (int)(secs / 0.01)); i++)
                {
                    if (_snapshotModes.Contains("fly")) PlaneSnapshotPilot(_session.Time);   // [ps5plane] scripted hands on the virtual pad
                    _session.StepOnce(0.01);
                    UpdateVehicleOdometry();   // [mobile]
                    if (secs - i * 0.01 < 1.5) Scene.PlumeTick();   // [gas] the last second and a half of exhaust
                }
                UpdateRunButton();
                OnSimUpdated();
                // ROBOTWIN_SNAPSHOT_LOG=<file>: the run's events and serial output, to check a world without a screen.
                if (Environment.GetEnvironmentVariable("ROBOTWIN_SNAPSHOT_LOG") is { Length: > 0 } logPath)
                {
                    var sb = new System.Text.StringBuilder();
                    foreach (var e in _session.Log) sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "[{0:0.000}] {1}: {2}", e.Time, e.Device, e.Message));
                    if (_session.Supply is { } supply)   // [supply] the power report as it stands (the run is not stopped)
                    {
                        supply.Finish(_session.Time);
                        sb.AppendLine("---- besleme ----");
                        foreach (var line in supply.Report()) sb.AppendLine(line);
                    }

                    sb.AppendLine("---- seri ----").Append(_session.SerialText);
                    sb.AppendLine("---- gövdeler (simülasyon sonunda) ----");
                    if (_session.Physics is { } ph)
                        foreach (var body in ph.Scene.Bodies.Where(x => !x.IsStatic))
                            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0} {1} | p ({2:0.0000},{3:0.0000},{4:0.0000}) | v ({5:0.000},{6:0.000},{7:0.000}) | w {9:0.0} rad/s | m {8:0.0000}",
                                body.Id, (body.Tag as WorldObject)?.Name, body.Position.X, body.Position.Y, body.Position.Z, body.Velocity.X, body.Velocity.Y, body.Velocity.Z, body.Mass, body.AngularVelocity.Length));
                    if (_session.Physics is { } phl)   // [liquid]
                        foreach (var l in phl.Liquids)
                        {
                            var (llo, lhi) = l.Body.Bounds();
                            var mesh = RobotTwin.CoreSim.Mechanics.LiquidSurface.Build(l.Body.Snapshot(), l.Body.Spacing);
                            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "sıvı {0}: {1} parçacık, kutu ({2:0.000},{3:0.000},{4:0.000})–({5:0.000},{6:0.000},{7:0.000}), sıkışma {8:0.000}, yüzey {9} köşe / {10} üçgen, {11} damla, ağırlık merkezi ({12:0.000},{13:0.000},{14:0.000})",
                                l.Object.Name, l.Body.Count, llo.X, llo.Y, llo.Z, lhi.X, lhi.Y, lhi.Z, l.Body.MaxCompression, mesh.VertexCount, mesh.TriangleCount, mesh.Drops.Length / 3,
                                l.Body.CentreOfMass().X, l.Body.CentreOfMass().Y, l.Body.CentreOfMass().Z));
                        }

                    sb.AppendLine("---- kablolar ----");
                    if (_session.Physics is { } phc && World != null)
                        foreach (var c in World.Cables)
                            if (phc.RopeOf(c.Id) is { } rope && phc.CablePoints(c.Id) is { } pts)
                                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0} {1}.{2} – {3}.{4}: gerilim {5:0.00} / {6:0.00} N, en alçak z {7:0.0000}, en yüksek z {8:0.0000}",
                                    c.Id, World.Find(c.A.ObjectId)?.Name, c.A.Pin, World.Find(c.B.ObjectId)?.Name, c.B.Pin, rope.A.Tension, rope.B.Tension, pts.Min(q => q.Z), pts.Max(q => q.Z)));
                    if (_session.Physics is { } phs) sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "kablo adımı: {0:0.00} s", phs.CableSeconds));
                    sb.AppendLine("---- denetim ----");   // [audit] what the collision filter hides: joined parts in each other, wires through solids
                    if (_session.Physics is { } pha && World != null)
                    {
                        foreach (var i in pha.JoinedOverlaps()) sb.AppendLine("gömülü: " + i.Message);
                        foreach (var i in pha.CableCrossings()) sb.AppendLine("kablo: " + i.Message);
                        foreach (var i in pha.ShellFit(World)) sb.AppendLine("sığma: " + i.Message);
                        foreach (var c in World.Cables)
                        {
                            var route = pha.RopeOf(c.Id) is { } rp ? pha.RouteOf(c.Id) : null;
                            if (pha.RopeOf(c.Id) is not { } rope) continue;
                            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "rota {0}: {1} | uç A ({2:0.000},{3:0.000},{4:0.000}) çıkış ({5:0.00},{6:0.00},{7:0.00}) | uç B ({8:0.000},{9:0.000},{10:0.000}) çıkış ({11:0.00},{12:0.00},{13:0.00}) | kablo {14:0} mm",
                                c.Id, route == null ? "yok" : $"{route.Count} nokta, {RobotTwin.CoreSim.Mechanics.CableRouter.Length(route) * 1000:0} mm",
                                rope.A.World.X, rope.A.World.Y, rope.A.World.Z, rope.A.ExitWorld.X, rope.A.ExitWorld.Y, rope.A.ExitWorld.Z,
                                rope.B.World.X, rope.B.World.Y, rope.B.World.Z, rope.B.ExitWorld.X, rope.B.ExitWorld.Y, rope.B.ExitWorld.Z, rope.Length * 1000));
                        }
                    }

                    sb.AppendLine("---- geometri ----");
                    if (World != null)
                        foreach (var o in World.Objects)
                        {
                            var g = Scene.GeometryOf(o);
                            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0} | {1} | min ({2:0.0000},{3:0.0000},{4:0.0000}) max ({5:0.0000},{6:0.0000},{7:0.0000}) | {8:0.0000} kg | port {9}",
                                o.Name, g.Shape, g.Min.X, g.Min.Y, g.Min.Z, g.Max.X, g.Max.Y, g.Max.Z, g.MassKg, g.PortName));
                        }
                    System.IO.File.WriteAllText(logPath, sb.ToString());
                    if (World != null)   // the app's bodies, so a headless run can use exactly them
                        System.IO.File.WriteAllText(logPath + RobotTwin.CoreSim.Automation.BakedGeometry.Suffix,
                            RobotTwin.CoreSim.Automation.BakedGeometry.Export(World, new CapturedGeometry(World, Scene.GeometryOf, Scene.CableLength, Scene.CablePinsOf)));
                }

                DockSerial.IsChecked = true;
                OnDockTab(this, new RoutedEventArgs());
                Scene.FrameCurrent();
            }

            if (Environment.GetCommandLineArgs().Contains("--dock-cables"))
            {
                DockCables.IsChecked = true;
                OnDockTab(this, new RoutedEventArgs());
            }

            if (Environment.GetCommandLineArgs().Contains("--dock-log"))
            {
                RevealDock("log", DockLog);   // [u8] the event list with its bar, for a picture (the bottom pane unfolded)
            }

            if (Environment.GetCommandLineArgs().Contains("--dock-sensors") && _dockSensors != null)
            {
                RevealDock("sensors", _dockSensors);   // [d15-2] the sensors' cards (a camera's frames), for a picture
            }

            if (Environment.GetCommandLineArgs().Contains("--select-cable") && World is { } cw && cw.Cables.Count > 0)
            {
                // The cable carrying the most current (or the first one when stopped).
                var busiest = cw.Cables.OrderByDescending(c => Math.Abs(_session.CableState(c).Current)).First();
                RecordCableHistory();
                Scene.SelectCable(busiest.Id);
                return;
            }

            var first = World?.Objects.FirstOrDefault(o => o.Kind == WorldObjectKind.Component && o.PartId == "servo") ?? World?.Objects.FirstOrDefault();
            if (first != null && !_snapshotModes.Contains("clean")) Scene.Select(first.Id);   // [gif] "…:clean": a still without a selection too
            if (Environment.GetCommandLineArgs().Contains("--collision")) SetCollisionView(true);   // [hull]
            LaunchSnapshot();   // [launch] --frame <name>, --thermal (Pages/WorldPage.Launch.cs)
            KinematicsSnapshot();   // [kin] --arm <name>, --arm-target, --arm-preview, --arm-reach, --arm-drive
            PidSnapshot();   // [pid] --pid <motor>
            ShellSnapshot();   // [shell] --select-shell, --xray, --exploded (Pages/WorldPage.Shells.cs)
            AssemblyToolsSnapshot();   // [clearance] [explode] --clearance <mm>, --explode auto|radial|window (Pages/WorldPage.Explode.cs)
            SenseSnapshotFinish();   // [sense]
            if (_snapshotModes.Contains("clean")) Scene.Select(null);   // [gif] after --frame has framed its object: nothing left picked
            SensorLogSnapshotFinish();   // [sensorlog]
            SdkSnapshot();   // [sdk]
            AnalysisSnapshot();   // [analysis] Pages/WorldPage.Analysis.cs
            FinishTerrainSnapshot(simulate != null); // [terrain]
            PlaneSnapshotFinish();   // [ps5plane] Pages/WorldPage.Plane.cs (after the terrain framing)
            ExperimentSnapshot();   // [experiment]
            CameraSnapshot();   // [d15-8]
            HmiSnapshotFinish();   // [hmi-designer]
        }
    }

    /// <summary>Rough masses of free-standing catalogue parts.</summary>
    internal static class AssemblyEstimates
    {
        private static readonly RobotTwin.CoreSim.Automation.ApproximateGeometry Datasheet =
            new RobotTwin.CoreSim.Automation.ApproximateGeometry(new WorldDocument(), RobotTwin.CoreSim.Design.PartLibrary.Default);

        /// <summary>
        /// Mass of a free-standing part (kg). One source for the app and the headless runner: the datasheet geometry in
        /// CoreSim (a 2212 outrunner is 50 g, a 20 A ESC 8 g), so an aircraft balances the same in both.
        /// </summary>
        public static double ComponentMass(WorldObject o)
        {
            if (RobotTwin.CoreSim.Sandbox.CellGeometry.MassOf(o) is double cell) return cell;   // [arm]
            return Datasheet.GeometryOf(o).MassKg;
        }
    }
}

