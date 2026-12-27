using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Pcb;
using RobotWin.Studio.Branding;
using RobotWin.Studio.Examples;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio
{
    public partial class App : Application
    {
        /// <summary>Set by a snapshot preparation step to render something other than the main window (a dialog).</summary>
        internal static FrameworkElement? SnapshotTarget { get; set; }

        /// <summary>[goruntu-bekle] What the picture waits for besides --wait (a render of the world): taken a moment after it is done, however fast the machine is.</summary>
        internal static System.Threading.Tasks.Task? SnapshotHold { get; set; }

        /// <summary>A --snapshot (or other unattended) run: nothing may wait for an answer.</summary>
        internal static bool IsSnapshot { get; private set; }

        /// <summary>Where the snapshot goes (checks write their log beside it).</summary>
        internal static string? SnapshotPath { get; private set; }

        protected override void OnExit(ExitEventArgs e)
        {
            Shell.Backups.EndSession();   // [backup] a normal exit
            Render.GpuRenderer.ReleaseAll();   // [cikis-karti] or the graphics driver keeps the process for 15 to 20 s
            Render.GpuComputeDevice.ReleaseAll();
            base.OnExit(e);
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            Activated += (_, _) => Simulation.RunPriority.InFront = true;
            Deactivated += (_, _) => Simulation.RunPriority.InFront = false;
            // [fmu-ayri] The app is its own FMU host: an FMU runs in a copy of it started with --fmu-sandbox, which serves it over
            // its standard streams as RobotWin.Headless does, and exits; no window, no profile, nothing else loaded
            if (e.Args.Contains("--fmu-sandbox") || e.Args.Contains("--script-sandbox"))
            {
                // [e-ayri-surec] someone else's code runs at low integrity when asked: it cannot write the user's files
                if (e.Args.Contains("--low") && !RobotTwin.CoreSim.Fmi.SandboxSecurity.LowerSelf()) Console.Error.WriteLine("could not lower the process's integrity");
                var input = new System.IO.StreamReader(Console.OpenStandardInput(), new System.Text.UTF8Encoding(false));
                var output = RobotTwin.CoreSim.Fmi.AnswerStream.Take();   // [fmu-saglam] what the code prints stays out of the answers
                if (e.Args.Contains("--script-sandbox")) Environment.Exit(RobotTwin.CoreSim.Sdk.Scripting.ScriptSandboxHost.Serve(input, output));   // [e-ayri-surec] a world's C# scripts
                RobotTwin.CoreSim.Fmi.FmuInstance.Isolate = false;
                Environment.Exit(RobotTwin.CoreSim.Fmi.FmuSandboxHost.Serve(input, output));
            }

            // [per-gpu] the core's computations that may run on the GPU (an analysis's airflow) get the app's Direct3D 11
            RobotTwin.CoreSim.Compute.GpuCompute.Provider = () => Render.GpuComputeDevice.TryCreate();

            // [fmu-ayri] FMUs run in a process of their own: RobotWin.Headless beside the app when it is there, else a copy of the app
            if (RobotTwin.CoreSim.Fmi.SandboxedFmuInstance.FindHost() == null && Environment.ProcessPath is { } self)
                RobotTwin.CoreSim.Fmi.SandboxedFmuInstance.HostPath = self;
            CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("tr-TR");
            DispatcherUnhandledException += OnUnhandled;
            Shell.WindowTitle.Install();   // every window's title bar in the theme's lightness (the render window's stood white)
            Simulation.SimThread.TurnsCamera = () => System.Windows.Input.Mouse.Captured is World.WorldScene { TurnsCamera: true };   // [kare-beklemez]
            Simulation.SimThread.OnlyCamera = act => ((System.Windows.Input.Mouse.Captured ?? System.Windows.Input.Mouse.DirectlyOver) switch   // [tekerlek-beklemez]
            {
                World.WorldScene scene => scene,
                System.Windows.Controls.Viewport3D view => System.Windows.Media.VisualTreeHelper.GetParent(view) as World.WorldScene,
                _ => null
            })?.OnlyCamera(act) == true;
            Simulation.SimThread.Install(Dispatcher);   // [perf] the UI thread holds the simulation gate while it handles anything

            var args = e.Args;
            string? Arg(string name)
            {
                int i = Array.IndexOf(args, name);
                return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
            }

            _endsOnError = args.Any(a => a.StartsWith("--", StringComparison.Ordinal));   // the commands from here to the API's show nothing

            // Called by the installer / uninstaller.
            if (args.Contains("--register-file-types") || args.Contains("--unregister-file-types"))
            {
                try
                {
                    if (args.Contains("--register-file-types")) Shell.FileAssociations.Register();
                    else Shell.FileAssociations.Unregister();
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException || ex is IOException)
                {
                    Shutdown(1);
                    return;
                }

                Shutdown(0);
                return;
            }

            // [rollback] Called by the installer after it installed: the runtime starts, the app's assemblies, its resources,
            // the part catalogue and the language packs load. 0 when they do; nothing is shown and nothing is written.
            if (args.Contains("--startup-check"))
            {
                int code = 0;
                try
                {
                    code = System.Linq.Enumerable.Any(RobotTwin.CoreSim.Design.PartLibrary.Default.Parts) ? 0 : 3;
                    foreach (var (id, _) in Shell.Lang.Available()) Shell.Lang.Load(id);
                    Shell.Lang.Load("tr");
                    if (FindResource("Btn.Ghost") == null) code = 4;
                    _ = new System.Windows.Controls.Button { Style = (Style)FindResource("Btn.Ghost") };   // the theme's styles parse
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    code = 2;
                }

                Shutdown(code);
                return;
            }

            if (Arg("--export-logo") is { } logoDir)
            {
                Logo.Export(logoDir);
                Shutdown(0);
                return;
            }

            if (Arg("--gallery") is { } galleryDir)
            {
                Models3D.ModelGallery.ShowPins = args.Contains("--gallery-pins");
                // Contact sheets of every 3D component model (visual check of the model library).
                int cols = Arg("--gallery-columns") is { } gc ? int.Parse(gc, CultureInfo.InvariantCulture) : 4;
                var tile = (Arg("--gallery-tile") ?? "460x340").Split('x');
                Models3D.ModelGallery.Export(galleryDir, Arg("--gallery-filter"), cols, int.Parse(tile[0], CultureInfo.InvariantCulture), int.Parse(tile[1], CultureInfo.InvariantCulture));
                Shutdown(0);
                return;
            }

            if (Arg("--esp32-compat") is { } compatReport)
            {
                Shutdown(Esp32CompatCommand(compatReport));   // [esp32hw] every ESP32 sketch of the templates, built for the real chip
                return;
            }

            if (Arg("--esp32-compare") is { } compareReport)
            {
                // [esp32hw] stage 6: every ESP32 world template in both modes, the differences in a markdown report
                // 8 s by default: long enough for the templates' setup (the quad calibrates its IMU for 2 s, takes off at 4 s).
                double seconds = double.TryParse(Arg("--esp32-seconds"), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) && s > 0 ? s : 8.0;
                Shutdown(Firmware.Esp32ModeComparison.Run(compareReport, seconds, Arg("--esp32-compare-filter")));
                return;
            }

            if (Arg("--esp32-libs") is { } libsReport && Arg("--esp32-libroot") is { } libRoot)
            {
                // [libs] popular third-party libraries on the ESP32, built and run in both modes; the table in a markdown report
                double seconds = double.TryParse(Arg("--esp32-seconds"), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) && s > 0 ? s : 6.0;
                Shutdown(Firmware.Esp32LibraryMatrix.Run(libsReport, Path.GetFullPath(libRoot), seconds, Arg("--esp32-libs-filter")));
                return;
            }

            if (Arg("--run-parity") is { } parityReport)
            {
                // [per-surec] every world template through the page's session and through the API's runner; 1 = one of them differs
                double paritySeconds = double.TryParse(Arg("--parity-seconds"), NumberStyles.Float, CultureInfo.InvariantCulture, out var rs) && rs > 0 ? rs : 5.0;
                Shutdown(Simulation.RunParity.Run(Path.GetFullPath(parityReport), Arg("--parity-only")?.Split(',', StringSplitOptions.RemoveEmptyEntries), paritySeconds, Arg("--parity-share") is { } share ? Path.GetFullPath(share) : null));
                return;
            }

            if (Arg("--perf-check") is { } perfReport)
            {
                // [perf] every world template headless, its cost per simulated second against a baseline; 1 = a regression
                double perfSeconds = double.TryParse(Arg("--perf-seconds"), NumberStyles.Float, CultureInfo.InvariantCulture, out var ps) && ps > 0 ? ps : 1.0;
                double perfTolerance = double.TryParse(Arg("--perf-tolerance"), NumberStyles.Float, CultureInfo.InvariantCulture, out var pt) && pt > 0 ? pt / 100 : 0.25;
                if (Shell.PerfCheck.RunFullyOptimised(args) is { } childExit)
                {
                    Shutdown(childExit);
                    return;
                }

                Shutdown(Shell.PerfCheck.Run(perfReport, Arg("--perf-baseline"), args.Contains("--perf-update"), perfSeconds, perfTolerance, Arg("--perf-filter")?.Split(','), Arg("--perf-json")));
                return;
            }

            if (Arg("--longrun") is { } longReport)
            {
                // [longrun] every world template headless for minutes: halts, NaN poses, failures, memory growth; 1 = a problem
                double longSeconds = double.TryParse(Arg("--longrun-seconds"), NumberStyles.Float, CultureInfo.InvariantCulture, out var ls) && ls > 0 ? ls : 120;
                Shutdown(Shell.LongRun.Run(longReport, longSeconds, Arg("--longrun-filter")?.Split(',')));
                return;
            }

            if (Arg("--experiment") is { } experimentSpec)
            {
                // [experiment] a designed experiment headless (App.Experiment.cs)
                Shutdown(ExperimentCommand(experimentSpec, Arg("--experiment-world"), Arg("--experiment-out")));
                return;
            }

            if (Arg("--esp32-build") is { } esp32Sketch)
            {
                // [esp32hw] --esp32-build sketch.ino [--esp32-out folder] [--esp32-install]: the hardware-compatible build of
                // a sketch for a real ESP32, without a window; the images go to the folder, the log to the console's file.
                Shutdown(Esp32BuildCommand(esp32Sketch, Arg("--esp32-out"), args.Contains("--esp32-install")));
                return;
            }

            if (Arg("--render-test") is { } renderTestPath)
            {
                Shutdown(Render.RenderSelfTest.Run(renderTestPath));   // [render] the scene mirror and the GPU renderer, drawn and read back
                return;
            }

            if (Arg("--render-compat") is { } renderCompatPath)
            {
                Shutdown(Render.RenderCompat.Run(renderCompatPath));   // [d15-1] the renderer on every graphics card and feature level
                return;
            }

            if (Shell.PluginCli.TryRun(args, out int pluginCode))   // [plugin-security] --plugin-keygen / --plugin-sign / --plugin-check
            {
                Shutdown(pluginCode);
                return;
            }

            if (args.Contains("--selftest"))
            {
                int code = SelfTest(Arg("--selftest-out"));
                Shutdown(code);
                return;
            }

            _endsOnError = false;
            if (Automation.StudioApiHost.TryRun(this, args)) return;   // [api] --api <port> / --bake-geometry: windowless automation server

            Shell.Themes.Apply();   // [theme] before any window takes the brushes
            // [lang] the language pack, before any window is built (--lang en: this run only)
            // Command-line runs (pictures, checks, benches) speak Turkish unless --lang says otherwise: their checks and
            // the guide's pictures are written for it. The app itself opens in the language of the settings.
            bool automated = args.Any(a => a is "--snapshot" or "--selftest" or "--bench" or "--soak" or "--startup-report" or "--overlap-report" or "--gallery" or "--api");
            Shell.Lang.Load(Arg("--lang") ?? (automated ? "tr" : Shell.AppSettings.Current.Language));
            RobotTwin.CoreSim.Sandbox.ProjectAssembly.Words = Shell.Lang.T;   // [lang] an assembly's part names in the language in use
            Shell.SearchMenu.RegisterEverywhere();   // [men-arama] a letter typed into a long right-click menu searches it
            Shell.MenuOrder.RegisterEverywhere();   // [men-ortak] every right-click menu in one order, its shortcuts from one table
            if (Shell.Lang.Current != "tr")
            {
                // Numbers and dates in the language's own way (1.5 mm, not 1,5 mm), on every thread from here on.
                CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = Shell.Lang.Culture;
                CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = Shell.Lang.Culture;
            }

            if (Arg("--lang-missing") is { } missingLog)
            {
                // [lang] every text the pack had no translation for in this run (windows, canvases, messages), at exit
                Shell.Lang.Misses = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
                Exit += (_, _) =>
                {
                    var lines = Shell.Lang.MissesSoFar().Select(s => System.Text.Json.JsonSerializer.Serialize(new { page = "run", s }, new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
                    File.AppendAllLines(missingLog, lines);
                };
            }

            // [render] --renderer gpu|wpf — this run only (nothing is saved): who draws the 3D views.
            if (Arg("--renderer") is { } rendererArg) Shell.AppSettings.Current.Renderer3D = rendererArg;
            if (Arg("--quality") is { } qualityArg) Shell.AppSettings.Current.Quality3D = qualityArg;   // [quality] low|medium|high, this run only
            if (Arg("--sim-thread") is { } simThreadArg) Shell.AppSettings.Current.SimulationThread = simThreadArg != "off";   // [perf] A/B with --bench
            if (Arg("--compute") is { } computeArg) Shell.AppSettings.Current.ComputeDevice = computeArg;   // [per-gpu] auto|cpu|gpu, this run only
            RobotTwin.CoreSim.Compute.GpuCompute.Preference = Render.GpuComputeDevice.PreferenceOf(Shell.AppSettings.Current.ComputeDevice);
            RobotTwin.CoreSim.Localization.Translate = Shell.Lang.T;   // [lang] what the simulator writes into files (BOM …)
            Shell.Lang.Install();
            Shell.ReaderNames.Install();   // [okuyucu-adi] an icon's button is named by its tooltip, in every language
            Shell.StartupSplash.Open();   // [startup] the first window, on its own thread
            Shell.Backups.BeginSession();   // [backup] a run left open by a crash shows on the start page
            Shell.StartupTrace.Mark("Parça kütüphanesi yükleniyor", 0.05);
            Shell.UserLibrary.LoadAll(RobotTwin.CoreSim.Design.PartLibrary.Default);
            Shell.StartupTrace.Mark("Arayüz hazırlanıyor", 0.25);
            var window = new MainWindow();
            MainWindow = window;
            window.ContentRendered += (_, _) =>
            {
                Shell.StartupTrace.Mark("İlk çizim", 1);
                Shell.StartupSplash.Finish(window);
                if (!automated || Shell.Unattended.Benchmarking)
                {
                    // [akicilik-olcum] once it has settled: the engine's code ready before the first run
                    var warm = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromSeconds(1) };
                    warm.Tick += (_, _) =>
                    {
                        warm.Stop();
                        Simulation.EngineWarmUp.Begin();
                    };
                    warm.Start();
                }

                if (Arg("--startup-report") is { } report)
                {
                    // measured: the timings, then out (after the window has had a moment to settle)
                    var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                    t.Tick += (_, _) =>
                    {
                        t.Stop();
                        Shell.StartupTrace.Mark("İlk çizimden 400 ms sonra", 1);
                        var (exact, patterns) = Shell.Lang.Size;
                        File.WriteAllText(report, Shell.StartupTrace.Report() + $"\ndil: {Shell.Lang.Current}, {exact} metin, {patterns} kalıp, etkin {Shell.Lang.Active}; 'Ayarlar' → '{Shell.Lang.T("Ayarlar")}'\n");
                        window.ForceClose();
                    };
                    t.Start();
                }
            };

            if (Arg("--frame-check") is { } framePath)
            {
                // [ui-sablon-kadraj] every circuit example and world template opened in the window, its framing checked
                window.Width = 1600;
                window.Height = 1000;
                window.Left = -3000;
                window.ShowActivated = false;
                window.ShowInTaskbar = false;
                window.Show();
                window.Dispatcher.BeginInvoke(new Action(async () =>
                {
                    var log = new System.Text.StringBuilder();
                    int bad = 0;
                    async System.Threading.Tasks.Task Idle() => await window.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    foreach (var ex in ExampleProjects.All)
                    {
                        Workspace.Current.Load(ex.Build(), null);
                        window.Navigate("schematic");
                        await Idle();
                        var p = window.SchematicFitProblems();
                        bad += p.Count > 0 ? 1 : 0;
                        log.AppendLine($"devre {ex.Id,-24} " + (p.Count == 0 ? "tamam" : string.Join("; ", p)));
                        File.WriteAllText(framePath, log.ToString());
                    }

                    foreach (var t in Examples.WorldTemplates.All)
                    {
                        window.NewWorld(t.Build());
                        window.Navigate("world");
                        await Idle();
                        await Idle();
                        var p = window.WorldFramingProblems();
                        bad += p.Count > 0 ? 1 : 0;
                        log.AppendLine($"dünya {t.Id,-24} " + (p.Count == 0 ? "tamam" : string.Join("; ", p)));
                        File.WriteAllText(framePath, log.ToString());
                    }

                    log.AppendLine($"sonuç: {bad} şablonda sorun");
                    File.WriteAllText(framePath, log.ToString());
                    window.ForceClose();
                    Shutdown(bad == 0 ? 0 : 1);
                }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                return;
            }

            if (Arg("--make-covers") is { } coversFolder)
            {
                // [kapak] every template's cover drawn into the app's Branding\Covers (Shell/TemplateCovers.cs)
                window.Left = -3000;
                window.ShowActivated = false;
                window.ShowInTaskbar = false;
                window.Show();
                _endsOnError = true;
                string coverReport = Arg("--covers-report") ?? Path.Combine(coversFolder, "kapaklar.txt");
                window.Dispatcher.BeginInvoke(new Action(async () =>
                {
                    int missing = await Shell.TemplateCovers.MakeAll(coversFolder, coverReport, Arg("--covers-site"));
                    window.ForceClose();
                    Shutdown(missing);
                }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                return;
            }

            if (Arg("--journeys") is { } journeysPath)
            {
                // [proje] the app used as a user would, project after project (MainWindow.Journeys.cs)
                window.Left = -3000;
                window.ShowActivated = false;
                window.ShowInTaskbar = false;
                window.Show();
                int most = int.TryParse(Arg("--journeys-count"), out int m) && m > 0 ? m : int.MaxValue;
                window.Dispatcher.BeginInvoke(new Action(async () =>
                {
                    int failed = await window.RunProjectJourneys(journeysPath, most);
                    window.ForceClose();
                    Shutdown(failed);
                }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                return;
            }

            if (Arg("--overlap-report") is { } overlapPath)
            {
                window.Left = -2000;
                window.ShowActivated = false;
                window.ShowInTaskbar = false;
                window.Show();
                File.WriteAllText(overlapPath, window.OverlapReportAllTemplates());
                window.ForceClose();
                return;
            }

            if (Arg("--bench") is { } benchPath)
            {
                RunBench(window, benchPath, Arg("--bench-seconds"));
                return;
            }

            if (Arg("--bench-circuit") is { } circuitBench)   // [skop-hiz]
            {
                Shell.CircuitBench.Run(window, circuitBench, double.TryParse(Arg("--bench-seconds"), NumberStyles.Float, CultureInfo.InvariantCulture, out double cs) ? cs : 6, (Arg("--bench-filter") ?? "rc-filter").Split(','));
                return;
            }

            if (Arg("--soak") is { } soakPath)
            {
                RunSoak(window, soakPath, Arg("--soak-seconds"));   // [soak] App.Soak.cs
                return;
            }

            if (Arg("--snapshot") is { } splashShot && Arg("--page") == "splash")
            {
                Shell.StartupSplash.RenderPreview(splashShot, 1.25);   // [startup]
                Shutdown(0);
                return;
            }

            if (Arg("--snapshot") is { } snapshotPath)
            {
                IsSnapshot = true;
                SnapshotPath = snapshotPath;
                if (Arg("--recent") is { } recent) Shell.RecentFiles.Override = recent.Split(';');   // [home] cards in the picture
                if (Arg("--page") == "model")
                {
                    // 3D modeller: rendered on its own while it is not part of MainWindow's navigation.
                    window.Navigate("model");
                    Pages.ModelPage.E2eLogPath = Path.ChangeExtension(snapshotPath, ".txt");
                    if (window.CurrentPage != "model")
                    {
                        Pages.ModelPage.RunSnapshot(snapshotPath, Arg("--size"), Arg("--fault"), () => Shutdown(0));
                        return;
                    }
                }

                RunSnapshot(window, snapshotPath, Arg("--page") ?? "home", Arg("--example"), Arg("--simulate"), Arg("--size"), Arg("--fault"), Arg("--wait"));
                return;
            }

            string? file = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal) && File.Exists(a));
            Shell.StartupTrace.Mark("Pencere açılıyor", 0.92);
            if (Shell.Unattended.MeasuringStartup)
            {
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Left = -2200;
                window.ShowActivated = false;
            }

            window.Show();
            if (file != null) window.OpenFile(file);
            else if (!Shell.AppSettings.Current.ShowHomeOnStart && Shell.RecentFiles.Load().FirstOrDefault() is { } last) window.OpenFile(last);
        }

        private string? _lastCrash;
        private int _crashRepeats;

        private Shell.GcWatch? _gcWatch;   // [cop-nedeni] the bench's
        private long _allocMark, _allocUi, _allocRun;
        private (int Carried, int Rebuilt) _cablesMark;

        /// <summary>
        /// Nobody is there to see an error or to close the app: a command without a window, or a snapshot run that is writing what it
        /// was started for. An error then ends the run, with 1 (it stood there until it was killed).
        /// </summary>
        private static bool _endsOnError;

        private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            try
            {
                // The same error raised every frame/layout pass is written once (with a repeat count),
                // and the log rotates at 5 MB so it can never fill the disk.
                string key = e.Exception.GetType().FullName + ":" + e.Exception.Message;
                if (key == _lastCrash)
                {
                    _crashRepeats++;
                }
                else
                {
                    string dir = Path.Combine(RobotWin.Studio.Shell.UserDirs.Roaming, "RobotWinStudio");
                    Directory.CreateDirectory(dir);
                    string log = Path.Combine(dir, "crash.log");
                    if (File.Exists(log) && new FileInfo(log).Length > 5 * 1024 * 1024) File.Move(log, log + ".old", true);
                    string repeats = _crashRepeats > 0 ? $"(önceki hata {_crashRepeats} kez daha tekrarlandı)\n" : string.Empty;
                    File.AppendAllText(log, repeats + $"[{DateTime.Now:O}] {e.Exception}\n\n");
                    _lastCrash = key;
                    _crashRepeats = 0;
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }

            if (_endsOnError)
            {
                Console.Error.WriteLine(e.Exception.GetBaseException().ToString());
                e.Handled = true;
                Shutdown(1);
                return;
            }

            Simulation.SimThread.AfterUnhandledException();   // [perf] an input handler that threw gives its gate hold back
            Workspace.Current.Simulation.Stop();
            Workspace.Current.Status = RobotTwin.CoreSim.SystemFault.Say(e.Exception) ?? "Beklenmeyen hata: " + RobotTwin.CoreSim.Told.Of(e.Exception).Turkish;
            e.Handled = true;
        }

        /// <summary>Renders a page to PNG without user interaction (used for docs and visual checks).</summary>
        private void RunSnapshot(MainWindow window, string path, string page, string? example, string? simulate, string? size, string? fault = null, string? wait = null)
        {
            int w = 1600, h = 960;
            if (size != null)
            {
                var parts = size.Split('x');
                w = int.Parse(parts[0], CultureInfo.InvariantCulture);
                h = int.Parse(parts[1], CultureInfo.InvariantCulture);
            }

            // Narrow sizes emulate the page inside a split view / detached window.
            window.MinWidth = Math.Min(window.MinWidth, w);
            window.MinHeight = Math.Min(window.MinHeight, h);
            window.Width = w;
            window.Height = h;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -w - 200;
            window.Top = 0;
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.Show();

            if (example != null)
            {
                var ex = ExampleProjects.All.FirstOrDefault(x => x.Id == example);
                if (ex != null) Workspace.Current.Load(ex.Build(), null);
            }

            // A file named first on the command line (a project, a KiCad schematic, an FMU …) opens first, as it would without
            // --snapshot. Only the first argument: the options' own values (--snapshot's picture) are files too.
            if (Environment.GetCommandLineArgs().Skip(1).FirstOrDefault() is { } fileArg && !fileArg.StartsWith("--", StringComparison.Ordinal) && File.Exists(fileArg))
                window.OpenFile(fileArg);

            // [esp32hw] --esp32-mode hardware|fast: every ESP32 of this run (circuit and world) in that mode, nothing saved, to
            // see a design on the Xtensa emulator or compare the two modes.
            if (Environment.GetCommandLineArgs().SkipWhile(a => a != "--esp32-mode").Skip(1).FirstOrDefault() is { } espMode)
                RobotTwin.CoreSim.Design.Esp32Parts.RunModeOverride = espMode == "hardware" ? RobotTwin.CoreSim.Design.Esp32Parts.HardwareMode : RobotTwin.CoreSim.Design.Esp32Parts.FastMode;

            if (Environment.GetCommandLineArgs().SkipWhile(a => a != "--theme").Skip(1).FirstOrDefault() is { } themeArg)
            {
                // [theme] --theme pembe:gul — this run only (nothing is saved): every page in that theme and accent.
                var parts = themeArg.Split(':');
                Shell.AppSettings.Current.Theme = parts[0];   // in memory only: a command-line run saves no settings
                if (parts.Length > 1) Shell.AppSettings.Current.Accent = parts[1];
                Shell.Themes.Apply();
            }
            window.Navigate(page);
            // [workspaces] --workspace name: that workspace applied for the picture (nothing of the user's is saved)
            if (Environment.GetCommandLineArgs().SkipWhile(a => a != "--workspace").Skip(1).FirstOrDefault() is { } workspace) window.ApplyWorkspace(workspace);
            // Above the render loop's priority: an off-screen window has no display to pace its frames, so a 3D view there
            // draws as fast as it can and a Background timer would wait behind it for seconds at a time.
            var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(400) };
            int phase = 0;
            // [gif] --snapshot out.gif [--frames 40] [--frame-interval 100] [--frame-scale 0.5]: after the wait, frames of the
            // running page a fixed time apart, written as one looping GIF (the guide's moving pictures)
            string? Opt(string name) => Environment.GetCommandLineArgs().SkipWhile(a => a != name).Skip(1).FirstOrDefault();
            // [video] --snapshot out.frames: the same frames as a GIF's, each a PNG in that folder (frame0000.png …), for
            // put into a video at full colour
            bool frameSet = path.EndsWith(".frames", StringComparison.OrdinalIgnoreCase);
            bool gif = frameSet || path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase);
            int gifCount = int.TryParse(Opt("--frames"), out int fc) && fc > 0 ? fc : 40;
            int gifInterval = int.TryParse(Opt("--frame-interval"), out int fi) && fi >= 20 ? fi : 100;
            double gifScale = double.TryParse(Opt("--frame-scale"), NumberStyles.Float, CultureInfo.InvariantCulture, out double fs0) && fs0 > 0 && fs0 <= 1 ? fs0 : 1;
            var gifCrop = (Opt("--frame-crop") ?? string.Empty).Split(',').Select(x => int.TryParse(x, out int v) ? v : -1).ToArray();   // x,y,w,h in the window's pixels
            double gifStep = double.TryParse(Opt("--frame-step"), NumberStyles.Float, CultureInfo.InvariantCulture, out double st) && st > 0 ? st : gifInterval / 1000.0;   // simulated seconds a frame
            var gifFrames = new System.Collections.Generic.List<byte[]>();
            int gifW = 0, gifH = 0;
            timer.Tick += (_, _) =>
            {
                phase++;
                if (phase == 1)
                {
                    try
                    {
                        window.PrepareSnapshot(page, simulate, fault);
                    }
                    catch (Exception ex)
                    {
                        // [goruntu-hata] what the picture was asked of could not be set up (a world file that is not there): said
                        // and ended. Left to the handler for unexpected errors the window stayed, off screen, with no picture
                        // to take and nobody to close it, until whoever started it gave up (five minutes in the contrast audit)
                        timer.Stop();
                        Console.Error.WriteLine("Görüntü hazırlanamadı: " + (ex is NullReferenceException or IndexOutOfRangeException or InvalidOperationException ? ex.ToString() : ex.Message));   // (one that says nothing of itself: where it was)
                        Shutdown(3);
                        return;
                    }

                    if (Environment.GetCommandLineArgs().Contains("--perf")) window.ShowPerfForSnapshot();   // [perf] this run only
                    // [perf] --memory-log file: the world runs live through --wait while the memory in use after a full
                    // collection is written every two seconds (a long run that leaks shows a rising line).
                    if (Environment.GetCommandLineArgs().SkipWhile(a => a != "--memory-log").Skip(1).FirstOrDefault() is { } memoryPath)
                    {
                        window.ShowPerfForSnapshot();
                        var started = System.Diagnostics.Stopwatch.StartNew();
                        File.WriteAllText(memoryPath, "seconds\tmanaged MB\tworking set MB\tframe\n");
                        var sampler = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromSeconds(2) };
                        sampler.Tick += (_, _) =>
                        {
                            long managed = GC.GetTotalMemory(true);
                            // with the frame's costliest sections: a view that slows down over time shows where
                            File.AppendAllText(memoryPath, string.Format(CultureInfo.InvariantCulture, "{0:0}\t{1:0.0}\t{2:0}\t{3}\n",
                                started.Elapsed.TotalSeconds, managed / 1048576.0, Environment.WorkingSet / 1048576.0, Shell.Perf.Report()));
                        };
                        sampler.Start();
                    }

                    return;
                }

                if (gif && phase == 2 && page == "world") window.SnapshotAdvance(0);   // [gif] a frame's settings (…:clean) drawn before the first frame
                int extra = wait != null ? (int)(double.Parse(wait, CultureInfo.InvariantCulture) / 0.4) : 0;
                if (phase >= 4 + extra && SnapshotHold is { } hold)
                {
                    phase = 4 + extra - 1;
                    if (hold.IsCompleted)
                    {
                        SnapshotHold = null;
                        phase = 1;   // the result drawn: the wait once more, from its start
                    }

                    return;
                }

                if (phase == 4 + extra && SnapshotPress is { } pressed) PressForSnapshot(window, pressed);
                if (phase < 4 + extra + (SnapshotPress != null ? 2 : 0)) return;
                if (gif && gifFrames.Count < gifCount)
                {
                    if (page == "world") window.SnapshotAdvance(gifFrames.Count > 0 ? gifStep : 0);   // the world goes on between frames (the first: as it stands)
                    window.UpdateLayout();
                    var froot = SnapshotTarget ?? (FrameworkElement)window.Content;
                    froot.UpdateLayout();
                    var fdpi = VisualTreeHelper.GetDpi(window);
                    var fshown = froot.LayoutTransform is { } flt && !flt.Value.IsIdentity ? flt.TransformBounds(new Rect(froot.RenderSize)) : new Rect(froot.RenderSize);
                    var frame = new RenderTargetBitmap((int)Math.Ceiling(fshown.Width * fdpi.DpiScaleX), (int)Math.Ceiling(fshown.Height * fdpi.DpiScaleY),
                        96 * fdpi.DpiScaleX, 96 * fdpi.DpiScaleY, PixelFormats.Pbgra32);
                    frame.Render(froot);
                    BitmapSource cut = gifCrop.Length == 4 && gifCrop.All(v => v >= 0) && gifCrop[2] > 0 && gifCrop[3] > 0
                        ? new CroppedBitmap(frame, new Int32Rect(gifCrop[0], gifCrop[1], Math.Min(gifCrop[2], frame.PixelWidth - gifCrop[0]), Math.Min(gifCrop[3], frame.PixelHeight - gifCrop[1])))
                        : frame;
                    BitmapSource scaled = gifScale < 1 ? new TransformedBitmap(cut, new ScaleTransform(gifScale, gifScale)) : cut;
                    gifW = scaled.PixelWidth;
                    gifH = scaled.PixelHeight;
                    var px = new byte[gifW * gifH * 4];
                    new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0).CopyPixels(px, gifW * 4, 0);
                    if (frameSet)
                    {
                        // written as it comes: a video's hundreds of full frames would not fit in memory
                        Directory.CreateDirectory(path);
                        var png = new PngBitmapEncoder();
                        png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(gifW, gifH, 96, 96, PixelFormats.Bgra32, null, px, gifW * 4)));
                        using (var ps = File.Create(Path.Combine(path, $"frame{gifFrames.Count:0000}.png"))) png.Save(ps);
                        px = Array.Empty<byte>();
                    }

                    gifFrames.Add(px);
                    timer.Interval = TimeSpan.FromMilliseconds(gifInterval);
                    if (gifFrames.Count < gifCount) return;
                }

                timer.Stop();
                _endsOnError = true;   // an error from here on has nobody to wait for
                window.UpdateLayout();
                var root = SnapshotTarget ?? (FrameworkElement)window.Content;
                root.UpdateLayout();
                var dpi = VisualTreeHelper.GetDpi(window);
                // [uiscale] a scaled interface: its size on screen, not its own unscaled one
                var shown = root.LayoutTransform is { } lt && !lt.Value.IsIdentity ? lt.TransformBounds(new Rect(root.RenderSize)) : new Rect(root.RenderSize);
                var bmp = new RenderTargetBitmap((int)Math.Ceiling(shown.Width * dpi.DpiScaleX), (int)Math.Ceiling(shown.Height * dpi.DpiScaleY),
                    96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
                bmp.Render(root);
                var shot = WithPopups(bmp, root, dpi);   // [code] open popups (completion list, call tip) are windows of their own
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                if (frameSet)
                {
                    // the frames are already in the folder
                }
                else if (gif)
                {
                    using var gs = File.Create(path);
                    RobotTwin.CoreSim.Analysis.Reports.GifWriter.Write(gs, gifW, gifH, gifFrames, gifInterval);
                }
                else
                {
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(shot));
                    using var fs = File.Create(path);
                    enc.Save(fs);
                }
                // [perf] --perf-report file (with --perf): the frame and its costliest sections at the moment of the picture
                if (Environment.GetCommandLineArgs().SkipWhile(a => a != "--perf-report").Skip(1).FirstOrDefault() is { } perfPath)
                    File.AppendAllText(perfPath, page + (fault != null ? ":" + fault : string.Empty) + " | " + Shell.Perf.Report() + Environment.NewLine);
                // [home] --save-as file: the open document saved as the app saves it (its preview drawn from the design or world)
                if (Environment.GetCommandLineArgs().SkipWhile(a => a != "--save-as").Skip(1).FirstOrDefault() is { } saveAs)
                    Workspace.Current.Save(Path.GetFullPath(saveAs));
                // [theme] --contrast-report file: text that cannot be read on this page in this theme (every window and open
                // popup), added to the file (one per line).
                // [a11y] --keyboard-report file: the controls a mouse can use that the Tab order of the window never reaches
                // [pencere-denetim] a window the state opened beside the main one is what these two look at
                var audited = SnapshotTarget is { } target && Window.GetWindow(target) is { } beside && !ReferenceEquals(beside, window) ? beside : (Window)window;
                if (Environment.GetCommandLineArgs().SkipWhile(a => a != "--keyboard-report").Skip(1).FirstOrDefault() is { } keyboardPath)
                    File.AppendAllLines(keyboardPath, Shell.KeyboardAudit.Find(audited).Select(f => Shell.KeyboardAudit.Line(f, page + (fault != null ? ":" + fault : string.Empty))).Distinct());

                if (Environment.GetCommandLineArgs().SkipWhile(a => a != "--contrast-report").Skip(1).FirstOrDefault() is { } contrastPath)
                {
                    if (double.TryParse(Environment.GetCommandLineArgs().SkipWhile(a => a != "--contrast-min").Skip(1).FirstOrDefault(), NumberStyles.Float, CultureInfo.InvariantCulture, out double cmin) && cmin > 1)
                        Shell.ContrastAudit.Threshold = cmin;   // [theme] a stricter (or looser) bar this run
                    var under = (window.TryFindResource("B.Base") as SolidColorBrush)?.Color ?? Colors.Black;
                    Shell.ContrastAudit.Scene = (bmp, root, dpi.DpiScaleX);   // [theme] text over a 3D view judged against the scene
                    var lines = new System.Collections.Generic.List<string>();
                    foreach (var source in PresentationSource.CurrentSources.OfType<PresentationSource>().ToList())
                        if (source.RootVisual is { } rootVisual)
                            lines.AddRange(Shell.ContrastAudit.Find(rootVisual, under).Select(f => Shell.ContrastAudit.Line(f, page + (fault != null ? ":" + fault : string.Empty), Shell.AppSettings.Current.Theme)));
                    foreach (var source in PresentationSource.CurrentSources.OfType<PresentationSource>().ToList())
                        if (source.RootVisual is { } drawn)
                            lines.AddRange(Shell.ThemeAudit.Find(drawn, page + (fault != null ? ":" + fault : string.Empty), Shell.AppSettings.Current.Theme));
                    File.AppendAllLines(contrastPath, lines.Distinct());
                }

                // [layout] --layout-report file: controls cut off by the window or a clipping panel, or lying over each other, at
                // this window size (the display scale's: 150 % of 1920 × 1080 is 1280 × 720)
                if (Environment.GetCommandLineArgs().SkipWhile(a => a != "--layout-report").Skip(1).FirstOrDefault() is { } layoutPath)
                {
                    var lines = new System.Collections.Generic.List<string>();
                    string size = $"{audited.ActualWidth:0}x{audited.ActualHeight:0}";
                    if (audited.Content is Visual content)
                        lines.AddRange(Shell.LayoutAudit.Find(content).Select(f => Shell.LayoutAudit.Line(f, page + (fault != null ? ":" + fault : string.Empty), size)));
                    if (Shell.WindowBehavior.AskedScreen is { } room && !ReferenceEquals(audited, window) && (audited.ActualWidth > room.Width + 1 || audited.ActualHeight > room.Height + 1))
                        lines.Add($"{page}{(fault != null ? ":" + fault : string.Empty)}\t{size}\tekrandan büyük\t{audited.GetType().Name}\t{audited.Title}\tekran {room.Width:0} × {room.Height:0}");
                    if (ReferenceEquals(audited, window) && window.PageHost.Content is DependencyObject onPage && Shell.ButtonCount.Of(onPage) is { Count: > 0 } buttons)
                        lines.Add($"{page}\t{size}\tdüğme sayısı\t{buttons.Count}\t{string.Join(" | ", buttons)}\t");
                    File.AppendAllLines(layoutPath, lines.Distinct());
                }

                // [align] --align-report file: icons and labels out of line, toolbar rows of uneven centres, heights or icon sizes
                if (Environment.GetCommandLineArgs().SkipWhile(a => a != "--align-report").Skip(1).FirstOrDefault() is { } alignPath)
                {
                    var lines = new System.Collections.Generic.List<string>();
                    foreach (var source in PresentationSource.CurrentSources.OfType<PresentationSource>().ToList())
                        if (source.RootVisual is { } rootVisual)
                            lines.AddRange(Shell.AlignAudit.Find(rootVisual).Select(f => Shell.AlignAudit.Line(f, page + (fault != null ? ":" + fault : string.Empty))));
                    lines.AddRange(Shell.AlignAudit.IconCentres(Application.Current.Resources));
                    File.AppendAllLines(alignPath, lines.Distinct());
                }

                // [lang] --lang-missing file: the page's texts the pack leaves in Turkish, added to the file (one per line).
                if (Environment.GetCommandLineArgs().SkipWhile(a => a != "--lang-missing").Skip(1).FirstOrDefault() is { } missingPath)
                {
                    var missing = Shell.Lang.Untranslated(window);
                    // The event log as a whole (a list shows only the rows in view): each entry's source and message.
                    foreach (var entry in window.RunLogs())
                        foreach (var s in new[] { entry.Device, entry.Message })
                            if (!string.IsNullOrWhiteSpace(s) && s.Any(char.IsLetter) && Shell.Lang.T(s) == s)
                                missing.Add(s);
                    if (page == "library")
                    {
                        // The catalogue and the examples as a whole (a list shows only the rows in view).
                        var lib = RobotTwin.CoreSim.Design.PartLibrary.Default;
                        var data = lib.Parts.SelectMany(p => new[] { p.Name, p.Category, p.Description })
                            .Concat(lib.Presets.SelectMany(p => new[] { p.Name, p.Category, p.Description }))
                            .Concat(ExampleProjects.All.SelectMany(x => new[] { x.Title, x.Description, x.Level }));
                        foreach (var s in data)
                        {
                            if (!string.IsNullOrWhiteSpace(s) && s.Any(char.IsLetter) && Shell.Lang.T(s) == s) missing.Add(s);
                        }
                    }

                    File.AppendAllLines(missingPath, missing.Select(s => System.Text.Json.JsonSerializer.Serialize(new { page, s }, new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping })));
                }

                Workspace.Current.Simulation.Stop();
                window.ForceClose();
            };
            timer.Start();
        }

        /// <summary>Popups the snapshot should draw over the page (each registers itself while open).</summary>
        public static readonly System.Collections.Generic.List<System.Windows.Controls.Primitives.Popup> SnapshotPopups = new System.Collections.Generic.List<System.Windows.Controls.Primitives.Popup>();

        private static string? SnapshotPress => Environment.GetCommandLineArgs().SkipWhile(a => a != "--press").Skip(1).FirstOrDefault();

        /// <summary>--press NAME: the button of that name on the page shown is pressed before the picture, so a menu or a window it opens is in it.</summary>
        private static void PressForSnapshot(DependencyObject from, string name)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
            {
                var child = VisualTreeHelper.GetChild(from, i);
                if (child is System.Windows.Controls.Primitives.ButtonBase { IsVisible: true } b && b.Name == name)
                {
                    b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, b));
                    return;
                }

                PressForSnapshot(child, name);
            }
        }

        /// <summary>The popups open now, menus among them: each is a window of its own whose root's logical parent is the popup.</summary>
        private static System.Collections.Generic.IEnumerable<System.Windows.Controls.Primitives.Popup> OpenPopups() =>
            PresentationSource.CurrentSources.OfType<PresentationSource>().Select(s => s.RootVisual).OfType<FrameworkElement>()
                .Select(r => LogicalTreeHelper.GetParent(r)).OfType<System.Windows.Controls.Primitives.Popup>().Where(p => p.IsOpen && p.Child is FrameworkElement { IsVisible: true });

        private static BitmapSource WithPopups(RenderTargetBitmap page, FrameworkElement root, DpiScale dpi)
        {
            var open = SnapshotPopups.Where(p => p.IsOpen && p.Child is FrameworkElement { IsVisible: true }).ToList();
            if (SnapshotPress != null) open.AddRange(OpenPopups().Where(p => !open.Contains(p)));
            // The window's adorner layer (the guide's outline, drag marks) sits above the page, outside what was rendered.
            var adorners = System.Windows.Documents.AdornerLayer.GetAdornerLayer(root);
            bool adorned = adorners != null && VisualTreeHelper.GetChildrenCount(adorners) > 0;
            if (open.Count == 0 && !adorned) return page;
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                // drawn in the page's own units, brought to the picture's: with an interface scale other than 100 % the picture was cut or had an empty edge
                dc.PushTransform(new ScaleTransform(page.Width / root.ActualWidth, page.Height / root.ActualHeight));
                dc.DrawImage(page, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
                if (adorned)
                {
                    var layer = new RenderTargetBitmap(page.PixelWidth, page.PixelHeight, page.DpiX, page.DpiY, PixelFormats.Pbgra32);
                    layer.Render(adorners!);
                    dc.DrawImage(layer, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
                }

                foreach (var p in open)
                {
                    var child = (FrameworkElement)p.Child;
                    child.UpdateLayout();
                    // Where the popup asked to be (relative to its target): the snapshot window is off screen, so Windows
                    // moves the real popup onto a monitor and its screen position says nothing.
                    var at = p.PlacementTarget is UIElement target
                        ? target.TranslatePoint(new Point(p.HorizontalOffset, p.VerticalOffset + (p.Placement == System.Windows.Controls.Primitives.PlacementMode.Bottom ? target.RenderSize.Height : 0)), root)
                        : new Point(p.HorizontalOffset, p.VerticalOffset);
                    if (SnapshotPress != null) at.X = Math.Max(0, Math.Min(at.X, root.ActualWidth - child.ActualWidth));
                    var pic = new RenderTargetBitmap(Math.Max(1, (int)(child.ActualWidth * dpi.DpiScaleX)), Math.Max(1, (int)(child.ActualHeight * dpi.DpiScaleY)),
                        96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
                    pic.Render(child);
                    dc.DrawImage(pic, new Rect(at.X, at.Y, child.ActualWidth, child.ActualHeight));
                }

                dc.Pop();
            }

            var all = new RenderTargetBitmap(page.PixelWidth, page.PixelHeight, page.DpiX, page.DpiY, PixelFormats.Pbgra32);
            all.Render(visual);
            return all;
        }

        private System.Threading.Timer? _benchMouse;

        /// <summary>
        /// Frame-rate benchmark: every world template runs live for a few seconds in a real
        /// 1600×960 window (off screen) and the frame times and per-subsystem costs are written out.
        /// </summary>
        private void RunBench(MainWindow window, string path, string? seconds)
        {
            double secs = seconds != null ? double.Parse(seconds, CultureInfo.InvariantCulture) : 4;
            window.Width = 1600;
            window.Height = 960;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -1800;
            window.Top = 0;
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.Show();
            Simulation.RunPriority.InFront = true;   // as in use: this window is off the screen
            Perf.Start();
            // [surus-olcum] ROBOTWIN_BENCH_DRIVE=1: the world's controllers driven through a cycle of eight simulated seconds (full
            // throttle, half throttle turning right, then left, then let go), so the running figures are a drive's, not a parked car's
            if (Environment.GetEnvironmentVariable("ROBOTWIN_BENCH_DRIVE") == "1")
            {
                World.WorldSession.BenchDrive = (t, pad) =>
                {
                    double s = t % 8;
                    pad.Throttle = s < 2 ? 1023 : s < 6 ? 500 : 0;
                    pad.AxisX = s >= 2 && s < 4 ? 480 : s >= 4 && s < 6 ? -480 : 0;
                };
            }

            // --bench-filter id1,id2: only these templates (quick A/B runs between versions).
            var only = Environment.GetCommandLineArgs().SkipWhile(a => a != "--bench-filter").Skip(1).FirstOrDefault()?.Split(',');
            var templates = Examples.WorldTemplates.All.Where(t => only == null || only.Contains(t.Id)).ToList();
            // --bench-world a.rwworld,b.rwworld: these worlds in place of the templates
            if (Environment.GetCommandLineArgs().SkipWhile(a => a != "--bench-world").Skip(1).FirstOrDefault()?.Split(',') is { } files)
                templates = files.Select(f => new Examples.WorldTemplate(Path.GetFileNameWithoutExtension(f), string.Empty, string.Empty, () => RobotTwin.CoreSim.Sandbox.WorldDocument.Load(f))).ToList();
            // [bigscene] --bench-copies N: each template N times over in one world (its objects, joints and cables pasted in a
            // grid), for the large-scene numbers: many parts, hundreds of cables, several boards with their own code
            int copies = int.TryParse(Environment.GetCommandLineArgs().SkipWhile(a => a != "--bench-copies").Skip(1).FirstOrDefault(), out int cp) ? Math.Max(1, cp) : 1;
            var log = new StringBuilder($"RobotWin Studio kare hızı ölçümü · {DateTime.Now:yyyy-MM-dd HH:mm} · {secs:0.#} s/şablon · 1600×960" + (copies > 1 ? $" · her şablon ×{copies}" : string.Empty) + Environment.NewLine);
            // [akicilik-olcum] the same figures for a script beside the text: FILE.json
            var figures = new System.Text.Json.Nodes.JsonObject();
            System.Text.Json.Nodes.JsonObject Frames() => new System.Text.Json.Nodes.JsonObject
            {
                ["frames"] = Perf.Recorded.Count, ["mean_ms"] = Perf.Recorded.Count > 0 ? Math.Round(Perf.Recorded.Average(), 3) : null,
                ["slowest_1_ms"] = Perf.Recorded.Count > 0 ? Math.Round(RobotTwin.CoreSim.Analysis.Smoothness.SlowestMean(Perf.Recorded, 0.01), 3) : null
            };
            int index = -1;
            var phaseStart = DateTime.Now;
            int phase = 0;   // 0 = load, 1 = idle, 3 = warming up, 2 = running
            // [perf] --bench-warmup s (0.5 simulated seconds by default, at most 15 s of waiting): the start of a run (the
            // boards booting, the circuit's first steps, everything starting to move) is left out of the running figures.
            // Counted from it, a big scene's short measurement was mostly its start: servo-arm ×25 read ×0.03 of real time
            // over 4 s, ×0.21 over 15 s.
            double warmup = double.TryParse(Environment.GetCommandLineArgs().SkipWhile(a => a != "--bench-warmup").Skip(1).FirstOrDefault(), NumberStyles.Float, CultureInfo.InvariantCulture, out double wu) ? Math.Max(0, wu) : 0.5;
            double runStart = 0;
            double simStart = 0;   // [perf] simulated time when the running measurement began
            double topSpeed = 0;   // [surus-olcum] the fastest any body went while it was measured
            (int G0, int G1, int G2, TimeSpan Pause) gcMark = default;   // [per-kilit] the collector's counts when it began
            // The log is written as it grows, with the step under way last: a run that hangs or is stopped still says
            // what it measured and where it stopped.
            void Write(string? doing)
            {
                try
                {
                    File.WriteAllText(path, log + (doing != null ? doing + Environment.NewLine : string.Empty));
                }
                catch (IOException)
                {
                }
            }

            // [bigscene] Above the frames' own priority: a scene whose frames take longer than the frame interval keeps the
            // renderer always due, and a Background timer (the default) then never ran: the measurement never ended.
            var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(100) };
            int panStep = 0;
            bool panEvents = Environment.GetEnvironmentVariable("ROBOTWIN_BENCH_PAN") == "event";   // [kamera-akis]
            var panTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(8) };   // a mouse's moves, faster than frames
            panTimer.Tick += (_, _) => window.PanWorldForBench(++panStep % 240 < 120 ? 6 : -6);
            // [kare-beklemez] ROBOTWIN_BENCH_MOUSE=1: the pointer moves over the window all the while, 125 times a second, as the
            // window's own messages bring it (they are no work of the dispatcher's: drawing's priority is the nearest to that)
            int moving = 0;
            void Move()
            {
                moving = 0;
                System.Windows.Input.InputManager.Current.ProcessInput(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount)
                { RoutedEvent = System.Windows.Input.Mouse.PreviewMouseMoveEvent });
            }

            _benchMouse = Environment.GetEnvironmentVariable("ROBOTWIN_BENCH_MOUSE") != "1" ? null : new System.Threading.Timer(_ =>
            {
                if (System.Threading.Interlocked.Exchange(ref moving, 1) == 0) Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(Move));
            }, null, 0, 8);
            Simulation.SimThread.OnTick(timer, () =>
            {
                double elapsed = (DateTime.Now - phaseStart).TotalSeconds;
                switch (phase)
                {
                    case 0:
                        index++;
                        if (index >= templates.Count)
                        {
                            timer.Stop();
                            File.WriteAllText(path, log.ToString());
                            File.WriteAllText(path + ".json", new System.Text.Json.Nodes.JsonObject { ["seconds"] = secs, ["cores"] = Environment.ProcessorCount, ["templates"] = figures }.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
                            window.ForceClose();
                            return;
                        }

                        Write($"{templates[index].Id,-14} açılıyor…");
                        var built = templates[index].Build();
                        if (copies > 1) Multiply(built, copies);
                        if (copies > 1) log.AppendLine($"{templates[index].Id,-14} sahne      {built.Objects.Count} nesne · {built.Cables.Count} kablo · {built.Joints.Count} bağlantı");
                        window.NewWorld(built);
                        window.Navigate("world");
                        window.DockForBench();   // [yuk-formul] ROBOTWIN_DOCK=loads: with the timeline open
                        if (Environment.GetEnvironmentVariable("ROBOTWIN_BENCH_STUDIO") == "1") window.StudioForBench(true);
                        if (Environment.GetEnvironmentVariable("ROBOTWIN_BENCH_TERRAIN") == "1") window.TerrainForBench();
                        if (Environment.GetEnvironmentVariable("ROBOTWIN_BENCH_BESIDE") is { Length: > 0 } sideways) window.BesideForBench(sideways != "0");   // [surus-olcum]
                        if (Environment.GetEnvironmentVariable("ROBOTWIN_BENCH_ROPES") == "1") window.RopesBesideForBench();   // [halat-yaninda]
                        if (double.TryParse(Environment.GetEnvironmentVariable("ROBOTWIN_BENCH_SPEED"), NumberStyles.Float, CultureInfo.InvariantCulture, out double asked) && asked > 0) window.SpeedForBench(asked);   // [uc-serit]
                        Write($"{templates[index].Id,-14} durgun ölçülüyor…");
                        phase = 1;
                        phaseStart = DateTime.Now;
                        Perf.BeginRecording();
                        break;
                    case 1 when elapsed > 1.5 && (index > 0 || Simulation.EngineWarmUp.Done || elapsed > 30 || Environment.GetCommandLineArgs().Contains("--bench-cold")):   // [akicilik-olcum] --bench-cold: a run started before the engine is warm
                        log.AppendLine($"{templates[index].Id,-14} durgun     {Perf.EndRecording()}");
                        figures[templates[index].Id] = new System.Text.Json.Nodes.JsonObject { ["idle"] = Frames() };
                        log.AppendLine($"{string.Empty,-14} yükleme    {window.WorldLoadProfile}");   // [perf] where opening it went
                        // [h-pan] the camera dragged sideways a step every frame, as a right-button pan does
                        Write($"{templates[index].Id,-14} kaydırılıyor…");
                        phase = 4;
                        phaseStart = DateTime.Now;
                        Perf.BeginRecording();
                        // [kamera-akis] a pointer swept at 750 px/s, turning every 0.96 s, read by each frame; "event": a step on every
                        // 8 ms tick, as the mouse's events moved the camera before
                        if (panEvents)
                        {
                            panTimer.Start();
                            window.BeginPanTraceForBench();
                        }
                        else
                        {
                            var sweep = System.Diagnostics.Stopwatch.StartNew();
                            window.BeginPanForBench(() =>
                            {
                                double s = sweep.Elapsed.TotalSeconds % 1.92;
                                return new System.Windows.Point(400 + 750 * (s < 0.96 ? s : 1.92 - s), 300);
                            });
                        }

                        break;
                    case 4 when elapsed > 1.5:
                        panTimer.Stop();
                        string evenness = window.EndPanForBench();
                        log.AppendLine($"{templates[index].Id,-14} kaydırma   {Perf.EndRecording()}");
                        figures[templates[index].Id]!["pan"] = Frames();
                        log.AppendLine($"{string.Empty,-14} {evenness} ({(panEvents ? "olay başına" : "kare başına")})");
                        var edited = window.EditWorldForBench();   // [k16] what an edit costs: the page's refresh, twice (the second warm)
                        edited = window.EditWorldForBench();
                        log.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0,-14} düzenleme  {1:F0} ms · {2}", string.Empty, edited.Ms, edited.Profile));
                        Write($"{templates[index].Id,-14} çalıştırılıyor…");
                        Simulation.SimThread.MarkGate();   // [akicilik-olcum] the start on its own: what the first frames wait for
                        Perf.BeginRecording();
                        window.BeginWorldTrace();
                        window.RunWorldForBench();
                        Write($"{templates[index].Id,-14} ısınıyor…");
                        phase = 3;
                        phaseStart = DateTime.Now;
                        runStart = window.WorldSimTime;
                        break;
                    case 3 when window.WorldSimTime - runStart >= warmup || elapsed > 15:
                        Write($"{templates[index].Id,-14} çalışırken ölçülüyor…");
                        if (Environment.GetEnvironmentVariable("ROBOTWIN_BENCH_TERRAIN") == "run") window.TerrainForBench();   // [perf] the ground edited while it runs
                        var first = window.EndWorldTrace();
                        string opening = Perf.EndRecording();
                        log.AppendLine($"{templates[index].Id,-14} başlangıç  {opening}");
                        if (index == 0) log.AppendLine($"{string.Empty,-14} motorun ısınması {Simulation.EngineWarmUp.Report}");
                        log.AppendLine($"{templates[index].Id,-14} başlarken  en kötü kare {(first?.WorstMs ?? double.NaN):0} ms · hareketin en büyük sıçraması {(first?.JumpMs ?? double.NaN):0} ms · arayüzün en uzun işi {Simulation.SimThread.LongestOperation()}");
                        if (first != null) figures[templates[index].Id]!["start"] = first.ToJson();
                        phase = 2;
                        phaseStart = DateTime.Now;
                        simStart = window.WorldSimTime;
                        window.MarkWorldSolvers();
                        Simulation.SimThread.MarkGate();   // [per-kilit]
                        gcMark = (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2), GC.GetTotalPauseDuration());   // [per-kilit] the collector's share
                        _gcWatch ??= new Shell.GcWatch();   // [cop-nedeni] and why its full passes came
                        _gcWatch.Take();
                        _allocMark = GC.GetTotalAllocatedBytes(false);
                        _allocUi = GC.GetAllocatedBytesForCurrentThread();
                        _allocRun = window.WorldRunAllocated;
                        _cablesMark = window.WorldCablesDrawn;
                        Perf.BeginRecording();
                        window.BeginWorldTrace();   // [akicilik-olcum]
                        break;
                    case 2 when elapsed <= secs:
                        window.GiveWorldControl();   // [akicilik-olcum] a control ten times a second, wherever its frame is
                        topSpeed = Math.Max(topSpeed, window.WorldTopSpeed);
                        break;
                    case 2:
                        // [perf] How much of real time the run kept up with, and whether it ran on the simulation thread.
                        double pace = (window.WorldSimTime - simStart) / elapsed;
                        string where = Shell.AppSettings.Current.SimulationThread ? "ayrı iş parçacığı" : "arayüz karelerinde";
                        var smooth = window.EndWorldTrace();
                        log.AppendLine($"{templates[index].Id,-14} çalışırken {Perf.EndRecording()}");
                        if (smooth != null) log.AppendLine($"{string.Empty,-14} akıcılık   {RobotTwin.CoreSim.Analysis.Smoothness.Describe(smooth, CultureInfo.InvariantCulture)}");   // [akicilik-olcum]
                        log.AppendLine($"{string.Empty,-14} takılmalar {window.WorldHitches}");   // [takilma-nedeni]
                        log.AppendLine($"{string.Empty,-14} en uzun durma {window.WorldLongestStop.What}");
                        log.AppendLine($"{string.Empty,-14} durmalar   ≥{World.WorldSession.StopNoted:0} ms: {window.WorldStops.Stops} | ısıl görüşler {window.WorldStops.ViewCasts} kez atıldı ({window.WorldStops.InPart} kez yalnız oynayanlar için)");   // [durma-sayimi] [gorus-artimli]
                        var run = Frames();
                        if (smooth != null) run["motion"] = smooth.ToJson();
                        run["gate_wait_ms"] = Math.Round(Simulation.SimThread.LongestWaitMs, 1);
                        run["longest_stop_ms"] = Math.Round(window.WorldLongestStop.Ms, 1);
                        run["real_time"] = Math.Round(pace, 3);
                        run["gc_gen2"] = GC.CollectionCount(2) - gcMark.G2;
                        run["gc_pause_ms"] = Math.Round((GC.GetTotalPauseDuration() - gcMark.Pause).TotalMilliseconds, 1);
                        run["gc_longest_ms"] = Math.Round(Perf.LongestPauseMs, 2);
                        figures[templates[index].Id]!["run"] = run;
                        log.AppendLine($"{string.Empty,-14} simülasyon ×{pace.ToString("0.00", CultureInfo.InvariantCulture)} gerçek zaman ({where})");
                        if (World.WorldSession.BenchDrive != null) log.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0,-14} sürüş      en hızlı gövde {1:F2} m/s", string.Empty, topSpeed));
                        topSpeed = 0;
                        log.AppendLine($"{string.Empty,-14} çözücüler  {window.WorldSolverProfile}");   // [bigscene] which one holds it back
                        log.AppendLine($"{string.Empty,-14} kilit      {Simulation.SimThread.GateProfile()}");   // [per-kilit] what the UI's hold on the gate costs
                        log.AppendLine($"{string.Empty,-14} tutan      {Simulation.SimThread.GateHolders()}");   // [per-kilit] and what held it
                        log.AppendLine($"{string.Empty,-14} çekirdek   {Simulation.SimThread.CoreProfile()} · {window.WorldBodiesCoreProfile}");   // on which kind of core the simulation ran
                        log.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0,-14} çöp        gen0 {1} · gen1 {2} · gen2 {3} · duraklama {4:F0} ms", string.Empty,
                            GC.CollectionCount(0) - gcMark.G0, GC.CollectionCount(1) - gcMark.G1, GC.CollectionCount(2) - gcMark.G2, (GC.GetTotalPauseDuration() - gcMark.Pause).TotalMilliseconds)
                            + " · tam geçişler: " + (_gcWatch?.Take() ?? "–")
                            + string.Format(CultureInfo.InvariantCulture, " · {0:F0} MB/s ayrıldı (koşu {1:F0}, arayüz {2:F0})", (GC.GetTotalAllocatedBytes(false) - _allocMark) / 1048576.0 / Math.Max(1e-3, elapsed),
                                (window.WorldRunAllocated - _allocRun) / 1048576.0 / Math.Max(1e-3, elapsed), (GC.GetAllocatedBytesForCurrentThread() - _allocUi) / 1048576.0 / Math.Max(1e-3, elapsed)));   // [per-kilit] a long frame no section explains; [cop-nedeni]
                        log.AppendLine($"{string.Empty,-14} teller     {window.WorldCablesDrawn.Carried - _cablesMark.Carried} kez parçasıyla taşındı, {window.WorldCablesDrawn.Rebuilt - _cablesMark.Rebuilt} kez yeniden kuruldu");   // [tel-tasima-cizim]
                        log.AppendLine($"{string.Empty,-14} en uzun iş {Simulation.SimThread.LongestOperation()}");   // [per-kilit] and the UI's longest piece of work
                        log.AppendLine($"{string.Empty,-14} başlatma   {window.WorldStartProfile}");   // [perf] where pressing Run went
                        Write($"{templates[index].Id,-14} durduruluyor…");
                        window.StopWorldForBench();
                        Write(null);
                        phase = 0;
                        break;
                }
            });
            timer.Start();
        }

        /// <summary>
        /// [bigscene] A world laid out <paramref name="copies"/> times over in a square grid, each copy its objects, joints and
        /// cables pasted as the editor pastes them (new identities, the cables between the copy's own objects).
        /// </summary>
        internal static void Multiply(RobotTwin.CoreSim.Sandbox.WorldDocument world, int copies)
        {
            var ids = world.Objects.Select(o => o.Id).ToList();
            if (ids.Count == 0) return;
            double minX = world.Objects.Min(o => o.Pose.X), maxX = world.Objects.Max(o => o.Pose.X + o.SizeX);
            double minY = world.Objects.Min(o => o.Pose.Y), maxY = world.Objects.Max(o => o.Pose.Y + o.SizeY);
            double stepX = Math.Max(0.3, maxX - minX + 0.2), stepY = Math.Max(0.3, maxY - minY + 0.2);
            int side = (int)Math.Ceiling(Math.Sqrt(copies));
            for (int k = 1; k < copies; k++)
            {
                var piece = RobotTwin.CoreSim.Sandbox.WorldFragment.Take(world, ids);
                piece.PasteInto(world, new RobotTwin.CoreSim.Mechanics.Vec3(stepX * (k % side), stepY * (k / side), 0));
            }
        }

        /// <summary>
        /// [esp32hw] The two modes' compatibility: every ESP32 sketch in the world templates and examples built with the
        /// real toolchain; one line each (template, board, flash, RAM, time, or the first error). 0 when all build.
        /// </summary>
        private static int Esp32CompatCommand(string reportPath)
        {
            var lines = new System.Collections.Generic.List<string> { $"ESP32 uyumluluğu · Arduino-ESP32 {Firmware.ArduinoCompiler.Esp32CoreVersion} · {DateTime.Now:yyyy-MM-dd HH:mm}" };
            if (!Firmware.ArduinoCompiler.Esp32ToolchainInstalled)
            {
                lines.Add("ESP32 araç zinciri kurulu değil (--esp32-build … --esp32-install).");
                File.WriteAllLines(reportPath, lines);
                return 2;
            }

            var sketches = new System.Collections.Generic.List<(string Where, string Board, string Source)>();
            foreach (var template in Examples.WorldTemplates.All)
            {
                RobotTwin.CoreSim.Sandbox.WorldDocument world;
                try
                {
                    world = template.Build();
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is IOException)
                {
                    continue;
                }

                foreach (var o in world.Objects)
                {
                    bool esp32 = o.PartId?.StartsWith("esp32", StringComparison.OrdinalIgnoreCase) == true || o.Firmware?.Target?.StartsWith("esp32", StringComparison.OrdinalIgnoreCase) == true;
                    if (!esp32) continue;
                    if (o.Firmware is { } fw && fw.Source.Trim().Length > 0)
                        sketches.Add((template.Id, o.Name, fw.Bundle()));
                    else if (o.Parameters.TryGetValue("firmware", out var param) && Simulation.SimulationSession.ResolveFirmwarePath(param) is { } path && path.EndsWith(".ino", StringComparison.OrdinalIgnoreCase) && File.Exists(path))
                        sketches.Add((template.Id, o.Name, new RobotTwin.CoreSim.Formats.FirmwareSource { Source = File.ReadAllText(path) }.Bundle()));
                }
            }

            foreach (var ex in ExampleProjects.All)
            {
                var project = ex.Build();
                foreach (var part in project.Parts.Where(p => p.PartId.StartsWith("esp32", StringComparison.OrdinalIgnoreCase)))
                    if (part.Parameters.TryGetValue("firmware", out var param) && Simulation.SimulationSession.ResolveFirmwarePath(param) is { } path && File.Exists(path))
                        sketches.Add((ex.Id, part.RefDes, new RobotTwin.CoreSim.Formats.FirmwareSource { Source = File.ReadAllText(path) }.Bundle()));
            }

            int failed = 0;
            var seen = new System.Collections.Generic.HashSet<string>();
            foreach (var (where, board, source) in sketches)
            {
                if (!seen.Add(RobotTwin.CoreSim.Formats.FirmwareSource.HashOf(source))) continue;
                if (Firmware.ArduinoCompiler.Esp32HardwareBlocker(source) is { } blocker)
                {
                    lines.Add($"bekliyor {where,-14} {board,-24} {blocker}");
                    File.WriteAllLines(reportPath, lines);
                    continue;
                }

                var r = Firmware.ArduinoCompiler.CompileEsp32HardwareAsync(source, "compat-" + where).GetAwaiter().GetResult();
                if (r.Success)
                {
                    lines.Add($"tamam  {where,-16} {board,-24} flash {r.FlashBytes * 100.0 / Math.Max(1, r.FlashMax),5:F1}%  RAM {r.RamBytes * 100.0 / Math.Max(1, r.RamMax),5:F1}%  {r.Duration.TotalSeconds,4:F0} s");
                }
                else
                {
                    failed++;
                    var first = r.Diagnostics.FirstOrDefault(d => d.IsError);
                    lines.Add($"HATA   {where,-16} {board,-24} {(first != null ? $"{first.File}:{first.Line}: {first.Message}" : "derlenemedi")}");
                }

                File.WriteAllLines(reportPath, lines);
            }

            int waiting = lines.Count(l => l.StartsWith("bekliyor", StringComparison.Ordinal));
            lines.Add(failed == 0
                ? $"sonuç: {seen.Count - waiting}/{seen.Count} çizim gerçek ESP32 için derlendi" + (waiting > 0 ? $", {waiting} çizim Bluepad32 çekirdeğini bekliyor" : string.Empty)
                : $"sonuç: {failed}/{seen.Count} çizim derlenemedi");
            File.WriteAllLines(reportPath, lines);
            return failed == 0 ? 0 : 1;
        }

        /// <summary>[esp32hw] Builds a sketch for a real ESP32 (installing the toolchain first when asked); 0 on success.</summary>
        private static int Esp32BuildCommand(string sketch, string? outFolder, bool install)
        {
            string logPath = Path.ChangeExtension(Path.GetFullPath(sketch), ".esp32build.txt");
            var log = new StringBuilder();
            void Line(string s)
            {
                lock (log) log.AppendLine(s);
            }

            try
            {
                // A sketch that is not there is said plainly (it used to throw out of the windowless run and leave the
                // process waiting on an error dialog).
                if (!File.Exists(sketch))
                {
                    Console.Error.WriteLine("Çizim bulunamadı: " + sketch);
                    Line("Çizim bulunamadı: " + sketch);
                    return 4;
                }

                // [bluepad32] a gamepad sketch builds with Bluepad32's core, the others with Arduino-ESP32's
                bool gamepad = Firmware.ArduinoCompiler.UsesBluepad32(File.ReadAllText(sketch));
                if (gamepad ? !Firmware.ArduinoCompiler.Esp32Bluepad32Installed : !Firmware.ArduinoCompiler.Esp32ToolchainInstalled)
                {
                    if (!install)
                    {
                        Line(gamepad ? "Bluepad32 çekirdeği kurulu değil: --esp32-install ile kurun." : "ESP32 araç zinciri kurulu değil: --esp32-install ile kurun.");
                        return 2;
                    }

                    bool ok = gamepad ? Firmware.ArduinoCompiler.InstallEsp32Bluepad32Async(Line).GetAwaiter().GetResult() : Firmware.ArduinoCompiler.InstallEsp32ToolchainAsync(Line).GetAwaiter().GetResult();
                    if (!ok) return 3;
                }

                string source = new RobotTwin.CoreSim.Formats.FirmwareSource { Source = File.ReadAllText(sketch) }.Bundle();
                var result = Firmware.ArduinoCompiler.CompileEsp32HardwareAsync(source, "cli-" + Path.GetFileNameWithoutExtension(sketch), Line).GetAwaiter().GetResult();
                foreach (var d in result.Diagnostics) Line($"{d.File}:{d.Line}:{d.Column}: {(d.IsError ? "hata" : "uyarı")}: {d.Message}");
                if (!result.Success || result.OutputFolder == null) return 1;
                if (outFolder != null)
                {
                    Directory.CreateDirectory(outFolder);
                    foreach (var file in Directory.GetFiles(result.OutputFolder, "sketch.ino.*").Where(f => !f.EndsWith(".map", StringComparison.OrdinalIgnoreCase)))
                        File.Copy(file, Path.Combine(outFolder, Path.GetFileNameWithoutExtension(sketch) + Path.GetFileName(file).Substring("sketch.ino".Length)), true);
                }

                Line($"tamam · flash {result.FlashBytes}/{result.FlashMax} B · RAM {result.RamBytes}/{result.RamMax} B · {result.Duration.TotalSeconds:F0} s");
                return 0;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Line("Derleme yapılamadı: " + ex.Message);
                return 4;
            }
            finally
            {
                try
                {
                    File.WriteAllText(logPath, log.ToString());
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    Console.Error.WriteLine(log.ToString());
                }
            }
        }

        /// <summary>Headless end-to-end check of every example: compile, simulate, lay out a PCB, run DRC.</summary>
        /// <summary>The dispatcher runs for so many milliseconds (timers, layout, a file watcher's news).</summary>
        private static void Pump(int ms)
        {
            var frame = new DispatcherFrame();
            var until = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            until.Tick += (_, _) => frame.Continue = false;
            until.Start();
            Dispatcher.PushFrame(frame);
            until.Stop();
        }

        private static int SelfTest(string? outPath)
        {
            var log = new StringBuilder();
            int failures = 0;
            var lib = PartLibrary.Default;
            foreach (var ex in ExampleProjects.All)
            {
                try
                {
                    var sch = ex.Build();
                    var compiled = CircuitCompiler.Compile(sch, lib);
                    var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 2e-4 });
                    sim.Initialize();
                    RobotTwin.CoreSim.Mechanics.MechatronicSystem? mech = null;
                    if (sch.Assembly != null && sch.Assembly.Kind != RobotTwin.CoreSim.Mechanics.VehicleKind.None)
                    {
                        mech = new RobotTwin.CoreSim.Mechanics.MechatronicSystem(sch.Assembly, sch, lib, compiled, sim);
                        if (mech.Flight != null)
                        {
                            mech.Flight.TargetAltitude = 0.5;
                            mech.Flight.Throttle = 0.5;
                            mech.Flight.Armed = true;
                        }
                    }

                    int steps = mech != null ? 1500 : 100;
                    for (int i = 0; i < steps; i++)
                    {
                        sim.Step(2e-3);
                        mech?.Advance(2e-3);
                    }

                    if (mech != null)
                    {
                        log.AppendLine($"{ex.Id,-15} vehicle={mech.Kind} mass={mech.TotalMass * 1000:F0}g t={mech.Time:F2}s dist={mech.Distance:F2}m alt={mech.Altitude:F2}m events={mech.DrainEvents().Count(e => e.Severe)}");
                    }
                    var board = BoardDocument.Synchronize(sch, lib);
                    board.Width = 90;
                    board.Height = 70;
                    var place = AutoPlacer.Place(board);
                    var route = new AutoRouter(board).Route();
                    var drc = DesignRuleChecker.Check(board);
                    int errors = drc.Count(v => v.Severity == DrcSeverity.Error);
                    log.AppendLine($"{ex.Id,-15} parts={sch.Parts.Count,2} nets={compiled.Netlist.Nets.Count,2} warn={compiled.Warnings.Count} " +
                                   $"sim=OK t={sim.Time:0.000}s fail={sim.Events.Count(e => e.Kind == AnalogEventKind.Failure)} " +
                                   $"pcb={board.Components.Count} {board.Width}x{board.Height}mm routed={route.Routed}/{route.Connections} vias={route.ViasAdded} drcErrors={errors}");
                    foreach (var w in compiled.Warnings) log.AppendLine("    warn: " + w);
                    foreach (var f in route.Failed) log.AppendLine("    unrouted: " + f);
                    foreach (var v in drc.Where(v => v.Severity == DrcSeverity.Error).Take(5)) log.AppendLine("    drc: " + v);
                    if (!route.Complete || errors > 0) failures++;
                }
                catch (Exception exn)
                {
                    failures++;
                    log.AppendLine($"{ex.Id,-15} EXCEPTION {exn.GetType().Name}: {exn.Message}");
                }
            }

            // [setup] The Arduino compiler that comes with the installers and the portable app really builds a sketch.
            if (File.Exists(Firmware.ArduinoCompiler.BundledCli))
            {
                try
                {
                    var build = Firmware.ArduinoCompiler.CompileAsync("void setup() { pinMode(13, OUTPUT); }\nvoid loop() { digitalWrite(13, !digitalRead(13)); delay(500); }\n",
                        "arduino:avr:uno", "selftest-blink").GetAwaiter().GetResult();
                    bool ok = build.Success && build.Hex != null && build.Hex.StartsWith(":", StringComparison.Ordinal);
                    log.AppendLine($"arduino-cli     bundled={Firmware.ArduinoCompiler.IsBundled(Firmware.ArduinoCompiler.FindCli())} build={(ok ? "OK" : "FAIL")} flash={build.FlashBytes}B in {build.Duration.TotalSeconds:F1}s");
                    if (!ok)
                    {
                        failures++;
                        foreach (var d in build.Diagnostics.Take(3)) log.AppendLine("  " + d.Message);   // [uzun-yol] the cause before the compiler's log
                        log.AppendLine(build.Log);
                    }
                }
                catch (Exception exn) when (exn is System.ComponentModel.Win32Exception || exn is IOException || exn is InvalidOperationException)
                {
                    failures++;
                    log.AppendLine("arduino-cli     EXCEPTION " + exn.Message);
                }
            }

            {
                var apart = Automation.BodyCheck.Apart(PartLibrary.Default);   // [govde-uretici] drawn where the core's bodies stand
                log.AppendLine($"part-bodies     {(apart.Count == 0 ? "OK" : "APART " + apart.Count + ": " + string.Join(", ", apart.Take(5)))}");
                if (apart.Count > 0) failures++;
            }

            // [dugum-geri-al] both node editors take a deleted node back
            {
                var graph = new RobotTwin.CoreSim.Automation.MeasureGraph();
                string from = graph.Add("channel", 0, 0).Id, to = graph.Add("abs", 200, 0).Id;
                graph.Connect(from, to, "in");
                var fbd = new RobotTwin.CoreSim.Industrial.FbdProgram();
                fbd.Networks.Add(new RobotTwin.CoreSim.Industrial.FbdNetwork());
                string start = fbd.Add(fbd.Networks[0], "in", 0, 0).Id, motor = fbd.Add(fbd.Networks[0], "out", 200, 0).Id;
                fbd.Connect(fbd.Networks[0], start, "OUT", motor, "IN");
                bool measure = new World.MeasureGraphWindow(null, graph, new System.Collections.Generic.List<string>(), null, "selftest").UndoHolds();
                bool blocks = new Pages.FbdWindow(fbd, _ => { }, null, "selftest").UndoHolds();
                log.AppendLine($"node-undo       measure graph {(measure ? "OK" : "FAIL")}, function blocks {(blocks ? "OK" : "FAIL")}");
                if (!measure || !blocks) failures++;
            }

            // [b50-kucuk-duzenleyiciler] the small editors' menu and common keys
            {
                string wrong = Automation.EditorMenusCheck.Check();
                log.AppendLine("editor-menus    " + (wrong.Length == 0 ? "OK" : "FAIL " + wrong));
                if (wrong.Length > 0) failures++;
            }

            // [kontrast-tam] text and boxes stand out in every theme with every accent
            {
                string wrong = Automation.ThemeColoursCheck.Check();
                log.AppendLine("theme-colours   " + (wrong.Length == 0 ? "OK" : "FAIL " + wrong));
                if (wrong.Length > 0) failures++;
            }

            // [kod-tema] what was not shown when the theme changed takes it when it is
            {
                string wrong = Shell.WhileShown.Check();
                log.AppendLine("while-shown     " + (wrong.Length == 0 ? "OK" : "FAIL " + wrong));
                if (wrong.Length > 0) failures++;
            }

            // [elle-isletme] a button and a switch turn all their contacts
            {
                string wrong = Simulation.SimulationSession.SwitchCheck();
                log.AppendLine("switch-contacts " + (wrong.Length == 0 ? "OK" : "FAIL " + wrong));
                if (wrong.Length > 0) failures++;
            }

            // [b54-devre-kapaklari] a circuit's cover is its drawing, a robot's is in 3D
            {
                string wrong = Shell.TemplateCovers.Check();
                log.AppendLine("covers          " + (wrong.Length == 0 ? "OK" : "FAIL " + wrong));
                if (wrong.Length > 0) failures++;
            }

            // [b53-bos-panel] panels on a side: one with little in it is as tall as that, a dragged height stays
            {
                string wrong = Shell.DockManager.ShareCheck(Pump);
                log.AppendLine("panel-heights   " + (wrong.Length == 0 ? "OK" : "FAIL " + wrong));
                if (wrong.Length > 0) failures++;
            }

            // [b61-kod-dosyasi] a code file on disk is not written while typing, nor over another program's change
            {
                string root = Path.Combine(Path.GetTempPath(), "robotwin-selftest-code-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                string found;
                try
                {
                    found = new Pages.CodePage().DiskCheck(Path.Combine(root, "cizim"), Pump);
                }
                finally
                {
                    if (Directory.Exists(root)) Directory.Delete(root, true);
                }

                log.AppendLine($"code-on-disk    {(found.Length == 0 ? "OK" : "FAIL " + found)}");
                if (found.Length > 0) failures++;
            }

            // [b56-arayuz-kucukler] a closed render window leaves memory; two versions of a circuit compared as drawings
            foreach (var (name, found) in new[] { ("closed-window", Shell.ClosedWindowSelfTest.Render(Pump)), ("version-drawing", Shell.ClosedWindowSelfTest.Compare(Pump)), ("variant-reach", Shell.VariantReachSelfTest.Check()), ("model-lines", Shell.ModelLinesSelfTest.Check()), ("part-table", new Pages.PcbPage().PartTableCheck()), ("menu-icons", Shell.UsedAppSelfTest.MenuIcons()), ("broken-board", Shell.BrokenBoardSelfTest.Check()), ("stopped-crack", Shell.StoppedCrackSelfTest.Check()), ("english-examples", Shell.EnglishExamplesSelfTest.Check()), ("command-ends", Shell.CommandEndsSelfTest.Check()), ("screens", Shell.ScreensSelfTest.Check()), ("panel-alarms", Shell.PanelAlarmsSelfTest.Check()), ("plc-library", Shell.PlcLibrarySelfTest.Check()), ("vehicle-sensors", Shell.VehicleSensorsSelfTest.Check()), ("came-off", Shell.CameOffSelfTest.Check()), ("put-away", Shell.PutAwaySelfTest.Check()), ("own-parts", Shell.OwnPartsSelfTest.Check()), ("battery-boxes", new Pages.SchematicPage().InspectorCheck()), ("sketch-clicks", Shell.UsedAppSelfTest.Sketch()), ("new-project", Shell.UsedAppSelfTest.NewProject()), ("folded-tab", Shell.UsedAppSelfTest.FoldedTab()), ("follow-keeps", Shell.UsedAppSelfTest.Follow()) })
            {
                log.AppendLine($"{name,-15} {(found.Length == 0 ? "OK" : "FAIL " + found)}");
                if (found.Length > 0) failures++;
            }

            // [b63-klavye] drawn buttons, tiles and rows under real key events
            {
                string found = Shell.KeyboardSelfTest.Run();
                log.AppendLine($"drawn-buttons   {(found.Length == 0 ? "OK" : "FAIL " + found)}");
                if (found.Length > 0) failures++;
            }

            // [kare-saati] the window's timer that holds a frame back comes when it is due and hurries no other timer. WPF counts
            // by a clock that steps every 15.6 ms: by itself it may let a timer go up to a step early, so the usual time is judged,
            // and the other timer by that step (taken for the first one it would come after 3 ms)
            {
                bool found = Render.FrameClock.RefreshTimer() != null;
                var timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(3) };
                var other = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(100) };
                var took = new System.Collections.Generic.List<double>();
                double otherTook = -1;
                var started = System.Diagnostics.Stopwatch.StartNew();
                var otherStarted = System.Diagnostics.Stopwatch.StartNew();
                var frame = new System.Windows.Threading.DispatcherFrame();
                timer.Tick += (_, _) =>
                {
                    took.Add(started.Elapsed.TotalMilliseconds);
                    timer.Stop();
                    if (took.Count >= 40 && otherTook >= 0)
                    {
                        frame.Continue = false;
                        return;
                    }

                    started.Restart();
                    timer.Start();
                    if (took.Count != 5) return;
                    otherStarted.Restart();
                    other.Start();   // while the first one waits
                };
                other.Tick += (_, _) =>
                {
                    otherTook = otherStarted.Elapsed.TotalMilliseconds;
                    other.Stop();
                };
                using (var clock = Render.FrameClock.Keep(timer))
                {
                    timer.Start();
                    if (clock != null) System.Windows.Threading.Dispatcher.PushFrame(frame);
                    else timer.Stop();
                    took.Sort();
                    double usual = took.Count > 0 ? took[took.Count / 2] : double.NaN;
                    bool good = found && clock != null && usual >= 2.9 && usual < 10 && otherTook > 84;
                    log.AppendLine($"frame-clock     WPF's timer {(found ? "found" : "NOT FOUND")}, 3 ms asked: {usual:F1} ms usual, {(took.Count > 0 ? took[0] : double.NaN):F1} at least; another of 100 ms: {otherTook:F0} ms {(good ? "OK" : "FAIL")}");
                    if (!good) failures++;
                }
            }

            // [servo-kablo] a servo's own lead set on an object: the app's model and the core's rule put its plug at the same
            // place (the table above holds the parts only as they come)
            {
                var library = PartLibrary.Default;
                var world = new RobotTwin.CoreSim.Sandbox.WorldDocument();
                double worst = 0;
                int looked = 0;
                foreach (var presetId in new[] { "servo-sg90", "servo-mg90s", "servo-mg996r" })
                {
                    foreach (var lead in new[] { "0", "20", "120" })
                    {
                        var o = world.AddComponent(library, presetId, new RobotTwin.CoreSim.Sandbox.WorldPose());
                        o.Parameters[RobotTwin.CoreSim.Sandbox.ServoLeads.Key] = lead;
                        var model = World.ObjectModels.Build(o, world, library);
                        var box = model.CollisionBounds.IsEmpty ? model.Bounds : model.CollisionBounds;
                        var body = new RobotTwin.CoreSim.Sandbox.WorldBodyGeometry
                        {
                            Min = new RobotTwin.CoreSim.Mechanics.Vec3(box.X, box.Y, box.Z),
                            Max = new RobotTwin.CoreSim.Mechanics.Vec3(box.X + box.SizeX, box.Y + box.SizeY, box.Z + box.SizeZ)
                        };
                        foreach (var pin in model.Pins)
                        {
                            if (RobotTwin.CoreSim.Models3D.ModelBody.PlaceOn(o, pin.Pin, body, library) is not { } core) continue;
                            worst = Math.Max(worst, (core - new RobotTwin.CoreSim.Mechanics.Vec3(pin.Local.X, pin.Local.Y, pin.Local.Z)).Length);
                            looked++;
                        }
                    }
                }

                bool same = looked == 27 && worst < 2e-5;
                log.AppendLine($"servo-lead      pins={looked} apart={worst * 1e6:0} um {(same ? "OK" : "FAIL")}");
                if (!same) failures++;

            // [profil-yol] A sketch is laid out in its build folder whatever slashes the folder was given with: with a profile given as
            // "C:/…" the main file was never written and the ESP32 build failed on the line "C:/…/sketch.ino". A file that would
            // land beside the folder rather than in it is not written.
            {
                string root = Path.Combine(Path.GetTempPath(), "robotwin-selftest-sketch-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                try
                {
                    string forward = Path.Combine(root, "sketch").Replace('\\', '/');
                    Directory.CreateDirectory(forward);
                    var fw = new RobotTwin.CoreSim.Formats.FirmwareSource { Source = "void setup() {}\nvoid loop() {}\n" };
                    fw.Files.Add(new RobotTwin.CoreSim.Formats.FirmwareFile { Path = "src/motor.h", Content = "#pragma once\n" });
                    fw.Files.Add(new RobotTwin.CoreSim.Formats.FirmwareFile { Path = "../sketch2/escape.h", Content = "// beside the folder\n" });
                    string main = Firmware.ArduinoCompiler.WriteSketch(fw.Bundle(), forward);
                    bool written = File.Exists(main) && File.ReadAllText(main).Contains("void loop()") && File.Exists(Path.Combine(root, "sketch", "src", "motor.h"));
                    bool kept = !File.Exists(Path.Combine(root, "sketch2", "escape.h"));
                    bool sketchOk = written && kept;
                    log.AppendLine($"sketch-folder   main written={written} beside kept out={kept} {(sketchOk ? "OK" : "FAIL")}");
                    if (!sketchOk) failures++;
                }
                catch (Exception exn)
                {
                    log.AppendLine("sketch-folder   EXCEPTION " + exn.GetType().Name + ": " + exn.Message);
                    failures++;
                }
                finally
                {
                    try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch (IOException) { }
                }
            }

            // [yan-yana] The app's world session with the bodies on their own core: two runs end in the same place to the bit,
            // and beside the circuit a motor's wheel stands where it stands in a row (its load reaches the circuit a millisecond late).
            try
            {
                (string Bits, double Angle, long Steps) Drive(bool beside)
                {
                    var world = RobotTwin.CoreSim.Sandbox.WorldCatalog.Build("motor-wheel", PartLibrary.Default)!;
                    var session = new World.WorldSession(PartLibrary.Default) { SideBySide = beside };
                    int fullPasses = GC.CollectionCount(2);
                    if (!session.Start(world, new RobotTwin.CoreSim.Automation.ApproximateGeometry(world, PartLibrary.Default), out string why)) throw new InvalidOperationException(why);
                    // [basta-topla] a run starts with the collector's full pass behind it, and says how long that took
                    if (GC.CollectionCount(2) == fullPasses || !session.LastStartProfile.Contains("bellek ")) throw new InvalidOperationException("no full collection as the run started: " + session.LastStartProfile);
                    for (int i = 0; i < 6; i++) session.StepOnce(0.05);
                    var run = session.Engine!;
                    bool left = run.Telemetry.StepUnderWay;
                    string bits = string.Join(";", run.Telemetry.Digest().Select(v => v.Key + " " + v.Value));
                    double angle = world.Objects.Max(o => Math.Abs(run.PortMotion(o.Id)?.Angle ?? 0));
                    long steps = run.Telemetry.Times.Steps;
                    session.Stop();
                    if (left) throw new InvalidOperationException("a step was left under way");
                    return (bits, angle, steps);
                }

                var one = Drive(true);
                var two = Drive(true);
                var row = Drive(false);
                bool besideOk = one.Bits == two.Bits && one.Steps == row.Steps && row.Angle > 1 && Math.Abs(one.Angle - row.Angle) < 0.01 * row.Angle;
                log.AppendLine($"side-by-side    steps={one.Steps} same={(one.Bits == two.Bits ? "yes" : "no")} wheel={one.Angle:0.0000} rad, in a row {row.Angle:0.0000} {(besideOk ? "OK" : "FAIL")}");
                if (!besideOk) failures++;
            }
            catch (Exception exn)
            {
                log.AppendLine("side-by-side    EXCEPTION " + exn.GetType().Name + ": " + exn.Message + " @ " + (exn.StackTrace ?? string.Empty).Split('\n')[0].Trim());
                failures++;
            }
            }

            // [menu-kilit] A menu item's command holds the simulation's gate: WPF raises its Click at render priority, after the
            // menu has closed, and the UI thread keeps the gate for everything but drawing.
            try
            {
                bool clicked = false, held = false;
                var item = new System.Windows.Controls.MenuItem { Header = "x" };
                item.Click += (_, _) => clicked = true;
                var menu = new System.Windows.Controls.ContextMenu();
                menu.Items.Add(item);
                DispatcherHookEventHandler watch = (_, e) => held |= e.Operation.Priority == DispatcherPriority.Render && Simulation.SimThread.HoldsGate(e.Operation);
                var ui = Dispatcher.CurrentDispatcher;
                ui.Hooks.OperationStarted += watch;
                try
                {
                    ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.MenuItemAutomationPeer(item)).Invoke();
                    var frame = new DispatcherFrame();
                    ui.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
                    Dispatcher.PushFrame(frame);
                }
                finally
                {
                    ui.Hooks.OperationStarted -= watch;
                }

                bool menuOk = clicked && held;
                log.AppendLine($"menu-gate       clicked={(clicked ? "yes" : "no")} gate={(held ? "held" : "not held")} {(menuOk ? "OK" : "FAIL")}");
                if (!menuOk) failures++;
            }
            catch (Exception exn)
            {
                log.AppendLine("menu-gate       EXCEPTION " + exn.GetType().Name + ": " + exn.Message);
                failures++;
            }

            // [kilit-bir-kez] The frame clock raises a waiting piece of work to drawing from its own thread, and WPF writes the new
            // priority down only after it has let the work begin: the gate taken at its beginning is given back at its end.
            try
            {
                bool held = false;
                var written = typeof(DispatcherOperation).GetField("_priority", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
                var ui = Dispatcher.CurrentDispatcher;
                DispatcherOperation? raised = null;
                var frame = new DispatcherFrame();
                raised = ui.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                {
                    held = System.Threading.Monitor.IsEntered(Simulation.SimThread.Gate);
                    written.SetValue(raised, DispatcherPriority.Render);
                }));
                ui.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
                Dispatcher.PushFrame(frame);
                bool kept = System.Threading.Monitor.IsEntered(Simulation.SimThread.Gate), onceOk = held && !kept;
                log.AppendLine($"gate-once       gate={(held ? "held" : "not held")} after={(kept ? "KEPT" : "given back")} {(onceOk ? "OK" : "FAIL")}");
                if (!onceOk) failures++;
            }
            catch (Exception exn)
            {
                log.AppendLine("gate-once       EXCEPTION " + exn.GetType().Name + ": " + exn.Message);
                failures++;
            }

            // [kare-beklemez] A simulation in the middle of a long step holds nobody up: a frame goes on without the gate, what it
            // did not read is read when the step is over, a panel's timer and a camera's drag do not wait either.
            try
            {
                var slow = new Simulation.LongStep(0.4);
                var camera = Simulation.SimThread.TurnsCamera;
                Simulation.SimThread.Add(slow);
                try
                {
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    void Until(Func<bool> done)
                    {
                        // drawing's priority: any other work of the window's waits for the gate
                        double until = clock.Elapsed.TotalSeconds + 20;   // (each wait its own: a busy computer spent them all on the first ones)
                        while (!done() && clock.Elapsed.TotalSeconds < until) Dispatcher.CurrentDispatcher.Invoke(() => System.Threading.Thread.Sleep(1), DispatcherPriority.Render);
                    }

                    Until(() => slow.Steps > 0 && slow.InStep);
                    double from = clock.Elapsed.TotalMilliseconds;
                    bool had = Simulation.SimThread.TryHold(true, out var hold);
                    if (had) hold.Dispose();
                    double frame = clock.Elapsed.TotalMilliseconds - from;

                    Simulation.SimThread.TurnsCamera = () => true;
                    from = clock.Elapsed.TotalMilliseconds;
                    System.Windows.Input.InputManager.Current.ProcessInput(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount)
                    { RoutedEvent = System.Windows.Input.Mouse.PreviewMouseMoveEvent });
                    double drag = clock.Elapsed.TotalMilliseconds - from;
                    Simulation.SimThread.TurnsCamera = camera;

                    // the drag that ends between two of a move's events: what follows from a free one is held, and given back
                    System.Windows.Input.NotifyInputEventHandler end = (_, _) => Simulation.SimThread.TurnsCamera = () => false;
                    System.Windows.Input.InputManager.Current.PostNotifyInput += end;
                    Simulation.SimThread.TurnsCamera = () => true;
                    System.Windows.Input.InputManager.Current.ProcessInput(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount)
                    { RoutedEvent = System.Windows.Input.Mouse.PreviewMouseMoveEvent });
                    System.Windows.Input.InputManager.Current.PostNotifyInput -= end;
                    Simulation.SimThread.TurnsCamera = camera;
                    bool kept = System.Threading.Monitor.IsEntered(Simulation.SimThread.Gate);

                    // a pointer that moves in the middle of a step: its moves pass, the last is raised when the step is over, once
                    // and with the gate; what comes after a move is handled after it
                    var heard = new System.Collections.Generic.List<string>();
                    System.Windows.Input.NotifyInputEventHandler hear = (_, n) =>
                    {
                        if (!n.StagingItem.Input.Handled && n.StagingItem.Input.RoutedEvent?.Name is "MouseMove" or "PreviewMouseWheel")
                            heard.Add(n.StagingItem.Input.RoutedEvent.Name + (System.Threading.Monitor.IsEntered(Simulation.SimThread.Gate) && !slow.InStep ? "" : "!"));
                    };
                    void Raise(System.Windows.Input.InputEventArgs input, RoutedEvent what)
                    {
                        input.RoutedEvent = what;
                        System.Windows.Input.InputManager.Current.ProcessInput(input);
                    }

                    void Point() => Raise(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount), System.Windows.Input.Mouse.PreviewMouseMoveEvent);
                    System.Windows.Input.InputManager.Current.PostNotifyInput += hear;
                    double moves;
                    try
                    {
                        Until(() => !slow.InStep);
                        Until(() => slow.InStep);
                        from = clock.Elapsed.TotalMilliseconds;
                        for (int k = 0; k < 5; k++) Point();
                        moves = clock.Elapsed.TotalMilliseconds - from;
                        Until(() => heard.Count > 0);
                        Until(() => !slow.InStep);
                        Until(() => slow.InStep);
                        Point();
                        Raise(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, 0), System.Windows.Input.Mouse.PreviewMouseWheelEvent);
                    }
                    finally
                    {
                        System.Windows.Input.InputManager.Current.PostNotifyInput -= hear;
                    }

                    string order = string.Join(" ", heard);
                    // (the window asks where the pointer is after a layout too: a move of its own may stand between)
                    int resent = heard.Count(h => h == "MouseMove");
                    bool pointer = moves < 200 && resent is >= 2 and <= 4 && heard.Count == resent + 1 && heard[^1] == "PreviewMouseWheel";

                    int read = 0, inStep = 0, without = 0;
                    void Read()
                    {
                        read++;
                        if (slow.InStep) inStep++;
                        if (!System.Threading.Monitor.IsEntered(Simulation.SimThread.Gate)) without++;
                    }

                    Action owed = Read;
                    for (int k = 0; k < 3; k++) Simulation.SimThread.Owe(owed, true);
                    Until(() => read > 0);
                    int once = read;

                    Until(() => slow.InStep);
                    var timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(5) };
                    int ticks = 0;
                    Simulation.SimThread.OnTick(timer, () =>
                    {
                        ticks++;
                        Read();
                        timer.Stop();
                    });
                    timer.Start();
                    double longest = 0, latest = clock.Elapsed.TotalSeconds + 20;
                    while (ticks == 0 && clock.Elapsed.TotalSeconds < latest)
                    {
                        from = clock.Elapsed.TotalMilliseconds;
                        Dispatcher.CurrentDispatcher.Invoke(() => System.Threading.Thread.Sleep(1), DispatcherPriority.Render);
                        if (ticks == 0) longest = Math.Max(longest, clock.Elapsed.TotalMilliseconds - from);
                    }

                    // (a busy computer may put this thread off for tens of ms; a step is 400)
                    // the window's raw reports, made as WPF makes them: a move is known by them, a button's press is no move
                    System.Windows.Input.InputEventArgs Report(PresentationSource source, string actions, int at = 5)
                    {
                        var made = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                        var wpf = typeof(System.Windows.Input.InputManager).Assembly;
                        var kinds = wpf.GetType("System.Windows.Input.RawMouseActions", true)!;
                        var report = Activator.CreateInstance(wpf.GetType("System.Windows.Input.RawMouseInputReport", true)!, made, null,
                            new object[] { System.Windows.Input.InputMode.Foreground, 0, source, Enum.Parse(kinds, actions), at, at, 0, IntPtr.Zero }, null);
                        var raised = (System.Windows.Input.InputEventArgs)Activator.CreateInstance(wpf.GetType("System.Windows.Input.InputReportEventArgs", true)!, made, null,
                            new[] { null, report }, null)!;   // (WPF's own say no device either: the mouse takes them for its own)
                        raised.RoutedEvent = (RoutedEvent)typeof(System.Windows.Input.InputManager).GetField("PreviewInputReportEvent", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)!.GetValue(null)!;
                        return raised;
                    }

                    using var source = new System.Windows.Interop.HwndSource(0, unchecked((int)0x90000000), 0x08000080, -900, -900, 40, 40, "gate-long-step", IntPtr.Zero);
                    bool Reports(string actions) => Simulation.SimThread.ReportsMove(Report(source, actions));
                    bool raw = Reports("AbsoluteMove") && Reports("QueryCursor") && !Reports("Button1Press") && !Reports("AbsoluteMove, Button1Release");

                    // a camera's drag as the window reports it, from the press to the release: the gate is given back after it
                    bool pressed = false, dragged = false, let = false;
                    var pad = new System.Windows.Controls.Border { Width = 40, Height = 40, Background = System.Windows.Media.Brushes.Transparent };
                    pad.MouseDown += (_, _) => pressed = pad.CaptureMouse();
                    pad.MouseMove += (_, _) => dragged |= pressed;
                    pad.MouseUp += (_, _) =>
                    {
                        let = System.Threading.Monitor.IsEntered(Simulation.SimThread.Gate);
                        pad.ReleaseMouseCapture();
                    };
                    source.RootVisual = pad;
                    pad.UpdateLayout();
                    Simulation.SimThread.TurnsCamera = () => pad.IsMouseCaptured;
                    foreach (string what in new[] { "Activate, AbsoluteMove", "Button3Press", "AbsoluteMove", "Button3Release" })
                    {
                        if (what == "Button3Press" && !pad.IsMouseOver) pad.CaptureMouse();   // (another window may lie over this one)
                        System.Windows.Input.InputManager.Current.ProcessInput(Report(source, what));
                    }

                    Simulation.SimThread.TurnsCamera = camera;
                    kept |= System.Threading.Monitor.IsEntered(Simulation.SimThread.Gate);
                    bool button = pressed && dragged && let;

                    // [tekerlek-beklemez] the wheel and the camera's button in the middle of a step, where they move a camera and nothing else
                    int turned = 0, gated = 0;
                    pad.MouseWheel += (_, _) => turned++;
                    pad.MouseWheel += (_, _) => gated += System.Threading.Monitor.IsEntered(Simulation.SimThread.Gate) ? 1 : 0;
                    pad.MouseDown += (_, _) => gated += System.Threading.Monitor.IsEntered(Simulation.SimThread.Gate) ? 1 : 0;
                    var only = Simulation.SimThread.OnlyCamera;
                    double wheel;
                    bool outside = false;
                    try
                    {
                        Simulation.SimThread.OnlyCamera = _ => true;
                        pad.CaptureMouse();   // (the pointer is wherever it is: what comes goes to the pad)
                        System.Windows.Input.InputManager.Current.ProcessInput(Report(source, "Activate"));
                        Until(() => !slow.InStep);
                        Until(() => slow.InStep);
                        from = clock.Elapsed.TotalMilliseconds;
                        pressed = false;
                        foreach (string what in new[] { "VerticalWheelRotate", "Button2Press", "Button2Release" })
                            System.Windows.Input.InputManager.Current.ProcessInput(Report(source, what));
                        wheel = clock.Elapsed.TotalMilliseconds - from;

                        // let go outside the view it turns: WPF tells of that first, by an event of its own
                        pad.CaptureMouse();
                        System.Windows.Input.InputManager.Current.ProcessInput(Report(source, "AbsoluteMove", 500));
                        Until(() => !slow.InStep);
                        Until(() => slow.InStep);
                        from = clock.Elapsed.TotalMilliseconds;
                        System.Windows.Input.NotifyInputEventHandler tell = (_, n) =>
                            outside |= n.StagingItem.Input.RoutedEvent == System.Windows.Input.Mouse.PreviewMouseUpOutsideCapturedElementEvent;
                        System.Windows.Input.InputManager.Current.PostNotifyInput += tell;
                        foreach (string what in new[] { "Button2Press", "Button2Release" })
                            System.Windows.Input.InputManager.Current.ProcessInput(Report(source, what, 500));
                        System.Windows.Input.InputManager.Current.PostNotifyInput -= tell;
                        wheel = Math.Max(wheel, clock.Elapsed.TotalMilliseconds - from);
                        Simulation.SimThread.OnlyCamera = _ => false;
                        pad.CaptureMouse();
                        System.Windows.Input.InputManager.Current.ProcessInput(Report(source, "VerticalWheelRotate"));   // one that is a panel's: with the gate
                        pad.ReleaseMouseCapture();
                    }
                    finally
                    {
                        Simulation.SimThread.OnlyCamera = only;
                    }

                    kept |= System.Threading.Monitor.IsEntered(Simulation.SimThread.Gate);
                    bool wheeled = pressed && outside && turned == 2 && gated == 1 && wheel < 200;   // (a step is 400)
                    bool stepOk = wheeled && raw && button && pointer && !kept && !had && frame < 200 && drag < 200 && once == 1 && ticks == 1 && inStep == 0 && without == 0 && longest < 200;
                    log.AppendLine($"gate-long-step  frame={(had ? "had it" : "went on")} drag={(drag < 200 ? "went on" : "waited")} gate={(kept ? "KEPT" : "given back")} pointer={(pointer ? "went on" : $"FAIL {moves:0} ms: {order}")} reports={(raw ? "read" : "FAIL")} button={(button ? "heard" : $"FAIL {pressed} {dragged} {let}")} wheel={(wheeled ? "went on" : $"FAIL {wheel:0} ms: {pressed} {turned} {gated}")} read={once} tick={ticks} in-step={inStep} without={without} {(stepOk ? "OK" : $"FAIL frame {frame:0} drag {drag:0} longest {longest:0} ms")}");
                    if (!stepOk) failures++;
                }
                finally
                {
                    Simulation.SimThread.TurnsCamera = camera;
                    Simulation.SimThread.Remove(slow);
                }
            }
            catch (Exception exn)
            {
                log.AppendLine("gate-long-step  EXCEPTION " + exn.GetType().Name + ": " + exn.Message);
                failures++;
            }

            // [baslat-arkada] A run is made beside the window, which goes on handling what comes; one that was given up leaves nothing.
            try
            {
                if (System.Threading.SynchronizationContext.Current == null)
                    System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
                var session = new World.WorldSession(PartLibrary.Default);
                double longest = 0;
                (bool Runs, string? Why) Made(Action? meanwhile)
                {
                    var world = RobotTwin.CoreSim.Sandbox.WorldCatalog.Build("production-line", PartLibrary.Default)!;
                    var start = session.StartBeside(world, new RobotTwin.CoreSim.Automation.ApproximateGeometry(world, PartLibrary.Default) { Pins = true });
                    meanwhile?.Invoke();
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    while (!start.IsCompleted && clock.Elapsed.TotalSeconds < 60)
                    {
                        double from = clock.Elapsed.TotalMilliseconds;
                        Dispatcher.CurrentDispatcher.Invoke(() => System.Threading.Thread.Sleep(1), DispatcherPriority.Background);
                        if (!start.IsCompleted) longest = Math.Max(longest, clock.Elapsed.TotalMilliseconds - from);
                    }

                    return start.IsCompleted ? start.Result : (false, "not done in a minute");
                }

                var made = Made(null);
                bool runs = made.Runs && session.State == Simulation.SimState.Running && session.Engine != null && session.ShapesAskedLate == 0;
                double building = session.LastStartProfile.Length == 0 ? 0 : System.Text.RegularExpressions.Regex.Matches(session.LastStartProfile, @"(?:^|· )\S+ (\d+)").Sum(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));
                session.Stop();
                longest = 0;
                var given = Made(session.Stop);
                bool gone = !given.Runs && given.Why == null && session.State == Simulation.SimState.Stopped && session.Engine == null;
                bool wentOn = longest < Math.Max(150, building / 2);
                log.AppendLine($"start-beside    runs={(runs ? "yes" : "NO " + made.Why)} given-up={(gone ? "gone" : "STAYS")} window={(wentOn ? "went on" : "WAITED")} {(runs && gone && wentOn ? "OK" : $"FAIL longest {longest:0} of {building:0} ms")}");
                if (!(runs && gone && wentOn)) failures++;
            }
            catch (Exception exn)
            {
                log.AppendLine("start-beside    EXCEPTION " + exn.GetType().Name + ": " + exn.Message);
                failures++;
            }

            // The menu editor's two columns of boxes: their headings stand apart, each over its own boxes
            try
            {
                var rows = Shell.MenuCustom.EditRows(new[] { "Kes", "Kopyala", "Sil" }, new Shell.AppSettings(), new System.Collections.Generic.Dictionary<string, System.Windows.Controls.CheckBox>(), new System.Collections.Generic.Dictionary<string, System.Windows.Controls.CheckBox>());
                rows.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                rows.Arrange(new Rect(rows.DesiredSize));
                Rect At(UIElement e) => e.TransformToAncestor(rows).TransformBounds(new Rect(e.RenderSize));
                var heads = rows.Children.OfType<System.Windows.Controls.TextBlock>().Where(t => System.Windows.Controls.Grid.GetRow(t) == 0).OrderBy(t => System.Windows.Controls.Grid.GetColumn(t)).ToList();
                var boxes = rows.Children.OfType<System.Windows.Controls.CheckBox>().Where(b => System.Windows.Controls.Grid.GetRow(b) == 1).OrderBy(b => System.Windows.Controls.Grid.GetColumn(b)).ToList();
                double gap = heads.Count == 3 ? At(heads[2]).Left - At(heads[1]).Right : -1;
                double off = heads.Count == 3 && boxes.Count == 2
                    ? Math.Max(Math.Abs((At(heads[1]).Left + At(heads[1]).Right) / 2 - (At(boxes[0]).Left + At(boxes[0]).Right) / 2), Math.Abs((At(heads[2]).Left + At(heads[2]).Right) / 2 - (At(boxes[1]).Left + At(boxes[1]).Right) / 2))
                    : 99;
                bool headsOk = gap >= 12 && off <= 1;
                log.AppendLine($"menu-headings   gap={gap:F0}px off-centre={off:F1}px {(headsOk ? "OK" : "FAIL")}");
                if (!headsOk) failures++;
            }
            catch (Exception exn)
            {
                log.AppendLine("menu-headings   EXCEPTION " + exn.GetType().Name + ": " + exn.Message);
                failures++;
            }

            // What a screen reader says of a control is in the language shown, as its tooltip is (in English a tool was named
            // "Kablo çek" beside the tooltip "Draw a cable")
            {
                string was = Shell.Lang.Current;
                try
                {
                    Shell.Lang.Load("en");
                    var tool = new System.Windows.Controls.Button { ToolTip = "Kablo çek" };
                    System.Windows.Automation.AutomationProperties.SetName(tool, "Kablo çek");
                    Shell.Lang.Translate(tool);
                    string said = System.Windows.Automation.AutomationProperties.GetName(tool);
                    // a button that shows only an icon is named by its tooltip, and follows it when it changes
                    var icon = new System.Windows.Controls.Button { Content = new System.Windows.Shapes.Path(), ToolTip = "Kapat (Ctrl+W)" };
                    Shell.ReaderNames.Name(icon);
                    Shell.Lang.Translate(icon);
                    string first = System.Windows.Automation.AutomationProperties.GetName(icon);
                    icon.ToolTip = "Kaydedilmemiş değişiklikler var · Kapat (Ctrl+W)";
                    string then = System.Windows.Automation.AutomationProperties.GetName(icon);
                    // one whose tooltip comes after it is loaded, in several lines: named by the first
                    var late = new System.Windows.Controls.Button { Content = new System.Windows.Shapes.Path() };
                    Shell.ReaderNames.Name(late);
                    Shell.Lang.Translate(late);
                    late.ToolTip = "Kapat (Ctrl+W)\nKaydedilmemiş değişiklikler var";
                    string lateName = System.Windows.Automation.AutomationProperties.GetName(late);
                    // a choice box is named by its tooltip, a text box with no tooltip by the hint its empty box shows
                    var speed = new System.Windows.Controls.ComboBox { ToolTip = "Simülasyon hızı" };
                    Shell.ReaderNames.NameInput(speed);
                    Shell.Lang.Translate(speed);
                    string speedName = System.Windows.Automation.AutomationProperties.GetName(speed);
                    var search = new System.Windows.Controls.TextBox { Tag = "Sahnede ara" };
                    Shell.ReaderNames.NameInput(search);
                    Shell.Lang.Translate(search);
                    string searchName = System.Windows.Automation.AutomationProperties.GetName(search);
                    // a tab's item says its title, not its class
                    string tabName = new Shell.OpenDocument(Shell.DocumentKind.World).ToString() ?? string.Empty;
                    // a text with a name in it is read without the name's marks, and follows its text
                    var marked = new System.Windows.Controls.TextBlock { Text = Shell.Lang.Name("Far sag") + " ← " + Shell.Lang.Name("Govde") };
                    Shell.ReaderNames.NameText(marked);
                    Shell.Lang.Translate(marked);
                    string markedName = System.Windows.Automation.AutomationProperties.GetName(marked);
                    marked.Text = Shell.Lang.Name("Far sol");
                    string markedThen = System.Windows.Automation.AutomationProperties.GetName(marked);
                    bool readerOk = said == "Draw a cable" && (tool.ToolTip as string) == said
                        && first == "Close (Ctrl+W)" && then == "There are unsaved changes · Close (Ctrl+W)" && (icon.ToolTip as string) == then
                        && lateName == "Close (Ctrl+W)" && speedName == "Simulation speed" && searchName == "Search the scene"
                        && tabName.Length > 0 && !tabName.Contains("OpenDocument")
                        && markedName == "Far sag ← Govde" && markedThen == "Far sol";
                    log.AppendLine($"reader-names    \"Kablo çek\" -> \"{said}\"; icon \"{first}\" -> \"{then}\"; late \"{lateName}\"; inputs \"{speedName}\", \"{searchName}\"; tab \"{tabName}\"; marked \"{markedName}\" -> \"{markedThen}\" {(readerOk ? "OK" : "FAIL")}");
                    if (!readerOk) failures++;
                }
                catch (Exception exn)
                {
                    log.AppendLine("reader-names    EXCEPTION " + exn.GetType().Name + ": " + exn.Message);
                    failures++;
                }
                finally
                {
                    Shell.Lang.Load(was);
                }
            }

            // [ai-proje-uretim] A project an AI agent builds through the API opens whole and editable here: built by the API in
            // this process (a circuit, a part model, a world with a sensor), project.validate clean, then each document read by
            // the app's own loaders and used as the app uses it (the circuit compiled and run, the model read, the world's 3D
            // scene built off screen and its physics run).
            {
                string dir = Path.Combine(Path.GetTempPath(), "robotwin-selftest-ai-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                try
                {
                    Directory.CreateDirectory(dir);
                    using var api = new RobotTwin.CoreSim.Automation.ApiSession(new RobotTwin.CoreSim.Automation.ApiHostOptions { Backend = "studio", Library = lib });
                    System.Text.Json.Nodes.JsonNode? Call(string method, string json) => api.Call(method, System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject());
                    string Q(string file) => System.Text.Json.Nodes.JsonValue.Create(Path.Combine(dir, file))!.ToJsonString();
                    Call("circuit.new", "{\"title\":\"LED\"}");
                    Call("circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"bat-9v\"},{\"op\":\"add_part\",\"part\":\"resistor\",\"params\":{\"resistance\":\"470\"}},"
                        + "{\"op\":\"add_part\",\"part\":\"led5-red\"},{\"op\":\"connect\",\"a\":\"BT1.+\",\"b\":\"R1.A\"},{\"op\":\"connect\",\"a\":\"R1.B\",\"b\":\"D1.A\"},"
                        + "{\"op\":\"net\",\"pins\":[\"D1.K\",\"BT1.-\"],\"name\":\"GND\"}]}");
                    Call("circuit.save", "{\"path\":" + Q("led.rwproj") + "}");
                    Call("model.new", "{\"title\":\"Blok\"}");
                    Call("model.save", "{\"path\":" + Q("blok.rwmodel") + "}");
                    Call("world.load", "{\"example\":\"empty\",\"firmware\":false}");
                    Call("world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.1,0.1,0.1],\"position\":[0,0,0],\"name\":\"Kutu\"}]}");
                    Call("sensor.add", "{\"name\":\"imu\",\"type\":\"imu\",\"object\":\"Kutu\"}");
                    Call("world.save", "{\"path\":" + Q("dunya.rwworld") + "}");
                    var check = Call("project.validate", "{\"path\":" + System.Text.Json.Nodes.JsonValue.Create(dir)!.ToJsonString() + "}")!;
                    bool clean = (bool)check["clean"]!;

                    var package = RobotTwin.CoreSim.Formats.ProjectPackage.Load(Path.Combine(dir, "led.rwproj"));
                    var compiled = CircuitCompiler.Compile(package.Schematic, lib);
                    var sim = new AnalogSimulator(compiled.Circuit);
                    sim.Initialize();
                    for (int i = 0; i < 20; i++) sim.Step(1e-3);
                    var model = RobotTwin.CoreSim.Modeling.ModelDocument.Load(Path.Combine(dir, "blok.rwmodel"));
                    var world = RobotTwin.CoreSim.Sandbox.WorldDocument.Load(Path.Combine(dir, "dunya.rwworld"));
                    var geometry = Automation.StudioApiHost.SceneGeometry.For(world);
                    var physics = RobotTwin.CoreSim.Sandbox.WorldPhysics.Build(world, geometry.GeometryOf, null);
                    var box = world.Objects.FirstOrDefault(o => o.Name == "Kutu");
                    double ZOf() => box != null && physics.PoseOf(box.Id) is { } pose ? pose.Position.Z : double.NaN;
                    double z0 = ZOf();
                    physics.Advance(0.1, null);
                    double z = ZOf();   // the box (its frame on its base) rests on the floor: it neither sinks through nor jumps
                    bool ok = clean && package.Schematic.Parts.Count == 3 && sim.Time > 0.019 && model.Title == "Blok" && box != null && double.IsFinite(z) && Math.Abs(z - z0) < 0.002;
                    log.AppendLine($"ai-project      validate={(clean ? "clean" : "issues " + check["issues"]?.ToJsonString())} circuit parts={package.Schematic.Parts.Count} sim t={sim.Time:0.000}s " +
                                   $"model={model.Title} world objects={world.Objects.Count} box z {z0 * 1000:0.0} -> {z * 1000:0.0} mm {(ok ? "OK" : "FAIL")}");
                    if (!ok) failures++;
                }
                catch (Exception exn) when (exn is not OutOfMemoryException)
                {
                    failures++;
                    log.AppendLine("ai-project      EXCEPTION " + exn.GetType().Name + ": " + exn.Message);
                }
                finally
                {
                    try
                    {
                        Directory.Delete(dir, true);
                    }
                    catch (IOException)
                    {
                    }
                }
            }

            log.AppendLine(failures == 0 ? "SELFTEST PASS" : $"SELFTEST FAIL ({failures})");
            if (outPath != null) File.WriteAllText(outPath, log.ToString());
            return failures == 0 ? 0 : 1;
        }
    }
}
