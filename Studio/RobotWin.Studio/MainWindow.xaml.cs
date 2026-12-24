using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Branding;
using RobotWin.Studio.Pages;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Simulation;
using AutoPlacer = RobotTwin.CoreSim.Pcb.AutoPlacer;
using AutoRouter = RobotTwin.CoreSim.Pcb.AutoRouter;
using BoardDocument = RobotTwin.CoreSim.Pcb.BoardDocument;

namespace RobotWin.Studio
{
    public partial class MainWindow : Window
    {
        private const string ProjectFilter = "RobotWin projesi (*.rwproj)|*.rwproj|Tüm dosyalar (*.*)|*.*";
        private const string WorldFilter = "RobotWin dünyası (*.rwworld)|*.rwworld|Tüm dosyalar (*.*)|*.*";

        public const string OpenFilter =
            "RobotWin dosyaları (*.rwproj, *.rwworld, *.rwsim, *.rwpart, *.rwlib)|*.rwproj;*.rwworld;*.rwsim;*.rwpart;*.rwlib|" +
            "RobotWin projesi (*.rwproj)|*.rwproj|RobotWin dünyası (*.rwworld)|*.rwworld|Simülasyon kaydı (*.rwsim)|*.rwsim|Parça (*.rwpart)|*.rwpart|" +
            "Parça kütüphanesi (*.rwlib)|*.rwlib|Robot tanımı (*.urdf, *.xacro)|*.urdf;*.xacro|" +
            "KiCad şeması (*.kicad_sch)|*.kicad_sch|FMU (*.fmu)|*.fmu|Tüm dosyalar (*.*)|*.*";

        private readonly HomePage _home;
        private readonly WorldPage _world;
        private readonly SchematicPage _schematic;
        private readonly PcbPage _pcb;
        private readonly ModelPage _model;
        private readonly CodePage _code;
        private LibraryPage Library => (LibraryPage)_pages["library"];
        private readonly PageSet _pages = new PageSet();

        /// <summary>
        /// [startup] The pages by key. A page registered with <see cref="Later"/> is built the first time it is shown
        /// (the parts library and the settings cost a tenth of a second at start and are rarely the first page).
        /// </summary>
        private sealed class PageSet
        {
            private readonly Dictionary<string, UserControl> _made = new Dictionary<string, UserControl>();
            private readonly Dictionary<string, Func<UserControl>> _makers = new Dictionary<string, Func<UserControl>>();

            public UserControl this[string key]
            {
                get
                {
                    if (_made.TryGetValue(key, out var page)) return page;
                    page = _makers[key]();
                    _made[key] = page;
                    Shell.Themes.Track(page);   // [theme] recoloured with the window even while it is not shown
                    return page;
                }
                set
                {
                    _made[key] = value;
                    Shell.Themes.Track(value);   // [theme]
                }
            }

            public void Later(string key, Func<UserControl> make) => _makers[key] = make;

            public bool ContainsKey(string key) => _made.ContainsKey(key) || _makers.ContainsKey(key);
        }
        private readonly Dictionary<string, string> _pageNames = new Dictionary<string, string>
        {
            ["world"] = "Dünya", ["schematic"] = "Devre", ["pcb"] = "PCB", ["code"] = "Kod", ["assembly"] = "Montaj", ["model"] = "Parça",
            ["library"] = "Kütüphane", ["home"] = "Başla", ["settings"] = "Ayarlar"
        };

        private readonly Dictionary<string, Window> _detached = new Dictionary<string, Window>();
        private string _current = "home";
        private string? _second;
        private bool _forceClose;
        private bool _focusMode;
        private bool _fullScreen;
        private WindowState _stateBeforeFull;
        private WindowBehavior? _behavior;
        private readonly PerfOverlay _perf = new PerfOverlay();

        /// <summary>--overlap-report: interpenetrating parts of every world template.</summary>
        public string OverlapReportAllTemplates()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var t in Examples.WorldTemplates.All)
            {
                NewWorld(t.Build());
                Navigate("world");
                UpdateLayout();
                var list = _world.OverlapReport();
                int problems = list.Count(l => !l.StartsWith("geo ", StringComparison.Ordinal));
                sb.AppendLine($"{t.Id}: {(problems == 0 ? "temiz" : problems + " sorun")}");
                foreach (var l in list) sb.AppendLine("    " + l);
            }

