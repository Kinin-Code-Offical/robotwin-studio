using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [api-deney] 0.10's measure of done: an agent runs the A4 paper-drop experiment through the API alone, from loading the
    /// world to a report with its video, without the app. The sheet let go 1.5 m up, tipped 8–10° about its short side, lands
    /// later than a sheet falling flat at its terminal speed would (1.43 s), its air rocks it past 12°, and it lies still and
    /// flat on the floor after.
    /// </summary>
    public class PaperDropExperimentTests
    {
        private readonly ITestOutputHelper _out;

        public PaperDropExperimentTests(ITestOutputHelper output) => _out = output;

        private static JsonObject Request(ApiSession s, string method, string paramsJson)
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            return JsonNode.Parse(s.Handle(line)!)!.AsObject();
        }

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = Request(s, method, paramsJson);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static string Path_(string path) => path.Replace("\\", "\\\\");

        private const string Sheet = "A4 kâğıt (80 g/m²)";

        [Fact]
        public void AnAgentRunsThePaperDropAndWritesItsReportWithAVideo()
        {
            string dir = Path.Combine(Path.GetTempPath(), "rw-paper-" + Guid.NewGuid().ToString("N"));
            try
            {
                using var s = new ApiSession();
                Ok(s, "world.load", "{\"example\":\"kagit-dusurme\"}");

                // the experiment: three tips, each metric judged
                string spec = "{\"spec\":{\"name\":\"A4 paper drop\",\"duration\":3,\"sample_interval\":0.005,\"repeats\":1,\"firmware\":false,"
                    + "\"factors\":[{\"target\":\"" + Sheet + ".pitch\",\"values\":[8,9,10]}],\"metrics\":["
                    + "{\"name\":\"landing\",\"source\":\"" + Sheet + ".z\",\"reduce\":\"time <= 0.01\",\"accept\":\"1.43 .. 3\"},"
                    + "{\"name\":\"largest tilt\",\"source\":\"" + Sheet + ".tilt\",\"reduce\":\"max\",\"accept\":\"> 12\"},"
                    + "{\"name\":\"speed at the end\",\"source\":\"" + Sheet + ".speed\",\"reduce\":\"final\",\"accept\":\"<= 0.01\"},"
                    + "{\"name\":\"tilt at the end\",\"source\":\"" + Sheet + ".tilt\",\"reduce\":\"final\",\"accept\":\"<= 1\"}]},"
                    + "\"out\":\"" + Path_(Path.Combine(dir, "experiment")) + "\"}";
                var ex = Ok(s, "experiment.run", spec);
                foreach (var run in (JsonArray)ex["runs"]!)
                    _out.WriteLine(run!["levels"]!.ToJsonString() + " " + run["values"]!.ToJsonString() + " " + (run["missed"]?.ToString() ?? "passed"));
                Assert.Equal(3, (int)ex["runs_total"]!);
                Assert.True((bool)ex["passed"]!, "every tip passes: " + ex["runs"]!.ToJsonString());
                foreach (string f in new[] { "runs.csv", "summary.csv", "report.md", "experiment.json" })
                    Assert.True(File.Exists(Path.Combine(dir, "experiment", f)), f);
                Assert.Contains("passed the acceptance criteria", File.ReadAllText(Path.Combine(dir, "experiment", "report.md")));

                // the recording of the fall: its air, as the render keeps it
                Ok(s, "analysis.run", "{\"seconds\":2.5,\"rate\":100}");
                var aero = ((JsonArray)Ok(s, "analysis.channels", "{\"prefix\":\"aero/\"}")).Select(c => (string)c!["name"]!).ToList();
                Assert.Contains(aero, n => n.EndsWith("/plate-drag", StringComparison.Ordinal));

                // the video on its own, and the report with the video and the experiment inside
                var video = Ok(s, "analysis.video", "{\"path\":\"" + Path_(Path.Combine(dir, "drop.gif")) + "\",\"fps\":10,\"width\":160,\"height\":120}");
                Assert.Equal(26, (int)video["frames"]!);   // 0 … 2.5 s at 10 a second
                var gif = File.ReadAllBytes(Path.Combine(dir, "drop.gif"));
                Assert.Equal("GIF89a", Encoding.ASCII.GetString(gif, 0, 6));

                var export = Ok(s, "analysis.export", "{\"path\":\"" + Path_(Path.Combine(dir, "report.html")) + "\",\"video\":{\"fps\":10,\"width\":160,\"height\":120}}");
                Assert.Equal("embedded", (string)export["video"]!);
                string html = File.ReadAllText(Path.Combine(dir, "report.html"));
                Assert.Contains("data:image/gif;base64,R0lGODlh", html);   // "GIF89a"
                Assert.Contains("Experiment: A4 paper drop", html);
                Assert.Contains("class=\"pass\">Passed", html);
                Assert.Contains("Falling plates", html);
                _out.WriteLine($"report {html.Length / 1024} kB, video {gif.Length / 1024} kB");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Fact]
        public void AMomentAndATiltAreMeasured()
        {
            // a time reduction without a level, and a tilt on a world without the object, are refused before any run
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"kagit-dusurme\"}");
            var bad = Request(s, "experiment.run", "{\"spec\":{\"duration\":1,\"metrics\":[{\"source\":\"" + Sheet + ".z\",\"reduce\":\"time <=\"}]}}");
            Assert.Contains("zaman indirgemesi", (string)bad["error"]!["message"]!);
            bad = Request(s, "experiment.run", "{\"spec\":{\"duration\":1,\"metrics\":[{\"source\":\"nobody.tilt\"}]}}");
            Assert.Contains("nobody", (string)bad["error"]!["message"]!);

            // the sheet let go flat from 0.5 m: it reaches 0.25 m after the time free fall slowed by its drag takes, and does not lean
            var ok = Ok(s, "experiment.run", "{\"spec\":{\"duration\":1.5,\"repeats\":1,\"firmware\":false,"
                + "\"factors\":[{\"target\":\"" + Sheet + ".z\",\"values\":[0.5]},{\"target\":\"" + Sheet + ".pitch\",\"values\":[0]},{\"target\":\"" + Sheet + ".roll\",\"values\":[0]}],"
                + "\"metrics\":[{\"name\":\"half way\",\"source\":\"" + Sheet + ".z\",\"reduce\":\"time ≤ 0.25\"},{\"name\":\"tilt\",\"source\":\"" + Sheet + ".tilt\",\"reduce\":\"max\"},"
                + "{\"name\":\"never\",\"source\":\"" + Sheet + ".z\",\"reduce\":\"time ≥ 2\"}]}}");
            var values = ok["runs"]![0]!["values"]!;
            double half = (double)values["half way"]!;
            _out.WriteLine($"half way at {half:F3} s, tilt {(double)values["tilt"]!:F3}°");
            Assert.InRange(half, Math.Sqrt(2 * 0.25 / 9.81), 0.6);   // no sooner than in a vacuum (0.226 s)
            Assert.InRange((double)values["tilt"]!, 0, 0.5);
            Assert.Null(values["never"]);   // it never rose to 2 m: no number
        }
    }
}
