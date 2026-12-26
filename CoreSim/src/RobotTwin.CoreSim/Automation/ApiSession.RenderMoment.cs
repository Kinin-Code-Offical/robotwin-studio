using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Reports;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [render-olay] The replay drawn at the moment that matters: an event of the recording (before or after it by an offset)
    /// or a channel's peak, as well as a time; the bodies placed between the two samples around it (and the frame marked
    /// interpolated); the colours on a fixed scale (the whole recording's range unless given, a palette, linear or
    /// logarithmic), several overlays blended, a solved part drawn bent by its displacement magnified; and the object under
    /// a pixel (render.pick).
    /// </summary>
    public sealed partial class ApiSession
    {
        public static readonly string[] Palettes = { "heat", "viridis", "inferno", "coolwarm", "grey" };

        private static readonly string[] OverlayKinds = { "stress", "safety_factor", "displacement", "fatigue", "temperature", "speed", "velocity", "contact_forces", "streamlines", "strain", "heat_flux", "pressure", "principal_stress", "mode_shape", "current_density", "voltage_drop", "center_of_lift" };

        private static ApiException UnknownOverlay(string kind, string param)
        {
            var e = new ApiException(ApiException.InvalidParams, "'" + param + "': no overlay '" + kind + "' (" + string.Join(", ", OverlayKinds) + ")", "unknown_overlay", param) { Received = kind };
            if (ApiException.Closest(kind, OverlayKinds) is { } close) e.Suggestions.Add(close);
            return e;
        }

        private void AddRenderMomentMethods()
        {
            Add("render.pick", "{x, y, width=320, height=240, eye[x,y,z], target[x,y,z], fov_deg=60, time? | event: {code?, source?, index=0, offset_s?} | peak: {channel, of: max|min, offset_s?}, offset_s?, overlay?: " + string.Join("|", TintKinds) + ", range_max?, style?: flat|real (as render.frame: unasked, a colour picture's), hide?[objects]} → {hit, object, name, class, point, normal, distance, ray, value?, unit?} — what a picture's pixel sees: the live world, or the last analysis' replay at time", RenderPick);
        }

        /// <summary>The time a frame is asked for: time, an event of the recording (+ offset_s) or a channel's peak; and what it was.</summary>
        private (double Time, JsonObject? Moment) MomentOf(AnalysisResult r, JsonObject? p)
        {
            var store = r.Channels;
            double start = store.Count > 0 ? 0 : 0, end = store.Count > 0 ? store.Time(store.Count - 1) - store.Time(0) : 0;
            double t;
            JsonObject? moment = null;
            if (J.Get(p, "event") is JsonObject ev)
            {
                string? code = J.Str(ev, "code"), source = J.Str(ev, "source");
                var recorded = r.Events.Select(e => e.Code).Where(c => c.Length > 0).Distinct().ToList();
                if (code != null && !recorded.Contains(code))
                {
                    var e = new ApiException(ApiException.InvalidParams, "'event.code': the recording has no '" + code + "' event" + (recorded.Count > 0 ? " (it has: " + string.Join(", ", recorded.Take(12)) + ")" : string.Empty), "unknown_event", "event.code") { Received = code };
                    if (ApiException.Closest(code, recorded) is { } close) e.Suggestions.Add(close);
                    foreach (var c in recorded)
                        if (e.Suggestions.Count < 5 && !e.Suggestions.Contains(c)) e.Suggestions.Add(c);
                    throw e;
                }

                string? sourceId = source != null ? (_analysisWorld != null && TryObjectId(source) is { } id ? id : source) : null;
                var matches = r.Events.Where(x => (code == null || x.Code == code) && (sourceId == null || string.Equals(x.Source, sourceId, StringComparison.OrdinalIgnoreCase))).ToList();
                int index = J.Int(ev, "index") ?? 0;
                int k = index < 0 ? matches.Count + index : index;
                if (k < 0 || k >= matches.Count)
                    throw new ApiException(ApiException.InvalidParams, "'event.index': the recording has " + matches.Count + " such event" + (matches.Count == 1 ? string.Empty : "s"), "out_of_range", "event.index") { Received = index };
                var hit = matches[k];
                double offset = J.Num(ev, "offset_s", -1e6, 1e6) ?? J.Num(p, "offset_s", -1e6, 1e6) ?? 0;
                t = hit.Time - (store.Count > 0 ? store.Time(0) : 0) + offset;
                moment = new JsonObject { ["event"] = new JsonObject { ["time"] = J.N(hit.Time), ["code"] = hit.Code, ["source"] = hit.Source, ["kind"] = hit.Kind, ["index"] = k }, ["offset_s"] = J.N(offset) };
            }
            else if (J.Get(p, "peak") is JsonObject pk)
            {
                var c = r.Channels.Find(J.ReqStr(pk, "channel")) ?? throw ApiException.Missing("channel", J.ReqStr(pk, "channel"), r.Channels.Channels.Select(x => x.Name));
                string of = J.Str(pk, "of") ?? "max";
                if (of != "max" && of != "min") throw ApiException.BadParam("peak.of", "max or min");
                var (tt, yy) = ChannelQuery.Window(store.TimeArray(), c.ToArray(), double.NegativeInfinity, double.PositiveInfinity);
                if (yy.Length == 0) throw ApiException.Missing("sample", c.Name);
                var (v, at) = of == "max" ? ChannelQuery.Max(tt, yy) : ChannelQuery.Min(tt, yy);
                double offset = J.Num(pk, "offset_s", -1e6, 1e6) ?? J.Num(p, "offset_s", -1e6, 1e6) ?? 0;
                t = at - store.Time(0) + offset;
                moment = new JsonObject { ["peak"] = new JsonObject { ["channel"] = c.Name, ["of"] = of, ["time"] = J.N(at), ["value"] = J.N(v), ["unit"] = c.UnitEnglish }, ["offset_s"] = J.N(offset) };
            }
            else t = J.Num(p, "time", -1e9, 1e9) ?? 0;

            if (store.Count > 0 && (t < start - 1e-9 || t > end + 1e-9))
                throw new ApiException(ApiException.InvalidParams, "the moment " + t.ToString("0.####", CultureInfo.InvariantCulture) + " s is outside the recording (0 … " + end.ToString("0.####", CultureInfo.InvariantCulture) + " s)", "out_of_range", moment != null ? "offset_s" : "time")
                {
                    Received = J.N(t), Expected = new JsonObject { ["type"] = "number", ["min"] = 0, ["max"] = J.N(end) },
                };
            return (t, moment);
        }

        private string? TryObjectId(string key)
        {
            try
            {
                return ObjectId(key);
            }
            catch (ApiException)
            {
                return null;
            }
        }

        /// <summary>
        /// Every recorded body placed between sample <paramref name="i"/> and the next as time <paramref name="t"/> falls
        /// between them (position linear, orientation by the shorter arc); true when the moment is not a sample's own.
        /// </summary>
        private static bool BlendPoses(AnalysisResult r, WorldRunner replay, int i, double t)
        {
            var store = r.Channels;
            if (store.Count < 2 || i < 0 || i + 1 >= store.Count) return false;
            double t0 = store.Time(i) - store.Time(0), t1 = store.Time(i + 1) - store.Time(0);
            double w = t1 > t0 ? (t - t0) / (t1 - t0) : 0;
            if (!(w > 1e-6)) return false;
            w = Math.Min(1, w);
            if (replay.Replay is { } moment) moment.Value = name => RecordedValue(store, name, i, w);
            PlaceAt(store, replay, i, w);
            return true;
        }

        /// <summary>[hucre-model] The recorded bodies and machines at sample <paramref name="i"/>, or <paramref name="w"/> of the way to the next.</summary>
        private static void PlaceAt(Analysis.Recording.ChannelStore store, WorldRunner replay, int i, double w)
        {
            (Vec3, Quat)? PoseOf(string id)
            {
                if (AnalysisRun.RecordedPose(store, id, i) is not { } a) return null;
                if (!(w > 0) || AnalysisRun.RecordedPose(store, id, i + 1) is not { } b) return (a.Position, a.Orientation);
                var qa = a.Orientation;
                var qb = b.Orientation;
                double dot = qa.W * qb.W + qa.X * qb.X + qa.Y * qb.Y + qa.Z * qb.Z, s = dot < 0 ? -1 : 1;
                var q = new Quat(qa.W + (s * qb.W - qa.W) * w, qa.X + (s * qb.X - qa.X) * w, qa.Y + (s * qb.Y - qa.Y) * w, qa.Z + (s * qb.Z - qa.Z) * w);
                double norm = Math.Sqrt(q.W * q.W + q.X * q.X + q.Y * q.Y + q.Z * q.Z);
                return (a.Position + (b.Position - a.Position) * w, norm > 1e-12 ? q.Normalized() : qa);
            }

            replay.PlaceRecorded(PoseOf, name => RecordedValue(store, name, i, w));
        }

        /// <summary>
        /// [hucre-model] A channel at sample <paramref name="i"/>, or <paramref name="w"/> of the way to the next one: a carton's or a
        /// machine's place between the two, a switch as it was at the first. NaN where nothing was recorded.
        /// </summary>
        private static double RecordedValue(Analysis.Recording.ChannelStore store, string name, int i, double w)
        {
            if (store.Find(name) is not { } c || i < 0 || i >= c.Count) return double.NaN;
            double a = c[i];
            if (!(w > 0) || i + 1 >= c.Count || double.IsNaN(c[i + 1])) return a;
            if (name.StartsWith("machine/", StringComparison.Ordinal) && Sandbox.CellState.Steps(name.Substring(name.LastIndexOf('/') + 1))) return a;
            return a + (c[i + 1] - a) * w;
        }

        private IReadOnlyList<string>? _replaySpawned;

        /// <summary>[hucre-model] The parts the feeders brought in during a recording, by their names.</summary>
        private static List<string> SpawnedIn(Analysis.Recording.ChannelStore store)
        {
            const string first = "spawn/", last = "/px";
            return store.Channels.Select(c => c.Name).Where(n => n.StartsWith(first, StringComparison.Ordinal) && n.EndsWith(last, StringComparison.Ordinal))
                .Select(n => n.Substring(first.Length, n.Length - first.Length - last.Length)).ToList();
        }

        /// <summary>The overlays asked for: overlay (one) or overlays [{kind, alpha}].</summary>
        private static List<(string Kind, double Alpha)> OverlaysOf(JsonObject? p)
        {
            var list = new List<(string, double)>();
            if (J.Get(p, "overlays") is JsonArray a)
            {
                for (int k = 0; k < a.Count; k++)
                {
                    if (!(a[k] is JsonObject o)) throw ApiException.BadParam("overlays[" + k + "]", "expected {kind, alpha}");
                    string kind = J.ReqStr(o, "kind");
                    if (!OverlayKinds.Contains(kind)) throw UnknownOverlay(kind, "overlays[" + k + "].kind");
                    list.Add((kind, J.Num(o, "alpha", 0, 1) ?? 1));
                }
            }
            else if (J.Str(p, "overlay") is { } one && one != "none")
            {
                if (!OverlayKinds.Contains(one)) throw UnknownOverlay(one, "overlay");
                list.Add((one, 1));
            }

            return list;
        }

        /// <summary>The scale asked for over a range: min, max, palette, log.</summary>
        private static (double Low, double High, string Palette, bool Log) ScaleOf(JsonObject? p, double low, double high)
        {
            if (!(J.Get(p, "scale") is JsonObject s)) return (low, high, "heat", false);
            double lo = J.Num(s, "min", -1e300, 1e300) ?? low, hi = J.Num(s, "max", -1e300, 1e300) ?? high;
            if (!(hi > lo)) throw ApiException.BadParam("scale.max", "must be above scale.min");
            string palette = J.Str(s, "palette") ?? "heat";
            if (!Palettes.Contains(palette)) throw ApiException.UnknownName("palette", palette, Palettes, "scale.palette", "invalid_param");
            bool log = J.Bool(s, "log", false);
            if (log && !(lo > 0)) throw ApiException.BadParam("scale.min", "a logarithmic scale starts above 0");
            return (lo, hi, palette, log);
        }

        /// <summary>Where a value falls on a scale, 0 … 1 (held at its ends).</summary>
        private static double OnScale(double v, double low, double high, bool log)
        {
            double f = log ? (Math.Log(Math.Max(v, 1e-300)) - Math.Log(low)) / (Math.Log(high) - Math.Log(low)) : (v - low) / Math.Max(1e-300, high - low);
            return double.IsNaN(f) ? 0 : Math.Max(0, Math.Min(1, f));
        }

        /// <summary>[analiz-katmanlari] A value's colour on its layer's scale (a safety factor's low end red).</summary>
        private static (double R, double G, double B) LayerColour(string kind, double v, double low, double high, string palette, bool log)
        {
            double f = OnScale(v, low, high, log);
            return PaletteColour(palette, Reversed(kind) ? 1 - f : f);
        }

        /// <summary>A palette's colour at 0 … 1.</summary>
        public static (double R, double G, double B) PaletteColour(string palette, double f)
        {
            if (palette == "heat") return Heat(f);
            (double, double, double)[] stops = palette switch
            {
                "viridis" => new[] { (0.267, 0.005, 0.329), (0.229, 0.322, 0.546), (0.128, 0.567, 0.551), (0.369, 0.789, 0.383), (0.993, 0.906, 0.144) },
                "inferno" => new[] { (0.001, 0.000, 0.014), (0.341, 0.062, 0.429), (0.735, 0.216, 0.330), (0.978, 0.557, 0.035), (0.988, 0.998, 0.645) },
                "coolwarm" => new[] { (0.230, 0.299, 0.754), (0.552, 0.690, 0.996), (0.865, 0.865, 0.865), (0.958, 0.604, 0.482), (0.706, 0.016, 0.150) },
                _ => new[] { (0.0, 0.0, 0.0), (1.0, 1.0, 1.0) },
            };
            f = double.IsNaN(f) ? 0 : Math.Max(0, Math.Min(1, f));
            double x = f * (stops.Length - 1);
            int i = Math.Min(stops.Length - 2, (int)Math.Floor(x));
            double u = x - i;
            var (r0, g0, b0) = stops[i];
            var (r1, g1, b1) = stops[i + 1];
            return (r0 + (r1 - r0) * u, g0 + (g1 - g0) * u, b0 + (b1 - b0) * u);
        }

        // ---------------------------------------------------------------- the object under a pixel

        private JsonNode RenderPick(JsonObject? p)
        {
            int w = J.Int(p, "width") ?? 320, h = J.Int(p, "height") ?? 240;
            if (w < 8 || w > 4096) throw ApiException.BadParam("width", "must be within 8 … 4096");
            if (h < 8 || h > 4096) throw ApiException.BadParam("height", "must be within 8 … 4096");
            double x = J.Num(p, "x", 0, w - 1e-9) ?? throw ApiException.BadParam("x", "expected the pixel's column, 0 … width − 1");
            double y = J.Num(p, "y", 0, h - 1e-9) ?? throw ApiException.BadParam("y", "expected the pixel's row, 0 … height − 1");
            var eye = J.Vec(p, "eye", 1e4) ?? throw ApiException.BadParam("eye", "expected [x, y, z]");
            var target = J.Vec(p, "target", 1e4) ?? throw ApiException.BadParam("target", "expected [x, y, z]");
            if ((target - eye).Length < 1e-6) throw ApiException.BadParam("eye", "must not be the target");
            double fov = J.Num(p, "fov_deg", 5, 170) ?? 60;
            string? overlay = J.Str(p, "overlay");
            if (overlay != null && !TintKinds.Contains(overlay)) throw UnknownOverlay(overlay, "overlay");

            SimRunner runner;
            Dictionary<string, double>? values = null;
            string unit = string.Empty;
            double? replayTime = null;
            if (J.Get(p, "time") != null || J.Get(p, "event") != null || J.Get(p, "peak") != null)
            {
                var r = AnalysisOrThrow();
                var (t, _) = MomentOf(r, p);
                int i = r.Channels.Count > 0 ? AnalysisRun.SampleAt(r.Channels, t + 1e-7) : 0;
                var replay = ReplayAt(r, i);
                BlendPoses(r, replay, i, t);
                runner = replay;
                replayTime = t;
                if (overlay != null) (values, _, _, unit) = OverlayValues(r, overlay, t, i);
            }
            else
            {
                runner = R;
                if (overlay != null) throw ApiException.BadParam("overlay", "an overlay is read of the last analysis: give time (or event, peak)");
            }

            double f = w / 2.0 / Math.Tan(fov * Math.PI / 360);
            double nx = (x + 0.5 - w / 2.0) / f, ny = (y + 0.5 - h / 2.0) / f;   // RayCamera's pinhole
            var ray = LookAt(eye, target).Rotate(new Vec3(1, -nx, -ny).Normalized());
            double max = J.Num(p, "range_max", 0.1, 1e4) ?? Math.Max(20, (target - eye).Length * 4);
            // [arac-resmi] what the picture shows there: a part drawn by its own model is met by it, not by the body the physics holds it by
            var hidden = HiddenOf(p);
            var surfaces = runner.VisualSurfaces(Lifelike(p, flat: overlay != null)).Where(s => hidden == null || !hidden.Contains(s.Key)).ToList();
            var past = new HashSet<string>(surfaces.Where(s => s.ReplacesBody).Select(s => s.Key).Concat(hidden ?? Enumerable.Empty<string>()), StringComparer.OrdinalIgnoreCase);
            bool hit = past.Count == 0 ? runner.Raycast(eye, ray, max, null, out var hh) : runner.RaycastWhere(eye, ray, max, b => !past.Contains(runner.LabelOf(b).Id), out hh);
            var o = new JsonObject { ["ray"] = J.V(ray) };
            if (replayTime is { } rt) o["time"] = J.N(rt);
            string? key = null, name = null, cls = null;
            if (hit)
            {
                if (hh.Body != null)
                {
                    var label = runner.LabelOf(hh.Body);
                    (cls, key, name) = (label.Class, label.Id, label.Name);
                }
                else (cls, key, name) = ("floor", "floor", "floor");
            }

            foreach (var s in surfaces)
            {
                if (!s.Raycast(eye, ray, hit ? hh.Distance : max, out var sh)) continue;
                if (hit && sh.Distance >= hh.Distance) continue;
                hit = true;
                hh = new SceneRayHit { Distance = sh.Distance, Point = sh.Point, Normal = sh.Normal.Dot(ray) > 0 ? -sh.Normal : sh.Normal };
                (cls, key, name) = (s.Class, s.Key, s.Name);
            }

            o["hit"] = hit;
            if (!hit) return o;
            o["object"] = key;
            o["name"] = name;
            o["class"] = cls;
            o["point"] = J.V(hh.Point);
            o["normal"] = J.V(hh.Normal);
            o["distance"] = J.N(hh.Distance);
            if (values != null && key != null && values.TryGetValue(key, out double v))
            {
                o["value"] = J.N(v);
                o["unit"] = unit;
            }

            return o;
        }

        /// <summary>An overlay's value of every object it reads at a moment, its range over the whole recording and unit.</summary>
        private static (Dictionary<string, double> Values, double Low, double High, string Unit) OverlayValues(AnalysisResult r, string kind, double time, int i) => kind switch
        {
            "stress" => StressValues(r, time),
            "fatigue" => FatigueValues(r),
            "temperature" => TemperatureValues(r, time),
            "speed" or "velocity" => SpeedValues(r, i),
            "safety_factor" => (r.Stress.Where(s => s.Frames.Count > 0).ToDictionary(s => s.ObjectId, s => Nearest(s, time).UsedMost(s.Yield) is var used && used > 0 ? Math.Min(1e3, 1 / used) : 1e3), 0.0, 3.0, "×"),
            "displacement" => (r.Stress.Where(s => s.Frames.Count > 0).ToDictionary(s => s.ObjectId, s => Nearest(s, time).MaxDisplacement), 0.0,
                Math.Max(1e-9, r.Stress.SelectMany(s => s.Frames).Select(f => f.MaxDisplacement).Where(double.IsFinite).DefaultIfEmpty(0).Max()), "m"),
            // [analiz-katmanlari-kalan] from the solved parts' nodes, the temperature fields' cells and the liquids' pressure
            "strain" => NodeLayer(r, time, f => f.EquivalentStrain, "m/m"),
            "principal_stress" => NodeLayer(r, time, f => f.Principal1, "Pa"),
            "mode_shape" => (r.Stress.Where(s => ModeShape(s) != null).ToDictionary(s => s.ObjectId, _ => 1.0), 0.0, 1.0, ""),
            "heat_flux" => HeatFluxValues(r, time),
            "pressure" => PressureValues(r, time),
            _ => throw UnknownOverlay(kind, "overlay"),
        };

        private static (Dictionary<string, double>, double, double, string) NodeLayer(AnalysisResult r, double time, Func<Analysis.NodalFields, double[]> pick, string unit)
        {
            var values = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
            foreach (var s in r.Stress.Where(x => x.Frames.Count > 0))   // a beam gives its strain (stress over modulus), not its principal stresses
            {
                var a = pick(Analysis.NodalFields.Of(s, Nearest(s, time))).Where(double.IsFinite).ToList();
                if (a.Count == 0) continue;
                values[s.ObjectId] = a.Max();
                lo = Math.Min(lo, a.Min());
                hi = Math.Max(hi, a.Max());
            }

            if (values.Count == 0) return (values, 0, 1, unit);
            if (unit == "m/m") lo = 0;
            return (values, lo, hi > lo ? hi : lo + 1e-12, unit);
        }

        /// <summary>[analiz-katmanlari-kalan] The heat flux at a point of a part's temperature field: k |∇T|, the gradient from the neighbouring cells.</summary>
        private static double HeatFluxAt(HeatFieldTrack f, Vec3 local, double time, double k)
        {
            var d = f.Grid.CellSize;
            double T(Vec3 q) => f.Cell(f.Grid.CellAt(q), time);
            double gx = (T(local + new Vec3(d.X, 0, 0)) - T(local - new Vec3(d.X, 0, 0))) / (2 * d.X);
            double gy = (T(local + new Vec3(0, d.Y, 0)) - T(local - new Vec3(0, d.Y, 0))) / (2 * d.Y);
            double gz = (T(local + new Vec3(0, 0, d.Z)) - T(local - new Vec3(0, 0, d.Z))) / (2 * d.Z);
            return k * Math.Sqrt(gx * gx + gy * gy + gz * gz);
        }

        private static double ConductivityOf(AnalysisResult r, string objectId) =>
            Analysis.Fem.StructuralMaterial.For(r.Stress.FirstOrDefault(s => s.ObjectId == objectId)?.Material).Conductivity;

        private static (Dictionary<string, double>, double, double, string) HeatFluxValues(AnalysisResult r, double time)
        {
            var values = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in r.HeatFields.Where(x => x.Frames.Count > 0))
            {
                double k = f.Conductivity > 0 ? f.Conductivity : 0.2, best = 0;
                for (int c = 0; c < f.Grid.Count; c++) best = Math.Max(best, HeatFluxAt(f, f.Grid.Centre(c), time, k));
                values[f.ObjectId] = best;
            }

            return (values, 0, Math.Max(1e-9, values.Values.DefaultIfEmpty(0).Max()), "W/m²");
        }

        private static (Dictionary<string, double>, double, double, string) PressureValues(AnalysisResult r, double time)
        {
            var values = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            if (r.Pressure is { } p && p.Times.Count > 0)
            {
                int k = NearestIndex(p.Times, time);
                foreach (var g in p.Frames[k].GroupBy(x => x.ObjectId)) values[g.Key] = g.Max(x => (double)x.Pressure);
            }

            double hi = r.Pressure?.Frames.SelectMany(f => f).Select(x => (double)x.Pressure).DefaultIfEmpty(0).Max() ?? 0;
            return (values, 0, Math.Max(1e-9, hi), "Pa");
        }

        private static int NearestIndex(List<double> times, double t)
        {
            int best = 0;
            for (int i = 1; i < times.Count; i++)
                if (Math.Abs(times[i] - t) < Math.Abs(times[best] - t)) best = i;
            return best;
        }
    }
}
