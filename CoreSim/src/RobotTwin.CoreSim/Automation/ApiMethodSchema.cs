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

        /// <summary>number, integer, string, boolean, array, object, or null when the signature does not say.</summary>
        public string? Type { get; set; }

        public List<string> OneOf { get; } = new List<string>();

        /// <summary>The other parameters it stands instead of ("path | example | world_json": one of them).</summary>
        public List<string> Instead { get; } = new List<string>();

        public string Text { get; set; } = string.Empty;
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
            if (body.Contains('…') && !body.Contains("[") && body.Trim() == "…") s.Open = true;
            foreach (var piece in SplitTop(body, ','))
            {
                var alternatives = SplitTop(piece, '|').Select(a => a.Trim()).Where(a => a.Length > 0).ToList();
                var named = new List<ApiParam>();
                foreach (var alt in alternatives)
                {
                    int i = 0;
                    while (i < alt.Length && (char.IsLetterOrDigit(alt[i]) || alt[i] == '_')) i++;
                    if (i == 0 || !char.IsLetter(alt[0]))
                    {
                        // "[id]" or "true": a choice of the previous parameter's value, not a name
                        if (named.Count > 0 && alt.Length > 0) named[named.Count - 1].OneOf.Add(alt);
                        else if (alt.StartsWith("…", StringComparison.Ordinal) || alt.StartsWith("...", StringComparison.Ordinal)) s.Open = true;
                        continue;
                    }

                    string name = alt.Substring(0, i);
                    string rest = alt.Substring(i).Trim();
                    // "fast|standard = standard" after a ':' is a choice list, the words after the first not names
                    if (named.Count > 0 && named[named.Count - 1].OneOf.Count > 0 && !rest.StartsWith("?") && !rest.StartsWith("=") && !rest.StartsWith(":") && !rest.StartsWith("["))
                    {
                        var prev = named[named.Count - 1];
                        int eq = alt.IndexOf('=');
                        prev.OneOf.Add(eq > 0 ? alt.Substring(0, eq).Trim() : alt);
                        if (eq > 0) prev.Default = alt.Substring(eq + 1).Trim();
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
                        p.Default = rest.Substring(1).Trim();
                        p.Type = double.TryParse(p.Default, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _) ? "number"
                            : p.Default is "true" or "false" ? "boolean" : "string";
                    }
                    else if (rest.StartsWith("[", StringComparison.Ordinal)) p.Type = "array";
                    else if (rest.StartsWith(":", StringComparison.Ordinal))
                    {
                        string v = rest.Substring(1).Trim();
                        if (v.StartsWith("[", StringComparison.Ordinal)) p.Type = "array";
                        else if (v.StartsWith("{", StringComparison.Ordinal)) p.Type = "object";
                        else if (v is "bool" or "true" or "false") p.Type = "boolean";
                        else
                        {
                            int eq = v.IndexOf('=');
                            string choice = (eq > 0 ? v.Substring(0, eq) : v).Trim();
                            if (eq > 0) p.Default = v.Substring(eq + 1).Trim();
                            if (choice.Length > 0 && choice.All(ch => char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' || ch == '+'))
                            {
                                p.OneOf.Add(choice);
                                p.Type = "string";
                            }
                        }
                    }

                    named.Add(p);
                }

                if (named.Count > 1)
                    foreach (var p in named)
                    {
                        p.Optional = true;
                        p.Instead.AddRange(named.Where(x => x != p).Select(x => x.Name));
                    }

                s.Params.AddRange(named);
            }

            if (body.Contains("…") && !body.Contains("op:")) s.Open = true;
            return s;
        }

        private static int Match(string s, int open)
        {
            int depth = 0;
            for (int i = open; i < s.Length; i++)
            {
                if (s[i] == '{' || s[i] == '[' || s[i] == '(') depth++;
                else if ((s[i] == '}' || s[i] == ']' || s[i] == ')') && --depth == 0) return i;
            }

            return -1;
        }

        private static List<string> SplitTop(string s, char sep)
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
                if (p.Type != null) o["type"] = p.Type;
                if (p.OneOf.Count > 0 && p.OneOf.All(x => !x.StartsWith("[") && !x.StartsWith("{"))) o["enum"] = new JsonArray(p.OneOf.Select(x => (JsonNode)x).ToArray());
                if (p.Default != null) o["default"] = p.Default;
                if (p.Instead.Count > 0) o["x-instead-of"] = new JsonArray(p.Instead.Select(x => (JsonNode)x).ToArray());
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
