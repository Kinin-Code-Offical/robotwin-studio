using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [devre-enerjisi] circuit.energy: where a circuit's energy goes, part by part: what its cells and supplies gave, what
    /// became heat, work or is held, and how long the cells last at what they gave on average. Of a circuit, a vehicle and a world.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddCircuitEnergyMethod()
        {
            Add("circuit.energy", "{ref?: \"O3\" | \"O1/R2\" | refdes | cable id, reset?} → {seconds, given_j, heat_j, work_j, stored_j, unaccounted_j, average_w, parts[{ref, cable?, given_j, heat_j, work_j, stored_j, "
                + "average_w, share, left_j?, left_hours?}]} — where the circuit's energy went since the run began or the last reset: what cells and supplies gave (given_j), what became heat, what a motor, "
                + "a servo, a pump or a fan gave on as work, what capacitors, coils and rotors hold; the parts that used most first (share: of all that was given); a cell's left_hours: at its average so far. "
                + "ref: that part alone; reset: counts anew after the answer", p =>
            {
                var r = R;
                string? key = J.Str(p, "ref");
                bool reset = J.Bool(p, "reset", false);
                var all = r.CircuitEnergy();
                var told = all.AsEnumerable();
                if (key != null)
                {
                    var cable = all.FirstOrDefault(x => x.Cable && string.Equals(x.Part, key, StringComparison.OrdinalIgnoreCase));
                    string part = cable?.Part ?? r.PartRef(key);
                    told = all.Where(x => cable != null ? x == cable : !x.Cable && string.Equals(x.Part, part, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (!told.Any()) throw ApiException.Missing("part", key, all.Select(x => r.ShortRef(x.Part)));
                }

                double seconds = Math.Max(0, r.Time - r.EnergySince);
                double given = all.Sum(x => x.Given), heat = all.Sum(x => x.Heat), work = all.Sum(x => x.Work), held = all.Sum(x => x.Held);
                double Over(double joules) => seconds > 0 ? joules / seconds : 0;
                var parts = new JsonArray();
                foreach (var x in told.OrderByDescending(x => Math.Abs(x.Heat + x.Work)))
                {
                    var row = new JsonObject { ["ref"] = x.Cable ? x.Part : r.ShortRef(x.Part) };
                    if (x.Cable) row["cable"] = true;
                    (row["given_j"], row["heat_j"], row["work_j"], row["stored_j"]) = (J.N(x.Given), J.N(x.Heat), J.N(x.Work), J.N(x.Held));
                    row["average_w"] = J.N(Over(x.Heat + x.Work));
                    row["share"] = J.N(given > 0 ? (x.Heat + x.Work) / given : 0);
                    if (!double.IsNaN(x.Left))
                    {
                        row["left_j"] = J.N(x.Left);
                        if (x.Given > 0 && seconds > 0) row["left_hours"] = J.N(x.Left / Over(x.Given) / 3600);
                    }

                    parts.Add(row);
                }

                if (reset) r.RestartEnergy();
                return new JsonObject
                {
                    ["seconds"] = J.N(seconds), ["given_j"] = J.N(given), ["heat_j"] = J.N(heat), ["work_j"] = J.N(work), ["stored_j"] = J.N(held),
                    ["unaccounted_j"] = J.N(given - heat - work - held), ["average_w"] = J.N(Over(given)), ["parts"] = parts
                };
            });
        }
    }
}
