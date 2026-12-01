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
            Add("experiment.run", "{spec: {name, duration, sample_interval, repeats, seed, tolerances, firmware, factors:[{target, values[] | from, to, steps}], metrics:[{name, source, reduce, accept, theory}]} | file, out?} → {passed, runs_accepted, combinations[], runs[]}", RunExperiment);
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
                    throw ApiException.BadParam("file", "not an experiment: " + ex.Message);
                }

                specDir = Path.GetDirectoryName(full);
            }
            else throw ApiException.BadParam("spec", "an experiment {name, duration, repeats, factors, metrics} or file: a saved one (.json)");

            WorldDocument world;
            if (spec.WorldFile is { Length: > 0 } wf)
            {
                string path = SafePath(specDir != null && !Path.IsPathRooted(wf) ? Path.Combine(specDir, wf) : wf, ".rwworld", ".json");
                if (!File.Exists(path)) throw ApiException.Missing("world_file", wf);
                world = WorldDocument.Load(path);
                spec.WorldFile = path;
            }
            else if (R is WorldRunner w)
            {
                world = WorldDocument.FromJsonStrict(w.World.ToJson());   // the world as placed: every run starts from it
            }
            else throw new ApiException(ApiException.Unsupported, "experiment.run needs a world: world.load one, or give the spec a world_file", "unsupported", null);

            string? outFolder = J.Str(p, "out") is { } o ? SafePath(o) : null;
            using var cancel = new CancellationTokenSource();
            _stepping = true;   // sim.cancel stops it between steps, and sim.status says how far it is
            ExperimentResult result;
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
                result = ExperimentRunner.Run(spec, world, new StatusProgress(this), cancel.Token);
            }
            catch (ExperimentSpecException ex)
            {
                throw ApiException.BadParam("spec", string.Join(" ", ex.Problems));
            }
            catch (OperationCanceledException)
            {
                return new JsonObject { ["name"] = spec.Name, ["cancelled"] = true };
            }
            finally
            {
                _stepping = false;
                _cancelStep = false;
                _stepStatus = null;
            }

            _experiment = result;
            _experimentWorld = world.Title;
            var files = outFolder != null ? result.Save(outFolder, world.Title) : null;
            return ExperimentJson(result, world.Title, files);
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
            try
            {
                return ExperimentSpec.FromJson(copy.ToJsonString());
            }
            catch (JsonException ex)
            {
                throw ApiException.BadParam("spec", ex.Message);
            }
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
        internal static JsonObject ExperimentJson(ExperimentResult r, string world, IReadOnlyList<string>? files)
        {
            var spec = r.Spec;
            var criteria = spec.Metrics.Select(m => string.IsNullOrWhiteSpace(m.Accept) ? null : AcceptCriterion.Parse(m.Accept!)).ToList();
            JsonObject Levels(string[] levels) => Keyed(r.Factors.Select((f, k) => (f, (JsonNode?)(k < levels.Length ? levels[k] : null))));

            var combos = new JsonArray();
            for (int c = 0; c < r.Combinations.Count; c++)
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

            return new JsonObject
            {
                ["name"] = spec.Name,
                ["world"] = world,
                ["made_with"] = spec.MadeWith,
                ["took_s"] = J.N(r.Elapsed.TotalSeconds),
                ["runs_total"] = r.Runs.Count,
                ["runs_failed"] = r.Runs.Count(x => x.Error.Length > 0),
                ["runs_accepted"] = r.HasCriteria ? r.AcceptedRuns : null,
                ["passed"] = r.HasCriteria ? r.AcceptedRuns == r.Runs.Count : null,
                ["combinations"] = combos,
                ["runs"] = all,
                ["files"] = files != null ? J.Strs(files) : null,
            };
        }
    }
}
