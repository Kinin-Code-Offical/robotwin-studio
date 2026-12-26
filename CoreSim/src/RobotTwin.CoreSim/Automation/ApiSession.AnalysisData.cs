using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Reports;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [api-analiz] Everything a render computed, for a program as for the app's render window: a picture of the replay at
    /// any moment from any viewpoint with a field painted on (stress, fatigue damage, temperature, speed), each heated part's
    /// temperature grid, each solved part's stress at every node, the natural frequencies, the air flow's frames (forces, the
    /// slice's velocity, pressure and vorticity, the streamlines) and the events.
    /// </summary>
    public sealed partial class ApiSession
    {
        private WorldDocument? _analysisWorld;   // the world as it was when analysis.run ran (the replay's bodies and shapes)
        private WorldRunner? _replay;
        private AnalysisResult? _replayFor;

        /// <summary>
        /// [api-yeni-proje] The last world's results let go when another is loaded: its analysis (and the world it was run on,
        /// and its replay) and its experiment were still read after it (an outside tester's 0.12.0 run: analysis.summary
        /// described the old world's box in an empty one, and an export carried the old experiment).
        /// </summary>
        private void ForgetResults()
        {
            _analysis = null;
            _analysisWorld = null;
            _replay?.Dispose();
            _replay = null;
            _replayFor = null;
            _experiment = null;
            _experimentWorld = string.Empty;
        }

        private void AddAnalysisDataMethods()
        {
            Add("analysis.frame", "{time | event: {code?, source?, index=0, offset_s?} | peak: {channel, of: max|min, offset_s?}, offset_s? (after the event or the peak), eye?[x,y,z], target?[x,y,z] | object?, width=320, height=240, fov_deg=60, output?: rgb|depth|segmentation|instance|points, overlay?: " + string.Join("|", OverlayKinds) + ", overlays?: [{kind, alpha}], scale?: {min: number, max: number, palette: heat|viridis|inferno|coolwarm|grey, log}, deform_scale?, mode=1 (mode_shape: which), arrow_scale? (contact_forces: m/N), occlude=true (lines hidden behind the parts), range_max?, shadows=true, style?: flat|real (real unless an overlay paints it), seed=1 (style real: its rays), device=auto|cpu|gpu} → a picture of the replay {…, time, sample_time, interpolated}", AnalysisFrame);
            Add("analysis.thermal", "{object?, time?} → [{object, name, grid, sources, history}] | one part's temperature grid at a time — the heated parts", AnalysisThermal);
            Add("analysis.stress_field", "{object, time} → {nodes[x,y,z…], surface[…], von_mises_pa[…], displacement_m[…]}", AnalysisStressField);
            Add("analysis.heat_field", "{object?, time?} → [{object, name, cells, hottest_c}] | one part's cells: centres (object frame) and °C at a time — the parts with a temperature field inside", AnalysisHeatField);
            Add("analysis.lidar", "{object?, time?} → [{object, name, scans}] | the scan nearest time: {origin, points[x,y,z…]} — the LiDARs", AnalysisLidar);
            Add("analysis.modal", "→ [{object, name, frequencies_hz[]}]", p => new JsonArray(AnalysisOrThrow().Stress.Where(s => s.Modal != null && s.Modal.Frequencies.Count > 0)
                .Select(s => (JsonNode)new JsonObject { ["object"] = s.ObjectId, ["name"] = s.Name, ["frequencies_hz"] = J.Arr(s.Modal!.Frequencies) }).ToArray()));
            Add("analysis.flow", "{time?} → [{time, name, cd, cl, drag_n …}] | one frame's slice fields and streamlines — the air flow's frames", AnalysisFlow);
            Add("analysis.events", "{from?, to?, kind?, code?, max?} → [{time, source, kind, code, message, message_tr, value}]", AnalysisEvents);
            Add("analysis.video", "{path (.gif | .mp4 | .webm), from?, to? | around: {time | event: {code?, source?, index=0, offset_s?} | peak: {channel, of: max|min, offset_s?}, offset_s?, before_s=0.5, after_s=0.5}, fps=20, speed=1, width=480, height=360, fov_deg=50, eye?[x,y,z], target?[x,y,z] | object?: id, overlay?: name, overlays?: [{…}], scale?: {…} (as analysis.frame's), deform_scale?: number, range_max?: number, shadows=true, style?: flat|real (real unless an overlay paints it), quality=70 (a film), closeups?: true | {most=3, slow?, zoom=1, codes?[]} (the impacts and breaks near and slow), cameras?: [{name, eye?, target?, object?, view?: front|back|left|right|top|iso, fov_deg?, closeups?, … (any of the film's own)}] (one film each, path-name.mp4 | .webm)} → {path, frames, bytes, moments?, films?} (frames between two samples marked *)", AnalysisVideo);
            AddDirectorMethods();   // [video-olay] analysis.moments (Automation/ApiSession.Director.cs)
            AddRenderMomentMethods();   // [render-olay] render.pick (Automation/ApiSession.RenderMoment.cs)
        }

        // ================================================================ the replay as a picture

        /// <summary>The world of the last analysis with every body where the recording had it at sample <paramref name="i"/>.</summary>
        private WorldRunner ReplayAt(AnalysisResult r, int i)
        {
            if (_analysisWorld == null) throw new ApiException(ApiException.Unsupported, "analysis.frame needs an analysis.run of a world in this session", "unsupported", null);
            if (_replay == null || !ReferenceEquals(_replayFor, r))
            {
                _replay?.Dispose();
                _replay = new WorldRunner(_analysisWorld.Clone(), new RunnerOptions { Firmware = false });
                _replayFor = r;
                _replaySpawned = null;
            }

            // [basliksiz-render-kumas] what the recording kept besides the poses: cloths, flexible bodies, liquids, the time
            double time = r.Channels.Count > 0 ? r.Channels.Time(i) : 0;
            var liquids = new List<(string, string, string, double, float[])>();
            foreach (var l in r.Liquids)
            {
                int f = -1;
                for (int k = 0; k < l.Times.Count && l.Times[k] <= time + 1e-9; k++) f = k;
                if (f >= 0) liquids.Add((l.ObjectId, l.Name, l.Kind, l.Spacing, l.Positions(f)));
            }

            var store = r.Channels;
            _replay.Replay = new ReplayMoment
            {
                Time = time,
                Cloth = id => AnalysisRun.RecordedCloth(store, id, i),
                FlexPieces = id => AnalysisRun.RecordedFlexPieces(store, id, i),
                Broken = id => r.Breaks?.At(id, time + 1e-9),
                Cracks = (id, pose) => r.Breaks?.CracksAt(id, time + 1e-9, pose),
                Cable = id => r.Cables.Find(c => c.CableId == id)?.At(time)?.Points,
                Liquids = liquids,
                Value = name => RecordedValue(store, name, i, 0),
                Spawned = _replaySpawned ??= SpawnedIn(store),
            };
            PlaceAt(store, _replay, i, 0);
            return _replay;
        }

        private JsonNode AnalysisFrame(JsonObject? p)
        {
            var r = AnalysisOrThrow();
            var (t, moment) = MomentOf(r, p);   // [render-olay] a time, an event or a peak
            int i = r.Channels.Count > 0 ? AnalysisRun.SampleAt(r.Channels, t + 1e-7) : 0;   // a sample's own time, a hair off, is that sample
            var replay = ReplayAt(r, i);
            bool interpolated = BlendPoses(r, replay, i, t);
            double sampleTime = r.Channels.Count > 0 ? r.Channels.Time(i) : 0;
            double time = interpolated ? t + (r.Channels.Count > 0 ? r.Channels.Time(0) : 0) : sampleTime;
            int w = J.Int(p, "width") ?? 320, h = J.Int(p, "height") ?? 240;
            if (w < 8 || w > 1280) throw ApiException.BadParam("width", "must be within 8 … 1280");
            if (h < 8 || h > 960) throw ApiException.BadParam("height", "must be within 8 … 960");
            double fov = J.Num(p, "fov_deg", 5, 170) ?? 60;
            var output = (J.Str(p, "output") ?? "rgb") switch
            {
                "rgb" => CameraOutput.Rgb, "depth" => CameraOutput.Depth, "segmentation" => CameraOutput.Segmentation,
                "instance" => CameraOutput.Instance, "points" => CameraOutput.Points,
                _ => throw ApiException.BadParam("output", "one of rgb | depth | segmentation | instance | points")
            };
            // [render-olay] the overlays on a fixed scale: the whole recording's range unless given, one palette
            _mode = (int)(J.Num(p, "mode", 1, 1000) ?? 1);   // [analiz-katmanlari-kalan] which vibration mode mode_shape draws
            var asked = OverlaysOf(p);
            var notes = new List<string>();
            foreach (var a in asked.Where(a => UnrecordedKinds.Contains(a.Kind)))
                notes.Add(a.Kind + ": not kept per part by the analysis yet (analysis.field reads the solved fields)");
            var layers = asked.Where(o => TintKinds.Contains(o.Kind)).Select(o =>
            {
                var (v, lo, hi, u) = OverlayValues(r, o.Kind, time, i);
                var sc = ScaleOf(p, lo, hi);
                return (o.Kind, o.Alpha, Values: v, sc.Low, sc.High, Unit: u, sc.Palette, sc.Log);
            }).ToList();
            string overlay = layers.Count > 0 ? layers[0].Kind : asked.Count > 0 ? asked[0].Kind : "none";
            if (layers.Any(l => StressFamily(l.Kind)))
            {
                var unsolved = replay.World.Objects.Where(o => !o.IsStatic && replay.TryGetBody(o.Id, out _) && !r.Stress.Any(s => s.ObjectId == o.Id && s.Frames.Count > 0)).Select(o => o.Name).Distinct().ToList();
                if (unsolved.Count > 0) notes.Add("no stress solved for " + string.Join(", ", unsolved.Take(12)) + ": drawn grey (analysis.run {stress: [...]})");
            }

            var (centre, radius) = SceneBounds(replay);
            Vec3 target;
            if (J.Str(p, "object") is { } key)
            {
                string id = ObjectId(key);
                if (!replay.TryGetBody(id, out var s)) throw ApiException.Missing("body", key);
                target = s.Position;
                radius = Math.Max(0.05, radius * 0.35);
            }
            else target = J.Vec(p, "target", 1e4) ?? centre;

            double distance = Math.Max(0.15, radius / Math.Sin(fov * Math.PI / 360) * 1.15);
            var eye = J.Vec(p, "eye", 1e4) ?? target + new Vec3(-0.62, -0.55, 0.56).Normalized() * distance;
            if ((target - eye).Length < 1e-6) throw ApiException.BadParam("eye", "must not be the target");
            double max = J.Num(p, "range_max", 0.1, 1e4) ?? Math.Max(20, (target - eye).Length * 4);
            Func<SceneBody?, (double R, double G, double B)?>? tint = null;
            (double R, double G, double B)? TintOf(string id)
            {
                double sr = 0, sg = 0, sb = 0, sw = 0;
                bool grey = false;
                foreach (var l in layers)
                {
                    if (!l.Values.TryGetValue(id, out double v) || !double.IsFinite(v))
                    {
                        grey |= StressFamily(l.Kind) || l.Kind == "fatigue";
                        continue;
                    }

                    var c = LayerColour(l.Kind, v, l.Low, l.High, l.Palette, l.Log);
                    sr += l.Alpha * c.R;
                    sg += l.Alpha * c.G;
                    sb += l.Alpha * c.B;
                    sw += l.Alpha;
                }

                if (sw > 0) return (sr / sw, sg / sw, sb / sw);
                return grey ? (0.5, 0.5, 0.52) : null;
            }

            if (layers.Count > 0)
                tint = body => replay.ObjectOf(body) is { } o ? TintOf(o.Id) : null;

            // [render-olay] the solved parts bent by their displacement, magnified; [analiz-katmanlari] coloured node by node
            double deform = J.Num(p, "deform_scale", 0, 1e7) ?? 0;
            if (deform > 0 && replay.Replay != null) replay.Replay.Cracks = (_, _) => null;   // [catlak-kayit] (its lines are on the part as it stands)
            var contour = layers.FirstOrDefault(l => StressFamily(l.Kind));
            // one solved part is coloured by one of its fields: a second one asked is named, not given a legend of nothing
            foreach (var other in layers.Where(l => StressFamily(l.Kind) && l.Kind != contour.Kind).Select(l => l.Kind).Distinct())
                notes.Add(other + ": a solved part takes one colouring a picture; " + contour.Kind + " is drawn (ask " + other + " in a picture of its own)");
            layers = layers.Where(l => !StressFamily(l.Kind) || l.Kind == contour.Kind).ToList();
            if ((deform > 0 || contour.Kind != null) && replay.Replay != null)
            {
                var parts = r.Stress.Where(s => s.Frames.Count > 0).ToDictionary(s => s.ObjectId, s =>
                {
                    var fr = Nearest(s, time);
                    // [analiz-katmanlari-kalan] a mode shape bends the part by its shape (largest movement 1 × deform_scale)
                    if (contour.Kind == "mode_shape" && ModeShape(s) is { } shape)
                        fr = new StressFrame { Time = fr.Time, VonMises = fr.VonMises, Displacement = shape };
                    Func<int, (double R, double G, double B)>? colourOf = contour.Kind == null ? null
                        : n => LayerColour(contour.Kind, NodeValue(contour.Kind, s, fr, n), contour.Low, contour.High, contour.Palette, contour.Log);
                    return SurfaceOf(s, fr, deform, colourOf);
                });
                replay.Replay.Deformed = id => parts.TryGetValue(id, out var m) && m.Mesh != null && !(r.Breaks?.ChangedAt(id) <= time + 1e-9) ? (m.Mesh, TintOf(id), m.Colours) : null;   // [kirilma-render] its pieces from the break on
            }

            // [parca-gerilme] a broken or bent part: each piece coloured by its own stress, round its bends
            if (contour.Kind != null && contour.Kind is not ("fatigue" or "mode_shape") && r.PieceStress.Count > 0 && replay.Replay != null)
            {
                var plain = replay.Replay.Broken;
                replay.Replay.Broken = id => PieceStress.At(r, id, time + 1e-9) is { } pieces ? pieces.Select(x => (PieceLook(x), Vec3.Zero, Quat.Identity)).ToList() : plain(id);

                MeshModel PieceLook(PieceStress.Part x)
                {
                    var look = x.Drawn ?? new MeshModel();
                    var colours = Enumerable.Repeat((0.5, 0.5, 0.52), look.Vertices.Count).ToArray();
                    if (x.Stress is { } stress)
                    {
                        var fr = Nearest(stress, time);
                        var (mesh, at) = SurfaceOf(stress, fr, 0, n => LayerColour(contour.Kind, NodeValue(contour.Kind, stress, fr, n), contour.Low, contour.High, contour.Palette, contour.Log), x.Place);
                        if (mesh != null && at != null) (look, colours) = (mesh, at);
                    }

                    static byte Byte(double c) => (byte)Math.Round(255 * Math.Max(0, Math.Min(1, c)));
                    look.VertexColors = colours.Select(c => new MeshColor(Byte(c.Item1), Byte(c.Item2), Byte(c.Item3))).ToList();
                    look.Look = new Lazy<MeshModel>(() => look);
                    return look;
                }
            }

            // [render-olay-kalan] a part with a temperature field is coloured point by point from its cells, not in one colour
            Func<SceneBody?, Vec3, (double R, double G, double B)?>? tintAt = null;
            var heatLayer = layers.FirstOrDefault(l => l.Kind is "temperature" or "heat_flux");
            var pressureLayer = layers.FirstOrDefault(l => l.Kind == "pressure");
            if (heatLayer.Kind != null && r.HeatFields.Count > 0)
            {
                var tracks = r.HeatFields.Where(f => f.Frames.Count > 0).ToDictionary(f => f.ObjectId, StringComparer.OrdinalIgnoreCase);
                tintAt = (body, point) =>
                {
                    if (body == null || replay.ObjectOf(body) is not { } o || !tracks.TryGetValue(o.Id, out var f)) return null;
                    var local = body.Orientation.InverseRotate(point - body.Position);   // the field's grid is in its body's frame
                    double v = heatLayer.Kind == "temperature" ? f.Cell(f.Grid.CellAt(local), time) : HeatFluxAt(f, local, time, f.Conductivity > 0 ? f.Conductivity : 0.2);
                    return double.IsFinite(v) ? LayerColour(heatLayer.Kind, v, heatLayer.Low, heatLayer.High, heatLayer.Palette, heatLayer.Log) : null;
                };
            }
            else if (pressureLayer.Kind != null && r.Pressure is { Times.Count: > 0 } pt)
            {
                // [analiz-katmanlari-kalan] a wetted surface coloured by the nearest pressure patch the liquid left on it
                var patches = pt.Frames[NearestIndex(pt.Times, time)].GroupBy(x => x.ObjectId).ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.OrdinalIgnoreCase);
                tintAt = (body, point) =>
                {
                    if (body == null || replay.ObjectOf(body) is not { } o || !patches.TryGetValue(o.Id, out var list)) return null;
                    var near = list.OrderBy(x => (x.Position - point).LengthSquared).First();
                    if ((near.Position - point).Length > 0.05) return null;
                    return LayerColour("pressure", near.Pressure, pressureLayer.Low, pressureLayer.High, pressureLayer.Palette, pressureLayer.Log);
                };
            }

            var reading = RayCamera.Render(replay, eye, LookAt(eye, target), w, h, fov, max, output, null, "analysis", tint, J.Bool(p, "shadows", true), tintAt: tintAt, gpu: true, real: RealOf(p, output, painted: asked.Count > 0), device: DeviceOf(p));
            // [analiz-katmanlari] the contact forces as arrows, the streamlines as lines, over the colour picture
            var legend = new JsonArray(layers.Select(l => (JsonNode)new JsonObject
            {
                ["kind"] = l.Kind, ["unit"] = l.Unit, ["min"] = J.N(l.Low), ["max"] = J.N(l.High), ["palette"] = l.Palette, ["log"] = l.Log,
                ["reversed"] = Reversed(l.Kind), ["alpha"] = J.N(l.Alpha), ["per_node"] = StressFamily(l.Kind) && l.Kind == contour.Kind,
            }).ToArray());
            float[]? depthOfPicture = null;
            foreach (var a in asked.Where(a => LineKinds.Contains(a.Kind)))
            {
                var segments = LinesOf(r, a.Kind, time, radius, p, notes, out double lo, out double hi, out string u, replay);
                var sc = ScaleOf(p, lo, hi);
                if (output == CameraOutput.Rgb && segments.Count > 0 && depthOfPicture == null && J.Bool(p, "occlude", true))
                {
                    var d = RayCamera.Render(replay, eye, LookAt(eye, target), w, h, fov, max, CameraOutput.Depth, null, "analysis", gpu: true);
                    var bytes = Convert.FromBase64String((string)d["data"]!);
                    depthOfPicture = new float[w * h];
                    Buffer.BlockCopy(bytes, 0, depthOfPicture, 0, Math.Min(bytes.Length, depthOfPicture.Length * 4));
                }

                if (output == CameraOutput.Rgb && segments.Count > 0)
                    DrawLines(reading, eye, LookAt(eye, target), w, h, fov, segments.Select(x => (x.A, x.B, LayerColour(a.Kind, x.Value, sc.Low, sc.High, sc.Palette, sc.Log))), depthOfPicture);
                legend.Add(new JsonObject { ["kind"] = a.Kind, ["unit"] = u, ["min"] = J.N(sc.Low), ["max"] = J.N(sc.High), ["palette"] = sc.Palette, ["log"] = sc.Log, ["lines"] = segments.Count });
            }

            if (legend.Count > 0) reading["legend"] = legend;
            if (notes.Count > 0) reading["notes"] = new JsonArray(notes.Select(n => (JsonNode)n).ToArray());
            reading["time"] = J.N(time);
            reading["sample_time"] = J.N(sampleTime);
            reading["interpolated"] = interpolated;
            if (moment != null) reading["moment"] = moment;
            if (deform > 0) reading["deform_scale"] = J.N(deform);
            reading["eye"] = J.V(eye);
            reading["target"] = J.V(target);
            JsonObject Layer((string Kind, double Alpha, Dictionary<string, double> Values, double Low, double High, string Unit, string Palette, bool Log) l) => new JsonObject
            {
                ["kind"] = l.Kind, ["alpha"] = J.N(l.Alpha),
                ["scale"] = new JsonObject { ["low"] = J.N(l.Low), ["high"] = J.N(l.High), ["unit"] = l.Unit, ["palette"] = l.Palette, ["log"] = l.Log },
                ["values"] = new JsonObject(l.Values.Where(kv => double.IsFinite(kv.Value)).Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)J.N(kv.Value)))),
            };
            if (output == CameraOutput.Rgb) reading["style"] = RealOf(p, output, painted: asked.Count > 0) != null ? "real" : "flat";
            if (layers.Count > 0)
            {
                var first = Layer(layers[0]);
                reading["overlay"] = overlay;
                reading["scale"] = first["scale"]!.DeepClone();
                reading["values"] = first["values"]!.DeepClone();
                if (layers.Count > 1 || J.Get(p, "overlays") != null) reading["overlays"] = new JsonArray(layers.Select(l => (JsonNode)Layer(l)).ToArray());
            }

            return reading;
        }

        // ================================================================ the replay as a moving picture

        private JsonNode AnalysisVideo(JsonObject? p)
        {
            string path = SafePath(J.ReqStr(p, "path"), ".gif", ".mp4", ".webm");
            if (J.Get(p, "cameras") != null) return CameraFilms(AnalysisOrThrow(), p!, path);   // [video-olay]
            var v = ReplayFilm(AnalysisOrThrow(), p, "en", IsFilm(path) ? path : null);
            if (Path.GetDirectoryName(path) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
            File.WriteAllBytes(path, v.Film);
            return new JsonObject
            {
                ["path"] = path, ["bytes"] = v.Film.Length, ["frames"] = v.Frames, ["width"] = v.Width, ["height"] = v.Height,
                ["fps"] = J.N(v.Fps), ["from"] = J.N(v.From), ["to"] = J.N(v.To), ["eye"] = v.Eye, ["target"] = v.Target,
                ["moments"] = _filmed is { Count: > 0 } seen ? new JsonArray(seen.Select(m => (JsonNode?)MomentJson(m)).ToArray()) : null,
            };
        }

        /// <summary>
        /// [api-deney] The replay from <c>from</c> to <c>to</c> as an animated GIF or an MP4, frame by frame as analysis.frame draws it
        /// (an overlay too). Unless it follows an object or is given a viewpoint, one view holds the whole video: aimed at the
        /// middle of everywhere the moving bodies went, far enough for all of it (a falling sheet from its start to the floor).
        /// <c>speed</c> below 1 is slow motion.
        /// </summary>
        private (byte[] Film, int Frames, int Width, int Height, double Fps, double From, double To, string Caption, JsonNode? Eye, JsonNode? Target) ReplayFilm(AnalysisResult r, JsonObject? p, string language, string? film = null)
        {
            var store = r.Channels;
            if (store.Count == 0) throw ApiException.Missing("recording", "analysis");
            double start = store.Time(0), end = store.Time(store.Count - 1);
            double from = Math.Max(start, J.Num(p, "from", -1e9, 1e9) ?? start), to = Math.Min(end, J.Num(p, "to", -1e9, 1e9) ?? end);
            if (J.Get(p, "around") is JsonObject around)
            {
                // [render-olay] the seconds round an event or a channel's peak
                var (at, _) = MomentOf(r, around);
                from = Math.Max(start, start + at - (J.Num(around, "before_s", 0, 1e6) ?? 0.5));
                to = Math.Min(end, start + at + (J.Num(around, "after_s", 0, 1e6) ?? 0.5));
            }
            if (!(to > from)) throw ApiException.BadParam("to", "must be after from, within the recording (" + start.ToString("0.###", CultureInfo.InvariantCulture) + " … " + end.ToString("0.###", CultureInfo.InvariantCulture) + " s)");
            double fps = J.Num(p, "fps", 1, 60) ?? 20, speed = J.Num(p, "speed", 0.01, 100) ?? 1;
            int w = J.Int(p, "width") ?? 480, h = J.Int(p, "height") ?? 360;
            bool coded = film != null;   // (an MP4 or a WebM is coded as it is drawn)
            int widest = coded ? 1920 : 1280, tallest = coded ? 1080 : 960, most = coded ? 18000 : 1500;
            if (w < 16 || w > widest) throw ApiException.BadParam("width", "must be within 16 … " + widest);
            if (h < 16 || h > tallest) throw ApiException.BadParam("height", "must be within 16 … " + tallest);
            if (coded && !IsWebm(film!)) EvenSize(w, h);
            var director = DirectorOf(r, p, from, to, speed, fps);   // [video-olay] Automation/ApiSession.Director.cs
            _filmed = director?.Moments;
            var times = director?.Times;
            int frames = times?.Count ?? (int)Math.Floor((to - from) / speed * fps + 1e-9) + 1;
            if (frames > most) throw ApiException.BadParam("fps", "at most " + most + " frames: fewer a second, a shorter span or a faster speed");
            double fov = J.Num(p, "fov_deg", 5, 170) ?? 50;
            var view = new JsonObject { ["width"] = w, ["height"] = h, ["fov_deg"] = J.N(fov) };
            foreach (string key in new[] { "object", "overlay", "overlays", "scale", "deform_scale", "eye", "target", "range_max", "shadows", "style" })
                if (J.Get(p, key) is { } n) view[key] = JsonNode.Parse(n.ToJsonString());
            if (!view.ContainsKey("object") && !view.ContainsKey("eye") && !view.ContainsKey("target"))
            {
                // from above and aside, as the render's own view; from nearly level when what moved went up or down more
                // than across (a fall, a jump, a lift): the height it lost reads against the floor
                var (centre, radius, upright) = MotionBounds(r, from, to);
                // far enough for the narrower of the two angles (a 4:3 frame sees less up and down than across)
                double half = Math.Min(fov * Math.PI / 360, Math.Atan(Math.Tan(fov * Math.PI / 360) * h / w));
                double distance = Math.Max(0.15, radius / Math.Sin(half) * 1.15);
                view["target"] = J.V(centre);
                view["eye"] = J.V(centre + new Vec3(-0.62, -0.55, upright ? 0.22 : 0.56).Normalized() * distance);
            }

            if (director != null) Frame(r, director, view, fov, w, h);
            var pictures = new List<byte[]>(coded ? 0 : frames);
            using var ms = new MemoryStream();
            using var writer = coded ? OpenFilm(ms, film!, w, h, fps, QualityOf(p)) : null;
            for (int k = 0; k < frames; k++)
            {
                double now = times?[k] ?? Math.Min(to, from + k * speed / fps);
                view["time"] = J.N(now - start);
                if (director != null) Look(director, view, now);
                var reading = (JsonObject)AnalysisFrame(view);
                var rgb = Convert.FromBase64String((string)reading["data"]!);
                var bgra = new byte[w * h * 4];
                for (int i = 0, n = w * h; i < n; i++)
                {
                    bgra[i * 4] = rgb[i * 3 + 2];
                    bgra[i * 4 + 1] = rgb[i * 3 + 1];
                    bgra[i * 4 + 2] = rgb[i * 3];
                    bgra[i * 4 + 3] = 255;
                }

                bool between = reading["interpolated"]?.GetValue<bool>() == true;   // [render-olay] a frame between two samples: marked *
                Stamp(bgra, w, h, "t=" + ((double)view["time"]!).ToString(director != null ? "0.000" : "0.00", CultureInfo.InvariantCulture) + "s" + (between ? "*" : string.Empty) +
                    (director != null ? " x" + director.Rate(now).ToString("0.###", CultureInfo.InvariantCulture) : string.Empty));
                if (writer != null) writer.Add(Rgb(bgra));
                else pictures.Add(bgra);
            }

            writer?.Close();
            if (writer == null) GifWriter.Write(ms, w, h, pictures, (int)Math.Round(1000 / fps));
            var inv = CultureInfo.InvariantCulture;
            string caption = language == "tr"
                ? string.Format(Formats.TextCulture.Turkish, "{0:0.##}–{1:0.##} s, saniyede {2:0.#} kare, {3:0.##}× hız{4}", from, to, fps, speed, view.ContainsKey("overlay") ? ", " + J.Str(view, "overlay") : string.Empty)
                : string.Format(inv, "{0:0.##}–{1:0.##} s at {2:0.#} frames a second, {3:0.##}× speed{4}", from, to, fps, speed, view.ContainsKey("overlay") ? ", " + J.Str(view, "overlay") : string.Empty);
            return (ms.ToArray(), frames, w, h, fps, from, to, caption, view["eye"]?.ToJsonString() is { } e ? JsonNode.Parse(e) : null,
                view["target"]?.ToJsonString() is { } t ? JsonNode.Parse(t) : null);
        }

        /// <summary>
        /// The middle of everywhere the recorded bodies went between two times, how far the farthest place is (m), and whether
        /// they went up or down more than across.
        /// </summary>
        private (Vec3 Centre, double Radius, bool Upright) MotionBounds(AnalysisResult r, double from, double to)
        {
            var store = r.Channels;
            double lo0 = double.PositiveInfinity, lo1 = double.PositiveInfinity, lo2 = double.PositiveInfinity;
            double hi0 = double.NegativeInfinity, hi1 = double.NegativeInfinity, hi2 = double.NegativeInfinity, size = 0.02;
            foreach (var cx in store.Channels.Where(c => c.Name.StartsWith("body/", StringComparison.Ordinal) && c.Name.EndsWith("/px", StringComparison.Ordinal)))
            {
                string stem = cx.Name.Substring(0, cx.Name.Length - 3);
                if (store.Find(stem + "/py") is not { } cy || store.Find(stem + "/pz") is not { } cz) continue;
                size = Math.Max(size, FilmDirector.RadiusOf(_analysisWorld, stem.Substring(5)));
                for (int i = 0; i < store.Count && i < cx.Count && i < cy.Count && i < cz.Count; i++)
                {
                    double t = store.Time(i);
                    if (t < from - 1e-9 || t > to + 1e-9 || !double.IsFinite(cx[i]) || !double.IsFinite(cy[i]) || !double.IsFinite(cz[i])) continue;
                    lo0 = Math.Min(lo0, cx[i]); hi0 = Math.Max(hi0, cx[i]);
                    lo1 = Math.Min(lo1, cy[i]); hi1 = Math.Max(hi1, cy[i]);
                    lo2 = Math.Min(lo2, cz[i]); hi2 = Math.Max(hi2, cz[i]);
                }
            }

            if (!(hi0 >= lo0))
            {
                var (c, radius) = SceneBounds(ReplayAt(r, AnalysisRun.SampleAt(store, from)));
                return (c, radius, false);
            }

            var centre = new Vec3((lo0 + hi0) / 2, (lo1 + hi1) / 2, (lo2 + hi2) / 2);
            // the bodies' size round their centres: a sheet's half width, a robot's half length
            return (centre, new Vec3(hi0 - lo0, hi1 - lo1, hi2 - lo2).Length / 2 + size, hi2 - lo2 > Math.Max(hi0 - lo0, hi1 - lo1));
        }

        /// <summary>
        /// The moment burnt into a video's frame, top left: light digits on a dark plate, from a 3 × 5 font scaled to the
        /// frame (a GIF has no captions; a report's reader sees when each frame was).
        /// </summary>
        private static void Stamp(byte[] bgra, int w, int h, string text)
        {
            int s = Math.Max(1, Math.Min(4, w / 160)), pad = s * 2, x0 = s * 4, y0 = s * 4;
            int width = text.Length * 4 * s - s + 2 * pad, height = 5 * s + 2 * pad;
            void Px(int x, int y, byte v)
            {
                if (x < 0 || y < 0 || x >= w || y >= h) return;
                int k = (y * w + x) * 4;
                bgra[k] = bgra[k + 1] = bgra[k + 2] = v;
            }

            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++) Px(x0 + x, y0 + y, 0x22);
            for (int c = 0; c < text.Length; c++)
            {
                if (!Glyphs.TryGetValue(text[c], out var rows)) continue;
                for (int gy = 0; gy < 5; gy++)
                    for (int gx = 0; gx < 3; gx++)
                        if (rows[gy][gx] == '1')
                            for (int dy = 0; dy < s; dy++)
                                for (int dx = 0; dx < s; dx++) Px(x0 + pad + (c * 4 + gx) * s + dx, y0 + pad + gy * s + dy, 0xF2);
            }
        }

        internal static readonly Dictionary<char, string[]> Glyphs = new Dictionary<char, string[]>
        {
            ['0'] = new[] { "111", "101", "101", "101", "111" }, ['1'] = new[] { "010", "110", "010", "010", "111" },
            ['2'] = new[] { "111", "001", "111", "100", "111" }, ['3'] = new[] { "111", "001", "111", "001", "111" },
            ['4'] = new[] { "101", "101", "111", "001", "001" }, ['5'] = new[] { "111", "100", "111", "001", "111" },
            ['6'] = new[] { "111", "100", "111", "101", "111" }, ['7'] = new[] { "111", "001", "010", "010", "010" },
            ['8'] = new[] { "111", "101", "111", "101", "111" }, ['9'] = new[] { "111", "101", "111", "001", "111" },
            ['.'] = new[] { "000", "000", "000", "000", "010" }, ['='] = new[] { "000", "111", "000", "111", "000" },
            ['t'] = new[] { "010", "111", "010", "010", "011" }, ['s'] = new[] { "011", "100", "010", "001", "110" },
            ['-'] = new[] { "000", "000", "111", "000", "000" }, [' '] = new[] { "000", "000", "000", "000", "000" },
            ['*'] = new[] { "000", "101", "010", "101", "000" }, ['x'] = new[] { "000", "101", "010", "101", "000" },
        };

        private static StressFrame Nearest(StressResult s, double time) => s.Frames.OrderBy(f => Math.Abs(f.Time - time)).First();

        private static (Dictionary<string, double>, double, double, string) StressValues(AnalysisResult r, double time)
        {
            var v = r.Stress.Where(s => s.Frames.Count > 0).ToDictionary(s => s.ObjectId, s => Nearest(s, time).UsedMost(s.Yield));
            foreach (string id in r.PieceStress.Select(x => x.ObjectId).Distinct().ToList())   // [parca-gerilme] its hardest piece, once it is in pieces
                if (PieceStress.At(r, id, time + 1e-9) is { } pieces && pieces.Any(x => x.Stress != null)) v[id] = pieces.Where(x => x.Stress != null).Max(x => Nearest(x.Stress!, time).UsedMost(x.Stress!.Yield));
            return (v, 0, 1, "of yield");
        }

        private static (Dictionary<string, double>, double, double, string) FatigueValues(AnalysisResult r)
        {
            var v = new Dictionary<string, double>();
            foreach (var s in r.Stress)
            {
                var d = RenderReports.FatigueDamage(s);
                if (d.Length > 0 && d.Max() > 0) v[s.ObjectId] = Math.Log10(d.Max());
            }

            double high = v.Count > 0 ? v.Values.Max() : 0;
            return (v, high - 6, high, "log10 damage (Miner)");
        }

        private static (Dictionary<string, double>, double, double, string) TemperatureValues(AnalysisResult r, double time)
        {
            var v = new Dictionary<string, double>();
            foreach (var th in r.Thermal.Where(x => x.Frames.Count > 0))
            {
                int f = ThermalFrame(th, time);
                v[th.ObjectId] = th.Frames[f].Where(x => double.IsFinite(x)).DefaultIfEmpty(float.NaN).Max();
            }

            // [render-olay] the scale is the whole recording's, so every frame gives a colour the same value
            var all = r.Thermal.SelectMany(th => th.Frames.Select(fr => fr.Where(x => float.IsFinite(x)).DefaultIfEmpty(float.NaN).Max())).Where(x => float.IsFinite(x)).ToList();
            double low = all.Count > 0 ? all.Min() : 20;
            double high = all.Count > 0 ? all.Max() : low + 1;
            return (v, low, Math.Max(low + 1, high), "°C");
        }

        private static (Dictionary<string, double>, double, double, string) SpeedValues(AnalysisResult r, int i)
        {
            var v = new Dictionary<string, double>();
            double high = 0;
            foreach (var c in r.Channels.Channels.Where(c => c.Name.StartsWith("body/", StringComparison.Ordinal) && c.Name.EndsWith("/v", StringComparison.Ordinal) && c.Count > 0))
            {
                string id = c.Name.Substring(5, c.Name.Length - 7);
                if (i < c.Count) v[id] = c[i];
                high = Math.Max(high, c.ToArray().Where(double.IsFinite).DefaultIfEmpty(0).Max());
            }

            return (v, 0, Math.Max(1e-3, high), "m/s");
        }

        private static int ThermalFrame(ThermalResult th, double time)
        {
            int f = 0;
            for (int k = 0; k < th.Times.Count && k < th.Frames.Count; k++)
                if (th.Times[k] <= time + 1e-9) f = k;
            return f;
        }

        // ================================================================ the fields

        private JsonNode AnalysisThermal(JsonObject? p)
        {
            var r = AnalysisOrThrow();
            if (J.Str(p, "object") is not { } key)
                return new JsonArray(r.Thermal.Select(th => (JsonNode)new JsonObject
                {
                    ["object"] = th.ObjectId, ["name"] = th.Name, ["kind"] = th.Kind, ["material"] = th.Material,
                    ["grid"] = new JsonObject { ["nx"] = th.Nx, ["ny"] = th.Ny, ["nz"] = th.Nz, ["dx"] = J.N(th.Dx), ["dy"] = J.N(th.Dy), ["dz"] = J.N(th.Dz) },
                    ["sources"] = new JsonArray(th.Sources.Select(s => (JsonNode)new JsonObject { ["name"] = s.Name, ["x"] = J.N(s.X), ["y"] = J.N(s.Y) }).ToArray()),
                    ["peak_c"] = J.N(th.PeakTemperature),
                    ["frames"] = th.Frames.Count,
                    ["history"] = new JsonArray(th.History.Select(x => (JsonNode)new JsonObject { ["time"] = J.N(x.Time), ["max_c"] = J.N(x.Max), ["mean_c"] = J.N(x.Mean), ["power_w"] = J.N(x.Power) }).ToArray()),
                }).ToArray());

            var part = r.Thermal.FirstOrDefault(x => x.ObjectId == key || string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase))
                       ?? throw ApiException.Missing("heated_part", key);
            if (part.Frames.Count == 0) throw ApiException.Missing("thermal_frame", key);
            int f = ThermalFrame(part, J.Num(p, "time", -1e9, 1e9) ?? double.MaxValue);
            var grid = part.Frames[f];
            return new JsonObject
            {
                ["object"] = part.ObjectId, ["name"] = part.Name, ["time"] = J.N(f < part.Times.Count ? part.Times[f] : double.NaN),
                ["nx"] = part.Nx, ["ny"] = part.Ny, ["nz"] = part.Nz, ["dx"] = J.N(part.Dx), ["dy"] = J.N(part.Dy), ["dz"] = J.N(part.Dz),
                ["layout"] = "values[(k*ny + j)*nx + i], i along x, j along y, k up; metres from the part's corner",
                ["values_c"] = J.Arr(grid.Select(x => (double)x)),
                ["min_c"] = J.N(grid.Where(x => float.IsFinite(x)).DefaultIfEmpty(float.NaN).Min()),
                ["max_c"] = J.N(grid.Where(x => float.IsFinite(x)).DefaultIfEmpty(float.NaN).Max()),
            };
        }

        /// <summary>[e-render-fizik] The temperature inside a part (WorldPhysics.HeatField): its cells' centres in the object's frame and °C.</summary>
        private JsonNode AnalysisHeatField(JsonObject? p)
        {
            var r = AnalysisOrThrow();
            if (J.Str(p, "object") is not { } key)
                return new JsonArray(r.HeatFields.Select(h => (JsonNode)new JsonObject
                {
                    ["object"] = h.ObjectId, ["name"] = h.Name, ["cells"] = h.Grid.Count, ["frames"] = h.Frames.Count,
                    ["hottest_c"] = J.N(h.Hottest), ["coldest_c"] = J.N(h.Coldest),
                }).ToArray());

            var f = r.HeatFields.FirstOrDefault(x => x.ObjectId == key || string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase))
                    ?? throw ApiException.Missing("heat_field", key);
            double time = J.Num(p, "time", -1e9, 1e9) ?? (f.Times.Count > 0 ? f.Times[f.Times.Count - 1] : 0);
            var centres = new List<double>(f.Grid.Count * 3);
            var values = new List<double>(f.Grid.Count);
            for (int c = 0; c < f.Grid.Count; c++)
            {
                var at = f.CentreInObject(c);
                centres.Add(at.X);
                centres.Add(at.Y);
                centres.Add(at.Z);
                values.Add(f.Cell(c, time));
            }

            return new JsonObject
            {
                ["object"] = f.ObjectId, ["name"] = f.Name, ["time"] = J.N(time), ["cells"] = f.Grid.Count, ["cell_size"] = J.V(f.Grid.CellSize),
                ["layout"] = "centres as x,y,z per cell in the object's frame (m); values_c in the same order",
                ["centres"] = J.Arr(centres), ["values_c"] = J.Arr(values),
                ["hottest_c"] = J.N(values.DefaultIfEmpty(double.NaN).Max()), ["coldest_c"] = J.N(values.DefaultIfEmpty(double.NaN).Min()),
            };
        }

        /// <summary>[r-sensor] A LiDAR's recorded scans (the other sensors are channels: analysis.channels with prefix "sense/").</summary>
        private JsonNode AnalysisLidar(JsonObject? p)
        {
            var r = AnalysisOrThrow();
            if (J.Str(p, "object") is not { } key)
                return new JsonArray(r.Lidars.Select(l => (JsonNode)new JsonObject { ["object"] = l.ObjectId, ["name"] = l.Name, ["scans"] = l.Frames.Count }).ToArray());
            var track = r.Lidars.FirstOrDefault(x => x.ObjectId == key || string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase)) ?? throw ApiException.Missing("lidar", key);
            int f = track.At(J.Num(p, "time", -1e9, 1e9) ?? 0);
            if (f < 0) throw ApiException.Missing("scan", key);
            var fr = track.Frames[f];
            return new JsonObject
            {
                ["object"] = track.ObjectId, ["name"] = track.Name, ["time"] = J.N(track.Times[f]),
                ["origin"] = new JsonArray(J.N(fr[0]), J.N(fr[1]), J.N(fr[2])),
                ["points"] = J.Arr(fr.Skip(3).Select(x => (double)x)), ["count"] = (fr.Length - 3) / 3,
            };
        }

        private JsonNode AnalysisStressField(JsonObject? p)
        {
            var r = AnalysisOrThrow();
            string key = J.ReqStr(p, "object");
            var s = r.Stress.FirstOrDefault(x => x.ObjectId == key || string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase))
                    ?? throw ApiException.Missing("solved_part", key);
            if (s.Frames.Count == 0) throw ApiException.Missing("stress_frame", key);
            var f = Nearest(s, J.Num(p, "time", -1e9, 1e9) ?? 0);
            return new JsonObject
            {
                ["object"] = s.ObjectId, ["name"] = s.Name, ["material"] = s.Material, ["yield_pa"] = J.N(s.Yield), ["time"] = J.N(f.Time),
                ["method"] = s.Method, ["order"] = s.Order,
                ["nodes"] = J.Arr(s.Nodes.Select(x => (double)x)),
                ["surface"] = new JsonArray(s.Surface.Select(x => (JsonNode)x).ToArray()),
                ["von_mises_pa"] = J.Arr(f.VonMises.Select(x => (double)x)),
                ["displacement_m"] = J.Arr(f.Displacement.Select(x => (double)x)),
                ["max_von_mises_pa"] = J.N(f.MaxVonMises),
                ["fatigue_damage"] = J.Arr(RenderReports.FatigueDamage(s).Select(x => (double)x)),
                ["layout"] = "nodes and displacement as x,y,z per node in the part's frame (m); surface: triangles (order 2: six nodes each, corners then mid-edges)",
            };
        }

        private JsonNode AnalysisFlow(JsonObject? p)
        {
            var r = AnalysisOrThrow();
            var frames = r.AeroFrames.Count > 0 ? r.AeroFrames.ToList() : r.Aero != null ? new List<CfdResult> { r.Aero } : new List<CfdResult>();
            if (J.Num(p, "time", -1e9, 1e9) is not { } t)
                return new JsonArray(frames.Select(a => (JsonNode)new JsonObject
                {
                    ["time"] = J.N(a.Time), ["name"] = a.Name, ["is_3d"] = a.Is3D, ["axis"] = a.Axis, ["nx"] = a.Nx, ["ny"] = a.Ny, ["nz"] = a.Nz,
                    ["dx"] = J.N(a.Dx), ["speed_m_s"] = J.N(a.Speed), ["cd"] = J.N(a.MeanCd), ["cl"] = J.N(a.MeanCl), ["drag_n"] = J.N(a.DragForce),
                    ["strouhal"] = J.N(a.Strouhal), ["converged"] = a.Converged, ["streamlines"] = a.Streamlines.Count,
                }).ToArray());

            if (frames.Count == 0) throw ApiException.Missing("flow_frame", "time");
            var c = frames.OrderBy(a => Math.Abs(a.Time - t)).First();
            return new JsonObject
            {
                ["time"] = J.N(c.Time), ["name"] = c.Name, ["is_3d"] = c.Is3D, ["axis"] = c.Axis, ["nx"] = c.Nx, ["ny"] = c.Ny, ["dx"] = J.N(c.Dx), ["origin"] = J.V(c.Origin),
                ["layout"] = "slice fields [j*nx + i]; velocity m/s, pressure Pa gauge, vorticity 1/s; streamlines as x,y,z,speed per point (m, m/s)",
                ["ux"] = J.Arr(c.Ux.Select(x => (double)x)), ["uy"] = J.Arr(c.Uy.Select(x => (double)x)),
                ["pressure_pa"] = J.Arr(c.Pressure.Select(x => (double)x)), ["vorticity"] = J.Arr(c.Vorticity.Select(x => (double)x)),
                ["solid"] = new JsonArray(c.Solid.Select(x => (JsonNode)x).ToArray()),
                ["streamlines"] = new JsonArray(c.Streamlines.Select(l => (JsonNode)J.Arr(l.Select(x => (double)x))).ToArray()),
                ["cd"] = J.N(c.MeanCd), ["cl"] = J.N(c.MeanCl), ["drag_n"] = J.N(c.DragForce),
            };
        }

        /// <summary>[api-secenek] An event's code as <see cref="EventCodes"/> tells them; one nothing ever has is refused.</summary>
        private static void KnownCode(string code, string param)
        {
            if (!EventCodes.Descriptions.ContainsKey(code)) throw ApiException.UnknownName("event code", code, EventCodes.Descriptions.Keys, param, "unknown_event");
        }

        private static void KnownKind(string kind, string param)
        {
            var kinds = Enum.GetNames(typeof(RunnerEventKind)).Select(k => k.ToLowerInvariant()).ToList();
            if (!kinds.Contains(kind.ToLowerInvariant())) throw ApiException.UnknownName("event kind", kind, kinds, param, "unknown_event");
        }

        private JsonNode AnalysisEvents(JsonObject? p)
        {
            var r = AnalysisOrThrow();
            double from = J.Num(p, "from", -1e9, 1e9) ?? double.NegativeInfinity, to = J.Num(p, "to", -1e9, 1e9) ?? double.PositiveInfinity;
            string? kind = J.Str(p, "kind"), code = J.Str(p, "code");
            // [api-secenek] a misspelled code was answered with an empty list; one of an older recording's own is known too
            if (kind != null && !r.Events.Any(e => string.Equals(e.Kind, kind, StringComparison.OrdinalIgnoreCase))) KnownKind(kind, "kind");
            if (code != null && !r.Events.Any(e => e.Code == code)) KnownCode(code, "code");
            int max = J.Int(p, "max", 1, 1_000_000) ?? int.MaxValue;   // [kesik-liste]
            return new JsonArray(r.Events.Where(e => e.Time >= from && e.Time <= to && (kind == null || string.Equals(e.Kind, kind, StringComparison.OrdinalIgnoreCase)) && (code == null || e.Code == code)).Take(max)
                .Select(e => (JsonNode)new JsonObject
                {
                    ["time"] = J.N(e.Time), ["source"] = RunnerEvent.SourceEnglish(e.Source), ["kind"] = e.Kind, ["code"] = e.Code,
                    ["message"] = e.English.Length > 0 ? e.English : e.Message, ["message_tr"] = e.Message, ["value"] = J.N(e.Value),
                }).ToArray());
        }
    }
}
