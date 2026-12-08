using System;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [hf-operator] The world's step as its operators, through the API: each one's identity, what it reads, writes and adds
    /// to, the power it exchanges, what it cost in this world and the energy the ledger booked under its sites. Read only;
    /// the operators are not shown in the app.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddOperatorMethods()
        {
            Add("sim.operators", "{} → {simulated_s, operators:[{id, name, kind, time_scale, every, reads, writes, adds, ports, property_ports, calls, seconds, ms_per_sim_s, allocated_bytes, energy_j, mean_power_w, ledger:[{site, from, to, joules}]}], shared_writes:[{field, writers, why}], shared_sites:[{site, operators}], external, external_sites} — the world's step as its operators in the order it runs them, since the world was loaded", Operators);
        }

        private JsonNode Operators(JsonObject? p)
        {
            _ = p;
            var ph = (R as WorldRunner)?.Physics;
            double sim = ph?.Scene.Time ?? 0;
            var ops = new JsonArray();
            foreach (var op in WorldPhysics.Operators)
            {
                var cost = ph?.CostOf(op);
                double energy = ph?.EnergyOf(op) ?? 0;
                ops.Add(new JsonObject
                {
                    ["id"] = op.Id,
                    ["name"] = op.Name,
                    ["kind"] = Snake(op.Kind.ToString()),
                    ["time_scale"] = Snake(op.TimeScale.ToString()),
                    ["every"] = op.Every,
                    ["reads"] = Names(op.Reads),
                    ["writes"] = Names(op.Writes),
                    ["adds"] = Names(op.Adds),
                    ["ports"] = Names(op.Ports),
                    ["property_ports"] = Names(op.PropertyPorts),
                    ["calls"] = cost?.Calls ?? 0,
                    ["seconds"] = J.N(cost?.Seconds ?? 0),
                    ["ms_per_sim_s"] = sim > 0 && cost != null ? J.N(cost.Value.Seconds * 1000 / sim) : null,
                    ["allocated_bytes"] = cost?.Bytes ?? 0,
                    ["energy_j"] = J.N(energy),
                    ["mean_power_w"] = sim > 0 ? J.N(energy / sim) : null,
                    ["ledger"] = new JsonArray((ph?.LedgerOf(op) ?? Array.Empty<(string, EnergyAccount, EnergyAccount, double)>()).Select(s => (JsonNode)new JsonObject
                    {
                        ["site"] = s.Site, ["from"] = Snake(s.From.ToString()), ["to"] = Snake(s.To.ToString()), ["joules"] = J.N(s.Joules)
                    }).ToArray())
                });
            }

            return new JsonObject
            {
                ["simulated_s"] = J.N(sim),
                ["operators"] = ops,
                ["shared_writes"] = new JsonArray(PhysicsOperator.SharedWrites.Select(s => (JsonNode)new JsonObject
                {
                    ["field"] = Snake(s.Field.ToString()), ["writers"] = new JsonArray(s.Writers.Select(w => (JsonNode)w!).ToArray()), ["why"] = s.Why
                }).ToArray()),
                ["shared_sites"] = new JsonArray(PhysicsOperator.SharedSites.Select(s => (JsonNode)new JsonObject
                {
                    ["site"] = s.Site, ["operators"] = new JsonArray(s.Operators.Select(o => (JsonNode)o!).ToArray())
                }).ToArray()),
                ["external"] = Names(PhysicsOperator.External),
                ["external_sites"] = new JsonArray(PhysicsOperator.ExternalSites.Select(s => (JsonNode)s!).ToArray())
            };
        }

        /// <summary>A flags value's set flags as snake_case names, in their order.</summary>
        private static JsonArray Names<T>(T value) where T : struct, Enum
        {
            long bits = Convert.ToInt64(value);
            var names = new JsonArray();
            foreach (T f in Enum.GetValues(typeof(T)))
            {
                long b = Convert.ToInt64(f);
                if (b != 0 && (bits & b) == b) names.Add(Snake(f.ToString()));
            }

            return names;
        }

        /// <summary>A PascalCase name as snake_case ("CircuitInput" → "circuit_input").</summary>
        private static string Snake(string name)
        {
            var sb = new StringBuilder(name.Length + 4);
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (char.IsUpper(c) && i > 0) sb.Append('_');
                sb.Append(char.ToLowerInvariant(c));
            }

            return sb.ToString();
        }
    }
}
