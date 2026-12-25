using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;

namespace RobotTwin.CoreSim.Analysis.Numerics
{
    /// <summary>
    /// [f-render-hiz-2] A symmetric positive definite sparse matrix factored once, A = L·Lᵀ, so each solve after is two
    /// triangular sweeps instead of a conjugate-gradient run. The free unknowns (held ones left out) are renumbered by reverse
    /// Cuthill–McKee over the matrix's node graph, its blocks kept together, which keeps a mesh's profile narrow; L is kept
    /// row by row over each row's envelope (its first nonzero to the diagonal), the factorization's inner products vectorised.
    /// For a part meshed in quadratic tetrahedra (20 000 unknowns, a few hundred wide) it factors in about a second and solves
    /// in milliseconds. <see cref="TryFactor"/> declines a matrix whose envelope would not fit the memory allowed, or one that
    /// is not positive definite; the caller then keeps its iterative solver.
    /// </summary>
    public sealed class SkylineCholesky : DirectFactor
    {
        /// <summary>The largest envelope factored (entries): 40 million doubles, 320 MB.</summary>
        public const long MaxEntries = 40_000_000;

        /// <summary>[hf-render] The rows factored together on the cores, and the multiply–adds a panel of them has to have for the cores to share it.</summary>
        private const int Panel = 32;

        private const double SharedFrom = 2e6;

        private readonly int[] _order;     // the new position's original unknown
        private readonly int[] _first;     // each new row's first column in its envelope
        private readonly long[] _start;    // where each row's envelope begins in _l (its first column's entry)
        private readonly double[] _l;
        private readonly int _n, _size;
        private double[]? _work, _work2;   // made by the first solve: a render's threads take a factor beside theirs for loads alone too

        private SkylineCholesky(int size, int[] order, int[] first, long[] start, double[] l)
        {
            _size = size;
            _n = order.Length;
            _order = order;
            _first = first;
            _start = start;
            _l = l;
        }

        /// <summary>[hf-render] The same factor for another thread: what is stored is shared, a solve's own room is not.</summary>
        public override DirectFactor Beside() => new SkylineCholesky(_size, _order, _first, _start, _l);

        /// <summary>The unknowns factored (the free ones).</summary>
        public override int Count => _n;

        /// <summary>The envelope's entries stored.</summary>
        public override long Entries => _l.LongLength;

        /// <summary>
        /// Factors <paramref name="a"/> over its unknowns not in <paramref name="fixedDof"/>; null when its envelope is over
        /// <see cref="MaxEntries"/> or it is not positive definite. <paramref name="cores"/>: how many share it (0 = all).
        /// </summary>
        public static SkylineCholesky? TryFactor(SparseMatrix a, bool[]? fixedDof = null, CancellationToken cancel = default, int cores = 0)
        {
            var plan = Layout.Of(a, fixedDof);
            return plan == null || plan.Entries > MaxEntries ? null : Factor(a, plan, cancel, cores);
        }

        /// <summary>[carpan-secimi] The order the unknowns are taken in and where each row's envelope stands: the matrix's pattern alone, whatever its numbers.</summary>
        internal sealed class Layout
        {
            public readonly List<int> Order;
            public readonly int[] First, Position;
            public readonly long[] Start;

            /// <summary>The factorization's inner products over the rows' envelopes: about Σ hᵢ²/2 for a row hᵢ wide.</summary>
            public readonly double MultiplyAdds;

            private Layout(List<int> order, int[] first, long[] start, int[] position)
            {
                (Order, First, Start, Position) = (order, first, start, position);
                for (int i = 0; i < first.Length; i++) MultiplyAdds += 0.5 * (i - first[i]) * (double)(i - first[i]);
            }

            public long Entries => Start[Start.Length - 1];

            public static Layout? Of(SparseMatrix a, bool[]? fixedDof) => Plan(a, fixedDof) is { } p ? new Layout(p.Order, p.First, p.Start, p.Position) : null;
        }

