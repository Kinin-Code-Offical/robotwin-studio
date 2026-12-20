using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [esp32-headless] An ESP32 board in a host with no fast-mode build says so (it said "did not build in fast mode" where
    /// nothing was tried, so the headless tool's users thought their sketch broken), and the headless builder's failure
    /// reason reaches the event.
    /// </summary>
    public class Esp32HeadlessBuildTests
    {
        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            var r = JsonNode.Parse(s.Handle(line)!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Fact]
        public void AHostWithoutABuildSaysSo()
        {
            using var s = new ApiSession();   // no Esp32Builder: a program of its own
            Ok(s, "world.load", "{\"example\":\"trafik-isigi\",\"firmware\":true}");
            var e = ((JsonArray)Ok(s, "events.poll")).First(x => (string)x!["code"]! == "firmware_build_failed")!;
            Assert.Contains("no fast-mode build", (string)e["message"]!);
            Assert.Contains("ApiHostOptions.Esp32Builder", (string)e["message"]!);
        }

        [Fact]
        public void TheHeadlessBuildersReasonReachesTheEvent()
        {
            // a builder that fails says why through the cache's last error (no MSVC, or the sketch's first error)
            var host = new ApiHostOptions { Esp32Builder = RobotTwin.CoreSim.Firmware.Esp32.Esp32SketchCache.Builder(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rw-esp32-" + System.Guid.NewGuid().ToString("N"))) };
            using var s = new ApiSession(host);
            Ok(s, "world.load", "{\"example\":\"trafik-isigi\",\"firmware\":true}");
            var events = ((JsonArray)Ok(s, "events.poll")).Select(x => x!).ToList();
            var failed = events.FirstOrDefault(x => (string)x["code"]! == "firmware_build_failed");
            if (failed == null) Assert.Contains(events, x => (string)x["code"]! == "firmware_running");   // MSVC here: it runs
            else Assert.DoesNotContain("no fast-mode build", (string)failed["message"]!);
        }

        /// <summary>
        /// [derleme-nedeni] A host with a builder of its own (the app's API host builds with the Code page's compiler) that gives
        /// no DLL: the reason it reported is in the event. It said "The ESP32 sketch did not build" and no more, whatever the
        /// compiler had said, and on a computer without MSVC it blamed that although the host's builder may need none.
        /// </summary>
        [Fact]
        public void AHostsOwnBuildersReasonReachesTheEvent()
        {
            const string why = "sketch.ino:3: cannot open include file: 'Ps5Pad.h'";
            var host = new ApiHostOptions
            {
                Esp32Builder = _ =>
                {
                    RobotTwin.CoreSim.Firmware.Esp32.Esp32SketchCache.ReportError(why);
                    return null;
                }
            };
            using var s = new ApiSession(host);
            Ok(s, "world.load", "{\"example\":\"trafik-isigi\",\"firmware\":true}");
            var e = ((JsonArray)Ok(s, "events.poll")).First(x => (string)x!["code"]! == "firmware_build_failed")!;
            Assert.Contains(why, (string)e["message"]!);
            RobotTwin.CoreSim.Firmware.Esp32.Esp32SketchCache.ReportError(null);
            Assert.Null(RobotTwin.CoreSim.Firmware.Esp32.Esp32SketchCache.LastError);
        }
    }
}
