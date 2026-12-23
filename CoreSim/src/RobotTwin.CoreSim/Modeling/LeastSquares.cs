using System;
using System.Collections.Generic;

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

        /// <summary>J·Jᵀ whole, and for each row the last column in it that is not nought (as its columns' last rows: it is symmetric).</summary>
        public (double[][] A, int[] Last) Gram()
        {
            int m = Count;
            var a = new double[m][];
            var last = new int[m];
            var at = new List<(int Row, double Value)>[Unknowns];
            for (int p = 0; p < m; p++)
            {
                a[p] = new double[m];
                last[p] = p;
                for (int k = 0; k < Columns[p].Length; k++)
                    if (Values[p][k] != 0) (at[Columns[p][k]] ??= new List<(int, double)>()).Add((p, Values[p][k]));
            }

            foreach (var rows in at)
            {
                if (rows == null) continue;
                for (int i = 0; i < rows.Count; i++)
                {
                    var (p, v) = rows[i];
                    var row = a[p];
                    for (int j = i; j < rows.Count; j++) row[rows[j].Row] += v * rows[j].Value;
                    last[p] = Math.Max(last[p], rows[rows.Count - 1].Row);
                }
            }

            for (int p = 0; p < m; p++)
                for (int q = p + 1; q <= last[p]; q++)
                {
                    if (a[p][q] == 0) continue;
                    a[q][p] = a[p][q];
                }

            return (a, last);
        }
    }

    /// <summary>
    /// [sketch] [mate] The solver under the sketch and assembly constraints: a damped Gauss–Newton in its minimum-norm
    /// (dual) form, δ = −Jᵀ·(J·Jᵀ + λ·D)⁻¹·r, so whatever no equation holds stays where it was; λ grows when a step does
    /// not pay and keeps repeated equations, whose rows make J·Jᵀ singular, solvable. And the rank of the equations,
    /// which tells the freedom left and the rows that repeat earlier ones. It works on what each row holds alone
    /// [seyrek-cozum]: a row's noughts are neither computed nor carried, which changes no bit of the answer.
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
            for (; it < maxIterations && Max(r) > tolerance; it++)
            {
                int m = r.Length;
                var j = Jacobian(e, x);
                var (a, last) = j.Gram();
                double scale = 0;
                for (int p = 0; p < m; p++) scale = Math.Max(scale, a[p][p]);

                bool improved = false;
                var damped = new double[m][];
                for (int p = 0; p < m; p++) damped[p] = new double[m];
                for (int tries = 0; tries < 16; tries++)
                {
                    for (int p = 0; p < m; p++)
                    {
                        Array.Copy(a[p], damped[p], m);
                        damped[p][p] += lambda * (a[p][p] + 1e-9 * scale) + 1e-14 * scale;
                    }

                    var y = SolveLinear(damped, (double[])r.Clone(), (int[])last.Clone());
                    if (y == null)
                    {
                        lambda = Math.Max(1e-9, lambda * 10);
                        continue;
                    }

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

        /// <summary>
        /// Gaussian elimination with partial pivoting; null when singular. <paramref name="last"/>: each row's last column that is
        /// not nought, of a matrix whose noughts lie symmetric; no row below the furthest of them has anything in the columns done.
        /// </summary>
        private static double[]? SolveLinear(double[][] a, double[] b, int[] last)
        {
            int n = b.Length, reach = 0;
            var below = (int[])last.Clone();
            for (int c = 0; c < n; c++)
            {
                reach = Math.Max(reach, below[c]);
                int piv = c;
                for (int r = c + 1; r <= reach; r++)
                    if (Math.Abs(a[r][c]) > Math.Abs(a[piv][c])) piv = r;
                if (Math.Abs(a[piv][c]) < 1e-300) return null;
                if (piv != c)
                {
                    (a[c], a[piv]) = (a[piv], a[c]);
                    (b[c], b[piv]) = (b[piv], b[c]);
                    (last[c], last[piv]) = (last[piv], last[c]);
                }

                var top = a[c];
                int end = last[c];
                for (int r = c + 1; r <= reach; r++)
                {
                    var row = a[r];
                    double f = row[c] / top[c];
                    if (f == 0) continue;
                    for (int k = c; k <= end; k++) row[k] -= f * top[k];
                    last[r] = Math.Max(last[r], end);
                    b[r] -= f * b[c];
                }
            }

            var x = new double[n];
            for (int r = n - 1; r >= 0; r--)
            {
                double s = b[r];
                var row = a[r];
                for (int k = r + 1; k <= last[r]; k++) s -= row[k] * x[k];
                x[r] = s / row[r];
            }

            return x;
        }

        /// <summary>The rows of J (in order) that are combinations of earlier ones, by Gram–Schmidt; and J's rank.</summary>
        public static List<int> DependentRows(SparseRows j, out int rank)
        {
            var basis = new List<(int First, double[] V)>();   // each from its first unknown to its last
            var dependent = new List<int>();
            var v = new double[j.Unknowns];
            for (int r = 0; r < j.Count; r++)
            {
                var columns = j.Columns[r];
                double norm0 = 0;
                int lo = int.MaxValue, hi = -1;
                for (int k = 0; k < columns.Length; k++)
                {
                    double value = j.Values[r][k];
                    if (value == 0) continue;
                    v[columns[k]] = value;
                    norm0 += value * value;
                    lo = Math.Min(lo, columns[k]);
                    hi = columns[k];
                }

                norm0 = Math.Sqrt(norm0);
                for (int pass = 0; pass < 2; pass++)
                {
                    foreach (var (first, b) in basis)
                    {
                        int end = first + b.Length - 1;
                        if (first > hi || end < lo) continue;
                        double d = 0;
                        for (int c = Math.Max(first, lo), to = Math.Min(end, hi); c <= to; c++) d += v[c] * b[c - first];
                        if (d == 0) continue;
                        for (int k = 0; k < b.Length; k++) v[first + k] -= d * b[k];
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
                }

                Array.Clear(v, 0, v.Length);
            }

            rank = basis.Count;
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
        private readonly double[][] _l;   // J·Jᵀ + ε = L·D·Lᵀ: each row from its first column
        private readonly int[] _first;
        private readonly double[] _d;

        public FreeSpace(SparseRows j)
        {
            _j = j;
            int m = j.Count;
            var (a, _) = j.Gram();
            double scale = 0;
            for (int p = 0; p < m; p++) scale = Math.Max(scale, a[p][p]);
            _l = a;
            _first = new int[m];
            _d = new double[m];
            for (int r = 0; r < m; r++)
            {
                var row = a[r];
                int f = 0;
                while (f < r && row[f] == 0) f++;
                _first[r] = f;
                double d = row[r] + 1e-10 * scale;
                for (int c = f; c < r; c++)
                {
                    // row[c] holds L·D until the row is done
                    var other = a[c];
                    double s = row[c];
                    for (int k = Math.Max(f, _first[c]); k < c; k++) s -= row[k] * other[k];
                    row[c] = s;
                }

                for (int c = f; c < r; c++)
                {
                    double ld = row[c];
                    row[c] = ld / _d[c];
                    d -= ld * row[c];
                }

                _d[r] = Math.Max(d, 1e-14 * scale);
            }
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
                Solve(y);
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

        private void Solve(double[] b)
        {
            int m = b.Length;
            for (int r = 0; r < m; r++)
            {
                double s = b[r];
                var row = _l[r];
                for (int k = _first[r]; k < r; k++) s -= row[k] * b[k];
                b[r] = s;
            }

            for (int r = 0; r < m; r++) b[r] /= _d[r];
            for (int r = m - 1; r >= 0; r--)
            {
                var row = _l[r];
                double x = b[r];
                for (int k = _first[r]; k < r; k++) b[k] -= row[k] * x;
            }
        }
    }
}
