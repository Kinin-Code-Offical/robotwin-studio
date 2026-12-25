using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>[api-tam-sema] One parameter of a method: its name, whether it may be left out, its default, its kind and choices.</summary>
    public sealed class ApiParam
    {
        public string Name { get; set; } = string.Empty;
        public bool Optional { get; set; }
        public string? Default { get; set; }

        /// <summary>number, integer, string, boolean, array, object, or null when it may be of more than one.</summary>
        public string? Type { get; set; }

        /// <summary>
        /// [api-tur] The kinds it may be of, one or more ("bool | [id]", "string or array"); none when its signature tells a part of them only,
        /// or nothing.
        /// </summary>
        public IReadOnlyList<string> Kinds => Type != null ? new[] { Type } : _vague ? Array.Empty<string>() : (IReadOnlyList<string>)_kinds;

        private readonly List<string> _kinds = new List<string>();
        private bool _vague;

        /// <summary>It may be of this kind too: of no one type from the second one on.</summary>
        internal void MayBe(string kind)
        {
            if (Type == null && _kinds.Count == 0) _vague = true;   // what stood before told no kind
            if (kind == Type || _kinds.Contains(kind)) return;
            if (Type != null) _kinds.Add(Type);
            _kinds.Add(kind);
            Type = null;
        }

        /// <summary>The kinds words of a signature stand for: "number", "string or array"; null for words that tell none.</summary>
        internal static List<string>? KindsOf(string words)
        {
            var kinds = words.Split(new[] { " or " }, StringSplitOptions.None).Select(x => KindOf(x.Trim())).ToList();
            return kinds.Contains(null) ? null : kinds.Select(k => k!).Distinct().ToList();
        }

        /// <summary>[api-tur] Its signature only names it: its type is the one the name usually stands for (<see cref="ApiParamKinds"/>).</summary>
        public bool Usual { get; private set; }

        /// <summary>The type its name usually stands for when nothing is told of it, and a whole number's when its default does not show it.</summary>
        internal void Settle()
        {
            if (Type == null && OneOf.Count == 0 && _kinds.Count == 0 && !_untold && ApiParamKinds.Of(Name) is { } usual) (Type, Usual) = (usual, true);
            else if (Type == "number" && Default != null && !Worded && ApiParamKinds.Of(Name) == "integer" && OneOf.Append(Default).All(x => IsNumber(x, out double v) && v == Math.Floor(v))) Type = "integer";
        }

        public List<string> OneOf { get; } = new List<string>();

        /// <summary>The other parameters it stands instead of ("path | example | world_json": one of them).</summary>
        public List<string> Instead { get; } = new List<string>();

        public string Text { get; set; } = string.Empty;

        /// <summary>
        /// [api-ic-ad] The fields of the object it is ("event?: {code?, source?}"), or of each object of its list ("[{kind, alpha}]",
        /// <see cref="Each"/>); null when its signature does not tell them all (an open end, or a map: "{&lt;column&gt;: channel}").
        /// </summary>
        public ApiMethodSchema? Fields { get; private set; }

        public bool Each { get; private set; }

        private bool _untold;

        /// <summary>One more shape its value takes, its fields read when it is an object's or a list of objects'.</summary>
        internal void Shape(string value)
        {
            string v = value.Trim();
            bool each = v.StartsWith("[", StringComparison.Ordinal);
            if (each)
            {
                int close = ApiMethodSchema.Match(v, 0);
                if (close < 0) return;
                v = v.Substring(1, close - 1).Trim();
            }

            foreach (string one in ApiMethodSchema.SplitTop(v, '|').Select(x => x.Trim()))
            {
                if (!one.StartsWith("{", StringComparison.Ordinal)) continue;
                var told = ApiMethodSchema.Parse(Name, one);
                if (told.Open || told.Params.Count == 0 || (Fields != null && Each != each)) _untold = true;
                else if (Fields == null) (Fields, Each) = (told, each);
                else
                    foreach (var x in told.Params)
                        if (Fields.Params.FirstOrDefault(y => y.Name == x.Name) is { } same) same.Join(x);
                        else Fields.Params.Add(x);
            }

            if (_untold) Fields = null;
        }

        /// <summary>The same field in another shape of its object ("{kind: force|torque, …} | {kind: bolt, …}"): the choices of both.</summary>
        private void Join(ApiParam other)
        {
            if (Type == other.Type && OneOf.Count > 0 && other.OneOf.Count > 0) OneOf.AddRange(other.OneOf.Where(x => !OneOf.Contains(x)));
            else OneOf.Clear();
            if (Kinds.Count == 0 || other.Kinds.Count == 0) (Type, _vague) = (null, true);
            else
                foreach (string kind in other.Kinds) MayBe(kind);
        }

        /// <summary>A null means something of its own ("variant?: string|null"), so it may be sent.</summary>
        public bool Nullable { get; private set; }

        /// <summary>[api-imza] Its value is told in words after a colon ("side?: top|bottom"): the words after a "|" are its choices, not names.</summary>
        internal bool Worded { get; set; }

        /// <summary>
        /// [api-imza] One more thing it may be: a value ("top"), or a kind of value ("number", "[id]", "{…}"), after which it is of
        /// no one type. The first value was its default when it was written so ("samples=1|4|16").
        /// </summary>
        internal void Choice(string value)
        {
            if (value == "null")
            {
                Nullable = true;
                return;
            }

            if (OneOf.Count == 0 && Default != null) OneOf.Add(Default);
            if (Type == null && _kinds.Count == 0 && OneOf.Count == 0 && !Worded) Type = ApiParamKinds.Of(Name);   // "a | [a]": what its name stands for, or a list
            bool literal = value.Length > 1 && value[0] == '"' && value[value.Length - 1] == '"';   // a value that is also a kind's name: "boolean"
            if (literal) value = value.Substring(1, value.Length - 2);
            if (!OneOf.Contains(value)) OneOf.Add(value);
            string? kind = literal ? "string" : value.StartsWith("[", StringComparison.Ordinal) ? "array" : value.StartsWith("{", StringComparison.Ordinal) ? "object"
                : KindOf(value) ?? (IsNumber(value, out _) ? Type is "integer" ? "integer" : "number" : "string");
            MayBe(kind);
            Shape(value);
        }

        /// <summary>The type a word of a signature stands for ("bool", "path"), or null when the word is a value itself.</summary>
        internal static string? KindOf(string word) => word switch
        {
            "number" => "number", "integer" => "integer", "bool" or "boolean" or "true" or "false" => "boolean",
            "array" => "array",
            "string" or "text" or "name" or "path" or "id" or "object" or "part" or "formula" => "string",
            _ => null
        };

        /// <summary>A number as signatures write one, "1/60" included.</summary>
        internal static bool IsNumber(string s, out double value)
        {
            var c = System.Globalization.CultureInfo.InvariantCulture;
            if (double.TryParse(s, System.Globalization.NumberStyles.Float, c, out value)) return true;
            int slash = s.IndexOf('/');
            if (slash <= 0 || !double.TryParse(s.Substring(0, slash), System.Globalization.NumberStyles.Float, c, out double a)
                || !double.TryParse(s.Substring(slash + 1), System.Globalization.NumberStyles.Float, c, out double b) || b == 0) return false;
            value = a / b;
            return true;
        }

        /// <summary>Its values when it is one of a few, as they are sent (numbers as numbers); null when it may be anything else.</summary>
        internal JsonArray? Values()
        {
            if (OneOf.Count < 2 || Type == null) return null;
            if (OneOf.Any(x => KindOf(x) != null || !x.All(ch => char.IsLetterOrDigit(ch) || ch is '_' or '-' or '+' or '.' or '/'))) return null;
            return new JsonArray(OneOf.Select(x => Type is "number" or "integer" && IsNumber(x, out double v) ? (JsonNode)v : (JsonNode)x).ToArray());
        }
    }

    /// <summary>
    /// [api-tam-sema] A method's parameters and answer read from its signature (the help text every method is added with:
    /// "{seconds=2, accuracy: fast|standard = standard, stress?: bool | [id]} → summary"), so every method has a schema, an
    /// OpenRPC entry and a check of the names it is sent from one place: a name a slip away from one of its parameters is
    /// refused with it ("acuracy" → "accuracy"), one far from all is answered with a warning.
    /// </summary>
    public sealed class ApiMethodSchema
    {
        public string Method { get; set; } = string.Empty;
        public string Help { get; set; } = string.Empty;
        public List<ApiParam> Params { get; } = new List<ApiParam>();
        public string Result { get; set; } = string.Empty;

        /// <summary>[api-ad-anlam] Its answer is a list or a bare value (a path, a number, a bool), or may be: it has no place for "warnings".</summary>
        public bool Bare => System.Text.RegularExpressions.Regex.IsMatch(Result, "^(\\[|\"|(path|number|bool|true)\\b)") || Result.Contains("} | [");

        /// <summary>The signature has an open end ("…", a spread): its parameter list is not the whole of what it takes.</summary>
        public bool Open { get; set; }

        public static ApiMethodSchema Parse(string method, string help)
        {
            var s = new ApiMethodSchema { Method = method, Help = help };
            string text = help.TrimStart();
            int arrow = text.IndexOf('→');
            s.Result = arrow >= 0 ? text.Substring(arrow + 1).Trim() : text;
            if (!text.StartsWith("{", StringComparison.Ordinal))
            {
                // "→ …" takes nothing; anything else before its arrow is not a {…} signature: not checked
                s.Open = arrow != 0;
                return s;
            }

            int close = Match(text, 0);
            if (close < 0)
            {
                s.Open = true;
                return s;
            }

            string body = text.Substring(1, close - 1);
            foreach (var piece in SplitTop(body, ','))
            {
                // "path | example": one or the other; "load & force | loads": the first two together, or the third
                var alternatives = SplitTop(piece, '|').SelectMany((a, g) => SplitTop(a, '&').Select(x => (Text: x.Trim(), Group: g))).Where(a => a.Text.Length > 0).ToList();
                var named = new List<(ApiParam Param, int Group)>();
                foreach (var (alt, group) in alternatives)
                {
                    var prev = named.Count > 0 ? named[named.Count - 1].Param : null;
                    int i = 0;
                    while (i < alt.Length && (char.IsLetterOrDigit(alt[i]) || alt[i] == '_')) i++;
                    if (i == 0 || !char.IsLetter(alt[0]))
                    {
                        // "[id]", "{…}" or "4": a choice of the previous parameter's value, not a name
                        if (prev != null) prev.Choice(Untold(alt));
                        else if (alt.StartsWith("…", StringComparison.Ordinal) || alt.StartsWith("...", StringComparison.Ordinal)) s.Open = true;
                        else if (alt.StartsWith("<", StringComparison.Ordinal)) s.Open = true;   // [api-ic-ad] a map: its keys are the caller's
                        continue;
                    }

                    string name = alt.Substring(0, i);
                    string rest = Untold(alt.Substring(i));
                    // "fast|standard = standard" after a ':' is a choice list, the words after the first not names
                    if (prev != null && IsChoice(prev, name, rest))
                    {
                        prev.Choice(rest.StartsWith(":", StringComparison.Ordinal) ? name + rest : name);
                        if (rest.StartsWith("=", StringComparison.Ordinal))
                        {
                            prev.Default = DefaultOf(rest);
                            prev.Optional = true;
                        }

                        continue;
                    }

                    var p = new ApiParam { Name = name, Text = alt };
                    if (rest.StartsWith("?", StringComparison.Ordinal))
                    {
                        p.Optional = true;
                        rest = rest.Substring(1).Trim();
                    }

                    if (rest.StartsWith("=", StringComparison.Ordinal))
                    {
                        p.Optional = true;
                        p.Default = DefaultOf(rest);
                        p.Type = ApiParam.IsNumber(p.Default, out _) ? "number" : p.Default is "true" or "false" ? "boolean" : "string";
                    }
                    else if (rest.StartsWith("[", StringComparison.Ordinal) || rest.StartsWith("{", StringComparison.Ordinal))
                    {
                        p.Type = rest[0] == '[' ? "array" : "object";
                        p.Shape(rest);
                    }
                    else if (rest.StartsWith(":", StringComparison.Ordinal))
                    {
                        string v = rest.Substring(1).Trim();
                        if (v.StartsWith("[", StringComparison.Ordinal) || v.StartsWith("{", StringComparison.Ordinal))
                        {
                            p.Type = v[0] == '[' ? "array" : "object";
                            p.Shape(v);
                        }
                        else
                        {
                            p.Worded = true;
                            int eq = v.IndexOf('=');
                            string choice = (eq > 0 ? v.Substring(0, eq) : v).Trim();
                            if (eq > 0)
                            {
                                p.Optional = true;
                                p.Default = DefaultOf(v.Substring(eq));
                            }

                            if (ApiParam.KindsOf(choice) is { } kinds)
                            {
                                p.Type = kinds[0];
                                foreach (string kind in kinds.Skip(1)) p.MayBe(kind);
                            }
                            else if (choice.StartsWith("\"", StringComparison.Ordinal)
                                     || choice.Length > 0 && choice.All(ch => char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' || ch == '+'))   // a quoted one is an example, not one of a list
                            {
                                p.OneOf.Add(choice);
                                p.Type = ApiParam.IsNumber(choice, out _) ? "number" : "string";
                            }
                        }
                    }
                    else if (rest.Length > 0) p.Type = "number";   // [api-tur] a unit or a range: "preload N", "exploded? 0…1"

                    named.Add((p, group));
                }

                foreach (var (p, group) in named)
                {
                    var others = named.Where(x => x.Group != group).Select(x => x.Param.Name).ToList();
                    if (others.Count == 0) continue;
                    p.Optional = true;
                    p.Instead.AddRange(others);
                }

                foreach (var (p, _) in named) p.Settle();
                s.Params.AddRange(named.Select(x => x.Param));
            }

            return s;
        }

        /// <summary>[api-imza] A piece without what is told about it: "height=240 (≤ 4096)" is height=240.</summary>
        private static string Untold(string s)
        {
            int depth = 0;
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '(' && depth == 0) return s.Substring(0, i).Trim();
                if (s[i] == '{' || s[i] == '[') depth++;
                else if (s[i] == '}' || s[i] == ']') depth--;
            }

            return s.Trim();
        }

        /// <summary>What stands after the "=": the number alone when a unit follows it ("1/60 s").</summary>
        private static string DefaultOf(string rest)
        {
            string v = rest.Substring(1).Trim();
            string first = v.Split(' ')[0];
            return ApiParam.IsNumber(first, out _) ? first : v;
        }

        /// <summary>
        /// [api-imza] A word after a "|" is the previous parameter's choice when that one's value is told in words: "a: x|y", its last
        /// with the default ("a: x|y = x", the default one of the choices), or a default in words ("a=x|y", "a=x|y:s"). Else it is
        /// another parameter's name ("fov_deg=60 | focal_mm", "path | example").
        /// </summary>
        private static bool IsChoice(ApiParam prev, string name, string rest)
        {
            if (name == "null" && rest.Length == 0) return true;   // [alet-api] "{a, b}|null": an object that null takes away
            if (rest.StartsWith("?", StringComparison.Ordinal) || rest.StartsWith("[", StringComparison.Ordinal) || rest.StartsWith("{", StringComparison.Ordinal)) return false;
            bool worded = prev.Worded || prev.OneOf.Count > 0;
            if (rest.StartsWith("=", StringComparison.Ordinal)) return worded && DefaultOf(rest) is { } d && (d == name || prev.OneOf.Contains(d));
            bool byDefault = prev.Type == "string" && prev.Default != null;
            if (rest.StartsWith(":", StringComparison.Ordinal)) return (worded || byDefault) && rest.Length > 1 && rest[1] != ' ';
            return worded || (byDefault && rest.Length == 0);
        }

        internal static int Match(string s, int open)
        {
            int depth = 0;
            for (int i = open; i < s.Length; i++)
            {
                if (s[i] == '{' || s[i] == '[' || s[i] == '(') depth++;
                else if ((s[i] == '}' || s[i] == ']' || s[i] == ')') && --depth == 0) return i;
            }

            return -1;
        }

        internal static List<string> SplitTop(string s, char sep)
        {
            var list = new List<string>();
            int depth = 0, start = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '{' || c == '[' || c == '(') depth++;
                else if (c == '}' || c == ']' || c == ')') depth--;
                else if (c == sep && depth == 0)
                {
                    list.Add(s.Substring(start, i - start));
                    start = i + 1;
                }
            }

            list.Add(s.Substring(start));
            return list.Where(x => x.Trim().Length > 0).ToList();
        }

        /// <summary>The method's params as JSON Schema (2020-12).</summary>
        public JsonObject ParamsSchema()
        {
            var props = new JsonObject();
            var required = new JsonArray();
            foreach (var p in Params)
            {
                var o = new JsonObject { ["description"] = p.Text };
                var kinds = p.Kinds.Count > 0 && p.Nullable ? p.Kinds.Append("null").ToList() : p.Kinds;
                if (kinds.Count > 0) o["type"] = kinds.Count == 1 ? (JsonNode)kinds[0] : new JsonArray(kinds.Select(k => (JsonNode)k).ToArray());
                if (p.Values() is { } values)
                {
                    if (p.Nullable) values.Add((JsonNode?)null);
                    o["enum"] = values;
                }

                if (p.Default != null)
                    o["default"] = p.Type == "boolean" ? p.Default == "true" : p.Type is "number" or "integer" && ApiParam.IsNumber(p.Default, out double number) ? number : (JsonNode)p.Default;
                if (p.Instead.Count > 0) o["x-instead-of"] = new JsonArray(p.Instead.Select(x => (JsonNode)x).ToArray());
                if (p.Fields != null)
                {
                    // its fields, without which it cannot do without: the signatures do not mark them all
                    var inner = p.Fields.ParamsSchema();
                    inner.Remove("required");
                    if (p.Each) o["items"] = inner;
                    else
                        foreach (string key in new[] { "properties", "additionalProperties" })
                            if (inner[key] is { } told) o[key] = told.DeepClone();
                }

                props[p.Name] = o;
                if (!p.Optional) required.Add(p.Name);
            }

            var schema = new JsonObject { ["type"] = "object", ["properties"] = props };
            if (required.Count > 0) schema["required"] = required;
            if (!Open) schema["additionalProperties"] = false;
            return schema;
        }
    }
}
