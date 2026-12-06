using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [deney-karsilastirma] Two experiments' runs side by side at the same moment: the same time, or each at its own first
    /// event of a kind (the moment that matters is not always the same time). Each object's difference in place, speed and
    /// temperature as a table, and a picture of the first run's scene with every object coloured by how far it differs.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddExperimentDiffMethods()
        {
            Add("experiment.diff", "{a (a run id), b (a run id), run_a=1, run_b=1, at: {time} | {event: code}, quantity: position|speed|temperature = position, width=320, height=240, view?=iso, palette?=heat} → {a{time, run}, b{time, run}, objects[{object, name, position_m, speed_m_s, temperature_c}], largest{object, value}, picture{width, height, data (rgb8), png, scale{min, max, unit}}} — two experiments' runs compared at the same moment, the difference drawn on the first one's scene", ExperimentDiff);
        }

        private JsonNode ExperimentDiff(JsonObject? p)
        {
            (ExperimentResult R, string World, ExperimentSpec Spec) Kept(string key)
            {
                string id = J.ReqStr(p, key);
                if (!_experimentRuns.TryGetValue(id, out var k)) throw ApiException.Missing("experiment", id, _experimentRuns.Keys);
                return (k.Result, k.World, _runSpecs.TryGetValue(id, out var s) ? s : k.Result.Spec);
            }

            var a = Kept("a");
            var b = Kept("b");
            string quantity = (J.Str(p, "quantity") ?? "position").ToLowerInvariant();
            if (quantity != "position" && quantity != "speed" && quantity != "temperature") throw ApiException.BadParam("quantity", "one of position | speed | temperature");
            var at = J.Get(p, "at") as JsonObject ?? new JsonObject { ["time"] = Math.Min(a.Spec.Duration, b.Spec.Duration) };
            double? time = J.Num(at, "time", 0, 3600);
            string? code = J.Str(at, "event");
            if (time == null && code == null) throw ApiException.BadParam("at", "{time} or {event: code}");

            WorldRunner Replay((ExperimentResult R, string World, ExperimentSpec Spec) e, int number, out double when)
            {
                if (number < 1 || number > e.R.Runs.Count) throw ApiException.BadParam("run", "one of 1 … " + e.R.Runs.Count);
                var run = e.R.Runs[number - 1];
                var w = WorldDocument.FromJson(e.World);
                for (int f = 0; f < e.Spec.Factors.Count && f < run.Levels.Length; f++) ExperimentRunner.Apply(w, e.Spec.Factors[f].Target, run.Levels[f]);
                var runner = new WorldRunner(w, new RunnerOptions { Seed = run.Seed, Firmware = e.Spec.Firmware });
                double limit = time ?? e.Spec.Duration;
                when = limit;
                if (code == null)
                {
                    runner.Step(limit);
                    return runner;
                }

                // to its first event of that kind, a millisecond at a time
                for (double t = 0; t < limit - 1e-12; t += 1e-3)
                {
                    runner.Step(1e-3);
                    if (runner.DrainEvents().Any(x => string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase)))
                    {
                        when = runner.Time;
                        return runner;
                    }
                }

                runner.Dispose();
                throw new ApiException(ApiException.NotFound, "run " + number + " has no '" + code + "' event before " + limit + " s", "unknown_event", "at");
            }

            int ra = (int)(J.Num(p, "run_a", 1, 1e6) ?? 1), rb = (int)(J.Num(p, "run_b", 1, 1e6) ?? 1);
            using var wa = Replay(a, ra, out double ta);
            using var wb = Replay(b, rb, out double tb);
            var rows = new JsonArray();
            var diff = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var o in wa.World.Objects)
            {
                if (!wa.TryGetBody(o.Id, out var ba) || !wb.TryGetBody(o.Id, out var bb)) continue;
                double dp = (ba.Position - bb.Position).Length, dv = Math.Abs(ba.Velocity.Length - bb.Velocity.Length);
                double tA = wa.Physics?.TemperatureOf(o.Id) ?? double.NaN, tB = wb.Physics?.TemperatureOf(o.Id) ?? double.NaN;
                double dt = Math.Abs(tA - tB);
                diff[o.Id] = quantity == "position" ? dp : quantity == "speed" ? dv : dt;
                rows.Add(new JsonObject { ["object"] = o.Id, ["name"] = o.Name, ["position_m"] = J.N(dp), ["speed_m_s"] = J.N(dv), ["temperature_c"] = J.N(dt) });
            }

            double hi = Math.Max(1e-12, diff.Values.Where(double.IsFinite).DefaultIfEmpty(0).Max());
            string palette = J.Str(p, "palette") ?? "heat";
            int w = (int)(J.Num(p, "width", 8, 2048) ?? 320), h = (int)(J.Num(p, "height", 8, 2048) ?? 240);
            var (centre, radius) = SceneBounds(wa);
            var eye = centre + new Vec3(-0.62, -0.55, 0.56).Normalized() * Math.Max(0.3, radius * 2.6);
            Func<SceneBody?, (double R, double G, double B)?> tint = body => wa.ObjectOf(body) is { } ob && diff.TryGetValue(ob.Id, out double v) && double.IsFinite(v)
                ? PaletteColour(palette, Math.Max(0, Math.Min(1, v / hi))) : null;
            var picture = RayCamera.Render(wa, eye, LookAt(eye, centre), w, h, 50, Math.Max(20, radius * 8), CameraOutput.Rgb, null, "diff", tint, true);
            picture["png"] = Convert.ToBase64String(Formats.PngImage.Encode(Convert.FromBase64String((string)picture["data"]!), w, h));
            picture["scale"] = new JsonObject { ["min"] = 0, ["max"] = J.N(hi), ["unit"] = quantity == "position" ? "m" : quantity == "speed" ? "m/s" : "°C", ["palette"] = palette };
            var largest = diff.Where(kv => double.IsFinite(kv.Value)).OrderByDescending(kv => kv.Value).FirstOrDefault();
            return new JsonObject
            {
                ["a"] = new JsonObject { ["run_id"] = J.Str(p, "a"), ["run"] = ra, ["time"] = J.N(ta) },
                ["b"] = new JsonObject { ["run_id"] = J.Str(p, "b"), ["run"] = rb, ["time"] = J.N(tb) },
                ["quantity"] = quantity,
                ["objects"] = rows,
                ["largest"] = largest.Key == null ? null : new JsonObject { ["object"] = largest.Key, ["name"] = wa.World.Find(largest.Key)?.Name, ["value"] = J.N(largest.Value) },
                ["picture"] = picture
            };
        }
    }
}
