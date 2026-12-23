using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using RobotWin.Studio.Shell;
using Xunit;

namespace RobotWin.Studio.Tests;

/// <summary>
/// [b59-olay-dili] The engine says every event in Turkish and in English (EventCodesTests); the app shows the English one in
/// English, so a text the language pack does not know leaves no Turkish behind.
/// </summary>
[Collection("Lang")]
public class EventLanguageTests
{
    private const string Turkish = "Vds 70.0 V, anma değerinin (55 V) üstünde", English = "Vds 70.0 V is above its rating (55 V)";

    [Fact]
    public void AnEventIsSaidInTheLanguageInUse()
    {
        try
        {
            Lang.Load("tr");
            Assert.Equal(Turkish.Replace("70.0", "70,0"), Lang.Event(Turkish, English));   // and its numbers as Turkish writes them

            Lang.LoadJson("en", """{ "strings": { "Ark söndü": "The arc is out" } }""");
            Assert.Equal(English, Lang.Event(Turkish, English));
            Assert.Equal("the arc went out", Lang.Event("Ark söndü", "the arc went out"));   // the engine's own, whatever the pack has
            Assert.Equal("Ark söndü", Lang.Event("Ark söndü", null));                        // an event without one: the log asks the pack

            Lang.LoadJson("de", """{ "strings": { "Ark söndü": "Lichtbogen erloschen" } }""");
            Assert.Equal("Ark söndü", Lang.Event("Ark söndü", "the arc went out"));          // the log translates it with the pack
            Assert.Equal(English.Replace("70.0", "70,0"), Lang.Event(Turkish, English));     // not in the pack: English, no Turkish; the numbers as German writes them
            Assert.Equal("the arc went out", Lang.Event("Ark söndü", "the arc went out", packed: false));
        }
        finally
        {
            Lang.Load("tr");
        }
    }

    /// <summary>[kanal-dili] A chart's channel: what is measured in the language in use, whose it is as it was named.</summary>
    [Fact]
    public void AChannelIsNamedInTheLanguageInUse()
    {
        try
        {
            var names = new[] { "Tekerlek", "A4 kâğıt (80 g/m²)", "Hız · yedek" };
            Lang.LoadJson("en", """{ "strings": { "açısal hız x": "angular speed x", "Gövdeler": "Bodies", "hız": "speed", "Tekerlek": "Wheel", "dev/dk": "rpm" } }""");
            var words = new RobotTwin.CoreSim.Analysis.Recording.ChannelEnglish(names, Lang.T, Lang.NameText);
            Assert.Equal("Wheel · angular speed x", words.Label("Tekerlek · açısal hız x"));   // a template's name, as every list shows it
            Assert.Equal("Hız · yedek · speed", words.Label("Hız · yedek · hız"));
            Assert.Equal("Bodies/A4 kâğıt (80 g/m²)", words.Group("Gövdeler/A4 kâğıt (80 g/m²)"));
            Assert.Equal("rpm", Lang.T("dev/dk"));

            Lang.Load("tr");
            Assert.Equal("Tekerlek · açısal hız x", new RobotTwin.CoreSim.Analysis.Recording.ChannelEnglish(names, Lang.T, Lang.NameText).Label("Tekerlek · açısal hız x"));
        }
        finally
        {
            Lang.Load("tr");
        }
    }

    [Fact]
    public void NoEventIsShownInTurkishOnly()
    {
        string app = Path.GetFullPath(Path.Combine(Here(), "..", "..", "RobotWin.Studio"));
        var wrong = new List<string>();
        int shown = 0;
        foreach (string file in Directory.EnumerateFiles(app, "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)))
        {
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Contains("Lang.Event(", StringComparison.Ordinal) || lines[i].Contains("TextOf(e)", StringComparison.Ordinal)) shown++;
                bool log = Regex.IsMatch(lines[i], @"new SimLogEntry\(|\bRaiseFault\(") && Regex.IsMatch(lines[i], @"[(,] ?(?:\w+\.(?:Message|Turkish))\b");
                bool reason = Regex.IsMatch(lines[i], @"\.FailureReason\b") && !Regex.IsMatch(lines[i], "FailureReasonEnglish|IsNullOrWhiteSpace\\([^)]*FailureReason\\)\\s*\\)");
                if ((log || reason) && !lines[i].Contains("Lang.Event(", StringComparison.Ordinal) && !lines[i].Contains("[kayit]", StringComparison.Ordinal))
                    wrong.Add($"{Path.GetFileName(file)}:{i + 1}: {lines[i].Trim()}");
            }
        }

        Assert.True(shown >= 9, $"{shown} events found: the scan no longer sees them");
        Assert.True(wrong.Count == 0, "Use Lang.Event(e.Message, e.English):" + Environment.NewLine + string.Join(Environment.NewLine, wrong));
    }

    private static string Here([CallerFilePath] string here = "") => here;
}
