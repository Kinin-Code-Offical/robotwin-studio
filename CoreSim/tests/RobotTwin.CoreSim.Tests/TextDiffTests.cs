using System;
using System.Linq;
using RobotTwin.CoreSim.Formats;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[d16-9] The side-by-side comparison: a changed line beside its old one, an added and a removed one alone, unchanged stretches folded.</summary>
    public class TextDiffTests
    {
        [Fact]
        public void ChangedAddedAndRemovedLinesAreSideBySide()
        {
            string a = string.Join("\n", Enumerable.Range(1, 30).Select(i => "line " + i));
            var b = Enumerable.Range(1, 30).Select(i => "line " + i).ToList();
            b[4] = "line 5 changed";   // changed
            b.Insert(20, "new line");  // added
            b.RemoveAt(26);            // removed (old line 26)
            var rows = TextDiff.SideBySide(a, string.Join("\n", b));
            var changed = rows.Single(r => r.Kind == DiffKind.Changed);
            Assert.Equal("line 5", changed.Left);
            Assert.Equal("line 5 changed", changed.Right);
            Assert.Equal(5, changed.LeftLine);
            Assert.Equal("new line", rows.Single(r => r.Kind == DiffKind.Added).Right);
            Assert.Equal("line 26", rows.Single(r => r.Kind == DiffKind.Removed).Left);
            Assert.Contains(rows, r => r.Kind == DiffKind.Skipped);
            Assert.Equal((2, 2), TextDiff.Count(rows));
            // unfolded, every line is there once
            var all = TextDiff.SideBySide(a, string.Join("\n", b), -1);
            Assert.Equal(30, all.Count(r => r.Left != null));
            Assert.Equal(30, all.Count(r => r.Right != null));
            Assert.Empty(TextDiff.SideBySide(a, a).Where(r => r.Kind != DiffKind.Skipped));
        }
    }
}