        /// <summary>
        /// [f-render-hiz-2] The factorization's cost before doing it: its envelope's entries and its multiply–adds (each row's
        /// inner products over the rows it overlaps, about Σ hᵢ²/2 for a row hᵢ wide), from the same ordering; null for a
        /// matrix it cannot plan. A caller weighs it against an iterative solve's (an iteration about 2·nonzeros).
        /// </summary>
        public static (long Entries, double MultiplyAdds)? Cost(SparseMatrix a, bool[]? fixedDof = null) =>
            Layout.Of(a, fixedDof) is { } plan ? (plan.Entries, plan.MultiplyAdds) : null;

        private static (List<int> Order, int[] First, long[] Start, int[] Position)? Plan(SparseMatrix a, bool[]? fixedDof)
        {
            int size = a.Size, bs = Math.Max(1, a.BlockSize);
            if (size == 0 || size % bs != 0) return null;
            int nodes = size / bs;

            // the node graph: a node's neighbours are its first unknown's columns, by block
            var adj = new List<int>[nodes];
            for (int v = 0; v < nodes; v++)
            {
                adj[v] = new List<int>();
                int row = v * bs;
                int last = -1;
                for (int k = a.RowStart[row]; k < a.RowStart[row + 1]; k++)
                {
                    int u = a.Columns[k] / bs;
                    if (u != v && u != last) adj[v].Add(u);
                    last = u;
                }
            }

            var nodeOrder = ReverseCuthillMcKee(adj);
            var order = new List<int>(size);
            foreach (int v in nodeOrder)
                for (int c = 0; c < bs; c++)
                {
                    int dof = v * bs + c;
                    if (fixedDof == null || !fixedDof[dof]) order.Add(dof);
                }

            int n = order.Count;
            var position = new int[size];
            for (int i = 0; i < size; i++) position[i] = -1;
            for (int i = 0; i < n; i++) position[order[i]] = i;

            // each row's envelope: its first free column at or before the diagonal
            var first = new int[n];
            for (int i = 0; i < n; i++)
            {
                int row = order[i], f = i;
                for (int k = a.RowStart[row]; k < a.RowStart[row + 1]; k++)
                {
                    int j = position[a.Columns[k]];
                    if (j >= 0 && j < f) f = j;
                }

                first[i] = f;
            }

            var start = new long[n + 1];
            for (int i = 0; i < n; i++) start[i + 1] = start[i] + (i - first[i] + 1);
            return (order, first, start, position);
        }

        internal static SkylineCholesky? Factor(SparseMatrix a, Layout plan, CancellationToken cancel = default, int cores = 0)
        {
            var (order, first, start, position) = (plan.Order, plan.First, plan.Start, plan.Position);
            int n = order.Count, size = a.Size;
            var l = new double[start[n]];
            for (int i = 0; i < n; i++)
            {
                int row = order[i];
                for (int k = a.RowStart[row]; k < a.RowStart[row + 1]; k++)
                {
                    int j = position[a.Columns[k]];
                    if (j < 0 || j > i) continue;
                    l[start[i] + (j - first[i])] = a.Values[k];
                }
            }

            // L Lᵀ row by row: l_ij = (a_ij − Σ_k l_ik l_jk) / l_jj over the two rows' common envelope, then the diagonal
            void Row(int i, int begin, int end)
            {
                long si = start[i];
                int fi = first[i];
                for (int j = begin; j < end; j++)
                {
                    long sj = start[j];
                    int fj = first[j];
                    int from = Math.Max(fi, fj);
                    double s = l[si + (j - fi)] - Dot(l, si + (from - fi), l, sj + (from - fj), j - from);
                    l[si + (j - fi)] = s / l[sj + (j - fj)];
                }
            }

            // [hf-render] a panel of rows at a time: what its rows take from the finished ones before it is each row's own work, shared by
            // the cores; what they take from one another comes after, in order. The sums are the same ones, so is every bit.
            bool shared = plan.MultiplyAdds / n * Panel > SharedFrom && cores != 1;
            var on = new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = cores > 0 ? cores : Environment.ProcessorCount };
            for (int p = 0; p < n; p += Panel)
            {
                cancel.ThrowIfCancellationRequested();
                int end = Math.Min(n, p + Panel), from = p;
                if (shared) System.Threading.Tasks.Parallel.For(p, end, on, i => Row(i, first[i], Math.Min(from, i)));
                for (int i = p; i < end; i++)
                {
                    int fi = first[i];
                    Row(i, shared ? Math.Max(fi, p) : fi, i);
                    long si = start[i];
                    double d = l[si + (i - fi)] - Dot(l, si, l, si, i - fi);
                    if (!(d > 0) || !double.IsFinite(d)) return null;
                    l[si + (i - fi)] = Math.Sqrt(d);
                }
            }

