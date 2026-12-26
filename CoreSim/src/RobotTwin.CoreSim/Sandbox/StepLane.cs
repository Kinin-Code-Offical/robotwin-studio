using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [uc-serit] A thread of its own for a part of the step that runs beside the caller (the bodies, the ropes): a thousand jobs of
    /// half a millisecond a second. It stays awake between them: taken from the thread pool, such short jobs were put on a hybrid
    /// processor's efficiency cores nine times in ten (a third dearer), and each waited to be woken. Lanes are lent
    /// (<see cref="Take"/>, <see cref="Wait"/> gives back) and end by themselves when nobody has asked for a while.
    /// A thread that stays awake is only of use while cores are to spare: with many worlds in one process (a server's sessions, an
    /// experiment's runs) no more than <see cref="Most"/> are out at a time, and whoever finds none <see cref="Free"/> does the part itself.
    /// [baslamamis-is] And on a computer busy with other programs a lane's thread can be off its core just as its job comes: whoever
    /// waits for a job nobody has begun does it, instead of waiting until the thread has its turn again (it took up to a quarter of a vertical axis's time).
    /// </summary>
    internal sealed class StepLane
    {
        private static readonly Stack<StepLane> Idle = new Stack<StepLane>();
        private static readonly long SpinTicks = Stopwatch.Frequency / 500;   // 2 ms, as the work teams' threads

        /// <summary>The most out at a time: three for one world (the bodies, the ropes and those after the bodies), a quarter of the processors on a large computer.</summary>
        internal static readonly int Most = Math.Max(3, Environment.ProcessorCount / 4);

        private static int _lent;

        /// <summary>Whether another may be asked for.</summary>
        public static bool Free => Volatile.Read(ref _lent) < Most;

        private readonly object _sleep = new object();
        private Action? _job;
        private ExceptionDispatchInfo? _error;
        private volatile bool _under;   // a job is under way (or waits to be begun)
        private int _open;              // 1: it waits to be begun; whoever makes it 0 does it, the lane's thread or whoever waits for it
        private bool _live;             // under _sleep: its thread runs
        private Thread? _thread;
        private ThreadPriority _priority;

        /// <summary>Runs <paramref name="job"/> on a lane; <see cref="Wait"/> must follow, once.</summary>
        public static StepLane Take(Action job)
        {
            Interlocked.Increment(ref _lent);
            StepLane? lane = null;
            lock (Idle)
                if (Idle.Count > 0) lane = Idle.Pop();
            lane ??= new StepLane();
            lane.Begin(job);
            return lane;
        }

        /// <summary>
        /// The same with the job left until it is waited for and done there: as late as a lane can ever be. What a job reads of what goes on
        /// beside it then shows at every run (the tests').
        /// </summary>
        public static StepLane Keep(Action job)
        {
            Interlocked.Increment(ref _lent);
            return new StepLane { _job = job, _under = true, _open = 1 };
        }

        private void Begin(Action job)
        {
            _error = null;
            _job = job;
            var priority = Thread.CurrentThread.Priority;   // as urgent as the run it works for, no more
            _under = true;
            Volatile.Write(ref _open, 1);
            lock (_sleep)
            {
                bool other = priority != _priority;
                _priority = priority;
                if (_live)
                {
                    if (other) _thread!.Priority = priority;   // (it does not end while this is held)
                    Monitor.Pulse(_sleep);
                    return;
                }

                _live = true;
            }

            _thread = new Thread(Loop) { IsBackground = true, Name = "RobotWin step lane", Priority = priority };
            _thread.Start();
        }

        /// <summary>How many jobs of the process were done by whoever waited for them, their thread not having begun (tests, measurements).</summary>
        internal static long Stolen;

        /// <summary>Whether the job has ended.</summary>
        public bool Done => !_under;

        private bool Begins() => Volatile.Read(ref _open) == 1 && Interlocked.Exchange(ref _open, 0) == 1;

        /// <summary>[cip-onde] Takes the job back when nobody has begun it: it is not done at all, and the lane is given back. False: it has begun, <see cref="Wait"/> must follow.</summary>
        public bool Withdraw()
        {
            if (!Begins()) return false;
            _under = false;
            GiveBack();
            return true;
        }

        /// <summary>Waits for the job, or does it if nobody has begun it; the lane is not given back.</summary>
        public void Join()
        {
            if (Begins())
            {
                Interlocked.Increment(ref Stolen);
                Do();
                return;
            }

            for (int turns = 1; _under; turns++)   // (a step ends within a millisecond or so: never sleeps)
            {
                Thread.SpinWait(20);
                if (turns % 64 == 0) Thread.Yield();
            }
        }

        /// <summary>Waits for the job, gives the lane back and throws what the job threw.</summary>
        public void Wait()
        {
            Join();
            var error = _error;
            _error = null;
            GiveBack();
            error?.Throw();
        }

        private void GiveBack()
        {
            _job = null;
            lock (Idle) Idle.Push(this);
            Interlocked.Decrement(ref _lent);
        }

        private void Loop()
        {
            Host.FastCores.Prefer();
            while (true)
            {
                long since = Stopwatch.GetTimestamp();
                int turns = 0;
                while (!Begins())
                {
                    if (Stopwatch.GetTimestamp() - since < SpinTicks)
                    {
                        Thread.SpinWait(20);
                        if (++turns % 64 == 0) Thread.Yield();
                        continue;
                    }

                    lock (_sleep)
                    {
                        if (Volatile.Read(ref _open) == 1 || Monitor.Wait(_sleep, 5000) || Volatile.Read(ref _open) == 1) continue;
                        _live = false;   // nobody has asked for five seconds
                        _thread = null;
                        return;
                    }
                }

                Do();
            }
        }

        private void Do()
        {
            try
            {
                _job!();
            }
            catch (Exception ex)
            {
                _error = ExceptionDispatchInfo.Capture(ex);
            }

            _under = false;
        }
    }
}
