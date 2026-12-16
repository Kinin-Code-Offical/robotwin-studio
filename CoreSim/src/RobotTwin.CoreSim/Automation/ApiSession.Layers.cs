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
    /// [analiz-katmanlari] The analysis drawn on the replay: a solved part coloured node by node (von Mises against its yield,
    /// its safety factor, its displacement) on its own surface, bent when asked; the parts' temperatures, fatigue and the
    /// bodies' speeds; the contact forces as arrows and the air's streamlines as lines over the picture; each with its legend.
    /// </summary>
    public sealed partial class ApiSession
    {
        /// <summary>The overlays that colour the parts.</summary>
        private static readonly string[] TintKinds = { "stress", "safety_factor", "displacement", "fatigue", "temperature", "speed", "velocity", "strain", "principal_stress", "mode_shape", "heat_flux", "pressure" };

        /// <summary>[analiz-katmanlari-kalan] Which vibration mode mode_shape draws (1 = the first flexible one), for this call.</summary>
        [ThreadStatic] private static int _mode;

        /// <summary>The overlays drawn as lines over the picture.</summary>
        private static readonly string[] LineKinds = { "contact_forces", "streamlines", "current_density", "voltage_drop", "center_of_lift" };

        /// <summary>Kinds the recording does not keep per part yet: asked for, they are named in the notes.</summary>
        private static readonly string[] UnrecordedKinds = Array.Empty<string>();

        private static bool StressFamily(string kind) => kind == "stress" || kind == "safety_factor" || kind == "displacement" || kind == "strain" || kind == "principal_stress" || kind == "mode_shape";

        /// <summary>[analiz-katmanlari-kalan] A part's mode shape (per node, x y z) for the asked mode, scaled to a largest movement of 1; null without one.</summary>
        private static float[]? ModeShape(StressResult s)
        {
            if (s.Modal == null || s.Modal.Shapes.Count == 0) return null;
            int k = Math.Max(1, _mode) - 1 + s.Modal.RigidModes;
            if (k >= s.Modal.Shapes.Count) return null;
            var shape = s.Modal.Shapes[k];
            double max = 0;
            for (int i = 0; i + 2 < shape.Length; i += 3) max = Math.Max(max, Math.Sqrt(shape[i] * shape[i] + shape[i + 1] * shape[i + 1] + shape[i + 2] * shape[i + 2]));
            if (max <= 0) return null;
            var scaled = new float[shape.Length];
            for (int i = 0; i < shape.Length; i++) scaled[i] = (float)(shape[i] / max);
            return scaled;
        }

        /// <summary>A low value is the bad end: drawn red.</summary>
        private static bool Reversed(string kind) => kind == "safety_factor";

        /// <summary>A solved part's value at one of its nodes, as its overlay reads it.</summary>
        private static double NodeValue(string kind, StressResult s, StressFrame f, int n)
        {
            double vm = n < f.VonMises.Length ? f.VonMises[n] : double.NaN;
            switch (kind)
            {
                case "strain": return n < s.NodeCount ? Analysis.NodalFields.Of(s, f).EquivalentStrain[n] : double.NaN;
                case "principal_stress": return n < s.NodeCount ? Analysis.NodalFields.Of(s, f).Principal1[n] : double.NaN;
                case "mode_shape":
                    return ModeShape(s) is { } m && 3 * n + 2 < m.Length ? Math.Sqrt(m[3 * n] * m[3 * n] + m[3 * n + 1] * m[3 * n + 1] + m[3 * n + 2] * m[3 * n + 2]) : double.NaN;
                case "stress": return vm / Math.Max(1, s.Yield);
                case "safety_factor": return vm > 0 ? Math.Min(1e3, s.Yield / vm) : 1e3;
                default:
                    return 3 * n + 2 < f.Displacement.Length ? new Vec3(f.Displacement[3 * n], f.Displacement[3 * n + 1], f.Displacement[3 * n + 2]).Length : double.NaN;
            }
        }

        /// <summary>
        /// A solved part's surface at a frame in its object's frame (its corner nodes), bent by its displacement times
        /// <paramref name="scale"/>, and a colour at each vertex when <paramref name="colourOf"/> gives one for its node.
        /// </summary>
        private static (MeshModel? Mesh, (double R, double G, double B)[]? Colours) SurfaceOf(StressResult s, StressFrame f, double scale, Func<int, (double R, double G, double B)>? colourOf, Func<int, Vec3, Vec3>? place = null)
        {
            if (s.Surface.Length < 3) return (null, null);
            int per = s.Order == 2 && s.Method != "beam" ? 6 : 3;
            var m = new MeshModel();
            var colours = colourOf != null ? new List<(double, double, double)>() : null;
            var index = new Dictionary<int, int>();
            int Vertex(int n)
            {
                if (index.TryGetValue(n, out int k)) return k;
                var d = scale > 0 && 3 * n + 2 < f.Displacement.Length ? new Vec3(f.Displacement[3 * n], f.Displacement[3 * n + 1], f.Displacement[3 * n + 2]) * scale : Vec3.Zero;
                m.Vertices.Add(place != null ? place(n, s.Node(n)) : s.BodyOffset + s.BodyTurn.Rotate(s.Node(n) + d));
                colours?.Add(colourOf!(n));
                index[n] = m.Vertices.Count - 1;
                return m.Vertices.Count - 1;
            }

            for (int t = 0; t + per <= s.Surface.Length; t += per)
            {
                m.Indices.Add(Vertex(s.Surface[t]));
                m.Indices.Add(Vertex(s.Surface[t + 1]));
                m.Indices.Add(Vertex(s.Surface[t + 2]));
            }

            return (m, colours?.ToArray());
        }

        /// <summary>
        /// A line overlay's segments at a moment and the value each carries: the contact forces as arrows from their points
        /// (arrow_scale m a newton, a third of the scene's size for the run's largest by default), the air's streamlines.
        /// </summary>
        private static List<(Vec3 A, Vec3 B, double Value)> LinesOf(AnalysisResult r, string kind, double time, double radius, JsonObject? p, List<string> notes, out double low, out double high, out string unit,
            WorldRunner? replay = null)
        {
            var list = new List<(Vec3, Vec3, double)>();
            low = 0;
            high = 1;
            unit = kind == "contact_forces" ? "N" : "m/s";
            if (kind is "current_density" or "voltage_drop" or "center_of_lift") return ElectricAndLiftLines(r, kind, time, radius, p, notes, replay, out high, out unit);
            if (kind == "contact_forces")
            {
                var track = r.Contacts;
                if (track == null || track.Frames.Count == 0)
                {
                    notes.Add("contact_forces: the recording kept no contacts");
                    return list;
                }

                int k = 0;
                for (int j = 0; j < track.Times.Count && track.Times[j] <= time + 1e-9; j++) k = j;
                high = Math.Max(1e-9, track.Peak);
                double scale = J.Num(p, "arrow_scale", 1e-9, 1e3) ?? 0.33 * radius / high;
                foreach (var touch in track.Frames[k])
                {
                    double f = touch.Force.Length;
                    if (!(f > 1e-9)) continue;
                    var tip = touch.Point + touch.Force * scale;
                    list.Add((touch.Point, tip, f));
                    // the head: two strokes back from the tip, a fifth of the arrow long
                    var along = touch.Force * (1 / f);
                    var side = Math.Abs(along.Z) < 0.9 ? along.Cross(new Vec3(0, 0, 1)).Normalized() : along.Cross(new Vec3(1, 0, 0)).Normalized();
                    double head = 0.2 * (tip - touch.Point).Length;
                    list.Add((tip, tip - along * head + side * (0.5 * head), f));
                    list.Add((tip, tip - along * head - side * (0.5 * head), f));
                }

                return list;
            }

            var frames = r.AeroFrames.Count > 0 ? r.AeroFrames.ToList() : r.Aero != null ? new List<CfdResult> { r.Aero } : new List<CfdResult>();
            if (frames.Count == 0)
            {
                notes.Add("streamlines: no air flow was solved (analysis.run {cfd})");
                return list;
            }

            var c = frames.OrderBy(a => Math.Abs(a.Time - time)).First();
            high = 1e-9;
            foreach (var line in c.Streamlines)
            {
                for (int j = 4; j + 3 < line.Length; j += 4)
                {
                    double v = 0.5 * (line[j - 1] + line[j + 3]);
                    high = Math.Max(high, v);
                    list.Add((new Vec3(line[j - 4], line[j - 3], line[j - 2]), new Vec3(line[j], line[j + 1], line[j + 2]), v));
                }
            }

            return list;
        }

        /// <summary>
        /// [analiz-katmanlari-kalan] The cables coloured by their current density (|I| over the conductor's cross-section of
        /// its gauge, A/mm²) or the voltage they drop (|V|), along the rope as recorded (else straight between their ends);
        /// each wing's centre of lift (its strips' points weighted by their lift, from the recording) as a cross with an arrow
        /// along the wing's normal, as long as its lift (arrow_scale m a newton, a third of the scene's size for the run's
        /// largest by default).
        /// </summary>
        private static List<(Vec3 A, Vec3 B, double Value)> ElectricAndLiftLines(AnalysisResult r, string kind, double time, double radius, JsonObject? p, List<string> notes, WorldRunner? replay,
            out double high, out string unit)
        {
            var list = new List<(Vec3, Vec3, double)>();
            high = 1e-9;
            unit = kind == "current_density" ? "A/mm²" : kind == "voltage_drop" ? "V" : "N";
            var world = replay?.World;
            if (world == null || r.Channels.Count == 0)
            {
                notes.Add(kind + ": no recording to read");
                return list;
            }

            int i = AnalysisRun.SampleAt(r.Channels, time);
            if (kind == "center_of_lift")
            {
                var wings = world.Objects.Where(WorldPhysics.IsWing).ToList();
                double peak = 1e-9;
                foreach (var o in wings)
                    if (r.Channels.Find("aero/" + o.Id + "/lift") is { } lc)
                        for (int k = 0; k < lc.Count; k++)
                            if (double.IsFinite(lc[k])) peak = Math.Max(peak, Math.Abs(lc[k]));
                high = peak;
                double scale = J.Num(p, "arrow_scale", 1e-9, 1e3) ?? 0.33 * radius / peak;
                foreach (var o in wings)
                {
                    var cx = r.Channels.Find("aero/" + o.Id + "/col-x");
                    var lift = r.Channels.Find("aero/" + o.Id + "/lift");
                    if (cx == null || lift == null || i >= cx.Count || !double.IsFinite(cx[i]) || replay?.Physics?.PoseOf(o.Id) is not { } pose) continue;
                    var local = new Vec3(cx[i], r.Channels.Find("aero/" + o.Id + "/col-y")![i], r.Channels.Find("aero/" + o.Id + "/col-z")![i]);
                    var at = pose.Position + pose.Orientation.Rotate(local);
                    var up = pose.Orientation.Rotate(Vec3.UnitZ);
                    double f = lift[i];
                    var tip = at + up * (f * scale);
                    list.Add((at, tip, Math.Abs(f)));
                    double head = 0.2 * Math.Abs(f * scale), mark = 0.04 * radius;
                    var side = pose.Orientation.Rotate(Vec3.UnitX);
                    var along = up * Math.Sign(f == 0 ? 1 : f);
                    list.Add((tip, tip - along * head + side * (0.5 * head), Math.Abs(f)));
                    list.Add((tip, tip - along * head - side * (0.5 * head), Math.Abs(f)));
                    var span = pose.Orientation.Rotate(Vec3.UnitY);
                    list.Add((at - side * mark, at + side * mark, Math.Abs(f)));   // the cross at the centre
                    list.Add((at - span * mark, at + span * mark, Math.Abs(f)));
                }

                if (wings.Count == 0) notes.Add("center_of_lift: the world has no wings");
                return list;
            }

            string channel = kind == "current_density" ? "current" : "drop";
            double Value(WorldCable c, double v) => kind == "current_density" ? Math.Abs(v) / (WorldCable.CrossSection(c.Awg) * 1e6) : Math.Abs(v);
            foreach (var c in world.Cables)
                if (r.Channels.Find("cable/" + c.Id + "/" + channel) is { } ch)
                    for (int k = 0; k < ch.Count; k++)
                        if (double.IsFinite(ch[k])) high = Math.Max(high, Value(c, ch[k]));
            foreach (var c in world.Cables)
            {
                var ch = r.Channels.Find("cable/" + c.Id + "/" + channel);
                if (ch == null || i >= ch.Count || !double.IsFinite(ch[i])) continue;
                double v = Value(c, ch[i]);
                if (r.Cables.FirstOrDefault(t => t.CableId == c.Id)?.At(time) is { } rope && rope.Points.Length > 1)
                    for (int k = 1; k < rope.Points.Length; k++) list.Add((rope.Points[k - 1], rope.Points[k], v));
                else if (replay?.Physics?.PoseOf(c.A.ObjectId) is { } a && replay.Physics.PoseOf(c.B.ObjectId) is { } b)
                    list.Add((a.Position, b.Position, v));
            }

            if (list.Count == 0) notes.Add(kind + ": the recording has no cable in a circuit");
            return list;
        }

        /// <summary>
        /// Segments drawn over a colour picture through the camera's pinhole (as RayCamera's rays go out), each in its value's
        /// colour; the parts behind the camera left out.
        /// </summary>
        internal static void DrawLines(JsonObject reading, Vec3 eye, Quat q, int w, int h, double fovDeg, IEnumerable<(Vec3 A, Vec3 B, (double R, double G, double B) Colour)> lines, float[]? depth = null)
        {
            var data = Convert.FromBase64String((string)reading["data"]!);
            double f = w / 2.0 / Math.Tan(fovDeg * Math.PI / 360);
            int thick = w >= 640 ? 2 : 1;
            const double near = 1e-3;
            foreach (var (a0, b0, colour) in lines)
            {
                var a = q.InverseRotate(a0 - eye);
                var b = q.InverseRotate(b0 - eye);
                if (a.X < near && b.X < near) continue;
                if (a.X < near) a = a + (b - a) * ((near - a.X) / (b.X - a.X));
                else if (b.X < near) b = b + (a - b) * ((near - b.X) / (a.X - b.X));
                double ua = w / 2.0 - 0.5 - f * a.Y / a.X, va = h / 2.0 - 0.5 - f * a.Z / a.X;
                double ub = w / 2.0 - 0.5 - f * b.Y / b.X, vb = h / 2.0 - 0.5 - f * b.Z / b.X;
                int steps = (int)Math.Ceiling(Math.Max(Math.Abs(ub - ua), Math.Abs(vb - va)));
                if (steps > 4 * (w + h)) continue;   // a segment flung far off the picture
                byte cr = (byte)Math.Round(255 * Math.Max(0, Math.Min(1, colour.R))), cg = (byte)Math.Round(255 * Math.Max(0, Math.Min(1, colour.G))), cb = (byte)Math.Round(255 * Math.Max(0, Math.Min(1, colour.B)));
                for (int s = 0; s <= Math.Max(1, steps); s++)
                {
                    double t = steps == 0 ? 0 : s / (double)steps;
                    int x = (int)Math.Round(ua + (ub - ua) * t), y = (int)Math.Round(va + (vb - va) * t);
                    // [analiz-katmanlari-kalan] a line behind a body is hidden: its point farther along the pixel's ray than what the pixel sees
                    if (depth != null && x >= 0 && y >= 0 && x < w && y < h)
                    {
                        // the point on the segment at this pixel: along the line in the picture is not along it in space, so by its depth
                        double ia = 1 / a.X, ib = 1 / b.X, inv = ia + (ib - ia) * t;
                        var pc = (a * ia + (b * ib - a * ia) * t) / inv;
                        float seen = depth[y * w + x];
                        if (float.IsFinite(seen) && seen > 0 && pc.Length > seen + 0.004) continue;
                    }

                    for (int dy = 0; dy < thick; dy++)
                        for (int dx = 0; dx < thick; dx++)
                        {
                            int xx = x + dx, yy = y + dy;
                            if (xx < 0 || yy < 0 || xx >= w || yy >= h) continue;
                            int k = (yy * w + xx) * 3;
                            data[k] = cr;
                            data[k + 1] = cg;
                            data[k + 2] = cb;
                        }
                }
            }

            reading["data"] = Convert.ToBase64String(data);
        }
    }
}
