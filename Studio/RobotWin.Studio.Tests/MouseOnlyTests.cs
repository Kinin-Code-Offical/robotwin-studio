using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace RobotWin.Studio.Tests;

/// <summary>
/// [b63-klavye] A click handler on a plain drawn element works for the mouse alone: Tab does not reach it and Enter does
/// nothing. What a click does something on is an Activatable… (Shell/ActivatableGrid.cs) or a control; the
/// places left as they are are listed here, each with why.
/// </summary>
public class MouseOnlyTests
{
    /// <summary>File, how many handlers it has on plain elements, and why the keyboard does not need them.</summary>
    private static readonly Dictionary<string, (int Count, string Why)> Left = new()
    {
        ["MainWindow.Guide.cs"] = (2, "the guide card's head dragged"),
        ["Analysis/RenderWindow.Loading.cs"] = (1, "a failed render's cover: Esc or Enter closes it too"),
        ["Modeling/ModelControls.cs"] = (3, "a number's label dragged to change it (the box beside it is typed in); a window's body dragged"),
        ["Modeling/SketchEditorWindow.cs"] = (3, "the drawing surface; the window's head dragged"),
        ["Pages/BomWindow.cs"] = (1, "the window's head dragged"),
        ["Pages/MaterialEditorWindow.cs"] = (1, "the window's head dragged"),
        ["Pages/PcbPage.xaml"] = (2, "the shortcut list closes with Esc; the part list picks with Enter (Shell/PickList.cs)"),
        ["Pages/SchematicPage.Editor.cs"] = (2, "a window's body dragged; the shortcut list closes with Esc"),
        ["Pages/SchematicPage.xaml"] = (2, "the part list picks with Enter (Shell/PickList.cs); these start and end a drag"),
        ["Pages/WorldPage.MatePanel.cs"] = (2, "the panel's head dragged"),
        ["Pages/WorldPage.MontajTree.cs"] = (1, "a double click opens a mate; so does the row's menu"),
        ["Pages/WorldPage.SceneTree.cs"] = (1, "the arrow of a row: Right and Left on the row"),
        ["Pages/WorldPage.ViewState.cs"] = (2, "a row's eye and lock: the row's menu and their own keys"),
        ["Shell/CardWindow.cs"] = (1, "the window's body dragged"),
        ["Shell/CommandPalette.cs"] = (2, "the arrow keys, Enter and Ctrl+D from the search box"),
        ["Shell/Dialog.cs"] = (1, "the dialog's body dragged"),
        ["Shell/MeshImportUnits.cs"] = (1, "the window's body dragged"),
        ["Shell/SceneOverlays.cs"] = (2, "a tool bar's handle dragged"),
        ["Shell/SearchMenu.cs"] = (1, "the arrow keys and Enter from the search box"),
        ["Theme/NumberScrub.cs"] = (2, "a number's label dragged to change it; the box beside it is typed in"),
        ["World/ExperimentWindow.cs"] = (1, "the window's head dragged"),
        ["World/HmiDesigner.cs"] = (3, "the drawing surface; the window's head dragged"),
        ["World/PlcWorkspace.cs"] = (1, "the window's head dragged"),
    };

    [Fact]
    public void WhatAClickDoesSomethingOnTakesTheKeyboardToo()
    {
        string app = Path.GetFullPath(Path.Combine(Here(), "..", "..", "RobotWin.Studio"));
        var found = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(app, "*.*", SearchOption.AllDirectories))
        {
            string name = Path.GetRelativePath(app, file).Replace('\\', '/');
            if (name.StartsWith("obj/", StringComparison.Ordinal) || name.StartsWith("bin/", StringComparison.Ordinal) || name == "Shell/ActivatableGrid.cs") continue;
            if (Path.GetExtension(file) is not (".cs" or ".xaml")) continue;
            string text = File.ReadAllText(file);
            var places = PlainHandlers(text, Path.GetExtension(file) == ".xaml");
            if (places.Count > 0) found[name] = places;
        }

        Assert.True(found.Count > 10, "the app's sources were not found at " + app);
        var wrong = new List<string>();
        foreach (var (file, places) in found)
            if (!Left.TryGetValue(file, out var known)) wrong.Add($"{file}: {string.Join(", ", places)} works for the mouse alone; use an ActivatableBorder, -Grid, -Dock, -Stack or -Text with Activate");
            else if (places.Count != known.Count) wrong.Add($"{file}: {places.Count} handlers on plain elements ({string.Join(", ", places)}), {known.Count} listed ({known.Why})");
        foreach (var file in Left.Keys.Where(f => !found.ContainsKey(f))) wrong.Add($"{file}: listed here and has none any more");
        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
    }

    [Theory]
    [InlineData("var a = new Border();\na.MouseLeftButtonUp += (_, _) => Go();", 1)]
    [InlineData("var a = new ActivatableBorder { OwnClick = true };\na.MouseLeftButtonUp += (_, _) => Go();", 0)]
    [InlineData("var a = new Shell.ActivatableGrid\n{\n};\na.MouseLeftButtonDown += Go;", 0)]
    [InlineData("var a = new ActivatableGrid();\nvar b = new Grid();\nb.MouseLeftButtonUp += Go;", 1)]
    public void AHandlerIsPlainByWhatItSitsOn(string code, int plain) => Assert.Equal(plain, PlainHandlers(code, false).Count);

    /// <summary>The handlers on elements that take no keyboard: what the variable was last made as before it decides.</summary>
    private static List<string> PlainHandlers(string text, bool xaml)
    {
        var plain = new List<string>();
        if (xaml)
        {
            foreach (Match m in Regex.Matches(text, @"MouseLeftButton(Up|Down)=""(\w+)""")) plain.Add(m.Groups[2].Value);
            return plain;
        }

        foreach (Match m in Regex.Matches(text, @"([\w\.]+)\.MouseLeftButton(Up|Down) \+="))
        {
            string on = m.Groups[1].Value;
            var made = Regex.Matches(text[..m.Index], @"\b" + Regex.Escape(on) + @" = new ([\w\.]+)").LastOrDefault();
            if (made == null || !made.Groups[1].Value.Split('.').Last().StartsWith("Activatable", StringComparison.Ordinal)) plain.Add(on);
        }

        return plain;
    }

    private static string Here([CallerFilePath] string here = "") => here;
}
