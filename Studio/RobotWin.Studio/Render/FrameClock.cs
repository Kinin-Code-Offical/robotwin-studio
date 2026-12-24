using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Media;
using System.Windows.Threading;

namespace RobotWin.Studio.Render
{
    /// <summary>
    /// [kare-saati] The frames' clock kept fine. When a picture reaches the screen within the refresh it was sent in, WPF holds the
    /// next one back until that refresh is over, 2 to 4 ms, with a timer of the window's (MediaContext.CommitChannelAfterNextVSync).
    /// Windows wakes those on its 15.6 ms grid: at 165 Hz two or three refreshes went by with nothing drawn and the window idle, a
    /// hundred times a minute. The timer's piece of work already waits in the window's queue; here it is let go when its time has
    /// come, by a timer of half a millisecond. Without WPF's timer (another version may name it otherwise) or a fine one of
    /// Windows', the frames go as WPF paces them.
    /// </summary>
    internal sealed class FrameClock : IDisposable
    {
        private const uint HighResolution = 2, AllAccess = 0x1F0003;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateWaitableTimerExW(IntPtr security, string? name, uint flags, uint access);

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWaitableTimer(IntPtr timer, in long due, int period, IntPtr done, IntPtr state, [MarshalAs(UnmanagedType.Bool)] bool resume);

        [DllImport("kernel32.dll")]
        private static extern uint WaitForSingleObject(IntPtr handle, uint ms);

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr handle);

        private readonly Dispatcher _dispatcher;
        private readonly DispatcherTimer _timer;
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private readonly object _gate = new object();
        private DispatcherOperation? _waiting;
        private long _due;
        private volatile bool _stop;

        private FrameClock(DispatcherTimer timer, IntPtr clock)
        {
            _dispatcher = timer.Dispatcher;
            _timer = timer;
            _dispatcher.Hooks.OperationPosted += Posted;
            new Thread(() => Loop(clock)) { IsBackground = true, Name = "RobotWin frame clock", Priority = ThreadPriority.AboveNormal }.Start();
        }

        /// <summary>WPF's timer to the end of the refresh on this thread; null when this version of WPF keeps none by that name.</summary>
        internal static DispatcherTimer? RefreshTimer()
        {
            var type = typeof(CompositionTarget).Assembly.GetType("System.Windows.Media.MediaContext");
            var context = type?.GetProperty("CurrentMediaContext", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null);
            return type?.GetField("_estimatedNextVSyncTimer", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(context) as DispatcherTimer;
        }

        /// <summary>Keeps this thread's frames to the clock; null when it cannot (see above).</summary>
        public static FrameClock? Start()
        {
            if (RefreshTimer() is not { } timer) return null;
            Simulation.SimThread.OnlyDraws(timer);
            return Keep(timer);
        }

        /// <summary>Lets a timer of the window's come when it is due instead of at the next step of Windows' own grid.</summary>
        internal static FrameClock? Keep(DispatcherTimer timer)
        {
            var clock = CreateWaitableTimerExW(IntPtr.Zero, null, HighResolution, AllAccess);   // Windows 10 1803 and later
            return clock == IntPtr.Zero ? null : new FrameClock(timer, clock);
        }

        /// <summary>A piece of work came into the window's queue: the first to wait there after the timer was started is the timer's.</summary>
        private void Posted(object sender, DispatcherHookEventArgs e)
        {
            var work = e.Operation;
            if (work.Priority != DispatcherPriority.Inactive || !_timer.IsEnabled || !_dispatcher.CheckAccess()) return;
            lock (_gate)
            {
                if (_waiting is { Status: DispatcherOperationStatus.Pending }) return;   // the timer's is there: this one is another timer's
                _waiting = work;
                _due = Stopwatch.GetTimestamp() + (long)(_timer.Interval.TotalSeconds * Stopwatch.Frequency);
            }

            _wake.Set();
        }

        private void Loop(IntPtr clock)
        {
            while (true)
            {
                _wake.WaitOne();
                if (_stop) break;
                DispatcherOperation? work;
                long due;
                lock (_gate) (work, due) = (_waiting, _due);
                while (!_stop)
                {
                    // Windows counts a wait from its last clock step, so it can come up to half a millisecond early: what is left is waited again
                    long left = (long)((due - Stopwatch.GetTimestamp()) * 1e7 / Stopwatch.Frequency);   // in 100 ns, as Windows counts
                    if (left <= 0 || !SetWaitableTimer(clock, -left, 0, IntPtr.Zero, IntPtr.Zero, false) || WaitForSingleObject(clock, 50) != 0) break;
                }

                if (work is { Status: DispatcherOperationStatus.Pending }) work.Priority = DispatcherPriority.Render;   // as the window's timer does when it comes
            }

            CloseHandle(clock);
        }

        public void Dispose()
        {
            _dispatcher.Hooks.OperationPosted -= Posted;
            _stop = true;
            _wake.Set();
        }
    }
}
