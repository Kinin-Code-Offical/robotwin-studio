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
/// step 2), so that the engine can one day run in its own process. The places that still take the physics itself are counted
/// here: the numbers only go down.
/// </summary>
public class EngineBoundaryTests
{
    private static readonly Dictionary<string, int> Left = new()
    {
        ["App.xaml.cs"] = 4,
        ["MainWindow.xaml.cs"] = 3,
        ["Pages/WorldPage.Collision.cs"] = 1,
        ["Pages/WorldPage.FrictionPairs.cs"] = 1,
        ["Pages/WorldPage.Loads.cs"] = 1,
        ["Pages/WorldPage.xaml.cs"] = 6,
        ["Shell/PerfCheck.cs"] = 1,
        ["Simulation/RunParity.cs"] = 3,
        ["World/WorldScene.Cell.cs"] = 1,
        ["World/WorldScene.HeatPaths.cs"] = 1,
        ["World/WorldScene.Liquids.cs"] = 1,
        ["World/WorldScene.Loads.cs"] = 1,
        ["World/WorldScene.MagneticField.cs"] = 1,
        ["World/WorldScene.Parachutes.cs"] = 1,
        ["World/WorldScene.Plume.cs"] = 1,
        ["World/WorldScene.Pull.cs"] = 4,
        ["World/WorldScene.Ropes.cs"] = 1,
        ["World/WorldScene.Sense.cs"] = 1,
        ["World/WorldScene.Soil.cs"] = 2,
        ["World/WorldScene.Steam.cs"] = 1,
        ["World/WorldScene.Technical.cs"] = 1,
        ["World/WorldScene.Vapour.cs"] = 1,
        ["World/WorldScene.cs"] = 9,
        ["World/WorldSession.cs"] = 1,
        ["World/WorldTwin.cs"] = 2,
    };

    [Fact]
    public void TheRunningPhysicsIsReachedInNoNewPlace()
    {
        string app = Path.GetFullPath(Path.Combine(Here(), "..", "..", "RobotWin.Studio"));
        var found = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(app, "*.cs", SearchOption.AllDirectories))
        {
            string name = Path.GetRelativePath(app, file).Replace('\\', '/');
            if (name.StartsWith("obj/", StringComparison.Ordinal) || name.StartsWith("bin/", StringComparison.Ordinal)) continue;
            int n = Regex.Matches(File.ReadAllText(file), @"\b(?:_session|[Ss]ession|_run|run|runner)[!?]?\.Physics\b").Count;
            if (n > 0) found[name] = n;
        }

        var wrong = new List<string>();
        foreach (string name in found.Keys.Union(Left.Keys).OrderBy(n => n, StringComparer.Ordinal))
        {
            int now = found.GetValueOrDefault(name), was = Left.GetValueOrDefault(name);
            if (now > was) wrong.Add($"{name}: {now} uses of a run's Physics, {was} known: ask through WorldSession.Engine (CoreSim Automation/Engine/IEngine.cs)");
            else if (now < was) wrong.Add($"{name}: {now} uses left, {was} listed here: write the new number");
        }

        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
    }

    private static string Here([CallerFilePath] string here = "") => here;
}
