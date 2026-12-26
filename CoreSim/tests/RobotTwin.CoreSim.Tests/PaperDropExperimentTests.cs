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

        private const string Sheet = "A4 paper (80 g/m²)";

        [Fact]
        public void AnAgentRunsThePaperDropAndWritesItsReportWithAVideo()
        {
            string dir = Path.Combine(Path.GetTempPath(), "rw-paper-" + Guid.NewGuid().ToString("N"));
            try
            {
                using var s = new ApiSession();
                Ok(s, "world.load", "{\"example\":\"kagit-dusurme\"}");

                // the experiment: three tips, each metric judged
                string spec = "{\"spec\":{\"name\":\"A4 paper drop\",\"duration\":5,\"sample_interval\":0.005,\"repeats\":1,\"firmware\":false,"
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
                // the bending sheet is one body in the reports (its middle), its lattice's joints are its bending, not joints
                var reports = Ok(s, "analysis.report", "{\"kinds\":[\"motion\",\"joints\",\"contacts\"]}");
                Assert.Single((JsonArray)reports["motion"]!);
                Assert.Empty((JsonArray)reports["joints"]!);
                Assert.True(((JsonArray)reports["contacts"]!["bodies"]!).Count <= 1);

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
                Assert.Contains("Flexible bodies", html);
                // the sheet's bending moment (tens of µN·m) by its significant digits, not a "0"
                Assert.Matches(@"<td>[1-9][0-9.]*·10⁻[⁰¹²³⁴⁵⁶⁷⁸⁹]+</td>", html.Substring(html.IndexOf("Flexible bodies", StringComparison.Ordinal)));
                _out.WriteLine($"report {html.Length / 1024} kB, video {gif.Length / 1024} kB");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Fact]
        public void TheoryStandsBesideTheMeasurementAndCiReadsTheRunsAsJUnit()
        {
            // [api-rapor] a box dropped 0.2 m: free fall's √(2h/g) = 0.2019 s beside the measured moment; a criterion it cannot
            // meet (< 0.19 s) makes every run a failure in junit.xml, the report CI reads
            string dir = Path.Combine(Path.GetTempPath(), "rw-junit-" + Guid.NewGuid().ToString("N"));
            try
            {
                using var s = new ApiSession();
                Ok(s, "world.load", "{\"example\":\"empty\"}");
                Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[0,0,0.5],\"name\":\"Kutu\"}]}");
                var ex = Ok(s, "experiment.run", "{\"spec\":{\"name\":\"Free fall\",\"duration\":0.4,\"sample_interval\":0.001,\"repeats\":2,\"firmware\":false,"
                    + "\"metrics\":[{\"name\":\"0.2 m down\",\"source\":\"Kutu.z\",\"reduce\":\"time <= 0.3\",\"theory\":0.2019,\"accept\":\"< 0.19\"}]},"
                    + "\"out\":\"" + Path_(dir) + "\"}");
                var metric = ex["combinations"]![0]!["metrics"]![0]!;
                _out.WriteLine(metric.ToJsonString());
                Assert.Equal(0.2019, (double)metric["theory"]!, 6);
                Assert.InRange((double)metric["difference"]!, -0.02, 0.02);   // within 2 % of the formula
                Assert.False((bool)ex["passed"]!);

                var junit = System.Xml.Linq.XDocument.Parse(File.ReadAllText(Path.Combine(dir, "junit.xml")));
                var suite = junit.Root!.Element("testsuite")!;
                Assert.Equal("2", (string)suite.Attribute("tests")!);
                Assert.Equal("2", (string)suite.Attribute("failures")!);
                Assert.Equal(2, suite.Elements("testcase").Count(c => c.Element("failure") != null));
                Assert.Contains("0.2 m down = 0.2", suite.Element("testcase")!.Element("system-out")!.Value);
                Assert.Contains("theory | difference", File.ReadAllText(Path.Combine(dir, "report.md")));
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Theory]
        [InlineData("kagit-dusurme", 1.0)]   // a sheet in 35 pieces, bending in the air
        [InlineData("factory-cell", 0.5)]    // a cell of many bodies, some behind the camera's back
        [InlineData("esnek-govdeler", 0.5)]  // flexible bodies resting on things
        public void APictureByTilesIsThePictureOfEveryBody(string example, double seconds)
        {
            // [api-render] the tiles only leave out bodies a pixel's ray cannot meet: the same picture as testing every body
            // (an ignored object no world has takes the old way), shadows included, from two sides
            using var r = new WorldRunner(Sandbox.WorldCatalog.Build(example, Design.PartLibrary.Default)!, new RunnerOptions { Firmware = false });
            r.Step(seconds);
            foreach (var eye in new[] { new Mechanics.Vec3(-1.6, -1.4, 1.4), new Mechanics.Vec3(0.3, 0.2, 2.5) })
            {
                var q = LookAt(eye, new Mechanics.Vec3(0, 0, 0.4));
                var tiled = RayCamera.Render(r, eye, q, 160, 120, 60, 40, CameraOutput.Rgb, null, "a", null, true);
                var every = RayCamera.Render(r, eye, q, 160, 120, 60, 40, CameraOutput.Rgb, "no-such-object", "a", null, true);
                Assert.Equal((string)every["data"]!, (string)tiled["data"]!);
                var depthTiled = RayCamera.Render(r, eye, q, 160, 120, 60, 40, CameraOutput.Depth, null, "a");
                var depthEvery = RayCamera.Render(r, eye, q, 160, 120, 60, 40, CameraOutput.Depth, "no-such-object", "a");
                Assert.Equal((string)depthEvery["data"]!, (string)depthTiled["data"]!);
            }
        }

        /// <summary>The turn whose +x looks from <paramref name="eye"/> at <paramref name="target"/>, +z up.</summary>
        private static Mechanics.Quat LookAt(Mechanics.Vec3 eye, Mechanics.Vec3 target)
        {
            var x = (target - eye).Normalized();
            var y = Mechanics.Vec3.UnitZ.Cross(x).Normalized();
            var z = x.Cross(y);
            double m00 = x.X, m01 = y.X, m02 = z.X, m10 = x.Y, m11 = y.Y, m12 = z.Y, m20 = x.Z, m21 = y.Z, m22 = z.Z;
            double tr = m00 + m11 + m22;
            if (tr > 0)
            {
                double s = Math.Sqrt(tr + 1) * 2;
                return new Mechanics.Quat(0.25 * s, (m21 - m12) / s, (m02 - m20) / s, (m10 - m01) / s);
            }

            if (m00 > m11 && m00 > m22)
            {
                double s = Math.Sqrt(1 + m00 - m11 - m22) * 2;
                return new Mechanics.Quat((m21 - m12) / s, 0.25 * s, (m01 + m10) / s, (m02 + m20) / s);
            }

            if (m11 > m22)
            {
                double s = Math.Sqrt(1 + m11 - m00 - m22) * 2;
                return new Mechanics.Quat((m02 - m20) / s, (m01 + m10) / s, 0.25 * s, (m12 + m21) / s);
            }

            double s2 = Math.Sqrt(1 + m22 - m00 - m11) * 2;
            return new Mechanics.Quat((m10 - m01) / s2, (m02 + m20) / s2, (m12 + m21) / s2, 0.25 * s2);
        }

        [Fact]
        public void AMomentIsDatedByTheStateNotTheClock()
        {
            // [d19-11] the physics steps in 1 ms: sampled finer, the same state came twice and a crossing was placed up to a
            // step late (0.3199 s at 0.1 ms, 0.3190 at 1 ms); dated by the state, a cube falling 0.5 m in a vacuum gets there
            // at the same moment however it is sampled, 0.08 % before √(2h/g) (the step's own integration)
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"environment\":{\"AirDensity\":0}}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[0,0,1.0],\"name\":\"Cube\"}]}");
            double At(double every) => (double)Ok(s, "experiment.run", "{\"spec\":{\"duration\":0.32,\"repeats\":1,\"firmware\":false,\"sample_interval\":"
                + every.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ",\"factors\":[{\"target\":\"environment.AirDensity\",\"values\":[0]}],\"metrics\":[{\"name\":\"t\",\"source\":\"Cube.z\",\"reduce\":\"time <= 0.5\"}]}}")["runs"]![0]!["values"]!["t"]!;
            double fine = At(0.0001), step = At(0.001), coarse = At(0.0025);
            _out.WriteLine($"0.1 ms {fine:F6} s, 1 ms {step:F6} s, 2.5 ms {coarse:F6} s");
            Assert.Equal(step, fine, 9);
            Assert.InRange(coarse - step, -1e-5, 1e-5);
            Assert.InRange(step / Math.Sqrt(2 * 0.5 / 9.81) - 1, -0.0015, 0);
        }

        [Fact]
        public void APendulumsPeriodIsItsTheory()
        {
            // [d19-11] the pendulum template from 30°: 2π√(I/(m·g·h)) · 2K(sin 15°)/π = 1.1091 s (benchmarks/pendulum.json)
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"sarkac\"}");
            var ex = Ok(s, "experiment.run", "{\"spec\":{\"duration\":4.5,\"sample_interval\":0.001,\"repeats\":1,\"firmware\":false,"
                + "\"metrics\":[{\"name\":\"T\",\"source\":\"Pendulum bob (Ø40 steel).x\",\"reduce\":\"period\",\"theory\":1.1091}]}}");
            var m = ex["combinations"]![0]!["metrics"]![0]!;
            _out.WriteLine(m.ToJsonString());
            Assert.InRange((double)m["difference"]!, -0.003, 0.003);
            Assert.Contains("period", (string)Request(s, "experiment.run", "{\"spec\":{\"duration\":1,\"metrics\":[{\"source\":\"x.z\",\"reduce\":\"perhaps\"}]}}")["error"]!["message"]!);
        }

        [Fact]
        public void AMomentAndATiltAreMeasured()
        {
            // a time reduction without a level, and a tilt on a world without the object, are refused before any run
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"kagit-dusurme\"}");
            var bad = Request(s, "experiment.run", "{\"spec\":{\"duration\":1,\"metrics\":[{\"source\":\"" + Sheet + ".z\",\"reduce\":\"time <=\"}]}}");
            Assert.Contains("is not a time reduction", (string)bad["error"]!["message"]!);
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