            return new SkylineCholesky(size, order.ToArray(), first, start, l);
        }

        /// <summary>Σ a[ia + k]·b[ib + k] over <paramref name="count"/> entries, vectorised.</summary>
        private static double Dot(double[] a, long ia, double[] b, long ib, int count)
        {
            if (count <= 0) return 0;
            var sa = new Span<double>(a, (int)ia, count);
            var sb = new Span<double>(b, (int)ib, count);
            int w = Vector<double>.Count, k = 0;
            double sum = 0;
            if (Vector.IsHardwareAccelerated && count >= 2 * w)
            {
                var acc = Vector<double>.Zero;
                for (; k + w <= count; k += w) acc += new Vector<double>(sa.Slice(k, w)) * new Vector<double>(sb.Slice(k, w));
                sum = Vector.Dot(acc, Vector<double>.One);
            }

            for (; k < count; k++) sum += sa[k] * sb[k];
            return sum;
        }

        /// <summary>a[ia + k] −= b[ib + k]·by over <paramref name="count"/> entries, vectorised.</summary>
        private static void Take(double[] a, int ia, double[] b, long ib, int count, double by)
        {
            if (count <= 0) return;
            var sa = new Span<double>(a, ia, count);
            var sb = new Span<double>(b, (int)ib, count);
            int w = Vector<double>.Count, k = 0;
            if (Vector.IsHardwareAccelerated)
            {
                var v = new Vector<double>(by);
                for (; k + w <= count; k += w) (new Vector<double>(sa.Slice(k, w)) - new Vector<double>(sb.Slice(k, w)) * v).CopyTo(a, ia + k);
            }

            for (; k < count; k++) sa[k] -= sb[k] * by;
        }

        /// <summary>x = A⁻¹·b over the free unknowns (held ones set to zero).</summary>
        public override void Solve(double[] b, double[] x)
        {
            var y = _work ??= new double[_n];
            for (int i = 0; i < _n; i++) y[i] = b[_order[i]];
            // L y = b, row by row
            for (int i = 0; i < _n; i++)
            {
                long si = _start[i];
                int fi = _first[i];
                y[i] = (y[i] - Dot(_l, si, y, fi, i - fi)) / _l[si + (i - fi)];
            }

            // Lᵀ x = y, by columns from the last
            var z = _work2 ??= new double[_n];
            Array.Copy(y, z, _n);
            for (int i = _n - 1; i >= 0; i--)
            {
                long si = _start[i];
                int fi = _first[i];
                double xi = z[i] / _l[si + (i - fi)];
                z[i] = xi;
                Take(z, fi, _l, si, i - fi, xi);
            }

            Array.Clear(x, 0, Math.Min(x.Length, _size));
            for (int i = 0; i < _n; i++) x[_order[i]] = z[i];
        }

        /// <summary>
        /// [kip-hiz] x = A⁻¹·b for many right sides: eight (two vector widths) go through the factor together, as long as reading it takes the time one of them
        /// would, and the cores share the groups. The arithmetic of each is the same on any width.
        /// </summary>
        public override void Solve(double[][] b, double[][] x)
        {
            int wide = 2 * Vector<double>.Count;
            System.Threading.Tasks.Parallel.For(0, (b.Length + wide - 1) / wide, () => new Vector<double>[2 * _n], (g, _, y) =>
            {
                Together(b, x, g * wide, Math.Min(wide, b.Length - g * wide), y);
                return y;
            }, _ => { });
        }

