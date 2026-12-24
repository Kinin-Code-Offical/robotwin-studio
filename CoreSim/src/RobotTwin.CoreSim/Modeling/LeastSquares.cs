using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Analysis.Numerics;

namespace RobotTwin.CoreSim.Modeling
{
    /// <summary>
    /// [seyrek-cozum] Equations written a block at a time (a sketch's constraint, an assembly's mate), each block reading a few of
    /// the unknowns: what a block does not read cannot change it, so its derivatives are taken for what it reads alone.
    /// </summary>
    internal interface IEquations
    {
        int Unknowns { get; }

        int Blocks { get; }

        /// <summary>Appends the block's rows, each zero when it holds; the unknowns it reads go to <paramref name="reads"/> when given.</summary>
        void Write(int block, double[] x, List<double> rows, ISet<int>? reads);
    }

    /// <summary>[seyrek-cozum] The derivatives of <see cref="IEquations"/>: each row's own unknowns (ascending) and its values there.</summary>
    internal sealed class SparseRows
    {
        public int Unknowns;
        public readonly List<int[]> Columns = new List<int[]>();
        public readonly List<double[]> Values = new List<double[]>();

        /// <summary>The block each row came from.</summary>
        public readonly List<int> Owners = new List<int>();

        public int Count => Values.Count;

        /// <summary>J·x.</summary>
        public double[] Times(double[] x)
        {
            var y = new double[Count];
            for (int r = 0; r < y.Length; r++)
            {
                var c = Columns[r];
                var v = Values[r];
                double s = 0;
                for (int k = 0; k < c.Length; k++) s += v[k] * x[c[k]];
                y[r] = s;
            }

            return y;
        }

        /// <summary>Jᵀ·y.</summary>
        public double[] Across(double[] y)
        {
            var x = new double[Unknowns];
            for (int r = 0; r < y.Length; r++)
            {
                var c = Columns[r];
                var v = Values[r];
                for (int k = 0; k < c.Length; k++) x[c[k]] += v[k] * y[r];
            }

            return x;
        }
    }

    /// <summary>
    /// [cizim-buyume] J·Jᵀ with something on its diagonal, factored as L·D·Lᵀ. The rows are taken in an order that keeps those sharing
    /// unknowns together, and each is kept from its first entry to the diagonal: a drawing's time grows with the drawing, whatever order
    /// it was drawn in, and parts that share nothing are solved apart. Many rows on one unknown (dimensions all from one corner)
    /// fill it whatever the order; the inner products go in vector lanes.
    /// </summary>
    internal sealed class RowProducts
    {
        private readonly int[] _place;     // each row's place in the order
        private readonly int[] _first;     // by place: the first place it meets
        private readonly double[][] _a;    // by place, from there to the diagonal
        private readonly double[][] _l;
        private readonly double[] _d, _b;

        /// <summary>The largest entry on the diagonal.</summary>
        public double Scale { get; }

        /// <param name="j">The rows.</param>
        /// <param name="place">Their order, from <see cref="Order"/> (of rows like these: any order is right, a good one is quick).</param>
        public RowProducts(SparseRows j, int[] place)
        {
            int m = j.Count;
            _place = place;
            _first = new int[m];
            _a = new double[m][];
            _l = new double[m][];
            _d = new double[m];
            _b = new double[m];
            var row = new int[m];
            for (int r = 0; r < m; r++) row[place[r]] = r;

            // the unknowns' rows, by place
            var at = new List<(int Place, double Value)>?[j.Unknowns];
            for (int p = 0; p < m; p++)
            {
                _first[p] = p;
                var c = j.Columns[row[p]];
                var v = j.Values[row[p]];
                for (int k = 0; k < c.Length; k++)
                {
                    if (v[k] == 0) continue;
                    var met = at[c[k]] ??= new List<(int, double)>();
                    met.Add((p, v[k]));
                    _first[p] = Math.Min(_first[p], met[0].Place);
                }
            }

            for (int p = 0; p < m; p++)
            {
                _a[p] = new double[p - _first[p] + 1];
                _l[p] = new double[p - _first[p] + 1];
            }

            foreach (var met in at)
            {
                if (met == null) continue;
                for (int i = 0; i < met.Count; i++)
                {
                    var (p, v) = met[i];
                    var to = _a[p];
                    int first = _first[p];
                    for (int k = 0; k <= i; k++) to[met[k].Place - first] += v * met[k].Value;
                }
            }

            for (int p = 0; p < m; p++) Scale = Math.Max(Scale, _a[p][p - _first[p]]);
        }

