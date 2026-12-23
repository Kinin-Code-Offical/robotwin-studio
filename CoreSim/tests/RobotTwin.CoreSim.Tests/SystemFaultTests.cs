using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading.Tasks;
using System.Xml.Linq;
using Xunit;

namespace RobotTwin.CoreSim.Tests;

/// <summary>[b64-hata-iletileri] What the system throws is said in both languages with what to do about it; each fault here is a real one.</summary>
public sealed class SystemFaultTests : IDisposable
{
    private readonly string _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "robotwin-fault-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private string At(string name) => Path.Combine(_dir, name);

    private static Exception Thrown(Action act) => Assert.ThrowsAny<Exception>(act);

    private static void Says(string turkish, string english, Exception ex)
    {
        Assert.Equal(turkish, SystemFault.Say(ex));
        Assert.Equal(turkish, Told.Of(ex).Turkish);
        Assert.Equal(english, Told.Of(ex).English);
        Assert.Contains(ex.Message, SystemFault.Detail(ex));   // the system's own words are kept
    }

    [Fact]
    public void AFileOpenInAnotherProgramIsNamed()
    {
        if (!OperatingSystem.IsWindows()) return;   // the lock is advisory elsewhere
        File.WriteAllText(At("kart.rwproj"), "x");
        using var held = new FileStream(At("kart.rwproj"), FileMode.Open, FileAccess.Read, FileShare.None);
        Says("Dosya başka bir programda açık: kart.rwproj. Orada kapatıp yeniden deneyin.", "Open in another program: kart.rwproj. Close it there and try again.",
            Thrown(() => File.WriteAllText(At("kart.rwproj"), "y")));
    }

    [Fact]
    public void WhatIsNotThereIsNamed()
    {
        Says("Dosya bulunamadı: yok.txt. Taşınmış ya da silinmiş olabilir.", "File not found: yok.txt. It may have been moved or deleted.", Thrown(() => File.ReadAllText(At("yok.txt"))));
        Says("Klasör bulunamadı: a.txt. Taşınmış ya da silinmiş olabilir.", "Folder not found: a.txt. It may have been moved or deleted.", Thrown(() => File.ReadAllText(Path.Combine(_dir, "yok", "a.txt"))));
    }

    [Fact]
    public void AReadOnlyFileIsToldToBeWritable()
    {
        if (!OperatingSystem.IsWindows()) return;   // root writes over anything on a Linux runner
        File.WriteAllText(At("kilitli.txt"), "x");
        File.SetAttributes(At("kilitli.txt"), FileAttributes.ReadOnly);
        try
        {
            Says("Erişim izni yok: kilitli.txt. Başka bir klasör seçin ya da dosyanın salt okunur işaretini kaldırın.",
                "No permission: kilitli.txt. Choose another folder, or clear the file's read-only mark.", Thrown(() => File.WriteAllText(At("kilitli.txt"), "y")));
        }
        finally
        {
            File.SetAttributes(At("kilitli.txt"), FileAttributes.Normal);
        }
    }

    [Fact]
    public void ACutProjectFileIsDamaged()
    {
        File.WriteAllBytes(At("yarim.rwproj"), new byte[] { 0x50, 0x4b, 3, 4, 1, 2, 3 });
        Says("Dosya bozuk ya da yarım kalmış. Yeniden indirin ya da bir yedeğini açın.", "The file is damaged or incomplete. Download it again, or open a backup.",
            Thrown(() => ZipFile.OpenRead(At("yarim.rwproj"))));
    }

    [Fact]
    public void ABrokenLineIsNumbered()
    {
        Says("Dosya bozuk, satır 3. Düzeltin ya da bir yedeğini açın.", "The file is damaged at line 3. Correct it, or open a backup.", Thrown(() => JsonDocument.Parse("{\n  \"a\": 1,\n  b\n}")));
        Says("Dosya bozuk, satır 2 (Objects[0]). Düzeltin ya da bir yedeğini açın.", "The file is damaged at line 2 (Objects[0]). Correct it, or open a backup.",
            Thrown(() => JsonSerializer.Deserialize<System.Collections.Generic.Dictionary<string, int[]>>("{\n  \"Objects\": [true]\n}")));
        Says("Dosya bozuk, satır 2. Düzeltin ya da bir yedeğini açın.", "The file is damaged at line 2. Correct it, or open a backup.", Thrown(() => XDocument.Parse("<robot>\n<link></robot>")));
    }

    [Fact]
    public void AFullDiskAndALostDriveAreSaidByTheirNumbers()
    {
        // thrown by the framework with Windows' number; a disk is not filled for a test
        static Exception Win32(int code) => Thrown(() => System.Runtime.InteropServices.Marshal.ThrowExceptionForHR(unchecked((int)0x80070000) | code));
        if (!OperatingSystem.IsWindows()) return;
        Assert.Equal("Disk dolu. Yer açıp yeniden deneyin.", SystemFault.Say(Win32(112)));
        Assert.Equal("Diske ya da ağ klasörüne ulaşılamıyor. Bağlantısına bakıp yeniden deneyin.", SystemFault.Say(Win32(67)));
        Assert.Equal("Pano başka bir programda açık. Yeniden deneyin.", SystemFault.Say(Thrown(() => System.Runtime.InteropServices.Marshal.ThrowExceptionForHR(unchecked((int)0x800401D0)))));
    }

    [Fact]
    public void ATakenPortSaysSo()
    {
        var first = new TcpListener(IPAddress.Loopback, 0);
        first.Start();
        try
        {
            int port = ((IPEndPoint)first.LocalEndpoint).Port;
            var ex = Thrown(() => new TcpListener(IPAddress.Loopback, port).Start());
            Assert.StartsWith("Bağlantı noktası", SystemFault.Say(ex));
            Assert.StartsWith("The port is in use", Told.Of(ex).English);
        }
        finally
        {
            first.Stop();
        }
    }

    [Fact]
    public void WhatTheEngineWordsItselfStaysAsItIs()
    {
        Assert.Null(SystemFault.Say(Thrown(() => throw new InvalidOperationException("Parça bulunamadı"))));
        Assert.Null(SystemFault.Say(Thrown(() => throw new ToldException("Önce kaydedin", "Save it first"))));
        Assert.Null(SystemFault.Say(Thrown(() => throw Told.BadData("Eski sürüm", "An old version"))));
        Assert.Null(SystemFault.Detail(new InvalidOperationException("Parça bulunamadı")));
        Assert.Equal("Save it first", Told.Of(Thrown(() => throw new ToldException("Önce kaydedin", "Save it first"))).English);
    }

    [Fact]
    public void ATasksFaultIsTheOneInIt()
    {
        var ex = Thrown(() => Task.Run(() => File.ReadAllText(At("yok.txt"))).Wait());
        Assert.StartsWith("Dosya bulunamadı: yok.txt", SystemFault.Say(ex));
        string? nothing = null;
        Assert.StartsWith("Programda beklenmeyen hata: ", SystemFault.Say(Thrown(() => _ = nothing!.Length)));
    }
}
