using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Sdk.Expressions;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [kosul-durdur] A run that stops when a condition holds or an event comes: "until the box is below 5 cm", "until a part
    /// fails", "until the first impact". The condition is an expression of the expression language over the objects' motion
    /// and the time, an event (by code, from a source), or any or all of several; it is checked after every check_every_s
    /// of simulated time, and the run stops at the first check it holds at (or at timeout_s, which is not an error).
    /// </summary>
    public sealed partial class ApiSession
    {
        private static readonly Regex Dotted = new Regex(@"(?<![\w.])([A-Za-z_][A-Za-z0-9_]*)\.([A-Za-z_][A-Za-z0-9_]*)\b", RegexOptions.Compiled);

        /// <summary>What a condition reads of an object, by the name after its dot.</summary>
        private static readonly string[] ConditionProperties = { "x", "y", "z", "vx", "vy", "vz", "speed", "w", "temperature" };

        private void AddRunUntilMethods()
        {
            Add("sim.run_until", "{until: {expr} | {event: {code, source?}} | {any: [...]} | {all: [...]}, timeout_s=10, check_every_s=0.01} → {met, reason: condition|event|timeout, time, values{}, event?, took_s} — runs until the condition holds (an expression of x, y, z, vx, vy, vz, speed, w, temperature of objects by id, and t), an event comes, or the time is up", RunUntil);
        }

        private JsonNode RunUntil(JsonObject? p)
        {
            var r = R;
            if (!(J.Get(p, "until") is JsonObject until)) throw ApiException.BadParam("until", "expected {expr} | {event} | {any} | {all}");
            double timeout = J.Num(p, "timeout_s", 1e-6, 3600) ?? 10;
            double every = J.Num(p, "check_every_s", 1e-5, 10) ?? 0.01;
            var values = new Dictionary<string, Func<double>>(StringComparer.Ordinal);
            long mark = r.EventCount;
            RunnerEvent? hit = null;
            var check = BuildCondition(until, "until", () => R, k => ObjectId(k), values, () => mark, e => hit ??= e);   // every part checked before the run moves

            double start = r.Time, end = start + timeout;
            bool met = check();
            string reason = met ? "condition" : "timeout";
            while (!met && r.Time < end - 1e-12)
            {
                double dt = Math.Min(every, end - r.Time);
                Step(new JsonObject { ["duration"] = dt });
                met = check();
                mark = r.EventCount;
                if (met) reason = hit != null ? "event" : "condition";
                if (r is { Halted: true } && !met)
                {
                    reason = "halted";
                    break;
                }
            }

            var result = new JsonObject
            {
                ["met"] = met, ["reason"] = reason, ["time"] = J.N(r.Time), ["took_s"] = J.N(r.Time - start),
                ["values"] = new JsonObject(values.Select(kv => new KeyValuePair<string, JsonNode?>(kv.Key, J.N(kv.Value())))),
            };
            if (hit != null) result["event"] = hit.ToJson();
            return result;
        }

        /// <summary>
        /// A condition checked and compiled: its expression's names resolved (by <paramref name="objectId"/>), its events' codes
        /// known; read on the runner <paramref name="runner"/> gives (a session's, or an experiment run's).
        /// </summary>
        internal static Func<bool> BuildCondition(JsonObject c, string at, Func<SimRunner> runner, Func<string, string> objectId, Dictionary<string, Func<double>> values, Func<long> mark, Action<RunnerEvent> onEvent)
        {
            Func<bool> Condition(JsonObject cc, string a, Dictionary<string, Func<double>> v, Func<long> mk, Action<RunnerEvent> on) =>
                BuildCondition(cc, a, runner, objectId, v, mk, on);
            SimRunner R = runner();
            if (J.Get(c, "any") is JsonArray any)
            {
                var parts = any.Select((x, i) => x is JsonObject o ? Condition(o, at + ".any[" + i + "]", values, mark, onEvent) : throw ApiException.BadParam(at + ".any[" + i + "]", "expected a condition")).ToList();
                if (parts.Count == 0) throw ApiException.BadParam(at + ".any", "expected at least one condition");
                return () => parts.Aggregate(false, (acc, f) => f() | acc);
            }

            if (J.Get(c, "all") is JsonArray all)
            {
                var parts = all.Select((x, i) => x is JsonObject o ? Condition(o, at + ".all[" + i + "]", values, mark, onEvent) : throw ApiException.BadParam(at + ".all[" + i + "]", "expected a condition")).ToList();
                if (parts.Count == 0) throw ApiException.BadParam(at + ".all", "expected at least one condition");
                return () => parts.Aggregate(true, (acc, f) => f() & acc);
            }

            if (J.Get(c, "event") is JsonObject ev)
            {
                string code = J.ReqStr(ev, "code");
                var known = EventCodes.Descriptions.Keys.ToList();
                if (!known.Contains(code, StringComparer.Ordinal))
                    throw new ApiException(ApiException.InvalidParams, "'" + at + ".event.code': no event has the code '" + code + "'" + (ApiException.Closest(code, known) is { } close ? " — did you mean '" + close + "'?" : string.Empty) + " (events.codes lists them)", "unknown_event", at + ".event.code") { Received = code };
                string? source = J.Str(ev, "source") is { } s ? objectId(s) : null;
                return () =>
                {
                    foreach (var e in runner().EventsSince(mark()))
                        if (e.Code == code && (source == null || string.Equals(e.Source, source, StringComparison.OrdinalIgnoreCase)))
                        {
                            onEvent(e);
                            return true;
                        }

                    return false;
                };
            }

            string expr = J.Str(c, "expr") ?? throw ApiException.BadParam(at, "expected {expr} | {event} | {any} | {all}");
            var scope = new ExpressionScope();
            var reads = new List<(int Slot, Func<double> Read)>();
            int tSlot = scope.Declare("t");
            reads.Add((tSlot, () => runner().Time));
            foreach (Match m in Dotted.Matches(expr))
            {
                string name = m.Groups[1].Value + "." + m.Groups[2].Value;
                if (scope.Contains(name)) continue;
                string id = objectId(m.Groups[1].Value);
                string prop = m.Groups[2].Value;
                if (!ConditionProperties.Contains(prop))
                    throw new ApiException(ApiException.InvalidParams, "'" + at + ".expr': '" + prop + "' is not read of an object (" + string.Join(", ", ConditionProperties) + ")", "invalid_param", at + ".expr") { Received = name };
                Func<double> read = prop switch
                {
                    "temperature" => () => runner() is WorldRunner w && w.Physics != null ? w.Physics.TemperatureOf(id) : double.NaN,
                    _ => () => runner().TryGetBody(id, out var b) ? prop switch
                    {
                        "x" => b.Position.X, "y" => b.Position.Y, "z" => b.Position.Z,
                        "vx" => b.Velocity.X, "vy" => b.Velocity.Y, "vz" => b.Velocity.Z,
                        "speed" => b.Velocity.Length, "w" => b.AngularVelocity.Length, _ => double.NaN,
                    } : double.NaN,
                };
                reads.Add((scope.Declare(name), read));
                values[name] = read;
            }

            Func<double[], double> f;
            try
            {
                f = ExpressionProgram.CompileExpression(expr, scope);
            }
            catch (Exception ex) when (ex is ExpressionException || ex is FormatException || ex is ArgumentException || ex is InvalidOperationException || ex is KeyNotFoundException)
            {
                throw new ApiException(ApiException.InvalidParams, "'" + at + ".expr': " + Told.Of(ex).English, "invalid_param", at + ".expr") { Received = expr };
            }

            var slots = scope.NewSlots();
            return () =>
            {
                foreach (var (slot, read) in reads) slots[slot] = read();
                return f(slots) != 0;
            };
        }
    }
}
