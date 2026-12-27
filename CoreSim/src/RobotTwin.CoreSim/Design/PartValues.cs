using System;
using System.Collections.Generic;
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
            if (IsCount(p)) return SiValue.TryParse(v, out _) ? value : null;
            if (!IsQuantity(p) || IsBand(v)) return value;
            bool plain = SiValue.TryParse(v, out double si);
            var typed = NumberInput.Read(v, p.Unit);

            // the part reads the text without its unit's name: "20 ms" was 0.02 ms to it, "45°" and "20*2" nothing. "30m" for a
            // length in metres is thirty thousandths to it, as for a capacitance; "30 m" is thirty metres
            bool milli = p.Unit.Trim() == "m" && !v.Any(char.IsWhiteSpace);
            if (plain && (!typed.Ok || milli || Math.Abs(typed.Value - si) <= 1e-9 * Math.Abs(si))) return value;
            return typed.Ok ? typed.Value.ToString("R", CultureInfo.InvariantCulture) : null;
        }

        /// <summary>
        /// [okunmayan-deger] What a part takes no notice of among the values given to it: one it cannot read ("47 kohmm"), and one given
        /// under a name a slip away from its own (<c>Near</c>: "resistnace"). It runs with its own default in their place.
        /// </summary>
        public static IEnumerable<(ParameterDefinition Of, string Key, string Value, bool Near)> Unread(PartDefinition part, IEnumerable<KeyValuePair<string, string>> given)
        {
            List<string>? names = null;
            foreach (var kv in given)
            {
                string key = kv.Key, value = kv.Value ?? string.Empty;
                if (part.Parameters.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)) is { } own)
                {
                    if (value != own.DefaultValue && Read(own, value) == null) yield return (own, own.Key, value, false);
                    continue;
                }

                if (Beside.Contains(key) || Sandbox.BodyParameters.IsKnown(key)) continue;
                names ??= part.Parameters.Select(p => p.Key).ToList();
                if (Automation.ApiException.Closest(key, names) is { } near) yield return (part.Parameters.First(p => p.Key == near), key, value, true);
            }
        }

        /// <summary>The same, told.</summary>
        internal static Told Say(string part, (ParameterDefinition Of, string Key, string Value, bool Near) u) => u.Near
            ? ($"{part}: '{u.Key}' adında bir ayarı yok ('{u.Of.Key}' olabilir); değeri kullanılmıyor.", $"{part}: it has no setting '{u.Key}' ('{u.Of.Key}' perhaps); its value is not used.")
            : ($"{part}: '{u.Key}' için '{u.Value}' okunamıyor; benzetim varsayılan değeri kullanıyor.", $"{part}: '{u.Value}' can't be read for '{u.Key}'; the simulation uses its default.");

        /// <summary>What a placed part keeps beside its model's settings: its looks, its pads and its program.</summary>
        private static readonly HashSet<string> Beside = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "footprint", "pinmap", "pinout", "model", "datasheet", "firmware", "program", "ladder", "fbd", "points", PartModels3D.ParameterKey };

        /// <summary>[parca-tablosu] Whether a value written for one part's main setting is one for the other's: the same part, or both measured in the same unit (a resistance is not written to a capacitor).</summary>
        public static bool ShareValue(PartDefinition a, PartDefinition b)
        {
            if (string.IsNullOrEmpty(a.ValueKey) || string.IsNullOrEmpty(b.ValueKey)) return false;
            if (a.Id == b.Id) return true;
            var (one, two) = (a.Parameters.FirstOrDefault(p => p.Key == a.ValueKey), b.Parameters.FirstOrDefault(p => p.Key == b.ValueKey));
            return one != null && two != null && IsQuantity(one) && IsQuantity(two) && one.Unit.Trim() == two.Unit.Trim();
        }

        /// <summary>A setting that holds a quantity: it has a unit, and the value it comes with is one.</summary>
        public static bool IsQuantity(ParameterDefinition p) => p.Choices == null && p.Unit.Trim().Length > 0 && NumberInput.Read(p.DefaultValue, p.Unit).Ok;

        /// <summary>[okunmayan-deger] A number without a unit (cells, turns, a gear ratio); one that is a code or a name holds any text.</summary>
        public static bool IsCount(ParameterDefinition p) => p.Choices == null && p.Unit.Trim().Length == 0 && IsNumber(p.DefaultValue) && !Codes.Contains(p.Key);

        private static readonly HashSet<string> Codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "password", "pin", "model", "value", "code", "address" };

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
