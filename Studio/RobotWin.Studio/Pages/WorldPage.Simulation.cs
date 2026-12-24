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
    public partial class WorldPage
    {
        // ================================================================ simulation

        private void OnRun(object sender, RoutedEventArgs e) => RunOrTry();

        /// <summary>Parts of the active world that start inside each other (for --overlap-report and checks).</summary>
        public System.Collections.Generic.IReadOnlyList<string> OverlapReport()
        {
            var world = World;
            if (world == null) return System.Array.Empty<string>();
            var physics = RobotTwin.CoreSim.Sandbox.WorldPhysics.Build(world, Scene.GeometryOf, null);
            var lines = physics.FindInterpenetrations(0.001).Select(o => $"{world.Find(o.A)?.Name ?? o.A} ↔ {world.Find(o.B)?.Name ?? o.B}: {o.Depth * 1000:F1} mm").ToList();
            lines.AddRange(physics.JoinedOverlaps().Select(i => "bağlı: " + i.Message));   // [audit]
            lines.AddRange(physics.LockedJoints().Select(i => "kilit: " + i.Message));   // [kilit]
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
        public void ToggleRun() => RunOrTry();   // [montaj-ortami] an assembly is tried in a world

        /// <summary>[code] Starts the world from the beginning (new code was written to one of its boards).</summary>
        public void RestartSimulation()
        {
            if (_starting || _session.State != Simulation.SimState.Stopped) StopSimulation();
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

        // [baslat-arkada] The world is being started: its sketches built first ([k17]), then its run, the window going on. Stop gives
        // the start up. An edit has it made anew, and so does a run asked for while one that was given up is still being built.
        private bool _starting, _givenUp, _startAnew;
        private Action? _begun;   // what waits for the run to begin

        /// <summary>Whether the window goes on while a run is made; a snapshot or a check keeps the start in step with its call.</summary>
        internal bool StartsBeside { get; set; } = !Shell.Unattended.Active || Shell.Unattended.Benchmarking;

        /// <summary>A run is being made.</summary>
        internal bool Starting => _starting;

        /// <summary>The page's run (the app's own checks).</summary>
        internal WorldSession Session => _session;

        /// <summary>
        /// Runs the world, or pauses and resumes one that runs. <paramref name="begun"/>: done as a run that starts now begins,
        /// before its first step; not at all when it does not start.
        /// </summary>
        private async void Run(Action? begun = null)
        {
            var world = World;
            if (world == null) return;
            if (_starting)
            {
                if (_givenUp) (_startAnew, _begun) = (true, begun);
                return;
            }

            switch (_session.State)
            {
                case SimState.Running:
                    _session.Pause();
                    W.Status = "Duraklatıldı";
                    break;
                case SimState.Paused:
                    _session.Resume();
                    W.Status = RunningStatus(world);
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

                    void Began()
                    {
                        _starting = false;
                        _session.BeginJournal();   // [kayit-buradan] the inputs from the run's start: a recording begun later replays them
                        LogDriveReport();
                        NoteRunInputs();   // [d19-9] the values the run had to replace, in the problems list

                        _serialShown = 0;
                        SerialView.Clear();
                        W.Status = RunningStatus(world);
                        UpdateRunButton();
                        TakeBegun()?.Invoke();
                    }

                    _begun = begun;
                    if (!StartsBeside)
                    {
                        if (_session.Start(world, Automation.StudioApiHost.SceneGeometry.Of(Scene), out var message))
                        {
                            Began();
                            return;
                        }

                        _begun = null;
                        W.Status = message;
                        return;
                    }

                    (_starting, _givenUp, _startAnew) = (true, false, false);
                    UpdateRunButton();
                    bool runs = false;
                    string? why = null;
                    try
                    {
                        (runs, why) = await StartBeside(world, Began);
                    }
                    finally
                    {
                        if (!runs)
                        {
                            _starting = false;
                            UpdateRunButton();
                        }
                    }

                    if (runs) return;   // (stopped and run again since, perhaps)
                    var next = TakeBegun();
                    if (_startAnew) Run(next);
                    else if (why != null) W.Status = why;
                    return;
            }

            UpdateRunButton();
        }

        /// <summary>
        /// [k17] Sketches not built yet are built first, with the progress in the status bar: the start then finds them built.
        /// [baslat-arkada] Then the run itself. Both off the window's thread.
        /// </summary>
        private async System.Threading.Tasks.Task<(bool Runs, string? Why)> StartBeside(WorldDocument world, Action began)
        {
            var unbuilt = _session.UnbuiltSketches(world, Scene.CableLength);
            var unbuiltAvr = _session.UnbuiltAvrSketches(world, Scene.CableLength);   // [avr-basliksiz]
            int total = unbuilt.Count + unbuiltAvr.Count, k = 0;
            foreach (var (where, source, rp2040) in unbuilt)
            {
                W.Status = $"Çizim derleniyor: {where} ({++k}/{total})…";
                await System.Threading.Tasks.Task.Run(() => RobotWin.Studio.Firmware.ArduinoCompiler.CompileEsp32(source, rp2040));
                if (_givenUp) return (false, null);
            }

            foreach (var (where, source, fqbn) in unbuiltAvr)
            {
                W.Status = $"Çizim derleniyor: {where} ({++k}/{total})…";
                await System.Threading.Tasks.Task.Run(() => Automation.StudioApiHost.BuildAvr(source, fqbn));
                if (_givenUp) return (false, null);
            }

            W.Status = "Dünya kuruluyor…";
            return await _session.StartBeside(world, Automation.StudioApiHost.SceneGeometry.Of(Scene), began);
        }

        private Action? TakeBegun()
        {
            var begun = _begun;
            _begun = null;
            return begun;
        }

        /// <summary>[baslat-arkada] The world changed while its run is being made: another is made of it as it is now.</summary>
        private void StartAnew()
        {
            if (!_starting || _givenUp && !_startAnew) return;
            (_givenUp, _startAnew) = (true, true);
            _session.GiveUpStart();
        }

        private string RunningStatus(WorldDocument world) =>
            $"Dünya çalışıyor: {world.Objects.Count} nesne, {world.Cables.Count} kablo, {_session.Engine?.Circuit.ProgrammedBoards ?? 0} programlı kart";

        private void OnStep(object sender, RoutedEventArgs e)
        {
            void Step()
            {
                if (_session.State == SimState.Running) _session.Pause();
                _session.StepOnce(0.01);
                if (_session.State == SimState.Paused) W.Status = $"Duraklatıldı · t = {_session.Time:0.00} s";   // (it went on saying the world was running)
                UpdateRunButton();
            }

            if (_session.State == SimState.Stopped) Run(Step);
            else Step();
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

            menu.Items.Add(Item(_session.State == SimState.Running ? "Duraklat" : "Çalıştır", "F5", () => Run()));
            menu.Items.Add(Item("Adım adım (10 ms ilerlet)", "", () => OnStep(this, new RoutedEventArgs())));
            menu.Items.Add(Item("Kayıtla çalıştır", "Ctrl+R", () => OnRecord(this, new RoutedEventArgs())));
            menu.Items.Add(Item("Analiz penceresinde çalıştır", "Ctrl+F5", () => OpenAnalysis()));
            // [h13] fast mode: the firmware's slices ten times as long, the circuit and the mechanics stepped less often
            var fast = new MenuItem { Header = "Hızlı çalışma", IsCheckable = true, IsChecked = _session.Fast };
            fast.Click += (_, _) => _session.Fast = fast.IsChecked;
            menu.Items.Add(fast);
            // [yan-yana] the bodies' step beside the circuit's next millisecond (Sandbox/WorldPhysics.SideBySide.cs)
            var beside = new MenuItem { Header = "Gövdeler ayrı çekirdekte", IsCheckable = true, IsChecked = _session.SideBySide };
            beside.Click += (_, _) => _session.SideBySide = beside.IsChecked;
            menu.Items.Add(beside);
            // [halat-yaninda] the cables' ropes alone beside the circuit's next slices, the bodies in a row
            var ropes = new MenuItem { Header = "Kablolar ayrı çekirdekte", IsCheckable = true, IsChecked = _session.RopesBeside };
            ropes.Click += (_, _) => _session.RopesBeside = ropes.IsChecked;
            menu.Items.Add(ropes);
            menu.Items.Add(Item("Görev…", "", OpenTask));   // [ai-gorev-kalan] Pages/WorldPage.Task.cs
            menu.Items.Add(Item("Gerçek ikiz…", "", OpenTwin));   // [ikiz-golge] Pages/WorldPage.Twin.cs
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

        /// <summary>[assembly] The badge left of the tools: MONTAJ (an assembly, orange) or DÜNYA (a world, teal).</summary>
        private void ShowMode(WorldDocument? world)
        {
            bool montaj = world?.IsAssembly == true;
            ApplyEnvironment(montaj);   // [montaj-ortami] its own tools
            // [lang] the user's parts are called what their files call them, wherever they show (connections, statuses)
            if (world != null)
                foreach (var o in world.Objects)
                    if (o.ModelSource != null) Lang.UserName(o.Name);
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
            ModeBadge.ToolTip = montaj ? Lang.T("Montaj") + " · " + Lang.Name(title) : Lang.T("Dünya") + " · " + Lang.Name(title);   // [no-explanations]
            RunButton.ToolTip = "Dünyayı simüle et / duraklat (F5)";
        }

        private void UpdateRunButton()
        {
            bool running = _session.State == SimState.Running;
            RunIcon.Data = (Geometry)FindResource(running ? "I.Pause" : "I.Play");
            RunText.Text = running ? "Duraklat" : _session.State == SimState.Paused ? "Devam" : World?.IsAssembly == true ? "Montajı çalıştır" : "Dünyayı çalıştır";
            RunButton.ToolTip = RobotWin.Studio.Shell.Lang.T(RunText.Text) + " (F5)";   // [toolbar] an icon: its word is the tooltip
            SimStatus.Text = _starting && (!_givenUp || _startAnew) ? "Kuruluyor…" : _session.State == SimState.Stopped ? string.Empty : $"t = {SiValue.Shown(_session.Time, "s")}";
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
            SimStatus.Text = $"t = {SiValue.Shown(_session.Time, "s")}" + (_session.RealtimeFactor < 0.9 * _session.Speed ? $" · gerçek zamanın {_session.RealtimeFactor:P0}'i" : string.Empty);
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
    }
}
