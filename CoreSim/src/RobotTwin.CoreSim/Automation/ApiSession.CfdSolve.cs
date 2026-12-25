using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Cfd;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [cfd-sinir] Steady flow in a box through the API (docs/gelistirici/tasarim/test-api-0.14-kalan.md, 4): cfd.solve takes
    /// the box, each face's condition (a wall, a pressure or a velocity), solid and porous regions and, if a world is loaded,
    /// its parts as solids, and gives each face's flow and mean pressure and the pressure drop between the open faces.
    /// </summary>
    public sealed partial class ApiSession
    {
        private static readonly string[] FlowFaceNames = { "x_min", "x_max", "y_min", "y_max", "z_min", "z_max" };

        private void AddCfdSolveMethods()
        {
            Add("cfd.solve", "{box?: [[x,y,z],[x,y,z]] m (without it the world's own flow box, with what is given here on it), cell_mm?: number|null, fluid?: air|water|{density, viscosity}, faces?: {<x_min, x_max, y_min, y_max, z_min or z_max>: wall | periodic | {pressure_pa} | {velocity_m_s: [x,y,z]}} (wall where not given), regions?: [{box: [[x,y,z],[x,y,z]] m, kind: solid|porous, resistance? Pa·s/m² (μ/K), name?: string}], world_solids?=true, max_steps?, seconds?: number|null (followed in time: the shedding), probe?[x,y,z] m, length_m?: number|null; z faces may both be periodic} → {faces{name: {kind, flow_m3_s (into the box), pressure_pa}}, pressure_drop_pa?, steps, converged, max_speed_m_s, reynolds, time_step_s, notes, unsteady?{shedding_hz, strouhal, length_m, speed_m_s, reynolds, probe, drop_mean_pa, drop_swing_pa, times, cross_m_s}}", CfdSolve);
        }

        private static (Vec3 Min, Vec3 Max) BoxOf(JsonNode? node, string at)
        {
            if (node is JsonArray a && a.Count == 2 && a[0] is JsonArray p && a[1] is JsonArray q && p.Count == 3 && q.Count == 3)
            {
                var lo = new Vec3((double)p[0]!, (double)p[1]!, (double)p[2]!);
                var hi = new Vec3((double)q[0]!, (double)q[1]!, (double)q[2]!);
                return (Vec3.Min(lo, hi), Vec3.Max(lo, hi));
            }

            throw ApiException.BadParam(at, "[[x, y, z], [x, y, z]] (m)");
        }

        /// <summary>[akis-kutusu] A flow set-up's values as given, cfd.solve's and world.edit's flow_box alike; what is not given stays as it is.</summary>
        private static void SetFlow(WorldCfd cfd, JsonObject p)
        {
            if (J.Get(p, "box") is { } box)
            {
                var (min, max) = BoxOf(box, "box");
                (cfd.Min, cfd.Max) = (new[] { min.X, min.Y, min.Z }, new[] { max.X, max.Y, max.Z });
            }

            if (p.ContainsKey("cell_mm")) cfd.CellMm = J.Num(p, "cell_mm", 0.01, 1e4) ?? 0;
            switch (J.Get(p, "fluid"))
            {
                case null:
                    break;
                case JsonValue v when v.TryGetValue(out string? name):
                    cfd.Fluid = (name ?? "").ToLowerInvariant() is "air" or "water" ? name!.ToLowerInvariant() : throw ApiException.Missing("fluid", name ?? "", new[] { "air", "water" });
                    break;
                case JsonObject fo:
                    double density = J.Num(fo, "density", 1e-6, 1e5) ?? throw ApiException.BadParam("fluid.density", "kg/m³");
                    double viscosity = J.Num(fo, "viscosity", 1e-9, 1e6) ?? throw ApiException.BadParam("fluid.viscosity", "dynamic viscosity, Pa·s");
                    (cfd.Fluid, cfd.Density, cfd.Viscosity) = ("custom", density, viscosity);
                    break;
                default:
                    throw ApiException.BadParam("fluid", "air, water or {density, viscosity}");
            }

            if (J.Get(p, "faces") is JsonObject faces)
            {
                foreach (var kv in faces)
                {
                    if (Array.IndexOf(FlowFaceNames, kv.Key) < 0) throw ApiException.Missing("face", kv.Key, FlowFaceNames);
                    string at = "faces." + kv.Key;
                    var face = kv.Value switch
                    {
                        JsonValue x when x.TryGetValue(out string? t) && t == "wall" => new WorldCfdFace { Kind = FlowFace.Wall },
                        JsonObject o when J.Get(o, "pressure_pa") != null => new WorldCfdFace { Kind = FlowFace.Pressure, PressurePa = J.Num(o, "pressure_pa", -1e9, 1e9) ?? 0 },
                        JsonObject o when J.Get(o, "velocity_m_s") != null => new WorldCfdFace { Kind = FlowFace.Velocity, VelocityMs = Point(o, "velocity_m_s") is { } u ? new[] { u.X, u.Y, u.Z } : new double[3] },
                        JsonObject o when J.Bool(o, "wall", false) => new WorldCfdFace { Kind = FlowFace.Wall },
                        JsonValue x when x.TryGetValue(out string? t) && t == "periodic" => new WorldCfdFace { Kind = FlowFace.Periodic },
                        _ => throw ApiException.BadParam(at, "wall, periodic, {pressure_pa} or {velocity_m_s: [x, y, z]}")
                    };
                    face.Face = kv.Key;
                    int at_ = cfd.Faces.FindIndex(f => f.Face == kv.Key);
                    if (at_ >= 0) cfd.Faces[at_] = face;
                    else cfd.Faces.Add(face);
                }
            }
            else if (J.Get(p, "faces") != null) throw ApiException.BadParam("faces", "{x_min: …, x_max: …}");

            if (J.Get(p, "regions") is JsonArray regions)
            {
                var list = new List<WorldCfdRegion>();
                for (int i = 0; i < regions.Count; i++)
                {
                    if (!(regions[i] is JsonObject r)) throw ApiException.BadParam("regions[" + i + "]", "{box, kind, resistance?, name?}");
                    ApiException.OnlyFields(r, "regions[" + i + "]", "box", "kind", "resistance", "name");
                    var (lo, hi) = BoxOf(J.Get(r, "box"), "regions[" + i + "].box");
                    string kind = J.Str(r, "kind") ?? FlowRegion.Solid;
                    if (kind != FlowRegion.Solid && kind != FlowRegion.Porous) throw ApiException.Missing("kind", kind, new[] { FlowRegion.Solid, FlowRegion.Porous });
                    double res = J.Num(r, "resistance", 0, 1e15) ?? 0;
                    if (kind == FlowRegion.Porous && !(res > 0)) throw ApiException.BadParam("regions[" + i + "].resistance", "a porous region's resistance μ/K (Pa·s/m²) above 0");
                    list.Add(new WorldCfdRegion { Name = Words(r, "name", 80), Min = new[] { lo.X, lo.Y, lo.Z }, Max = new[] { hi.X, hi.Y, hi.Z }, Kind = kind, Resistance = res });
                }

                cfd.Regions = list;
            }
            else if (J.Get(p, "regions") != null) throw ApiException.BadParam("regions", "[{box, kind, resistance?, name?}]");

            cfd.WorldSolids = J.Bool(p, "world_solids", cfd.WorldSolids);
            // [cfd-sinir] followed in time: the shedding, its frequency and Strouhal number
            if (p.ContainsKey("seconds")) cfd.Seconds = J.Num(p, "seconds", 0, 3600) ?? 0;
            if (p.ContainsKey("probe")) cfd.Probe = Point(p, "probe") is { } pr ? new[] { pr.X, pr.Y, pr.Z } : null;
            if (p.ContainsKey("length_m")) cfd.Length = J.Num(p, "length_m", 0, 1e4) ?? 0;
            if (J.Int(p, "max_steps", 1, 100_000_000) is { } ms) cfd.MaxSteps = ms;
        }

        private static readonly string[] FlowFields = { "op", "remove", "box", "cell_mm", "fluid", "faces", "regions", "world_solids", "seconds", "probe", "length_m", "max_steps" };

        /// <summary>[akis-kutusu] The world's own flow box: made, changed or taken off; cfd.solve without a box solves it.</summary>
        private string EditFlowBox(WorldDocument doc, JsonObject op)
        {
            if (J.Bool(op, "remove", false))
            {
                if (doc.Cfd == null) throw ApiException.BadParam("flow_box", "the world has none");
                ApiException.OnlyFields(op, "'flow_box' with remove", "op", "remove");
                doc.Cfd = null;
                return "flow_box";
            }

            if (doc.Cfd == null) BoxOf(J.Get(op, "box"), "box");
            var cfd = doc.Cfd?.Clone() ?? new WorldCfd();
            SetFlow(cfd, op);
            var still = cfd.Faces.Any(f => f.Kind == FlowFace.Pressure || f.Kind == FlowFace.Velocity);
            var faults = WorldCfd.Faults(cfd);
            if (faults.Length > (still ? 0 : 1)) throw ApiException.BadParam("flow_box", CatalogueEnglish.Say(faults[0]));
            if (!still) (_warnings ??= new List<string>()).Add("flow_box: nothing flows yet; give at least one face a pressure_pa or a velocity_m_s");
            doc.Cfd = cfd;
            return "flow_box";
        }

        /// <summary>[akis-kutusu] The flow box as <c>flow_box</c> takes it.</summary>
        internal static JsonObject DescribeFlow(WorldCfd c)
        {
            static JsonArray Box(double[] a, double[] b) => new JsonArray(J.Arr(a), J.Arr(b));
            var faces = new JsonObject();
            foreach (var f in c.Faces)
                faces[f.Face] = f.Kind switch
                {
                    FlowFace.Pressure => new JsonObject { ["pressure_pa"] = J.N(f.PressurePa) },
                    FlowFace.Velocity => new JsonObject { ["velocity_m_s"] = J.Arr(f.VelocityMs) },
                    _ => f.Kind
                };
            var o = new JsonObject
            {
                ["box"] = Box(c.Min, c.Max), ["cell_mm"] = c.CellMm > 0 ? J.N(c.CellMm) : null,
                ["fluid"] = (c.Fluid ?? "air").ToLowerInvariant() is "air" or "water" ? (JsonNode?)c.Fluid!.ToLowerInvariant() : new JsonObject { ["density"] = J.N(c.Density), ["viscosity"] = J.N(c.Viscosity) },
                ["faces"] = faces,
                ["regions"] = new JsonArray(c.Regions.Select(r =>
                {
                    var j = new JsonObject { ["box"] = Box(r.Min, r.Max), ["kind"] = r.Kind };
                    if (r.Kind == FlowRegion.Porous) j["resistance"] = J.N(r.Resistance);
                    if (!string.IsNullOrEmpty(r.Name)) j["name"] = r.Name;
                    return (JsonNode)j;
                }).ToArray()),
                ["world_solids"] = c.WorldSolids, ["max_steps"] = c.MaxSteps, ["seconds"] = J.N(c.Seconds)
            };
            if (c.Probe != null) o["probe"] = J.Arr(c.Probe);
            if (c.Length > 0) o["length_m"] = J.N(c.Length);
            return o;
        }

        private JsonNode CfdSolve(JsonObject? p)
        {
            // the same set-up a world keeps (WorldDocument.Cfd): without a box, the loaded world's own, with what is given on it
            WorldCfd cfd;
            if (J.Get(p, "box") == null && Runner is WorldRunner w0 && w0.World.Cfd is { } saved) cfd = saved.Clone();
            else
            {
                BoxOf(J.Get(p, "box"), "box");
                cfd = new WorldCfd();
            }

            SetFlow(cfd, p ?? new JsonObject());

            Func<Vec3, bool>? solid = null;
            if (Runner is WorldRunner wr && wr.Physics != null)
            {
                var scene = wr.Physics.Scene;
                solid = c => scene.IsInsideSolid(c);
            }

            CfdAnswer result;
            try
            {
                result = cfd.Run(solid);
            }
            catch (ArgumentException ex)
            {
                throw ApiException.BadParam(J.Get(p, "box") == null && cfd.Faces.Count > 0 ? "box" : "cell_mm", Told.Of(ex).English);
            }

            var faceJson = new JsonObject();
            foreach (var f in result.Faces)
                faceJson[f.Face] = new JsonObject
                {
                    ["kind"] = f.Kind,
                    ["flow_m3_s"] = double.IsNaN(f.FlowM3s) ? null : J.N(f.FlowM3s),
                    ["pressure_pa"] = double.IsNaN(f.PressurePa) ? null : J.N(f.PressurePa)
                };

            var o2 = new JsonObject
            {
                ["faces"] = faceJson, ["steps"] = result.Steps, ["converged"] = result.Converged, ["max_speed_m_s"] = J.N(result.MaxSpeedMs),
                ["reynolds"] = J.N(result.Reynolds), ["time_step_s"] = J.N(result.TimeStepS), ["cell_mm"] = J.N(result.CellMm),
                ["notes"] = J.Said(result.Notes)
            };
            if (!double.IsNaN(result.PressureDropPa)) o2["pressure_drop_pa"] = J.N(result.PressureDropPa);
            if (result.ProbeAt != null)
            {
                static JsonNode? F(double v) => double.IsFinite(v) ? JsonValue.Create(v) : null;
                o2["unsteady"] = new JsonObject
                {
                    ["shedding_hz"] = F(result.SheddingHz), ["strouhal"] = F(result.Strouhal), ["length_m"] = F(result.StrouhalLength), ["speed_m_s"] = F(result.StrouhalSpeed),
                    ["reynolds"] = J.N(result.Reynolds), ["probe"] = J.Arr(result.ProbeAt), ["drop_mean_pa"] = F(result.DropMean), ["drop_swing_pa"] = F(result.DropSwing),
                    ["times"] = J.Arr(result.ProbeTimes), ["cross_m_s"] = J.Arr(result.ProbeCross)
                };
            }
            return o2;
        }
    }
}
