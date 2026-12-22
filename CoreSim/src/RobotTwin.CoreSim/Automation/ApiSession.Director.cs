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
        private List<FilmMoment>? _filmed;   // the last film's

        private void AddDirectorMethods()
        {
            Add("analysis.moments", "{most=10, from?, to?, codes?[]} → [{time, kind: break|parting|impact, code, object, message, point, radius_m, speed_m_s?, energy_j?}] — the recording's breaks and blows, the hardest first (analysis.video's closeups)", p =>
            {
                var r = AnalysisOrThrow();
                double start = r.Channels.Count > 0 ? r.Channels.Time(0) : 0;
                return new JsonArray(FilmDirector.MomentsOf(r, _analysisWorld!, start + (J.Num(p, "from", -1e9, 1e9) ?? -1e9), start + (J.Num(p, "to", -1e9, 1e9) ?? 1e9), J.Int(p, "most") ?? 10, CodesOf(p), 0)
                    .Select(m => (JsonNode?)MomentJson(m)).ToArray());
            });
        }

        private static JsonObject MomentJson(FilmMoment m)
        {
            var o = new JsonObject
            {
                ["time"] = J.N(m.Time - m.Start), ["kind"] = m.Kind, ["code"] = m.Code, ["object"] = m.Source, ["message"] = m.Message, ["point"] = J.V(m.Point), ["radius_m"] = J.N(m.Radius),
            };
            if (m.Speed > 0) o["speed_m_s"] = J.N(m.Speed);
            if (m.Energy > 0) o["energy_j"] = J.N(m.Energy);
            if (m.Rate > 0) o["rate"] = J.N(m.Rate);
            return o;
        }

        private static List<string>? CodesOf(JsonObject? p) =>
            J.Get(p, "codes") is JsonArray a ? a.Select(x => x?.GetValue<string>() ?? string.Empty).Where(x => x.Length > 0).ToList() : null;

        /// <summary>The close looks a film asks for; null for a film that asks for none, or of a recording in which nothing happens.</summary>
        private FilmDirector? DirectorOf(AnalysisResult r, JsonObject? p, double from, double to, double speed, double fps)
        {
            var asked = J.Get(p, "closeups");
            if (asked == null || asked is JsonValue && !J.Bool(p, "closeups", false)) return null;
            var o = asked as JsonObject;
            var moments = FilmDirector.MomentsOf(r, _analysisWorld!, from, to, J.Int(o, "most") is { } n ? Math.Max(1, Math.Min(50, n)) : 3, CodesOf(o), FilmDirector.Apart(speed));
            return moments.Count == 0 ? null : new FilmDirector(r, i => ReplayAt(r, i), moments, from, to, speed, fps, J.Num(o, "slow", 1e-4, 1), J.Num(o, "zoom", 0.1, 20) ?? 1);
        }

        /// <summary>Gives the director the view a film starts from: the asked one, beside what it follows, or one that holds all that moves.</summary>
        private void Frame(AnalysisResult r, FilmDirector director, JsonObject view, double fov, int w, int h)
        {
            double tan = Math.Min(Math.Tan(fov * Math.PI / 360), Math.Tan(fov * Math.PI / 360) * h / w);
            string? follow = J.Str(view, "object") is { } key ? ObjectId(key) : null;
            var (centre, radius, upright) = MotionBounds(r, director.Times[0], director.Times[^1]);
            if (follow != null && J.Get(view, "target") == null)
            {
                // beside what it follows, as analysis.frame stands
                centre = FilmDirector.BodyAt(r, follow, director.Times[0]) ?? centre;
                radius = Math.Max(0.05, SceneBounds(ReplayAt(r, 0)).Radius * 0.35);
            }

            var target = J.Vec(view, "target", 1e4) ?? centre;
            var eye = J.Vec(view, "eye", 1e4) ?? target + new Vec3(-0.62, -0.55, upright ? 0.22 : 0.56).Normalized() * Math.Max(0.15, radius / Math.Sin(Math.Atan(tan)) * 1.15);
            director.Frame(eye, target, tan, follow);
        }

        private static void Look(FilmDirector director, JsonObject view, double t)
        {
            var (eye, target) = director.Look(t);
            view.Remove("object");
            view["eye"] = J.V(eye);
            view["target"] = J.V(target);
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
            Frame(r, director, view, J.Num(p, "fov_deg", 5, 170) ?? 50, J.Int(p, "width") ?? 480, J.Int(p, "height") ?? 360);
            foreach (double t in director.Times)
            {
                var (eye, target) = director.Look(t);
                plan.Add((t - start, director.Rate(t), eye, target));
            }

            return plan;
        }

        /// <summary>One film a camera, all of the same recording at the same times: path-name.mp4 beside one another (or .webm).</summary>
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
                CheckAction("analysis.video", "cameras[" + k + "]", c, "name", "view");   // [api-ic-ad]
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
