using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [h-kumas-durum] A cloth's physical state read through the API: its particles, how far it is stretched and sheared,
    /// how sharply it bends and where it is folded (an outside tester's 0.12 report: none of it could be read).
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddClothMethods()
        {
            Add("cloth.list", "→ [{id, name, nx, ny, particles, kinetic_j, creased, asleep}] — the world's cloths", p =>
            {
                var w = WorldOnly("cloth.list");
                var list = new JsonArray();
                foreach (var o in w.World.Objects.Where(WorldPhysics.IsCloth))
                {
                    var sheet = w.Physics?.ClothOf(o.Id);
                    var st = sheet?.State();
                    list.Add(new JsonObject
                    {
                        ["id"] = o.Id, ["name"] = o.Name, ["nx"] = st?.Nx, ["ny"] = st?.Ny, ["particles"] = st?.Particles,
                        ["kinetic_j"] = st != null ? J.N(st.KineticJ) : null, ["creased"] = st?.Creased, ["asleep"] = sheet?.Asleep,
                    });
                }

                return list;
            });
            Add("cloth.state", "{id, positions=false, max_points=20000, map=false} → {id, nx, ny, particles, pinned[], stretch{max, mean, where}, shear{max_deg}, bend{max_curvature_1_m, where}, folds[{from, to, angle_deg}], creased, kinetic_j, asleep, energy{membrane_j, bending_j}, positions?[x,y,z…], stride?, map?{i[], j[], strain_u[], strain_v[], shear_rad[], force_u_n_m[], force_v_n_m[], force_shear_n_m[]}}", p =>
            {
                var w = WorldOnly("cloth.state");
                string key = J.ReqStr(p, "id");
                var o = w.World.Find(key) ?? w.World.Objects.FirstOrDefault(x => string.Equals(x.Name, key, System.StringComparison.OrdinalIgnoreCase))
                        ?? throw ApiException.Missing("object", key, w.World.Objects.SelectMany(x => new[] { x.Id, x.Name }));
                if (!WorldPhysics.IsCloth(o) || w.Physics?.ClothOf(o.Id) is not { } sheet)
                    throw new ApiException(ApiException.InvalidParams, "'" + o.Name + "' is not a cloth (cloth.list lists them)", "not_cloth", "id") { Received = key };
                int max = J.Int(p, "max_points") ?? 20000;
                if (max < 1 || max > 1_000_000) throw ApiException.BadParam("max_points", "must be within 1 … 1000000");
                var st = sheet.State();
                var r = new JsonObject
                {
                    ["id"] = o.Id, ["name"] = o.Name, ["nx"] = st.Nx, ["ny"] = st.Ny, ["particles"] = st.Particles,
                    ["pinned"] = new JsonArray(st.Pinned.Select(k => (JsonNode)k).ToArray()),
                    ["stretch"] = new JsonObject { ["max"] = J.N(st.StretchMax), ["mean"] = J.N(st.StretchMean), ["where"] = J.V(st.StretchAt) },
                    ["shear"] = new JsonObject { ["max_deg"] = J.N(st.ShearMaxDeg) },
                    ["bend"] = new JsonObject { ["max_curvature_1_m"] = J.N(st.BendMaxCurvature), ["where"] = J.V(st.BendAt) },
                    ["folds"] = new JsonArray(st.Folds.Select(f => (JsonNode)new JsonObject { ["from"] = J.V(f.From), ["to"] = J.V(f.To), ["angle_deg"] = J.N(f.AngleDeg) }).ToArray()),
                    ["creased"] = st.Creased, ["kinetic_j"] = J.N(st.KineticJ), ["asleep"] = sheet.Asleep,
                };
                var (membrane, bending) = sheet.ElasticEnergy();   // [kumas-muhendislik]
                r["energy"] = new JsonObject { ["membrane_j"] = JsonValue.Create(membrane), ["bending_j"] = JsonValue.Create(bending) };
                if (J.Bool(p, "map", false))
                {
                    var cells = sheet.StrainMap();
                    r["map"] = new JsonObject
                    {
                        ["i"] = new JsonArray(cells.Select(c => (JsonNode)c.I).ToArray()), ["j"] = new JsonArray(cells.Select(c => (JsonNode)c.J).ToArray()),
                        ["strain_u"] = J.Arr(cells.Select(c => c.StrainU)), ["strain_v"] = J.Arr(cells.Select(c => c.StrainV)), ["shear_rad"] = J.Arr(cells.Select(c => c.Shear)),
                        ["force_u_n_m"] = J.Arr(cells.Select(c => c.ForceU)), ["force_v_n_m"] = J.Arr(cells.Select(c => c.ForceV)), ["force_shear_n_m"] = J.Arr(cells.Select(c => c.ForceShear))
                    };
                }

                if (J.Bool(p, "positions", false))
                {
                    int stride = System.Math.Max(1, (st.Particles + max - 1) / max);
                    var xyz = new JsonArray();
                    for (int k = 0; k < sheet.Positions.Count; k += stride)
                    {
                        xyz.Add(J.N(sheet.Positions[k].X));
                        xyz.Add(J.N(sheet.Positions[k].Y));
                        xyz.Add(J.N(sheet.Positions[k].Z));
                    }

                    r["positions"] = xyz;
                    r["stride"] = stride;
                }

                return r;
            });
            // [kumas-muhendislik] the sheet as it is now, as a mesh another tool opens
            Add("cloth.export", "{id, path (.obj)} → {path, vertices, triangles, bytes} — the cloth's deformed mesh now, a Wavefront OBJ", p =>
            {
                var w = WorldOnly("cloth.export");
                string key = J.ReqStr(p, "id");
                var o = w.World.Find(key) ?? w.World.Objects.FirstOrDefault(x => string.Equals(x.Name, key, System.StringComparison.OrdinalIgnoreCase))
                        ?? throw ApiException.Missing("object", key, w.World.Objects.SelectMany(x => new[] { x.Id, x.Name }));
                if (!WorldPhysics.IsCloth(o) || w.Physics?.ClothOf(o.Id) is not { } sheet)
                    throw new ApiException(ApiException.InvalidParams, "'" + o.Name + "' is not a cloth (cloth.list lists them)", "not_cloth", "id") { Received = key };
                string path = SafePath(J.ReqStr(p, "path"), ".obj");
                string text = sheet.ToObj();
                System.IO.File.WriteAllText(path, text);
                return new JsonObject { ["path"] = path, ["vertices"] = sheet.Positions.Count, ["triangles"] = sheet.Triangles().Count(), ["bytes"] = System.Text.Encoding.UTF8.GetByteCount(text) };
            });
        }
    }
}
