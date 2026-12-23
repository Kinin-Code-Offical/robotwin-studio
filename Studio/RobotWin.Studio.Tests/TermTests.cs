using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace RobotWin.Studio.Tests;

/// <summary>[b55-tek-ad] One thing has one name in the interface: the terms of docs/gelistirici/TERIMLER.md against every text of the language pack.</summary>
public class TermTests
{
    private const string Ending = @"(?:(?:lar|ler)\p{L}*|ı|i|u|ü|ın|in|un|ün|a|e|da|de|ta|te|dan|den|tan|ten|daki|deki|ıyla|iyle|la|le|ını|ini|ına|ine|ında|inde|ından|inden|ının|inin)?";

    [Fact]
    public void NoTextUsesTheSecondNameOfAThing()
    {
        var terms = Terms();
        Assert.True(terms.Count >= 2, "no term read from TERIMLER.md");
        using var pack = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root(), "Studio", "RobotWin.Studio", "Lang", "en.json")));
        var wrong = new List<string>();
        int seen = 0;
        foreach (string section in new[] { "strings", "patterns" })
        {
            foreach (var text in pack.RootElement.GetProperty(section).EnumerateObject())
            {
                foreach (var (term, english, second) in terms)
                {
                    if (!english.IsMatch(text.Value.GetString()!)) continue;
                    seen++;
                    if (second.IsMatch(text.Name)) wrong.Add($"\"{text.Name}\": {second.Match(text.Name).Value} -> {term}");
                }
            }
        }

        Assert.True(seen > 100, seen + " texts had a term in them");
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Theory]
    [InlineData("Ağ değişti", "Net changed", true)]
    [InlineData("Çiftin öbür ağının pedi", "The other net's pad", true)]
    [InlineData("Projenin ağlarında değişiklik yok", "No change in the project's nets", true)]
    [InlineData("Hat değişti", "Net changed", false)]
    [InlineData("Kablosuz ağ", "Wireless network", false)]
    [InlineData("Ağırlık ve hat", "Weight and net", false)]
    [InlineData("Kart eskide", "Board out of date", true)]
    public void ASecondNameIsRecognised(string turkish, string english, bool wrong) =>
        Assert.Equal(wrong, Terms().Any(t => t.English.IsMatch(english) && t.Second.IsMatch(turkish)));

    /// <summary>The first table's rows: the term, what its English says, the names not used for it.</summary>
    private static List<(string Term, Regex English, Regex Second)> Terms()
    {
        var rows = File.ReadAllLines(Path.Combine(Root(), "docs", "gelistirici", "TERIMLER.md"))
            .SkipWhile(l => !l.Contains("Kullanılmaz", StringComparison.Ordinal)).Skip(2).TakeWhile(l => l.StartsWith("|", StringComparison.Ordinal));
        return rows.Select(l => l.Trim('|', ' ').Split('|').Select(c => c.Trim()).ToArray()).Select(c => (c[0], Words(c[1], string.Empty), Words(c[3], Ending))).ToList();
    }

    private static Regex Words(string cell, string ending) =>
        new Regex(@"(?<!\p{L})(?:" + string.Join("|", cell.Split(';').Select(w => Regex.Escape(w.Trim()))) + ")" + ending + @"(?!\p{L})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static string Root([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));
}
