using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [basliksiz-esitlik] The list of what the desktop does and the headless tools do not (docs/gelistirici/basliksiz-esitlik.md):
    /// every open difference names the roadmap item that closes it, and that item is on the roadmap.
    /// </summary>
    public class ParityListTests
    {
        private static string Root()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "CHANGELOG.md"))) dir = dir.Parent;
            return dir?.FullName ?? throw new InvalidOperationException("the repository's root (CHANGELOG.md) was not found above the tests");
        }

        [Fact]
        public void EveryOpenDifferenceHasItsRoadmapItem()
        {
            string root = Root();
            string list = File.ReadAllText(Path.Combine(root, "docs", "gelistirici", "basliksiz-esitlik.md"));
            string roadmap = File.ReadAllText(Path.Combine(root, "docs", "_data", "yol_haritasi.yml"));
            int closed = list.IndexOf("## Kapananlar", StringComparison.Ordinal);
            Assert.True(closed > 0, "the list has its closed section");
            var items = Regex.Matches(list.Substring(0, closed), @"\| `([a-z0-9-]+)` \|\s*$", RegexOptions.Multiline).Cast<Match>().Select(m => m.Groups[1].Value).ToList();
            Assert.NotEmpty(items);   // (the list gets shorter; the core and the app still build a world each in its own way)
            foreach (var id in items.Distinct())
                Assert.True(Regex.IsMatch(roadmap, @"\n  - id: " + Regex.Escape(id) + @"\r?\n"), "the roadmap has no item '" + id + "'");
        }
    }
}
