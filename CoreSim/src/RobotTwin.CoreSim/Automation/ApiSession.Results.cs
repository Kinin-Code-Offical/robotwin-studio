using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Recording;
using RobotTwin.CoreSim.Analysis.Reports;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [sonuc-sorgu] Questions asked of the last analysis instead of reading its every sample: a channel's extremes, mean,
    /// RMS, integral, derivative, percentile, crossings, settling, overshoot, frequencies, correlation and phase
    /// (Analysis/Reports/ChannelQuery); a field's value at points, along a line or over a plane (temperature inside a part,
    /// stress and displacement in a solved part, the air's velocity and pressure); and the run's important happenings found
    /// by themselves (Analysis/Reports/Findings).
    /// </summary>
    public sealed partial class ApiSession
    {
        private static readonly string[] QueryOps =
            { "min", "max", "mean", "rms", "integral", "derivative", "percentile", "crossings", "time_above", "settling", "overshoot", "fft", "correlation", "phase" };

        private static readonly string[] FieldKinds = { "temperature", "stress", "displacement", "velocity", "pressure" };

        private void AddResultMethods()
        {
            Add("analysis.query", "{channel | channels[], op: min|max|mean|rms|integral|derivative|percentile|crossings|time_above|settling|overshoot|fft|correlation|phase, from?, to?, p?: number, level?: number, direction?: up|down|both, band=0.02, with?, hz?: number, max_peaks=5, max=2000} → {channel, op, value, unit, at?, times?, peaks?, samples, rate_hz} | [the same of each of channels]", AnalysisQuery);
            Add("analysis.field", "{kind: temperature|stress|displacement|velocity|pressure, object?, time?, at: [x,y,z] | {from[x,y,z], to[x,y,z], n: integer} | {origin, normal, size, n: integer}} → {kind, unit, time, frame, points[], values[], vectors?[]}", AnalysisField);
            Add("analysis.findings", "{severity?: critical|warning|info, kinds?[]} → [{code, time, until?, objects[], severity, value, unit, limit, count, message}]", AnalysisFindings);
        }

        private JsonNode AnalysisQuery(JsonObject? p)
        {
            var r = AnalysisOrThrow();
            var names = J.StrList(p, "channels");
            if (names.Count == 0) return Query(r, J.ReqStr(p, "channel"), p);
            if (names.Count > 64) throw ApiException.BadParam("channels", "at most 64 channels at once");
            return new JsonArray(names.Select(n => (JsonNode)Query(r, n, p)).ToArray());
        }

        private static Channel ChannelOrThrow(AnalysisResult r, string name) =>
            r.Channels.Find(name) ?? throw ApiException.Missing("channel", name, r.Channels.Channels.Select(c => c.Name));

        private static JsonObject Query(AnalysisResult r, string name, JsonObject? p)
        {
            var c = ChannelOrThrow(r, name);
            string op = J.ReqStr(p, "op");
            if (!QueryOps.Contains(op)) throw ApiException.UnknownName("operation", op, QueryOps, "op", "invalid_param");
            double from = J.Num(p, "from", -1e9, 1e9) ?? double.NegativeInfinity, to = J.Num(p, "to", -1e9, 1e9) ?? double.PositiveInfinity;
            var time = r.Channels.TimeArray();
            var (t, y) = ChannelQuery.Window(time, c.ToArray(), from, to);
            var o = new JsonObject
            {
                ["channel"] = c.Name, ["op"] = op, ["samples"] = y.Length,
                ["rate_hz"] = J.N(y.Length > 1 ? (y.Length - 1) / (t[^1] - t[0]) : double.NaN),
            };
            if (y.Length == 0)
            {
                o["value"] = null;
                o["unit"] = c.UnitEnglish;
                return o;
            }

            double Need(string key, double lo, double hi) =>
                J.Num(p, key, lo, hi) ?? throw new ApiException(ApiException.InvalidParams, "'" + key + "': op '" + op + "' needs it", "invalid_param", key) { Expected = new JsonObject { ["type"] = "number", ["min"] = lo, ["max"] = hi } };

            (double[] T, double[] Y) Other()
            {
                var w = ChannelOrThrow(r, J.ReqStr(p, "with"));
                return ChannelQuery.Window(time, w.ToArray(), from, to);
            }

            string unit = c.UnitEnglish;
            switch (op)
            {
                case "min":
                case "max":
                    var (v, at) = op == "min" ? ChannelQuery.Min(t, y) : ChannelQuery.Max(t, y);
                    o["value"] = J.N(v);
                    o["at"] = J.N(at);
                    break;
                case "mean": o["value"] = J.N(ChannelQuery.Mean(t, y)); break;
                case "rms": o["value"] = J.N(ChannelQuery.Rms(t, y)); break;
                case "integral":
                    o["value"] = J.N(ChannelQuery.Integral(t, y));
                    unit = Times(c.UnitEnglish, "s");
                    break;
                case "derivative":
                {
                    var d = Numerics(t, y);
                    int max = J.Int(p, "max") ?? 2000;
                    if (max < 2 || max > 200000) throw ApiException.BadParam("max", "must be within 2 … 200000");
                    int every = Math.Max(1, (int)Math.Ceiling(d.Length / (double)max));
                    var keep = Enumerable.Range(0, d.Length).Where(i => i % every == 0 || i == d.Length - 1).ToList();
                    o["time"] = J.Arr(keep.Select(i => t[i]));
                    o["values"] = J.Arr(keep.Select(i => d[i]));
                    o["every"] = every;
                    unit = Per(c.UnitEnglish, "s");
                    break;
                }

                case "percentile":
                    o["value"] = J.N(ChannelQuery.Percentile(y, Need("p", 0, 100)));
                    break;
                case "crossings":
                {
                    string direction = J.Str(p, "direction") ?? "both";
                    if (direction != "up" && direction != "down" && direction != "both") throw ApiException.BadParam("direction", "up, down or both");
                    var times = ChannelQuery.Crossings(t, y, Need("level", -1e300, 1e300), direction);
                    o["value"] = times.Count;
                    o["times"] = J.Arr(times.Take(10000));
                    unit = string.Empty;
                    break;
                }

                case "time_above":
                    o["value"] = J.N(ChannelQuery.TimeAbove(t, y, Need("level", -1e300, 1e300)));
                    unit = "s";
                    break;
                case "settling":
                    o["value"] = J.N(ChannelQuery.Settling(t, y, J.Num(p, "band", 1e-6, 1) ?? 0.02));
                    o["final"] = J.N(y[^1]);
                    unit = "s";
                    break;
                case "overshoot":
                    o["value"] = J.N(ChannelQuery.Overshoot(y));
                    unit = "%";
                    break;
                case "fft":
                {
                    var peaks = ChannelQuery.Peaks(t, y, J.Int(p, "max_peaks") is int k ? Math.Max(1, Math.Min(50, k)) : 5);
                    o["peaks"] = new JsonArray(peaks.Select(x => (JsonNode)new JsonObject { ["hz"] = J.N(x.Hz), ["amplitude"] = J.N(x.Amplitude) }).ToArray());
                    o["value"] = peaks.Count > 0 ? J.N(peaks[0].Hz) : null;
                    o["amplitude_unit"] = c.UnitEnglish;
                    unit = "Hz";
                    break;
                }

                case "correlation":
                {
                    var (t2, y2) = Other();
                    o["with"] = J.Str(p, "with");
                    o["value"] = J.N(ChannelQuery.Correlation(t, y, t2, y2));
                    unit = string.Empty;
                    break;
                }

                case "phase":
                {
                    var (t2, y2) = Other();
                    o["with"] = J.Str(p, "with");
                    double hz = Need("hz", 1e-9, 1e9);
                    o["hz"] = J.N(hz);
                    o["value"] = J.N(ChannelQuery.Phase(t, y, t2, y2, hz));
                    unit = "°";
                    break;
                }
            }

            o["unit"] = unit;
            return o;
        }

        private static double[] Numerics(double[] t, double[] y) => RobotTwin.CoreSim.Analysis.Numerics.Spectral.Derivative(t, y);

        private static string Times(string unit, string by) => unit.Length == 0 ? by : unit + "·" + by;

        private static string Per(string unit, string by) => (unit.Length == 0 ? "1" : unit) + "/" + by;

        // ---------------------------------------------------------------- fields

        private JsonNode AnalysisField(JsonObject? p)
        {
            var r = AnalysisOrThrow();
            string kind = J.ReqStr(p, "kind");
            if (!FieldKinds.Contains(kind)) throw ApiException.UnknownName("field", kind, FieldKinds, "kind", "invalid_param");
            var points = FieldPoints(J.Get(p, "at"));
            double? asked = J.Num(p, "time", -1e9, 1e9);
            var values = new List<double>(points.Count);
            List<Vec3?>? vectors = kind == "displacement" || kind == "velocity" ? new List<Vec3?>() : null;
            string unit, frame;
            double time;
            string? objectId = null;

            if (kind == "temperature")
            {
                string key = J.ReqStr(p, "object");
                var f = r.HeatFields.FirstOrDefault(x => x.ObjectId == key || string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase))
                        ?? throw ApiException.Missing("heat_field", key, r.HeatFields.Select(x => x.Name));
                objectId = f.ObjectId;
                time = asked ?? (f.Times.Count > 0 ? f.Times[^1] : 0);
                var g = f.Grid;
                foreach (var q in points)
                {
                    var b = f.Turn.InverseRotate(q - f.Offset);
                    bool inside = b.X >= g.Min.X - 1e-9 && b.Y >= g.Min.Y - 1e-9 && b.Z >= g.Min.Z - 1e-9 && b.X <= g.Max.X + 1e-9 && b.Y <= g.Max.Y + 1e-9 && b.Z <= g.Max.Z + 1e-9;
                    values.Add(inside ? f.At(q, time) : double.NaN);
                }

                unit = "°C";
                frame = "object";
            }
            else if (kind == "stress" || kind == "displacement")
            {
                string key = J.ReqStr(p, "object");
                var s = r.Stress.FirstOrDefault(x => x.ObjectId == key || string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase))
                        ?? throw ApiException.Missing("solved_part", key, r.Stress.Select(x => x.Name));
                if (s.Frames.Count == 0) throw ApiException.Missing("stress_frame", key);
                objectId = s.ObjectId;
                var fr = Nearest(s, asked ?? s.Frames[^1].Time);
                time = fr.Time;
                foreach (var q in points)
                {
                    var b = s.BodyTurn.InverseRotate(q - s.BodyOffset);
                    var (nodes, weights) = InPart(s, b);
                    if (nodes == null)
                    {
                        values.Add(double.NaN);
                        vectors?.Add(null);
                        continue;
                    }

                    double sum = 0;
                    var d = Vec3.Zero;
                    for (int k = 0; k < nodes.Length; k++)
                    {
                        int n = nodes[k];
                        sum += weights[k] * (n < fr.VonMises.Length ? fr.VonMises[n] : double.NaN);
                        if (3 * n + 2 < fr.Displacement.Length) d += weights[k] * new Vec3(fr.Displacement[3 * n], fr.Displacement[3 * n + 1], fr.Displacement[3 * n + 2]);
                    }

                    d = s.BodyTurn.Rotate(d);   // the object's axes
                    values.Add(kind == "stress" ? sum : d.Length);
                    vectors?.Add(d);
                }

                unit = kind == "stress" ? "Pa" : "m";
                frame = "object";
            }
            else
            {
                var frames = r.AeroFrames.Count > 0 ? r.AeroFrames.ToList() : r.Aero != null ? new List<CfdResult> { r.Aero } : new List<CfdResult>();
                if (frames.Count == 0) throw ApiException.Missing("flow_frame", "time");
                var c = frames.OrderBy(a => Math.Abs(a.Time - (asked ?? frames[^1].Time))).First();
                var air = AirField.Of(c) ?? throw new ApiException(ApiException.Unsupported, "The flow round " + c.Name + " is a 2D slice: its field is read with analysis.flow", "unsupported");
                time = c.Time;
                foreach (var q in points)
                {
                    if (air.TrySample(q, out var v, out double pr, out _))
                    {
                        values.Add(kind == "pressure" ? pr : v.Length);
                        vectors?.Add(v);
                    }
                    else
                    {
                        values.Add(double.NaN);
                        vectors?.Add(null);
                    }
                }

                unit = kind == "pressure" ? "Pa" : "m/s";
                frame = "world";
            }

            var o = new JsonObject
            {
                ["kind"] = kind, ["object"] = objectId, ["unit"] = unit, ["time"] = J.N(time), ["frame"] = frame,
                ["points"] = new JsonArray(points.Select(q => (JsonNode)J.V(q)).ToArray()),
                ["values"] = new JsonArray(values.Select(v => J.N(v)).ToArray()),
            };
            if (vectors != null) o["vectors"] = new JsonArray(vectors.Select(v => v is { } x ? (JsonNode)J.V(x) : null).ToArray());
            if (points.Count == 1) o["value"] = J.N(values[0]);
            return o;
        }

        /// <summary>The points a field is read at: one, n along a line, or n × n over a square of a plane.</summary>
        private static List<Vec3> FieldPoints(JsonNode? at)
        {
            if (at is JsonArray)
                return new List<Vec3> { J.Vec(new JsonObject { ["at"] = at.DeepClone() }, "at")!.Value };
            if (!(at is JsonObject o)) throw ApiException.BadParam("at", "expected [x, y, z], {from, to, n} or {origin, normal, size, n}");
            int N(int fallback, int max)
            {
                int n = J.Int(o, "n") ?? fallback;
                if (n < 1 || n > max) throw ApiException.BadParam("at.n", "must be within 1 … " + max);
                return n;
            }

            var list = new List<Vec3>();
            if (J.Get(o, "from") != null)
            {
                var a = J.Vec(o, "from")!.Value;
                var b = J.Vec(o, "to") ?? throw ApiException.BadParam("at.to", "expected [x, y, z]");
                int n = N(20, 10000);
                for (int i = 0; i < n; i++) list.Add(n == 1 ? a : a + (b - a) * (i / (double)(n - 1)));
                return list;
            }

            var origin = J.Vec(o, "origin") ?? throw ApiException.BadParam("at", "expected [x, y, z], {from, to, n} or {origin, normal, size, n}");
            var normal = J.Vec(o, "normal") ?? new Vec3(0, 0, 1);
            if (!(normal.Length > 1e-12)) throw ApiException.BadParam("at.normal", "must not be zero");
            normal = normal.Normalized();
            double size = J.Num(o, "size", 1e-9, 1e6) ?? throw ApiException.BadParam("at.size", "expected the square's side (m)");
            int m = N(10, 200);
            var u = Math.Abs(normal.Z) < 0.9 ? new Vec3(0, 0, 1).Cross(normal).Normalized() : new Vec3(1, 0, 0).Cross(normal).Normalized();
            var v = normal.Cross(u);
            for (int j = 0; j < m; j++)
                for (int i = 0; i < m; i++)
                {
                    double fu = m == 1 ? 0 : i / (double)(m - 1) - 0.5, fv = m == 1 ? 0 : j / (double)(m - 1) - 0.5;
                    list.Add(origin + u * (fu * size) + v * (fv * size));
                }

            return list;
        }

        /// <summary>
        /// The nodes round a point of a solved part (its body frame) and their weights: the tetrahedron holding it, by its
        /// corners' barycentric weights; a beam's nearest node within an element's length. Null outside the part.
        /// </summary>
        private static (int[]? Nodes, double[] Weights) InPart(StressResult s, Vec3 p)
        {
            if (s.Method == "beam")
            {
                int best = -1;
                double near = double.MaxValue;
                for (int i = 0; i < s.NodeCount; i++)
                {
                    double d = (s.Node(i) - p).LengthSquared;
                    if (d < near)
                    {
                        near = d;
                        best = i;
                    }
                }

                double reach = s.ElementSize > 0 ? s.ElementSize : 0.01;
                return best >= 0 && Math.Sqrt(near) <= reach ? (new[] { best }, new[] { 1.0 }) : (null, Array.Empty<double>());
            }

            int per = s.NodesPerElement;
            for (int e = 0; e + per <= s.Elements.Length; e += per)
            {
                int a = s.Elements[e], b = s.Elements[e + 1], c = s.Elements[e + 2], d = s.Elements[e + 3];
                Vec3 pa = s.Node(a), pb = s.Node(b), pc = s.Node(c), pd = s.Node(d);
                double vol = (pb - pa).Dot((pc - pa).Cross(pd - pa));
                if (Math.Abs(vol) < 1e-30) continue;
                double wb = (p - pa).Dot((pc - pa).Cross(pd - pa)) / vol;
                double wc = (pb - pa).Dot((p - pa).Cross(pd - pa)) / vol;
                double wd = (pb - pa).Dot((pc - pa).Cross(p - pa)) / vol;
                double wa = 1 - wb - wc - wd;
                const double tol = -1e-6;   // the nodes are kept in single precision: a point on a face is a hair out
                if (wa < tol || wb < tol || wc < tol || wd < tol) continue;
                return (new[] { a, b, c, d }, new[] { wa, wb, wc, wd });
            }

            return (null, Array.Empty<double>());
        }

        // ---------------------------------------------------------------- findings

        private JsonNode AnalysisFindings(JsonObject? p)
        {
            var r = AnalysisOrThrow();
            string? severity = J.Str(p, "severity");
            if (severity != null && severity != Findings.Critical && severity != Findings.Warning && severity != Findings.Info)
                throw ApiException.UnknownName("severity", severity, new[] { Findings.Critical, Findings.Warning, Findings.Info }, "severity", "invalid_param");
            var kinds = J.StrList(p, "kinds");
            foreach (var k in kinds)
                if (!Findings.Kinds.Contains(k)) throw ApiException.UnknownName("finding kind", k, Findings.Kinds, "kinds", "invalid_param");
            return new JsonArray(Findings.Of(r)
                .Where(f => severity == null || Findings.Rank(f.Severity) <= Findings.Rank(severity))
                .Where(f => kinds.Count == 0 || kinds.Contains(f.Code))
                .Select(f =>
                {
                    var o = new JsonObject
                    {
                        ["code"] = f.Code, ["time"] = J.N(f.Time), ["objects"] = new JsonArray(f.Objects.Select(x => (JsonNode)x).ToArray()),
                        ["severity"] = f.Severity, ["value"] = J.N(f.Value), ["unit"] = f.Unit, ["limit"] = J.N(f.Limit), ["count"] = f.Count, ["message"] = f.Message,
                    };
                    if (double.IsFinite(f.Until)) o["until"] = J.N(f.Until);
                    return (JsonNode)o;
                }).ToArray());
        }
    }
}
