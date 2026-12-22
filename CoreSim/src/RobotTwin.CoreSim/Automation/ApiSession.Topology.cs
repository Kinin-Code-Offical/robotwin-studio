using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Fem;

namespace RobotTwin.CoreSim.Automation
{
    public sealed partial class ApiSession
    {
        /// <summary>[topoloji] analysis.topology: SIMP minimum-compliance layout of a rectangle or a box (Analysis/Fem/Topology.cs, Topology3D.cs).</summary>
        private void AddTopologyMethods()
        {
            Add("analysis.topology", "{nelx=60, nely=20, nelz=1, volume=0.5, penalty=3, radius=2.4, filter: sensitivity|density = sensitivity, preset?: mbb, loads?: [{x: integer, y: integer, z?: integer, fx, fy, fz?}], supports?: [{x: integer, y: integer, z?: integer, fix? (\"xy\": the ways it is held; every way when left out)}], max_iterations=500} → {compliance, iterations, volume, densities[] (row by row from the top, nelx a row; with nelz, layer by layer from z 0)} — where material should go in a rectangle of nelx × nely elements, or a box nelz deep, under its loads and supports (nodes counted from the top-left, x along, y down, z deep), at the volume given", p =>
            {
                int nelx = J.Int(p, "nelx") ?? 60, nely = J.Int(p, "nely") ?? 20, nelz = J.Int(p, "nelz") ?? 1;
                if (nelz > 1) return Topology3D(p, nelx, nely, nelz);
                if (nelx < 2 || nely < 2 || (long)nelx * nely > 40000) throw ApiException.BadParam("nelx", "2 × 2 to 40000 elements");
                double volume = J.Num(p, "volume", 0.5);
                if (!(volume > 0 && volume < 1)) throw ApiException.BadParam("volume", "between 0 and 1");
                string filter = J.Str(p, "filter") ?? "sensitivity";
                if (filter != "sensitivity" && filter != "density") throw ApiException.BadParam("filter", "sensitivity or density");
                var simp = new Simp2D(nelx, nely, volume, J.Num(p, "penalty", 1, 10) ?? 3, FilterRadius(p, r => Math.PI * r * r * nelx * nely), filter == "density");
                if (J.Str(p, "preset") is { } preset)
                {
                    if (preset != "mbb") throw ApiException.BadParam("preset", "mbb");
                    simp.Mbb();
                }

                if (p["loads"] is JsonArray loads)
                    foreach (var l in loads.OfType<JsonObject>())
                    {
                        int x = J.Int(l, "x") ?? throw ApiException.BadParam("loads", "each load's node x"), y = J.Int(l, "y") ?? throw ApiException.BadParam("loads", "each load's node y");
                        if (x < 0 || y < 0 || x > nelx || y > nely) throw ApiException.BadParam("loads", "a node of the grid: x 0 … nelx, y 0 … nely");
                        simp.Force[simp.Dof(x, y, 0)] += J.Num(l, "fx", 0);
                        simp.Force[simp.Dof(x, y, 1)] += J.Num(l, "fy", 0);
                    }

                if (p["supports"] is JsonArray supports)
                    foreach (var sp in supports.OfType<JsonObject>())
                    {
                        int x = J.Int(sp, "x") ?? throw ApiException.BadParam("supports", "each support's node x"), y = J.Int(sp, "y") ?? throw ApiException.BadParam("supports", "each support's node y");
                        if (x < 0 || y < 0 || x > nelx || y > nely) throw ApiException.BadParam("supports", "a node of the grid");
                        string fix = J.Str(sp, "fix") ?? "xy";
                        if (fix.Contains('x')) simp.Fixed[simp.Dof(x, y, 0)] = true;
                        if (fix.Contains('y')) simp.Fixed[simp.Dof(x, y, 1)] = true;
                    }

                if (simp.Force.All(f => f == 0)) throw ApiException.BadParam("loads", "a load, or preset mbb");
                if (simp.Fixed.Count(f => f) < 3) throw ApiException.BadParam("supports", "enough supports to hold it still (three degrees of freedom at least)");
                simp.Optimise(0.01, J.Int(p, "max_iterations", 1, 10000) ?? 500);
                var rows = new JsonArray();
                for (int y = 0; y < nely; y++)
                    for (int x = 0; x < nelx; x++) rows.Add(Math.Round(simp.Physical[x * nely + y], 4));
                return new JsonObject { ["compliance"] = J.N(simp.Compliance), ["iterations"] = simp.Iterations, ["volume"] = J.N(simp.Physical.Average()), ["densities"] = rows };
            });
        }

