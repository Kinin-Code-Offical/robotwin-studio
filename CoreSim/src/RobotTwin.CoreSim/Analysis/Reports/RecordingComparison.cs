using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Analysis.Recording;

namespace RobotTwin.CoreSim.Analysis.Reports
{
    /// <summary>[ikiz-kayit] One channel of a real recording set beside the simulation's.</summary>
    public sealed class ChannelComparison
    {
        public string Column { get; set; } = string.Empty;
        public string Channel { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;

        /// <summary>Samples of the real recording inside the simulated span.</summary>
        public int Samples { get; set; }

        /// <summary>Mean of simulation − real (a constant offset).</summary>
        public double Bias { get; set; } = double.NaN;

        public double Rms { get; set; } = double.NaN;
        public double MaxError { get; set; } = double.NaN;
        public double MaxErrorTime { get; set; } = double.NaN;

        /// <summary>RMS as a share of the real recording's range.</summary>
        public double NormalisedRms { get; set; } = double.NaN;

        /// <summary>Pearson's correlation of the two over the overlap.</summary>
        public double Correlation { get; set; } = double.NaN;

        /// <summary>How much later the simulation does the same thing (s; negative: earlier), by cross-correlation.</summary>
        public double Lag { get; set; } = double.NaN;

        /// <summary>The RMS allowed; NaN when none was set.</summary>
        public double Tolerance { get; set; } = double.NaN;

        public bool? Passed => double.IsNaN(Tolerance) ? null : Samples > 0 && Rms <= Tolerance;

        /// <summary>The real time axis, and the two series on it (the simulation's interpolated there).</summary>
        public double[] Time { get; set; } = Array.Empty<double>();
        public double[] Real { get; set; } = Array.Empty<double>();
        public double[] Simulated { get; set; } = Array.Empty<double>();
    }

    /// <summary>
    /// [ikiz-kayit] A real robot's recording (a CSV: a time column and the measured quantities) laid over a simulated run's
    /// channels on one time line: each column's channel interpolated at the recording's own times (the overlap only), then
    /// the offset between them, the RMS and largest error and when it came, the correlation, and the lag cross-correlation
    /// finds (the simulation shifted on a uniform grid until it fits best). A tolerance per column judges it, as a CI job
    /// wants (JUnit).
    /// </summary>
    public static class RecordingComparison
    {
        /// <summary>A CSV of numbers with a header: its columns by name (comma, semicolon or tab between; "." or "," decimals with ";").</summary>
        public static Dictionary<string, double[]> ReadCsv(string text)
        {
            var lines = text.Replace("\r\n", "\n").Split('\n').Where(l => l.Trim().Length > 0 && !l.TrimStart().StartsWith("#", StringComparison.Ordinal)).ToList();
            if (lines.Count < 2) throw new ArgumentException("the recording needs a header and at least one row");
            char sep = lines[0].Contains('\t') ? '\t' : lines[0].Contains(';') ? ';' : ',';
            var names = lines[0].Split(sep).Select(h => h.Trim().Trim('"')).ToArray();
            var cols = names.Select(_ => new List<double>()).ToArray();
            for (int r = 1; r < lines.Count; r++)
            {
                var cells = lines[r].Split(sep);
                for (int c = 0; c < names.Length; c++)
                {
                    string cell = c < cells.Length ? cells[c].Trim().Trim('"') : string.Empty;
                    if (sep == ';') cell = cell.Replace(',', '.');
                    cols[c].Add(double.TryParse(cell, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : double.NaN);
                }
            }

            var map = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase);
            for (int c = 0; c < names.Length; c++)
                if (names[c].Length > 0 && !map.ContainsKey(names[c])) map[names[c]] = cols[c].ToArray();
            return map;
        }

