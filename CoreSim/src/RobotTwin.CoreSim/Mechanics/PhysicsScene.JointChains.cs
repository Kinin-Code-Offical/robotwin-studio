using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    public sealed partial class PhysicsScene
    {
        /// <summary>
        /// [d2-1] Joints joined through the bodies they hold (a robot's arm, a chain of links, a weight hanging from light
        /// links) have their rigid rows (the anchors held together, the turns a hinge or a weld forbids) solved as one system
        /// each pass, not one after the other. One after the other, a joint's give under load was its light link's
        /// effective mass × ω² (the soft step's stiffness), however heavy what it carried: a weight a thousand times its two
        /// links' mass opened their hinges by 8.8 mm, and more passes did not help. Solved together, each joint is as stiff
        /// as the whole chain it holds back. K = J M⁻¹ Jᵀ over the rows is banded (rows ordered along the chain,
        /// Cuthill–McKee), factored once a substep and again after the arms turn (banded Cholesky, n·b²) and solved each pass
        /// (n·b). Limits, drives, springs and friction stay rows of their own; a flexible body's material (a hard point) is
        /// solved one by one as before. A closed loop (a parallelogram linkage, a delta robot's arms) holds some of its units
        /// twice: K is singular there, and the factor leaves out each unit the units before it already hold (its pivot only
        /// rounding), as a rank-revealing factor does; the rest hold it.
        /// </summary>
        private sealed partial class JointChain
        {
            // a unit: a row of _rows (≥ 0), or one axis of a point block, −(1 + 3·point + axis)
            public int[] Units = Array.Empty<int>();
            public int Count, Band, Leader;   // the leader: the unit whose turn in a pass solves the whole chain
            public double[] Factor = Array.Empty<double>();   // [zincir-serit] lower band, unit i's [i − Band … i] in order from i·(Band + 1), the last 1 over the pivot (BandRows)
            public double[] R = Array.Empty<double>(), X = Array.Empty<double>();

            /// <summary>[zincir-kati] How much faster than its velocity says each unit opens over the substep (Mechanics/PhysicsScene.ChainAims.cs).</summary>
            public double[] Aim = Array.Empty<double>();
            public double AimMoved;   // by how much its aim changed when it was last taken
            public bool Gyrates;   // it holds a frame and its fast rotors
            public long AimTick, DriftTick;
            public int AimsAsked;   // (this substep: AimsStand)
            public int DriftOf;   // the point the drift was found for last
            public Vec3 Drift;
            public int Aimed;   // the biased passes since the substep's aim
            public bool Settled;   // [dr-zincir-temas] its aim is left as it is for the substep
            public double Turned;   // and how far (m/s) the last aim went from the one before

            /// <summary>[mafsal-surucu] The rows beside its own that turn or push its bodies: its joints' drives, springs, frictions and limits.</summary>
            public readonly List<int> Drives = new List<int>();

            /// <summary>[dr-zincir-temas] The heavy stacks of contacts on its bodies (Mechanics/PhysicsScene.ChainContacts.cs).</summary>
            public readonly List<int> Stacks = new List<int>();

            /// <summary>Units another set of units already holds (a closed loop's): left out of the system.</summary>
            public bool[] Dropped = Array.Empty<bool>();

            /// <summary>[donum-noktasi] The units that close a loop, whether there are any, and how weak one may be in this substep (Mechanics/PhysicsScene.ChangePoints.cs).</summary>
            public bool[] Closes = Array.Empty<bool>();
            public bool Loops;
            public bool Repeats;   // [zincir-serit] two of its joints hold one pair of bodies, or it loops: only then can a unit repeat others
            public double Window;

            /// <summary>[capraz] How weak each closing unit is now and was a substep before (the square of its sine), and how many of them held before it then.</summary>
            public double[] Pivot = Array.Empty<double>(), LastPivot = Array.Empty<double>();
            public int[] Before = Array.Empty<int>();

            /// <summary>[capraz] How a closing unit's error goes with its lever and how fast it is mended besides (1/s); whether any does in this substep.</summary>
            public double[] Lean = Array.Empty<double>(), Mend = Array.Empty<double>(), Off = Array.Empty<double>();
            public bool Leans;
            public double Spin;   // how fast its joints turn (rad/s)

            /// <summary>[zincir-birim] Each unit's Jacobian as the chain was last factored (<see cref="NoteUnits"/>).</summary>
            public UnitJac[] Jac = Array.Empty<UnitJac>();
        }

        /// <summary>
        /// [zincir-birim] A unit's Jacobian with its two bodies' answers, taken once when its chain is factored. K's entry between two
        /// units took both Jacobians from the rows and points again (a point's by two cross products) and a body's inverse inertia on
        /// the angular part again, for each of the n·(band + 1) entries, twice a factoring and two factorings a substep: a car's one
        /// chain of 20 units spent a quarter of the scene's step on it. The same numbers by the same sums, each made once.
        /// </summary>
        private struct UnitJac
        {
            public int P, C;
            public bool MovesP, MovesC;
            public double InvMassP, InvMassC;
            public Vec3 LP, AP, LC, AC;
            public Vec3 IAP, IAC;   // the body's inverse inertia on the angular part
        }

        private void NoteUnits(JointChain ch)
        {
            int n = ch.Count;
            if (ch.Jac.Length < n) ch.Jac = new UnitJac[Math.Max(n, ch.Units.Length)];
            for (int i = 0; i < n; i++)
            {
                ref var q = ref ch.Jac[i];
                UnitJacobian(ch.Units[i], out q.P, out q.C, out q.LP, out q.AP, out q.LC, out q.AC);
                q.MovesP = Moves(q.P);
                q.MovesC = Moves(q.C);
                q.InvMassP = q.MovesP ? _state[q.P].InvMass : 0;
                q.InvMassC = q.MovesC ? _state[q.C].InvMass : 0;
                q.IAP = q.MovesP ? _state[q.P].InvI * q.AP : Vec3.Zero;
                q.IAC = q.MovesC ? _state[q.C].InvI * q.AC : Vec3.Zero;
            }
        }

        /// <summary>
        /// [zincir-birim] The largest difference between the chains' tables and the rows and points themselves, over every entry of
        /// every chain's K, plain and shaped (for tests: none, to the bit, while the rows stand as they were factored).
        /// </summary>
        internal double UnitTablesOff(out int entries)
        {
            double off = 0;
            entries = 0;
            for (int k = 0; k < _jointChainCount; k++)
            {
                var ch = _jointChains[k];
                for (int i = 0; i < ch.Count; i++)
                    for (int j = Math.Max(0, i - ch.Band); j <= i; j++)
                    {
                        off = Math.Max(off, Math.Abs(Coupled(ch, i, j, false) - JointCoupled(ch.Units[i], ch.Units[j])));
                        off = Math.Max(off, Math.Abs(Coupled(ch, i, j, true) - JointCoupled(ch.Units[i], ch.Units[j], true)));
                        entries++;
                    }
            }

            return off;
        }

        /// <summary>
        /// [zincir-serit] Of the chains whose joints were not asked in this substep whether they repeat others, or were asked before the bodies
        /// moved, how many units would be told apart otherwise now (for tests: none).
        /// </summary>
        internal int RepeatsMissed(out int asked)
        {
            int missed = 0;
            asked = 0;
            for (int k = 0; k < _jointChainCount; k++)
            {
                var ch = _jointChains[k];
                if (ch.Loops) continue;
                var was = (bool[])ch.Dropped.Clone();
                for (int i = 0; i < ch.Count; i++) ch.Dropped[i] = false;
                Cholesky(ch, true, 1e-6);
                for (int i = 0; i < ch.Count; i++)
                {
                    if (ch.Dropped[i] != was[i]) missed++;
                    ch.Dropped[i] = was[i];
                    asked++;
                }

                Cholesky(ch, false, 1e-13);
            }

            return missed;
        }

        /// <summary>[zincir-birim] K's entry between two of a chain's units, from its table (<see cref="JointCoupled"/>'s sums in its order).</summary>
        private static double Coupled(JointChain ch, int i, int j, bool shape)
        {
            ref var u = ref ch.Jac[i];
            ref var w = ref ch.Jac[j];
            double k = 0;
            if (u.MovesP)
            {
                double scale = shape ? 1 / u.InvMassP : 1;
                if (u.P == w.P) k += (u.LP.Dot(w.LP) * u.InvMassP + u.AP.Dot(w.IAP)) * scale;
                if (u.P == w.C) k += (u.LP.Dot(w.LC) * u.InvMassP + u.AP.Dot(w.IAC)) * scale;
            }

            if (u.MovesC)
            {
                double scale = shape ? 1 / u.InvMassC : 1;
                if (u.C == w.P) k += (u.LC.Dot(w.LP) * u.InvMassC + u.AC.Dot(w.IAP)) * scale;
                if (u.C == w.C) k += (u.LC.Dot(w.LC) * u.InvMassC + u.AC.Dot(w.IAC)) * scale;
            }

            return k;
        }

        /// <summary>Joints joined through a moving body are solved together from this many (a large number turns it off).</summary>
        internal int JointChainsFrom { get; set; } = 1;

        /// <summary>Largest n·b² a joint chain's factor may cost; beyond it its joints are solved one by one.</summary>
        private const double JointChainWork = 4e6;

        private readonly List<JointChain> _jointChains = new List<JointChain>();
        private int _jointChainCount;
        private int[] _jointChainOfRow = new int[8], _jointChainOfPoint = new int[8];
        private long _jointChainSignature;
        private bool _jointChainKnown;
        private readonly List<int> _jointUnits = new List<int>();

        /// <summary>[d2-1] How many joint chains this substep solves as one (for tests and the profiler).</summary>
        internal int JointChains => _jointChainCount;

        private bool Chained(ref Row r) => r.Type == RowType.Equality && !Joints[r.Joint].HardPoint && Moves(r.P) | Moves(r.C);

        private bool Chained(ref PointRow p) => !Joints[p.Joint].HardPoint && Moves(p.P) | Moves(p.C);

        /// <summary>Finds the chains among this substep's joint rows and factors each one's system (after the islands, which set the rows' unit responses).</summary>
        private void BuildJointChains(double h)
        {
            if (_stackCount > 0) NoteUnderStacks();
            FindJointChains();
            if (_jointChainCount == 0) return;
            LoosenLoopedChains();
            NoteChainDrives();
            NoteStackChains();
            _aimSubstep++;
            if (_turnsAt.Length < Bodies.Count)
            {
                int most = 2 * Bodies.Count;
                (_turnsAt, _aimInertiaAt, _turnsBy, _turnsAside, _aimInertia) = (new long[most], new long[most], new Vec3[most], new Vec3[most], new Mat3[most]);
                (_turnedAt, _turned, _turnedOn) = (new long[most], new Quat[most], new Quat[most]);
            }

            for (int k = 0; k < _jointChainCount; k++)
            {
                AimFromStart(_jointChains[k], h);
                _jointChains[k].Aimed = _jointChains[k].AimsAsked = 0;
                LeanJointChain(_jointChains[k], h);
            }
            // A hinge's limit, drive or spring is solved on its own point's manifold (a Schur mass and a compensating push on
            // the point). Where the point is a chain's, the chain holds it each pass: the row is a plain one. Kept, a loop
            // that left the point out (the shaft's other bearing holds it) took the row's push and gave it back: a pinion
            // driven at its speed rolled its cart 5 % too far.
            for (int i = 0; i < _rowCount; i++)
            {
                ref var r = ref _rows[i];
                if (r.PointPlus1 <= 0 || _jointChainOfPoint[r.PointPlus1 - 1] < 0) continue;
                r.PointPlus1 = 0;
                r.Mass = RowMass(r.P, r.C, r.LP, r.AP, r.LC, r.AC);
            }
        }

        private readonly HashSet<int> _chainBodies = new HashSet<int>();
        private readonly HashSet<long> _chainJoined = new HashSet<long>();

        /// <summary>A pair of solver bodies as one key, either way round, the world and every still body as one ground (−1).</summary>
        private long Joined(int a, int b)
        {
            if (a < 0 || !Moves(a)) a = -1;
            if (b < 0 || !Moves(b)) b = -1;
            if (a > b) (a, b) = (b, a);
            return (a + 1L) * 1_000_003L + b + 1L;
        }

        private int[] _chainOfBody = Array.Empty<int>();
        private Vec3[] _drivenV = Array.Empty<Vec3>(), _drivenW = Array.Empty<Vec3>();

        /// <summary>[mafsal-surucu] Each chain's drives in this substep: the joints' rows on its bodies that are not its own.</summary>
        private void NoteChainDrives()
        {
            int count = Bodies.Count;
            if (_chainOfBody.Length < count)
            {
                _chainOfBody = new int[2 * count];
                _drivenV = new Vec3[2 * count];
                _drivenW = new Vec3[2 * count];
            }

            for (int i = 0; i < count; i++) _chainOfBody[i] = -1;
            for (int k = 0; k < _jointChainCount; k++)
            {
                var ch = _jointChains[k];
                ch.Drives.Clear();
                for (int i = 0; i < ch.Count; i++)
                {
                    UnitBodies(ch.Units[i], out int p, out int c);
                    if (p >= 0 && Moves(p)) _chainOfBody[p] = k;
                    if (c >= 0 && Moves(c)) _chainOfBody[c] = k;
                }
            }

            for (int i = 0; i < _rowCount; i++)
            {
                ref var r = ref _rows[i];
                if (r.Type == RowType.Equality || _jointChainOfRow[i] >= 0) continue;
                int a = r.P >= 0 ? _chainOfBody[r.P] : -1, b = r.C >= 0 ? _chainOfBody[r.C] : -1;
                if (a >= 0) _jointChains[a].Drives.Add(i);
                if (b >= 0 && b != a) _jointChains[b].Drives.Add(i);
            }

        }

        /// <summary>
        /// [dr-zincir-temas] A chain's banded system holds its joints alone, along the chain: a contact between two of its own
        /// bodies closes a loop the band cannot hold, and so does one between its body and the floor or a still body when the
        /// chain is itself held to the world or a still body. The two fed each other in every pass (×32 a pass: a hinged chain folding
        /// onto itself went from 3 m/s to 10²¹ in one step as its fourth link touched its first). Such a chain is solved row by
        /// row with that contact in this substep, and found again in the next. A contact beside a single joint of the chain (the
        /// two bodies it joins, the ground counted as one) closes no loop through it: a model plane's servo horns touching the
        /// tail boom their servos are fixed to loosened its chain all flight long, and the row-by-row solve flew it elsewhere.
        /// <para>
        /// [temasla-kapanan-dongu] They fed each other for the contact took the body for a free one. Where a chain's answer is kept
        /// (Mechanics/PhysicsScene.ChainAnswers.cs) a contact meets what all the chain is to it, and the chain stays whole. Row by row its
        /// joints give as springs do under what the contact pushes: a crank whose block slid between two plates lost 77 % of its
        /// energy in ten turns, and 0.02 % with a slide in their place.
        /// </para>
        /// </summary>
        private void LoosenLoopedChains()
        {
            if (_contactCount == 0) return;
            for (int k = 0; k < _jointChainCount; k++)
            {
                var ch = _jointChains[k];
                if (ch.Count == 0) continue;
                _chainBodies.Clear();
                _chainJoined.Clear();
                bool anchored = false;   // held to the world or a still body: the floor and the still bodies are one with it
                for (int i = 0; i < ch.Count; i++)
                {
                    UnitBodies(ch.Units[i], out int p, out int c);
                    if (p >= 0 && Moves(p)) _chainBodies.Add(p);
                    else anchored = true;
                    if (c >= 0 && Moves(c)) _chainBodies.Add(c);
                    else anchored = true;
                    _chainJoined.Add(Joined(p, c));
                }

                bool looped = false;
                for (int i = 0; i < _contactCount && !looped; i++)
                {
                    if (_stackCount > 0 && _stackOf[i] >= 0 && _stackPool[_stackOf[i]].Hung) continue;   // one system with the chain
                    ref var ct = ref _contacts[i];
                    bool a = ct.SA >= 0 && _chainBodies.Contains(ct.SA), b = ct.SB >= 0 && _chainBodies.Contains(ct.SB);
                    bool aStill = ct.SA < 0 || !Moves(ct.SA), bStill = ct.SB < 0 || !Moves(ct.SB);
                    looped = (a && b && ct.SA != ct.SB || anchored && (a && bStill || b && aStill)) && !_chainJoined.Contains(Joined(ct.SA, ct.SB));
                }

                if (!looped) continue;
                if (_chainBodies.Count <= MostAnswering)
                {
                    if (MultiRate) LimitLoop(ch);   // [temasla-kapanan-dongu] Mechanics/PhysicsScene.ChangePoints.cs
                    continue;
                }

                for (int i = 0; i < ch.Count; i++)
                {
                    int u = ch.Units[i];
                    if (u >= 0) _jointChainOfRow[u] = -1;
                    else _jointChainOfPoint[(-u - 1) / 3] = -1;
                }

                ch.Count = 0;
                _jointChainKnown = false;   // found again in the next substep, the contact gone or not
                LoosenedChains++;
            }
        }

        /// <summary>[dr-zincir-temas] How many times a chain was solved row by row for a contact between its own bodies.</summary>
        internal long LoosenedChains { get; private set; }

        private void FindJointChains()
        {
            if (_jointChainOfRow.Length < _rowCount) _jointChainOfRow = new int[2 * _rowCount];
            if (_jointChainOfPoint.Length < _pointCount) _jointChainOfPoint = new int[2 * _pointCount];
            for (int i = 0; i < _rowCount; i++) _jointChainOfRow[i] = -1;
            for (int i = 0; i < _pointCount; i++) _jointChainOfPoint[i] = -1;
            if (JointChainsFrom < 1 || _rowCount + _pointCount == 0)
            {
                // [zincir-unutma] no joint is solved this substep (all held, or asleep): there are no chains, and the ones
                // known from before are not known for the next search. Left known, the joints that came back with the same
                // units on the same bodies were taken as "the same chains", of which there were now none: a mechanism let
                // go from a hold was solved joint by joint from then on.
                _jointChainCount = 0;
                _jointChainKnown = false;
                return;
            }

            // the units: every rigid row and every axis of a point block, of a joint that is not a flexible body's material
            var units = _jointUnits;
            units.Clear();
            for (int i = 0; i < _rowCount; i++)
                if (Chained(ref _rows[i]) && !(_flexBlockCount > 0 && _flexBlockOfRow[i] >= 0)) units.Add(i);
            for (int t = 0; t < _pointCount; t++)
                if (Chained(ref _points[t]) && !(_flexBlockCount > 0 && _flexBlockOfPoint[t] >= 0))
                    for (int a = 0; a < 3; a++) units.Add(-(1 + 3 * t + a));

            // [perf] the same units on the same bodies as the last substep: the same chains, only K changed (the bodies turned)
            long signature = units.Count;
            foreach (int u in units)
            {
                UnitBodies(u, out int p, out int c);
                signature = (signature * 1000003 + u) * 1000003 + ((p + 2) * 65537 + c) * 4 + (Moves(p) ? 2 : 0) + (Moves(c) ? 1 : 0) + (UnderStack(p) || UnderStack(c) ? 131 : 0) + (LongArmed(u) ? 257 : 0);
            }

            for (int i = 0; i < _couplingCount; i++)
            {
                ref var r = ref _couplingRows[i];
                for (int m = 0; m < r.Count; m++)
                    if (Body(ref r, m) is var b && Moves(b)) signature = signature * 1000003 + 65537 * (m + 1) + b;
            }

            if (signature == _jointChainSignature && _jointChainKnown)
            {
                bool all = true;
                for (int k = 0; k < _jointChainCount && all; k++)
                {
                    _jointChains[k].Window = ChangePointWindow(_jointChains[k]);
                    all = FactorJointChain(_jointChains[k]);
                }

                if (all)
                {
                    for (int k = 0; k < _jointChainCount; k++) Mark(_jointChains[k]);
                    return;
                }
            }

            _jointChainSignature = signature;
            _jointChainKnown = true;
            _jointChainCount = 0;
            if (units.Count < 2) return;

            // units by the moving bodies they act on: two units on one such body are coupled
            var unitsOf = new Dictionary<int, List<int>>();
            for (int k = 0; k < units.Count; k++)
            {
                UnitBodies(units[k], out int p, out int c);
                if (Moves(p)) Add(p, k);
                if (Moves(c)) Add(c, k);
            }

            void Add(int body, int k)
            {
                if (!unitsOf.TryGetValue(body, out var list)) unitsOf[body] = list = new List<int>(6);
                list.Add(k);
            }

            var near = new List<int>?[units.Count];
            List<int> Near(int k)
            {
                if (near[k] != null) return near[k]!;
                var result = new List<int>();
                UnitBodies(units[k], out int p, out int c);
                foreach (int body in new[] { p, c })
                {
                    if (!Moves(body)) continue;
                    foreach (int other in unitsOf[body])
                        if (other != k && !result.Contains(other)) result.Add(other);
                }

                result.Sort();
                return near[k] = result;
            }

            var seen = new bool[units.Count];
            var queue = new List<int>();
            var parts = new List<List<int>>();
            for (int start = 0; start < units.Count; start++)
            {
                if (seen[start]) continue;
                var component = new List<int>();
                var stack = new Stack<int>();
                stack.Push(start);
                seen[start] = true;
                while (stack.Count > 0)
                {
                    int k = stack.Pop();
                    component.Add(k);
                    foreach (int m in Near(k))
                    {
                        if (seen[m]) continue;
                        seen[m] = true;
                        stack.Push(m);
                    }
                }

                parts.Add(component);
            }

            JoinGeared(parts);
            foreach (var component in parts)
            {
                if (component.Count == 0) continue;
                // how many joints it holds together: one joint's rows stay its own (its point block and turns as before)
                var joints = new HashSet<int>();
                foreach (int k in component) joints.Add(UnitJoint(units[k]));
                if (joints.Count < JointChainsFrom)
                {
                    bool under = false;
                    foreach (int k in component)
                    {
                        UnitBodies(units[k], out int p, out int c);
                        under |= UnderStack(p) || UnderStack(c) || LongArmed(units[k]);
                    }

                    if (!under) continue;
                }

                // Cuthill–McKee from a unit with the fewest neighbours (a chain's free end), for each part that only a gear joins to the rest
                var placed = new Dictionary<int, int>(component.Count);
                queue.Clear();
                for (int q = 0; q < component.Count; q++)
                {
                    if (q == queue.Count)
                    {
                        int first = -1, fewest = int.MaxValue;
                        foreach (int k in component)
                        {
                            if (placed.ContainsKey(k)) continue;
                            int d = Near(k).Count;
                            if (d < fewest || (d == fewest && k < first)) (fewest, first) = (d, k);
                        }

                        placed[first] = q;
                        queue.Add(first);
                    }

                    var next = new List<int>(Near(queue[q]));
                    next.Sort((a, b) =>
                    {
                        int byDegree = Near(a).Count.CompareTo(Near(b).Count);
                        return byDegree != 0 ? byDegree : a.CompareTo(b);
                    });
                    foreach (int k in next)
                    {
                        if (placed.ContainsKey(k)) continue;
                        placed[k] = queue.Count;
                        queue.Add(k);
                    }
                }

                int n = queue.Count, band = 0;
                for (int i = 0; i < n; i++)
                    foreach (int k in Near(queue[i]))
                        band = Math.Max(band, Math.Abs(placed[k] - i));

                if ((double)n * band * band > JointChainWork) continue;
                var chain = NextJointChain(n, band);
                int leaderRow = int.MaxValue, leaderPoint = int.MaxValue;
                for (int i = 0; i < n; i++)
                {
                    int u = units[queue[i]];
                    chain.Units[i] = u;
                    if (u >= 0) leaderRow = Math.Min(leaderRow, u);
                    else leaderPoint = Math.Min(leaderPoint, (-u - 1) / 3);
                }

                // the first rigid row in the pass's order, or (a chain of ball joints) its first point block
                chain.Leader = leaderRow != int.MaxValue ? leaderRow : -(1 + 3 * leaderPoint);
                FindClosingUnits(chain);
                chain.Window = ChangePointWindow(chain);
                if (!FactorJointChain(chain))
                {
                    _jointChainCount--;   // nothing left once the repeats are out: its rows one by one
                    continue;
                }

                Mark(chain);
            }

            // [disli-zincir] What gears, belts and screws join is one chain, when a chain's answer is worked out for that many: a screw between its nut's slide
            // and its motor's shaft, solved in turn with either's joints, took thirteen passes to settle. All of it or none: a train of a
            // hundred gears is one system of its own (Mechanics/PhysicsScene.CouplingChains.cs), and lost its ratio cut into sixteens.
            void JoinGeared(List<List<int>> all)
            {
                if (_couplingCount == 0 || all.Count < 2) return;
                var partOf = new Dictionary<int, int>();
                var bodies = new int[all.Count];
                for (int p = 0; p < all.Count; p++)
                    foreach (int k in all[p])
                    {
                        UnitBodies(units[k], out int a, out int b);
                        if (Moves(a) && partOf.TryAdd(a, p)) bodies[p]++;
                        if (Moves(b) && partOf.TryAdd(b, p)) bodies[p]++;
                    }

                var into = new int[all.Count];
                for (int p = 0; p < into.Length; p++) into[p] = p;
                int Root(int p) => into[p] == p ? p : into[p] = Root(into[p]);
                for (int i = 0; i < _couplingCount; i++)
                {
                    ref var r = ref _couplingRows[i];
                    int to = -1;
                    for (int m = 0; m < r.Count; m++)
                    {
                        int body = Body(ref r, m);
                        if (!Moves(body) || !partOf.TryGetValue(body, out int p)) continue;
                        p = Root(p);
                        if (to < 0) to = p;
                        if (p == to) continue;
                        (int low, int high) = p < to ? (p, to) : (to, p);
                        bodies[low] += bodies[high];
                        into[high] = low;
                        to = low;
                    }
                }

                for (int p = 0; p < into.Length; p++)
                {
                    if (Root(p) == p || bodies[Root(p)] > MostAnswering) continue;
                    all[Root(p)].AddRange(all[p]);
                    all[p].Clear();
                }
            }

            void Mark(JointChain ch)
            {
                int index = _jointChains.IndexOf(ch);
                for (int i = 0; i < ch.Count; i++)
                {
                    int u = ch.Units[i];
                    if (u >= 0) _jointChainOfRow[u] = index;
                    else _jointChainOfPoint[(-u - 1) / 3] = index;
                }
            }
        }

        /// <summary>[d2-1] The chains' systems again with the arms where they are now (before the relaxation).</summary>
        private void RefactorJointChains()
        {
            for (int k = 0; k < _jointChainCount; k++)
            {
                var ch = _jointChains[k];
                foreach (int s in ch.Stacks)
                {
                    var st = _stackPool[s];
                    st.Full.Ready = st.Normals.Ready = false;
                    st.SetCount = 0;   // [yigin-carpan] what was factored of the old one goes with it
                }
                if (FactorJointChain(ch, true)) continue;
                // nothing left of it (cannot happen while one unit stands): its rows one by one for the relaxation
                for (int i = 0; i < ch.Count; i++)
                {
                    int u = ch.Units[i];
                    if (u >= 0) _jointChainOfRow[u] = -1;
                    else _jointChainOfPoint[(-u - 1) / 3] = -1;
                }

                ch.Count = 0;
            }
        }

        /// <summary>
        /// [uzun-kol] Whether a unit holds a body by an arm far longer than the body's radius of gyration (m·r²/I over
        /// <see cref="LongArm"/>): a weight at the end of a thin rod. The pull at the anchor is then nearly all a turn, which the joint's
        /// turning rows hold, and one after the other the two never settle: the joint is solved together though it is alone.
        /// </summary>
        private bool LongArmed(int u)
        {
            if (u >= 0)
            {
                ref var r = ref _rows[u];
                return (r.LP.X != 0 || r.LP.Y != 0 || r.LP.Z != 0) && (Turns(r.P, r.AP, r.LP.Dot(r.LP)) || Turns(r.C, r.AC, r.LC.Dot(r.LC)));
            }

            if ((-u - 1) % 3 != 0) return false;   // a point once, not for each of its axes
            ref var pt = ref _points[(-u - 1) / 3];
            return Swings(pt.P, pt.RP) || Swings(pt.C, pt.RC);

            bool Turns(int body, Vec3 a, double l) => Moves(body) && a.Dot(_state[body].InvI * a) > LongArm * l * _state[body].InvMass;

            // over the three axes: whichever way the body lies
            bool Swings(int body, Vec3 arm)
            {
                if (!Moves(body)) return false;
                ref var inv = ref _state[body].InvI;
                return arm.Dot(arm) * inv.Trace - arm.Dot(inv * arm) > 2 * LongArm * _state[body].InvMass;
            }
        }

        private const double LongArm = 100;   // [uzun-kol] ten radii of gyration; under it a lone joint's rows settle to a few µm on their own

        private JointChain NextJointChain(int count, int band)
        {
            if (_jointChainCount == _jointChains.Count) _jointChains.Add(new JointChain());
            var c = _jointChains[_jointChainCount++];
            c.Count = count;
            c.Band = band;
            if (c.Units.Length < count) c.Units = new int[count];
            if (c.R.Length < count)
            {
                c.R = new double[count];
                c.X = new double[count];
                c.Aim = new double[count];
            }

            int size = count * (band + 1);
            if (c.Factor.Length < size) c.Factor = new double[size];
            if (c.Dropped.Length < count)
            {
                c.Dropped = new bool[count];
                c.Closes = new bool[count];
                c.Pivot = new double[count];
                c.LastPivot = new double[count];
                c.Lean = new double[count];
                c.Off = new double[count];
                c.Mend = new double[count];
                c.Before = new int[count];
            }

            Array.Clear(c.LastPivot, 0, count);
            foreach (var was in c.Began) (was.Axes, was.Touches, was.Step) = (0, 0, 0);
            return c;
        }

        private void UnitBodies(int u, out int p, out int c)
        {
            if (u >= 0)
            {
                p = _rows[u].P;
                c = _rows[u].C;
            }
            else
            {
                ref var pr = ref _points[(-u - 1) / 3];
                p = pr.P;
                c = pr.C;
            }
        }

        private int UnitJoint(int u) => u >= 0 ? _rows[u].Joint : _points[(-u - 1) / 3].Joint;

        private static Vec3 Axis(int a) => a == 0 ? Vec3.UnitX : a == 1 ? Vec3.UnitY : Vec3.UnitZ;

        /// <summary>A unit's Jacobian: its linear and angular parts on the parent and the child.</summary>
        private void UnitJacobian(int u, out int p, out int c, out Vec3 lp, out Vec3 ap, out Vec3 lc, out Vec3 ac)
        {
            if (u >= 0)
            {
                ref var r = ref _rows[u];
                p = r.P;
                c = r.C;
                lp = r.LP;
                ap = r.AP;
                lc = r.LC;
                ac = r.AC;
                return;
            }

            int t = (-u - 1) / 3;
            var e = Axis((-u - 1) % 3);
            ref var pr = ref _points[t];
            p = pr.P;
            c = pr.C;
            lp = -e;
            ap = -pr.RP.Cross(e);
            lc = e;
            ac = pr.RC.Cross(e);
        }

        /// <summary>
        /// K's entry between two units: the effective inverse mass through the moving bodies they share. Shaped
        /// (<paramref name="shape"/>), each body counts as of unit mass with its own radii of gyration: the geometry alone,
        /// whatever the masses, to tell which units repeat others.
        /// </summary>
        private double JointCoupled(int u, int w, bool shape = false)
        {
            UnitJacobian(u, out int pu, out int cu, out var lpu, out var apu, out var lcu, out var acu);
            UnitJacobian(w, out int pw, out int cw, out var lpw, out var apw, out var lcw, out var acw);
            double k = 0;
            void Term(int body, Vec3 la, Vec3 aa, int other, Vec3 lb, Vec3 ab)
            {
                if (body != other || !Moves(body)) return;
                ref var s = ref _state[body];
                double scale = shape ? 1 / s.InvMass : 1;
                k += (la.Dot(lb) * s.InvMass + aa.Dot(s.InvI * ab)) * scale;
            }

            Term(pu, lpu, apu, pw, lpw, apw);
            Term(pu, lpu, apu, cw, lcw, acw);
            Term(cu, lcu, acu, pw, lpw, apw);
            Term(cu, lcu, acu, cw, lcw, acw);
            return k;
        }

        /// <summary>
        /// Banded Cholesky of the chain's K (in place in its factor), the units that repeat others left out (their row and
        /// column the identity's); false when every unit is.
        /// Which units repeat others is the geometry's question, asked of K shaped (every body of unit mass): a unit whose pivot
        /// there is under a millionth of its own entry adds nothing the units before it do not hold (a shaft's second bearing,
        /// coaxial with its first to within 0.1 % of their spacing). Asked of K itself the masses answered too: under a weight
        /// 100 000 times its links' mass a link's own pivot is 10⁻⁵ of its entry and yet holds; and a second bearing a few
        /// micrometres off its first's axis, kept, held the shaft as misaligned bearings do (a driven pinion slowed 3.5 %).
        /// </summary>
        private bool FactorJointChain(JointChain ch, bool again = false)
        {
            int n = ch.Count;
            if (n == 0) return false;
            var dropped = ch.Dropped;
            // [zincir-serit] Joints that hold each body once, from one side, repeat nothing. A shaft's second bearing repeats its first's
            // however the two have turned: asked once a substep. In a closed loop it changes with the turn.
            bool known = !ch.Repeats || again && !ch.Loops;
            if (!known || !again)
                for (int i = 0; i < n; i++) dropped[i] = false;
            NoteUnits(ch);   // [zincir-birim]
            if (!known) Cholesky(ch, true, 1e-6);   // (and what is near a change point, within the substep's window)
            return Cholesky(ch, false, 1e-13) > 0;
        }

        /// <summary>The band's factor of K (shaped or not), leaving out the units already out and those whose pivot is under <paramref name="least"/> of their entry; the units kept.</summary>
        private int Cholesky(JointChain ch, bool shape, double least)
        {
            int n = ch.Count, b = ch.Band, w = b + 1, kept = 0;
            var f = ch.Factor;
            var dropped = ch.Dropped;
            for (int i = 0; i < n; i++)
            {
                int from = Math.Max(0, i - b), row = i * w + b - i;   // unit k's entry in row i at row + k
                if (dropped[i])
                {
                    for (int k = from; k < i; k++) f[row + k] = 0;
                    f[row + i] = 1;
                    continue;
                }

                for (int j = from; j <= i; j++)
                {
                    if (j < i && dropped[j])
                    {
                        f[row + j] = 0;
                        continue;
                    }

                    // (row j's band reaches further back than row i's)
                    double kij = Coupled(ch, i, j, shape);
                    double sum = j == from ? kij : kij - BandRows.Dot(ref f[row + from], ref f[j * w + b - j + from], j - from);
                    if (i == j)
                    {
                        if (shape && ch.Closes[i]) ch.Pivot[i] = sum / kij;
                        if (sum > (shape && ch.Closes[i] ? Math.Max(least, ch.Window) : least) * kij)
                        {
                            f[row + i] = 1 / Math.Sqrt(sum);
                            kept++;
                            continue;
                        }

                        // what is left of it the units before it already hold
                        dropped[i] = true;
                        for (int k = from; k < i; k++) f[row + k] = 0;
                        f[row + i] = 1;
                    }
                    else f[row + j] = sum * f[j * w + b];
                }
            }

            return kept;
        }

        /// <summary>
        /// One pass over a chain: every unit's error at once, K·x = ċ + its aim + β·C, and λ = −x. [zincir-kati] No soft step's give:
        /// what the joints hold is known all together, and only what is left of an old error is taken back over some substeps.
        /// </summary>
        private void SolveJointChain(JointChain ch, bool useBias, double biasRate, double impulseScale)
        {
            TakeGiven(ch);   // [zincir-yanit] Mechanics/PhysicsScene.ChainAnswers.cs
            // [rotor-girdap] a frame turns by what its fast rotors carry, and they by its turn: what the joints aim at and what they push
            // follow each other, half as far off each time, and settle here
            bool first = ch.Aimed == 0;
            SolveJointChainOnce(ch, useBias, biasRate, impulseScale);
            if (!useBias || first) return;
            double enough = Math.Max(SettledSpeed, ch.AimMoved) * 0.01;   // (what the pass's own rows leave of the aims is more)
            for (int round = 0; round < 24 && ch.Gyrates && ch.AimMoved > enough; round++) SolveJointChainOnce(ch, true, biasRate, impulseScale);
            if (ch.TouchCount == 0) return;
            ch.AimTick = _aimSubstep * 4096 + 2048 + ch.Aimed;   // (as the joints leave them)
            AimTouches(ch, _pass.H);   // [iz-amac] Mechanics/PhysicsScene.ChainRows.cs
        }

        private void SolveJointChainOnce(JointChain ch, bool useBias, double biasRate, double impulseScale)
        {
            int n = ch.Count;
            var y = ch.R;
            bool aimed = useBias && ch.Aimed++ > 0;
            if (aimed) AimJointChain(ch, _pass.H);   // the later passes at the velocities the passes leave
            for (int i = 0; i < n; i++)
            {
                int u = ch.Units[i];
                ref var q = ref ch.Jac[i];   // [zincir-birim]
                ref var sc = ref _state[q.C];
                double cdot = q.LC.Dot(sc.V) + q.AC.Dot(sc.W);
                if (q.P >= 0)
                {
                    ref var sp = ref _state[q.P];
                    cdot += q.LP.Dot(sp.V) + q.AP.Dot(sp.W);
                }

                double err = u >= 0 ? _rows[u].Err : Component(_points[(-u - 1) / 3].Err, (-u - 1) % 3);
                if (u < 0) cdot += Component(OwnSpeed(ref _points[(-u - 1) / 3]), (-u - 1) % 3);
                y[i] = ch.Dropped[i] ? 0 : useBias ? cdot + ch.Aim[i] + biasRate * err : cdot;
            }

            var x = ch.X;
            if (ch.Leans)
                for (int i = 0; i < n; i++)
                    ch.Off[i] = ch.Dropped[i] ? 0 : ch.Units[i] is var v && v >= 0 ? _rows[v].Err : Component(_points[(-v - 1) / 3].Err, (-v - 1) % 3);
            Substitute(ch, y, x, ch.Leans, useBias);
            for (int i = 0; i < n; i++)
            {
                int u = ch.Units[i];
                if (ch.Dropped[i])
                {
                    // a left-out unit lets go of what it carried, as a soft row does (relaxing, it is left)
                    if (!useBias) continue;
                    if (u >= 0)
                    {
                        ref var rd = ref _rows[u];
                        double give = -impulseScale * rd.Acc;
                        rd.Acc += give;
                        ApplyRow(ref rd, give);
                    }
                    else
                    {
                        int td = (-u - 1) / 3, ad = (-u - 1) % 3;
                        ref var pd = ref _points[td];
                        var jd = Joints[pd.Joint];
                        var give = Axis(ad) * (-impulseScale * Component(jd.PointImpulse, ad));
                        jd.PointImpulse += give;
                        ApplyJointImpulse(pd.P, pd.C, pd.RP, pd.RC, give);
                    }

                    continue;
                }

                if (u >= 0)
                {
                    ref var r = ref _rows[u];
                    r.Acc -= x[i];
                    ApplyRow(ref r, -x[i]);
                }
                else
                {
                    int t = (-u - 1) / 3, a = (-u - 1) % 3;
                    ref var pr = ref _points[t];
                    var j = Joints[pr.Joint];
                    var imp = Axis(a) * -x[i];
                    j.PointImpulse += imp;
                    ApplyJointImpulse(pr.P, pr.C, pr.RP, pr.RC, imp);
                }
            }
        }

        /// <summary>The chain's system solved for <paramref name="rhs"/> into <paramref name="x"/>: L y = rhs, then Lᵀ x = y (in place in rhs).</summary>
        private static void Substitute(JointChain ch, double[] rhs, double[] x, bool lean = false, bool mend = false)
        {
            // (a left-out unit's row and column are the identity's, its right side 0)
            int n = ch.Count, b = ch.Band, w = b + 1;
            var f = ch.Factor;
            for (int i = 0; i < n; i++)
            {
                int from = Math.Max(0, i - b), row = i * w + b - i;
                rhs[i] = (rhs[i] - BandRows.Dot(ref f[row + from], ref rhs[from], i - from)) * f[row + i];
                if (!lean) continue;
                // [capraz] what the units before a closing one do not hold of its error goes with its lever (LeanJointChain)
                ch.Off[i] = (ch.Off[i] - BandRows.Dot(ref f[row + from], ref ch.Off[from], i - from)) * f[row + i];
                rhs[i] -= (mend ? ch.Lean[i] - ch.Mend[i] : ch.Lean[i]) * ch.Off[i];
            }

            for (int i = n - 1; i >= 0; i--)
            {
                int from = Math.Max(0, i - b), row = i * w + b - i;
                x[i] = rhs[i] * f[row + i];
                BandRows.Take(ref rhs[from], ref f[row + from], x[i], i - from);
            }
        }

        private static double Component(Vec3 v, int a) => a == 0 ? v.X : a == 1 ? v.Y : v.Z;
    }
}
