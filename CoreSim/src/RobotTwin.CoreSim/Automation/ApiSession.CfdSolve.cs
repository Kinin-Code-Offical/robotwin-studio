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
            Add("cfd.solve", "{box: [[x,y,z],[x,y,z]] m, cell_mm?, fluid?: air|water|{density, viscosity}, faces: {x_min|x_max|y_min|y_max|z_min|z_max: wall | {pressure_pa} | {velocity_m_s: [x,y,z]}} (wall where not given), regions?: [{box, kind: solid|porous, resistance? Pa·s/m² (μ/K)}], world_solids?=true, max_steps?} → {faces{name: {kind, flow_m3_s (into the box), pressure_pa}}, pressure_drop_pa?, steps, converged, max_speed_m_s, reynolds, time_step_s, notes}", CfdSolve);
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

        private JsonNode CfdSolve(JsonObject? p)
        {
            var (min, max) = BoxOf(J.Get(p, "box"), "box");
            var spec = new DuctFlowSpec { Min = min, Max = max };
            var size = max - min;
            double cell = J.Num(p, "cell_mm", 0.01, 1e4) is { } mm ? mm / 1000 : Math.Min(size.X, Math.Min(size.Y, size.Z)) / 16;
            spec.Cell = cell;
            switch (J.Get(p, "fluid"))
            {
                case null:
                    break;
                case JsonValue v when v.TryGetValue(out string? name):
                    (spec.Density, spec.Viscosity) = (name ?? "").ToLowerInvariant() switch
                    {
                        "air" => (1.204, 1.825e-5),
                        "water" => (998.2, 1.0016e-3),
                        _ => throw ApiException.Missing("fluid", name ?? "", new[] { "air", "water" })
                    };
                    break;
                case JsonObject fo:
                    spec.Density = J.Num(fo, "density", 1e-6, 1e5) ?? throw ApiException.BadParam("fluid.density", "kg/m³");
                    spec.Viscosity = J.Num(fo, "viscosity", 1e-9, 1e6) ?? throw ApiException.BadParam("fluid.viscosity", "dynamic viscosity, Pa·s");
                    break;
                default:
                    throw ApiException.BadParam("fluid", "air, water or {density, viscosity}");
            }

            if (J.Get(p, "faces") is JsonObject faces)
            {
                foreach (var kv in faces)
                {
                    int f = Array.IndexOf(FlowFaceNames, kv.Key);
                    if (f < 0) throw ApiException.Missing("face", kv.Key, FlowFaceNames);
                    string at = "faces." + kv.Key;
                    spec.Faces[f] = kv.Value switch
                    {
                        JsonValue w when w.TryGetValue(out string? s) && s == "wall" => new FlowFace { Kind = FlowFace.Wall },
                        JsonObject o when J.Get(o, "pressure_pa") != null => new FlowFace { Kind = FlowFace.Pressure, PressurePa = J.Num(o, "pressure_pa", -1e9, 1e9) ?? 0 },
                        JsonObject o when J.Get(o, "velocity_m_s") != null => new FlowFace { Kind = FlowFace.Velocity, VelocityMs = Point(o, "velocity_m_s") ?? Vec3.Zero },
                        JsonObject o when J.Bool(o, "wall", false) => new FlowFace { Kind = FlowFace.Wall },
                        _ => throw ApiException.BadParam(at, "wall, {pressure_pa} or {velocity_m_s: [x, y, z]}")
                    };
                }
            }
            else if (J.Get(p, "faces") != null) throw ApiException.BadParam("faces", "{x_min: …, x_max: …}");

            if (J.Get(p, "regions") is JsonArray regions)
                for (int i = 0; i < regions.Count; i++)
                {
                    if (!(regions[i] is JsonObject r)) throw ApiException.BadParam("regions[" + i + "]", "{box, kind, resistance?}");
                    var (lo, hi) = BoxOf(J.Get(r, "box"), "regions[" + i + "].box");
                    string kind = J.Str(r, "kind") ?? FlowRegion.Solid;
                    if (kind != FlowRegion.Solid && kind != FlowRegion.Porous) throw ApiException.Missing("kind", kind, new[] { FlowRegion.Solid, FlowRegion.Porous });
                    double res = J.Num(r, "resistance", 0, 1e15) ?? 0;
                    if (kind == FlowRegion.Porous && !(res > 0)) throw ApiException.BadParam("regions[" + i + "].resistance", "a porous region's resistance μ/K (Pa·s/m²) above 0");
                    spec.Regions.Add(new FlowRegion { Min = lo, Max = hi, Kind = kind, Resistance = res });
                }

            if (J.Bool(p, "world_solids", true) && Runner is WorldRunner wr && wr.Physics != null)
            {
                var scene = wr.Physics.Scene;
                spec.Solid = c => scene.IsInsideSolid(c);
            }

            if (J.Int(p, "max_steps") is { } ms) spec.MaxSteps = Math.Max(1000, Math.Min(2_000_000, ms));
            DuctFlowResult result;
            try
            {
                result = DuctFlow.Solve(spec);
            }
            catch (ArgumentException ex)
            {
                throw ApiException.BadParam("cell_mm", ex.Message);
            }

            var faceJson = new JsonObject();
            for (int f = 0; f < 6; f++)
            {
                var face = spec.Faces[f];
                faceJson[FlowFaceNames[f]] = new JsonObject
                {
                    ["kind"] = face?.Kind ?? FlowFace.Wall,
                    ["flow_m3_s"] = double.IsNaN(result.Inflow[f]) ? null : J.N(result.Inflow[f]),
                    ["pressure_pa"] = double.IsNaN(result.MeanPressure[f]) ? null : J.N(result.MeanPressure[f])
                };
            }

            var open = Enumerable.Range(0, 6).Where(f => !double.IsNaN(result.MeanPressure[f])).ToList();
            var o2 = new JsonObject
            {
                ["faces"] = faceJson, ["steps"] = result.Steps, ["converged"] = result.Converged, ["max_speed_m_s"] = J.N(result.MaxSpeed),
                ["reynolds"] = J.N(result.Reynolds), ["time_step_s"] = J.N(result.TimeStep), ["cell_mm"] = J.N(cell * 1000),
                ["notes"] = new JsonArray(result.Notes.Select(n => (JsonNode?)JsonValue.Create(n)).ToArray())
            };
            if (open.Count >= 2) o2["pressure_drop_pa"] = J.N(open.Max(f => result.MeanPressure[f]) - open.Min(f => result.MeanPressure[f]));
            return o2;
        }
    }
}
