using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [api-deney] A designed experiment through the API, as the headless --experiment command runs it: the loaded world (or
    /// the spec's own world file) run for every combination of the factors with its seeded repeats, every metric reduced per
    /// run and judged by its criterion. The result comes back as JSON, the folder of tables (runs.csv, summary.csv, report.md,
    /// experiment.json) is written when asked, and the last one goes into analysis.export's report, its verdict beside the
    /// replay's video: an agent runs the whole experiment and its report without the app.
    /// </summary>
    public sealed partial class ApiSession
    {
        private ExperimentResult? _experiment;
        private string _experimentWorld = string.Empty;

        private void AddExperimentMethods()
        {
            Add("experiment.run", "{spec: {name, duration, sample_interval, repeats, seed, tolerances, firmware, sampling?: grid|random|latin, samples?, parallel?, batch?, from_checkpoint? (every run from that checkpoint, factors actuator.NAME.MODE), stop_when? (a run ends when it is met, as sim.run_until's until), factors:[{target, values[] | from, to, steps, distribution?: uniform|log|normal | nominal, tolerance | tolerance_percent}], metrics:[{name, source, reduce, accept, theory}], …} | file, out?} → {name, passed, runs_total, runs_accepted, runs_failed, combinations[], campaign[]?, runs[], sampling, throughput, took_s, files, world, made_with, provenance}", RunExperiment);
            Add("project.diff", "{a, b} (.rwproj | .rwworld) → {same, changes:[{kind, subject, detail}]} — what changed between two versions", p =>
            {
                string a = SafePath(J.ReqStr(p, "a"), ".rwproj", ".rwpkg", WorldDocument.Extension), b = SafePath(J.ReqStr(p, "b"), ".rwproj", ".rwpkg", WorldDocument.Extension);
                foreach (var (path, key) in new[] { (a, "a"), (b, "b") })
                    if (!File.Exists(path)) throw ApiException.Missing("file", path);
                List<Formats.ProjectChange> changes;
                try
                {
                    changes = Formats.ProjectDiff.Compare(a, b, _host.Library);
                }
                catch (ArgumentException ex)
                {
                    throw ApiException.BadParam("b", Told.Of(ex).English);
                }

                return new JsonObject
                {
                    ["same"] = changes.Count == 0,
                    ["changes"] = new JsonArray(changes.Select(c => (JsonNode)new JsonObject { ["kind"] = c.Kind, ["subject"] = c.Subject, ["detail"] = c.Detail }).ToArray()),
                };
            });
            Add("experiment.optimize", "{spec: {name, duration, sample_interval, repeats=1, seed, firmware, metrics:[{name, source, reduce, accept}], variables:[{target, min, max, integer?, start? | choices[]}], objective: {metric, goal: min|max|target, target?} | objectives[], budget=40, method: cmaes|bayes|nsga2|random, population?, robust?: {runs=8, tolerances: {target: tolerance}, reduce, k}, fidelity?: {duration, keep=0.5}, …} | file, out?} → {best, history[], pareto[], trials[]}", OptimizeExperiment);
        }

        /// <summary>
        /// [ai-optimizasyon] The best design values by an objective, within bounds and the metrics' criteria: every trial run as
        /// an experiment runs it (Automation/ExperimentOptimizer, CMA-ES); trials.csv, optimize.json and report.md when asked.
        /// </summary>
        private JsonNode OptimizeExperiment(JsonObject? p)
        {
            OptimizeSpec spec;
            string? specDir = null;
            try
            {
                if (J.Get(p, "spec") is JsonObject inline)
                {
                    CheckSpec(inline, typeof(OptimizeSpec), "spec");
                    spec = OptimizeSpec.FromJson(Camelised(inline));
                }
                else if (J.Str(p, "file") is { } file)
                {
                    string full = SafePath(file, ".json");
                    if (!File.Exists(full)) throw ApiException.Missing("file", file);
                    spec = OptimizeSpec.FromJson(File.ReadAllText(full));
                    specDir = Path.GetDirectoryName(full);
                }
                else throw ApiException.BadParam("spec", "an optimization {variables, metrics, objective, budget} or file: a saved one (.json)");
            }
            catch (JsonException ex)
            {
                throw ApiException.BadParam("spec", "not an optimization: " + Told.Of(ex).English);
            }

            var world = ExperimentWorld(spec.WorldFile, specDir, "experiment.optimize", out string? worldPath);
            if (worldPath != null) spec.WorldFile = worldPath;
            string? outFolder = J.Str(p, "out") is { } o ? SafePath(o) : null;
            OptimizeResult result;
            try
            {
                result = Cancellable(token => ExperimentOptimizer.Run(spec, world, new StatusProgress(this), token));
            }
            catch (ExperimentSpecException ex)
            {
                throw ApiException.BadParam("spec", ex.English.Replace('\n', ' '));
            }
            catch (OperationCanceledException)
            {
                return new JsonObject { ["name"] = spec.Name, ["cancelled"] = true };
            }

            var files = outFolder != null ? result.Save(outFolder, world.Title) : null;
            return OptimizeJson(result, world.Title, files);
        }

        /// <summary>The world an experiment or an optimization runs on: its spec's own file, or the loaded world as placed.</summary>
        private WorldDocument ExperimentWorld(string? worldFile, string? specDir, string method, out string? path)
        {
            path = null;
            if (worldFile is { Length: > 0 } wf)
            {
                path = SafePath(specDir != null && !Path.IsPathRooted(wf) ? Path.Combine(specDir, wf) : wf, ".rwworld", ".json");
                if (!File.Exists(path)) throw ApiException.Missing("world_file", wf);
                var world = WorldDocument.Load(path);
                world.Workspace = _host.Workspace;   // [calisma-klasoru]
                return world;
            }

            if (R is WorldRunner w) return w.World.Clone();   // the world as placed: every run starts from it
            throw new ApiException(ApiException.Unsupported, method + " needs a world: world.load one, or give the spec a world_file", "unsupported", null);
        }

        /// <summary>Long work that sim.cancel stops between its runs, sim.status following how far it is.</summary>
        private T Cancellable<T>(Func<CancellationToken, T> work)
        {
            using var cancel = new CancellationTokenSource();
            _stepping = true;
            try
            {
                using var poll = new Timer(_ =>
                {
                    try
                    {
                        if (_cancelStep) cancel.Cancel();
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                }, null, 100, 100);
                return work(cancel.Token);
            }
            finally
            {
                _stepping = false;
                _cancelStep = false;
                _stepStatus = null;
            }
        }

        /// <summary>An optimization's result: the best design, the best objective by generation, the Pareto front and every trial.</summary>
        internal static JsonObject OptimizeJson(OptimizeResult r, string world, IReadOnlyList<string>? files)
        {
            var spec = r.Spec;
            JsonObject Levels(double[] x) => Keyed(spec.Variables.Select((v, i) => (v.Target, v.Choices.Count > 0 && i < x.Length && x[i] >= 0 && x[i] < v.Choices.Count
                ? (JsonNode?)v.Choices[(int)x[i]] : (JsonNode?)J.Exact(i < x.Length ? x[i] : double.NaN))));
            JsonObject Values(double[] x) => Keyed(r.Metrics.Select((m, i) => (m, J.N(i < x.Length ? x[i] : double.NaN))));
            JsonObject Trial(OptimizeResult.Trial t) => new JsonObject
            {
                ["trial"] = t.Index, ["generation"] = t.Generation, ["levels"] = Levels(t.X), ["values"] = Values(t.Values),
                ["objective"] = J.N(t.Objectives.Length > 0 ? t.Objectives[0] : double.NaN), ["objectives"] = new JsonArray(t.Objectives.Select(o => J.N(o)).ToArray()),
                ["feasible"] = t.Feasible, ["fidelity"] = t.Fidelity,
                ["violation"] = t.Violation > 0 ? J.N(t.Violation) : null, ["missed"] = t.Missed.Length > 0 ? t.Missed : null, ["error"] = t.Error.Length > 0 ? t.Error : null,
            };

            return new JsonObject
            {
                ["name"] = spec.Name,
                ["world"] = world,
                ["made_with"] = spec.MadeWith,
                ["method"] = spec.Method,
                ["took_s"] = J.N(r.Elapsed.TotalSeconds),
                ["trials_total"] = r.Trials.Count,
                ["generations"] = r.Generations,
                ["converged"] = r.Converged,
                ["stop"] = r.Stop,
                ["best"] = r.Best != null ? Trial(r.Best) : null,
                ["history"] = new JsonArray(r.History.Select(h => J.N(h)).ToArray()),
                ["pareto"] = new JsonArray(r.Pareto.Select(t => (JsonNode)Trial(t)).ToArray()),
                ["sensitivity"] = new JsonArray(r.Sensitivity.Select(x => (JsonNode)new JsonObject { ["variable"] = x.Variable, ["objective"] = x.Objective, ["spearman"] = J.N(x.Rho) }).ToArray()),
                ["trials"] = new JsonArray(r.Trials.Select(t => (JsonNode)Trial(t)).ToArray()),
                ["files"] = files != null ? J.Strs(files) : null,
            };
        }

        private JsonNode RunExperiment(JsonObject? p)
        {
            ExperimentSpec spec;
            string? specDir = null;
            if (J.Get(p, "spec") is JsonObject inline)
            {
                spec = ParseSpec(inline);
            }
            else if (J.Str(p, "file") is { } file)
            {
                string full = SafePath(file, ".json");
                if (!File.Exists(full)) throw ApiException.Missing("file", file);
                try
                {
                    spec = ExperimentSpec.FromJson(File.ReadAllText(full));
                }
                catch (JsonException ex)
                {
                    throw ApiException.BadParam("file", "not an experiment: " + Told.Of(ex).English);
                }

                specDir = Path.GetDirectoryName(full);
            }
            else throw ApiException.BadParam("spec", "an experiment {name, duration, repeats, factors, metrics} or file: a saved one (.json)");

            return RunExperimentSpec(spec, specDir, J.Str(p, "out") is { } o ? SafePath(o) : null, "experiment.run");
        }

        /// <summary>An experiment run from its spec: the world from its file or the session's, the provenance recorded with it.</summary>
        private JsonNode RunExperimentSpec(ExperimentSpec spec, string? specDir, string? outFolder, string method)
        {
            ExperimentRunner.Branch? branch = null;
            WorldDocument world;
            JsonObject? from = null;
            if (spec.FromCheckpoint is { } cid)
            {
                // [gercek-checkpoint] every run from its own copy of the checkpoint's state
                if (!_checkpoints.TryGetValue(cid, out var c)) throw ApiException.Missing("checkpoint", cid, _checkpoints.Keys);
                if (c.State?.Runner is not WorldRunner kept)
                    throw new ApiException(ApiException.Unsupported, "Checkpoint '" + cid + "' " + (c.State == null ? "keeps its calls, not its state (" + c.ReplayReason + ")" : "is not a world's run") + ": runs cannot start from it", "checkpoint_replayed", "spec.from_checkpoint");
                var shared = SharedWithRun();
                branch = new ExperimentRunner.Branch(() => StateCopy.Copy(kept, shared, out _));
                world = kept.World;
                spec.WorldFile = null;
                spec.Repeats = 1;   // every repeat would be the same run: the random generators are part of the state
                from = new JsonObject { ["id"] = cid, ["time"] = J.N(c.Time), ["hash"] = c.Hash };
            }
            else
            {
                world = ExperimentWorld(spec.WorldFile, specDir, method, out string? worldPath);
                if (worldPath != null) spec.WorldFile = worldPath;
            }

            spec.Provenance = null;
            var provenance = Provenance.Make("experiment", world, spec.Seed, JsonNode.Parse(spec.ToJson()));   // [bilimsel-iz] the spec as run
            ExperimentResult result;
            try
            {
                result = Cancellable(token => ExperimentRunner.Run(spec, world, new StatusProgress(this), token, new ExperimentControl { KeepFinished = true }, branch));   // sim.cancel stops it between steps
            }
            catch (ExperimentSpecException ex)
            {
                throw ApiException.BadParam("spec", ex.English.Replace('\n', ' '));
            }
            catch (OperationCanceledException)
            {
                return new JsonObject { ["name"] = spec.Name, ["cancelled"] = true };
            }

            _experiment = result;
            _experimentWorld = world.Title;
            provenance["took_s"] = J.N(result.Elapsed.TotalSeconds);
            provenance["results_sha256"] = ResultsHash(result);
            spec.Provenance = provenance;   // written with experiment.json, report.md and junit.xml
            Remember(provenance);
            KeepExperiment((string)provenance["run_id"]!, result, world);   // [deney-teshis]
            _runSpecs[(string)provenance["run_id"]!] = ExperimentSpec.FromJson(spec.ToJson());
            var files = outFolder != null ? result.Save(outFolder, world.Title) : null;
            var json = ExperimentJson(result, world.Title, files);
            json["provenance"] = provenance.DeepClone();
            if (result.Stopped) json["cancelled"] = true;   // [deney-durdur] with the runs it had made
            if (from != null) json["from_checkpoint"] = from;
            return json;
        }

        /// <summary>sim.status's progress while the runs go: how many of them are done.</summary>
        private sealed class StatusProgress : IProgress<(int Done, int Total)>
        {
            private readonly ApiSession _session;

            public StatusProgress(ApiSession session) => _session = session;

            public void Report((int Done, int Total) value) =>
                _session._stepStatus = new JsonObject { ["experiment"] = new JsonObject { ["done"] = value.Done, ["total"] = value.Total } }.ToJsonString();
        }

        /// <summary>
        /// A spec as a client writes it: snake_case keys as the API's ("sample_interval") or the file's camelCase, a factor's
        /// levels as numbers or text.
        /// </summary>
        private static ExperimentSpec ParseSpec(JsonObject spec)
        {
            CheckSpec(spec, typeof(ExperimentSpec), "spec");
            try
            {
                return ExperimentSpec.FromJson(Camelised(spec));
            }
            catch (JsonException ex)
            {
                throw ApiException.BadParam("spec", Told.Of(ex).English);
            }
        }

        /// <summary>A spec's JSON with the file's camelCase keys, its factors' levels as text.</summary>
        private static string Camelised(JsonObject spec)
        {
            var copy = JsonNode.Parse(spec.ToJsonString())!;
            void Camel(JsonNode? n)
            {
                if (n is JsonArray a)
                {
                    foreach (var x in a) Camel(x);
                    return;
                }

                if (n is not JsonObject obj) return;
                foreach (var key in obj.Select(kv => kv.Key).ToList())
                {
                    var value = obj[key];
                    Camel(value);
                    string camel = CamelKey(key);
                    if (camel == "values" && value is JsonArray levels)
                    {
                        // a factor's levels are text in the spec ("12", "PLA"); a number is its text
                        var texts = new JsonArray(levels.Select(l => (JsonNode?)JsonValue.Create(l is JsonValue v && v.TryGetValue(out double d)
                            ? d.ToString("R", System.Globalization.CultureInfo.InvariantCulture) : l?.ToString())).ToArray());
                        obj.Remove(key);
                        obj[camel] = texts;
                        continue;
                    }

                    if (camel == key) continue;
                    obj.Remove(key);
                    obj[camel] = value;
                }
            }

            Camel(copy);
            return copy.ToJsonString();
        }

        private static string CamelKey(string key)
        {
            var parts = key.Split(new[] { '_' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return key;
            var sb = new StringBuilder(char.ToLowerInvariant(parts[0][0]) + parts[0].Substring(1));
            for (int i = 1; i < parts.Length; i++) sb.Append(char.ToUpperInvariant(parts[i][0])).Append(parts[i].Substring(1));
            return sb.ToString();
        }

        /// <summary>An object of named values; a name given twice (one factor set two ways) gets " (2)".</summary>
        private static JsonObject Keyed(IEnumerable<(string Key, JsonNode? Value)> items)
        {
            var o = new JsonObject();
            foreach (var (k, v) in items)
            {
                string key = k;
                for (int n = 2; o.ContainsKey(key); n++) key = k + " (" + n + ")";
                o[key] = v;
            }

            return o;
        }

        /// <summary>An experiment's result: the verdict, each combination's statistics per metric, and every run.</summary>
        /// <summary>
        /// [gpu-toplu-deney] How fast the runs went: runs a second, the cores, the runs' own time summed, and the speed-up over
        /// running them one after another on one core (that sum over the wall time).
        /// </summary>
        internal static JsonObject Throughput(ExperimentResult r)
        {
            double wall = Math.Max(1e-9, r.Elapsed.TotalSeconds), own = r.Runs.Sum(x => x.Seconds);
            return new JsonObject
            {
                ["batch"] = r.Spec.Batch, ["cores"] = r.Cores, ["wall_s"] = J.N(wall), ["runs_s"] = J.N(own),
                ["runs_per_s"] = J.N(r.Runs.Count / wall), ["speedup"] = J.N(own / wall),
                ["mean_run_s"] = r.Runs.Count > 0 ? J.N(own / r.Runs.Count) : null
            };
        }

        internal static JsonObject ExperimentJson(ExperimentResult r, string world, IReadOnlyList<string>? files)
        {
            var spec = r.Spec;
            var criteria = spec.Metrics.Select(m => string.IsNullOrWhiteSpace(m.Accept) ? null : AcceptCriterion.Parse(m.Accept!)).ToList();
            JsonObject Levels(string[] levels) => Keyed(r.Factors.Select((f, k) => (f, (JsonNode?)(k < levels.Length ? levels[k] : null))));

            var combos = new JsonArray();
            bool sampled = ExperimentSampling.Sampled(spec);
            for (int c = 0; c < (sampled ? 0 : r.Combinations.Count); c++)   // [d20-21] a campaign's samples are its runs
            {
                var runs = r.Runs.Where(x => x.Combination == c).ToList();
                var metrics = new JsonArray();
                for (int m = 0; m < r.Metrics.Count; m++)
                {
                    var s = r.StatOf(c, m);
                    int mi = m;
                    metrics.Add(new JsonObject
                    {
                        ["name"] = r.Metrics[m], ["source"] = spec.Metrics[m].Source, ["reduce"] = spec.Metrics[m].Reduce,
                        ["accept"] = criteria[m]?.Text,
                        ["n"] = s.N, ["mean"] = J.N(s.Mean), ["sd"] = J.N(s.Sd),
                        ["ci95_low"] = s.N > 1 ? J.N(s.Mean - s.Ci95) : null, ["ci95_high"] = s.N > 1 ? J.N(s.Mean + s.Ci95) : null,
                        ["min"] = J.N(s.Min), ["max"] = J.N(s.Max),
                        ["theory"] = spec.Metrics[m].Theory is double th ? J.N(th) : null,
                        ["difference"] = spec.Metrics[m].Theory != null ? J.N(r.TheoryDifference(c, m)) : null,   // (mean − theory) / |theory|
                        ["passed"] = criteria[m] is { } k ? runs.Count(x => x.Error.Length == 0 && k.Holds(x.Values[mi])) : null,
                    });
                }

                combos.Add(new JsonObject
                {
                    ["levels"] = Levels(r.Combinations[c]), ["runs"] = runs.Count,
                    ["accepted"] = r.HasCriteria ? runs.Count(x => x.Accepted == true) : null, ["metrics"] = metrics,
                });
            }

            var all = new JsonArray(r.Runs.Select(x => (JsonNode)new JsonObject
            {
                ["combination"] = x.Combination + 1, ["seed"] = x.Seed, ["levels"] = Levels(x.Levels),
                ["values"] = Keyed(r.Metrics.Select((m, k) => (m, J.N(k < x.Values.Length ? x.Values[k] : double.NaN)))),
                ["accepted"] = x.Accepted, ["missed"] = x.Missed.Length > 0 ? x.Missed : null, ["error"] = x.Error.Length > 0 ? x.Error : null,
            }).ToArray());

            var json = new JsonObject
            {
                ["name"] = spec.Name,
                ["world"] = world,
                ["made_with"] = spec.MadeWith,
                ["took_s"] = J.N(r.Elapsed.TotalSeconds),
                ["throughput"] = Throughput(r),
                ["runs_total"] = r.Runs.Count,
                ["runs_failed"] = r.Runs.Count(x => x.Error.Length > 0),
                ["runs_accepted"] = r.HasCriteria ? r.AcceptedRuns : null,
                ["passed"] = !r.HasCriteria || (r.Stopped && r.AcceptedRuns == r.Runs.Count) ? null : r.AcceptedRuns == r.Runs.Count,   // stopped with none missed: not known
                ["combinations"] = combos,
                ["sampling"] = sampled ? spec.Sampling.ToLowerInvariant() : null,
                // [d20-21] what the campaign's runs say together: each metric's spread and the factors it follows
                ["campaign"] = sampled ? new JsonArray(r.Metrics.Select((name, m) =>
                {
                    var sp = ExperimentSampling.Spread(r, m);
                    return (JsonNode)new JsonObject
                    {
                        ["metric"] = name, ["n"] = sp.N, ["mean"] = J.N(sp.Mean), ["sd"] = J.N(sp.Sd), ["min"] = J.N(sp.Min), ["p5"] = J.N(sp.P5),
                        ["median"] = J.N(sp.P50), ["p95"] = J.N(sp.P95), ["max"] = J.N(sp.Max),
                        ["rho"] = Keyed(r.Factors.Select((f, k) => (f, J.N(k < sp.Rho.Length ? sp.Rho[k] : double.NaN)))),
                    };
                }).ToArray()) : null,
                ["runs"] = all,
                ["files"] = files != null ? J.Strs(files) : null,
            };
            if (r.Stopped)
            {
                json["stopped"] = true;   // [deney-durdur]
                json["planned"] = r.Planned;
            }

            return json;
        }
    }
}
