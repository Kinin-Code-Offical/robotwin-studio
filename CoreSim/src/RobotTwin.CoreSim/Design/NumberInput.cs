using System;
using System.Globalization;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Design
{
    /// <summary>Why a typed number was not taken.</summary>
    public enum NumberProblem
    {
        None,
        Empty,
        NotANumber,
        NotFinite,
        TooLarge,
        BelowMin,
        AboveMax,
        NotWhole,
        NotPositive,
        Separators
    }

    /// <summary>A typed number read, or why it was refused (and the limit it broke).</summary>
    public readonly struct NumberRead
    {
        public NumberRead(double value)
        {
            Value = value;
            Problem = NumberProblem.None;
            Limit = 0;
        }

        public NumberRead(NumberProblem problem, double limit = 0)
        {
            Value = double.NaN;
            Problem = problem;
            Limit = limit;
        }

        public double Value { get; }
        public NumberProblem Problem { get; }

        /// <summary>The bound broken (<see cref="NumberProblem.BelowMin"/>, <see cref="NumberProblem.AboveMax"/>, <see cref="NumberProblem.TooLarge"/>).</summary>
        public double Limit { get; }

        public bool Ok => Problem == NumberProblem.None;
    }

    /// <summary>
    /// [k10-k14] One reading of a typed number for every field of the app, so that no field takes a value it cannot read:
    /// <list type="bullet">
    /// <item>a number, arithmetic ("20*2", "sqrt(2)*10", <see cref="Expression"/>) or, for electrical and other SI units
    /// (<see cref="Prefixed"/>), an SI prefix ("4k7", "100n", "2.2M", "500m");</item>
    /// <item>the field's unit may be typed after it ("10 kΩ", "12 V", "45°", "80 %");</item>
    /// <item>one decimal separator: a point or a comma, both read as the decimal point ("2.5" = "2,5"); there are no
    /// thousands separators, so "1.234,5" or "1,234.5" is refused rather than guessed; function arguments are split by ";"
    /// or ", " ("max(2; 5)");</item>
    /// <item>never infinity or NaN ("∞", "1e999", "NaN"), never beyond <see cref="Largest"/> unless the field's range says
    /// so ("1e308"), never outside the field's range (it is refused with the bound, not clamped) and, in a whole-number
    /// field, never a fraction.</item>
    /// </list>
    /// </summary>
    public static class NumberInput
    {
        /// <summary>Beyond this magnitude a typed value is a typing slip, not a quantity (unless a field's range allows it).</summary>
        public const double Largest = 1e15;

        /// <summary>Units that take an SI prefix as typed ("4k7 Ω", "100 nF", "500 mbar", "2.4 GHz", "20 ms").</summary>
        public static readonly string[] Prefixed =
        {
            "Ω", "F", "H", "V", "A", "W", "Hz", "s", "N", "Pa", "J", "C", "S", "Wh", "Ah", "bar", "L", "m", "N·m", "VA", "var"
        };

        /// <summary>Reads <paramref name="text"/> for a field in <paramref name="unit"/>, within [<paramref name="min"/>, <paramref name="max"/>].</summary>
        public static NumberRead Read(string? text, string unit = "", double min = double.NegativeInfinity, double max = double.PositiveInfinity,
            bool whole = false, Func<string, double?>? lookup = null)
        {
            if (string.IsNullOrWhiteSpace(text)) return new NumberRead(NumberProblem.Empty);
            string s = Normalise(text!);
            s = StripUnit(s, unit);
            if (s.Length == 0) return new NumberRead(NumberProblem.Empty);
            if (!OneSeparator(s)) return new NumberRead(NumberProblem.Separators);
            if (LooksInfinite(s)) return new NumberRead(NumberProblem.NotFinite);
            if (!TryValue(s, unit, lookup, out double v)) return new NumberRead(NumberProblem.NotANumber);
            return Check(v, min, max, whole);
        }

        /// <summary>The range, size and whole-number checks alone, for a value read some other way (a length with its unit).</summary>
        public static NumberRead Check(double v, double min = double.NegativeInfinity, double max = double.PositiveInfinity, bool whole = false)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return new NumberRead(NumberProblem.NotFinite);
            bool rangeAllows = (!double.IsInfinity(max) && max > Largest) || (!double.IsInfinity(min) && min < -Largest);
            if (Math.Abs(v) > Largest && !rangeAllows) return new NumberRead(NumberProblem.TooLarge, v > 0 ? Largest : -Largest);
            if (v < min) return new NumberRead(NumberProblem.BelowMin, min);
            if (v > max) return new NumberRead(NumberProblem.AboveMax, max);
            if (whole && Math.Abs(v - Math.Round(v)) > 1e-9) return new NumberRead(NumberProblem.NotWhole);
            return new NumberRead(whole ? Math.Round(v) : v);
        }

        /// <summary>Whether <paramref name="unit"/> takes SI prefixes as typed.</summary>
        public static bool TakesPrefix(string unit) => Array.IndexOf(Prefixed, unit.Trim()) >= 0;

        /// <summary>The value as it was read, for the "= 1 mΩ" echo beside a field.</summary>
        public static string Echo(double v, string unit = "")
        {
            unit = unit.Trim();
            if (TakesPrefix(unit) && unit != "m") return "= " + SiValue.Format(v, unit, 4).Trim();
            return "= " + Show(v) + (unit.Length > 0 ? (unit == "°" || unit == "%" ? unit : " " + unit) : string.Empty);
        }

        /// <summary>A bound or a value as a field shows it (".", no grouping).</summary>
        public static string Show(double v) =>
            Math.Abs(v) >= 1e9 || (v != 0 && Math.Abs(v) < 1e-6) ? v.ToString("G6", CultureInfo.InvariantCulture)
            : v.ToString("0." + new string('#', v == 0 ? 6 : Math.Max(6, 5 - (int)Math.Floor(Math.Log10(Math.Abs(v))))), CultureInfo.InvariantCulture);   // (six digits of 1/30000 too, not 0.000033)

        private static string Normalise(string text) =>
            SiValue.Plain(text).Trim().Replace('\u00D7', '*').Replace('\u00F7', '/');

        private static string StripUnit(string s, string unit)
        {
            unit = unit.Trim();
            if (unit.Length > 0 && s.EndsWith(unit, StringComparison.Ordinal) && s.Length > unit.Length)
            {
                string rest = s.Substring(0, s.Length - unit.Length).TrimEnd();
                // "5 m" in a metre field is the unit; "5m" in a volt field stays a prefix ("5mV" → "5m")
                if (rest.Length > 0) s = rest;
            }
            else if (unit == "Ω")
            {
                foreach (string alt in new[] { "ohms", "ohm", "R" })
                {
                    if (s.EndsWith(alt, alt == "R" ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase) && s.Length > alt.Length && (alt != "R" || char.IsDigit(s[s.Length - 2]) || IsPrefix(s[s.Length - 2])))
                    {
                        s = s.Substring(0, s.Length - alt.Length).TrimEnd();
                        break;
                    }
                }
            }

            if (s.EndsWith("°", StringComparison.Ordinal) || s.EndsWith("%", StringComparison.Ordinal)) s = s.Substring(0, s.Length - 1).TrimEnd();
            return s;
        }

        private static bool IsPrefix(char c) => "fpnu\u00B5mkKMG".IndexOf(c) >= 0;

        /// <summary>No run of digits holds more than one separator ("1.234,5", "1,234.5", "1.2.3").</summary>
        private static bool OneSeparator(string s)
        {
            int separators = 0;
            bool inNumber = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsDigit(c))
                {
                    inNumber = true;
                    continue;
                }

                if ((c == '.' || c == ',') && inNumber && i + 1 < s.Length && char.IsDigit(s[i + 1]))
                {
                    if (++separators > 1) return false;
                    continue;
                }

                // an exponent keeps the number going ("1.5e-3"); anything else ends it
                if ((c == 'e' || c == 'E') && inNumber && i + 1 < s.Length && (char.IsDigit(s[i + 1]) || s[i + 1] == '-' || s[i + 1] == '+')) continue;
                if ((c == '-' || c == '+') && i > 0 && (s[i - 1] == 'e' || s[i - 1] == 'E') && inNumber) continue;
                inNumber = false;
                separators = 0;
            }

            return true;
        }

        private static bool LooksInfinite(string s)
        {
            string t = s.Trim().TrimStart('+', '-').Trim();
            return t == "∞" || t.Equals("inf", StringComparison.OrdinalIgnoreCase) || t.Equals("infinity", StringComparison.OrdinalIgnoreCase)
                || t.Equals("nan", StringComparison.OrdinalIgnoreCase);
        }

        private static bool TryValue(string s, string unit, Func<string, double?>? lookup, out double v)
        {
            string? plain = SiValue.OneNumber(s)?.Replace(',', '.');
            if (double.TryParse(plain, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return true;
            if (plain != null && TakesPrefix(unit) && PrefixedNumber(plain, unit.Trim(), out v)) return true;
            if (Expression.TryEvaluate(s, lookup, out v, out _)) return true;
            if (plain != null && char.IsLetter(plain[0]) && TakesPrefix(unit) && WrittenValue.Number(plain, unit) is { } led)   // "R47", "n47" (unless something is called that)
            {
                v = led;
                return true;
            }

            v = double.NaN;
            return false;
        }

        /// <summary>
        /// "4k7", "100n", "2.2M", "1MEG", "-5m": a number and one SI prefix (as the prefix or as the decimal point); in a resistance
        /// "4R7" and in a voltage "3V3" (the unit's letter as the decimal point).
        /// </summary>
        private static bool PrefixedNumber(string s, string unit, out double v)
        {
            v = double.NaN;
            if (s.Length < 2) return false;
            int meg = s.IndexOf("meg", StringComparison.OrdinalIgnoreCase);
            if (meg > 0) s = s.Substring(0, meg) + "M" + s.Substring(meg + 3);
            int k = -1;
            for (int i = 0; i < s.Length; i++)
            {
                if (char.IsLetter(s[i]))
                {
                    if (k >= 0) return false;   // one prefix only ("1k2m" is not a value)
                    k = i;
                }
            }

            char mark = unit == "Ω" ? 'R' : unit == "V" ? 'V' : '\0';
            if (k <= 0 || (!IsPrefix(s[k]) && s[k] != mark)) return false;
            string whole = s.Substring(0, k);
            string frac = s.Substring(k + 1);
            if (frac.Length > 0 && (whole.Contains(".") || !IsDigits(frac))) return false;
            if (!double.TryParse(frac.Length > 0 ? whole + "." + frac : whole, NumberStyles.Float, CultureInfo.InvariantCulture, out double n)) return false;
            double scale = s[k] switch
            {
                'f' => 1e-15,
                'p' => 1e-12,
                'n' => 1e-9,
                'u' or '\u00B5' => 1e-6,
                'm' => 1e-3,
                'k' or 'K' => 1e3,
                'M' => 1e6,
                'G' => 1e9,
                _ when s[k] == mark => 1,
                _ => double.NaN
            };
            v = n * scale;
            return !double.IsNaN(v);
        }

        private static bool IsDigits(string s)
        {
            foreach (char c in s)
            {
                if (!char.IsDigit(c)) return false;
            }

            return s.Length > 0;
        }
    }
}
