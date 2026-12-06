using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace RobotWin.Studio.Tests;

/// <summary>
/// The panels show values, states and warnings; how a thing works is in the guide. A text written into a panel, a status
/// line or a tooltip that runs to sentences (ten words or more ending in a full stop, or two sentences) is a paragraph and
/// fails here. The guide, the tours, the reports written to files and the console are not panels.
/// </summary>
public class UiTextTests
{
    private static readonly Regex Shown = new Regex(
        @"(Caption|Note|Status|Text\s*=|ToolTip\s*=|Tag\s*=|Append|DrawText\(T|DrawText\(F)\s*\(?\s*(?:[\w.]*Lang\.T\()?\s*\$?@?""((?:[^""\\]|\\.)*)""");

    private static readonly string[] NotPanels = { "Guide", "Help", "Learning", "Tour", "Tutorials", "Snapshot", "Journeys", "Soak", "PerfCheck", "LongRun", "PluginCli", "Gallery" };

    /// <summary>Texts that stay: the About section's one line on what the program is made of.</summary>
    private static readonly string[] Kept = { "Kendi analog devre çözücüsü" };

    [Fact]
    public void NoPanelCarriesAParagraph()
    {
        string? dir = System.AppContext.BaseDirectory;
        while (dir != null && !Directory.Exists(Path.Combine(dir, "Studio", "RobotWin.Studio"))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        var found = new List<string>();
        foreach (var f in Directory.GetFiles(Path.Combine(dir!, "Studio", "RobotWin.Studio"), "*.*", SearchOption.AllDirectories))
        {
            if (!(f.EndsWith(".cs") || f.EndsWith(".xaml")) || f.Contains("\\obj\\") || f.Contains("\\bin\\") || f.Contains("/obj/")) continue;
            if (NotPanels.Any(n => Path.GetFileName(f).Contains(n) || f.Contains(Path.DirectorySeparatorChar + n))) continue;
            int line = 0;
            foreach (var text in File.ReadLines(f))
            {
                line++;
                string t = text.TrimStart();
                if (t.StartsWith("//")) continue;
                foreach (Match m in Shown.Matches(text))
                {
                    string s = Regex.Replace(m.Groups[2].Value, "\\{[^}]*\\}", "0");
                    if (Kept.Any(k => s.Contains(k))) continue;
                    int words = s.Split(' ', System.StringSplitOptions.RemoveEmptyEntries).Count(w => Regex.IsMatch(w, "[a-zçğıöşü]{2,}"));
                    bool sentences = Regex.IsMatch(s, "[a-zçğıöşü)]\\. [A-ZÇĞİÖŞÜ]");
                    bool paragraph = sentences || (words >= 10 && s.TrimEnd().EndsWith("."));
                    if (paragraph) found.Add(Path.GetFileName(f) + ":" + line + "  " + (s.Length > 90 ? s.Substring(0, 90) + "…" : s));
                }
            }
        }

        Assert.True(found.Count == 0, "Paragraphs in panels (values, states and warnings only; the explanation goes to the guide):\n" + string.Join("\n", found.Take(40)));
    }

    private static readonly Regex Said = new Regex(
        @"(Status|Say|Tip|Caption|Note|Text\s*=|ToolTip\s*=|Header\s*=|Append|DrawText\(T|DrawText\(F)\s*\(?\s*(?:[\w.]*Lang\.T\()?\s*\$?@?""((?:[^""\\]|\\.)*)""");

    /// <summary>Saying what to do, or what will show up here once something runs: an empty panel says its state instead.</summary>
    private static readonly Regex HowTo = new Regex("(?<![a-zçğıöşü])(tıklayın|seçin|basın|sürükleyin|ekleyin|yazın|çizin|açın|görürsünüz)(?![a-zçğıöşü])|burada görünür|çalışırken görünür", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    [Fact]
    public void NoTextSaysWhatToClick()
    {
        string? dir = System.AppContext.BaseDirectory;
        while (dir != null && !Directory.Exists(Path.Combine(dir, "Studio", "RobotWin.Studio"))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        var found = new List<string>();
        foreach (var f in Directory.GetFiles(Path.Combine(dir!, "Studio", "RobotWin.Studio"), "*.*", SearchOption.AllDirectories))
        {
            if (!(f.EndsWith(".cs") || f.EndsWith(".xaml")) || f.Contains(@"\obj\") || f.Contains(@"\bin\") || f.Contains("/obj/")) continue;
            if (NotPanels.Any(n => Path.GetFileName(f).Contains(n) || f.Contains(Path.DirectorySeparatorChar + n))) continue;
            int line = 0;
            foreach (var text in File.ReadLines(f))
            {
                line++;
                if (text.TrimStart().StartsWith("//")) continue;
                foreach (Match m in Said.Matches(text))
                    if (HowTo.IsMatch(m.Groups[2].Value)) found.Add(Path.GetFileName(f) + ":" + line + "  " + m.Groups[2].Value);
            }
        }

        Assert.True(found.Count == 0, "Texts that say what to click (a state, a value or a warning instead):\n" + string.Join("\n", found.Take(40)));
    }
}
