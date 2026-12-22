using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [kaynak-yonetimi] Experiments in the background, side by side: each with its budget (cores, memory, seconds), paused,
    /// resumed or cancelled between its runs, its runs' results readable as they come, and how long it will take estimated
    /// before it starts from one run of it. A finished one is kept as experiment.run keeps one (its run id, its diagnosis).
    /// </summary>
    public sealed partial class ApiSession
    {
        private sealed class PoolEntry
        {
            public string Id = string.Empty;
            public ExperimentSpec Spec = new ExperimentSpec();
            public ExperimentControl Control = new ExperimentControl();
            public CancellationTokenSource Cancel = new CancellationTokenSource();
            public Stopwatch Watch = Stopwatch.StartNew();
            public Task? Work;
            public int Total, Done, Passed, Failed;
            public string State = "running";
            public string Error = string.Empty;
            public JsonObject? Result;
            public double? Seconds;
        }

        private readonly Dictionary<string, PoolEntry> _pool = new Dictionary<string, PoolEntry>(StringComparer.OrdinalIgnoreCase);
        private readonly object _poolGate = new object();

        /// <summary>[kaynak-yonetimi] The session's runs kept for experiments started with cache: true.</summary>
        private readonly ExperimentRunCache _runCache = new ExperimentRunCache();

        private void AddPoolMethods()
        {
            Add("experiment.start", "{spec: {…} (as experiment.run), budget?: {cores, memory_mb, seconds}, cache?=false, checkpoint?: path, resume?: path} → {experiment_id, total, state, resumed} — an experiment in the background: experiment.status follows it, pause / resume / cancel steer it; cache gives a run done before with the same world, definition, levels and seed again; checkpoint writes each run as it ends, resume skips the runs a checkpoint has", ExperimentStart);
            Add("experiment.status", "{experiment_id?, wait_s? (waits up to so long for its end)} → {experiment_id, state: running|paused|done|cancelled|failed|over_budget, done, total, passed, failed, elapsed_s, eta_s, result?} | [every background experiment] (no id)", ExperimentStatus);
            Add("experiment.pause", "{experiment_id} → status — no new run starts until resumed", p => Steer(p, e => e.Control.Pause(), "paused"));
            Add("experiment.resume", "{experiment_id} → status", p => Steer(p, e => e.Control.Resume(), "running"));
            Add("experiment.cancel", "{experiment_id} → status — the runs going on stop at their next step; the runs that had ended are its result (stopped: true, planned)", p => Steer(p, e =>
            {
                e.Cancel.Cancel();
                e.Control.Resume();
            }, "cancelled"));
            Add("experiment.estimate", "{spec: {…} (as experiment.run)} → {runs, seconds_per_run, cores, estimate_s, memory_mb_per_run} — how long an experiment will take, from one run of it", ExperimentEstimate);
        }

        private JsonNode ExperimentStart(JsonObject? p)
        {
            var spec = J.Get(p, "spec") is JsonObject inline ? ParseSpec(inline) : throw ApiException.BadParam("spec", "an experiment {name, duration, repeats, factors, metrics}");
            var world = ExperimentWorld(spec.WorldFile, null, "experiment.start", out _);
            var budget = J.Get(p, "budget") as JsonObject;
            var e = new PoolEntry { Id = Provenance.NewRunId(), Spec = spec, Seconds = J.Num(budget, "seconds", 0.01, 1e7) };
            e.Control.Cores = J.Num(budget, "cores", 1, 4096) is double c ? (int)c : null;
            e.Control.MemoryMb = J.Num(budget, "memory_mb", 1, 1e7);
            int combos = Math.Max(1, ExperimentSampling.Sampled(spec) ? spec.Samples : spec.Factors.Aggregate(1, (a, f) => a * Math.Max(1, f.Levels().Count)));
            e.Total = combos * Math.Max(1, spec.Repeats);
            e.Control.OnRun = (_, run) =>
            {
                lock (_poolGate)
                {
                    e.Done++;
                    if (run.Error.Length > 0 || run.Accepted == false) e.Failed++;
                    else e.Passed++;
                }
            };
            e.Control.KeepFinished = true;   // [deney-durdur] cancelled or over its time, it still gives the runs it made
            if (e.Seconds is double s) e.Cancel.CancelAfter(TimeSpan.FromSeconds(s));
            if (J.Bool(p, "cache", false)) e.Control.Cache = _runCache;
            // [kaynak-yonetimi] a checkpoint: a line naming the experiment and its world, then each run as it ends
            string header = Checkpoint.Header(spec, world);
            if (J.Str(p, "resume") is { } resume)
                foreach (var (index, run) in Checkpoint.Read(SafePath(resume), header)) e.Control.Done[index] = run;
            if (J.Str(p, "checkpoint") is { } checkpoint)
            {
                string file = SafePath(checkpoint);
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
                if (!File.Exists(file) || !string.Equals(File.ReadLines(file).FirstOrDefault(), header, StringComparison.Ordinal)) File.WriteAllText(file, header + "\n");
                var before = e.Control.OnRun;
                e.Control.OnRun = (index, run) =>
                {
                    before?.Invoke(index, run);
                    lock (_poolGate) File.AppendAllText(file, Checkpoint.Line(index, run) + "\n");
                };
            }

            string StoppedState() => e.Seconds is double lim && e.Watch.Elapsed.TotalSeconds >= lim - 0.05 ? "over_budget" : "cancelled";
            var specCopy = ExperimentSpec.FromJson(spec.ToJson());
            e.Work = Task.Run(() =>
            {
                try
                {
                    var result = ExperimentRunner.Run(specCopy, world, null, e.Cancel.Token, e.Control);
                    var provenance = Provenance.Make("experiment", world, specCopy.Seed, JsonNode.Parse(specCopy.ToJson()));
                    provenance["took_s"] = J.N(result.Elapsed.TotalSeconds);
                    provenance["results_sha256"] = ResultsHash(result);
                    specCopy.Provenance = provenance;
                    var json = ExperimentJson(result, world.Title, null);
                    json["provenance"] = provenance.DeepClone();
                    json["resumed"] = e.Control.Resumed;   // [kaynak-yonetimi] runs taken from the checkpoint
                    json["cached"] = e.Control.Cached;   // and from the cache
                    lock (_poolGate)
                    {
                        KeepExperiment((string)provenance["run_id"]!, result, world);
                        _runSpecs[(string)provenance["run_id"]!] = ExperimentSpec.FromJson(specCopy.ToJson());
                        e.Result = json;
                        e.State = !result.Stopped ? "done" : StoppedState();
                    }
                }
                catch (OperationCanceledException)
                {
                    lock (_poolGate) e.State = StoppedState();
                }
                catch (Exception ex) when (ex is ExperimentSpecException or ArgumentException or InvalidOperationException)
                {
                    lock (_poolGate)
                    {
                        e.State = "failed";
                        e.Error = ex is ExperimentSpecException se ? string.Join(" ", se.Problems) : ex.Message;
                    }
                }
            });
            lock (_poolGate) _pool[e.Id] = e;
            return new JsonObject { ["experiment_id"] = e.Id, ["total"] = e.Total, ["state"] = "running", ["resumed"] = e.Control.Done.Count };
        }

        private JsonObject PoolStatus(PoolEntry e)
        {
            lock (_poolGate)
            {
                double elapsed = e.Watch.Elapsed.TotalSeconds;
                string state = e.State == "running" && e.Control.Paused ? "paused" : e.State;
                var o = new JsonObject
                {
                    ["experiment_id"] = e.Id, ["name"] = e.Spec.Name, ["state"] = state, ["done"] = e.Done, ["total"] = e.Total, ["passed"] = e.Passed, ["failed"] = e.Failed,
                    ["elapsed_s"] = J.N(elapsed), ["eta_s"] = e.Done > 0 && e.State == "running" ? J.N(elapsed / e.Done * (e.Total - e.Done)) : null
                };
                if (e.Error.Length > 0) o["error"] = e.Error;
                if (e.Result != null) o["result"] = e.Result.DeepClone();
                return o;
            }
        }

        private PoolEntry PoolOf(JsonObject? p)
        {
            string id = J.ReqStr(p, "experiment_id");
            lock (_poolGate) return _pool.TryGetValue(id, out var e) ? e : throw ApiException.Missing("experiment", id, _pool.Keys);
        }

        private JsonNode ExperimentStatus(JsonObject? p)
        {
            if (J.Str(p, "experiment_id") == null)
            {
                List<PoolEntry> all;
                lock (_poolGate) all = _pool.Values.ToList();
                return new JsonArray(all.Select(x => (JsonNode)PoolStatus(x)).ToArray());
            }

            var e = PoolOf(p);
            if (J.Num(p, "wait_s", 0, 3600) is double wait) e.Work?.Wait(TimeSpan.FromSeconds(wait));
            return PoolStatus(e);
        }

        private JsonNode Steer(JsonObject? p, Action<PoolEntry> act, string _)
        {
            var e = PoolOf(p);
            act(e);
            return PoolStatus(e);
        }

        private JsonNode ExperimentEstimate(JsonObject? p)
        {
            var spec = J.Get(p, "spec") is JsonObject inline ? ParseSpec(inline) : throw ApiException.BadParam("spec", "an experiment");
            var world = ExperimentWorld(spec.WorldFile, null, "experiment.estimate", out _);
            var one = ExperimentSpec.FromJson(spec.ToJson());
            one.Repeats = 1;
            one.Sampling = "grid";
            foreach (var f in one.Factors)
            {
                var first = f.Levels().FirstOrDefault() ?? (f.Nominal ?? f.From ?? 0).ToString("R", System.Globalization.CultureInfo.InvariantCulture);
                f.Values = new List<string> { first };
            }

            long before = GC.GetTotalMemory(true);
            var watch = Stopwatch.StartNew();
            try
            {
                ExperimentRunner.Run(one, world, null, CancellationToken.None);
            }
            catch (ExperimentSpecException ex)
            {
                throw ApiException.BadParam("spec", string.Join(" ", ex.Problems));
            }

            double perRun = watch.Elapsed.TotalSeconds;
            double memory = Math.Max(0, GC.GetTotalMemory(false) - before) / 1e6;
            int combos = Math.Max(1, ExperimentSampling.Sampled(spec) ? spec.Samples : spec.Factors.Aggregate(1, (a, f) => a * Math.Max(1, f.Levels().Count)));
            int runs = combos * Math.Max(1, spec.Repeats);
            int cores = spec.Parallel ? Math.Max(1, Environment.ProcessorCount - 1) : 1;
            return new JsonObject
            {
                ["runs"] = runs, ["seconds_per_run"] = J.N(perRun), ["cores"] = cores, ["estimate_s"] = J.N(perRun * Math.Ceiling(runs / (double)cores)),
                ["memory_mb_per_run"] = J.N(memory)
            };
        }
    }
}
