using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// Nothing that ships names a place on one person's computer: two lines left from a measurement wrote a file into its maker's own
    /// temporary folder whenever a part bent or broke, and anywhere else that folder is not there and the run stops with an error.
    /// </summary>
    public class SourcePathTests
    {
        [Fact]
        public void NoSourceNamesAFolderOfOneComputer()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "CoreSim", "src"))) dir = dir.Parent;
            if (dir == null) return;   // run away from the sources
            var place = new Regex(@"[A-Za-z]:[/\\]+Users[/\\]+\w|/(home|Users)/\w+/");
            var found = new[] { Path.Combine("CoreSim", "src"), Path.Combine("Studio", "RobotWin.Studio"), "Sdk" }
                .Select(d => Path.Combine(dir.FullName, d)).Where(Directory.Exists)
                .SelectMany(d => Directory.EnumerateFiles(d, "*.cs", SearchOption.AllDirectories))
                .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
                .SelectMany(f => File.ReadLines(f).Select((line, i) => (File: Path.GetRelativePath(dir.FullName, f), At: i + 1, Line: line)))
                .Where(x => place.IsMatch(x.Line)).Select(x => $"{x.File}:{x.At}: {x.Line.Trim()}").ToList();
            Assert.True(found.Count == 0, string.Join("\n", found));
        }
    }
}
