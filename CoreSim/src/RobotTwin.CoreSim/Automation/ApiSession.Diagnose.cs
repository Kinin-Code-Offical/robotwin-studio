using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Reports;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [deney-teshis] Why an experiment failed: the runs that missed their criteria, the factor that tells failing from
    /// passing best (Spearman's rank correlation of its level with failing; for levels that are not numbers, each level's
    /// failure rate), and one failed run recorded again beside a passing one (the same seed when there is one): the first
    /// moment a channel went apart and the failed run's happenings the passing one did not have, ranked as suspects. A
    /// suspect is evidence, not a proven cause.
    /// </summary>
    public sealed partial class ApiSession
    {
        private readonly Dictionary<string, (ExperimentResult Result, string World)> _experimentRuns = new Dictionary<string, (ExperimentResult, string)>(StringComparer.OrdinalIgnoreCase);

        private void AddDiagnoseMethods()
        {
            Add("experiment.result", "{run_id? (default: the last experiment)} → the experiment's result as experiment.run gave it, with its provenance — for comparing two experiments", p =>
            {
                string? id = J.Str(p, "run_id") ?? _experimentRuns.Keys.LastOrDefault();
                if (id == null) throw new ApiException(ApiException.NotLoaded, "no experiment yet: experiment.run first", "unknown_experiment");
                if (!_experimentRuns.TryGetValue(id, out var kept)) throw ApiException.Missing("experiment", id, _experimentRuns.Keys);
                var json = ExperimentJson(kept.Result, kept.Result.Spec.Provenance?["world"]?["title"]?.GetValue<string>() ?? string.Empty, null);
                json["provenance"] = kept.Result.Spec.Provenance?.DeepClone();
                return json;
            });
            Add("experiment.diagnose", "{run_id? (default: the last experiment), seconds? (the replays' length, default the experiment's duration)} → {failed[], factors[], failed_run, reference_run, first_deviation, suspects[{cause, objects, time, confidence: high|medium|low, evidence[]}]}", Diagnose);
        }

        private void KeepExperiment(string runId, ExperimentResult result, WorldDocument world) => _experimentRuns[runId] = (result, world.ToJson());

        private JsonNode Diagnose(JsonObject? p)
        {
            string? id = J.Str(p, "run_id") ?? _experimentRuns.Keys.LastOrDefault(k => string.Equals(k, _lastRun, StringComparison.OrdinalIgnoreCase)) ?? _experimentRuns.Keys.LastOrDefault();
            if (id == null) throw new ApiException(ApiException.NotLoaded, "no experiment yet: experiment.run first", "unknown_experiment");
            if (!_experimentRuns.TryGetValue(id, out var kept)) throw ApiException.Missing("experiment", id, _experimentRuns.Keys);
            var (r, worldJson) = kept;
            var spec = r.Spec;
            double seconds = J.Num(p, "seconds", 0.01, 600) ?? spec.Duration;

            JsonObject Levels(string[] levels)
            {
                var o = new JsonObject();
                for (int k = 0; k < r.Factors.Count && k < levels.Length; k++) o[r.Factors[k]] = levels[k];
                return o;
            }

            JsonObject RunRef(ExperimentResult.Run x) => new JsonObject { ["combination"] = x.Combination + 1, ["seed"] = x.Seed, ["levels"] = Levels(x.Levels) };

            bool Failed(ExperimentResult.Run x) => x.Error.Length > 0 || x.Accepted == false;
            var failed = r.Runs.Where(Failed).ToList();
            var result = new JsonObject
            {
                ["run_id"] = id,
                ["failed"] = new JsonArray(failed.Select(x =>
                {
                    var o = RunRef(x);
                    if (x.Missed.Length > 0) o["missed"] = x.Missed;
                    if (x.Error.Length > 0) o["error"] = x.Error;
                    return (JsonNode)o;
                }).ToArray()),
            };
            if (failed.Count == 0)
            {
                result["factors"] = new JsonArray();
                result["first_deviation"] = null;
                result["suspects"] = new JsonArray();
                return result;   // nothing failed: not an error
            }

            // which factor tells failing from passing
            var factors = new List<(JsonObject O, double Strength)>();
            var y = r.Runs.Select(x => Failed(x) ? 1.0 : 0.0).ToList();
            for (int f = 0; f < r.Factors.Count; f++)
            {
                var levels = r.Runs.Select(x => f < x.Levels.Length ? x.Levels[f] : string.Empty).ToList();
                var numbers = levels.Select(l => double.TryParse(l, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : double.NaN).ToList();
                var rates = levels.Distinct(StringComparer.Ordinal).Select(l =>
                {
                    var at = r.Runs.Where((x, i) => levels[i] == l).ToList();
                    return (Level: l, Rate: at.Count(Failed) / (double)at.Count);
                }).ToList();
                var o = new JsonObject
                {
                    ["factor"] = r.Factors[f],
                    ["failure_rate"] = new JsonObject(rates.Select(x => new KeyValuePair<string, JsonNode?>(x.Level, J.N(x.Rate)))),
                };
                double strength = rates.Count > 1 ? rates.Max(x => x.Rate) - rates.Min(x => x.Rate) : 0;
                if (numbers.All(double.IsFinite))
                {
                    double rho = Diagnosis.RankCorrelation(numbers, y);
                    o["rank_correlation"] = J.N(rho);   // + : failing as the level grows
                    if (double.IsFinite(rho)) strength = Math.Max(strength, Math.Abs(rho));
                }

                o["strength"] = J.N(strength);
                factors.Add((o, strength));
            }

            result["factors"] = new JsonArray(factors.OrderByDescending(x => x.Strength).Select(x => (JsonNode)x.O).ToArray());

            // one failed run recorded again beside a passing one
            var bad = failed.FirstOrDefault(x => x.Error.Length == 0) ?? failed[0];
            var good = r.Runs.Where(x => !Failed(x)).OrderBy(x => x.Seed == bad.Seed ? 0 : 1).FirstOrDefault();
            AnalysisResult Replay(ExperimentResult.Run x)
            {
                var w = WorldDocument.FromJson(worldJson);
                for (int f = 0; f < spec.Factors.Count && f < x.Levels.Length; f++) ExperimentRunner.Apply(w, spec.Factors[f].Target, x.Levels[f]);
                var settings = new AnalysisSettings
                {
                    Preset = AnalysisPreset.Custom, Duration = seconds, OutputRate = 200, Accuracy = AccuracyPreset.Standard,
                    Seed = x.Seed, Firmware = spec.Firmware,
                };
                return AnalysisRun.Run(w, settings, null, CancellationToken.None, null);
            }

            var badRun = Replay(bad);
            var goodRun = good != null ? Replay(good) : null;
            var deviation = Diagnosis.FirstDeviation(badRun.Channels, goodRun?.Channels);
            result["failed_run"] = RunRef(bad);
            result["reference_run"] = good != null ? RunRef(good) : null;
            result["first_deviation"] = deviation == null ? null : new JsonObject
            {
                ["channel"] = deviation.Channel, ["unit"] = deviation.Unit, ["time"] = J.N(deviation.Time),
                ["failed"] = J.N(deviation.Failed), ["reference"] = J.N(deviation.Reference), ["from_start"] = deviation.FromStart,
            };
            result["suspects"] = new JsonArray(Diagnosis.Suspects(badRun, goodRun, deviation).Select(s => (JsonNode)new JsonObject
            {
                ["cause"] = s.Cause, ["objects"] = J.Strs(s.Objects), ["time"] = J.N(s.Time), ["confidence"] = s.Confidence, ["evidence"] = J.Strs(s.Evidence),
            }).ToArray());
            if (good == null) result["note"] = "no run passed: the failed run's happenings are listed without a run to compare with";
            return result;
        }
    }
}
