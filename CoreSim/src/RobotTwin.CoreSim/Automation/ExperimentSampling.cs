using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [d20-21] Campaigns of many small runs: instead of every combination of a few levels (the grid), each run's factors are
    /// drawn, at random or by Latin hypercube (every factor's range cut into as many strata as there are samples, each stratum
    /// drawn once), from each factor's distribution: uniform between From and To, log-uniform (a ratio range: a mass from 1 g
    /// to 1 kg), normal (From and To its 95 % band), or one of its listed values. The draws come from the spec's seed, so a
    /// campaign repeats exactly; the report reads what thousands of runs say together: each metric's spread, which factor it
    /// follows (rank correlation), and where the runs that missed their criteria lie.
    /// </summary>
    public static class ExperimentSampling
    {
        public static readonly string[] Kinds = { "grid", "random", "latin" };
        public static readonly string[] Distributions = { "uniform", "log", "normal" };

        /// <summary>Whether a spec draws its runs (random or Latin hypercube) rather than walking the grid.</summary>
        public static bool Sampled(ExperimentSpec spec) => !string.Equals(spec.Sampling ?? "grid", "grid", StringComparison.OrdinalIgnoreCase);

        /// <summary>Everything wrong with a spec's sampling, as the definition check lists it.</summary>
        public static IEnumerable<Told> Problems(ExperimentSpec spec)
        {
            string kind = (spec.Sampling ?? "grid").Trim().ToLowerInvariant();
            if (!Kinds.Contains(kind)) yield return ($"Örnekleme '{spec.Sampling}' bilinmiyor: grid, random ya da latin.", $"Unknown sampling '{spec.Sampling}': grid, random or latin.");
            if (kind == "grid") yield break;
            if (spec.Samples < 1 || spec.Samples > 1_000_000) yield return ($"Örnek sayısı {spec.Samples}: 1 ile 1 000 000 arasında olmalı.", $"{spec.Samples} samples: it must be between 1 and 1 000 000.");
            foreach (var f in spec.Factors)
            {
                string d = (f.Distribution ?? "uniform").Trim().ToLowerInvariant();
                if (!Distributions.Contains(d)) yield return ($"'{f.Target}' etkeninin dağılımı '{f.Distribution}' bilinmiyor: uniform, log ya da normal.", $"Factor '{f.Target}' has an unknown distribution '{f.Distribution}': uniform, log or normal.");
                if (f.Values.Count > 0) continue;
                if (f.Nominal is double nom && f.From == null && f.To == null)   // [monte-carlo-dunya] a nominal and its tolerance
                {
                    if (f.Tolerance == null && f.TolerancePercent == null) yield return ($"'{f.Target}' etkeninin nominal değeri var ama toleransı (tolerance ya da tolerance_percent) yok.", $"Factor '{f.Target}' has a nominal value but no tolerance (tolerance or tolerance_percent).");
                    continue;
                }

                if (f.From is not double a || f.To is not double b) yield return ($"'{f.Target}' etkeninin ne değer listesi ne aralığı (from, to) var.", $"Factor '{f.Target}' has neither a list of values nor a range (from, to).");
                else if (d == "log" && (a <= 0 || b <= 0)) yield return ($"'{f.Target}' etkeni log dağılımlı: aralığın iki ucu da sıfırdan büyük olmalı.", $"Factor '{f.Target}' is log-distributed: both ends of its range must be above zero.");
            }
        }

        /// <summary>The value at quantile <paramref name="u"/> (0 … 1) of a factor's distribution, as its level text.</summary>
        public static string Draw(ExperimentFactor f, double u)
        {
            u = Math.Min(Math.Max(u, 1e-12), 1 - 1e-12);
            if (f.Values.Count > 0) return f.Values[Math.Min(f.Values.Count - 1, (int)(u * f.Values.Count))];
            double a = f.From ?? 0, b = f.To ?? a;
            if (f.From == null && f.To == null && f.Nominal is double nominal)
            {
                double tol = f.Tolerance ?? (f.TolerancePercent is double pct ? Math.Abs(nominal) * pct / 100 : 0);
                (a, b) = (nominal - tol, nominal + tol);
            }
            double v = (f.Distribution ?? "uniform").Trim().ToLowerInvariant() switch
            {
                "log" => Math.Exp(Math.Log(a) + (Math.Log(b) - Math.Log(a)) * u),
                "normal" => (a + b) / 2 + (b - a) / (2 * 1.959963984540054) * NormalQuantile(u),
                _ => a + (b - a) * u
            };
            return v.ToString("R", CultureInfo.InvariantCulture);
        }

        /// <summary>The drawn levels: <see cref="ExperimentSpec.Samples"/> rows, one level per factor, from the spec's seed.</summary>
        public static List<string[]> Draws(ExperimentSpec spec)
        {
            int n = Math.Max(1, spec.Samples), k = spec.Factors.Count;
            var rng = new Random(spec.Seed);
            bool latin = string.Equals(spec.Sampling, "latin", StringComparison.OrdinalIgnoreCase);
            var u = new double[n, k];
            for (int f = 0; f < k; f++)
            {
                if (!latin)
                {
                    for (int i = 0; i < n; i++) u[i, f] = rng.NextDouble();
                    continue;
                }

                // each of the n strata of this factor drawn once, in a shuffled order (Fisher–Yates)
                var order = Enumerable.Range(0, n).ToArray();
                for (int i = n - 1; i > 0; i--)
                {
                    int j = rng.Next(i + 1);
                    (order[i], order[j]) = (order[j], order[i]);
                }

                for (int i = 0; i < n; i++) u[i, f] = (order[i] + rng.NextDouble()) / n;
            }

            var rows = new List<string[]>(n);
            for (int i = 0; i < n; i++) rows.Add(Enumerable.Range(0, k).Select(f => Draw(spec.Factors[f], u[i, f])).ToArray());
            return rows;
        }

        /// <summary>The standard normal distribution's quantile (Acklam's rational approximation, relative error 1.15·10⁻⁹).</summary>
        public static double NormalQuantile(double p)
        {
            double[] a = { -3.969683028665376e+01, 2.209460984245205e+02, -2.759285104469687e+02, 1.383577518672690e+02, -3.066479806614716e+01, 2.506628277459239e+00 };
            double[] b = { -5.447609879822406e+01, 1.615858368580409e+02, -1.556989798598866e+02, 6.680131188771972e+01, -1.328068155288572e+01 };
            double[] c = { -7.784894002430293e-03, -3.223964580411365e-01, -2.400758277161838e+00, -2.549732539343734e+00, 4.374664141464968e+00, 2.938163982698783e+00 };
            double[] d = { 7.784695709041462e-03, 3.224671290700398e-01, 2.445134137142996e+00, 3.754408661907416e+00 };
            const double low = 0.02425;
            if (p < low)
            {
                double q = Math.Sqrt(-2 * Math.Log(p));
                return (((((c[0] * q + c[1]) * q + c[2]) * q + c[3]) * q + c[4]) * q + c[5]) / ((((d[0] * q + d[1]) * q + d[2]) * q + d[3]) * q + 1);
            }

            if (p > 1 - low)
            {
                double q = Math.Sqrt(-2 * Math.Log(1 - p));
                return -(((((c[0] * q + c[1]) * q + c[2]) * q + c[3]) * q + c[4]) * q + c[5]) / ((((d[0] * q + d[1]) * q + d[2]) * q + d[3]) * q + 1);
            }

            double r = p - 0.5, s = r * r;
            return (((((a[0] * s + a[1]) * s + a[2]) * s + a[3]) * s + a[4]) * s + a[5]) * r / (((((b[0] * s + b[1]) * s + b[2]) * s + b[3]) * s + b[4]) * s + 1);
        }

        /// <summary>Spearman's rank correlation of two series (ties share their mean rank); NaN with fewer than three pairs.</summary>
        public static double Spearman(IReadOnlyList<double> x, IReadOnlyList<double> y)
        {
            int n = Math.Min(x.Count, y.Count);
            if (n < 3) return double.NaN;
            double[] Ranks(IReadOnlyList<double> v)
            {
                var idx = Enumerable.Range(0, n).OrderBy(i => v[i]).ToArray();
                var r = new double[n];
                for (int i = 0; i < n;)
                {
                    int j = i;
                    while (j + 1 < n && v[idx[j + 1]] == v[idx[i]]) j++;
                    double mean = (i + j) / 2.0 + 1;
                    for (int t = i; t <= j; t++) r[idx[t]] = mean;
                    i = j + 1;
                }

                return r;
            }

            var rx = Ranks(x);
            var ry = Ranks(y);
            double mx = rx.Average(), my = ry.Average(), sxy = 0, sxx = 0, syy = 0;
            for (int i = 0; i < n; i++)
            {
                sxy += (rx[i] - mx) * (ry[i] - my);
                sxx += (rx[i] - mx) * (rx[i] - mx);
                syy += (ry[i] - my) * (ry[i] - my);
            }

            return sxx > 0 && syy > 0 ? sxy / Math.Sqrt(sxx * syy) : double.NaN;
        }

        /// <summary>A sorted series' value at fraction <paramref name="q"/> (linear between neighbours).</summary>
        public static double Percentile(IReadOnlyList<double> sorted, double q)
        {
            if (sorted.Count == 0) return double.NaN;
            double at = q * (sorted.Count - 1);
            int i = (int)Math.Floor(at);
            return i + 1 < sorted.Count ? sorted[i] + (sorted[i + 1] - sorted[i]) * (at - i) : sorted[i];
        }

        private static double Num(string level) => double.TryParse(level, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : double.NaN;

        /// <summary>
        /// The campaign's summary, one row per metric: how many runs measured it, its mean, spread and percentiles, and its
        /// rank correlation with each numeric factor (summary.csv for a sampled campaign).
        /// </summary>
        public static string SummaryCsv(ExperimentResult r)
        {
            static string N(double v) => double.IsNaN(v) ? "" : v.ToString("G6", CultureInfo.InvariantCulture);
            static string Q(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
            var sb = new StringBuilder("metric,n,mean,sd,min,p5,p50,p95,max");
            foreach (var f in r.Factors) sb.Append(',').Append(Q("rho " + f));
            if (r.HasCriteria) sb.Append(",accepted,runs");
            sb.Append('\n');
            for (int m = 0; m < r.Metrics.Count; m++)
            {
                var (xs, factors) = Measured(r, m);
                var sorted = xs.OrderBy(v => v).ToList();
                double mean = xs.Count > 0 ? xs.Average() : double.NaN;
                double sd = xs.Count > 1 ? Math.Sqrt(xs.Sum(v => (v - mean) * (v - mean)) / (xs.Count - 1)) : double.NaN;
                sb.Append(Q(r.Metrics[m])).Append(',').Append(xs.Count).Append(',').Append(N(mean)).Append(',').Append(N(sd)).Append(',')
                  .Append(N(sorted.Count > 0 ? sorted[0] : double.NaN)).Append(',').Append(N(Percentile(sorted, 0.05))).Append(',').Append(N(Percentile(sorted, 0.5))).Append(',')
                  .Append(N(Percentile(sorted, 0.95))).Append(',').Append(N(sorted.Count > 0 ? sorted[sorted.Count - 1] : double.NaN));
                for (int f = 0; f < r.Factors.Count; f++) sb.Append(',').Append(N(Spearman(factors[f], xs)));
                if (r.HasCriteria) sb.Append(',').Append(r.AcceptedRuns).Append(',').Append(r.Runs.Count);
                sb.Append('\n');
            }

            return sb.ToString();
        }

        /// <summary>A metric over the whole campaign: its spread, percentiles and rank correlation with each factor.</summary>
        public sealed class MetricSpread
        {
            public int N;
            public double Mean, Sd, Min, P5, P50, P95, Max;
            public double[] Rho = Array.Empty<double>();
        }

        public static MetricSpread Spread(ExperimentResult r, int m)
        {
            var (xs, factors) = Measured(r, m);
            var sorted = xs.OrderBy(v => v).ToList();
            double mean = xs.Count > 0 ? xs.Average() : double.NaN;
            return new MetricSpread
            {
                N = xs.Count, Mean = mean, Sd = xs.Count > 1 ? Math.Sqrt(xs.Sum(v => (v - mean) * (v - mean)) / (xs.Count - 1)) : double.NaN,
                Min = sorted.Count > 0 ? sorted[0] : double.NaN, Max = sorted.Count > 0 ? sorted[sorted.Count - 1] : double.NaN,
                P5 = Percentile(sorted, 0.05), P50 = Percentile(sorted, 0.5), P95 = Percentile(sorted, 0.95),
                Rho = factors.Select(f => Spearman(f, xs)).ToArray(),
            };
        }

        /// <summary>Metric <paramref name="m"/>'s values over the runs that measured it, with each factor's value in those runs.</summary>
        private static (List<double> Values, List<double>[] Factors) Measured(ExperimentResult r, int m)
        {
            var xs = new List<double>();
            var factors = Enumerable.Range(0, r.Factors.Count).Select(_ => new List<double>()).ToArray();
            foreach (var run in r.Runs)
            {
                if (run.Error.Length > 0 || double.IsNaN(run.Values[m])) continue;
                var levels = run.Levels.Select(Num).ToArray();
                if (levels.Any(double.IsNaN)) continue;
                xs.Add(run.Values[m]);
                for (int f = 0; f < levels.Length; f++) factors[f].Add(levels[f]);
            }

            return (xs, factors);
        }

        /// <summary>The report's campaign sections: each metric's spread and what it follows, and where the missed runs lie.</summary>
        public static void Markdown(ExperimentResult r, StringBuilder sb)
        {
            var inv = CultureInfo.InvariantCulture;
            static string N(double v) => double.IsNaN(v) ? "—" : v.ToString("G4", CultureInfo.InvariantCulture);
            sb.Append("\n## Campaign\n\n").Append(r.Combinations.Count).Append(" samples drawn ").Append(string.Equals(r.Spec.Sampling, "latin", StringComparison.OrdinalIgnoreCase) ? "by Latin hypercube" : "at random")
              .Append(" from seed ").Append(r.Spec.Seed).Append(", ").Append(r.Runs.Count).Append(" runs. ρ is Spearman's rank correlation of the metric with the factor: ±1 follows it all the way, near 0 does not depend on it.\n\n| Metric | n | mean | sd | 5 % | median | 95 % |");
            foreach (var f in r.Factors) sb.Append(" ρ ").Append(f).Append(" |");
            sb.Append("\n|");
            for (int i = 0; i < 7 + r.Factors.Count; i++) sb.Append(" --- |");
            sb.Append('\n');
            for (int m = 0; m < r.Metrics.Count; m++)
            {
                var (xs, factors) = Measured(r, m);
                var sorted = xs.OrderBy(v => v).ToList();
                double mean = xs.Count > 0 ? xs.Average() : double.NaN;
                double sd = xs.Count > 1 ? Math.Sqrt(xs.Sum(v => (v - mean) * (v - mean)) / (xs.Count - 1)) : double.NaN;
                sb.Append("| ").Append(r.Metrics[m]).Append(" | ").Append(xs.Count).Append(" | ").Append(N(mean)).Append(" | ").Append(N(sd)).Append(" | ")
                  .Append(N(Percentile(sorted, 0.05))).Append(" | ").Append(N(Percentile(sorted, 0.5))).Append(" | ").Append(N(Percentile(sorted, 0.95))).Append(" |");
                for (int f = 0; f < r.Factors.Count; f++) sb.Append(' ').Append(Spearman(factors[f], xs).ToString("+0.00;-0.00;0.00", inv)).Append(" |");
                sb.Append('\n');
            }

            var missed = r.Runs.Where(x => x.Accepted == false || x.Error.Length > 0).ToList();
            if (missed.Count == 0 || r.Factors.Count == 0) return;
            sb.Append("\n### Where the missed runs lie\n\n").Append(missed.Count).Append(" of ").Append(r.Runs.Count)
              .Append(" runs missed a criterion or failed. Each factor's range over all runs and over those:\n\n| Factor | all runs | missed runs |\n| --- | --- | --- |\n");
            for (int f = 0; f < r.Factors.Count; f++)
            {
                var all = r.Runs.Select(x => Num(x.Levels[f])).Where(v => !double.IsNaN(v)).ToList();
                var bad = missed.Select(x => Num(x.Levels[f])).Where(v => !double.IsNaN(v)).ToList();
                sb.Append("| ").Append(r.Factors[f]).Append(" | ");
                sb.Append(all.Count > 0 ? N(all.Min()) + " … " + N(all.Max()) : "—").Append(" | ");
                sb.Append(bad.Count > 0 ? N(bad.Min()) + " … " + N(bad.Max()) : "—").Append(" |\n");
            }
        }
    }
}
