using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace RobotTwin.CoreSim.Design
{
    /// <summary>
    /// [api-parca-degeri] What a part takes for a text given for one of its settings. A setting with a list takes one of the list, one
    /// with a unit takes a quantity; anything else ("abc" for a resistance, "purple" for a mode) was kept, and the part ran with
    /// its own default instead.
    /// </summary>
    public static class PartValues
    {
        /// <summary>The text to keep, as the part reads it (its choice as the list spells it, a quantity in the setting's unit), or null when the part cannot read it.</summary>
        public static string? Read(ParameterDefinition p, string value)
        {
            string v = value.Trim();
            if (v.Length == 0) return value;
            if (p.Choices is { Length: > 0 } list)
            {
                if (list.FirstOrDefault(x => string.Equals(x, v, StringComparison.OrdinalIgnoreCase)) is { } listed) return listed;
                if (list.Length == 2 && YesNo(v) is { } yes && list.FirstOrDefault(x => YesNo(x) == yes) is { } word) return word;   // "on" for "açık"
                return list.All(IsNumber) && SiValue.TryParse(v, out _) ? value : null;   // a size between the listed ones is a size
            }

            if (Sides(p.DefaultValue) is int sides && (sides == 3 || sides == 2 && p.Unit == "mm"))   // "160x120x100", "140x60" (or "140": a square)
                return Sides(v) is int given && (given == sides || sides == 2 && given == 1) ? value.Replace(',', '.').Replace('×', 'x') : null;
            if (!IsQuantity(p) || IsBand(v)) return value;
            bool plain = SiValue.TryParse(v, out double si);
            var typed = NumberInput.Read(v, p.Unit);

            // the part reads the text without its unit's name: "20 ms" was 0.02 ms to it, "45°" and "20*2" nothing. "30m" for a
            // length in metres is thirty thousandths to it, as for a capacitance; "30 m" is thirty metres
            bool milli = p.Unit.Trim() == "m" && !v.Any(char.IsWhiteSpace);
            if (plain && (!typed.Ok || milli || Math.Abs(typed.Value - si) <= 1e-9 * Math.Abs(si))) return value;
            return typed.Ok ? typed.Value.ToString("R", CultureInfo.InvariantCulture) : null;
        }

        /// <summary>A setting that holds a quantity: it has a unit, and the value it comes with is one.</summary>
        public static bool IsQuantity(ParameterDefinition p) => p.Choices == null && p.Unit.Trim().Length > 0 && NumberInput.Read(p.DefaultValue, p.Unit).Ok;

        /// <summary>A tolerance with two sides, "-20/+80": no sum to work out.</summary>
        public static bool IsBand(string text) => Band.IsMatch(text);

        private static readonly Regex Band = new Regex(@"^\s*[-−]\s*\d+([.,]\d+)?\s*%?\s*/\s*\+\s*\d+([.,]\d+)?\s*%?\s*$", RegexOptions.CultureInvariant);

        /// <summary>How many numbers a size holds, or null when the text is none.</summary>
        private static int? Sides(string text) => Size.IsMatch(text) ? text.Split('x', '×', 'X').Length : (int?)null;

        private static readonly Regex Size = new Regex(@"^\s*\d+([.,]\d+)?(\s*[x×X]\s*\d+([.,]\d+)?){0,2}\s*$", RegexOptions.CultureInvariant);

        private static bool IsNumber(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _);

        private static bool? YesNo(string s) => s.Trim().ToLowerInvariant() switch
        {
            "true" or "yes" or "on" or "1" or "evet" or "açık" => true,
            "false" or "no" or "off" or "0" or "hayır" or "kapalı" => false,
            _ => null,
        };
    }
}
