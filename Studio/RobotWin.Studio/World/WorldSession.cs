using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware;
using RobotTwin.CoreSim.Firmware.Esp32;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Simulation;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// Runs a world: one analog circuit built from every board, part and cable, the
    /// firmware of every programmable board (ATmega328P emulation, ESP32 HAL model),
    /// I²C devices on their buses, and the moving parts (servo horns, motor shafts)
    /// with everything fixed onto them.
    /// </summary>
    public sealed partial class WorldSession : ISolverCosts, ISimThreadWork
    {

        public const double FirmwareSlice = 50e-6;
        public const double Esp32Slice = 100e-6;

        /// <summary>
        /// [h13] Fast mode, as the headless runner's (RunnerOptions.Fast, sim.mode): the firmware runs in slices ten times as
        /// long, so the circuit and the mechanics are stepped a tenth as often while it runs; each input change still reaches
        /// the program at its own cycle, one slice later. From the next slice on.
        /// </summary>
        /// <summary>
        /// [yan-yana] The rigid bodies' step runs beside the circuit's and the firmware's next millisecond, on another core (as
        /// the headless run's RunnerOptions.SideBySide): what the mechanics give the circuit reaches it a millisecond later.
        /// </summary>
        public bool SideBySide
        {
            get => _sideBySide;
            set
            {
                if (_sideBySide == value) return;
                // [menu-kilit] with the simulation thread out, whoever asks (a menu's command came without the gate)
                using var gate = SimThread.Hold();
                _sideBySide = value;
                ApplySideBySide();
            }
        }

        private bool _sideBySide;

        /// <summary>
        /// [halat-yaninda] The cables' ropes alone step beside the circuit's next slices, the bodies in a row
        /// (Sandbox/WorldPhysics.SideBySide.cs). The bodies' own mode comes first when both are on.
        /// </summary>
        public bool RopesBeside
        {
            get => _ropesBeside;
            set
            {
                if (_ropesBeside == value) return;
                using var gate = SimThread.Hold();
                _ropesBeside = value;
                ApplySideBySide();
            }
        }

        private bool _ropesBeside = true;   // on from the start: what it costs a frame is what a frame in a row costs
        private RobotTwin.CoreSim.Sandbox.BesidePoses? _radioPoses;

        private (RobotTwin.CoreSim.Mechanics.Vec3 Position, RobotTwin.CoreSim.Mechanics.Quat Orientation) RadioPose(WorldObject o) => (_radioPoses ??= new RobotTwin.CoreSim.Sandbox.BesidePoses(() => Physics)).Of(o);

        private void ApplySideBySide()
        {
            if (Physics == null) return;
            Physics.Finish();   // what runs beside the circuit now ends first
            _radioPoses ??= new RobotTwin.CoreSim.Sandbox.BesidePoses(() => Physics);
            Physics.SideBySide = _sideBySide;
            Physics.RopesBeside = _ropesBeside;   // [halat-yaninda]
            Physics.StepDone = _sideBySide ? _radioPoses.Keep : null;
            if (!_sideBySide) _radioPoses.Clear();
        }

        public bool Fast
        {
            get => _fast;
            set
            {
                using var gate = SimThread.Hold();   // [menu-kilit]
                _fast = value;
                // [h13] the circuit's PWM by its average and the rigid bodies' fewer passes, from the next step on
                if (Simulator != null) Simulator.Options.AveragePwm = value;
                if (Physics != null) Physics.Fast = value;
            }
        }

        private bool _fast;

        // [h13] the last slice's length: an input edge recorded in it is replayed at least that much later
        private double _lastChunk;

        private readonly PartLibrary _library;
        private readonly List<FirmwareCoSimulation> _avr = new List<FirmwareCoSimulation>();
        private readonly List<IEsp32Board> _esp = new List<IEsp32Board>();   // [esp32hw] fast-mode and emulated boards
        private readonly StringBuilder _serial = new StringBuilder();
        private readonly Stopwatch _wall = new Stopwatch();
        private readonly Dictionary<string, List<string>> _heatSignals = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _failedObjects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private double _lastWall;
        private double _realtime = 1.0;

        public WorldSession(PartLibrary library)
        {
            _library = library;
        }

        public WorldDocument? World { get; private set; }
        public WorldCircuit? Circuit { get; private set; }
        public AnalogSimulator? Simulator { get; private set; }
        public SimState State { get; private set; } = SimState.Stopped;
        public double Speed { get; set; } = 1.0;
        public double Time => Simulator?.Time ?? 0.0;
        public double RealtimeFactor => _realtime;
        public ObservableCollection<SimLogEntry> Log { get; } = new ObservableCollection<SimLogEntry>();
        public string SerialText => _serial.ToString();

        /// <summary>Characters ever written to the serial log (keeps growing after the buffer is trimmed).</summary>
        public long SerialTotal { get; private set; }

        /// <summary>Raised after every rendered frame of simulation.</summary>
        public event EventHandler? Updated;

        /// <summary>Raised when an object's part fails (object id, message).</summary>
        public event Action<string, string>? Failure;

        public event EventHandler? StateChanged;

        /// <summary>[u8] Whether a failure hit the object in this run (any kind: World/WorldSession.Faults.cs).</summary>
        public bool IsFailed(string objectId) => _failedObjects.Contains(objectId) || _faultOf.ContainsKey(objectId);

        // ================================================================ start / stop

        /// <summary>Gravity, contacts, joints and actuators of the world (null when no geometry was given).</summary>
        public WorldPhysics? Physics { get; private set; }

        private int _impactLogged;

        public bool Start(WorldDocument world, Func<WorldCable, double> cableLength, out string message) => Start(world, cableLength, null, out message);

        /// <summary>[perf] Where the last start went, step by step (ms), for --bench and the event log.</summary>
        public string LastStartProfile { get; private set; } = string.Empty;

        public bool Start(WorldDocument world, Func<WorldCable, double> cableLength, Func<WorldObject, WorldBodyGeometry>? geometry, out string message)
        {
            using var gate = SimThread.Hold();
            var clock = Stopwatch.StartNew();
            var steps = new List<string>();
            void Mark(string step)
            {
                steps.Add($"{step} {clock.Elapsed.TotalMilliseconds:0}");
                clock.Restart();
            }

            Stop();
            Log.Clear();
            _impactLogged = 0;
            _serial.Clear();
            SerialTotal = 0;
            ProbeReset();   // [unified-timeline]
            ClearFaults();   // [u8]
            world = world.ForRun();   // [active] [empty] switched-off objects (and what rides on them) are not in the run
            World = world;
            try
            {
                Circuit = WorldCompiler.Compile(world, _library, cableLength);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is AnalogSimulationException)
            {
                message = "Dünya devresi kurulamadı: " + ex.Message;
                return false;
            }

            Mark("devre");
            foreach (var w in Circuit.Compiled.Warnings) AddLog(new SimLogEntry(0, "derleyici", w, AnalogEventKind.Warning));
            var settings = AppSettings.Current;
            Simulator = new AnalogSimulator(Circuit.Compiled.Circuit, new AnalogOptions
            {
                MaxStep = settings.MaxStep,
                RelTol = settings.RelTol,
                AmbientTempC = world.Environment.AmbientC,
                EnableDamage = settings.EnableDamage,
                SplitIndependentParts = true,   // [split] robots that share only the reference are solved apart, each at its own step
                AveragePwm = _fast   // [h13]
            });
            try
            {
                Simulator.Initialize(InitialState.OperatingPoint);
            }
            catch (AnalogSimulationException)
            {
                Simulator.Initialize(InitialState.Zero);
            }

            Mark("çalışma noktası");
            StartRadio();   // [radio] World/WorldSession.Radio.cs
            AttachFirmware();
            Mark("yazılım");
            if (geometry != null) PrepareSdk(world);   // [sdk] World/WorldSession.Sdk.cs: plugins, scripts
            if (geometry != null)
            {
                try
                {
                    using (RobotTwin.CoreSim.Sdk.WorldSdkRuntime.IsolationScope(CodeTrust.IsolateScripts(Workspace.Current.FilePath)))   // [e-ayri-surec]
                        Physics = WorldPhysics.Build(world, geometry, Circuit);
                        Physics.FollowCircuit(Simulator);   // [devre-defteri]
                    Physics.Fast = _fast;   // [h13]
                    ApplySideBySide();   // [yan-yana]
                    Physics.DrawsBreaksAhead = true;   // [kirik-yuzey] a broken surface is put on when it is ready: neither the run nor the window waits
                    Mark("fizik");
                    // Parts that start inside each other would be pushed apart violently: say which ones.
                    foreach (var (oa, ob, depth) in Physics.FindInterpenetrations(0.001))
                    {
                        AddLog(new SimLogEntry(0, "fizik", $"{world.Find(oa)?.Name ?? oa} ile {world.Find(ob)?.Name ?? ob} iç içe başlıyor ({depth * 1000:F1} mm); konumlarını ayırın.", AnalogEventKind.Warning));
                    }

                    // [flex] each flexible body and the substep its pieces need (a finer beam costs more steps)
                    foreach (var fo in world.Objects)
                        if (Physics.FlexPieces(fo.Id) is { } pieces)
                            AddLog(new SimLogEntry(0, fo.Name, string.Format(System.Globalization.CultureInfo.CurrentCulture,
                                Shell.Lang.T("Esnek gövde: {0} parça; fizik alt adımı {1:0.###} ms"), pieces.Count, Physics.Scene.MaxSubstep * 1000), AnalogEventKind.StateChange));

                    // [audit] Joined parts do not collide with each other, so one sunk into the other would go unnoticed.
                    foreach (var issue in Physics.JoinedOverlaps())
                        AddLog(new SimLogEntry(0, "fizik", issue.Message + "; gerçekte böyle monte edilemez, konumunu düzeltin.", AnalogEventKind.Warning));
                    // [kilit] hinges holding the same two parts off one line: the mechanism cannot move
                    foreach (var issue in Physics.LockedJoints())
                        AddLog(new SimLogEntry(0, "fizik", issue.Message, AnalogEventKind.Warning));
                }
                catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException)
                {
                    Physics = null;
                    AddLog(new SimLogEntry(0, "fizik", "Fizik sahnesi kurulamadı: " + ex.Message, AnalogEventKind.Warning));
                }

                Mark("denetim");
                AttachCablePhysics();   // [phys] World/WorldSession.Cables.cs
                if (Physics != null)
                {
                    var (exits, routes, laying, relaxing) = Physics.LastCableTimes;
                    Mark($"kablolar [çıkış {exits:0} · yol {routes:0} · serme {laying:0} · gevşetme {relaxing:0}]");
                }
            }

            // [split] each ESP32 board time-stamps its input edges at the steps of the part(s) its pins are in
            foreach (var board in _esp) Simulator.Observe(BoardNodes(board.BoardRefDes), board.OnSubstep);
            StartSense();   // [sense] World/WorldSession.Sense.cs
            StartSupply();   // [supply] World/WorldSession.Supply.cs
            AttachRos();   // [ros] a connection made before the run: its link to this physics
            StartModbus();   // [modbus] World/WorldSession.Modbus.cs
            IndexHeat();
            Mark("sensörler");
            // [basta-topla] One full pass of the collector now, as the run starts, the large objects moved together too: what
            // opening the world and building its physics left behind goes before the first step. Left to itself the
            // collector found the heap too full of holes some seconds into the run (30 MB of them among a car's 125 MB of
            // large objects, where the loading's buffers had been) and took a full pass with every thread stopped, moving
            // the heap: 85 to 97 ms, the longest stop of a drive, in five runs of six. After a pass made here the full
            // passes of a run are made in the background.
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Forced, true, true);
            Mark("bellek");
            LastStartProfile = string.Join(" · ", steps) + " ms";
            int parts = Circuit.Compiled.DevicesByPart.Count;
            AddLog(new SimLogEntry(0, "dünya", $"{world.Objects.Count} nesne, {world.Cables.Count} kablo, {parts} parça tek devrede çözülüyor", AnalogEventKind.StateChange));
            EngineWarmUp.End();   // [akicilik-olcum]
            State = SimState.Running;
            _wall.Restart();
            _lastWall = 0;
            _costAvr = _costEsp = _costRadio = _costCircuit = _costPhysics = _costSense = _simulated = 0;
            Perf.Solvers = this;   // [perf] the performance indicator shows this run's solvers
            _threaded = SimThread.Enabled;
            _framesShown = 0;
            RestartClock();
            if (_threaded) SimThread.Add(this);
            message = string.Empty;
            StateChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }

        public void Pause()
        {
            using var gate = SimThread.Hold();
            if (State != SimState.Running) return;
            State = SimState.Paused;
            _sounds.Silence();
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        public void Resume()
        {
            using var gate = SimThread.Hold();
            if (State != SimState.Paused) return;
            Firmware.FirmwareDebugger.ReleaseHalts(this);   // [debug] a program stopped at a breakpoint goes on too
            State = SimState.Running;
            _wall.Restart();
            _lastWall = 0;
            RestartClock();
            if (_threaded) SimThread.Add(this);
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        public void Stop()
        {
            using var gate = SimThread.Hold();
            SimThread.Remove(this);
            Firmware.FirmwareDebugger.Unregister(this);   // [debug]
            _sounds.Reset();
            KeepFlash();   // [nvs] the boards' flash stays with the world, as through a power cut
            foreach (var e in _esp) e.Dispose();
            _esp.Clear();
            _avr.Clear();
            _can = new RobotTwin.CoreSim.Firmware.Can.CanNetwork();   // [d8-8]
            StopRadio();   // [radio]
            StopSupply();   // [supply] the power report, while the circuit is still there
            StopSense();   // [sense]
            StopSdk();   // [sdk]
            _rosLink = null;   // [ros] the connection stays for the next run
            StopModbus();   // [modbus]
            Simulator?.ClearObservers();
            Simulator = null;
            Circuit = null;
            Physics?.EndRun();   // [e-toprak] the ruts, pits and heaps go: the ground is the editor's again
            if (World?.Terrain is { } ground) ground.Run = null;
            Physics = null;
            if (ReferenceEquals(Perf.Solvers, this)) Perf.Solvers = null;
            if (State != SimState.Stopped)
            {
                State = SimState.Stopped;
                StateChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        // ================================================================ [perf] the simulation thread (Simulation/SimThread.cs)

        private bool _threaded;                          // this run advances on the simulation thread
        private volatile bool _renderAsked;              // [per-kilit] a frame wants the poses published (World/WorldScene.cs)

        /// <summary>
        /// [per-kilit] The poses, ports and wings a frame of a running threaded world draws with, published by the simulation
        /// thread (null otherwise: the frame reads the physics, under the lock); asking again has the next piece publish anew.
        /// </summary>
        public RobotTwin.CoreSim.Sandbox.WorldPhysics.RenderState? RenderState()
        {
            if (!_threaded || State != SimState.Running || Physics == null) return null;
            _renderAsked = true;
            return Physics.LastRender;
        }

        // [suzul] What a frame draws, between the last published states by a clock of its own
        private readonly List<RobotTwin.CoreSim.Sandbox.WorldPhysics.RenderState> _drawn = new List<RobotTwin.CoreSim.Sandbox.WorldPhysics.RenderState>();
        private double _drawTime = double.NaN;     // the simulated time the last frame drew
        private double _drawWall;                  // the wall clock at that frame
        private double _publishGap = 1.0 / 60;     // simulated time between published states, smoothed
        private double _pace = double.NaN;         // simulated seconds a wall second the run keeps up with, smoothed
        private double _arrivedWall;               // the wall clock when the newest state came

        /// <summary>
        /// [suzul] The poses a frame draws while the world runs on the simulation thread (null otherwise). The thread
        /// publishes when it ends a piece, at uneven moments: drawn as they came, a frame without a new one stood still and
        /// the next jumped, and a follow camera easing onto the part made it go back and forth on the screen (a flying
        /// plane). As a game engine draws a networked world: a clock of the frame's own runs at the run's speed a little
        /// behind the newest state, never backwards, and each object is drawn between the two states either side of it.
        /// </summary>
        public RobotTwin.CoreSim.Sandbox.WorldPhysics.RenderState? DrawState()
        {
            var state = NextDrawState();
            if (_trace != null && state != null) TraceFrame(state);
            Drawn = state;
            return state;
        }

        /// <summary>[kare-kablo] The state the last frame drew (<see cref="DrawState"/>): its wires go with its poses.</summary>
        public RobotTwin.CoreSim.Sandbox.WorldPhysics.RenderState? Drawn { get; private set; }

        // [akicilik-olcum] --bench: what each frame drew, and when the effect of a control given came onto the screen
        private RobotTwin.CoreSim.Analysis.Smoothness? _trace;
        private double _controlWall = double.NaN, _controlSim = double.NaN;   // when it was given, and the simulated time of the run's first step after it
        private double _publishedWall = double.NaN;                           // when the newest state was published (the simulation thread)
        private RobotTwin.CoreSim.Sandbox.WorldPhysics.RenderState? _publishedSeen;

        internal void BeginTrace()
        {
            _controlWall = _controlSim = double.NaN;
            _longest = default;
            _stops.Clear();
            _turnEnded = double.NaN;
            _trace = new RobotTwin.CoreSim.Analysis.Smoothness();
        }

        internal RobotTwin.CoreSim.Analysis.Smoothness.Reading? EndTrace()
        {
            var read = _trace?.Read();
            if (_trace != null && Environment.GetEnvironmentVariable("ROBOTWIN_BENCH_TRACE") is { Length: > 0 } table) System.IO.File.WriteAllText(table, _trace.ToCsv());
            _trace = null;
            return read;
        }

        /// <summary>A control given now, as a key or a slider gives one: the run takes it at the next piece it advances.</summary>
        internal void TraceControl()
        {
            if (_trace == null || !double.IsNaN(System.Threading.Volatile.Read(ref _controlWall))) return;   // the last one has not shown yet
            _controlSim = double.NaN;
            System.Threading.Volatile.Write(ref _controlWall, _wall.Elapsed.TotalSeconds);
        }

        // the longest the run stood still: one slice that took that long (and what took it), or the wait for its next turn
        private readonly List<(string Name, double Seconds)> _sliceBefore = new List<(string, double)>(), _sliceAfter = new List<(string, double)>();
        private double _sliceWall, _slicePaused, _turnEnded = double.NaN;
        private (double Ms, double At, string What) _longest;

        /// <summary>The longest stop of the traced run and what it was.</summary>
        internal string LongestStop => _longest.Ms <= 0 ? "–" : string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:F1} ms · t = {1:F3} s · {2}", _longest.Ms, _longest.At, _longest.What);

        internal double LongestStopMs => _longest.Ms;

        private void SliceBegins()
        {
            _sliceBefore.Clear();
            ((ISolverCosts)this).Costs(_sliceBefore);
            _slicePaused = GC.GetTotalPauseDuration().TotalMilliseconds;
            _sliceWall = _wall.Elapsed.TotalSeconds;
            _sliceAllocated = GC.GetAllocatedBytesForCurrentThread();
        }

        private long _sliceAllocated;

        /// <summary>[cop-nedeni] What the run's own thread has asked the collector for, in all its slices (bytes): its share of what the frame-rate bench sees made a second.</summary>
        internal long RunAllocated;

        private void SliceEnds()
        {
            RunAllocated += GC.GetAllocatedBytesForCurrentThread() - _sliceAllocated;
            double ms = (_wall.Elapsed.TotalSeconds - _sliceWall) * 1000;
            if (ms <= _longest.Ms && ms < StopNoted) return;
            _sliceAfter.Clear();
            ((ISolverCosts)this).Costs(_sliceAfter);
            string what = string.Empty, who = string.Empty;
            double most = 0;
            for (int i = 0; i < _sliceAfter.Count && i < _sliceBefore.Count; i++)
            {
                double s = _sliceAfter[i].Seconds - _sliceBefore[i].Seconds;
                if (s <= most) continue;
                most = s;
                who = _sliceAfter[i].Name;
                what = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0} {1:F1} ms", _sliceAfter[i].Name, s * 1000);
            }

            double paused = GC.GetTotalPauseDuration().TotalMilliseconds - _slicePaused;
            // [durma-sayimi] every slice of the run that took a frame's worth and more, by what took most of it
            if (ms >= StopNoted && _trace != null) NoteStop(paused > 0.5 * ms ? "çöp toplama" : who, ms);
            if (ms <= _longest.Ms) return;
            _longest = (ms, Time, what + (paused > 0.5 ? string.Format(System.Globalization.CultureInfo.InvariantCulture, " · çöp toplama {0:F1} ms", paused) + CollectionOf(paused) : string.Empty));
        }

        /// <summary>[durma-sayimi] The collector's last pass, for a stop it made: which generation, in the background or not, how much it kept and moved.</summary>
        private static string CollectionOf(double paused)
        {
            if (paused < 10) return string.Empty;
            var info = GC.GetGCMemoryInfo(GCKind.Any);
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, " (kuşak {0}{1}{2}, {3:F0} MB tutuldu, yığın {4:F0} MB, kip {5})",
                info.Generation, info.Concurrent ? ", arka planda" : string.Empty, info.Compacted ? ", sıkıştırıldı" : string.Empty,
                info.PromotedBytes / 1048576.0, info.HeapSizeBytes / 1048576.0, System.Runtime.GCSettings.LatencyMode);
        }

        /// <summary>[durma-sayimi] How long (ms) a slice of the run takes to be counted as a stop: a frame and more at 60 a second.</summary>
        internal const double StopNoted = 20;

        private readonly Dictionary<string, (int Count, double Longest)> _stops = new Dictionary<string, (int, double)>();

        private void NoteStop(string who, double ms)
        {
            if (string.IsNullOrEmpty(who)) who = "–";
            _stops[who] = _stops.TryGetValue(who, out var s) ? (s.Count + 1, Math.Max(s.Longest, ms)) : (1, ms);
        }

        /// <summary>
        /// [durma-sayimi] The traced run's stops of <see cref="StopNoted"/> and more, by what took most of each: how many and the
        /// longest (the longest alone named one; a solver that stops the run twice a second for 40 ms showed as a few per cent
        /// of the time).
        /// </summary>
        internal string Stops => _stops.Count == 0 ? "–" : string.Join(" · ", _stops.OrderByDescending(s => s.Value.Count).Select(s =>
            string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0} {1} kez (en uzun {2:F1} ms)", s.Key, s.Value.Count, s.Value.Longest)));

        private void TraceFrame(RobotTwin.CoreSim.Sandbox.WorldPhysics.RenderState state)
        {
            double now = _wall.Elapsed.TotalSeconds;
            _trace!.Frame(now, state.Time, Time);
            var newest = _drawn.Count > 0 ? _drawn[_drawn.Count - 1] : null;
            if (newest != null && !ReferenceEquals(newest, _publishedSeen))
            {
                _publishedSeen = newest;
                double at = System.Threading.Volatile.Read(ref _publishedWall);
                if (at <= now) _trace.Published(now - at);
            }

            double taken = System.Threading.Volatile.Read(ref _controlSim);
            if (double.IsNaN(taken) || state.Time <= taken) return;
            _trace.Control(now - _controlWall);
            _controlSim = double.NaN;
            System.Threading.Volatile.Write(ref _controlWall, double.NaN);
        }

        private RobotTwin.CoreSim.Sandbox.WorldPhysics.RenderState? NextDrawState()
        {
            var latest = RenderState();
            if (latest == null || double.IsNaN(latest.Time))
            {
                _drawn.Clear();
                _drawTime = double.NaN;
                _pace = double.NaN;
                return latest;
            }

            double now = _wall.Elapsed.TotalSeconds;
            if (_drawn.Count == 0 || !ReferenceEquals(_drawn[_drawn.Count - 1], latest))
            {
                if (_drawn.Count > 0 && latest.Time <= _drawn[_drawn.Count - 1].Time)
                {
                    _drawn.Clear();   // a run started again: its clock with it
                    _drawTime = double.NaN;
                }
                else if (_drawn.Count > 0)
                {
                    double gained = latest.Time - _drawn[_drawn.Count - 1].Time;
                    _publishGap += (Math.Min(0.1, gained) - _publishGap) * 0.2;
                    // the pace the run keeps up with (a heavy world runs slower than real time: the clock goes with it)
                    if (now > _arrivedWall) _pace = double.IsNaN(_pace) ? Speed : _pace + (Math.Min(4 * Speed, gained / (now - _arrivedWall)) - _pace) * 0.1;
                }

                _arrivedWall = now;

                _drawn.Add(latest);
                if (_drawn.Count > 6) _drawn.RemoveAt(0);
            }

            double target = latest.Time - _publishGap;   // a gap behind the newest: a later state to draw toward
            double t = double.IsNaN(_drawTime) ? target : _drawTime + Math.Max(0, now - _drawWall) * (double.IsNaN(_pace) ? Speed : _pace) + (target - _drawTime) * 0.1;
            if (!double.IsNaN(_drawTime)) t = Math.Max(_drawTime, t);   // never backwards
            t = Math.Min(latest.Time, Math.Max(_drawn[0].Time, t));
            _drawTime = t;
            _drawWall = now;
            int i = _drawn.Count - 1;
            while (i > 0 && _drawn[i - 1].Time > t) i--;
            if (i == 0 || t >= latest.Time) return i == 0 ? _drawn[0] : latest;
            var a = _drawn[i - 1];
            var b = _drawn[i];
            double f = b.Time > a.Time ? (t - a.Time) / (b.Time - a.Time) : 1;
            var r = new RobotTwin.CoreSim.Sandbox.WorldPhysics.RenderState { Time = t };
            foreach (var kv in b.Poses)
            {
                if (!a.Poses.TryGetValue(kv.Key, out var p0))
                {
                    r.Poses[kv.Key] = kv.Value;
                    continue;
                }

                var p1 = kv.Value;
                var q0 = p0.Orientation;
                var q1 = p1.Orientation;
                if (q0.W * q1.W + q0.X * q1.X + q0.Y * q1.Y + q0.Z * q1.Z < 0) q1 = new RobotTwin.CoreSim.Mechanics.Quat(-q1.W, -q1.X, -q1.Y, -q1.Z);
                var q = new RobotTwin.CoreSim.Mechanics.Quat(q0.W + (q1.W - q0.W) * f, q0.X + (q1.X - q0.X) * f, q0.Y + (q1.Y - q0.Y) * f, q0.Z + (q1.Z - q0.Z) * f).Normalized();
                r.Poses[kv.Key] = (p0.Position + (p1.Position - p0.Position) * f, q);
            }

            // a port's angle and a wing's deflection as the newer state has them: a spinning shaft's angle wraps round
            foreach (var kv in b.PortAngles) r.PortAngles[kv.Key] = kv.Value;
            foreach (var kv in b.Wings) r.Wings[kv.Key] = kv.Value;
            // [kare-kablo] a wire between the two states like the parts it hangs on (a wire laid anew has other points: as the newer has it)
            foreach (var kv in b.Cables)
            {
                var w1 = kv.Value;
                if (!a.Cables.TryGetValue(kv.Key, out var w0) || w0.Length != w1.Length)
                {
                    r.Cables[kv.Key] = w1;
                    continue;
                }

                var w = new RobotTwin.CoreSim.Mechanics.Vec3[w1.Length];
                for (int k = 0; k < w.Length; k++) w[k] = w0[k] + (w1[k] - w0[k]) * f;
                r.Cables[kv.Key] = w;
            }

            return r;
        }
        private double _owed;                            // simulated seconds it is behind the wall clock (simulation thread)
        private double _threadWall;                      // wall clock at its last turn
        private double _frameWall, _frameSim;            // wall clock and simulated time at the last frame (UI)
        private object? _haltedOnThread;   // a program stopped at a breakpoint there (an MCU or [d8-7] a sketch built for this computer); the UI pauses and shows it
        private bool _stopOnThread;                      // a part failed ("pause on failure") or the solver gave up there
        private int _eventsSeen;                         // circuit events already looked at for failures (simulation thread)
        private readonly List<SimLogEntry> _logFromThread = new List<SimLogEntry>();   // the log lines it wrote, for the UI

        // [akicilik-olcum] The run waits for its first picture: the frame that builds a running world's view takes a while the
        // first time (half a second in a program just opened), and the world had gone that far before anybody saw it move.
        private volatile int _framesShown;
        private const int FramesToStart = 2;      // the second frame begins: the first is on the screen
        private const double LongestHold = 2;     // seconds; a world run with no view of it in sight goes on without one

        private void RestartClock()
        {
            _owed = 0;
            _threadWall = _frameWall = _wall.Elapsed.TotalSeconds;
            _frameSim = Simulator?.Time ?? 0;
            _haltedOnThread = null;
            _stopOnThread = false;
        }

        /// <summary>A log line from wherever the run is advancing: on the simulation thread it waits for the next frame.</summary>
        private void AddLog(SimLogEntry entry)
        {
            ProbeLog(entry);   // [unified-timeline] and its events
            if (SimThread.OnSimThread || System.Threading.Tasks.Task.CurrentId != null)
            {
                lock (_boardOutput) _logFromThread.Add(entry);   // [bigscene] a board on a worker thread too
            }
            else if (_deferLog) _logPending.Add(entry);
            else Log.Add(entry);
        }

        // [per-kilit] The frame reads the run with the simulation held off; a line added to the log there updated the log's
        // list on screen with it held (62 ms at a drone's landing). Lines the frame takes wait in _logPending and go into the
        // log once the simulation runs again (FlushLog, from the scene after its gate).
        private bool _deferLog;
        private readonly List<SimLogEntry> _logPending = new List<SimLogEntry>();

        // [per-kilit] A sound the frame's events start (an impact, a part burning) opened the audio device with the
        // simulation held: 64 ms at a drone's landing. They start after the gate too.
        private readonly List<Action> _afterGate = new List<Action>();

        private void AfterGate(Action act)
        {
            if (_deferLog) _afterGate.Add(act);
            else act();
        }

        /// <summary>[per-kilit] What the frame took for the log and the sounds it starts, now that the simulation is not held.</summary>
        public void FlushLog()
        {
            if (_afterGate.Count > 0)
            {
                var acts = _afterGate.ToArray();
                _afterGate.Clear();
                foreach (var act in acts) act();
            }

            if (_logPending.Count == 0) return;
            var lines = _logPending.ToArray();
            _logPending.Clear();
            foreach (var entry in lines) Log.Add(entry);
        }

        bool ISimThreadWork.AdvanceOnSimThread(double maxWall)
        {
            if (!_threaded || State != SimState.Running || Simulator == null || _haltedOnThread != null || _stopOnThread) return false;
            if (CameraHeld()) return false;   // [d15-2] a camera frame is due: the world waits for it to be drawn
            double now = _wall.Elapsed.TotalSeconds;
            if (_framesShown < FramesToStart)
            {
                _threadWall = now;
                if (now < LongestHold) return false;
            }

            // Never more than 50 ms of the wall clock behind: a run the computer cannot keep up with runs as fast as it can.
            _owed = Math.Min(_owed + (now - _threadWall) * Speed, 0.05 * Speed);
            _threadWall = now;
            if (_owed < 1e-4 * Speed) return false;
            if (_trace != null && !double.IsNaN(_turnEnded) && (now - _turnEnded) * 1000 >= StopNoted) NoteStop("sırasını bekledi", (now - _turnEnded) * 1000);   // [durma-sayimi]
            if (_trace != null && !double.IsNaN(_turnEnded) && (now - _turnEnded) * 1000 > _longest.Ms) _longest = ((now - _turnEnded) * 1000, Time, "sırasını bekledi");
            if (_trace != null && !double.IsNaN(System.Threading.Volatile.Read(ref _controlWall)) && double.IsNaN(_controlSim)) System.Threading.Volatile.Write(ref _controlSim, Time);   // [akicilik-olcum]
            _owed -= Advance(_owed, Stopwatch.StartNew(), maxWall);
            if (_trace != null) _turnEnded = _wall.Elapsed.TotalSeconds;
            if (_renderAsked)
            {
                // [per-kilit] a frame asked: the poses it draws with, taken here while the world is ours anyway
                _renderAsked = false;
                Physics?.WaitBodies();   // [yan-parca] the poses of a whole step of the bodies
                Physics?.PublishRender(Time);
                System.Threading.Volatile.Write(ref _publishedWall, _wall.Elapsed.TotalSeconds);
            }

            return _owed >= 1e-4 * Speed && State == SimState.Running && _haltedOnThread == null && !_stopOnThread;
        }

        /// <summary>A state that is not valid, in the language shown: its sentence is made of the run's own names and numbers, so no pack holds it.</summary>
        private static string Said(RobotTwin.CoreSim.Sandbox.WorldPhysics.InvalidState state) => Shell.Lang.Current == "tr" ? state.Turkish : state.English;

        void ISimThreadWork.SettleUnderGate() => ((ISimThreadWork)this).SettleUnderGate(false);

        void ISimThreadWork.SettleUnderGate(bool reading)
        {
            if (Physics is not { RopesRunning: true } physics) return;   // (the bodies, or [halat-yaninda] the ropes alone)
            // [halat-yaninda] only the ropes are under way and the gate was taken to look: the bodies stand, a rope is read
            // as it was last shown, and the plan's rest has not begun. The ropes go on beside the circuit.
            if (reading && !physics.BodiesRunning) return;
            try
            {
                physics.Finish();
            }
            catch (AnalogSimulationException ex)
            {
                _solverStopOnThread = "Simülasyon durdu: " + ex.Message;
                _stopOnThread = true;
            }
            catch (RobotTwin.CoreSim.Sandbox.WorldPhysics.InvalidStateException ex)
            {
                _solverStopOnThread = Said(ex.State);
                _stopOnThread = true;
            }
        }

        void ISimThreadWork.FailedOnSimThread(Exception error)
        {
            Pause();
            RaiseFault(Time, string.Empty, "çözücü", FaultArea.Solver, "Simülasyon durdu: " + error.Message, false);   // [u8]
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();   // recorded like any other error
        }

        /// <summary>
        /// A part failed in what the simulation thread just advanced and the run should pause at it ("pause on failure"):
        /// the events stay for the UI, which logs them and pauses.
        /// </summary>
        private bool FailureToPauseAt()
        {
            if (!AppSettings.Current.PauseOnFailure || Simulator == null) return false;
            var events = Simulator.Events;
            bool failed = false;
            for (int i = _eventsSeen; i < events.Count; i++) failed |= events[i].Kind == AnalogEventKind.Failure;
            _eventsSeen = events.Count;
            return failed;
        }

        /// <summary>A frame of a run on the simulation thread (UI): what it left — log lines, events, a stop — and the clock.</summary>
        private void ThreadedFrame()
        {
            lock (_boardOutput)
            {
                _logPending.AddRange(_logFromThread);   // [per-kilit] into the log after the frame's gate (FlushLog)
                _logFromThread.Clear();
            }

            RadioFrame();   // [radio] controller input / feedback, radio events
            NetworkNotices();   // [opcua-sec]
            DrainEvents();
            if (_haltedOnThread is { } halted)
            {
                _haltedOnThread = null;
                Pause();
                Firmware.FirmwareDebugger.OnHalted(halted);
            }
            else if (_stopOnThread)
            {
                _stopOnThread = false;
                Pause();
                if (_solverStopOnThread is { } why)
                {
                    _solverStopOnThread = null;
                    RaiseFault(Time, string.Empty, "çözücü", FaultArea.Solver, why, false);   // [u8]
                }
            }

            double now = _wall.Elapsed.TotalSeconds, sim = Time;
            if (now - _frameWall >= 0.02)
            {
                _realtime = 0.85 * _realtime + 0.15 * ((sim - _frameSim) / (now - _frameWall));
                _frameWall = now;
                _frameSim = sim;
            }

            SimThread.Kick();
        }

        /// <summary>Called once per rendered frame by the page while running.</summary>
        public void Frame()
        {
            if (State != SimState.Running || Simulator == null) return;
            if (_threaded)
            {
                if (_framesShown < FramesToStart) _framesShown++;
                _deferLog = true;
                try
                {
                    using (Shell.Perf.Measure("oturum olayları")) ThreadedFrame();   // [per-kilit] where the frame's read goes
                }
                finally
                {
                    _deferLog = false;
                }

                FrameEnd();
                return;
            }

            double now = _wall.Elapsed.TotalSeconds;
            double wallDt = Math.Min(0.05, now - _lastWall);
            _lastWall = now;
            if (wallDt <= 0) return;
            var budget = Stopwatch.StartNew();
            RadioFrame();   // [radio] controller input / feedback, radio events
            NetworkNotices();   // [opcua-sec]
            double done = Advance(wallDt * Speed, budget, Shell.UiHeadroom.SimulationBudget(0.022));   // room for the rest of the UI
            _realtime = 0.85 * _realtime + 0.15 * (done / wallDt);
            if (_logFromThread.Count > 0)
            {
                // [bigscene] what boards running side by side logged in this frame
                foreach (var entry in _logFromThread) Log.Add(entry);
                _logFromThread.Clear();
            }
            FrameEnd();
        }

        private void FrameEnd()
        {
            using (Shell.Perf.Measure("oturum panelleri")) Updated?.Invoke(this, EventArgs.Empty);
            if (State == SimState.Running && Simulator != null && World != null)
            {
                using var sound = Shell.Perf.Measure("oturum sesi");
                double hot = double.NaN;
                foreach (var o in World.Objects)
                {
                    double t = Temperature(o);
                    if (!double.IsNaN(t) && (double.IsNaN(hot) || t > hot)) hot = t;
                }

                _sounds.Update(Simulator.Circuit.Devices, Speed, hot, Sensing != null);
                _sounds.UpdateWorld(Sensing, Speed);   // [ses] the world's own sound (Sandbox/Sensing/WorldSensing.Sound.cs)
            }
        }

        private readonly Audio.SimSounds _sounds = new Audio.SimSounds("world:");

        // [perf] Wall-clock seconds each solver took since the start, for the performance indicator (Shell/SolverCosts.cs).
        private double _costAvr, _costEsp, _costRadio, _costCircuit, _costPhysics, _costSense, _simulated;

        private static long Lap(ref double seconds, long since)
        {
            long now = Stopwatch.GetTimestamp();
            seconds += (now - since) / (double)Stopwatch.Frequency;
            return now;
        }

        double ISolverCosts.SimulatedSeconds => _simulated;

        void ISolverCosts.Costs(List<(string Name, double Seconds)> into)
        {
            into.Add(("Arduino yazılımı", _costAvr));
            into.Add(("ESP32 ve Pico yazılımı", _costEsp));   // [rp2040] both run on the HAL model
            into.Add(("radyo", _costRadio));
            into.Add(("devre", _costCircuit));
            into.Add(("sensörler", _costSense));
            if (Physics?.Times is not { } t)
            {
                into.Add(("katı cisimler", _costPhysics));
                return;
            }

            // The mechanics by part (its physics is built per run, as these costs start); the little it spent between
            // its parts goes with the rigid bodies.
            into.Add(("katı cisimler", t.Bodies + Math.Max(0, _costPhysics - t.Total)));
            into.Add(("kablolar", t.Cables));
            into.Add(("sıvılar", t.Liquids));
            into.Add(("ısı", t.Thermal));
            into.Add(("motorlar ve sürücüler", t.Drives));
            into.Add(("hava ve gaz", t.Air));
            into.Add(("betikler", t.Scripts));
            into.Add(("mesafe sensörleri", t.Sensors));
        }

        string? ISolverCosts.Detail
        {
            get
            {
                if (Physics is not { } ph) return null;
                var parts = new List<string> { Lang.T("fizik adımı") + " " + SiValue.Shown(ph.Step, "s") };
                if (ph.Scene.StepMode == RobotTwin.CoreSim.Mechanics.StepMode.Adaptive && ph.Scene.LastFinestSubstep > 0)
                {
                    // [adaptif-adim] the last step's finest and coarsest substeps, and the largest error a body was left with
                    parts.Add(Lang.T("alt adım") + " " + SiValue.Shown(ph.Scene.LastFinestSubstep, "s") + "–" + SiValue.Shown(ph.Scene.LastCoarsestSubstep, "s"));
                    parts.Add(Lang.T("hata") + " " + SiValue.Shown(ph.Scene.LastStepError, "m/s"));
                }

                foreach (var l in ph.Liquids)
                    parts.Add(Lang.T(l.Object.Name) + ": " + l.Body.Count + " " + Lang.T("parçacık") + ", " + l.Body.LastSubsteps + " " + Lang.T("alt adım") + (l.Body.Asleep ? " (" + Lang.T("uykuda") + ")" : string.Empty));
                return string.Join(" · ", parts);
            }
        }

        public void StepOnce(double seconds)
        {
            using var gate = SimThread.Hold();
            if (Simulator == null) return;
            Advance(seconds);
            foreach (var entry in _logFromThread) Log.Add(entry);
            _logFromThread.Clear();
            RadioFrame();   // [radio]
            NetworkNotices();   // [opcua-sec]
            Updated?.Invoke(this, EventArgs.Empty);
        }

        private double Advance(double seconds, Stopwatch? budget = null, double maxWall = double.PositiveInfinity)
        {
            if (Simulator == null) return 0;
            double chunk = Math.Min(seconds, Math.Max(1e-5, Speed * 1e-3));
            bool fast = Fast;
            if (_avr.Count > 0) chunk = Math.Min(chunk, fast ? SimRunner.FastFirmwareSlice : FirmwareSlice);
            if (_esp.Count > 0) chunk = Math.Min(chunk, fast ? SimRunner.FastEsp32Slice : Esp32Slice);
            if (_avr.Count > 0)
            {
                // [h13] an edge from the last slice is replayed no earlier than the core's present, the mode changed or not
                double latency = Math.Max(Math.Max(chunk, _lastChunk), FirmwareCoSimulation.InputLatency);
                for (int i = 0; i < _avr.Count; i++) _avr[i].Latency = latency;
            }

            _lastChunk = chunk;
            double covered = 0;
            // [perf] On the simulation thread the UI does what only it may (the log, the debugger, pausing) at its next frame.
            bool onThread = SimThread.OnSimThread;
            try
            {
                while (covered < seconds - 1e-15)
                {
                    double dt = Math.Min(chunk, seconds - covered);
                    // [debug] One clock: a program that stops at a breakpoint inside the slice stops the world at that
                    // instant (the circuit, the mechanics and the other boards go exactly as far as it did).
                    object? halted = null;
                    bool traced = _trace != null;
                    if (traced) SliceBegins();   // [akicilik-olcum]
                    long t0 = Stopwatch.GetTimestamp();
                    if (BoardsInParallel())
                    {
                        // [bigscene] Each Uno runs its own chip on its own pins and only reads the circuit, so within one slice
                        // they are independent: spread over the cores (no breakpoints here, so none stops inside the slice).
                        double slice = dt, at = Simulator.Time;
                        RobotTwin.CoreSim.Mechanics.WorkTeam.Each(_avr.Count, i => _avr[i].Advance(slice, at));
                    }
                    else
                    {
                        for (int i = 0; i < _avr.Count; i++)
                        {
                            double ran = _avr[i].Advance(dt, Simulator.Time);
                            if (_avr[i].Halted && (halted == null || ran < dt))
                            {
                                halted ??= _avr[i];
                                dt = Math.Min(dt, ran);
                            }
                        }
                    }

                    long t1 = Lap(ref _costAvr, t0);
                    if (dt > 0)
                    {
                        for (int i = 0; i < _esp.Count; i++) _esp[i].Advance(dt, Simulator.Time);
                        t1 = Lap(ref _costEsp, t1);
                        // [d8-7] a sketch stopping at a breakpoint inside the slice stops the world at that very instant
                        for (int i = 0; i < _esp.Count; i++)
                        {
                            if (!_esp[i].BreakHalted) continue;
                            halted ??= _esp[i];
                            dt = Math.Max(0, Math.Min(dt, _esp[i].BreakTime - Simulator.Time));
                        }
                    }

                    if (dt > 0)
                    {
                        AdvanceRadio(Simulator.Time, dt);   // [radio] IR receiver outputs, radio housekeeping
                        t1 = Lap(ref _costRadio, t1);
                        Simulator.Step(dt);
                        SampleSupply();   // [supply] brown-outs as they happen
                        t1 = Lap(ref _costCircuit, t1);
                        Physics?.Advance(dt, Simulator);   // its parts' costs: Physics.Times
                        StepRos();   // [ros] clock, joint states out; joint commands in
                        t1 = Lap(ref _costPhysics, t1);
                        AdvanceSense(dt);   // [sense] line sensors, LiDAR, GPS, IMU, compass, encoders
                        Lap(ref _costSense, t1);
                        if (Sliced != null)
                        {
                            Physics?.WaitBodies();   // [yan-yana] what samples here reads the bodies
                            Sliced(dt);   // [unified-timeline] a live recording samples here, on this thread
                        }
                        covered += dt;
                        _simulated += dt;
                    }

                    if (traced) SliceEnds();
                    if (onThread)
                    {
                        if (halted != null)
                        {
                            _haltedOnThread = halted;
                            break;
                        }

                        if (FailureToPauseAt())
                        {
                            _stopOnThread = true;
                            break;
                        }

                        if (SimThread.UiWaiting) break;
                        if (HoldForCamera()) break;   // [d15-2]
                    }
                    else
                    {
                        DrainEvents();
                        if (CameraDue()) break;   // [d15-2] the frame is drawn after this one, at its own simulated time
                        if (halted != null)
                        {
                            Pause();
                            Firmware.FirmwareDebugger.OnHalted(halted);
                            break;
                        }
                    }

                    if (budget != null && budget.Elapsed.TotalSeconds > maxWall) break;
                }

                // [yan-yana] what was left beside the last slices: whoever looks next sees a whole step. [yan-parca] On the
                // simulation thread it is left running: a piece is a slice or two, and ended at every piece the bodies ran
                // beside the circuit for half the slices at most. Whoever takes the gate next ends it (SettleUnderGate), and
                // so does this thread's next piece.
                if (!onThread) Physics?.Finish();
            }
            catch (AnalogSimulationException ex)
            {
                // [u8] the solver stopping is a fault of the run like the others (the log, the mark, Problems)
                if (onThread)
                {
                    _solverStopOnThread = "Simülasyon durdu: " + ex.Message;
                    _stopOnThread = true;
                }
                else
                {
                    Pause();
                    RaiseFault(Time, string.Empty, "çözücü", FaultArea.Solver, "Simülasyon durdu: " + ex.Message, false);
                }
            }
            catch (RobotTwin.CoreSim.Sandbox.WorldPhysics.InvalidStateException ex)
            {
                // [dr-gecersiz-durum] a body's state went NaN or infinite: the bodies are back at the last good step, the run stops
                if (onThread)
                {
                    _solverStopOnThread = Said(ex.State);
                    _stopOnThread = true;
                }
                else
                {
                    Pause();
                    RaiseFault(Time, string.Empty, "fizik", FaultArea.Solver, Said(ex.State), false);
                }
            }

            return covered;
        }

        private void DrainEvents()
        {
            DrainCellMessages();   // [arm] World/WorldSession.Cell.cs
            DrainSdkEvents();   // [sdk]
            if (Physics != null)
            {
                foreach (var pe in Physics.DrainEvents())
                {
                    var o = World?.Find(pe.Source);
                    // Knocks are information; only something that actually breaks or comes off is a failure.
                    // [trigger] a zone's comings and goings are information: logged, not heard, never a failure
                    // [shared] a change of state (a liquid boiling) too: it used to come as a knock, heard and listed with the impacts
                    bool trigger = pe.Kind is RobotTwin.CoreSim.Mechanics.PhysicsEventKind.TriggerEnter or RobotTwin.CoreSim.Mechanics.PhysicsEventKind.TriggerExit
                        or RobotTwin.CoreSim.Mechanics.PhysicsEventKind.Information;
                    bool broke = !trigger && pe.Kind != RobotTwin.CoreSim.Mechanics.PhysicsEventKind.Impact;
                    var hit = pe;
                    if (broke) AfterGate(() => _sounds.OnEvent(AnalogEventKind.Failure, hit.Source, hit.Message));
                    else if (!trigger && Sensing == null) AfterGate(() => _sounds.Impact(hit.Value, hit.Source));   // [objs] heard where it hit; [ses] a world rings instead
                    if (!broke && !trigger && _impactLogged++ > 20) continue;
                    if (broke)
                    {
                        // [u8] a joint or a part that broke, a cable that snapped: a fault of its object, as headless
                        bool cable = pe.Source.StartsWith("cable:", StringComparison.Ordinal);
                        string id = o?.Id ?? (cable ? pe.Source : string.Empty);
                        string who = o?.Name ?? (cable ? "Kablo " + (World?.Cables.FirstOrDefault(c => "cable:" + c.Id == pe.Source)?.Name ?? pe.Source.Substring(6)) : pe.Source);
                        RaiseFault(Time, id, who, FaultAreas.OfPhysics(pe.Source), pe.Message, false);
                    }
                    else AddLog(new SimLogEntry(Time, o?.Name ?? pe.Source, pe.Message, pe.Code == RobotTwin.CoreSim.EventCodes.ModelLimit ? AnalogEventKind.Warning : AnalogEventKind.StateChange));   // [gecerlilik] past a model's checked range: a warning, as headless
                }
            }

            var circuitEvents = Simulator!.DrainEvents();
            _eventsSeen = 0;
            foreach (var e in circuitEvents)
            {
                string obj = ObjectOfDevice(e.DeviceId);
                string name = World?.Find(obj)?.Name ?? obj;
                string device = e.DeviceId.StartsWith("cable:", StringComparison.Ordinal)
                    ? "Kablo " + (World?.Cables.FirstOrDefault(c => "cable:" + c.Id == e.DeviceId)?.Name ?? e.DeviceId.Substring(6))
                    : name + " · " + e.DeviceId.Substring(Math.Min(e.DeviceId.Length, obj.Length + 1));
                if (e.Kind == AnalogEventKind.Failure)
                {
                    var burnt = e;
                    var part = Simulator.Circuit.Devices.FirstOrDefault(d => d.Id == e.DeviceId);
                    AfterGate(() => _sounds.OnEvent(burnt.Kind, burnt.DeviceId, burnt.Message, part));
                    RaiseFault(e.Time, obj, device, FaultAreas.OfDevice(e.DeviceId), e.Message, true);   // [u8] burnt: drawn charred
                }
                else AddLog(new SimLogEntry(e.Time, device, e.Message, e.Kind));
            }
        }

        private static string ObjectOfDevice(string deviceId)
        {
            if (deviceId.StartsWith("cable:", StringComparison.Ordinal)) return deviceId;
            int slash = deviceId.IndexOf('/');
            return slash > 0 ? deviceId.Substring(0, slash) : deviceId;
        }

        // ================================================================ firmware

        private void AttachFirmware()
        {
            _boardStates.Clear();   // [u9]
            var circuit = Circuit!;
            foreach (var prog in circuit.Programmables)
            {
                var o = World!.Find(prog.ObjectId);
                string where = (o?.Name ?? prog.ObjectId) + " " + prog.InnerRefDes;
                string? target = Firmware.ArduinoCompiler.FqbnFor(prog.Definition.Id);
                if (Firmware.ArduinoCompiler.IsHalModel(target))
                {
                    AttachEsp32(prog, where, Firmware.ArduinoCompiler.IsRp2040(target) || Firmware.ArduinoCompiler.IsStm32(target));   // [rp2040] [stm32] the same model
                    continue;
                }

                string? hex = prog.Firmware?.Hex;
                string source = prog.Firmware?.FileName ?? string.Empty;
                if (hex == null && prog.Firmware != null && !string.IsNullOrWhiteSpace(prog.Firmware.Source) && target != null)
                {
                    // [avr-basliksiz] its code came without its build: built as the headless run builds it
                    hex = Automation.StudioApiHost.BuildAvr(prog.Firmware.Bundle(), target);
                    if (hex == null)
                    {
                        SetBoardState(prog.ObjectId, "derlenmedi", "idle");
                        AddLog(new SimLogEntry(0, where, "Arduino çizimi derlenemedi: " + (RobotTwin.CoreSim.Firmware.AvrSketchCache.LastError ?? "?") + " (kart boşta).", AnalogEventKind.Warning));
                        continue;
                    }
                }
                else if (hex == null && prog.Parameters.TryGetValue("firmware", out var fw) && !string.IsNullOrEmpty(fw))
                {
                    var path = SimulationSession.ResolveFirmwarePath(fw);
                    if (path != null && System.IO.File.Exists(path) && path.EndsWith(".hex", StringComparison.OrdinalIgnoreCase))
                    {
                        hex = System.IO.File.ReadAllText(path);
                        source = System.IO.Path.GetFileName(path);
                    }
                }

                if (hex == null)
                {
                    SetBoardState(prog.ObjectId, "kod yok", "idle");   // [u9]
                    AddLog(new SimLogEntry(0, where, "Yüklü yazılım yok (kart boşta). Kartı düzenleyip Kod sayfasından yükleyin.", AnalogEventKind.Warning));
                    continue;
                }

                try
                {
                    var mcu = new Atmega328P();
                    mcu.LoadHex(hex);
                    string refDes = prog.RefDes;
                    var cosim = new FirmwareCoSimulation(mcu, circuit.Compiled, refDes, () => Simulator == null ? 0 : circuit.Compiled.PinVoltage(Simulator, refDes, "5V"))
                    {
                        // [isi-etken] its clock's source at its board's temperature, as the headless runner's
                        ClockSource = FirmwareCoSimulation.ClockSourceOf(prog.Definition.Id),
                        BoardTemperature = () => Physics?.TemperatureOf(prog.ObjectId) ?? World?.Environment.AmbientC ?? 25
                    };
                    cosim.SerialOutput += text =>
                    {
                        if (SerialRouted(cosim)) AppendSerial(where, text);   // [radio] only while the USB cable is plugged
                    };
                    _avr.Add(cosim);
                    Firmware.FirmwareDebugger.Register(this, DebugKeyOf(prog), where, cosim, hex, () => Time, Resume);   // [debug]
                    TrackBoard(cosim, prog);   // [radio]
                    SetBoardState(prog.ObjectId, "çalışıyor", "run");   // [u9]
                    AddLog(new SimLogEntry(0, where, $"Yazılım çalışıyor: {source} (ATmega328P @ 16 MHz)", AnalogEventKind.StateChange));
                    AttachI2c(cosim.I2c, prog);
                    AttachSpi(cosim.Spi, prog, n => n < Atmega328P.PinCount ? RobotTwin.CoreSim.Firmware.AvrRegisters.PinName(n) : null);   // [spi]
                    AttachLedStrips(cosim, prog);   // [neopixel-avr]
                }
                catch (Exception ex) when (ex is System.IO.IOException || ex is System.IO.InvalidDataException || ex is FormatException)
                {
                    SetBoardState(prog.ObjectId, "yazılım yüklenemedi", "fault");   // [u9]
                    AddLog(new SimLogEntry(0, where, "Yazılım yüklenemedi: " + ex.Message, AnalogEventKind.Warning));
                }
            }
        }

        /// <summary>[debug] The code page's key for a board of this world (its breakpoints are kept under it).</summary>
        private string DebugKeyOf(WorldProgrammable prog)
        {
            var world = World!;
            var o = world.Find(prog.ObjectId);
            if (o == null) return "w:" + prog.ObjectId;
            if (world.IsAssembly && o.ProjectRef is { } pr) return "p:" + pr.Substring(pr.IndexOf('/') + 1);   // [assembly] a Montaj runs its project's boards
            if (o.Kind == WorldObjectKind.Board && world.FindDesign(o.DesignId) is { } design)
            {
                if (world.IsAssembly && design.Package.Schematic.ProjectId is { Length: > 0 } pid && world.SourceOf(pid) != null) return "p:" + prog.InnerRefDes;
                var first = world.Objects.FirstOrDefault(x => x.DesignId == o.DesignId) ?? o;
                return "d:" + first.Id + ":" + prog.InnerRefDes;
            }

            return "w:" + o.Id;
        }

        /// <summary>
        /// [k17] The fast-mode sketches of a world not built yet (ESP32, Pico, STM32), as (where, source, rp2040): built before
        /// the start, off the window's thread, so pressing Run no longer freezes the app while a compiler works. The source and
        /// key are made as <see cref="AttachEsp32"/> makes them; a board in the hardware mode builds its own way and is left out.
        /// </summary>
        /// <summary>
        /// [avr-basliksiz] The world's Uno and Nano sketches that came as source only and are not in the build cache: built
        /// before the start, off the window's thread, as the HAL-model sketches are.
        /// </summary>
        public List<(string Where, string Source, string Fqbn)> UnbuiltAvrSketches(WorldDocument world, Func<WorldCable, double> cableLength)
        {
            var list = new List<(string, string, string)>();
            WorldCircuit circuit;
            try
            {
                circuit = WorldCompiler.Compile(world.ForRun(), _library, cableLength);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException)
            {
                return list;   // the start says why
            }

            foreach (var prog in circuit.Programmables)
            {
                string? target = Firmware.ArduinoCompiler.FqbnFor(prog.Definition.Id);
                if (target == null || Firmware.ArduinoCompiler.IsHalModel(target) || prog.Firmware == null || prog.Firmware.Hex != null || string.IsNullOrWhiteSpace(prog.Firmware.Source)) continue;
                var o = world.Find(prog.ObjectId);
                list.Add(((o?.Name ?? prog.ObjectId) + " " + prog.InnerRefDes, prog.Firmware.Bundle(), target));
            }

            return list;
        }

        public List<(string Where, string Source, bool Rp2040)> UnbuiltSketches(WorldDocument world, Func<WorldCable, double> cableLength)
        {
            var list = new List<(string, string, bool)>();
            WorldCircuit circuit;
            try
            {
                circuit = WorldCompiler.Compile(world.ForRun(), _library, cableLength);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException)
            {
                return list;   // the start says why
            }

            foreach (var prog in circuit.Programmables)
            {
                string? target = Firmware.ArduinoCompiler.FqbnFor(prog.Definition.Id);
                if (!Firmware.ArduinoCompiler.IsHalModel(target)) continue;
                bool rp2040 = Firmware.ArduinoCompiler.IsRp2040(target) || Firmware.ArduinoCompiler.IsStm32(target);
                string? source = prog.Firmware?.Bundle();
                if (string.IsNullOrWhiteSpace(source) && prog.Parameters.TryGetValue("firmware", out var fw))
                {
                    var path = SimulationSession.ResolveFirmwarePath(fw);
                    if (path != null && System.IO.File.Exists(path)) source = System.IO.File.ReadAllText(path);
                }

                if (string.IsNullOrWhiteSpace(source) || (!rp2040 && RobotTwin.CoreSim.Design.Esp32Parts.IsHardwareMode(prog.Parameters))) continue;
                var stmBoard = RobotTwin.CoreSim.Design.Stm32Parts.Board(prog.Definition.Id);
                if (rp2040 && RobotTwin.CoreSim.Design.Rp2040Parts.IsPicoW(prog.Definition.Id)) source = Firmware.ArduinoCompiler.PicoWSource(source!);
                if (stmBoard != null) source = Firmware.ArduinoCompiler.Stm32Source(source!, stmBoard);
                string key = rp2040 ? Firmware.ArduinoCompiler.PicoKey(source!) : source!;
                if (Firmware.ArduinoCompiler.CachedEsp32Dll(key) != null || Firmware.ArduinoCompiler.FailedEsp32FastBuild(key) != null) continue;
                var o = world.Find(prog.ObjectId);
                list.Add(((o?.Name ?? prog.ObjectId) + " " + prog.InnerRefDes, source!, rp2040));
            }

            return list;
        }

        private readonly Dictionary<string, (string Text, string Kind)> _boardStates = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// [u9] How a board object's code fared at the start, while the world runs: çalışıyor (run), kod yok (idle), derleme
        /// hatası / yazılım yüklenemedi / başlatılamadı (fault). A board of several chips shows its worst. A board without code
        /// no longer looks as if it ran: only the event log said so.
        /// </summary>
        public (string Text, string Kind)? BoardState(string objectId) =>
            State != SimState.Stopped && _boardStates.TryGetValue(objectId, out var s) ? s : ((string, string)?)null;

        private void SetBoardState(string objectId, string text, string kind)
        {
            static int Rank(string k) => k == "fault" ? 3 : k == "idle" ? 2 : 1;
            if (_boardStates.TryGetValue(objectId, out var old) && Rank(old.Kind) >= Rank(kind)) return;
            _boardStates[objectId] = (text, kind);
        }

        private void AttachEsp32(WorldProgrammable prog, string where, bool rp2040 = false)
        {
            // [d8-3] a program built with ESP-IDF (its .elf or its project folder): the real chip's build on the emulator
            if (!rp2040 && RobotTwin.CoreSim.Design.Stm32Parts.Board(prog.Definition.Id) == null && prog.Parameters.TryGetValue("firmware", out var given)
                && !given.StartsWith("project", StringComparison.OrdinalIgnoreCase) && RobotTwin.CoreSim.Firmware.Esp32.EspIdfProject.Find(SimulationSession.ResolveFirmwarePath(given)) is { } idf)
            {
                try
                {
                    AttachEsp32Bytes(prog, where, System.IO.File.ReadAllBytes(idf.Elf), idf.Image != null ? System.IO.File.ReadAllBytes(idf.Image) : null);
                }
                catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException)
                {
                    AddLog(new SimLogEntry(0, where, "ESP32 emülatörü başlatılamadı: " + ex.Message, AnalogEventKind.Warning));
                }

                return;
            }

            string? source = prog.Firmware?.Bundle();   // [code] every file of the sketch
            if (string.IsNullOrWhiteSpace(source) && prog.Parameters.TryGetValue("firmware", out var fw))
            {
                var path = SimulationSession.ResolveFirmwarePath(fw);
                if (path != null && System.IO.File.Exists(path)) source = System.IO.File.ReadAllText(path);
            }

            var stmBoard = RobotTwin.CoreSim.Design.Stm32Parts.Board(prog.Definition.Id);   // [stm32] built through the Pico's path, its board's marker first
            bool stm32 = stmBoard != null;
            if (string.IsNullOrWhiteSpace(source))
            {
                SetBoardState(prog.ObjectId, "kod yok", "idle");   // [u9]
                AddLog(new SimLogEntry(0, where, stm32 ? "STM32'de kod yok." : rp2040 ? "Pico'da kod yok." : "ESP32'de kod yok.", AnalogEventKind.Warning));
                return;
            }

            // [esp32hw] The hardware-compatible mode runs the real-chip build on our Xtensa emulator when there is one.
            if (!rp2040 && RobotTwin.CoreSim.Design.Esp32Parts.IsHardwareMode(prog.Parameters) && AttachEmulatedEsp32(prog, where, source!)) return;
            bool picoW = rp2040 && RobotTwin.CoreSim.Design.Rp2040Parts.IsPicoW(prog.Definition.Id);   // [pico-w]
            if (picoW) source = Firmware.ArduinoCompiler.PicoWSource(source!);
            if (stm32) source = Firmware.ArduinoCompiler.Stm32Source(source!, stmBoard);

            string key = rp2040 ? Firmware.ArduinoCompiler.PicoKey(source!) : source!;
            string? dll = Firmware.ArduinoCompiler.CachedEsp32Dll(key);
            if (dll == null)
            {
                string? why = Firmware.ArduinoCompiler.FailedEsp32FastBuild(key);
                if (why == null)
                {
                    var build = Firmware.ArduinoCompiler.CompileEsp32(source!, rp2040);
                    if (build.Success && build.Hex != null) dll = build.Hex.Substring("esp32:".Length);
                    else why = build.Diagnostics.FirstOrDefault(d => d.IsError)?.Message ?? build.Diagnostics.FirstOrDefault()?.Message ?? "?";
                }

                if (dll == null)
                {
                    // [esp32hw] a library the fast mode lacks: the real-chip build on the emulator instead
                    if (!rp2040 && FastFailedRunHardware(prog, where, source!, why!)) return;
                    SetBoardState(prog.ObjectId, "derleme hatası", "fault");   // [u9]
                    AddLog(new SimLogEntry(0, where, (stm32 ? "STM32 çizimi derlenemedi: " : rp2040 ? "Pico çizimi derlenemedi: " : "ESP32 çizimi derlenemedi: ") + why, AnalogEventKind.Warning));
                    return;
                }
            }

            try
            {
                var cosim = new Esp32CoSimulation(dll, Circuit!.Compiled, prog.RefDes, null, stm32
                    ? new Esp32Options
                    {
                        Stm32 = true, Stm32Board = stmBoard, BootMessages = false, BootDelay = stmBoard!.BootDelay, AppStartTime = 0,
                        CostScale = stmBoard.CostScale, WifiExtraCurrent = 0, BtExtraCurrent = 0, HasRadio = false   // [stm32]
                    }
                    : rp2040
                    ? new Esp32Options
                    {
                        Rp2040 = true, BootMessages = false, BootDelay = RobotTwin.CoreSim.Design.Rp2040Parts.BootDelay,
                        WifiExtraCurrent = picoW ? RobotTwin.CoreSim.Design.Rp2040Parts.WifiCurrent : 0, BtExtraCurrent = 0, HasRadio = picoW   // [pico-w]
                    }
                    : null);
                RestoreFlash(cosim, prog, where);   // [nvs] what its flash held when the world last stopped
                cosim.SerialOutput += text =>
                {
                    if (SerialRouted(cosim)) AppendSerial(where, text);   // [radio] only while the USB cable is plugged
                };
                _esp.Add(cosim);
                Firmware.FirmwareDebugger.RegisterFast(this, DebugKeyOf(prog), where, cosim, source!, () => Time, Resume);   // [d8-7]
                TrackBoard(cosim, prog);   // [radio] radio medium bridge
                AttachCamera(cosim, prog);   // [sense] esp_camera bridge
                SetBoardState(prog.ObjectId, "çalışıyor", "run");   // [u9]
                AddLog(new SimLogEntry(0, where, stm32 ? "Yazılım çalışıyor (" + stmBoard!.Mcu.ToUpperInvariant() + ", Arduino modeli)" : rp2040 ? "Yazılım çalışıyor (RP2040, Arduino modeli)" : "Yazılım çalışıyor (ESP32 HAL modeli)", AnalogEventKind.StateChange));
                TellNotes(cosim, where);
                AttachI2c(cosim.I2c, prog);
                AttachSpi(cosim, prog);
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is BadImageFormatException || ex is InvalidOperationException || ex is System.IO.IOException)
            {
                SetBoardState(prog.ObjectId, "başlatılamadı", "fault");   // [u9]
                AddLog(new SimLogEntry(0, where, (stm32 ? "STM32 başlatılamadı: " : rp2040 ? "Pico başlatılamadı: " : "ESP32 başlatılamadı: ") + ex.Message, AnalogEventKind.Warning));
            }
        }

        /// <summary>
        /// [esp32hw] Starts a hardware-compatible ESP32 of the world on the Xtensa emulator with the sketch's real-chip build;
        /// false (after saying why) when there is none yet, and the board runs as the fast mode. The radio and the camera
        /// stay with the fast mode for now.
        /// </summary>
        /// <summary>[esp32hw] As the circuit session's: a sketch the fast mode cannot build runs its real-chip build instead.</summary>
        private bool FastFailedRunHardware(WorldProgrammable prog, string where, string source, string why)
        {
            if (RobotTwin.CoreSim.Design.Esp32Parts.EmulatorGap(source) != null || !Firmware.ArduinoCompiler.Esp32ToolchainInstalled) return false;
            if (Firmware.ArduinoCompiler.CachedEsp32Hardware(source) != null)
            {
                AddLog(new SimLogEntry(0, where, string.Format(System.Globalization.CultureInfo.InvariantCulture, RobotTwin.CoreSim.Design.Esp32Parts.FastModeFallback, why), AnalogEventKind.Warning));
                return AttachEmulatedEsp32(prog, where, source);
            }

            if (Firmware.ArduinoCompiler.FailedEsp32HardwareBuild(source) != null) return false;
            AddLog(new SimLogEntry(0, where, string.Format(System.Globalization.CultureInfo.InvariantCulture, RobotTwin.CoreSim.Design.Esp32Parts.FastModeFallbackBuilding, why), AnalogEventKind.Warning));
            Firmware.ArduinoCompiler.WhenEsp32HardwareBuilt(source, r => AddLog(SimulationSession.BuildEnded(where, r, 0)));
            return true;
        }

        private bool AttachEmulatedEsp32(WorldProgrammable prog, string where, string source)
        {
            if (RobotTwin.CoreSim.Design.Esp32Parts.EmulatorGap(source) is { } gap)
            {
                AddLog(new SimLogEntry(0, where, string.Format(System.Globalization.CultureInfo.InvariantCulture, RobotTwin.CoreSim.Design.Esp32Parts.HardwareModeGapNotice, gap), AnalogEventKind.Warning));
                return false;
            }

            var cached = Firmware.ArduinoCompiler.CachedEsp32Hardware(source);
            if (cached == null)
            {
                if (Firmware.ArduinoCompiler.FailedEsp32HardwareBuild(source) is { } failed)
                {
                    AddLog(new SimLogEntry(0, where, string.Format(System.Globalization.CultureInfo.InvariantCulture, RobotTwin.CoreSim.Design.Esp32Parts.HardwareModeBuildFailed, Firmware.ArduinoCompiler.FirstError(failed)), AnalogEventKind.Warning));
                }
                else if (Firmware.ArduinoCompiler.Esp32ToolchainInstalled)
                {
                    AddLog(new SimLogEntry(0, where, RobotTwin.CoreSim.Design.Esp32Parts.HardwareModeBuilding, AnalogEventKind.Warning));
                    Firmware.ArduinoCompiler.WhenEsp32HardwareBuilt(source, r => AddLog(Simulation.SimulationSession.BuildEnded(where, r, Simulator?.Time ?? 0)));
                }
                else
                {
                    AddLog(new SimLogEntry(0, where, RobotTwin.CoreSim.Design.Esp32Parts.HardwareModeNoToolchain, AnalogEventKind.Warning));
                }

                return false;
            }

            try
            {
                return AttachEsp32Bytes(prog, where, System.IO.File.ReadAllBytes(cached.Value.Elf), cached.Value.Merged != null ? System.IO.File.ReadAllBytes(cached.Value.Merged) : null);
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException)
            {
                SetBoardState(prog.ObjectId, "başlatılamadı", "fault");   // [u9]
                AddLog(new SimLogEntry(0, where, "ESP32 emülatörü başlatılamadı: " + ex.Message, AnalogEventKind.Warning));
                return false;
            }
        }

        /// <summary>[esp32hw] [d8-3] An ESP32 on the Xtensa emulator from a program's ELF and its merged flash image.</summary>
        private bool AttachEsp32Bytes(WorldProgrammable prog, string where, byte[] elf, byte[]? image)
        {
            try
            {
                var board = new Esp32EmulatedBoard(elf, image, Circuit!.Compiled, prog.RefDes);
                RestoreFlash(board, prog, where);   // [nvs]
                board.SerialOutput += text =>
                {
                    if (SerialRouted(board)) AppendSerial(where, text);   // [radio] only while the USB cable is plugged
                };
                TellNotes(board, where);
                _esp.Add(board);
                Firmware.FirmwareDebugger.RegisterChip(this, DebugKeyOf(prog), where, board, () => Time, Resume);   // [d8-9]
                TrackBoard(board, prog);
                SetBoardState(prog.ObjectId, "çalışıyor", "run");   // [u9]
                AddLog(new SimLogEntry(0, where, "Yazılım çalışıyor (gerçek yonga yazılımı, RobotWin Xtensa emülatörü)", AnalogEventKind.StateChange));
                AddLog(new SimLogEntry(0, where, RobotTwin.CoreSim.Design.Esp32Parts.HardwareModeRunning, AnalogEventKind.StateChange));
                AttachI2c(board.I2c, prog);
                AttachSpi(board, prog);
                return true;
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is ArgumentException)
            {
                SetBoardState(prog.ObjectId, "başlatılamadı", "fault");   // [u9]
                AddLog(new SimLogEntry(0, where, "ESP32 emülatörü başlatılamadı: " + ex.Message, AnalogEventKind.Warning));
                return false;
            }
        }

        private string _serialSource = string.Empty;

        /// <summary>[bigscene] From how many Unos their slices run in parallel (below it, the hand-over costs more than it saves).</summary>
        public const int ParallelBoardsFrom = 4;


        /// <summary>The serial monitor and the log, written by boards running side by side.</summary>
        private readonly object _boardOutput = new object();

        /// <summary>
        /// [bigscene] Whether this slice's Unos may run side by side: enough of them, none stopped, and no breakpoint set in
        /// any (a program that stops at one must stop the world at that instant, which only the one-by-one loop can do).
        /// </summary>
        private bool BoardsInParallel()
        {
            if (_avr.Count < ParallelBoardsFrom || Environment.ProcessorCount < 2) return false;
            foreach (var b in _avr) if (b.Halted) return false;
            foreach (var p in Firmware.FirmwareDebugger.Running)
                if (Firmware.FirmwareDebugger.CountOf(p.Key) > 0) return false;
            return true;
        }

        private void AppendSerial(string source, string text)
        {
            lock (_boardOutput) AppendSerialCore(source, text);
        }

        private void AppendSerialCore(string source, string text)
        {
            ProbeSerial(source, text);   // [unified-timeline] a live recording's serial lines
            if (source != _serialSource)
            {
                int before = _serial.Length;
                if (_serial.Length > 0 && _serial[_serial.Length - 1] != '\n') _serial.Append('\n');
                _serial.Append('[').Append(source).Append("] ");
                SerialTotal += _serial.Length - before;
                _serialSource = source;
            }

            _serial.Append(text);
            SerialTotal += text.Length;
            if (_serial.Length > 200_000) _serial.Remove(0, _serial.Length - 200_000);
        }

        public void SendSerial(string text)
        {
            Note(RobotTwin.CoreSim.Automation.InputEvent.Serial, string.Empty, 0, text);   // [replay]
            foreach (var a in _avr) if (SerialRouted(a)) a.Mcu.WriteSerial(text);   // [radio] USB-connected boards only
            foreach (var e in _esp) if (SerialRouted(e)) e.SendSerial(text);
        }

        private readonly Dictionary<string, II2cDevice> _i2c = new Dictionary<string, II2cDevice>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Protocol model of an I²C module (display, IMU) by world designator ("O4/DS1", or the component object's part).</summary>
        public II2cDevice? I2cDeviceOf(string fullRefDes) => _i2c.TryGetValue(fullRefDes, out var d) ? d : null;

        /// <summary>[d8-8] The world's CAN buses, new with each run.</summary>
        private RobotTwin.CoreSim.Firmware.Can.CanNetwork _can = new RobotTwin.CoreSim.Firmware.Can.CanNetwork();

        private RobotTwin.CoreSim.Firmware.SpiWiring.Context SensorContext() => new RobotTwin.CoreSim.Firmware.SpiWiring.Context
        {
            Now = () => Simulator?.Time ?? 0,   // [d8-8]
            Can = _can,
            PinVolts = (r, p) => Simulator == null || Circuit == null ? 0 : Circuit.Compiled.PinVoltage(Simulator, r, p),
            AmbientC = () => World?.Environment.AmbientC ?? 25,
            AltitudeOf = fullRef =>
            {
                int slash = fullRef.IndexOf('/');
                string id = slash > 0 ? fullRef.Substring(0, slash) : fullRef;
                return Physics?.PoseOf(id)?.Position.Z ?? World?.Find(id)?.Pose.Z ?? 0;
            },
            TemperatureOf = fullRef =>   // [ambient] the object it is on, warmed by what is near it
            {
                int slash = fullRef.IndexOf('/');
                return Physics?.TemperatureOf(slash > 0 ? fullRef.Substring(0, slash) : fullRef) ?? World?.Environment.AmbientC ?? 25;
            },
            Seed = 17
        };

        /// <summary>
        /// What a board's chip model says (a crash, a dropped supply, memory the real chip does not have, a line wired wrong)
        /// in the log. The fast mode's were heard by nobody.
        /// </summary>
        private void TellNotes(IEsp32Board esp, string where) =>
            esp.Noted += (m, warning) => AddLog(new SimLogEntry(Simulator?.Time ?? 0, where, m.Turkish, warning ? AnalogEventKind.Warning : AnalogEventKind.StateChange));

        /// <summary>SPI devices (MCP3008, BMP280 in SPI mode …) wired to an ESP32's GPIOs.</summary>
        private void AttachSpi(IEsp32Board esp, WorldProgrammable prog)
        {
            AttachSpi(esp.Spi, prog, g => GpioPin(prog, g));
            AttachLedStrips(esp, prog);
            if (esp is RobotTwin.CoreSim.Firmware.Esp32.Esp32CoSimulation fast)   // [d8-8] its TWAI controller on the bus of the transceiver its TX pin drives
            {
                var c = Circuit!.Compiled;
                var can = _can;
                fast.CanBusOf = (tx, rx) => RobotTwin.CoreSim.Firmware.SpiWiring.TransceiverBus(AllParts(), c.PinNode, g => c.PinNode(prog.RefDes, GpioPin(prog, g)), Reach, can, tx);
            }
        }

        /// <summary>[rp2040] A HAL-model board's pin for a GPIO number: an ESP32's IOn, a Pico's GPn.</summary>
        private string GpioPin(WorldProgrammable prog, int gpio) =>
            Circuit!.Compiled.PinNode(prog.RefDes, "GP0") > 0 ? "GP" + gpio
            : RobotTwin.CoreSim.Design.Stm32Parts.BoardByPins(n => Circuit.Compiled.PinNode(prog.RefDes, n) > 0) is { } stm ? stm.PinName(gpio) ?? "-" : "IO" + gpio;   // [stm32]

        /// <summary>SPI devices wired to a board's pins; <paramref name="gpioPin"/> names the board pin of a bus GPIO number (an Uno's D13/D12/D11 and its chip selects, an ESP32's IOn).</summary>
        private void AttachSpi(RobotTwin.CoreSim.Firmware.SpiBus bus, WorldProgrammable prog, Func<int, string?> gpioPin)
        {
            var c = Circuit!.Compiled;
            var slaves = RobotTwin.CoreSim.Firmware.SpiWiring.Attach(AllParts(), c.PinNode, g => gpioPin(g) is { } pin ? c.PinNode(prog.RefDes, pin) : -1, Reach,
                r =>
                {
                    if (Simulator == null) return false;
                    double vcc = c.PinNode(r, "VDD") > 0 ? c.PinVoltage(Simulator, r, "VDD") - c.PinVoltage(Simulator, r, "DGND") : c.PinVoltage(Simulator, r, "VCC") - c.PinVoltage(Simulator, r, "GND");
                    return vcc > 2.5;
                },
                SensorContext(), m => AddLog(new SimLogEntry(0, prog.RefDes, m, AnalogEventKind.StateChange)), gpioPin);
            bus.Slaves.AddRange(slaves);
        }

        /// <summary>[neopixel-avr] The WS2812B strips whose DIN an Uno / Nano pin drives (directly or across cables).</summary>
        private void AttachLedStrips(FirmwareCoSimulation cosim, WorldProgrammable prog)
        {
            var c = Circuit!.Compiled;
            var strips = RobotTwin.CoreSim.Firmware.LedStripWiring.Attach(AllParts().Select(p => (p.FullRef, p.Def)), c.PinNode,
                g => g < Atmega328P.PinCount ? c.PinNode(prog.RefDes, RobotTwin.CoreSim.Firmware.AvrRegisters.PinName(g)) : -1, Reach,
                r => c.DevicesOf(r).OfType<RobotTwin.CoreSim.Firmware.Devices.Ws2812Load>().FirstOrDefault());
            foreach (var (pin, strip) in strips)
            {
                cosim.AttachLedStrip(pin, strip);
                AddLog(new SimLogEntry(0, strip.Id, $"LED şeridi {prog.RefDes} {RobotTwin.CoreSim.Firmware.AvrRegisters.PinName(pin)} hattına bağlandı ({strip.Strip.Count} LED)", AnalogEventKind.StateChange));
            }

            cosim.Log += m => AddLog(new SimLogEntry(0, prog.RefDes, m, AnalogEventKind.Warning));
        }

        /// <summary>[neopixel] The WS2812B strips whose DIN an ESP32 GPIO drives (directly or across cables): its frames reach them.</summary>
        private void AttachLedStrips(IEsp32Board esp, WorldProgrammable prog)
        {
            var c = Circuit!.Compiled;
            var strips = RobotTwin.CoreSim.Firmware.LedStripWiring.Attach(AllParts().Select(p => (p.FullRef, p.Def)), c.PinNode,
                g => c.PinNode(prog.RefDes, GpioPin(prog, g)), Reach,
                r => c.DevicesOf(r).OfType<RobotTwin.CoreSim.Firmware.Devices.Ws2812Load>().FirstOrDefault());
            foreach (var (gpio, strip) in strips)
            {
                esp.AttachLedStrip(gpio, strip);
                AddLog(new SimLogEntry(0, strip.Id, $"LED şeridi {prog.RefDes} {GpioPin(prog, gpio)} hattına bağlandı ({strip.Strip.Count} LED)", AnalogEventKind.StateChange));
            }
        }

        private void AttachI2c(I2cBus bus, WorldProgrammable prog)
        {
            // On the board itself, then across cables: the two nets are joined by a wire resistor, so compare nodes instead of names.
            var stmPins = RobotTwin.CoreSim.Design.Stm32Parts.BoardByPins(n => Circuit!.Compiled.PinNode(prog.RefDes, n) > 0);   // [stm32] PB7/PB6, a Nucleo's PB9/PB8
            int Sda() => NodeOfAny(prog.RefDes, "SDA", "A4", "IO21", "GP4", stmPins?.Sda ?? "PB7");
            int Scl() => NodeOfAny(prog.RefDes, "SCL", "A5", "IO22", "GP5", stmPins?.Scl ?? "PB6");
            int sdaNode = Sda(), sclNode = Scl();   // [rp2040] GP4/GP5, [stm32] PB7/PB6
            if (sdaNode <= 0 || sclNode <= 0) return;
            var sdaReach = Reach(sdaNode);
            var sclReach = Reach(sclNode);
            foreach (var (fullRef, def, parameters) in AllParts())
            {
                if (def.FindPin("SDA") == null || def.FindPin("SCL") == null || def.Symbol == SymbolKind.Board) continue;
                int a = Circuit!.Compiled.PinNode(fullRef, "SDA"), b = Circuit.Compiled.PinNode(fullRef, "SCL");
                if (!sdaReach.Contains(a) || !sclReach.Contains(b)) continue;
                byte address = ParseAddress(parameters.TryGetValue("address", out var ad) ? ad : null);
                II2cDevice? device = def.Id switch
                {
                    "oled-ssd1306" => new RobotTwin.CoreSim.Firmware.Devices.Ssd1306(parameters.TryGetValue("height", out var h) && h == "32" ? 32 : 64, address == 0 ? (byte)0x3C : address),
                    "lcd-i2c" => new RobotTwin.CoreSim.Firmware.Devices.Pcf8574Lcd(
                        int.TryParse(parameters.TryGetValue("columns", out var cs) ? cs : "16", out var cc) ? cc : 16,
                        int.TryParse(parameters.TryGetValue("rows", out var rs) ? rs : "2", out var rr) ? rr : 2, address == 0 ? (byte)0x27 : address),
                    "mpu6050" => new RobotTwin.CoreSim.Firmware.Devices.Mpu6050(address == 0 ? (byte)0x68 : address) { AccelNoise = 0.02, GyroNoise = 0.002, AccelZ = World!.Environment.Gravity },
                    "bmp280" => RobotTwin.CoreSim.Firmware.SpiWiring.Barometer(fullRef, parameters, SensorContext()),
                    SensingParts.CompassId => new RobotTwin.CoreSim.Sandbox.Sensing.Hmc5883l(address == 0 ? (byte)0x1E : address) { HardIron = parameters.TryGetValue("hardiron", out var iron) ? iron : null },
                    _ => null
                };
                if (device == null) continue;
                string r = fullRef;
                var wired = Circuit.StillJoined((Sda, () => Circuit.Compiled.PinNode(r, "SDA")), (Scl, () => Circuit.Compiled.PinNode(r, "SCL")));
                bus.Devices.Add(new GatedI2cDevice(device, () => Simulator != null && wired() &&
                    Circuit.Compiled.PinVoltage(Simulator, r, "VCC") - Circuit.Compiled.PinVoltage(Simulator, r, "GND") > 2.7));
                _i2c[r] = device;
                AddLog(new SimLogEntry(0, r, $"I²C veri yoluna bağlandı ({prog.RefDes}, 0x{device.Address:X2})", AnalogEventKind.StateChange));
            }
        }

        private int NodeOfAny(string refDes, params string[] pins)
        {
            foreach (var p in pins)
            {
                int n = Circuit!.Compiled.PinNode(refDes, p);
                if (n > 0) return n;
            }

            return -1;
        }

        /// <summary>Nodes reachable from a node through cables only (wires are tiny resistors, not shared nets).</summary>
        private HashSet<int> Reach(int node) => Circuit!.Joined(node);

        private IEnumerable<(string FullRef, PartDefinition Def, IReadOnlyDictionary<string, string> Parameters)> AllParts()
        {
            foreach (var o in World!.Objects)
            {
                if (o.Kind == WorldObjectKind.Board)
                {
                    var sch = World.FindDesign(o.DesignId)?.Package.Schematic;
                    if (sch == null) continue;
                    foreach (var p in sch.Parts)
                    {
                        var def = _library.Find(p.PartId);
                        if (def != null) yield return (WorldCircuit.Prefix(o.Id) + p.RefDes, def, sch.ResolveParameters(_library, p));
                    }
                }
                else if (o.Kind == WorldObjectKind.Component && o.PartId != null)
                {
                    var def = _library.Find(o.PartId);
                    var r = Circuit!.ComponentRef(o.Id);
                    if (def == null || r == null) continue;
                    var preset = o.PresetId != null ? _library.FindPreset(o.PresetId) : null;
                    yield return (r, def, _library.ResolveParameters(def, preset, o.Parameters));
                }
            }
        }

        private static byte ParseAddress(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return 0;
            string t = text!.Trim();
            try
            {
                return t.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? Convert.ToByte(t.Substring(2), 16) : byte.Parse(t, System.Globalization.CultureInfo.InvariantCulture);
            }
            catch (Exception ex) when (ex is FormatException || ex is OverflowException)
            {
                return 0;
            }
        }

        // ================================================================ readouts for the scene

        /// <summary>Angle of an object's moving port in radians (servo horn from 90° = centre, motor output shaft).</summary>
        public double PortAngle(WorldObject o)
        {
            if (Circuit == null || o.Kind != WorldObjectKind.Component) return 0;
            var r = Circuit.ComponentRef(o.Id);
            if (r == null) return 0;
            foreach (var d in Circuit.Compiled.DevicesOf(r))
            {
                if (d is Servo s) return (s.AngleDeg - 90.0) * Math.PI / 180.0;
                if (d is DcMotor m) return m.OutputAngle;
            }

            return 0;
        }

        /// <summary>LED / lamp brightness (0–1) on an object, keyed like <see cref="ObjectModel.Lights"/>.</summary>
        public double Brightness(WorldObject o, string innerRefDes)
        {
            if (Circuit == null) return 0;
            string r = o.Kind == WorldObjectKind.Component ? Circuit.ComponentRef(o.Id) ?? string.Empty : Circuit.FullRefDes(o.Id, innerRefDes);
            foreach (var d in Circuit.Compiled.DevicesOf(r))
            {
                if (d is Led led) return led.IsFailed ? 0 : Math.Min(1, led.Brightness);
                if (d is Lamp lamp) return lamp.IsFailed ? 0 : Math.Min(1, lamp.Brightness);
            }

            return 0;
        }

        private void IndexHeat()
        {
            _heatSignals.Clear();
            if (Circuit == null || World == null) return;
            foreach (var o in World.Objects)
            {
                var list = new List<string>();
                string prefix = WorldCircuit.Prefix(o.Id);
                foreach (var kv in Circuit.Compiled.DevicesByPart)
                {
                    if (!kv.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    foreach (var d in kv.Value) list.Add(d.Id + ":T");
                }

                _heatSignals[o.Id] = list;
            }
        }

        /// <summary>Temperature of one part on a board object (°C), or NaN.</summary>
        public double PartTemperature(WorldObject o, string innerRefDes)
        {
            if (Circuit == null || Simulator == null) return double.NaN;
            double max = double.NaN;
            foreach (var d in Circuit.Compiled.DevicesOf(Circuit.FullRefDes(o.Id, innerRefDes)))
            {
                if (Simulator.Signals.TryGetValue(d.Id + ":T", out double t) && (double.IsNaN(max) || t > max)) max = t;
            }

            return max;
        }

        /// <summary>True when a device of a part on a board object has failed.</summary>
        public bool PartFailed(WorldObject o, string innerRefDes) =>
            Circuit != null && Circuit.Compiled.DevicesOf(Circuit.FullRefDes(o.Id, innerRefDes)).Any(d => d.IsFailed);

        /// <summary>Hottest part temperature on an object (°C), or NaN.</summary>
        public double Temperature(WorldObject o)
        {
            if (Simulator == null || !_heatSignals.TryGetValue(o.Id, out var keys)) return double.NaN;
            double max = double.NaN;
            foreach (var k in keys)
            {
                if (Simulator.Signals.TryGetValue(k, out double t) && (double.IsNaN(max) || t > max)) max = t;
            }

            return max;
        }

        /// <summary>Current through a cable (A, signed A→B) and whether it burned.</summary>
        public (double Current, bool Burned, double Power) CableState(WorldCable cable)
        {
            if (Circuit == null || Simulator == null || !Circuit.CableDevices.TryGetValue(cable.Id, out var r)) return (0, false, 0);
            // [tel-isinma] the current the circuit solved (an arc's too); burnt: insulation burnt off or copper melted
            var hw = r as RobotTwin.CoreSim.Analog.Devices.HeatedWire;
            double v = Simulator.NodeVoltage(r.A) - Simulator.NodeVoltage(r.B);
            double i = r.IsFailed && !(hw?.Arcing ?? false) ? 0 : hw != null ? hw.Current : v / Math.Max(1e-9, r.Resistance);
            bool burnt = r.IsFailed || (hw != null && hw.Insulation > 0 && hw.InsulationState >= 3);
            return (i, burnt, Math.Abs(v * i));
        }

        /// <summary>
        /// [tel-isinma] A cable's copper as the circuit heats it: its temperature (°C), its insulation (0 sound, 1 softened,
        /// 2 smoking, 3 burnt off), whether it melted through, whether an arc burns across the break and how wide the gap is
        /// (m); null when it is not a heated wire or no run is on.
        /// </summary>
        public (double TempC, int Insulation, bool Melted, bool Arcing, double Gap)? CableHeat(WorldCable cable)
        {
            if (Circuit == null || Simulator == null || !Circuit.CableDevices.TryGetValue(cable.Id, out var r)) return null;
            if (r is not RobotTwin.CoreSim.Analog.Devices.HeatedWire w) return null;
            return (w.TemperatureC, w.InsulationState, w.IsFailed, w.Arcing, w.Gap);
        }

        /// <summary>
        /// Resistance the circuit sees in a cable right now (copper + both plug contacts, rising
        /// while a plug is pulled) and the voltage across it (V, end A minus end B).
        /// </summary>
        public (double Resistance, double Drop) CableElectrical(WorldCable cable)
        {
            if (Circuit == null || Simulator == null || !Circuit.CableDevices.TryGetValue(cable.Id, out var r)) return (double.NaN, 0);
            return (r.EffectiveResistance, r.IsFailed ? 0 : Simulator.NodeVoltage(r.A) - Simulator.NodeVoltage(r.B));
        }

        public double Voltage(CableEnd end) => Circuit == null || Simulator == null ? double.NaN : Circuit.Voltage(Simulator, end);

        /// <summary>[split] The circuit nodes of a board's pins.</summary>
        private IEnumerable<int> BoardNodes(string refDes)
        {
            if (Circuit == null) yield break;
            string prefix = refDes + ".";
            foreach (var kv in Circuit.Compiled.NodeByPin)
                if (kv.Value > 0 && kv.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) yield return kv.Value;
        }

        /// <summary>Live screen of a display object (OLED framebuffer / LCD text), if any.</summary>
        /// <summary>[neopixel] The WS2812B strip a component object is, while the world runs (null otherwise).</summary>
        public RobotTwin.CoreSim.Firmware.Devices.Ws2812Load? LedStripOf(WorldObject o)
        {
            if (Circuit == null || o.Kind != WorldObjectKind.Component) return null;
            var r = Circuit.ComponentRef(o.Id);
            return r == null ? null : Circuit.Compiled.DevicesOf(r).OfType<RobotTwin.CoreSim.Firmware.Devices.Ws2812Load>().FirstOrDefault();
        }

        public II2cDevice? DisplayOf(WorldObject o)
        {
            if (Circuit == null) return null;
            if (o.Kind == WorldObjectKind.Component)
            {
                var r = Circuit.ComponentRef(o.Id);
                return r == null ? null : I2cDeviceOf(r);
            }

            return null;
        }
    }
}
