using System;
using System.Collections.Generic;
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
        private string? _analysisWorld;   // the world as it was when analysis.run ran (the replay's bodies and shapes)
        private WorldRunner? _replay;
        private AnalysisResult? _replayFor;

        private void AddAnalysisDataMethods()
        {
            Add("analysis.frame", "{time, eye?[x,y,z], target?[x,y,z] | object?, width=320, height=240, fov_deg=60, output?: rgb|depth|segmentation|instance|points, overlay?: stress|fatigue|temperature|speed} → a picture of the replay", AnalysisFrame);
            Add("analysis.thermal", "{object?, time?} → heated parts [{object, name, grid, sources, history}] | one part's temperature grid at a time", AnalysisThermal);
            Add("analysis.stress_field", "{object, time} → {nodes[x,y,z…], surface[…], von_mises_pa[…], displacement_m[…]}", AnalysisStressField);
            Add("analysis.heat_field", "{object?, time?} → parts with a temperature field inside [{object, name, cells, hottest_c}] | one part's cells: centres (object frame) and °C at a time", AnalysisHeatField);
            Add("analysis.lidar", "{object?, time?} → LiDARs [{object, name, scans}] | the scan nearest time: {origin, points[x,y,z…]}", AnalysisLidar);
            Add("analysis.modal", "→ [{object, name, frequencies_hz[]}]", p => new JsonArray(AnalysisOrThrow().Stress.Where(s => s.Modal != null && s.Modal.Frequencies.Count > 0)
                .Select(s => (JsonNode)new JsonObject { ["object"] = s.ObjectId, ["name"] = s.Name, ["frequencies_hz"] = J.Arr(s.Modal!.Frequencies) }).ToArray()));
            Add("analysis.flow", "{time?} → the air flow's frames [{time, name, cd, cl, drag_n …}] | one frame's slice fields and streamlines", AnalysisFlow);
            Add("analysis.events", "{from?, to?, kind?, code?, max=1000} → [{time, source, kind, code, message}]", AnalysisEvents);
        }

        // ================================================================ the replay as a picture

        /// <summary>The world of the last analysis with every body where the recording had it at sample <paramref name="i"/>.</summary>
        private WorldRunner ReplayAt(AnalysisResult r, int i)
        {
            if (_analysisWorld == null) throw new ApiException(ApiException.Unsupported, "analysis.frame needs an analysis.run of a world in this session", "unsupported", null);
            if (_replay == null || !ReferenceEquals(_replayFor, r))
            {
                _replay?.Dispose();
                _replay = new WorldRunner(WorldDocument.FromJsonStrict(_analysisWorld), new RunnerOptions { Firmware = false });
                _replayFor = r;
            }

            foreach (var o in _replay.World.Objects)
                if (AnalysisRun.RecordedPose(r.Channels, o.Id, i) is { } pose && _replay.TryGetBody(o.Id, out _))
                    _replay.SetPose(o.Id, pose.Position, pose.Orientation, true);
            return _replay;
        }

        private JsonNode AnalysisFrame(JsonObject? p)
        {
            var r = AnalysisOrThrow();
            double t = J.Num(p, "time", -1e9, 1e9) ?? 0;
            int i = r.Channels.Count > 0 ? AnalysisRun.SampleAt(r.Channels, t) : 0;
            var replay = ReplayAt(r, i);
            double time = r.Channels.Count > 0 ? r.Channels.Time(i) : 0;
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
            string overlay = J.Str(p, "overlay") ?? "none";
            var (values, low, high, unit) = overlay switch
            {
                "none" => (new Dictionary<string, double>(), 0.0, 1.0, string.Empty),
                "stress" => StressValues(r, time),
                "fatigue" => FatigueValues(r),
                "temperature" => TemperatureValues(r, time),
                "speed" => SpeedValues(r, i),
                _ => throw ApiException.BadParam("overlay", "one of none | stress | fatigue | temperature | speed")
            };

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
            if (overlay != "none")
                tint = body =>
                {
                    var o = replay.ObjectOf(body);
                    if (o == null || !values.TryGetValue(o.Id, out double v) || !double.IsFinite(v)) return overlay == "stress" || overlay == "fatigue" ? (0.5, 0.5, 0.52) : null;
                    return Heat((v - low) / Math.Max(1e-12, high - low));
                };

            var reading = RayCamera.Render(replay, eye, LookAt(eye, target), w, h, fov, max, output, null, "analysis", tint);
            reading["time"] = J.N(time);
            reading["eye"] = J.V(eye);
            reading["target"] = J.V(target);
            if (overlay != "none")
            {
                reading["overlay"] = overlay;
                reading["scale"] = new JsonObject { ["low"] = J.N(low), ["high"] = J.N(high), ["unit"] = unit };
                reading["values"] = new JsonObject(values.Where(kv => double.IsFinite(kv.Value)).Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)J.N(kv.Value))));
            }

            return reading;
        }

        private static StressFrame Nearest(StressResult s, double time) => s.Frames.OrderBy(f => Math.Abs(f.Time - time)).First();

        private static (Dictionary<string, double>, double, double, string) StressValues(AnalysisResult r, double time)
        {
            var v = r.Stress.Where(s => s.Frames.Count > 0).ToDictionary(s => s.ObjectId, s => Nearest(s, time).MaxVonMises / Math.Max(1, s.Yield));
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

            double low = v.Count > 0 ? v.Values.Where(double.IsFinite).DefaultIfEmpty(20).Min() : 20;
            double high = v.Count > 0 ? v.Values.Where(double.IsFinite).DefaultIfEmpty(low + 1).Max() : low + 1;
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

        private JsonNode AnalysisEvents(JsonObject? p)
        {
            var r = AnalysisOrThrow();
            double from = J.Num(p, "from", -1e9, 1e9) ?? double.NegativeInfinity, to = J.Num(p, "to", -1e9, 1e9) ?? double.PositiveInfinity;
            string? kind = J.Str(p, "kind"), code = J.Str(p, "code");
            int max = J.Int(p, "max") ?? 1000;
            return new JsonArray(r.Events.Where(e => e.Time >= from && e.Time <= to && (kind == null || e.Kind == kind) && (code == null || e.Code == code)).Take(Math.Max(1, max))
                .Select(e => (JsonNode)new JsonObject { ["time"] = J.N(e.Time), ["source"] = e.Source, ["kind"] = e.Kind, ["code"] = e.Code, ["message"] = e.Message }).ToArray());
        }
    }
}
