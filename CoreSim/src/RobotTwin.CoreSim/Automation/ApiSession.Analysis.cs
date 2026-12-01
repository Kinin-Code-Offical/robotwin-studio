using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [d12-7] The render's analysis through the API: the loaded world run from its start as the app's render runs it (a copy:
    /// the session's own world stays where it is), its every channel (positions, speeds, forces, currents, voltages,
    /// temperatures, the machines, the radio …) read as time series, and the solved parts' stress frame by frame. A client
    /// plots what it reads; the MCP server draws the chart as a picture.
    /// </summary>
    public sealed partial class ApiSession
    {
        private AnalysisResult? _analysis;

        private void AddAnalysisMethods()
        {
            Add("analysis.run", "{seconds=2, accuracy: fast|standard|fine|reference = standard, rate=200, stress?: bool | [id], thermal?: bool | [id], firmware?} → özet", RunAnalysis);
            Add("analysis.channels", "{prefix?, group?, max=2000} → [{name, label, unit, group, count}]", p =>
            {
                var r = AnalysisOrThrow();
                string? prefix = J.Str(p, "prefix"), group = J.Str(p, "group");
                int max = J.Int(p, "max") ?? 2000;
                if (max < 1 || max > 100000) throw ApiException.BadParam("max", "must be within 1 … 100000");
                return new JsonArray(r.Channels.Channels
                    .Where(c => prefix == null || c.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    .Where(c => group == null || c.Group.IndexOf(group, StringComparison.OrdinalIgnoreCase) >= 0)
                    .Take(max)
                    .Select(c => (JsonNode)new JsonObject { ["name"] = c.Name, ["label"] = c.Label, ["unit"] = c.Unit, ["group"] = c.Group, ["count"] = c.Count })
                    .ToArray());
            });
            Add("analysis.channel", "{name | names[], from?, to?, max=2000} → {time[], channels:[{name, label, unit, values[], min, max, mean, last}]}", p =>
            {
                var r = AnalysisOrThrow();
                var names = J.StrList(p, "names");
                if (names.Count == 0) names.Add(J.ReqStr(p, "name"));
                if (names.Count > 32) throw ApiException.BadParam("names", "at most 32 channels at once");
                var store = r.Channels;
                double from = J.Num(p, "from", 0, 1e9) ?? 0, to = J.Num(p, "to", 0, 1e9) ?? double.MaxValue;
                int max = J.Int(p, "max") ?? 2000;
                if (max < 2 || max > 200000) throw ApiException.BadParam("max", "must be within 2 … 200000");
                var picked = new List<int>();
                for (int i = 0; i < store.Count; i++)
                    if (store.Time(i) >= from - 1e-12 && store.Time(i) <= to + 1e-12) picked.Add(i);
                int every = Math.Max(1, (int)Math.Ceiling(picked.Count / (double)max));
                var at = picked.Where((_, k) => k % every == 0).ToList();
                if (picked.Count > 0 && at[at.Count - 1] != picked[picked.Count - 1]) at.Add(picked[picked.Count - 1]);   // the last sample always
                var channels = new JsonArray();
                foreach (var name in names)
                {
                    var c = store.Find(name) ?? throw ApiException.Missing("channel", name);
                    var values = at.Select(i => i < c.Count ? c[i] : double.NaN).ToList();
                    var finite = picked.Where(i => i < c.Count).Select(i => c[i]).Where(double.IsFinite).ToList();
                    channels.Add(new JsonObject
                    {
                        ["name"] = c.Name, ["label"] = c.Label, ["unit"] = c.Unit,
                        ["values"] = J.Arr(values),
                        ["min"] = J.N(finite.Count > 0 ? finite.Min() : double.NaN),
                        ["max"] = J.N(finite.Count > 0 ? finite.Max() : double.NaN),
                        ["mean"] = J.N(finite.Count > 0 ? finite.Average() : double.NaN),
                        ["last"] = J.N(finite.Count > 0 ? finite[finite.Count - 1] : double.NaN),
                    });
                }

                return new JsonObject { ["time"] = J.Arr(at.Select(i => store.Time(i))), ["every"] = every, ["channels"] = channels };
            });
            Add("analysis.stress", "→ [{object, name, material, yield_pa, frames:[{time, max_von_mises_pa}]}]", p =>
                new JsonArray(AnalysisOrThrow().Stress.Select(s => (JsonNode)new JsonObject
                {
                    ["object"] = s.ObjectId, ["name"] = s.Name, ["material"] = s.Material, ["yield_pa"] = J.N(s.Yield),
                    ["frames"] = new JsonArray(s.Frames.Select(f => (JsonNode)new JsonObject { ["time"] = J.N(f.Time), ["max_von_mises_pa"] = J.N(f.MaxVonMises) }).ToArray()),
                }).ToArray()));
        }

        private AnalysisResult AnalysisOrThrow() =>
            _analysis ?? throw new ApiException(ApiException.NotLoaded, "No analysis yet: run analysis.run first", "no_analysis", null);

        private JsonNode RunAnalysis(JsonObject? p)
        {
            if (!(R is WorldRunner w)) throw new ApiException(ApiException.Unsupported, "analysis.run needs a world", "unsupported", null);
            double seconds = J.Num(p, "seconds", 0.01, 600) ?? 2;
            string accuracy = J.Str(p, "accuracy") ?? "standard";
            var preset = accuracy switch
            {
                "fast" => AccuracyPreset.Fast, "standard" => AccuracyPreset.Standard, "fine" => AccuracyPreset.Fine, "reference" => AccuracyPreset.Reference,
                _ => throw ApiException.BadParam("accuracy", "one of fast | standard | fine | reference")
            };
            var world = WorldDocument.FromJsonStrict(w.World.ToJson());   // a copy: the session's own run stays where it is
            var settings = new AnalysisSettings
            {
                Preset = AnalysisPreset.Custom,
                Duration = seconds,
                OutputRate = J.Num(p, "rate", 1, 5000) ?? 200,
                Accuracy = preset,
                Seed = _loadParams != null ? J.Int(_loadParams, "seed") ?? 0 : 0,
                Firmware = J.Bool(p, "firmware", _loadParams == null || J.Bool(_loadParams, "firmware", true)),
            };
            settings.Stress = Pick(p, "stress", world, settings.StressObjects);
            settings.Thermal = Pick(p, "thermal", world, settings.ThermalObjects);

            using var cancel = new CancellationTokenSource();
            _stepping = true;   // sim.cancel stops it, and sim.status says how far it is
            try
            {
                _analysis = AnalysisRun.Run(world, settings, null, cancel.Token, (stage, done) =>
                {
                    if (_cancelStep) cancel.Cancel();
                    _stepStatus = new JsonObject { ["analysis"] = new JsonObject { ["stage"] = stage, ["done"] = J.N(done) } }.ToJsonString();
                });
            }
            finally
            {
                _stepping = false;
                _cancelStep = false;
                _stepStatus = null;
            }

            var r = _analysis;
            return new JsonObject
            {
                ["simulated_s"] = J.N(r.SimulatedSeconds),
                ["took_s"] = J.N(r.WallSeconds),
                ["cancelled"] = r.Cancelled,
                ["halted"] = r.HaltReason.Length > 0 ? r.HaltReason : null,
                ["samples"] = r.Channels.Count,
                ["channels"] = r.Channels.Channels.Count,
                ["groups"] = J.Strs(r.Channels.Channels.Select(c => c.Group).Distinct().OrderBy(g => g, StringComparer.Ordinal)),
                ["stress"] = J.Strs(r.Stress.Select(s => s.ObjectId)),
                ["thermal"] = J.Strs(r.Thermal.Select(t => t.ObjectId)),
                ["events"] = r.Events.Count,
            };
        }

        /// <summary>"stress": true takes every body that can be solved; a list names them (ids or names).</summary>
        private static bool Pick(JsonObject? p, string key, WorldDocument world, List<string> into)
        {
            switch (J.Get(p, key))
            {
                case null:
                    return false;
                case JsonArray list:
                    foreach (var item in list)
                    {
                        string k = item is JsonValue v && v.TryGetValue(out string? s) ? s! : throw ApiException.BadParam(key, "expected object ids or names");
                        var o = world.Find(k) ?? world.Objects.FirstOrDefault(x => string.Equals(x.Name, k, StringComparison.OrdinalIgnoreCase)) ?? throw ApiException.Missing("object", k);
                        into.Add(o.Id);
                    }

                    return into.Count > 0;
                default:
                    if (!J.Bool(p, key, false)) return false;
                    into.AddRange(world.Objects.Where(o => o.Kind == WorldObjectKind.Body || o.Kind == WorldObjectKind.Model).Select(o => o.Id));
                    return into.Count > 0;
            }
        }
    }
}
