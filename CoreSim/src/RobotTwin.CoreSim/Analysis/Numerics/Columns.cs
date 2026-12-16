using System;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace RobotTwin.CoreSim.Analysis.Numerics
{
    /// <summary>
    /// [kip-hiz] Work on a few dozen long vectors at once, shared by the cores and in vector lanes: their products with one another, a set of
    /// them made orthonormal, new ones put together from them. Each sum is taken in the same order on any number of cores.
    /// </summary>
    internal static class Columns
    {
        private const int Rows = 256;   // of every vector together: kept in the cache

        /// <summary>Σ a·b, four lanes' sums added at the end.</summary>
        public static double Dot(double[] a, double[] b) => Dot(a.AsSpan(), b.AsSpan());

        private static double Dot(ReadOnlySpan<double> a, ReadOnlySpan<double> b)
        {
            int w = Vector<double>.Count, k = 0, n = a.Length;
            double sum = 0;
            if (Vector.IsHardwareAccelerated && n >= 2 * w)
            {
                var va = MemoryMarshal.Cast<double, Vector<double>>(a);
                var vb = MemoryMarshal.Cast<double, Vector<double>>(b);
                Vector<double> s0 = Vector<double>.Zero, s1 = s0;
                int i = 0;
                for (; i + 2 <= va.Length; i += 2)
                {
                    s0 += va[i] * vb[i];
                    s1 += va[i + 1] * vb[i + 1];
                }

                sum = Vector.Dot(s0 + s1, Vector<double>.One);
                k = i * w;
            }

            for (; k < n; k++) sum += a[k] * b[k];
            return sum;
        }

        /// <summary>to += c·from.</summary>
        public static void Add(double[] to, double c, double[] from) => Add(to.AsSpan(), c, from.AsSpan());

        private static void Add(Span<double> to, double c, ReadOnlySpan<double> from)
        {
            if (c == 0) return;
            var vt = MemoryMarshal.Cast<double, Vector<double>>(to);
            var vf = MemoryMarshal.Cast<double, Vector<double>>(from);
            var vc = new Vector<double>(c);
            for (int i = 0; i < vt.Length; i++) vt[i] += vc * vf[i];
            for (int k = vt.Length * Vector<double>.Count; k < to.Length; k++) to[k] += c * from[k];
        }

        /// <summary>The products of each of <paramref name="a"/> with each of <paramref name="b"/>, which are known to come out symmetric (aᵀ·M·a).</summary>
        public static double[] Gram(double[][] a, double[][] b)
        {
            int q = a.Length;
            var g = new double[q * q];
            Parallel.For(0, q, c =>
            {
                for (int r = 0; r <= c; r++) g[r * q + c] = g[c * q + r] = Dot(a[r], b[c]);
            });
            return g;
        }

        /// <summary>
        /// <paramref name="v"/> made orthonormal in M, <paramref name="mv"/> being M times each: without the motions in <paramref name="rigid"/>, and by
        /// the Cholesky factor of their products, twice. False when one of them is the others' (both are then left half done).
        /// </summary>
        /// <param name="kv">K times each, kept so as well (the rigid motions have none).</param>
        public static bool Orthonormal(double[][] v, double[][] mv, System.Collections.Generic.List<(double[] V, double[] Mv)> rigid, double[][]? kv = null)
        {
            int q = v.Length;
            for (int pass = 0; pass < 2; pass++)
            {
                Parallel.For(0, q, j =>
                {
                    foreach (var (r, mr) in rigid)
                    {
                        double c = -Dot(v[j], mr);
                        Add(v[j], c, r);
                        Add(mv[j], c, mr);
                    }
                });
                var g = Gram(v, mv);
                for (int i = 0; i < q; i++)
                    for (int j = 0; j <= i; j++)
                    {
                        double s = g[i * q + j], was = s;
                        for (int t = 0; t < j; t++) s -= g[i * q + t] * g[j * q + t];
                        if (i != j) g[i * q + j] = s / g[j * q + j];
                        else if (s > 1e-12 * was && double.IsFinite(s)) g[i * q + i] = Math.Sqrt(s);
                        else return false;
                    }

                Blocks(v[0].Length, (at, count) =>
                {
                    foreach (var set in kv == null ? new[] { v, mv } : new[] { v, mv, kv })
                        for (int j = 0; j < q; j++)
                        {
                            var own = set[j].AsSpan(at, count);
                            for (int t = 0; t < j; t++) Add(own, -g[j * q + t], set[t].AsSpan(at, count));
                            double scale = 1 / g[j * q + j];
                            for (int i = 0; i < own.Length; i++) own[i] *= scale;
                        }
                });
            }

            return true;
        }

        /// <summary><paramref name="v"/> (<paramref name="mv"/>: M times each) without what they have of <paramref name="s"/>, orthonormal in M with <paramref name="ms"/> M times each.</summary>
        public static void Without(double[][] v, double[][] mv, System.Collections.Generic.IReadOnlyList<double[]> s, System.Collections.Generic.IReadOnlyList<double[]> ms)
        {
            if (s.Count == 0) return;
            var c = new double[v.Length][];
            Parallel.For(0, v.Length, j => c[j] = Dots(ms, v[j], false));
            Blocks(v[0].Length, (at, count) =>
            {
                for (int j = 0; j < v.Length; j++)
                    for (int t = 0; t < s.Count; t++)
                    {
                        Add(v[j].AsSpan(at, count), -c[j][t], s[t].AsSpan(at, count));
                        Add(mv[j].AsSpan(at, count), -c[j][t], ms[t].AsSpan(at, count));
                    }
            });
        }

        /// <summary>The products of each of <paramref name="a"/> with <paramref name="b"/>.</summary>
        public static double[] Dots(System.Collections.Generic.IReadOnlyList<double[]> a, double[] b, bool cores = true)
        {
            var to = new double[a.Count];
            if (cores) Parallel.For(0, to.Length, i => to[i] = Dot(a[i], b));
            else
                for (int i = 0; i < to.Length; i++) to[i] = Dot(a[i], b);
            return to;
        }

        /// <summary>New vectors Σ from[c]·phi[c, j], as many as there are old ones.</summary>
        public static double[][] Combine(double[][] from, double[,] phi) => Combine(from, phi, from.Length, 0);

        /// <summary>The first <paramref name="few"/> of them, without the old ones before <paramref name="skip"/>.</summary>
        public static double[][] Combine(double[][] from, double[,] phi, int few, int skip)
        {
            int q = from.Length, n = from[0].Length;
            var to = new double[few][];
            for (int j = 0; j < few; j++) to[j] = new double[n];
            Blocks(n, (at, count) =>
            {
                for (int j = 0; j < few; j++)
                {
                    var own = to[j].AsSpan(at, count);
                    for (int c = skip; c < q; c++) Add(own, phi[c, j], from[c].AsSpan(at, count));
                }
            });
            return to;
        }

        private static void Blocks(int n, Action<int, int> body) => Parallel.For(0, (n + Rows - 1) / Rows, b => body(b * Rows, Math.Min(Rows, n - b * Rows)));
    }
}
