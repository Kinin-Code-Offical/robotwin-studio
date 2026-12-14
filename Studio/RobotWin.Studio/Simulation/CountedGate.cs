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
