using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace RobotWin.Studio.Tests;

/// <summary>
/// [b60-pencere-duzeni] A window's buttons stand in one order: what it does first, Vazgeç last. That holds as long as every
/// Vazgeç is made by ButtonRow (or is the last answer of a question), and the button says Vazgeç, not İptal.
/// </summary>
public class ButtonRowTests
{
    [Fact]
    public void EveryWayOutOfAWindowIsTheSharedRows()
    {
        string app = Path.GetFullPath(Path.Combine(Here(), "..", "..", "RobotWin.Studio"));
        var wrong = new List<string>();
        int rows = 0;
        foreach (string file in Directory.EnumerateFiles(app, "*.*", SearchOption.AllDirectories).Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".xaml", StringComparison.Ordinal)))
        {
            string name = Path.GetRelativePath(app, file).Replace('\\', '/');
            if (name.StartsWith("obj/", StringComparison.Ordinal) || name.StartsWith("bin/", StringComparison.Ordinal) || name == "Shell/ButtonRow.cs") continue;
            string text = File.ReadAllText(file);
            rows += Regex.Matches(text, @"\bButtonRow\.Cancel\(").Count;
            foreach (Match m in Regex.Matches(text, "\"(?:Vazgeç|İptal)\""))
            {
                int line = text.AsSpan(0, m.Index).Count('\n') + 1;
                string whole = text.Split('\n')[line - 1].Trim();
                if (whole.Contains("ToolTip = Lang.T(\"Vazgeç\")", StringComparison.Ordinal)) continue;   // a panel's ✕, in its corner
                bool made = Regex.IsMatch(whole, "new Button\\b|\\bBtn\\(|<Button\\b");
                bool notLast = Regex.IsMatch(whole, "Dialog\\.Show\\(.*\"Vazgeç\"\\)?\\s*,");
                if (made || notLast || m.Value == "\"İptal\"") wrong.Add($"{name}:{line}: {whole}");
            }
        }

        Assert.True(rows >= 15, $"{rows} rows found: the scan no longer sees them");
        Assert.True(wrong.Count == 0, "Use Shell.ButtonRow.Of(margin, ok, …, ButtonRow.Cancel()):" + Environment.NewLine + string.Join(Environment.NewLine, wrong));
    }

    private static string Here([CallerFilePath] string here = "") => here;
}
