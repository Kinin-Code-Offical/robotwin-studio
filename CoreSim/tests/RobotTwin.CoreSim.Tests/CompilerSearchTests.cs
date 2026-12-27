using System.Diagnostics;
using System.Linq;
using System.Threading;
using RobotTwin.CoreSim.Firmware.Esp32;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[derleyici-arama] "Is there a compiler" is asked by every page and every sketch: Visual Studio is looked for once, not at each question.</summary>
    public class CompilerSearchTests
    {
        private readonly ITestOutputHelper _out;

        public CompilerSearchTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void TheCompilerIsLookedForOnce()
        {
            string? first = Esp32Toolchain.FindVcVars(null);
            int searches = Esp32Toolchain.Searches;
            Assert.InRange(searches, 0, 1);   // 0: none to look for here, or a path given by the environment
            var clock = Stopwatch.StartNew();
            var answers = new string?[200];
            var askers = Enumerable.Range(0, 4).Select(k => new Thread(() =>
            {
                for (int i = k; i < answers.Length; i += 4) answers[i] = Esp32Toolchain.FindVcVars(null);
            })).ToList();
            askers.ForEach(t => t.Start());
            askers.ForEach(t => t.Join());
            _out.WriteLine($"200 questions in {clock.Elapsed.TotalMilliseconds:F0} ms, {searches} search, {first ?? "none"}");
            Assert.All(answers, a => Assert.Equal(first, a));
            Assert.Equal(searches, Esp32Toolchain.Searches);
        }
    }
}
