using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [video-olay] A film that knows where to look: the recording's breaks and blows are found, gone in to and slowed down, and the
    /// same run is filmed by several cameras at once. All of it is decided from the recording after the run, so one recording always
    /// gives the same film.
    /// </summary>
    public sealed partial class ApiSession
    {
        /// <summary>What happened at a moment worth a close look: when, what, where, how large it is and how fast it went.</summary>
        internal sealed class FilmMoment
        {
            public double Time;        // the recording's own (s)
            public string Kind = string.Empty, Code = string.Empty, Source = string.Empty, Message = string.Empty;
            public Vec3 Point;
            public double Radius;      // of what is looked at (m)
            public double Speed;       // of what struck (m/s); 0: not known
            public double Energy;      // of a blow (J)
            public double Start;
            public double Rate;        // how fast the film goes there, 1 real time; 0 until a film is made

            public JsonObject Json()
            {
                var o = new JsonObject
                {
                    ["time"] = J.N(Time - Start), ["kind"] = Kind, ["code"] = Code, ["object"] = Source, ["message"] = Message, ["point"] = J.V(Point), ["radius_m"] = J.N(Radius),
                };
                if (Speed > 0) o["speed_m_s"] = J.N(Speed);
                if (Energy > 0) o["energy_j"] = J.N(Energy);
                if (Rate > 0) o["rate"] = J.N(Rate);
                return o;
            }
        }

        private List<FilmMoment>? _filmed;   // the last film's

        private void AddDirectorMethods()
        {
            Add("analysis.moments", "{most=10, from?, to?, codes?[]} → [{time, kind: break|parting|impact, code, object, message, point, radius_m, speed_m_s?, energy_j?}] — the recording's breaks and blows, the hardest first (analysis.video's closeups)", p =>
            {
                var r = AnalysisOrThrow();
                double start = r.Channels.Count > 0 ? r.Channels.Time(0) : 0;
                return new JsonArray(MomentsOf(r, start + (J.Num(p, "from", -1e9, 1e9) ?? -1e9), start + (J.Num(p, "to", -1e9, 1e9) ?? 1e9), J.Int(p, "most") ?? 10, CodesOf(p), 0)
                    .Select(m => (JsonNode?)m.Json()).ToArray());
            });
        }

        private static List<string>? CodesOf(JsonObject? p) =>
            J.Get(p, "codes") is JsonArray a ? a.Select(x => x?.GetValue<string>() ?? string.Empty).Where(x => x.Length > 0).ToList() : null;

        private static readonly string[] BreakCodes = { EventCodes.PartBroken, EventCodes.BodyBroken };
        private static readonly string[] PartingCodes = { EventCodes.JointBroken, EventCodes.CableBroken, EventCodes.CableUnplugged, EventCodes.LivingHingeTorn };

        /// <summary>
        /// The moments between two times, the hardest first: a part that broke, then a joint or a cable that let go, then blows by the
        /// energy they struck with, those under a fiftieth of the hardest left out. Two closer than <paramref name="apart"/> are one.
        /// </summary>
        private List<FilmMoment> MomentsOf(AnalysisResult r, double from, double to, int most, List<string>? codes, double apart)
        {
            double start = r.Channels.Count > 0 ? r.Channels.Time(0) : 0;
            var found = new List<(int Rank, FilmMoment Moment)>();
            foreach (var e in r.Events)
            {
                if (e.Time < from - 1e-9 || e.Time > to + 1e-9) continue;
                int rank = codes != null ? codes.Contains(e.Code, StringComparer.OrdinalIgnoreCase) ? 0 : -1
                    : BreakCodes.Contains(e.Code) ? 0 : PartingCodes.Contains(e.Code) ? 1 : e.Code == EventCodes.Impact ? 2 : -1;
                if (rank < 0) continue;
                double Number(string key) => e.Data != null && e.Data.TryGetValue(key, out double v) && double.IsFinite(v) ? v : 0;
                double speed = Number("relative_speed_m_s"), energy = Number("impulse_ns") * speed / 2;
                string kind = BreakCodes.Contains(e.Code) ? "break" : PartingCodes.Contains(e.Code) ? "parting" : e.Code == EventCodes.Impact ? "impact" : "event";
                // a blow is looked at as near as what struck is large, a break as near as the part that broke
                var at = BodyAt(r, e.Source, e.Time);
                double size = RadiusOf(e.Source);
                if (at == null && e.Data?.ContainsKey("x_m") != true) continue;   // nowhere to look
                found.Add((rank, new FilmMoment
                {
                    Time = e.Time, Start = start, Kind = kind, Code = e.Code, Source = e.Source, Message = e.English.Length > 0 ? e.English : e.Message,
                    Point = e.Data != null && e.Data.ContainsKey("x_m") ? new Vec3(Number("x_m"), Number("y_m"), Number("z_m")) : at!.Value,
                    Radius = Math.Max(0.004, kind == "impact" ? 3 * size : 1.3 * size), Speed = speed, Energy = energy,
                }));
            }

            double hardest = found.Where(f => f.Moment.Kind == "impact").Select(f => f.Moment.Energy).DefaultIfEmpty(0).Max();
            var list = new List<FilmMoment>();
            foreach (var (_, m) in found.OrderBy(f => f.Rank).ThenByDescending(f => f.Moment.Energy).ThenBy(f => f.Moment.Time))
            {
                if (list.Count >= Math.Max(1, most)) break;
                if (m.Kind == "impact" && codes == null && m.Energy < 0.02 * hardest) continue;
                if (list.Any(x => Math.Abs(x.Time - m.Time) < apart)) continue;
                list.Add(m);
            }

            return list;
        }

        /// <summary>The object a body is a piece of (a flexible one's are id:piece).</summary>
        private static string Object(string id) => id.IndexOf(':') is var cut && cut > 0 ? id.Substring(0, cut) : id;

        /// <summary>Where the recording has a body at a time; null for one it does not follow.</summary>
        private static Vec3? BodyAt(AnalysisResult r, string id, double time) =>
            r.Channels.Count > 0 && AnalysisRun.RecordedPose(r.Channels, Object(id), AnalysisRun.SampleAt(r.Channels, time - r.Channels.Time(0))) is { } pose ? pose.Position : (Vec3?)null;

        /// <summary>Half of an object's largest extent (m).</summary>
        private double RadiusOf(string id)
        {
            if (_analysisWorld?.Find(Object(id)) is not { } o) return 0.05;
            var g = new ApproximateGeometry(_analysisWorld, RobotTwin.CoreSim.Design.PartLibrary.Default).GeometryOf(o);
            return Math.Max(0.002, (g.Max - g.Min).Length / 2);
        }

        /// <summary>Where a film looks and how fast it goes at each of its times.</summary>
        private sealed class Director
        {
            private readonly ApiSession _api;
            private readonly AnalysisResult _result;
            private readonly double _speed, _zoom;
            private readonly List<(FilmMoment Moment, double Centre, double Half, double[] Way)> _windows = new List<(FilmMoment, double, double, double[])>();
            private Vec3 _eye, _target;
            private double _tan;   // of the narrower half angle
            private string? _follow;
            private List<(Vec3 Target, Vec3 Way, double Distance)> _near = new List<(Vec3, Vec3, double)>();

            public List<FilmMoment> Moments { get; }
            public List<double> Times { get; } = new List<double>();

            public Director(ApiSession api, AnalysisResult r, List<FilmMoment> moments, double from, double to, double speed, double fps, double? slow, double zoom)
            {
                (_api, _result, _speed, _zoom) = (api, r, speed, zoom);
                Moments = moments;
                double sample = r.Channels.Count > 1 ? (r.Channels.Time(r.Channels.Count - 1) - r.Channels.Time(0)) / (r.Channels.Count - 1) : 1e-3;
                foreach (var m in moments)
                {
                    // what struck crosses the picture in 0.8 s of film; a break with no speed of its own in a twentieth of real time
                    double rate = slow ?? (m.Speed > 0.01 ? m.Radius / Math.Max(1, zoom) / m.Speed / 0.8 : 0.05);
                    m.Rate = Math.Min(speed, Math.Max(slow ?? 0, Math.Max(0.002, rate)));
                    if (slow == null) m.Rate = Math.Min(speed, Math.Max(m.Rate, sample * fps / 6));   // no more than six pictures between two samples
                    double held = 1.2 * m.Rate;   // a second and a fifth of film, more of it after than before
                    _windows.Add((m, m.Time + 0.15 * held, held / 2, WayDown(speed, m.Rate)));
                }

                for (double t = from; Times.Count < 200000;)
                {
                    Times.Add(Math.Min(to, t));
                    if (t >= to - 1e-12) break;
                    double step = Rate(t) / fps;
                    step = Math.Min(step, Math.Max(Rate(t + step), 1e-9) / fps);   // (into a slow stretch as slowly as out of it)
                    t = t + step > to - 1e-9 ? to : t + step;
                }
            }

            /// <summary>How long (s of film) it takes to slow down and go near.</summary>
            private const double Ramp = 0.7;

            /// <summary>How far apart (s of the run) two moments are looked at each on its own: what the two ramps between them take, about.</summary>
            public static double Apart(double speed) => 0.35 * speed;

            /// <summary>
            /// How far the run goes on over the ramp, at 65 even times of film from its slow end: even film to the eye, where an even
            /// stretch of the run would spend most of the film on the last of the waiting.
            /// </summary>
            private static double[] WayDown(double speed, double slow)
            {
                var way = new double[65];
                double Gone(double u) => Math.Exp(Math.Log(slow) + u * u * (3 - 2 * u) * Math.Log(speed / slow));
                for (int i = 1; i < way.Length; i++) way[i] = way[i - 1] + Gone((i - 0.5) / (way.Length - 1)) * Ramp / (way.Length - 1);
                return way;
            }

            /// <summary>1 in a moment's slow stretch, 0 past the ramps on either side.</summary>
            private double Nearness(int k, double t)
            {
                var (_, centre, half, way) = _windows[k];
                double past = Math.Abs(t - centre) - half;
                if (past <= 0) return 1;
                if (past >= way[^1]) return 0;
                int i = Array.BinarySearch(way, past);
                if (i < 0) i = ~i - 1;
                double u = (i + (past - way[i]) / (way[i + 1] - way[i])) / (way.Length - 1);
                return 1 - u * u * (3 - 2 * u);
            }

            /// <summary>The film's speed at a time of the run, 1 real time.</summary>
            public double Rate(double t)
            {
                double log = Math.Log(_speed);
                for (int k = 0; k < _windows.Count; k++)
                    log = Math.Min(log, Math.Log(_speed) + Nearness(k, t) * (Math.Log(_windows[k].Moment.Rate) - Math.Log(_speed)));
                return Math.Exp(log);
            }

            /// <summary>The view the film starts from, and from it each moment's own.</summary>
            public void Frame(JsonObject view, double fov, int w, int h)
            {
                _tan = Math.Min(Math.Tan(fov * Math.PI / 360), Math.Tan(fov * Math.PI / 360) * h / w);
                _follow = J.Str(view, "object");
                if (_follow != null) _follow = _api.ObjectId(_follow);
                var (centre, radius, upright) = _api.MotionBounds(_result, Times[0], Times[Times.Count - 1]);
                if (_follow != null && J.Get(view, "target") == null)
                {
                    // beside what it follows, as analysis.frame stands
                    centre = BodyAt(_result, _follow, Times[0]) ?? centre;
                    radius = Math.Max(0.05, SceneBounds(_api.ReplayAt(_result, 0)).Radius * 0.35);
                }

                _target = J.Vec(view, "target", 1e4) ?? centre;
                _eye = J.Vec(view, "eye", 1e4) ?? _target + new Vec3(-0.62, -0.55, upright ? 0.22 : 0.56).Normalized() * Math.Max(0.15, radius / Math.Sin(Math.Atan(_tan)) * 1.15);
                _near = _windows.Select(x => Near(x.Moment)).ToList();
            }

            private (Vec3 Target, Vec3 Way, double Distance) Near(FilmMoment m)
            {
                var way = _eye - (_follow != null ? Followed(m.Time) : _target);
                double far = way.Length, distance = m.Radius / _zoom / Math.Sin(Math.Atan(_tan)) * 1.15;
                way = way.Normalized();
                if (distance >= 0.9 * far) return (m.Point, way, Math.Min(distance, far));   // (seen as near already)
                // from the main view's side, or the first way round it that nothing stands in
                int i = AnalysisRun.SampleAt(_result.Channels, m.Time - _result.Channels.Time(0));
                var replay = _api.ReplayAt(_result, i);
                double level = Math.Max(0.2, Math.Min(0.75, way.Z)), flat = Math.Sqrt(1 - level * level), yaw = Math.Atan2(way.Y, way.X);
                foreach (double lift in new[] { level, 0.75 })
                    foreach (int turn in new[] { 0, 30, -30, 60, -60, 90, -90, 120, -120, 150, -150, 180 })
                    {
                        double a = yaw + turn * Math.PI / 180, up = lift, across = lift == level ? flat : Math.Sqrt(1 - up * up);
                        var dir = new Vec3(across * Math.Cos(a), across * Math.Sin(a), up);
                        double clear = 0.35 * m.Radius;   // what is looked at is not in its own way
                        if (!replay.Raycast(m.Point + dir * clear, dir, distance - clear, m.Source, out _)) return (m.Point, dir, distance);
                    }

                return (m.Point, way, distance);
            }

            private Vec3 Followed(double t) => BodyAt(_result, _follow!, t) ?? _target;

            /// <summary>Puts the eye and the target of a time into the view.</summary>
            public void Look(JsonObject view, double t)
            {
                var from = _follow != null ? Followed(t) : _target;
                var way = _eye - _target;
                double distance = way.Length, most = 0, sum = 0, log = 0;
                way = way.Normalized();
                Vec3 target = Vec3.Zero, dir = Vec3.Zero;
                for (int k = 0; k < _windows.Count; k++)
                {
                    double near = Nearness(k, t);
                    if (!(near > 0)) continue;
                    most = Math.Max(most, near);
                    sum += near;
                    target += _near[k].Target * near;
                    dir += _near[k].Way * near;
                    log += Math.Log(_near[k].Distance) * near;
                }

                if (sum > 0)
                {
                    from += (target / sum - from) * most;
                    var turned = way * (1 - most) + (dir / sum) * most;
                    if (turned.Length > 1e-6) way = turned.Normalized();
                    distance = Math.Exp(Math.Log(distance) * (1 - most) + log / sum * most);
                }

                view.Remove("object");
                view["target"] = J.V(from);
                view["eye"] = J.V(from + way * distance);
            }
        }

        /// <summary>The close looks a film asks for; null for a film that asks for none, or of a recording in which nothing happens.</summary>
        private Director? DirectorOf(AnalysisResult r, JsonObject? p, double from, double to, double speed, double fps)
        {
            var asked = J.Get(p, "closeups");
            if (asked == null || asked is JsonValue && !J.Bool(p, "closeups", false)) return null;
            var o = asked as JsonObject;
            var moments = MomentsOf(r, from, to, J.Int(o, "most") is { } n ? Math.Max(1, Math.Min(50, n)) : 3, CodesOf(o), Director.Apart(speed));
            return moments.Count == 0 ? null : new Director(this, r, moments.OrderBy(m => m.Time).ToList(), from, to, speed, fps, J.Num(o, "slow", 1e-4, 1), J.Num(o, "zoom", 0.1, 20) ?? 1);
        }

        /// <summary>What a film of these parameters would show, picture by picture: the run's time, the film's speed, the eye and where it looks.</summary>
        internal List<(double Time, double Rate, Vec3 Eye, Vec3 Target)> FilmPlan(JsonObject p)
        {
            var r = AnalysisOrThrow();
            double start = r.Channels.Time(0), end = r.Channels.Time(r.Channels.Count - 1);
            var director = DirectorOf(r, p, start, end, J.Num(p, "speed", 0.01, 100) ?? 1, J.Num(p, "fps", 1, 60) ?? 20);
            var plan = new List<(double, double, Vec3, Vec3)>();
            if (director == null) return plan;
            var view = (JsonObject)JsonNode.Parse(p.ToJsonString())!;
            director.Frame(view, J.Num(p, "fov_deg", 5, 170) ?? 50, J.Int(p, "width") ?? 480, J.Int(p, "height") ?? 360);
            foreach (double t in director.Times)
            {
                director.Look(view, t);
                plan.Add((t - start, director.Rate(t), J.Vec(view, "eye", 1e6)!.Value, J.Vec(view, "target", 1e6)!.Value));
            }

            return plan;
        }

        /// <summary>One film a camera, all of the same recording at the same times: path-name.mp4 beside one another.</summary>
        private JsonNode CameraFilms(AnalysisResult r, JsonObject p, string path)
        {
            if (!(J.Get(p, "cameras") is JsonArray cameras) || cameras.Count == 0) throw ApiException.BadParam("cameras", "expected [{name, eye?, target?, object?, view?, fov_deg?}]");
            if (cameras.Count > 16) throw ApiException.BadParam("cameras", "at most 16");
            string folder = Path.GetDirectoryName(path) ?? string.Empty, stem = Path.GetFileNameWithoutExtension(path), ending = Path.GetExtension(path);
            var films = new JsonArray();
            JsonNode? moments = null;
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int k = 0; k < cameras.Count; k++)
            {
                if (!(cameras[k] is JsonObject c)) throw ApiException.BadParam("cameras[" + k + "]", "expected {name, eye?, target?, object?, view?, fov_deg?}");
                string name = J.Str(c, "name") ?? J.Str(c, "view") ?? (k + 1).ToString(CultureInfo.InvariantCulture);
                if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Contains("..") || !names.Add(name)) throw ApiException.BadParam("cameras[" + k + "].name", "a file name's part, each once");
                var one = (JsonObject)JsonNode.Parse(p.ToJsonString())!;
                one.Remove("cameras");
                foreach (string key in new[] { "eye", "target", "object" }) one.Remove(key);
                foreach (var kv in c)
                    if (kv.Key is not ("name" or "view")) one[kv.Key] = kv.Value == null ? null : JsonNode.Parse(kv.Value.ToJsonString());
                if (J.Str(c, "view") is { } view && J.Get(c, "eye") == null) StandAt(r, one, view);
                one["path"] = Path.Combine(folder, stem + "-" + name + ending);
                var made = (JsonObject)AnalysisVideo(one);
                made["camera"] = name;
                moments ??= made["moments"] is { } m ? JsonNode.Parse(m.ToJsonString()) : null;
                made.Remove("moments");
                films.Add(made);
            }

            return new JsonObject { ["path"] = folder.Length > 0 ? folder : ".", ["frames"] = (int)films[0]!["frames"]!, ["films"] = films, ["moments"] = moments };
        }

        /// <summary>A named side's place: far enough for all that moves between the film's times, or for what it follows.</summary>
        private void StandAt(AnalysisResult r, JsonObject p, string view)
        {
            double start = r.Channels.Time(0), fov = J.Num(p, "fov_deg", 5, 170) ?? 50;
            int w = J.Int(p, "width") ?? 480, h = J.Int(p, "height") ?? 360;
            var (centre, radius, _) = MotionBounds(r, J.Num(p, "from", -1e9, 1e9) ?? start, J.Num(p, "to", -1e9, 1e9) ?? r.Channels.Time(r.Channels.Count - 1));
            double half = Math.Min(fov * Math.PI / 360, Math.Atan(Math.Tan(fov * Math.PI / 360) * h / Math.Max(1, w)));
            var (yaw, pitch) = ViewTurn(view);
            var target = J.Vec(p, "target", 1e4) ?? centre;
            p["target"] = J.V(target);
            p["eye"] = J.V(target - Along(yaw, pitch) * Math.Max(0.15, radius / Math.Sin(half) * 1.15));
        }
    }
}
