using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>
    /// [urdf] The YAML robot descriptions load with xacro's <c>load_yaml</c> (joint limits, kinematics, physical and visual
    /// parameters): block mappings and sequences by indentation, flow sequences and mappings (<c>[a, b]</c>, <c>{a: 1}</c>),
    /// plain, single- and double-quoted scalars, comments, a document start. Numbers read as double, true/false as bool;
    /// xacro's own tags <c>!degrees</c> and <c>!radians</c> give radians. Mappings are
    /// <see cref="Dictionary{TKey,TValue}"/> of string to object, sequences <see cref="List{T}"/> of object.
    /// </summary>
    public static class MiniYaml
    {
        public static object? Parse(string text)
        {
            var lines = new List<(int Indent, string Text, int Number)>();
            int number = 0;
            foreach (var raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                number++;
                string line = StripComment(raw).TrimEnd();
                if (line.Trim().Length == 0 || line.Trim() == "---" || line.Trim() == "...") continue;
                int indent = line.Length - line.TrimStart(' ').Length;
                lines.Add((indent, line.Trim(), number));
            }

            int at = 0;
            return lines.Count == 0 ? null : Block(lines, ref at, lines[0].Indent);
        }

        private static string StripComment(string line)
        {
            bool single = false, dbl = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '\'' && !dbl) single = !single;
                else if (c == '"' && !single) dbl = !dbl;
                else if (c == '#' && !single && !dbl && (i == 0 || char.IsWhiteSpace(line[i - 1]))) return line.Substring(0, i);
            }

            return line;
        }

        private static object? Block(List<(int Indent, string Text, int Number)> lines, ref int at, int indent)
        {
            if (at >= lines.Count) return null;
            if (lines[at].Text.StartsWith("- ", StringComparison.Ordinal) || lines[at].Text == "-")
            {
                var list = new List<object>();
                while (at < lines.Count && lines[at].Indent == indent && (lines[at].Text.StartsWith("- ", StringComparison.Ordinal) || lines[at].Text == "-"))
                {
                    string rest = lines[at].Text.Length > 1 ? lines[at].Text.Substring(2).Trim() : string.Empty;
                    at++;
                    if (rest.Length == 0)
                    {
                        list.Add(at < lines.Count && lines[at].Indent > indent ? Block(lines, ref at, lines[at].Indent) ?? string.Empty : string.Empty);
                    }
                    else if (KeyOf(rest) is not null)
                    {
                        // "- key: value" opens a mapping whose further keys sit two deeper
                        lines.Insert(at, (indent + 2, rest, lines[at - 1].Number));
                        list.Add(Block(lines, ref at, indent + 2) ?? string.Empty);
                    }
                    else
                    {
                        list.Add(Scalar(rest));
                    }
                }

                return list;
            }

            var map = new Dictionary<string, object>(StringComparer.Ordinal);
            while (at < lines.Count && lines[at].Indent == indent)
            {
                var kv = KeyOf(lines[at].Text) ?? throw new InvalidDataException($"YAML {lines[at].Number}. satır: 'ad: değer' bekleniyor.");
                at++;
                if (kv.Value.Length > 0) map[kv.Key] = Scalar(kv.Value);
                else if (at < lines.Count && lines[at].Indent > indent) map[kv.Key] = Block(lines, ref at, lines[at].Indent) ?? string.Empty;
                else if (at < lines.Count && lines[at].Indent == indent && lines[at].Text.StartsWith("- ", StringComparison.Ordinal)) map[kv.Key] = Block(lines, ref at, indent) ?? string.Empty;
                else map[kv.Key] = string.Empty;
            }

            return map;
        }

        /// <summary>"key: value" (the key plain or quoted), or null when the line is not one.</summary>
        private static (string Key, string Value)? KeyOf(string line)
        {
            int i = 0;
            string key;
            if (line.Length > 0 && (line[0] == '"' || line[0] == '\''))
            {
                int end = line.IndexOf(line[0], 1);
                if (end < 0) return null;
                key = line.Substring(1, end - 1);
                i = end + 1;
                if (i >= line.Length || line[i] != ':') return null;
            }
            else
            {
                i = -1;
                for (int k = 0; k < line.Length; k++)
                    if (line[k] == ':' && (k + 1 == line.Length || line[k + 1] == ' ')) { i = k; break; }
                if (i <= 0 || line[0] == '[' || line[0] == '{') return null;
                key = line.Substring(0, i).Trim();
            }

            return (key, line.Substring(i + 1).Trim());
        }

        private static object Scalar(string s)
        {
            s = s.Trim();
            if (s.StartsWith("!degrees", StringComparison.Ordinal)) return ToDouble(Scalar(s.Substring(8))) * Math.PI / 180;
            if (s.StartsWith("!radians", StringComparison.Ordinal)) return ToDouble(Scalar(s.Substring(8)));
            if (s.StartsWith("[", StringComparison.Ordinal) && s.EndsWith("]", StringComparison.Ordinal)) return Split(s.Substring(1, s.Length - 2)).Select(Scalar).ToList();
            if (s.StartsWith("{", StringComparison.Ordinal) && s.EndsWith("}", StringComparison.Ordinal))
            {
                var map = new Dictionary<string, object>(StringComparer.Ordinal);
                foreach (var part in Split(s.Substring(1, s.Length - 2)))
                    if (KeyOf(part.Trim()) is { } kv) map[kv.Key] = Scalar(kv.Value);
                return map;
            }

            if (s.Length >= 2 && (s[0] == '"' && s[s.Length - 1] == '"' || s[0] == '\'' && s[s.Length - 1] == '\'')) return s.Substring(1, s.Length - 2);
            if (s == "true" || s == "True") return true;
            if (s == "false" || s == "False") return false;
            if (s == "~" || s == "null") return string.Empty;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) return d;
            return s;
        }

        private static double ToDouble(object v) => v is double d ? d : double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out double p) ? p : 0;

        /// <summary>A flow collection's items, split at the commas outside nested brackets and quotes.</summary>
        private static List<string> Split(string s)
        {
            var parts = new List<string>();
            int depth = 0, start = 0;
            bool single = false, dbl = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\'' && !dbl) single = !single;
                else if (c == '"' && !single) dbl = !dbl;
                else if (single || dbl) continue;
                else if (c == '[' || c == '{') depth++;
                else if (c == ']' || c == '}') depth--;
                else if (c == ',' && depth == 0)
                {
                    parts.Add(s.Substring(start, i - start).Trim());
                    start = i + 1;
                }
            }

            if (s.Substring(start).Trim().Length > 0) parts.Add(s.Substring(start).Trim());
            return parts;
        }
    }
}
