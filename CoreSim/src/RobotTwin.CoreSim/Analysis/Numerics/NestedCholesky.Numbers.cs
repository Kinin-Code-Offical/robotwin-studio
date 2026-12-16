using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

namespace RobotTwin.CoreSim.Analysis.Numerics
{
    public sealed partial class NestedCholesky
    {
        /// <summary>The factor's numbers: each piece's dense matrix put together from the stiffness and what its halves left, and its own unknowns taken out.</summary>
        private sealed class Numeric
        {
            /// <summary>The columns the dense work goes by, and the tiles it is shared in.</summary>
            private const int Block = 64, Tile = 48;

            /// <summary>The multiply–adds from which two halves go side by side, and from which a dense step is shared.</summary>
            private const double Apart = 2e6, Shared = 4e5;

            private readonly SparseMatrix _a;
            private readonly Front[] _fronts;
            private readonly int[] _order, _position;
            private readonly CancellationToken _cancel;
            private readonly ParallelOptions _on;
            private readonly bool _alone;
            private readonly ConcurrentBag<int[]> _maps = new ConcurrentBag<int[]>();
            private volatile bool _failed;

            public Numeric(SparseMatrix a, Front[] fronts, int[] order, int[] position, CancellationToken cancel, int cores)
            {
                (_a, _fronts, _order, _position, _cancel) = (a, fronts, order, position, cancel);
                _on = new ParallelOptions { MaxDegreeOfParallelism = cores > 0 ? cores : Environment.ProcessorCount };
                _alone = cores == 1;
            }

            /// <summary>False when the matrix is not positive definite.</summary>
            public bool Run()
            {
                Take(_fronts.Length - 1);
                return !_failed;
            }

            private readonly List<double[]> _rooms = new List<double[]>();

            /// <summary>An array of that many zeros at least: the nearest in size of those given back, made anew where none is near.</summary>
            private double[] Room(int size)
            {
                if (size == 0) return Array.Empty<double>();
                double[]? best = null;
                lock (_rooms)
                {
                    foreach (var a in _rooms)
                        if (a.Length >= size && a.Length / 2 <= size && (best == null || a.Length < best.Length)) best = a;
                    if (best != null) _rooms.Remove(best);
                }

                if (best == null) return new double[size];
                Array.Clear(best, 0, size);
                return best;
            }

            private void Back(double[] room)
            {
                lock (_rooms) _rooms.Add(room);
            }

            /// <summary>Takes a front's own unknowns out, its halves' first; what that leaves on those beyond it (the lower triangle, square).</summary>
            private double[] Take(int at)
            {
                _cancel.ThrowIfCancellationRequested();
                var f = _fronts[at];
                var rests = new double[f.Halves.Length][];
                if (f.Halves.Length == 2 && !_alone && Math.Min(_fronts[f.Halves[0]].Work, _fronts[f.Halves[1]].Work) > Apart)
                    Parallel.Invoke(_on, () => rests[0] = Take(f.Halves[0]), () => rests[1] = Take(f.Halves[1]));
                else
                    for (int h = 0; h < rests.Length; h++) rests[h] = Take(f.Halves[h]);
                if (_failed) return Array.Empty<double>();

                int own = f.Own, rest = f.Beyond.Length, all = own + rest;
                var l = f.L = new double[all * own];
                var s = Room(rest * rest);
                if (!_maps.TryTake(out var map)) map = new int[_order.Length];
                for (int i = 0; i < own; i++) map[f.From + i] = i;
                for (int i = 0; i < rest; i++) map[f.Beyond[i]] = own + i;

                // the matrix's own entries, a row's where it is taken out
                for (int j = 0; j < own; j++)
                {
                    int row = _order[f.From + j];
                    for (int k = _a.RowStart[row]; k < _a.RowStart[row + 1]; k++)
                    {
                        int p = _position[_a.Columns[k]];
                        if (p >= f.From + j) l[map[p] * own + j] += _a.Values[k];
                    }
                }

                // and what its halves left, one after the other
                for (int h = 0; h < rests.Length; h++)
                {
                    var left = rests[h];
                    var to = Array.ConvertAll(_fronts[f.Halves[h]].Beyond, p => map[p]);
                    int wide = to.Length;
                    Rows(wide * (double)wide, 0, wide, i =>
                    {
                        int row = to[i], from = i * wide, j = 0;
                        for (; j <= i && to[j] < own; j++) l[row * own + to[j]] += left[from + j];
                        for (; j <= i; j++) s[(row - own) * rest + (to[j] - own)] += left[from + j];
                    });
                    Back(left);
                    rests[h] = Array.Empty<double>();
                }

                _maps.Add(map);
                if (Dense(l, own, all, s, rest)) return s;
                _failed = true;
                return Array.Empty<double>();
            }

