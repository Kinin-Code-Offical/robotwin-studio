using System;
using System.Collections.Generic;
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
        private static readonly Dictionary<string, LinkModel> LinkModels = new Dictionary<string, LinkModel>(StringComparer.OrdinalIgnoreCase);

        private void AddOperatorMethods()
        {
            Add("world.couplings", "{model?} → {model:{check_error, card} (null: the classical twin alone, classical:[{a, b, contact_now}], set_aside: why the step set the model aside, if it did, out_of_scope:[why the world is outside what the model was trained on] with its card), agreement:{checks, contact_precision, contact_recall}, pairs:[{a, b, temas, surtunme, surtunme_isisi, iletim, contact_now}], temperature_friction:{id: p}, strong, windows, declined:[{parts, why}] (the neighbourhoods outside its training, the engine's own answer there)} — [hf-baglanti] the learned connection model's advice on the loaded world beside the engine's own contacts (model: its file, else the one shipped with the app or ROBOTWIN_LINK_MODEL's)", LearnedLinks);
            Add("sim.plan", "{} → {idle?, learned?:[{operator, answered, classical:{why: checks}, set_aside}], order, links:[{from, to, field, lagged}], loops, two_way:[{a, b}], errors, warnings} — the world's step compiled from its operators: who gives which field to whom, in the same step or the next (lagged), the loops beyond the bodies' mechanical one and the pairs that feed each other, what is read but given by nothing or written twice, and in a loaded world the operators with nothing to apply to (skipped)", Plan);
            Add("sim.operators", "{} → {simulated_s, operators:[{id, name, kind, time_scale, every, reads, writes, adds, ports, property_ports, calls, skipped, seconds, ms_per_sim_s, allocated_bytes, energy_j, mean_power_w, ledger:[{site, from, to, joules}]}], shared_writes:[{field, writers, why}], shared_sites:[{site, operators}], external, external_sites} — the world's step as its operators in the order it runs them, since the world was loaded", Operators);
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
                    ["name"] = op.Id.Replace('-', ' '),   // [api-dil] in English, out of the id (its own name is Turkish)
                    ["kind"] = Snake(op.Kind.ToString()),
                    ["time_scale"] = Snake(op.TimeScale.ToString()),
                    ["every"] = op.Every,
                    ["reads"] = Names(op.Reads),
                    ["writes"] = Names(op.Writes),
                    ["adds"] = Names(op.Adds),
                    ["ports"] = Names(op.Ports),
                    ["property_ports"] = Names(op.PropertyPorts),
                    ["calls"] = cost?.Calls ?? 0,
                    ["skipped"] = cost?.Skipped ?? 0,   // [hf-derleyici] its turns with nothing to apply to
                    ["seconds"] = J.N(cost?.Seconds ?? 0),
                    ["ms_per_sim_s"] = sim > 0 && cost != null ? J.N(cost.Value.Seconds * 1000 / sim) : null,
                    ["allocated_bytes"] = cost?.Bytes ?? 0,
                    ["energy_j"] = J.N(energy),
                    ["mean_power_w"] = sim > 0 ? J.N(energy / sim) : null,
                    ["ledger"] = new JsonArray((ph?.LedgerOf(op) ?? Array.Empty<(string, EnergyAccount, EnergyAccount, double)>()).Select(s => (JsonNode)new JsonObject
                    {
                        ["site"] = SiteEnglish(s.Site), ["from"] = Snake(s.From.ToString()), ["to"] = Snake(s.To.ToString()), ["joules"] = J.N(s.Joules)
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
                    ["site"] = SiteEnglish(s.Site), ["operators"] = new JsonArray(s.Operators.Select(o => (JsonNode)o!).ToArray())
                }).ToArray()),
                ["external"] = Names(PhysicsOperator.External),
                ["external_sites"] = new JsonArray(PhysicsOperator.ExternalSites.Select(s => (JsonNode)SiteEnglish(s)!).ToArray())
            };
        }

        private JsonNode Plan(JsonObject? p)
        {
            _ = p;
            var plan = PhysicsPlan.Compile();
            var ph = (Runner as WorldRunner)?.Physics;
            return new JsonObject
            {
                ["idle"] = ph == null ? null : new JsonArray(ph.IdleOperators.Select(o => (JsonNode)o.Id!).ToArray()),
                // [hf-denetim] who answered the learned operators: the model, or the classical twin and why
                ["learned"] = ph?.LinkModel == null ? null : new JsonArray(new JsonObject
                {
                    ["operator"] = "links", ["answered"] = ph.LinkAnswered, ["set_aside"] = ph.LinkSetAside,
                    ["classical"] = new JsonObject(ph.LinkFallbacks.OrderByDescending(kv => kv.Value).Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value)))
                }),
                ["order"] = new JsonArray(plan.Order.Select(o => (JsonNode)o.Id!).ToArray()),
                ["links"] = new JsonArray(plan.Links.Select(l => (JsonNode)new JsonObject
                {
                    ["from"] = l.From, ["to"] = l.To, ["field"] = Snake(l.Field.ToString()), ["lagged"] = l.Lagged
                }).ToArray()),
                ["loops"] = new JsonArray(plan.Loops.Select(l => (JsonNode)new JsonArray(l.Select(x => (JsonNode)x!).ToArray())).ToArray()),
                ["two_way"] = new JsonArray(plan.TwoWay.Select(x => (JsonNode)new JsonObject { ["a"] = x.A, ["b"] = x.B }).ToArray()),
                ["errors"] = new JsonArray(plan.Errors.Select(e => (JsonNode)e!).ToArray()),
                ["warnings"] = new JsonArray(plan.Warnings.Select(w => (JsonNode)w!).ToArray())
            };
        }

        private JsonNode LearnedLinks(JsonObject? p)
        {
            var ph = (R as WorldRunner)?.Physics ?? throw new ApiException(ApiException.NotLoaded, "world.couplings needs a world");
            string? path = J.Str(p, "model") is { } named && !string.IsNullOrWhiteSpace(named) ? SafePath(named) : null;
            LinkModel? model = ph.LinkModel ?? LinkModel.Default;
            if (!string.IsNullOrWhiteSpace(path) && !LinkModels.TryGetValue(path!, out model))
            {
                model = LinkModel.Load(path!, out var why) ?? throw new ApiException(ApiException.InvalidParams, "The connection model cannot be used: " + why);
                LinkModels[path!] = model;
            }

            if (model != null && ph.LinkSetAside == null) ph.LinkModel = model;   // the step's links operator checks it against the engine from now on
            // [hf-baglanti] a world outside what the model was trained on is answered by the classical twin alone, as a whole
            var advice = model == null || ph.LinkSetAside != null ? null : ph.AdviseWorld(model);
            var outside = advice is { } w ? w.Declined.SelectMany(d => d.Why).Distinct().ToList() : model == null || ph.LinkSetAside != null ? new List<string>() : new List<string> { "parts: 0" };
            if (model == null || ph.LinkSetAside != null || advice is not { } answer || answer.Declined.Count == answer.Windows)
            {
                // no model (none shipped, or refused), set aside, or outside its scope: the engine's own contacts
                var classical = new JsonArray(ph.Graph().Edges.Where(e => e.Kind == InteractionKind.Contact)
                    .Select(e => (JsonNode)new JsonObject { ["a"] = e.A, ["b"] = e.B, ["contact_now"] = true }).ToArray());
                var c = new JsonObject { ["model"] = null, ["set_aside"] = ph.LinkSetAside, ["classical"] = classical };
                if (outside.Count > 0)
                {
                    c["out_of_scope"] = new JsonArray(outside.Select(x => (JsonNode)x!).ToArray());
                    c["card"] = JsonNode.Parse(model!.Card);
                }

                return c;
            }

            var agree = ph.LinkAgreement;
            var o = new JsonObject
            {
                ["model"] = new JsonObject { ["check_error"] = J.N(model.CheckError), ["card"] = JsonNode.Parse(model.Card) },
                ["agreement"] = new JsonObject
                {
                    ["checks"] = agree.Checks, ["contact_precision"] = agree.TruePositive + agree.FalsePositive > 0 ? J.N(agree.TruePositive / (double)(agree.TruePositive + agree.FalsePositive)) : null,
                    ["contact_recall"] = agree.TruePositive + agree.FalseNegative > 0 ? J.N(agree.TruePositive / (double)(agree.TruePositive + agree.FalseNegative)) : null
                }
            };
            var a = answer;
            o["pairs"] = new JsonArray(a.Pairs.Select(x =>
            {
                var e = new JsonObject { ["a"] = x.A, ["b"] = x.B };
                for (int k = 0; k < model.EdgeLabels.Count; k++) e[model.EdgeLabels[k]] = J.N(x.Probabilities[k]);
                e["contact_now"] = x.ContactNow;
                return (JsonNode)e;
            }).ToArray());
            var mu = new JsonObject();
            foreach (var kv in a.TemperatureFriction) mu[kv.Key] = J.N(kv.Value);
            o["temperature_friction"] = mu;
            o["strong"] = J.N(a.Strong);
            o["windows"] = a.Windows;
            // [hf-baglanti] the neighbourhoods outside its training: the engine's own answer alone there
            o["declined"] = new JsonArray(a.Declined.Select(d => (JsonNode)new JsonObject
            {
                ["parts"] = new JsonArray(d.Parts.Select(x => (JsonNode)x!).ToArray()), ["why"] = new JsonArray(d.Why.Select(x => (JsonNode)x!).ToArray())
            }).ToArray());
            return o;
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
