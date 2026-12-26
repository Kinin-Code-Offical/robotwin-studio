using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;

namespace RobotTwin.CoreSim
{
    /// <summary>
    /// [api-dil] The English of the texts the catalogues are written in (parts' names and categories, ready shapes, a
    /// machine's readings), out of the app's own language pack, so a program reads the same words the app shows. Read once,
    /// when first asked. A text the pack does not have has no English.
    /// </summary>
    internal static class CatalogueEnglish
    {
        private static readonly Lazy<Dictionary<string, string>> Pack = new Lazy<Dictionary<string, string>>(Read, LazyThreadSafetyMode.ExecutionAndPublication);

        private static readonly Regex Number = new Regex("[0-9]+(?:[.,][0-9]+)?", RegexOptions.CultureInvariant);

        /// <summary>The English of a text; null when the pack has none. One with numbers ("ışın 3") is its pattern's ("ışın {…}"), with the numbers.</summary>
        public static string? Find(string text)
        {
            if (Pack.Value.TryGetValue(text, out var english)) return english;
            var numbers = Number.Matches(text);
            if (numbers.Count == 0 || !Pack.Value.TryGetValue(Number.Replace(text, "{…}"), out var pattern)) return null;
            for (int i = 0; i < numbers.Count; i++) pattern = pattern.Replace("{" + i.ToString(CultureInfo.InvariantCulture) + "}", numbers[i].Value);
            return pattern;
        }

        /// <summary>[ornek-dili] The English of a whole line of a sketch, only as it is written (never by a pattern); null when the pack has none.</summary>
        public static string? Line(string line) => line.Length > 0 && Pack.Value.TryGetValue(line, out var english) ? english : null;

        /// <summary>The English of a text, or the text as it is.</summary>
        public static string Of(string text) => Find(text) ?? text;

        private static readonly Lazy<Sentence[]> Sentences = new Lazy<Sentence[]>(
            () => Pack.Value.Where(x => x.Key.Contains("{…}")).Select(x => new Sentence(x.Key, x.Value)).Where(s => s.Letters >= 4).OrderByDescending(s => s.Letters).ToArray(),
            LazyThreadSafetyMode.ExecutionAndPublication);

        /// <summary>
        /// [hata-dili] What a message says in English: its own text, or the sentence it was made of with its names and numbers
        /// ("'{…}' ekleminin üst bağlantısı '{…}' yok."), the most particular one first, as the app's pack reads it. A part that
        /// is a sentence itself (what went wrong inside) is read too; a name stays as it is. The message as it is when the pack has none.
        /// </summary>
        public static string Say(string message) => Say(message, 3);

        private static string Say(string message, int depth)
        {
            if (Find(message) is { } known) return known;
            foreach (var s in Sentences.Value)
                if (s.Fill(message, part => depth > 0 && part.Count(c => c == ' ') >= (part.Length > 0 && char.IsDigit(part[0]) ? 1 : 2) ? Say(part, depth - 1) : part) is { } english) return english;
            // remarks put side by side ("R1.1 ↔ montaj deliği: 0,1 mm (en az 0,2 mm) · Üst bakır"): each by itself
            if (depth > 0 && message.Contains(" · ", StringComparison.Ordinal))
                return string.Join(" · ", message.Split(new[] { " · " }, StringSplitOptions.None).Select(x => Say(x, depth - 1)));
            // a list of things counted ("214 kumanda raporu, 2 anahtar"): each by itself, if every one of them is known
            var counted = message.Split(new[] { ", " }, StringSplitOptions.None).Select(x => x.Length > 0 && char.IsDigit(x[0]) ? Find(x) : null).ToArray();
            return counted.Length > 1 && counted.All(x => x != null) ? string.Join(", ", counted) : message;
        }

        /// <summary>A sentence of the pack with places for names and numbers.</summary>
        private sealed class Sentence
        {
            private readonly string[] _parts;
            private readonly string _english, _longest;
            private Regex? _shape;

            public Sentence(string key, string english)
            {
                _parts = key.Split(new[] { "{…}" }, StringSplitOptions.None);
                _english = english;
                _longest = _parts.OrderByDescending(x => x.Length).First();
                Letters = _parts.Sum(x => x.Count(char.IsLetter));
            }

            public int Letters { get; }

            public string? Fill(string message, Func<string, string> part)
            {
                if (!message.StartsWith(_parts[0], StringComparison.Ordinal) || !message.EndsWith(_parts[_parts.Length - 1], StringComparison.Ordinal)
                    || message.IndexOf(_longest, StringComparison.Ordinal) < 0) return null;
                var match = (_shape ??= Shape()).Match(message);
                if (!match.Success) return null;
                return Place.Replace(_english, m =>
                    int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int k) && k + 1 < match.Groups.Count ? part(match.Groups[k + 1].Value) : m.Value);
            }

            private static readonly Regex Place = new Regex(@"\{([0-9]+)\}", RegexOptions.CultureInvariant);

            /// <summary>A place takes whole words, and may be empty (a file that names no format: "dosya '' içeriyor").</summary>
            private Regex Shape()
            {
                var sb = new StringBuilder("^");
                for (int i = 0; i < _parts.Length; i++)
                {
                    sb.Append(Regex.Escape(_parts[i]));
                    if (i == _parts.Length - 1) break;
                    bool after = _parts[i].Length > 0 && char.IsLetter(_parts[i][_parts[i].Length - 1]), before = _parts[i + 1].Length > 0 && char.IsLetter(_parts[i + 1][0]);
                    sb.Append('(').Append(after ? @"(?!\p{L})" : string.Empty).Append(".*?").Append(before ? @"(?<!\p{L})" : string.Empty).Append(')');
                }

                return new Regex(sb.Append('$').ToString(), RegexOptions.Singleline | RegexOptions.CultureInvariant);
            }
        }

        /// <summary>[not-dili] A place in a pattern's key, however it is written ("{…}", "{0}", "{part.Name}"), as the app's pack reads it (Studio, Lang.Core.cs).</summary>
        private static readonly Regex Places = new Regex(@"\{[^{}]*\}", RegexOptions.CultureInvariant);

        private static Dictionary<string, string> Read()
        {
            var pack = new Dictionary<string, string>(StringComparer.Ordinal);
            using var stream = typeof(CatalogueEnglish).Assembly.GetManifestResourceStream("lang-en.json");
            if (stream == null) return pack;
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            using var doc = JsonDocument.Parse(bytes.ToArray(), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            foreach (string section in new[] { "strings", "patterns" })
                foreach (var p in doc.RootElement.GetProperty(section).EnumerateObject())
                    if (p.Value.GetString() is { Length: > 0 } english) pack[section == "patterns" ? Places.Replace(p.Name, "{…}") : p.Name] = english;
            return pack;
        }
    }
}
