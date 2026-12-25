using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Firmware.Esp32;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ayni-derleme] The same sketch asked for by several hosts at the same moment: two windows of the app, or two headless
    /// runs, share one build folder. Each used to empty the folder and write the sketch into it, so one of them found the
    /// file in the other's hands and its board had no program.
    /// </summary>
    public class SketchCacheRaceTests
    {
        [Fact]
        public void HostsThatBuildTheSameSketchAtOnceAllGetIt()
        {
            if (!Esp32SketchCompiler.IsToolchainAvailable) return;
            string root = Path.Combine(Path.GetTempPath(), "robotwin-ayni-derleme-" + Guid.NewGuid().ToString("N"));
            try
            {
                string[] none = Array.Empty<string>();
                // the HAL first, which has a lock of its own
                Assert.NotNull(Esp32SketchCache.Build("void setup() {}\nvoid loop() {}\n", root, none, "rp2040"));
                for (int round = 0; round < 3; round++)
                {
                    string source = "int n = " + round + ";\nvoid setup() { Serial.begin(115200); }\nvoid loop() { Serial.println(n); delay(100); }\n";
                    using var together = new Barrier(4);
                    var built = Enumerable.Range(0, 4).Select(_ => Task.Factory.StartNew(() =>
                    {
                        together.SignalAndWait();
                        return (Dll: Esp32SketchCache.Build(source, root, none, "rp2040"), Error: Esp32SketchCache.LastError);
                    }, TaskCreationOptions.LongRunning)).ToArray();
                    Task.WaitAll(built);
                    Assert.All(built, b => Assert.True(b.Result.Dll != null, "no build: " + b.Result.Error));
                    Assert.Single(built.Select(b => b.Result.Dll).Distinct());
                }
            }
            finally
            {
                try { Directory.Delete(root, true); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            }
        }
    }
}
