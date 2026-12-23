using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [bilimsel-iz] Every analysis.run and experiment.run gets a run id and a record of what it was (Provenance): returned
    /// with its result, kept for analysis.provenance, written into experiment.json, report.md, junit.xml and the analysis
    /// export. experiment.replay runs a saved experiment again and says whether it gave the same result; a world that is not
    /// the one recorded is refused with provenance_mismatch, the two hashes as received and expected.
    /// </summary>
    public sealed partial class ApiSession
    {
        private readonly Dictionary<string, JsonObject> _runs = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ExperimentSpec> _runSpecs = new Dictionary<string, ExperimentSpec>(StringComparer.OrdinalIgnoreCase);
        private string? _lastRun;
        private JsonObject? _analysisProvenance;

        private void AddProvenanceMethods()
        {
            Add("analysis.provenance", "{run_id?} → {run_id, kind, made_at, version, commit, platform, runtime, processors, world{title, sha256}, inputs[], seed, settings, took_s, results_sha256} — what a run of this session was (default: the last one)", p =>
            {
                string? id = J.Str(p, "run_id") ?? _lastRun;
                if (id == null) throw new ApiException(ApiException.NotLoaded, "no run yet: analysis.run or experiment.run first", "no_run");
                return _runs.TryGetValue(id, out var o) ? o.DeepClone() : throw ApiException.Missing("run", id, _runs.Keys);
            });
            Add("experiment.replay", "{path (an experiment.json written with out) | run_id: text (an experiment of this session), out?} → the experiment's result with replay_of and same_results — runs it again on the recorded world", ReplayExperiment);
        }

        private JsonObject Remember(JsonObject provenance)
        {
            string id = (string)provenance["run_id"]!;
            _runs[id] = provenance;
            _lastRun = id;
            return provenance;
        }

        /// <summary>An analysis's result digest: every channel's name and samples, bit for bit.</summary>
        private static string ChannelsHash(Analysis.Recording.ChannelStore store)
        {
            using var sha = SHA256.Create();
            var buffer = new List<byte>();
            foreach (var c in store.Channels.OrderBy(c => c.Name, StringComparer.Ordinal))
            {
                buffer.AddRange(Encoding.UTF8.GetBytes(c.Name));
                buffer.Add(0);
                foreach (double v in c) buffer.AddRange(BitConverter.GetBytes(v));
            }

            return string.Concat(sha.ComputeHash(buffer.ToArray()).Select(x => x.ToString("x2", CultureInfo.InvariantCulture)));
        }

        /// <summary>An experiment's result digest: every run's seed, levels, values and error, in order.</summary>
        internal static string ResultsHash(ExperimentResult r)
        {
            var sb = new StringBuilder();
            foreach (var x in r.Runs)
            {
                sb.Append(x.Combination).Append('|').Append(x.Seed).Append('|').Append(string.Join(";", x.Levels)).Append('|');
                foreach (double v in x.Values) sb.Append(BitConverter.DoubleToInt64Bits(v).ToString("x16", CultureInfo.InvariantCulture)).Append(',');
                sb.Append('|').Append(x.Error).Append('\n');
            }

            return Provenance.Sha256(sb.ToString());
        }

        private JsonNode ReplayExperiment(JsonObject? p)
        {
            ExperimentSpec spec;
            string? specDir = null;
            if (J.Str(p, "run_id") is { } id)
            {
                if (!_runSpecs.TryGetValue(id, out var kept)) throw ApiException.Missing("run", id, _runSpecs.Keys);
                spec = ExperimentSpec.FromJson(kept.ToJson());
            }
            else if (J.Str(p, "path") is { } path)
            {
                string full = SafePath(path, ".json");
                if (!File.Exists(full)) throw ApiException.Missing("file", path);
                try
                {
                    spec = ExperimentSpec.FromJson(File.ReadAllText(full));
                }
                catch (JsonException ex)
                {
                    throw ApiException.BadParam("path", "not an experiment: " + Told.Of(ex).English);
                }

                specDir = Path.GetDirectoryName(full);
            }
            else throw ApiException.BadParam("path", "an experiment.json written with out, or run_id: an experiment of this session");

            if (spec.Provenance?["world"]?["sha256"]?.GetValue<string>() is not { } recorded)
                throw ApiException.BadParam(p?.ContainsKey("run_id") == true ? "run_id" : "path", "the experiment has no provenance (it was saved before 0.13): run it with experiment.run");
            var world = ExperimentWorld(spec.WorldFile, specDir, "experiment.replay", out _);
            string now = Provenance.WorldHash(world);
            if (!string.Equals(now, recorded, StringComparison.OrdinalIgnoreCase))
                throw new ApiException(ApiException.InvalidParams, "the world is not the one the experiment ran on (its SHA-256 differs): load that world, or run the spec as a new experiment", "provenance_mismatch")
                {
                    Received = new JsonObject { ["world_sha256"] = now, ["world"] = world.Title },
                    Expected = new JsonObject { ["world_sha256"] = recorded, ["world"] = spec.Provenance?["world"]?["title"]?.GetValue<string>() },
                };
            var before = (JsonObject)spec.Provenance!.DeepClone();
            var result = (JsonObject)RunExperimentSpec(spec, specDir, J.Str(p, "out") is { } o ? SafePath(o) : null, "experiment.replay");
            result["replay_of"] = before["run_id"]?.DeepClone();
            string? was = before["results_sha256"]?.GetValue<string>();
            result["same_results"] = was != null ? string.Equals(was, (string?)result["provenance"]?["results_sha256"], StringComparison.OrdinalIgnoreCase) : null;
            return result;
        }
    }
}
