using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// The names a call is sent, against its method's parameters: a slip is refused with the one meant, and so is a name that
    /// says the same thing in another word or another unit; one far from all of them is answered with a warning.
    /// </summary>
    public sealed partial class ApiSession
    {
        /// <summary>
        /// [api-ad-anlam] The words one thing goes by from method to method, and the parameters that may be meant by them, the
        /// likeliest first. analysis.run takes seconds and sim.step a duration: the other's word was answered with a warning,
        /// and the run went on for its default time.
        /// </summary>
        private static readonly (string[] Sent, string[] Meant)[] SameThing =
        {
            (new[] { "seconds", "duration", "duration_s", "time_s", "secs" }, new[] { "duration", "seconds", "duration_s", "timeout_s" }),
            (new[] { "n", "count", "n_steps", "num_steps", "iterations" }, new[] { "steps" }),
            (new[] { "object", "object_id", "id", "name", "part", "body" }, new[] { "object", "id" }),
            (new[] { "file", "file_name", "filename", "out", "output" }, new[] { "path", "out" }),
        };

        /// <summary>The units a parameter's name may end in: "max_lag_ms" and "max_lag_s" are one thing.</summary>
        private static readonly HashSet<string> NameUnits = new HashSet<string>(StringComparer.Ordinal)
        {
            "s", "ms", "us", "h", "hz", "khz", "rpm", "km", "m", "cm", "mm", "um", "kg", "g", "mg", "n", "nm", "pa", "kpa", "mpa", "gpa",
            "deg", "rad", "c", "k", "mb", "gb", "pct",
        };

        /// <summary>
        /// [api-tam-sema] The names a call was sent, against its method's parameters: one a slip away from a parameter is refused
        /// with it ("acuracy" → "accuracy"), as is one that means a parameter by another word, unit or number ("seconds" → "duration",
        /// "timeout_ms" → "timeout_s", "objects" → "object"); one far from all of them is answered, the result saying so in
        /// "warnings". A method whose signature is open ("…") is not checked. <paramref name="replaying"/>: a restore makes the
        /// calls again as they were made, and refuses none of them.
        /// </summary>
        private static List<string>? CheckNames(string method, ApiMethodSchema schema, JsonObject? p, bool replaying)
        {
            if (p == null || p.Count == 0) return null;
            if (!replaying)
                foreach (var x in schema.Params)
                {
                    if (!p.TryGetPropertyValue(x.Name, out var value) || value == null) continue;
                    CheckValue(x, value, x.Name);
                    // one name where a list is told is a list of it: a method that reads lists alone took "zz" for nothing given
                    if (x.Kinds.Count == 1 && x.Kinds[0] == "array" && value is JsonValue one && one.TryGetValue(out string? text)) p[x.Name] = new JsonArray(text);
                }
            if (schema.Open) return null;
            List<string>? warnings = null;
            foreach (var kv in p)
            {
                if (kv.Key == "token" || schema.Params.Any(x => x.Name == kv.Key)) continue;
                if (System.Environment.GetEnvironmentVariable("RW_API_NAME_LOG") is { Length: > 0 } log)
                    lock (Schemas) System.IO.File.AppendAllText(log, method + "\t" + kv.Key + "\n");
                if (!replaying)
                {
                    var meant = Meant(kv.Key, schema.Params.Select(x => x.Name), p);
                    // a name some method reads is no slip: only a name of no method's is taken for one
                    if (meant.Count == 0 && !ApiParamNames.All.Contains(kv.Key) && ApiException.Closest(kv.Key, schema.Params.Select(x => x.Name).ToList()) is { } close
                        && !string.Equals(close, kv.Key, StringComparison.OrdinalIgnoreCase)) meant.Add(close);
                    if (meant.Count > 0) throw NotAParameter(method, schema, kv.Key, meant);
                    // a list or a bare value has no place to say that a name was not used
                    if (schema.Bare) throw NotAParameter(method, schema, kv.Key, meant);
                }

                (warnings ??= new List<string>()).Add("'" + kv.Key + "' is not a parameter of " + method + "; it was not used");
            }

            return warnings;
        }

        /// <summary>
        /// [api-deger-turu] A value of the kind its signature tells, whether the call goes on to read it or not: sensor.read
        /// {truth: "yes"} and analysis.frame {scale: 5} were answered as if they had not been given. A list may be one name, and a text
        /// a number, as they are read.
        /// </summary>
        private static void CheckValue(ApiParam param, JsonNode value, string at)
        {
            if (param.Kinds.Count > 0 && param.Kinds.Select(kind => Misfit(param, kind, value)).ToList() is var wanted && wanted.All(x => x != null))
            {
                var e = ApiException.BadParam(at, "expected " + string.Join(" or ", wanted));
                e.Expected = new JsonObject { ["type"] = wanted.Count == 1 ? (JsonNode)param.Kinds[0] : new JsonArray(param.Kinds.Select(k => (JsonNode)k).ToArray()) };
                throw e;
            }

            if (param.Fields != null) CheckFields(param, value, at);
        }

        /// <summary>What a parameter of a kind takes, when the value is not that; null when it is.</summary>
        private static string? Misfit(ApiParam param, string kind, JsonNode value) => kind switch
        {
            "number" or "integer" when !J.TryNumber(value, out _) => "a finite number",
            "integer" when J.TryNumber(value, out double d) && d != Math.Floor(d) => "a whole number",
            "boolean" when !(value is JsonValue b && b.TryGetValue(out bool _)) => "true or false",
            "object" when !(value is JsonObject) => param.Fields != null ? "{" + string.Join(", ", param.Fields.Params.Select(x => x.Name)) + "}" : "an object",
            "array" when !(value is JsonArray) && !(value is JsonValue s && s.TryGetValue(out string? _)) => "a list (" + param.Text + ")",
            "string" when value is JsonObject || value is JsonArray => "a text (" + param.Text + ")",
            _ => null
        };

        /// <summary>
        /// [api-ic-ad] The names inside an object a parameter is given, against the fields its signature tells: one that is not among them
        /// is refused, as it is in an operation of world.edit (world.reset {randomize: {masss: 5}} drew nothing at random, and
        /// experiment.start {budget: {second: 1}} ran without a limit, neither saying so).
        /// </summary>
        private static void CheckFields(ApiParam param, JsonNode value, string at)
        {
            if (param.Each)
            {
                if (value is JsonArray list)
                    for (int i = 0; i < list.Count; i++)
                        if (list[i] is JsonObject one) CheckObject(param.Fields!, one, at + "[" + i + "]");
            }
            else if (value is JsonObject o) CheckObject(param.Fields!, o, at);
        }

        private static void CheckObject(ApiMethodSchema fields, JsonObject o, string at)
        {
            foreach (var kv in o)
            {
                if (fields.Params.FirstOrDefault(x => x.Name == kv.Key) is { } field)
                {
                    if (kv.Value != null) CheckValue(field, kv.Value, at + "." + kv.Key);
                    continue;
                }

                var names = fields.Params.Select(x => x.Name).ToList();
                var meant = Meant(kv.Key, names, o);
                if (meant.Count == 0 && ApiException.Closest(kv.Key, names) is { } close) meant.Add(close);
                var e = ApiException.BadParam(at + "." + kv.Key, "not a field of " + at + (meant.Count > 0 ? " — did you mean '" + string.Join("' or '", meant) + "'?" : string.Empty)
                                                                 + " (its fields: " + string.Join(", ", names) + ")");
                e.Received = kv.Key;
                e.Suggestions.AddRange(meant);
                throw e;
            }
        }

        private static ApiException NotAParameter(string method, ApiMethodSchema schema, string sent, List<string> meant)
        {
            var e = ApiException.BadParam(sent, "not a parameter of " + method + (meant.Count > 0 ? " — did you mean '" + string.Join("' or '", meant) + "'?" : string.Empty)
                                                + (schema.Params.Count > 0 ? " (its parameters: " + string.Join(", ", schema.Params.Select(x => x.Name)) + ")" : " (it takes none)"));
            e.Received = sent;
            e.Suggestions.AddRange(meant);
            return e;
        }

        /// <summary>[api-ad-anlam] The method's parameters, not sent themselves, that a name sent to it says in another word, unit or number.</summary>
        private static List<string> Meant(string sent, IEnumerable<string> known, JsonObject p)
        {
            var open = known.Where(x => !p.ContainsKey(x)).ToList();
            var found = open.Where(x => Stem(x) == Stem(sent) || x + "s" == sent || sent + "s" == x || SameWords(x, sent)).ToList();
            foreach (var (words, meant) in SameThing)
                if (found.Count == 0 && Array.IndexOf(words, sent) >= 0 && meant.FirstOrDefault(open.Contains) is { } one) found.Add(one);
            return found;
        }

        /// <summary>A parameter's name without its unit.</summary>
        private static string Stem(string name)
        {
            int i = name.LastIndexOf('_');
            return i > 0 && NameUnits.Contains(name.Substring(i + 1)) ? name.Substring(0, i) : name;
        }

        /// <summary>
        /// [api-ad-anlam] An action of sim.step (a picture of render.queue, a camera of analysis.video) by its fields: they are its method's parameters, and one it does not take is refused
        /// ({"drive": {"v": 0.2, "omega": 1}} drove straight on, and said nothing).
        /// </summary>
        private void CheckAction(string method, string what, JsonObject fields, params string[] also)
        {
            if (_replaying) return;
            var schema = SchemaOf(method, _methods[method].Help);
            var known = also.Concat(schema.Params.Select(x => x.Name)).ToArray();
            foreach (var kv in fields)
                if (Array.IndexOf(known, kv.Key) < 0 && Meant(kv.Key, schema.Params.Select(x => x.Name), fields) is { Count: > 0 } meant) throw NotAParameter(what, schema, kv.Key, meant);
            ApiException.OnlyFields(fields, what, known);
            foreach (var x in schema.Params)
                if (fields.TryGetPropertyValue(x.Name, out var value) && value != null) CheckValue(x, value, what + "." + x.Name);
        }

        /// <summary>
        /// [sensor-ad] A sensor's settings against those its type takes: one that says another in other words or units, or is a slip
        /// away from it, is refused ({"type": "range", "max_range": 2} read as far as 4 m and said nothing); another type's is told
        /// in the answer's warnings.
        /// </summary>
        private List<string>? CheckSettings(string type, JsonObject settings)
        {
            if (SensorRegistry.SettingsOf(type) is not { } known) return null;
            List<string>? unused = null;
            foreach (var kv in settings)
            {
                if (known.Contains(kv.Key)) continue;
                if (!_replaying)
                {
                    var meant = Meant(kv.Key, known, settings);   // "max_range" is "range_max"
                    if (meant.Count == 0 && !SensorRegistry.IsSetting(kv.Key) && ApiException.Closest(kv.Key, known) is { } close) meant.Add(close);
                    if (meant.Count > 0)
                    {
                        var e = ApiException.BadParam(kv.Key, "not a setting of " + type + " — did you mean '" + string.Join("' or '", meant) + "'? (its settings: " + string.Join(", ", known) + ")");
                        e.Received = kv.Key;
                        e.Suggestions.AddRange(meant);
                        throw e;
                    }
                }

                (unused ??= new List<string>()).Add("'" + kv.Key + "' is not a setting of " + type + "; it was not used");
            }

            return unused;
        }

        /// <summary>Two names of the same words in another order: "max_range" and "range_max".</summary>
        private static bool SameWords(string a, string b) => a != b && a.Split('_').OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(b.Split('_').OrderBy(x => x, StringComparer.Ordinal));

        /// <summary>
        /// [api-ad-anlam] An experiment's or an optimization's spec as a client writes it, by the fields it is read into: one of no
        /// field is refused ({"seconds": 1} ran every one of its runs for the default 5 s). A saved file is not checked: another
        /// version may have written it.
        /// </summary>
        private static void CheckSpec(JsonObject spec, Type type, string what)
        {
            var fields = type.GetProperties().Where(x => x.CanWrite && x.GetIndexParameters().Length == 0).ToDictionary(x => CamelKey(x.Name), x => x.PropertyType, StringComparer.Ordinal);
            string[] known = fields.Keys.Select(Snake).ToArray();
            foreach (var kv in spec)
            {
                if (!fields.TryGetValue(CamelKey(kv.Key), out var of))
                {
                    if (Meant(kv.Key, known, spec) is { Count: > 0 } meant)
                    {
                        var e = ApiException.BadParam(kv.Key, "not a field of " + what + " — did you mean '" + string.Join("' or '", meant) + "'? (its fields: " + string.Join(", ", known) + ")");
                        e.Received = kv.Key;
                        e.Suggestions.AddRange(meant);
                        throw e;
                    }

                    ApiException.OnlyFields(new JsonObject { [kv.Key] = null }, what, known);
                }

                if (of!.IsGenericType && of.GetGenericTypeDefinition() == typeof(List<>)) of = of.GetGenericArguments()[0];
                if (of.Namespace != type.Namespace || of.IsEnum || of == typeof(MeasureGraph)) continue;
                foreach (var one in kv.Value is JsonArray many ? many.ToList() : new List<JsonNode?> { kv.Value })
                    if (one is JsonObject inner) CheckSpec(inner, of, what + "." + kv.Key);
            }
        }
    }
}
