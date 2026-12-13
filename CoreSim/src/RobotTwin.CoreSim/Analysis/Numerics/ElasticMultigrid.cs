using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Numerics
{
    /// <summary>
    /// [cok-izgara] A multigrid preconditioner for elasticity's large systems (smoothed aggregation, Vaněk, Mandel and Brezina
    /// 1996). The nodes are gathered into small groups by how strongly the stiffness ties them; each group moves as a rigid
    /// body on the next, coarser level (its three shifts and three turns, smoothed by the stiffness), and so on down to a system
    /// small enough to factor. One pass down and up the levels takes out the error that bends the whole part, which a
    /// node-by-node preconditioner (block Jacobi) needs thousands of iterations for: the thinner the walls and the finer the
    /// mesh, the more. Symmetric and the same every time, so it serves conjugate gradients as it is.
    /// </summary>
    public sealed class ElasticMultigrid
    {
        private const int Modes = 6;

        /// <summary>The unknowns the last level is factored at.</summary>
        private const int Coarsest = 1200;

        /// <summary>Two nodes are tied when their block is this share of their own blocks' mean (of its size).</summary>
        private const double Tied = 0.02;

        private sealed class Level
        {
            public SparseMatrix A = null!;
            public double[] Inverse = null!;   // each node's diagonal block's inverse (0 at a held unknown)
            public double Highest;             // the largest eigenvalue of D⁻¹·A
            public int Block;

            // the prolongation, by fine node: its groups and a Block × 6 block for each
            public int[][] Groups = Array.Empty<int[]>();
            public double[][] Weights = Array.Empty<double[]>();
            public int Coarse;                 // groups
            public int[][] Members = Array.Empty<int[]>();   // each group's fine nodes (those whose prolongation reaches it)
            public int[][] Places = Array.Empty<int[]>();    // and the group's place in each one's list

            public double[] X = null!, B = null!, R = null!, D = null!, T = null!;
        }

        private readonly List<Level> _levels = new List<Level>();
        private readonly SkylineCholesky _last;

        private ElasticMultigrid(List<Level> levels, SkylineCholesky last)
        {
            _levels = levels;
            _last = last;
        }

        public int Levels => _levels.Count;

        /// <summary>The levels' nonzeros together over the finest one's.</summary>
        public double Complexity => _levels.Sum(l => (double)l.A.NonZeros) / _levels[0].A.NonZeros;

        /// <summary>Builds the levels for a stiffness with 3 unknowns a node at <paramref name="nodes"/>; null when it cannot (the caller keeps its own preconditioner).</summary>
        public static ElasticMultigrid? TryBuild(SparseMatrix a, IReadOnlyList<Vec3> nodes, bool[]? fixedDof, CancellationToken cancel = default)
        {
            if (a.BlockSize != 3 || nodes.Count * 3 != a.Size) return null;
            var centre = Vec3.Zero;
            foreach (var p in nodes) centre += p / nodes.Count;
            double size = 0;
            foreach (var p in nodes) size = Math.Max(size, (p - centre).Length);
            if (!(size > 0)) return null;
            // the rigid motions: what bends nothing, the error no smoother sees
            var modes = new double[a.Size * Modes];
            for (int n = 0; n < nodes.Count; n++)
            {
                var r = (nodes[n] - centre) / size;
                void Put(int i, params double[] row)
                {
                    if (fixedDof != null && fixedDof[3 * n + i]) return;
                    for (int m = 0; m < Modes; m++) modes[(3 * n + i) * Modes + m] = row[m];
                }

                Put(0, 1, 0, 0, 0, r.Z, -r.Y);
                Put(1, 0, 1, 0, -r.Z, 0, r.X);
                Put(2, 0, 0, 1, r.Y, -r.X, 0);
            }

            var levels = new List<Level>();
            var held = fixedDof;
            while (true)
            {
                cancel.ThrowIfCancellationRequested();
                var l = new Level { A = a, Block = a.BlockSize, Inverse = ConjugateGradient.BlockInverse(a, held) };
                l.X = new double[a.Size];
                l.B = new double[a.Size];
                l.R = new double[a.Size];
                l.D = new double[a.Size];
                l.T = new double[a.Size];
                levels.Add(l);
                if (a.Size <= Coarsest || levels.Count > 12)
                {
                    var last = SkylineCholesky.TryFactor(a, held, cancel);
                    return last == null ? null : new ElasticMultigrid(levels, last);
                }

                l.Highest = Highest(l);
                if (!(l.Highest > 0)) return null;
                var group = Gather(a, out int groups);
                if (groups * Modes > 0.7 * a.Size)
                {
                    // the groups do not make it much smaller: factored as it is when that is cheap
                    var last = SkylineCholesky.TryFactor(a, held, cancel);
                    return last == null ? null : new ElasticMultigrid(levels, last);
                }

                (a, modes, held) = Coarser(l, group, groups, modes, held, cancel);
            }
        }

        /// <summary>The largest eigenvalue of D⁻¹·A, a little over (power iteration from a fixed start).</summary>
        private static double Highest(Level l)
        {
            int n = l.A.Size;
            var v = new double[n];
            uint seed = 12345;
            for (int i = 0; i < n; i++)
            {
                seed = seed * 1664525 + 1013904223;
                v[i] = seed / (double)uint.MaxValue - 0.5;
            }

            ConjugateGradient.ApplyBlock(l.Inverse, l.Block, (double[])v.Clone(), v);
            double top = 0;
            for (int it = 0; it < 15; it++)
            {
                double norm = Math.Sqrt(v.Sum(x => x * x));
                if (!(norm > 0)) return 0;
                for (int i = 0; i < n; i++) v[i] /= norm;
                l.A.Multiply(v, l.T);
                ConjugateGradient.ApplyBlock(l.Inverse, l.Block, l.T, v);
                top = Math.Sqrt(v.Sum(x => x * x));
            }

            return 1.1 * top;
        }

        /// <summary>Each node's group: a node with its tied neighbours where none of them is in one yet, the rest joining the one they are tied to most.</summary>
        private static int[] Gather(SparseMatrix a, out int groups)
        {
            int bs = a.BlockSize, n = a.Size / bs;
            double Size(int node, int k)
            {
                double s = 0;
                for (int i = 0; i < bs; i++)
                {
                    int at = a.RowStart[node * bs + i] + k * bs;
                    for (int j = 0; j < bs; j++) s += a.Values[at + j] * a.Values[at + j];
                }

                return Math.Sqrt(s);
            }

            int Neighbours(int node) => (a.RowStart[node * bs + 1] - a.RowStart[node * bs]) / bs;
            int Neighbour(int node, int k) => a.Columns[a.RowStart[node * bs] + k * bs] / bs;
            var own = new double[n];
            for (int i = 0; i < n; i++)
                for (int k = 0; k < Neighbours(i); k++)
                    if (Neighbour(i, k) == i) own[i] = Size(i, k);
            var tied = new List<(int Node, double Size)>[n];
            Parallel.For(0, n, i =>
            {
                var list = new List<(int, double)>();
                for (int k = 0; k < Neighbours(i); k++)
                {
                    int j = Neighbour(i, k);
                    if (j == i) continue;
                    double s = Size(i, k) / Math.Sqrt(Math.Max(1e-300, own[i] * own[j]));
                    if (s > Tied) list.Add((j, s));
                }

                tied[i] = list;
            });
            var group = new int[n];
            for (int i = 0; i < n; i++) group[i] = -1;
            groups = 0;
            for (int i = 0; i < n; i++)
            {
                if (group[i] >= 0 || tied[i].Count == 0 || tied[i].Any(t => group[t.Node] >= 0)) continue;
                foreach (var (j, _) in tied[i]) group[j] = groups;
                group[i] = groups++;
            }

            var first = (int[])group.Clone();
            for (int i = 0; i < n; i++)
            {
                if (group[i] >= 0) continue;
                double best = 0;
                foreach (var (j, s) in tied[i])
                    if (first[j] >= 0 && s > best)
                    {
                        best = s;
                        group[i] = first[j];
                    }
            }

            for (int i = 0; i < n; i++)
            {
                if (group[i] >= 0) continue;
                foreach (var (j, _) in tied[i])
                    if (group[j] < 0) group[j] = groups;
                group[i] = groups++;
            }

            return group;
        }

        /// <summary>The next level: the groups' rigid motions smoothed once by the stiffness, and the stiffness between them.</summary>
        private static (SparseMatrix A, double[] Modes, bool[]? Held) Coarser(Level l, int[] group, int groups, double[] modes, bool[]? held, CancellationToken cancel)
        {
            var a = l.A;
            int bs = l.Block, n = a.Size / bs, bm = bs * Modes;
            var members = new List<int>[groups];
            for (int g = 0; g < groups; g++) members[g] = new List<int>();
            for (int i = 0; i < n; i++) members[group[i]].Add(i);
            // each group's motions made orthonormal (Gram–Schmidt, twice): those columns are its prolongation, the rest the coarse level's motions
            var q = new double[a.Size * Modes];
            var coarseModes = new double[groups * Modes * Modes];
            var dead = new bool[groups * Modes];
            Parallel.For(0, groups, g =>
            {
                var rows = members[g].SelectMany(i => Enumerable.Range(i * bs, bs)).ToArray();
                for (int c = 0; c < Modes; c++)
                {
                    var v = rows.Select(r => modes[r * Modes + c]).ToArray();
                    double before = Math.Sqrt(v.Sum(x => x * x));
                    for (int pass = 0; pass < 2; pass++)
                        for (int p = 0; p < c; p++)
                        {
                            double dot = 0;
                            for (int k = 0; k < rows.Length; k++) dot += q[rows[k] * Modes + p] * v[k];
                            for (int k = 0; k < rows.Length; k++) v[k] -= dot * q[rows[k] * Modes + p];
                            coarseModes[(g * Modes + p) * Modes + c] += dot;
                        }

                    double norm = Math.Sqrt(v.Sum(x => x * x));
                    if (!(norm > 1e-6 * before) || !(norm > 1e-12))
                    {
                        dead[g * Modes + c] = true;   // a motion the group's nodes cannot tell from the others (two nodes on a line)
                        continue;
                    }

                    coarseModes[(g * Modes + c) * Modes + c] = norm;
                    for (int k = 0; k < rows.Length; k++) q[rows[k] * Modes + c] = v[k] / norm;
                }
            });
            cancel.ThrowIfCancellationRequested();

            // P = (1 − ω·D⁻¹·A)·Q, ω = 4/(3·λ)
            double omega = 4 / (3 * l.Highest);
            l.Coarse = groups;
            l.Groups = new int[n][];
            l.Weights = new double[n][];
            Parallel.For(0, n, i =>
            {
                var at = new SortedDictionary<int, double[]>();
                int from = a.RowStart[i * bs], count = (a.RowStart[i * bs + 1] - from) / bs;
                for (int k = 0; k < count; k++)
                {
                    int j = a.Columns[from + k * bs] / bs;
                    if (!at.TryGetValue(group[j], out var sum)) at[group[j]] = sum = new double[bm];
                    for (int r = 0; r < bs; r++)
                    {
                        int row = a.RowStart[i * bs + r] + k * bs;
                        for (int c = 0; c < bs; c++)
                        {
                            double v = a.Values[row + c];
                            for (int m = 0; m < Modes; m++) sum[r * Modes + m] += v * q[(j * bs + c) * Modes + m];
                        }
                    }
                }

                l.Groups[i] = at.Keys.ToArray();
                l.Weights[i] = new double[at.Count * bm];
                int t = 0;
                foreach (var kv in at)
                {
                    for (int r = 0; r < bs; r++)
                    for (int m = 0; m < Modes; m++)
                    {
                        double s = 0;
                        for (int c = 0; c < bs; c++) s += l.Inverse[(i * bs + r) * bs + c] * kv.Value[c * Modes + m];
                        bool still = held != null && held[i * bs + r];
                        l.Weights[i][t * bm + r * Modes + m] = still ? 0 : (kv.Key == group[i] ? q[(i * bs + r) * Modes + m] : 0) - omega * s;
                    }

                    t++;
                }
            });
            cancel.ThrowIfCancellationRequested();
            var reach = new List<(int Node, int Place)>[groups];
            for (int g = 0; g < groups; g++) reach[g] = new List<(int, int)>();
            for (int i = 0; i < n; i++)
                for (int t = 0; t < l.Groups[i].Length; t++) reach[l.Groups[i][t]].Add((i, t));
            l.Members = reach.Select(r => r.Select(x => x.Node).ToArray()).ToArray();
            l.Places = reach.Select(r => r.Select(x => x.Place).ToArray()).ToArray();

            // A·P by fine node, then Pᵀ·(A·P) by group
            var apGroups = new int[n][];
            var ap = new double[n][];
            Parallel.For(0, n, i =>
            {
                var at = new SortedDictionary<int, double[]>();
                int from = a.RowStart[i * bs], count = (a.RowStart[i * bs + 1] - from) / bs;
                for (int k = 0; k < count; k++)
                {
                    int j = a.Columns[from + k * bs] / bs;
                    var w = l.Weights[j];
                    for (int t = 0; t < l.Groups[j].Length; t++)
                    {
                        if (!at.TryGetValue(l.Groups[j][t], out var sum)) at[l.Groups[j][t]] = sum = new double[bm];
                        for (int r = 0; r < bs; r++)
                        {
                            int row = a.RowStart[i * bs + r] + k * bs;
                            for (int c = 0; c < bs; c++)
                            {
                                double v = a.Values[row + c];
                                int o = t * bm + c * Modes;
                                for (int m = 0; m < Modes; m++) sum[r * Modes + m] += v * w[o + m];
                            }
                        }
                    }
                }

                apGroups[i] = at.Keys.ToArray();
                ap[i] = at.Values.SelectMany(x => x).ToArray();
            });
            cancel.ThrowIfCancellationRequested();
            var rowsOf = new (int[] Columns, double[] Blocks)[groups];
            Parallel.For(0, groups, g =>
            {
                var at = new SortedDictionary<int, double[]>();
                for (int s = 0; s < l.Members[g].Length; s++)
                {
                    int i = l.Members[g][s], place = l.Places[g][s] * bm;
                    var w = l.Weights[i];
                    for (int t = 0; t < apGroups[i].Length; t++)
                    {
                        if (!at.TryGetValue(apGroups[i][t], out var sum)) at[apGroups[i][t]] = sum = new double[Modes * Modes];
                        for (int r = 0; r < bs; r++)
                        for (int m = 0; m < Modes; m++)
                        {
                            double v = w[place + r * Modes + m];
                            if (v == 0) continue;
                            int o = t * bm + r * Modes;
                            for (int c = 0; c < Modes; c++) sum[m * Modes + c] += v * ap[i][o + c];
                        }
                    }
                }

                rowsOf[g] = (at.Keys.ToArray(), at.Values.SelectMany(x => x).ToArray());
            });

            var rowStart = new int[groups * Modes + 1];
            int total = 0;
            for (int g = 0; g < groups; g++)
                for (int m = 0; m < Modes; m++)
                {
                    rowStart[g * Modes + m] = total;
                    total += rowsOf[g].Columns.Length * Modes;
                }

            rowStart[groups * Modes] = total;
            var coarse = SparseMatrix.Blocks(groups * Modes, rowStart, new int[total], Modes);
            Parallel.For(0, groups, g =>
            {
                var (cols, blocks) = rowsOf[g];
                for (int m = 0; m < Modes; m++)
                {
                    int at = rowStart[g * Modes + m];
                    for (int t = 0; t < cols.Length; t++)
                    for (int c = 0; c < Modes; c++, at++)
                    {
                        coarse.Columns[at] = cols[t] * Modes + c;
                        coarse.Values[at] = blocks[t * Modes * Modes + m * Modes + c];
                    }
                }
            });
            return (coarse, coarseModes, dead.Any(d => d) ? dead : null);
        }

        /// <summary>One pass down the levels and up again: z ≈ A⁻¹·r.</summary>
        public void Apply(double[] r, double[] z)
        {
            Array.Copy(r, _levels[0].B, r.Length);
            Down(0);
            Array.Copy(_levels[0].X, z, z.Length);
        }

        private void Down(int at)
        {
            var l = _levels[at];
            if (at == _levels.Count - 1)
            {
                _last.Solve(l.B, l.X);
                return;
            }

            var next = _levels[at + 1];
            int bs = l.Block, bm = bs * Modes;
            Array.Clear(l.X, 0, l.X.Length);
            Smooth(l, true);
            Residual(l);
            Parallel.For(0, l.Coarse, g =>
            {
                for (int m = 0; m < Modes; m++)
                {
                    double s = 0;
                    for (int k = 0; k < l.Members[g].Length; k++)
                    {
                        int i = l.Members[g][k], o = l.Places[g][k] * bm + m;
                        var w = l.Weights[i];
                        for (int c = 0; c < bs; c++) s += w[o + c * Modes] * l.R[i * bs + c];
                    }

                    next.B[g * Modes + m] = s;
                }
            });
            Down(at + 1);
            Parallel.For(0, l.Groups.Length, i =>
            {
                var w = l.Weights[i];
                for (int t = 0; t < l.Groups[i].Length; t++)
                {
                    int g = l.Groups[i][t] * Modes;
                    for (int c = 0; c < bs; c++)
                    {
                        double s = 0;
                        for (int m = 0; m < Modes; m++) s += w[t * bm + c * Modes + m] * next.X[g + m];
                        l.X[i * bs + c] += s;
                    }
                }
            });
            Smooth(l, false);
        }

        private static void Residual(Level l)
        {
            l.A.Multiply(l.X, l.T);
            for (int i = 0; i < l.R.Length; i++) l.R[i] = l.B[i] - l.T[i];
        }

        /// <summary>Three steps of a Chebyshev polynomial in D⁻¹·A over the upper part of its spectrum: the jagged error.</summary>
        private static void Smooth(Level l, bool fromZero)
        {
            double hi = l.Highest, lo = hi / 12, mid = (hi + lo) / 2, half = (hi - lo) / 2, sigma = mid / half, rho = 1 / sigma;
            if (fromZero) Array.Copy(l.B, l.R, l.B.Length);
            else Residual(l);
            ConjugateGradient.ApplyBlock(l.Inverse, l.Block, l.R, l.T);
            for (int i = 0; i < l.D.Length; i++) l.D[i] = l.T[i] / mid;
            for (int step = 0; ; step++)
            {
                for (int i = 0; i < l.X.Length; i++) l.X[i] += l.D[i];
                if (step == 2) return;
                Residual(l);
                ConjugateGradient.ApplyBlock(l.Inverse, l.Block, l.R, l.T);
                double next = 1 / (2 * sigma - rho), keep = next * rho, add = 2 * next / half;
                for (int i = 0; i < l.D.Length; i++) l.D[i] = keep * l.D[i] + add * l.T[i];
                rho = next;
            }
        }
    }
}
