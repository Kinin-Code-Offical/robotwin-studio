using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [zincir-bellek] What a chain of joints hands from substep to substep is its own: where its passes look first (Mechanics/PhysicsScene.PassStarts.cs), how weak its closing joints were
    /// (Mechanics/PhysicsScene.ChangePoints.cs), which joints were asked together. It went with the list of all chains, and that is made anew whenever another set of joints goes: where two islands
    /// take substeps of their own (Mechanics/PhysicsScene.MultiRate.cs) at every one of their turns, in every step, and where anything anywhere fell asleep or woke. Each had forgotten all of it
    /// each time, and a step lived again by one island (Mechanics/PhysicsScene.LateArcs.cs) began from what the others had left.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        private sealed class ChainMemory
        {
            public readonly PassStart[] Began = { new PassStart(), new PassStart() };   // by pass: the first, the relaxation
            public double[] LastPivot = Array.Empty<double>();
            public int[] Before = Array.Empty<int>();
            public bool[] WasLaid = Array.Empty<bool>();   // the first units of joints found so before: asked together at once
            public SceneBody? Body;   // one of the chain's
            public long Step = -1;   // the last one it went in

            private readonly PassStart[] _begun = { new PassStart(), new PassStart() };
            private double[] _pivots = Array.Empty<double>();
            private int[] _before = Array.Empty<int>();
            private bool[] _laid = Array.Empty<bool>();
            private bool _known;   // whether it was there as the step began

            public void Room(int count)
            {
                if (LastPivot.Length >= count) return;
                Array.Resize(ref LastPivot, count);
                Array.Resize(ref Before, count);
                Array.Resize(ref WasLaid, count);
            }

            public void Forget()
            {
                foreach (var was in Began) (was.Axes, was.Touches, was.Step) = (0, 0, 0);
                Array.Clear(LastPivot, 0, LastPivot.Length);
                Array.Clear(Before, 0, Before.Length);
                Array.Clear(WasLaid, 0, WasLaid.Length);
            }

            /// <summary>[kirbac-geri] As a step begins, for one that is taken back.</summary>
            public void Keep()
            {
                _known = true;
                for (int i = 0; i < 2; i++) _begun[i].Take(Began[i]);
                PassStart.Same(ref _pivots, LastPivot);
                PassStart.Same(ref _before, Before);
                PassStart.Same(ref _laid, WasLaid);
            }

            public void TakeBack()
            {
                if (!_known)
                {
                    Forget();
                    return;
                }

                for (int i = 0; i < 2; i++) Began[i].Take(_begun[i]);
                PassStart.Same(ref LastPivot, _pivots);
                PassStart.Same(ref Before, _before);
                PassStart.Same(ref WasLaid, _laid);
            }
        }

        private readonly Dictionary<long, ChainMemory> _chainMemories = new Dictionary<long, ChainMemory>();
        private readonly List<long> _chainsGone = new List<long>();
        private long _chainStep;

        /// <summary>A step begins: the chains that went in none of the last one's substeps are forgotten, and what the others go by is noted.</summary>
        private void KeepChains()
        {
            _chainsGone.Clear();
            foreach (var (key, memory) in _chainMemories)
            {
                if (memory.Step < _chainStep) _chainsGone.Add(key);
                else if (_stepContacts != null) memory.Keep();
            }

            foreach (long key in _chainsGone) _chainMemories.Remove(key);
            _chainStep++;
        }

        /// <summary>The memory of a chain that has just been laid out: by its joints, in their order, and what they hold.</summary>
        private void Remember(JointChain ch)
        {
            long key = ch.Count;
            SceneBody? one = null;
            for (int i = 0; i < ch.Count; i++)
            {
                int u = ch.Units[i];
                UnitBodies(u, out int p, out int c);
                if (one == null && (Moves(c) ? c : Moves(p) ? p : -1) is var at && at >= 0) one = Bodies[at];
                key = unchecked(((key * 1000003 + UnitJoint(u)) * 1000003 + (u >= 0 ? 16 + _rows[u].Slot : (-u - 1) % 3)) * 1000003 + (p + 2L) * 65537 + c + 2);
            }

            if (!_chainMemories.TryGetValue(key, out var memory)) _chainMemories[key] = memory = new ChainMemory();
            memory.Room(ch.Count);
            (memory.Body, memory.Step, ch.Memory) = (one, _chainStep, memory);
        }
    }
}
