using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Simulation;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// Runs a world for the page. [per-surec] The run itself is the core's <see cref="WorldRunner"/>, the one the API, Python,
    /// MCP, the analyses and the recordings use: its circuit, boards, sensors, radio and bodies, set up in one place and
    /// advanced by the same slices, so a world behaves the same with a window and without. Here is what only a window needs:
    /// the run at the pace of the wall clock on its own thread, what a frame draws, the log and the faults, sounds, the
    /// debugger, and the hands on it (controllers, switches, the serial monitor).
    /// </summary>
    public sealed partial class WorldSession : ISolverCosts, ISimThreadWork
    {
        private WorldRunner? _run;

        /// <summary>
        /// [yan-yana] The rigid bodies' step runs beside the circuit's and the firmware's next millisecond, on another core
        /// (RunnerOptions.SideBySide): what the mechanics give the circuit reaches it a millisecond later.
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
                if (_run != null) _run.SideBySide = value;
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
                if (_run != null) _run.RopesBeside = value;
            }
        }

        private bool _ropesBeside = true;   // on from the start: what it costs a frame is what a frame in a row costs

        /// <summary>
        /// [h13] Fast mode (RunnerOptions.Fast, sim.mode): the firmware runs in slices ten times as long, so the circuit and the
        /// mechanics are stepped a tenth as often while it runs; each input change still reaches the program at its own cycle,
        /// one slice later. From the next slice on.
        /// </summary>
        public bool Fast
        {
            get => _fast;
            set
            {
                using var gate = SimThread.Hold();   // [menu-kilit]
                _fast = value;
                if (_run != null) _run.Fast = value;
            }
        }

        private bool _fast;

        /// <summary>[per-surec] No window draws this run: its cameras' pictures are the runner's own.</summary>
        internal bool Windowless { get; init; }

        private readonly PartLibrary _library;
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
        public WorldCircuit? Circuit => _run?.Circuit;
        public AnalogSimulator? Simulator => _run?.Simulator;

        /// <summary>Gravity, contacts, joints and actuators of the world.</summary>
        public WorldPhysics? Physics => _run?.Physics;

        private IEngine? _engine;

        /// <summary>[per-surec] The running world as the app sees it (null when stopped): values and commands, none of its objects.</summary>
        public IEngine? Engine => _run == null ? null : _engine ??= new RunnerEngine(_run);

        /// <summary>Sensor sampling of the running world (null when stopped). <c>Sensing.Sensors</c> is the read API for bridges.</summary>
        public RobotTwin.CoreSim.Sandbox.Sensing.WorldSensing? Sensing => _run?.Sensing;

        /// <summary>The world's radio environment while simulating (null when stopped).</summary>
        public RobotTwin.CoreSim.Sandbox.Radio.RadioMedium? Radio => _run?.Radio;

        /// <summary>[supply] The run's power report (CoreSim Sandbox/SupplyMonitor.cs).</summary>
        public SupplyMonitor? Supply => _run?.Supply;

        /// <summary>[modbus] The open Modbus servers of this run, when it has modules.</summary>
        public RobotTwin.CoreSim.Industrial.ModbusHost? Modbus => _run?.Modbus;

        /// <summary>[opcua] The open OPC UA servers of this run, when a PLC serves its variables.</summary>
        public RobotTwin.CoreSim.Industrial.OpcUa.OpcUaHost? OpcUa => _run?.OpcUa;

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

        /// <summary>[perf] Where the last start went, step by step (ms), for --bench and the event log.</summary>
        public string LastStartProfile { get; private set; } = string.Empty;

        /// <summary>Builds the world's run with the shapes and plug places the scene draws, and starts it; false with why when its circuit cannot be built.</summary>
        public bool Start(WorldDocument world, IWorldGeometry geometry, out string message)
        {
            using var gate = SimThread.Hold();
            var clock = Stopwatch.StartNew();
            var steps = new List<(string Name, double Ms)>();
            void Mark(string step)
            {
                steps.Add((step, clock.Elapsed.TotalMilliseconds));
                clock.Restart();
            }

            Stop();
            Log.Clear();
            _serial.Clear();
            _serialSource = string.Empty;
            SerialTotal = 0;
            ResetEvents();
            ProbeReset();   // [unified-timeline]
            ClearFaults();   // [u8]
            world = world.ForRun();   // [active] [empty] switched-off objects (and what rides on them) are not in the run
            World = world;
            PrepareSdk(world);   // [sdk] World/WorldSession.Sdk.cs: plugins, scripts
            if (world.Sdk.Scripts.Count > 0) Mark("betikler");
            try
            {
                _run = new WorldRunner(world, OptionsOf(world, Mark), geometry);
            }
            catch (ApiException ex)
            {
                message = ex.Turkish ?? ex.Message;
                return false;
            }

            _run.SerialWritten += OnSerial;
            _run.Sliced += OnSliced;
            TakeEvents();
            FollowBoards();   // World/WorldSession.Code.cs: their states, the debugger
            // [flex] each flexible body and the substep its pieces need (a finer beam costs more steps)
            if (Physics is { } physics)
                foreach (var o in world.Objects)
                    if (physics.FlexPieces(o.Id) is { } pieces)
                        AddLog(new SimLogEntry(0, o.Name, string.Format(System.Globalization.CultureInfo.CurrentCulture,
                            Lang.T("Esnek gövde: {0} parça; fizik alt adımı {1:0.###} ms"), pieces.Count, physics.Scene.MaxSubstep * 1000), AnalogEventKind.StateChange));
            SensingBegins();   // [sense] World/WorldSession.Sense.cs
            AttachRos();   // [ros] a connection made before the run: its link to this physics
            IndexHeat();
            Mark("oturum");
            // [basta-topla] One full pass of the collector now, as the run starts, the large objects moved together too: what
            // opening the world and building its physics left behind goes before the first step. Left to itself the
            // collector found the heap too full of holes some seconds into the run (30 MB of them among a car's 125 MB of
            // large objects, where the loading's buffers had been) and took a full pass with every thread stopped, moving
            // the heap: 85 to 97 ms, the longest stop of a drive, in five runs of six. After a pass made here the full
            // passes of a run are made in the background.
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Forced, true, true);
            Mark("bellek");
            LastStartProfile = string.Join(" · ", steps.Select(s => $"{s.Name} {s.Ms:0}" + (s.Name == "kablolar" && Physics?.LastCableTimes is var (exits, routes, laying, relaxing)
                ? $" [çıkış {exits:0} · yol {routes:0} · serme {laying:0} · gevşetme {relaxing:0}]" : string.Empty))) + " ms";
            EngineWarmUp.End();   // [akicilik-olcum]
            State = SimState.Running;
            _wall.Restart();
            _lastWall = 0;
            Perf.Solvers = this;   // [perf] the performance indicator shows this run's solvers
            _threaded = SimThread.Enabled;
            _framesShown = 0;
            RestartClock();
            if (_threaded) SimThread.Add(this);
            message = string.Empty;
            StateChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }

        /// <summary>[per-surec] The page's run: the app's settings and builds, its network open, its cameras drawn by the scene.</summary>
        private RunnerOptions OptionsOf(WorldDocument world, Action<string> stage)
        {
            var settings = AppSettings.Current;
            return new RunnerOptions
            {
                Library = _library,
                MaxStep = settings.MaxStep,
                RelTol = settings.RelTol,
                EnableDamage = settings.EnableDamage,
                Fast = _fast,
                SideBySide = _sideBySide,
                RopesBeside = _ropesBeside,
                Network = true,
                IsolateScripts = CodeTrust.IsolateScripts(Workspace.Current.FilePath),   // [e-ayri-surec]
                DrawsBreaksAhead = true,   // [kirik-yuzey] a broken surface is put on when it is ready: neither the run nor the window waits
                DrawsCameras = Windowless,
                FirmwareFile = SimulationSession.ResolveFirmwarePath,   // [lang] the built-in examples in the language shown
                Esp32Builder = source => FastBuild(source, false),
                Rp2040Builder = source => FastBuild(source, true),
                AvrBuilder = Automation.StudioApiHost.BuildAvr,
                Esp32HardwareBuilder = ChipBuild,
                Esp32HardwareMissing = ChipBuildMissing,
                Stage = stage
            };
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
            _run?.Retry();   // the solver tries again from where it stopped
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
            ReleasePads();   // [radio]
            _rosLink = null;   // [ros] the connection stays for the next run
            if (_run is { } run)
            {
                TellSupply();   // [supply] the power report, while the circuit is still there
                StopSdk();   // [sdk]
                run.SerialWritten -= OnSerial;
                run.Sliced -= OnSliced;
                run.Dispose();   // [nvs] the boards' flash stays with the world, as through a power cut
                _run = null;
                _engine = null;
                if (run.FlashChanged) FlashKept?.Invoke();
            }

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
        private int _faultsSeen;                         // the run's failures already looked at (whoever advances it)
        private readonly List<SimLogEntry> _logFromThread = new List<SimLogEntry>();   // log lines written off the UI's thread, for the UI
        private readonly object _logGate = new object();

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
        private void AddLog(SimLogEntry entry, RunnerEvent? told = null)
        {
            ProbeLog(entry, told);   // [unified-timeline] and its events
            if (SimThread.OnSimThread || System.Threading.Tasks.Task.CurrentId != null)
            {
                lock (_logGate) _logFromThread.Add(entry);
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
            if (!_threaded || State != SimState.Running || _run == null || _haltedOnThread != null || _stopOnThread) return false;
            if (CameraHeld()) return false;   // [d15-2] a camera frame is due: the world waits for it to be drawn
            double now = _wall.Elapsed.TotalSeconds;
            if (_framesShown < FramesToStart)
            {
                _threadWall = now;
                if (now < LongestHold) return false;
            }

            // Never more than 50 ms of the wall clock behind: a run the computer cannot keep up with runs as fast as it can.
            // [per-surec] Only whole slices are advanced, the rest stays owed: the run goes through the same states whatever
            // the clock, the speed and the frames were, and the same as a run without a window.
            double slice = _run!.Slice;
            _owed = Math.Min(_owed + (now - _threadWall) * Speed, Math.Max(0.05 * Speed, slice));
            _threadWall = now;
            if (_owed < slice) return false;
            if (_trace != null && !double.IsNaN(_turnEnded) && (now - _turnEnded) * 1000 >= StopNoted) NoteStop("sırasını bekledi", (now - _turnEnded) * 1000);   // [durma-sayimi]
            if (_trace != null && !double.IsNaN(_turnEnded) && (now - _turnEnded) * 1000 > _longest.Ms) _longest = ((now - _turnEnded) * 1000, Time, "sırasını bekledi");
            if (_trace != null && !double.IsNaN(System.Threading.Volatile.Read(ref _controlWall)) && double.IsNaN(_controlSim)) System.Threading.Volatile.Write(ref _controlSim, Time);   // [akicilik-olcum]
            _owed -= Advance(Math.Floor(_owed / slice) * slice, Stopwatch.GetTimestamp(), maxWall);
            if (_trace != null) _turnEnded = _wall.Elapsed.TotalSeconds;
            if (_renderAsked)
            {
                // [per-kilit] a frame asked: the poses it draws with, taken here while the world is ours anyway
                _renderAsked = false;
                Physics?.WaitBodies();   // [yan-parca] the poses of a whole step of the bodies
                Physics?.PublishRender(Time);
                System.Threading.Volatile.Write(ref _publishedWall, _wall.Elapsed.TotalSeconds);
            }

            return _owed >= slice && State == SimState.Running && _haltedOnThread == null && !_stopOnThread;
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
            Guarded(() => _run!.Settle());
            if (_run!.Halted) _stopOnThread = true;
        }

        /// <summary>What advances the run: a body's state gone NaN or infinite stops it, said at the next frame ([dr-gecersiz-durum] the bodies are back at the last good step).</summary>
        private void Guarded(Action advance)
        {
            try
            {
                advance();
            }
            catch (ApiException) when (Physics?.Halted != null)
            {
                _invalidState = Said(Physics!.Halted!);
                if (_threaded) _stopOnThread = true;
            }
        }

        private string? _invalidState;

        void ISimThreadWork.FailedOnSimThread(Exception error)
        {
            Pause();
            RaiseFault(Time, string.Empty, "çözücü", FaultArea.Solver, "Simülasyon durdu: " + RobotTwin.CoreSim.Told.Of(error).Turkish, false);   // [u8]
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();   // recorded like any other error
        }

        /// <summary>A frame of a run on the simulation thread (UI): what it left — log lines, events, a stop — and the clock.</summary>
        private void ThreadedFrame()
        {
            lock (_logGate)
            {
                _logPending.AddRange(_logFromThread);   // [per-kilit] into the log after the frame's gate (FlushLog)
                _logFromThread.Clear();
            }

            RadioFrame();   // [radio] controller input / feedback
            TakeEvents();   // World/WorldSession.Events.cs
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
            RadioFrame();   // [radio] controller input / feedback
            double done = Advance(wallDt * Speed, Stopwatch.GetTimestamp(), Shell.UiHeadroom.SimulationBudget(0.022));   // room for the rest of the UI
            _realtime = 0.85 * _realtime + 0.15 * (done / wallDt);
            FlushOffThread();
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

        double ISolverCosts.SimulatedSeconds => _run?.TotalSim ?? 0;

        /// <summary>[perf] Wall-clock seconds each solver took since the start, for the performance indicator (Shell/SolverCosts.cs).</summary>
        void ISolverCosts.Costs(List<(string Name, double Seconds)> into)
        {
            if (_run is not { } run) return;
            into.Add(("Arduino yazılımı", run.AvrSeconds));
            into.Add(("ESP32 ve Pico yazılımı", run.FirmwareSeconds - run.AvrSeconds));   // [rp2040] both run on the HAL model
            into.Add(("radyo", run.RadioSeconds));
            into.Add(("devre", run.CircuitSeconds - run.RadioSeconds));
            into.Add(("sensörler", run.SensorSeconds));
            double mechanics = run.MechanicsSeconds - run.SensorSeconds;
            if (Physics?.Times is not { } t)
            {
                into.Add(("katı cisimler", mechanics));
                return;
            }

            // The mechanics by part (its physics is built per run, as these costs start); the little it spent between
            // its parts goes with the rigid bodies.
            into.Add(("katı cisimler", t.Bodies + Math.Max(0, mechanics - t.Total)));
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
            if (_run == null) return;
            Advance(seconds);
            FlushOffThread();
            RadioFrame();   // [radio]
            Updated?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>The log lines written off the UI's thread, into the log.</summary>
        private void FlushOffThread()
        {
            lock (_logGate)
            {
                foreach (var entry in _logFromThread) Log.Add(entry);
                _logFromThread.Clear();
            }
        }

        // What ends a piece of the run (AfterSlice): since when it has been advancing, how long it may, and on whose thread
        private long _pieceSince;
        private double _pieceWall;
        private Func<bool>? _afterSlice;

        /// <summary>
        /// Advances the run, ending early where a frame, a camera, a failure or the time it may take asks for it. On the
        /// simulation thread the UI does what only it may (the log, the debugger, pausing) at its next frame, and what runs
        /// beside the circuit is left running: ended at every piece, the bodies ran beside it for half the slices at most.
        /// Whoever takes the gate next ends it (SettleUnderGate), and so does this thread's next piece.
        /// </summary>
        private double Advance(double seconds, long since = 0, double maxWall = double.PositiveInfinity)
        {
            if (_run is not { Simulator: not null } run) return 0;
            bool onThread = SimThread.OnSimThread;
            _pieceSince = since;
            _pieceWall = maxWall;
            _faultsSeen = run.Faults.Count;
            if (_trace != null) SliceBegins();   // [akicilik-olcum]
            double covered = 0;
            Guarded(() => covered = run.Step(seconds, _afterSlice ??= AfterSlice, settle: !onThread));
            if (onThread)
            {
                _haltedOnThread = run.StoppedProgram;
                if (run.Halted) _stopOnThread = true;
                return covered;
            }

            TakeEvents();
            if (run.Halted) Pause();
            if (run.StoppedProgram is { } halted)
            {
                Pause();
                Firmware.FirmwareDebugger.OnHalted(halted);
            }

            return covered;
        }

        /// <summary>After each slice of the run: whether the piece ends here.</summary>
        private bool AfterSlice()
        {
            if (_trace != null)
            {
                SliceEnds();
                SliceBegins();
            }

            if (_run!.Faults.Count != _faultsSeen)
            {
                _faultsSeen = _run.Faults.Count;
                if (AppSettings.Current.PauseOnFailure)   // something failed and the run pauses at it: the UI says it and pauses
                {
                    if (SimThread.OnSimThread) _stopOnThread = true;
                    return true;
                }
            }

            if (SimThread.OnSimThread)
            {
                if (SimThread.UiWaiting || HoldForCamera()) return true;   // [d15-2]
            }
            else if (CameraDue()) return true;   // [d15-2] the frame is drawn after this one, at its own simulated time

            return (Stopwatch.GetTimestamp() - _pieceSince) / (double)Stopwatch.Frequency > _pieceWall;
        }

        /// <summary>[ros] [unified-timeline] After each slice, on the thread that steps the run.</summary>
        private void OnSliced(double dt)
        {
            if (_rosLink == null && Sliced == null) return;
            Physics?.WaitBodies();   // [yan-yana] what samples here reads the bodies
            _rosLink?.Step(Time);
            Sliced?.Invoke(dt);
        }

        // ================================================================ the serial monitor

        private string _serialSource = string.Empty;

        /// <summary>A board wrote to its serial port: into the monitor while its USB cable is plugged.</summary>
        private void OnSerial(BoardInfo board, string text)
        {
            if (!SerialRouted(board.ObjectId)) return;   // [radio]
            ProbeSerial(board.RefDes, text);   // [unified-timeline] a live recording's serial lines
            if (board.Name != _serialSource)
            {
                int before = _serial.Length;
                if (_serial.Length > 0 && _serial[_serial.Length - 1] != '\n') _serial.Append('\n');
                _serial.Append('[').Append(board.Name).Append("] ");
                SerialTotal += _serial.Length - before;
                _serialSource = board.Name;
            }

            _serial.Append(text);
            SerialTotal += text.Length;
            if (_serial.Length > 200_000) _serial.Remove(0, _serial.Length - 200_000);
        }

        public void SendSerial(string text)
        {
            if (_run is not { } run) return;
            Note(InputEvent.Serial, string.Empty, 0, text);   // [replay]
            foreach (var board in run.Boards)
                if (SerialRouted(board.ObjectId)) board.Send(text);   // [radio] USB-connected boards only
        }

        /// <summary>Protocol model of an I²C module (display, IMU) by world designator ("O4/DS1", or the component object's part).</summary>
        public II2cDevice? I2cDeviceOf(string fullRefDes) => _run?.I2cDevice(fullRefDes);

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

        /// <summary>The devices a component object is in the circuit, while the world runs (null otherwise).</summary>
        public IReadOnlyList<RobotTwin.CoreSim.Analog.AnalogDevice>? DevicesOf(WorldObject o) =>
            o.Kind == WorldObjectKind.Component && Circuit?.ComponentRef(o.Id) is { } r ? Circuit.Compiled.DevicesOf(r) : null;

        /// <summary>Live screen of a display object (OLED framebuffer / LCD text), if any.</summary>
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
