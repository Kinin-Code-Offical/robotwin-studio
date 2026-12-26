using System;
using System.Linq;
using System.Text.Json.Nodes;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [besleme-api] circuit.supplies: the app's supply report for a program: what each part with a supply range in its data sheet was fed,
    /// when it came up, and how often, how long and how far its supply fell. Of a circuit, a vehicle and a world.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddCircuitSuppliesMethod()
        {
            Add("circuit.supplies", "{ref?: \"O3\" | \"O1/M1\" | refdes} → {time, supplies[{ref, pin, min_v, max_v, state: ok|low|high|off, now_v, up_at_s?, lowest_v, highest_v, dips, longest_dip_s?, deepest_dip_v?}]} — "
                + "the supplies of the run's parts whose data sheets give a range (min_v … max_v), in the order they came up: when each first was within it (up_at_s), the least and the most it saw, and how often "
                + "it then fell below, for how long and how far; a part that never came up has no up_at_s. ref: that part alone", p =>
            {
                var r = R;
                string? key = J.Str(p, "ref");
                string? part = key == null ? null : r.PartRef(key);
                if (part != null && !(r.Compiled?.DevicesOf(part).Count > 0)) throw ApiException.Missing("part", key!, (r.Supply?.Watches ?? Array.Empty<Sandbox.SupplyMonitor.Watch>()).Select(w => r.ShortRef(w.Ref)));
                var rows = new JsonArray();
                if (r.Supply is { } supply && r.Simulator is { } sim)
                {
                    foreach (var w in supply.Watches.Where(w => part == null || string.Equals(w.Ref, part, StringComparison.OrdinalIgnoreCase)).OrderBy(w => w.Ready ? w.ReadyAt : double.PositiveInfinity))
                    {
                        double now = sim.NodeVoltage(w.Supply) - sim.NodeVoltage(w.Ground);
                        var row = new JsonObject
                        {
                            ["ref"] = r.ShortRef(w.Ref), ["pin"] = w.Rating.Pin, ["min_v"] = J.N(w.Rating.Min), ["max_v"] = J.N(w.Rating.Max),
                            ["state"] = now > w.Rating.Max ? "high" : now >= w.Rating.Min ? "ok" : now >= 0.5 ? "low" : "off", ["now_v"] = J.N(now),
                        };
                        if (w.Ready) row["up_at_s"] = J.N(w.ReadyAt);
                        (row["lowest_v"], row["highest_v"], row["dips"]) = (J.N(w.MinSeen), J.N(w.MaxSeen), w.BrownOuts);
                        if (w.BrownOuts > 0) (row["longest_dip_s"], row["deepest_dip_v"]) = (J.N(w.Longest(r.Time)), J.N(w.Lowest));
                        rows.Add(row);
                    }
                }

                return new JsonObject { ["time"] = J.N(r.Time), ["supplies"] = rows };
            });
        }
    }
}
