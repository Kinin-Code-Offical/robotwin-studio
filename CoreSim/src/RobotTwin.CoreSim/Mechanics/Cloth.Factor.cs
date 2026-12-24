using System;
using System.Numerics;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [kumas-temas] The step's system solved outright: L·Lᵀ over its band, two grid lines wide. A steel sheet's springs are ten thousand times and more its particles'
    /// inertia, and conjugate gradients were cut off at 300 iterations with the sheet still out of balance; the factor costs what some hundred of them do and is exact
    /// (but for where the sheet touches itself, which conjugate gradients go on with from there).
    /// </summary>
    public sealed partial class ClothSheet
    {
        private double[] _band = Array.Empty<double>();   // each column from its diagonal down, _wide numbers
        private double[] _line = Array.Empty<double>();
        private int _wide;
        private bool _outright;
        private int _factored;   // solves still to be made outright before conjugate gradients are tried again

        /// <summary>The conjugate gradients that take as long as the factor.</summary>
        private int Dear => (6 * Ny + 3) * (6 * Ny + 3) / 130;

        private void Factor(int n)
        {
            int all = 3 * n, w = _wide = 6 * Ny + 3;
            if (_band.Length != all * w) (_band, _line) = (new double[all * w], new double[all]);
            else Array.Clear(_band, 0, _band.Length);
            Assemble(n);
            Factor(all, w);
        }

        /// <summary>_cz = (L·Lᵀ)⁻¹·_cr.</summary>
        private void Outright(int n)
        {
            int all = 3 * n, w = _wide;
            for (int k = 0; k < n; k++)
                for (int a = 0; a < 3; a++) _line[3 * k + a] = _cr[a * n + k];
            var z = _line;
            var l = _band;
            for (int j = 0; j < all; j++)
            {
                int to = Math.Min(w, all - j);
                double v = z[j] /= l[j * w];
                if (v != 0 && to > 1) Add(z, j + 1, l, j * w + 1, -v, to - 1);
            }

            for (int j = all - 1; j >= 0; j--)
            {
                int to = Math.Min(w, all - j);
                z[j] = (z[j] - (to > 1 ? Dot(l, j * w + 1, z, j + 1, to - 1) : 0)) / l[j * w];
            }

            for (int k = 0; k < n; k++)
                for (int a = 0; a < 3; a++) _cz[a * n + k] = _pinned[k] ? 0 : z[3 * k + a];
        }

        /// <summary>The system in its band: what <see cref="Multiply"/> does, written out.</summary>
        private void Assemble(int n)
        {
            for (int k = 0; k < n; k++) Diagonal(k, _pinned[k] ? 1 : _heavy[k]);
            for (int c = 0; c < _links.Length; c++)
            {
                int at = _springAt[c] % n, a = _links[c].A, b = _links[c].B;
                var run = _spring[_springAt[c] / n].C;
                var along = new Vec3(run[at], run[n + at], run[2 * n + at]);
                double side = run[3 * n + at];
                if (side == 0 && along.LengthSquared == 0) continue;
                Outer(a, a, along, along);
                Outer(b, b, along, along);
                Outer(a, b, along, -along);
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
                Vec3 ga = new Vec3(run[at], run[n + at], run[2 * n + at]), gb = new Vec3(run[3 * n + at], run[4 * n + at], run[5 * n + at]);
                (at4[0], at4[1], at4[2], of4[0], of4[1], of4[2]) = (_hinges[c].A, _hinges[c].M, _hinges[c].B, ga, -(ga + gb), gb);
                Squared(at4.Slice(0, 3), of4);
            }

            for (int c = 0; c < _twists.Length; c++)
            {
                int at = _twistAt[c];
                var nrm = new Vec3(_twist.C[at], _twist.C[n + at], _twist.C[2 * n + at]);
                (at4[0], at4[1], at4[2], at4[3], of4[0], of4[1], of4[2], of4[3]) = (_twists[c].A, _twists[c].B, _twists[c].C, _twists[c].D, nrm, -nrm, -nrm, nrm);
                Squared(at4, of4);
            }

            foreach (var t in Touches)
            {
                if (t.Off) continue;
                double w = t.Weight * t.Weight;
                if (t.Self)
                {
                    foreach (int k in stackalloc[] { t.A, t.B })
                    {
                        Outer(k, k, t.Out * (t.K - t.Kt), t.Out);
                        if (!_pinned[k]) Diagonal(k, t.Kt);
                    }

                    continue;
                }

                int many = t.B < 0 ? 1 : 3;
                (at4[0], at4[1], at4[2]) = (t.A, t.B, t.C);
                for (int i = 0; i < many; i++)
                    for (int j = 0; j <= i; j++)
                    {
                        Outer(at4[i], at4[j], t.Out * ((t.K - t.Kt) * w), t.Out);
                        if (i == j && !_pinned[at4[i]]) Diagonal(at4[i], t.Kt * w);
                        else if (i != j) Along(at4[i], at4[j], t.Kt * w);
                    }
            }

            void Squared(Span<int> at, Span<Vec3> of)
            {
                for (int i = 0; i < at.Length; i++)
                    for (int j = 0; j <= i; j++) Outer(at[i], at[j], of[i], of[j]);
            }
        }

        private void Diagonal(int k, double v)
        {
            for (int a = 0; a < 3; a++) _band[(3 * k + a) * _wide] += v;
        }

        /// <summary>v·1 between two particles.</summary>
        private void Along(int p, int q, double v)
        {
            if (_pinned[p] || _pinned[q]) return;
            int hi = Math.Max(p, q), lo = Math.Min(p, q);
            for (int a = 0; a < 3; a++) _band[(3 * lo + a) * _wide + 3 * (hi - lo)] += v;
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
                l[at] += u.X * v.X;
                l[at + 1] += u.Y * v.X;
                l[at + 2] += u.Z * v.X;
                l[at + w + 1] += u.Y * v.Y;
                l[at + w + 2] += u.Z * v.Y;
                l[at + 2 * w + 2] += u.Z * v.Z;
                return;
            }

            l[at] += u.X * v.X;
            l[at + 1] += u.Y * v.X;
            l[at + 2] += u.Z * v.X;
            l[at + w] += u.X * v.Y;
            l[at + w + 1] += u.Y * v.Y;
            l[at + w + 2] += u.Z * v.Y;
            l[at + 2 * w] += u.X * v.Z;
            l[at + 2 * w + 1] += u.Y * v.Z;
            l[at + 2 * w + 2] += u.Z * v.Z;
        }

        /// <summary>L over the band's own numbers, a particle's three columns at a time.</summary>
        private void Factor(int all, int w)
        {
            var l = _band;
            int step = Vector<double>.Count;
            for (int j = 0; j < all; j += 3)
            {
                int end = Math.Min(all, j + w);   // the rows its columns reach
                int c0 = j * w, c1 = c0 + w - 1, c2 = c1 + w - 1;   // row i of each is at c + (i - j)
                for (int c = 0; c < 3; c++)
                {
                    int own = c == 0 ? c0 : c == 1 ? c1 : c2;
                    if (c > 0)
                    {
                        double a0 = l[c0 + c], a1 = c > 1 ? l[c1 + c] : 0;
                        for (int i = c; i < end - j; i++) l[own + i] -= a0 * l[c0 + i] + (c > 1 ? a1 * l[c1 + i] : 0);
                    }

                    double d = 1 / (l[own + c] = Math.Sqrt(l[own + c]));
                    for (int i = c + 1; i < end - j; i++) l[own + i] *= d;
                }

                for (int i = 3; i < end - j; i++)
                {
                    double a0 = l[c0 + i], a1 = l[c1 + i], a2 = l[c2 + i];
                    if (a0 == 0 && a1 == 0 && a2 == 0) continue;
                    int to = (j + i) * w - i, k = i, last = end - j;
                    var v0 = new Vector<double>(a0);
                    var v1 = new Vector<double>(a1);
                    var v2 = new Vector<double>(a2);
                    for (; k + step <= last; k += step) Store(At(l, to + k) - (v0 * At(l, c0 + k) + v1 * At(l, c1 + k) + v2 * At(l, c2 + k)), l, to + k);
                    for (; k < last; k++) l[to + k] -= a0 * l[c0 + k] + a1 * l[c1 + k] + a2 * l[c2 + k];
                }
            }
        }
    }
}
