using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>
    /// [tablo-oku] A table of numbers as spreadsheets, loggers and scripts write it: tabs, ';', ',' or spaces between the columns; a decimal
    /// point or comma, thousands parted or not; cells in quotes or not; headings over the columns, in a comment or nowhere, their units in
    /// brackets, after them or on a line of their own. What the units mean, and what becomes of a row that cannot be read, is its reader's.
    /// </summary>
    internal sealed class NumberTable
    {
        private readonly string[] _lines;
        private readonly List<List<string>> _heads;

        private NumberTable(string[] lines, int first, char separator, int columns, List<List<string>> heads, char mark, bool percent) =>
            (_lines, First, Separator, Columns, _heads, Mark, PercentMarked) = (lines, first, separator, columns, heads, mark, percent);

        public char Separator { get; }

        /// <summary>The decimal mark its numbers show; '\0': none does.</summary>
        public char Mark { get; }

        /// <summary>The cells of its first row.</summary>
        public int Columns { get; }

        /// <summary>The first row's line, from 0.</summary>
        public int First { get; }

        /// <summary>Its headings stand on a line that '%' begins: a comment's mark in some programs, and the first heading's own in "% strain, stress".</summary>
        public bool PercentMarked { get; }

        /// <summary>
        /// Finds the table in a text: its first row is the first line of two cells or more that begins with <paramref name="numbers"/>
        /// numbers (all of them, unless said). Null: there is none.
        /// </summary>
        public static NumberTable? Read(string text, int numbers = int.MaxValue)
        {
            var lines = Lines(text);
            int first = -1, columns = 0;
            char sep = '\0';
            for (int i = 0; i < lines.Length && first < 0; i++)
            {
                string l = lines[i].Trim(' ');
                if (l.Length == 0 || Remark(l) > 0) continue;
                foreach (char s in "\t;, ")
                {
                    if (l.IndexOf(s) < 0 || Cells(l, s) is not { Count: >= 2 } f || !f.Take(numbers).All(LooksNumber) || numbers != int.MaxValue && f.Count < numbers) continue;
                    if (s == ',' && f.Any(c => LooksNumber(c) && c.IndexOf(' ') >= 0)) continue;   // "374,58 120,22": two numbers, not three with "58 120" among them
                    (first, sep, columns) = (i, s, f.Count);
                    break;
                }
            }

            if (first < 0) return null;

            // what heads the columns: the lines before them with a cell for each; those in comments when no other does
            List<(int Line, List<string> Cells)> heads = new List<(int, List<string>)>(), said = new List<(int, List<string>)>();
            for (int i = 0; i < first; i++)
            {
                string l = lines[i].Trim(' ');
                int remark = Remark(l);
                if (l.Length > remark && Headings(l.Substring(remark).Trim(' '), sep, columns) is { } h) (remark > 0 ? said : heads).Add((i, h));
            }

            while (heads.Count > 0 && heads[heads.Count - 1].Line == first - 1 && LooksNumber(heads[heads.Count - 1].Cells[0]))
            {
                first--;   // a row of the record that cannot be read, not a heading
                heads.RemoveAt(heads.Count - 1);
            }

            char mark = DecimalMark(lines.Skip(first).Take(20_000).Where(l => Remark(l.Trim()) == 0).SelectMany(l => Cells(l, sep)));
            var over = heads.Count > 0 ? heads : said;
            return new NumberTable(lines, first, sep, columns, over.Select(h => h.Cells).ToList(), mark, over.Count > 0 && lines[over[over.Count - 1].Line].TrimStart()[0] == '%');
        }

        /// <summary>The rows with their lines, counted from 1; empty lines and comments left out.</summary>
        public IEnumerable<(int Line, List<string> Cells)> Rows()
        {
            for (int i = First; i < _lines.Length; i++)
            {
                string l = _lines[i].Trim();
                if (l.Length > 0 && Remark(l) == 0) yield return (i + 1, Cells(_lines[i], Separator));
            }
        }

        public bool Number(string cell, out double v) => Number(cell, Mark, out v);

        /// <summary>
        /// Each column's name and unit, as its heading or the line of units under it says, and the heading as written; none: empty and null.
        /// <paramref name="known"/> tells whether a word is a unit of that column.
        /// </summary>
        public (string Name, string? Unit, string Written)[] Headings(Func<int, string, bool> known)
        {
            int at = _heads.Count - 1;
            var under = at >= 0 && IsUnits(_heads[at], known) ? _heads[at--] : null;
            var over = at >= 0 ? _heads[at] : null;
            return Enumerable.Range(0, Columns).Select(c =>
            {
                var (name, unit) = over == null ? (string.Empty, null) : Heading(over[c], u => known(c, u));
                return (name, under != null && under[c].Length > 0 ? Bare(under[c]) : unit, over?[c] ?? string.Empty);
            }).ToArray();
        }

        /// <summary>A text's lines, without the mark some editors set before the first.</summary>
        internal static string[] Lines(string text)
        {
            var lines = (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            if (lines[0].Length > 0 && lines[0][0] == '\uFEFF') lines[0] = lines[0].Substring(1);
            return lines;
        }

        /// <summary>A time unit's seconds; null: none of ours.</summary>
        internal static double? Seconds(string unit) => unit.ToLowerInvariant() switch
        {
            "s" or "sn" or "sec" or "saniye" or "second" or "seconds" => 1, "ms" or "msec" or "msn" => 1e-3, "us" or "µs" or "μs" or "usec" => 1e-6, "ns" => 1e-9,
            "min" or "dk" or "dakika" => 60, "h" or "hr" or "sa" or "saat" => 3600, _ => (double?)null
        };

        /// <summary>The unit a time column's name says, in seconds: "time (ms)", "t_ms", "timeMs", "ms since boot", "micros()"; null: it says none.</summary>
        internal static double? Clock(string name)
        {
            if (Heading(name.Trim(), u => Seconds(u) != null).Unit is { } unit && Seconds(unit) is { } said) return said;
            foreach (Match word in Regex.Matches(name, @"\p{L}+"))
            {
                string w = word.Value.ToLowerInvariant();
                if (w.StartsWith("millis", StringComparison.Ordinal) || w.StartsWith("milisan", StringComparison.Ordinal)) return 1e-3;
                if (w.StartsWith("micros", StringComparison.Ordinal) || w.StartsWith("mikrosan", StringComparison.Ordinal)) return 1e-6;
                if (w.Length > 1 && w != "sa" && w != "saat" && Seconds(w) is { } s) return s;
                if (Regex.Match(word.Value, @"(?:^t|[Tt]ime|[Ss]tamp|[Ee]lapsed|[Zz]aman|\p{Ll}(?=\p{Lu}))([Mmuµμn][Ss])$") is { Success: true } end) return Seconds(end.Groups[1].Value);
            }

            return null;
        }

        /// <summary>How many characters mark the line as a comment; 0: it is none.</summary>
        internal static int Remark(string line)
        {
            int n = 0;
            while (n < line.Length && (line[n] == '#' || line[n] == '%')) n++;
            if (n == 1 && line.Length > 1 && line[0] == '%' && (line[1] == ';' || line[1] == ',' || line[1] == '\t')) return 0;   // "%;MPa": the first column's unit
            return n > 0 ? n : line.StartsWith("//", StringComparison.Ordinal) ? 2 : 0;
        }

        /// <summary>A line's cells, trimmed; one in double quotes holds the separator too ("" is a quote in it).</summary>
        internal static List<string> Cells(string line, char sep)
        {
            var f = new List<string>();
            var cell = new StringBuilder();
            bool quoted = false, was = false;
            void Close()
            {
                string s = cell.ToString().Trim();
                if (sep != ' ' || was || s.Length > 0) f.Add(s);
                cell.Clear();
                was = false;
            }

            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (quoted)
                {
                    if (c != '"') cell.Append(c);
                    else if (i + 1 < line.Length && line[i + 1] == '"') cell.Append(line[i++]);
                    else quoted = false;
                }
                else if (sep == ' ' ? c == ' ' || c == '\t' : c == sep) Close();
                else if (c == '"' && !was && string.IsNullOrWhiteSpace(cell.ToString()) && line.IndexOf('"', i + 1) > 0) quoted = was = true;
                else cell.Append(c);
            }

            Close();
            while (f.Count > 2 && f[f.Count - 1].Length == 0) f.RemoveAt(f.Count - 1);   // a separator at the line's end
            return f;
        }

        /// <summary>A line's cells when it heads that many columns, else null. Between columns parted by spaces "F (kN)" is one heading, and so is "F in kN".</summary>
        internal static List<string>? Headings(string line, char sep, int columns)
        {
            var f = Cells(line, sep);
            if (sep != ' ' || f.Count <= columns) return f.Count == columns ? f : null;
            var joined = new List<string>();
            foreach (string s in f)
            {
                bool open = joined.Count > 0 && joined[joined.Count - 1] is var last && last.LastIndexOfAny(new[] { '(', '[' }) > last.LastIndexOfAny(new[] { ')', ']' });
                if (joined.Count > 0 && (open || s[0] == '(' || s[0] == '[')) joined[joined.Count - 1] += " " + s;
                else joined.Add(s);
            }

            return joined.Count == columns ? joined : null;
        }

        internal static bool LooksNumber(string s) => Number(s, '\0', out _) || Number(s, '.', out _) || Number(s, ',', out _);

        /// <summary>
        /// The table's decimal mark, by the cells that tell: "0.5", "1,234.5" and "1,234,567" have a point, "0,5" and "1.234,5" a comma.
        /// '\0': none tells ("1,234" may be either), or they contradict each other; each cell is then read by itself.
        /// </summary>
        internal static char DecimalMark(IEnumerable<string> cells)
        {
            bool point = false, comma = false;
            foreach (string s in cells)
            {
                int p = s.LastIndexOf('.'), c = s.LastIndexOf(',');
                if (p < 0 && c < 0 || !LooksNumber(s)) continue;
                char last = p > c ? '.' : ',';
                bool alone = p < 0 || c < 0;
                if (alone && Grouped(s, last))
                {
                    if (s.IndexOf(last) == s.LastIndexOf(last)) continue;
                    last = last == '.' ? ',' : '.';
                }

                if (last == '.') point = true;
                else comma = true;
            }

            return point == comma ? '\0' : point ? '.' : ',';
        }

        /// <summary>The digits before the decimals stand in threes parted by <paramref name="by"/>, the first one to three of them and no zero before them.</summary>
        private static bool Grouped(string s, char by)
        {
            int i = s.Length > 0 && (s[0] == '-' || s[0] == '+') ? 1 : 0, run = 0, parts = 0;
            if (i >= s.Length || s[i] < '1' || s[i] > '9') return false;
            for (; i < s.Length; i++)
            {
                if (s[i] >= '0' && s[i] <= '9') run++;
                else if (s[i] == by)
                {
                    if (parts++ == 0 ? run > 3 : run != 3) return false;
                    run = 0;
                }
                else return false;
            }

            return parts > 0 && run == 3;
        }

        /// <summary>A number by the table's decimal mark; without one a comma alone is the decimals', and of a point and a comma the last.</summary>
        internal static bool Number(string s, char mark, out double v)
        {
            v = 0;
            if (s.Length == 0) return false;
            if (s.IndexOfAny(new[] { ',', ' ', '\'', '\u2019', '\u00A0', '\u202F' }) >= 0 || mark == ',')
            {
                if (mark == '\0') mark = s.LastIndexOf(',') > s.LastIndexOf('.') ? ',' : '.';
                int at = s.LastIndexOf(mark), end = at >= 0 ? at : s.IndexOfAny(new[] { 'e', 'E' }) is >= 0 and var e ? e : s.Length;
                string whole = s.Substring(0, end);
                foreach (char by in " '\u2019\u00A0\u202F" + (mark == ',' ? "." : ","))
                    if (whole.IndexOf(by) >= 0)
                    {
                        if (!Grouped(whole, by)) return false;
                        whole = whole.Replace(by.ToString(), string.Empty);
                    }

                s = whole + (at >= 0 ? "." + s.Substring(at + 1) : s.Substring(end));
            }

            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) && !double.IsInfinity(v);
        }

        /// <summary>A line of units alone, under the headings or in their place: "s;kN", "[ms] [N]".</summary>
        private static bool IsUnits(List<string> cells, Func<int, string, bool> known)
        {
            for (int c = 0; c < cells.Count; c++)
                if (cells[c].Length > 0 ? !Bracketed(cells[c]) && !known(c, cells[c]) : c == 0 && cells.Count == 2) return false;
            return cells.Any(c => c.Length > 0);
        }

        private static bool Bracketed(string s) => s.Length > 2 && (s[0] == '(' && s.IndexOf(')') == s.Length - 1 || s[0] == '[' && s.IndexOf(']') == s.Length - 1);

        internal static string Bare(string s) => Bracketed(s) ? s.Substring(1, s.Length - 2).Trim() : s;

        /// <summary>
        /// A heading's name and the unit it names, or null: in brackets whatever stands there, and by itself or after '/', ',', "in", a space or '_' what
        /// is a unit ("F_max" and "x_cm", a centre of mass, name none).
        /// </summary>
        internal static (string Name, string? Unit) Heading(string head, Func<string, bool> known)
        {
            int open = head.LastIndexOfAny(new[] { '(', '[' }), close = head.LastIndexOfAny(new[] { ')', ']' });
            if (open >= 0 && close > open + 1)
            {
                string before = head.Substring(0, head.IndexOfAny(new[] { '(', '[' })), inside = head.Substring(open + 1, close - open - 1).Trim();
                return !known(inside) && Heading((before + head.Substring(close + 1)).Trim(), known) is { Unit: { } } outside ? outside : (before, inside);   // "F kN (right)"
            }

            if (head.Trim() is { Length: > 1 } whole && known(whole) && !whole.Equals("saat", StringComparison.OrdinalIgnoreCase)) return (whole, whole);   // the unit alone: "t;kN" (saat is a clock as well as an hour)
            for (int i = 1; i < head.Length - 1; i++)
                if (head[i] == '/' && head.Substring(i + 1).Trim() is var u && known(u) && !known(head.Substring(0, i).Trim())) return (head.Substring(0, i), u);
            foreach (string by in new[] { ",", " in ", " ", "_" })
            {
                int i = head.LastIndexOf(by, StringComparison.Ordinal);
                if (i <= 0 || head.Substring(i + by.Length).Trim() is not { Length: > 0 } u || !known(u)) continue;
                if (by == "_") return u.Length > 1 && u != "cm" ? (head, u) : (head, null);   // a word of its own: it keeps its name
                if (by != " " || u.Length > 1 || "%‰°℃℉".IndexOf(u[0]) >= 0) return (head.Substring(0, i), u);
            }

            return (head, null);
        }
    }
}
