using System;
using System.Collections.Generic;
using System.Threading;

namespace RobotWin.Studio.Simulation
{
    /// <summary>
    /// [kare-beklemez] What could not have the simulation's gate in the time it could wait, and is owed a turn at the end of the
    /// piece under way: a frame's reading of the run, a panel's figures. Each is owed once however often it asked; one that got
    /// its turn by itself meanwhile is no longer owed any.
    /// </summary>
    internal sealed class OwedTurns
    {
        /// <summary>One turn: what is done with the gate (only looking, if <see cref="Reading"/>), and what follows once the simulation runs again.</summary>
        internal readonly struct Turn
        {
            public Turn(Action work, bool reading, Action? after)
            {
                Work = work;
                Reading = reading;
                After = after;
            }

            public readonly Action Work;
            public readonly bool Reading;
            public readonly Action? After;
        }

        private readonly List<Turn> _owed = new List<Turn>();
        private int _count;

        public bool Any => Volatile.Read(ref _count) > 0;

        /// <summary>All of them only look at the run.</summary>
        public bool OnlyReading
        {
            get
            {
                lock (_owed) return _owed.TrueForAll(t => t.Reading);
            }
        }

        public void Owe(Action work, bool reading, Action? after = null)
        {
            lock (_owed)
            {
                _owed.RemoveAll(t => t.Work == work);
                _owed.Add(new Turn(work, reading, after));
                Volatile.Write(ref _count, _owed.Count);
            }
        }

        public void Paid(Action work)
        {
            if (!Any) return;
            lock (_owed)
            {
                _owed.RemoveAll(t => t.Work == work);
                Volatile.Write(ref _count, _owed.Count);
            }
        }

        /// <summary>What is owed, in the order asked, and owed no more.</summary>
        public Turn[] Take()
        {
            lock (_owed)
            {
                var due = _owed.ToArray();
                _owed.Clear();
                Volatile.Write(ref _count, 0);
                return due;
            }
        }
    }
}
