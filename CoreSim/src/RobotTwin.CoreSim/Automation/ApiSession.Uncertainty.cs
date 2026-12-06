using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [monte-carlo-dunya] A sampled experiment (sampling random or latin, factors with a distribution or a tolerance) read as a
    /// Monte Carlo study: the success rate with its Wilson 95 % interval, the parameters behind the failures (a logistic
    /// regression on the standardised levels, with each one's Spearman correlation with failing), and each metric's spread
    /// (mean and its interval, 5 / 50 / 95 % points, a histogram).
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddUncertaintyMethods()
        {
            Add("experiment.uncertainty", "{run_id? (default: the last experiment), bins=12} → {runs, success{passed, failed, rate, wilson95[lo, hi]}, parameters[{factor, coefficient, odds_per_sd, spearman_with_failure, mean_passed, mean_failed}], metrics[{name, mean, sd, ci95[lo, hi], p5, p50, p95, histogram{edges[], counts[]}}]} — a sampled experiment read as a Monte Carlo study: how often it works, which parameters make it fail, how its results spread", Uncertainty);
        }

        private JsonNode Uncertainty(JsonObject? p)
        {
            string? id = J.Str(p, "run_id") ?? _experimentRuns.Keys.LastOrDefault(k => string.Equals(k, _lastRun, StringComparison.OrdinalIgnoreCase)) ?? _experimentRuns.Keys.LastOrDefault();
            if (id == null) throw new ApiException(ApiException.NotLoaded, "no experiment yet: experiment.run first", "unknown_experiment");
            if (!_experimentRuns.TryGetValue(id, out var kept)) throw ApiException.Missing("experiment", id, _experimentRuns.Keys);
            var r = kept.Result;
            int bins = (int)(J.Num(p, "bins", 2, 200) ?? 12);
            bool Failed(ExperimentResult.Run x) => x.Error.Length > 0 || x.Accepted == false;
            int n = r.Runs.Count, bad = r.Runs.Count(Failed);
            var (lo, hi) = Wilson(n - bad, n);
            var result = new JsonObject
            {
                ["run_id"] = id,
                ["runs"] = n,
                ["success"] = new JsonObject { ["passed"] = n - bad, ["failed"] = bad, ["rate"] = J.N(n == 0 ? double.NaN : (n - bad) / (double)n), ["wilson95"] = new JsonArray(J.N(lo), J.N(hi)) }
            };

            // the parameters: numeric levels standardised, a logistic regression of failing on them all together
            var y = r.Runs.Select(x => Failed(x) ? 1.0 : 0.0).ToArray();
            var cols = new List<(string Factor, double[] X)>();
            for (int f = 0; f < r.Factors.Count; f++)
            {
                var x = r.Runs.Select(run => f < run.Levels.Length && double.TryParse(run.Levels[f], NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : double.NaN).ToArray();
                if (x.Any(double.IsNaN) || x.Distinct().Count() < 2) continue;
                cols.Add((r.Factors[f], x));
            }

            var parameters = new JsonArray();
            if (cols.Count > 0 && bad > 0 && bad < n)
            {
                var mean = cols.Select(c => c.X.Average()).ToArray();
                var sd = cols.Select((c, k) => Math.Sqrt(c.X.Sum(v => (v - mean[k]) * (v - mean[k])) / Math.Max(1, n - 1))).ToArray();
                var z = new double[n][];
                for (int i = 0; i < n; i++)
                {
                    z[i] = new double[cols.Count + 1];
                    z[i][0] = 1;
                    for (int k = 0; k < cols.Count; k++) z[i][k + 1] = sd[k] > 0 ? (cols[k].X[i] - mean[k]) / sd[k] : 0;
                }

                var beta = Logistic(z, y);
                for (int k = 0; k < cols.Count; k++)
                {
                    var ranks = ExperimentSampling.Spearman(cols[k].X, y);
                    parameters.Add(new JsonObject
                    {
                        ["factor"] = cols[k].Factor,
                        ["coefficient"] = J.N(beta[k + 1]),
                        ["odds_per_sd"] = J.N(Math.Exp(beta[k + 1])),
                        ["spearman_with_failure"] = J.N(ranks),
                        ["mean_passed"] = J.N(Enumerable.Range(0, n).Where(i => y[i] == 0).Select(i => cols[k].X[i]).DefaultIfEmpty(double.NaN).Average()),
                        ["mean_failed"] = J.N(Enumerable.Range(0, n).Where(i => y[i] == 1).Select(i => cols[k].X[i]).DefaultIfEmpty(double.NaN).Average())
                    });
                }

                parameters = new JsonArray(parameters.OrderByDescending(x => Math.Abs((double?)x!["coefficient"] ?? 0)).Select(x => x!.DeepClone()).ToArray());
            }

            result["parameters"] = parameters;

            var metrics = new JsonArray();
            for (int m = 0; m < r.Metrics.Count; m++)
            {
                var v = r.Runs.Where(x => x.Error.Length == 0 && m < x.Values.Length && double.IsFinite(x.Values[m])).Select(x => x.Values[m]).OrderBy(x => x).ToList();
                if (v.Count == 0) continue;
                double mu = v.Average(), s = v.Count > 1 ? Math.Sqrt(v.Sum(a => (a - mu) * (a - mu)) / (v.Count - 1)) : 0;
                double half = 1.959963984540054 * s / Math.Sqrt(v.Count);
                double min = v[0], max = v[v.Count - 1], width = (max - min) / bins;
                var counts = new int[bins];
                foreach (var a in v) counts[width > 0 ? Math.Min(bins - 1, (int)((a - min) / width)) : 0]++;
                metrics.Add(new JsonObject
                {
                    ["name"] = r.Metrics[m], ["n"] = v.Count, ["mean"] = J.N(mu), ["sd"] = J.N(s), ["ci95"] = new JsonArray(J.N(mu - half), J.N(mu + half)),
                    ["p5"] = J.N(ExperimentSampling.Percentile(v, 0.05)), ["p50"] = J.N(ExperimentSampling.Percentile(v, 0.5)), ["p95"] = J.N(ExperimentSampling.Percentile(v, 0.95)),
                    ["histogram"] = new JsonObject
                    {
                        ["edges"] = new JsonArray(Enumerable.Range(0, bins + 1).Select(k => (JsonNode)J.N(min + k * width)!).ToArray()),
                        ["counts"] = new JsonArray(counts.Select(c => (JsonNode)c).ToArray())
                    }
                });
            }

            result["metrics"] = metrics;
            return result;
        }

        /// <summary>The Wilson score interval of a proportion (95 %).</summary>
        internal static (double Lo, double Hi) Wilson(int successes, int n)
        {
            if (n == 0) return (double.NaN, double.NaN);
            const double z = 1.959963984540054;
            double ph = successes / (double)n, d = 1 + z * z / n;
            double c = (ph + z * z / (2 * n)) / d, h = z * Math.Sqrt(ph * (1 - ph) / n + z * z / (4.0 * n * n)) / d;
            return (Math.Max(0, c - h), Math.Min(1, c + h));
        }

        /// <summary>Logistic regression by Newton's method (iteratively reweighted least squares) with a small ridge.</summary>
        internal static double[] Logistic(double[][] x, double[] y, int iterations = 50, double ridge = 1e-3)
        {
            int n = x.Length, k = x[0].Length;
            var b = new double[k];
            for (int it = 0; it < iterations; it++)
            {
                var g = new double[k];
                var H = new double[k, k];
                for (int i = 0; i < n; i++)
                {
                    double eta = 0;
                    for (int j = 0; j < k; j++) eta += b[j] * x[i][j];
                    double pr = 1 / (1 + Math.Exp(-Math.Max(-30, Math.Min(30, eta)))), wgt = pr * (1 - pr);
                    for (int j = 0; j < k; j++)
                    {
                        g[j] += (y[i] - pr) * x[i][j];
                        for (int l = 0; l < k; l++) H[j, l] += wgt * x[i][j] * x[i][l];
                    }
                }

                for (int j = 0; j < k; j++)
                {
                    g[j] -= ridge * b[j];
                    H[j, j] += ridge;
                }

                var step = SolveDense(H, g);
                if (step == null) break;
                double size = 0;
                for (int j = 0; j < k; j++)
                {
                    b[j] += step[j];
                    size = Math.Max(size, Math.Abs(step[j]));
                }

                if (size < 1e-9) break;
            }

            return b;
        }

        private static double[]? SolveDense(double[,] a, double[] rhs)
        {
            int n = rhs.Length;
            var m = (double[,])a.Clone();
            var v = (double[])rhs.Clone();
            for (int c = 0; c < n; c++)
            {
                int piv = c;
                for (int r = c + 1; r < n; r++)
                    if (Math.Abs(m[r, c]) > Math.Abs(m[piv, c])) piv = r;
                if (Math.Abs(m[piv, c]) < 1e-300) return null;
                if (piv != c)
                {
                    for (int q = 0; q < n; q++) (m[c, q], m[piv, q]) = (m[piv, q], m[c, q]);
                    (v[c], v[piv]) = (v[piv], v[c]);
                }

                for (int r = c + 1; r < n; r++)
                {
                    double f = m[r, c] / m[c, c];
                    for (int q = c; q < n; q++) m[r, q] -= f * m[c, q];
                    v[r] -= f * v[c];
                }
            }

            var x = new double[n];
            for (int r = n - 1; r >= 0; r--)
            {
                double s = v[r];
                for (int q = r + 1; q < n; q++) s -= m[r, q] * x[q];
                x[r] = s / m[r, r];
            }

            return x;
        }
    }
}