            /// <summary>The first <paramref name="own"/> unknowns of a dense matrix taken out of it, in blocks: their columns become the factor's, the rest loses their share.</summary>
            private bool Dense(double[] l, int own, int all, double[] s, int rest)
            {
                for (int k = 0; k < own; k += Block)
                {
                    _cancel.ThrowIfCancellationRequested();
                    int from = k, end = Math.Min(own, k + Block), wide = end - from;
                    for (int i = from; i < end; i++)
                        for (int j = from; j <= i; j++)
                        {
                            double v = l[i * own + j] - Product(l, i * own + from, l, j * own + from, j - from);
                            if (j < i) l[i * own + j] = v / l[j * own + j];
                            else if (v > 0 && !double.IsInfinity(v)) l[i * own + j] = Math.Sqrt(v);
                            else return false;
                        }

                    Rows((all - end) * (double)wide * wide / 2, end, all, i =>
                    {
                        for (int j = from; j < end; j++) l[i * own + j] = (l[i * own + j] - Product(l, i * own + from, l, j * own + from, j - from)) / l[j * own + j];
                    });
                    Tiles(end, all, own, wide, (r, rows, c, columns) => TakeTile(l, r * own + c, own, l, r * own + from, c * own + from, own, rows, columns, wide));
                }

                for (int k = 0; k < own; k += 4 * Block)
                {
                    _cancel.ThrowIfCancellationRequested();
                    int from = k, wide = Math.Min(own - k, 4 * Block);
                    Tiles(0, rest, rest, wide, (r, rows, c, columns) => TakeTile(s, r * rest + c, rest, l, (own + r) * own + from, (own + c) * own + from, own, rows, columns, wide));
                }

                return true;
            }

            private void Rows(double work, int from, int to, Action<int> body)
            {
                if (work > Shared && !_alone) Parallel.For(from, to, _on, body);
                else
                    for (int i = from; i < to; i++) body(i);
            }

            /// <summary>The tiles of the lower triangle over rows <paramref name="from"/> to <paramref name="to"/> and the columns from there up to <paramref name="columns"/>, on the cores.</summary>
            private void Tiles(int from, int to, int columns, int wide, Action<int, int, int, int> body)
            {
                if (to <= from || columns <= from) return;
                int count = (to - from + Tile - 1) / Tile;
                Rows((to - from) * (double)(columns - from) * wide, 0, count, t =>
                {
                    int r = from + (count - 1 - t) * Tile, rows = Math.Min(Tile, to - r);   // (the longest first)
                    for (int c = from; c < columns && c < r + rows; c += Tile) body(r, rows, c, Math.Min(Tile, columns - c));
                });
            }

            /// <summary>c −= a·bᵀ for a tile, a's and b's rows both in <paramref name="l"/>: four rows by three at a time; each entry is the same sum whichever way it is reached.</summary>
            private static void TakeTile(double[] c, int c0, int wideC, double[] l, int a0, int b0, int wide, int rows, int columns, int length)
            {
                int w = Vector<double>.Count, end = length - length % w, i = 0;
                for (; i + 4 <= rows; i += 4)
                {
                    int p0 = a0 + i * wide, p1 = p0 + wide, p2 = p1 + wide, p3 = p2 + wide, j = 0;
                    for (; j + 3 <= columns; j += 3)
                    {
                        int q0 = b0 + j * wide, q1 = q0 + wide, q2 = q1 + wide;
                        Vector<double> s00 = Vector<double>.Zero, s01 = s00, s02 = s00, s10 = s00, s11 = s00, s12 = s00, s20 = s00, s21 = s00, s22 = s00, s30 = s00, s31 = s00, s32 = s00;
                        for (int k = 0; k < end; k += w)
                        {
                            Vector<double> x0 = new Vector<double>(l, q0 + k), x1 = new Vector<double>(l, q1 + k), x2 = new Vector<double>(l, q2 + k), y = new Vector<double>(l, p0 + k);
                            s00 += y * x0;
                            s01 += y * x1;
                            s02 += y * x2;
                            y = new Vector<double>(l, p1 + k);
                            s10 += y * x0;
                            s11 += y * x1;
                            s12 += y * x2;
                            y = new Vector<double>(l, p2 + k);
                            s20 += y * x0;
                            s21 += y * x1;
                            s22 += y * x2;
                            y = new Vector<double>(l, p3 + k);
                            s30 += y * x0;
                            s31 += y * x1;
                            s32 += y * x2;
                        }

                        int to = c0 + i * wideC + j;
                        c[to] -= Whole(s00, l, p0, q0, end, length);
                        c[to + 1] -= Whole(s01, l, p0, q1, end, length);
                        c[to + 2] -= Whole(s02, l, p0, q2, end, length);
                        to += wideC;
                        c[to] -= Whole(s10, l, p1, q0, end, length);
                        c[to + 1] -= Whole(s11, l, p1, q1, end, length);
                        c[to + 2] -= Whole(s12, l, p1, q2, end, length);
                        to += wideC;
                        c[to] -= Whole(s20, l, p2, q0, end, length);
                        c[to + 1] -= Whole(s21, l, p2, q1, end, length);
                        c[to + 2] -= Whole(s22, l, p2, q2, end, length);
                        to += wideC;
                        c[to] -= Whole(s30, l, p3, q0, end, length);
                        c[to + 1] -= Whole(s31, l, p3, q1, end, length);
                        c[to + 2] -= Whole(s32, l, p3, q2, end, length);
                    }

                    for (; j < columns; j++)
                        for (int r = i; r < i + 4; r++) c[c0 + r * wideC + j] -= Product(l, a0 + r * wide, l, b0 + j * wide, length);
                }

                for (; i < rows; i++)
                    for (int j = 0; j < columns; j++) c[c0 + i * wideC + j] -= Product(l, a0 + i * wide, l, b0 + j * wide, length);
            }

            private static double Whole(Vector<double> lanes, double[] l, int p, int q, int from, int to)
            {
                double sum = Vector.Dot(lanes, Vector<double>.One);
                for (int k = from; k < to; k++) sum += l[p + k] * l[q + k];
                return sum;
            }
        }
    }
}
