using System.Globalization;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Formats;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [rapor-linux] An outside tester's 0.12 report: the Turkish analysis report failed on the Linux package, whose
    /// globalization-invariant mode cannot make "tr-TR". The core asks for Turkish through <see cref="TextCulture"/> only.
    /// </summary>
    public class TextCultureTests
    {
        [Fact]
        public void WithoutTurkishTheNumbersAreStillTurkish()
        {
            var c = TextCulture.TurkishFrom(() => throw new CultureNotFoundException("tr-TR"));
            Assert.Equal("1.234,5", 1234.5.ToString("#,0.0", c));
            Assert.Equal("%12,5", string.Format(c, "%{0:0.0}", 12.5));
        }

        [Fact]
        public void TheCoreAsksForTurkishInOnePlace()
        {
            string? dir = System.AppContext.BaseDirectory;
            while (dir != null && !Directory.Exists(Path.Combine(dir, "CoreSim", "src", "RobotTwin.CoreSim"))) dir = Path.GetDirectoryName(dir);
            Assert.NotNull(dir);
            var direct = Directory.GetFiles(Path.Combine(dir!, "CoreSim", "src", "RobotTwin.CoreSim"), "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.EndsWith("TextCulture.cs") && !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
                .Where(f => File.ReadAllText(f).Contains("GetCultureInfo(\"tr") || File.ReadAllText(f).Contains("new CultureInfo(\"tr"))
                .Select(Path.GetFileName).ToList();
            Assert.True(direct.Count == 0, "Turkish culture made directly (fails on the Linux package): " + string.Join(", ", direct));
        }
    }
}