        private void Together(double[][] b, double[][] x, int from, int count, Vector<double>[] y)
        {
            int w = Vector<double>.Count;
            var lanes = System.Runtime.InteropServices.MemoryMarshal.Cast<Vector<double>, double>(y.AsSpan());
            for (int i = 0; i < _n; i++)
                for (int r = 0; r < 2 * w; r++) lanes[2 * w * i + r] = r < count ? b[from + r][_order[i]] : 0;

            // L y = b, row by row
            for (int i = 0; i < _n; i++)
            {
                int fi = _first[i], m = i - fi, k = 0;
                var l = new ReadOnlySpan<double>(_l, (int)_start[i], m + 1);
                var own = new ReadOnlySpan<Vector<double>>(y, 2 * fi, 2 * m);
                Vector<double> a0 = Vector<double>.Zero, a1 = a0, b0 = a0, b1 = a0;
                for (; k + 2 <= m; k += 2)
                {
                    var l0 = new Vector<double>(l[k]);
                    var l1 = new Vector<double>(l[k + 1]);
                    a0 += l0 * own[2 * k];
                    a1 += l0 * own[2 * k + 1];
                    b0 += l1 * own[2 * k + 2];
                    b1 += l1 * own[2 * k + 3];
                }

                if (k < m)
                {
                    var l0 = new Vector<double>(l[k]);
                    a0 += l0 * own[2 * k];
                    a1 += l0 * own[2 * k + 1];
                }

                var one = new Vector<double>(1 / l[m]);
                y[2 * i] = (y[2 * i] - (a0 + b0)) * one;
                y[2 * i + 1] = (y[2 * i + 1] - (a1 + b1)) * one;
            }

            // Lᵀ x = y, by columns from the last
            for (int i = _n - 1; i >= 0; i--)
            {
                int fi = _first[i], m = i - fi;
                var l = new ReadOnlySpan<double>(_l, (int)_start[i], m + 1);
                var one = new Vector<double>(1 / l[m]);
                var (x0, x1) = (y[2 * i] * one, y[2 * i + 1] * one);
                (y[2 * i], y[2 * i + 1]) = (x0, x1);
                var own = new Span<Vector<double>>(y, 2 * fi, 2 * m);
                for (int k = 0; k < m; k++)
                {
                    var lk = new Vector<double>(l[k]);
                    own[2 * k] -= lk * x0;
                    own[2 * k + 1] -= lk * x1;
                }
            }

            for (int r = 0; r < count; r++)
            {
                var to = x[from + r];
                Array.Clear(to, 0, Math.Min(to.Length, _size));
                for (int i = 0; i < _n; i++) to[_order[i]] = lanes[2 * w * i + r];
            }
        }

        /// <summary>Reverse Cuthill–McKee: breadth first from a far node, each level by rising degree, reversed.</summary>
        private static int[] ReverseCuthillMcKee(List<int>[] adj)
        {
            int n = adj.Length;
            var result = new List<int>(n);
            var seen = new bool[n];
            var level = new int[n];
            while (result.Count < n)
            {
                // a pseudo-peripheral start in this component: from its lowest-degree node, twice to the farthest node
                int s = -1;
                for (int v = 0; v < n; v++)
                    if (!seen[v] && (s < 0 || adj[v].Count < adj[s].Count)) s = v;
                for (int pass = 0; pass < 2; pass++) s = Farthest(adj, s, seen, level);

                int begin = result.Count;
                result.Add(s);
                seen[s] = true;
                for (int h = begin; h < result.Count; h++)
                {
                    var next = new List<int>();
                    foreach (int u in adj[result[h]])
                        if (!seen[u])
                        {
                            seen[u] = true;
                            next.Add(u);
                        }

                    next.Sort((p, q) => adj[p].Count.CompareTo(adj[q].Count));
                    result.AddRange(next);
                }
            }

            result.Reverse();
            return result.ToArray();
        }

        /// <summary>The node breadth first search from <paramref name="s"/> reaches last (among those not yet ordered), lowest degree first.</summary>
        private static int Farthest(List<int>[] adj, int s, bool[] taken, int[] level)
        {
            var queue = new Queue<int>();
            var mark = new Dictionary<int, int> { [s] = 0 };
            queue.Enqueue(s);
            int far = s;
            while (queue.Count > 0)
            {
                int v = queue.Dequeue();
                int lv = mark[v];
                if (lv > mark[far] || (lv == mark[far] && adj[v].Count < adj[far].Count)) far = v;
                foreach (int u in adj[v])
                    if (!taken[u] && !mark.ContainsKey(u))
                    {
                        mark[u] = lv + 1;
                        queue.Enqueue(u);
                    }
            }

            return far;
        }
    }
}
