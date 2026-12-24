using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Windows.Input;
using System.Windows.Threading;

namespace RobotWin.Studio.Simulation
{
    /// <summary>A running simulation that the simulation thread advances (a world, a circuit).</summary>
    internal interface ISimThreadWork
    {
        /// <summary>
        /// Called on the simulation thread with <see cref="SimThread.Gate"/> held: catch up with the wall clock for at most
        /// <paramref name="maxWall"/> seconds of computing, stopping early when <see cref="SimThread.UiWaiting"/>. True while
        /// it is still behind and wants the next turn at once.
        /// </summary>
        bool AdvanceOnSimThread(double maxWall);

        /// <summary>An error the simulation thread caught in <see cref="AdvanceOnSimThread"/>: stop and say so (UI thread).</summary>
        void FailedOnSimThread(Exception error);

        /// <summary>
        /// [yan-parca] Another thread has just taken <see cref="SimThread.Gate"/> to look at the simulation or change it: what the
        /// last piece left running beside it ends first, so it sees a whole step (nothing to do for one that leaves nothing).
        /// </summary>
        void SettleUnderGate()
        {
        }

        /// <summary>
        /// [halat-yaninda] The same, said with what the gate was taken for. <paramref name="reading"/>: a frame, which only
        /// looks (<see cref="SimThread.HoldToRead"/>). What is left running may then stay so if nothing the frame looks at is
        /// being changed by it (ropes stepped alone beside the circuit: the bodies stand, and a rope is read as it was last
        /// shown): ending it at every frame made the frame wait a rope's step, and the circuit with it.
        /// </summary>
        void SettleUnderGate(bool reading) => SettleUnderGate();

        /// <summary>
        /// [kare-beklemez] With <see cref="SimThread.Gate"/> held: <see cref="SettleUnderGate(bool)"/> would have nothing to wait
        /// for. One that leaves nothing running beside it is always settled.
        /// </summary>
        bool SettledFor(bool reading) => true;
    }

    /// <summary>
    /// [perf] The live simulations (a world, a circuit) advance on their own thread instead of inside the UI thread's frames,
    /// so a heavy one takes a core of its own and the window keeps its frame rate. One lock, <see cref="Gate"/>, keeps the
    /// two threads apart. The simulation thread holds it while it advances, in pieces of at most a couple of milliseconds.
    /// The UI thread holds it whenever it handles something: input being routed, a timer, posted work, a binding — all of
    /// it, so the pages, panels and windows read and change a running simulation exactly as before, without knowing there
    /// is a thread. Without it the UI thread only waits for the next message or draws: WPF's layout and render pass, whose
    /// frame handlers and controls that show a simulation take <see cref="Hold"/> around what they read. So the simulation
    /// runs beside the drawing, and in the idle time between frames.
    /// </summary>
    internal static partial class SimThread
    {
        private static readonly CountedGate Counted = new CountedGate();

        /// <summary>Held by whichever thread is working on a running simulation.</summary>
        public static readonly object Gate = Counted.Lock;

        /// <summary>Longest piece the simulation thread advances without letting the UI thread in (seconds of computing).</summary>
        public const double MaxPiece = 0.002;

        private static readonly List<ISimThreadWork> Work = new List<ISimThreadWork>();   // under the Gate
        private static readonly AutoResetEvent WakeUp = new AutoResetEvent(false);
        private static Thread? _thread;
        private static Dispatcher? _ui;
        private static int _operations;   // UI thread: posted work in progress (not drawing)
        private static int _inputs;       // UI thread: input events being routed

        [ThreadStatic] private static bool _isSimThread;

        /// <summary>True on the simulation thread (code shared with the UI thread queues what only the UI may do).</summary>
        public static bool OnSimThread => _isSimThread;

        /// <summary>The UI thread is waiting for the gate: the simulation thread ends its piece at the next step.</summary>
        public static bool UiWaiting => Counted.Waited;

        private static volatile bool _behind;

