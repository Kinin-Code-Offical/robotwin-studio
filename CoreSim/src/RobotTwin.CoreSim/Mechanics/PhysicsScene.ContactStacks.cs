using System;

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
    /// load's on the light block, which threw it. A stack is the flat patches and single points around a body whose heaviest
    /// moving neighbour across them is <see cref="StackRatio"/> times its mass or more, joined through such bodies, up to
    /// <see cref="MaxStack"/> points. The points that would have to pull let go a unit (a patch, a point) at a time, the
    /// hardest pulling first (the active set). Where a point's friction would leave its cone (the stack slides) the normals
    /// are solved together and the friction point by point; where the system cannot be read or would move a point ten times
    /// faster than any row asks, the normals too, rigidly, as before.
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
        /// A stack's eigenvalues under this share of its largest are its rank's lack (a patch's coplanar points) and left
        /// out; a heavy body's weak directions (1/m over the light body's 1/m, 10⁻⁵ at 100 000:1) are kept.
        /// </summary>
        private const double StackCutoff = 1e-11;

        /// <summary>
        /// A stack's contact this close apart or closer (m) is touching: held, not closing a gap. Rounding leaves a resting
        /// contact a 10⁻¹⁸ m either side of nought.
        /// </summary>
        private const double StackTouch = 1e-9;

        private sealed class ContactStack
        {
            public readonly int[] Contacts = new int[MaxStack];
            public int N;

            /// <summary>Its patches and single points: their first point and their number of points.</summary>
            public readonly int[] UnitStart = new int[MaxStack], UnitLength = new int[MaxStack];
            public int Units;

            /// <summary>Each point's two bodies as their slots in <see cref="Bodies"/> (−1: fixed or none).</summary>
            public readonly int[] RowA = new int[MaxStack], RowB = new int[MaxStack];
            public readonly int[] Bodies = new int[2 * MaxStack];
            public int BodyCount;
            public readonly Vec3[] Dv = new Vec3[2 * MaxStack], Dw = new Vec3[2 * MaxStack];

            /// <summary>The substep's K and its eigenvectors, normals and friction (3N rows), and the normals' alone (N rows).</summary>
            public readonly PatchCache Full = new PatchCache(3 * MaxStack), Normals = new PatchCache(3 * MaxStack);

            /// <summary>Its points a pass has still to visit since it solved the stack (0: solve it at the next one).</summary>
            public int Left;
        }

        private ContactStack[] _stackPool = Array.Empty<ContactStack>();
        private int _stackCount;

        /// <summary>By contact: its stack's slot in <see cref="_stackPool"/>, or −1.</summary>
        private int[] _stackOf = Array.Empty<int>();

        // the search's working arrays
        private int[] _unitStart = new int[16], _unitLength = new int[16], _unitA = new int[16], _unitB = new int[16], _unitParent = new int[16];
        private int[] _unitRows = new int[16], _unitMembers = new int[16], _rootStack = new int[16];
        private int _unitCount;
        private double[] _heaviest = new double[16];
        private int[] _firstUnit = new int[16];
        private bool[] _treadPoint = new bool[16];

        [ThreadStatic] private static PatchWork? _stackWork;

        private static PatchWork StackWork => _stackWork ??= new PatchWork(3 * MaxStack);

        /// <summary>[dr-kutle-orani] How many contact stacks this substep solves as one (for tests and the profiler).</summary>
        internal int ContactStacks => _stackCount;

        /// <summary>Finds the substep's stacks (after the patches, before the islands).</summary>
        private void PrepareStacks()
        {
            _stackCount = 0;
            if (_stackOf.Length < _contactCount) _stackOf = new int[Math.Max(_contactCount, 2 * _stackOf.Length)];
            for (int i = 0; i < _contactCount; i++) _stackOf[i] = -1;
            if (!(StackRatio > 0) || _contactCount < 2) return;

            // the units: a flat patch, or a single point that is not a tread's, between a moving body and another body
            if (_treadPoint.Length < _contactCount) _treadPoint = new bool[2 * _contactCount];
            Array.Clear(_treadPoint, 0, _contactCount);
            for (int i = 0; i < _contactCount; i++)
            {
                ref var c = ref _contacts[i];
                if (c.TreadCount <= 0) continue;
                _treadPoint[i] = true;
                for (int q = c.TreadFirst; q < c.TreadFirst + c.TreadCount && q < _contactCount; q++)
                    if (q >= 0) _treadPoint[q] = true;
            }

            _unitCount = 0;
            for (int i = 0; i < _contactCount;)
            {
                int run = Math.Max(1, PatchesTogether ? PatchRun(i, _contactCount, null) : 1);
                bool ok = run == 1 || (_patchOf[i] >= 0 && _patchPool[_patchOf[i]].Flat);
                for (int q = 0; q < run && ok; q++)
                    if (_treadPoint[i + q] || _contacts[i + q].Film > 0) ok = false;
                ref var c = ref _contacts[i];
                int sb = c.B >= 0 ? c.SB : -1;
                if (ok && (Moves(c.SA) || Moves(sb)))
                {
                    if (_unitCount == _unitStart.Length) GrowUnits();
                    _unitStart[_unitCount] = i;
                    _unitLength[_unitCount] = run;
                    _unitA[_unitCount] = c.SA;
                    _unitB[_unitCount] = sb;
                    _unitCount++;
                }

                i += run;
            }

            if (_unitCount < 2) return;

            // each moving body's heaviest moving neighbour across them
            int bodies = Bodies.Count;
            if (_heaviest.Length < bodies)
            {
                _heaviest = new double[2 * bodies];
                _firstUnit = new int[2 * bodies];
            }

            for (int u = 0; u < _unitCount; u++)
            {
                int a = _unitA[u], b = _unitB[u];
                _heaviest[a] = 0;
                _firstUnit[a] = -1;
                if (b >= 0)
                {
                    _heaviest[b] = 0;
                    _firstUnit[b] = -1;
                }
            }

            for (int u = 0; u < _unitCount; u++)
            {
                int a = _unitA[u], b = _unitB[u];
                if (!Moves(a) || !Moves(b)) continue;
                _heaviest[a] = Math.Max(_heaviest[a], 1 / _state[b].InvMass);
                _heaviest[b] = Math.Max(_heaviest[b], 1 / _state[a].InvMass);
            }

            // the units round a light body are one stack, and stacks sharing a unit one
            bool any = false;
            for (int u = 0; u < _unitCount; u++) _unitParent[u] = u;
            for (int u = 0; u < _unitCount; u++)
            {
                for (int e = 0; e < 2; e++)
                {
                    int x = e == 0 ? _unitA[u] : _unitB[u];
                    if (!Moves(x) || _heaviest[x] * _state[x].InvMass < StackRatio) continue;
                    if (_firstUnit[x] < 0) _firstUnit[x] = u;
                    else
                    {
                        Join(_firstUnit[x], u);
                        any = true;
                    }
                }
            }

            if (!any) return;
            for (int u = 0; u < _unitCount; u++)
            {
                _unitRows[u] = 0;
                _unitMembers[u] = 0;
                _rootStack[u] = -1;
            }

            for (int u = 0; u < _unitCount; u++)
            {
                int r = Root(u);
                _unitRows[r] += _unitLength[u];
                _unitMembers[r]++;
            }

            for (int u = 0; u < _unitCount; u++)
            {
                int r = Root(u);
                if (_unitMembers[r] < 2 || _unitRows[r] > MaxStack) continue;
                if (_rootStack[r] < 0)
                {
                    if (_stackCount == _stackPool.Length) Array.Resize(ref _stackPool, Math.Max(4, 2 * _stackPool.Length));
                    var fresh = _stackPool[_stackCount] ??= new ContactStack();
                    fresh.N = fresh.Units = fresh.BodyCount = fresh.Left = 0;
                    fresh.Full.Ready = fresh.Full.Ok = fresh.Normals.Ready = fresh.Normals.Ok = false;
                    _rootStack[r] = _stackCount++;
                }

                var st = _stackPool[_rootStack[r]];
                st.UnitStart[st.Units] = st.N;
                st.UnitLength[st.Units] = _unitLength[u];
                st.Units++;
                for (int q = 0; q < _unitLength[u]; q++)
                {
                    int ci = _unitStart[u] + q;
                    ref var c = ref _contacts[ci];
                    st.Contacts[st.N] = ci;
                    st.RowA[st.N] = Moves(c.SA) ? Slot(st, c.SA) : -1;
                    st.RowB[st.N] = c.B >= 0 && Moves(c.SB) ? Slot(st, c.SB) : -1;
                    st.N++;
                    _stackOf[ci] = _rootStack[r];
                }
            }
        }

        private static int Slot(ContactStack st, int body)
        {
            for (int i = 0; i < st.BodyCount; i++)
                if (st.Bodies[i] == body) return i;
            st.Bodies[st.BodyCount] = body;
            return st.BodyCount++;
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

        private double Coupling(int body, Vec3 ra, Vec3 na, Vec3 rb, Vec3 nb)
        {
            ref var s = ref _state[body];
            return s.InvMass * na.Dot(nb) + ra.Cross(na).Dot(s.InvI * rb.Cross(nb));
        }

        /// <summary>
        /// One pass over a stack: normals and friction as one system; where a point would slide, the normals as one and the
        /// friction point by point; where neither can be, point by point and rigidly.
        /// </summary>
        private void SolveStack(ContactStack st, bool useBias, double biasRate, double invH, bool relax)
        {
            if (StackSystem(st, true, useBias, biasRate, invH, relax)) return;
            if (!StackSystem(st, false, useBias, biasRate, invH, relax))
                for (int q = 0; q < st.N; q++)
                    SolvePointNormal(ref _contacts[st.Contacts[q]], false, biasRate, 1, 0, invH, relax);
            for (int q = 0; q < st.N; q++) ConeFriction(ref _contacts[st.Contacts[q]]);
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

        private bool StackSystem(ContactStack st, bool friction, bool useBias, double biasRate, double invH, bool relax)
        {
            var w = StackWork;
            int n = st.N, m = friction ? 3 * n : n, s = w.S;
            for (int r = 0; r < m; r++)
            {
                var d = StackDirection(st, r, out int q);
                ref var c = ref _contacts[st.Contacts[q]];
                double target = 0;
                if (r < n)
                {
                    // a normal: closing its gap (speculative), or held and a pressed-in point pushed out at the soft step's rate
                    double sep = c.Sep;
                    if (relax)
                    {
                        ref var sa = ref _state[c.SA];
                        var dx = sa.DX + sa.DTheta.Cross(c.RA);
                        if (c.B >= 0)
                        {
                            ref var sb = ref _state[c.SB];
                            dx -= sb.DX + sb.DTheta.Cross(c.RB);
                        }

                        sep += dx.Dot(c.N);
                    }

                    if (sep > StackTouch) target = sep * invH;
                    else if (useBias && sep < -LinearSlop) target = Math.Max(biasRate * (sep + LinearSlop), -MaxPushout);
                    w.Acc[r] = c.Pn;
                }
                else
                {
                    if (!(c.Mu > 0)) return false;
                    w.Acc[r] = (r - n) % 2 == 0 ? c.Pt1 : c.Pt2;
                }

                w.Rhs[r] = -((r < n ? RelativeVelocity(c) : FrictionVelocity(in c)).Dot(d) + target);
                w.Ms[r] = 1;
                w.Isc[r] = 0;
            }

            var sys = friction ? st.Full : st.Normals;
            if (!sys.Ready)
            {
                for (int a = 0; a < m; a++)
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

                for (int a = 0; a < m; a++)
                for (int b = 0; b < m; b++)
                    w.K[a * s + b] = sys.Full[a * s + b];
                sys.Ok = Decompose(w, m);
                if (sys.Ok)
                {
                    Array.Copy(w.V, sys.V, s * s);
                    Array.Copy(w.Eig, sys.Eig, s);
                }

                sys.Ready = true;
            }

            Array.Copy(sys.Full, w.Full, s * s);
            if (!StackActiveSet(st, w, m, sys) || !StackHolds(st, w, m)) return false;

            // a point's friction within its cone, or the stack slides: the normals alone
            if (friction)
                for (int q = 0; q < n; q++)
                {
                    double t1 = w.Next[n + 2 * q], t2 = w.Next[n + 2 * q + 1], most = _contacts[st.Contacts[q]].Mu * w.Next[q];
                    if (t1 * t1 + t2 * t2 > most * most * (1 + 1e-9) + 1e-30) return false;
                }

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
                if (r < n) ApplyImpulse(c.SA, c.SB, c.RA, c.RB, d * lambda);
                else ApplyImpulse(c.SA, c.SB, c.RA + c.In, c.RB + c.In, d * lambda);
            }

            return true;
        }

        /// <summary>
        /// The stack's accumulated impulses after this pass (in <c>Next</c>), no normal pulling: solved for all its rows;
        /// where a normal would pull, the unit (a patch, a point) whose normal pulls hardest lets go, its normals and its
        /// friction (their impulses to nought, what that changes at the others counted), and the rest are solved again, until
        /// none pulls. Letting all the pulling points go at once, as a patch does, let a block's floor go with the load above
        /// it that was still closing its gap.
        /// </summary>
        private static bool StackActiveSet(ContactStack st, PatchWork w, int rows, PatchCache sys)
        {
            int s = w.S, n = st.N;
            for (int r = 0; r < rows; r++) w.On[r] = true;
            for (int round = 0; round <= st.Units; round++)
            {
                int m = 0;
                for (int r = 0; r < rows; r++)
                    if (w.On[r]) w.Map[m++] = r;
                for (int r = 0; r < rows; r++) w.Next[r] = 0;
                if (m == 0) return true;
                for (int a = 0; a < m; a++)
                {
                    int ra = w.Map[a];
                    double rhs = w.Rhs[ra];
                    for (int j = 0; j < rows; j++)
                        if (!w.On[j]) rhs += w.Full[ra * s + j] * w.Acc[j];   // a released unit's impulse undone
                    w.B[a] = rhs;
                    for (int b = 0; b < m; b++) w.K[a * s + b] = w.Full[ra * s + w.Map[b]];
                }

                if (m == rows ? !Apply(w, m, w.B, sys.Ok ? sys.V : null, sys.Eig, StackCutoff) : !PseudoSolve(w, m, w.B, StackCutoff)) return false;
                int worst = -1;
                double low = 0;
                for (int a = 0; a < m; a++)
                {
                    int ra = w.Map[a];
                    double next = w.Acc[ra] + w.X[a];
                    if (!double.IsFinite(next)) return false;
                    w.Next[ra] = next;
                    if (ra < n && next < low)
                    {
                        low = next;
                        worst = ra;
                    }
                }

                if (worst < 0) return true;
                for (int u = 0; u < st.Units; u++)
                {
                    int from = st.UnitStart[u], len = st.UnitLength[u];
                    if (worst < from || worst >= from + len) continue;
                    for (int q = from; q < from + len; q++)
                    {
                        w.On[q] = false;
                        if (rows > n) w.On[n + 2 * q] = w.On[n + 2 * q + 1] = false;
                    }

                    break;
                }
            }

            return false;
        }

        /// <summary>
        /// Whether the stack's new impulses move no contact point more than ten times what any of its rows asks and a few
        /// centimetres a second: a system that cannot hold its points' targets asks the pseudo-inverse for huge impulses along
        /// a weak direction.
        /// </summary>
        private bool StackHolds(ContactStack st, PatchWork w, int rows)
        {
            double asked = 0;
            for (int r = 0; r < rows; r++) asked = Math.Max(asked, Math.Abs(w.Rhs[r]));
            for (int i = 0; i < st.BodyCount; i++) st.Dv[i] = st.Dw[i] = Vec3.Zero;
            for (int r = 0; r < rows; r++)
            {
                double d = w.Next[r] - w.Acc[r];
                if (d == 0) continue;
                var dir = StackDirection(st, r, out int q);
                ref var c = ref _contacts[st.Contacts[q]];
                var p = dir * d;
                if (st.RowA[q] >= 0)
                {
                    ref var sa = ref _state[c.SA];
                    st.Dv[st.RowA[q]] += p * sa.InvMass;
                    st.Dw[st.RowA[q]] += sa.InvI * c.RA.Cross(p);
                }

                if (st.RowB[q] >= 0)
                {
                    ref var sb = ref _state[c.SB];
                    st.Dv[st.RowB[q]] -= p * sb.InvMass;
                    st.Dw[st.RowB[q]] -= sb.InvI * c.RB.Cross(p);
                }
            }

            double most = 10 * asked + 0.1;
            for (int q = 0; q < st.N; q++)
            {
                ref var c = ref _contacts[st.Contacts[q]];
                if (st.RowA[q] >= 0 && (st.Dv[st.RowA[q]] + st.Dw[st.RowA[q]].Cross(c.RA)).Length > most) return false;
                if (st.RowB[q] >= 0 && (st.Dv[st.RowB[q]] + st.Dw[st.RowB[q]].Cross(c.RB)).Length > most) return false;
            }

            return true;
        }
    }
}
