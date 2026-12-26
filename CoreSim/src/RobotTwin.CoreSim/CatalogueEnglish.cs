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
            string Part(string part) => depth > 0 && Speaks(part) ? Say(part, depth - 1) : part;
            // a list of things counted ("214 kumanda raporu, 2 anahtar", "DFT · Test erişimi yok ×4"): each by itself, if every one of them is known
            var counted = message.Split(new[] { ", " }, StringSplitOptions.None).Select(x => x.Length > 0 && char.IsDigit(x[0]) ? Find(x)
                : Times.Match(x) is { Success: true } m && Find(m.Groups[1].Value) is { } named ? named + m.Groups[2].Value : null).ToArray();
            if ((counted.Length > 1 || Times.IsMatch(message)) && counted.All(x => x != null)) return string.Join(", ", counted);
            var remarks = depth > 0 ? Remarks(message) : Array.Empty<string>();
            bool remarked = remarks.Length > 1;
            if (remarked)
            {
                // [api-metin] a sentence of several remarks as the pack has it; then remarks that are sentences by themselves, each
                // said: one of the pack's that has no such mark would take all that follow it for a name
                foreach (var s in Sentences.Value)
                    if (s.Remarks && s.Fill(message, Part) is { } whole) return whole;
                var said = remarks.Select(Part).ToArray();
                if (remarks.Zip(said, (a, b) => a != b).All(changed => changed)) return string.Join(" · ", said);
            }

            foreach (var s in Sentences.Value)
                if (!(remarked && s.Remarks) && s.Fill(message, Part) is { } english) return english;
            // remarks put side by side ("R1.1 ↔ montaj deliği: 0,1 mm (en az 0,2 mm) · Üst bakır"): each by itself
            return remarked ? string.Join(" · ", remarks.Select(x => Say(x, depth - 1))) : message;
        }

        /// <summary>[api-metin] What stands side by side in a message; a mark inside brackets ("4 uyarı (DFT · Test erişimi yok ×4)") parts nothing.</summary>
        private static string[] Remarks(string message)
        {
            var parts = new List<string>();
            int from = 0, inside = 0;
            for (int i = 0; i < message.Length; i++)
            {
                if (message[i] == '(') inside++;
                else if (message[i] == ')') inside = Math.Max(0, inside - 1);
                else if (inside == 0 && string.CompareOrdinal(message, i, " · ", 0, 3) == 0)
                {
                    parts.Add(message.Substring(from, i - from));
                    from = i + 3;
                    i += 2;
                }
            }

            parts.Add(message.Substring(from));
            return parts.ToArray();
        }

        /// <summary>Whether what stands in a sentence's place is a sentence itself, to be said too, or a name, which stays.</summary>
        private static bool Speaks(string part) => part.Count(c => c == ' ') >= (part.Length > 0 && char.IsDigit(part[0]) ? 1 : 2) || Times.IsMatch(part) || Own.IsMatch(part)
            || part.IndexOf(' ') > 0 && Pcb.DrcRuleCatalog.Find(part) != null;   // a rule's name ("Kart kenarı")

        /// <summary>
        /// [api-metin] What the engine itself puts into a sentence's place ("OUT çıkışı doğrudan toprağa bağlı", "VCC viası ↔ montaj
        /// deliği"): short like a name, and none. A word somebody may have given a net or a body is not here.
        /// </summary>
        private static readonly Regex Own = new Regex(
            "^(?:toprağa|montaj deliği|yasak bölge|boydan boya|rüzgârda topluluk|(?:sol|sağ|üst|alt) duvardan|\\(hatsız\\)|(?:Üst|Alt) bakır|İç [0-9]+|.+ viası)$", RegexOptions.CultureInvariant);

        /// <summary>[api-metin] A thing and how many times it was found ("Serigrafi kenarda ×2"), alone or the last of a list.</summary>
        private static readonly Regex Times = new Regex("^(.+)( ×[0-9]+)$", RegexOptions.CultureInvariant);

        /// <summary>A sentence of the pack with places for names and numbers.</summary>
        private sealed class Sentence
        {
            private readonly string[] _parts;
            private readonly string _english, _longest;
            private Regex? _shape, _numbered;

            public Sentence(string key, string english)
            {
                _parts = key.Split(new[] { "{…}" }, StringSplitOptions.None);
                _english = english;
                _longest = _parts.OrderByDescending(x => x.Length).First();
                Letters = _parts.Sum(x => x.Count(char.IsLetter));
                Remarks = key.Contains(" · ", StringComparison.Ordinal);
            }

            public int Letters { get; }

            /// <summary>Made of remarks side by side.</summary>
            public bool Remarks { get; }

            public string? Fill(string message, Func<string, string> part)
            {
                if (!message.StartsWith(_parts[0], StringComparison.Ordinal) || !message.EndsWith(_parts[_parts.Length - 1], StringComparison.Ordinal)
                    || message.IndexOf(_longest, StringComparison.Ordinal) < 0) return null;
                var match = (_numbered ??= Shape(true)).Match(message);
                if (!match.Success) match = (_shape ??= Shape(false)).Match(message);
                if (!match.Success) return null;
                return Place.Replace(_english, m =>
                    int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int k) && k + 1 < match.Groups.Count ? part(match.Groups[k + 1].Value) : m.Value);
            }

            private static readonly Regex Place = new Regex(@"\{([0-9]+)\}", RegexOptions.CultureInvariant);

            /// <summary>[api-metin] What stands before a unit is a number: "9 V Pil 4,2 V'a düştü" is a battery of 4.2 V, not a "9" of "V Pil 4,2".</summary>
            private static readonly Regex Unit = new Regex(@"^ (?:(?:[cmµk]?m|m/s|[mµk]?V|[mµk]?A|[mk]?W|°C|[kM]?Ω|[mµ]?s|[mk]?g|m?N|[kM]?Pa|[KM]B|[kM]?Hz|lx|fps)(?!\p{L})|kez )", RegexOptions.CultureInvariant);

            /// <summary>A place takes whole words, and may be empty (a file that names no format: "dosya '' içeriyor").</summary>
            private Regex Shape(bool numbered)
            {
                var sb = new StringBuilder("^");
                for (int i = 0; i < _parts.Length; i++)
                {
                    sb.Append(Regex.Escape(_parts[i]));
                    if (i == _parts.Length - 1) break;
                    bool after = _parts[i].Length > 0 && char.IsLetter(_parts[i][_parts[i].Length - 1]), before = _parts[i + 1].Length > 0 && char.IsLetter(_parts[i + 1][0]);
                    sb.Append('(').Append(after ? @"(?!\p{L})" : string.Empty).Append(numbered && Unit.IsMatch(_parts[i + 1]) ? "[-+≈]?[0-9][-+0-9.,eE]*" : ".*?").Append(before ? @"(?<!\p{L})" : string.Empty).Append(')');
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
