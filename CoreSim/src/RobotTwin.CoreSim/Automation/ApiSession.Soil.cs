using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [e-toprak] The run's soil through the API (Mechanics/Landscape/TerrainRun.cs): what it is at a point (its layer, moisture,
    /// how deep it is pressed, how much the ground moved, its Bekker set and what it bears) and wetting a patch of it.
    /// [arazi-api] The ground itself: its size and layers, its heights, and where it lies at given points.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddSoilMethods()
        {
            Add("terrain.describe", "{heights?=false} → {width, depth, cell, columns, rows, center [x, y], min, max, layers[{id, share}], heights?} | null without terrain — the world's ground as it is now; heights: rows from −Y to +Y, each from −X to +X, as world.edit's terrain 'create' takes them", p =>
            {
                if (WorldOnly("terrain.describe").World.Terrain is not { } map) return null;
                var r = TerrainEditing.Describe(map);
                if (!J.Bool(p, "heights", false)) return r;
                if (map.VertexCount > 1_000_000) throw new ApiException(ApiException.InvalidParams, "'heights': " + map.Columns + " × " + map.Rows + " points are more than one answer holds (1000000): resample the terrain to a larger cell, or ask terrain.sample", null, "heights");
                r["heights"] = TerrainEditing.HeightsOf(map);
                return r;
            });
            Add("terrain.sample", "{points: [[x, y], …]} → [{z, normal [x, y, z], slope_deg, layer}] — the ground at each point, as it is now (0 and level without terrain)", p =>
            {
                var w = WorldOnly("terrain.sample");
                return new JsonArray(TerrainEditing.Places(p!, 1).Select(q => (JsonNode)new JsonObject
                {
                    ["z"] = J.N(WorldBuilding.GroundZ(w.World, q.X, q.Y)), ["normal"] = J.V(WorldBuilding.GroundNormal(w.World, q.X, q.Y)),
                    ["slope_deg"] = J.N(w.World.Terrain?.SlopeDegrees(q.X, q.Y) ?? 0), ["layer"] = w.World.Terrain?.LayerAt(q.X, q.Y).Id
                }).ToArray());
            });
            Add("terrain.soil", "{x, y} → {layer, loose, moisture, saturation, pressed_m, height_change_m, repose_deg, bearing_kpa, bekker{n, kc, kphi, cohesion_pa, friction_deg}, dug_m3, poured_m3, clumps} — the soil at a point as the run left it", p =>
            {
                var w = WorldOnly("terrain.soil");
                var map = w.World.Terrain ?? throw new ApiException(ApiException.Unsupported, "terrain.soil needs a world with terrain", "unsupported", null);
                double x = J.ReqNum(p, "x"), y = J.ReqNum(p, "y");
                var layer = map.LayerAt(x, y);
                var run = w.Physics?.TerrainRun;
                double theta = run?.MoistureAt(x, y) ?? layer.Moisture;
                var r = new JsonObject
                {
                    ["layer"] = layer.Id,
                    ["loose"] = layer.IsLoose,
                    ["moisture"] = J.N(theta),
                    ["saturation"] = J.N(layer.Saturation(theta)),
                    ["pressed_m"] = J.N(run?.PressedAt(x, y) ?? 0),
                    ["height_change_m"] = J.N(run?.At(run.Offset, x, y) ?? 0),
                    ["repose_deg"] = J.N(layer.ReposeAt(theta)),
                    ["dug_m3"] = J.N(run?.Dug ?? 0),
                    ["poured_m3"] = J.N(run?.Poured ?? 0),
                    ["clumps"] = w.Physics?.Scene.SoilClumps.Count() ?? 0,
                };
                if (layer.SoilAt(theta) is { } soil)
                {
                    // what a centimetre-wide footing on its surface bears, the soil as heavy as this world makes it (as the run digs: PhysicsScene.Soil)
                    r["bearing_kpa"] = J.N(soil.Bearing(0.01, layer.BulkDensity * Math.Max(0.1, w.Gravity.Length)) / 1000);
                    r["bekker"] = new JsonObject
                    {
                        ["n"] = J.N(soil.N), ["kc"] = J.N(soil.Kc), ["kphi"] = J.N(soil.Kphi),
                        ["cohesion_pa"] = J.N(soil.Cohesion), ["friction_deg"] = J.N(soil.FrictionAngle),
                    };
                }

                return r;
            });
            Add("terrain.wet", "{x, y, radius=0.1, moisture} → bool — sets the moisture θ of the loose ground within a radius (held to each soil's porosity) for the rest of the run", p =>
            {
                var w = WorldOnly("terrain.wet");
                if (w.Physics?.TerrainRun is not { } run) return JsonValue.Create(false);
                double radius = J.Num(p, "radius") ?? 0.1, moisture = J.ReqNum(p, "moisture");
                if (radius <= 0 || radius > 1e3) throw ApiException.BadParam("radius", "must be within 0 … 1000 m");
                if (moisture < 0 || moisture > 1) throw ApiException.BadParam("moisture", "θ must be within 0 … 1");
                var (c0, r0, c1, r1) = run.Wet(J.ReqNum(p, "x"), J.ReqNum(p, "y"), radius, moisture);
                run.Map.NotifyChanged(c0, r0, c1, r1, false, true);
                return JsonValue.Create(true);
            });
        }
    }
}