        /// <summary>
        /// Compares each column of the recording with its channel. <paramref name="offset"/> is added to the recording's
        /// times (its clock started elsewhere); <paramref name="maxLag"/> bounds the lag searched.
        /// </summary>
        public static List<ChannelComparison> Compare(ChannelStore run, IReadOnlyDictionary<string, double[]> recording, string timeColumn,
            IReadOnlyDictionary<string, string> channels, IReadOnlyDictionary<string, double>? tolerances = null, double offset = 0, double maxLag = 0.5)
        {
            if (!recording.TryGetValue(timeColumn, out var realTime)) throw new ArgumentException("the recording has no '" + timeColumn + "' column");
            var simTime = run.TimeArray();
            var result = new List<ChannelComparison>();
            foreach (var kv in channels)
            {
                if (!recording.TryGetValue(kv.Key, out var realValues)) throw new ArgumentException("the recording has no '" + kv.Key + "' column");
                var ch = run.Find(kv.Value) ?? throw new KeyNotFoundException(kv.Value);
                var simValues = ch.ToArray();
                var c = new ChannelComparison { Column = kv.Key, Channel = kv.Value, Unit = ch.Unit };
                if (tolerances != null && tolerances.TryGetValue(kv.Key, out double tol)) c.Tolerance = tol;

                var t = new List<double>();
                var real = new List<double>();
                var sim = new List<double>();
                for (int i = 0; i < realTime.Length && i < realValues.Length; i++)
                {
                    double at = realTime[i] + offset;
                    if (double.IsNaN(at) || double.IsNaN(realValues[i]) || simTime.Length == 0 || at < simTime[0] || at > simTime[simTime.Length - 1]) continue;
                    double s = Interpolate(simTime, simValues, at);
                    if (double.IsNaN(s)) continue;
                    t.Add(at);
                    real.Add(realValues[i]);
                    sim.Add(s);
                }

                c.Samples = t.Count;
                c.Time = t.ToArray();
                c.Real = real.ToArray();
                c.Simulated = sim.ToArray();
                if (t.Count > 0)
                {
                    double sum = 0, sq = 0, worst = -1;
                    for (int i = 0; i < t.Count; i++)
                    {
                        double e = sim[i] - real[i];
                        sum += e;
                        sq += e * e;
                        if (Math.Abs(e) > worst)
                        {
                            worst = Math.Abs(e);
                            c.MaxErrorTime = t[i];
                        }
                    }

                    c.Bias = sum / t.Count;
                    c.Rms = Math.Sqrt(sq / t.Count);
                    c.MaxError = worst;
                    double range = real.Max() - real.Min();
                    c.NormalisedRms = range > 0 ? c.Rms / range : double.NaN;
                    c.Correlation = Pearson(real, sim);
                    c.Lag = LagOf(simTime, simValues, t, real, maxLag);
                }

                result.Add(c);
            }

            return result;
        }

        /// <summary>The lag search's bounds: shifts tried before the fine search, and samples judging each shift.</summary>
        private const int LagSteps = 400, LagSamples = 4000;

        private static double Interpolate(double[] x, double[] y, double at)
        {
            int n = Math.Min(x.Length, y.Length);
            if (n == 0) return double.NaN;
            int k = Array.BinarySearch(x, 0, n, at);
            if (k >= 0) return y[k];
            k = ~k;
            if (k <= 0) return y[0];
            if (k >= n) return y[n - 1];
            double t = (at - x[k - 1]) / (x[k] - x[k - 1]);
            return y[k - 1] + (y[k] - y[k - 1]) * t;
        }

        private static double Pearson(IReadOnlyList<double> a, IReadOnlyList<double> b)
        {
            int n = a.Count;
            if (n < 2) return double.NaN;
            double ma = a.Average(), mb = b.Average(), sab = 0, saa = 0, sbb = 0;
            for (int i = 0; i < n; i++)
            {
                sab += (a[i] - ma) * (b[i] - mb);
                saa += (a[i] - ma) * (a[i] - ma);
                sbb += (b[i] - mb) * (b[i] - mb);
            }

            return saa > 0 && sbb > 0 ? sab / Math.Sqrt(saa * sbb) : double.NaN;
        }

        /// <summary>
        /// The shift of the simulation (s) that fits the recording best: the real samples set on a uniform grid at the recording's
        /// own rate, the simulation read there shifted by each step within ±maxLag, the shift with the least squared error
        /// kept (refined between its neighbours by a parabola). Positive: the simulation is late.
        /// </summary>
        private static double LagOf(double[] simTime, double[] simValues, List<double> t, List<double> real, double maxLag)
        {
            if (t.Count < 4 || maxLag <= 0) return double.NaN;
            double span = t[t.Count - 1] - t[0];
            double dt = span / (t.Count - 1);
            if (!(dt > 0)) return double.NaN;
            int steps = (int)Math.Ceiling(maxLag / dt);
            // A fast or long logger: every stride-th sample judges a shift, and the shifts are searched coarse first, then
            // sample by sample around the best, so the work stays bounded (a 50 kHz log has 25 000 steps in half a second).
            int stride = Math.Max(1, t.Count / LagSamples);
            int used = (t.Count + stride - 1) / stride;
            int coarse = Math.Max(1, (int)Math.Ceiling((double)steps / LagSteps));
            var costs = new Dictionary<int, double>();
            double Cost(int k)
            {
                if (costs.TryGetValue(k, out double known)) return known;
                double shift = k * dt, sq = 0;
                int n = 0;
                for (int i = 0; i < t.Count; i += stride)
                {
                    double at = t[i] + shift;
                    if (at < simTime[0] || at > simTime[simTime.Length - 1]) continue;
                    double e = Interpolate(simTime, simValues, at) - real[i];
                    sq += e * e;
                    n++;
                }

                return costs[k] = n > used / 2 ? sq / n : double.PositiveInfinity;
            }

            int best = 0;
            double bestCost = double.PositiveInfinity;
            void Try(int k)
            {
                double cost = Cost(k);
                if (cost < bestCost)
                {
                    bestCost = cost;
                    best = k;
                }
            }

            for (int k = -steps; k <= steps; k += coarse) Try(k);
            Try(steps);
            if (coarse > 1)
                for (int k = Math.Max(-steps, best - coarse); k <= Math.Min(steps, best + coarse); k++) Try(k);

            double refined = best;
            if (best - 1 >= -steps && best + 1 <= steps)
            {
                double cm = Cost(best - 1), cp = Cost(best + 1);
                double denom = cm - 2 * bestCost + cp;
                if (double.IsFinite(cm) && double.IsFinite(cp) && denom > 0) refined = best + 0.5 * (cm - cp) / denom;
            }

            return refined * dt;
        }

