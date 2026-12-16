using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using RobotTwin.CoreSim.Analysis.Numerics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    public sealed partial class ElasticModel
    {
        /// <summary>
        /// [kip-hiz] The lowest modes of a part too wide to factor, all of them going down together (Knyazev's locally optimal block conjugate
        /// gradients): each round the best vectors are taken out of those there are, what is left over of K·x − λ·M·x put through one cycle of the
        /// multigrid, and the way they last went. A round costs one product with K and with M and one cycle a vector, where subspace iteration solves
        /// K + αM for each. False when the vectors run into one another: the caller goes on its own way from <paramref name="x"/>.
        /// </summary>
        /// <param name="x">The vectors to start from, M-orthonormal and without the rigid motions; the modes when it returns.</param>
        private bool ModesTogether(SparseMatrix k, SparseMatrix mass, ElasticMultigrid grid, double alpha, ref double[][] x, double[] lambda, int count, bool[] fixedDof,
            List<(double[] V, double[] Mv)> rigid, double settle, ModalResult result, CancellationToken cancel, Action<double>? progress)
        {
            int q = x.Length, n = DofCount;
            double[][] Times(SparseMatrix by, double[][] v)
            {
                var to = new double[v.Length][];
                for (int j = 0; j < v.Length; j++) by.Multiply(v[j], to[j] = new double[n]);
                return to;
            }

            var (kx, mx) = (Times(k, x), Times(mass, x));
            if (!Best(q, x, kx, mx, 0, out _)) return false;
            double[][]? p = null, kp = null, mp = null;
            for (int it = 1; it <= 200; it++)
            {
                cancel.ThrowIfCancellationRequested();
                // what is left over, through the multigrid; its product with that is how far the eigenvalue may still go down
                var w = new double[q][];
                double far = 0;
                for (int j = 0; j < q; j++)
                {
                    var r = (double[])kx[j].Clone();
                    Columns.Add(r, -lambda[j], mx[j]);
                    for (int i = 0; i < n; i++)
                        if (fixedDof[i]) r[i] = 0;
                    grid.Apply(r, w[j] = new double[n]);
                    for (int i = 0; i < n; i++)
                        if (fixedDof[i]) w[j][i] = 0;
                    if (j < count) far = Math.Max(far, Columns.Dot(r, w[j]) / Math.Max(1e-300, lambda[j] + alpha));
                }

                result.Iterations = it;
                progress?.Invoke(Math.Min(1, it / 30.0));
                if (far < settle)
                {
                    result.Converged = true;
                    return true;
                }

                var (s, ks, ms) = (x.Concat(w).ToArray(), kx.Concat(Times(k, w)).ToArray(), mx.Concat(Times(mass, w)).ToArray());
                if (p != null) (s, ks, ms) = (s.Concat(p).ToArray(), ks.Concat(kp!).ToArray(), ms.Concat(mp!).ToArray());
                if (!Columns.Orthonormal(s, ms, rigid, ks))
                {
                    if (p == null) return false;
                    // the way they last went is in the rest already: without it, from the products afresh
                    (p, kp, mp) = (null, null, null);
                    x = s.Take(q).ToArray();
                    mx = Times(mass, x);
                    if (!Columns.Orthonormal(x, mx, rigid)) return false;
                    kx = Times(k, x);
                    if (!Best(q, x, kx, mx, 0, out _)) return false;
                    continue;
                }

                if (!Best(q, s, ks, ms, q, out var way)) return false;
                (x, kx, mx) = (way.X, way.Kx, way.Mx);
                (p, kp, mp) = (way.P, way.Kp, way.Mp);
            }

            return true;

            // Rayleigh–Ritz in orthonormal vectors: the lowest q of what they span, and (past the first `old` of them) the way there
            bool Best(int few, double[][] s, double[][] ks, double[][] ms, int old, out (double[][] X, double[][] Kx, double[][] Mx, double[][] P, double[][] Kp, double[][] Mp) to)
            {
                to = default;
                int m = s.Length;
                var one = new double[m * m];
                for (int i = 0; i < m; i++) one[i * m + i] = 1;
                var value = new double[m];
                var phi = new double[m, m];
                if (!GeneralisedEigen(Columns.Gram(s, ks), one, m, value, phi)) return false;
                Array.Copy(value, lambda, few);
                if (old == 0)
                {
                    foreach (var set in new[] { s, ks, ms }) Columns.Combine(set, phi, few, 0).CopyTo(set, 0);
                    return true;
                }

                to = (Columns.Combine(s, phi, few, 0), Columns.Combine(ks, phi, few, 0), Columns.Combine(ms, phi, few, 0),
                    Columns.Combine(s, phi, few, old), Columns.Combine(ks, phi, few, old), Columns.Combine(ms, phi, few, old));
                return true;
            }
        }
    }
}
