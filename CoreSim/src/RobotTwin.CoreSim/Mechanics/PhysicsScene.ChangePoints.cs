using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    public sealed partial class SceneBody
    {
        /// <summary>[hizli-mekanizma] The longest substep the turning of its closed linkage lets it take in this step (s); infinite for a body in none.</summary>
        internal double TurnLimit = double.PositiveInfinity;

        /// <summary>[miknatis-carpisma] The longest substep (s) its strong pairs at a distance ask for in this step (Mechanics/PhysicsScene.PairPushes.cs).</summary>
        internal double PairLimit = double.PositiveInfinity;

        /// <summary>[agir-yuk] The longest substep (s) a force that throws it asks for in this step, and the acceleration (m/s²) the last step's gave (Mechanics/PhysicsScene.HeavyLoads.cs).</summary>
        internal double LoadLimit = double.PositiveInfinity, LastLoad;

        /// <summary>How long it keeps that substep after it last needed it (s).</summary>
        internal double TurnKept;
    }

    /// <summary>
    /// [donum-noktasi] Closed linkages: what holds one of their loops together fails at a change point, and how fast they turn says how
    /// fine a substep they need.
    /// <para>
    /// A parallelogram, or any four bar whose shortest and longest links are together as long as the other two, has all its links on one
    /// line twice a turn. There its last pin holds nothing the other pins do not, and a little off it the pin asks for a push without
    /// bound to mend an error without importance: in one substep a parallelogram at 100 rad/s went from a few joules to 10¹⁷. A real one
    /// goes through on its momentum, and so does this one: the pin's weak direction is left out while the links are within a few
    /// substeps' turn of the line. What stands still, or turns slowly, has no such window.
    /// </para>
    /// <para>
    /// Past a change point a parallelogram can go on crossed, its links turning against each other, and keeps its energy there too
    /// (<see cref="LeanJointChain"/>). Limit: from about 600 rad/s on, where the finest substep turns it by more than it should, it
    /// gains some tenths of a per cent in a hundred turns.
    /// </para>
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>How many substeps' turn before and after a change point its weak pin is let go, and the weakest that ever is (the square of its sine).</summary>
        private const double ChangePointTurns = 4, ChangePointWeakest = 1e-2;

        /// <summary>How far a closed linkage's joints may turn in a substep (rad): its energy is off by the square of this.</summary>
        private const double LinkageTurn = 0.02;

        /// <summary>How long a linkage keeps the finest substep it needed (s): several turns of a fast one.</summary>
        private const double TurnKeep = 0.5;

        private readonly Dictionary<long, int> _closingPairs = new Dictionary<long, int>();
        private readonly Dictionary<int, int> _closingRoot = new Dictionary<int, int>();

        private bool _closingRepeats;   // [zincir-serit] a pair the joints before one already join, by another way or by another joint of its own

        private int ClosingRoot(int b)
        {
            while (_closingRoot.TryGetValue(b, out int up) && up != b) b = up;
            return b;
        }

        /// <summary>
        /// Joins two bodies (−1: whatever cannot move) by a joint; true when the joints before it already join them another way round,
        /// through at least one more body: a four bar's last pin, not a shaft's second bearing.
        /// </summary>
        private bool Closes(int a, int b, int joint)
        {
            long pair = Joined(a, b);
            if (a < 0 || !Moves(a)) a = -1;
            if (b < 0 || !Moves(b)) b = -1;
            int ra = ClosingRoot(a), rb = ClosingRoot(b);
            if (!_closingPairs.TryGetValue(pair, out int by)) _closingPairs[pair] = by = ra == rb ? ~joint : joint;   // ~: it found them joined
            if (ra != rb) _closingRoot[ra] = rb;
            _closingRepeats |= by != joint;
            return by == ~joint;
        }

        private void FindClosingUnits(JointChain ch)
        {
            ch.Loops = _closingRepeats = false;
            _closingPairs.Clear();
            _closingRoot.Clear();
            for (int i = 0; i < ch.Count; i++)
            {
                UnitBodies(ch.Units[i], out int p, out int c);
                ch.Closes[i] = Closes(p, c, UnitJoint(ch.Units[i]));
                ch.Loops |= ch.Closes[i];
            }

            ch.Repeats = _closingRepeats;
        }

        /// <summary>How weak a closing unit may be and still hold in this substep: the square of the turn its chain makes in a few of them.</summary>
        private double ChangePointWindow(JointChain ch)
        {
            if (!ch.Loops) return 0;
            double spin = 0;
            for (int i = 0; i < ch.Count; i++)
            {
                UnitBodies(ch.Units[i], out int p, out int c);
                spin = Math.Max(spin, ((c >= 0 ? _state[c].W : Vec3.Zero) - (p >= 0 ? _state[p].W : Vec3.Zero)).LengthSquared);
            }

            ch.Spin = Math.Sqrt(spin);
            return Math.Min(ChangePointWeakest, ChangePointTurns * ChangePointTurns * spin * _h * _h);
        }

        /// <summary>The share of its lever a closing pin gains or loses in a substep from which its opening follows it.</summary>
        private const double LeastLean = 0.1;

        /// <summary>How many times over a closing pin's opening is mended while its linkage turns by a radian, its lever at its longest.</summary>
        private const double MendTurns = 4;

        /// <summary>
        /// [capraz] Near a change point a closing pin's opening is the linkage's turn off its way times a lever that goes to nothing at
        /// the line and grows again after it. Held at what it was, as a joint's is, the lever left the turn to grow without bound: an
        /// opening of 10 µm turned a crossed parallelogram's rocker at 2.4 times its crank where its way has 1.67, and past the line the
        /// pin took back three quarters of the energy. So there the opening goes as the lever goes, which its last two substeps tell.
        /// And away from the line it is mended in a part of a turn, however fast that is: at a joint's own 60 1/s what one pass left was
        /// still there at the next, from 450 rad/s on.
        /// </summary>
        private static void LeanJointChain(JointChain ch, double h)
        {
            ch.Leans = false;
            if (!ch.Loops) return;
            int held = 0;
            for (int i = 0; i < ch.Count; i++)
            {
                double now = ch.Closes[i] ? ch.Pivot[i] : 0, last = ch.Before[i] == held ? ch.LastPivot[i] : 0;
                (ch.LastPivot[i], ch.Before[i], ch.Lean[i], ch.Mend[i]) = (now, held, 0, 0);
                if (!ch.Closes[i] || ch.Dropped[i]) continue;
                held++;
                double lean = now > 0 && last > 0 ? Math.Max(-1, 1 - Math.Sqrt(last / now)) : 0;
                if (Math.Abs(lean) >= LeastLean) ch.Lean[i] = lean / h;
                ch.Mend[i] = Math.Min(MendTurns * ch.Spin * now, 0.2 / h);
                ch.Leans |= ch.Lean[i] != 0 || ch.Mend[i] > 1;   // (a joint mends 60 times that by itself)
            }
        }

        private int[] _linkage = Array.Empty<int>(), _linkagePart = Array.Empty<int>();
        private double[] _linkageSpin = Array.Empty<double>();

        /// <summary>
        /// The substep each closed linkage needs in this step, by halves of the scene's: its joints turn no more than
        /// <see cref="LinkageTurn"/> in one. A slider crank at 100 rad/s is then off by some hundredths of a per cent of its energy; what
        /// is in no loop (a wheel, a rotor, an arm) keeps the scene's, but for what flies about (<see cref="LimitOpenTurns"/>). Its speed rises and falls in every turn, and a substep that went
        /// with it would take some energy out at each change, always the same way: it keeps the finest it needed for a while.
        /// </summary>
        private void LimitTurns(double dt)
        {
            int count = Bodies.Count;
            for (int i = 0; i < count; i++)
            {
                var b = Bodies[i];
                if (b.TurnLimit == double.PositiveInfinity || _again != null) continue;   // (a step lived again is no more time gone)
                if ((b.TurnKept -= dt) > 0) continue;
                b.TurnLimit = 2 * b.TurnLimit < MaxSubstep ? 2 * b.TurnLimit : double.PositiveInfinity;
                b.TurnKept = TurnKeep;
            }

            LimitOpenTurns();   // [ekli-firil] Mechanics/PhysicsScene.OpenTurns.cs
            if (Joints.Count < 3)
            {
                _linkageJoints.Clear();
                _linkageKnown = false;
                return;
            }

            // [baglanti-onbellek] the same joints between the same bodies as in the last step: the same linkages
            long key = count;
            for (int k = 0; k < Joints.Count; k++)
            {
                var j = Joints[k];
                long at = 0;
                if (j.Enabled && !j.Broken && LinkageEnds(j, out int p, out int c)) at = ((p + 2L) * 2000003L + c + 2L) * 2 + (j.Weld ? 1 : 0);
                key = unchecked(key * 1000003 + at);
            }

            if (!_linkageKnown || key != _linkageKey)
            {
                FindLinkages(count);
                _linkageKey = key;
                _linkageKnown = true;
            }

            if (!_linkageAny) return;
            foreach (int r in _linkageClosed) _linkageSpin[r] = -1;
            for (int q = 0; q < _linkageJoints.Count; q++)
            {
                var (p, c) = _linkageJoints[q];
                int r = _linkageRoots[q];
                double turn = ((c >= 0 ? Bodies[c].AngularVelocity : Vec3.Zero) - (p >= 0 ? Bodies[p].AngularVelocity : Vec3.Zero)).Length;
                if (_linkageSpin[r] < 0 || turn > _linkageSpin[r]) _linkageSpin[r] = Math.Max(turn, 1e-9);
            }

            for (int i = 0; i < count; i++)
            {
                if (Bodies[i].IsStatic) continue;
                double turn = _linkageSpin[_linkageRootOf[i]];
                if (!(turn * MaxSubstep > LinkageTurn)) continue;
                double limit = MaxSubstep;
                while (limit * turn > LinkageTurn && limit > 2 * MinSubstep) limit /= 2;
                if (limit > Bodies[i].TurnLimit) continue;
                Bodies[i].TurnLimit = limit;
                Bodies[i].TurnKept = TurnKeep;
            }
        }

        /// <summary>
        /// [temasla-kapanan-dongu] The substep of a chain whose loop a contact closes (its bodies in _chainBodies), as <see cref="LimitTurns"/>
        /// gives a linkage its own: a crank at 200 rad/s with its block between two plates turned 0.1 rad in a substep, and lost half its
        /// energy in ten turns. What a round part turns about its own shaft (a wheel on a stand, a rotor) changes no arm of the loop.
        /// </summary>
        private void LimitLoop(JointChain ch)
        {
            double most = 0;
            int last = -1;
            for (int i = 0; i < ch.Count; i++)
            {
                int u = ch.Units[i], joint = u >= 0 ? _rows[u].Joint : _points[(-u - 1) / 3].Joint;
                if (joint == last) continue;
                last = joint;
                UnitBodies(u, out int p, out int c);
                var turn = (c >= 0 ? _state[c].W : Vec3.Zero) - (p >= 0 ? _state[p].W : Vec3.Zero);
                if (turn.LengthSquared <= most * most) continue;
                var j = Joints[joint];
                if (j.Kind == JointKind.Hinge)
                {
                    var axis = j.ChildBody.Orientation.Rotate(j.AxisC).Normalized();
                    if (c >= 0 && Moves(c) && Shaft(c) || p >= 0 && Moves(p) && Shaft(p)) turn -= axis * turn.Dot(axis);

                    bool Shaft(int body) => (_state[body].X - j.WorldAnchor).Cross(axis).LengthSquared < 1e-10 && RoundAbout(body, axis);
                }

                most = Math.Max(most, turn.Length);
            }

            double limit = MaxSubstep;
            while (limit * most > LinkageTurn && limit > 2 * MinSubstep) limit /= 2;
            if (limit == MaxSubstep) return;
            for (int i = 0; i < Bodies.Count; i++)
            {
                var b = Bodies[i];
                if (b.IsStatic || limit > b.TurnLimit || !_chainBodies.Contains(SolverIndex(i))) continue;
                (b.TurnLimit, b.TurnKept) = (limit, TurnKeep);
            }
        }

        private long _linkageKey;
        private bool _linkageKnown, _linkageAny;
        private int[] _linkageRootOf = Array.Empty<int>();   // by body: its linkage's root
        private readonly List<int> _linkageRoots = new List<int>();   // by joint of _linkageJoints: its linkage's root
        private readonly List<int> _linkageClosed = new List<int>();   // the closed linkages' roots

        /// <summary>[baglanti-onbellek] How often the closed linkages were looked for (for tests and the profiler).</summary>
        internal int LinkageSearches { get; private set; }

        private int LinkageRoot(int x)
        {
            while (_linkage[x] != x) x = _linkage[x] = _linkage[_linkage[x]];
            return x;
        }

        /// <summary>
        /// [baglanti-onbellek] The closed linkages: which bodies joints join into one, and which of those sets a joint closes into a loop.
        /// Looked for every step, with the welds' sets joined one behind the other, it took a body of 364 welded parts a quarter of its
        /// step; looked for again only when a joint or what it joins has changed.
        /// </summary>
        private void FindLinkages(int count)
        {
            LinkageSearches++;
            _linkageJoints.Clear();
            _linkageRoots.Clear();
            _linkageClosed.Clear();
            _linkageAny = false;
            if (_linkage.Length < count)
            {
                _linkage = new int[count * 2];
                _linkagePart = new int[count * 2];
                _linkageSpin = new double[count * 2];
            }

            if (_linkageRootOf.Length < count) _linkageRootOf = new int[count * 2];
            for (int i = 0; i < count; i++)
            {
                _linkage[i] = i;
                _linkageSpin[i] = 0;
            }

            // a loop by what joins bodies, the world one with whatever cannot move; a linkage by its moving bodies alone
            _closingPairs.Clear();
            _closingRoot.Clear();
            bool any = false;
            // what is welded together is one part: no joint of the linkage, and two bearings on it are one hold
            for (int k = 0; k < Joints.Count; k++)
            {
                var j = Joints[k];
                if (!j.Weld || !j.Enabled || j.Broken || !LinkageEnds(j, out int p, out int c)) continue;
                int a = ClosingRoot(p), b = ClosingRoot(c);
                if (a != b) _closingRoot[a] = b;
                if (p >= 0 && c >= 0 && LinkageRoot(p) is var ra && LinkageRoot(c) is var rb && ra != rb) _linkage[ra] = rb;
            }

            int still = ClosingRoot(-1);
            for (int i = 0; i < count; i++) _linkagePart[i] = ClosingRoot(i) is var part && part == still ? -1 : part;
            _closingRoot.Clear();
            for (int k = 0; k < Joints.Count; k++)
            {
                var j = Joints[k];
                if (j.Weld || !j.Enabled || j.Broken || !LinkageEnds(j, out int p, out int c)) continue;
                if (p >= 0 && c >= 0 && LinkageRoot(p) is var ra && LinkageRoot(c) is var rb && ra != rb) _linkage[ra] = rb;
                if (!ClosesSlots(p >= 0 ? _linkagePart[p] : -1, c >= 0 ? _linkagePart[c] : -1, k)) continue;
                any = true;
                _linkageSpin[c >= 0 ? c : p] = -1;   // its linkage is closed
            }

            if (!any) return;
            _linkageAny = true;
            MarkOnNoLoop(count);
            for (int i = 0; i < count; i++)
                if (_linkageSpin[i] < 0 && LinkageRoot(i) is var r && r != i) _linkageSpin[r] = -1;
            for (int i = 0; i < count; i++)
                if (_linkage[i] != i) _linkageSpin[i] = 0;
            for (int k = 0; k < Joints.Count; k++)
            {
                var j = Joints[k];
                if (!j.Enabled || j.Broken || !LinkageEnds(j, out int p, out int c)) continue;
                int r = LinkageRoot(c >= 0 ? c : p);
                if (_linkageSpin[r] == 0) continue;   // open: no loop in it
                if (_onNoLoop[k]) continue;   // [donen-kol] a wheel, a rotor, an arm hinged on the linkage: its turning changes no loop's shape
                _linkageJoints.Add((p, c));
                _linkageRoots.Add(r);
            }

            for (int i = 0; i < count; i++)
            {
                int r = _linkage[i] = LinkageRoot(i);
                _linkageRootOf[i] = r;
                if (r == i && _linkageSpin[i] < 0) _linkageClosed.Add(i);
            }
        }

        private bool[] _onNoLoop = Array.Empty<bool>();   // by joint: it lies on no loop

        /// <summary>
        /// [donen-kol] The joints that lie on no loop: taken away, each leaves what it joins in two pieces (the bridges of the
        /// graph of parts, whatever cannot move being one part; two joints between the same two parts are one hold). A
        /// motor's shaft, a wheel or an arm hinged on a linkage is such: however fast it turns, the loops keep their shape,
        /// and the linkage's substep is not theirs to set. Looked for with the linkages, when a joint changes.
        /// </summary>
        private void MarkOnNoLoop(int count)
        {
            int joints = Joints.Count, nodes = count + 1;   // the last node: whatever cannot move
            if (_onNoLoop.Length < joints) _onNoLoop = new bool[joints * 2];
            var edgeOf = new int[joints];
            var ends = new List<(int A, int B)>();
            var byPair = new Dictionary<long, int>();
            for (int k = 0; k < joints; k++)
            {
                _onNoLoop[k] = false;
                edgeOf[k] = -1;
                var j = Joints[k];
                if (j.Weld || !j.Enabled || j.Broken || !LinkageEnds(j, out int p, out int c)) continue;
                int a = p >= 0 && _linkagePart[p] >= 0 ? _linkagePart[p] : count, b = c >= 0 && _linkagePart[c] >= 0 ? _linkagePart[c] : count;
                if (a == b) continue;
                long pair = a < b ? (long)a * nodes + b : (long)b * nodes + a;
                if (!byPair.TryGetValue(pair, out int e))
                {
                    byPair[pair] = e = ends.Count;
                    ends.Add((a, b));
                }

                edgeOf[k] = e;
            }

            int m = ends.Count;
            if (m == 0) return;
            int[] head = new int[nodes], next = new int[2 * m], to = new int[2 * m];
            for (int i = 0; i < nodes; i++) head[i] = -1;
            for (int e = 0; e < m; e++)
            {
                var (a, b) = ends[e];
                to[2 * e] = b;
                next[2 * e] = head[a];
                head[a] = 2 * e;
                to[2 * e + 1] = a;
                next[2 * e + 1] = head[b];
                head[b] = 2 * e + 1;
            }

            // depth first, each part's earliest part reachable without the edge it was come by: an edge to a part that reaches
            // nothing earlier than itself is the only way there
            int[] found = new int[nodes], low = new int[nodes], atNode = new int[nodes], cameBy = new int[nodes], at = new int[nodes];
            var only = new bool[m];
            int clock = 0;
            for (int start = 0; start < nodes; start++)
            {
                if (found[start] != 0 || head[start] < 0) continue;
                int top = 0;
                atNode[0] = start;
                cameBy[0] = -1;
                at[0] = head[start];
                found[start] = low[start] = ++clock;
                while (top >= 0)
                {
                    int u = atNode[top], it = at[top];
                    if (it >= 0)
                    {
                        at[top] = next[it];
                        int e = it >> 1, v = to[it];
                        if (e == cameBy[top]) continue;
                        if (found[v] != 0)
                        {
                            if (found[v] < low[u]) low[u] = found[v];
                            continue;
                        }

                        found[v] = low[v] = ++clock;
                        top++;
                        atNode[top] = v;
                        cameBy[top] = e;
                        at[top] = head[v];
                    }
                    else
                    {
                        top--;
                        if (top < 0) break;
                        int parent = atNode[top];
                        if (low[u] < low[parent]) low[parent] = low[u];
                        if (low[u] > found[parent]) only[cameBy[top + 1]] = true;
                    }
                }
            }

            for (int k = 0; k < joints; k++)
                if (edgeOf[k] >= 0 && only[edgeOf[k]]) _onNoLoop[k] = true;
        }

        /// <summary>The joints of the closed linkages of this step, by their moving bodies (−1: none on that side).</summary>
        private readonly List<(int P, int C)> _linkageJoints = new List<(int, int)>();

        /// <summary>
        /// Takes <paramref name="n"/> substeps of <paramref name="h"/>, each in halves from where a closed linkage turns faster than the
        /// step began with: a slider crank with a rod as long as its crank goes from 100 to 640 rad/s within a millisecond as its block
        /// passes the crank's axle, and the substep its speed before that asked for took a quarter of its energy there. Finer only: the
        /// next steps start from the finest, as <see cref="TurnKeep"/> says. The number taken.
        /// </summary>
        private int Substeps(double h, int n)
        {
            int made = 0;
            double own = h;
            for (int left = n; left > 0; left--)
            {
                if (MultiRate && _linkageJoints.Count > 0)
                {
                    double turn = 0;
                    int fastest = -1;
                    foreach (var (p, c) in _linkageJoints)
                    {
                        if (Asleep(c >= 0 ? c : p)) continue;   // another rate's, held still now
                        double t = ((c >= 0 ? Bodies[c].AngularVelocity : Vec3.Zero) - (p >= 0 ? Bodies[p].AngularVelocity : Vec3.Zero)).Length;
                        if (!(t > turn)) continue;
                        turn = t;
                        fastest = c >= 0 ? c : p;
                    }

                    bool finer = false;
                    while (own * turn > LinkageTurn && own > 2 * MinSubstep)
                    {
                        own /= 2;
                        left *= 2;
                        finer = true;
                    }

                    if (finer)
                    {
                        int linkage = _linkage[fastest];
                        for (int i = 0; i < Bodies.Count; i++)
                        {
                            if (_linkage[i] != linkage || Bodies[i].IsStatic || Bodies[i].TurnLimit <= own) continue;
                            Bodies[i].TurnLimit = own;
                            Bodies[i].TurnKept = TurnKeep;
                        }
                    }
                }

                if (_pairFields.Count + _thrown.Count > 0)
                {
                    // [miknatis-carpisma] a pair closing in asks for a shorter one than the step began with
                    for (double least = PairSubstep(); own > least * (1 + 1e-9); left *= 2) own /= 2;
                }

                _h = own;
                Substep(own);
                made++;
            }

            LookQuiet(_pairStep);   // [sakin-adim] Mechanics/PhysicsScene.Quiet.cs
            return made;
        }

        /// <summary>
        /// The slots of a joint's two bodies, −1 for the world and what cannot move; false when neither moves, and between two pieces of
        /// a flexible body: those joints are its material, and it has its own substep already.
        /// </summary>
        private bool LinkageEnds(SceneJoint j, out int p, out int c)
        {
            p = j.ParentSlot;
            c = j.ChildSlot;
            if (p >= 0 && Bodies[p].IsStatic) p = -1;
            if (c >= 0 && Bodies[c].IsStatic) c = -1;
            return (p >= 0 || c >= 0) && !(p >= 0 && c >= 0 && Bodies[p].SubstepLimit < double.PositiveInfinity && Bodies[c].SubstepLimit < double.PositiveInfinity);
        }

        /// <summary><see cref="Closes"/> before the substep's states are there.</summary>
        private bool ClosesSlots(int a, int b, int joint)
        {
            long pair = a < b ? (a + 1L) * 1_000_003L + b + 1L : (b + 1L) * 1_000_003L + a + 1L;
            int ra = ClosingRoot(a), rb = ClosingRoot(b);
            if (!_closingPairs.TryGetValue(pair, out int by)) _closingPairs[pair] = by = ra == rb ? ~joint : joint;
            if (ra != rb) _closingRoot[ra] = rb;
            return by == ~joint;
        }
    }
}
