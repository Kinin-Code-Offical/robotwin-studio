using System;
using System.Collections.Generic;
using System.Globalization;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [ad-hiz] The first free one of "Servo", "Servo 2", "Servo 3"… Asking of each candidate in turn whether any object has
    /// it took the square of the number of objects for one name, and the cube for a pattern. One pass over the names marks
    /// the numbers in use, and the lowest unmarked one is the same name as before.
    /// </summary>
    internal static class FreeNames
    {
        /// <summary><paramref name="format"/>: how the number is written ("000" for ".002"), null for as it is.</summary>
        public static string First<T>(string baseName, string separator, string? format, IReadOnlyList<T> items, Func<T, string> nameOf)
        {
            string stem = baseName + separator;
            bool taken = false;
            bool[]? used = null;   // the lowest free number is at most one past the number of names, so a higher one is not kept
            for (int k = 0; k < items.Count; k++)
            {
                string? name = nameOf(items[k]);
                if (name == null) continue;
                if (string.Equals(name, baseName, StringComparison.OrdinalIgnoreCase))
                {
                    taken = true;
                    continue;
                }

                if (name.Length <= stem.Length || !IsDigit(name[stem.Length]) || !name.StartsWith(stem, StringComparison.OrdinalIgnoreCase)) continue;
                var number = name.AsSpan(stem.Length);
                if (!int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int n) || n < 2 || n > items.Count + 2) continue;
                if (format == null ? number[0] == '0' : !number.SequenceEqual(n.ToString(format, CultureInfo.InvariantCulture).AsSpan())) continue;   // "Servo 02" is another name
                (used ??= new bool[items.Count + 3])[n] = true;
            }

            if (!taken) return baseName;
            int free = 2;
            while (used != null && used[free]) free++;
            return stem + free.ToString(format, CultureInfo.InvariantCulture);
        }

        /// <summary>The number of an id with this prefix ("O7" → 7), or 0.</summary>
        public static int NumberOf(string id, string prefix) =>
            id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && int.TryParse(id.AsSpan(prefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 0;

        private static bool IsDigit(char c) => c >= '0' && c <= '9';
    }

    /// <summary>
    /// [ad-hiz] The names and the numbers in use while a pattern, a paste or a robot's copy adds many objects: read once
    /// and kept, so a thousand copies cost a thousand looks. Within it nothing is renamed or taken away.
    /// </summary>
    internal sealed class AddingNames : IDisposable
    {
        private readonly WorldDocument _world;
        private readonly HashSet<string> _names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _next = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _ids = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        public AddingNames(WorldDocument world)
        {
            _world = world;
            foreach (var o in world.Objects) _names.Add(o.Name);
        }

        public string Name(string baseName)
        {
            if (_names.Add(baseName)) return baseName;
            int i = _next.TryGetValue(baseName, out int from) ? from : 2;
            string n;
            do n = baseName + " " + (i++).ToString(CultureInfo.InvariantCulture);
            while (!_names.Add(n));
            _next[baseName] = i;
            return n;
        }

        public string Id(string prefix)
        {
            int n = (_ids.TryGetValue(prefix, out int last) ? last : _world.HighestId(prefix)) + 1;
            _ids[prefix] = n;
            return prefix + n.ToString(CultureInfo.InvariantCulture);
        }

        public void Dispose() => _world.EndAdding();
    }
}
