using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Reports;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [ikiz-kalibrasyon] The world's parameters that bring the simulation closest to a real recording: each evaluation runs
    /// the last analysis's world again with the parameters set, sets the recording beside it, and the residuals (each
    /// channel's error over its range) go to a bounded Levenberg–Marquardt; the result has each parameter's standard error.
    /// [model-kalibrasyon] A material's or a model's numbers from a laboratory test the same way, against the laws the
    /// simulation itself uses: the bilinear stress–strain of its structural solver (tensile), lumped cooling (heating), a
    /// damped oscillation (damping).
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddCalibrateMethods()
        {
            Add("analysis.calibrate", "{recording: {path, format?, topics?[], time=time, offset_s=0}, channels: {<column>: channel}, params: [{target (object.setting | environment.setting, as experiment factors), min: number, max: number, start?: number}], budget=40, seconds?, out? (calibration.md)} → {params:[{target, value, sigma, min, max}], cost, rms[{column, rms}], runs, converged, notes[] (what of the recording could not be read), history[]} — the parameters that bring the last analysis's world closest to a real recording (least squares, standard errors from the Jacobian)", AnalysisCalibrate);
            Add("material.calibrate", "{test: tensile|heating|damping, data: {path, x: name, y: name, format?} (tensile: strain, stress; heating: time, temperature; damping: time, displacement), stress_unit?: MPa|Pa|kPa|GPa|psi|ksi, mass_kg?, area_m2?, specific_heat?} → {test, params{…}, sigma{…}, rms, samples, converged, notes[], model} — a material's or model's numbers from a laboratory curve, fitted to the law the simulation uses", MaterialCalibrate);
        }

        /// <summary>[bozuk-kayit] A recording's columns; a file that is none is the caller's mistake at <paramref name="at"/>, and what of it could not be read goes to the answer's notes.</summary>
        private static Dictionary<string, double[]> Recorded(string at, string path, string? format, List<string>? topics, List<string> notes)
        {
            try
            {
                return RecordingFormats.Read(path, format, topics?.Count > 0 ? topics : null, notes);
            }
            catch (ArgumentException ex)
            {
                throw ApiException.BadParam(at, Told.Of(ex).English);
            }
        }

        private JsonNode AnalysisCalibrate(JsonObject? p)
        {
            var r = AnalysisOrThrow();
            if (_analysisWorld == null) throw new ApiException(ApiException.Unsupported, "calibration needs the analysis.run of a world in this session", "unsupported", null);
            var rec = J.Get(p, "recording") as JsonObject ?? throw ApiException.BadParam("recording", "{path, format?, time?, offset_s?}");
            string path = SafePath(J.ReqStr(rec, "path"), RecordingFormats.Extensions);
            if (!File.Exists(path)) throw ApiException.Missing("file", path);
            var notes = new List<string>();
            var recording = Recorded("recording.path", path, J.Str(rec, "format"), J.StrList(rec, "topics"), notes);

            string timeCol = J.Str(rec, "time") ?? "time";
            double offset = J.Num(rec, "offset_s", -1e6, 1e6) ?? 0;
            if (!(J.Get(p, "channels") is JsonObject map) || map.Count == 0) throw ApiException.BadParam("channels", "{column: channel}");
            var channels = map.ToDictionary(kv => kv.Key, kv => (string?)kv.Value ?? string.Empty, StringComparer.OrdinalIgnoreCase);
            foreach (var kv in channels)
            {
                if (!recording.ContainsKey(kv.Key)) throw ApiException.Missing("column", kv.Key, recording.Keys);
                if (r.Channels.Find(kv.Value) == null) throw ApiException.Missing("channel", kv.Value, r.Channels.Channels.Select(c => c.Name));
            }

            if (!(J.Get(p, "params") is JsonArray pa) || pa.Count == 0) throw ApiException.BadParam("params", "[{target, min, max, start?}]");
            var targets = new List<(string Target, double Min, double Max, double Start)>();
            foreach (var node in pa)
            {
                var o = node as JsonObject ?? throw ApiException.BadParam("params", "{target, min, max, start?}");
                string target = J.ReqStr(o, "target");
                double min = J.ReqNum(o, "min", -1e12, 1e12), max = J.ReqNum(o, "max", -1e12, 1e12);
                if (!(max > min)) throw ApiException.BadParam("params", "max above min for " + target);
                double start = J.Num(o, "start", min, max) ?? (min + max) / 2;
                try
                {
                    ExperimentRunner.Apply(_analysisWorld!.Clone(), target, start.ToString("R", CultureInfo.InvariantCulture));
                }
                catch (ArgumentException ex)
                {
                    throw ApiException.BadParam("params", target + ": " + Told.Of(ex).English);
                }

                targets.Add((target, min, max, start));
            }

            int budget = (int)(J.Num(p, "budget", 4, 500) ?? 40);
            double? seconds = J.Num(p, "seconds", 0.01, 3600);
            var lastRms = new Dictionary<string, double>();
            double[] Residuals(double[] x)
            {
                var w = _analysisWorld!.Clone();
                for (int i = 0; i < x.Length; i++) ExperimentRunner.Apply(w, targets[i].Target, x[i].ToString("R", CultureInfo.InvariantCulture));
                var settings = r.Settings.Clone();
                settings.UncertaintyRuns = 0;
                if (seconds is double s) settings.Duration = s;
                var run = AnalysisRun.Run(w, settings);
                var rows = RecordingComparison.Compare(run.Channels, recording, timeCol, channels, null, offset, 0);
                var res = new List<double>();
                foreach (var row in rows)
                {
                    double range = row.Real.Length > 0 ? row.Real.Max() - row.Real.Min() : 0;
                    if (range <= 0) range = 1;
                    for (int i = 0; i < row.Real.Length; i++) res.Add((row.Simulated[i] - row.Real[i]) / range / Math.Sqrt(Math.Max(1, row.Real.Length)));
                    lastRms[row.Column] = row.Rms;
                }

                return res.ToArray();
            }

            LeastSquares.Result fit;
            try
            {
                fit = LeastSquares.Fit(Residuals, targets.Select(t => t.Start).ToArray(), targets.Select(t => t.Min).ToArray(), targets.Select(t => t.Max).ToArray(), budget, 1e-2);
            }
            catch (ArgumentException ex)
            {
                throw ApiException.BadParam("recording", Told.Of(ex).English);
            }

            Residuals(fit.X);   // the channels' RMS at the result
            var result = new JsonObject
            {
                ["params"] = new JsonArray(targets.Select((t, i) => (JsonNode)new JsonObject
                {
                    ["target"] = t.Target, ["value"] = J.N(fit.X[i]), ["sigma"] = J.N(fit.Sigma[i]), ["min"] = t.Min, ["max"] = t.Max, ["start"] = t.Start
                }).ToArray()),
                ["cost"] = J.N(fit.Cost),
                ["rms"] = new JsonArray(lastRms.Select(kv => (JsonNode)new JsonObject { ["column"] = kv.Key, ["rms"] = J.N(kv.Value) }).ToArray()),
                ["runs"] = fit.Evaluations + 1,
                ["converged"] = fit.Converged,
                ["notes"] = J.Strs(notes),
                ["history"] = new JsonArray(fit.History.Select(h => (JsonNode)new JsonObject { ["x"] = new JsonArray(h.X.Select(v => (JsonNode)J.N(v)!).ToArray()), ["cost"] = J.N(h.Cost) }).ToArray())
            };
            if (J.Str(p, "out") is { } outPath)
            {
                string md = SafePath(outPath, ".md");
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(md))!);
                var sb = new StringBuilder("# Calibration\n\nThe parameters that bring the simulation closest to `" + Path.GetFileName(path) + "` (least squares; ± one standard error).\n\n| Parameter | Value | ± | Range | Start |\n|---|---|---|---|---|\n");
                for (int i = 0; i < targets.Count; i++)
                    sb.Append("| ").Append(targets[i].Target).Append(" | ").Append(fit.X[i].ToString("G6", CultureInfo.InvariantCulture)).Append(" | ").Append(fit.Sigma[i].ToString("G3", CultureInfo.InvariantCulture))
                      .Append(" | ").Append(targets[i].Min.ToString("G4", CultureInfo.InvariantCulture)).Append("–").Append(targets[i].Max.ToString("G4", CultureInfo.InvariantCulture))
                      .Append(" | ").Append(targets[i].Start.ToString("G4", CultureInfo.InvariantCulture)).Append(" |\n");
                sb.Append("\n| Column | RMS after |\n|---|---|\n");
                foreach (var kv in lastRms) sb.Append("| ").Append(kv.Key).Append(" | ").Append(kv.Value.ToString("G4", CultureInfo.InvariantCulture)).Append(" |\n");
                sb.Append("\n").Append(fit.Evaluations + 1).Append(" runs").Append(fit.Converged ? ", converged.\n" : ", budget used up.\n");
                File.WriteAllText(md, sb.ToString());
                result["report"] = md;
            }

            return result;
        }

        // ================================================================ [model-kalibrasyon]

        private JsonNode MaterialCalibrate(JsonObject? p)
        {
            string test = (J.Str(p, "test") ?? string.Empty).ToLowerInvariant();
            if (test != "tensile" && test != "heating" && test != "damping") throw ApiException.BadParam("test", "one of tensile | heating | damping");
            var data = J.Get(p, "data") as JsonObject ?? throw ApiException.BadParam("data", "{path, x, y}");
            string path = SafePath(J.ReqStr(data, "path"), RecordingFormats.Extensions);
            if (!File.Exists(path)) throw ApiException.Missing("file", path);
            var notes = new List<string>();
            var cols = Recorded("data.path", path, J.Str(data, "format"), null, notes);
            string xn = J.ReqStr(data, "x"), yn = J.ReqStr(data, "y");
            if (!cols.TryGetValue(xn, out var xs)) throw ApiException.Missing("column", xn, cols.Keys);
            if (!cols.TryGetValue(yn, out var ys)) throw ApiException.Missing("column", yn, cols.Keys);
            var pts = xs.Zip(ys, (a, b) => (X: a, Y: b)).Where(q => double.IsFinite(q.X) && double.IsFinite(q.Y)).OrderBy(q => q.X).ToList();
            if (pts.Count < 6) throw ApiException.BadParam("data", "at least six points");
            var x = pts.Select(q => q.X).ToArray();
            var y = pts.Select(q => q.Y).ToArray();
            double yRange = Math.Max(1e-300, y.Max() - y.Min());
            var result = new JsonObject { ["test"] = test, ["samples"] = x.Length };
            LeastSquares.Result fit;
            Func<double[], double, double> model;
            string[] names;
            switch (test)
            {
                case "tensile":
                {
                    double unit = (J.Str(p, "stress_unit") ?? "MPa").Trim().ToLowerInvariant() switch
                    {
                        "mpa" or "n/mm2" or "n/mm²" => 1e6, "pa" => 1, "kpa" => 1e3, "gpa" => 1e9, "psi" => 6894.757293168, "ksi" => 6894757.293168,
                        _ => throw ApiException.BadParam("stress_unit", "one of MPa | Pa | kPa | GPa | psi | ksi")   // any other was read as MPa
                    };
                    for (int i = 0; i < y.Length; i++) y[i] *= unit;
                    yRange *= unit;
                    double elong = x[x.Length - 1];
                    // the solver's law (StructuralMaterial): E ε up to Yield / E, then Yield + Hardening (ε − Yield / E)
                    model = (q, e) =>
                    {
                        double E = q[0], Y = q[1], U = q[2], ey = Y / E, H = Math.Max(0, (U - Y) / Math.Max(1e-3, elong - ey));
                        return e <= ey ? E * e : Y + H * (e - ey);
                    };
                    int k = Math.Max(2, x.Length / 10);
                    double e0 = x.Take(k).Zip(y.Take(k), (a, b) => b / Math.Max(1e-12, a)).Where(double.IsFinite).DefaultIfEmpty(1e9).Max();
                    double u0 = y.Max();
                    var lo = new[] { e0 * 0.2, u0 * 0.05, u0 * 0.3 };
                    var hi = new[] { e0 * 5, u0 * 1.5, u0 * 2 };
                    fit = LeastSquares.Fit(q => x.Select((e, i) => (model(q, e) - y[i]) / yRange).ToArray(), new[] { e0, u0 * 0.7, u0 }, lo, hi, 400, 1e-4);
                    names = new[] { "E_pa", "yield_pa", "ultimate_pa" };
                    result["elongation"] = J.N(elong);
                    result["model"] = "bilinear: E·ε up to yield, then yield + (ultimate − yield)/(elongation − yield/E)·(ε − yield/E), as the structural solver";
                    break;
                }
                case "heating":
                {
                    model = (q, t) => q[0] + (q[1] - q[0]) * Math.Exp(-t / Math.Max(1e-9, q[2]));
                    double tEnd = y[y.Length - 1], tStart = y[0], span = Math.Max(1e-9, x[x.Length - 1] - x[0]);
                    double target = tStart + (tEnd - tStart) * (1 - Math.Exp(-1));
                    int ti = Array.FindIndex(y, v => tEnd > tStart ? v >= target : v <= target);
                    double tau0 = ti > 0 ? x[ti] - x[0] : span / 3;
                    double pad = Math.Abs(tEnd - tStart) * 2 + 1;
                    fit = LeastSquares.Fit(q => x.Select((t, i) => (model(q, t - x[0]) - y[i]) / yRange).ToArray(), new[] { tEnd, tStart, tau0 },
                        new[] { Math.Min(tStart, tEnd) - pad, Math.Min(tStart, tEnd) - pad, span * 1e-3 }, new[] { Math.Max(tStart, tEnd) + pad, Math.Max(tStart, tEnd) + pad, span * 100 }, 300, 1e-5);
                    names = new[] { "ambient_c", "start_c", "tau_s" };
                    result["model"] = "lumped: T(t) = ambient + (start − ambient)·e^(−t/τ); with mass, area and specific heat, h = m·c / (A·τ)";
                    if (J.Num(p, "mass_kg", 0, 1e6) is double m && J.Num(p, "area_m2", 0, 1e6) is double a && J.Num(p, "specific_heat", 0, 1e6) is double c)
                        result["h_w_m2k"] = J.N(m * c / (a * fit.X[2]));
                    break;
                }
                default:
                {
                    model = (q, t) => q[0] * Math.Exp(-q[1] * q[2] * t) * Math.Cos(q[2] * Math.Sqrt(Math.Max(0, 1 - q[1] * q[1])) * t + q[3]) + q[4];
                    double mean = y.Average();
                    var crossings = new List<double>();
                    for (int i = 1; i < y.Length; i++)
                        if ((y[i - 1] - mean) * (y[i] - mean) < 0) crossings.Add(x[i - 1] + (x[i] - x[i - 1]) * (mean - y[i - 1]) / (y[i] - y[i - 1]));
                    double period = crossings.Count >= 3 ? 2 * (crossings[crossings.Count - 1] - crossings[0]) / (crossings.Count - 1) : (x[x.Length - 1] - x[0]) / 2;
                    double w0 = 2 * Math.PI / period;
                    double amp = Math.Max(Math.Abs(y[0] - mean), (y.Max() - y.Min()) / 2);
                    var peaks = new List<double>();
                    for (int i = 1; i + 1 < y.Length; i++)
                        if (y[i] - mean > 0 && y[i] >= y[i - 1] && y[i] > y[i + 1]) peaks.Add(y[i] - mean);
                    double zeta0 = peaks.Count >= 2 && peaks[peaks.Count - 1] > 0 ? Math.Log(peaks[0] / peaks[peaks.Count - 1]) / (peaks.Count - 1) / (2 * Math.PI) : 0.05;
                    zeta0 = Math.Max(1e-4, Math.Min(0.9, zeta0));
                    double phi0 = Math.Acos(Math.Max(-1, Math.Min(1, (y[0] - mean) / Math.Max(1e-300, amp))));
                    if (y.Length > 1 && y[1] > y[0]) phi0 = -phi0;
                    var t0 = x[0];
                    fit = LeastSquares.Fit(q => x.Select((t, i) => (model(q, t - t0) - y[i]) / yRange).ToArray(), new[] { amp, zeta0, w0, phi0, mean },
                        new[] { amp * 0.2, 0, w0 * 0.5, -Math.PI * 2, mean - amp }, new[] { amp * 5, 0.99, w0 * 2, Math.PI * 2, mean + amp }, 600, 1e-5);
                    names = new[] { "amplitude", "zeta", "omega_rad_s", "phase_rad", "offset" };
                    result["frequency_hz"] = J.N(fit.X[2] / (2 * Math.PI));
                    result["model"] = "damped: A·e^(−ζωt)·cos(ω√(1−ζ²)·t + φ) + offset";
                    break;
                }
            }

            var pobj = new JsonObject();
            var sobj = new JsonObject();
            for (int i = 0; i < names.Length; i++)
            {
                pobj[names[i]] = J.N(fit.X[i]);
                sobj[names[i]] = J.N(fit.Sigma[i]);
            }

            result["params"] = pobj;
            result["sigma"] = sobj;
            result["rms"] = J.N(Math.Sqrt(fit.Cost / x.Length) * yRange);
            result["converged"] = fit.Converged;
            result["notes"] = J.Strs(notes);
            return result;
        }
    }
}
