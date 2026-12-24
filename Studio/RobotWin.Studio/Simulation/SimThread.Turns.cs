using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Windows.Threading;

namespace RobotWin.Studio.Simulation
{
    /// <summary>
    /// [kare-beklemez] The window does not wait for a long step. The simulation thread gives the gate up between two steps, so
    /// whoever asked for it waited for the step under way: most take a fraction of a millisecond, but one that takes fifty (a car
    /// coming to a stop, a part breaking) held the frame, and the camera and the controller with it, for as long. Nothing new
    /// is there to be drawn in that time. A frame, and a panel that shows the run's figures, therefore wait a few milliseconds
    /// at most; a frame then draws what it has with the camera where it is now, and what was not read is read as soon as the
    /// step is over, before the simulation goes on.
    /// </summary>
    internal static partial class SimThread
    {
        /// <summary>How long a frame waits for the gate (seconds): what it can spare and still be in time at 165 a second.</summary>
        public const double FrameWait = 0.003;

        /// <summary>How long the simulation thread leaves the gate free for what is owed a turn (seconds): the UI thread may be drawing.</summary>
        private const double TurnWait = 0.004;

        private static readonly OwedTurns Turns = new OwedTurns();
        private static long _missedAt;             // UI thread: when it last went without
        private static int _settleAsked;           // somebody waits for what runs beside the simulation to end: 1 to look, 2 to do more
        private static volatile bool _turnPosted;  // the owed turns are on the UI thread's list and have not begun
        private static long _passed;               // how often somebody went without the gate

        /// <summary>How often a frame or a panel went on without the gate since <see cref="MarkGate"/>.</summary>
        public static long Passed => Interlocked.Read(ref _passed);

        /// <summary>
        /// <see cref="Hold"/> (with <paramref name="reading"/>: <see cref="HoldToRead"/>) for one that can do without: false if the
        /// gate is not to be had within <see cref="FrameWait"/>. A second one asking in the same frame does not wait again.
        /// </summary>
        public static bool TryHold(bool reading, out Holding hold, [System.Runtime.CompilerServices.CallerFilePath] string file = "",
            [System.Runtime.CompilerServices.CallerMemberName] string member = "")
        {
            if (_isSimThread || Monitor.IsEntered(Gate))
            {
                hold = reading ? HoldToRead(file, member) : Hold(file, member);
                return true;
            }

            long asked = Stopwatch.GetTimestamp();
            double wait = asked - _missedAt < 2 * FrameWait * Stopwatch.Frequency ? 0 : FrameWait;
            if (!Counted.TryEnter(wait, () => Settled(reading)))
            {
                _missedAt = Stopwatch.GetTimestamp();
                Interlocked.Increment(ref _passed);
                hold = default;
                return false;
            }

            if (_profiling && _ui != null && _ui.CheckAccess()) _holder = System.IO.Path.GetFileNameWithoutExtension(file) + "." + member;
            Entered(reading);
            hold = new Holding(true);
            return true;
        }

        /// <summary>Under the gate: nothing the asker looks at is still changed beside it. If something is, the simulation thread is asked to end it.</summary>
        private static bool Settled(bool reading)
        {
            for (int i = 0; i < Work.Count; i++)
            {
                if (Work[i].SettledFor(reading)) continue;
                Volatile.Write(ref _settleAsked, Math.Max(Volatile.Read(ref _settleAsked), reading ? 1 : 2));
                WakeUp.Set();
                return false;
            }

            return true;
        }

        /// <summary>
        /// Has <paramref name="work"/> done with the gate, by the UI thread, as soon as the piece under way is over; the simulation
        /// goes on after it. <paramref name="after"/> follows without the gate. Once, however often it is asked for before that.
        /// </summary>
        public static void Owe(Action work, bool reading, Action? after = null) => Turns.Owe(work, reading, after);

        /// <summary><paramref name="work"/> had its turn after all.</summary>
        public static void Paid(Action work) => Turns.Paid(work);

        /// <summary>
        /// For a timer that shows the run's figures or looks after the documents: its work is done with the gate held, as every
        /// timer's is, but a step under way is not waited for; its turn comes when that is over.
        /// </summary>
        public static void OnTick(DispatcherTimer timer, Action work)
        {
            Patient.AddOrUpdate(timer, timer);
            timer.Tick += (_, _) => WhenFree(work);
        }