        /// <summary>Factors J·Jᵀ + <paramref name="share"/>·(its diagonal + 1e-9 of the largest) + <paramref name="more"/>·I; a pivot is at least <paramref name="least"/>.</summary>
        public void Factor(double share, double more, double least)
        {
            for (int p = 0; p < _a.Length; p++)
            {
                int first = _first[p], own = p - first;
                var row = _l[p];
                Array.Copy(_a[p], row, own);
                double d = _a[p][own];
                d += share * (d + 1e-9 * Scale) + more;

                // row[k] is L·D until the row is done
                for (int q = first + 1; q < p; q++)
                {
                    int from = Math.Max(first, _first[q]);
                    if (from < q) row[q - first] -= Columns.Dot(row.AsSpan(from - first, q - from), _l[q].AsSpan(from - _first[q], q - from));
                }

                for (int k = 0; k < own; k++)
                {
                    double ld = row[k];
                    row[k] = ld / _d[first + k];
                    d -= ld * row[k];
                }

                _d[p] = Math.Max(d, least);
            }
        }

        /// <summary>The answer for <paramref name="b"/>, in its place.</summary>
        public void Solve(double[] b)
        {
            int m = _a.Length;
            for (int r = 0; r < m; r++) _b[_place[r]] = b[r];
            for (int p = 1; p < m; p++)
                if (_first[p] < p) _b[p] -= Columns.Dot(_l[p].AsSpan(0, p - _first[p]), _b.AsSpan(_first[p], p - _first[p]));
            for (int p = 0; p < m; p++) _b[p] /= _d[p];
            for (int p = m - 1; p > 0; p--)
                if (_first[p] < p) Columns.Add(_b.AsSpan(_first[p], p - _first[p]), -_b[p], _l[p].AsSpan(0, p - _first[p]));
            for (int r = 0; r < m; r++) b[r] = _b[_place[r]];
        }

        /// <summary>
        /// The rows' places: breadth first over the unknowns they share, from a row at an end of what hangs together, turned round
        /// (Cuthill–McKee). <paramref name="part"/>: which of the parts that share no unknown each row is in.
        /// </summary>
        public static int[] Order(SparseRows j, out int[] part)
        {
            int m = j.Count, stamp = 0, done = 0, parts = 0;
            var rows = new List<int>?[j.Unknowns];
            for (int r = 0; r < m; r++)
                foreach (int c in j.Columns[r]) (rows[c] ??= new List<int>()).Add(r);
            var near = new int[m];
            for (int r = 0; r < m; r++)
                foreach (int c in j.Columns[r]) near[r] += rows[c]!.Count;
            Comparison<int> fewer = (p, q) => near[p] != near[q] ? near[p].CompareTo(near[q]) : p.CompareTo(q);
            var byNear = new int[m];
            for (int r = 0; r < m; r++) byNear[r] = r;
            Array.Sort(byNear, fewer);

            var place = new int[m];
            var of = new int[m];
            int[] seen = new int[m], read = new int[j.Unknowns];
            var walk = new List<int>();
            var next = new List<int>();
            void Walk(int from)
            {
                stamp++;
                walk.Clear();
                walk.Add(from);
                seen[from] = stamp;
                for (int h = 0; h < walk.Count; h++)
                {
                    next.Clear();
                    foreach (int c in j.Columns[walk[h]])
                    {
                        if (read[c] == stamp) continue;
                        read[c] = stamp;
                        foreach (int r in rows[c]!)
                        {
                            if (seen[r] == stamp) continue;
                            seen[r] = stamp;
                            next.Add(r);
                        }
                    }

                    next.Sort(fewer);
                    walk.AddRange(next);
                }
            }

            foreach (int start in byNear)
            {
                if (of[start] != 0) continue;
                Walk(start);
                for (int k = 0; k < 2 && walk.Count > 2; k++) Walk(walk[walk.Count - 1]);
                parts++;
                for (int k = 0; k < walk.Count; k++)
                {
                    of[walk[k]] = parts;
                    place[walk[k]] = done + walk.Count - 1 - k;
                }

                done += walk.Count;
            }

            part = of;
            return place;
        }
    }

