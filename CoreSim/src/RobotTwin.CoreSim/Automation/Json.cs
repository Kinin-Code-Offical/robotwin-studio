using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>Error returned to an API client (JSON-RPC error object).</summary>
    public sealed class ApiException : Exception
    {
        public const int ParseError = -32700, InvalidRequest = -32600, MethodNotFound = -32601, InvalidParams = -32602, InternalError = -32603;

        /// <summary>No world/vehicle is loaded.</summary>
        public const int NotLoaded = -32001;

        /// <summary>The named object, sensor, actuator, board or pin does not exist.</summary>
        public const int NotFound = -32002;

        /// <summary>The loaded simulation cannot do this (e.g. flight commands on a ground robot).</summary>
        public const int Unsupported = -32003;

        /// <summary>Authentication token missing or wrong.</summary>
        public const int Unauthorized = -32004;

        public ApiException(int code, string message, string? reason = null, string? param = null) : base(message)
        {
            Code = code;
            Reason = reason ?? ReasonOf(code);
            Param = param;
        }

        public int Code { get; }

        /// <summary>[api-errors] A stable English word for the error (error.data.reason), for programs: the message is for people.</summary>
        public string Reason { get; }

        /// <summary>[api-errors] The parameter the error is about (error.data.param), when it is about one.</summary>
        public string? Param { get; }

        /// <summary>[api-atomic] The simulated time, when the error came after the request had changed something (error.data.time).</summary>
        public double? Time { get; set; }

        /// <summary>[per-surec] The message in Turkish where the thrower has one, for the app's own window (the API answers in English).</summary>
        public string? Turkish { get; set; }

        /// <summary>[api-hata] What was sent for the faulty parameter, echoed in error.data.received.</summary>
        public System.Text.Json.Nodes.JsonNode? Received { get; set; }

        /// <summary>[api-tam-sema] What the parameter must be ({type, min, max} or {one_of}), in error.data.expected.</summary>
        public System.Text.Json.Nodes.JsonObject? Expected { get; set; }

        /// <summary>[api-hata] The likely meant values, in error.data.suggestions (the closest first).</summary>
        public List<string> Suggestions { get; } = new List<string>();

        /// <summary>The same error under another code, keeping what it carries.</summary>
        public ApiException With(int code)
        {
            var e = new ApiException(code, Message, Reason, Param) { Time = Time, Received = Received?.DeepClone() };
            e.Suggestions.AddRange(Suggestions);
            return e;
        }

        /// <summary>The same error with a prefix on its message ("ops[2]: …"), keeping what it carries.</summary>
        public ApiException Prefixed(string prefix)
        {
            var e = new ApiException(Code, prefix + Message, Reason, Param) { Time = Time, Received = Received?.DeepClone(), Expected = (System.Text.Json.Nodes.JsonObject?)Expected?.DeepClone() };
            e.Suggestions.AddRange(Suggestions);
            return e;
        }

        private ApiException Suggesting(string? close, IEnumerable<string> more)
        {
            if (close != null) Suggestions.Add(close);
            foreach (var m in more)
                if (Suggestions.Count < 5 && !Suggestions.Contains(m, StringComparer.OrdinalIgnoreCase)) Suggestions.Add(m);
            return this;
        }

        public static string ReasonOf(int code) => code switch
        {
            ParseError => "parse_error",
            InvalidRequest => "invalid_request",
            MethodNotFound => "unknown_method",
            InvalidParams => "invalid_param",
            NotLoaded => "not_loaded",
            NotFound => "not_found",
            Unsupported => "unsupported",
            Unauthorized => "unauthorized",
            _ => "internal"
        };

        /// <summary>"Object 'O9' not found", reason unknown_object (kind: object, sensor, board, pin, part, actuator, machine, body, base, file).</summary>
        public static ApiException Missing(string kind, string name, string? on = null) =>
            new ApiException(NotFound, char.ToUpperInvariant(kind[0]) + kind.Substring(1) + " '" + Shown(name) + "'" + (on != null ? " on " + on : string.Empty) + " not found",
                "unknown_" + kind);

        /// <summary>
        /// [api-hint] The same, saying what there is: the closest name when one is a slip away ("did you mean 'Kutu'?", by
        /// letters dropped, swapped or changed, case aside) and up to ten of the names it could be. A client that guessed an
        /// id ("box1" for "O3") reads the ids at once instead of asking for the world again.
        /// </summary>
        public static ApiException Missing(string kind, string name, IEnumerable<string> known)
        {
            var names = known.Where(k => !string.IsNullOrEmpty(k)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var e = Missing(kind, name);
            if (names.Count == 0) return e;
            string? close = Closest(name, names);
            string text = e.Message + (close != null ? " — did you mean '" + close + "'?" : string.Empty)
                          + " (" + kind + "s: " + string.Join(", ", names.Take(10)) + (names.Count > 10 ? ", … " + names.Count + " in all" : string.Empty) + ")";
            return new ApiException(NotFound, text, "unknown_" + kind) { Received = name }.Suggesting(close, Array.Empty<string>());
        }

        /// <summary>[uzun-ad] The longest name worth comparing with the known ones.</summary>
        public const int LongestName = 256;

        /// <summary>
        /// [uzun-ad] Text a client sent, as an answer repeats it: its first <see cref="LongestName"/> characters and how long it was.
        /// A file's content sent by mistake where an id goes came back whole.
        /// </summary>
        public static string Shown(string sent) => sent.Length <= LongestName ? sent
            : sent.Substring(0, LongestName) + FormattableString.Invariant($"… ({sent.Length} characters)");

        /// <summary>[uzun-ad] What was sent, for error.data.received: a long text or a large value shortened.</summary>
        internal static JsonNode? Shown(JsonNode? sent)
        {
            if (sent is JsonValue v && v.TryGetValue(out string? text)) return text.Length <= LongestName ? sent : JsonValue.Create(Shown(text));
            if (sent is not JsonObject && sent is not JsonArray) return sent;
            string json = sent.ToJsonString(J.Wire);
            return json.Length <= 16 * LongestName ? sent : JsonValue.Create(Shown(json));
        }

        /// <summary>The known name a typed one most likely meant: at most a third of its letters off (at least 2), else null.</summary>
        public static string? Closest(string typed, IReadOnlyList<string> known)
        {
            if (typed.Length > LongestName) return null;   // [uzun-ad] nobody's slip; compared letter by letter, 4 million took 5 s and 1.3 GB
            string a = typed.ToLowerInvariant();
            string? best = null;
            int bestCost = Math.Max(2, a.Length / 3) + 1;
            foreach (var k in known)
            {
                string b = k.ToLowerInvariant();
                if (Math.Abs(a.Length - b.Length) >= bestCost && !b.StartsWith(a, StringComparison.Ordinal)) continue;   // as many letters off at least
                int cost = b.StartsWith(a, StringComparison.Ordinal) && a.Length >= 3 ? 1 : Distance(a, b);
                if (cost < bestCost)
                {
                    bestCost = cost;
                    best = k;
                }
            }

            return best;
        }

        /// <summary>Optimal string alignment distance (insert, delete, change, swap two neighbours).</summary>
        private static int Distance(string a, string b)
        {
            var d = new int[a.Length + 1, b.Length + 1];
            for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
            for (int j = 0; j <= b.Length; j++) d[0, j] = j;
            for (int i = 1; i <= a.Length; i++)
                for (int j = 1; j <= b.Length; j++)
                {
                    int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                    if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
                }

            return d[a.Length, b.Length];
        }

        /// <summary>
        /// [api-fields] An edit's fields against the ones it reads: a field it does not know ("positon") is refused, naming
        /// the likely one and the ones it takes, where before it was quietly left out and the edit did something else.
        /// </summary>
        /// <summary>
        /// [api-part] A part id the library has not: the closest id when it is a slip away ("cap-100ue" → "ecap-100u") and
        /// the ids that hold what was typed or its longest piece ("100u"), not ten names from the top of a 600-part list.
        /// It said only "Part 'cap-100ue' not found".
        /// </summary>
        public static ApiException UnknownPart(string typed, IEnumerable<string> ids)
        {
            var (close, holding) = Likely(typed, ids);
            string text = "Part '" + Shown(typed) + "' not found" + (close != null ? " — did you mean '" + close + "'?" : string.Empty)
                          + (holding.Count > 0 ? " (like it: " + string.Join(", ", holding.Take(10)) + (holding.Count > 10 ? ", … " + holding.Count + " in all" : string.Empty) + ")" : string.Empty)
                          + "; parts.list {query} searches the library";
            return new ApiException(NotFound, text, "unknown_part") { Received = typed }.Suggesting(close, holding);
        }

        /// <summary>
        /// [api-malzeme] A material no model knows, with the likely one: a body of "xyz" was taken and ran as plastic, silently
        /// (an outside tester's 0.12.0 run).
        /// </summary>
        public static ApiException UnknownMaterial(string typed, IEnumerable<string> names, string param)
        {
            var all = names.ToList();
            var (close, _) = Likely(typed, all);
            string text = "Material '" + Shown(typed) + "' is not known" + (close != null ? " — did you mean '" + close + "'?" : string.Empty)
                          + " (known: " + string.Join(", ", all.Select(CatalogueEnglish.Of).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase)) + ")";
            return new ApiException(InvalidParams, text, "unknown_material", param) { Received = typed }.Suggesting(close, Array.Empty<string>());
        }

        /// <summary>[api-parametre] A value no model knows for a parameter that names something (a liquid, a body of water), with the likely one.</summary>
        public static ApiException UnknownName(string what, string typed, IEnumerable<string> names, string param, string reason)
        {
            var all = names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var (close, _) = Likely(typed, all);
            string text = char.ToUpperInvariant(what[0]) + what.Substring(1) + " '" + Shown(typed) + "' is not known" + (close != null ? " — did you mean '" + close + "'?" : string.Empty)
                          + " (known: " + string.Join(", ", all) + ")";
            return new ApiException(InvalidParams, text, reason, param) { Received = typed }.Suggesting(close, Array.Empty<string>());
        }

        /// <summary>[api-parametre] A parameter name a slip away from one the physics reads ("cloth.cellz" → "cloth.cells").</summary>
        public static ApiException UnknownParam(string typed, string close, string param)
        {
            var e = new ApiException(InvalidParams, "'" + param + "': no body reads '" + typed + "' — did you mean '" + close + "'?", "unknown_param", param) { Received = typed };
            return e.Suggesting(close, Array.Empty<string>());
        }

        /// <summary>The likeliest of <paramref name="ids"/> for what was typed, and the others like it.</summary>
        private static (string? Close, List<string> Like) Likely(string typed, IEnumerable<string> ids)
        {
            if (typed.Length > LongestName) return (null, new List<string>());
            var all = ids.Where(i => !string.IsNullOrEmpty(i)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            string lower = typed.ToLowerInvariant();
            // an id holding all of what was typed ("18650" → "bat-18650") is the likeliest, the shortest such first
            var holding = all.Where(i => i.IndexOf(typed, StringComparison.OrdinalIgnoreCase) >= 0).OrderBy(i => i.Length).ToList();
            string? close = holding.FirstOrDefault();
            if (close == null)
            {
                // else the nearest by letters, a tie going to the one sharing the longest run ("cap-100ue" → "ecap-100u", not "cap-100p")
                int limit = Math.Max(2, lower.Length / 3);
                close = all.Select(i => (Id: i, Cost: Distance(lower, i.ToLowerInvariant()), Run: LongestRun(lower, i.ToLowerInvariant())))
                    .Where(x => x.Cost <= limit).OrderBy(x => x.Cost).ThenByDescending(x => x.Run).Select(x => x.Id).FirstOrDefault();
                foreach (var piece in typed.Split(new[] { '-', '_', ' ', '.' }, StringSplitOptions.RemoveEmptyEntries).Where(x => x.Length >= 3).OrderByDescending(x => x.Length))
                {
                    holding = all.Where(i => i.IndexOf(piece, StringComparison.OrdinalIgnoreCase) >= 0).OrderBy(i => i.Length).ToList();
                    if (holding.Count > 0) break;
                }
            }

            if (close != null) holding.Remove(close);
            return (close, holding);
        }

        /// <summary>The longest run of letters two names share.</summary>
        private static int LongestRun(string a, string b)
        {
            int best = 0;
            var prev = new int[b.Length + 1];
            for (int i = 1; i <= a.Length; i++)
            {
                var cur = new int[b.Length + 1];
                for (int j = 1; j <= b.Length; j++)
                {
                    if (a[i - 1] != b[j - 1]) continue;
                    cur[j] = prev[j - 1] + 1;
                    if (cur[j] > best) best = cur[j];
                }

                prev = cur;
            }

            return best;
        }

        public static void OnlyFields(JsonObject op, string what, params string[] known)
        {
            foreach (var kv in op)
            {
                if (Array.IndexOf(known, kv.Key) >= 0) continue;
                string? close = Closest(kv.Key, known);
                var e = BadParam(kv.Key, "not a field of " + what + (close != null ? " — did you mean '" + close + "'?" : string.Empty)
                                         + " (its fields: " + string.Join(", ", known) + ")");
                e.Received = kv.Key;
                if (close != null) e.Suggestions.Add(close);
                throw e;
            }
        }

        /// <summary>
        /// [api-fields] A part's parameters as typed: a name that is not one of its parameters but a slip away from one
        /// ("resistanse") is refused, naming it; a name far from all of them is kept (a field of the user's own).
        /// </summary>
        public static void TypoInParams(JsonObject ps, string part, IReadOnlyList<string> known)
        {
            foreach (var kv in ps)
            {
                if (known.Any(k => string.Equals(k, kv.Key, StringComparison.OrdinalIgnoreCase))) continue;
                if (Closest(kv.Key, known) is { } close)
                    throw BadParam("params." + kv.Key, "not a parameter of " + part + " — did you mean '" + close + "'? (its parameters: " + string.Join(", ", known) + ")");
            }
        }

        public static ApiException BadParam(string name, string why) => new ApiException(InvalidParams, "'" + name + "': " + why, null, name);
    }

    /// <summary>Small JSON helpers shared by the runner, sensors and the dispatcher.</summary>
    public static class J
    {
        /// <summary>Compact output that keeps Turkish characters readable (no HTML escaping needed on this wire).</summary>
        public static readonly System.Text.Json.JsonSerializerOptions Wire = new System.Text.Json.JsonSerializerOptions
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        /// <summary>
        /// A finite number at full double precision (its shortest text that reads back as the same double), or null (JSON has
        /// no NaN/Infinity: non-finite values travel as null). [dr-hassasiyet] It was rounded to 9 decimals, which made
        /// small SI values zero (a 0.04 µL/s flow, 4e-11 m³/s, read 0); rounding belongs to what a person reads.
        /// </summary>
        public static JsonNode? N(double v) => IsFinite(v) ? JsonValue.Create(v) : null;

        public static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        /// <summary>Full-precision number (for files that must reproduce a run exactly), or null.</summary>
        public static JsonNode? Exact(double v) => IsFinite(v) ? JsonValue.Create(v) : null;

        public static JsonArray V(Vec3 v) => new JsonArray(N(v.X), N(v.Y), N(v.Z));

        public static JsonArray VExact(Vec3 v) => new JsonArray(Exact(v.X), Exact(v.Y), Exact(v.Z));

        /// <summary>Quaternion in ROS order [x, y, z, w].</summary>
        public static JsonArray Q(Quat q) => new JsonArray(N(q.X), N(q.Y), N(q.Z), N(q.W));

        public static JsonArray Arr(IEnumerable<double> values)
        {
            var a = new JsonArray();
            foreach (var v in values) a.Add(N(v));
            return a;
        }

        /// <summary>[not-dili] What the engine says of its own result (its notes and warnings, written in Turkish as the app is), in English.</summary>
        public static JsonArray Said(IEnumerable<string> notes) => Strs(notes.Select(CatalogueEnglish.Say));

        public static JsonArray Strs(IEnumerable<string> values)
        {
            var a = new JsonArray();
            foreach (var v in values) a.Add(JsonValue.Create(v));
            return a;
        }

        // ------------------------------------------------------------------ parameters

        public static JsonNode? Get(JsonObject? p, string name) => p != null && p.TryGetPropertyValue(name, out var n) ? n : null;

        public static bool Has(JsonObject? p, string name) => Get(p, name) != null;

        public static string? Str(JsonObject? p, string name)
        {
            var n = Get(p, name);
            if (n == null) return null;
            if (n is JsonValue v)
            {
                if (v.TryGetValue(out string? s)) return s;
                if (TryNumber(v, out double d)) return d.ToString(CultureInfo.InvariantCulture);
                if (v.TryGetValue(out bool b)) return b ? "true" : "false";
            }

            return n.ToJsonString();
        }

        public static string ReqStr(JsonObject? p, string name) =>
            Str(p, name) ?? throw ApiException.BadParam(name, "required");

        /// <summary>Any numeric JSON value (parsed, or created from int/long/float/decimal in-process).</summary>
        public static bool TryNumber(JsonNode? n, out double d)
        {
            d = double.NaN;
            if (!(n is JsonValue v)) return false;
            if (v.TryGetValue(out d)) return true;
            if (v.TryGetValue(out int i)) { d = i; return true; }
            if (v.TryGetValue(out long l)) { d = l; return true; }
            if (v.TryGetValue(out float f)) { d = f; return true; }
            if (v.TryGetValue(out decimal m)) { d = (double)m; return true; }
            if (v.TryGetValue(out uint ui)) { d = ui; return true; }
            if (v.TryGetValue(out ulong ul)) { d = ul; return true; }
            if (v.TryGetValue(out short sh)) { d = sh; return true; }
            if (v.TryGetValue(out byte by)) { d = by; return true; }
            if (v.TryGetValue(out System.Text.Json.JsonElement e) && e.ValueKind == System.Text.Json.JsonValueKind.Number) { d = e.GetDouble(); return true; }
            return false;
        }

        /// <summary>
        /// [api-errors] A number parameter: a finite JSON number and nothing else. "3", true and Infinity are the client's
        /// mistakes, answered as such rather than read as 3, 1 or a value that blows the solver up (H8 of the 0.8.0 review).
        /// </summary>
        public static double? Num(JsonObject? p, string name)
        {
            var n = Get(p, name);
            if (n == null) return null;
            if (TryNumber(n, out double d) && IsFinite(d)) return d;
            throw ApiException.BadParam(name, "expected a finite number");
        }

        public static double Num(JsonObject? p, string name, double fallback) => Num(p, name) ?? fallback;

        /// <summary>[api-errors] A number parameter within [min, max].</summary>
        public static double? Num(JsonObject? p, string name, double min, double max)
        {
            var d = Num(p, name);
            if (d is { } v && (v < min || v > max))
                throw new ApiException(ApiException.InvalidParams, "'" + name + "': must be within " + Fmt(min) + " … " + Fmt(max), null, name)
                {
                    Received = v, Expected = new System.Text.Json.Nodes.JsonObject { ["type"] = "number", ["min"] = min, ["max"] = max },   // [api-tam-sema]
                };
            return d;
        }

        public static double ReqNum(JsonObject? p, string name) =>
            Num(p, name) ?? throw ApiException.BadParam(name, "required");

        public static double ReqNum(JsonObject? p, string name, double min, double max) =>
            Num(p, name, min, max) ?? throw ApiException.BadParam(name, "required");

        /// <summary>[api-errors] A whole-number parameter: 2.5, true and "3" are refused, not rounded (H17 of the 0.8.0 review).</summary>
        public static int? Int(JsonObject? p, string name)
        {
            if (!(Num(p, name) is { } d)) return null;
            if (Math.Floor(d) != d || d < int.MinValue || d > int.MaxValue) throw ApiException.BadParam(name, "expected a whole number");
            return (int)d;
        }

        public static int Int(JsonObject? p, string name, int fallback) => Int(p, name) ?? fallback;

        /// <summary>[api-sinir] A whole-number parameter within [min, max].</summary>
        public static int? Int(JsonObject? p, string name, int min, int max)
        {
            Num(p, name, min, max);
            return Int(p, name);
        }

        /// <summary>[api-sinir] A temperature (°C) things are solid and a circuit works at, near enough: −200 … 1000.</summary>
        public static double Celsius(JsonObject? p, string name, double fallback) => Num(p, name, -200, 1000) ?? fallback;

        /// <summary>[api-errors] A true/false parameter: only JSON's true and false.</summary>
        public static bool Bool(JsonObject? p, string name, bool fallback)
        {
            var n = Get(p, name);
            if (n == null) return fallback;
            if (n is JsonValue v && v.TryGetValue(out bool b)) return b;
            throw ApiException.BadParam(name, "expected true or false");
        }

        private static string Fmt(double v) => v.ToString("G6", CultureInfo.InvariantCulture);

        /// <summary>[x, y, z]: three finite numbers, each within ±limit.</summary>
        public static Vec3? Vec(JsonObject? p, string name, double limit = double.MaxValue)
        {
            var n = Get(p, name);
            if (n == null) return null;
            if (!(n is JsonArray a) || a.Count != 3) throw ApiException.BadParam(name, "expected [x, y, z]");
            var v = new Vec3(Item(a, 0, name), Item(a, 1, name), Item(a, 2, name));
            if (Math.Abs(v.X) > limit || Math.Abs(v.Y) > limit || Math.Abs(v.Z) > limit) throw ApiException.BadParam(name, "each value must be within ±" + Fmt(limit));
            return v;
        }

        /// <summary>[x, y, z, w] quaternion (not all zero).</summary>
        public static Quat? Quat(JsonObject? p, string name)
        {
            var n = Get(p, name);
            if (n == null) return null;
            if (!(n is JsonArray a) || a.Count != 4) throw ApiException.BadParam(name, "expected [x, y, z, w]");
            var q = new Mechanics.Quat(Item(a, 3, name), Item(a, 0, name), Item(a, 1, name), Item(a, 2, name));
            if (!(q.W * q.W + q.X * q.X + q.Y * q.Y + q.Z * q.Z > 1e-12)) throw ApiException.BadParam(name, "a rotation cannot be all zero");
            return q.Normalized();
        }

        /// <summary>An array's number as read from a result (null and anything else: NaN).</summary>
        public static double Item(JsonArray a, int i)
        {
            return TryNumber(a[i], out double d) ? d : double.NaN;
        }

        /// <summary>[api-errors] A parameter array's number: finite, or the request is refused.</summary>
        public static double Item(JsonArray a, int i, string name)
        {
            if (TryNumber(a[i], out double d) && IsFinite(d)) return d;
            throw ApiException.BadParam(name + "[" + i + "]", "expected a finite number");
        }

        /// <summary>[api-errors] A name or a list of names: anything else (a number in the list, an object) is refused, not skipped.</summary>
        public static List<string> StrList(JsonObject? p, string name)
        {
            var list = new List<string>();
            var n = Get(p, name);
            if (n == null) return list;
            if (n is JsonArray a)
            {
                foreach (var x in a)
                {
                    if (x is JsonValue v && v.TryGetValue(out string? s) && s != null) list.Add(s);
                    else throw BadNames(name);
                }
            }
            else if (n is JsonValue v1 && v1.TryGetValue(out string? one) && one != null)
            {
                list.Add(one);
            }
            else
            {
                throw BadNames(name);
            }

            return list;
        }

        private static ApiException BadNames(string name) => ApiException.BadParam(name, "expected a name or a list of names");

        /// <summary>Roll-pitch-yaw (radians, applied X then Y then Z like <see cref="Sandbox.WorldPose"/>) to a quaternion.</summary>
        public static Quat FromRpy(double roll, double pitch, double yaw) =>
            Mechanics.Quat.FromAxisAngle(Vec3.UnitZ, yaw) * Mechanics.Quat.FromAxisAngle(Vec3.UnitY, pitch) * Mechanics.Quat.FromAxisAngle(Vec3.UnitX, roll);

        /// <summary>Stable 32-bit FNV-1a hash (string.GetHashCode differs between processes).</summary>
        public static int StableHash(string s)
        {
            unchecked
            {
                uint h = 2166136261;
                foreach (char c in s)
                {
                    h ^= c;
                    h *= 16777619;
                }

                return (int)(h & 0x7FFFFFFF);
            }
        }
    }

    /// <summary>Deterministic Gaussian noise source (seeded per sensor).</summary>
    public sealed class NoiseSource
    {
        private readonly Random _random;
        private double _spare;
        private bool _hasSpare;

        public NoiseSource(int seed)
        {
            _random = new Random(seed);
        }

        /// <summary>
        /// [sensor-zaman-esit] While set, the source gives no noise and draws nothing: a sensor read through it gives the
        /// true value, and the measured readings around it keep the same sequence as without it.
        /// </summary>
        public bool Muted { get; set; }

        public double Uniform() => _random.NextDouble();

        public double Gaussian(double sigma)
        {
            if (sigma <= 0 || Muted) return 0;
            if (_hasSpare)
            {
                _hasSpare = false;
                return _spare * sigma;
            }

            double u, v, s;
            do
            {
                u = _random.NextDouble() * 2 - 1;
                v = _random.NextDouble() * 2 - 1;
                s = u * u + v * v;
            }
            while (s >= 1 || s == 0);
            double f = Math.Sqrt(-2 * Math.Log(s) / s);
            _spare = v * f;
            _hasSpare = true;
            return u * f * sigma;
        }
    }
}
