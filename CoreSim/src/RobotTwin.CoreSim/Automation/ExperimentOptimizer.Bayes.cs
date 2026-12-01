using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace RobotTwin.CoreSim.Automation
{
    public static partial class ExperimentOptimizer
    {
        /// <summary>
        /// [ai-optimizasyon] Bayesian optimization, for runs too slow for many trials: a Gaussian process (a squared-exponential
        /// kernel, its length and noise picked by the marginal likelihood) learns the objective from the trials so far, and the
        /// next trial goes where the expected improvement over the best is largest. It starts from a Latin hypercube (every
        /// variable's range cut into as many slices as starting trials, one trial in each). A trial outside the criteria counts
        /// as worse than every one inside them, the further outside the worse; one that gave no number, worst of all.
        /// </summary>
        private static void Bayes(OptimizeSpec spec, Random rng, int budget, Func<double[], int, OptimizeResult.Trial> evaluate,
            OptimizeObjective objective, OptimizeResult result, Action record)
        {
            int n = spec.Variables.Count;
            var us = new List<double[]>();
            var trials = new List<OptimizeResult.Trial>();
            int initial = Math.Min(budget, Math.Max(4, spec.Population ?? n + 3));
            var slices = Enumerable.Range(0, n).Select(i => Enumerable.Range(0, initial).OrderBy(k => rng.Next()).ToArray()).ToArray();
            for (int k = 0; k < initial; k++)
            {
                var u = Enumerable.Range(0, n).Select(i => (slices[i][k] + rng.NextDouble()) / initial).ToArray();
                if (k == 0 && spec.Variables.Any(v => v.Start != null))
                    u = spec.Variables.Select(v => v.Start is double s ? (s - v.Min) / (v.Max - v.Min) : 0.5).ToArray();
                us.Add(u);
                trials.Add(evaluate(u, 1));
            }

            result.Generations = 1;
            record();
            for (int g = 2; us.Count < budget; g++)
            {
                var next = NextByExpectedImprovement(us, Scores(trials, objective), rng);
                us.Add(next);
                trials.Add(evaluate(next, g));
                result.Generations = g;
                record();
            }

            result.Stop = "budget";
        }

        /// <summary>Each trial as one number to make small: its objective, then the infeasible after it by how far out, then the failed.</summary>
        private static double[] Scores(List<OptimizeResult.Trial> trials, OptimizeObjective objective)
        {
            var feasible = trials.Where(t => t.Class == 0).Select(t => Minimised(objective, t.Objectives[0])).ToList();
            double worst = feasible.Count > 0 ? feasible.Max() : 0, span = feasible.Count > 1 ? feasible.Max() - feasible.Min() : 1;
            if (!(span > 1e-12)) span = 1;
            // kept near the feasible ones: a far outlier would squeeze them together once the scores are standardized, and the
            // process could no longer tell the good from the best
            var y = trials.Select(t => t.Class == 0 ? Minimised(objective, t.Objectives[0])
                : t.Class == 1 ? (feasible.Count > 0 ? worst + span * (0.2 + 0.3 * Math.Min(t.Violation, 1)) : Math.Min(t.Violation, 10))
                : double.NaN).ToArray();
            double top = y.Where(v => !double.IsNaN(v)).DefaultIfEmpty(0).Max();
            for (int i = 0; i < y.Length; i++)
                if (double.IsNaN(y[i])) y[i] = top + span * 0.5;
            return y;
        }

        private static double Kernel(double[] a, double[] b, double length)
        {
            double d = 0;
            for (int i = 0; i < a.Length; i++) d += (a[i] - b[i]) * (a[i] - b[i]);
            return Math.Exp(-0.5 * d / (length * length));
        }

        /// <summary>The lower Cholesky factor in place of a symmetric positive definite matrix; false when it is not one.</summary>
        private static bool Cholesky(double[,] a, int m)
        {
            for (int j = 0; j < m; j++)
            {
                double s = a[j, j];
                for (int k = 0; k < j; k++) s -= a[j, k] * a[j, k];
                if (!(s > 1e-12)) return false;
                a[j, j] = Math.Sqrt(s);
                for (int i = j + 1; i < m; i++)
                {
                    double t = a[i, j];
                    for (int k = 0; k < j; k++) t -= a[i, k] * a[j, k];
                    a[i, j] = t / a[j, j];
                }

                for (int i = 0; i < j; i++) a[i, j] = 0;
            }

            return true;
        }

        private static double[] Forward(double[,] l, double[] b, int m)
        {
            var x = new double[m];
            for (int i = 0; i < m; i++)
            {
                double s = b[i];
                for (int k = 0; k < i; k++) s -= l[i, k] * x[k];
                x[i] = s / l[i, i];
            }

            return x;
        }

        private static double[] Backward(double[,] l, double[] b, int m)
        {
            var x = new double[m];
            for (int i = m - 1; i >= 0; i--)
            {
                double s = b[i];
                for (int k = i + 1; k < m; k++) s -= l[k, i] * x[k];
                x[i] = s / l[i, i];
            }

            return x;
        }

        /// <summary>The point of the unit cube with the largest expected improvement under the process fitted to the trials.</summary>
        internal static double[] NextByExpectedImprovement(List<double[]> xs, double[] y, Random rng)
        {
            int m = xs.Count, n = xs[0].Length;
            double mean = y.Average(), sd = Math.Sqrt(y.Sum(v => (v - mean) * (v - mean)) / Math.Max(1, m - 1));
            if (!(sd > 1e-12)) sd = 1;
            var z = y.Select(v => (v - mean) / sd).ToArray();

            double[,]? factor = null;
            double[]? alpha = null;
            double length = 0.2, noise = 1e-6, best = double.NegativeInfinity;
            foreach (double l in new[] { 0.05, 0.1, 0.2, 0.35, 0.6, 1.0 })
                foreach (double s2 in new[] { 1e-6, 1e-4, 1e-2, 1e-1 })
                {
                    var k = new double[m, m];
                    for (int i = 0; i < m; i++)
                        for (int j = 0; j < m; j++) k[i, j] = Kernel(xs[i], xs[j], l) + (i == j ? s2 : 0);
                    if (!Cholesky(k, m)) continue;
                    var a = Backward(k, Forward(k, z, m), m);
                    double fit = -0.5 * z.Select((v, i) => v * a[i]).Sum();
                    for (int i = 0; i < m; i++) fit -= Math.Log(k[i, i]);
                    if (fit <= best) continue;
                    best = fit;
                    factor = k;
                    alpha = a;
                    length = l;
                    noise = s2;
                }

            double[] Random01() => Enumerable.Range(0, n).Select(i => rng.NextDouble()).ToArray();
            if (factor == null || alpha == null) return Random01();

            (double Mu, double Sigma) Predict(double[] x)
            {
                var ks = xs.Select(p => Kernel(p, x, length)).ToArray();
                double mu = ks.Select((v, i) => v * alpha[i]).Sum();
                var v2 = Forward(factor, ks, m);
                double var = 1 + noise - v2.Sum(q => q * q);
                return (mu, Math.Sqrt(Math.Max(var, 1e-12)));
            }

            double fbest = z.Min();
            const double Xi = 0.01;
            double Improvement(double[] x)
            {
                var (mu, sigma) = Predict(x);
                double d = fbest - mu - Xi, t = d / sigma;
                return d * Phi(t) + sigma * Math.Exp(-0.5 * t * t) / Math.Sqrt(2 * Math.PI);
            }

            // candidates: anywhere, and near the best trials (where the improvement is likeliest to be fine-grained)
            var candidates = Enumerable.Range(0, 1000 + 300 * n).Select(i => Random01()).ToList();
            foreach (int i in Enumerable.Range(0, m).OrderBy(i => z[i]).Take(3))
                foreach (double step in new[] { 0.1, 0.03, 0.01 })
                    for (int c = 0; c < 100; c++)
                        candidates.Add(xs[i].Select(v => Math.Max(0, Math.Min(1, v + step * Gaussian(rng)))).ToArray());
            double top = double.NegativeInfinity;
            double[] pick = candidates[0];
            foreach (var x in candidates)
            {
                if (xs.Any(p => Kernel(p, x, 1e-3) > 0.5)) continue;   // a trial already made there
                double ei = Improvement(x);
                if (ei > top)
                {
                    top = ei;
                    pick = x;
                }
            }

            return pick;
        }

        /// <summary>The standard normal distribution function (an erf of relative error under 1.2·10⁻⁷).</summary>
        private static double Phi(double x)
        {
            double t = 1 / (1 + 0.5 * Math.Abs(x / Math.Sqrt(2)));
            double y = t * Math.Exp(-x * x / 2 - 1.26551223 + t * (1.00002368 + t * (0.37409196 + t * (0.09678418 + t * (-0.18628806
                       + t * (0.27886807 + t * (-1.13520398 + t * (1.48851587 + t * (-0.82215223 + t * 0.17087277)))))))));
            double erf = 1 - y;
            return 0.5 * (1 + (x >= 0 ? erf : -erf));
        }
    }

    public sealed partial class OptimizeResult
    {
        /// <summary>
        /// [ai-optimizasyon] The first two objectives' plane: every feasible trial a grey point, the Pareto front's points in
        /// blue joined in order. Flat colours, no file outside it.
        /// </summary>
        public string ParetoSvg()
        {
            var objectives = Spec.AllObjectives();
            var points = Trials.Where(t => t.Class == 0 && t.Objectives.Length > 1 && !double.IsNaN(t.Objectives[1])).ToList();
            const int W = 640, H = 420, L = 70, R = 20, T = 20, B = 60;
            var inv = CultureInfo.InvariantCulture;
            string F(double v) => v.ToString("0.#", inv);
            var sb = new StringBuilder();
            sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"").Append(W).Append("\" height=\"").Append(H).Append("\" viewBox=\"0 0 ").Append(W).Append(' ').Append(H)
              .Append("\" font-family=\"Segoe UI, Arial, sans-serif\" font-size=\"12\"><rect width=\"100%\" height=\"100%\" fill=\"#ffffff\"/>");
            if (points.Count == 0)
                return sb.Append("<text x=\"20\" y=\"40\" fill=\"#333333\">No feasible trial</text></svg>").ToString();
            double x0 = points.Min(p => p.Objectives[0]), x1 = points.Max(p => p.Objectives[0]), y0 = points.Min(p => p.Objectives[1]), y1 = points.Max(p => p.Objectives[1]);
            if (!(x1 > x0)) { x0 -= 0.5; x1 += 0.5; }
            if (!(y1 > y0)) { y0 -= 0.5; y1 += 0.5; }
            double px(double v) => L + (v - x0) / (x1 - x0) * (W - L - R);
            double py(double v) => H - B - (v - y0) / (y1 - y0) * (H - T - B);
            sb.Append("<g stroke=\"#d0d5dd\" stroke-width=\"1\">");
            for (int i = 0; i <= 4; i++)
            {
                double gx = L + i * (W - L - R) / 4.0, gy = T + i * (H - T - B) / 4.0;
                sb.Append("<line x1=\"").Append(F(gx)).Append("\" y1=\"").Append(T).Append("\" x2=\"").Append(F(gx)).Append("\" y2=\"").Append(H - B).Append("\"/>");
                sb.Append("<line x1=\"").Append(L).Append("\" y1=\"").Append(F(gy)).Append("\" x2=\"").Append(W - R).Append("\" y2=\"").Append(F(gy)).Append("\"/>");
            }

            sb.Append("</g><g fill=\"#333333\">");
            for (int i = 0; i <= 4; i++)
            {
                double vx = x0 + i * (x1 - x0) / 4, vy = y1 - i * (y1 - y0) / 4;
                sb.Append("<text x=\"").Append(F(L + i * (W - L - R) / 4.0)).Append("\" y=\"").Append(H - B + 16).Append("\" text-anchor=\"middle\">").Append(vx.ToString("G4", inv)).Append("</text>");
                sb.Append("<text x=\"").Append(L - 6).Append("\" y=\"").Append(F(T + i * (H - T - B) / 4.0 + 4)).Append("\" text-anchor=\"end\">").Append(vy.ToString("G4", inv)).Append("</text>");
            }

            string Title(OptimizeObjective o) => System.Security.SecurityElement.Escape(o.Metric + (o.Goal == "target" ? " (distance from " + (o.Target ?? 0).ToString("G4", inv) + ")" : " (" + o.Goal + ")"));
            sb.Append("<text x=\"").Append(F(L + (W - L - R) / 2.0)).Append("\" y=\"").Append(H - 14).Append("\" text-anchor=\"middle\">").Append(Title(objectives[0])).Append("</text>");
            sb.Append("<text transform=\"translate(16 ").Append(F(T + (H - T - B) / 2.0)).Append(") rotate(-90)\" text-anchor=\"middle\">").Append(Title(objectives[1])).Append("</text></g>");
            foreach (var p in points)
                sb.Append("<circle cx=\"").Append(F(px(p.Objectives[0]))).Append("\" cy=\"").Append(F(py(p.Objectives[1]))).Append("\" r=\"3.5\" fill=\"#9aa4b2\"/>");
            var front = Pareto.Where(p => p.Objectives.Length > 1).OrderBy(p => p.Objectives[0]).ToList();
            if (front.Count > 1)
                sb.Append("<polyline fill=\"none\" stroke=\"#2563eb\" stroke-width=\"2\" points=\"")
                  .Append(string.Join(" ", front.Select(p => F(px(p.Objectives[0])) + "," + F(py(p.Objectives[1]))))).Append("\"/>");
            foreach (var p in front)
                sb.Append("<circle cx=\"").Append(F(px(p.Objectives[0]))).Append("\" cy=\"").Append(F(py(p.Objectives[1]))).Append("\" r=\"5\" fill=\"#2563eb\"/>");
            return sb.Append("</svg>").ToString();
        }
    }
}
