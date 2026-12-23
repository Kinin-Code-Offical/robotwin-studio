using System;
using System.IO;
using System.Linq;
using System.Text;
using RobotWin.Studio.Pages;
using RobotWin.Studio.Shell;
using Xunit;

namespace RobotWin.Studio.Tests;

/// <summary>[b61-kod-dosyasi] A code file on disk is written when asked, whole, as it was written before, and never over another program's change.</summary>
public class DiskTextTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rw-disk-" + Guid.NewGuid().ToString("N").Substring(0, 8));

    public DiskTextTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    private string File_(string name, string text, Encoding? encoding = null)
    {
        string path = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, encoding ?? new UTF8Encoding(false));
        return path;
    }

    [Fact]
    public void TypingLeavesTheFileUntilItIsSaved()
    {
        string path = File_("a.ino", "void setup() {}\n");
        var texts = new DiskTexts();
        var t = texts.Open(path);
        t.Text += "void loop() {}\n";
        Assert.True(texts.IsUnsaved(path));
        Assert.Equal("void setup() {}\n", File.ReadAllText(path));
        Assert.Same(t, texts.Open(path));   // another file shown and back: what was typed is there
        Assert.EndsWith("void loop() {}\n", texts.TextOf(path));

        t.Save();
        Assert.False(t.Unsaved);
        Assert.Equal("void setup() {}\nvoid loop() {}\n", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(_dir));   // no temporary file left behind
    }

    [Fact]
    public void AChangeMadeElsewhereIsSeenBeforeTheFileIsWritten()
    {
        string path = File_("a.ino", "int a = 1;\n");
        var texts = new DiskTexts();
        var t = texts.Open(path);
        t.Text = "int a = 2;\n";
        Assert.False(t.ChangedOutside());

        // the same length within the same tick of the clock: only the content tells
        var time = File.GetLastWriteTimeUtc(path);
        File.WriteAllText(path, "int a = 9;\n");
        File.SetLastWriteTimeUtc(path, time);
        Assert.True(t.ChangedOutside());
        Assert.Equal("int a = 9;\n", t.OnDisk());

        // written again with what it held: nothing to ask about
        File.WriteAllText(path, "int a = 1;\n");
        Assert.False(t.ChangedOutside());
        Assert.False(t.ChangedOutside(quick: true));

        File.WriteAllText(path, "int a = 10;\n");
        Assert.True(t.ChangedOutside(quick: true));
        t.Reload();
        Assert.Equal("int a = 10;\n", t.Text);
        Assert.False(t.Unsaved);
    }

    [Fact]
    public void AnUntouchedFileIsReadAgain()
    {
        string path = File_("a.ino", "int a = 1;\n");
        var texts = new DiskTexts();
        texts.Open(path);
        File.WriteAllText(path, "int a = 1; // git pull\n");
        Assert.Equal("int a = 1; // git pull\n", texts.Open(path).Text);
    }

    [Theory]
    [InlineData("a\r\nb\r\n", "a\r\nyeni\nb\r\n", "a\r\nyeni\r\nb\r\n")]   // Enter in the editor puts \n
    [InlineData("a\nb\n", "a\nyeni\r\nb\n", "a\nyeni\nb\n")]   // pasted text brings \r\n
    [InlineData("a\r\nb\nc", "a\r\nb\nc!", "a\r\nb\nc!")]   // a file that mixes them stays as it is
    public void TheFileKeepsItsOwnLineEnds(string before, string typed, string after)
    {
        string path = File_("a.ino", before);
        var t = new DiskText(path) { Text = typed };
        t.Save();
        Assert.Equal(after, File.ReadAllText(path));
        Assert.False(t.Unsaved);
        Assert.False(t.ChangedOutside());
    }

    [Fact]
    public void OnlyLineEndsApartIsNotAChange()
    {
        var t = new DiskText(File_("a.ino", "a\r\nb\r\n")) { Text = "a\nb\n" };
        Assert.False(t.Unsaved);
    }

    [Theory]
    [InlineData("utf-8-mark")]
    [InlineData("utf-16")]
    [InlineData("utf-16BE")]
    public void TheFileKeepsItsEncoding(string name)
    {
        var encoding = name == "utf-8-mark" ? new UTF8Encoding(true) : Encoding.GetEncoding(name);
        string path = File_("a.txt", "ölçü µ\n", encoding);
        byte[] before = File.ReadAllBytes(path);
        var t = new DiskText(path);
        Assert.Equal("ölçü µ\n", t.Text);
        t.Text += "Ω\n";
        t.Save();
        byte[] after = File.ReadAllBytes(path);
        Assert.Equal(before, after.Take(before.Length));
        Assert.Equal("ölçü µ\nΩ\n", File.ReadAllText(path, encoding));
    }

    [Fact]
    public void WhatWasTypedFollowsARenameAndEndsWithADelete()
    {
        string path = File_("src/Motor.h", "#pragma once\n");
        var texts = new DiskTexts();
        texts.Open(path).Text = "#pragma once\nint hiz;\n";
        string to = Path.Combine(_dir, "lib");
        Directory.Move(Path.Combine(_dir, "src"), to);
        texts.Moved(Path.Combine(_dir, "src"), to);
        var t = Assert.Single(texts.Unsaved(_dir));
        Assert.Equal(Path.Combine(to, "Motor.h"), t.Path);
        t.Save();
        Assert.Equal("#pragma once\nint hiz;\n", File.ReadAllText(Path.Combine(to, "Motor.h")));
        Assert.False(File.Exists(path));

        t.Text = "x";
        texts.Forget(to);
        Assert.Empty(texts.Unsaved());
    }

    [Fact]
    public void AFolderNextToItWithALongerNameIsAnother()
    {
        var texts = new DiskTexts();
        texts.Open(File_("kol/a.ino", "1")).Text = "2";
        texts.Open(File_("kol2/a.ino", "1")).Text = "2";
        Assert.Single(texts.Unsaved(Path.Combine(_dir, "kol")));
    }

    [Fact]
    public void UnsavedTextOutlivesACrash()
    {
        string drafts = Path.Combine(_dir, "drafts");
        string path = File_("a.ino", "int a = 1;\n"), other = File_("b.ino", "int b = 1;\n");
        var crashed = new DiskTexts(drafts);
        crashed.Open(path).Text = "int a = 2;\n";
        crashed.Open(other).Text = "int b = 2;\n";
        crashed.KeepDrafts();
        crashed.Open(other).Save();
        crashed.KeepDrafts();
        Assert.Single(Directory.GetFiles(drafts));   // the saved one has nothing to keep

        // the file changes after the crash: what was typed is still on the old one, and that is seen
        File.WriteAllText(path, "int a = 7;\n");
        var next = new DiskTexts(drafts);
        var t = Assert.Single(next.TakeDrafts());
        Assert.Equal("int a = 2;\n", t.Text);
        Assert.True(t.Unsaved);
        Assert.True(t.ChangedOutside());
        Assert.Equal("int a = 7;\n", File.ReadAllText(path));

        next.DropDrafts();
        Assert.Empty(new DiskTexts(drafts).TakeDrafts());
    }

    [Fact]
    public void AnotherOpenWindowKeepsItsOwnTexts()
    {
        string drafts = Path.Combine(_dir, "drafts"), path = File_("a.ino", "1\n");
        var mine = new DiskTexts(drafts);
        mine.Open(path).Text = "2\n";
        mine.KeepDrafts();
        // as another process would have named it
        string file = Directory.GetFiles(drafts).Single();
        File.Move(file, file.Replace("-" + Environment.ProcessId + ".json", "-4.json"));
        Assert.Empty(new DiskTexts(drafts, p => p == 4).TakeDrafts());
        Assert.Single(new DiskTexts(drafts, _ => false).TakeDrafts());
    }

    /// <summary>The folder a build and a copy read: with what is typed, saved or not; a copy names what it would write over.</summary>
    [Fact]
    public void AFolderReadsWhatIsTypedAndSaysWhatACopyWouldWriteOver()
    {
        File_("kol/kol.ino", "eski\n");
        File_("kol/src/a.h", "a\n");
        var texts = new DiskTexts();
        var folder = new DiskCode(Path.Combine(_dir, "kol"), texts);
        texts.Open(folder.FullPath("kol.ino")).Text = "yeni\n";
        Assert.Equal("yeni\n", folder.ToFirmware("arduino:avr:uno").Source);

        string target = Path.Combine(_dir, "kopya");
        Assert.Empty(folder.WouldChange(target));
        folder.SaveTo(target);
        Assert.Equal("yeni\n", File.ReadAllText(Path.Combine(target, "kopya.ino")));
        Assert.Empty(folder.WouldChange(target));
        File.WriteAllText(Path.Combine(target, "src", "a.h"), "benim\n");
        Assert.Equal(Path.Combine(target, "src", "a.h"), Assert.Single(folder.WouldChange(target)));
        Assert.Throws<IOException>(() => folder.FullPath("../kol2/a.h"));
    }
}