    /// <summary>
    /// [sketch] [mate] The solver under the sketch and assembly constraints: a damped Gauss–Newton in its minimum-norm
    /// (dual) form, δ = −Jᵀ·(J·Jᵀ + λ·D)⁻¹·r, so whatever no equation holds stays where it was; λ grows when a step does
    /// not pay and keeps repeated equations, whose rows make J·Jᵀ singular, solvable. And the rank of the equations,
    /// which tells the freedom left and the rows that repeat earlier ones. It works on what each row holds alone
    /// [seyrek-cozum], in an order that keeps it together [cizim-buyume].
    /// </summary>
    internal static class LeastSquares
    {
        /// <summary>Every block's rows at <paramref name="x"/>.</summary>
        public static double[] Values(IEquations e, double[] x)
        {
            var rows = new List<double>();
            for (int k = 0; k < e.Blocks; k++) e.Write(k, x, rows, null);
            return rows.ToArray();
        }

        /// <summary>The central-difference derivatives at <paramref name="x"/> (x is restored).</summary>
        public static SparseRows Jacobian(IEquations e, double[] x)
        {
            var j = new SparseRows { Unknowns = x.Length };
            List<double> rows = new List<double>(), more = new List<double>(), less = new List<double>();
            var reads = new SortedSet<int>();
            for (int k = 0; k < e.Blocks; k++)
            {
                rows.Clear();
                reads.Clear();
                e.Write(k, x, rows, reads);
                if (rows.Count == 0) continue;
                var columns = new int[reads.Count];
                reads.CopyTo(columns);
                int first = j.Count;
                for (int r = 0; r < rows.Count; r++)
                {
                    j.Columns.Add(columns);
                    j.Values.Add(new double[columns.Length]);
                    j.Owners.Add(k);
                }

                for (int i = 0; i < columns.Length; i++)
                {
                    int c = columns[i];
                    double h = 1e-6 * Math.Max(1.0, Math.Abs(x[c])), keep = x[c];
                    more.Clear();
                    less.Clear();
                    x[c] = keep + h;
                    e.Write(k, x, more, null);
                    x[c] = keep - h;
                    e.Write(k, x, less, null);
                    x[c] = keep;
                    for (int r = 0; r < rows.Count; r++) j.Values[first + r][i] = (more[r] - less[r]) / (2 * h);
                }
            }

            return j;
        }

        /// <summary>
        /// Drives every residual to within <paramref name="tolerance"/>, moving the unknowns as little as it can. Returns the
        /// unknowns, the residuals there and the iterations taken.
        /// </summary>
        public static (double[] X, double[] R, int Iterations) MinNorm(IEquations e, double[] start, double tolerance, int maxIterations = 200)
        {
            var x = (double[])start.Clone();
            var r = Values(e, x);
            double cost = Sum(r), lambda = 1e-6;
            int n = x.Length, it = 0;
            int[]? place = null;
            for (; it < maxIterations && Max(r) > tolerance; it++)
            {
                var j = Jacobian(e, x);
                if (place?.Length != j.Count) place = RowProducts.Order(j, out _);
                var held = new RowProducts(j, place);
                bool improved = false;
                for (int tries = 0; tries < 16; tries++)
                {
                    held.Factor(lambda, 1e-14 * held.Scale, 1e-15 * held.Scale);
                    var y = (double[])r.Clone();
                    held.Solve(y);
                    var trial = j.Across(y);
                    for (int c = 0; c < n; c++) trial[c] = x[c] - trial[c];
                    var rt = Values(e, trial);
                    double ct = Sum(rt);
                    if (ct < cost)
                    {
                        x = trial;
                        r = rt;
                        cost = ct;
                        lambda = Math.Max(1e-12, lambda * 0.1);
                        improved = true;
                        break;
                    }

                    lambda = Math.Max(1e-9, lambda * 10);
                }

                if (!improved) break;
            }

            return (x, r, it);
        }

        public static double Sum(double[] r)
        {
            double s = 0;
            foreach (double v in r) s += v * v;
            return s;
        }

        public static double Max(double[] r)
        {
            double s = 0;
            foreach (double v in r) s = Math.Max(s, Math.Abs(v));
            return s;
        }

