using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [agir-kule] What a light body holds up against a heavy one, the light ones under it hold up too, down to what is not light or does not move. Only the
    /// one right under the load was solved with it (Mechanics/PhysicsScene.ContactStacks.cs); those below counted once they had borne it for a while
    /// (Mechanics/PhysicsScene.HeavyLoads.cs), and until then sank under it: eight crooked boxes under 300 kg sank and came up again without end, borne
    /// at one time and let go at the next, and a load on four posts of two blocks never lay still.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        private int[] _firstOf = new int[16], _nextOf = new int[32];   // by body its units, by unit and side the next one of that body
        private readonly List<(int Unit, int Body, double Load, double Way)> _passes = new List<(int, int, double, double)>();
        private readonly List<int> _under = new List<int>();   // the bodies that hold up what another one passes on to them
        private double[] _unitPasses = new double[16];

        private void PassLoadsOn()
        {
            _passes.Clear();
            _under.Clear();
            if (!(StackRatio > 0)) return;
            double ratio = StackRatio * (1 - 1e-9);
            for (int u = 0; u < _unitCount; u++)
            {
                int a = _unitA[u], b = _unitB[u];
                if (!Moves(a) || !Moves(b) || SolvedWithJoints(a, b)) continue;
                double ma = 1 / _state[a].InvMass, mb = 1 / _state[b].InvMass;
                if (mb >= ratio * ma) _passes.Add((u, a, mb, 1));   // (the normal is from B to A: it pushes A along it)
                else if (ma >= ratio * mb) _passes.Add((u, b, ma, -1));
            }

            if (_passes.Count == 0) return;
            if (_firstOf.Length < Bodies.Count) _firstOf = new int[2 * Bodies.Count];
            if (_unitPasses.Length < _unitCount) _unitPasses = new double[2 * _unitCount];
            if (_nextOf.Length < 2 * _unitCount) _nextOf = new int[4 * _unitCount];
            Array.Clear(_unitPasses, 0, _unitCount);
            for (int u = 0; u < _unitCount; u++)
            {
                _firstOf[_unitA[u]] = -1;
                if (_unitB[u] >= 0) _firstOf[_unitB[u]] = -1;
            }

            for (int u = _unitCount - 1; u >= 0; u--)
            {
                (_nextOf[2 * u], _firstOf[_unitA[u]]) = (_firstOf[_unitA[u]], 2 * u);
                if (_unitB[u] >= 0) (_nextOf[2 * u + 1], _firstOf[_unitB[u]]) = (_firstOf[_unitB[u]], 2 * u + 1);
            }

            for (int i = 0; i < _passes.Count; i++)
            {
                var (u, body, load, way) = _passes[i];
                var push = _contacts[_unitStart[u]].N * way;
                for (int at = _firstOf[body]; at >= 0; at = _nextOf[at])
                {
                    int v = at / 2, side = at % 2, other = side == 0 ? _unitB[v] : _unitA[v];
                    if (v == u || other < 0 || !Moves(other) || _unitPasses[v] >= load || Hung(other) || SolvedWithJoints(body, other)) continue;
                    double along = side == 0 ? -1 : 1;   // how it pushes the other one
                    if (!(push.Dot(_contacts[_unitStart[v]].N * along) > 0.1) || !(load * _state[other].InvMass >= ratio)) continue;
                    _unitPasses[v] = load;
                    _passes.Add((v, other, load, along));
                    if (!_holdsUp[other]) _under.Add(other);
                    _holdsUp[other] = true;
                    _heaviest[other] = Math.Max(_heaviest[other], load);
                }
            }

            if (_under.Count > 0) DropTooMany();
        }

        /// <summary>
        /// What holds up one heavy body, wherever under it, is one stack: each post of a table solved on its own pushed the top out of the others' balance, and nine
        /// piles of boxes under one plate went on sliding a little at hundreds of rounds a step.
        /// </summary>
        private bool JoinUnderOne()
        {
            bool any = false;
            if (_passes.Count == 0) return false;
            Array.Clear(_unitRows, 0, _unitCount);
            for (int u = 0; u < _unitCount; u++) _unitRows[Root(u)] += _unitLength[u];
            foreach (var (u, body, _, way) in _passes)
            {
                int on = way > 0 ? _unitB[u] : _unitA[u];
                if (_holdsUp[on] || Hung(on) || Hung(body)) continue;
                _firstUnit[on] = -1;
            }

            foreach (var (u, body, _, way) in _passes)
            {
                int on = way > 0 ? _unitB[u] : _unitA[u];
                if (_holdsUp[on] || Hung(on) || Hung(body)) continue;
                if (_firstUnit[on] < 0) _firstUnit[on] = u;
                else
                {
                    int one = Root(_firstUnit[on]), other = Root(u), rows = _unitRows[one] + _unitRows[other];
                    if (one == other || rows > MostHeavyPoints) continue;
                    Join(one, other);
                    _unitRows[Root(one)] = rows;
                    any = true;
                }
            }

            return any;
        }

        /// <summary>Where they are more together than one system takes, only those right under the load are solved with it.</summary>
        private void DropTooMany()
        {
            for (int u = 0; u < _unitCount; u++) (_unitParent[u], _unitRows[u]) = (u, 0);
            for (int u = 0; u < _unitCount; u++)
            {
                if (SolvedWithJoints(_unitA[u], _unitB[u])) continue;
                for (int e = 0; e < 2; e++)
                {
                    int x = e == 0 ? _unitA[u] : _unitB[u];
                    if (Moves(x) && _holdsUp[x] && _firstOf[x] / 2 != u) Join(_firstOf[x] / 2, u);
                }
            }

            for (int u = 0; u < _unitCount; u++) _unitRows[Root(u)] += _unitLength[u];
            foreach (int x in _under)
                if (_unitRows[Root(_firstOf[x] / 2)] > MostHeavyPoints) _holdsUp[x] = false;
        }
    }
}