        /// <summary>[topoloji] analysis.topology on a box (Simp3D): the API's y counts down from the top, the solver's up from the bottom.</summary>
        private JsonObject Topology3D(JsonObject p, int nelx, int nely, int nelz)
        {
            if (nelx < 2 || nely < 2 || nelz < 2 || Math.Max(nelx, Math.Max(nely, nelz)) > 20000 || (long)nelx * nely * nelz > 20000) throw ApiException.BadParam("nelz", "2 × 2 × 2 to 20000 elements");
            if ((nely + 1) * (nelz + 1) > 300) throw ApiException.BadParam("nelz", "nely and nelz small enough for (nely + 1)·(nelz + 1) ≤ 300 (x the long side)");
            double volume = J.Num(p, "volume", 0.5);
            if (!(volume > 0 && volume < 1)) throw ApiException.BadParam("volume", "between 0 and 1");
            string filter = J.Str(p, "filter") ?? "sensitivity";
            if (filter != "sensitivity" && filter != "density") throw ApiException.BadParam("filter", "sensitivity or density");
            var simp = new Simp3D(nelx, nely, nelz, volume, J.Num(p, "penalty", 1, 10) ?? 3, FilterRadius(p, r => 4.0 / 3 * Math.PI * r * r * r * nelx * nely * nelz), filter == "density");
            if (J.Str(p, "preset") is { } preset)
            {
                if (preset != "mbb") throw ApiException.BadParam("preset", "mbb");
                // the MBB beam's half through the depth: −1 a unit of depth along the top-left edge, the symmetry face held in x
                // and z, the bottom-right edge in y
                for (int z = 0; z <= nelz; z++)
                {
                    simp.Force[simp.Dof(0, nely, z, 1)] = z == 0 || z == nelz ? -0.5 : -1;
                    simp.Fixed[simp.Dof(nelx, 0, z, 1)] = true;
                    for (int y = 0; y <= nely; y++)
                    {
                        simp.Fixed[simp.Dof(0, y, z, 0)] = true;
                        simp.Fixed[simp.Dof(0, y, z, 2)] = true;
                    }
                }
            }

            int Node(JsonObject o, string what)
            {
                int x = J.Int(o, "x") ?? throw ApiException.BadParam(what, "each one's node x"), y = J.Int(o, "y") ?? throw ApiException.BadParam(what, "each one's node y");
                int z = J.Int(o, "z") ?? 0;
                if (x < 0 || y < 0 || z < 0 || x > nelx || y > nely || z > nelz) throw ApiException.BadParam(what, "a node of the grid: x 0 … nelx, y 0 … nely, z 0 … nelz");
                return simp.Node(x, nely - y, z);
            }

            if (p["loads"] is JsonArray loads)
                foreach (var l in loads.OfType<JsonObject>())
                {
                    int node = Node(l, "loads");
                    simp.Force[3 * node] += J.Num(l, "fx", 0);
                    simp.Force[3 * node + 1] += J.Num(l, "fy", 0);   // forces up-positive as in the plane code; only the node rows count down
                    simp.Force[3 * node + 2] += J.Num(l, "fz", 0);
                }

            if (p["supports"] is JsonArray supports)
                foreach (var sp in supports.OfType<JsonObject>())
                {
                    int node = Node(sp, "supports");
                    string fix = J.Str(sp, "fix") ?? "xyz";
                    if (fix.Contains('x')) simp.Fixed[3 * node] = true;
                    if (fix.Contains('y')) simp.Fixed[3 * node + 1] = true;
                    if (fix.Contains('z')) simp.Fixed[3 * node + 2] = true;
                }

            if (simp.Force.All(f => f == 0)) throw ApiException.BadParam("loads", "a load, or preset mbb");
            if (simp.Fixed.Count(f => f) < 6) throw ApiException.BadParam("supports", "enough supports to hold it still (six degrees of freedom at least)");
            simp.Optimise(0.01, J.Int(p, "max_iterations", 1, 10000) ?? 200);
            var cells = new JsonArray();
            for (int z = 0; z < nelz; z++)
                for (int y = nely - 1; y >= 0; y--)
                    for (int x = 0; x < nelx; x++) cells.Add(Math.Round(simp.Physical[simp.Element(x, y, z)], 4));
            return new JsonObject { ["compliance"] = J.N(simp.Compliance), ["iterations"] = simp.Iterations, ["volume"] = J.N(simp.Physical.Average()), ["densities"] = cells };
        }

        /// <summary>[api-sinir] The filter's reach in elements: every element holds those within it, so a wide one on a fine mesh fills the memory.</summary>
        private static double FilterRadius(JsonObject? p, Func<double, double> pairs)
        {
            double r = J.Num(p, "radius", 0.1, 1000) ?? 2.4;
            return pairs(r) <= 5e7 ? r : throw ApiException.BadParam("radius", "too wide for this many elements");
        }
    }
}
