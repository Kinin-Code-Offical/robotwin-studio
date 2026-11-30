using System;
using System.IO;
using System.Linq;
using RobotWin.Studio.Shell;
using Xunit;

namespace RobotWin.Studio.Tests;

/// <summary>[backup-id] [atomic] K2 and K3 of the 0.8.0 review: backups keyed by the document, stores written whole.</summary>
public class StoreSafetyTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rw-stores-" + Guid.NewGuid().ToString("N").Substring(0, 8));

    public StoreSafetyTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void TwoProjectsOfOneNameKeepTheirOwnBackups()
    {
        string a = Path.Combine(_dir, "a", "robot.rwproj"), b = Path.Combine(_dir, "b", "robot.rwproj");
        string ka = BackupKeys.KeyOf(a, "robot", "x"), kb = BackupKeys.KeyOf(b, "robot", "x");
        Assert.NotEqual(ka, kb);
        Assert.StartsWith("robot~", ka);
        Assert.Equal(ka, BackupKeys.KeyOf(Path.Combine(_dir.ToUpperInvariant(), "a", "robot.rwproj"), "robot", "y"));   // the same file, whatever the folders' case or the run
        Assert.DoesNotContain('-', ka.Substring(6));   // the stamp after it still parses

        // two unsaved documents with one title
        Assert.NotEqual(BackupKeys.KeyOf(null, "Yeni Devre", "11111111"), BackupKeys.KeyOf(null, "Yeni Devre", "22222222"));
        Assert.Equal("Yeni_Devre~1", BackupKeys.KeyOf(null, "Yeni/Devre", "1"));
    }

    [Fact]
    public void AStoreIsWrittenWholeAndABrokenOneIsKeptAside()
    {
        string path = Path.Combine(_dir, "settings.json");
        SafeFile.WriteAllText(path, "{\"a\":1}");
        SafeFile.WriteAllText(path, "{\"a\":2}");
        Assert.Equal("{\"a\":2}", File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));   // no temporary file left behind

        File.WriteAllText(path, "{\"a\":");   // broken
        string? kept = SafeFile.SetAside(path);
        Assert.NotNull(kept);
        Assert.Equal("{\"a\":", File.ReadAllText(kept!));
        Assert.Contains(".bozuk-", Path.GetFileName(kept));
        Assert.Null(SafeFile.SetAside(Path.Combine(_dir, "missing.json")));
    }

    /// <summary>[confirm] U1 of the 0.8.0 review: the buttons Enter must not press in a prompt.</summary>
    [Theory]
    [InlineData("Sil", true)]
    [InlineData("Kaldır", true)]
    [InlineData("Sıfırla", true)]
    [InlineData("Değiştir ve yükle", true)]
    [InlineData("Delete", true)]
    [InlineData("Don't save", true)]
    [InlineData("Kaydet", false)]
    [InlineData("Silindir ekle", false)]
    [InlineData("Tamam", false)]
    [InlineData("Vazgeç", false)]
    [InlineData("", false)]
    public void DestructiveButtonsAreKnown(string label, bool destructive) =>
        Assert.Equal(destructive, DestructiveLabels.IsDestructive(label));
}