        /// <summary>comparison.csv (the recording's time, each column real and simulated), report.md and junit.xml in a folder.</summary>
        public static IReadOnlyList<string> Save(IReadOnlyList<ChannelComparison> rows, string folder, string title)
        {
            Directory.CreateDirectory(folder);
            var inv = CultureInfo.InvariantCulture;
            string N(double v) => double.IsNaN(v) ? "" : v.ToString("G9", inv);
            string G(double v) => double.IsNaN(v) ? "—" : v.ToString("G4", inv);
            var files = new List<string>();
            foreach (var r in rows)
            {
                var csv = new StringBuilder("time,real,simulated,error\n");
                for (int i = 0; i < r.Time.Length; i++)
                    csv.Append(N(r.Time[i])).Append(',').Append(N(r.Real[i])).Append(',').Append(N(r.Simulated[i])).Append(',').Append(N(r.Simulated[i] - r.Real[i])).Append('\n');
                string path = Path.Combine(folder, "comparison-" + Safe(r.Column) + ".csv");
                File.WriteAllText(path, csv.ToString());
                files.Add(path);
            }

            var md = new StringBuilder("# " + title + "\n\nThe real recording beside the simulation, on the recording's own times.\n\n");
            md.Append("| Column | Channel | Samples | Bias | RMS | Largest error (at s) | RMS / range | Correlation | Lag (s) | Tolerance | |\n");
            md.Append("|---|---|---|---|---|---|---|---|---|---|---|\n");
            foreach (var r in rows)
                md.Append("| ").Append(r.Column).Append(" | ").Append(r.Channel).Append(" | ").Append(r.Samples).Append(" | ").Append(G(r.Bias)).Append(" | ").Append(G(r.Rms))
                  .Append(" | ").Append(G(r.MaxError)).Append(" (").Append(G(r.MaxErrorTime)).Append(") | ").Append(G(r.NormalisedRms)).Append(" | ").Append(G(r.Correlation))
                  .Append(" | ").Append(G(r.Lag)).Append(" | ").Append(G(r.Tolerance)).Append(" | ").Append(r.Passed == null ? "" : r.Passed.Value ? "pass" : "FAIL").Append(" |\n");
            string report = Path.Combine(folder, "report.md");
            File.WriteAllText(report, md.ToString());
            files.Add(report);

            var junit = new StringBuilder();
            int failures = rows.Count(r => r.Passed == false);
            junit.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<testsuite name=\"").Append(Xml(title)).Append("\" tests=\"").Append(rows.Count).Append("\" failures=\"").Append(failures).Append("\">\n");
            foreach (var r in rows)
            {
                junit.Append("  <testcase classname=\"recording\" name=\"").Append(Xml(r.Column + " vs " + r.Channel)).Append('"');
                if (r.Passed == false)
                    junit.Append(">\n    <failure message=\"").Append(Xml("RMS " + G(r.Rms) + " above " + G(r.Tolerance))).Append("\"/>\n  </testcase>\n");
                else junit.Append("/>\n");
            }

            junit.Append("</testsuite>\n");
            string junitPath = Path.Combine(folder, "junit.xml");
            File.WriteAllText(junitPath, junit.ToString());
            files.Add(junitPath);
            return files;
        }

        private static string Safe(string s) => new string(s.Select(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_').ToArray());

        private static string Xml(string s) => System.Security.SecurityElement.Escape(s) ?? string.Empty;
    }
}
