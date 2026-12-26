using System;
using System.Numerics;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [kumas-temas] The step's system solved outright: L·Lᵀ over its band, two grid lines wide. A steel sheet's springs are ten thousand times and more its particles'
    /// inertia, and conjugate gradients by themselves were cut off at 300 iterations with the sheet still out of balance.
    /// <para>
    /// [kumas-hiz] The factor is kept: a sheet is much the same from one substep to the next, seen from its own surface (it is made in each particle's own frame, and turns with it:
    /// a sheet of paper that tumbles turns too far in a millisecond), and the factor of an earlier one brings conjugate gradients there in a few
    /// iterations at a twentieth of what a new one costs. It is made anew once what it takes over a fresh one's iterations has cost as much as a new factor would. In
    /// single precision, half the numbers to fetch: what it leaves off the iterations put right.
    /// </para>
    /// </summary>
    public sealed partial class ClothSheet
    {
        private float[] _band = Array.Empty<float>();   // each column from its diagonal down, _wide numbers
        private float[] _line = Array.Empty<float>();
        private int _wide;
        private bool _outright;   // it is solved with the factor
        private bool _stale;   // whose time is over
        private readonly int[] _fresh = new int[2];   // the iterations the factor took when it was new, in a substep's first solve and in a later one
        private double _over, _spent, _solves;   // what those since took more than that; what its solves have cost, and how many they were
        private double _alone, _with;   // what a solve costs without the factor, and with it
        private int _again, _apart = 20;   // the solves until it is tried without again, and between two such tries

        // what things cost, in iterations of conjugate gradients alone: one with the factor, and the factor
        private double WithOne => 1 + _wide / 28.0;
        private double Making => _wide * _wide / 140.0;
        private const double Lasts = 40;   // the solves a factor is taken to be good for until it is seen

        /// <summary>The solves it took so far, their iterations and the factors made for them.</summary>
        internal long Solves { get; private set; }

        internal long SolveIterations { get; private set; }
        internal long Factors { get; private set; }

        private void Factor(int n)
        {
            int all = 3 * n, w = _wide;
            if (_band.Length != all * w) (_band, _line) = (new float[all * w], new float[all]);
            else Array.Clear(_band, 0, _band.Length);
            Assemble(n);
            for (int j = 0; j < all; j++) _line[j] = _band[j * w];
            Factor(all, w);
            (_stale, _over, _spent, _solves) = (false, 0, 0, 0);
            Factors++;
            _fresh[0] = _fresh[1] = -1;
        }

        /// <summary>How many iterations it may take without the factor before it is solved with it.</summary>
        private int Patience(int n)
        {
            _wide = 6 * Ny + 3;
            return (int)(_band.Length == 3 * n * _wide && _with > 0 ? 1.5 * _with : Making + 3 * WithOne);
        }

        /// <summary>What a solve took: whether the next is to have the factor, and a new one.</summary>
        private void Took(int iterations, bool first, bool outright)
        {
            if (!outright)
            {
                _alone = _outright || !(_alone > 0) ? iterations : _alone + 0.1 * (iterations - _alone);
                bool dearer = _alone > (_with > 0 ? _with : Making / Lasts + 4 * WithOne);
                _apart = _outright && dearer ? Math.Min(2 * _apart, 1000) : 20;
                if (!_outright) _stale = true;
                (_outright, _again) = (dearer, _apart);
                return;
            }

            int kind = first ? 0 : 1;
            double cost = iterations * WithOne;
            if (_fresh[kind] < 0) _fresh[kind] = iterations;
            _over += Math.Max(0, (iterations - _fresh[kind]) * WithOne);
            (_spent, _solves) = (_spent + cost, _solves + 1);
            if (_over >= Making) _stale = true;
            _with = (_spent + Making / (_stale ? _solves : Math.Max(_solves, Lasts)) * _solves) / _solves;
        }

        private double[] _frame = Array.Empty<double>();   // each particle's own frame: along u on the sheet, across that on it, and out of it

        /// <summary>The particles' frames where they are now.</summary>
        private void Frames(int n)
        {
            double[] at = _place, made = _made, to = _frame;
            int m = _run, u = Ny;
            Vector<double> one = Vector<double>.One, zero = Vector<double>.Zero;
            for (int k = 0; k < n; k += Vector<double>.Count)
            {
                int x = _pad + k, y = x + m, z = y + m, next = Next * m + x;
                Vector<double> onV = At(made, next), backV = At(made, next + m), onU = At(made, next + 2 * m), backU = At(made, next + 3 * m), x0 = At(at, x), y0 = At(at, y), z0 = At(at, z);
                Vector<double> ax = (At(at, x + u) - x0) * onU + (x0 - At(at, x - u)) * backU, ay = (At(at, y + u) - y0) * onU + (y0 - At(at, y - u)) * backU, az = (At(at, z + u) - z0) * onU + (z0 - At(at, z - u)) * backU;
                Vector<double> bx = (At(at, x + 1) - x0) * onV + (x0 - At(at, x - 1)) * backV, by = (At(at, y + 1) - y0) * onV + (y0 - At(at, y - 1)) * backV, bz = (At(at, z + 1) - z0) * onV + (z0 - At(at, z - 1)) * backV;
                Vector<double> cx = ay * bz - az * by, cy = az * bx - ax * bz, cz = ax * by - ay * bx;
                Vector<double> la = Vector.SquareRoot(ax * ax + ay * ay + az * az), lc = Vector.SquareRoot(cx * cx + cy * cy + cz * cz);
                var lies = Vector.BitwiseAnd(Vector.GreaterThan(la, new Vector<double>(1e-12)), Vector.GreaterThan(lc, new Vector<double>(1e-20)));   // (folded into a line it has none)
                Vector<double> oa = one / Vector.ConditionalSelect(lies, la, one), oc = one / Vector.ConditionalSelect(lies, lc, one);
                (ax, ay, az, cx, cy, cz) = (ax * oa, ay * oa, az * oa, cx * oc, cy * oc, cz * oc);
                Put(0, ax, ay, az, one, zero, zero);
                Put(3, cy * az - cz * ay, cz * ax - cx * az, cx * ay - cy * ax, zero, one, zero);
                Put(6, cx, cy, cz, zero, zero, one);

                void Put(int first, Vector<double> a, Vector<double> b, Vector<double> c, Vector<double> a0, Vector<double> b0, Vector<double> c0)
                {
                    Store(Vector.ConditionalSelect(lies, a, a0), to, first * m + x);
                    Store(Vector.ConditionalSelect(lies, b, b0), to, (first + 1) * m + x);
                    Store(Vector.ConditionalSelect(lies, c, c0), to, (first + 2) * m + x);
                }
            }
        }

        /// <summary>A direction in a particle's own frame.</summary>
        private Vec3 Own(int k, Vec3 v) => new Vec3(Of(_frame, 0, k).Dot(v), Of(_frame, 3, k).Dot(v), Of(_frame, 6, k).Dot(v));

        /// <summary>_cz = (L·Lᵀ)⁻¹·_cr.</summary>
        private void Outright(int n)
        {
            int all = 3 * n, w = _wide, step = Vector<float>.Count;
            // (a solve is of any size, single precision's numbers are not)
            double most = 0;
            for (int k = 0; k < all; k++) most = Math.Max(most, Math.Abs(_cr[k]));
            if (!(most > 0))
            {
                Array.Clear(_cz, 0, all);
                return;
            }

            double by = 1 / most;
            var z = _line;
            var e = _frame;
            int m = _run;
            for (int k = 0, at = _pad; k < n; k++, at++)
            {
                double x = _cr[k] * by, y = _cr[n + k] * by, v = _cr[2 * n + k] * by;
                z[3 * k] = (float)(e[at] * x + e[m + at] * y + e[2 * m + at] * v);
                z[3 * k + 1] = (float)(e[3 * m + at] * x + e[4 * m + at] * y + e[5 * m + at] * v);
                z[3 * k + 2] = (float)(e[6 * m + at] * x + e[7 * m + at] * y + e[8 * m + at] * v);
            }

            var l = _band;
            // three columns at a time, as they were made: each particle's own, and what is under them read and written once
            for (int j = 0; j < all; j += 3)
            {
                int c0 = j * w, c1 = c0 + w - 1, c2 = c1 + w - 1, end = Math.Min(all, j + w) - j, i = 3;
                float v0 = z[j] /= l[c0], v1 = z[j + 1] = (z[j + 1] - l[c0 + 1] * v0) / l[c1 + 1], v2 = z[j + 2] = (z[j + 2] - l[c0 + 2] * v0 - l[c1 + 2] * v1) / l[c2 + 2];
                Vector<float> a0 = new Vector<float>(v0), a1 = new Vector<float>(v1), a2 = new Vector<float>(v2);
                for (; i + step <= end; i += step) Store(At(z, j + i) - (a0 * At(l, c0 + i) + a1 * At(l, c1 + i) + a2 * At(l, c2 + i)), z, j + i);
                for (; i < end; i++) z[j + i] -= v0 * l[c0 + i] + v1 * l[c1 + i] + v2 * l[c2 + i];
            }

            for (int j = all - 3; j >= 0; j -= 3)
            {
                int c0 = j * w, c1 = c0 + w - 1, c2 = c1 + w - 1, end = Math.Min(all, j + w) - j;
                var (s0, s1, s2) = Under(l, c0, c1, c2, z, j, end);
                float v2 = (z[j + 2] - s2) / l[c2 + 2], v1 = (z[j + 1] - s1 - l[c1 + 2] * v2) / l[c1 + 1];
                (z[j + 2], z[j + 1]) = (v2, v1);
                z[j] = (z[j] - s0 - l[c0 + 1] * v1 - l[c0 + 2] * v2) / l[c0];
            }

            for (int k = 0, at = _pad; k < n; k++, at++)
            {
                double x = _pinned[k] ? 0 : z[3 * k] * most, y = _pinned[k] ? 0 : z[3 * k + 1] * most, v = _pinned[k] ? 0 : z[3 * k + 2] * most;
                _cz[k] = e[at] * x + e[3 * m + at] * y + e[6 * m + at] * v;
                _cz[n + k] = e[m + at] * x + e[4 * m + at] * y + e[7 * m + at] * v;
                _cz[2 * n + k] = e[2 * m + at] * x + e[5 * m + at] * y + e[8 * m + at] * v;
            }
        }

        /// <summary>What three columns have under them, times what stands there: in eight running sums each, whatever the processor adds at once.</summary>
        private static (float, float, float) Under(float[] l, int c0, int c1, int c2, float[] z, int j, int end)
        {
            int i = 3;
            float s0 = 0, s1 = 0, s2 = 0;
            if (Vector<float>.Count == 8)
            {
                Vector<float> a0 = Vector<float>.Zero, a1 = a0, a2 = a0;
                for (; i + 8 <= end; i += 8)
                {
                    var v = At(z, j + i);
                    a0 += At(l, c0 + i) * v;
                    a1 += At(l, c1 + i) * v;
                    a2 += At(l, c2 + i) * v;
                }

                (s0, s1, s2) = (Eight(a0), Eight(a1), Eight(a2));
            }
            else if (end - i >= 8)
            {
                Span<float> a = stackalloc float[24];
                a.Clear();
                for (; i + 8 <= end; i += 8)
                    for (int e = 0; e < 8; e++)
                    {
                        float v = z[j + i + e];
                        a[e] += l[c0 + i + e] * v;
                        a[8 + e] += l[c1 + i + e] * v;
                        a[16 + e] += l[c2 + i + e] * v;
                    }

                (s0, s1, s2) = (Sum(a.Slice(0, 8)), Sum(a.Slice(8, 8)), Sum(a.Slice(16, 8)));
            }

            for (; i < end; i++)
            {
                float v = z[j + i];
                s0 += l[c0 + i] * v;
                s1 += l[c1 + i] * v;
                s2 += l[c2 + i] * v;
            }

            return (s0, s1, s2);

            static float Eight(Vector<float> v) => v[0] + v[1] + (v[2] + v[3]) + (v[4] + v[5] + (v[6] + v[7]));
            static float Sum(Span<float> v) => v[0] + v[1] + (v[2] + v[3]) + (v[4] + v[5] + (v[6] + v[7]));
        }

        /// <summary>The system in its band, each particle's share in its own frame: what <see cref="Multiply"/> does, written out.</summary>
        private void Assemble(int n)
        {
            for (int k = 0; k < n; k++) Diagonal(k, _pinned[k] ? 1 : _heavy[k]);
            for (int c = 0; c < _links.Length; c++)
            {
                int at = _springAt[c] % n, a = _links[c].A, b = _links[c].B;
                var run = _spring[_springAt[c] / n].C;
                var along = Of(run, 0, at);
                double side = run[3 * _run + _pad + at];
                if (side == 0 && along.LengthSquared == 0) continue;
                Vec3 atA = Own(a, along), atB = Own(b, along);
                Outer(a, a, atA, atA);
                Outer(b, b, atB, atB);
                Outer(a, b, atA, -atB);
                if (side == 0) continue;
                if (!_pinned[a]) Diagonal(a, side);
                if (!_pinned[b]) Diagonal(b, side);
                Along(a, b, -side);
            }

            Span<int> at4 = stackalloc int[4];
            Span<Vec3> of4 = stackalloc Vec3[4];
            for (int c = 0; c < _hinges.Length; c++)
            {
                int at = _bendAt[c] % n;
                var run = _bend[_bendAt[c] / n].C;
                Vec3 ga = Of(run, 0, at), gb = Of(run, 3, at);
                (at4[0], at4[1], at4[2], of4[0], of4[1], of4[2]) = (_hinges[c].A, _hinges[c].M, _hinges[c].B, ga, -(ga + gb), gb);
                Squared(at4.Slice(0, 3), of4);
            }

            for (int c = 0; c < _twists.Length; c++)
            {
                int at = _twistAt[c];
                var nrm = Of(_twist.C, 0, at);
                (at4[0], at4[1], at4[2], at4[3], of4[0], of4[1], of4[2], of4[3]) = (_twists[c].A, _twists[c].B, _twists[c].C, _twists[c].D, nrm, -nrm, -nrm, nrm);
                Squared(at4, of4);
            }

            Span<double> share = stackalloc double[3];
            foreach (ref readonly var t in Touches)
            {
                if (t.Off) continue;
                if (t.Self)
                {
                    foreach (int k in stackalloc[] { t.A, t.B })
                    {
                        var o = Own(k, t.Out);
                        Outer(k, k, o * (t.K - t.Kt), o);
                        if (!_pinned[k]) Diagonal(k, t.Kt);
                    }

                    continue;
                }

                int many = t.B < 0 ? 1 : 3;
                (at4[0], at4[1], at4[2]) = (t.A, t.B, t.C);
                (share[0], share[1], share[2]) = (t.Shares.X, t.Shares.Y, t.Shares.Z);
                for (int i = 0; i < many; i++) of4[i] = Own(at4[i], t.Out);
                for (int i = 0; i < many; i++)
                    for (int j = 0; j <= i; j++)
                    {
                        double w = share[i] * share[j];
                        Outer(at4[i], at4[j], of4[i] * ((t.K - t.Kt) * w), of4[j]);
                        if (i == j && !_pinned[at4[i]]) Diagonal(at4[i], t.Kt * w);
                        else if (i != j) Along(at4[i], at4[j], t.Kt * w);
                    }
            }

            void Squared(Span<int> at, Span<Vec3> of)
            {
                for (int i = 0; i < at.Length; i++) of[i] = Own(at[i], of[i]);
                for (int i = 0; i < at.Length; i++)
                    for (int j = 0; j <= i; j++) Outer(at[i], at[j], of[i], of[j]);
            }
        }

        private void Diagonal(int k, double v)
        {
            for (int a = 0; a < 3; a++) _band[(3 * k + a) * _wide] += (float)v;
        }

        /// <summary>v·1 between two particles.</summary>
        private void Along(int p, int q, double v)
        {
            for (int a = 0; a < 3; a++) Outer(p, q, Own(p, Of(_frame, 3 * a, q)) * v, a == 0 ? Vec3.UnitX : a == 1 ? Vec3.UnitY : Vec3.UnitZ);
        }

        /// <summary>u·vᵀ at the rows of p and the columns of q.</summary>
        private void Outer(int p, int q, Vec3 u, Vec3 v)
        {
            if (_pinned[p] || _pinned[q]) return;
            if (p < q) (p, q, u, v) = (q, p, v, u);
            int at = 3 * q * _wide + 3 * (p - q), w = _wide - 1;
            var l = _band;
            if (p == q)
            {
                l[at] += (float)(u.X * v.X);
                l[at + 1] += (float)(u.Y * v.X);
                l[at + 2] += (float)(u.Z * v.X);
                l[at + w + 1] += (float)(u.Y * v.Y);
                l[at + w + 2] += (float)(u.Z * v.Y);
                l[at + 2 * w + 2] += (float)(u.Z * v.Z);
                return;
            }

            l[at] += (float)(u.X * v.X);
            l[at + 1] += (float)(u.Y * v.X);
            l[at + 2] += (float)(u.Z * v.X);
            l[at + w] += (float)(u.X * v.Y);
            l[at + w + 1] += (float)(u.Y * v.Y);
            l[at + w + 2] += (float)(u.Z * v.Y);
            l[at + 2 * w] += (float)(u.X * v.Z);
            l[at + 2 * w + 1] += (float)(u.Y * v.Z);
            l[at + 2 * w + 2] += (float)(u.Z * v.Z);
        }

        /// <summary>L over the band's own numbers, a particle's three columns at a time.</summary>
        private void Factor(int all, int w)
        {
            var l = _band;
            int step = Vector<float>.Count;
            for (int j = 0; j < all; j += 3)
            {
                int end = Math.Min(all, j + w);   // the rows its columns reach
                int c0 = j * w, c1 = c0 + w - 1, c2 = c1 + w - 1;   // row i of each is at c + (i - j)
                for (int c = 0; c < 3; c++)
                {
                    int own = c == 0 ? c0 : c == 1 ? c1 : c2;
                    if (c > 0)
                    {
                        float a0 = l[c0 + c], a1 = c > 1 ? l[c1 + c] : 0;
                        for (int i = c; i < end - j; i++) l[own + i] -= a0 * l[c0 + i] + (c > 1 ? a1 * l[c1 + i] : 0);
                    }

                    // (what rounding leaves of a very stiff sheet's own number may be nothing, or less)
                    float d = 1 / (l[own + c] = (float)Math.Sqrt(Math.Max(l[own + c], 1e-6f * _line[j + c])));
                    for (int i = c + 1; i < end - j; i++) l[own + i] *= d;
                }

                for (int i = 3; i < end - j; i++)
                {
                    float a0 = l[c0 + i], a1 = l[c1 + i], a2 = l[c2 + i];
                    if (a0 == 0 && a1 == 0 && a2 == 0) continue;
                    int to = (j + i) * w - i, k = i, last = end - j;
                    var v0 = new Vector<float>(a0);
                    var v1 = new Vector<float>(a1);
                    var v2 = new Vector<float>(a2);
                    for (; k + step <= last; k += step) Store(At(l, to + k) - (v0 * At(l, c0 + k) + v1 * At(l, c1 + k) + v2 * At(l, c2 + k)), l, to + k);
                    for (; k < last; k++) l[to + k] -= a0 * l[c0 + k] + a1 * l[c1 + k] + a2 * l[c2 + k];
                }
            }
        }
    }
}
