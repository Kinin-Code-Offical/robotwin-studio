using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Analysis.Recording;
using RobotTwin.CoreSim.Formats;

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
        /// <summary>
        /// A table with a line of headings first: its columns by those names as written (tab, ';', ',' or spaces between them, a decimal
        /// point or comma); a cell that is no number is NaN, and so left out of a comparison. With a line of units under the headings the
        /// columns of times come in seconds.
        /// </summary>
        public static Dictionary<string, double[]> ReadCsv(string text)
        {
            var all = NumberTable.Lines(text).Where(l => l.Trim().Length > 0).ToList();
            int at = all.FindIndex(l => NumberTable.Remark(l.Trim()) == 0);
            var lines = all.Where(l => NumberTable.Remark(l.Trim()) == 0).ToList();
            if (at > 0 && all[at - 1].Trim() is var said && said.Substring(NumberTable.Remark(said)).Trim() is { Length: > 0 } heads && Heads(heads, lines[0]))
                lines.Insert(0, heads);   // the headings stand in the comment before the rows, as numpy writes them
            if (lines.Count < 2) throw new ArgumentException("the recording needs a header and at least one row");
            char sep = Separator(lines[0], lines[1]);
            var names = (NumberTable.Headings(lines[0].Trim(' '), sep, NumberTable.Cells(lines[1], sep).Count) ?? NumberTable.Cells(lines[0], sep)).ToArray();
            var under = NumberTable.Cells(lines[1], sep);
            bool units = under.Any(c => c.Length > 0) && !under.Any(NumberTable.LooksNumber) && lines.Count > 2 && NumberTable.Cells(lines[2], sep).Any(NumberTable.LooksNumber);
            var scale = names.Select((_, c) => units && c < under.Count ? NumberTable.Seconds(NumberTable.Bare(under[c])) ?? 1 : 1).ToArray();
            var cols = names.Select(_ => new List<double>(lines.Count)).ToArray();
            char mark = NumberTable.DecimalMark(lines.Skip(1).Take(20_000).SelectMany(l => NumberTable.Cells(l, sep)));
            for (int r = units ? 2 : 1; r < lines.Count; r++)
            {
                var cells = NumberTable.Cells(lines[r], sep);
                for (int c = 0; c < names.Length; c++)
                    cols[c].Add(c < cells.Count && NumberTable.Number(cells[c], mark, out double v) ? v * scale[c] : double.NaN);
            }

            var map = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase);
            for (int c = 0; c < names.Length; c++)
                if (names[c].Length > 0 && !map.ContainsKey(names[c])) map[names[c]] = cols[c].ToArray();
            return map;
        }

        /// <summary>A recording's times in seconds: a time column named with its unit ("t_ms", "time (us)") holds that unit.</summary>
        public static double[] Times(double[] column, string name) => NumberTable.Clock(name) is { } unit && unit != 1 ? column.Select(t => t * unit).ToArray() : column;

        /// <summary>The line is a row of numbers and the comment before it holds a name for each.</summary>
        private static bool Heads(string comment, string line) => "\t;, ".Any(s => line.IndexOf(s) >= 0 && NumberTable.Cells(line, s) is { Count: > 1 } f && f.All(NumberTable.LooksNumber)
            && NumberTable.Headings(comment, s, f.Count) is { } names && !names.Any(NumberTable.LooksNumber));

        /// <summary>What parts the columns: the mark that gives the headings and the line under them as many cells, else the first one in the headings.</summary>
        private static char Separator(string heads, string under)
        {
            string marks = new string("\t;,".Where(s => heads.IndexOf(s) >= 0).ToArray());
            foreach (char s in marks)
                if (NumberTable.Cells(heads, s).Count == NumberTable.Cells(under, s).Count) return s;
            return marks.Length > 0 ? marks[0] : ' ';
        }

        /// <summary>
        /// Compares each column of the recording with its channel. <paramref name="offset"/> is added to the recording's
        /// times (its clock started elsewhere); <paramref name="maxLag"/> bounds the lag searched.
        /// </summary>
        public static List<ChannelComparison> Compare(ChannelStore run, IReadOnlyDictionary<string, double[]> recording, string timeColumn,
            IReadOnlyDictionary<string, string> channels, IReadOnlyDictionary<string, double>? tolerances = null, double offset = 0, double maxLag = 0.5)
        {
            if (!recording.TryGetValue(timeColumn, out var realTime)) throw new ArgumentException("the recording has no '" + timeColumn + "' column");
            realTime = Times(realTime, timeColumn);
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
            string html = Path.Combine(folder, "report.html");   // [ikiz-kayit] the two runs drawn over each other
            File.WriteAllText(html, Html(rows, title));
            files.Add(html);
            return files;
        }

        /// <summary>
        /// [ikiz-kayit] A page that opens offline: for each channel the real and the simulated values over each other and their
        /// difference below, on the recording's times, with the table of the report. Flat lines, no scripts.
        /// </summary>
        public static string Html(IReadOnlyList<ChannelComparison> rows, string title)
        {
            var inv = CultureInfo.InvariantCulture;
            string G(double v) => double.IsNaN(v) ? "—" : v.ToString("G4", inv);
            var h = new StringBuilder();
            h.Append("<!DOCTYPE html>\n<html><head><meta charset=\"utf-8\"><title>").Append(Xml(title)).Append("</title>\n<style>")
             .Append("body{font-family:system-ui,sans-serif;margin:24px;color:#1f2328;background:#fff}table{border-collapse:collapse;margin:12px 0}")
             .Append("td,th{border:1px solid #d0d7de;padding:4px 8px;text-align:right}th{background:#f6f8fa}td:first-child,td:nth-child(2){text-align:left}")
             .Append(".fail{color:#cf222e;font-weight:600}.pass{color:#1a7f37}svg{display:block;margin:4px 0 20px}.key span{display:inline-block;margin-right:16px}")
             .Append(".real{color:#0969da}.sim{color:#bc4c00}.err{color:#6e7781}</style></head><body>\n");
            h.Append("<h1>").Append(Xml(title)).Append("</h1>\n<p class=\"key\"><span class=\"real\">■ real</span><span class=\"sim\">■ simulated</span><span class=\"err\">■ simulated − real</span></p>\n");
            h.Append("<table><tr><th>Column</th><th>Channel</th><th>Samples</th><th>Bias</th><th>RMS</th><th>Largest error (at s)</th><th>RMS / range</th><th>Correlation</th><th>Lag (s)</th><th>Tolerance</th><th></th></tr>\n");
            foreach (var r in rows)
                h.Append("<tr><td>").Append(Xml(r.Column)).Append("</td><td>").Append(Xml(r.Channel)).Append("</td><td>").Append(r.Samples).Append("</td><td>").Append(G(r.Bias))
                 .Append("</td><td>").Append(G(r.Rms)).Append("</td><td>").Append(G(r.MaxError)).Append(" (").Append(G(r.MaxErrorTime)).Append(")</td><td>").Append(G(r.NormalisedRms))
                 .Append("</td><td>").Append(G(r.Correlation)).Append("</td><td>").Append(G(r.Lag)).Append("</td><td>").Append(G(r.Tolerance)).Append("</td><td")
                 .Append(r.Passed == null ? "></td>" : r.Passed.Value ? " class=\"pass\">pass</td>" : " class=\"fail\">FAIL</td>").Append("</tr>\n");
            h.Append("</table>\n");
            foreach (var r in rows)
            {
                h.Append("<h2>").Append(Xml(r.Column)).Append(" · ").Append(Xml(r.Channel)).Append(r.Unit.Length > 0 ? " (" + Xml(r.Unit) + ")" : "").Append("</h2>\n");
                var err = r.Time.Select((_, i) => r.Simulated[i] - r.Real[i]).ToArray();
                h.Append(Plot(r.Time, new[] { (r.Real, "#0969da"), (r.Simulated, "#bc4c00") }, 760, 220));
                h.Append(Plot(r.Time, new[] { (err, "#6e7781") }, 760, 110));
            }

            h.Append("</body></html>\n");
            return h.ToString();
        }

        /// <summary>One SVG chart: the series as polylines on shared axes, the axis ends written at the corners.</summary>
        private static string Plot(double[] t, (double[] Values, string Colour)[] series, int width, int height)
        {
            var inv = CultureInfo.InvariantCulture;
            var s = new StringBuilder();
            s.Append("<svg width=\"").Append(width).Append("\" height=\"").Append(height).Append("\" viewBox=\"0 0 ").Append(width).Append(' ').Append(height).Append("\" xmlns=\"http://www.w3.org/2000/svg\">");
            s.Append("<rect x=\"0.5\" y=\"0.5\" width=\"").Append(width - 1).Append("\" height=\"").Append(height - 1).Append("\" fill=\"none\" stroke=\"#d0d7de\"/>");
            var all = series.SelectMany(x => x.Values).Where(v => !double.IsNaN(v)).ToList();
            if (t.Length < 2 || all.Count == 0) return s.Append("</svg>\n").ToString();
            double t0 = t.First(), t1 = t.Last(), lo = all.Min(), hi = all.Max();
            if (hi - lo < 1e-12)
            {
                hi += 0.5;
                lo -= 0.5;
            }

            const int pad = 30;
            double X(double x) => pad + (x - t0) / Math.Max(1e-12, t1 - t0) * (width - 2 * pad);
            double Y(double y) => height - pad / 2.0 - (y - lo) / (hi - lo) * (height - pad);
            if (lo < 0 && hi > 0)
                s.Append("<line x1=\"").Append(pad).Append("\" x2=\"").Append(width - pad).Append("\" y1=\"").Append(Y(0).ToString("0.#", inv)).Append("\" y2=\"").Append(Y(0).ToString("0.#", inv)).Append("\" stroke=\"#eaeef2\"/>");
            int step = Math.Max(1, t.Length / 2000);
            foreach (var (values, colour) in series)
            {
                s.Append("<polyline fill=\"none\" stroke-width=\"1.4\" stroke=\"").Append(colour).Append("\" points=\"");
                for (int i = 0; i < t.Length; i += step)
                    if (!double.IsNaN(values[i])) s.Append(X(t[i]).ToString("0.#", inv)).Append(',').Append(Y(values[i]).ToString("0.#", inv)).Append(' ');
                s.Append("\"/>");
            }

            void Text(double x, double y, string text, string anchor) =>
                s.Append("<text x=\"").Append(x.ToString("0.#", inv)).Append("\" y=\"").Append(y.ToString("0.#", inv)).Append("\" font-size=\"11\" fill=\"#57606a\" text-anchor=\"").Append(anchor).Append("\">").Append(Xml(text)).Append("</text>");
            Text(pad, height - 3, t0.ToString("G4", inv) + " s", "start");
            Text(width - pad, height - 3, t1.ToString("G4", inv) + " s", "end");
            Text(4, 12, hi.ToString("G4", inv), "start");
            Text(4, height - pad / 2.0 - 2, lo.ToString("G4", inv), "start");
            return s.Append("</svg>\n").ToString();
        }

        private static string Safe(string s) => new string(s.Select(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_').ToArray());

        private static string Xml(string s) => System.Security.SecurityElement.Escape(s) ?? string.Empty;
    }
}
