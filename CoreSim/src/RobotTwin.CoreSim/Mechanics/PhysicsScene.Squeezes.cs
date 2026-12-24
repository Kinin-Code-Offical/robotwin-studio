using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [sikisan-yigin] A part a little too thick for the gap it is in is pushed from both sides, and neither push is a load: nothing brings it, and nothing needs it borne.
    /// Taken for one (Mechanics/PhysicsScene.HeavyLoads.cs), its contacts gave nothing, and what they asked of each other grew by some kN a substep: a glass rod of 285 g
    /// between a wall and a ramp, 0.35 mm too thick, was held by 205 N and then by 1.4 MN, and flew out. Left soft, each side pushes as its spring does,
    /// m·(2π·<see cref="ContactHertz"/>)² times its overlap, and the part stands in the middle.
    /// <para>
    /// What all that touches a part gives it together is what it really is under: at rest its weight and whatever else presses or pulls it, and in a blow what stops it. Added
    /// up over the parts that lie on one another it is the most there is to be borne between them, and a wedge or a lever makes some times that of it. The two sides of a
    /// squeeze take each other away in it.
    /// </para>
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>How many times what a heap is given altogether one of its contacts may bear and still be carrying it.</summary>
        private const double MostLeverage = 10;

        private bool _heapsFound;
        private int[] _heap = Array.Empty<int>();              // by body: one of those it lies on or under, or itself
        private bool[] _heapTied = Array.Empty<bool>();        // by heap: a joint or a rope is at it, which gives it loads too
        private double[] _heapGiven = Array.Empty<double>();   // and what its parts are given, each by all that touches it, added up (N)
        private Vec3[] _givenPush = Array.Empty<Vec3>(), _givenTurn = Array.Empty<Vec3>();   // by body
        private double[] _givenReach = Array.Empty<double>();

        /// <summary>Whether a unit's load is but a squeeze: far more than its heap is given altogether.</summary>
        private bool ButSqueezed(int u, double load)
        {
            if (!_heapsFound) FindHeaps();
            int h = HeapOf(Moves(_unitA[u]) ? _unitA[u] : _unitB[u]);
            return !_heapTied[h] && (MostLeverage * _heapGiven[h] < load || AgainstBuiltIn(u, load));
        }

        /// <summary>
        /// Whether what stands against a unit's load, on the part it presses, is a face built into that part, which gives (<see cref="BuiltIn"/>). Held without softness from
        /// the one side alone, the part was pushed on into the other till it slipped off, again and again.
        /// </summary>
        private bool AgainstBuiltIn(int u, double load)
        {
            for (int v = 0; v < _unitCount; v++)
            {
                if (v == u) continue;
                double way = _contacts[_unitStart[u]].N.Dot(_contacts[_unitStart[v]].N);   // (each from its B to its A)
                bool same = _unitA[v] == _unitA[u] && Moves(_unitA[u]) || _unitB[v] >= 0 && _unitB[v] == _unitB[u] && Moves(_unitB[u]);
                bool other = _unitB[v] >= 0 && _unitB[v] == _unitA[u] && Moves(_unitA[u]) || _unitB[u] >= 0 && _unitA[v] == _unitB[u] && Moves(_unitB[u]);
                if (!(same && way < -0.5 || other && way > 0.5)) continue;
                double against = 0, built = 0;
                for (int q = _unitStart[v]; q < _unitStart[v] + _unitLength[v]; q++)
                {
                    against += _contacts[q].Pn;
                    built = Math.Max(built, _contacts[q].Began);
                }

                if (built > BuiltIn && against >= 0.5 * load * _h) return true;
            }

            return false;
        }

        private int HeapOf(int body)
        {
            while (_heap[body] != body) body = _heap[body] = _heap[_heap[body]];
            return body;
        }

        /// <summary>The bodies that lie on one another, and what each such heap was given last.</summary>
        private void FindHeaps()
        {
            int count = Bodies.Count;
            _heapsFound = true;
            if (_heap.Length < count)
            {
                int n = 2 * count;
                (_heap, _heapTied, _heapGiven) = (new int[n], new bool[n], new double[n]);
                (_givenPush, _givenTurn, _givenReach) = (new Vec3[n], new Vec3[n], new double[n]);
            }

            for (int i = 0; i < count; i++)
            {
                (_heap[i], _heapTied[i], _heapGiven[i], _givenReach[i]) = (i, false, 0, 0);
                _givenPush[i] = _givenTurn[i] = Vec3.Zero;
            }

            for (int i = 0; i < _contactCount; i++)
            {
                ref var c = ref _contacts[i];
                bool first = Moves(c.SA), second = c.B >= 0 && Moves(c.SB);
                Vec3 rub = c.T1 * c.Pt1 + c.T2 * c.Pt2, push = c.N * c.Pn + rub, turn = c.In.Cross(rub) + c.T1 * c.Pr1 + c.T2 * c.Pr2 + c.N * c.Ps;
                if (first) Give(c.SA, push, c.RA.Cross(push) + turn, c.RA);
                if (second) Give(c.SB, -push, -(c.RB.Cross(push) + turn), c.RB);
                if (!first || !second) continue;
                int a = HeapOf(c.SA), b = HeapOf(c.SB);
                if (a != b) _heap[Math.Max(a, b)] = Math.Min(a, b);
            }

            for (int i = 0; i < count; i++)
            {
                if (!Moves(i)) continue;
                int h = HeapOf(i);
                if (_hung[i]) _heapTied[h] = true;
                double reach = Math.Sqrt(_givenReach[i]);
                _heapGiven[h] += (_givenPush[i].Length + (reach > 1e-9 ? _givenTurn[i].Length / reach : 0)) / _h;
            }

            foreach (var t in Tethers)
            {
                if (!t.Enabled) continue;
                Tie(t.A);
                Tie(t.B);
                foreach (var w in t.Wraps) Tie(w.Body);
            }

            void Give(int body, Vec3 push, Vec3 turn, Vec3 arm)
            {
                _givenPush[body] += push;
                _givenTurn[body] += turn;
                _givenReach[body] = Math.Max(_givenReach[body], arm.LengthSquared);
            }

            void Tie(SceneBody? body)
            {
                int s = TetherSlot(body);
                if (s >= 0 && SolverIndex(s) is var x && Moves(x)) _heapTied[HeapOf(x)] = true;
            }
        }
    }
}
