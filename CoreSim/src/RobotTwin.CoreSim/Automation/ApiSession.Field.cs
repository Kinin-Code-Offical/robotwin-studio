using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [em-alan] The world's magnetic field through the API, one to one with the physics' own (Sandbox/WorldPhysics.Field.cs):
    /// B at a point, its field lines, a plane's slice, and the force the field puts on a cable.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddFieldMethods()
        {
            Add("field.at", "{x, y, z, earth=true} → {b_t[x,y,z], magnitude_t, magnitude_g} — the magnetic field at a point (T): the cables', coils' and magnets' and, with earth, the Earth's", p =>
            {
                var w = WorldOnly("field.at");
                var at = new Vec3(J.ReqNum(p, "x"), J.ReqNum(p, "y"), J.ReqNum(p, "z"));
                var b = w.Physics?.MagneticFieldAt(at, J.Bool(p, "earth", true)) ?? Vec3.Zero;
                return new JsonObject { ["b_t"] = J.V(b), ["magnitude_t"] = J.N(b.Length), ["magnitude_g"] = J.N(b.Length * 1e4) };
            });
            Add("field.lines", "{per_source=8, earth=false, max_points=600} → [{points[[x,y,z]…]}] — field lines through every magnet and coil and round every cable carrying current", p =>
            {
                var w = WorldOnly("field.lines");
                int per = J.Int(p, "per_source") ?? 8;
                int max = J.Int(p, "max_points") ?? 600;
                if (per < 1 || per > 64) throw ApiException.BadParam("per_source", "must be within 1 … 64");
                if (max < 10 || max > 10000) throw ApiException.BadParam("max_points", "must be within 10 … 10000");
                var lines = w.Physics?.MagneticFieldLines(per, J.Bool(p, "earth", false), max);
                return new JsonArray((lines ?? new System.Collections.Generic.List<System.Collections.Generic.IReadOnlyList<Vec3>>())
                    .Select(l => (JsonNode)new JsonObject { ["points"] = new JsonArray(l.Select(q => (JsonNode)J.V(q)).ToArray()) }).ToArray());
            });
            Add("field.slice", "{corner[x,y,z], u[x,y,z], v[x,y,z], nu=24, nv=24, earth=true} → {nu, nv, b_t[[x,y,z]…] (row by row along u), magnitude_t[]} — B over a plane", p =>
            {
                var w = WorldOnly("field.slice");
                var corner = J.Vec(p, "corner", 1e4) ?? throw ApiException.BadParam("corner", "required [x, y, z]");
                var u = J.Vec(p, "u", 1e4) ?? throw ApiException.BadParam("u", "required [x, y, z]");
                var v = J.Vec(p, "v", 1e4) ?? throw ApiException.BadParam("v", "required [x, y, z]");
                int nu = J.Int(p, "nu") ?? 24, nv = J.Int(p, "nv") ?? 24;
                if (nu < 2 || nu > 256) throw ApiException.BadParam("nu", "must be within 2 … 256");
                if (nv < 2 || nv > 256) throw ApiException.BadParam("nv", "must be within 2 … 256");
                if (u.Length < 1e-9 || v.Length < 1e-9) throw ApiException.BadParam("u", "u and v must not be nought");
                var grid = w.Physics?.MagneticFieldSlice(corner, u, v, nu, nv, J.Bool(p, "earth", true)) ?? new Vec3[nu, nv];
                var bs = new JsonArray();
                var mags = new JsonArray();
                for (int j = 0; j < nv; j++)
                    for (int i = 0; i < nu; i++)
                    {
                        bs.Add(J.V(grid[i, j]));
                        mags.Add(J.N(grid[i, j].Length));
                    }

                return new JsonObject { ["nu"] = nu, ["nv"] = nv, ["b_t"] = bs, ["magnitude_t"] = mags };
            });
            Add("field.cable_force", "{cable} → {cable, force_n[x,y,z], magnitude_n} — the magnetic force on a cable now (the field's push on its current)", p =>
            {
                var w = WorldOnly("field.cable_force");
                string key = J.ReqStr(p, "cable");
                var cable = w.World.Cables.FirstOrDefault(c => c.Id == key || string.Equals(c.Name, key, StringComparison.OrdinalIgnoreCase))
                            ?? throw ApiException.Missing("cable", key, w.World.Cables.SelectMany(c => new[] { c.Id, c.Name ?? string.Empty }));
                var f = w.Physics?.MagneticForceOnCable(cable.Id) ?? Vec3.Zero;
                return new JsonObject { ["cable"] = cable.Id, ["force_n"] = J.V(f), ["magnitude_n"] = J.N(f.Length) };
            });
        }
    }
}
