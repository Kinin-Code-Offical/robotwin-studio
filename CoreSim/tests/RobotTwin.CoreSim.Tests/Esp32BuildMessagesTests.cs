using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Firmware.Esp32;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ai-yazilim-dongusu] An ESP32's sketch that does not build answers firmware.build with the compiler's own messages by
    /// the sketch's file, line and column (as an AVR board's do), the second time from the cached failure too.
    /// </summary>
    public class Esp32BuildMessagesTests
    {
        private readonly ITestOutputHelper _out;

        public Esp32BuildMessagesTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, string args = "{}")
        {
            string line = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = JsonNode.Parse(args) }.ToJsonString();
            var r = JsonNode.Parse(s.Handle(line)!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private const string Broken = "void setup() {\n  pinMode(2, OUTPUT);\n}\n\nvoid loop() {\n  int x = undefined_thing + 1;\n  digitalWrite(2, x & 1);\n}\n";

        [Fact]
        public void ASketchThatDoesNotBuildSaysWhereByLine()
        {
            string root = Path.Combine(Path.GetTempPath(), "rw-esp32-msg-" + Guid.NewGuid().ToString("N"));
            try
            {
                using var s = new ApiSession(new ApiHostOptions { Esp32Builder = Esp32SketchCache.Builder(root) });
                Ok(s, "world.load", "{\"example\":\"trafik-isigi\",\"firmware\":true}");
                for (int attempt = 0; attempt < 2; attempt++)   // the second answer comes from the cached failure
                {
                    var r = Ok(s, "firmware.build", "{\"source\":" + JsonValue.Create(Broken).ToJsonString() + "}");
                    _out.WriteLine(r.ToJsonString());
                    Assert.False((bool)r["ok"]!);
                    var d = (JsonArray)r["diagnostics"]!;
                    if (!Esp32SketchCompiler.IsToolchainAvailable)
                    {
                        Assert.Contains(Esp32SketchCompiler.MissingToolchain.English, (string)d[0]!["message"]!);   // no compiler here: the sentence says what is missing (MSVC, g++, its 32-bit libraries)
                        return;
                    }

                    var error = d.First(x => (string)x!["severity"]! == "error")!;
                    Assert.Equal("sketch.ino", (string)error["file"]!);
                    Assert.Equal(6, (int)error["line"]!);   // the line of the .ino, not of the generated .cpp
                    Assert.Contains("undefined_thing", (string)error["message"]!);
                }
            }
            finally
            {
                try
                {
                    if (Directory.Exists(root)) Directory.Delete(root, true);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
    }
}
