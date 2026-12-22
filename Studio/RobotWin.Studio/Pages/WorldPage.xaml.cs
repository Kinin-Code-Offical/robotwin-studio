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

        /// <summary>[surus-olcum] The bodies' step beside the circuit's for a bench run.</summary>
        public void BesideForBench() => _session.SideBySide = true;

        /// <summary>[halat-yaninda] The bench runs the ropes alone beside the circuit (ROBOTWIN_BENCH_ROPES=1).</summary>
        public void RopesBesideForBench() => _session.RopesBeside = true;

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
        /// <summary>The share of the bodies' steps beside the circuit that ran on an efficient core, by their time (the whole run so far; "—": none).</summary>
        public string BodiesCoreProfile()
        {
            if (_session.Physics is not { } physics || !Shell.CpuCores.Hybrid) return "—";
            long fast = 0, efficient = 0;
            var ticks = physics.BodiesTicksByProcessor;
            for (int i = 0; i < ticks.Length; i++)
            {
                if (Shell.CpuCores.IsFast(i)) fast += ticks[i];
                else efficient += ticks[i];
            }

            return fast + efficient == 0 ? "—" : string.Format(System.Globalization.CultureInfo.InvariantCulture, "gövde adımlarının %{0:F0}'i verimli çekirdekte", 100.0 * efficient / (fast + efficient));
        }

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
            InitFollow();   // [kamera-takip] Pages/WorldPage.Toolbar.cs
            // the speed box starts at the settings' starting speed and keeps what is picked in it across runs (a start used to
            // put the session back to the starting speed while the box still showed the picked one)
            foreach (var item in SpeedBox.Items.OfType<ComboBoxItem>())
                if (Math.Abs(double.Parse((string)item.Tag, CultureInfo.InvariantCulture) - AppSettings.Current.DefaultSpeed) < 1e-9) SpeedBox.SelectedItem = item;
            _session.CablePins = Scene.CablePinsOf;   // [phys] cables become ropes in the running world
            _session.CableSeed = Scene.CableSeedOf;   // [phys]
            Scene.MassOf = o => W.ActiveWorld is { } w ? EstimateMass(w, o) / 1000.0 : 0.01;
            Scene.GroupOf = AssemblyGroup;   // [montaj-ortami] a world's assembly is picked and moved whole (Pages/WorldPage.AssemblyUnit.cs)
            Scene.GroupLabel = id => World is { } gw && gw.Find(id) is { Robot: { } rid } && WorldRobots.Find(gw, rid) is { } robot
                ? (Lang.Name(robot.Name), WorldRobots.ObjectsOf(gw, rid).Sum(x => EstimateMass(gw, x)) / 1000.0)
                : null;
            ApplyGridSettings();   // [grid] steps, snapping and the floor grid (Pages/WorldPage.GridSnap.cs)
            ApplyOverlaySettings();   // [overlays] Pages/WorldPage.Overlays.cs
            InitOverlayPanels();
            Scene.CableSelectionChanged += _ =>
            {
                BuildInspector();
                if (DockShowing("cables", DockCables)) BuildCableTable();
            };
            Scene.MiniBarAction += OnMiniBar;   // [men-mini] the toolbar beside the selection
            Scene.JointPicked += id =>
            {
                // [ui-montaj-baglanti] a joint's mark picked: its part selected and the joint lit
                if (World?.Joints.FirstOrDefault(j => j.Id == id) is not { } joint) return;
                Scene.Select(joint.ObjectA);
                Scene.HighlightJoint(id);
            };
            Scene.SelectionChanged += _ =>
            {
                _treeLink = null;   // [montaj-ortami] a picked mate or joint row lets go (its own click picks it again after)
                ForgetEnvironmentPick();   // [ui-agac-ortam] so does an environment row
                if (Scene.Selected != null) ForgetRopePick();   // [ip-cizim] and a rope row
                BuildInspector();
                BuildTree();   // [montaj-ortami] the tree is always in sight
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
            Scene.EditDropped += () => W.DropWorldChange();   // a drag let go where it began
            Scene.MateDrag = MateDrag;   // [montaj-ortami] Pages/WorldPage.MatePanel.cs
            Scene.EmptyRightClick += ShowAddSearch;   // [men-bos] a right-click on empty room: the Add menu
            Scene.ObjectRightClick += OpenPartMenu;   // [montaj-ortami] on a part: its menu, as on its tree row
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
            Scene.RopeRequested += AddRope;   // [ip-cizim] Pages/WorldPage.Ropes.cs
            Scene.JointTargetPicked += OnJointTarget;
            Scene.MateFacePicked += OnMateFace;   // [mate] Pages/WorldPage.Mates.cs
            Scene.MeasurePicked += OnMeasurePick;   // [montaj-ortami] the ruler (Pages/WorldPage.Measure.cs)
            Scene.MeasureCleared += ClearMeasure;
            Simulation.EventLogView.Bind(LogList, _session.Log, id => Scene.Select(id));   // [u8] coloured, filtered, grouped; a failure's row selects its object
            _session.Updated += (_, _) => OnSimUpdated();
            Shell.Themes.Changed += () => ShowMode(World);   // [theme] the badge's ink follows the theme
            _session.StateChanged += (_, _) => Dispatcher.BeginInvoke(new Action(UpdateRunButton));
            // [nvs] the boards' flash went into the world when it stopped: the document has changed, as the device has
            _session.FlashKept += () => Dispatcher.BeginInvoke(new Action(() => Shell.Workspace.Current.MarkProjectChanged()));
            _session.Failure += (obj, msg) => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_session.IsBurnt(obj)) Scene.Burst(obj);   // [canli-kirilma] what broke or jammed does not smoke
                W.Status = $"Arıza: {_session.FaultOf(obj)?.Name ?? W.ActiveWorld?.Find(obj)?.Name ?? obj} — {msg}";
                _dock?.HasNews("log");   // [sekme-grubu]
            }));
            _session.FaultsChanged += () =>
            {
                // [u8] the marks and the Problems list follow the run's faults
                BuildTree();   // [montaj-ortami] the tree is always in sight
                Shell.ProblemsHub.Notify();
            };
            W.ActiveDocumentChanged += (_, _) =>
            {
                if (IsVisible) OnShown();
            };
            W.WorldChanged += (_, _) =>
            {
                if (W.ActiveWorld != null && W.ActiveWorld == _shown && !_terrainQuiet && !_hmiQuiet && !_loadsQuiet) Refresh(); // [terrain] strokes do not rebuild the scene; [hmi] nor do panel edits
                if (_massShown) ShowMassCard();   // [montaj-ortami] the mass card follows the assembly
                if (!_hmiQuiet) _hmiDesigner?.Rebind(W.ActiveWorld);   // [hmi-designer] an undo hands it the world as it is now
                if (_dockHmi != null && DockShowing("hmi", _dockHmi)) BuildHmiPanel();   // [hmi] the panel as it is now
                if (DockShowing("cables", DockCables)) BuildCableTable();   // the cables as they are now (a deleted part's go)
                if (!_loadsQuiet && _loads != null) LoadsFollow();   // [yuk-cizelgesi] an undo, a part gone
            };
            AppSettings.Changed += (_, _) => ApplyGridSettings();
            PreviewKeyDown += OnKeys;
            PreviewKeyUp += (_, e) =>
            {
                // [men-pasta] the view pie does its lit item when its key is let go
                if (_pie?.IsOpen == true && e.Key == _pieKey)
                {
                    _pie.LetGo();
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
            StopTwin();   // [ikiz-golge] another world: the shadow was the last one's
            // another world: nothing picked in it yet (the ids picked in the last one, O1 …, name other things here)
            if (Scene.Selected != null || Scene.SelectedAll.Count > 0) Scene.Select(null);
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
            TwinWorldChanged();   // [ikiz-golge] an edit: the stopped shadow's still copy is built again
            double Lap()
            {
                double ms = clock.Elapsed.TotalMilliseconds;
                clock.Restart();
                return ms;
            }

            Scene.Rebuild(reuseModels: _session.State == SimState.Stopped);   // [k16] an edit rebuilds what it touched
            double scene = Lap();
            RefreshCollisionView();   // [hull] the parts moved or changed: rebuild their bodies
            double collision = Lap();
            bool treeAsShown = _sceneTreeShown != 0 && _sceneTreeShown == SceneTreeSignature();   // [k16] its rows would show the same
            if (!treeAsShown) BuildTree();
            if (TabBoards.IsChecked == true || TabEnv.IsChecked == true || TabSdk.IsChecked == true) BuildLibrary();   // [sdk] what they list follows the world
            double palette = Lap();
            BuildInspector();
            ScheduleClashes();   // [montaj-sd-cakisma]
            LastRefreshProfile = string.Format(System.Globalization.CultureInfo.InvariantCulture, "sahne {0:F0} · çarpışma {1:F0} · palet {2:F0} · denetçi {3:F0} ms", scene, collision, palette, Lap());
        }

        private Shell.PieMenu? _pie;
        private bool _pieHooked;
        private Key _pieKey = Key.Z;

        /// <summary>
        /// [men-pasta] The World's pie, held on Z: the views (top, front, right), framing all or the selection, and the move,
        /// turn and scale handles.
        /// </summary>
        private void OpenViewPie(Point? force = null)
        {
            // the views on the four directions (top up, right to the right, front down, framing all to the left), the handles
            // and framing the selection on the diagonals
            _pie ??= new Shell.PieMenu(Scene)
                .Add("Üstten", () => Scene.TopView(), "I.Cube")
                .Add("Seçiliyi sığdır", () =>
                {
                    if (Scene.Selected != null) Scene.FrameSelected();
                    else Scene.FrameAll();
                }, "I.FitSelection", "F")
                .Add("Sağdan", () => Scene.ViewFrom(Math.PI, 0.05), "I.Cube")
                .Add("Döndür", () => PickGizmo(RobotWin.Studio.World.GizmoMode.Rotate), "I.Rotate", "E")
                .Add("Önden", () => Scene.ViewFrom(Math.PI / 2, 0.05), "I.Cube")
                .Add("Ölçekle", () => PickGizmo(RobotWin.Studio.World.GizmoMode.Scale), "I.Scale", "R")
                .Add("Hepsini sığdır", () => Scene.FrameAll(), "I.ZoomFit")
                .Add("Taşı", () => PickGizmo(RobotWin.Studio.World.GizmoMode.Move), "I.Move", "W");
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
                case "rotate":
                    Rotate(System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Shift) ? -RotateStepNow : RotateStepNow);
                    break;
                case "duplicate":
                    Duplicate();
                    break;
                case "pattern":
                    ShowPatternDialog();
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
            W.EditWorld(status, change);   // [siniflar] the one edit helper; WorldChanged → Refresh()
        }

        public void StopSimulation()
        {
            Scene.EndPull();   // [elle-cekme]
            Scene.ForgetModels();   // [k16] a run lit, wrote on and charred models in place
            _liveRecording?.Cancel();   // [unified-timeline] a recording stopped before it ended is dropped
            _liveRecording = null;
            if (_session.State != Simulation.SimState.Stopped) W.Status = "Simülasyon durdu";   // the status bar still said it ran
            _session.Stop();
            Scene.ClearEffects();
            UpdateRunButton();
            RefreshCollisionView();   // [hull] back to the bodies a run would build
            TaskRewound();   // [ai-gorev-kalan] the task's next episode
            TwinWorldChanged();   // [ikiz-golge] the stopped shadow stands on the document again
            Dispatcher.BeginInvoke(new Action(Scene.RedrawSelection), System.Windows.Threading.DispatcherPriority.Background);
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
            var world = WorldDocument.Empty((string.IsNullOrWhiteSpace(pkg.Schematic.Title) ? "Devre" : pkg.Schematic.Title) + " dünyası");
            world.AddBoard(world.AddDesign(pkg, W.FilePath), new WorldPose());
            _main.NewWorld(world);
        }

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

        /// <summary>[yuk-cizelgesi] ROBOTWIN_DOCK=loads[:clip]: the timeline in view, that clip picked.</summary>
        internal void ShowAskedLoads()
        {
            if (Environment.GetEnvironmentVariable("ROBOTWIN_DOCK") is not { } wanted || !wanted.StartsWith("loads", StringComparison.Ordinal) || _dockLoads == null) return;
            RevealDock("loads", _dockLoads);
            DockRow.Height = new GridLength(270);
            ShowLoads();
            if (wanted.Contains(':')) PickLoad(wanted.Substring(wanted.IndexOf(':') + 1));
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

            ShowAskedLoads();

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

            Scene.SnapFollow();   // [gif] the follow camera on its part in every recorded frame, not caught mid-way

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

            if (template == "task")
            {
                TaskSnapshot();   // [ai-gorev-kalan] Pages/WorldPage.Task.cs
                return;
            }

            if (template == "world-assembly")
            {
                WorldAssemblySnapshot();   // [montaj-ortami] Pages/WorldPage.AssemblyUnit.cs
                return;
            }

            if (template == "material-editor")
            {
                MaterialEditorSnapshot();   // [malzeme-editor] Pages/WorldPage.Materials.cs
                return;
            }

            if (template == "magnetic-field")
            {
                MagneticFieldSnapshot();   // [em-alan] Pages/WorldPage.FrictionPairs.cs's neighbour: below
                return;
            }

            if (template == "friction-pairs")
            {
                var tf = WorldTemplates.Find("servo-arm") ?? WorldTemplates.All[1];   // [surtunme-ayrinti]
                _main.NewWorld(tf.Build());
                OnShown();
                string fp = FrictionPairsSnapshot();
                if (App.SnapshotPath != null) System.IO.File.WriteAllText(System.IO.Path.ChangeExtension(App.SnapshotPath, ".txt"), fp);
                return;
            }

            if (template == "mate-panel")
            {
                string mp = MatePanelSnapshot();   // [montaj-ortami] Pages/WorldPage.MatePanel.cs
                if (App.SnapshotPath != null) System.IO.File.WriteAllText(System.IO.Path.ChangeExtension(App.SnapshotPath, ".txt"), mp);
                return;
            }

            if (template == "setting-search")
            {
                // [ui-yogunluk] Pages/WorldPage.SettingSearch.cs
                var ts = WorldTemplates.Find("servo-arm") ?? WorldTemplates.All[1];
                _main.NewWorld(ts.Build());
                OnShown();
                string found = SettingSearchSnapshot();
                if (App.SnapshotPath != null) System.IO.File.WriteAllText(System.IO.Path.ChangeExtension(App.SnapshotPath, ".txt"), found);
                return;
            }

            if (template == "related")
            {
                // [iliskili-vurgu] the servo arm's shoulder servo picked: what is tied to it outlined
                var tr = WorldTemplates.Find("servo-arm") ?? WorldTemplates.All[1];
                _main.NewWorld(tr.Build());
                OnShown();
                Scene.FrameAll();
                var servo = World!.Objects.FirstOrDefault(o => o.Name.Contains("Omuz")) ?? World.Objects[0];
                Scene.Select(servo.Id);
                Scene.RefreshOverlays();
                string rel = servo.Name + " → " + string.Join(", ", Scene.RelatedTo(servo.Id).Select(id => World.Find(id)?.Name)) + " · drawn " + Scene.RelatedShown;
                if (App.SnapshotPath != null) System.IO.File.WriteAllText(System.IO.Path.ChangeExtension(App.SnapshotPath, ".txt"), rel);
                return;
            }

            if (template == "go-to")
            {
                // [baglamsal-gecis] Pages/WorldPage.GoTo.cs
                var tg = WorldTemplates.Find("servo-arm") ?? WorldTemplates.All[1];
                _main.NewWorld(tg.Build());
                OnShown();
                string goReport = GoToSnapshot() + "\n" + GoToAssemblySnapshot();
                if (App.SnapshotPath != null) System.IO.File.WriteAllText(System.IO.Path.ChangeExtension(App.SnapshotPath, ".txt"), goReport);
                return;
            }

            if (template == "tree-env")
            {
                // [ui-agac-ortam] Pages/WorldPage.EnvironmentTree.cs
                var te = WorldTemplates.Find("servo-arm") ?? WorldTemplates.All[1];
                _main.NewWorld(te.Build());
                OnShown();
                Scene.FrameAll();
                string envReport = EnvironmentTreeSnapshot();
                if (App.SnapshotPath != null) System.IO.File.WriteAllText(System.IO.Path.ChangeExtension(App.SnapshotPath, ".txt"), envReport);
                return;
            }

            if (template == "cfd")
            {
                // [cfd-sinir] Pages/WorldPage.Cfd.cs: a 200 x 40 x 40 mm air duct at 0.5 m/s with a 20 mm block in its middle, solved
                var empty = WorldTemplates.Find("empty") ?? WorldTemplates.All[0];
                _main.NewWorld(empty.Build());
                OnShown();
                if (World is { } cfdWorld)
                {
                    var cfd = DefaultCfd();
                    double mx = (cfd.Min[0] + cfd.Max[0]) / 2, my = (cfd.Min[1] + cfd.Max[1]) / 2;
                    cfd.Regions.Add(new RobotTwin.CoreSim.Analysis.Cfd.WorldCfdRegion { Kind = RobotTwin.CoreSim.Analysis.Cfd.FlowRegion.Solid, Min = new[] { mx - 0.01, my - 0.01, 0 }, Max = new[] { mx + 0.01, my + 0.01, 0.02 } });
                    cfdWorld.Cfd = cfd;
                    _cfdAnswer = cfd.Clone().Run();
                    _cfdAnswerFor = cfdWorld;
                    var ca = _cfdAnswer;
                    string cfdReport = string.Join("\n", ca.Faces.Select(f => $"{f.Face} {f.Kind} Q {f.FlowM3s:G4} p {f.PressurePa:G4}"))
                        + $"\ndrop {ca.PressureDropPa:G4} steps {ca.Steps} converged {ca.Converged} vmax {ca.MaxSpeedMs:G4} Re {ca.Reynolds:G4} cell {ca.CellMm} dt {ca.TimeStepS:G4}\n"
                        + string.Join("\n", ca.Notes) + "\nslices p " + string.Join(" ", ca.SlicePressureX.Select(v => v.ToString("G3", CultureInfo.InvariantCulture)));
                    if (App.SnapshotPath != null) System.IO.File.WriteAllText(System.IO.Path.ChangeExtension(App.SnapshotPath, ".txt"), cfdReport);
                    _cfdStatus = Lang.T(_cfdAnswer.Converged ? $"Yakınsadı: {_cfdAnswer.Steps} adım, 0,0 s." : $"Yakınsamadı: {_cfdAnswer.Steps} adım, 0,0 s.");
                    TabEnv.IsChecked = true;
                    BuildPalette();
                    Scene.FrameAll();
                    // the flow box's section at the top of the palette
                    if (Palette.Parent is ScrollViewer sv)
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            string head = Lang.T("Akış kutusu (CFD)");
                            if (Palette.Children.OfType<TextBlock>().FirstOrDefault(t => t.Text == head) is { } caption && caption.IsDescendantOf(Palette))
                                sv.ScrollToVerticalOffset(Math.Max(0, caption.TransformToAncestor(Palette).Transform(new Point(0, 0)).Y - 6));
                        }), System.Windows.Threading.DispatcherPriority.ContextIdle);   // after the world's own rebuild of the palette
                }

                return;
            }

            if (template == "tree-step")
            {
                // [adaptif-adim] Pages/WorldPage.EnvironmentTree.cs: the physics step row picked, adaptive at 2 mm/s
                var ts = WorldTemplates.Find("servo-arm") ?? WorldTemplates.All[1];
                var stepWorld = ts.Build();
                stepWorld.Environment.StepMode = "adaptive";
                stepWorld.Environment.StepTolerance = 0.002;
                _main.NewWorld(stepWorld);
                OnShown();
                Scene.FrameAll();
                PickEnvironment("step");
                string stepReport = $"inspector {Inspector.Children.Count}, picked {_envPick}";
                if (App.SnapshotPath != null) System.IO.File.WriteAllText(System.IO.Path.ChangeExtension(App.SnapshotPath, ".txt"), stepReport);
                return;
            }

            if (template == "tree-view-state")
            {
                // [ui-agac-gorunurluk] Pages/WorldPage.ViewState.cs
                var tv = WorldTemplates.Find("servo-arm") ?? WorldTemplates.All[1];
                _main.NewWorld(tv.Build());
                OnShown();
                Scene.FrameAll();
                string report = ViewStateSnapshot();
                if (App.SnapshotPath != null) System.IO.File.WriteAllText(System.IO.Path.ChangeExtension(App.SnapshotPath, ".txt"), report);
                return;
            }

            if (template == "hinge-frame")
            {
                HingeFrameSnapshot();   // [montaj-ortami] Pages/WorldPage.JointFrame.cs
                return;
            }

            if (template == "measure")
            {
                MeasureSnapshot();   // [montaj-ortami] Pages/WorldPage.Measure.cs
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

