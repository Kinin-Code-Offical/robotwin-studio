using System.Linq;
using RobotWin.Studio.Editor;
using Xunit;

namespace RobotWin.Studio.Tests;

/// <summary>[kod-bul-degistir] The code editor's find and replace, apart from the editor.</summary>
public class CodeSearchTests
{
    private const string Sketch = "int angle = 0;\nvoid loop() {\n  Angle += step;\n  angleToUs(angle);\n}\n";

    [Fact]
    public void FindsIgnoringCaseUnlessAsked()
    {
        var any = CodeSearch.Find(Sketch, new CodeQuery("angle"), out _, out _);
        Assert.Equal(4, any.Count);   // angle, Angle, angle(ToUs), angle
        var exact = CodeSearch.Find(Sketch, new CodeQuery("angle", MatchCase: true), out _, out _);
        Assert.Equal(3, exact.Count);
        Assert.Equal(Sketch.IndexOf("angle"), exact[0].Start);
    }

    [Fact]
    public void WholeWordLeavesLongerNamesAlone()
    {
        var words = CodeSearch.Find(Sketch, new CodeQuery("angle", MatchCase: true, WholeWord: true), out _, out _);
        Assert.Equal(2, words.Count);   // not angleToUs
        Assert.All(words, w => Assert.Equal("angle", Sketch.Substring(w.Start, w.Length)));
    }

    [Fact]
    public void RegularExpressionWithGroupsInTheReplacement()
    {
        var q = new CodeQuery(@"(\w+) \+= (\w+)", Regex: true);
        var (text, count) = CodeSearch.ReplaceAll(Sketch, q, "$1 = $1 + $2");
        Assert.Equal(1, count);
        Assert.Contains("Angle = Angle + step;", text);
    }

    [Fact]
    public void ReplaceAllReplacesEveryMatchAndCountsThem()
    {
        var (text, count) = CodeSearch.ReplaceAll(Sketch, new CodeQuery("angle", MatchCase: true, WholeWord: true), "theta");
        Assert.Equal(2, count);
        Assert.Contains("int theta = 0;", text);
        Assert.Contains("angleToUs(theta)", text);
        Assert.Contains("Angle += step", text);
    }

    [Fact]
    public void AnInvalidExpressionFindsNothingAndSaysWhy()
    {
        var found = CodeSearch.Find(Sketch, new CodeQuery("(angle", Regex: true), out _, out var error);
        Assert.Empty(found);
        Assert.False(string.IsNullOrEmpty(error));
        // the same text as plain words is found: "angleToUs(angle)"
        Assert.Single(CodeSearch.Find(Sketch, new CodeQuery("(angle"), out _, out var none));
        Assert.Null(none);
    }

    [Fact]
    public void NextWrapsAroundBothWays()
    {
        var m = CodeSearch.Find(Sketch, new CodeQuery("angle"), out _, out _);
        Assert.Equal(0, CodeSearch.Next(m, 0, false));
        Assert.Equal(1, CodeSearch.Next(m, m[0].Start + 1, false));
        Assert.Equal(0, CodeSearch.Next(m, Sketch.Length, false));   // past the last: the first again
        Assert.Equal(m.Count - 1, CodeSearch.Next(m, 0, true));      // before the first: the last
        Assert.Equal(-1, CodeSearch.Next(new (int, int)[0], 0, false));
    }

    [Fact]
    public void ManyMatchesStopAtTheLimit()
    {
        string text = string.Concat(Enumerable.Repeat("a ", CodeSearch.Limit + 50));
        var found = CodeSearch.Find(text, new CodeQuery("a"), out bool more, out _);
        Assert.Equal(CodeSearch.Limit, found.Count);
        Assert.True(more);
    }
}
