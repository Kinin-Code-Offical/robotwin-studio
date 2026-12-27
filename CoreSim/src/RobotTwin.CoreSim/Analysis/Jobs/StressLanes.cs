using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Analysis.Numerics;

namespace RobotTwin.CoreSim.Analysis.Jobs
{
    /// <summary>
    /// [render-serit] A run's parts solved beside one another. One alone has every core at work while its walls are asked for and its stiffness is
    /// factored, and leaves most of them idle in between: a car's took 5 of 24. What a part's stress comes out as does not hang on what is solved
    /// beside it, to the last bit. The factors standing at the same time take no more memory than the largest one alone may, and they are made one after
    /// another, each on all the cores.
    /// </summary>
    internal sealed class StressLanes
    {
        /// <summary>The cores a lane is worth having for, and the most of them: each holds a part's mesh and its instants besides its factor.</summary>
        private const int CoresEach = 4, Most = 4;

        private readonly object _gate = new object(), _making = new object();
        private readonly long _room;
        private long _taken;

        /// <param name="room">The entries the factors standing at the same time may have (0: as many as one alone may).</param>
        public StressLanes(long room = 0) => _room = room > 0 ? room : NestedCholesky.MaxEntries;

        /// <summary>How many parts go beside one another on this many cores.</summary>
        public static int For(int cores) => Math.Max(1, Math.Min(Most, (cores > 0 ? cores : Environment.ProcessorCount) / CoresEach));

        /// <summary>The most entries that stood at the same time.</summary>
        internal long Fullest { get; private set; }

        /// <summary>What one lane's parts hold: given back when they are solved.</summary>
        internal sealed class Lane
        {
            private readonly StressLanes _all;
            private long _held;

            internal Lane(StressLanes all) => _all = all;

            /// <summary>
            /// Makes a factor of <paramref name="entries"/> when there is room for it. A lane that holds one already does not wait for its next (two of
            /// them would for each other), so there is always one that goes on.
            /// </summary>
            public bool Factor(long entries, Func<bool> make, CancellationToken cancel)
            {
                lock (_all._gate)
                {
                    while (_held == 0 && _all._taken > 0 && _all._taken + entries > _all._room)
                    {
                        Monitor.Wait(_all._gate, 50);
                        cancel.ThrowIfCancellationRequested();
                    }

                    _held += entries;
                    _all._taken += entries;
                    _all.Fullest = Math.Max(_all.Fullest, _all._taken);
                }

                lock (_all._making) return make();
            }

            internal void Back()
            {
                lock (_all._gate)
                {
                    _all._taken -= _held;
                    _held = 0;
                    Monitor.PulseAll(_all._gate);
                }
            }
        }

        /// <summary>
        /// Every one of <paramref name="turns"/> once, on <paramref name="lanes"/> of them at a time, begun in their order. The first that fails stops the
        /// others and comes out as itself.
        /// </summary>
        public void Run(IReadOnlyList<Action<Lane, CancellationToken>> turns, int lanes, CancellationToken cancel)
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            var failed = new Exception?[turns.Count];
            int next = -1;
            void Go()
            {
                for (int k; !stop.IsCancellationRequested && (k = Interlocked.Increment(ref next)) < turns.Count;)
                {
                    var lane = new Lane(this);
                    try
                    {
                        turns[k](lane, stop.Token);
                    }
                    catch (Exception ex)
                    {
                        failed[k] = ex;
                        stop.Cancel();
                    }
                    finally
                    {
                        lane.Back();
                    }
                }
            }

            lanes = Math.Min(lanes, turns.Count);
            // a lane waits for room and for the others' factors: threads of their own, not the pool's
            var others = Enumerable.Range(1, Math.Max(0, lanes - 1)).Select(_ => Task.Factory.StartNew(Go, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
            Go();
            Task.WaitAll(others);
            var first = failed.FirstOrDefault(e => e != null && !(e is OperationCanceledException)) ?? failed.FirstOrDefault(e => e != null);
            if (first != null) ExceptionDispatchInfo.Capture(first).Throw();
            cancel.ThrowIfCancellationRequested();   // [iptal-serit] stopped before a turn could say so: the rest of them never ran
        }
    }
}
