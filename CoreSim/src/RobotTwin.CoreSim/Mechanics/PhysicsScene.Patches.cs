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
            public readonly double[] K = new double[MaxPatch * MaxPatch], V = new double[MaxPatch * MaxPatch], Full = new double[MaxPatch * MaxPatch];
            public readonly double[] Rhs = new double[MaxPatch], X = new double[MaxPatch], Eig = new double[MaxPatch];
            public readonly double[] Ms = new double[MaxPatch], Isc = new double[MaxPatch];
            public readonly double[] Acc = new double[MaxPatch], Next = new double[MaxPatch], B = new double[MaxPatch];
            public readonly bool[] On = new bool[MaxPatch];
            public readonly int[] Map = new int[MaxPatch];
        }

        [ThreadStatic] private static PatchWork? _patchWork;

        private static PatchWork Work => _patchWork ??= new PatchWork();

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
        private double PatchCoupling(ref Contact a, Vec3 na, ref Contact b, Vec3 nb)
        {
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
        private bool SolvePatchNormals(int t, int n, int[]? index, bool useBias, double biasRate, double massScale, double impulseScale, double invH, bool relax)
        {
            int Idx(int q) => index == null ? t + q : index[t + q];
            var w = Work;
            double mean = 0;
            for (int q = 0; q < n; q++)
            {
                ref var c = ref _contacts[Idx(q)];
                double s = c.Sep;
                if (relax)
                {
                    ref var sa = ref _state[c.SA];
                    var d = sa.DX + sa.DTheta.Cross(c.RA);
                    if (c.B >= 0)
                    {
                        ref var sb = ref _state[c.SB];
                        d -= sb.DX + sb.DTheta.Cross(c.RB);
                    }

                    s += d.Dot(c.N);
                }

                w.B[q] = s;
                mean += s / n;
            }

            if (!FlatPatch(t, n, index)) return false;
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
            bool gap = mean > 0, soft = !gap && useBias && mean < -LinearSlop;
            for (int q = 0; q < n; q++)
            {
                ref var c = ref _contacts[Idx(q)];
                double s = w.B[q], bias = 0, ms = 1, isc = 0;
                if (gap) bias = s * invH;
                else if (soft)
                {
                    bias = Math.Max(biasRate * (s + LinearSlop), -MaxPushout);
                    ms = massScale;
                    isc = impulseScale;
                }

                w.Rhs[q] = -(RelativeVelocity(c).Dot(c.N) + bias);
                w.Ms[q] = ms;
                w.Isc[q] = isc;
            }

            for (int i = 0; i < n; i++)
            {
                ref var ci = ref _contacts[Idx(i)];
                w.Acc[i] = ci.Pn;
                for (int j = 0; j <= i; j++)
                {
                    ref var cj = ref _contacts[Idx(j)];
                    double k = PatchCoupling(ref ci, ci.N, ref cj, cj.N);
                    w.Full[i * MaxPatch + j] = w.Full[j * MaxPatch + i] = k;
                }
            }

            if (!ActiveSet(w, n)) return false;
            for (int q = 0; q < n; q++)
            {
                ref var c = ref _contacts[Idx(q)];
                double lambda = w.Next[q] - c.Pn;
                c.Pn = w.Next[q];
                if (c.Pn > c.MaxPn) c.MaxPn = c.Pn;
                if (lambda != 0) ApplyImpulse(c.SA, c.SB, c.RA, c.RB, c.N * lambda);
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
        private static bool ActiveSet(PatchWork w, int n)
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
                        if (!w.On[j]) r += w.Full[qa * MaxPatch + j] * w.Acc[j];   // a released point's impulse undone
                    w.B[a] = r;
                    for (int b = 0; b < m; b++) w.K[a * MaxPatch + b] = w.Full[qa * MaxPatch + w.Map[b]];
                }

                if (!PseudoSolve(w, m, w.B)) return false;
                // no more than the points would take one by one, many times over: a patch whose points' gaps no rigid motion
                // fits (a flexible body's light piece) asked the pseudo-inverse for huge impulses along a weak direction
                double alone = 0;
                for (int a = 0; a < m; a++)
                {
                    int qa = w.Map[a];
                    double kk = w.Full[qa * MaxPatch + qa];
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
        /// </summary>
        private bool PatchRestitution(int t, int n)
        {
            if (!FlatPatch(t, n, null)) return false;
            var w = Work;
            double lo = double.MaxValue, hi = double.MinValue;
            for (int q = 0; q < n; q++)
            {
                lo = Math.Min(lo, _contacts[t + q].Sep);
                hi = Math.Max(hi, _contacts[t + q].Sep);
            }

            if (hi - lo > PatchFlatness) return false;
            for (int q = 0; q < n; q++)
            {
                ref var c = ref _contacts[t + q];
                if (c.E <= 0 || c.Vn0 > -RestitutionThreshold || c.MaxPn == 0) return false;
                w.Rhs[q] = -(RelativeVelocity(c).Dot(c.N) + c.E * c.Vn0);
                w.Ms[q] = 1;
                w.Isc[q] = 0;
                w.Acc[q] = c.Pn;
            }

            for (int i = 0; i < n; i++)
                for (int j = 0; j <= i; j++)
                {
                    double k = PatchCoupling(ref _contacts[t + i], _contacts[t + i].N, ref _contacts[t + j], _contacts[t + j].N);
                    w.Full[i * MaxPatch + j] = w.Full[j * MaxPatch + i] = k;
                }

            if (!ActiveSet(w, n)) return false;
            for (int q = 0; q < n; q++)
            {
                ref var c = ref _contacts[t + q];
                double lambda = w.Next[q] - c.Pn;
                c.Pn = w.Next[q];
                if (lambda != 0) ApplyImpulse(c.SA, c.SB, c.RA, c.RB, c.N * lambda);
            }

            return true;
        }

        /// <summary>
        /// x = K⁺·rhs for the patch's n × n K (in <c>K</c>, worked on in place) (symmetric, positive semi-definite): Jacobi's eigenvalue method, the directions
        /// with eigenvalues under 10⁻⁶ of the largest left out (the least-norm, least-squares solution).
        /// </summary>
        private static bool PseudoSolve(PatchWork w, int n, double[] rhs)
        {
            var a = w.K;
            var v = w.V;
            for (int i = 0; i < n; i++)
            {
                if (!double.IsFinite(rhs[i])) return false;   // a body of no mass, a speed gone wrong: point by point
                for (int j = 0; j < n; j++)
                {
                    if (!double.IsFinite(a[i * MaxPatch + j])) return false;
                    v[i * MaxPatch + j] = i == j ? 1 : 0;
                }
            }
            for (int sweep = 0; sweep < 30; sweep++)
            {
                double off = 0;
                for (int i = 0; i < n; i++)
                    for (int j = i + 1; j < n; j++)
                        off += a[i * MaxPatch + j] * a[i * MaxPatch + j];
                if (off < 1e-30) break;
                for (int p = 0; p < n; p++)
                    for (int q = p + 1; q < n; q++)
                    {
                        double apq = a[p * MaxPatch + q];
                        if (Math.Abs(apq) < 1e-300) continue;
                        double app = a[p * MaxPatch + p], aqq = a[q * MaxPatch + q];
                        double theta = (aqq - app) / (2 * apq);
                        double tt = theta == 0 ? 1 : (theta > 0 ? 1 : -1) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
                        if (!double.IsFinite(tt)) return false;
                        double cs = 1 / Math.Sqrt(tt * tt + 1), sn = tt * cs;
                        for (int k = 0; k < n; k++)
                        {
                            double akp = a[k * MaxPatch + p], akq = a[k * MaxPatch + q];
                            a[k * MaxPatch + p] = cs * akp - sn * akq;
                            a[k * MaxPatch + q] = sn * akp + cs * akq;
                        }

                        for (int k = 0; k < n; k++)
                        {
                            double apk = a[p * MaxPatch + k], aqk = a[q * MaxPatch + k];
                            a[p * MaxPatch + k] = cs * apk - sn * aqk;
                            a[q * MaxPatch + k] = sn * apk + cs * aqk;
                        }

                        for (int k = 0; k < n; k++)
                        {
                            double vkp = v[k * MaxPatch + p], vkq = v[k * MaxPatch + q];
                            v[k * MaxPatch + p] = cs * vkp - sn * vkq;
                            v[k * MaxPatch + q] = sn * vkp + cs * vkq;
                        }
                    }
            }

            double largest = 0;
            for (int i = 0; i < n; i++)
            {
                w.Eig[i] = a[i * MaxPatch + i];
                largest = Math.Max(largest, w.Eig[i]);
            }

            if (!(largest > 0) || double.IsNaN(largest)) return false;
            for (int i = 0; i < n; i++) w.X[i] = 0;
            for (int k = 0; k < n; k++)
            {
                double mu = w.Eig[k];
                if (!(mu > 1e-6 * largest)) continue;
                double dot = 0;
                for (int i = 0; i < n; i++) dot += v[i * MaxPatch + k] * rhs[i];
                double f = dot / mu;
                for (int i = 0; i < n; i++) w.X[i] += f * v[i * MaxPatch + k];
            }

            return true;
        }
    }
}
