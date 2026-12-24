using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using RobotTwin.CoreSim.Sdk.Expressions;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [yuk-dizi] A measured or computed curve a load's functions read by its name: "Fx(t)" is the value at t seconds, straight between two
    /// samples, nothing before the first and after the last. Two samples at one time are a jump. Never changed once made: a load that
    /// is copied shares it.
    /// </summary>
    public sealed class LoadSeries
    {
        /// <summary>The most samples one may have.</summary>
        public const int MaxSamples = 500_000;

        [JsonConstructor]
        public LoadSeries(string name, string? file, double[] times, double[] values)
        {
            Name = name ?? string.Empty;
            File = file;
            Times = times ?? Array.Empty<double>();
            Values = values ?? Array.Empty<double>();
        }

        public string Name { get; }

        /// <summary>The file it was read from, by name alone; null: given as numbers.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? File { get; }

        /// <summary>When each sample was taken (s), never going back.</summary>
        [JsonConverter(typeof(NumbersInALine))]
        public double[] Times { get; }

        /// <summary>The samples, in the SI unit of what they are used for.</summary>
        [JsonConverter(typeof(NumbersInALine))]
        public double[] Values { get; }

        [JsonIgnore]
        public double End => Times.Length > 0 ? Times[Times.Length - 1] : 0;

        public double At(double t)
        {
            int n = Times.Length;
            if (n == 0 || !(t >= Times[0]) || t > Times[n - 1]) return 0;
            int lo = After(t);   // the first sample past t
            if (lo == n) return Values[n - 1];
            double from = Times[lo - 1], to = Times[lo];
            return Values[lo - 1] + (Values[lo] - Values[lo - 1]) * ((t - from) / (to - from));
        }

        /// <summary>The first sample later than <paramref name="t"/>; their number when none is.</summary>
        internal int After(double t)
        {
            int lo = 0, hi = Times.Length;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (Times[mid] <= t) lo = mid + 1;
                else hi = mid;
            }

            return lo;
        }

        internal static bool Same(IReadOnlyList<LoadSeries>? a, IReadOnlyList<LoadSeries>? b)
        {
            if (ReferenceEquals(a, b)) return true;
            if ((a?.Count ?? 0) != (b?.Count ?? 0)) return false;
            for (int i = 0; i < (a?.Count ?? 0); i++)
            {
                LoadSeries x = a![i], y = b![i];
                if (ReferenceEquals(x, y)) continue;
                if (x.Name != y.Name || x.File != y.File || !x.Times.AsSpan().SequenceEqual(y.Times) || !x.Values.AsSpan().SequenceEqual(y.Values)) return false;
            }

            return true;
        }

        /// <summary>What keeps it from being used, in Turkish and English; null: nothing.</summary>
        public (string Turkish, string English)? Problem()
        {
            if (!IsName(Name)) return ($"'{Name}' bir dizi adı olamaz", $"'{Name}' cannot name a series: a letter, then letters, digits and _, and no function or variable of the language");
            if (Times.Length != Values.Length) return ($"'{Name}' dizisinin zaman ve değer sayısı farklı", $"the series '{Name}' has {Times.Length} times and {Values.Length} values");
            if (Times.Length < 2) return ($"'{Name}' dizisinin en az iki örneği olmalı", $"the series '{Name}' needs two samples at least");
            if (Times.Length > MaxSamples) return ($"'{Name}' dizisi çok uzun (en çok {MaxSamples} örnek)", $"the series '{Name}' has more than {MaxSamples} samples");
            for (int i = 0; i < Times.Length; i++)
            {
                if (double.IsNaN(Times[i]) || double.IsInfinity(Times[i]) || double.IsNaN(Values[i]) || double.IsInfinity(Values[i]))
                    return ($"'{Name}' dizisinin {i + 1}. örneği sayı değil", $"sample {i + 1} of the series '{Name}' is not a number");
                if (i > 0 && Times[i] < Times[i - 1]) return ($"'{Name}' dizisinde zaman geri gidiyor ({i + 1}. örnek)", $"the series '{Name}' goes back in time at sample {i + 1}");
            }

            return End > Times[0] ? null : ($"'{Name}' dizisi bir anda geçiyor", $"the series '{Name}' takes no time");
        }

        private static bool IsName(string s)
        {
            if (s.Length == 0 || s.Length > 40 || !Letter(s[0]) || ExpressionProgram.IsTaken(s) || TimedLoad.IsVariable(s)) return false;
            foreach (char c in s)
                if (!Letter(c) && !(c >= '0' && c <= '9')) return false;
            return true;
            static bool Letter(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '_';
        }

        // ------------------------------------------------------------------ from a file

        /// <summary>
        /// The columns of a table of numbers (tab, ';', ',' or spaces between them; a decimal point or comma, thousands parted or not;
        /// cells in quotes or not): the first is the time, each other one a series by its heading, in SI by the unit its heading names
        /// ("F (kN)", "t [ms]", "F/kN", "F, kN", "F in kN", "F_kN") or the line under it. Lines that begin with '#', '%' or '//' are
        /// comments; where nothing else heads the columns, one with a word for each does. The time counts from its first sample. Throws
        /// a <see cref="LoadSeriesException"/> that names the line.
        /// </summary>
        public static List<LoadSeries> Read(string text, string? file = null, IEnumerable<string>? taken = null)
        {
            var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            if (lines[0].Length > 0 && lines[0][0] == '\uFEFF') lines[0] = lines[0].Substring(1);
            int first = -1;
            char sep = '\0';
            for (int i = 0; i < lines.Length && first < 0; i++)
            {
                string l = lines[i].Trim(' ');
                if (l.Length == 0 || Remark(l) > 0) continue;
                foreach (char s in "\t;, ")
                {
                    if (l.IndexOf(s) < 0 || Cells(l, s) is not { Count: >= 2 } f || !f.All(LooksNumber)) continue;
                    if (s == ',' && f.Any(c => c.IndexOf(' ') >= 0)) continue;   // "374,58 120,22": two numbers, not three with "58 120" among them
                    (first, sep) = (i, s);
                    break;
                }
            }

            if (first < 0) throw new LoadSeriesException("Dosyada sayılardan oluşan iki sütun yok: ilki zaman, ötekiler değer olmalı.", "the file has no two columns of numbers: the time first, then the values");
            int columns = Cells(lines[first], sep).Count;
            char mark = DecimalMark(lines.Skip(first).Take(20_000).Where(l => Remark(l.Trim()) == 0).SelectMany(l => Cells(l, sep)));

            // what heads the columns: the last line before them with a cell for each, and the units under it
            List<List<string>> heads = new List<List<string>>(), said = new List<List<string>>();
            for (int i = 0; i < first; i++)
            {
                string l = lines[i].Trim(' ');
                int remark = Remark(l);
                if (l.Length > remark && Heads(l.Substring(remark).Trim(' '), sep, columns) is { } h) (remark > 0 ? said : heads).Add(h);
            }

            if (heads.Count > 0 && LooksNumber(heads[heads.Count - 1][0]) && Cells(lines[first - 1], sep).SequenceEqual(heads[heads.Count - 1]))
                Row(first - 1);   // a row of the record, not a heading: it says what is wrong with it
            if (heads.Count == 0) heads = said;
            var under = heads.Count > 0 && IsUnits(heads[heads.Count - 1]) ? heads[heads.Count - 1] : null;
            var names = heads.Count > (under == null ? 0 : 1) ? heads[heads.Count - (under == null ? 1 : 2)].Select((h, c) => Heading(h, c == 0)).ToList() : new List<(string Name, string? Unit)>();

            double[] Row(int i)
            {
                var f = Cells(lines[i], sep);
                if (f.Count != columns) throw new LoadSeriesException($"{i + 1}. satırda {f.Count}, {first + 1}. satırda {columns} değer var.", $"line {i + 1} has {f.Count} values and line {first + 1} has {columns}");
                var row = new double[columns];
                for (int c = 0; c < columns; c++)
                    if (!Number(f[c], mark, out row[c])) throw new LoadSeriesException($"{i + 1}. satırdaki '{f[c]}' bir sayı değil.", $"'{f[c]}' on line {i + 1} is not a number");
                return row;
            }

            double Scale(int c)
            {
                string? unit = under != null && under[c].Length > 0 ? Bare(under[c]) : c < names.Count ? names[c].Unit : null;
                if (unit == null) return 1;
                if (c == 0) return Time(unit) ?? throw new LoadSeriesException($"Zaman sütununun birimi bilinmiyor: {unit}", $"the time column's unit '{unit}' is not known (s, ms, us, min, h)");
                return Unit(unit) ?? throw new LoadSeriesException($"'{names[c].Name}' sütununun birimi bilinmiyor: {unit}", $"the unit '{unit}' of the column '{names[c].Name}' is not known");
            }

            var scales = Enumerable.Range(0, columns).Select(Scale).ToArray();
            var all = Enumerable.Range(0, columns).Select(_ => new List<double>()).ToArray();
            for (int i = first; i < lines.Length; i++)
            {
                string l = lines[i].Trim();
                if (l.Length == 0 || Remark(l) > 0) continue;
                var row = Row(i);
                for (int c = 0; c < columns; c++) all[c].Add(row[c] * scales[c]);
                int n = all[0].Count;
                if (n > 1 && all[0][n - 1] < all[0][n - 2]) throw new LoadSeriesException($"Zaman {i + 1}. satırda geri gidiyor.", $"the time goes back on line {i + 1}");
                if (n > MaxSamples) throw new LoadSeriesException($"Dosya çok uzun: en çok {MaxSamples} satır.", $"the file is too long: {MaxSamples} rows at most");
            }

            double start = all[0][0];
            var times = all[0].Select(t => t - start).ToArray();
            var used = new HashSet<string>(taken ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
            var list = new List<LoadSeries>();
            for (int c = 1; c < columns; c++)
            {
                string name = NameOf(c < names.Count ? names[c].Name : string.Empty, used);
                used.Add(name);
                var s = new LoadSeries(name, file, times, all[c].ToArray());
                if (s.Problem() is { } wrong) throw new LoadSeriesException(wrong.Turkish, wrong.English);
                list.Add(s);
            }

            return list;
        }

        /// <summary>How many characters mark the line as a comment; 0: it is none.</summary>
        private static int Remark(string line)
        {
            int n = 0;
            while (n < line.Length && (line[n] == '#' || line[n] == '%')) n++;
            return n > 0 ? n : line.StartsWith("//", StringComparison.Ordinal) ? 2 : 0;
        }

        /// <summary>A line's cells, trimmed; one in double quotes holds the separator too ("" is a quote in it).</summary>
        private static List<string> Cells(string line, char sep)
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
        private static List<string>? Heads(string line, char sep, int columns)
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

        private static bool LooksNumber(string s) => Number(s, '\0', out _) || Number(s, '.', out _) || Number(s, ',', out _);

        /// <summary>
        /// The table's decimal mark, by the cells that tell: "0.5", "1,234.5" and "1,234,567" have a point, "0,5" and "1.234,5" a comma.
        /// '\0': none tells ("1,234" may be either), or they contradict each other; each cell is then read by itself.
        /// </summary>
        private static char DecimalMark(IEnumerable<string> cells)
        {
            bool point = false, comma = false;
            foreach (string s in cells)
            {
                int p = s.LastIndexOf('.'), c = s.LastIndexOf(',');
                if (p < 0 && c < 0) continue;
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
        private static bool Number(string s, char mark, out double v)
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

        /// <summary>A line of units alone, under the headings or in their place: "s;kN", "[ms] [N]"; the first is a time's.</summary>
        private static bool IsUnits(List<string> cells)
        {
            for (int c = 0; c < cells.Count; c++)
                if (cells[c].Length > 0 ? (c == 0 ? Time(Bare(cells[c])) : Unit(Bare(cells[c]))) == null && !Bracketed(cells[c]) : c == 0 && cells.Count == 2) return false;
            return cells.Any(c => c.Length > 0);
        }

        private static bool Bracketed(string s) => s.Length > 2 && (s[0] == '(' && s.IndexOf(')') == s.Length - 1 || s[0] == '[' && s.IndexOf(']') == s.Length - 1);

        private static string Bare(string s) => Bracketed(s) ? s.Substring(1, s.Length - 2).Trim() : s;

        /// <summary>
        /// A heading's name and the unit it names, or null: in brackets whatever stands there, and after '/', ',', "in", a space or '_' what
        /// is a unit ("F_max" and "x_cm", a centre of mass, name none).
        /// </summary>
        private static (string Name, string? Unit) Heading(string head, bool time)
        {
            bool Known(string s) => (time ? Time(s) : Unit(s)) != null;
            int open = head.LastIndexOfAny(new[] { '(', '[' }), close = head.LastIndexOfAny(new[] { ')', ']' });
            if (open >= 0 && close > open + 1) return (head.Substring(0, head.IndexOfAny(new[] { '(', '[' })), head.Substring(open + 1, close - open - 1).Trim());
            for (int i = 1; i < head.Length - 1; i++)
                if (head[i] == '/' && head.Substring(i + 1).Trim() is var u && Known(u) && Time(head.Substring(0, i).Trim()) == null && Unit(head.Substring(0, i).Trim()) == null) return (head.Substring(0, i), u);
            foreach (string by in new[] { ",", " in ", " ", "_" })
            {
                int i = head.LastIndexOf(by, StringComparison.Ordinal);
                if (i <= 0 || head.Substring(i + by.Length).Trim() is not { Length: > 0 } u || !Known(u)) continue;
                if (by == "_") return u.Length > 1 && u != "cm" ? (head, u) : (head, null);   // a word of its own: it keeps its name
                if (by != " " || u.Length > 1) return (head.Substring(0, i), u);
            }

            return (head, null);
        }

        private static double? Time(string unit) => unit.ToLowerInvariant() switch
        {
            "s" or "sn" or "sec" or "saniye" or "second" or "seconds" => 1, "ms" or "msec" or "msn" => 1e-3, "us" or "µs" or "μs" or "usec" => 1e-6, "ns" => 1e-9,
            "min" or "dk" or "dakika" => 60, "h" or "hr" or "sa" or "saat" => 3600, _ => (double?)null
        };

        private static double? Unit(string unit)
        {
            string u = unit.Replace("²", "2").Replace("^", string.Empty);
            foreach (string joint in new[] { "·", "⋅", "•", "*", " " }) u = u.Replace(joint, string.Empty);
            if (u.Length > 2) u = u.Replace("-", string.Empty).Replace(".", string.Empty);   // N.m, lbf-ft
            return u switch
            {
                "N" or "Nm" or "m/s" or "rad/s" or "m/s2" or "m" or "rad" or "-" or "1" => 1,
                "kN" or "kNm" => 1e3, "MN" or "MNm" => 1e6, "mN" or "mNm" or "Nmm" or "mm/s" or "mm/s2" or "mm" => 1e-3, "kNmm" => 1, "cm/s" or "cm/s2" or "cm" => 1e-2, "Ncm" => 1e-2,
                "kgf" or "kg" => 9.80665, "gf" => 9.80665e-3, "tf" => 9806.65, "lbf" or "lb" => 4.4482216152605, "kgfm" => 9.80665, "kgfcm" or "kgcm" => 9.80665e-2,
                "lbfft" or "lbft" or "ftlb" or "ftlbf" => 1.3558179483314, "lbfin" or "lbin" or "inlb" or "inlbf" => 0.1129848290276,
                "km/h" or "kmh" or "kph" => 1 / 3.6, "g" => 9.80665, "rpm" or "RPM" or "d/dk" or "dev/dk" or "1/min" or "r/min" or "rev/min" => Math.PI / 30,
                "°/s" or "deg/s" or "dps" => Math.PI / 180, "°" or "deg" => Math.PI / 180, "ft/s" => 0.3048, "in/s" => 0.0254,
                _ => (double?)null
            };
        }

        /// <summary>A heading's words as a name the functions can call: "Kuvvet sağ" is Kuvvet_sag; one the language uses already, or used twice, gets a number.</summary>
        private static string NameOf(string head, HashSet<string> used)
        {
            var s = new StringBuilder();
            foreach (char c in head.Trim().Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                char k = c == 'ı' ? 'i' : c;
                s.Append((k >= 'a' && k <= 'z') || (k >= 'A' && k <= 'Z') || (k >= '0' && k <= '9') ? k : '_');
            }

            string name = s.ToString().Trim('_');
            if (name.Length > 30) name = name.Substring(0, 30);
            bool unnamed = name.Length == 0;
            if (unnamed || (name[0] >= '0' && name[0] <= '9')) name = "f" + name;
            if (!unnamed && IsName(name) && !used.Contains(name)) return name;
            for (int i = 1; ; i++)
                if (IsName(name + i) && !used.Contains(name + i)) return name + i;
        }

        /// <summary>Numbers as one line of text, so that a long series is a line of the world's file and not a line a number.</summary>
        private sealed class NumbersInALine : JsonConverter<double[]>
        {
            public override double[] Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
            {
                if (reader.TokenType == JsonTokenType.String)
                    return reader.GetString()!.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(x => double.Parse(x, NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray();
                var list = new List<double>();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray) list.Add(reader.GetDouble());
                return list.ToArray();
            }

            public override void Write(Utf8JsonWriter writer, double[] value, JsonSerializerOptions options) =>
                writer.WriteStringValue(string.Join(" ", value.Select(x => x.ToString("R", CultureInfo.InvariantCulture))));
        }
    }

    /// <summary>[yuk-dizi] Why a table could not be read as series, in Turkish and (its message) English.</summary>
    public sealed class LoadSeriesException : FormatException
    {
        public LoadSeriesException(string turkish, string english) : base(english) => Turkish = turkish;

        public string Turkish { get; }
    }
}
