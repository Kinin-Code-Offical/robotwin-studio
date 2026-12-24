using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace RobotWin.Studio.Tests;

/// <summary>
/// [per-surec] The app asks a running world through IEngine (WorldSession.Engine; docs/gelistirici/tasarim/ayri-surec-motor.md,
/// step 2), so that the engine can one day run in its own process. Only the session, which drives the run, holds its parts (its
/// physics, its circuit, its sensors, its radio …).
/// </summary>
public class EngineBoundaryTests
{
    private static readonly string[] Parts = { "Physics", "Circuit", "Simulator", "Sensing", "Radio", "Supply", "Modbus", "OpcUa", "Sdk" };

    /// <summary>The files that drive the run itself: the session and what it is a recording's source with.</summary>
    private static bool SessionsOwn(string name) => name.StartsWith("World/WorldSession.", StringComparison.Ordinal);

    [Fact]
    public void ARunsPartsAreTakenOnlyByItsSession()
    {
        string app = App();
        var wrong = new List<string>();
        foreach (string file in Directory.EnumerateFiles(app, "*.cs", SearchOption.AllDirectories))
        {
            string name = Path.GetRelativePath(app, file).Replace('\\', '/');
            if (name.StartsWith("obj/", StringComparison.Ordinal) || name.StartsWith("bin/", StringComparison.Ordinal) || SessionsOwn(name)) continue;
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
                if (Regex.IsMatch(lines[i], @"\b(?:_session|[Ss]ession|s)[!?]?\.(?:" + string.Join("|", Parts) + @")\b"))
                    wrong.Add($"{name}:{i + 1}: a run's own part; ask through WorldSession.Engine (CoreSim Automation/Engine/IEngine.cs)");
        }

        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
    }

    [Fact]
    public void ARunsPartsAreTheSessionsOwn()
    {
        var shown = Directory.EnumerateFiles(Path.Combine(App(), "World"), "WorldSession*.cs").SelectMany(File.ReadLines)
            .Where(line => Regex.IsMatch(line, @"\b(?:public|internal|protected)\s+[\w.?<>]+\s+(?:" + string.Join("|", Parts) + @")\s*(?:=>|\{|$)")).ToList();
        Assert.True(shown.Count == 0, string.Join(Environment.NewLine, shown));
    }

    private static string App() => Path.GetFullPath(Path.Combine(Here(), "..", "..", "RobotWin.Studio"));

    private static string Here([CallerFilePath] string here = "") => here;
}
