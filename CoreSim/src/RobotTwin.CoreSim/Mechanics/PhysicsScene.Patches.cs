using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [symmetric] A contact patch's normals solved together. A box landing flat touches with four corners at once; solved
    /// one after the other (Gauss–Seidel), the first corner stopped the whole box by itself and tipped it for an instant,
    /// and each corner's friction pushed against that tip: a box dropped flat from a metre left the floor sliding at 0.14 m/s
    /// and turning at 0.17 rad/s (an outside review). Solved as one system, the points share the load as the rigid body's
    /// motion asks: K·Δλ = −(v_n + bias) with K = J·M⁻¹·Jᵀ over the patch's points. Four coplanar points hold three
    /// directions only (K is singular): the least-squares, least-norm solution (its pseudo-inverse) shares a symmetric load
    /// evenly, so friction sees no tip that is not there. Each point keeps its own target, the patch one soft-step mode
    /// (from its mean separation), and the points that would have to pull let go together (an active set). Only a face on
    /// a face is solved so (one normal, its points spread apart and at the same gap within <see cref="PatchFlatness"/>);
    /// any other patch point by point, as before.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>[symmetric] Whether a contact patch's normals are solved together (off: point by point, as before).</summary>
        public bool PatchesTogether { get; set; } = true;

        /// <summary>
        /// [symmetric] How far apart a flat patch's points' separations may be (m) to be solved together: a face resting on a
        /// face. A patch whose points are at different gaps (a tilted part, a flexible body's light piece half in and half
        /// out of contact, near-coincident pairs of points) is solved point by point: there the pseudo-inverse handed a
        /// released point's impulse to its near twin and spun a 4 g piece up to 8·10⁴ rad/s.
        /// </summary>
        public double PatchFlatness { get; set; } = 1e-5;

        /// <summary>Most points of a patch solved together.</summary>
        private const int MaxPatch = 8;

        /// <summary>
        /// A patch solve's working arrays, one set per thread: islands are solved side by side, and sharing the scene's one
        /// set let them write over each other's (a hundred runs of the same scene ended apart).
        /// </summary>
        private sealed class PatchWork
        {
            /// <summary>[dr-kutle-orani] Most rows, and the stride of its matrices (a patch's, a contact stack's).</summary>
            public readonly int S;
            public readonly double[] K, V, Full;
            public readonly double[] Rhs, X, Eig;
            public readonly double[] Ms, Isc;
            public readonly double[] Acc, Next, B, Fix;   // Fix: what a row that is not solved for is held at
            public readonly double[] Step;   // a stack's: how far each row's impulse is from where the pass found it
            public readonly bool[] On;
            public readonly int[] Map;

            public PatchWork(int size, bool matrices = true)
            {
                S = size;
                K = new double[matrices ? size * size : 0];
                V = new double[matrices ? size * size : 0];
                Full = new double[matrices ? size * size : 0];
                Rhs = new double[size];
                X = new double[size];
                Eig = new double[size];
                Ms = new double[size];
                Isc = new double[size];
                Acc = new double[size];
                Next = new double[size];
                B = new double[size];
                Fix = new double[size];
                Step = new double[size];
                On = new bool[size];
                Map = new int[size];
            }
        }

        [ThreadStatic] private static PatchWork? _patchWork;

        /// <summary>
        /// [perf] A flat patch's system for the substep: whether it is a face on a face, its full K and K's eigenvectors and
        /// eigenvalues. They depend on the contacts' arms and normals and the bodies' masses only, which hold through the
        /// substep, so they are worked out once (serially, before the islands are solved side by side) for the solve's
        /// passes, the relaxation's and the restitution's: Jacobi's method on every pass was a third of a box pile's step.
        /// </summary>
        private sealed class PatchCache
        {
            public int N, First;
            public bool Flat, Ok, Ready;
            public readonly double[] Full, V, Eig;
            public bool Given, GivenOk;   // [dayali-kol] on a chain's part: with what it gives as a spring, for the soft passes
            public double GivenBy;
            public double[] Gives = Array.Empty<double>(), WithGives = Array.Empty<double>(), GivenV = Array.Empty<double>(), GivenEig = Array.Empty<double>();

            public PatchCache(int size = MaxPatch)
            {
                Full = new double[size * size];
                V = new double[size * size];
                Eig = new double[size];
            }
        }

        private PatchCache[] _patchPool = Array.Empty<PatchCache>();
        private int _patchPoolCount;

        /// <summary>By contact: the slot in <see cref="_patchPool"/> of the patch it starts this substep, or −1.</summary>
        private int[] _patchOf = Array.Empty<int>();

        private void PreparePatches()
        {
            if (_patchOf.Length < _contactCount) _patchOf = new int[Math.Max(_contactCount, 2 * _patchOf.Length)];
            for (int i = 0; i < _contactCount; i++) _patchOf[i] = -1;
            _patchPoolCount = 0;
            if (!PatchesTogether) return;
            for (int i = 0; i < _contactCount;)
            {
                int run = PatchRun(i, _contactCount, null);
                if (run >= 2)
                {
                    if (_patchPoolCount == _patchPool.Length) Array.Resize(ref _patchPool, Math.Max(8, 2 * _patchPool.Length));
                    var pc = _patchPool[_patchPoolCount] ??= new PatchCache();
                    _patchOf[i] = _patchPoolCount++;
                    pc.N = run;
                    pc.First = i;
                    pc.Flat = FlatPatch(i, run, null);
                    pc.Ok = pc.Ready = false;
                }

                i += Math.Max(1, run);
            }
        }

        /// <summary>
        /// The patch's K and its eigenvectors, worked out the first time a pass solves it this substep (by the one island
        /// that holds it): a patch whose points stand at different gaps is left point by point and never needs them.
        /// </summary>
        private void Ready(PatchCache pc, PatchWork w)
        {
            if (pc.Ready) return;
            int i = pc.First, run = pc.N;
            for (int a = 0; a < run; a++)
            for (int b = 0; b <= a; b++)
            {
                double k = PatchCoupling(ref _contacts[i + a], _contacts[i + a].N, ref _contacts[i + b], _contacts[i + b].N);
                pc.Full[a * MaxPatch + b] = pc.Full[b * MaxPatch + a] = k;
            }

            if (OnChain(in _contacts[i])) NoHeavier(pc, pc.Full, false);
            for (int a = 0; a < run; a++)
            for (int b = 0; b < run; b++)
                w.K[a * MaxPatch + b] = pc.Full[a * MaxPatch + b];
            pc.Ok = Decompose(w, run);
            if (pc.Ok)
            {
                Array.Copy(w.V, pc.V, MaxPatch * MaxPatch);
                Array.Copy(w.Eig, pc.Eig, MaxPatch);
            }

            pc.Ready = true;
            pc.Given = false;
        }

        private bool OnChain(in Contact c) => _answers && (Answers(c.SA) || Answers(c.SB));

        /// <summary>
        /// [iki-kol] A face between parts their chains hold still, as heavy as <see cref="Heaviest"/> times the heavier of the two by itself and no
        /// more (<paramref name="both"/>: than the two together, what a single point weighs at most). What holds them may be a joint's friction, and that holds up to its bound: two arms pressed on each other hardly moved each other as
        /// long as it did, what was left of K was rounding, and what it asked for threw them round at 10¹⁴ rad/s.
        /// </summary>
        private void NoHeavier(PatchCache pc, double[] full, bool both)
        {
            int i = pc.First, run = pc.N;
            double moves = 0, ownA = 0, ownB = 0;
            for (int a = 0; a < run; a++) (moves, ownA, ownB) = (moves + full[a * MaxPatch + a], ownA + Own(0, a, a), ownB + Own(1, a, a));
            bool ofA = ownA > 0 && (both || !(ownB > 0) || ownA <= ownB), ofB = ownB > 0 && (both || !ofA);
            double least = (ofA ? ownA : 0) + (ofB ? ownB : 0), most = MostWeight(in _contacts[i]), share = (1 - moves * most / least) / most;
            if (!(least > 0) || !(share > 0)) return;
            for (int a = 0; a < run; a++)
                for (int b = 0; b <= a; b++)
                    full[b * MaxPatch + a] = full[a * MaxPatch + b] += share * ((ofA ? Own(0, a, b) : 0) + (ofB ? Own(1, a, b) : 0));

            double Own(int side, int a, int b)
            {
                ref var ca = ref _contacts[i + a];
                ref var cb = ref _contacts[i + b];
                int body = side == 0 ? ca.SA : ca.SB;
                if (!Moves(body)) return 0;
                ref var s = ref _state[body];
                return s.InvMass * ca.N.Dot(cb.N) + (side == 0 ? ca.RA : ca.RB).Cross(ca.N).Dot(s.InvI * (side == 0 ? cb.RA : cb.RB).Cross(cb.N));
            }
        }

        /// <summary>
        /// [dayali-kol] A face on a chain's part with what it gives as a spring of its own (<paramref name="by"/>: how much, for what it feels with the
        /// chain's axes free): one spring whatever its axes' friction and drives do (<see cref="SoftMass"/>).
        /// </summary>
        private void ReadyToGive(PatchCache pc, PatchWork w, double by)
        {
            if (pc.Given && pc.GivenBy == by) return;
            int i = pc.First, run = pc.N;
            Grow(ref pc.Gives, MaxPatch * MaxPatch);
            Grow(ref pc.WithGives, MaxPatch * MaxPatch);
            Grow(ref pc.GivenV, MaxPatch * MaxPatch);
            Grow(ref pc.GivenEig, MaxPatch);
            for (int a = 0; a < run; a++)
                for (int b = 0; b <= a; b++)
                    pc.Gives[a * MaxPatch + b] = pc.Gives[b * MaxPatch + a] = PatchCoupling(ref _contacts[i + a], _contacts[i + a].N, ref _contacts[i + b], _contacts[i + b].N, true);
            NoHeavier(pc, pc.Gives, true);   // (as its points one by one do: a face is solved whole or by its points as its gaps have it, and it is one spring)
            for (int a = 0; a < run; a++)
                for (int b = 0; b < run; b++)
                    w.K[a * MaxPatch + b] = pc.WithGives[a * MaxPatch + b] = pc.Full[a * MaxPatch + b] + (pc.Gives[a * MaxPatch + b] *= by);
            pc.GivenOk = Decompose(w, run);
            if (pc.GivenOk)
            {
                Array.Copy(w.V, pc.GivenV, MaxPatch * MaxPatch);
                Array.Copy(w.Eig, pc.GivenEig, MaxPatch);
            }

            (pc.Given, pc.GivenBy) = (true, by);
        }

        /// <summary>The substep's system of the patch starting at contact <paramref name="first"/> with <paramref name="n"/> points, if worked out.</summary>
        private PatchCache? CachedPatch(int first, int n)
        {
            if (first >= _contactCount || _patchOf[first] < 0) return null;
            var pc = _patchPool[_patchOf[first]];
            return pc.N == n ? pc : null;
        }

        private static PatchWork Work => _patchWork ??= new PatchWork(MaxPatch);

        /// <summary>How many contacts from <paramref name="t"/> on are one patch: the same pair of solver bodies, no tread among them.</summary>
        private int PatchRun(int t, int end, int[]? index)
        {
            ref var first = ref _contacts[index == null ? t : index[t]];
            if (first.TreadCount > 0) return 1;
            int n = 1;
            while (t + n < end && n < MaxPatch)
            {
                ref var c = ref _contacts[index == null ? t + n : index[t + n]];
                if (c.SA != first.SA || c.SB != first.SB || c.TreadCount > 0) break;
                n++;
            }

            // a tread's member points come just before its patch contact: a run reaching one is not a plain patch
            if (t + n < end && n < MaxPatch)
            {
                ref var next = ref _contacts[index == null ? t + n : index[t + n]];
                if (next.SA == first.SA && next.SB == first.SB && next.TreadCount > 0) return 1;
            }

            return n;
        }

        /// <summary>
        /// [symmetric] Whether a patch is a face on a face: one normal, and its points spread apart (none within a thousandth
        /// of its span of another).
        /// </summary>
        private bool FlatPatch(int t, int n, int[]? index)
        {
            ref var first = ref _contacts[index == null ? t : index[t]];
            double span = 0;
            for (int i = 0; i < n; i++)
            {
                ref var ci = ref _contacts[index == null ? t + i : index[t + i]];
                if (ci.N.Dot(first.N) < 1 - 1e-9) return false;
                for (int j = 0; j < i; j++)
                    span = Math.Max(span, (ci.RA - _contacts[index == null ? t + j : index[t + j]].RA).Length);
            }

            if (!(span > 0)) return false;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < i; j++)
                    if ((_contacts[index == null ? t + i : index[t + i]].RA - _contacts[index == null ? t + j : index[t + j]].RA).Length < 1e-3 * span) return false;
            return true;
        }

        /// <summary>K_ij of two normal (or any) rows of contacts i and j of one patch.</summary>
        private double PatchCoupling(ref Contact a, Vec3 na, ref Contact b, Vec3 nb, bool free = false)
        {
            if (_answers && (Answers(a.SA) || Answers(a.SB)))   // [zincir-yanit]
                return Coupled(a.SA, na, a.RA.Cross(na), a.SB, -na, -a.RB.Cross(na), b.SA, nb, b.RA.Cross(nb), b.SB, -nb, -b.RB.Cross(nb), free);
            ref var sa = ref _state[a.SA];
            double k = sa.InvMass * na.Dot(nb) + a.RA.Cross(na).Dot(sa.InvI * b.RA.Cross(nb));
            if (a.SB >= 0)
            {
                ref var sb = ref _state[a.SB];
                k += sb.InvMass * na.Dot(nb) + a.RB.Cross(na).Dot(sb.InvI * b.RB.Cross(nb));
            }

            return k;
        }

        /// <summary>
        /// Solves a patch's normal impulses together for one pass (see the class remarks), points that would pull letting go
        /// (the active set); false only when its system cannot be read.
        /// </summary>
        private bool SolvePatchNormals(int t, int n, int[]? index, bool useBias, double biasRate, double massScale, double impulseScale, double invH, bool relax, bool struck = false)
        {
            int Idx(int q) => index == null ? t + q : index[t + q];
            var w = Work;
            double mean = 0;
            for (int q = 0; q < n; q++)
            {
                ref var c = ref _contacts[Idx(q)];
                double s = GapNow(in c, relax);
                w.B[q] = s;
                mean += s / n;
            }

            // [esnek-kenar] a flexible sheet's piece by its points, in turn with what holds it to the next: as a plate by itself it was borne at its seam too,
            // and what stood under a bent sheet bore 1.4 times what lay on it
            if (_contacts[Idx(0)].Firm) return false;
            if (relax && _contacts[Idx(0)].Ahead) return false;   // [degmeden-sekme] (its points one by one: none of them does anything)
            var cache = CachedPatch(Idx(0), n);
            for (int q = 1; q < n && cache != null; q++)
                if (Idx(q) != Idx(0) + q) cache = null;   // an island lists the patch's points as the scene does, or no cache
            if (!(cache?.Flat ?? FlatPatch(t, n, index))) return false;
            bool chained = OnChain(in _contacts[Idx(0)]);
            if (chained && cache == null) return false;
            double lo = double.MaxValue, hi = double.MinValue;
            for (int q = 0; q < n; q++)
            {
                lo = Math.Min(lo, w.B[q]);
                hi = Math.Max(hi, w.B[q]);
            }

            if (hi - lo > PatchFlatness) return false;

            // the patch's soft-step mode from its mean separation, the same for all its points (each its own target): a box
            // resting at exactly nought had its corners split by rounding, a 10⁻¹⁸ m either way, some pushed out softly while
            // the others closed rigidly, and it tipped
            bool gap = mean > (useBias ? Touching : 0), soft = !gap && useBias && mean < Touching - LinearSlop;
            soft &= !struck;
            for (int q = 0; q < n; q++)
            {
                ref var c = ref _contacts[Idx(q)];
                double s = w.B[q], bias = 0, ms = 1, isc = 0;
                if (gap) bias = Math.Max(s, 0) * invH;   // ([egik-yuz] what of an open face is in already stays: closed as a gap is, it was thrown out whole in one substep)
                else if (soft)
                {
                    bias = Math.Max(biasRate * (s + LinearSlop), -MaxPushout);
                    ms = massScale;
                    isc = impulseScale;
                }

                double vn = RelativeVelocity(c).Dot(c.N);
                if (struck) bias = Math.Min(LetsIn(in c, biasRate, impulseScale / massScale), -vn);   // [darbe-yayi] (a corner that comes in slower goes on as its spring lets it)
                w.Rhs[q] = -(vn + bias);
                w.Ms[q] = ms;
                w.Isc[q] = isc;
            }

            for (int i = 0; i < n; i++)
            {
                ref var ci = ref _contacts[Idx(i)];
                w.Acc[i] = ci.Pn;
                if (cache != null) continue;
                for (int j = 0; j <= i; j++)
                {
                    ref var cj = ref _contacts[Idx(j)];
                    double k = PatchCoupling(ref ci, ci.N, ref cj, cj.N);
                    w.Full[i * MaxPatch + j] = w.Full[j * MaxPatch + i] = k;
                }
            }

            if (cache != null)
            {
                Ready(cache, w);
                Array.Copy(cache.Full, w.Full, MaxPatch * MaxPatch);
            }

            bool gives = chained && soft && impulseScale > 0;
            if (gives)
            {
                ReadyToGive(cache!, w, impulseScale / massScale);
                for (int q = 0; q < n; q++)
                {
                    for (int j = 0; j < n; j++) w.Rhs[q] -= cache!.Gives[q * MaxPatch + j] * w.Acc[j];
                    (w.Ms[q], w.Isc[q]) = (1, 0);
                }

                Array.Copy(cache!.WithGives, w.Full, MaxPatch * MaxPatch);
            }

            double each = _contacts[Idx(0)].MassG;
            if (!chained && soft && impulseScale > 0 && each > 0)
            {
                // [levha-yuk] each point a spring of its own, alike: K with what they give on its diagonal, the same eigenvectors
                double softer = impulseScale / (massScale * each);
                for (int q = 0; q < n; q++)
                {
                    w.Rhs[q] -= softer * w.Acc[q];
                    w.Full[q * MaxPatch + q] += softer;
                    (w.Ms[q], w.Isc[q]) = (1, 0);
                }

                if (cache != null)
                {
                    gives = true;
                    Grow(ref cache.GivenV, MaxPatch * MaxPatch);
                    Grow(ref cache.GivenEig, MaxPatch);
                    Array.Copy(cache.V, cache.GivenV, MaxPatch * MaxPatch);
                    for (int q = 0; q < n; q++) cache.GivenEig[q] = cache.Eig[q] + softer;
                    cache.GivenOk = cache.Ok;
                    cache.Given = false;
                }
            }

            if (!ActiveSet(w, n, cache, gives)) return false;
            for (int q = 0; q < n; q++)
            {
                ref var c = ref _contacts[Idx(q)];
                double pn = relax && GivesNoMore(in c) ? Math.Min(w.Next[q], c.MaxPn) : w.Next[q], lambda = pn - c.Pn;
                c.Pn = pn;
                if (c.Pn > c.MaxPn) c.MaxPn = c.Pn;
                if (lambda != 0) ApplyImpulse(c.SA, c.SB, c.RA, c.RB, c.N * lambda);
            }

            if (soft && HoldsBlows(in _contacts[Idx(0)]))
                for (int q = 0; q < n; q++)
                {
                    // [darbe-yayi] a blow its springs would let in is held rigidly from the speed they may let in
                    ref var c = ref _contacts[Idx(q)];
                    if (!(RelativeVelocity(c).Dot(c.N) < -LetsIn(in c, biasRate, impulseScale / massScale) * (1 + 1e-9))) continue;
                    SolvePatchNormals(t, n, index, useBias, biasRate, massScale, impulseScale, invH, relax, true);
                    break;
                }

            return true;
        }

        /// <summary>
        /// The patch's accumulated impulses after this pass (in <c>Next</c>), none of them pulling: solved for
        /// all its points; where that would pull some, those let go (their impulses to nought, what that changes at the
        /// others counted) and the rest solved again, until none pulls (an active set: a patch lifting off evenly lets go
        /// evenly, where the point-by-point solve let go one corner at a time). The full K, the right sides and each point's
        /// soft-step scaling are set (<c>Full</c>, <c>Rhs</c>, <c>Ms</c>,
        /// <c>Isc</c>, <c>Acc</c>).
        /// </summary>
        private static bool ActiveSet(PatchWork w, int n, PatchCache? cache = null, bool gives = false)
        {
            for (int q = 0; q < n; q++) w.On[q] = true;
            for (int round = 0; round <= n; round++)
            {
                int m = 0;
                for (int q = 0; q < n; q++)
                    if (w.On[q]) w.Map[m++] = q;
                for (int q = 0; q < n; q++) w.Next[q] = 0;
                if (m == 0) return true;   // all let go
                for (int a = 0; a < m; a++)
                {
                    int qa = w.Map[a];
                    double r = w.Rhs[qa];
                    for (int j = 0; j < n; j++)
                        if (!w.On[j]) r += w.Full[qa * w.S + j] * w.Acc[j];   // a released point's impulse undone
                    w.B[a] = r;
                    for (int b = 0; b < m; b++) w.K[a * w.S + b] = w.Full[qa * w.S + w.Map[b]];
                }

                // all the points on: the substep's eigenvectors of K, worked out once (the same arithmetic as PseudoSolve)
                if (m == n && cache != null ? !(gives ? Apply(w, m, w.B, cache.GivenOk ? cache.GivenV : null, cache.GivenEig) : Apply(w, m, w.B, cache.Ok ? cache.V : null, cache.Eig)) : !PseudoSolve(w, m, w.B)) return false;
                // no more than the points would take one by one, many times over: a patch whose points' gaps no rigid motion
                // fits (a flexible body's light piece) asked the pseudo-inverse for huge impulses along a weak direction
                double alone = 0;
                for (int a = 0; a < m; a++)
                {
                    int qa = w.Map[a];
                    double kk = w.Full[qa * w.S + qa];
                    if (kk > 0) alone += Math.Abs(w.B[a]) / kk;
                }

                for (int a = 0; a < m; a++)
                    if (Math.Abs(w.X[a]) > 10 * alone + 1e-15) return false;
                bool pulls = false;
                for (int a = 0; a < m; a++)
                {
                    int qa = w.Map[a];
                    double next = w.Acc[qa] + w.Ms[qa] * w.X[a] - w.Isc[qa] * w.Acc[qa];
                    if (!double.IsFinite(next)) return false;
                    w.Next[qa] = next;
                    if (next < 0)
                    {
                        w.On[qa] = false;
                        pulls = true;
                    }
                }

                if (!pulls) return true;
            }

            return false;
        }

        /// <summary>
        /// The restitution of a patch's points together: each point's normal speed brought to e times its approach speed, a
        /// point that would have to pull letting go (the active set); false when the patch is left to the point-by-point
        /// pass (a point not bouncing).
        /// <para>
        /// [koseden-sekme] What some of its points bore of the blow, the face bore: a stack's points let go one at a time, and two corners on a diagonal hold a plate as well
        /// as four. The other two, which had borne nothing, left the face to be thrown back one point after another, and one flying row of plates in 3000 spun at 10 rad/s.
        /// </para>
        /// </summary>
        private bool PatchRestitution(int t, int n)
        {
            var cache = CachedPatch(t, n);
            if (!(cache?.Flat ?? FlatPatch(t, n, null))) return false;
            var w = Work;
            double lo = double.MaxValue, hi = double.MinValue;
            for (int q = 0; q < n; q++)
            {
                lo = Math.Min(lo, _contacts[t + q].Sep);
                hi = Math.Max(hi, _contacts[t + q].Sep);
            }

            if (hi - lo > PatchFlatness) return false;
            bool struck = false;
            for (int q = 0; q < n; q++)
            {
                ref var c = ref _contacts[t + q];
                if (c.E <= 0 || c.VnMet > -RestitutionThreshold || c.Ahead || PartsGently(in c)) return false;
                struck |= c.MaxPn != 0;
                w.Rhs[q] = -(RelativeVelocity(c).Dot(c.N) + c.E * c.VnMet);
                w.Ms[q] = 1;
                w.Isc[q] = 0;
                w.Acc[q] = c.Pn;
            }

            if (!struck) return false;
            if (cache != null)
            {
                Ready(cache, w);
                Array.Copy(cache.Full, w.Full, MaxPatch * MaxPatch);
            }
            else
                for (int i = 0; i < n; i++)
                    for (int j = 0; j <= i; j++)
                    {
                        double k = PatchCoupling(ref _contacts[t + i], _contacts[t + i].N, ref _contacts[t + j], _contacts[t + j].N);
                        w.Full[i * MaxPatch + j] = w.Full[j * MaxPatch + i] = k;
                    }

            if (!ActiveSet(w, n, cache)) return false;
            for (int q = 0; q < n; q++)
            {
                ref var c = ref _contacts[t + q];
                double pn = Math.Min(w.Next[q], MostThrown(t + q)), lambda = pn - c.Pn;
                c.Pn = pn;
                if (lambda != 0) ApplyImpulse(c.SA, c.SB, c.RA, c.RB, c.N * lambda);
            }

            return true;
        }

        /// <summary>
        /// x = K⁺·rhs for the patch's n × n K (in <c>K</c>, worked on in place) (symmetric, positive semi-definite): Jacobi's eigenvalue method, the directions
        /// with eigenvalues under 10⁻⁶ of the largest left out (the least-norm, least-squares solution).
        /// </summary>
        private static bool PseudoSolve(PatchWork w, int n, double[] rhs, double cutoff = PatchCutoff)
        {
            for (int i = 0; i < n; i++)
                if (!double.IsFinite(rhs[i])) return false;   // a body of no mass, a speed gone wrong: point by point
            return Decompose(w, n) && Apply(w, n, rhs, w.V, w.Eig, cutoff);
        }

        /// <summary>
        /// A patch's eigenvalues under this share of its largest are its rank's lack (four coplanar points hold three
        /// directions), left out of the pseudo-inverse.
        /// </summary>
        private const double PatchCutoff = 1e-6;

        /// <summary>K's eigenvectors (columns of <c>V</c>) and eigenvalues (<c>Eig</c>) by Jacobi's method, <c>K</c> worked on in place; false when K is not finite.</summary>
        private static bool Decompose(PatchWork w, int n)
        {
            var a = w.K;
            var v = w.V;
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++)
                {
                    if (!double.IsFinite(a[i * w.S + j])) return false;
                    v[i * w.S + j] = i == j ? 1 : 0;
                }
            }
            for (int sweep = 0; sweep < 30; sweep++)
            {
                double off = 0;
                for (int i = 0; i < n; i++)
                    for (int j = i + 1; j < n; j++)
                        off += a[i * w.S + j] * a[i * w.S + j];
                if (off < 1e-30) break;
                for (int p = 0; p < n; p++)
                    for (int q = p + 1; q < n; q++)
                    {
                        double apq = a[p * w.S + q];
                        if (Math.Abs(apq) < 1e-300) continue;
                        double app = a[p * w.S + p], aqq = a[q * w.S + q];
                        double theta = (aqq - app) / (2 * apq);
                        double tt = theta == 0 ? 1 : (theta > 0 ? 1 : -1) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
                        if (!double.IsFinite(tt)) return false;
                        double cs = 1 / Math.Sqrt(tt * tt + 1), sn = tt * cs;
                        for (int k = 0; k < n; k++)
                        {
                            double akp = a[k * w.S + p], akq = a[k * w.S + q];
                            a[k * w.S + p] = cs * akp - sn * akq;
                            a[k * w.S + q] = sn * akp + cs * akq;
                        }

                        for (int k = 0; k < n; k++)
                        {
                            double apk = a[p * w.S + k], aqk = a[q * w.S + k];
                            a[p * w.S + k] = cs * apk - sn * aqk;
                            a[q * w.S + k] = sn * apk + cs * aqk;
                        }

                        for (int k = 0; k < n; k++)
                        {
                            double vkp = v[k * w.S + p], vkq = v[k * w.S + q];
                            v[k * w.S + p] = cs * vkp - sn * vkq;
                            v[k * w.S + q] = sn * vkp + cs * vkq;
                        }
                    }
            }

            for (int i = 0; i < n; i++) w.Eig[i] = a[i * w.S + i];
            return true;
        }

        /// <summary>
        /// x = K⁺·rhs into <c>X</c> from K's eigenvectors <paramref name="v"/> and eigenvalues <paramref name="eig"/>, the
        /// directions with eigenvalues under <paramref name="cutoff"/> of the largest left out; false when they could not be read or rhs is not finite.
        /// </summary>
        private static bool Apply(PatchWork w, int n, double[] rhs, double[]? v, double[] eig, double cutoff = PatchCutoff)
        {
            if (v == null) return false;
            for (int i = 0; i < n; i++)
                if (!double.IsFinite(rhs[i])) return false;
            double largest = 0;
            for (int i = 0; i < n; i++) largest = Math.Max(largest, eig[i]);
            if (!(largest > 0) || double.IsNaN(largest)) return false;
            for (int i = 0; i < n; i++) w.X[i] = 0;
            for (int k = 0; k < n; k++)
            {
                double mu = eig[k];
                if (!(mu > cutoff * largest)) continue;
                double dot = 0;
                for (int i = 0; i < n; i++) dot += v[i * w.S + k] * rhs[i];
                double f = dot / mu;
                for (int i = 0; i < n; i++) w.X[i] += f * v[i * w.S + k];
            }

            return true;
        }
    }
}
