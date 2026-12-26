using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Numerics
{
    /// <summary>
    /// [genis-carpan] A Cholesky factor for a part as wide as it is long (a block, a ball, a cone), by nested dissection (George 1973): the part is cut
    /// across its middle by a layer of nodes, each half again, and so on; the halves know nothing of one another once their layer is left for last. What
    /// fills in is then the layers alone, where a band as wide as the part fills in whole. Each piece with the layers round it is a dense matrix of its own
    /// (the multifrontal method, Duff and Reid 1983): its own unknowns are taken out, and what that leaves on the layers goes to the piece it is a half of
    /// (NestedCholesky.Numbers.cs). The small ones go side by side on the cores, the last large ones each on all of them; every sum is made in the same
    /// order whatever the cores.
    /// </summary>
    public sealed partial class NestedCholesky : DirectFactor
    {
        /// <summary>
        /// The factor's most entries: 150 million doubles (1.2 GB), and up to 400 million where they are an eighth of the computer's memory or less.
        /// [carpan-siniri] A car's shell panels, 50 000 to 90 000 elements each, take 170 to 380 million: one is factored in 4 s and solved in half a
        /// second, and past the limit its 12 instants had taken the conjugate gradients one to two minutes.
        /// </summary>
        public static readonly long MaxEntries = Math.Max(150_000_000, Math.Min(400_000_000, Memory() / 8 / sizeof(double)));

        private static long Memory()
        {
#if NET5_0_OR_GREATER
            return GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
#else
            return 0;
#endif
        }

        /// <summary>
        /// [carpan-bellek] What the pieces leave one another while it is made may take a sixteenth of the memory besides (600 MB at least); and the
        /// multiply–adds from which a piece's halves go one after the other where it would take more.
        /// </summary>
        private static readonly long MostLeft = Math.Max(75_000_000, Memory() / 16 / sizeof(double));

        private const double InTurn = 4e10;

        /// <summary>The widest dense matrix.</summary>
        private const int MostWide = 12_000;

        /// <summary>
        /// The nodes a piece is no longer cut under (at 90 its dense matrix held a third more, at 8 hardly less than at 25), and how uneven its halves
        /// may be (0.4: three tenths to seven).
        /// </summary>
        private const int Leaf = 25;

        private const double MostUneven = 0.4;

        /// <summary>The nodes of a layer taken out together: a wide one goes in turns, so that less is kept over its diagonal.</summary>
        private const int TakenTogether = 120;

        /// <summary>A piece and the layers round it: its own unknowns stand together from <see cref="From"/> on, what it ties to comes after them all.</summary>
        internal sealed class Front
        {
            public int From, Own;
            public int[] Beyond = Array.Empty<int>();   // the unknowns of the layers round it, rising
            public int[] Halves = Array.Empty<int>();   // the fronts whose rest goes into it
            public double[] L = Array.Empty<double>();   // (Own + Beyond) rows of Own
            public double Work;                          // the multiply–adds of it and all under it
        }

        private readonly Front[] _fronts;   // each after its halves
        private readonly int[] _order;      // the new position's original unknown
        private readonly int _size;
        private double[]? _work;   // made by the first solve

        private NestedCholesky(Front[] fronts, int[] order, int size)
        {
            (_fronts, _order, _size) = (fronts, order, size);
        }

        public override int Count => _order.Length;
        public override long Entries => _fronts.Sum(f => f.L.LongLength);
        public override DirectFactor Beside() => new NestedCholesky(_fronts, _order, _size);

        private static long Stored(Front[] fronts) => fronts.Sum(f => (f.Own + (long)f.Beyond.Length) * f.Own);

        /// <summary>The entries and the multiply–adds it would take, by the cuts alone; null for a matrix it cannot cut up.</summary>
        public static (long Entries, double MultiplyAdds)? Cost(SparseMatrix a, IReadOnlyList<Vec3> places, bool[]? fixedDof = null) =>
            Layout.Of(a, places, fixedDof) is { } plan ? (plan.Entries, plan.MultiplyAdds) : null;

        /// <summary>[carpan-secimi] The cuts and the order the unknowns are taken out in: the matrix's pattern and its nodes' places alone, whatever its numbers.</summary>
        internal sealed class Layout
        {
            private readonly Front[] _fronts;
            public readonly int[] Order, Position;

            private Layout(Front[] fronts, int[] order, int[] position) => (_fronts, Order, Position) = (fronts, order, position);

            public static Layout? Of(SparseMatrix a, IReadOnlyList<Vec3> places, bool[]? fixedDof) =>
                Plan(a, places, fixedDof) is { } p ? new Layout(p.Fronts, p.Order, p.Position) : null;

            public long Entries => Stored(_fronts);

            public double MultiplyAdds => _fronts[_fronts.Length - 1].Work;

            /// <summary>[carpan-bellek] The entries its pieces leave one another at once, all halves side by side or the large ones' in turn.</summary>
            public (long Beside, long InTurn) Left => (Numeric.Left(_fronts, double.PositiveInfinity), Numeric.Left(_fronts, NestedCholesky.InTurn));

            public bool Fits(long most) => Entries <= (most > 0 ? most : MaxEntries) && !_fronts.Any(f => f.Own + f.Beyond.Length > MostWide);

            /// <summary>The pieces for one matrix's numbers.</summary>
            public Front[] Fresh() => Array.ConvertAll(_fronts, f => new Front { From = f.From, Own = f.Own, Beyond = f.Beyond, Halves = f.Halves, Work = f.Work });
        }

        internal static NestedCholesky? Factor(SparseMatrix a, Layout plan, CancellationToken cancel = default, int cores = 0)
        {
            var fronts = plan.Fresh();
            return new Numeric(a, fronts, plan.Order, plan.Position, cancel, cores).Run() ? new NestedCholesky(fronts, plan.Order, a.Size) : null;
        }

        public static new NestedCholesky? TryFactor(SparseMatrix a, IReadOnlyList<Vec3> places, bool[]? fixedDof = null, CancellationToken cancel = default, int cores = 0, long most = 0)
        {
            var plan = Layout.Of(a, places, fixedDof);
            return plan == null || !plan.Fits(most) ? null : Factor(a, plan, cancel, cores);
        }

        // ================================================================ the cuts

        private static (Front[] Fronts, int[] Order, int[] Position)? Plan(SparseMatrix a, IReadOnlyList<Vec3> places, bool[]? fixedDof)
        {
            int size = a.Size, bs = Math.Max(1, a.BlockSize), nodes = size / bs;
            if (size == 0 || size % bs != 0 || places.Count != nodes) return null;
            var free = new int[nodes];
            for (int i = 0; i < size; i++)
                if (fixedDof == null || !fixedDof[i]) free[i / bs]++;

            // the node graph: a node's neighbours are its first unknown's columns, by block
            var begin = new int[nodes + 1];
            var next = new List<int>(a.Columns.Length / (bs * bs) + 1);
            for (int v = 0; v < nodes; v++)
            {
                int row = v * bs, last = -1;
                for (int k = a.RowStart[row]; k < a.RowStart[row + 1]; k++)
                {
                    int u = a.Columns[k] / bs;
                    if (u == last) continue;
                    last = u;
                    if (u != v && free[u] > 0) next.Add(u);
                }

                begin[v + 1] = next.Count;
            }

            var cutter = new Cutter(places, begin, next.ToArray());
            var all = Enumerable.Range(0, nodes).Where(v => free[v] > 0).ToArray();
            if (all.Length == 0) return null;
            cutter.Cut(all);
            var (order, cuts) = (cutter.Order, cutter.Cuts);

            // the unknowns where their nodes come, and what each front ties to: its own nodes' later neighbours and what its halves left
            var where = new int[nodes];
            for (int v = 0; v < nodes; v++) where[v] = -1;
            for (int i = 0; i < order.Count; i++) where[order[i]] = i;
            var starts = new int[order.Count + 1];
            for (int i = 0; i < order.Count; i++) starts[i + 1] = starts[i] + free[order[i]];
            var unknowns = new int[starts[order.Count]];
            var position = new int[size];
            for (int i = 0; i < size; i++) position[i] = -1;
            int put = 0;
            foreach (int node in order)
                for (int dof = node * bs; dof < (node + 1) * bs; dof++)
                {
                    if (fixedDof != null && fixedDof[dof]) continue;
                    position[dof] = put;
                    unknowns[put++] = dof;
                }

            var fronts = new Front[cuts.Count];
            var beyond = new int[cuts.Count][];   // by nodes' places
            var seen = new int[order.Count];
            for (int f = 0; f < cuts.Count; f++)
            {
                var (from, to, halves) = cuts[f];
                var later = new List<int>();
                void See(int at)
                {
                    if (at < to || seen[at] == f + 1) return;
                    seen[at] = f + 1;
                    later.Add(at);
                }

                for (int i = from; i < to; i++)
                    for (int k = begin[order[i]]; k < begin[order[i] + 1]; k++) See(where[cutter.Next[k]]);
                foreach (int h in halves)
                    foreach (int at in beyond[h]) See(at);
                later.Sort();
                beyond[f] = later.ToArray();
                var rest = new List<int>();
                foreach (int at in later)
                    for (int p = starts[at]; p < starts[at + 1]; p++) rest.Add(p);
                double own = starts[to] - starts[from];
                fronts[f] = new Front
                {
                    From = starts[from], Own = (int)own, Halves = halves, Beyond = rest.ToArray(),
                    Work = own * own * own / 6 + own * own * rest.Count / 2 + own * rest.Count * rest.Count / 2 + halves.Sum(h => fronts[h].Work)
                };
            }

            return (fronts, unknowns, position);
        }

        /// <summary>Cuts a graph whose nodes stand somewhere into halves and layers, over and over.</summary>
        private sealed class Cutter
        {
            public readonly List<int> Order = new List<int>();   // the nodes, as they are taken out
            public readonly List<(int From, int To, int[] Halves)> Cuts = new List<(int, int, int[])>();
            public readonly int[] Next;
            private readonly IReadOnlyList<Vec3> _places;
            private readonly int[] _begin, _in, _at;   // (the set a node was last in, and its place in the row)
            private int _stamp;

            public Cutter(IReadOnlyList<Vec3> places, int[] begin, int[] next)
            {
                (_places, _begin, Next) = (places, begin, next);
                _in = new int[places.Count];
                _at = new int[places.Count];
            }

            public int Cut(int[] set)
            {
                if (set.Length > Leaf && Halve(set) is { } parts)
                {
                    var halves = new List<int>();
                    foreach (var half in new[] { parts.Low, parts.High })
                        if (half.Length > 0) halves.Add(Cut(half));
                    return Take(parts.Layer, halves.ToArray());
                }

                return Take(set, Array.Empty<int>());
            }

            private int Take(int[] nodes, int[] halves)
            {
                int parts = Math.Max(1, (int)Math.Round(nodes.Length / (double)TakenTogether)), from = Order.Count;
                Order.AddRange(nodes);
                for (int p = 0; p < parts; p++)
                {
                    Cuts.Add((from + (int)((long)nodes.Length * p / parts), from + (int)((long)nodes.Length * (p + 1) / parts), halves));
                    halves = new[] { Cuts.Count - 1 };
                }

                return Cuts.Count - 1;
            }

            /// <summary>
            /// The thinnest layer near the middle that parts a set in two, of every cut across each axis. With the nodes in a row along it, a
            /// node is of the layer under a cut that runs between it and the furthest of its neighbours past it, and of the one over a cut that
            /// runs between it and the furthest before it: all the cuts' layers are counted in one go along the row. Between two layers of a
            /// mesh's elements the cut is a sheet of nodes, through the elements it is twice that.
            /// </summary>
            private (int[] Low, int[] High, int[] Layer)? Halve(int[] set)
            {
                int n = set.Length, bestAt = 0;
                double best = double.PositiveInfinity;
                bool ofLow = false;
                int[]? row = null;
                _stamp++;
                foreach (int v in set) _in[v] = _stamp;
                var under = new int[n + 1];
                var over = new int[n + 1];
                for (int axis = 0; axis < 3; axis++)
                {
                    var along = (int[])set.Clone();
                    var key = new double[n];
                    for (int i = 0; i < n; i++)
                    {
                        // (a hair of the other two: the nodes of one plane are parted along a line, not anyhow)
                        var p = _places[along[i]];
                        var (x, y, z) = axis == 0 ? (p.X, p.Y, p.Z) : axis == 1 ? (p.Y, p.Z, p.X) : (p.Z, p.X, p.Y);
                        key[i] = x + 1e-5 * y + 1e-7 * z;
                    }

                    Array.Sort(key, along);
                    for (int i = 0; i < n; i++) _at[along[i]] = i;
                    Array.Clear(under, 0, n + 1);
                    Array.Clear(over, 0, n + 1);
                    for (int i = 0; i < n; i++)
                    {
                        var (first, last) = Reach(along[i], i);
                        under[i + 1]++;
                        if (last < n) under[last + 1]--;
                        over[first + 1]++;
                        over[i + 1]--;
                    }

                    int low = 0, high = 0;
                    for (int at = 1; at < n; at++)
                    {
                        low += under[at];
                        high += over[at];
                        double uneven = Math.Abs(1 - 2.0 * at / n);
                        if (uneven > MostUneven) continue;
                        double cost = Math.Min(low, high) * (1 + uneven);
                        if (cost < best) (best, bestAt, ofLow, row) = (cost, at, low <= high, along);
                    }
                }

                if (row == null) return null;
                for (int i = 0; i < n; i++) _at[row[i]] = i;
                List<int> lows = new List<int>(), highs = new List<int>(), layer = new List<int>();
                for (int i = 0; i < n; i++)
                {
                    var (first, last) = Reach(row[i], i);
                    if (i < bestAt) (ofLow && last >= bestAt ? layer : lows).Add(row[i]);
                    else (!ofLow && first < bestAt ? layer : highs).Add(row[i]);
                }

                return layer.Count > 0.6 * n ? null : (lows.ToArray(), highs.ToArray(), layer.ToArray());
            }

            /// <summary>The first and the last of a node and its neighbours in the row.</summary>
            private (int First, int Last) Reach(int node, int at)
            {
                int first = at, last = at;
                for (int k = _begin[node]; k < _begin[node + 1]; k++)
                {
                    int u = Next[k];
                    if (_in[u] != _stamp) continue;
                    first = Math.Min(first, _at[u]);
                    last = Math.Max(last, _at[u]);
                }

                return (first, last);
            }
        }

        // ================================================================ the sweeps

        public override void Solve(double[] b, double[] x)
        {
            var y = _work ??= new double[_order.Length];
            for (int i = 0; i < y.Length; i++) y[i] = b[_order[i]];
            foreach (var f in _fronts)
            {
                var l = f.L;
                int own = f.Own, at = f.From;
                for (int i = 0; i < own; i++) y[at + i] = (y[at + i] - Product(l, i * own, y, at, i)) / l[i * own + i];
                for (int r = 0; r < f.Beyond.Length; r++) y[f.Beyond[r]] -= Product(l, (own + r) * own, y, at, own);
            }

            for (int k = _fronts.Length - 1; k >= 0; k--)
            {
                var f = _fronts[k];
                var l = f.L;
                int own = f.Own, at = f.From;
                for (int r = 0; r < f.Beyond.Length; r++) Less(y, at, l, (own + r) * own, own, y[f.Beyond[r]]);
                for (int i = own - 1; i >= 0; i--)
                {
                    double v = y[at + i] / l[i * own + i];
                    y[at + i] = v;
                    Less(y, at, l, i * own, i, v);
                }
            }

            Array.Clear(x, 0, Math.Min(x.Length, _size));
            for (int i = 0; i < y.Length; i++) x[_order[i]] = y[i];
        }

        /// <summary>Eight right sides (two vector widths) go through the factor together, as long as reading it takes the time one of them would; the cores share the groups.</summary>
        public override void Solve(double[][] b, double[][] x)
        {
            int group = 2 * Vector<double>.Count;
            Parallel.For(0, (b.Length + group - 1) / group, () => new Vector<double>[2 * _order.Length], (g, _, y) =>
            {
                Together(b, x, g * group, Math.Min(group, b.Length - g * group), y);
                return y;
            }, _ => { });
        }

        private void Together(double[][] b, double[][] x, int from, int count, Vector<double>[] y)
        {
            int group = 2 * Vector<double>.Count;
            var lanes = MemoryMarshal.Cast<Vector<double>, double>(y.AsSpan());
            for (int i = 0; i < _order.Length; i++)
                for (int r = 0; r < group; r++) lanes[group * i + r] = r < count ? b[from + r][_order[i]] : 0;

            // L y = b: each row less what the piece's own unknowns before it give
            foreach (var f in _fronts)
                for (int i = 0; i < f.Own + f.Beyond.Length; i++)
                {
                    int m = Math.Min(i, f.Own), to = 2 * (i < f.Own ? f.From + i : f.Beyond[i - f.Own]);
                    var l = new ReadOnlySpan<double>(f.L, i * f.Own, f.Own);
                    var done = new ReadOnlySpan<Vector<double>>(y, 2 * f.From, 2 * m);
                    Vector<double> s0 = Vector<double>.Zero, s1 = s0;
                    for (int k = 0; k < m; k++)
                    {
                        var v = new Vector<double>(l[k]);
                        s0 += v * done[2 * k];
                        s1 += v * done[2 * k + 1];
                    }

                    var one = new Vector<double>(i < f.Own ? 1 / l[i] : 1);
                    (y[to], y[to + 1]) = ((y[to] - s0) * one, (y[to + 1] - s1) * one);
                }

            // Lᵀ x = y: each, once known, taken from the piece's own before it
            for (int n = _fronts.Length - 1; n >= 0; n--)
            {
                var f = _fronts[n];
                for (int i = f.Own + f.Beyond.Length - 1; i >= 0; i--)
                {
                    int m = Math.Min(i, f.Own), of = 2 * (i < f.Own ? f.From + i : f.Beyond[i - f.Own]);
                    var l = new ReadOnlySpan<double>(f.L, i * f.Own, f.Own);
                    if (i < f.Own)
                    {
                        var one = new Vector<double>(1 / l[i]);
                        (y[of], y[of + 1]) = (y[of] * one, y[of + 1] * one);
                    }

                    var (v0, v1) = (y[of], y[of + 1]);
                    var left = new Span<Vector<double>>(y, 2 * f.From, 2 * m);
                    for (int k = 0; k < m; k++)
                    {
                        var v = new Vector<double>(l[k]);
                        left[2 * k] -= v * v0;
                        left[2 * k + 1] -= v * v1;
                    }
                }
            }

            for (int r = 0; r < count; r++)
            {
                var to = x[from + r];
                Array.Clear(to, 0, Math.Min(to.Length, _size));
                for (int i = 0; i < _order.Length; i++) to[_order[i]] = lanes[group * i + r];
            }
        }
    }
}