        /// <summary>The rows of J (in order) that are combinations of earlier ones, by Gram–Schmidt; and J's rank.</summary>
        public static List<int> DependentRows(SparseRows j, out int rank)
        {
            // The unknowns numbered as the ordered rows meet them: each row reaches over few. Parts that share none are looked at apart.
            var place = RowProducts.Order(j, out var part);
            var row = new int[j.Count];
            for (int r = 0; r < row.Length; r++) row[place[r]] = r;
            var number = new int[j.Unknowns];
            int numbered = 0;
            foreach (int r in row)
                foreach (int c in j.Columns[r])
                    if (number[c] == 0) number[c] = ++numbered;

            var bases = new Dictionary<int, List<(int First, double[] V)>>();   // each from its first unknown to its last
            var dependent = new List<int>();
            var v = new double[numbered + 1];
            rank = 0;
            for (int r = 0; r < j.Count; r++)
            {
                var columns = j.Columns[r];
                double norm0 = 0;
                int lo = int.MaxValue, hi = -1;
                for (int k = 0; k < columns.Length; k++)
                {
                    double value = j.Values[r][k];
                    if (value == 0) continue;
                    int c = number[columns[k]];
                    v[c] = value;
                    norm0 += value * value;
                    lo = Math.Min(lo, c);
                    hi = Math.Max(hi, c);
                }

                norm0 = Math.Sqrt(norm0);
                if (!bases.TryGetValue(part[r], out var basis)) bases[part[r]] = basis = new List<(int, double[])>();
                for (int pass = 0; pass < 2; pass++)
                {
                    foreach (var (first, b) in basis)
                    {
                        int end = first + b.Length - 1;
                        if (first > hi || end < lo) continue;
                        int from = Math.Max(first, lo), to = Math.Min(end, hi);
                        double d = Columns.Dot(v.AsSpan(from, to - from + 1), b.AsSpan(from - first, to - from + 1));
                        if (d == 0) continue;
                        Columns.Add(v.AsSpan(first, b.Length), -d, b);
                        lo = Math.Min(lo, first);
                        hi = Math.Max(hi, end);
                    }
                }

                double norm = 0;
                for (int c = lo; c <= hi; c++) norm += v[c] * v[c];
                norm = Math.Sqrt(norm);
                if (norm0 < 1e-12 || norm < 1e-7 * Math.Max(1.0, norm0)) dependent.Add(r);
                else
                {
                    while (v[lo] == 0) lo++;
                    while (v[hi] == 0) hi--;
                    var own = new double[hi - lo + 1];
                    for (int c = lo; c <= hi; c++) own[c - lo] = v[c] / norm;
                    basis.Add((lo, own));
                    rank++;
                }

                Array.Clear(v, 0, v.Length);
            }

            return dependent;
        }
    }

    /// <summary>
    /// [seyrek-cozum] What a set of equations leaves free: the part of a move that none of them feels. A move's held part is
    /// Jᵀ·(J·Jᵀ + ε)⁻¹·J of it; what the small ε lets by is taken off by doing it again. An equation counts as holding when its
    /// strength is over 1e-5 of the strongest one's, so repeated equations, noisy at 1e-8, hold nothing twice.
    /// </summary>
    internal sealed class FreeSpace
    {
        private readonly SparseRows _j;
        private readonly RowProducts _held;

        public FreeSpace(SparseRows j)
        {
            _j = j;
            _held = new RowProducts(j, RowProducts.Order(j, out _));
            _held.Factor(0, 1e-10 * _held.Scale, 1e-14 * _held.Scale);
        }

        /// <summary>The free part of a move.</summary>
        public double[] Of(double[] move)
        {
            var x = (double[])move.Clone();
            if (_j.Count == 0) return x;
            double size = Math.Sqrt(LeastSquares.Sum(move));
            for (int pass = 0; pass < 40; pass++)
            {
                var y = _j.Times(x);
                _held.Solve(y);
                var held = _j.Across(y);
                double off = 0;
                for (int i = 0; i < x.Length; i++)
                {
                    x[i] -= held[i];
                    off += held[i] * held[i];
                }

                if (Math.Sqrt(off) <= 1e-14 * size) break;
            }

            return x;
        }
    }
}
