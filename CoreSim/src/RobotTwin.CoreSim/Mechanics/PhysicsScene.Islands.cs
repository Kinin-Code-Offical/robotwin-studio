using System;
using System.Diagnostics;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [islands] The constraints in islands: bodies that move are joined by every contact, joint row, joint point and
    /// coupling between them (a body that does not move, static, kinematic or asleep, joins nothing: it takes no impulse);
    /// each island's constraints are solved on their own, side by side on the cores, in the order they have in the whole
    /// list. Islands share no moving body: the result is the same bit for bit, side by side or one after the other, on one
    /// core or many. Twenty-five robots on one floor are twenty-five islands. Each island's passes end when it has settled.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        private int[] _islandParent = Array.Empty<int>();
        private int[] _islandOfRoot = Array.Empty<int>();
        private int _islandCount;

        // each island's constraints by index, in order: island k's are [Start[k], Start[k + 1]) of Index
        private int[] _islContactStart = Array.Empty<int>(), _islContactIndex = Array.Empty<int>();
        private int[] _islRowStart = Array.Empty<int>(), _islRowIndex = Array.Empty<int>();

        /// <summary>
        /// [solver] The rows in the order SolveJoints takes them, all of them and each island's (in its range of
        /// <see cref="_islRowStart"/>): friction and limits, then the drives, then the equality rows, each kind in the list's
        /// own order. One pass over them does what three scans skipping two thirds did, in the same order.
        /// </summary>
        private int[] _rowPassAll = Array.Empty<int>(), _islRowPassIndex = Array.Empty<int>(), _scratchRowPass = Array.Empty<int>();
        private int[] _islPointStart = Array.Empty<int>(), _islPointIndex = Array.Empty<int>();
        private int[] _islCouplingStart = Array.Empty<int>(), _islCouplingIndex = Array.Empty<int>();
        private int[] _islBodyStart = Array.Empty<int>(), _islBodyIndex = Array.Empty<int>();   // [ada-oturma] and the bodies they move
        private int[] _islandOrder = Array.Empty<int>();   // heaviest first, for the cores

        // side by side or one after the other, whichever the last measurement found cheaper (the result is the same)
        private const int IslandMeasureSubsteps = 64, IslandRemeasureEvery = 2048, IslandSettleSubsteps = 256;
        private long _islandSubsteps;
        private double _islandCostInTurn = double.NaN, _islandCostSideBySide = double.NaN;
        private double _islandMeasured;
        private int _islandMeasuredCount;
        private bool _islandMeasuringSideBySide;

        /// <summary>[islands] Tests: always (true) or never (false) side by side, instead of by measurement.</summary>
        internal bool? ForceIslandsSideBySide { get; set; }

        /// <summary>[islands] How many islands the last substep solved, and whether side by side.</summary>
        public int IslandCount => _islandCount;

        public bool IslandsSideBySide { get; private set; }

        private bool Moves(int slot) => slot >= 0 && _state[slot].InvMass > 0;

        private int IslandRoot(int x)
        {
            var p = _islandParent;
            while (p[x] != x)
            {
                p[x] = p[p[x]];
                x = p[x];
            }

            return x;
        }

        private void JoinIslands(int a, int b)
        {
            if (!Moves(a) || !Moves(b)) return;
            a = IslandRoot(a);
            b = IslandRoot(b);
            if (a != b) _islandParent[Math.Max(a, b)] = Math.Min(a, b);
        }

        /// <summary>The island of a constraint on these slots: that of its first moving body; -1 when none moves.</summary>
        private int IslandOf(int a, int b, int c = -1, int d = -1)
        {
            int s = Moves(a) ? a : Moves(b) ? b : Moves(c) ? c : Moves(d) ? d : -1;
            if (s < 0) return -1;
            int root = IslandRoot(s);
            if (_islandOfRoot[root] < 0) _islandOfRoot[root] = _islandCount++;
            return _islandOfRoot[root];
        }

        /// <summary>After the contacts, joints and couplings of the substep are prepared: the islands and their constraints.</summary>
        private void BuildIslands()
        {
            FoldGround();   // [defter-ada] what was booked since the last islands, by their numbers (Mechanics/PhysicsScene.Momentum.cs)
            // [cekirdek-sayisi] (whether there are cores to share them or not, and however few they are: a blow is settled with the
            // island it falls on, and an island's passes end when it has settled, so what the islands are is part of the result)
            int slots = Bodies.Count;
            if (_islandParent.Length < slots)
            {
                _islandParent = new int[slots * 2];
                _islandOfRoot = new int[slots * 2];
            }

            for (int i = 0; i < slots; i++)
            {
                _islandParent[i] = i;
                _islandOfRoot[i] = -1;
            }

            for (int i = 0; i < _contactCount; i++) JoinIslands(_contacts[i].SA, _contacts[i].SB);
            for (int i = 0; i < _rowCount; i++) JoinIslands(_rows[i].P, _rows[i].C);
            for (int i = 0; i < _pointCount; i++) JoinIslands(_points[i].P, _points[i].C);
            for (int i = 0; i < _couplingCount; i++)
            {
                ref var r = ref _couplingRows[i];
                if (r.Count > 1) JoinIslands(r.B0, r.B1);
                if (r.Count > 2) JoinIslands(r.B0, r.B2);
                if (r.Count > 3) JoinIslands(r.B0, r.B3);
            }

            JoinRopes();   // [ip-darbe] a wrapped tether's ends and every part it wraps
            _islandCount = 0;
            // islands numbered as their constraints first come; a constraint on nothing that moves goes to island 0
            var contactIsland = Scratch(ref _scratchContactIsland, _contactCount);
            for (int i = 0; i < _contactCount; i++) contactIsland[i] = IslandOf(_contacts[i].SA, _contacts[i].SB);
            var rowIsland = Scratch(ref _scratchRowIsland, _rowCount);
            for (int i = 0; i < _rowCount; i++) rowIsland[i] = IslandOf(_rows[i].P, _rows[i].C);
            var pointIsland = Scratch(ref _scratchPointIsland, _pointCount);
            for (int i = 0; i < _pointCount; i++) pointIsland[i] = IslandOf(_points[i].P, _points[i].C);
            var couplingIsland = Scratch(ref _scratchCouplingIsland, _couplingCount);
            for (int i = 0; i < _couplingCount; i++)
            {
                ref var r = ref _couplingRows[i];
                couplingIsland[i] = IslandOf(r.B0, r.Count > 1 ? r.B1 : -1, r.Count > 2 ? r.B2 : -1, r.Count > 3 ? r.B3 : -1);
            }

            NumberRopes();
            if (_islandCount == 0) _islandCount = 1;
            Grow(ref _passed, slots);
            BookByIsland();   // [defter-ada]
            Group(contactIsland, _contactCount, ref _islContactStart, ref _islContactIndex);
            Group(rowIsland, _rowCount, ref _islRowStart, ref _islRowIndex);
            OrderRowsByPass();
            Group(pointIsland, _pointCount, ref _islPointStart, ref _islPointIndex);
            Group(couplingIsland, _couplingCount, ref _islCouplingStart, ref _islCouplingIndex);
            var bodyIsland = Scratch(ref _scratchBodyIsland, 2 * slots);
            int moving = 0;
            for (int i = 0; i < slots; i++)
            {
                if (!Moves(i)) continue;
                int k = _islandOfRoot[IslandRoot(i)];
                if (k < 0) continue;
                bodyIsland[moving] = k;
                bodyIsland[slots + moving++] = i;
            }

            Group(bodyIsland, moving, ref _islBodyStart, ref _islBodyIndex);
            for (int t = 0; t < moving; t++) _islBodyIndex[t] = bodyIsland[slots + _islBodyIndex[t]];

            if (_islandOrder.Length < _islandCount) _islandOrder = new int[_islandCount * 2];
            for (int k = 0; k < _islandCount; k++) _islandOrder[k] = k;
            Array.Sort(_islandOrder, 0, _islandCount, _islandComparer ??= new Heavier(this));
        }

        /// <summary>[solver] Lines the rows up in SolveJoints' order (see <see cref="_rowPassAll"/>), and each island's.</summary>
        private void OrderRowsByPass()
        {
            var pass = Scratch(ref _scratchRowPass, _rowCount);
            for (int i = 0; i < _rowCount; i++)
            {
                ref var r = ref _rows[i];
                pass[i] = r.Type == RowType.Equality ? 2 : IsDriveSlot(r.Slot) ? 1 : 0;   // [d6] a configurable joint's drives too
                // the angular velocity a unit impulse on the row gives each body, for every pass of the substep
                r.IAP = r.P >= 0 ? _state[r.P].InvI * r.AP : Vec3.Zero;
                r.IAC = _state[r.C].InvI * r.AC;
            }

            var all = Scratch(ref _rowPassAll, _rowCount);
            int n = 0;
            for (int p = 0; p < 3; p++)
                for (int i = 0; i < _rowCount; i++)
                    if (pass[i] == p) all[n++] = i;

            var isl = Scratch(ref _islRowPassIndex, _rowCount);
            for (int k = 0; k < _islandCount; k++)
            {
                int at = _islRowStart[k];
                for (int p = 0; p < 3; p++)
                    for (int t = _islRowStart[k]; t < _islRowStart[k + 1]; t++)
                        if (pass[_islRowIndex[t]] == p) isl[at++] = _islRowIndex[t];
            }
        }

        private int[] _scratchBodyIsland = Array.Empty<int>(), _scratchContactIsland = Array.Empty<int>(), _scratchRowIsland = Array.Empty<int>(), _scratchPointIsland = Array.Empty<int>(), _scratchCouplingIsland = Array.Empty<int>();

        private static int[] Scratch(ref int[] array, int count)
        {
            if (array.Length < count) array = new int[Math.Max(16, count * 2)];
            return array;
        }

        /// <summary>Constraint indices by island (counting sort: within an island the order of the whole list).</summary>
        private void Group(int[] island, int count, ref int[] start, ref int[] index)
        {
            if (start.Length < _islandCount + 1) start = new int[_islandCount * 2 + 2];
            if (index.Length < count) index = new int[Math.Max(16, count * 2)];
            Array.Clear(start, 0, _islandCount + 1);
            for (int i = 0; i < count; i++) start[Math.Max(0, island[i]) + 1]++;
            for (int k = 0; k < _islandCount; k++) start[k + 1] += start[k];
            Span<int> fill = _islandCount <= 256 ? stackalloc int[_islandCount] : new int[_islandCount];
            for (int k = 0; k < _islandCount; k++) fill[k] = start[k];
            for (int i = 0; i < count; i++) index[fill[Math.Max(0, island[i])]++] = i;
        }

        private int IslandWeight(int k) =>
            (_islContactStart[k + 1] - _islContactStart[k]) + (_islRowStart[k + 1] - _islRowStart[k]) + 3 * (_islPointStart[k + 1] - _islPointStart[k]);

        private Heavier? _islandComparer;

        /// <summary>Islands heaviest first (then by number).</summary>
        private sealed class Heavier : System.Collections.Generic.IComparer<int>
        {
            private readonly PhysicsScene _scene;

            internal Heavier(PhysicsScene scene) => _scene = scene;

            public int Compare(int x, int y)
            {
                int c = _scene.IslandWeight(y).CompareTo(_scene.IslandWeight(x));
                return c != 0 ? c : x.CompareTo(y);
            }
        }

        /// <summary>The range of island <paramref name="k"/>'s constraints in an index list, or all of them (k = −1).</summary>
        private static (int From, int To, int[]? Index) IslandRange(int k, int total, int[] start, int[] index) =>
            k < 0 ? (0, total, null) : (start[k], start[k + 1], index);

        // the substep's solver settings, for the passes over an island
        private (double H, double CBias, double CMass, double CImp, double JBias, double JMass, double JImp) _pass;
        private Action<int>? _iterate, _relax;

        /// <summary>
        /// [ada-oturma] An island's passes end when what is left to change is less than this: a thousandth of a millimetre a second and
        /// 10⁻⁵ rad/s, half a nanometre in a substep. Every pass takes the bodies a share of the rest of the way, so what is left after
        /// one is its own change times ρ/(1 − ρ), ρ what it was of the one before.
        /// </summary>
        private const double SettledSpeed = 1e-6, SettledSpin = 1e-5;

        private Speeds[] _passed = Array.Empty<Speeds>();   // each body's as the last pass left it

        private void StartPasses(int k)
        {
            var bodies = _islBodyIndex;
            for (int t = _islBodyStart[Math.Max(0, k)]; t < _islBodyStart[Math.Max(0, k) + 1]; t++)
            {
                int b = bodies[t];
                (_passed[b].V, _passed[b].W) = (_state[b].V, _state[b].W);
            }
        }

        /// <summary>After a pass: whether the ones still to come would change nothing. <paramref name="last"/> is the change of the pass before.</summary>
        private bool HasSettled(int k, ref double last)
        {
            const double byV = 1 / (SettledSpeed * SettledSpeed), byW = 1 / (SettledSpin * SettledSpin);
            var bodies = _islBodyIndex;
            double most = 0;
            for (int t = _islBodyStart[Math.Max(0, k)]; t < _islBodyStart[Math.Max(0, k) + 1]; t++)
            {
                int b = bodies[t];
                ref var st = ref _state[b];
                ref var was = ref _passed[b];
                most = Math.Max(most, Math.Max((st.V - was.V).LengthSquared * byV, (st.W - was.W).LengthSquared * byW));
                (was.V, was.W) = (st.V, st.W);
            }

            double change = Math.Sqrt(most), rate = last > 0 ? Math.Min(0.99, Math.Max(0.1, change / last)) : 0.99;
            last = change;
            return change * rate < 1 - rate;   // (not a number: goes on)
        }

        /// <summary>
        /// [tek-zincir] The chain of joints island <paramref name="k"/> is all of, when nothing in it is solved apart from that chain: no other joint, no
        /// coupling, no rope, no contact beside. Its joints are solved all at once and its axes, loads and friction round after round until they stand,
        /// with the joints holding whatever they push: only its aims are left for another pass to take up, and the relaxation has none.
        /// </summary>
        private JointChain? OneChain(int k)
        {
            JointChain? only = null;
            int chains = 0;
            for (int c = 0; c < _jointChainCount; c++)
            {
                var ch = _jointChains[c];
                if (ch.Count == 0 || k >= 0 && ch.Island != k) continue;
                ch.Alone = false;   // (every one of them: a third that had been alone kept its mark, and its contacts and loads were left out of the pass)
                only = ch;
                chains++;
            }

            if (chains > 1 || only == null || !_answers || Roped(k) || _flexBlockCount > 0 || _answerChain[only.Bodies[0]] is var at && at < 0) return null;
            var (cf, ct, _) = IslandRange(k, _contactCount, _islContactStart, _islContactIndex);
            if (ct - cf != only.TouchCount) return null;
            var (pf, pt, pi) = IslandRange(k, _pointCount, _islPointStart, _islPointIndex);
            for (int t = pf; t < pt; t++)
                if (_jointChainOfPoint[pi == null ? t : pi[t]] != at) return null;
            var (rf, rt, ri) = IslandRange(k, _rowCount, _islRowStart, _islRowIndex);
            for (int t = rf; t < rt; t++)
            {
                int r = ri == null ? t : ri[t];
                if (_jointChainOfRow[r] != at && !(_axisOfRow[r] >= 0 && _axes[_axisOfRow[r]].Chain == at)) return null;
            }

            var (gf, gt, gi) = IslandRange(k, _couplingCount, _islCouplingStart, _islCouplingIndex);
            for (int t = gf; t < gt; t++)
                if (!_couplingRows[gi == null ? t : gi[t]].InChain) return null;
            only.Alone = true;
            return only;
        }

        /// <summary>
        /// [sikisan-parca] How many times as many passes an island may take in which a part without joints is built into another. Jammed between two, it is pushed by each with some
        /// hundred times its weight, and what a pass leaves of that throws it about: 16 of 3000 such parts never came to rest, and 2 do that take these passes.
        /// They end as soon as it has settled, so it costs no time. (Not one in the ground: a lump of sand a blade has just cut loose, in its trench by 0.3 mm, held the blade fast.)
        /// </summary>
        private const int JammedPasses = 4;

        private bool Jammed(int k)
        {
            var (from, to, index) = IslandRange(k, _contactCount, _islContactStart, _islContactIndex);
            for (int t = from; t < to; t++)
            {
                ref readonly var c = ref _contacts[index == null ? t : index[t]];
                if (c.Gentle && c.B >= 0 && !GivesNoMore(in c)) return true;
            }

            return false;
        }

        /// <summary>The velocity iterations of island <paramref name="k"/> (all: −1), after its warm start.</summary>
        private void IterateIsland(int k)
        {
            var p = _pass;
            WarmStart(k);
            if (_ropeCount > 0) WarmRopes(k);   // [dr-ip-makara]
            StartPasses(k);
            var only = OneChain(k);
            double last = 0;
            int most = Jammed(k) ? JammedPasses * Iterations : Iterations;
            for (int it = 0; it < (_crowded[Math.Max(0, k)] ? Iterations : most); it++)
            {
                SolveJoints(true, p.JBias, p.JMass, p.JImp, p.H, k);
                SolveCouplings(true, p.JBias, 1, 0, k);   // [sert-bag] a rigid coupling without the soft step's give (Mechanics/PhysicsScene.Couplings.cs)
                if (_ropeCount > 0) SolveRopes(k);
                SolveTouches(true, p.CBias, p.CMass, p.CImp, p.H, false, k);
                // (a chain takes its aim anew in the second pass; where the first one's are what it would aim at now, there is nothing for it to do)
                if (HasSettled(k, ref last) && it > 0 || only is { Stands: true, Loose: false } && AimsStand(only, _pass.H)) break;
            }

            TakeAllGiven(k);   // [zincir-yanit]
        }

        /// <summary>The relaxation passes of island <paramref name="k"/> (all: −1), after the positions moved.</summary>
        private void RelaxIsland(int k)
        {
            var p = _pass;
            StartPasses(k);
            var only = OneChain(k);
            double last = 0;
            for (int it = 0; it < RelaxIterations; it++)
            {
                SolveJoints(false, p.JBias, p.JMass, p.JImp, p.H, k);
                SolveCouplings(false, p.JBias, p.JMass, p.JImp, k);
                if (_ropeCount > 0) SolveRopes(k);   // [dr-ip-makara]
                SolveTouches(false, p.CBias, p.CMass, p.CImp, p.H, true, k);
                if (HasSettled(k, ref last) || only is { Stands: true }) break;
            }

            TakeAllGiven(k);
        }

        /// <summary>
        /// Runs <paramref name="pass"/> for every island, side by side on the cores when that measured cheaper, else one after the
        /// other on this thread.
        /// </summary>
        private void ForIslands(Action<int> pass)
        {
            bool sideBySide = IslandsBesideEachOther();
            long started = Stopwatch.GetTimestamp();
            if (sideBySide)
            {
                var order = _islandOrder;
                WorkTeam.Each(_islandCount, i => pass(order[i]));
            }
            else
                for (int k = 0; k < _islandCount; k++) pass(k);

            IslandsSideBySide = sideBySide;
            NoteIslandCost(sideBySide, Stopwatch.GetTimestamp() - started);
        }

        private bool IslandsBesideEachOther()
        {
            if (_islandCount < 2 || WorkTeam.Hands == 0) return false;
            if (ForceIslandsSideBySide is { } forced) return forced;
            if (_islandSubsteps < IslandSettleSubsteps || double.IsNaN(_islandCostInTurn)) return false;
            if (double.IsNaN(_islandCostSideBySide)) return true;
            bool better = _islandCostSideBySide < 0.9 * _islandCostInTurn;
            return (_islandSubsteps - IslandSettleSubsteps) % IslandRemeasureEvery < IslandMeasureSubsteps ? !better : better;
        }

        private void NoteIslandCost(bool sideBySide, long ticks)
        {
            if (_islandCount < 2) return;
            _islandSubsteps++;
            if (_islandSubsteps <= IslandSettleSubsteps) return;
            if (sideBySide != _islandMeasuringSideBySide)
            {
                _islandMeasured = 0;
                _islandMeasuredCount = 0;
                _islandMeasuringSideBySide = sideBySide;
            }

            _islandMeasured += ticks;
            if (++_islandMeasuredCount < IslandMeasureSubsteps) return;
            if (sideBySide) _islandCostSideBySide = _islandMeasured / _islandMeasuredCount;
            else _islandCostInTurn = _islandMeasured / _islandMeasuredCount;
            _islandMeasured = 0;
            _islandMeasuredCount = 0;
        }
    }
}
