using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio
{
    /// <summary>
    /// [proje] --journeys report.txt [--journeys-count N]: the app used as a user uses it, project after project, through the
    /// same commands its buttons and menus run: a project made from every template (an empty one, each circuit and robot
    /// example, each world), its main document opened and every view of a circuit shown, a circuit, a part and a world
    /// added, the circuit renamed while a world of the project uses it as a robot (the world must follow), the main
    /// document duplicated and the copy deleted, it exported and imported into the next project, everything opened again
    /// and closed. Every step that throws, and every error the window's dispatcher catches meanwhile, is written to the
    /// report with its project and step; the exit code is the count of failed journeys.
    /// </summary>
    public partial class MainWindow
    {
        /// <summary>
        /// [baslat-arkada] The world run as its button runs it: the click comes back at once and the run is made beside the window;
        /// changed meanwhile it runs as changed, stopped meanwhile it does not run, stopped and run again it does.
        /// </summary>
        private async Task RunJourney(string template, Func<string, Func<Task>, Task> step)
        {
            var session = _world.Session;
            async Task Until(Func<bool> done, string what)
            {
                var clock = Stopwatch.StartNew();
                while (!done())
                {
                    if (clock.Elapsed.TotalSeconds > 60) throw new InvalidOperationException(what);
                    await Task.Delay(5);
                }
            }

            bool Runs() => !_world.Starting && session.State == Simulation.SimState.Running;
            _world.StartsBeside = true;
            try
            {
                await step("çalıştır", async () =>
                {
                    _world.ToggleRun();
                    if (!_world.Starting || session.State != Simulation.SimState.Stopped) throw new InvalidOperationException("koşu pencereyi bekletti");
                    await Until(Runs, "koşu başlamadı");
                    if (session.ShapesAskedLate > 0) throw new InvalidOperationException($"kurulum {session.ShapesAskedLate} biçimi sonradan sordu");
                    await Until(() => session.Time > 0.01, "koşu ilerlemedi");
                    // [kapi-nobetcisi] each kind of object chosen while it runs, its panel filled from the run
                    foreach (var o in W.ActiveWorld!.Objects.GroupBy(o => (o.Kind, o.PartId)).Select(g => g.First()).Take(16).ToList())
                    {
                        _world.Scene.Select(o.Id);
                        await Task.Delay(120);
                    }

                    _world.StopSimulation();
                    if (Simulation.GateGuard.Take() is { Count: > 0 } loose) throw new InvalidOperationException("kapısız sorulanlar: " + string.Join(" ; ", loose));
                });
                await step("başlarken değiştir", async () =>
                {
                    _world.ToggleRun();
                    WorldObject? added = null;
                    W.EditWorld("Kutu eklendi", () => added = W.ActiveWorld!.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { X = 3, Y = 3, Z = 0.5 }, "PLA"));
                    await Until(Runs, "değişen dünya başlamadı");
                    if (session.Engine?.View.DrawnPoseOf(added!.Id) == null) throw new InvalidOperationException("koşuda sonradan eklenen kutu yok");
                    _world.StopSimulation();
                    W.Undo();
                });
                await step("başlarken durdur", async () =>
                {
                    _world.ToggleRun();
                    _world.StopSimulation();
                    await Until(() => !_world.Starting, "vazgeçilen kurulum bitmedi");
                    await Settle();
                    if (session.State != Simulation.SimState.Stopped || session.Engine != null) throw new InvalidOperationException("durdurulan koşu başladı");
                });
                await step("durdurup yeniden", async () =>
                {
                    _world.ToggleRun();
                    _world.StopSimulation();
                    _world.ToggleRun();
                    await Until(Runs, "yeniden istenen koşu başlamadı");
                    _world.StopSimulation();
                });
            }
            finally
            {
                _world.StartsBeside = false;
            }
        }

        public async Task<int> RunProjectJourneys(string reportPath, int most = int.MaxValue)
        {
            var report = new StringBuilder();
            string root = Path.Combine(Path.GetTempPath(), "rw-journeys");
            try
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
            catch (IOException)
            {
                root = Path.Combine(Path.GetTempPath(), "rw-journeys-" + Guid.NewGuid().ToString("N").Substring(0, 6));
            }

            Directory.CreateDirectory(root);
            string exports = Path.Combine(root, "_dışa aktarılan");
            Directory.CreateDirectory(exports);
            var dispatcherErrors = new List<string>();
            void OnError(object sender, DispatcherUnhandledExceptionEventArgs e)
            {
                dispatcherErrors.Add(e.Exception.GetType().Name + ": " + e.Exception.Message + " @ " + FirstFrame(e.Exception));
                e.Handled = true;
            }

            _journeying = true;
            Simulation.GateGuard.On = true;
            var dialogs = new List<string>();
            Dialog.Unanswered = d => dialogs.Add(d.Replace('\n', ' '));   // a question the user would have had to answer
            Application.Current.DispatcherUnhandledException += OnError;
            int failed = 0, steps = 0, errorsSeen = 0;
            string at = string.Empty;
            var layout = WatchLayout(why =>
            {
                File.WriteAllText(reportPath, report + $"HATA  {at}: {why}{Environment.NewLine}");
                Environment.Exit(1);
            });
            var watch = Stopwatch.StartNew();
            string? previousFolder = null, previousExport = null;
            var templates = NewProjectWindow.Templates().Select(x => x.Template).Take(most).ToList();
            foreach (var t in templates)
            {
                var problems = new List<string>();
                int errorsBefore = dispatcherErrors.Count;
                var sw = Stopwatch.StartNew();
                string? folder = null, main = null;
                async Task Step(string name, Func<Task> act)
                {
                    steps++;
                    at = $"{t.Key}: {name}";
                    // a watchdog: a step that waits on a window of its own (a question no dialog helper asked) is told,
                    // and that window closed, so the run goes on and the report says where it stood
                    var dog = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromSeconds(15) };
                    dog.Tick += (_, _) =>
                    {
                        foreach (Window w in Application.Current.Windows.OfType<Window>().ToList())
                        {
                            if (w == this || !w.IsVisible) continue;
                            problems.Add(name + " (beklenmeyen pencere): " + w.GetType().Name + " '" + w.Title + "'");
                            w.Close();
                        }
                    };
                    dog.Start();
                    try
                    {
                        await act();
                        await Settle();
                    }
                    catch (Exception ex)
                    {
                        problems.Add(name + ": " + ex.GetType().Name + ": " + ex.Message + " @ " + FirstFrame(ex));
                    }
                    finally
                    {
                        dog.Stop();
                    }

                    for (int k = errorsBefore; k < dispatcherErrors.Count; k++) problems.Add(name + " (pencere): " + dispatcherErrors[k]);
                    errorsBefore = dispatcherErrors.Count;
                    foreach (var d in dialogs) problems.Add(name + " (soru): " + d);
                    dialogs.Clear();
                }

                void CloseRenderWindows()
                {
                    foreach (var rw in Application.Current.Windows.OfType<RobotWin.Studio.Analysis.RenderWindow>().ToList()) rw.Close();
                }

                Task Do(Action a)
                {
                    a();
                    return Task.CompletedTask;
                }

                await Step("proje oluştur", () => Do(() =>
                {
                    string page;
                    (folder, main, page) = NewProjectWindow.Create(root, t.Key.Replace(':', '-'), t);
                    // [kart-resmi] its card on the start page has the template's picture from the first moment
                    if (main != null && TemplateCovers.Get(t.Key) != null && !Pages.HomePage.HasPreview(main)) throw new InvalidOperationException("dosya önizleme resmi taşımıyor");
                    OpenProject(folder, main, page);
                    if (ProjectFolder == null || !string.Equals(Path.GetFullPath(ProjectFolder), Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("gezgin projeyi göstermiyor");
                }));
                if (folder == null)
                {
                    failed++;
                    report.AppendLine("HATA  " + t.Key + ": " + string.Join(" | ", problems));
                    continue;
                }

                if (main != null && ProjectMap.KindOf(main) == "project")
                {
                    // the circuit's views as the explorer lists them; its Montaj when it has one (else that asks first)
                    bool montaj = ProjectPackage.Load(main).Montaj != null;
                    foreach (var page in montaj ? new[] { "schematic", "pcb", "code", "assembly" } : new[] { "schematic", "pcb", "code" })
                        await Step("görünüm " + page, () => Do(() => NavigateStage(page)));
                }
                else if (main != null)
                {
                    await Step("dünya", () => Do(() => Navigate("world")));
                    await RunJourney(t.Key, Step);
                }

                string? circuit = null, part = null, world = null;
                await Step("yeni devre", () => Do(() => circuit = AddAndFind("project")));
                await Step("yeni parça", () => Do(() => part = AddAndFind("model")));
                await Step("yeni dünya", () => Do(() => world = AddAndFind("world")));

                // the project's circuit (the template's, else the one added) placed in the added world as a robot
                string? robotSource = main != null && ProjectMap.KindOf(main) == "project" ? main : circuit;
                if (robotSource != null && world != null)
                    await Step("robot dünyaya", () => Do(() =>
                    {
                        CloseAllDocuments();
                        var w = WorldDocument.Load(world);
                        var source = WorldRobots.SourceOf(ProjectPackage.Load(robotSource), W.Library, robotSource);
                        WorldRobots.Place(w, source.Montaj, robotSource, new WorldPose { X = 0.2 }, null, source.Hash);
                        w.Save(world);
                    }));

                // [calisma] a short study of the world saved in the project, opened from it as a document and run again (the
                // first few projects: a render takes its time)
                if (world != null && templates.IndexOf(t) < 4)
                {
                    string study = Path.Combine(folder!, Path.GetFileNameWithoutExtension(world) + RobotTwin.CoreSim.Analysis.AnalysisResult.Extension);
                    string w0 = world;
                    await Step("çalışma kaydet", () => Do(() =>
                    {
                        var r = RobotTwin.CoreSim.Analysis.AnalysisRun.Run(WorldDocument.Load(w0), new RobotTwin.CoreSim.Analysis.AnalysisSettings { Duration = 0.1, Firmware = false });
                        r.WorldPath = w0;
                        r.Save(study);
                    }));
                    await Step("çalışmayı aç", async () =>
                    {
                        OpenFile(study);
                        await Settle();
                        var shown = Application.Current.Windows.OfType<RobotWin.Studio.Analysis.RenderWindow>().FirstOrDefault(x => string.Equals(x.StudyPath, study, StringComparison.OrdinalIgnoreCase));
                        if (shown == null) throw new InvalidOperationException("çalışma render penceresinde açılmadı");
                        if (!string.Equals(W.FilePath, w0, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("çalışmanın dünyası açılmadı");
                        CloseRenderWindows();
                    });
                    await Step("çalışmayı yeniden koş", async () =>
                    {
                        var before = File.GetLastWriteTimeUtc(study);
                        await RunStudiesAgain(new[] { study });
                        if (File.GetLastWriteTimeUtc(study) <= before) throw new InvalidOperationException("çalışma yeniden yazılmadı");
                        if (RobotTwin.CoreSim.Analysis.AnalysisResult.Load(study).WorldPath != w0) throw new InvalidOperationException("çalışma dünyasını unuttu");
                    });
                }

                if (robotSource != null)
                    await Step("devreyi yeniden adlandır", () => Do(() =>
                    {
                        string to = RenameDocument(robotSource, "Ana kart") ?? throw new InvalidOperationException("adlandırılamadı");
                        if (File.Exists(robotSource) || !File.Exists(to)) throw new InvalidOperationException("dosya taşınmadı");
                        if (ProjectPackage.Load(to).Schematic.Title != "Ana kart") throw new InvalidOperationException("başlığı değişmedi");
                        if (world != null && WorldDocument.Load(world).Robots is { Count: > 0 } robots)
                        {
                            if (!robots.All(r => string.Equals(Path.GetFullPath(r.SourcePath), Path.GetFullPath(to), StringComparison.OrdinalIgnoreCase)))
                                throw new InvalidOperationException("dünya robotu eski adla arıyor");
                            if (WorldRobots.StateOf(robots[0], W.Library, out _) != RobotLinkState.UpToDate)
                                throw new InvalidOperationException("dünyadaki robot güncel değil: " + WorldRobots.StateOf(robots[0], W.Library, out _));
                        }

                        if (main == robotSource) main = to;
                        if (circuit == robotSource) circuit = to;
                    }));

                // [l6] the project's Montaj saved as a robot document, placed in the world from it and up to date there
                string? robotFrom = main != null && ProjectMap.KindOf(main) == "project" ? main : circuit;
                if (robotFrom != null && world != null && templates.IndexOf(t) < 8)
                {
                    string w1 = world, from = robotFrom;
                    await Step("robot belgesi", () => Do(() =>
                    {
                        string? doc = SaveMontajAsRobot(from);
                        if (doc == null) return;   // a circuit with nothing physical
                        if (!WorldRobots.IsRobotFile(doc)) throw new InvalidOperationException("robot belgesi bir Montaj değil");
                        var w = WorldDocument.Load(w1);
                        var src = WorldRobots.SourceOfFile(doc, W.Library);
                        var r = WorldRobots.Place(w, src.Montaj, doc, new WorldPose { X = -0.3 }, null, src.Hash);
                        if (WorldRobots.StateOf(r, W.Library, out _) != RobotLinkState.UpToDate) throw new InvalidOperationException("robot belgesinden konan robot güncel değil");
                        w.Save(w1);
                    }));
                }

                string? keep = main ?? circuit;
                if (keep != null)
                {
                    await Step("çoğalt ve sil", () => Do(() =>
                    {
                        string copy = ProjectActions.Duplicate(keep);
                        if (!File.Exists(copy)) throw new InvalidOperationException("kopya yok");
                        ProjectActions.Delete(copy);
                        if (File.Exists(copy)) throw new InvalidOperationException("kopya silinmedi");
                    }));
                    string export = Path.Combine(exports, t.Key.Replace(':', '-') + Path.GetExtension(keep));
                    await Step("dışa aktar", () => Do(() => File.Copy(keep, export, overwrite: true)));
                    if (previousExport != null)
                    {
                        string from = previousExport;
                        await Step("içe aktar", () => Do(() =>
                        {
                            var made = ProjectActions.Import(folder, new[] { from });
                            if (made.Count != 1) throw new InvalidOperationException("içe aktarılmadı");
                            OpenFile(made[0]);
                        }));
                    }

                    previousExport = export;
                }

                // everything in the project opened once more, then closed
                await Step("hepsini aç", async () =>
                {
                    foreach (var e in ProjectMap.Scan(folder, PartLibrary.Default))
                    {
                        if (e.Unreadable) throw new InvalidOperationException("okunamadı: " + Path.GetFileName(e.Path));
                        at = $"{t.Key}: hepsini aç: {Path.GetFileName(e.Path)}";
                        OpenFile(e.Path);
                        await Settle();
                        CloseRenderWindows();   // [calisma] a study opens its render window
                    }
                });
                await Step("kapat", () => Do(CloseAllDocuments));
                if (part == null && problems.Count == 0) problems.Add("parça eklenmedi");
                if (problems.Count > 0) failed++;
                report.AppendLine((problems.Count == 0 ? "ok    " : "HATA  ") + t.Key + $" ({sw.Elapsed.TotalSeconds:0.0} s)" + (problems.Count > 0 ? ": " + string.Join(" | ", problems) : string.Empty));
                previousFolder = folder;
                errorsSeen = dispatcherErrors.Count;
                File.WriteAllText(reportPath, report.ToString());   // as it goes: a hang shows how far it got
            }

            // [arac-denetimi] tools used as with the pointer, each check telling what did not hold
            if (most > 1)
            {
                var checks = new (string Name, Func<string> Run)[]
                {
                    ("bağ paneli", () => _world.MatePanelSnapshot()),
                    ("bağ paneli: ara referans", () => _world.MatePanelSnapshot("reference")),
                    ("kısıt kaynağı sahneden", () => _world.ConstraintPickCheck()),
                    ("montaj ortamı", () =>
                    {
                        string log = Path.Combine(root, "montaj-ortam.txt");
                        RunMontajEnvironmentCheck(log);
                        return File.ReadAllText(log);
                    }),
                };
                foreach (var (name, run) in checks)
                {
                    at = name;
                    steps++;
                    string wrong;
                    try
                    {
                        Navigate("world");
                        wrong = string.Join(" | ", run().Split('\n').Where(l => l.StartsWith("FAIL", StringComparison.Ordinal)));
                        await Settle();
                    }
                    catch (Exception ex)
                    {
                        wrong = ex.GetType().Name + ": " + ex.Message + " @ " + FirstFrame(ex);
                    }

                    wrong = string.Join(" | ", new[] { wrong }.Concat(dispatcherErrors.Skip(errorsSeen)).Concat(dialogs).Where(l => l.Length > 0));
                    errorsSeen = dispatcherErrors.Count;
                    dialogs.Clear();
                    if (wrong.Length > 0) failed++;
                    report.AppendLine((wrong.Length == 0 ? "ok    " : "HATA  ") + name + (wrong.Length > 0 ? ": " + wrong : string.Empty));
                }
            }

            layout.Stop();
            Application.Current.DispatcherUnhandledException -= OnError;
            Dialog.Unanswered = null;
            report.AppendLine($"sonuç: {templates.Count} proje, {steps} adım, {failed} hatalı proje, {watch.Elapsed.TotalSeconds:0} s");
            File.WriteAllText(reportPath, report.ToString());
            try
            {
                Directory.Delete(root, true);
            }
            catch (IOException)
            {
                // a file still held: the next run clears it
            }

            return failed;
        }

        /// <summary>Adds a document of a kind to the project as its Yeni ekle does; the new file's path.</summary>
        private string AddAndFind(string kind)
        {
            string folder = ProjectFolder ?? throw new InvalidOperationException("proje yok");
            var before = new HashSet<string>(Directory.GetFiles(folder), StringComparer.OrdinalIgnoreCase);
            AddToProject(kind);
            var made = Directory.GetFiles(folder).Where(f => !before.Contains(f)).ToList();
            if (made.Count != 1) throw new InvalidOperationException(made.Count + " dosya oluştu");
            if (!string.Equals(ExplorerActivePath() is { } open ? Path.GetFullPath(open) : null, Path.GetFullPath(made[0]), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("eklenen belge açılmadı");
            return made[0];
        }

        private void CloseAllDocuments()
        {
            foreach (var d in W.Documents.ToList())
            {
                if (W.Documents.Count <= 1) break;
                W.Close(d);
            }
        }

        /// <summary>
        /// Lets the window draw and settle (the layout, the pages' own deferred work); bounded in time: a 3D page draws every
        /// frame and is never idle.
        /// </summary>
        private async Task Settle()
        {
            await Dispatcher.Yield(DispatcherPriority.Background);
            await Task.WhenAny(Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle).Task, Task.Delay(400));
        }

        /// <summary>
        /// [yerlesim-dongusu] Watches for a layout that never ends: two sizes that each ask for the other, frame after frame. The
        /// window then does nothing but lay itself out: no click, key or deferred work is heard again. Told by what goes on
        /// changing its size; the run cannot go on, as nothing of it would be heard either.
        /// </summary>
        private DispatcherTimer WatchLayout(Action<string> frozen)
        {
            bool heard = true;
            int deaf = 0;
            var sizes = new Dictionary<FrameworkElement, Size>();
            var restless = new Dictionary<FrameworkElement, string>();
            var timer = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(100) };
            timer.Tick += (_, _) =>
            {
                if (heard)
                {
                    (heard, deaf) = (false, 0);
                    sizes.Clear();
                    restless.Clear();
                    Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => heard = true));
                    return;
                }

                if (++deaf < 200) return;
                void Look(DependencyObject at)
                {
                    if (at is FrameworkElement { IsVisible: true } e)
                    {
                        if (sizes.TryGetValue(e, out var was) && was != e.RenderSize) restless[e] = $"{was.Width:0.##}×{was.Height:0.##} ↔ {e.RenderSize.Width:0.##}×{e.RenderSize.Height:0.##}";
                        sizes[e] = e.RenderSize;
                    }

                    for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(at); i++) Look(System.Windows.Media.VisualTreeHelper.GetChild(at, i));
                }

                Look(this);
                if (deaf < 260) return;
                timer.Stop();
                static string Path(DependencyObject? at) => at == null ? string.Empty
                    : Path(System.Windows.Media.VisualTreeHelper.GetParent(at)) + "/" + at.GetType().Name + (at is FrameworkElement { Name.Length: > 0 } f ? "#" + f.Name : string.Empty);
                frozen("yerleşim bitmiyor: " + (restless.Count == 0 ? "-" : string.Join(" · ", restless.Take(6).Select(x => Path(x.Key) + " " + x.Value))));
            };
            timer.Start();
            return timer;
        }

        private static string FirstFrame(Exception ex)
        {
            var line = (ex.StackTrace ?? string.Empty).Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Contains("RobotWin", StringComparison.Ordinal));
            return line ?? string.Empty;
        }
    }
}
