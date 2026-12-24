using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace RobotTwin.CoreSim.Design
{
    /// <summary>
    /// [deger-yazimi] The value of a part out of what is written beside it on somebody's drawing: "10 uF 50V", "4k7 1%", "0402 10k",
    /// "R47", "100NF/X7R", "104", "250V 2A", "0R". What says its unit goes before what only has a prefix, and that before a bare
    /// number at the start; ratings, tolerances and case sizes are left alone. A bare number is ohms, volts or amperes, but no farads
    /// or henries ("100" beside a capacitor may be pF, nF or µF): those are not guessed, except the three-digit code ("104": 10 and
    /// four noughts, in pF).
    /// </summary>
    public static class WrittenValue
    {
        private static readonly Regex Token = new Regex(
            @"(?<![\p{L}\p{N}.,])(?:(?<w>\d+)(?<d>[pnuµmkKMGRVAFHΩ])(?<f>\d+)|(?<n>(?:\d+(?:[.,]\d+)?|[.,]\d+)(?:[eE][-+]?\d+)?)(?:\s?(?<p>[Mm][Ee][Gg]|[pnuµmkKMGPNU]))?|(?<l>[RpnuµkM])(?<z>\d{1,3}))"
            + @"(?:\s?(?<u>Ω|[Oo][Hh][Mm][Ss]?|OHMS?|R|F|H|A|V|W|Hz))?(?<t>[FGJKMZ])?(?![\p{L}\p{N}]|\s?%|[.,]\d)", RegexOptions.CultureInvariant);

        private static readonly Regex Fraction = new Regex(@"\d+/\d+\s?W\b", RegexOptions.CultureInvariant);   // "1/4W"
        private static readonly string[] Cases = { "01005", "0201", "0402", "0603", "0805", "1206", "1210", "1812", "2010", "2512" };

        /// <summary>The value in <paramref name="unit"/> (Ω, F, H, A or V), or null when the text gives none.</summary>
        public static double? Number(string? text, string unit)
        {
            string s = Fraction.Replace(SiValue.Plain(text ?? string.Empty), " ").Trim();
            unit = SiValue.Plain(unit).Trim();
            double sign = 1;
            if (unit == "V" && s.Length > 1 && (s[0] == '-' || s[0] == '+'))
            {
                sign = s[0] == '-' ? -1 : 1;
                s = s.Substring(1).TrimStart();
            }

            if (unit == "A") s = Regex.Replace(s, @"\b[TF](?=\d)", string.Empty);   // a slow or a fast fuse
            double? best = null;
            int rank = 0;
            foreach (Match m in Token.Matches(s))
                if (Read(m, unit) is { } read && read.Rank > rank) (best, rank) = (read.Value * sign, read.Rank);
            return best;
        }

        /// <summary>The value as a part keeps it ("4k7", "10u"), or null when the text gives none.</summary>
        public static string? Text(string? text, string unit)
        {
            if (!(Number(text, unit) is { } value)) return null;
            string typed = text!.Trim();
            if (typed.All(c => !char.IsWhiteSpace(c)) && Same(typed, value)) return typed;
            string shown = SiValue.Format(value, string.Empty, 6).Replace(" ", string.Empty);
            return Same(shown, value) ? shown : value.ToString("R", CultureInfo.InvariantCulture);
        }

        private static bool Same(string text, double value) => SiValue.TryParse(text, out double read) && Math.Abs(read - value) <= 1e-12 * Math.Abs(value);

        private static (double Value, int Rank)? Read(Match m, string unit)
        {
            string digits, prefix;
            if (m.Groups["w"].Success)
            {
                digits = m.Groups["w"].Value + "." + m.Groups["f"].Value;
                prefix = m.Groups["d"].Value;
            }
            else if (m.Groups["l"].Success)
            {
                digits = "0." + m.Groups["z"].Value;
                prefix = m.Groups["l"].Value;
            }
            else
            {
                digits = m.Groups["n"].Value.Replace(',', '.');
                prefix = m.Groups["p"].Value;
            }

            string said = m.Groups["u"].Value;
            if (said.Length == 0 && "RVAFHΩ".IndexOf(prefix, StringComparison.Ordinal) is int k && prefix.Length > 0 && k >= 0) (said, prefix) = (prefix, string.Empty);   // "4R7", "3V3"
            string tolerance = m.Groups["t"].Value;
            if (said == "R" || said.StartsWith("o", StringComparison.OrdinalIgnoreCase)) said = "Ω";
            bool small = unit == "F" || unit == "H";
            if (unit == "Ω" && said == "F" && prefix.Length > 0) said = string.Empty;   // "10KF": ten kilohms within 1 %
            bool code = unit == "F" && said.Length == 0 && Regex.IsMatch(digits, @"^[1-9]\d[0-6]$")
                && (prefix is "K" or "M" || prefix.Length == 0 && (tolerance.Length > 0 || digits[2] != '0'));
            if (!code && (tolerance.Length > 0 && unit != "Ω" || said.Length > 0 && said != unit)) return null;
            if (!double.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) return null;
            if (code) return ((v - v % 10) / 10 * Math.Pow(10, v % 10) * 1e-12, 2);
            double scale = prefix switch
            {
                "" or "R" => 1,
                "p" or "P" => 1e-12,
                "n" or "N" => 1e-9,
                "u" or "U" or "µ" => 1e-6,
                "m" => 1e-3,
                "k" or "K" => 1e3,
                "M" => 1e6,
                "G" => 1e9,
                _ => 1e6   // "MEG"
            };
            if (small && scale > 1 || unit == "Ω" && scale < 1e-6) return null;   // no kilofarads, no nanohms
            if (said.Length > 0) return (v * scale, 3);
            if (prefix.Length > 0) return (v * scale, 2);
            bool bare = m.Index == 0 && !Cases.Contains(digits) && (!small || v <= 1e-3);
            return bare ? (v, 1) : ((double, int)?)null;
        }
    }
}
