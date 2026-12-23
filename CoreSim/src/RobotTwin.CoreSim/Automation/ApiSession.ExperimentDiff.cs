using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis;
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
            Add("experiment.diff", "{a (a run id), b (a run id), run_a=1, run_b=1, at: {time} | {event: code} | {cycle: integer, object, by?: turn|scan}, quantity: position|speed|temperature|stress|geometry = position, object? (stress, geometry: the part), width=320, height=240, view?=iso, palette?=heat} → {a{time, run}, b{time, run}, objects[{object, name, position_m, speed_m_s, temperature_c}], largest{object, value}, part?{object, unit, max, a{frame_time, nodes}, b{frame_time, nodes}}, picture{width, height, data (rgb8), png, scale{min, max, unit}}} — two experiments' runs compared at the same moment, event or cycle, the difference drawn on the first one's scene (inside the part for stress and geometry)", ExperimentDiff);
        }

        private JsonNode ExperimentDiff(JsonObject? p)
        {
            (ExperimentResult R, WorldDocument World, ExperimentSpec Spec) Kept(string key)
            {
                string id = J.ReqStr(p, key);
                if (!_experimentRuns.TryGetValue(id, out var k)) throw ApiException.Missing("experiment", id, _experimentRuns.Keys);
                return (k.Result, k.World, _runSpecs.TryGetValue(id, out var s) ? s : k.Result.Spec);
            }

            var a = Kept("a");
            var b = Kept("b");
            string quantity = (J.Str(p, "quantity") ?? "position").ToLowerInvariant();
            if (quantity is not ("position" or "speed" or "temperature" or "stress" or "geometry")) throw ApiException.BadParam("quantity", "one of position | speed | temperature | stress | geometry");
            bool inside = quantity is "stress" or "geometry";
            var at = J.Get(p, "at") as JsonObject ?? new JsonObject { ["time"] = Math.Min(a.Spec.Duration, b.Spec.Duration) };
            double? time = J.Num(at, "time", 0, 3600);
            string? code = J.Str(at, "event");
            // [deney-karsilastirma] the same cycle: the n-th turn of a part (its spin added up) or the n-th scan of a PLC
            int? cycle = J.Int(at, "cycle");
            string? cycleOf = J.Str(at, "object");
            string by = (J.Str(at, "by") ?? "").ToLowerInvariant();
            if (cycle != null && (cycle < 1 || cycleOf == null)) throw ApiException.BadParam("at", "{cycle: n ≥ 1, object}");
            if (by is not ("" or "turn" or "scan")) throw ApiException.BadParam("at", "by: turn | scan");
            if (time == null && code == null && cycle == null) throw ApiException.BadParam("at", "{time}, {event: code} or {cycle: n, object}");
            if (code != null) KnownCode(code.ToLowerInvariant(), "at.event");   // [api-secenek] before both runs are played to their ends for it
            string palette = J.Str(p, "palette") ?? "heat";
            if (!Palettes.Contains(palette)) throw ApiException.UnknownName("palette", palette, Palettes, "palette", "invalid_param");

            WorldRunner Replay((ExperimentResult R, WorldDocument World, ExperimentSpec Spec) e, int number, out double when)
            {
                if (number < 1 || number > e.R.Runs.Count) throw ApiException.BadParam("run", "one of 1 … " + e.R.Runs.Count);
                var run = e.R.Runs[number - 1];
                var w = e.World.Clone();
                for (int f = 0; f < e.Spec.Factors.Count && f < run.Levels.Length; f++) ExperimentRunner.Apply(w, e.Spec.Factors[f].Target, run.Levels[f]);
                var runner = new WorldRunner(w, new RunnerOptions { Seed = run.Seed, Clock = e.Spec.Clock, Firmware = e.Spec.Firmware });
                double limit = time ?? e.Spec.Duration;
                when = limit;
                if (cycle != null)
                {
                    string id = ObjectIdIn(runner.World, cycleOf!);
                    var plc = runner.Physics == null ? null : Sandbox.MachineQuantities.Of(runner.Physics, runner.World).FirstOrDefault(q => q.Object.Id == id && q.Key == "scans");
                    bool scans = by == "scan" || (by == "" && plc != null);
                    if (scans && plc == null) throw ApiException.BadParam("at", "'" + cycleOf + "' is not a PLC: by turn");
                    double turned = 0;
                    for (double t = 0; t < e.Spec.Duration - 1e-12; t += 1e-3)
                    {
                        runner.Step(1e-3);
                        if (scans)
                        {
                            if (plc!.Read() >= cycle.Value)
                            {
                                when = runner.Time;
                                return runner;
                            }

                            continue;
                        }

                        if (runner.TryGetBody(id, out var spun)) turned += spun.AngularVelocity.Length * 1e-3;
                        if (turned >= 2 * Math.PI * cycle.Value)
                        {
                            when = runner.Time;
                            return runner;
                        }
                    }

                    runner.Dispose();
                    throw new ApiException(ApiException.NotFound, "run " + number + " has not reached " + (scans ? "scan " : "turn ") + cycle + " of '" + cycleOf + "' in " + e.Spec.Duration + " s", "unknown_event", "at");
                }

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
            int w = (int)(J.Num(p, "width", 8, 2048) ?? 320), h = (int)(J.Num(p, "height", 8, 2048) ?? 240);
            var (centre, radius) = SceneBounds(wa);
            var eye = centre + new Vec3(-0.62, -0.55, 0.56).Normalized() * Math.Max(0.3, radius * 2.6);
            Func<SceneBody?, (double R, double G, double B)?> tint = body => wa.ObjectOf(body) is { } ob && diff.TryGetValue(ob.Id, out double v) && double.IsFinite(v)
                ? PaletteColour(palette, Math.Max(0, Math.Min(1, v / hi))) : null;
            Func<SceneBody?, Vec3, (double R, double G, double B)?>? tintAt = null;
            string unit = quantity == "position" ? "m" : quantity == "speed" ? "m/s" : "°C";
            JsonObject? part = null;
            if (inside)
            {
                // [deney-karsilastirma] inside a part: both runs analysed to their moment, node by node
                string id = ObjectIdIn(wa.World, J.Str(p, "object") ?? throw ApiException.BadParam("object", "the part to compare inside (stress, geometry)"));
                var (sa, fa) = PartAt(a, ra, id, ta);
                var (sb, fb) = PartAt(b, rb, id, tb);
                var values = InsideDifference(quantity, sa, fa, sb, fb);
                hi = Math.Max(1e-12, values.Where(double.IsFinite).DefaultIfEmpty(0).Max());
                unit = quantity == "stress" ? "Pa" : "m";
                part = new JsonObject
                {
                    ["object"] = id, ["unit"] = unit, ["max"] = J.N(hi),
                    ["a"] = new JsonObject { ["frame_time"] = J.N(fa.Time), ["nodes"] = sa.NodeCount, ["max_von_mises_pa"] = J.N(fa.MaxVonMises), ["max_displacement_m"] = J.N(fa.MaxDisplacement) },
                    ["b"] = new JsonObject { ["frame_time"] = J.N(fb.Time), ["nodes"] = sb.NodeCount, ["max_von_mises_pa"] = J.N(fb.MaxVonMises), ["max_displacement_m"] = J.N(fb.MaxDisplacement) }
                };
                var nodes = Enumerable.Range(0, sa.NodeCount).Select(i => sa.BodyOffset + sa.BodyTurn.Rotate(sa.Node(i))).ToArray();
                var pose = wa.Physics?.PoseOf(id);
                tint = body => wa.ObjectOf(body) is { } ob && ob.Id != id ? (0.55, 0.55, 0.57) : null;   // the rest in grey
                tintAt = (body, point) =>
                {
                    if (pose == null || !(wa.ObjectOf(body) is { } ob) || ob.Id != id) return null;
                    var local = pose.Value.Orientation.Conjugate.Rotate(point - pose.Value.Position);
                    int best = 0;
                    double d2 = double.MaxValue;
                    for (int n = 0; n < nodes.Length; n++)
                    {
                        double q = (nodes[n] - local).LengthSquared;
                        if (q < d2)
                        {
                            d2 = q;
                            best = n;
                        }
                    }

                    double v = values[best];
                    return double.IsFinite(v) ? PaletteColour(palette, Math.Max(0, Math.Min(1, v / hi))) : null;
                };
            }

            var picture = RayCamera.Render(wa, eye, LookAt(eye, centre), w, h, 50, Math.Max(20, radius * 8), CameraOutput.Rgb, null, "diff", tint, true, tintAt: tintAt, gpu: true);
            picture["png"] = Convert.ToBase64String(Formats.PngImage.Encode(Convert.FromBase64String((string)picture["data"]!), w, h));
            picture["scale"] = new JsonObject { ["min"] = 0, ["max"] = J.N(hi), ["unit"] = unit, ["palette"] = palette };
            var largest = diff.Where(kv => double.IsFinite(kv.Value)).OrderByDescending(kv => kv.Value).FirstOrDefault();
            return new JsonObject
            {
                ["a"] = new JsonObject { ["run_id"] = J.Str(p, "a"), ["run"] = ra, ["time"] = J.N(ta) },
                ["b"] = new JsonObject { ["run_id"] = J.Str(p, "b"), ["run"] = rb, ["time"] = J.N(tb) },
                ["quantity"] = quantity,
                ["objects"] = rows,
                ["largest"] = largest.Key == null ? null : new JsonObject { ["object"] = largest.Key, ["name"] = wa.World.Find(largest.Key)?.Name, ["value"] = J.N(largest.Value) },
                ["part"] = part,
                ["picture"] = picture
            };
        }

        private static string ObjectIdIn(WorldDocument world, string key) =>
            (world.Find(key) ?? world.Objects.FirstOrDefault(o => string.Equals(o.Name, key, StringComparison.OrdinalIgnoreCase)))?.Id ?? throw ApiException.Missing("object", key, world.Objects.Select(o => o.Name));

        /// <summary>
        /// [deney-karsilastirma] A run's part solved at a moment: the run's world (its factors' levels, its seed) analysed with
        /// the part's stress up to the moment, the solved frame nearest it.
        /// </summary>
        private static (StressResult S, StressFrame F) PartAt((ExperimentResult R, WorldDocument World, ExperimentSpec Spec) e, int number, string id, double when)
        {
            var run = e.R.Runs[number - 1];
            var w = e.World.Clone();
            for (int f = 0; f < e.Spec.Factors.Count && f < run.Levels.Length; f++) ExperimentRunner.Apply(w, e.Spec.Factors[f].Target, run.Levels[f]);
            var settings = new AnalysisSettings
            {
                Duration = Math.Max(0.01, when), OutputRate = 200, Accuracy = AccuracyPreset.Fast, Seed = run.Seed, Clock = e.Spec.Clock,
                Stress = true, StressObjects = new List<string> { id }, StressInstants = 4
            };
            var result = AnalysisRun.Run(w, settings);
            var s = result.Stress.FirstOrDefault(x => x.ObjectId == id && x.Frames.Count > 0)
                ?? throw new ApiException(ApiException.NotFound, "the part '" + id + "' could not be solved for stress", "no_field", "object");
            return (s, s.Frames.OrderBy(f => Math.Abs(f.Time - when)).First());
        }

        /// <summary>
        /// [deney-karsilastirma] Node by node inside a part, on the first run's mesh: |σA − σB| (von Mises) or the distance
        /// between the deformed nodes; the second run's node for each is the one at the same place in the part (the same
        /// mesh when the geometry is the same, else the nearest).
        /// </summary>
        private static double[] InsideDifference(string quantity, StressResult sa, StressFrame fa, StressResult sb, StressFrame fb)
        {
            int n = sa.NodeCount;
            var match = new int[n];
            bool same = sa.NodeCount == sb.NodeCount && Enumerable.Range(0, n).All(i => (sa.Node(i) - sb.Node(i)).LengthSquared < 1e-18);
            for (int i = 0; i < n; i++)
            {
                if (same)
                {
                    match[i] = i;
                    continue;
                }

                var at = sa.Node(i);
                double d2 = double.MaxValue;
                for (int j = 0; j < sb.NodeCount; j++)
                {
                    double q = (sb.Node(j) - at).LengthSquared;
                    if (q < d2)
                    {
                        d2 = q;
                        match[i] = j;
                    }
                }
            }

            var v = new double[n];
            for (int i = 0; i < n; i++)
            {
                int j = match[i];
                if (quantity == "stress") v[i] = i < fa.VonMises.Length && j < fb.VonMises.Length ? Math.Abs(fa.VonMises[i] - fb.VonMises[j]) : double.NaN;
                else
                {
                    var pa = sa.Node(i) + (3 * i + 2 < fa.Displacement.Length ? new Vec3(fa.Displacement[3 * i], fa.Displacement[3 * i + 1], fa.Displacement[3 * i + 2]) : Vec3.Zero);
                    var pb = sb.Node(j) + (3 * j + 2 < fb.Displacement.Length ? new Vec3(fb.Displacement[3 * j], fb.Displacement[3 * j + 1], fb.Displacement[3 * j + 2]) : Vec3.Zero);
                    v[i] = (pa - pb).Length;
                }
            }

            return v;
        }
    }
}
