using System;
using System.Diagnostics;
using System.Threading;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [api-tempo] The clock the steps asked with a pace keep to (1: the wall clock, 2: twice as fast). Calls that follow one
    /// another keep one clock: each counted from its own start, so the time between two calls and the rounding of a sleep (15 ms
    /// on Windows) were lost every time, and a bridge that asked for 20 ms at a time ran at 0.64 of the wall clock. What a run
    /// cannot keep up with, and a caller that stays away, is owed for <see cref="Owed"/> seconds at most.
    /// </summary>
    internal sealed class PaceClock
    {
        public const double Owed = 0.25;

        private readonly Func<double> _now;
        private readonly Action<double> _sleep;
        private readonly WeakReference<object?> _run = new WeakReference<object?>(null);
        private double _pace, _time, _due;

        public PaceClock() : this(() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency, s => Thread.Sleep(TimeSpan.FromSeconds(s)))
        {
        }

        internal PaceClock(Func<double> now, Action<double> sleep) => (_now, _sleep) = (now, sleep);

        /// <summary>Steps of <paramref name="run"/>, now at <paramref name="time"/>, are asked: the clock goes on when they follow the last ones, or starts here.</summary>
        public void Begin(object run, double time, double pace)
        {
            double now = _now();
            if (_run.TryGetTarget(out var last) && ReferenceEquals(last, run) && _pace == pace && Math.Abs(time - _time) < 1e-9 && now - _due <= Owed) return;
            _run.SetTarget(run);
            (_pace, _time, _due) = (pace, time, now);
        }

        /// <summary>The run went on by <paramref name="covered"/> seconds, to <paramref name="time"/>: waits until the clock is there.</summary>
        public void Wait(double covered, double time)
        {
            _due += covered / _pace;
            _time = time;
            double ahead = _due - _now();
            if (ahead > 0.0005) _sleep(ahead);
            else if (ahead < -Owed) _due -= ahead + Owed;
        }
    }
}
