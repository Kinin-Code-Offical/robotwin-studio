using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Reports;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sdk.Expressions;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [deney-csv-karsilastirma] A recorded channel with what it is compared with on one chart: a measurement (a CSV, a bag, a
    /// serial log), an analytic curve written as a formula in t, and the band the simulation spreads over when it is run
    /// again with other seeds. The differences come back as numbers: RMS and largest error against each, and how much of
    /// the measurement falls inside the band.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddOverlayMethods()
        {
            Add("analysis.overlay", "{channel, measured?: {path, column, time=time, offset_s=0}, formula?: text (in t: 0.8 - 0.5*g0*t^2), vars?: {<name>: value}, runs?: integer (2–50: the band of runs with other seeds), path? (.svg | .png)} → {channel, unit, samples, vs_measured{samples, rms, bias, max_abs, at}, vs_formula{rms, max_abs, at}, band{runs, method, mean_width, measured_inside}, figure} — the last analysis's channel with a measurement, a formula and its runs' spread on one chart (errors: unknown_channel, invalid_formula, invalid_param)", AnalysisOverlay);
        }

        private JsonNode AnalysisOverlay(JsonObject? p)
        {
            var r = AnalysisOrThrow();
            string name = J.ReqStr(p, "channel");
            var ch = r.Channels.Find(name) ?? throw ApiException.Missing("channel", name, r.Channels.Channels.Select(c => c.Name));
            var t = r.Channels.TimeArray();
            var y = ch.ToArray();
            string? figure = J.Str(p, "path") is { } fp ? SafePath(fp, ".svg", ".png") : null;
            var chart = new OverlayChart { Title = name, Unit = ch.UnitEnglish };
            var result = new JsonObject { ["channel"] = name, ["unit"] = ch.UnitEnglish, ["samples"] = t.Length };

            // the spread of runs with other seeds (sensor noise, tolerances), as mean ± 1.96 σ on the run's own times
            double[]? low = null, high = null;
            int runs = (int)(J.Num(p, "runs", 2, 50) ?? 0);
            if (runs >= 2)
            {
                if (_analysisWorld == null) throw new ApiException(ApiException.Unsupported, "the band needs the analysis.run of a world in this session", "unsupported", "runs");
                var all = new List<double[]> { y };
                for (int i = 1; i < runs; i++)
                {
                    var settings = r.Settings.Clone();
                    settings.Seed = r.Settings.Seed + i;
                    settings.UncertaintyRuns = 0;
                    var run = AnalysisRun.Run(_analysisWorld!.Clone(), settings);
                    var other = run.Channels.Find(name);
                    if (other == null) continue;
                    var ot = run.Channels.TimeArray();
                    var ov = other.ToArray();
                    all.Add(t.Select(x => Interpolate(ot, ov, x)).ToArray());
                }

                low = new double[t.Length];
                high = new double[t.Length];
                for (int i = 0; i < t.Length; i++)
                {
                    var vals = all.Select(a => a[i]).Where(double.IsFinite).ToList();
                    double mean = vals.Count > 0 ? vals.Average() : double.NaN;
                    double sd = vals.Count > 1 ? Math.Sqrt(vals.Sum(v => (v - mean) * (v - mean)) / (vals.Count - 1)) : 0;
                    low[i] = mean - 1.96 * sd;
                    high[i] = mean + 1.96 * sd;
                }

                chart.BandTime = t;
                chart.BandLow = low;
                chart.BandHigh = high;
                result["band"] = new JsonObject
                {
                    ["runs"] = all.Count, ["method"] = "mean ± 1.96 σ of the runs with seeds " + r.Settings.Seed + "…" + (r.Settings.Seed + runs - 1),
                    ["mean_width"] = J.N(Enumerable.Range(0, t.Length).Select(i => high[i] - low[i]).Where(double.IsFinite).DefaultIfEmpty(double.NaN).Average())
                };
            }

            chart.Lines.Add(new OverlayChart.Series { Name = "simulation", Time = t, Values = y, Colour = OverlayChart.Simulated });

            if (J.Get(p, "formula") is JsonNode fnode)
            {
                string formula = (string?)fnode ?? string.Empty;
                var scope = new ExpressionScope();
                scope.Declare("t");
                var vars = new Dictionary<string, double>();
                if (J.Get(p, "vars") is JsonObject vo)
                    foreach (var kv in vo)
                    {
                        if (!J.TryNumber(kv.Value, out double d)) throw ApiException.BadParam("vars." + kv.Key, "a number");
                        vars[kv.Key] = d;
                        scope.Declare(kv.Key);
                    }

                Func<double[], double> f;
                try
                {
                    f = ExpressionProgram.CompileExpression(formula, scope);
                }
                catch (ExpressionException ex)
                {
                    throw new ApiException(ApiException.InvalidParams, "the formula does not read: " + ex.Detail + " (at " + ex.Column + ")", "invalid_formula", "formula") { Received = formula };
                }

                var slots = new double[Math.Max(1, scope.Count)];
                foreach (var kv in vars) slots[scope[kv.Key]] = kv.Value;
                var fy = new double[t.Length];
                for (int i = 0; i < t.Length; i++)
                {
                    slots[scope["t"]] = t[i];
                    fy[i] = f(slots);
                }

                chart.Lines.Add(new OverlayChart.Series { Name = "formula", Time = t, Values = fy, Colour = OverlayChart.Formula });
                result["vs_formula"] = Errors(t, y, t, fy);
            }

            if (J.Get(p, "measured") is JsonObject m)
            {
                string path = SafePath(J.ReqStr(m, "path"), RecordingFormats.Extensions);
                if (!File.Exists(path)) throw ApiException.Missing("file", path);
                Dictionary<string, double[]> rec;
                try
                {
                    rec = RecordingFormats.Read(path);
                }
                catch (ArgumentException ex)
                {
                    throw ApiException.BadParam("measured.path", Told.Of(ex).English);
                }

                string timeCol = J.Str(m, "time") ?? "time", col = J.ReqStr(m, "column");
                if (!rec.TryGetValue(timeCol, out var mt)) throw ApiException.Missing("column", timeCol, rec.Keys);
                if (!rec.TryGetValue(col, out var mv)) throw ApiException.Missing("column", col, rec.Keys);
                double offset = J.Num(m, "offset_s", -1e6, 1e6) ?? 0;
                var shifted = RecordingComparison.Times(mt, timeCol).Select(x => x + offset).ToArray();
                chart.Lines.Add(new OverlayChart.Series { Name = "measured", Time = shifted, Values = mv, Colour = OverlayChart.Measured, Dots = true });
                var sim = shifted.Select(x => x < t[0] || x > t[t.Length - 1] ? double.NaN : Interpolate(t, y, x)).ToArray();
                result["vs_measured"] = Errors(shifted, mv, shifted, sim);
                if (low != null && high != null && result["band"] is JsonObject band)
                {
                    int inside = 0, n = 0;
                    for (int i = 0; i < shifted.Length; i++)
                    {
                        if (!double.IsFinite(mv[i]) || !double.IsFinite(sim[i])) continue;
                        n++;
                        double lo = Interpolate(t, low, shifted[i]), hi = Interpolate(t, high, shifted[i]);
                        if (mv[i] >= lo - 1e-12 && mv[i] <= hi + 1e-12) inside++;
                    }

                    band["measured_inside"] = n == 0 ? null : J.N(inside / (double)n);
                }
            }

            if (figure != null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(figure))!);
                if (figure.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                    File.WriteAllBytes(figure, Formats.PngImage.Encode(chart.Pixels(960, 400), 960, 400));
                else File.WriteAllText(figure, chart.Svg());
                result["figure"] = figure;
            }

            return result;
        }

        /// <summary>Errors of b against a (a's samples where both have a value): RMS, bias, the largest and when.</summary>
        private static JsonObject Errors(double[] ta, double[] a, double[] tb, double[] b)
        {
            double sq = 0, sum = 0, worst = -1, at = double.NaN;
            int n = 0;
            for (int i = 0; i < a.Length && i < b.Length; i++)
            {
                if (!double.IsFinite(a[i]) || !double.IsFinite(b[i])) continue;
                double e = b[i] - a[i];
                sq += e * e;
                sum += e;
                n++;
                if (Math.Abs(e) > worst)
                {
                    worst = Math.Abs(e);
                    at = ta[i];
                }
            }

            return new JsonObject
            {
                ["samples"] = n,
                ["rms"] = n == 0 ? null : J.N(Math.Sqrt(sq / n)),
                ["bias"] = n == 0 ? null : J.N(sum / n),
                ["max_abs"] = n == 0 ? null : J.N(worst),
                ["at"] = n == 0 ? null : J.N(at)
            };
        }

        private static double Interpolate(double[] t, double[] v, double x)
        {
            if (t.Length == 0) return double.NaN;
            int k = Array.BinarySearch(t, x);
            if (k >= 0) return v[k];
            k = ~k;
            if (k <= 0) return v[0];
            if (k >= t.Length) return v[t.Length - 1];
            double f = (x - t[k - 1]) / (t[k] - t[k - 1]);
            return v[k - 1] + (v[k] - v[k - 1]) * f;
        }
    }
}
