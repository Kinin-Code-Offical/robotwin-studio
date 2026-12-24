using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>
    /// [urdf] The YAML robot descriptions load with xacro's <c>load_yaml</c> (joint limits, kinematics, physical and visual
    /// parameters), one document of it: block and flow collections nested as deep as they come and over any number of lines,
    /// plain, quoted and block (<c>|</c>, <c>&gt;</c>) text, anchors, aliases and merges (<c>&lt;&lt;: *base</c>), comments, tags. Numbers and
    /// yes/no words are those of YAML 1.1, as the tools these files are written for read them; whole numbers come as long, others as double, true/false as
    /// bool, nothing as an empty string, and xacro's own units (<c>!degrees</c>, <c>!millimeters</c> …) as radians and metres. Mappings are
    /// <see cref="Dictionary{TKey,TValue}"/> of string to object, sequences <see cref="List{T}"/> of object. What it cannot read
    /// it refuses, naming the line ([yaml]: it used to stop there and leave the rest of the file out).
    /// </summary>
    public static class MiniYaml
    {
        public static object? Parse(string text) => new Reader(text).Document();

        private sealed class Reader
        {
            private const string FlowMarks = ",[]{}";
            private readonly string _s;
            private readonly Dictionary<string, object> _anchors = new Dictionary<string, object>(StringComparer.Ordinal);
            private int _at, _lineStart, _depth;

            public Reader(string text)
            {
                _s = text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\0", string.Empty).TrimStart('\uFEFF');
                int documents = 0, start = 0;
                bool content = false;
                for (int i = 0; i < _s.Length; i = Next(i))
                {
                    int end = Next(i);
                    string line = _s.Substring(i, end - i).TrimEnd();
                    bool begins = line == "---" || line.StartsWith("--- ", StringComparison.Ordinal);
                    if (begins && content || line == "...")
                    {
                        if (_s.Substring(end).Split('\n').Any(l => l.Trim().Length > 0 && l.TrimStart()[0] != '#' && l.TrimEnd() != "..." && l.TrimEnd() != "---"))
                        {
                            _at = end;
                            throw Wrong("tek belge bekleniyor");
                        }

                        _s = _s.Substring(0, i);
                        break;
                    }

                    if (begins && documents++ == 0) start = i + 3;
                    else if (line.Length > 0 && line[0] == '%' && !content) start = end;
                    else if (line.TrimStart().Length > 0 && line.TrimStart()[0] != '#') content = true;
                }

                _at = Math.Min(start, _s.Length);
                _lineStart = _at == 0 ? 0 : _s.LastIndexOf('\n', _at - 1) + 1;
            }

            private int Next(int i)
            {
                int end = _s.IndexOf('\n', i);
                return end < 0 ? _s.Length : end + 1;
            }

            public object? Document()
            {
                Skip();
                if (End) return null;
                var all = Node(-1, false);
                Skip();
                return End ? all : throw Wrong("girinti tutmuyor");
            }

            private bool End => _at >= _s.Length;
            private int Column => _at - _lineStart;
            private char Peek(int ahead = 0) => _at + ahead < _s.Length ? _s[_at + ahead] : '\0';
            private static bool Space(char c) => c == ' ' || c == '\t';
            private static bool Blank(char c) => Space(c) || c == '\n' || c == '\0';
            private bool Dash => Peek() == '-' && Blank(Peek(1));

            private InvalidDataException Wrong(string what) => new InvalidDataException($"YAML {_s.Take(Math.Min(_at, _s.Length)).Count(c => c == '\n') + 1}. satır: {what}.");

            /// <summary>Past spaces, comments and line ends; whether a line ended.</summary>
            private bool Skip()
            {
                bool line = false;
                while (true)
                {
                    while (Space(Peek())) _at++;
                    if (Peek() == '#' && (_at == 0 || Blank(_s[_at - 1])))
                        while (!End && Peek() != '\n') _at++;
                    if (Peek() != '\n') return line;
                    _at++;
                    _lineStart = _at;
                    line = true;
                }
            }

            /// <summary>What stands after a key, after a dash or at the start: all of it further in than <paramref name="indent"/> (a list may stand right under its key).</summary>
            private object Node(int indent, bool afterKey, bool opens = false)
            {
                if (++_depth > 200) throw Wrong("çok iç içe");
                try
                {
                    bool open = !afterKey || opens, line = Skip();
                    if (Outside(line, indent, afterKey)) return string.Empty;
                    var (anchor, tag) = Properties();
                    bool below = false;
                    if (anchor != null || tag != null)
                    {
                        below = Skip();
                        if (Outside(below, indent, afterKey)) return Kept(anchor, Resolve(string.Empty, tag));
                    }

                    open |= line || below;
                    if (open && _s.IndexOf('\t', _lineStart, Column) >= 0) throw Wrong("girinti tutmuyor");
                    int column = Column;
                    char c = Peek();
                    if (Dash) return open ? Kept(anchor, Sequence(column)) : throw Wrong("'ad: değer' bekleniyor");
                    if (c == '|' || c == '>') return Kept(anchor, BlockText(indent, tag));
                    if (c == '?' && Blank(Peek(1)) || KeyAhead())
                    {
                        if (!open) throw Wrong("'ad: değer' bekleniyor");
                        if (anchor == null || below) return Kept(anchor, Mapping(column, null));
                        return Mapping(column, anchor);   // "&a name: x" on one line names the key
                    }

                    if (c == '*') return Alias();
                    if (c == '[' || c == '{') return Kept(anchor, Flow());
                    if (c == '"' || c == '\'') return Kept(anchor, Tagged(Quoted(), tag));
                    return Kept(anchor, Resolve(Plain(indent, false), tag));
                }
                finally
                {
                    _depth--;
                }
            }

            private bool Outside(bool line, int indent, bool afterKey) => End || line && Column <= indent && !(afterKey && Column == indent && Dash);

            private object Kept(string? anchor, object value)
            {
                if (anchor != null) _anchors[anchor] = value;
                return value;
            }

            private (string? Anchor, string? Tag) Properties()
            {
                string? anchor = null, tag = null;
                while (Peek() == '&' && anchor == null || Peek() == '!' && tag == null)
                {
                    bool isAnchor = Peek() == '&';
                    string name = Name();
                    if (isAnchor) anchor = name.Substring(1);
                    else tag = name;
                    while (Space(Peek())) _at++;
                }

                return (anchor, tag);
            }

            private string Name()
            {
                int from = _at;
                while (!Blank(Peek()) && FlowMarks.IndexOf(Peek()) < 0) _at++;
                return _s.Substring(from, _at - from);
            }

            private object Alias()
            {
                string name = Name().Substring(1);
                return _anchors.TryGetValue(name, out var value) ? value : throw Wrong("'" + name + "' adı verilmiş bir değer yok");
            }

            /// <summary>Whether "key:" stands here, on this line.</summary>
            private bool KeyAhead()
            {
                int i = _at;
                char c = Peek();
                if (c == '[' || c == '{') return false;
                if (c == '"' || c == '\'')
                {
                    for (i++; i < _s.Length && _s[i] != c; i++)
                    {
                        if (_s[i] == '\n') return false;
                        if (_s[i] == '\\' && c == '"') i++;
                    }

                    while (c == '\'' && i + 1 < _s.Length && _s[i + 1] == '\'')   // "it''s"
                        for (i += 2; i < _s.Length && _s[i] != c; i++)
                            if (_s[i] == '\n') return false;
                    i++;
                    while (i < _s.Length && Space(_s[i])) i++;
                    return i < _s.Length && _s[i] == ':' && (i + 1 == _s.Length || Blank(_s[i + 1]));
                }

                for (; i < _s.Length && _s[i] != '\n'; i++)
                {
                    if (_s[i] == ':' && (i + 1 == _s.Length || Blank(_s[i + 1]))) return true;
                    if (_s[i] == '#' && i > 0 && Blank(_s[i - 1])) return false;
                }

                return false;
            }

            private List<object> Sequence(int column)
            {
                var list = new List<object>();
                do
                {
                    _at++;
                    list.Add(Node(column, false));
                    Skip();
                    if (!End && Column > column) throw Wrong("girinti tutmuyor");
                }
                while (!End && Column == column && Dash);
                return list;
            }

            private Dictionary<string, object> Mapping(int column, string? keyAnchor)
            {
                var map = new Dictionary<string, object>(StringComparer.Ordinal);
                var merged = new List<object>();
                while (true)
                {
                    string key;
                    object value = string.Empty;
                    bool plain = false;
                    if (Peek() == '?' && Blank(Peek(1)))
                    {
                        _at++;
                        key = Words(Node(column, false));
                        Skip();
                        if (!End && Column == column && Peek() == ':' && Blank(Peek(1)))
                        {
                            _at++;
                            value = Node(column, true, true);
                        }
                    }
                    else
                    {
                        if (Dash || !KeyAhead()) throw Wrong("'ad: değer' bekleniyor");
                        var (anchor, _) = Properties();
                        if (Peek() == '"' || Peek() == '\'') key = Quoted();
                        else if (Peek() == '*') key = Words(Alias());
                        else
                        {
                            plain = true;
                            key = Plain(column, false);
                            if (key.Length == 0) throw Wrong("'ad: değer' bekleniyor");
                        }

                        if ((keyAnchor ?? anchor) is { } name) _anchors[name] = key;
                        while (Space(Peek())) _at++;
                        if (Peek() != ':') throw Wrong("'ad: değer' bekleniyor");
                        _at++;
                        value = Node(column, true);
                    }

                    keyAnchor = null;
                    if (plain && key == "<<") merged.Add(value);
                    else map[key] = value;
                    Skip();
                    if (End || Column < column) break;
                    if (Column > column) throw Wrong("girinti tutmuyor");
                }

                return Merged(map, merged);
            }

            /// <summary>What "&lt;&lt;" brings in, under what the mapping says itself.</summary>
            private static Dictionary<string, object> Merged(Dictionary<string, object> map, List<object> merged)
            {
                foreach (var from in merged.SelectMany(m => m is List<object> several ? several : new List<object> { m }).OfType<Dictionary<string, object>>())
                    foreach (var kv in from)
                        if (!map.ContainsKey(kv.Key)) map[kv.Key] = kv.Value;
                return map;
            }

            private object Flow()
            {
                if (++_depth > 200) throw Wrong("çok iç içe");
                bool list = Peek() == '[';
                char close = list ? ']' : '}';
                var items = new List<object>();
                var map = new Dictionary<string, object>(StringComparer.Ordinal);
                var merged = new List<object>();
                int opened = _at++;
                while (true)
                {
                    Skip();
                    if (Peek() == close) break;
                    if (Peek() == '?' && Blank(Peek(1)))
                    {
                        _at++;
                        Skip();
                    }

                    var item = FlowNode(out string key);
                    Skip();
                    bool pair = Peek() == ':';
                    object value = string.Empty;
                    if (pair)
                    {
                        _at++;
                        Skip();
                        if (Peek() != ',' && Peek() != close) value = FlowNode(out _);
                        Skip();
                    }

                    if (!list && !pair && !(item is string || item is long || item is double || item is bool)) throw Wrong("'ad: değer' bekleniyor");
                    if (!list && key == "<<") merged.Add(value);
                    else if (!list) map[key] = value;
                    else items.Add(pair ? new Dictionary<string, object>(StringComparer.Ordinal) { [key] = value } : item);
                    if (Peek() == ',') _at++;
                    else if (Peek() != close)
                    {
                        if (End) _at = opened;
                        throw Wrong("kapanmamış '" + (list ? "[" : "{") + "'");
                    }
                }

                _at++;
                _depth--;
                return list ? items : (object)Merged(map, merged);
            }

            private object FlowNode(out string words)
            {
                int from = _at;
                var (anchor, tag) = Properties();
                Skip();
                char c = Peek();
                object value;
                words = string.Empty;
                if (c == '*') value = Alias();
                else if (c == '[' || c == '{')
                {
                    value = Flow();
                    Skip();
                    if (Peek() == ':') throw Wrong("'ad: değer' bekleniyor");   // (a list or a mapping is no name)
                    return Kept(anchor, value);
                }
                else if (c == '"' || c == '\'') value = Tagged(Quoted(), tag);
                else
                {
                    words = Plain(-1, true);
                    if (_at == from) throw Wrong(End ? "kapanmamış ayraç" : "'" + Peek() + "' beklenmiyordu");
                    return Kept(anchor, Resolve(words, tag));
                }

                if (value is string || value is long || value is double || value is bool) words = Words(value);
                return Kept(anchor, value);
            }

            /// <summary>Text without quotes: to a comment, ": " or (in a flow collection) one of its marks, further lines folded in.</summary>
            private string Plain(int indent, bool flow)
            {
                if ((flow ? "%@`|>" : "%@`,]}").IndexOf(Peek()) >= 0) throw Wrong("'" + Peek() + "' ile başlayan yazı tırnak içinde olmalı");
                var sb = new StringBuilder();
                while (true)
                {
                    int from = _at, end = _at;
                    for (char c = Peek(); !End && c != '\n'; c = Peek())
                    {
                        if (c == '#' && _at > 0 && Blank(_s[_at - 1])) break;
                        if (c == ':' && (Blank(Peek(1)) || flow && FlowMarks.IndexOf(Peek(1)) >= 0)) break;
                        if (flow && FlowMarks.IndexOf(c) >= 0) break;
                        _at++;
                        if (!Space(c)) end = _at;
                    }

                    sb.Append(_s, from, end - from);
                    if (End || Peek() != '\n') return sb.ToString();
                    var (at, lineStart) = (_at, _lineStart);
                    int breaks = Breaks();
                    if (End || Peek() == '#' || (flow ? FlowMarks.IndexOf(Peek()) >= 0 : Column <= indent))
                    {
                        (_at, _lineStart) = (at, lineStart);
                        return sb.ToString();
                    }

                    sb.Append(breaks == 1 ? " " : new string('\n', breaks - 1));
                }
            }

            /// <summary>Past line ends and the space around them; how many lines ended.</summary>
            private int Breaks()
            {
                int breaks = 0;
                while (true)
                {
                    while (Space(Peek())) _at++;
                    if (Peek() != '\n') return breaks;
                    breaks++;
                    _at++;
                    _lineStart = _at;
                }
            }

            private string Quoted()
            {
                int opened = _at;
                char quote = Peek();
                var sb = new StringBuilder();
                int kept = 0;   // (space before a line's end goes, one written with a backslash stays)
                _at++;
                while (true)
                {
                    char c = Peek();
                    if (End)
                    {
                        _at = opened;
                        throw Wrong("kapanmamış tırnak");
                    }

                    if (c == quote && !(quote == '\'' && Peek(1) == '\'')) break;
                    if (c == '\n')
                    {
                        sb.Length = Math.Max(kept, sb.ToString().TrimEnd(' ', '\t').Length);
                        int breaks = Breaks();
                        sb.Append(breaks == 1 ? " " : new string('\n', breaks - 1));
                        kept = sb.Length;
                        continue;
                    }

                    _at++;
                    if (c == '\'' && quote == '\'') _at++;
                    if (c != '\\' || quote == '\'')
                    {
                        sb.Append(c);
                        continue;
                    }

                    if (Peek() == '\n')
                    {
                        sb.Append('\n', Breaks() - 1);
                    }
                    else
                    {
                        Escape(sb);
                    }

                    kept = sb.Length;
                }

                _at++;
                return sb.ToString();
            }

            private void Escape(StringBuilder sb)
            {
                char c = Peek();
                _at++;
                int digits = c == 'x' ? 2 : c == 'u' ? 4 : c == 'U' ? 8 : 0;
                if (digits > 0)
                {
                    if (_at + digits > _s.Length || !int.TryParse(_s.Substring(_at, digits), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int code) || code < 0 || code > 0x10FFFF)
                        throw Wrong("bilinmeyen kaçış '\\" + c + "'");
                    _at += digits;
                    if (code >= 0xD800 && code < 0xE000 || code < 0x10000) sb.Append((char)code);
                    else sb.Append(char.ConvertFromUtf32(code));
                    return;
                }

                const string from = "0abtnvfre \"/\\N_LP\t'", to = "\0\a\b\t\n\v\f\r\u001B \"/\\\u0085\u00A0\u2028\u2029\t'";
                int k = from.IndexOf(c);
                sb.Append(k >= 0 ? to[k] : throw Wrong("bilinmeyen kaçış '\\" + c + "'"));
            }

            /// <summary>"|" text as it stands, "&gt;" text folded; "-" ends it without a line end, "+" keeps the empty lines after it.</summary>
            private object BlockText(int parent, string? tag)
            {
                bool folded = Peek() == '>';
                char chomp = ' ';
                int indent = 0;
                for (_at++; !Blank(Peek()); _at++)
                {
                    if (Peek() == '-' || Peek() == '+') chomp = Peek();
                    else if (Peek() >= '1' && Peek() <= '9') indent = Math.Max(parent, 0) + Peek() - '0';
                    else throw Wrong("'ad: değer' bekleniyor");
                }

                while (!End && Peek() != '\n') _at++;   // (a comment)
                var lines = new List<string>();
                int from = Math.Min(_at + 1, _s.Length), stop = from, content = 0;
                for (int i = from; i < _s.Length; i = Next(i))
                {
                    string line = _s.Substring(i, Next(i) - i).TrimEnd('\n');
                    int lead = line.Length - line.TrimStart(' ').Length;
                    if (lead == line.Length && (indent == 0 || lead <= indent))
                    {
                        lines.Add(string.Empty);
                        continue;
                    }

                    if (indent == 0) indent = Math.Max(lead, Math.Max(parent + 1, 1) > lead ? Math.Max(parent, -1) + 1 : lead);
                    if (lead < indent) break;
                    lines.Add(line.Substring(indent));
                    content = lines.Count;
                    stop = Next(i);
                }

                bool ended = content > 0 && _s[stop - 1] == '\n';
                _at = content > 0 ? stop : _at;
                _lineStart = content > 0 && ended ? stop : _s.LastIndexOf('\n', Math.Max(0, _at - 1)) + 1;
                var sb = new StringBuilder();
                for (int i = 0; i < content; i++)
                {
                    sb.Append(lines[i]);
                    if (i + 1 == content) break;
                    // two lines of prose become one; what stands further in, and the lines beside it, stay as they are
                    int next = i + 1;
                    while (lines[next].Length == 0 && next + 1 < content) next++;
                    bool prose = folded && lines[i].Length > 0 && !Space(lines[i][0]) && !Space(lines[next][0]);
                    if (!prose) sb.Append('\n');
                    else if (next == i + 1) sb.Append(' ');
                }

                if (content > 0 && chomp != '-' && ended) sb.Append('\n');
                if (chomp == '+') sb.Append('\n', lines.Count - content);
                return Tagged(sb.ToString(), tag);
            }

            private string Words(object value) => value switch
            {
                string s => s,
                bool b => b ? "true" : "false",
                List<object> or Dictionary<string, object> => throw Wrong("'ad: değer' bekleniyor"),
                _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
            };

            /// <summary>Quoted or block text: text, unless its tag says what it is (<c>!!float "1.5"</c>).</summary>
            private static object Tagged(string s, string? tag) => tag is "!!int" or "!!float" or "!!bool" or "!!null" || Unit(tag) != null ? Resolve(s.Trim(), tag) : s;

            private static object Resolve(string s, string? tag)
            {
                if (tag == "!!str" || tag == "!") return s;
                if (Unit(tag) is { } unit) return Measure(s) * unit;
                switch (s)
                {
                    case "" or "~" or "null" or "Null" or "NULL": return string.Empty;
                    case "true" or "True" or "TRUE" or "yes" or "Yes" or "YES" or "on" or "On" or "ON": return true;
                    case "false" or "False" or "FALSE" or "no" or "No" or "NO" or "off" or "Off" or "OFF": return false;
                    default: return !(Number(s) is { } d) ? s : tag != "!!float" && Math.Abs(d) < 1L << 53 && Counts(s) ? (long)d : (object)d;
                }
            }

            /// <summary>Whether a number is written as a whole one: 3 and 0x1F, not 3.0 or 1e3.</summary>
            private static bool Counts(string s) => Whole.IsMatch(s) || s.IndexOfAny(new[] { '.', 'e', 'E' }) < 0;

            /// <summary>xacro's units, in radians and metres.</summary>
            private static double? Unit(string? tag) => tag switch
            {
                "!radians" or "!meters" => 1,
                "!degrees" => Math.PI / 180,
                "!millimeters" => 0.001,
                "!foot" => 0.3048,
                "!inches" => 0.0254,
                _ => (double?)null
            };

            /// <summary>A number with a unit; xacro lets it be an expression (<c>!degrees 180 / 4</c>).</summary>
            private static double Measure(string s) => PythonExpression.Evaluate(s, new PythonExpression.Names()) switch
            {
                double d => d,
                long n => n,
                string t when PythonExpression.Real(t) is { } r => r,
                _ => throw new InvalidDataException($"xacro: '{s}' bir sayı değil.")
            };

            private static readonly Regex Decimal = new Regex(@"^[-+]?(\d[\d_]*(\.[\d_]*)?|\.\d[\d_]*)([eE][-+]?\d+)?$", RegexOptions.CultureInvariant);
            private static readonly Regex Whole = new Regex(@"^[-+]?0(x[0-9a-fA-F_]+|b[01_]+|[0-7_]+)$", RegexOptions.CultureInvariant);
            private static readonly Regex Sixty = new Regex(@"^[-+]?\d[\d_]*(:[0-5]?\d)+(\.[\d_]*)?$", RegexOptions.CultureInvariant);

            private static double? Number(string s)
            {
                if (s.Length == 0 || char.IsLetter(s[0])) return null;
                double sign = s[0] == '-' ? -1 : 1;
                string bare = s.TrimStart('-', '+').Replace("_", string.Empty);
                if (Whole.IsMatch(s) && bare.Length > 1)
                {
                    int radix = bare[1] == 'x' ? 16 : bare[1] == 'b' ? 2 : 8;
                    return sign * bare.Skip(radix == 8 ? 1 : 2).Aggregate(0.0, (v, c) => v * radix + Convert.ToInt32(c.ToString(), 16));
                }

                if (Decimal.IsMatch(s)) return double.TryParse(bare, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? sign * d : (double?)null;
                if (Sixty.IsMatch(s)) return sign * bare.Split(':').Aggregate(0.0, (v, part) => v * 60 + double.Parse(part, NumberStyles.Float, CultureInfo.InvariantCulture));
                if (bare is ".inf" or ".Inf" or ".INF") return sign * double.PositiveInfinity;
                return s is ".nan" or ".NaN" or ".NAN" ? double.NaN : (double?)null;
            }
        }
    }
}
