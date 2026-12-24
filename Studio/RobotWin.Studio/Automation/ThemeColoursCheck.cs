using System.Collections.Generic;
using System.Windows.Media;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Automation
{
    /// <summary>
    /// [kontrast-tam] --selftest: what is written and what is typed in can be seen in every theme with every accent
    /// (WCAG 1.4.3: 4.5:1 for small text, 1.4.11: 3:1 for a box's edge), on every panel and in a selected row.
    /// </summary>
    internal static class ThemeColoursCheck
    {
        private static readonly string[] Panels = { "Canvas", "Base", "Surface", "Raised", "Overlay" };
        private static readonly string[] Written = { "Text", "TextSecondary", "TextMuted", "Success", "Warning", "Danger" };

        /// <summary>What does not hold; empty when all is well.</summary>
        public static string Check()
        {
            var wrong = new List<string>();
            void Holds(Color c, Color under, double need, string what)
            {
                double ratio = ContrastAudit.Ratio(c, under);
                if (ratio < need) wrong.Add($"{what} {ratio:0.00}");
            }

            foreach (var (id, _, _) in Themes.All)
            {
                var t = Themes.Build(id);
                foreach (string p in Panels)
                    foreach (string name in Written)
                        Holds(t[name], t[p], ContrastAudit.Normal, $"{id}: {name} on {p}");
                foreach (var (accentId, _, _) in Themes.Accents)
                {
                    var accent = Themes.AccentFor(t, accentId);
                    Color text = Themes.AccentText(t, accent), muted = Themes.MutedOn(t, accent), edge = Themes.FieldOn(t, accent);
                    foreach (string p in Panels)
                        foreach (var (under, where) in new[] { (t[p], p), (Themes.RowOn(t[p], accent), p + ", selected") })
                        {
                            Holds(text, under, ContrastAudit.Normal, $"{id}, {accentId}: accent text on {where}");
                            Holds(muted, under, ContrastAudit.Normal, $"{id}, {accentId}: muted text on {where}");
                            Holds(edge, under, ContrastAudit.Minimum, $"{id}, {accentId}: a box's edge on {where}");
                        }
                }
            }

            // a colour is moved only as far as it needs to be
            var dark = Themes.Build("koyu");
            Color paper = dark["Canvas"], line = dark["Surface"], fine = dark["TextSecondary"];
            if (Themes.On(fine, false, ContrastAudit.Normal, paper, line) != fine) wrong.Add("a readable colour was moved");
            double grey = ContrastAudit.Ratio(Themes.On(dark["TextDisabled"], false, ContrastAudit.Normal, paper, line), line);
            if (grey is < 4.5 or > 4.8) wrong.Add($"a grey was moved to {grey:0.00}");
            return string.Join("; ", wrong);
        }
    }
}
