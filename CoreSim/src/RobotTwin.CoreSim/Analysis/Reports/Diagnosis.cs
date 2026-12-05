using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Recording;

namespace RobotTwin.CoreSim.Analysis.Reports
{
    /// <summary>[deney-teshis] Where a failed run first went another way than a passing one.</summary>
    public sealed class Deviation
    {
        public string Channel { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        public double Time { get; set; }
        public double Failed { get; set; }
        public double Reference { get; set; }

        /// <summary>The channel was apart from the first sample: the factor's own doing (a different setting), not something that happened.</summary>
        public bool FromStart { get; set; }
    }

    /// <summary>[deney-teshis] A possible cause of a failure, with what speaks for it and how strongly.</summary>
    public sealed class Suspect
    {
        public string Cause { get; set; } = string.Empty;
        public List<string> Objects { get; } = new List<string>();
        public double Time { get; set; }
        public string Confidence { get; set; } = "low";
        public List<string> Evidence { get; } = new List<string>();
    }

    /// <summary>
    /// [deney-teshis] A failed run against a passing one: the first moment a recorded channel went apart (by more than 5 % of
    /// the passing run's own range on it; a channel apart from the first sample, as a setting the factor changed, only when
    /// no other goes apart later), and the happenings of the failed run (Findings: overcurrent, stall, overheat,
    /// yield, break, oscillation, cable break, nonconvergence) the passing run did not have, ranked. A suspect is not a proven
    /// cause: its confidence is high when it is critical and came before (or within 0.1 s after) the first deviation, medium
    /// when it is a warning or came within half a second of it, low otherwise.
    /// </summary>
    public static class Diagnosis
    {
        public const double RelativeGap = 0.05;

        public static Deviation? FirstDeviation(ChannelStore failed, ChannelStore? reference)
        {
            if (reference == null) return null;
            Deviation? best = null, fromStart = null;
            double[] ft = failed.TimeArray(), rt = reference.TimeArray();
            foreach (var f in failed.Channels)
            {
                if (!(reference.Find(f.Name) is { } r) || r.Count < 2 || f.Count < 2) continue;
                double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
                foreach (double v in r)
                    if (double.IsFinite(v))
                    {
                        lo = Math.Min(lo, v);
                        hi = Math.Max(hi, v);
                    }

                if (!double.IsFinite(lo)) continue;
                double gap = Math.Max(RelativeGap * (hi - lo), 1e-6 * Math.Max(1, Math.Abs(hi)));
                int j = 0;
                for (int i = 0; i < f.Count && i < ft.Length; i++)
                {
                    double t = ft[i];
                    if (best != null && t >= best.Time) break;
                    while (j + 1 < rt.Length && j + 1 < r.Count && rt[j + 1] <= t + 1e-12) j++;
                    double a = f[i], b = r[j];
                    if (!double.IsFinite(a) || !double.IsFinite(b)) continue;
                    if (Math.Abs(a - b) > gap)
                    {
                        if (i == 0)
                        {
                            // apart from the start: kept only in case nothing goes apart later
                            fromStart ??= new Deviation { Channel = f.Name, Unit = f.Unit, Time = t, Failed = a, Reference = b, FromStart = true };
                            break;
                        }

                        best = new Deviation { Channel = f.Name, Unit = f.Unit, Time = t, Failed = a, Reference = b };
                        break;
                    }
                }
            }

            return best ?? fromStart;
        }

        public static List<Suspect> Suspects(AnalysisResult failed, AnalysisResult? reference, Deviation? deviation)
        {
            var had = new HashSet<string>(reference != null ? Findings.Of(reference).Select(Key) : Array.Empty<string>(), StringComparer.Ordinal);
            double at = deviation?.Time ?? double.PositiveInfinity;
            var list = new List<(Suspect S, int Rank, double Gap)>();
            foreach (var f in Findings.Of(failed))
            {
                if (had.Contains(Key(f))) continue;   // the passing run had it too: it did not make the difference
                var s = new Suspect { Cause = f.Code, Time = f.Time };
                s.Objects.AddRange(f.Objects);
                s.Evidence.Add(f.Message.Length > 0 ? f.Message : f.Code);
                if (double.IsFinite(f.Value))
                    s.Evidence.Add("value " + f.Value.ToString("G4", CultureInfo.InvariantCulture) + (f.Unit.Length > 0 ? " " + f.Unit : string.Empty)
                                   + (double.IsFinite(f.Limit) ? ", limit " + f.Limit.ToString("G4", CultureInfo.InvariantCulture) : string.Empty));
                if (f.Count > 1) s.Evidence.Add(f.Count + " times, " + f.Time.ToString("0.###", CultureInfo.InvariantCulture) + "–" + f.Until.ToString("0.###", CultureInfo.InvariantCulture) + " s");
                if (deviation != null) s.Evidence.Add((f.Time <= at ? "before" : "after") + " the first deviation (" + deviation.Channel + " at " + at.ToString("0.###", CultureInfo.InvariantCulture) + " s)");
                bool early = deviation == null || f.Time <= at + 0.1;
                bool near = deviation == null || Math.Abs(f.Time - at) <= 0.5;
                s.Confidence = f.Severity == Findings.Critical && early ? "high" : f.Severity != Findings.Info && near || f.Severity == Findings.Critical ? "medium" : "low";
                list.Add((s, Findings.Rank(f.Severity), deviation != null ? Math.Abs(f.Time - at) + (f.Time > at ? 0.5 : 0) : f.Time));
            }

            return list.OrderBy(x => ConfidenceRank(x.S.Confidence)).ThenBy(x => x.Rank).ThenBy(x => x.Gap).Select(x => x.S).ToList();
        }

        private static int ConfidenceRank(string c) => c == "high" ? 0 : c == "medium" ? 1 : 2;

        private static string Key(Finding f) => f.Code + "|" + string.Join(",", f.Objects.OrderBy(o => o, StringComparer.Ordinal));

        /// <summary>
        /// Spearman's rank correlation of a factor's level with failing (1) or passing (0), ties ranked by their mean; NaN when
        /// either does not vary.
        /// </summary>
        public static double RankCorrelation(IReadOnlyList<double> x, IReadOnlyList<double> y)
        {
            if (x.Count != y.Count || x.Count < 3) return double.NaN;
            double[] rx = Ranks(x), ry = Ranks(y);
            double mx = rx.Average(), my = ry.Average(), sxy = 0, sxx = 0, syy = 0;
            for (int i = 0; i < rx.Length; i++)
            {
                sxy += (rx[i] - mx) * (ry[i] - my);
                sxx += (rx[i] - mx) * (rx[i] - mx);
                syy += (ry[i] - my) * (ry[i] - my);
            }

            return sxx > 0 && syy > 0 ? sxy / Math.Sqrt(sxx * syy) : double.NaN;
        }

        private static double[] Ranks(IReadOnlyList<double> v)
        {
            var order = Enumerable.Range(0, v.Count).OrderBy(i => v[i]).ToArray();
            var ranks = new double[v.Count];
            for (int i = 0; i < order.Length;)
            {
                int j = i;
                while (j + 1 < order.Length && v[order[j + 1]] == v[order[i]]) j++;
                for (int k = i; k <= j; k++) ranks[order[k]] = (i + j) / 2.0 + 1;
                i = j + 1;
            }

            return ranks;
        }
    }
}
