using System.Diagnostics;
using System.Threading;

namespace RobotWin.Studio.Simulation
{
    /// <summary>
    /// [akicilik-olcum] A lock whose holder can see that somebody waits for it. How many wait is a count, not a flag: a message
    /// pumped while the UI thread waits can ask for the gate too, and its turn done cleared the flag with the first still waiting.
    /// The simulation thread saw nobody and took the gate again and again, for up to half a second.
    /// </summary>
    internal sealed class CountedGate
    {
        public readonly object Lock = new object();
        private int _waiting;

        /// <summary>Somebody waits for it.</summary>
        public bool Waited => Volatile.Read(ref _waiting) > 0;

        /// <summary>
        /// [kare-beklemez] Takes the lock if it comes free, and <paramref name="ready"/> under it, within <paramref name="seconds"/>;
        /// false: it did not, and the caller goes on without. It counts as waiting meanwhile, so whoever holds the lock in
        /// pieces ends the one under way.
        /// </summary>
        public bool TryEnter(double seconds, System.Func<bool> ready)
        {
            long until = Stopwatch.GetTimestamp() + (long)(seconds * Stopwatch.Frequency);
            Ask();
            try
            {
                var spin = new SpinWait();
                while (true)
                {
                    if (Monitor.TryEnter(Lock))
                    {
                        bool mine = false;
                        try
                        {
                            mine = ready();
                            if (mine) return true;
                        }
                        finally
                        {
                            if (!mine) Monitor.Exit(Lock);
                        }
                    }

                    // (yielding, never sleeping: the shortest sleep is many times what is waited here)
                    if (Stopwatch.GetTimestamp() >= until) return false;
                    spin.SpinOnce(-1);
                }
            }
            finally
            {
                Answered();
            }
        }

        /// <summary>Counts the caller as waiting until <see cref="Answered"/>: whoever works in pieces starts no new one.</summary>
        public void Ask() => Interlocked.Increment(ref _waiting);

        public void Answered() => Interlocked.Decrement(ref _waiting);

        public void Enter()
        {
            Interlocked.Increment(ref _waiting);
            try
            {
                Monitor.Enter(Lock);
            }
            finally
            {
                Interlocked.Decrement(ref _waiting);
            }
        }
    }
}
