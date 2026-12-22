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
            Add("cfd.solve", "{box: [[x,y,z],[x,y,z]] m, cell_mm?, fluid?: air|water|{density, viscosity}, faces?: {<x_min, x_max, y_min, y_max, z_min or z_max>: wall | periodic | {pressure_pa} | {velocity_m_s: [x,y,z]}} (wall where not given), regions?: [{box: [[x,y,z],[x,y,z]] m, kind: solid|porous, resistance? Pa·s/m² (μ/K)}], world_solids?=true, max_steps?, seconds? (followed in time: the shedding), probe?[x,y,z] m, length_m?; z faces may both be periodic} → {faces{name: {kind, flow_m3_s (into the box), pressure_pa}}, pressure_drop_pa?, steps, converged, max_speed_m_s, reynolds, time_step_s, notes, unsteady?{shedding_hz, strouhal, length_m, speed_m_s, reynolds, probe, drop_mean_pa, drop_swing_pa, times, cross_m_s}}", CfdSolve);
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
            // the same set-up a world keeps (WorldDocument.Cfd): without a box, the loaded world's own
            WorldCfd cfd;
            if (J.Get(p, "box") == null && Runner is WorldRunner w0 && w0.World.Cfd is { } saved)
                cfd = saved.Clone();
            else
            {
                var (min, max) = BoxOf(J.Get(p, "box"), "box");
                cfd = new WorldCfd { Min = new[] { min.X, min.Y, min.Z }, Max = new[] { max.X, max.Y, max.Z }, CellMm = J.Num(p, "cell_mm", 0.01, 1e4) ?? 0 };
                switch (J.Get(p, "fluid"))
                {
                    case null:
                        break;
                    case JsonValue v when v.TryGetValue(out string? name):
                        cfd.Fluid = (name ?? "").ToLowerInvariant() is "air" or "water" ? name!.ToLowerInvariant() : throw ApiException.Missing("fluid", name ?? "", new[] { "air", "water" });
                        break;
                    case JsonObject fo:
                        cfd.Fluid = "custom";
                        cfd.Density = J.Num(fo, "density", 1e-6, 1e5) ?? throw ApiException.BadParam("fluid.density", "kg/m³");
                        cfd.Viscosity = J.Num(fo, "viscosity", 1e-9, 1e6) ?? throw ApiException.BadParam("fluid.viscosity", "dynamic viscosity, Pa·s");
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
                            _ => throw ApiException.BadParam(at, "wall, {pressure_pa} or {velocity_m_s: [x, y, z]}")
                        };
                        face.Face = kv.Key;
                        cfd.Faces.Add(face);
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
                        cfd.Regions.Add(new WorldCfdRegion { Min = new[] { lo.X, lo.Y, lo.Z }, Max = new[] { hi.X, hi.Y, hi.Z }, Kind = kind, Resistance = res });
                    }

                cfd.WorldSolids = J.Bool(p, "world_solids", true);
                // [cfd-sinir] followed in time: the shedding, its frequency and Strouhal number
                cfd.Seconds = J.Num(p, "seconds", 0, 3600) ?? 0;
                if (Point(p!, "probe") is { } pr) cfd.Probe = new[] { pr.X, pr.Y, pr.Z };
                cfd.Length = J.Num(p, "length_m", 0, 1e4) ?? 0;
                if (J.Int(p, "max_steps", 1, 100_000_000) is { } ms) cfd.MaxSteps = ms;
            }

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
                ["notes"] = new JsonArray(result.Notes.Select(n => (JsonNode?)JsonValue.Create(n)).ToArray())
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
