using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using RobotTwin.CoreSim.Analysis.Numerics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    public sealed partial class ElasticModel
    {
        /// <summary>The fewest unknowns, for each vector looked for, from which the modes are looked for in everything solved so far.</summary>
        private const int KeptFrom = 12;

        /// <summary>
        /// [genis-carpan] The lowest modes of a factored part, out of all the vectors solved for so far (block Lanczos with the shift inverted, Grimes,
        /// Lewis and Simon 1994, every vector kept and straightened against every other): a round puts a few vectors through (K + αM)⁻¹·M and adds them,
        /// and the modes are the best of what they all span. Subspace iteration, which keeps only the last round's, solves for every one of them each
        /// round: forty modes took nine rounds of fifty-two solves, and take five of twenty-four here. False when the vectors run out: the caller goes on
        /// its own way.
        /// </summary>
        /// <param name="start">Vectors to start from, the nearest to the modes first.</param>
        /// <param name="off">How far each one's eigenvalue still went in the last round, of its size.</param>
        /// <param name="known">How many of them are modes found before: they stand as they are, and the search goes on beside them.</param>
        private bool ModesKept(DirectFactor factor, SparseMatrix k, SparseMatrix mass, double[][] start, int known, double[] lambda, int count, bool[] fixedDof,
            List<(double[] V, double[] Mv)> rigid, double settle, ModalResult result, CancellationToken cancel, Action<double>? progress, out double[][] modes, out double[] off)
        {
            modes = Array.Empty<double[]>();
            off = new double[count];
            int n = DofCount, wide = Math.Min(start.Length - known, Math.Max(8, Math.Min(24, (count + 15) / 16 * 8)));
            var s = new List<double[]>();
            var ms = new List<double[]>();
            var kr = new List<double[]>();   // column by column, down to the diagonal
            if (wide < 1) return false;
            if (known > 0 && !Add(start.Take(known).ToArray(), out _)) return false;
            if (!Add(Mixed(), out var last)) return false;

            var was = new double[count];
            for (int it = 1; it <= 40; it++)
            {
                cancel.ThrowIfCancellationRequested();
                var to = new double[last.Length][];
                for (int j = 0; j < to.Length; j++) to[j] = new double[n];
                factor.Solve(last, to);
                if (!Add(to, out last)) return false;
                result.Iterations = it;
                progress?.Invoke(Math.Min(1, it / 8.0));
                int m = s.Count;
                if (m < count + Math.Min(count, wide) || it < 3) continue;
                var (full, one) = (new double[m * m], new double[m * m]);
                for (int c = 0; c < m; c++)
                {
                    one[c * m + c] = 1;
                    for (int r = 0; r <= c; r++) full[r * m + c] = full[c * m + r] = kr[c][r];
                }

                var value = new double[m];
                var phi = new double[m, m];
                if (!GeneralisedEigen(full, one, m, value, phi)) return false;
                bool settled = true;
                for (int j = 0; j < count; j++)
                {
                    off[j] = Math.Abs(value[j] - was[j]) / Math.Max(1e-300, Math.Abs(value[j]));
                    if (!(off[j] <= settle)) settled = false;
                    was[j] = value[j];
                }

                if (!settled) continue;
                Array.Copy(value, lambda, count);
                modes = Columns.Combine(s.ToArray(), phi, count, 0);
                result.Converged = true;
                return true;
            }

            return false;

            // the first to go through: the smooth ones nearest the modes, and each with something of those there is no room for
            double[][] Mixed()
            {
                var mixed = new double[wide][];
                for (int j = 0; j < wide; j++) mixed[j] = (double[])start[known + j].Clone();
                for (int j = known + wide; j < start.Length; j++) Columns.Add(mixed[(j - known) % wide], 1, start[j]);
                return mixed;
            }

            // straightened against all there are and one another, twice, and their products with K worked out; M times each comes out, what the next round solves for
            bool Add(double[][] v, out double[][] mv)
            {
                var m = mv = new double[v.Length][];
                for (int j = 0; j < v.Length; j++) mass.Multiply(v[j], m[j] = new double[n]);
                for (int pass = 0; pass < 2; pass++)
                {
                    Columns.Without(v, m, s, ms);
                    if (!Columns.Orthonormal(v, m, rigid)) return false;
                }

                s.AddRange(v);
                ms.AddRange(m);
                var kv = new double[n];
                foreach (var one in v)
                {
                    k.Multiply(one, kv);
                    kr.Add(Columns.Dots(s, kv));
                }

                return true;
            }
        }
    }
}