        /// <summary>Does <paramref name="work"/> with the gate: now if it is to be had, else as soon as the piece under way is over.</summary>
        public static void WhenFree(Action work)
        {
            if (!TryHold(false, out var hold))
            {
                Turns.Owe(work, false);
                return;
            }

            Turns.Paid(work);
            using (hold) work();
        }

        private static readonly object CameraMove = new object();

        /// <summary>Whether the pointer's moves turn or pan a view's camera and do nothing else now (the app says how it is known).</summary>
        public static Func<bool>? TurnsCamera { get; set; }

        /// <summary>
        /// A move of the mouse, or the report it came from, while a view's camera is dragged: it touches no simulation, the frame
        /// moves the camera. Holding the gate for it, a camera turned over a heavy run waited for a step at every move.
        /// </summary>
        private static bool MovesCamera(System.Windows.Input.InputEventArgs input)
        {
            // (the raw report raises nothing the app hears: what it means comes after it, a button's release as an input of its own)
            bool move = input.RoutedEvent?.Name is "PreviewInputReport" or "InputReport" or "PreviewMouseMove" or "MouseMove" or "QueryCursor";
            return move && TurnsCamera?.Invoke() == true;
        }

        // the timers that ask for the gate themselves (OnTick): the UI thread does not take it for them
        // (kept weakly: a closed window's timer goes with it)
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DispatcherTimer, object> Patient =
            new System.Runtime.CompilerServices.ConditionalWeakTable<DispatcherTimer, object>();

        private static bool AsksItself(DispatcherOperation op) => TimerOf(op) is { } timer && Patient.TryGetValue(timer, out _);

        private static DispatcherTimer? TimerOf(DispatcherOperation op) =>
            (OperationMethod?.GetValue(op) as Delegate)?.Target as DispatcherTimer ?? OperationArgs?.GetValue(op) as DispatcherTimer;

        /// <summary>Simulation thread, gate held: ends what the pieces left running beside them.</summary>
        private static void Settle(bool reading, List<(ISimThreadWork Work, Exception Error)> errors)
        {
            for (int i = 0; i < Work.Count; i++)
            {
                try
                {
                    Work[i].SettleUnderGate(reading);
                }
                catch (Exception ex) when (!(ex is OutOfMemoryException || ex is StackOverflowException || ex is ThreadAbortException))
                {
                    errors.Add((Work[i], ex));
                }
            }
        }

        /// <summary>Simulation thread, between two pieces: somebody waits for the gate and for what runs beside the simulation, which ends here.</summary>
        private static void SettleForWaiter(List<(ISimThreadWork Work, Exception Error)> errors)
        {
            if (Volatile.Read(ref _settleAsked) == 0 || !Monitor.TryEnter(Gate)) return;
            try
            {
                int asked = Interlocked.Exchange(ref _settleAsked, 0);
                if (asked != 0) Settle(asked == 1, errors);
            }
            finally
            {
                Monitor.Exit(Gate);
            }
        }

        /// <summary>Simulation thread, after a piece: the UI thread takes the turns it is owed before the next piece begins.</summary>
        private static void GiveTurns()
        {
            if (_turnPosted || _ui == null) return;   // (the UI thread is at something long: they wait there, not here)
            _turnPosted = true;
            _ui.BeginInvoke(DispatcherPriority.Render, new Action(TakeTurns));
            long until = Stopwatch.GetTimestamp() + (long)(TurnWait * Stopwatch.Frequency);
            var spin = new SpinWait();
            while (_turnPosted && Stopwatch.GetTimestamp() < until) spin.SpinOnce(-1);
        }

        /// <summary>UI thread: does what is owed a turn, one after another, with the simulation held off for all of them.</summary>
        private static void TakeTurns()
        {
            var due = Turns.Take();
            var done = new List<Action>();
            Counted.Ask();
            _turnPosted = false;
            _missedAt = 0;
            try
            {
                foreach (var turn in due)
                {
                    if (TryHold(turn.Reading, out var hold))
                    {
                        using (hold) turn.Work();
                        if (turn.After != null) done.Add(turn.After);
                    }
                    else
                    {
                        Turns.Owe(turn.Work, turn.Reading, turn.After);   // the next piece had begun already: at its end
                    }
                }
            }
            finally
            {
                Counted.Answered();
            }

            foreach (var after in done) after();
        }
    }
}
