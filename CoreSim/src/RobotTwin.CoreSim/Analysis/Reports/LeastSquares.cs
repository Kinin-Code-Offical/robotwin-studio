using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Analysis.Reports
{
    /// <summary>
    /// [ikiz-kalibrasyon] [model-kalibrasyon] Bounded Levenberg–Marquardt on a residual vector: the Jacobian by forward
    /// differences (each parameter stepped by a share of its range), the step damped until the cost falls. At the end the
    /// parameters' standard errors from the Jacobian there: σ = sqrt(diag((JᵀJ)⁻¹) · SSR / (m − n)).
    /// </summary>
    public static class LeastSquares
    {
        public sealed class Result
        {
            public double[] X = Array.Empty<double>();
            public double[] Sigma = Array.Empty<double>();
            public double Cost;
            public int Evaluations;
            public int Samples;
            public bool Converged;
            public List<(double[] X, double Cost)> History { get; } = new List<(double[], double)>();
        }

        /// <summary>
        /// Minimises Σ residual² over x within [lo, hi], starting at x0, with at most <paramref name="budget"/> evaluations.
        /// A residual function that throws or returns non-finite values makes that point "infinitely bad".
        /// </summary>
        public static Result Fit(Func<double[], double[]> residuals, double[] x0, double[] lo, double[] hi, int budget = 60, double stepShare = 1e-3)
        {
            int n = x0.Length;
            var res = new Result();
            double[] Clamp(double[] x) => x.Select((v, i) => Math.Max(lo[i], Math.Min(hi[i], v))).ToArray();
            (double Cost, double[] R) Eval(double[] x)
            {
                res.Evaluations++;
                double[] r;
                try
                {
                    r = residuals(x);
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException)
                {
                    return (double.PositiveInfinity, Array.Empty<double>());
                }

                if (r.Length == 0 || r.Any(v => !double.IsFinite(v))) return (double.PositiveInfinity, r);
                double c = r.Sum(v => v * v);
                res.History.Add(((double[])x.Clone(), c));
                return (c, r);
            }

            var x = Clamp(x0);
            var (cost, r0) = Eval(x);
            if (double.IsInfinity(cost)) throw new ArgumentException("the residuals cannot be computed at the start: check the targets and the recording");
            double lambda = 1e-2;
            double[,]? lastJ = null;
            while (res.Evaluations + n + 1 <= budget)
            {
                int m = r0.Length;
                var J = new double[m, n];
                for (int j = 0; j < n; j++)
                {
                    double h = Math.Max(1e-12, stepShare * (hi[j] - lo[j]));
                    var xh = (double[])x.Clone();
                    xh[j] = x[j] + h <= hi[j] ? x[j] + h : x[j] - h;
                    double dh = xh[j] - x[j];
                    var (_, rh) = Eval(xh);
                    for (int i = 0; i < m; i++) J[i, j] = i < rh.Length ? (rh[i] - r0[i]) / dh : 0;
                }

                lastJ = J;
                var JtJ = new double[n, n];
                var Jtr = new double[n];
                for (int a = 0; a < n; a++)
                {
                    for (int i = 0; i < m; i++) Jtr[a] += J[i, a] * r0[i];
                    for (int b = 0; b < n; b++)
                        for (int i = 0; i < m; i++) JtJ[a, b] += J[i, a] * J[i, b];
                }

                bool improved = false;
                while (res.Evaluations < budget)
                {
                    var A = (double[,])JtJ.Clone();
                    for (int a = 0; a < n; a++) A[a, a] += lambda * Math.Max(1e-12, JtJ[a, a]);
                    var step = Solve(A, Jtr.Select(v => -v).ToArray());
                    if (step == null) break;
                    var xn = Clamp(x.Select((v, i) => v + step[i]).ToArray());
                    var (cn, rn) = Eval(xn);
                    if (cn < cost)
                    {
                        double gain = (cost - cn) / Math.Max(cost, 1e-300);
                        x = xn;
                        cost = cn;
                        r0 = rn;
                        lambda = Math.Max(1e-9, lambda / 3);
                        improved = true;
                        if (gain < 1e-10) res.Converged = true;
                        break;
                    }

                    lambda *= 4;
                    if (lambda > 1e12) break;
                }

                if (!improved || res.Converged)
                {
                    res.Converged = true;
                    break;
                }
            }

            res.X = x;
            res.Cost = cost;
            res.Samples = r0.Length;
            res.Sigma = new double[n];
            if (lastJ != null && r0.Length > n)
            {
                var JtJ = new double[n, n];
                for (int a = 0; a < n; a++)
                    for (int b = 0; b < n; b++)
                        for (int i = 0; i < r0.Length; i++) JtJ[a, b] += lastJ[i, a] * lastJ[i, b];
                var inv = Invert(JtJ);
                double s2 = cost / (r0.Length - n);
                for (int a = 0; a < n; a++) res.Sigma[a] = inv == null || inv[a, a] < 0 ? double.PositiveInfinity : Math.Sqrt(inv[a, a] * s2);
            }
            else
                for (int a = 0; a < n; a++) res.Sigma[a] = double.NaN;

            return res;
        }

        private static double[]? Solve(double[,] A, double[] b)
        {
            int n = b.Length;
            var M = (double[,])A.Clone();
            var v = (double[])b.Clone();
            for (int c = 0; c < n; c++)
            {
                int p = c;
                for (int r = c + 1; r < n; r++)
                    if (Math.Abs(M[r, c]) > Math.Abs(M[p, c])) p = r;
                if (Math.Abs(M[p, c]) < 1e-300) return null;
                if (p != c)
                {
                    for (int k = 0; k < n; k++) (M[c, k], M[p, k]) = (M[p, k], M[c, k]);
                    (v[c], v[p]) = (v[p], v[c]);
                }

                for (int r = c + 1; r < n; r++)
                {
                    double f = M[r, c] / M[c, c];
                    for (int k = c; k < n; k++) M[r, k] -= f * M[c, k];
                    v[r] -= f * v[c];
                }
            }

            var x = new double[n];
            for (int r = n - 1; r >= 0; r--)
            {
                double s = v[r];
                for (int k = r + 1; k < n; k++) s -= M[r, k] * x[k];
                x[r] = s / M[r, r];
            }

            return x;
        }

        private static double[,]? Invert(double[,] A)
        {
            int n = A.GetLength(0);
            var inv = new double[n, n];
            for (int c = 0; c < n; c++)
            {
                var e = new double[n];
                e[c] = 1;
                var col = Solve(A, e);
                if (col == null) return null;
                for (int r = 0; r < n; r++) inv[r, c] = col[r];
            }

            return inv;
        }
    }
}
