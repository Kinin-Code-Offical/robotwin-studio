using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Analysis.Recording
{
    /// <summary>
    /// [kanal-dili] The channels of a run in English: "Tekerlek · açısal hız x" is "Tekerlek · angular speed x". What is measured is
    /// translated, whose it is stays as it was named ("A4 kâğıt (80 g/m²)" too, though its name holds the groups' separator).
    /// The app gives its own words, in the language it is shown in (<see cref="Of(AnalysisResult, Sandbox.WorldDocument, Func{string, string}, Func{string, string})"/>).
    /// </summary>
    public sealed class ChannelEnglish
    {
        private readonly HashSet<string> _names;
        private readonly List<string> _split;
        private readonly Dictionary<string, string> _said = new Dictionary<string, string>(StringComparer.Ordinal);

        private readonly Func<string, string> _say, _name;

        public ChannelEnglish(IEnumerable<string> names, Func<string, string>? say = null, Func<string, string>? name = null)
        {
            (_say, _name) = (say ?? CatalogueEnglish.Say, name ?? (n => n));
            _names = new HashSet<string>(names.Where(n => !string.IsNullOrEmpty(n)), StringComparer.Ordinal);
            _split = _names.Where(n => n.IndexOf('/') >= 0 || n.IndexOf(" · ", StringComparison.Ordinal) >= 0).OrderByDescending(n => n.Length).ToList();
        }

        /// <summary>The names a finished run knows: its bodies' and its boards', and those of the world it ran, when that is at hand.</summary>
        public static ChannelEnglish Of(AnalysisResult r, Sandbox.WorldDocument? world = null) => Of(r, world, null, null);

        /// <summary>The same with the words of <paramref name="say"/>, and the names as <paramref name="name"/> shows them.</summary>
        public static ChannelEnglish Of(AnalysisResult r, Sandbox.WorldDocument? world, Func<string, string>? say, Func<string, string>? name) =>
            new ChannelEnglish((world?.Objects.Select(o => o.Name) ?? Enumerable.Empty<string>()).Concat(r.Bodies.Select(b => b.Name)).Concat(r.BoardNames.Values), say, name);

        public string Label(string label) => InParts(label, " · ");

        public string Group(string group) => InParts(group, "/");

        private string InParts(string text, string between)
        {
            var kept = new List<string>();
            foreach (string name in _split)
                if (text.Contains(name, StringComparison.Ordinal))
                {
                    text = text.Replace(name, "\u0001" + kept.Count + "\u0001", StringComparison.Ordinal);
                    kept.Add(name);
                }

            text = string.Join(between, text.Split(new[] { between }, StringSplitOptions.None).Select(Part));
            for (int i = 0; i < kept.Count; i++) text = text.Replace("\u0001" + i + "\u0001", _name(kept[i]), StringComparison.Ordinal);
            return text;
        }

        private string Part(string part)
        {
            if (part.Length == 0 || part[0] == '\u0001') return part;
            if (_names.Contains(part)) return _name(part);
            if (!_said.TryGetValue(part, out var english)) _said[part] = english = _say(part);
            return english;
        }
    }
}
