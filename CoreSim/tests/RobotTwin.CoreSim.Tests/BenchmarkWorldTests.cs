using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d21-1b] The open benchmark worlds (<c>benchmarks/*.json</c>) run as <c>benchmarks/run.py</c> runs them, through the
    /// API (<c>world.load</c>, <c>world.edit</c>, <c>experiment.run</c>), in every test round: each meets its expected
    /// results, and what it measured is what the validation page shows.
    /// </summary>
    public class BenchmarkWorldTests
    {
        private readonly ITestOutputHelper _out;

        public BenchmarkWorldTests(ITestOutputHelper output) => _out = output;

        private static string Root()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "benchmarks", "free-fall.json"))) dir = dir.Parent;
            return dir?.FullName ?? throw new DirectoryNotFoundException("benchmarks/ not found above " + AppContext.BaseDirectory);
        }

        private static JsonNode Ok(ApiSession s, string method, JsonObject args)
        {
            string line = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = args }.ToJsonString();
            var r = JsonNode.Parse(s.Handle(line)!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Theory]
        [InlineData("free-fall")]
        [InlineData("pendulum")]
        [InlineData("hydraulic-stroke")]
        [InlineData("paper-drop")]
        [InlineData("pushed-block")]
        [InlineData("inclined-plane")]
        [InlineData("rolling-sphere")]
        [InlineData("atwood")]
        [InlineData("mass-ratio-stack")]
        [InlineData("heated-block")]
        [InlineData("magnet-poles")]
        [InlineData("cooling-ball")]
        [InlineData("terminal-speed")]
        [InlineData("magnet-in-tube")]
        [InlineData("mutual-inductance")]
        [InlineData("heat-conduction")]
        [InlineData("friction-heat")]
        [InlineData("gear-pair")]
        public void ABenchmarkWorldMeetsItsExpectedResults(string stem)
        {
            var bench = JsonNode.Parse(File.ReadAllText(Path.Combine(Root(), "benchmarks", stem + ".json")))!;
            string dir = Path.Combine(Path.GetTempPath(), "rw-bench-" + Guid.NewGuid().ToString("N"));
            try
            {
                using var s = new ApiSession();
                Ok(s, "world.load", new JsonObject { ["example"] = (string)bench["example"]!, ["firmware"] = false });
                if (bench["edit"] is JsonArray edit) Ok(s, "world.edit", new JsonObject { ["ops"] = edit.DeepClone() });
                var r = Ok(s, "experiment.run", new JsonObject { ["spec"] = bench["experiment"]!.DeepClone(), ["out"] = dir });
                var metrics = ((JsonArray)r["combinations"]!).SelectMany(c => (JsonArray)c!["metrics"]!).Select(m => m!).ToList();
                foreach (var m in metrics) _out.WriteLine(m.ToJsonString());
                double Mean(string name, int k = 0) => (double)metrics.Where(m => (string)m["name"]! == name).ElementAt(k)["mean"]!;
                double Diff(string name) => (double)metrics.First(m => (string)m["name"]! == name)["difference"]!;
                Assert.True((bool)r["passed"]!, (string)bench["name"]! + ": " + r["runs"]?.ToJsonString());
                ValidationRecord.Cell Timed(string name) =>
                    ValidationRecord.Text("{0} s ({1})", "{0} s ({1})", ValidationRecord.Num(Mean(name), "0.0000"), ValidationRecord.Pct(Diff(name) * 100, "+0.00"));

                switch (stem)
                {
                    case "free-fall":
                        ValidationRecord.At("bench.free-fall", 3, ValidationRecord.Text("{0} s ({1}; havasızda 0,31903 s, 1 ms'lik adımın integrasyonu)", "{0} s ({1}; in a vacuum 0.31903 s, the 1 ms step's integration)",
                            ValidationRecord.Num(Mean("0.5 m down (s)"), "0.00000"), ValidationRecord.Pct(Diff("0.5 m down (s)") * 100, "+0.000")));
                        break;
                    case "pendulum":
                        ValidationRecord.At("bench.pendulum", 3, ValidationRecord.Text("{0} s ({1})", "{0} s ({1})", ValidationRecord.Num(Mean("period (s)"), "0.0000"), ValidationRecord.Pct(Diff("period (s)") * 100, "+0.00")));
                        break;
                    case "hydraulic-stroke":
                        ValidationRecord.At("bench.hydraulic", 3, ValidationRecord.Text("{0} m/s, {1} bar", "{0} m/s, {1} bar", ValidationRecord.Num(Mean("rod speed out (m/s)"), "0.00000"), ValidationRecord.Num(Mean("line at the end (bar)"), "0")));
                        break;
                    case "paper-drop":
                        var land = Enumerable.Range(0, 3).Select(k => ValidationRecord.Num(Mean("landing (s)", k), "0.00")).ToArray();
                        var tilt = Enumerable.Range(0, 3).Select(k => ValidationRecord.Num(Mean("largest tilt (°)", k), "0")).ToArray();
                        ValidationRecord.At("bench.paper-drop", 3, ValidationRecord.Text("{0}, {1}, {2} s; {3}°, {4}°, {5}°", "{0}, {1}, {2} s; {3}°, {4}°, {5}°", land.Concat(tilt).ToArray()));
                        break;
                    // [hf-kiyas] the benchmark catalogue's first slice: mechanics with analytic results
                    case "pushed-block":
                        ValidationRecord.At("bench.pushed-block", 3, Timed("0.2 m pushed (s)"));
                        break;
                    case "inclined-plane":
                        ValidationRecord.At("bench.incline", 3, ValidationRecord.Text("{0} s ({1}); {2} s ({3})", "{0} s ({1}); {2} s ({3})",
                            ValidationRecord.Num(Mean("0.4 m down, no friction (s)"), "0.0000"), ValidationRecord.Pct(Diff("0.4 m down, no friction (s)") * 100, "+0.00"),
                            ValidationRecord.Num(Mean("0.4 m down, mu 0.2 (s)"), "0.0000"), ValidationRecord.Pct(Diff("0.4 m down, mu 0.2 (s)") * 100, "+0.00")));
                        break;
                    case "rolling-sphere":
                        ValidationRecord.At("bench.rolling-sphere", 3, Timed("0.3 m rolled (s)"));
                        break;
                    case "atwood":
                        ValidationRecord.At("bench.atwood", 3, Timed("0.2 m fallen (s)"));
                        break;
                    case "mass-ratio-stack":
                        ValidationRecord.At("bench.stack", 3, ValidationRecord.Text("tabanı {0} mm, pulun yolu {1} mm", "its base at {0} mm, the shim's path {1} mm",
                            ValidationRecord.Num(Mean("block's base at the end (m)") * 1000, "0.000"), ValidationRecord.Num(Math.Abs(Mean("shim's path (m)")) * 1000, "0.000")));
                        break;
                    case "magnet-poles":
                        // [hf-kiyas] cause and effect: the same pair turned round pushes instead of pulling, as hard
                        ValidationRecord.At("bench.magnet-poles", 3, ValidationRecord.Text("çekilen {0} s ({1}), itilen {2} s ({3})", "pulled {0} s ({1}), pushed {2} s ({3})",
                            ValidationRecord.Num(Mean("unlike poles, 1 mm closer (s)"), "0.0000"), ValidationRecord.Pct(Diff("unlike poles, 1 mm closer (s)") * 100, "+0.00"),
                            ValidationRecord.Num(Mean("alike poles, 1 mm away (s)"), "0.0000"), ValidationRecord.Pct(Diff("alike poles, 1 mm away (s)") * 100, "+0.00")));
                        break;
                    case "cooling-ball":
                        ValidationRecord.At("bench.cooling-ball", 3, ValidationRecord.Text("{0} °C", "{0} °C", ValidationRecord.Num(Mean("temperature after 100 s (°C)"), "0.00")));
                        break;
                    case "terminal-speed":
                        ValidationRecord.At("bench.terminal-speed", 3, ValidationRecord.Text("{0} m/s ({1})", "{0} m/s ({1})",
                            ValidationRecord.Num(Mean("speed at 4.5 s (m/s)"), "0.000"), ValidationRecord.Pct(Diff("speed at 4.5 s (m/s)") * 100, "+0.00")));
                        break;
                    case "magnet-in-tube":
                        ValidationRecord.At("bench.magnet-in-tube", 3, ValidationRecord.Text("{0} m/s ({1})", "{0} m/s ({1})",
                            ValidationRecord.Num(Mean("speed at 1 s (m/s)"), "0.0000"), ValidationRecord.Pct(Diff("speed at 1 s (m/s)") * 100, "+0.00")));
                        break;
                    case "mutual-inductance":
                        ValidationRecord.At("bench.mutual-inductance", 3, ValidationRecord.Text("{0} mV ({1}), {2} mV ({3}); dik bobinde 0", "{0} mV ({1}), {2} mV ({3}); 0 across",
                            ValidationRecord.Num(Mean("30 mm away (V)") * 1000, "0.0000"), ValidationRecord.Pct(Diff("30 mm away (V)") * 100, "+0.00"),
                            ValidationRecord.Num(Mean("60 mm away (V)") * 1000, "0.0000"), ValidationRecord.Pct(Diff("60 mm away (V)") * 100, "+0.00")));
                        break;
                    case "heat-conduction":
                        ValidationRecord.At("bench.heat-conduction", 3, ValidationRecord.Text("{0} °C", "{0} °C", ValidationRecord.Num(Mean("hot cube at the end (°C)"), "0.000")));
                        break;
                    case "friction-heat":
                        ValidationRecord.At("bench.friction-heat", 3, ValidationRecord.Text("disk {0} K ({1}), yatak {2} K; sürtünmesiz çift soğuk", "disc {0} K ({1}), seat {2} K; the pair without friction cold",
                            ValidationRecord.Num(Mean("disc (K)"), "0.0000"), ValidationRecord.Pct(Diff("disc (K)") * 100, "+0.00"), ValidationRecord.Num(Mean("seat (K)"), "0.0000")));
                        break;
                    case "gear-pair":
                        ValidationRecord.At("bench.gear-pair", 3, ValidationRecord.Text("{0} s ve {1} s; ayrılan çark kıpırdamaz", "{0} s and {1} s; the gear taken apart does not move",
                            ValidationRecord.Num(Mean("driver, a quarter turn (s)"), "0.0000"), ValidationRecord.Num(Mean("driven, a quarter turn back (s)"), "0.0000")));
                        break;
                    case "heated-block":
                        ValidationRecord.At("bench.heated-block", 3, ValidationRecord.Text("{0} K ({1})", "{0} K ({1})",
                            ValidationRecord.Num(Mean("warming in 10 s (K)"), "0.0000"), ValidationRecord.Pct(Diff("warming in 10 s (K)") * 100, "+0.00")));
                        break;
                }
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
    }
}
