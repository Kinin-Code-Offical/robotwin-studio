using System.Collections.Generic;
using System.Linq;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Tests;

/// <summary>[favorites] With nothing typed, the palette starts with the user's starred commands and the ones run lately.</summary>
public class PaletteFavoritesTests
{
    private static PaletteCommand Cmd(string group, string title, string? context = null, bool onlyWhenAsked = false) =>
        new(group, title, () => { }) { Context = context, OnlyWhenAsked = onlyWhenAsked };

    private static readonly List<PaletteCommand> All = new()
    {
        Cmd("Dosya", "Kaydet"),
        Cmd("PCB", "DRC çalıştır", "pcb"),
        Cmd("Dünya", "Çalıştır", "world"),
        Cmd("Görünüm", "Tam ekran"),
        Cmd("Parça ekle", "Direnç", "schematic", onlyWhenAsked: true)
    };

    [Fact]
    public void FavoritesThenRecentThenThePageInFrontEachOnce()
    {
        var favorites = new List<string> { PaletteMatch.Key(All[3]) };                                        // Tam ekran
        var recent = new List<string> { PaletteMatch.Key(All[1]), PaletteMatch.Key(All[3]), "Yok\u001fGitti" };   // DRC, Tam ekran again, a command no longer there
        var list = PaletteMatch.Arrange(All, favorites, recent, "world");

        Assert.Equal(new[] { "Tam ekran", "DRC çalıştır", "Çalıştır", "Kaydet" }, list.Select(x => x.Command.Title).ToArray());
        Assert.Equal(new[] { PaletteMatch.FavoritesGroup, PaletteMatch.RecentGroup, "Dünya", "Dosya" }, list.Select(x => x.Header).ToArray());
        Assert.DoesNotContain(list, x => x.Command.Title == "Direnç");   // the long lists wait for a query
    }

    [Fact]
    public void RecentKeepsTheNewestSixAndStarsToggle()
    {
        var recent = new List<string>();
        for (int i = 0; i < 8; i++) PaletteMatch.Remember(recent, "k" + i);
        PaletteMatch.Remember(recent, "k5");   // run again: to the front, not twice
        Assert.Equal(new[] { "k5", "k7", "k6", "k4", "k3", "k2" }, recent.ToArray());

        var favorites = new List<string>();
        Assert.True(PaletteMatch.Toggle(favorites, "a"));
        Assert.True(PaletteMatch.Toggle(favorites, "b"));
        Assert.False(PaletteMatch.Toggle(favorites, "a"));
        Assert.Equal(new[] { "b" }, favorites.ToArray());
    }
}