        /// <summary>
        /// A running simulation could not keep up with the clock in its last turn: drawing that reads it should leave it
        /// more of the time (see <see cref="FrameDue"/>).
        /// </summary>
        public static bool Behind => _behind;

        /// <summary>Share of the time that frames reading a simulation may take while it is behind.</summary>
        public const double DrawShare = 0.25;

        /// <summary>
        /// Whether a frame that reads the simulation should be built now: always, unless the simulation is behind and the
        /// last such frame, which took <paramref name="lastCost"/> seconds, began less than <c>lastCost / DrawShare</c> ago.
        /// In between, a view redraws what it has (the camera still moves).
        /// </summary>
        public static bool FrameDue(long lastStart, double lastCost) =>
            !_behind || (Stopwatch.GetTimestamp() - lastStart) / (double)Stopwatch.Frequency >= lastCost / DrawShare;

        /// <summary>
        /// Runs simulations on the thread (Ayarlar → Simülasyon; off: inside the UI thread's frames, as before). Only in the
        /// app, whose start-up installs the UI thread's hold on the gate: tests and tools drive the sessions themselves.
        /// </summary>
        public static bool Enabled => _ui != null && Shell.AppSettings.Current.SimulationThread;

        /// <summary>
        /// Watches the UI thread's work from the start (called once, on the UI thread, by the app's start-up): from then on
        /// it holds the gate while it handles anything but drawing.
        /// </summary>
        public static void Install(Dispatcher ui)
        {
            if (_ui != null) return;
            _ui = ui;
            ui.Hooks.OperationStarted += (_, e) =>
            {
                if (_profiling) _opStarts.Push(Stopwatch.GetTimestamp());
                bool holds = Handles(e.Operation);
                Running.Push((e.Operation, holds));
                if (!holds) return;
                if (_profiling && _operations + _inputs == 0) _holder = Describe(e.Operation);
                Busy(ref _operations, +1);
            };
            ui.Hooks.OperationCompleted += (_, e) =>
            {
                if (_profiling && _opStarts.Count > 0)
                {
                    // [per-kilit] the longest piece of work the UI thread did, drawing included: a long frame that no
                    // section and no hold explains is one of these
                    long began = _opStarts.Pop(), took = Stopwatch.GetTimestamp() - began;
                    if (_opStarts.Count == 0 && took > _longestOp)
                    {
                        _longestOp = took;
                        _longestOpName = Describe(e.Operation);
                    }

                    // [takilma-nedeni] and each piece of a fifth of a millisecond and more, for the late frames to be put down to one
                    if (_opStarts.Count == 0 && took > Stopwatch.Frequency / 5000 && LongWork.Count < 200000) LongWork.Add((began, took, Describe(e.Operation)));
                }

                // (whatever began inside it ends with it at the latest; one that ran before the hooks were set is not here)
                while (Running.TryPop(out var ran))
                {
                    if (ran.Holds) Busy(ref _operations, -1);
                    if (ran.Work == e.Operation) break;
                }
            };
            WatchInput(InputManager.Current);   // SimThread.Input.cs
        }

        /// <summary>
        /// [kilit-bir-kez] UI thread: the pieces of work in progress, the innermost last, and whether the gate was taken for each. That
        /// is asked once, as one begins. Its priority may still change while it runs: the frame clock raises a waiting one from its own
        /// thread, and WPF lets it begin before it writes the new priority down. Asked again at the end, a piece that had taken the gate
        /// passed for drawing, the gate was never given back and the run stood still for good.
        /// </summary>
        private static readonly Stack<(DispatcherOperation Work, bool Holds)> Running = new Stack<(DispatcherOperation, bool)>();

        /// <summary>
        /// [takilma-nedeni] The UI thread's pieces of work of 0.2 ms and more since <see cref="MarkGate"/>: when each began and
        /// how long it took (Stopwatch ticks) and what it ran. Written and read on the UI thread.
        /// </summary>
        internal static readonly List<(long Began, long Took, string What)> LongWork = new List<(long, long, string)>();

