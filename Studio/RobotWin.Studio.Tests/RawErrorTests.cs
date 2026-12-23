using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace RobotWin.Studio.Tests;

/// <summary>
/// [b64-hata-iletileri] An exception's own text is the system's, in English and without what to do about it: what the app
/// shows goes through Lang.Of(ex), a dialog through Dialog.Fail. The tools a developer runs from the command line write it
/// as it is; they are listed here.
/// </summary>
public class RawErrorTests
{
    private static readonly Dictionary<string, string> Left = new()
    {
        ["App.Experiment.cs"] = "a command line run's log",
        ["App.xaml.cs"] = "the self-test's and a snapshot's console",
        ["Automation/StudioApiHost.cs"] = "the API host's console",
        ["Firmware/Esp32LibraryMatrix.cs"] = "a report of the emulator's tests",
        ["MainWindow.Journeys.cs"] = "a report of the app's own runs",
        ["MainWindow.ProjectSwitch.cs"] = "a self-test's report",
        ["Models3D/ModelGallery.cs"] = "a developer's gallery",
        ["Render/GpuComputeDevice.cs"] = "inside an exception of the engine, in English as they are",
        ["Render/RenderCompat.cs"] = "a shader compiler's lines, read",
        ["Shell/Lang.Core.cs"] = "Lang.Of itself",
        ["Shell/LongRun.cs"] = "a long run's report",
        ["Shell/PerfCheck.cs"] = "a benchmark's report",
        ["Shell/PluginCli.cs"] = "a command line tool",
        ["Shell/TemplateCovers.cs"] = "a developer's report",
        ["Shell/TemplateProject.cs"] = "a developer's report",
        ["Simulation/EngineWarmUp.cs"] = "a diagnosis nothing shows",
        ["Simulation/RunParity.cs"] = "a developer's report",
        ["Updates/UpdateService.cs"] = "an UpdateException's text is the app's own",
        ["World/WorldSession.cs"] = "an ApiException's text is the engine's own",
    };

    [Fact]
    public void NoRawSystemTextIsShown()
    {
        string app = Path.GetFullPath(Path.Combine(Here(), "..", "..", "RobotWin.Studio"));
        var found = new SortedSet<string>(StringComparer.Ordinal);
        var wrong = new List<string>();
        foreach (string file in Directory.EnumerateFiles(app, "*.cs", SearchOption.AllDirectories))
        {
            string name = Path.GetRelativePath(app, file).Replace('\\', '/');
            if (name.StartsWith("obj/", StringComparison.Ordinal) || name.StartsWith("bin/", StringComparison.Ordinal)) continue;
            string text = File.ReadAllText(file);
            foreach (string caught in Regex.Matches(text, @"catch \((?:[\w\.]*Exception) (\w+)\)|\bException\?? (\w+)[,)]").SelectMany(m => new[] { m.Groups[1].Value, m.Groups[2].Value }).Where(v => v.Length > 0).Distinct())
                foreach (Match m in Regex.Matches(text, @"\b" + Regex.Escape(caught) + @"\.Message\b"))
                {
                    int line = text.AsSpan(0, m.Index).Count('\n') + 1;
                    string whole = text.Split('\n')[line - 1];
                    if (!found.Contains(name) && Left.ContainsKey(name)) found.Add(name);
                    if (!Left.ContainsKey(name) && !NotAnException(text, m.Index, caught)) wrong.Add($"{name}:{line}: {whole.Trim()}");
                }

            // a task's, asked where it ends: t.Exception.GetBaseException().Message
            foreach (Match m in Regex.Matches(text, @"Exception(?:\(\))?[!?]?\.Message\b"))
                if (!Left.ContainsKey(name)) wrong.Add($"{name}:{text.AsSpan(0, m.Index).Count('\n') + 1}: {text.Split('\n')[text.AsSpan(0, m.Index).Count('\n')].Trim()}");
        }

        foreach (string gone in Left.Keys.Where(f => !found.Contains(f))) wrong.Add(gone + ": listed here and shows none any more");
        Assert.True(wrong.Count == 0, "Use Lang.Of(ex), Dialog.Fail or Workspace.Fail(what, ex):" + Environment.NewLine + string.Join(Environment.NewLine, wrong));
    }

    /// <summary>What could not be done stands before the reason and is translated on its own ("Kaydedilemedi" + ": " + why).</summary>
    [Fact]
    public void WhatFailedIsSaidInEnglishToo()
    {
        string app = Path.GetFullPath(Path.Combine(Here(), "..", "..", "RobotWin.Studio"));
        using var pack = JsonDocument.Parse(File.ReadAllText(Path.Combine(app, "Lang", "en.json")));
        var strings = pack.RootElement.GetProperty("strings").EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        var patterns = pack.RootElement.GetProperty("patterns").EnumerateObject()
            .Select(p => new Regex("^" + string.Join("(.+)", p.Name.Split("{…}").Select(Regex.Escape)) + "$", RegexOptions.Singleline)).ToList();
        var missing = new List<string>();
        int read = 0;
        foreach (string file in Directory.EnumerateFiles(app, "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), @"\bFail\((?:[\w\.\(\)!]+, )?(?:Lang\.T\()?(\$?)""((?:[^""\\]|\\.)*)""\)?, \w+"))
            {
                read++;
                string text = m.Groups[2].Value;
                bool said = m.Groups[1].Length > 0 ? patterns.Any(p => p.IsMatch(Regex.Replace(text, @"\{[^{}]*\}", "X1"))) : strings.Contains(text);
                if (!said) missing.Add($"{Path.GetFileName(file)}: {text}");
            }

        Assert.True(read > 60, $"{read} headings found: the scan no longer sees them");
        Assert.True(missing.Count == 0, "No English in Lang/en.json:" + Environment.NewLine + string.Join(Environment.NewLine, missing));
    }

    /// <summary>The same letter for an event in another method of the file ("e.Message" of a run's log).</summary>
    private static bool NotAnException(string text, int at, string name)
    {
        var made = Regex.Matches(text[..at], @"\b(?:(?<ex>[\w\.]*Exception\??)|var|[\w\.<>\?]+) " + Regex.Escape(name) + @"\b(?!\.)|\(?\b" + Regex.Escape(name) + @"\b\)? =>|, " + Regex.Escape(name) + @"\) =>").LastOrDefault();
        return made == null || !made.Groups["ex"].Success;
    }

    private static string Here([CallerFilePath] string here = "") => here;
}
