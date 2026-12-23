using System;
using System.Collections.Generic;
using System.Linq;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Updates;
using Xunit;

namespace RobotWin.Studio.Tests;

/// <summary>[b56-arayuz-kucukler] What was left small in the interface: the engine's numbers on the screen, a new installation's news.</summary>
[Collection("Lang")]
public class SmallRestTests
{
    [Theory]
    [InlineData("V+ 4.76 V'a düştü, çalışma sınırının altında (en az 4.80 V)", "V+ 4,76 V'a düştü, çalışma sınırının altında (en az 4,80 V)")]
    [InlineData("çarpma 582.3 N, -0.5 m/s, %12.5", "çarpma 582,3 N, -0,5 m/s, %12,5")]
    [InlineData("0.5 … 1.5", "0,5 … 1,5")]
    [InlineData("0.5..1.5", "0,5..1,5")]
    [InlineData("0.5-1.5 mm", "0,5-1,5 mm")]
    [InlineData("RobotWin 0.15.11, 192.168.4.1, J1.1, 3.3V, dosya/2.5/a, v2.1", "RobotWin 0.15.11, 192.168.4.1, J1.1, 3.3V, dosya/2.5/a, v2.1")]
    public void TheEnginesNumbersAreWrittenAsTheLanguageWritesThem(string engine, string shown)
    {
        try
        {
            Lang.Load("tr");
            Assert.Equal(shown, Lang.Numbers(engine));
            Assert.Equal(shown, Lang.Event(engine, "in English 4.76 V"));
            Lang.LoadJson("en", """{ "strings": { "Ark söndü": "The arc is out" } }""");
            Assert.Equal(engine, Lang.Numbers(engine));
            Assert.Equal("in English 4.76 V", Lang.Event(engine, "in English 4.76 V"));
        }
        finally
        {
            Lang.Load("tr");
        }
    }

    [Fact]
    public void ANewInstallationHasItsOwnVersionsNewsOnly()
    {
        DateTimeOffset Day(int d) => new DateTimeOffset(2026, 12, d, 0, 0, 0, TimeSpan.Zero);
        var said = new[]
        {
            new NewsItem { Id = "2026-12-v0-15-11", Date = Day(22) }, new NewsItem { Id = "2026-12-v0-15-10", Date = Day(20) },
            new NewsItem { Id = "2026-11-v1-7-0", Date = Day(1) }, new NewsItem { Id = "2026-11-hosgeldiniz", Date = Day(1) },
        };
        var releases = new[] { new ReleaseInfo { Tag = "v0.15.11", PublishedAt = Day(23) }, new ReleaseInfo { Tag = "v0.15.10", PublishedAt = Day(21) }, new ReleaseInfo { Tag = "v1.7.0", PublishedAt = Day(2) } };
        List<string> New(string installed)
        {
            var news = NewsParser.Merge(said, releases);
            var history = UpdateLogic.HistoryAtFirstRun(news, SemVersion.Parse(installed)!).Select(n => n.Id).ToHashSet();
            return news.Select(n => n.Id).Where(id => !history.Contains(id)).OrderBy(id => id, StringComparer.Ordinal).ToList();
        }

        Assert.Equal(new[] { "2026-12-v0-15-11", "release:v0.15.11" }, New("0.15.11"));
        Assert.Equal(new[] { "2026-12-v0-15-10", "2026-12-v0-15-11", "release:v0.15.10", "release:v0.15.11" }, New("0.15.10"));   // an older one installed: what came after it is news
        Assert.Empty(New("0.16.0"));   // a build no item speaks of
    }
}
