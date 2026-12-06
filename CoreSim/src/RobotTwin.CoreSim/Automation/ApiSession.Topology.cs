using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Fem;

namespace RobotTwin.CoreSim.Automation
{
    public sealed partial class ApiSession
    {
        /// <summary>[topoloji] analysis.topology: SIMP minimum-compliance layout of a rectangle (Analysis/Fem/Topology.cs).</summary>
        private void AddTopologyMethods()
        {
            Add("analysis.topology", "{nelx=60, nely=20, volume=0.5, penalty=3, radius=2.4, filter: sensitivity|density = sensitivity, preset?: mbb, loads?: [{x, y, fx, fy}], supports?: [{x, y, fix: x|y|xy}], max_iterations=500} → {compliance, iterations, volume, densities[] (row by row from the top, nelx a row)} — where material should go in a rectangle of nelx × nely elements under its loads and supports (nodes counted from the top-left, x along, y down), at the volume given", p =>
            {
                int nelx = J.Int(p, "nelx") ?? 60, nely = J.Int(p, "nely") ?? 20;
                if (nelx < 2 || nely < 2 || nelx * nely > 40000) throw ApiException.BadParam("nelx", "2 × 2 to 40000 elements");
                double volume = J.Num(p, "volume", 0.5);
                if (!(volume > 0 && volume < 1)) throw ApiException.BadParam("volume", "between 0 and 1");
                string filter = J.Str(p, "filter") ?? "sensitivity";
                if (filter != "sensitivity" && filter != "density") throw ApiException.BadParam("filter", "sensitivity or density");
                var simp = new Simp2D(nelx, nely, volume, J.Num(p, "penalty", 3), J.Num(p, "radius", 2.4), filter == "density");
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
                simp.Optimise(0.01, J.Int(p, "max_iterations") ?? 500);
                var rows = new JsonArray();
                for (int y = 0; y < nely; y++)
                    for (int x = 0; x < nelx; x++) rows.Add(Math.Round(simp.Physical[x * nely + y], 4));
                return new JsonObject { ["compliance"] = J.N(simp.Compliance), ["iterations"] = simp.Iterations, ["volume"] = J.N(simp.Physical.Average()), ["densities"] = rows };
            });
        }
    }
}
