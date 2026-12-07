using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [kaynak-yonetimi] An experiment's checkpoint, one JSON line each: the first names the experiment and its world (a
    /// SHA-256 of each), then every run as it ended (its index, levels, seed, values, verdict). Read back for the same
    /// experiment and world, its runs are not run again; a line cut short at a crash is skipped. Runs are kept, not the
    /// state inside them: a run stopped half way starts again.
    /// </summary>
    public static class Checkpoint
    {
        public static string Header(ExperimentSpec spec, Sandbox.WorldDocument world)
        {
            var copy = ExperimentSpec.FromJson(spec.ToJson());
            copy.Provenance = null;
            return new JsonObject
            {
                ["robotwin_checkpoint"] = 1,
                ["experiment"] = ExperimentRunCache.Key("", copy.ToJson(), Array.Empty<string>(), 0),
                ["world"] = ExperimentRunCache.Key(world.ToJson(), "", Array.Empty<string>(), 0)
            }.ToJsonString();
        }

        public static string Line(int index, ExperimentResult.Run run) => new JsonObject
        {
            ["index"] = index, ["combination"] = run.Combination, ["seed"] = run.Seed,
            ["levels"] = new JsonArray(run.Levels.Select(l => (JsonNode)l).ToArray()),
            ["values"] = new JsonArray(run.Values.Select(v => double.IsFinite(v) ? (JsonNode?)JsonValue.Create(v) : null).ToArray()),
            ["error"] = run.Error, ["accepted"] = run.Accepted, ["missed"] = run.Missed, ["seconds"] = run.Seconds
        }.ToJsonString();

        /// <summary>The runs of a checkpoint of this experiment and world (the last line of an index wins); another's is refused.</summary>
        public static IEnumerable<(int Index, ExperimentResult.Run Run)> Read(string path, string header)
        {
            if (!File.Exists(path)) throw new ApiException(ApiException.NotFound, "no checkpoint at " + path, "not_found", "resume");
            var lines = File.ReadAllLines(path);
            if (lines.Length == 0 || !string.Equals(lines[0], header, StringComparison.Ordinal))
                throw ApiException.BadParam("resume", "the checkpoint is of another experiment or another world");
            var runs = new Dictionary<int, ExperimentResult.Run>();
            foreach (string line in lines.Skip(1))
            {
                JsonObject? o;
                try
                {
                    o = JsonNode.Parse(line) as JsonObject;
                }
                catch (System.Text.Json.JsonException)
                {
                    continue;   // cut short
                }

                if (o == null || o["index"] is null) continue;
                var run = new ExperimentResult.Run
                {
                    Combination = (int)o["combination"]!, Seed = (int)o["seed"]!,
                    Levels = ((JsonArray)o["levels"]!).Select(x => (string)x!).ToArray(),
                    Values = ((JsonArray)o["values"]!).Select(x => x == null ? double.NaN : (double)x).ToArray(),
                    Error = (string?)o["error"] ?? "", Accepted = (bool?)o["accepted"], Missed = (string?)o["missed"] ?? "", Seconds = (double?)o["seconds"] ?? 0
                };
                runs[(int)o["index"]!] = run;
            }

            return runs.Select(kv => (kv.Key, kv.Value));
        }
    }
}
