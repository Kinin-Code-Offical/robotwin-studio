using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace RobotTwin.CoreSim.Industrial
{
    /// <summary>
    /// [b50-kucuk-duzenleyiciler] A function block's instance is its memory: a copied TON that kept the name T1 would be the
    /// same timer called twice. A copy takes the next free name (T1 → T2), and what reads it inside the copy (T1.Q) follows.
    /// </summary>
    internal static class InstanceNames
    {
        /// <summary>The name itself when free, else the next number after it that is.</summary>
        public static string Free(string name, ICollection<string> taken)
        {
            if (!taken.Contains(name)) return name;
            int end = name.Length;
            while (end > 0 && name[end - 1] >= '0' && name[end - 1] <= '9') end--;
            string stem = name.Substring(0, end);
            int next = int.TryParse(name.Substring(end), NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n < int.MaxValue ? n + 1 : 2;
            for (; ; next++)
            {
                string free = stem + next.ToString(CultureInfo.InvariantCulture);
                if (!taken.Contains(free)) return free;
            }
        }

        /// <summary>An operand or an expression with the renamed instances under their new names (T1.Q → T2.Q).</summary>
        public static string Follow(string text, IReadOnlyDictionary<string, string> renamed) =>
            renamed.Count == 0 || text.Length == 0 ? text
                : Regex.Replace(text, @"(?<![\w.%#])[^\W\d]\w*", m => renamed.TryGetValue(m.Value, out var to) ? to : m.Value);

        /// <summary>The declarations with the variables <paramref name="used"/> reads that they lack, as <paramref name="from"/> declares them.</summary>
        public static string Declared(string declarations, string from, IEnumerable<string> used)
        {
            var known = StDeclarations.Read(declarations);
            var names = new HashSet<string>(StDeclarations.Names(declarations), StringComparer.OrdinalIgnoreCase);
            var read = new HashSet<string>(used.SelectMany(t => Regex.Matches(t, @"(?<![\w.%#])[^\W\d]\w*").Cast<Match>().Select(m => m.Value)), StringComparer.OrdinalIgnoreCase);
            var missing = StDeclarations.Read(from).Where(v => read.Contains(v.Name) && names.Add(v.Name)).ToList();
            return missing.Count == 0 ? declarations : StDeclarations.Write(declarations, known.Concat(missing).ToList());
        }
    }
}
