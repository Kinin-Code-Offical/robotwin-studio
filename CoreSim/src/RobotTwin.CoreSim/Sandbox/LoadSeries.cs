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
        /// The columns of a table of numbers (tab, ';', ',' or spaces between them, a decimal point or comma, '#' lines skipped): the
        /// first is the time, each other one a series by its heading, in SI by the unit its heading names in brackets or the line under
        /// it ("F (kN)", "t [ms]"). The time counts from its first sample. Throws a <see cref="LoadSeriesException"/> that names the line.
        /// </summary>
        public static List<LoadSeries> Read(string text, string? file = null, IEnumerable<string>? taken = null)
        {
            var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            int first = -1;
            char sep = '\0';
            for (int i = 0; i < lines.Length && first < 0; i++)
            {
                string l = lines[i].Trim('\uFEFF', ' ');
                if (l.Length == 0 || l[0] == '#') continue;
                char s = l.Contains('\t') ? '\t' : l.Contains(';') ? ';' : l.Contains(',') ? ',' : ' ';
                var f = Cells(l, s);
                if (f.Count >= 2 && f.All(c => Number(c, s, out _)))
                {
                    first = i;
                    sep = s;
                }
            }

            if (first < 0) throw new LoadSeriesException("Dosyada sayılardan oluşan iki sütun yok: ilki zaman, ötekiler değer olmalı.", "the file has no two columns of numbers: the time first, then the values");
            int columns = Cells(lines[first], sep).Count;
            var heads = new List<List<string>>();
            for (int i = 0; i < first; i++)
                if (lines[i].Trim('\uFEFF', ' ') is { Length: > 0 } l && l[0] != '#' && Cells(l, sep) is { } f && f.Count == columns) heads.Add(f);
            var names = heads.Count > 0 ? heads[heads.Count > 1 && heads[heads.Count - 1].All(h => h.Length == 0 || UnitOf(h) != null || Unit(h) != null || Time(h) != null) ? heads.Count - 2 : heads.Count - 1] : new List<string>();
            var under = heads.Count > 1 && !ReferenceEquals(names, heads[heads.Count - 1]) ? heads[heads.Count - 1] : new List<string>();

            double Scale(int c)
            {
                string? unit = c < under.Count && under[c].Length > 0 ? UnitOf(under[c]) ?? under[c] : c < names.Count ? UnitOf(names[c]) : null;
                if (c == 0 && unit == null && names.Count > 0 && System.Text.RegularExpressions.Regex.Match(names[0], @"(?:^|[_\s])(ms|us|µs|μs)$") is { Success: true } m) unit = m.Groups[1].Value;
                if (unit == null) return 1;
                if (c == 0) return Time(unit) ?? throw new LoadSeriesException($"Zaman sütununun birimi bilinmiyor: {unit}", $"the time column's unit '{unit}' is not known (s, ms, us, min)");
                return Unit(unit) ?? throw new LoadSeriesException($"'{names[c]}' sütununun birimi bilinmiyor: {unit}", $"the unit '{unit}' of the column '{names[c]}' is not known");
            }

            var scales = Enumerable.Range(0, columns).Select(Scale).ToArray();
            var all = Enumerable.Range(0, columns).Select(_ => new List<double>()).ToArray();
            for (int i = first; i < lines.Length; i++)
            {
                string l = lines[i].Trim();
                if (l.Length == 0 || l[0] == '#') continue;
                var f = Cells(l, sep);
                if (f.Count != columns) throw new LoadSeriesException($"{i + 1}. satırda {columns} yerine {f.Count} değer var.", $"line {i + 1} has {f.Count} values, not {columns}");
                for (int c = 0; c < columns; c++)
                {
                    if (!Number(f[c], sep, out double v)) throw new LoadSeriesException($"{i + 1}. satırdaki '{f[c]}' bir sayı değil.", $"'{f[c]}' on line {i + 1} is not a number");
                    all[c].Add(v * scales[c]);
                }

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
                string name = NameOf(c < names.Count ? names[c] : string.Empty, used);
                used.Add(name);
                var s = new LoadSeries(name, file, times, all[c].ToArray());
                if (s.Problem() is { } wrong) throw new LoadSeriesException(wrong.Turkish, wrong.English);
                list.Add(s);
            }

            return list;
        }

        private static List<string> Cells(string line, char sep)
        {
            var f = (sep == ' ' ? line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries) : line.Split(sep)).Select(c => c.Trim().Trim('"').Trim()).ToList();
            while (f.Count > 2 && f[f.Count - 1].Length == 0) f.RemoveAt(f.Count - 1);   // a separator at the line's end
            return f;
        }

        private static bool Number(string s, char sep, out double v)
        {
            if (sep != ',' && s.Contains(',') && !s.Contains('.')) s = s.Replace(',', '.');
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) && !double.IsInfinity(v);
        }

        /// <summary>The unit in a heading's brackets: "F (kN)", "F [kN]"; null: it names none.</summary>
        private static string? UnitOf(string head)
        {
            int open = head.LastIndexOfAny(new[] { '(', '[' }), close = head.LastIndexOfAny(new[] { ')', ']' });
            return open >= 0 && close > open + 1 ? head.Substring(open + 1, close - open - 1).Trim() : null;
        }

        private static double? Time(string unit) => unit.ToLowerInvariant() switch
        {
            "s" or "sn" or "sec" or "saniye" or "second" or "seconds" => 1, "ms" => 1e-3, "us" or "µs" or "μs" => 1e-6, "min" or "dk" or "dakika" => 60, _ => (double?)null
        };

        private static double? Unit(string unit)
        {
            string u = unit.Replace("·", string.Empty).Replace("*", string.Empty).Replace(" ", string.Empty).Replace("²", "2").Replace("^", string.Empty);
            return u switch
            {
                "N" or "Nm" or "m/s" or "rad/s" or "m/s2" or "m" or "rad" or "-" or "1" => 1,
                "kN" or "kNm" => 1e3, "MN" => 1e6, "mN" or "mNm" or "Nmm" or "mm/s" or "mm/s2" or "mm" => 1e-3, "kNmm" => 1, "cm/s" or "cm" => 1e-2, "Ncm" => 1e-2,
                "kgf" or "kg" => 9.80665, "gf" => 9.80665e-3, "lbf" or "lb" => 4.4482216152605, "kgfm" => 9.80665, "kgfcm" or "kgcm" => 9.80665e-2, "lbfft" => 1.3558179483314, "lbfin" => 0.1129848290276,
                "km/h" => 1 / 3.6, "g" => 9.80665, "rpm" or "d/dk" or "dev/dk" or "1/min" => Math.PI / 30, "°/s" or "deg/s" or "dps" => Math.PI / 180, "°" or "deg" => Math.PI / 180, "ft/s" => 0.3048, "in/s" => 0.0254,
                _ => (double?)null
            };
        }

        /// <summary>A heading as a name the functions can call: "Fx (N)" is Fx, "Kuvvet sağ" Kuvvet_sag; one the language uses already, or used twice, gets a number.</summary>
        private static string NameOf(string head, HashSet<string> used)
        {
            int open = head.IndexOfAny(new[] { '(', '[' });
            if (open > 0) head = head.Substring(0, open);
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
