using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using RobotWin.Studio.Updates;
using Xunit;

namespace RobotWin.Studio.Tests;

/// <summary>[kurulum-yonetici] install.files read and the copy checked against it.</summary>
public class InstallCheckTests
{
    private static string Sha(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    [Fact]
    public void TheListIsReadByComponent()
    {
        string text = "# RobotWin Studio 0.14.0\r\n[app]\r\n" + Sha("a") + "\t1\ta.dll\r\n" + Sha("bb") + "\t2\tsub\\b.dat\r\n[DotNet]\r\n" + Sha("c") + "\t1\tdotnet\\c.dll\r\n";
        var lists = InstallCheck.Parse(text);
        Assert.Equal(new[] { "app", "dotnet" }, lists.Keys.OrderBy(k => k).ToArray());
        Assert.Equal(new[] { "a.dll", "sub\\b.dat" }, lists["app"].Select(f => f.Path).ToArray());
        Assert.Equal(2, lists["app"][1].Size);
        Assert.Equal(Sha("c"), lists["dotnet"][0].Sha256);
    }

    [Fact]
    public void LinesThatAreNotFilesOfTheCopyAreLeftOut()
    {
        string good = Sha("a") + "\t1\ta.dll\n";
        string text = good                             // before any component: none
                      + "[app]\n" + good
                      + "abc\t1\tshort.sha\n"          // not a SHA-256
                      + Sha("a") + "\tx\tbad.size\n"    // not a size
                      + Sha("a") + "\t1\t..\\up.dll\n"  // outside the copy
                      + Sha("a") + "\t1\tC:\\abs.dll\n"; // rooted
        var lists = InstallCheck.Parse(text);
        Assert.Single(lists);
        Assert.Equal(new[] { "a.dll" }, lists["app"].Select(f => f.Path).ToArray());
    }

    [Fact]
    public void ACopyAsInstalledIsSoundAndAMissingOrChangedFileIsFound()
    {
        string dir = Path.Combine(Path.GetTempPath(), "rw-installcheck-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "sub"));
        try
        {
            File.WriteAllText(Path.Combine(dir, "a.dll"), "a");
            File.WriteAllText(Path.Combine(dir, "sub", "b.dat"), "bb");
            File.WriteAllText(Path.Combine(dir, "c.dll"), "c");
            var lists = InstallCheck.Parse("[app]\n" + Sha("a") + "\t1\ta.dll\n" + Sha("bb") + "\t2\tsub\\b.dat\n[arduino]\n" + Sha("c") + "\t1\tc.dll\n");
            int seen = 0;
            Assert.Empty(InstallCheck.Verify(dir, lists, new Progress<int>(_ => seen++)));

            File.WriteAllText(Path.Combine(dir, "sub", "b.dat"), "bc");   // same size, other bytes
            File.Delete(Path.Combine(dir, "c.dll"));
            var damaged = InstallCheck.Verify(dir, lists);
            Assert.Equal(2, damaged.Count);
            Assert.Equal(("app", 1, "sub\\b.dat"), (damaged[0].Component, damaged[0].Files, damaged[0].First));
            Assert.Equal(("arduino", 1, "c.dll"), (damaged[1].Component, damaged[1].Files, damaged[1].First));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ACopyWithoutTheListHasNone() => Assert.Null(InstallCheck.Read(Path.Combine(Path.GetTempPath(), "rw-no-such-copy-" + Guid.NewGuid().ToString("N"))));

    // [kurulum-yan-yana]
    [Fact]
    public void ACopyBesideTheMainOneSaysSo()
    {
        Assert.True(InstallProfile.Parse("{\"version\":\"0.14.0\",\"type\":\"full\",\"where\":\"user\",\"sideBySide\": true}")!.SideBySide);
        Assert.False(InstallProfile.Parse("{\"version\":\"0.14.0\",\"type\":\"full\",\"where\":\"user\"}")!.SideBySide);
        // its own update stays beside the main installation
        var side = new InstallInfo { Mode = InstallMode.PerUser, AppDirectory = @"C:\Users\x\AppData\Local\Programs\RobotWin Studio 0.14.0", SideBySide = true };
        Assert.Contains("/SIDEBYSIDE", UpdateLogic.InstallerArguments(side));
    }

    [Fact]
    public void AnotherReleaseIsInstalledBesideWithTheSameComponents()
    {
        var user = new InstallInfo { Mode = InstallMode.PerUser, AppDirectory = @"C:\P\RobotWin Studio", Kind = "full" };
        Assert.Equal("/S /PASSIVE /SIDEBYSIDE /NOUSERLANG /TYPE=full /LAUNCH", UpdateLogic.BesideArguments(user, "0.15.0"));
        var custom = new InstallInfo { Mode = InstallMode.AllUsers, AppDirectory = @"C:\Program Files\RobotWin Studio", Kind = "custom", Components = new[] { "app", "arduino" } };
        Assert.Equal("/S /PASSIVE /SIDEBYSIDE /NOUSERLANG /COMPONENTS=app,arduino /ALLUSERS /LAUNCH /LIMIT=100", UpdateLogic.BesideArguments(custom, "0.15.0", 100));
        // a portable copy's beside its folder
        var portable = new InstallInfo { Mode = InstallMode.Portable, AppDirectory = @"E:\Tools\RobotWin Studio\", Kind = "lite" };
        Assert.Equal("/S /PASSIVE /SIDEBYSIDE /NOUSERLANG /TYPE=lite /PORTABLE \"/D=E:\\Tools\\RobotWin Studio 0.15.0\" /LAUNCH", UpdateLogic.BesideArguments(portable, "0.15.0"));
    }

    [Fact]
    public void TheSpeedLimitGoesToTheSetup()
    {
        var info = new InstallInfo { Mode = InstallMode.Portable, AppDirectory = @"E:\RobotWin" };
        Assert.Equal(@"/S /PASSIVE /PORTABLE /LAUNCH /LIMIT=250 /D=E:\RobotWin", UpdateLogic.InstallerArguments(info, 250));
        Assert.Equal(@"/S /PASSIVE /PORTABLE /LAUNCH /D=E:\RobotWin", UpdateLogic.InstallerArguments(info, 0));
    }
}