            return sb.ToString();
        }

        /// <summary>--bench: run / stop the active world.</summary>
        public void RunWorldForBench() => _world.ToggleRun();

        /// <summary>[h-pan] The World's camera panned sideways by so many screen pixels, as a right-button drag does.</summary>
        public void PanWorldForBench(double dx) => _world.Scene.PanBy(dx, 0);

        /// <summary>[kamera-akis] The bench's pan as a pointer swept at a steady speed, read once a frame; its evenness traced.</summary>
        public void BeginPanForBench(Func<System.Windows.Point> cursor)
        {
            _world.Scene.BeginBenchPan(cursor);
            _world.Scene.BeginPanTrace();
        }

        public void BeginPanTraceForBench() => _world.Scene.BeginPanTrace();

        public string EndPanForBench()
        {
            _world.Scene.EndBenchPan();
            return _world.Scene.EndPanTrace();
        }

        /// <summary>[perf] The bench measures the Scene + Game layout (ROBOTWIN_BENCH_STUDIO=1).</summary>
        public void DockForBench() => _world.ShowAskedLoads();

        public void StudioForBench(bool on) => _world.SetStudio(on);

        /// <summary>[surus-olcum] The bench runs the bodies' step beside the circuit's or not (ROBOTWIN_BENCH_BESIDE=1 or 0), as the run menu's item does.</summary>
        public void BesideForBench(bool on) => _world.BesideForBench(on);

        /// <summary>[halat-yaninda] The bench runs the cables' ropes alone beside the circuit (ROBOTWIN_BENCH_ROPES=1).</summary>
        public void RopesBesideForBench() => _world.RopesBesideForBench();

        /// <summary>[uc-serit] How fast the bench's run is asked to go (ROBOTWIN_BENCH_SPEED=3): asked for more than it can, it says how much it could.</summary>
        public void SpeedForBench(double speed) => _world.SpeedForBench(speed);

        /// <summary>[perf] The bench edits the ground before the run (ROBOTWIN_BENCH_TERRAIN=1).</summary>
        public void TerrainForBench() => _world.TerrainStrokeForBench();

        /// <summary>[k16] What one edit of the world costs: the World page's refresh after a change (ms), and where the scene's went.</summary>
        public (double Ms, string Profile) EditWorldForBench() => _world.RefreshForBench();

        /// <summary>[gif] The snapshot's world stepped on for the next frame of a moving picture.</summary>
        public void SnapshotAdvance(double seconds) => _world.SnapshotAdvance(seconds);

        /// <summary>[perf] The world scene's last load profile (for --bench).</summary>
        public string WorldLoadProfile => _world.Scene.LastLoadProfile;

        /// <summary>[perf] Where the world's last start went (for --bench).</summary>
        public string WorldStartProfile => _world.StartProfile;

        /// <summary>[bigscene] Where the world's run went, by solver (for --bench).</summary>
        public string WorldSolverProfile => _world.SolverProfile();
        public string WorldBodiesCoreProfile => _world.BodiesCoreProfile();

        /// <summary>[perf] The solver figures count from here (--bench's warm-up left out).</summary>
        public void MarkWorldSolvers() => _world.MarkSolvers();

        public void StopWorldForBench() => _world.StopSimulation();

        /// <summary>[akicilik-olcum] The running world's frames traced: how evenly it moves and how soon a control shows.</summary>
        public void BeginWorldTrace()
        {
            _world.Scene.Session!.BeginTrace();
            _world.Scene.WatchFrames(true);   // [takilma-nedeni]
        }

        /// <summary>[takilma-nedeni] The traced frames that came late, by what made them late.</summary>
        public string WorldHitches => _world.Scene.Hitches;

        public void GiveWorldControl() => _world.Scene.Session!.TraceControl();

        public (double Ms, string What) WorldLongestStop => (_world.Scene.Session!.LongestStopMs, _world.Scene.Session!.LongestStop);

        /// <summary>[durma-sayimi] The traced run's stops of a frame and more by what took them, and how often its thermal views were cast.</summary>
        public (string Stops, int ViewCasts, int InPart) WorldStops => _world.Scene.Session!.Engine?.Telemetry.ViewCasts is var (all, inPart) ? (_world.Scene.Session!.Stops, all, inPart) : (_world.Scene.Session!.Stops, 0, 0);

        /// <summary>[tel-tasima-cizim] The wires the world's frames drew as the tube they were, and those filled anew.</summary>
        public (int Carried, int Rebuilt) WorldCablesDrawn => (_world.Scene.CablesCarried, _world.Scene.CablesRebuilt);

        /// <summary>[cop-nedeni] What the world's run has asked the collector for on its own thread (bytes).</summary>
        public long WorldRunAllocated => _world.Scene.Session?.RunAllocated ?? 0;

        public RobotTwin.CoreSim.Analysis.Smoothness.Reading? EndWorldTrace() => _world.Scene.Session!.EndTrace();

        /// <summary>[perf] The running world's simulated time (for --bench: how close to real time it ran).</summary>
        public double WorldSimTime => _world.SimTime;

        /// <summary>[surus-olcum] The fastest body of the running world (m/s): whether the bench's drive moves anything.</summary>
        public double WorldTopSpeed => _world.Scene.Session?.Engine?.Telemetry.TopSpeed ?? 0;

        /// <summary>[lang] Every event-log entry of the run (world and circuit), shown or not: --lang-missing checks them all.</summary>
        public System.Collections.Generic.IEnumerable<Simulation.SimLogEntry> RunLogs() => _world.SessionLog.Concat(W.Simulation.Log).ToList();

        /// <summary>--snapshot … --perf: the performance indicator on for this run only (nothing saved), and a world run with --simulate goes on live.</summary>
        public void ShowPerfForSnapshot()
        {
            _perf.Visibility = Visibility.Visible;
            _world.ResumeForSnapshot();
        }

        /// <summary>FPS / frame-time overlay (Görünüm → Performans göstergesi, Ctrl+Shift+F).</summary>
        public void ShowPerf(bool on)
        {
            _perf.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            AppSettings.Current.ShowPerf = on;
            AppSettings.Current.Save();
        }

        private static Workspace W => Workspace.Current;

        public MainWindow()
        {
            // a restart (a new language, Ayarlar › Şimdi yeniden başlat) comes back in front of whatever was behind the app
            ContentRendered += (_, _) =>
            {
                if (!Environment.GetCommandLineArgs().Contains("--restarted")) return;
                Topmost = true;
                Topmost = false;
                Activate();
            };
            StartupTrace.Mark("Ana pencere", 0.3);
            InitializeComponent();
            LogoHost.Activate = () => Navigate("home");
            LogoImage.Data = Logo.Shape;   // [logo] bare, in the text colour of the theme
            System.Windows.Automation.AutomationProperties.SetName(LogoHost, Lang.T("Başlangıç"));   // the logo has no word beside it to be read
            Icon = Logo.Render(64);
            InitNotices();   // [ui-bildirim] MainWindow.Notices.cs

            StartupTrace.Mark("Başlangıç sayfası", 0.36);
            _home = new HomePage(this);
            StartupTrace.Mark("Dünya ve 3B görünüm", 0.42);
            _world = new WorldPage(this);
            StartupTrace.Mark("Devre düzenleyici", 0.55);
            _schematic = new SchematicPage();
            StartupTrace.Mark("PCB düzenleyici", 0.63);
            _pcb = new PcbPage();
            StartupTrace.Mark("Parça modelleyici", 0.7);
            _model = new ModelPage(this);
            StartupTrace.Mark("Kod düzenleyici", 0.77);
            _code = new CodePage();
            StartupTrace.Mark("Menüler ve kısayollar", 0.83);
            _pages["home"] = _home;
            _pages["world"] = _world;
            _pages["schematic"] = _schematic;
            _pages["pcb"] = _pcb;
            _pages["model"] = _model;
            _pages["code"] = _code;
            _pages.Later("library", () => new LibraryPage(this));
            _pages.Later("settings", () => new SettingsPage());
            PageHost.Content = _home;
            SecondPageBox.ItemsSource = _pageNames.Where(kv => kv.Key != "home" && kv.Key != "settings").Select(kv => new ComboBoxItem { Content = kv.Value, Tag = kv.Key }).ToList();

            // [proje-gezinme] an untouched empty circuit is no tab of its own while another document is open: it is only what
            // the circuit editors keep while nothing else is open, and it stood beside every world as "Yeni Devre"
            var tabs = new System.Windows.Data.ListCollectionView(W.Documents) { Filter = d => d is not OpenDocument { IsPristine: true } doc || doc.IsActive || W.Documents.Count == 1 };
            Tabs.ItemsSource = tabs;
            W.Documents.CollectionChanged += (_, _) => tabs.Refresh();
            W.ActiveDocumentChanged += (_, _) => tabs.Refresh();
            W.PreviewProvider = RenderPreview;
            Loaded += (_, _) => UpdateWorkspaceButton();   // [workspaces]
            Loaded += (_, _) =>
            {
                if (AppSettings.LoadProblem is { } problem) W.Status = problem;   // [atomic] the settings did not read: said, not hidden
                _code.TakeDrafts(() => Navigate("code"));   // [b61-kod-dosyasi] code a crashed run had not saved
            };
            W.ProjectOpened += (_, _) => OnProjectOpened();   // [workspaces] a project brings its own layout back
            W.WorldPreviewProvider = doc => W.ActiveWorld == doc.World ? _world.Scene.RenderPreview() : null;   // [home] drawn from the world, not the screen
            W.PropertyChanged += OnWorkspaceChanged;
            W.ActiveDocumentChanged += (_, _) => OnActiveDocumentChanged();
            W.Simulation.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(SimulationSession.State)) UpdateSimDot();
            };
            W.DocumentChanged += (_, _) => UpdateStats();
            W.WorldChanged += (_, _) => UpdateStats();
            _pcb.BoardCounted += (_, _) => UpdateStats();
            _model.Counted += (_, _) => UpdateStats();   // [parca-sekme] the part's count follows it
            _code.Counted += (_, _) => UpdateStats();
            UpdateTitle();
            UpdateStats();
            UpdateSimDot();
            StatusText.Text = W.Status;

            StateChanged += (_, _) => OnStateChanged();
            SizeChanged += (_, _) =>
            {
                if (AppSettings.Current.UiScaleAuto) ApplyUiScale(AppSettings.Current.UiScale);   // [uiscale] proportional to the window
                FitTitleBar();   // [layout] the title bar at large display scales
                if (WindowState == WindowState.Maximized) FitMaximized();   // moved to another monitor, maximised there
            };
            SourceInitialized += (_, _) => ApplyWindowsCorners();
            ContentRendered += (_, _) => Dispatcher.BeginInvoke(new Action(OfferGuideOnFirstStart), System.Windows.Threading.DispatcherPriority.ApplicationIdle);   // [guide]
            _behavior = new WindowBehavior(this, MaxButton);
            Activated += (_, _) => LogoImage.Opacity = 1;   // the logo stands for the window: dimmed while another has the focus
            if (!App.IsSnapshot) Deactivated += (_, _) => LogoImage.Opacity = 0.55;   // (a picture is of a window in use, whichever one the desktop holds)
            QuietWindow.Watch(this);   // [pencere-kilit] 3D pictures off the screen wait until it stands still
            BuildMenuBar();
            Perf.Start();
            Grid.SetRowSpan(_perf, 3);
            Panel.SetZIndex(_perf, 900);
            Root.Children.Add(_perf);
            _perf.Visibility = AppSettings.Current.ShowPerf ? Visibility.Visible : Visibility.Collapsed;
            Command("view.perf", "Görünüm", "Performans göstergesi", "Ctrl+Alt+P", () => ShowPerf(_perf.Visibility != Visibility.Visible));
            Command("app.settings", "Uygulama", "Ayarlar", "Ctrl+,", () => Navigate("settings"));
            SetupTabDrag();
            SetupTabStrip();   // [tabs] MainWindow.Tabs.cs

            Command("file.newProject", "Dosya", "Yeni proje…", "Ctrl+N", () => NewProject());
            Command("file.newWorld", "Dosya", "Projeye yeni dünya ekle", "Ctrl+Shift+N", () => AddToProject("world"));
            Command("file.open", "Dosya", "Aç", "Ctrl+O", () => OnOpen(this, new RoutedEventArgs()));
            Command("file.check", "Dosya", "Projeyi denetle", string.Empty, () => CheckProject(quiet: false));   // [integrity]
            Command("file.versions", "Dosya", "Önceki sürümler", string.Empty, ShowVersions);   // [versions]
            Command("file.map", "Dosya", "Proje haritası", string.Empty, ShowProjectMap);   // [l11]
            Command("file.save", "Dosya", "Kaydet", "Ctrl+S", () => OnSave(this, new RoutedEventArgs()));
            Command("file.saveAs", "Dosya", "Farklı kaydet", "Ctrl+Shift+S", () => SaveAsCommand());
            Command("tabs.close", "Sekmeler", "Sekmeyi kapat", "Ctrl+W", () => CloseTab(W.ActiveDocument));
            Command("tabs.next", "Sekmeler", "Sonraki sekme", "Ctrl+Tab", () => CycleTab(1));
            Command("tabs.previous", "Sekmeler", "Önceki sekme", "Ctrl+Shift+Tab", () => CycleTab(-1));
            Command("view.fullscreen", "Görünüm", "Tam ekran", "F11", ToggleFullScreen);
            Command("view.fullview", "Görünüm", "Tam görünüm: panelleri gizle / geri getir", "Ctrl+Space", ToggleFullView);   // [dock-min]
            Command("view.split", "Görünüm", "Bölünmüş görünüm", "Ctrl+\\, Ctrl+<", ToggleSplit);
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape && _fullScreen)
                {
                    ToggleFullScreen();
                    e.Handled = true;
                }
            };
            // a menu's command that builds its row again (delete, remove, fold) left the keyboard nowhere: Ctrl+Z did nothing
            // until a click; the page takes the keys again
            EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.ClosedEvent, new RoutedEventHandler((_, _) =>
                Dispatcher.BeginInvoke(new Action(RefocusPage), System.Windows.Threading.DispatcherPriority.Input)));
            Grid.SetRowSpan(_palette, 3);
            Panel.SetZIndex(_palette, 1000);
            Root.Children.Add(_palette);
            Command("app.palette", "Uygulama", "Komut paleti", "Ctrl+K, Ctrl+Shift+P", OpenPalette);
            ApplyStartupSettings();
            SetupRail();
            SetupExplorer();   // [l11] MainWindow.Explorer.cs
            SetupHelp();
            SetupDebugger();   // [debug] MainWindow.Debug.cs
            SetupProblems();   // [problems] MainWindow.Problems.cs
            Command("view.problems", "Görünüm", "Sorunlar", string.Empty, () => OnProblems(this, new RoutedEventArgs()));
            PageShortcuts.RegisterAll();   // [keys] the schematic and PCB editors' own keys, rebindable too
            ApplyShortcuts();   // [keys] every Command(...) above
            AppSettings.Changed += (_, _) => ApplyUiScale(AppSettings.Current.UiScale);
            Simulation.SimThread.OnTick(_autosave, () => Autosave());
            _autosave.Start();
        }

        /// <summary>The page takes the keyboard when it went nowhere (its element gone, or only the window holding it).</summary>
        internal void RefocusPage()
        {
            if (!IsActive || PageHost.Content is not FrameworkElement page) return;
            if (Keyboard.FocusedElement is UIElement now && now != this && now.IsVisible && PresentationSource.FromVisual(now) != null) return;
            if (!page.Focusable)
            {
                page.Focusable = true;
                page.FocusVisualStyle = null;
            }

            Keyboard.Focus(page);
        }

        // ================================================================ tab menu

        private void OnTabMenu(object sender, MouseButtonEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is not OpenDocument doc) return;
            var menu = new ContextMenu();
            // [tabs] pin, close (pinned tabs stay), open the last closed one again
            menu.Items.Add(MenuItem(doc.IsPinned ? "Sabitlemeyi kaldır" : "Sabitle", null, () => doc.IsPinned = !doc.IsPinned));
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuItem("Kapat", "Ctrl+W", () => CloseTab(doc)));
            menu.Items.Add(MenuItem("Diğerlerini kapat", null, () => CloseOthers(doc)));
            menu.Items.Add(MenuItem("Sağdakileri kapat", null, () =>
            {
                int i = W.Documents.IndexOf(doc);
                foreach (var d in W.Documents.Skip(i + 1).Where(d => !d.IsPinned).ToList()) CloseTab(d);
            }));
            menu.Items.Add(MenuItem("Sabitlenmemişlerin hepsini kapat", null, () =>
            {
                foreach (var d in W.Documents.Where(d => !d.IsPinned).ToList()) CloseTab(d);
            }));
            var reopen = MenuItem("Kapatılan sekmeyi yeniden aç", "Ctrl+Shift+T", ReopenClosedTab);
            reopen.IsEnabled = W.ClosedFiles.Count > 0;
            menu.Items.Add(reopen);
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuItem(doc.IsEmbedded ? "Dünyaya işle" : "Kaydet", "Ctrl+S", () =>
            {
                W.Activate(doc);
                OnSave(this, new RoutedEventArgs());
            }));
            menu.Items.Add(MenuItem(doc.IsEmbedded ? "Ayrı proje olarak kaydet…" : "Farklı kaydet…", "Ctrl+Shift+S", () =>
            {
                W.Activate(doc);
                SaveAs();
            }));
            if (doc.FilePath != null)
            {
                string path = doc.FilePath;
                menu.Items.Add(MenuItem("Klasörde göster", null, () => RevealInExplorer(path, false)));
                menu.Items.Add(MenuItem("Dosya yolunu kopyala", null, () => Clipboard.SetText(path)));
            }

            if (doc.Kind == DocumentKind.Design && !doc.IsEmbedded)
            {
                menu.Items.Add(new Separator());
                menu.Items.Add(MenuItem("Bu devreyi yeni bir dünyaya koy", null, () =>
                {
                    W.Activate(doc);
                    W.FlushActiveDesign();
                    var world = WorldDocument.Empty(doc.BaseTitle + " dünyası");
                    WorldRobots.PlaceProject(world, doc.Package, W.Library, doc.FilePath, new WorldPose());
                    NewWorld(world);
                }));
            }

            menu.PlacementTarget = (UIElement)sender;
            menu.IsOpen = true;
            e.Handled = true;
        }

        private void CloseOthers(OpenDocument keep)
        {
            foreach (var d in W.Documents.Where(d => d != keep && !d.IsPinned && d.OwnerWorld != keep && keep.OwnerWorld != d).ToList()) CloseTab(d);
        }

        internal static void RevealInExplorer(string path, bool folder)
        {
            try
            {
                if (folder) Directory.CreateDirectory(path);
                string args = folder ? "\"" + path + "\"" : "/select,\"" + path + "\"";
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.ComponentModel.Win32Exception)
            {
                W.Status = "Açılamadı: " + Lang.Of(ex);
            }
        }

        // ================================================================ tabs

        private void OnTabLoaded(object sender, RoutedEventArgs e)
        {
            if (sender is not ActivatableBorder tab) return;
            tab.Activate = () =>   // the close button's click is its own
            {
                if (tab.DataContext is not OpenDocument doc) return;
                if (doc == W.ActiveDocument) ShowDocumentPage(doc);   // [parca-sekme] the tab in front, clicked from another page
                else W.Activate(doc);
            };
        }

        private void OnTabMiddle(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Middle && (sender as FrameworkElement)?.DataContext is OpenDocument { IsPinned: false } doc)
            {
                CloseTab(doc);
                e.Handled = true;
            }
        }

        private void OnTabClose(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is OpenDocument doc) CloseTab(doc);
            e.Handled = true;
        }

        private void OnTabsWheel(object sender, MouseWheelEventArgs e)
        {
            TabScroll.ScrollToHorizontalOffset(TabScroll.HorizontalOffset - e.Delta / 3.0);
            e.Handled = true;
        }

        public void CloseTab(OpenDocument doc)
        {
            if (!ConfirmDiscard(doc)) return;
            if (doc.Kind == DocumentKind.World && doc == W.ActiveDocument) _world.StopSimulation();
            W.Close(doc);
        }

        private void CycleTab(int step)
        {
            int n = W.Documents.Count;
            if (n < 2) return;
            int i = W.Documents.IndexOf(W.ActiveDocument);
            W.Activate(W.Documents[((i + step) % n + n) % n]);
        }

        private static T? FindParent<T>(DependencyObject d) where T : DependencyObject
        {
            while (d != null)
            {
                if (d is T t) return t;
                d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }

            return null;
        }

        // ================================================================ chrome

        private void OnWorkspaceChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(Workspace.Title):
                case nameof(Workspace.FilePath):
                    UpdateTitle();
                    break;
                case nameof(Workspace.Status):
                    StatusText.Text = W.Status;
                    break;
            }
        }

        private void UpdateTitle()
        {
            Title = "RobotWin Studio — " + W.Title + (W.FilePath != null ? "  ·  " + Path.GetFileName(W.FilePath) : string.Empty);
        }

        private void UpdateStats()
        {
            // [ui-review] Başlangıç, Ayarlar and Kütüphane have nothing to count; the empty circuit the app starts with is
            // no tab on them until it is used (it is still the document the editors open on)
            bool editorless = _current is "home" or "settings" or "library";
            var doc = W.ActiveDocument;
            bool pristine = W.Documents.Count == 1 && doc.Kind == DocumentKind.Design && doc.FilePath == null && !doc.IsDirty && W.Schematic.Parts.Count == 0;
            var tabs = editorless && pristine ? Visibility.Collapsed : Visibility.Visible;
            if (TabScroll.Visibility != tabs)
            {
                TabScroll.Visibility = tabs;
                TabList.Visibility = tabs;
            }

            if (editorless)
            {
                StatsText.Text = string.Empty;
                return;
            }

            if (_current == "code")
            {
                StatsText.Text = _code.Counts;
                return;
            }

            var world = W.ActiveWorld;
            if (world != null)
            {
                StatsText.Text = Count(world.Objects.Count, "1 nesne", "{0} nesne") + " · " + Count(world.Cables.Count, "1 kablo", "{0} kablo") + " · " + Count(world.Joints.Count, "1 bağlantı", "{0} bağlantı");
                return;
            }

            if (doc.Kind == DocumentKind.Part || _current == "model")
            {
                // [parca-sekme] the part's own count (it showed the circuit's parts and wires behind it)
                StatsText.Text = _model.Counts;
                return;
            }

            var s = W.Schematic;
            if (_current == "pcb" && _pcb.ShownBoard is { } board)   // [b48-ikinci-kart] the board on the screen
            {
                StatsText.Text = Count(board.Components.Count, "1 parça", "{0} parça") + " · " + Count(board.Tracks.Count, "1 yol", "{0} yol") + " · " + Count(board.Vias.Count, "1 via", "{0} via");
                return;
            }

            StatsText.Text = Count(s.Parts.Count, "1 parça", "{0} parça") + " · " + Count(s.Wires.Count, "1 kablo", "{0} kablo");
        }

        /// <summary>A count in words, one and many apart so that each language says both ("1 object", "3 objects").</summary>
        private static string Count(int n, string one, string many) =>
            n == 1 ? Lang.T(one) : string.Format(System.Globalization.CultureInfo.CurrentCulture, Lang.T(many), n);

        private void UpdateSimDot()
        {
            SimDot.Fill = W.Simulation.State switch
            {
                SimState.Running => (Brush)FindResource("B.Accent"),
                SimState.Paused => (Brush)FindResource("B.TextSecondary"),
                _ => (Brush)FindResource("B.TextMuted")
            };
        }

        private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

        private void OnMaximize(object sender, RoutedEventArgs e) =>
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

        private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

        /// <summary>
        /// [layout] The title bar at large display scales (D2 "Erişilebilirlik ve DPI"; Shell/LayoutAudit.cs found the window
        /// buttons pushed out at 200 %): under 1280 device-independent pixels the workspace button keeps its icon and the
        /// split, detach and focus buttons step aside (the Pencere menu and their keys keep them); under 1100 the new / open /
        /// save buttons do too (the Dosya menu, Ctrl+N / O / S). The logo stays.
        /// </summary>
        private void FitTitleBar()
        {
            double w = ActualWidth / Math.Max(0.01, _uiScale);   // the interface's own width (scaled, it may have room again)
            var narrow = w < 1280 ? Visibility.Collapsed : Visibility.Visible;
            var narrower = w < 1100 ? Visibility.Collapsed : Visibility.Visible;
            WorkspaceLabel.Visibility = narrow;
            SplitButton.Visibility = narrow;
            DetachButton.Visibility = narrow;
            FocusButton.Visibility = narrow;
            QuickFile.Visibility = narrower;
        }

        /// <summary>[proje] The boards of the world on the World page (for the project explorer): their id and name.</summary>
        internal System.Collections.Generic.IReadOnlyList<(string Id, string Name)> ActiveWorldBoards()
        {
            // the world in hand: the active one, or the one whose board is open in the circuit editors (a Montaj's boards
            // are its circuit's, listed under the circuit)
            var a = W.ActiveDocument;
            var worldDoc = a.Kind == DocumentKind.World ? a : a.OwnerWorld;
            if (worldDoc?.World is not { } world || worldDoc.IsMontaj) return System.Array.Empty<(string, string)>();
            return world.Objects.Where(o => o.Kind == RobotTwin.CoreSim.Sandbox.WorldObjectKind.Board
                                            || (o.PartId != null && W.Library.Find(o.PartId)?.Symbol == RobotTwin.CoreSim.Design.SymbolKind.Board))
                .Select(o => (o.Id, string.IsNullOrEmpty(o.Name) ? o.Id : o.Name)).ToList();
        }

        /// <summary>[proje-gezinme] The world board open in the circuit editors now (its object's id), if one is.</summary>
        internal string? OpenWorldBoardId()
        {
            var a = W.ActiveDocument;
            if (a.Kind == DocumentKind.World) return _current == "code" ? _code.OpenWorldBoard() : null;   // a plain board's code, its world in hand
            if (a.OwnerWorld?.World is not { } world || a.DesignId == null) return null;
            return world.Objects.FirstOrDefault(o => o.DesignId == a.DesignId)?.Id;
        }

        /// <summary>
        /// [proje-gezinme] Opens a board of the world in hand on the schematic, PCB or code page. With another of its boards
        /// open, its world is taken up first: the World page opens boards of the active world only, and did nothing.
        /// </summary>
        internal void OpenWorldBoard(string id, string page)
        {
            if (W.ActiveDocument.OwnerWorld is { } owner) W.Activate(owner);
            if (page == "code" && W.ActiveWorld?.Find(id) is { Kind: not RobotTwin.CoreSim.Sandbox.WorldObjectKind.Board })
            {
                // a plain Arduino or ESP32: its program is written into it as it stands; it does not become a board design
                _code.WantBoard(id);
                ShowPage("code");
                return;
            }

            if (!_world.OpenBoard(id)) return;
            if (page == "code") _code.WantBoard(id);
            ShowPage(page);
        }

        /// <summary>
        /// [proje-gezinme] Opens a view of a circuit file: the circuit is made the one in hand first (open, or activated if
        /// it is open), then its schematic, PCB, code or Montaj is shown. The views showed whatever circuit was last active.
        /// </summary>
        internal void OpenCircuitView(string path, string page)
        {
            var doc = W.Documents.FirstOrDefault(d => d.Kind == DocumentKind.Design && !d.IsEmbedded && d.FilePath != null
                                                      && string.Equals(System.IO.Path.GetFullPath(d.FilePath), System.IO.Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase));
            if (doc == null)
            {
                W.Open(path);
                doc = W.Documents.FirstOrDefault(d => d.Kind == DocumentKind.Design && d.FilePath != null
                                                      && string.Equals(System.IO.Path.GetFullPath(d.FilePath), System.IO.Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase));
            }

            if (doc == null) return;
            W.Activate(doc);
            Navigate(page);
        }

        private void OnStateChanged()
        {
            // WindowBehavior asks for the work area; whatever Windows gave, the content is kept inside what can be seen
            FitMaximized();
            MaxButton.ToolTip = WindowState == WindowState.Maximized ? "Önceki boyuta getir" : "Ekranı kapla";
            MaxIcon.Data = (Geometry)FindResource(WindowState == WindowState.Maximized ? "I.Restore" : "I.Maximize");
        }

        /// <summary>
        /// Maximised, the content stays inside the work area by however much the window reaches past it (measured, after
        /// Windows placed it; again when it moves to another monitor); otherwise it fills the window.
        /// </summary>
        private void FitMaximized()
        {
            Root.Margin = new Thickness(0);
            if (WindowState != WindowState.Maximized) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (WindowState == WindowState.Maximized && _behavior != null) Root.Margin = _behavior.Overhang();
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        private void ApplyWindowsCorners()
        {
            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                int round = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));
                int dark = 1;
                DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
            }
            catch (DllNotFoundException)
            {
            }
            catch (EntryPointNotFoundException)
            {
            }
        }

        private static void ApplyDarkTitle(Window w)
        {
            try
            {
                var hwnd = new WindowInteropHelper(w).Handle;
                int dark = 1;
                DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
            }
            catch (DllNotFoundException)
            {
            }
            catch (EntryPointNotFoundException)
            {
            }
        }
    }

    /// <summary>Shown in the main window while its page lives in a separate window.</summary>
    internal sealed class DetachedPlaceholder : UserControl
    {
        public DetachedPlaceholder(string page, Action focus, Action dock)
        {
            var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            panel.Children.Add(new TextBlock { Text = page + " ayrı pencerede açık", FontSize = Shell.TypeScale.Heading, HorizontalAlignment = HorizontalAlignment.Center });
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            var show = new Button { Content = "Pencereye git", Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(14, 6, 14, 6) };
            show.Click += (_, _) => focus();
            var back = new Button { Content = "Ana pencereye geri al", Padding = new Thickness(14, 6, 14, 6) };
            back.Click += (_, _) => dock();
            buttons.Children.Add(show);
            buttons.Children.Add(back);
            panel.Children.Add(buttons);
            Content = panel;
            panel.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "B.TextSecondary");
        }
    }

    public sealed class RelayCommand : ICommand
    {
        private readonly Action _action;

        public RelayCommand(Action action)
        {
            _action = action;
        }

        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter) => _action();
    }
}
