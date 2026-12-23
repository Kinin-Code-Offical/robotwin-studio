using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Analysis.Recording
{
    /// <summary>
    /// [kanal-dili] The channels of a run in English: "Tekerlek · açısal hız x" is "Tekerlek · angular speed x". What is measured is
    /// translated, whose it is stays as it was named ("A4 kâğıt (80 g/m²)" too, though its name holds the groups' separator).
    /// </summary>
    internal sealed class ChannelEnglish
    {
        private readonly HashSet<string> _names;
        private readonly List<string> _split;
        private readonly Dictionary<string, string> _said = new Dictionary<string, string>(StringComparer.Ordinal);

        public ChannelEnglish(IEnumerable<string> names)
        {
            _names = new HashSet<string>(names.Where(n => !string.IsNullOrEmpty(n)), StringComparer.Ordinal);
            _split = _names.Where(n => n.IndexOf('/') >= 0 || n.IndexOf(" · ", StringComparison.Ordinal) >= 0).OrderByDescending(n => n.Length).ToList();
        }

        /// <summary>The names a finished run knows: its bodies' and its boards', and those of the world it ran, when that is at hand.</summary>
        public static ChannelEnglish Of(AnalysisResult r, Sandbox.WorldDocument? world = null) =>
            new ChannelEnglish((world?.Objects.Select(o => o.Name) ?? Enumerable.Empty<string>()).Concat(r.Bodies.Select(b => b.Name)).Concat(r.BoardNames.Values));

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
            for (int i = 0; i < kept.Count; i++) text = text.Replace("\u0001" + i + "\u0001", kept[i], StringComparison.Ordinal);
            return text;
        }

        private string Part(string part)
        {
            if (part.Length == 0 || part[0] == '\u0001' || _names.Contains(part)) return part;
            if (!_said.TryGetValue(part, out var english)) _said[part] = english = CatalogueEnglish.Say(part);
            return english;
        }
    }
}
