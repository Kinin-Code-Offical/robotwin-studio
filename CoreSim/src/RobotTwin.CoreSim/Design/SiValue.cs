using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace RobotTwin.CoreSim.Design
{
    /// <summary>Parses and formats engineering values such as "4k7", "100nF", "2.2M", "3V3", "20mA".</summary>
    public static class SiValue
    {
        private static readonly (string Prefix, double Scale)[] Prefixes =
        {
            ("f", 1e-15), ("p", 1e-12), ("n", 1e-9), ("u", 1e-6), ("µ", 1e-6), ("m", 1e-3),
            ("k", 1e3), ("K", 1e3), ("M", 1e6), ("G", 1e9)
        };

        /// <summary>[k10-k14] A finite value only: "NaN", "∞" or "1e999" is not a value a part can have.</summary>
        public static bool TryParse(string? text, out double value)
        {
            if (TryParseAny(text, out value) && !double.IsNaN(value) && !double.IsInfinity(value)) return true;
            value = 0.0;
            return false;
        }

        /// <summary>
        /// [deger-yazimi] The text with one character for each sign that is written with several: the micro sign and the Greek mu,
        /// the ohm sign and the Greek omega, the minus sign and the hyphen, spaces that do not break.
        /// </summary>
        public static string Plain(string text) =>
            text.Replace('\u03BC', '\u00B5').Replace('\u2126', '\u03A9').Replace('\u2212', '-').Replace('\u00A0', ' ').Replace('\u202F', ' ').Replace('\u2009', ' ');

        /// <summary>The text without the spaces a number may have ("4.7 k", "10 000"), or null when it holds more than one number ("4k7 0603").</summary>
        internal static string? OneNumber(string s)
        {
            if (s.IndexOf(' ') < 0) return s;
            var grouped = Grouped.Match(s);
            string rest = s.Substring(grouped.Length);
            return Apart.IsMatch(rest) ? null : grouped.Value.Replace(" ", string.Empty) + rest.Replace(" ", string.Empty);
        }

        private static readonly Regex Grouped = new Regex(@"^[-+]?\d{1,3}(?: \d{3})+(?!\d)", RegexOptions.CultureInvariant);
        private static readonly Regex Apart = new Regex(@"[\p{L}\p{N}.,] +\d", RegexOptions.CultureInvariant);

        private static bool TryParseAny(string? text, out double value)
        {
            value = 0.0;
            if (string.IsNullOrWhiteSpace(text) || !(OneNumber(Plain(text!).Trim()) is { } s)) return false;
            s = s.Replace(',', '.');

            // Strip unit words/symbols from the end ("Ω", "ohm", "F", "H", "V", "A", "W", "Hz", "s").
            string[] units = { "ohms", "ohm", "Ω", "Hz", "F", "H", "V", "A", "W", "s", "R" };
            foreach (string unit in units)
            {
                if (s.Length > unit.Length && s.EndsWith(unit, unit[0] == 'o' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                {
                    s = s.Substring(0, s.Length - unit.Length);
                    break;
                }
            }

            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return true;
            int meg = s.IndexOf("meg", StringComparison.OrdinalIgnoreCase);   // "1MEG", as circuit files write a megohm
            if (meg > 0) s = s.Substring(0, meg) + "M" + s.Substring(meg + 3);

            foreach (var (prefix, scale) in Prefixes)
            {
                int index = s.IndexOf(prefix, StringComparison.Ordinal);
                if (index < 0) continue;
                string whole = s.Substring(0, index);
                string frac = s.Substring(index + prefix.Length);
                if (whole.Length == 0) continue;
                string combined = frac.Length > 0 ? whole + "." + frac : whole;
                if (double.TryParse(combined, NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
                {
                    value = number * scale;
                    return true;
                }
            }

            // The unit's letter used as decimal point with no prefix: "3V3", "4R7" (a "1N4148" is no 1.4148).
            for (int i = 1; i < s.Length - 1; i++)
            {
                if ("RVAFHWΩ".IndexOf(s[i]) >= 0)
                {
                    string combined = s.Substring(0, i) + "." + s.Substring(i + 1);
                    if (double.TryParse(combined, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return true;
                }
            }

            return false;
        }

        public static double Parse(string? text, double fallback)
        {
            return TryParse(text, out double value) ? value : fallback;
        }

        /// <summary>A value with its SI prefix, its number with a point: for files, the API and scripts.</summary>
        public static string Format(double value, string unit = "", int digits = 3) => Format(value, unit, digits, CultureInfo.InvariantCulture);

        /// <summary>[deger-birim] Whether a part's value in this unit is printed beside its name with its unit ("490Hz", "40W", "220Ω").</summary>
        public static bool Printed(string unit) => unit is "Ω" or "F" or "H" or "V" or "A" or "W" or "Hz";

        /// <summary>[ondalik] The same as the screen shows it: the number with the language's own decimal separator.</summary>
        public static string Shown(double value, string unit = "", int digits = 3) => Format(value, unit, digits, CultureInfo.CurrentCulture);

        private static string Format(double value, string unit, int digits, CultureInfo culture)
        {
            if (double.IsNaN(value)) return "—";
            if (double.IsInfinity(value)) return value > 0 ? "∞" : "-∞";
            double abs = Math.Abs(value);
            // Solver residue (e.g. 1e-206 V on an undriven node) reads as zero.
            if (abs < 1e-15) return "0 " + unit;
            // levels and angles take no prefix: −0.5 dB, not −500 mdB
            if (unit.StartsWith("dB", StringComparison.Ordinal) || unit == "°" || unit == "%")
                return Math.Round(value, abs >= 100 ? 0 : abs >= 10 ? 1 : 3).ToString("0.###", culture) + " " + unit;
            (string Prefix, double Scale)[] table =
            {
                ("G", 1e9), ("M", 1e6), ("k", 1e3), ("", 1.0), ("m", 1e-3), ("µ", 1e-6), ("n", 1e-9), ("p", 1e-12)
            };

            foreach (var (prefix, scale) in table)
            {
                if (abs >= scale * 0.9995)
                {
                    double scaled = value / scale;
                    return scaled.ToString("G" + digits, culture) + " " + prefix + unit;
                }
            }

            return value.ToString("G" + digits, culture) + " " + unit;
        }
    }
}
