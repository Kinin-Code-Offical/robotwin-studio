using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace RobotTwin.CoreSim.Design
{
    /// <summary>[b51-kopan-baglar] Names inside a text ("R3" in "R3.1 pini SCL hattında"): found and renamed as whole words.</summary>
    internal static class NameWords
    {
        /// <summary>The text with each name replaced by its new one, all at once (two parts that swapped names are not renamed twice).</summary>
        public static string Rename(string text, IReadOnlyDictionary<string, string> names) => Renamer(names)(text);

        /// <summary><see cref="Rename"/> for many texts and the same names.</summary>
        public static Func<string, string> Renamer(IReadOnlyDictionary<string, string> names)
        {
            if (names.Count == 0) return text => text;
            var by = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in names) by[kv.Key] = kv.Value;
            // "R3.1" the net before "R3" the part
            var any = new Regex(@"(?<!\w)(?:" + string.Join("|", by.Keys.OrderByDescending(w => w.Length).Select(Regex.Escape)) + @")(?!\w)",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            return text => any.Replace(text, m => by.TryGetValue(m.Value, out var now) ? now : m.Value);
        }

        /// <summary>Whether the text has the name as a word of its own.</summary>
        public static bool Has(string text, string name)
        {
            for (int i = text.IndexOf(name, StringComparison.OrdinalIgnoreCase); i >= 0 && name.Length > 0; i = text.IndexOf(name, i + 1, StringComparison.OrdinalIgnoreCase))
                if ((i == 0 || !IsWord(text[i - 1])) && (i + name.Length == text.Length || !IsWord(text[i + name.Length]))) return true;
            return false;
        }

        private static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_';
    }
}
