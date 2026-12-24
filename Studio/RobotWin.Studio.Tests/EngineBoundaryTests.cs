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
/// step 2), so that the engine can one day run in its own process. The places that still take a part of the run itself (its
/// circuit, its sensors, its radio …) are counted here: the numbers only go down. The world's physics is the session's own.
/// </summary>
public class EngineBoundaryTests
{
    private const string Parts = "Physics|Circuit|Simulator|Sensing|Radio|Supply|Modbus|OpcUa|Sdk|RosLink";

    private static readonly Dictionary<string, int> Left = new()
    {
        ["Pages/WorldPage.Cables.cs"] = 2,
        ["Pages/WorldPage.Inspector.cs"] = 3,
        ["Pages/WorldPage.Radio.cs"] = 2,
        ["Pages/WorldPage.Ros.cs"] = 1,
        ["Pages/WorldPage.Sdk.cs"] = 2,
        ["Pages/WorldPage.Sense.cs"] = 2,
        ["Pages/WorldPage.SensorLog.cs"] = 2,
        ["Pages/WorldPage.Simulation.cs"] = 1,
        ["Pages/WorldPage.xaml.cs"] = 2,
        ["World/GameView.cs"] = 2,
        ["World/WorldScene.Radio.cs"] = 1,
        ["World/WorldScene.Sdk.cs"] = 1,
        ["World/WorldScene.Sense.cs"] = 5,
        ["World/WorldScene.cs"] = 2,
        ["World/WorldSession.cs"] = 8,
        ["World/WorldTask.cs"] = 2,
    };

    [Fact]
    public void ARunsPartsAreTakenInNoNewPlace()
    {
        string app = Path.GetFullPath(Path.Combine(Here(), "..", "..", "RobotWin.Studio"));
        var found = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(app, "*.cs", SearchOption.AllDirectories))
        {
            string name = Path.GetRelativePath(app, file).Replace('\\', '/');
            if (name.StartsWith("obj/", StringComparison.Ordinal) || name.StartsWith("bin/", StringComparison.Ordinal)) continue;
            int n = Regex.Matches(File.ReadAllText(file), @"\b(?:_session|[Ss]ession|_run|run|runner|s)[!?]?\.(?:" + Parts + @")\b").Count;
            if (n > 0) found[name] = n;
        }

        var wrong = new List<string>();
        foreach (string name in found.Keys.Union(Left.Keys).OrderBy(n => n, StringComparer.Ordinal))
        {
            int now = found.GetValueOrDefault(name), was = Left.GetValueOrDefault(name);
            if (now > was) wrong.Add($"{name}: {now} uses of a run's own parts, {was} known: ask through WorldSession.Engine (CoreSim Automation/Engine/IEngine.cs)");
            else if (now < was) wrong.Add($"{name}: {now} uses left, {was} listed here: write the new number");
        }

        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
    }

    [Fact]
    public void TheRunningPhysicsIsTheSessionsOwn()
    {
        string session = File.ReadAllText(Path.GetFullPath(Path.Combine(Here(), "..", "..", "RobotWin.Studio", "World", "WorldSession.cs")));
        Assert.Contains("private WorldPhysics? Physics =>", session);
        Assert.DoesNotMatch(@"(?:public|internal) WorldPhysics\?? ", session);
    }

    private static string Here([CallerFilePath] string here = "") => here;
}
