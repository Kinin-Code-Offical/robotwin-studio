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
    /// [nedensel-ariza] Why a failed run's fault happened: its events that the passing run did not have, chained back from the
    /// fault through what is physically linked to it (the same object, a joint, a cable) and earlier in time; and the factors
    /// that differ between the two runs as its possible causes. With verify, each is tried: the failed run again with that one
    /// factor at the passing run's level. A cause whose change makes the fault go is certain, one that leaves it is ruled out.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddCauseMethods()
        {
            Add("experiment.cause", "{run_id? (default: the last experiment), event? (its code; default the first fault the passing run did not have), verify=false, seconds?} → {failed_run, reference_run, event{time, code, source, message}, chain[{time, code, source, message, relation: same_object|joined|wired, before_s}], causes[{factor, failed_level, reference_level, verdict: certain|ruled_out|possible}]} — the chain of events behind a failed run's fault, and which factor causes it (verify: tried one by one)", Cause);
        }

        private JsonNode Cause(JsonObject? p)
        {
            string? id = J.Str(p, "run_id") ?? _experimentRuns.Keys.LastOrDefault(k => string.Equals(k, _lastRun, StringComparison.OrdinalIgnoreCase)) ?? _experimentRuns.Keys.LastOrDefault();
            if (id == null) throw new ApiException(ApiException.NotLoaded, "no experiment yet: experiment.run first", "unknown_experiment");
            if (!_experimentRuns.TryGetValue(id, out var kept)) throw ApiException.Missing("experiment", id, _experimentRuns.Keys);
            var (r, keptWorld) = kept;
            var spec = _runSpecs.TryGetValue(id, out var sp) ? sp : r.Spec;
            double seconds = J.Num(p, "seconds", 0.01, 600) ?? spec.Duration;
            bool Failed(ExperimentResult.Run x) => x.Error.Length > 0 || x.Accepted == false;
            var bad = r.Runs.FirstOrDefault(Failed) ?? throw new ApiException(ApiException.NotFound, "every run passed: nothing to explain", "no_failed_run", "run_id");
            var good = r.Runs.Where(x => !Failed(x)).OrderBy(x => x.Seed == bad.Seed ? 0 : 1).FirstOrDefault()
                       ?? throw new ApiException(ApiException.NotFound, "no run passed: there is nothing to set the failed one beside", "no_passing_run", "run_id");

            AnalysisResult Replay(string[] levels, int seed)
            {
                var w = keptWorld.Clone();
                for (int f = 0; f < spec.Factors.Count && f < levels.Length; f++) ExperimentRunner.Apply(w, spec.Factors[f].Target, levels[f]);
                var settings = new AnalysisSettings { Preset = AnalysisPreset.Custom, Duration = seconds, OutputRate = 200, Accuracy = AccuracyPreset.Standard, Seed = seed, Firmware = spec.Firmware };
                return AnalysisRun.Run(w, settings, null, CancellationToken.None, null);
            }

            var badRun = Replay(bad.Levels, bad.Seed);
            var goodRun = Replay(good.Levels, good.Seed);
            static string Key(EventLine e) => (e.Code.Length > 0 ? e.Code : e.Message) + "|" + e.Source;
            var known = new HashSet<string>(goodRun.Events.Select(Key));
            var newEvents = badRun.Events.Where(e => !known.Contains(Key(e))).OrderBy(e => e.Time).ToList();
            string? code = J.Str(p, "event");
            var target = code != null
                ? badRun.Events.FirstOrDefault(e => string.Equals(e.Code, code, StringComparison.OrdinalIgnoreCase)) ?? throw ApiException.Missing("event", code, badRun.Events.Select(e => e.Code).Where(c => c.Length > 0).Distinct())
                : newEvents.FirstOrDefault(e => e.Kind is "failure" or "Failure") ?? newEvents.FirstOrDefault(e => e.Kind is "warning" or "Warning" or "impact" or "Impact") ?? newEvents.LastOrDefault();

            // what is linked to what: the world's joints and cables, by object id; an event's source by its name or id
            var world = keptWorld.Clone();
            string IdOf(string source) => world.Objects.FirstOrDefault(o => string.Equals(o.Name, source, StringComparison.OrdinalIgnoreCase) || o.Id == source)?.Id ?? source;
            var links = new Dictionary<(string, string), string>();
            void Link(string a, string b, string how)
            {
                if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b) || a == b) return;
                links[(a, b)] = how;
                links[(b, a)] = how;
            }

            foreach (var j in world.Joints) Link(j.ObjectA, j.ObjectB ?? string.Empty, "joined");
            foreach (var c in world.Cables) Link(c.A.ObjectId, c.B.ObjectId, "wired");

            var chain = new JsonArray();
            if (target != null)
            {
                var inChain = new List<EventLine> { target };
                var objects = new HashSet<string> { IdOf(target.Source) };
                foreach (var e in newEvents.Where(e => e.Time <= target.Time && e != target).OrderByDescending(e => e.Time))
                {
                    if (inChain.Count >= 12) break;
                    string o = IdOf(e.Source);
                    string? relation = objects.Contains(o) ? "same_object" : objects.Select(x => links.TryGetValue((x, o), out var how) ? how : null).FirstOrDefault(h => h != null);
                    if (relation == null) continue;
                    objects.Add(o);
                    inChain.Add(e);
                    chain.Add(new JsonObject
                    {
                        ["time"] = J.N(e.Time), ["code"] = e.Code, ["source"] = RunnerEvent.SourceEnglish(e.Source), ["message"] = e.English.Length > 0 ? e.English : e.Message,
                        ["relation"] = relation, ["before_s"] = J.N(target.Time - e.Time)
                    });
                }
            }

            // the factors that differ, tried one by one when asked
            bool verify = J.Bool(p, "verify", false);
            var causes = new JsonArray();
            for (int f = 0; f < spec.Factors.Count && f < bad.Levels.Length && f < good.Levels.Length; f++)
            {
                if (bad.Levels[f] == good.Levels[f]) continue;
                string verdict = "possible";
                if (verify && target != null)
                {
                    var levels = (string[])bad.Levels.Clone();
                    levels[f] = good.Levels[f];
                    var tried = Replay(levels, bad.Seed);
                    bool still = tried.Events.Any(e => Key(e) == Key(target));
                    verdict = still ? "ruled_out" : "certain";
                }

                causes.Add(new JsonObject { ["factor"] = spec.Factors[f].Target, ["failed_level"] = bad.Levels[f], ["reference_level"] = good.Levels[f], ["verdict"] = verdict });
            }

            JsonObject Ref(ExperimentResult.Run x) => new JsonObject { ["combination"] = x.Combination + 1, ["seed"] = x.Seed, ["missed"] = x.Missed };
            return new JsonObject
            {
                ["run_id"] = id,
                ["failed_run"] = Ref(bad),
                ["reference_run"] = Ref(good),
                ["event"] = target == null ? null : new JsonObject { ["time"] = J.N(target.Time), ["code"] = target.Code, ["source"] = RunnerEvent.SourceEnglish(target.Source), ["message"] = target.English.Length > 0 ? target.English : target.Message },
                ["chain"] = chain,
                ["causes"] = causes,
                ["verified"] = verify
            };
        }
    }
}
