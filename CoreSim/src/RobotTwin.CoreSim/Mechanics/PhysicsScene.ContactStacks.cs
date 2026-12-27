using System;
using System.Collections.Generic;
using System.Threading;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [dr-kutle-orani] The contacts on both sides of a light body that holds up a heavy one (a 10 g block under a 10 kg
    /// load, a shim under a machine's foot) are solved as one system each pass, their normals and their friction. Solved one
    /// patch after the other, a contact's give under load was the soft step's, its effective mass × ω², and its effective
    /// mass the light body's whatever it carried: a load a thousand times its block's mass sank 1.08 mm into it at rest, one
    /// 100 000 times 20 mm, and the block 12.6 mm into the floor; more passes did not help. Solved together, K = J·M⁻¹·Jᵀ
    /// over all their rows, each contact is as stiff as what it holds back, and the load's weight on the block and the
    /// block's on the floor balance through K. A stack's rows are rigid, a pressed-in point pushed out at the soft step's
    /// rate (its bias, without its softness): softness given back row by row (ms, isc) left an impulse a few per cent of the
    /// load's on the light block, which threw it. A stack is the patches, cylinders' treads and single points around a body whose heaviest
    /// moving neighbour across them is <see cref="StackRatio"/> times its mass or more, joined through such bodies, up to
    /// <see cref="MaxStack"/> points. The points that would have to pull let go one at a time, the hardest pulling first (the
    /// active set). A point whose friction would leave its cone slides: its friction is held at the
    /// cone's edge against its slip and the rest solved again (<see cref="StackSystem"/>); solved point by point there, a light
    /// plate could not hand the floor's friction on, and a load 35 times its mass slid on and left it. Where that does not
    /// settle the normals are solved together and the friction point by point; where the system cannot be read or would move a
    /// point ten times faster than any row asks, the normals too, rigidly, as before.
    /// <para>
    /// [agir-yuk] A light part under a heavy force is the same: in a clamp, under a press, between two magnets
    /// (<see cref="HeavyLoad"/>, Mechanics/PhysicsScene.HeavyLoads.cs).
    /// </para>
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>
        /// [dr-kutle-orani] The mass ratio across a light body from which the contacts around it are solved as one system
        /// (0: never).
        /// </summary>
        public double StackRatio { get; set; } = 10;

        /// <summary>Most contact points of a stack solved together (three rows each); a larger one is solved patch by patch.</summary>
        private const int MaxStack = 16;

        /// <summary>
        /// [agir-kule] And of a larger one, solved by its bodies (Mechanics/PhysicsScene.LargeStacks.cs). Its faces do not come to bear a heavy load one after the
        /// other: held rigidly each on its own, five boxes under 200 kg shook at 0.1 m/s and ten threw the load 78 mm into the air.
        /// </summary>
        private const int MostHeavyPoints = 1024;

        /// <summary>And of one that is struck and does not come to an end with its friction: up to so many its loads alone are tried as one before its faces go each on its own.</summary>
        private const int MostStruckPoints = 256;

        /// <summary>
        /// A stack's eigenvalues under this share of its largest are its rank's lack (a patch's coplanar points) and left
        /// out; a heavy body's weak directions (1/m over the light body's 1/m, 10⁻⁵ at 100 000:1) are kept.
        /// </summary>
        private const double StackCutoff = 1e-11;

        /// <summary>
        /// A contact this close apart or closer (m) touches: it bears, and is not a gap that closes. Rounding leaves a resting contact a 10⁻¹⁸ m either side of nought.
        /// [degen-yay] And what touches is a spring. A gap closes on something as stiff as can be, to nought and no further, and whether the next substep found it
        /// a gap still or a spring was the last bit's to say: a car's wheels put down 10⁻¹⁸ m above the floor bore it without giving, until rounding let one of
        /// them in, and then two of them across from each other bore the car and the others nothing.
        /// </summary>
        private const double Touching = 1e-9;

        private sealed class ContactStack
        {
            public int[] Contacts = new int[MostChainPoints];
            public int N;

            /// <summary>[agir-kule] Takes as many points as that.</summary>
            public void Room(int points)
            {
                if (Contacts.Length < points)
                {
                    (Contacts, UnitStart, UnitLength, LoadFrom, RubsAt, Back) = (new int[2 * points], new int[2 * points], new int[2 * points], new int[2 * points], new int[2 * points], new int[2 * points]);
                    (Bodies, At) = (new int[4 * points], new int[4 * points]);
                    (Slides, Open, Closing, Target) = (new bool[2 * points], new bool[2 * points], new double[2 * points], new double[2 * points]);
                }

                Array.Clear(Slides, 0, Slides.Length);
            }

            /// <summary>Its patches and single points: their first point and their number of points.</summary>
            public int[] UnitStart = new int[MostChainPoints], UnitLength = new int[MostChainPoints];
            public int Units;

            /// <summary>
            /// [iz-surtunme] By point: the first of those whose loads bound its friction (itself, or a cylinder's tread, the points before it), and
            /// the one that rubs for it. Bounded by its own load alone, which is nought, a wheel in a stack had no grip.
            /// </summary>
            public int[] LoadFrom = new int[MostChainPoints], RubsAt = new int[MostChainPoints];

            /// <summary>The bodies it holds up, once each.</summary>
            public int[] Bodies = new int[2 * MostChainPoints];
            public int BodyCount;

            /// <summary>The substep's K and its eigenvectors, normals and friction (3N rows), and the normals' alone (N rows).</summary>
            public readonly PatchCache Full = new PatchCache(3 * MostChainPoints), Normals = new PatchCache(3 * MostChainPoints);

            /// <summary>[agir-kule] What it is solved by when it has more than <see cref="MaxStack"/> points; nothing otherwise.</summary>
            public LargeStack? Large, Kept;

            /// <summary>[agir-kule] A large one that is struck harder than it is loaded.</summary>
            public bool Struck;

            /// <summary>The points whose friction is at its cone's edge in the system being solved.</summary>
            public bool[] Slides = new bool[MostChainPoints];

            /// <summary>[agir-yuk] It is under a heavy load (Mechanics/PhysicsScene.HeavyLoads.cs).</summary>
            public bool Heavy;

            /// <summary>[dr-zincir-temas] And what loads it hangs from its bodies' joints: solved through them.</summary>
            public bool Hung;

            /// <summary>[zincir-yigin] A chain of joints answers what it pushes (Mechanics/PhysicsScene.ChainAnswers.cs).</summary>
            public bool Answered;

            /// <summary>[yigin-yanit] By contact, where its two bodies stand in <see cref="Bodies"/> (−1: it moves nothing there); by row, what a push of one along it gives each of them (6).</summary>
            public int[] At = new int[2 * MostChainPoints];
            public double[] Gives = Array.Empty<double>();

            /// <summary>[dr-zincir-temas] The joint chains on its bodies (Mechanics/PhysicsScene.ChainContacts.cs).</summary>
            public readonly List<int> Chains = new List<int>();

            /// <summary>[dr-zincir-temas] How little (1/kg) the joints on its bodies may let a direction move for its contacts to push along it.</summary>
            public double Least;

            /// <summary>[acik-temas] The points apart.</summary>
            public bool[] Open = new bool[MostChainPoints];

            /// <summary>How fast each point apart has to close to meet in this substep (m/s).</summary>
            public double[] Closing = new double[MostChainPoints];

            /// <summary>[dr-zincir-temas] How fast each point is asked to part (below nought) or may close (m/s).</summary>
            public double[] Target = new double[MostChainPoints];

            /// <summary>How often a point let go has been taken back in the system being solved.</summary>
            public int[] Back = new int[MostChainPoints];

            /// <summary>[masa-yuk] The mass of the heaviest it holds (kg): what its springs are of.</summary>
            public double Heaviest;

            /// <summary>Its points a pass has still to visit since it solved the stack (0: solve it at the next one).</summary>
            public int Left;

            /// <summary>[masa-yuk] The points that give as springs in the system being solved.</summary>
            public uint Soft;

            /// <summary>[yigin-carpan] The sets of rows solved in this substep.</summary>
            public readonly RowSet[] Sets = new RowSet[MostRowSets];
            public int SetCount;

            /// <summary>Its bodies take a push otherwise than they did: what was worked out of that is worked out again, and what was factored of it.</summary>
            public void LayAgain()
            {
                Full.Ready = Normals.Ready = false;
                SetCount = 0;
                if (Large != null) (Large.Ready, Large.SetCount) = (false, 0);
            }
        }

        /// <summary>
        /// [yigin-carpan] K over the rows that push, and its factor. K holds through the substep and a stack comes to the same few sets of
        /// points in every one of its passes (the lower edge of a gripped block bears, its upper one does not), so each is
        /// factored once a substep: on a robot's gripper two in three of them were made again, a third of the scene's step.
        /// </summary>
        private sealed class RowSet
        {
            public ulong Low, High;   // the rows, a bit each; the last bit: the normals' system, not the friction's
            public uint Soft;   // [masa-yuk] the points that give as springs
            public bool Ok;
            public double[] K = Array.Empty<double>(), Factor = Array.Empty<double>();   // by rows, as wide as the set
        }

        private const int MostRowSets = 6;

        /// <summary>The set of the rows in <c>Map</c>, made if the substep has not had it.</summary>
        private static RowSet RowsOf(ContactStack st, PatchWork w, int m, bool friction)
        {
            ulong low = 0, high = friction ? 0 : 1UL << 63;
            for (int a = 0; a < m; a++)
            {
                int r = w.Map[a];
                if (r < 64) low |= 1UL << r;
                else high |= 1UL << (r - 64);
            }

            int have = Math.Min(st.SetCount, MostRowSets);
            for (int i = 0; i < have; i++)
                if (st.Sets[i].Low == low && st.Sets[i].High == high && st.Sets[i].Soft == st.Soft) return st.Sets[i];
            var set = st.Sets[st.SetCount % MostRowSets] ??= new RowSet();
            st.SetCount++;
            (set.Low, set.High, set.Soft) = (low, high, st.Soft);
            if (set.K.Length < m * m) (set.K, set.Factor) = (new double[m * m], new double[m * m]);
            for (int a = 0; a < m; a++)
                for (int b = 0, from = w.Map[a] * w.S; b < m; b++) set.K[a * m + b] = w.Full[from + w.Map[b]];
            set.Ok = LeastFactor(set.K, set.Factor, m, st.Least);
            return set;
        }

        private ContactStack[] _stackPool = Array.Empty<ContactStack>();
        private int _stackCount;

        /// <summary>By contact: its stack's slot in <see cref="_stackPool"/>, or −1.</summary>
        private int[] _stackOf = Array.Empty<int>();

        /// <summary>
        /// [tek-komsu] By body: the one other body it touches (−1 the ground), or that there are several. A light part on a joint that
        /// touches the heavy one alone does not hold it up against anything it touches, its joint does: the pins of a clock's 10 g wheel
        /// on its 1 kg pendulum's pallets were solved as a stack of a dozen points, some eighty rounds a pass, and two parts
        /// took four times real time.
        /// </summary>
        private int[] _partner = new int[16];

        private const int PartnerNone = -2, PartnerSeveral = -3;

        private bool HeldByJoint(int slot)
        {
            foreach (var j in Joints)
                if (j.Enabled && !j.Broken && (j.ChildSlot == slot || j.ParentSlot == slot)) return true;
            return false;
        }

        // the search's working arrays
        private int[] _unitStart = new int[16], _unitLength = new int[16], _unitA = new int[16], _unitB = new int[16], _unitParent = new int[16];
        private int[] _unitRows = new int[16], _unitMembers = new int[16], _rootStack = new int[16];
        private int _unitCount;
        private double[] _heaviest = new double[16];
        private bool[] _holdsUp = new bool[16];   // by body: a heavy one, against something else
        private int[] _firstUnit = new int[16];   // by body: the first of the units round it (-1: none yet)
        private const int JammedUnit = -2;        // it is in no stack for its own sake (JammedInJoints)
        private bool[] _treadPoint = new bool[16];
        private int[] _treadRun = new int[16];   // by a tread's first point: its contacts, its friction's the last

        [ThreadStatic] private static PatchWork? _stackWork;

        private static PatchWork StackWork => _stackWork ??= new PatchWork(3 * MostChainPoints);

        /// <summary>[dr-kutle-orani] How many contact stacks this substep solves as one (for tests and the profiler).</summary>
        internal int ContactStacks => _stackCount;

        /// <summary>Finds the substep's stacks (after the patches, before the islands).</summary>
        private void PrepareStacks()
        {
            _stackCount = 0;
            if (_stackOf.Length < _contactCount) _stackOf = new int[Math.Max(_contactCount, 2 * _stackOf.Length)];
            for (int i = 0; i < _contactCount; i++) _stackOf[i] = -1;
            if (!(StackRatio > 0 || HeavyLoad > 0) || _contactCount == 0) return;

            // the units: a flat patch, a cylinder's tread (its points and its friction's, one after the other) or a single point,
            // between a moving body and another body
            if (_treadPoint.Length < _contactCount) (_treadPoint, _treadRun) = (new bool[2 * _contactCount], new int[2 * _contactCount]);
            Array.Clear(_treadPoint, 0, _contactCount);
            Array.Clear(_treadRun, 0, _contactCount);
            for (int i = 0; i < _contactCount; i++)
            {
                ref var c = ref _contacts[i];
                if (c.TreadCount <= 0) continue;
                _treadPoint[i] = true;
                for (int q = c.TreadFirst; q < c.TreadFirst + c.TreadCount && q < _contactCount; q++)
                    if (q >= 0) _treadPoint[q] = true;
                if (c.TreadFirst >= 0 && c.TreadFirst + c.TreadCount == i) _treadRun[c.TreadFirst] = c.TreadCount + 1;
            }

            _unitCount = 0;
            for (int i = 0; i < _contactCount;)
            {
                bool tread = _treadRun[i] > 0;   // [iz-yigin]
                int run = tread ? _treadRun[i] : Math.Max(1, PatchesTogether ? PatchRun(i, _contactCount, null) : 1);
                // [agir-yuk] a cylinder leaning a little on its end has its rim's points and its side's one after the other, all with the
                // floor's normal: taken for one face with a tread in it, it was in no stack at all
                for (int q = 1; q < run && !tread; q++)
                    if (_treadPoint[i + q]) run = q;
                bool whole = run == 1 || tread || (_patchOf[i] >= 0 && _patchPool[_patchOf[i]].Flat), ok = true;
                for (int q = 0; q < run && ok; q++)
                    if (_treadPoint[i + q] && !tread || _contacts[i + q].Film > 0 || _contacts[i + q].Drag > 0) ok = false;
                ref var c = ref _contacts[i];
                int sb = c.B >= 0 ? c.SB : -1;
                if (ok && (Moves(c.SA) || Moves(sb)))
                {
                    // (a patch round a curve, its points each with a normal of its own: each is a unit)
                    for (int q = 0; q < run; q += whole ? run : 1)
                    {
                        if (_unitCount == _unitStart.Length) GrowUnits();
                        _unitStart[_unitCount] = i + q;
                        _unitLength[_unitCount] = whole ? run : 1;
                        _unitA[_unitCount] = c.SA;
                        _unitB[_unitCount] = sb;
                        _unitCount++;
                    }
                }

                i += run;
            }

            if (_unitCount == 0) return;

            // each moving body's heaviest moving neighbour across them
            int bodies = Bodies.Count;
            if (_heaviest.Length < bodies)
            {
                _heaviest = new double[2 * bodies];
                _partner = new int[2 * bodies];
                _holdsUp = new bool[2 * bodies];
                _firstUnit = new int[2 * bodies];
            }

            for (int u = 0; u < _unitCount; u++)
            {
                int a = _unitA[u], b = _unitB[u];
                _heaviest[a] = 0;
                _holdsUp[a] = false;
                _firstUnit[a] = -1;
                _partner[a] = PartnerNone;
                if (b >= 0)
                {
                    _heaviest[b] = 0;
                    _holdsUp[b] = false;
                    _firstUnit[b] = -1;
                    _partner[b] = PartnerNone;
                }
            }

            for (int u = 0; u < _unitCount; u++)
            {
                int a = _unitA[u], b = _unitB[u];
                _partner[a] = _partner[a] == PartnerNone || _partner[a] == b ? b : PartnerSeveral;
                if (b >= 0) _partner[b] = _partner[b] == PartnerNone || _partner[b] == a ? a : PartnerSeveral;
                if (!Moves(a) || !Moves(b)) continue;
                _heaviest[a] = Math.Max(_heaviest[a], 1 / _state[b].InvMass);
                _heaviest[b] = Math.Max(_heaviest[b], 1 / _state[a].InvMass);
                if (SolvedWithJoints(a, b)) continue;   // [ic-ice]
                _holdsUp[a] |= _heaviest[a] * _state[a].InvMass >= StackRatio * (1 - 1e-9);
                _holdsUp[b] |= _heaviest[b] * _state[b].InvMass >= StackRatio * (1 - 1e-9);
            }

            PassLoadsOn();   // [agir-kule] Mechanics/PhysicsScene.PassedLoads.cs
            int heavy = FindHeavyUnits();   // [agir-yuk]
            if (_unitCount < 2 && heavy == 0) return;

            // the units round a light body are one stack, and stacks sharing a unit one
            bool any = false;
            for (int u = 0; u < _unitCount; u++) _unitParent[u] = u;
            for (int u = 0; u < _unitCount; u++)
            {
                if (SolvedWithJoints(_unitA[u], _unitB[u])) continue;   // [ic-ice]
                for (int e = 0; e < 2; e++)
                {
                    int x = e == 0 ? _unitA[u] : _unitB[u];
                    if (!Moves(x) || !_holdsUp[x]) continue;
                    if (_partner[x] != PartnerSeveral && HeldByJoint(x)) continue;   // [tek-komsu]
                    if (_firstUnit[x] == JammedUnit) continue;
                    if (_firstUnit[x] < 0) _firstUnit[x] = JammedInJoints(x) ? JammedUnit : u;   // [takim-arasi]
                    else
                    {
                        Join(_firstUnit[x], u);
                        any = true;
                    }
                }
            }

            any |= JoinUnderOne();   // [agir-kule]
            if (heavy > 0) JoinHeavyUnits();
            else if (!any) return;
            for (int u = 0; u < _unitCount; u++)
            {
                _unitRows[u] = 0;
                _unitMembers[u] = 0;
                _rootStack[u] = -1;
            }

            for (int u = 0; u < _unitCount; u++)
            {
                int r = Root(u);
                _unitRows[r] += StackPoints(u, heavy > 0 && _unitHeavy[u]);
                _unitMembers[r]++;
            }

            FindRooms(heavy > 0);   // [agir-kule]
            for (int r = 0; r < _unitCount && heavy > 0; r++)
            {
                if (_unitRows[r] <= _unitRoom[r]) continue;
                bool nearest = KeepNearest(r);   // [agir-yuk] counted again with its nearest points alone
                if (!nearest && _unitFree[r])   // [agir-kule] more of them bear than that
                {
                    _unitRoom[r] = MostHeavyPoints;
                    nearest = _unitRows[r] > MostHeavyPoints && KeepNearest(r);
                }

                if (!nearest) continue;
                _unitRows[r] = 0;
                for (int u = 0; u < _unitCount; u++)
                    if (Root(u) == r) _unitRows[r] += StackPoints(u, _unitHeavy[u]);
            }

            for (int u = 0; u < _unitCount; u++)
            {
                int r = Root(u);
                bool heavyOne = heavy > 0 && _unitHeavy[u];
                int points = StackPoints(u, heavyOne);
                double farthest = heavyOne ? _unitFarthest[Root(u)] : 0;
                if (points == 0) continue;
                if (_unitRows[r] > _unitRoom[r] && heavyOne && points <= MaxStack) r = u;   // [agir-yuk] too many together: each on its own
                else if (_unitMembers[r] < 2 && !heavyOne || _unitRows[r] > _unitRoom[r]) continue;
                if (_rootStack[r] < 0)
                {
                    if (_stackCount == _stackPool.Length) Array.Resize(ref _stackPool, Math.Max(4, 2 * _stackPool.Length));
                    var fresh = _stackPool[_stackCount] ??= new ContactStack();
                    fresh.N = fresh.Units = fresh.BodyCount = fresh.Left = fresh.SetCount = 0;
                    fresh.Heavy = fresh.Hung = fresh.Answered = false;
                    fresh.Chains.Clear();
                    fresh.Least = fresh.Heaviest = 0;
                    fresh.Soft = 0;
                    (fresh.Large, fresh.Struck) = (null, false);
                    fresh.Room(r == u ? Math.Max(points, _unitRows[r]) : _unitRows[r]);
                    fresh.Full.Ready = fresh.Full.Ok = fresh.Normals.Ready = fresh.Normals.Ok = false;
                    _rootStack[r] = _stackCount++;
                }

                var st = _stackPool[_rootStack[r]];
                st.Heavy |= heavyOne;
                st.Hung |= heavyOne && (HangsHeavy(_unitA[u]) || HangsHeavy(_unitB[u]));
                st.UnitStart[st.Units] = st.N;
                st.UnitLength[st.Units] = points;
                st.Units++;
                for (int q = 0; q < _unitLength[u]; q++)
                {
                    int ci = _unitStart[u] + q;
                    ref var c = ref _contacts[ci];
                    if (heavyOne && !HeavyPoint(u, in c, farthest)) continue;
                    st.Contacts[st.N] = ci;
                    st.LoadFrom[st.N] = st.RubsAt[st.N] = st.N;
                    if (c.TreadCount > 0)
                    {
                        st.LoadFrom[st.N] = st.UnitStart[st.Units - 1];
                        for (int t = st.UnitStart[st.Units - 1]; t < st.N; t++) st.RubsAt[t] = st.N;
                    }

                    if (Moves(c.SA)) TakeBody(st, c.SA);
                    if (c.B >= 0 && Moves(c.SB)) TakeBody(st, c.SB);
                    st.N++;
                    _stackOf[ci] = _rootStack[r];
                }
            }

            for (int i = 0; i < _stackCount; i++)
                if (_stackPool[i].N > MaxStack && !HangsAny(_stackPool[i]))   // [agir-kule]
                {
                    TakeLarge(_stackPool[i]);
                    _stackPool[i].Struck = Struck(_stackPool[i]);
                }
        }

        /// <summary>
        /// [ic-ice] Whether two parts are of one set of joints that answers a push as one: what touches between them is solved with those joints
        /// (Mechanics/PhysicsScene.ChainRows.cs), however light one of them is. As a stack of its own beside them, rigid and rubbing, it asked for a push where
        /// they held, they gave it back, and each pass was a tenfold of the one before it. [kama-kilidi] However much it bears, too: two parts hinged to a third, one pressed on
        /// the other by a motor with 200 N, were a stack for that load, and as the third came down on the floor they went off at 10¹⁷ m/s in four passes.
        /// </summary>
        private bool SolvedWithJoints(int a, int b) => a >= 0 && b >= 0 && Hung(a) && Hung(b) && GroupOf(a) is var g && g == GroupOf(b) && _groupBodies[g] <= MostAnswering;

        /// <summary>
        /// [takim-arasi] And whether a part is jammed between two parts of one such set, built into one of them. Neither touch is between two of the set, but what one pushes the part with the
        /// other bears, and their joints hold the two together: as a stack, rigid, the two touches of a 14 g part went from 0.13 to 50 N·s in one pass (three million newtons) where their springs
        /// ask for a thousandth of one, and what a turn of a few micrometres left of that threw it out. Such touches are solved one by one, the one built in by its spring.
        /// </summary>
        private bool JammedInJoints(int x)
        {
            if (_partner[x] != PartnerSeveral || Joints.Count == 0) return false;
            bool builtIn = false, both = false;
            int first = -1;
            for (int u = 0; u < _unitCount; u++)
            {
                if (_unitA[u] != x && _unitB[u] != x) continue;
                int other = _unitA[u] == x ? _unitB[u] : _unitA[u];
                if (!Moves(other) || !Hung(other)) continue;
                for (int q = _unitStart[u]; q < _unitStart[u] + _unitLength[u]; q++) builtIn |= _contacts[q].Gentle;
                if (first < 0) first = other;
                else both |= other != first && GroupOf(other) == GroupOf(first);
            }

            return builtIn && both;
        }

        private void TakeBody(ContactStack st, int body)
        {
            for (int i = 0; i < st.BodyCount; i++)
                if (st.Bodies[i] == body) return;
            st.Bodies[st.BodyCount++] = body;
            st.Heaviest = Math.Max(st.Heaviest, 1 / _state[body].InvMass);
        }

        private void GrowUnits()
        {
            int n = 2 * _unitStart.Length;
            Array.Resize(ref _unitStart, n);
            Array.Resize(ref _unitLength, n);
            Array.Resize(ref _unitA, n);
            Array.Resize(ref _unitB, n);
            Array.Resize(ref _unitParent, n);
            Array.Resize(ref _unitRows, n);
            Array.Resize(ref _unitMembers, n);
            Array.Resize(ref _rootStack, n);
            Array.Resize(ref _unitRoom, n);
            Array.Resize(ref _unitFree, n);
        }

        private int Root(int u)
        {
            while (_unitParent[u] != u)
            {
                _unitParent[u] = _unitParent[_unitParent[u]];
                u = _unitParent[u];
            }

            return u;
        }

        private void Join(int u, int v)
        {
            int a = Root(u), b = Root(v);
            if (a != b) _unitParent[Math.Max(a, b)] = Math.Min(a, b);
        }

        /// <summary>
        /// K_ij of two contacts' rows along <paramref name="da"/> and <paramref name="db"/>, through the bodies they share; a
        /// friction row's arms end where its friction acts (<paramref name="ia"/>, <paramref name="ib"/> from its point).
        /// </summary>
        private double StackCoupling(ref Contact a, Vec3 da, Vec3 ia, ref Contact b, Vec3 db, Vec3 ib)
        {
            int ab = a.B >= 0 ? a.SB : -1, bb = b.B >= 0 ? b.SB : -1;
            double k = 0;
            if (a.SA == b.SA) k += Coupling(a.SA, a.RA + ia, da, b.RA + ib, db);
            if (a.SA == bb) k -= Coupling(a.SA, a.RA + ia, da, b.RB + ib, db);
            if (ab >= 0 && ab == b.SA) k -= Coupling(ab, a.RB + ia, da, b.RA + ib, db);
            if (ab >= 0 && ab == bb) k += Coupling(ab, a.RB + ia, da, b.RB + ib, db);
            return k;
        }

        /// <summary>
        /// [yigin-yanit] K of a stack whose parts joints hold: what each row's push gives the stack's bodies, through their chains, once, and every row's
        /// speed from that. Asked pair by pair, the three hundred of a gripped block's eight points went through the arm's joints four times each: a
        /// third of the cell's step.
        /// </summary>
        private void CoupleAnswered(ContactStack st, double[] full, int s, int rows)
        {
            int n = st.N, w = 6 * st.BodyCount;
            if (st.Gives.Length < rows * w) st.Gives = new double[2 * rows * w];
            Array.Clear(st.Gives, 0, rows * w);
            for (int q = 0; q < n; q++)
            {
                ref var c = ref _contacts[st.Contacts[q]];
                (st.At[2 * q], st.At[2 * q + 1]) = (Place(c.SA), c.B >= 0 ? Place(c.SB) : -1);
            }

            for (int b = 0; b < rows; b++)
            {
                var (d, la, lb) = Lines(b, out int q);
                ref var c = ref _contacts[st.Contacts[q]];
                if (st.At[2 * q] >= 0) Give(c.SA, d, la, b * w);
                if (st.At[2 * q + 1] >= 0) Give(c.SB, -d, lb, b * w);
            }

            Span<double> j = stackalloc double[6];
            for (int a = 0; a < rows; a++)
            {
                var (d, la, lb) = Lines(a, out int q);
                for (int e = 0; e < 2; e++)
                {
                    int at = st.At[2 * q + e];
                    if (e == 0) for (int b = 0; b <= a; b++) full[a * s + b] = 0;
                    if (at < 0) continue;
                    var (l, t) = e == 0 ? (d, la) : (-d, lb);
                    (j[0], j[1], j[2], j[3], j[4], j[5]) = (l.X, l.Y, l.Z, t.X, t.Y, t.Z);
                    for (int b = 0; b <= a; b++) full[a * s + b] += BandRows.Dot(ref j[0], ref st.Gives[b * w + 6 * at], 6);
                }

                for (int b = 0; b < a; b++) full[b * s + a] = full[a * s + b];
            }

            int Place(int body)
            {
                for (int i = 0; i < st.BodyCount; i++) if (st.Bodies[i] == body) return i;
                return -1;
            }

            (Vec3 Along, Vec3 A, Vec3 B) Lines(int row, out int q)
            {
                var d = StackDirection(st, row, out q);
                ref var c = ref _contacts[st.Contacts[q]];
                var at = row < n ? Vec3.Zero : c.In;
                return (d, (c.RA + at).Cross(d), -(c.RB + at).Cross(d));
            }

            void Give(int from, Vec3 l, Vec3 t, int to)
            {
                int chain = Answers(from) ? _answerChain[from] : -1;
                var ch = chain >= 0 ? _jointChains[chain] : null;
                int wide = chain >= 0 ? 6 * ch!.BodyCount : 0;
                for (int i = 0; i < st.BodyCount; i++, to += 6)
                {
                    int body = st.Bodies[i];
                    if (body == from)
                    {
                        ref var state = ref _state[body];
                        var turn = state.InvI * t;
                        st.Gives[to] += l.X * state.InvMass;
                        st.Gives[to + 1] += l.Y * state.InvMass;
                        st.Gives[to + 2] += l.Z * state.InvMass;
                        st.Gives[to + 3] += turn.X;
                        st.Gives[to + 4] += turn.Y;
                        st.Gives[to + 5] += turn.Z;
                    }

                    if (chain < 0 || !Answers(body) || _answerChain[body] != chain) continue;
                    int r = 6 * _answerAt[from] * wide + 6 * _answerAt[body];   // (its answer is symmetric: the speeds by rows, the push down them)
                    var x = ch!.Answer;
                    for (int k = 0; k < 6; k++, r++)
                        st.Gives[to + k] += x[r] * l.X + x[r + wide] * l.Y + x[r + 2 * wide] * l.Z + x[r + 3 * wide] * t.X + x[r + 4 * wide] * t.Y + x[r + 5 * wide] * t.Z;
                }
            }
        }

        private double Coupling(int body, Vec3 ra, Vec3 na, Vec3 rb, Vec3 nb)
        {
            ref var s = ref _state[body];
            return s.InvMass * na.Dot(nb) + ra.Cross(na).Dot(s.InvI * rb.Cross(nb));
        }

        /// <summary>
        /// One pass over a stack: normals and friction as one system; where a point would slide, the normals as one and the
        /// friction point by point; where neither can be, point by point and rigidly. False where it is not to be solved as one at all (<see cref="Struck(ContactStack)"/>).
        /// </summary>
        private bool SolveStack(ContactStack st, bool useBias, double biasRate, double softness, double invH, bool relax)
        {
            if (relax)
            {
                bool met = false;
                for (int q = 0; q < st.N && !met; q++) met = !_contacts[st.Contacts[q]].Ahead;
                if (!met) return true;   // [degmeden-sekme]
            }

            if (Solved(true)) return true;
            if (st.Struck && st.N > MostStruckPoints || !Solved(false))
            {
                if (st.Struck) return false;   // (its faces each on its own)
                for (int q = 0; q < st.N; q++)
                    SolvePointNormal(ref _contacts[st.Contacts[q]], false, biasRate, 1, 0, invH, relax);
            }

            for (int q = 0; q < st.N; q++) ConeFriction(ref _contacts[st.Contacts[q]]);
            return true;

            bool Solved(bool friction)
            {
                bool ends = StackSystem(st, friction, useBias, biasRate, softness, invH, relax);
                if (st.Large != null) Interlocked.Add(ref _stackSolves, (long)st.Large.Rounds * st.N);
                return ends;
            }
        }

        /// <summary>
        /// [masa-yuk] Whether the stack's contacts give as springs in this pass. Rigid, they left it to chance what each of a table's light legs bore: it was off by an eighth of the whole weight, and
        /// wandered by a twentieth a second. Its springs are of the heaviest it holds, so that what is light under it is as stiff as what is not (<see cref="ShareSprings"/>). What hangs
        /// on joints, is pressed or struck is held rigidly.
        /// </summary>
        private bool Springs(ContactStack st, double biasRate, double softness)
        {
            if (st.Heavy || st.Hung || st.Answered || st.Chains.Count > 0 || st.N > 32 && st.Large == null) return false;
            for (int q = 0; q < st.N; q++)
            {
                ref var c = ref _contacts[st.Contacts[q]];
                if (!(c.MassG > 0) || c.Firm) return false;
                if (GapNow(in c, false) <= Touching && RelativeVelocity(c).Dot(c.N) < -LetsIn(in c, biasRate, softness)) return false;
            }

            return true;
        }

        /// <summary>The stack's row r's direction: a point's normal (r &lt; N), or one of its two tangents.</summary>
        private Vec3 StackDirection(ContactStack st, int r, out int point)
        {
            int n = st.N;
            if (r < n)
            {
                point = r;
                return _contacts[st.Contacts[r]].N;
            }

            point = (r - n) / 2;
            ref var c = ref _contacts[st.Contacts[point]];
            return (r - n) % 2 == 0 ? c.T1 : c.T2;
        }

        /// <summary>What a point's friction can be at most with the loads in <paramref name="x"/>.</summary>
        private double MostRub(ContactStack st, double[] x, int q)
        {
            double mu = _contacts[st.Contacts[q]].Mu, load = 0;
            if (!(mu > 0)) return 0;
            for (int j = st.LoadFrom[q]; j <= q; j++) load += Math.Max(0, x[j]);
            return mu * load;
        }

        /// <summary>Most times a stack is solved again for the points found to slide, or to turn the way they slide.</summary>
        private const int MostSlideRounds = 12;

        /// <summary>
        /// Whether each point's friction is as it should be: inside its cone where it holds, at the cone's edge against its slip
        /// where it slides. If not, what is most out of place is set right (its rows held at that impulse) for the stack to be
        /// solved again: first the one face whose whole friction is furthest past what its load allows slides, then single corners
        /// past theirs (they share a face's friction no better than they must), and a face pushed the way its friction points holds
        /// again. All that were past it at once let a load slide on the plate it lay on, because the floor under the plate slid.
        /// </summary>
        private bool ConesHold(ContactStack st, PatchWork w, int rows, int round)
        {
            int n = st.N, s = w.S, worst = -1;
            double past = 1 + 1e-6;
            bool hold = true;
            for (int u = 0; u < st.Units; u++)
            {
                int from = st.UnitStart[u], to = from + st.UnitLength[u], slide = 0;
                if (st.Large != null) st.Large.Out[u] = 0;
                double bears = 0, along = 0, size = 0;
                var rub = Vec3.Zero;
                for (int q = from; q < to; q++)
                {
                    ref var c = ref _contacts[st.Contacts[q]];
                    double most = MostRub(st, w.Next, q), t1 = w.Next[n + 2 * q], t2 = w.Next[n + 2 * q + 1];
                    bears += most;
                    rub += c.T1 * t1 + c.T2 * t2;
                    if (!st.Slides[q]) continue;
                    slide++;
                    var (v1, v2) = StackSlip(st, w, rows, n + 2 * q);
                    double v = Math.Sqrt(v1 * v1 + v2 * v2), f = Math.Sqrt(t1 * t1 + t2 * t2);
                    along += v1 * t1 + v2 * t2;
                    size += v * f;
                    double w1 = t1, w2 = t2;
                    if (f > 0 && v > 1e-9)
                    {
                        // halfway to the way it slips: taken at its word each time, two faces answered each other, further each time
                        (w1, w2) = (t1 / f - v1 / v, t2 / f - v2 / v);
                        double l = Math.Sqrt(w1 * w1 + w2 * w2);
                        // [ters-surtunme] (there is no way between the two where it rubs the very way it slips: a load's front corners pushed the plate under it
                        // back and its rear ones on, by as much, all of them taken for settled, and the plate stopped without it)
                        (w1, w2) = l > 1e-3 ? (w1 / l * most, w2 / l * most) : t1 * v1 + t2 * v2 > 0 ? (-v1 / v * most, -v2 / v * most) : (t1 / f * most, t2 / f * most);
                    }
                    else if (f > 0) (w1, w2) = (t1 / f * most, t2 / f * most);
                    else if (v > 1e-9) (w1, w2) = (-v1 / v * most, -v2 / v * most);
                    (w.Fix[n + 2 * q], w.Fix[n + 2 * q + 1]) = (w1, w2);
                    if (Math.Abs(w1 - t1) + Math.Abs(w2 - t2) > 1e-3 * most + 1e-18) hold = false;
                }

                if (slide == to - from && along > 1e-6 * size && round < MostSlideRounds / 2)
                {
                    for (int q = from; q < to; q++) st.Slides[q] = !(_contacts[st.Contacts[q]].Mu > 0);
                    hold = false;
                }
                else if (slide < to - from && rub.Length > (st.Large != null ? 1 + 1e-6 : past) * bears + 1e-15)
                {
                    past = bears > 0 ? rub.Length / bears : double.MaxValue;
                    worst = u;
                    if (st.Large != null) st.Large.Out[u] = past;
                }
            }

            if (st.Large is { } large && worst >= 0)   // [agir-kule]
            {
                large.FindLeads(st.Units);
                for (int u = 0; u < st.Units; u++)
                    if (large.Leads(u))
                        for (int q = st.UnitStart[u]; q < st.UnitStart[u] + st.UnitLength[u]; q++) Slide(st, w, q);
                return false;
            }

            if (worst >= 0)
            {
                for (int q = st.UnitStart[worst]; q < st.UnitStart[worst] + st.UnitLength[worst]; q++) Slide(st, w, q);
                return false;
            }

            for (int q = 0; q < n; q++)
            {
                if (st.Slides[q]) continue;
                double most = MostRub(st, w.Next, q), t1 = w.Next[n + 2 * q], t2 = w.Next[n + 2 * q + 1];
                if (t1 * t1 + t2 * t2 <= most * most * (1 + 1e-9) + 1e-30) continue;
                Slide(st, w, q);
                hold = false;
            }

            return hold;
        }

        /// <summary>Holds a point's friction at its cone's edge, the way the solve asked for it.</summary>
        private void Slide(ContactStack st, PatchWork w, int q)
        {
            int r1 = st.N + 2 * q, r2 = r1 + 1;
            double most = MostRub(st, w.Next, q), t = Math.Sqrt(w.Next[r1] * w.Next[r1] + w.Next[r2] * w.Next[r2]);
            st.Slides[q] = true;
            (w.Fix[r1], w.Fix[r2]) = t > 0 ? (w.Next[r1] / t * most, w.Next[r2] / t * most) : (0, 0);
        }

        /// <summary>
        /// [kayan-teker] Whether points taken to hold still slip, as no push can hold them all: a car's two front wheels turned alike in a bend, the
        /// axles' own bends apart. Each pushes on against its slip (that moves nothing, they push one another) till the first is at its cone's edge;
        /// that one slides from now on. Left at the least that leaves the least slip, the car turned a third as far as its wheels pointed.
        /// </summary>
        private bool AtOdds(ContactStack st, PatchWork w, int rows)
        {
            int n = st.N, first = -1;
            double reach = double.PositiveInfinity, f1 = 0, f2 = 0;
            for (int q = 0; q < n; q++)
            {
                double most = MostRub(st, w.Next, q);
                if (st.Slides[q] || !w.On[n + 2 * q] || !(most > 0)) continue;
                var (v1, v2) = StackSlip(st, w, rows, n + 2 * q);
                double vv = v1 * v1 + v2 * v2;
                if (!(vv > SlipsAtOdds * SlipsAtOdds)) continue;
                // |t − reach·v| = most
                double t1 = w.Next[n + 2 * q], t2 = w.Next[n + 2 * q + 1], along = t1 * v1 + t2 * v2;
                double far = (along + Math.Sqrt(along * along + vv * Math.Max(0, most * most - t1 * t1 - t2 * t2))) / vv;
                if (far >= reach) continue;
                (reach, first, f1, f2) = (far, q, t1 - far * v1, t2 - far * v2);
            }

            if (first < 0) return false;
            st.Slides[first] = true;
            (w.Fix[n + 2 * first], w.Fix[n + 2 * first + 1]) = (f1, f2);
            return true;
        }

        /// <summary>How a point slips along its two tangents (rows <paramref name="r"/> and the next) with the impulses in <c>Next</c>.</summary>
        private static (double V1, double V2) StackSlip(ContactStack st, PatchWork w, int rows, int r)
        {
            if (st.Large is { } large) return (large.Speed(r) - w.Rhs[r], large.Speed(r + 1) - w.Rhs[r + 1]);
            double v1 = -w.Rhs[r], v2 = -w.Rhs[r + 1];
            for (int j = 0; j < rows; j++)
            {
                double d = w.Next[j] - w.Acc[j];
                if (d == 0) continue;
                v1 += w.Full[r * w.S + j] * d;
                v2 += w.Full[(r + 1) * w.S + j] * d;
            }

            return (v1, v2);
        }

        /// <summary>[zincir-yigin] As <see cref="HeldFast"/>, of all that moves with a stack's bodies.</summary>
        private double LeastAnswered(ContactStack st)
        {
            double moves = 0;
            for (int i = 0; i < st.BodyCount; i++)
            {
                int body = st.Bodies[i], chain = Answers(body) ? _answerChain[body] : -1;
                if (chain < 0)
                {
                    moves += 1 / _state[body].InvMass;
                    continue;
                }

                bool first = true;
                for (int q = 0; q < i && first; q++) first = !Answers(st.Bodies[q]) || _answerChain[st.Bodies[q]] != chain;
                var ch = _jointChains[chain];
                for (int b = 0; b < ch.BodyCount && first; b++)
                    if (Moves(ch.Bodies[b])) moves += 1 / _state[ch.Bodies[b]].InvMass;
            }

            return moves > 0 ? HeldFast / moves : 0;
        }

        private bool StackSystem(ContactStack st, bool friction, bool useBias, double biasRate, double softness, double invH, bool relax)
        {
            var large = st.Large;
            var w = large != null ? LargeWork(st.N) : StackWork;
            int n = st.N, m = friction ? 3 * n : n, s = w.S;
            bool springs = useBias && softness > 0 && Springs(st, biasRate, softness);
            bool rubs = !friction;
            for (int q = 0; q < n && !rubs; q++) rubs = _contacts[st.Contacts[q]].Mu > 0;
            if (!rubs) return false;
            for (int r = 0; r < m; r++)
            {
                var d = StackDirection(st, r, out int q);
                ref var c = ref _contacts[st.Contacts[q]];
                double target = 0;
                if (r < n)
                {
                    // a normal: closing its gap (speculative), or held and a pressed-in point pushed out at the soft step's rate
                    double sep = GapNow(in c, relax);
                    st.Open[q] = sep > Touching;
                    if (st.Open[q]) st.Closing[q] = target = sep * invH;
                    else if (springs) target = Math.Max(biasRate * (sep + LinearSlop), -MaxPushout) + softness / _contacts[st.Contacts[q]].MassG * c.Pn;
                    else if (useBias && sep < -LinearSlop) target = Math.Max(biasRate * (sep + LinearSlop), -MaxPushout);
                    st.Target[q] = target;
                    w.Acc[r] = c.Pn;
                }
                else
                {
                    w.Acc[r] = (r - n) % 2 == 0 ? c.Pt1 : c.Pt2;
                }

                w.Rhs[r] = -((r < n ? RelativeVelocity(c) : FrictionVelocity(in c)).Dot(d) + target);
                w.Ms[r] = 1;
                w.Isc[r] = 0;
            }

            var sys = friction ? st.Full : st.Normals;
            if (large != null)
            {
                if (!large.Ready) LayLines(st, large);
            }
            else if (!sys.Ready)
            {
                if (st.Answered)
                {
                    st.Least = LeastAnswered(st);
                    CoupleAnswered(st, sys.Full, s, m);
                }
                else for (int a = 0; a < m; a++)
                {
                    var da = StackDirection(st, a, out int qa);
                    for (int b = 0; b <= a; b++)
                    {
                        var db = StackDirection(st, b, out int qb);
                        ref var ca = ref _contacts[st.Contacts[qa]];
                        ref var cb = ref _contacts[st.Contacts[qb]];
                        double k = StackCoupling(ref ca, da, a < n ? Vec3.Zero : ca.In, ref cb, db, b < n ? Vec3.Zero : cb.In);
                        sys.Full[a * s + b] = sys.Full[b * s + a] = k;
                    }
                }

                if (st.Chains.Count > 0) ThroughChains(st, sys.Full, s, m);
                sys.Ready = true;
            }

            for (int a = 0; a < m && large == null; a++) Array.Copy(sys.Full, a * s, w.Full, a * s, m);
            st.Soft = 0;
            if (large != null)
            {
                (large.Rounds, large.Whole) = (0, springs);
                for (int q = 0; q < n; q++) large.Soft[q] = springs && !st.Open[q] ? softness / _contacts[st.Contacts[q]].MassG : 0;
                if (!springs && useBias) LetPushedOut(st, w, m);
            }
            else if (springs)
                for (int q = 0; q < n; q++)
                {
                    if (st.Open[q]) continue;
                    w.Full[q * s + q] += softness / _contacts[st.Contacts[q]].MassG;
                    st.Soft |= 1u << q;
                }
            else if (useBias) LetPushedOut(st, w, m);
            // the points that slid in the last pass slide in this one till it shows otherwise
            if (friction)
                for (int q = 0; q < n; q++)
                    if (st.Slides[q] |= !(_contacts[st.Contacts[q]].Mu > 0)) (w.Fix[n + 2 * q], w.Fix[n + 2 * q + 1]) = (w.Acc[n + 2 * q], w.Acc[n + 2 * q + 1]);
            bool settled = false, swept = false;
            for (int round = 0; round < MostSlideRounds && !settled; round++)
            {
                if (!StackActiveSet(st, w, m, round == 0))
                {
                    if (friction) break;   // swept below
                    if (st.Struck || !SweepNormals(st, w, n)) return false;   // [agir-yuk]
                    settled = swept = true;
                    break;
                }

                settled = !friction || ConesHold(st, w, m, round) && !AtOdds(st, w, m);
            }

            if (friction)
            {
                // [yigin-oturma] taken for its loads and then, point by point, for its friction, a gram's block between the floor and a ball that
                // struck it was nowhere near rest after its passes: the ball was still pushed when it was 1.6 mm off, and came back twice as fast
                if ((!settled || !ChainHolds(st, w, m)) && (st.Struck || !SweepCones(st, w))) return false;
            }
            else if (!settled || !ChainHolds(st, w, m) && !swept)
            {
                // [agir-yuk] what it asks is more than a resting stack could: it is swept instead
                if (st.Struck || !SweepNormals(st, w, n)) return false;
            }

            bool answered = _answers && st.Answered && st.Chains.Count == 0;
            Span<Vec3> pushed = stackalloc Vec3[answered ? 2 * st.BodyCount : 0];   // [yigin-yanit] by body, what its joints are to pass on, and its moment
            pushed.Clear();
            for (int r = 0; r < m; r++)
            {
                var d = StackDirection(st, r, out int q);
                ref var c = ref _contacts[st.Contacts[q]];
                double lambda = w.Next[r] - w.Acc[r];
                if (r < n)
                {
                    c.Pn = w.Next[r];
                    if (c.Pn > c.MaxPn) c.MaxPn = c.Pn;
                }
                else if ((r - n) % 2 == 0) c.Pt1 = w.Next[r];
                else c.Pt2 = w.Next[r];
                if (lambda == 0) continue;
                var at = r < n ? Vec3.Zero : c.In;
                if (st.Chains.Count > 0) GiveImpulse(c.SA, c.SB, c.RA + at, c.RB + at, d * lambda);   // (its chains are given it all at once below)
                else if (answered)
                {
                    var p = d * lambda;
                    GiveImpulse(c.SA, c.SB, c.RA + at, c.RB + at, p);
                    if (st.At[2 * q] is var a && a >= 0) (pushed[2 * a], pushed[2 * a + 1]) = (pushed[2 * a] + p, pushed[2 * a + 1] + (c.RA + at).Cross(p));
                    if (st.At[2 * q + 1] is var b && b >= 0) (pushed[2 * b], pushed[2 * b + 1]) = (pushed[2 * b] - p, pushed[2 * b + 1] - (c.RB + at).Cross(p));
                }
                else ApplyImpulse(c.SA, c.SB, c.RA + at, c.RB + at, d * lambda);
            }

            for (int i = 0; 2 * i < pushed.Length; i++) Hand(st.Bodies[i], pushed[2 * i], pushed[2 * i + 1]);
            if (st.Chains.Count > 0) AnswerChains(st, w, m);

            return true;
        }

        /// <summary>
        /// The factor (lower triangle of <paramref name="a"/>) of K² + δ·I for the least-squares, least-norm solution of K·x = b:
        /// x = K·(K² + δ)⁻¹·b, which leaves out what K cannot give (four corners hold three directions) as its eigenvectors would,
        /// at a hundredth of their cost: with them a sliding stack took a step of 40 ms. Directions that give less than
        /// <paramref name="least"/> (1/kg) are left out too. False when K is not finite.
        /// </summary>
        private static bool LeastFactor(double[] k, double[] a, int m, double least = 0)
        {
            double most = 0;
            for (int i = 0; i < m; i++)
            {
                double row = 0;
                for (int j = 0; j < m; j++) row += Math.Abs(k[i * m + j]);
                most = Math.Max(most, row);
            }

            if (!(most > 0) || !double.IsFinite(most)) return false;
            double shift = Math.Max(LeastShift * most * most, least * least);
            for (int i = 0; i < m; i++)
                for (int j = 0; j <= i; j++)
                {
                    double sum = (i == j ? shift : 0) + BandRows.Dot(ref k[i * m], ref k[j * m], m);
                    if (j > 0) sum -= BandRows.Dot(ref a[i * m], ref a[j * m], j);
                    if (i != j) a[i * m + j] = sum / a[j * m + j];
                    else if (sum > 0) a[i * m + i] = Math.Sqrt(sum);
                    else return false;
                }

            return true;
        }

        /// <summary>δ as a share of K's largest eigenvalue squared: directions under some 10⁻⁷ of it are left out.</summary>
        private const double LeastShift = 1e-14;

        /// <summary>x = K·(K² + δ)⁻¹·b, then once more for what is left of b (the weak directions' δ); false when it is not finite.</summary>
        private static bool LeastSolve(double[] k, double[] a, int m, double[] b, double[] x, double[] y)
        {
            for (int i = 0; i < m; i++) x[i] = 0;
            for (int turn = 0; turn < 2; turn++)
            {
                for (int i = 0; i < m; i++) y[i] = turn > 0 ? b[i] - BandRows.Dot(ref k[i * m], ref x[0], m) : b[i];
                for (int i = 0; i < m; i++) y[i] = (i > 0 ? y[i] - BandRows.Dot(ref a[i * m], ref y[0], i) : y[i]) / a[i * m + i];
                for (int i = m - 1; i >= 0; i--)
                {
                    y[i] /= a[i * m + i];
                    if (i > 0) BandRows.Take(ref y[0], ref a[i * m], y[i], i);
                }

                // (x is read whole above: added to only after)
                for (int i = 0; i < m; i++)
                {
                    x[i] += BandRows.Dot(ref k[i * m], ref y[0], m);
                    if (!double.IsFinite(x[i])) return false;
                }
            }

            return true;
        }

        /// <summary>How fast a row goes for what the step (<c>Step</c>, carried to the bodies of a large one) changes.</summary>
        private static double Along(ContactStack st, PatchWork w, int row, int rows) =>
            st.Large != null ? st.Large.Speed(row) : BandRows.Dot(ref w.Full[row * w.S], ref w.Step[0], rows);

        /// <summary>
        /// The stack's accumulated impulses after this pass (in <c>Next</c>), no normal pulling: solved for all its rows;
        /// where a normal would pull, the point that pulls hardest lets go, its normal and its friction (their impulses to
        /// nought, what that changes at the others counted), and the rest are solved again, until none pulls and none let go
        /// closes. Letting all the pulling points go at once, as a patch does, let a block's floor go with the load above it that
        /// was still closing its gap; a whole face at a time, a load sliding on a plate fell into it.
        /// </summary>
        private static bool StackActiveSet(ContactStack st, PatchWork w, int rows, bool first)
        {
            int s = w.S, n = st.N;
            if (st.Large != null) StartSet(st, w, rows, first);
            else for (int r = 0; r < rows; r++)
            {
                w.On[r] = r < n || rows == n || !st.Slides[(r - n) / 2];
                if (w.On[r]) w.Fix[r] = 0;
            }

            Array.Clear(st.Back, 0, n);
            for (int round = 0; round <= 4 * n; round++)
            {
                int m = 0;
                for (int r = 0; r < rows; r++)
                    if (w.On[r]) w.Map[m++] = r;
                for (int r = 0; r < rows; r++) w.Next[r] = w.On[r] ? 0 : w.Fix[r];
                if (m == 0)
                {
                    // [birakilan] all let go: none pulls, but one may close (a corner coming down beside a heavy block was taken for
                    // free here, and went 16 mm into a wall before it was met again)
                    for (int j = 0; j < rows; j++) w.Step[j] = w.Next[j] - w.Acc[j];
                    st.Large?.Carry(w.Step, rows);
                    int none = st.Large != null ? SetRight(st, w, rows) : TakeBack(st, w, rows);
                    if (none <= 0) return none == 0;
                    continue;
                }

                bool whole = st.Large is { Whole: true };
                for (int j = 0; j < rows; j++) w.Step[j] = w.On[j] ? whole ? -w.Acc[j] : 0 : w.Fix[j] - w.Acc[j];   // a released unit's impulse undone, a sliding point's held
                st.Large?.Carry(w.Step, rows);
                for (int a = 0; a < m; a++)
                {
                    int ra = w.Map[a];
                    w.B[a] = m == rows && !whole ? w.Rhs[ra] : w.Rhs[ra] - Along(st, w, ra, rows);
                }

                if (st.Large != null)
                {
                    if (!st.Large.Solve(w, m)) return false;
                }
                else if (RowsOf(st, w, m, rows > n) is var set && !(set.Ok && LeastSolve(set.K, set.Factor, m, w.B, w.X, w.Eig)))
                {
                    for (int a = 0; a < m; a++) Array.Copy(set.K, a * m, w.K, a * s, m);
                    if (!PseudoSolve(w, m, w.B, StackCutoff)) return false;
                }

                int worst = -1;
                double low = 0;
                for (int a = 0; a < m; a++)
                {
                    int ra = w.Map[a];
                    double next = whole ? w.X[a] : w.Acc[ra] + w.X[a];
                    if (!double.IsFinite(next)) return false;
                    w.Next[ra] = next;
                    if (ra < n && next < low)
                    {
                        low = next;
                        worst = ra;
                    }
                }

                for (int j = 0; j < rows; j++) w.Step[j] = w.Next[j] - w.Acc[j];
                st.Large?.Carry(w.Step, rows);
                if (st.Large != null)
                {
                    if (++st.Large.Rounds > LargeRounds) return false;   // (swept instead)
                    int more = SetRight(st, w, rows);
                    if (more <= 0) return more == 0;
                    continue;
                }

                if (worst < 0) worst = Apart(st, w, rows);
                if (worst < 0)
                {
                    int back = TakeBack(st, w, rows);
                    if (back <= 0) return back == 0;
                    continue;
                }

                Release(st, w, rows, worst);
            }

            return false;
        }

        /// <summary>A point lets go, and its friction with the last that loads it.</summary>
        private static void Release(ContactStack st, PatchWork w, int rows, int point)
        {
            int n = st.N;
            w.On[point] = false;
            w.Fix[point] = 0;
            if (rows <= n) return;
            int rubs = st.RubsAt[point];
            bool bears = false;
            for (int j = st.LoadFrom[rubs]; j <= rubs; j++) bears |= w.On[j];
            if (bears) return;
            w.On[n + 2 * rubs] = w.On[n + 2 * rubs + 1] = false;
            w.Fix[n + 2 * rubs] = w.Fix[n + 2 * rubs + 1] = 0;
        }

        /// <summary>
        /// [agir-kule] As the rounds of a small stack, on each face of a large one that is further out of place than those beside it: the point that pulls hardest lets go;
        /// where none pulls, the one that bears though it stays apart; where none does, the one let go that closes fastest pushes again. 1 when any was, 0 when all is as
        /// it should be, −1 when all that close have been taken back twice already.
        /// </summary>
        private static int SetRight(ContactStack st, PatchWork w, int rows)
        {
            var large = st.Large!;
            for (int kind = 0; kind < 3; kind++)
            {
                bool spent = false;
                for (int u = 0; u < st.Units; u++)
                {
                    double most = 0;
                    for (int q = st.UnitStart[u]; q < st.UnitStart[u] + st.UnitLength[u]; q++)
                    {
                        if (w.On[q] == (kind == 2)) continue;
                        double by;
                        if (kind == 0) by = -w.Next[q];
                        else if (kind == 1)
                        {
                            if (!st.Open[q] || !(w.Next[q] > 0)) continue;
                            by = large.Speed(q) - w.Rhs[q];   // how fast it would still have to close
                            if (by <= (st.Heavy ? 0.01 : 0.5) * st.Closing[q]) continue;
                        }
                        else
                        {
                            by = w.Rhs[q] - large.Speed(q);
                            if (by <= 1e-9) continue;
                            if (st.Back[q] >= 2)
                            {
                                spent |= by > 1e-6;
                                continue;
                            }
                        }

                        if (!(by > most)) continue;
                        most = by;
                        large.Worst[u] = q;
                    }

                    large.Out[u] = most;
                }

                if (large.FindLeads(st.Units))
                {
                    for (int u = 0; u < st.Units; u++)
                    {
                        if (!large.Leads(u)) continue;
                        int q = large.Worst[u];
                        if (kind < 2) Release(st, w, rows, q);
                        else Resume(st, w, rows, q);
                    }

                    return 1;
                }

                if (spent) return -1;
            }

            return 0;
        }

        /// <summary>
        /// [agir-kule] Which points of a large stack push as its rounds begin: those that touch or pushed before, then those the round before left. All of them, as in a small one, two posts
        /// a hair apart held a heap's plate as if they were glued, half its points pulled for it, and it took fourteen rounds to find that out, for every one that slid.
        /// </summary>
        private static void StartSet(ContactStack st, PatchWork w, int rows, bool first)
        {
            int n = st.N;
            for (int q = 0; q < n; q++)
            {
                if (first) w.On[q] = !st.Open[q] || w.Acc[q] > 0;
                w.Fix[q] = 0;
                if (rows == n) continue;
                bool bears = false;
                for (int j = st.LoadFrom[q]; j <= q; j++) bears |= w.On[j];
                w.On[n + 2 * q] = w.On[n + 2 * q + 1] = bears && !st.Slides[q];
                if (!bears || !st.Slides[q]) w.Fix[n + 2 * q] = w.Fix[n + 2 * q + 1] = 0;
            }
        }

        /// <summary>A point that had let go pushes again, and rubs.</summary>
        private static void Resume(ContactStack st, PatchWork w, int rows, int point)
        {
            int n = st.N, rubs = st.RubsAt[point];
            st.Back[point]++;
            w.On[point] = true;
            if (rows > n && !st.Slides[rubs]) w.On[n + 2 * rubs] = w.On[n + 2 * rubs + 1] = true;
        }

        /// <summary>
        /// [agir-yuk] Where no set of a stack's points settles (a bearing's balls passing from facet to facet, two of them loaded at
        /// once): its normals swept one after the other over the whole system until none changes, each as large as its gap asks and
        /// never pulling. Slower than the set at once, and it always gets there; the passes' own four sweeps did not, and a ball under
        /// 10 N went 0.1 mm into its race in one substep.
        /// </summary>
        private static bool SweepNormals(ContactStack st, PatchWork w, int n)
        {
            if (st.Large is { } large) return large.SweepNormals(w, n);
            int s = w.S;
            for (int i = 0; i < n; i++) w.Next[i] = Math.Max(0, w.Acc[i]);
            for (int sweep = 0; sweep < 400; sweep++)
            {
                double most = 0;
                for (int i = 0; i < n; i++)
                {
                    double k = w.Full[i * s + i];
                    if (!(k > 0)) continue;
                    double rest = w.Rhs[i];
                    for (int j = 0; j < n; j++) rest -= w.Full[i * s + j] * (w.Next[j] - w.Acc[j]);
                    double next = Math.Max(0, w.Next[i] + rest / k), change = Math.Abs(next - w.Next[i]) * k;
                    if (!double.IsFinite(next)) return false;
                    w.Next[i] = next;
                    most = Math.Max(most, change);
                }

                if (most < 1e-6) break;   // m/s
            }

            return true;
        }

        /// <summary>
        /// [acik-temas] The point that bears though it stays apart, the furthest from closing; −1 when there is none. A pin between two
        /// walls it did not touch was pressed by both alike, which no row gainsaid (one asked it one way, the other the other), and
        /// their friction held it up in the middle of the hole. [agir-yuk] Under a heavy load every one of them lets go: a part thrown
        /// at the floor by 100 N meets it within a substep with its lower corners, and its upper ones, asked to meet it too,
        /// let the lower ones through by half its height.
        /// </summary>
        private static int Apart(ContactStack st, PatchWork w, int rows)
        {
            int n = st.N, worst = -1;
            double most = 0;
            for (int q = 0; q < n; q++)
            {
                if (!w.On[q] || !st.Open[q] || !(w.Next[q] > 0)) continue;
                double open = Along(st, w, q, rows) - w.Rhs[q];   // how fast it would still have to close
                if (open <= Math.Max((st.Heavy ? 0.01 : 0.5) * st.Closing[q], most)) continue;
                most = open;
                worst = q;
            }

            return worst;
        }

        /// <summary>
        /// The point let go that closes fastest with these impulses pushes again: 1 when there was one, 0 when none closes, −1
        /// when one that closes has been taken back twice already (the stack is solved another way).
        /// </summary>
        private static int TakeBack(ContactStack st, PatchWork w, int rows)
        {
            int n = st.N, fastest = -1;
            double most = 1e-9;
            for (int q = 0; q < n; q++)
            {
                if (w.On[q]) continue;
                double closing = w.Rhs[q] - Along(st, w, q, rows);
                if (closing <= most) continue;
                most = closing;
                fastest = q;
            }

            if (fastest < 0) return 0;
            if (st.Back[fastest] >= 2) return most > 1e-6 ? -1 : 0;
            Resume(st, w, rows, fastest);
            return 1;
        }
    }
}
