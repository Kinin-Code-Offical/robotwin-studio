using System;
using System.Diagnostics;
using System.Threading;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [perf] A team of worker threads that stays awake between the passes of a solver step. A pass over a few thousand
    /// particles takes tens of microseconds; handing each one to the thread pool woke its threads again every time,
    /// which cost about as much as the pass (a liquid substep makes a dozen of them). The workers here spin for a
    /// moment after a pass and pick up the next one at once, then sleep when the solver stops handing out work.
    /// Work is taken in chunks from a shared counter, so slower cores (efficiency cores) simply take fewer chunks.
    /// One caller at a time: a second caller (another thread, or a pass inside a pass) is told to do it another way.
    /// [split] The circuit's independent parts and a big scene's Unos go through it too, every slice: a job of 26 items of
    /// 4 µs costs ~14 µs here, ~40 µs through Parallel.For.
    /// </summary>
    public sealed class WorkTeam
    {
        /// <summary>
        /// The process's team: a worker for every core but the caller's own, at most <see cref="MostWorkers"/>
        /// (ROBOTWIN_WORKERS sets how many, for measuring).
        /// </summary>
        public static readonly WorkTeam Shared = new WorkTeam(DefaultWorkers());

        /// <summary>
        /// [per-alt] The most workers the team takes. A solver's passes are tens of microseconds: past eight threads their
        /// chunks are too small to share, and the idle ones spin through their 2 ms (on a hybrid CPU, 8 performance and 16
        /// efficiency cores, taking the power the busy ones would turbo with). Measured headless, 2 s of each: the shell box
        /// 6.6–6.9× real time with 23 workers, 7.5–7.7× with 4 to 7; the underwater robot and the terrain course the same
        /// within their noise (1.3–1.9×, 2.2–2.8×).
        /// </summary>
        public const int MostWorkers = 7;

        private static int DefaultWorkers()
        {
            var set = Environment.GetEnvironmentVariable("ROBOTWIN_WORKERS");
            return int.TryParse(set, out int n) && n >= 0 ? n : Math.Min(MostWorkers, Environment.ProcessorCount - 1);
        }

        private static readonly System.Collections.Generic.Dictionary<int, WorkTeam> Teams = new System.Collections.Generic.Dictionary<int, WorkTeam>();

        /// <summary>[sivi-hiz] A team of <paramref name="cores"/> threads with the caller, for passes of milliseconds (a render's): one a size, kept.</summary>
        public static WorkTeam Wide(int cores)
        {
            int workers = Math.Max(1, Math.Min(cores, Environment.ProcessorCount)) - 1;
            lock (Teams)
            {
                if (!Teams.TryGetValue(workers, out var team)) Teams[workers] = team = new WorkTeam(workers);
                return team;
            }
        }

        /// <summary>How long a worker waits for the next pass before it sleeps.</summary>
        private static readonly long SpinTicks = Stopwatch.Frequency / 500;   // 2 ms

        /// <summary>A pass, published whole: a worker reads its number, work and size together.</summary>
        private sealed class Pass
        {
            public Pass(int number, Action<int, int> body, int count, int chunk)
            {
                Number = number;
                Body = body;
                Count = count;
                Chunk = chunk;
            }

            public readonly int Number;
            public readonly Action<int, int> Body;
            public readonly int Count, Chunk;
        }

        private readonly int _workers;
        private Thread[]? _threads;
        private int _busy;   // 1 while a caller runs a pass
        private readonly object _free = new object();   // pulsed when a pass ends, for callers waiting their turn
        private int _waiting;

        /// <summary>Whether this thread is inside a pass's body (the caller's or a worker's): a job it starts cannot wait for the team.</summary>
        [ThreadStatic] private static bool _inPass;
        private readonly object _sleep = new object();   // sleeping workers wait on this
        private Pass? _current;

        // Chunks are taken through _ticket: the pass number in the high half, the next index in the low half, so a
        // worker still finishing an earlier pass can never take a chunk of this one.
        private long _ticket;
        private int _number;
        private int _done;
        private Exception? _error;

        private WorkTeam(int workers)
        {
            _workers = Math.Max(0, workers);
        }

        /// <summary>Workers besides the caller.</summary>
        public int Workers => _workers;

        /// <summary>
        /// Runs <paramref name="body"/>(from, to) over [0, <paramref name="count"/>) in chunks of
        /// <paramref name="chunk"/>, on the caller's thread and the team's. False (nothing run) when the team is busy
        /// (another thread, or this pass's own body asking) or there is no one to share with.
        /// </summary>
        public bool TryRun(int count, int chunk, Action<int, int> body)
        {
            if (_workers == 0 || Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return false;
            try
            {
                if (count <= 0) return true;
                EnsureThreads();
                _error = null;
                Volatile.Write(ref _done, 0);
                _number = unchecked(_number + 1);
                if (_number == 0) _number = 1;   // 0 is "no pass yet"
                var pass = new Pass(_number, body, count, Math.Max(1, chunk));
                Volatile.Write(ref _current, pass);
                lock (_sleep)
                {
                    Volatile.Write(ref _ticket, (long)pass.Number << 32);
                    Monitor.PulseAll(_sleep);
                }

                Work(pass);
                var backoff = new Backoff();
                while (Volatile.Read(ref _done) < count) backoff.Pause();
                if (_error != null) throw new AggregateException(_error);
                return true;
            }
            finally
            {
                Volatile.Write(ref _busy, 0);
                if (Volatile.Read(ref _waiting) > 0)
                    lock (_free) Monitor.PulseAll(_free);
            }
        }

        /// <summary>
        /// [per-takim] <see cref="TryRun"/>, waiting its turn while another thread's pass runs (two flow boxes at once take
        /// the team in turns instead of the second going to the thread pool); false at once when there is no team or this
        /// thread is inside a pass (it would wait for itself), and the caller runs the job on its own.
        /// </summary>
        public bool RunOrWait(int count, int chunk, Action<int, int> body)
        {
            if (_workers == 0 || _inPass) return false;
            while (!TryRun(count, chunk, body))
            {
                Interlocked.Increment(ref _waiting);
                try
                {
                    lock (_free)
                        if (Volatile.Read(ref _busy) != 0) Monitor.Wait(_free, 1);   // the millisecond covers a pulse just missed
                }
                finally
                {
                    Interlocked.Decrement(ref _waiting);
                }
            }

            return true;
        }

        /// <summary>
        /// [split] <paramref name="body"/>(i) for every i in [0, <paramref name="count"/>), one at a time as threads take
        /// them, on the shared team (waiting its turn while another thread's pass runs); in order on the caller's thread
        /// for a job started from inside an item, or with no team. The first exception is rethrown as it was.
        /// </summary>
        /// <summary>
        /// [yan-yana] The team this thread's jobs go to in place of the shared one (null: the shared one). A step that runs
        /// beside another (a world's bodies beside its circuit) has a team of its own: on the shared one each waited for the
        /// other's pass to end, a millisecond at a time.
        /// </summary>
        [ThreadStatic]
        private static WorkTeam? _mine;

        public static WorkTeam? Mine
        {
            get => _mine;
            set => _mine = value;
        }

        /// <summary>The workers this thread's jobs go to besides itself: 0 where there is no one to share with.</summary>
        internal static int Hands => (_mine ?? Shared).Workers;

        public static void Each(int count, Action<int> body)
        {
            bool shared;
            try
            {
                shared = count > 1 && (_mine ?? Shared).RunOrWait(count, 1, (from, to) =>
                {
                    for (int i = from; i < to; i++) body(i);
                });
            }
            catch (AggregateException ex) when (ex.InnerExceptions.Count == 1)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerExceptions[0]).Throw();
                throw;
            }

            if (shared) return;
            for (int i = 0; i < count; i++) body(i);
        }

        /// <summary>
        /// <paramref name="body"/>(i) for every i in [0, <paramref name="count"/>), <paramref name="chunk"/> at a time,
        /// on the shared team (waiting its turn when another thread has it), or on the thread pool from inside a pass.
        /// </summary>
        public static void For(int count, int chunk, Action<int> body)
        {
            if ((_mine ?? Shared).RunOrWait(count, chunk, (from, to) =>
                {
                    for (int i = from; i < to; i++) body(i);
                }))
                return;
            System.Threading.Tasks.Parallel.For(0, count, body);
        }

        /// <summary>
        /// Takes chunks of <paramref name="pass"/> until there are none left. [perf] A chunk is taken with one atomic add on
        /// the ticket, which never fails: 24 threads racing a compare-exchange for 50 chunks retried each other's turns, and
        /// an empty pass cost ~10 µs. The add returns which pass the ticket was in: a worker that is late (its pass is over
        /// and the next has been published) has taken a chunk of the next pass and does it with that pass's work, which was
        /// published before its ticket and cannot end before this chunk is done.
        /// </summary>
        private void Work(Pass pass)
        {
            while (true)
            {
                int add = pass.Chunk;   // the range taken is what was added, whichever pass it lands in
                long t = Interlocked.Add(ref _ticket, add) - add;
                int number = (int)(t >> 32);
                if (number != pass.Number)
                {
                    if (Volatile.Read(ref _current) is not { } next || next.Number != number) return;
                    pass = next;
                }

                int from = (int)(t & 0xFFFFFFFF);
                if (from >= pass.Count) return;
                int to = (int)Math.Min(pass.Count, (long)from + add);
                bool was = _inPass;
                _inPass = true;
                try
                {
                    pass.Body(from, to);
                }
                catch (Exception ex)
                {
                    Interlocked.CompareExchange(ref _error, ex, null);
                }
                finally
                {
                    _inPass = was;
                    Interlocked.Add(ref _done, to - from);
                }
            }
        }

        /// <summary>A short busy wait that grows, then gives the core to any thread that wants it (never sleeps).</summary>
        private struct Backoff
        {
#if NET5_0_OR_GREATER
            private SpinWait _spin;

            public void Pause() => _spin.SpinOnce(-1);   // .NET's own back-off, without its Sleep(1)
#else
            private int _n;

            public void Pause()
            {
                if (_n < 6) Thread.SpinWait(4 << _n++);
                else Thread.Yield();
            }
#endif
        }

        private void EnsureThreads()
        {
            if (_threads != null) return;
            _threads = new Thread[_workers];
            for (int i = 0; i < _workers; i++)
            {
                _threads[i] = new Thread(Loop) { IsBackground = true, Name = "RobotWin solver worker " + (i + 1) };
                _threads[i].Start();
            }
        }

        private void Loop()
        {
            int seen = 0;
            while (true)
            {
                // Wait for the next pass: spin a moment (the solver's next pass is usually microseconds away), then sleep.
                long start = Stopwatch.GetTimestamp();
                var backoff = new Backoff();
                int now;
                while ((now = (int)(Volatile.Read(ref _ticket) >> 32)) == seen)
                {
                    if (Stopwatch.GetTimestamp() - start < SpinTicks)
                    {
                        backoff.Pause();
                        continue;
                    }

                    lock (_sleep)
                    {
                        while ((int)(Volatile.Read(ref _ticket) >> 32) == seen) Monitor.Wait(_sleep);
                    }
                }

                seen = now;
                // The pass the ticket names (a newer one may already be published: the ticket will name it next).
                if (Volatile.Read(ref _current) is { } pass && pass.Number == now) Work(pass);
            }
        }
    }
}