        /// <summary>[per-kilit] What a held operation runs: a timer's handler, or the posted delegate (its priority first).</summary>
        private static string Describe(DispatcherOperation op)
        {
            if (OperationMethod?.GetValue(op) is not Delegate d) return op.Priority.ToString();
            // a timer posts a lambda of its own, with itself as the argument
            var timer = d.Target as DispatcherTimer ?? OperationArgs?.GetValue(op) as DispatcherTimer;
            if (timer != null)
            {
                var tick = (TimerTick?.GetValue(timer) as Delegate)?.GetInvocationList()[0].Method;
                return "zamanlayıcı " + (tick == null ? "?" : Name(tick));
            }

            return op.Priority + " " + Name(d.Method);
        }

        // a lambda's method lives in a compiler-made class inside the type that wrote it: name that type
        private static string Name(System.Reflection.MethodInfo m)
        {
            var type = m.DeclaringType;
            while (type?.DeclaringType != null && type.Name.StartsWith('<')) type = type.DeclaringType;
            return (type?.Name ?? "?") + "." + m.Name;
        }

        private static readonly System.Reflection.FieldInfo? OperationArgs =
            typeof(DispatcherOperation).GetField("_args", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        private static readonly System.Reflection.FieldInfo? TimerTick =
            typeof(DispatcherTimer).GetField("Tick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        /// <summary>
        /// WPF draws at render priority (the frame handlers, layout, rendering): that is what may run beside a simulation.
        /// [per-kilit] So does WPF's own housekeeping after each frame, two operations at input priority that read no
        /// simulation: the input marker and the hit-test refresh (a mouse event the refresh raises is input, which holds the
        /// gate itself). They were half of the UI's holds (two a frame, 120 a second), each one a hand-over the simulation
        /// thread paid twice for.
        /// </summary>
        private static bool Handles(DispatcherOperation op)
        {
            // [menu-kilit] A menu item raises its Click at render priority, after its menu has closed (MenuItem's
            // InvokeClickAfterRender): that is a command, not drawing. Left out with the drawing, every menu command ran
            // beside the simulation thread: switching the bodies' own core off from the run menu while a step was under way
            // left both threads on the world at once, and the run ended on a body that was not a number.
            if (op.Priority == DispatcherPriority.Render)
                return OperationMethod?.GetValue(op) is Delegate click && click.Method.Name == "InvokeClickAfterRender";
            if (AsksItself(op)) return false;   // [kare-beklemez] a timer that shows the run's figures
            if (OperationMethod?.GetValue(op) is not Delegate d) return true;
            var type = d.Method.DeclaringType;
            // [kare-beklemez] the end of a wait inside the window's own message loop: an empty call that only wakes the loop
            if (op.Priority == DispatcherPriority.Send && (type == typeof(DispatcherFrame) || type?.DeclaringType == typeof(DispatcherFrame))) return false;
            if (op.Priority != DispatcherPriority.Input) return true;
            // [per-kilit] a render pass WPF runs at input priority (when it falls behind) is drawing too: its frame handlers
            // take the gate themselves (one held it 376 ms in the production line while the scene built)
            // ([kare-beklemez] and so is the look for input left over: each it finds takes the gate for itself)
            return !(type == typeof(InputManager) && d.Method.Name is "HitTestInvalidatedAsyncCallback" or "ContinueProcessingStagingArea"
                     || type?.FullName == "System.Windows.Media.MediaContext" && d.Method.Name is "InputMarkerMessageHandler" or "RenderMessageHandler"
                         or "AnimatedRenderMessageHandler");   // the same render pass with animations (20 ms a second in the sugar motor)
        }

        /// <summary>[menu-kilit] Whether the UI thread holds the gate while it runs <paramref name="op"/> (for the self-test).</summary>
        internal static bool HoldsGate(DispatcherOperation op) => Handles(op);

        // the operation's delegate (WPF keeps it in a private field; without it every operation holds the gate, as before)
        private static readonly System.Reflection.FieldInfo? OperationMethod =
            typeof(DispatcherOperation).GetField("_method", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        private static void Busy(ref int counter, int delta)
        {
            // Work that was already running when the hooks were installed ends without having started: ignore it.
            if (delta < 0 && counter == 0) return;
            bool before = _operations + _inputs > 0;
            counter += delta;
            bool now = _operations + _inputs > 0;
            if (!before && now) Take();
            else if (before && !now) Release();
        }

        private static void Take()
        {
            bool reading = _toRead;
            _toRead = false;
            if (Monitor.IsEntered(Gate))
            {
                Monitor.Enter(Gate);
                _depth++;
                if (!reading) SettleNow();   // [halat-yaninda] inside a hold that only read, someone means to do more
                return;
            }

            long asked = Stopwatch.GetTimestamp();
            Counted.Enter();
            Entered(reading);
            long waited = Stopwatch.GetTimestamp() - asked;
            if (waited > Interlocked.Read(ref _uiLongestWait)) Interlocked.Exchange(ref _uiLongestWait, waited);
        }

        /// <summary>This thread has just got the gate.</summary>
        private static void Entered(bool reading)
        {
            if (_depth++ == 0)
            {
                _heldFrom = Stopwatch.GetTimestamp();
                // [yan-parca] what a piece of the simulation left running beside it ends before anyone else looks
                if (!_isSimThread)
                {
                    // [halat-yaninda] (a hold that only reads says so, and what it does not look at may go on)
                    for (int i = 0; i < Work.Count; i++) Work[i].SettleUnderGate(reading);
                    _unsettled = reading;
                    if (_profiling) Interlocked.Add(ref _uiSettleTicks, Stopwatch.GetTimestamp() - _heldFrom);
                }
            }
        }

        [ThreadStatic] private static bool _toRead;      // the hold being taken only reads (HoldToRead)
        [ThreadStatic] private static string? _settler;  // who took the hold that is being taken (the bench's count of who settles inside a frame)
        [ThreadStatic] private static bool _unsettled;   // this thread's outermost hold only read: what ran beside the simulation may still run

        /// <summary>
        /// [halat-yaninda] Inside a hold that was taken to read (<see cref="HoldToRead"/>): ends what the simulation's last piece
        /// left running, for whoever is about to change the world after all. Nothing to do in any other hold.
        /// </summary>
        public static void SettleNow()
        {
            if (!_unsettled || _isSimThread) return;
            _unsettled = false;
            long since = Stopwatch.GetTimestamp();
            for (int i = 0; i < Work.Count; i++) Work[i].SettleUnderGate(false);
            if (_profiling)
            {
                // who, inside a frame that only looked, had the world settled after all, and what it cost
                long took = Stopwatch.GetTimestamp() - since;
                Interlocked.Add(ref _uiSettleTicks, took);
                string who = _settler ?? "?";
                lock (Holders)
                {
                    Holders.TryGetValue("kare içinde: " + who, out var h);
                    Holders["kare içinde: " + who] = (h.Count + 1, h.Ticks + took);
                }
            }
        }

        /// <summary>Gives the gate back; the outermost release of the UI thread's hold is counted (<see cref="GateProfile"/>).</summary>
        private static void Release()
        {
            if (_depth == 1) _unsettled = false;
            if (--_depth == 0 && _ui != null && _ui.CheckAccess())
            {
                long held = Stopwatch.GetTimestamp() - _heldFrom;
                Interlocked.Add(ref _uiHeldTicks, held);
                Interlocked.Increment(ref _uiHolds);
                if (held > Interlocked.Read(ref _uiLongest)) Interlocked.Exchange(ref _uiLongest, held);
                if (_profiling)
                {
                    lock (Holders)
                    {
                        Holders.TryGetValue(_holder ?? "?", out var h);
                        Holders[_holder ?? "?"] = (h.Count + 1, h.Ticks + held);
                    }

                    _holder = null;
                }
            }

            Monitor.Exit(Gate);
        }

        [ThreadStatic] private static int _depth;          // this thread's holds of the gate (re-entrant)
        [ThreadStatic] private static long _heldFrom;      // when its outermost hold began
        private static long _uiHeldTicks, _uiHolds, _uiLongest, _uiLongestWait, _simWaitTicks, _simAdvanceTicks, _markedAt;
        private static long _uiSettleTicks;                       // of the UI's holds: ending what ran beside the simulation's piece
        private static long _simFastTicks, _simEfficientTicks;    // the simulation thread's pieces, by the kind of core each ended on

        // [per-kilit] Who held the gate, counted once the bench marks it: the operation, input or Hold() caller that took it.
        private static volatile bool _profiling;
        private static string? _holder;   // UI thread: what its current outermost hold is for
        private static readonly Dictionary<string, (long Count, long Ticks)> Holders = new Dictionary<string, (long, long)>();
        private static readonly Stack<long> _opStarts = new Stack<long>();   // UI thread: when each operation in progress began
        private static long _longestOp;
        private static string? _longestOpName;

        /// <summary>[per-kilit] The UI thread's longest operation since <see cref="MarkGate"/> (drawing included), and what it ran.</summary>
        public static string LongestOperation() =>
            _longestOpName == null ? "—" : string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:F1} ms {1}", _longestOp * 1000.0 / Stopwatch.Frequency, _longestOpName);

        /// <summary>[per-kilit] Starts counting the gate's costs afresh (the bench's running measurement).</summary>
        public static void MarkGate()
        {
            _profiling = true;
            _opStarts.Clear();
            LongWork.Clear();
            _longestOp = 0;
            _longestOpName = null;
            lock (Holders) Holders.Clear();
            Interlocked.Exchange(ref _uiHeldTicks, 0);
            Interlocked.Exchange(ref _uiHolds, 0);
            Interlocked.Exchange(ref _uiLongest, 0);
            Interlocked.Exchange(ref _uiLongestWait, 0);
            Interlocked.Exchange(ref _passed, 0);
            Interlocked.Exchange(ref _simWaitTicks, 0);
            Interlocked.Exchange(ref _simAdvanceTicks, 0);
            Interlocked.Exchange(ref _uiSettleTicks, 0);
            Interlocked.Exchange(ref _simFastTicks, 0);
            Interlocked.Exchange(ref _simEfficientTicks, 0);
            Interlocked.Exchange(ref _markedAt, Stopwatch.GetTimestamp());
        }

        /// <summary>
        /// [per-kilit] What the one gate cost since <see cref="MarkGate"/>, per second of wall time: how long the simulation
        /// thread waited for it and advanced with it, and how often and how long the UI thread held it (its longest hold too).
        /// </summary>
        public static string GateProfile()
        {
            double wall = (Stopwatch.GetTimestamp() - Interlocked.Read(ref _markedAt)) / (double)Stopwatch.Frequency;
            if (wall <= 0) return "—";
            double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
            var c = System.Globalization.CultureInfo.InvariantCulture;
            return string.Format(c, "simülasyon bekledi {0:F0} ms/s, ilerledi {1:F0} ms/s · arayüz tuttu {2:F0} ms/s ({6:F0} ms/s yanındakini bitirirken), {3:F0} kez/s, en uzun {4:F1} ms, en çok bekledi {5:F1} ms · {7} kez beklemeden geçti",
                Ms(Interlocked.Read(ref _simWaitTicks)) / wall, Ms(Interlocked.Read(ref _simAdvanceTicks)) / wall,
                Ms(Interlocked.Read(ref _uiHeldTicks)) / wall, Interlocked.Read(ref _uiHolds) / wall, Ms(Interlocked.Read(ref _uiLongest)),
                Ms(Interlocked.Read(ref _uiLongestWait)), Ms(Interlocked.Read(ref _uiSettleTicks)) / wall, Passed);
        }

        /// <summary>
        /// Which kind of core the simulation thread's pieces ran on since <see cref="MarkGate"/>, by their time: on a processor
        /// with fast and efficient cores a piece on an efficient one takes a third or so longer.
        /// </summary>
        public static string CoreProfile()
        {
            long fast = Interlocked.Read(ref _simFastTicks), efficient = Interlocked.Read(ref _simEfficientTicks);
            if (!Shell.CpuCores.Hybrid) return "tek tür çekirdek";
            if (fast + efficient == 0) return "—";
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "simülasyon zamanının %{0:F0}'i verimli çekirdekte ({1} hızlı, {2} verimli çekirdek)",
                100.0 * efficient / (fast + efficient), Shell.CpuCores.Fast().Count, Shell.CpuCores.Count - Shell.CpuCores.Fast().Count);
        }

        /// <summary>[akicilik-olcum] The longest the UI thread waited for the gate since <see cref="MarkGate"/> (ms).</summary>
        public static double LongestWaitMs => Interlocked.Read(ref _uiLongestWait) * 1000.0 / Stopwatch.Frequency;

        /// <summary>[per-kilit] The UI's holds since <see cref="MarkGate"/> by what took them, most time first: per second of wall time.</summary>
        public static string GateHolders(int top = 8)
        {
            double wall = (Stopwatch.GetTimestamp() - Interlocked.Read(ref _markedAt)) / (double)Stopwatch.Frequency;
            if (wall <= 0) return "—";
            var c = System.Globalization.CultureInfo.InvariantCulture;
            lock (Holders)
            {
                var rows = new List<KeyValuePair<string, (long Count, long Ticks)>>(Holders);
                rows.Sort((a, b) => b.Value.Ticks.CompareTo(a.Value.Ticks));
                var parts = new List<string>();
                for (int i = 0; i < Math.Min(top, rows.Count); i++)
                    parts.Add(string.Format(c, "{0} {1:F0} kez/s {2:F1} ms/s", rows[i].Key, rows[i].Value.Count / wall,
                        rows[i].Value.Ticks * 1000.0 / Stopwatch.Frequency / wall));
                return parts.Count == 0 ? "—" : string.Join(" · ", parts);
            }
        }

        /// <summary>
        /// An input handler threw and the app carried on (App.OnUnhandled): the input it was routing never finishes, so its
        /// hold on the gate is given back here.
        /// </summary>
        public static void AfterUnhandledException()
        {
            if (_ui == null || !_ui.CheckAccess() || _inputs == 0) return;
            bool before = _operations + _inputs > 0;
            _inputs = 0;
            if (before && _operations == 0) Release();
        }

        /// <summary>
        /// Keeps the simulation thread out until disposed: around what drawing code reads from a running simulation (frame
        /// handlers, OnRender), and around starting and stopping one. Re-entrant; free on the simulation thread itself.
        /// </summary>
        public static Holding Hold([System.Runtime.CompilerServices.CallerFilePath] string file = "",
            [System.Runtime.CompilerServices.CallerMemberName] string member = "")
        {
            if (_isSimThread) return default;
            if (_profiling && _depth == 0 && _ui != null && _ui.CheckAccess())
                _holder = System.IO.Path.GetFileNameWithoutExtension(file) + "." + member;
            if (_profiling && _unsettled) _settler = System.IO.Path.GetFileNameWithoutExtension(file) + "." + member;
            Take();
            return new Holding(true);
        }

        /// <summary>
        /// [halat-yaninda] <see cref="Hold"/> for a frame that only looks at the running simulation: what its last piece left
        /// running beside the circuit ends only if the frame could see it change (<see cref="ISimThreadWork.SettleUnderGate(bool)"/>).
        /// Whoever, inside it, means to change the world calls <see cref="SettleNow"/> first; a hold taken inside it by
        /// <see cref="Hold"/> does so by itself.
        /// </summary>
        public static Holding HoldToRead([System.Runtime.CompilerServices.CallerFilePath] string file = "",
            [System.Runtime.CompilerServices.CallerMemberName] string member = "")
        {
            if (_isSimThread) return default;
            if (_profiling && _depth == 0 && _ui != null && _ui.CheckAccess())
                _holder = System.IO.Path.GetFileNameWithoutExtension(file) + "." + member;
            _toRead = true;
            Take();
            return new Holding(true);
        }

        public readonly struct Holding : IDisposable
        {
            private readonly bool _held;

            public Holding(bool held) => _held = held;

            public void Dispose()
            {
                if (_held) Release();
            }
        }

        /// <summary>Starts advancing a simulation (with the gate held by the caller or taken here).</summary>
        public static void Add(ISimThreadWork work)
        {
            using (Hold())
            {
                if (!Work.Contains(work)) Work.Add(work);
                RunPriority.Running = true;
                if (_thread == null)
                {
                    // Normal priority, like the UI thread: on a computer with few cores a busy simulation must not starve it.
                    _thread = new Thread(Loop) { IsBackground = true, Name = "RobotWin simülasyon" };
                    _thread.Start();
                }
            }

            WakeUp.Set();
        }

        public static void Remove(ISimThreadWork work)
        {
            using (Hold())
            {
                Work.Remove(work);
                RunPriority.Running = Work.Count > 0;
            }
        }

        /// <summary>A frame was drawn, a run resumed: catch up with the clock now rather than at the next timeout.</summary>
        public static void Kick() => WakeUp.Set();

        private static void Loop()
        {
            _isSimThread = true;
            var errors = new List<(ISimThreadWork Work, Exception Error)>();
            while (true)
            {
                // The lock is not fair: a UI thread asking for it goes first.
                // [per-kilit] The UI holds it a fraction of a millisecond a frame; the simulation thread spins for it rather
                // than sleeping in the kernel, whose wake-up cost more than the hold itself. Measured side by side under the
                // same load (another session's tests on the machine): the servo arm ran ×0.78–0.79 real time against ×0.69.
                long asked = Stopwatch.GetTimestamp();
                var spin = new SpinWait();
                while (UiWaiting)
                {
                    SettleForWaiter(errors);   // [kare-beklemez]
                    spin.SpinOnce(-1);
                }

                bool behind = false, any = false;
                while (!Monitor.TryEnter(Gate))
                {
                    // past a frame's worth of spinning, the UI is doing something long (a rebuild): sleep in the lock instead
                    if (Stopwatch.GetTimestamp() - asked > Stopwatch.Frequency / 250)
                    {
                        Monitor.Enter(Gate);
                        break;
                    }

                    spin.SpinOnce(-1);
                }

                long got = Stopwatch.GetTimestamp();
                Interlocked.Add(ref _simWaitTicks, got - asked);
                try
                {
                    any = Work.Count > 0;
                    for (int i = 0; i < Work.Count; i++)
                    {
                        if (errors.Exists(e => ReferenceEquals(e.Work, Work[i]))) continue;   // it failed as it was settled
                        try
                        {
                            behind |= Work[i].AdvanceOnSimThread(MaxPiece / Math.Max(1, Work.Count));
                        }
                        catch (Exception ex) when (!(ex is OutOfMemoryException || ex is StackOverflowException || ex is ThreadAbortException))
                        {
                            // A bug in a solver: that run stops and the UI reports it like any other error.
                            errors.Add((Work[i], ex));
                        }
                    }

                    if (Turns.Any) Settle(Turns.OnlyReading, errors);   // [kare-beklemez] whoever is owed a turn finds it settled
                    foreach (var (work, _) in errors) Work.Remove(work);
                    if (errors.Count > 0) RunPriority.Running = Work.Count > 0;
                }
                finally
                {
                    long advanced = Stopwatch.GetTimestamp() - got;
                    Interlocked.Add(ref _simAdvanceTicks, advanced);
                    if (_profiling && any) Interlocked.Add(ref Shell.CpuCores.IsFast(Shell.CpuCores.Current) ? ref _simFastTicks : ref _simEfficientTicks, advanced);
                    Monitor.Exit(Gate);
                }

                if (Turns.Any) GiveTurns();   // [kare-beklemez]
                foreach (var (work, error) in errors) _ui?.BeginInvoke(new Action(() => work.FailedOnSimThread(error)));
                errors.Clear();
                _behind = behind;
                // Ahead of the clock: until the next frame asks (or 15 ms, for a minimised window that draws none).
                if (!behind) WakeUp.WaitOne(any ? 15 : Timeout.Infinite);
            }
        }
    }
}
