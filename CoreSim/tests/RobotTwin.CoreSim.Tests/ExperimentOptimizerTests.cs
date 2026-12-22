using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ai-optimizasyon] A design searched by an experiment: a box's drop height found for a landing time free fall gives in
    /// closed form (z₀ = 0.03 + ½·g·t², the box's bottom 0.025 m below its centre), the highest drop that still lands in time
    /// (the criterion as a constraint, the best at its edge), the Pareto front of two objectives, the definition checked.
    /// </summary>
    public class ExperimentOptimizerTests
    {
        private readonly ITestOutputHelper _out;

        public ExperimentOptimizerTests(ITestOutputHelper output) => _out = output;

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

        private static ApiSession Drop()
        {
            var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[0,0,0.5],\"name\":\"Kutu\"}]}");
            return s;
        }

        private const string Landing = "{\"name\":\"landing\",\"source\":\"Kutu.z\",\"reduce\":\"time <= 0.03\"";

        private static double FallTime(double z0) => Math.Sqrt(2 * (z0 - 0.03) / 9.81);

        [Fact]
        public void ItFindsTheHeightForALandingTime()
        {
            string dir = Path.Combine(Path.GetTempPath(), "rw-optimize-" + Guid.NewGuid().ToString("N"));
            try
            {
                using var s = Drop();
                var r = Ok(s, "experiment.optimize", "{\"spec\":{\"name\":\"Drop to 0.4 s\",\"duration\":0.6,\"sample_interval\":0.002,\"firmware\":false,"
                    + "\"variables\":[{\"target\":\"Kutu.z\",\"min\":0.3,\"max\":2.0}],\"metrics\":[" + Landing + "}],"
                    + "\"objective\":{\"metric\":\"landing\",\"goal\":\"target\",\"target\":0.4},\"budget\":36},"
                    + "\"out\":" + JsonValue.Create(dir)!.ToJsonString() + "}");
                var best = r["best"]!;
                double z = (double)best["levels"]!["Kutu.z"]!, t = (double)best["values"]!["landing"]!;
                _out.WriteLine($"best z {z:F4} m, landing {t:F4} s after {(int)r["trials_total"]!} trials; theory z {0.03 + 0.5 * 9.81 * 0.16:F4}");
                _out.WriteLine(r["history"]!.ToJsonString());
                Assert.True(Math.Abs(t - 0.4) < 0.004, "landing " + t);
                Assert.InRange(z, 0.79, 0.84);   // free fall: 0.03 + ½·9.81·0.4² = 0.815 m
                Assert.Equal(Math.Abs(t - 0.4), (double)best["objective"]!, 6);
                Assert.True((bool)best["feasible"]!);
                Assert.True((int)r["trials_total"]! <= 36);

                // the best objective never worsens from one generation to the next
                var history = ((JsonArray)r["history"]!).Select(h => (double)h!).ToList();
                for (int g = 1; g < history.Count; g++) Assert.True(history[g] <= history[g - 1] + 1e-12);

                var files = ((JsonArray)r["files"]!).Select(f => (string)f!).ToList();
                Assert.Equal((int)r["trials_total"]! + 1, File.ReadAllLines(files.Single(f => f.EndsWith("trials.csv", StringComparison.Ordinal))).Length);
                string report = File.ReadAllText(files.Single(f => f.EndsWith("report.md", StringComparison.Ordinal)));
                Assert.Contains("## Best design", report);
                Assert.Contains("bring landing to 0.4", report);
                Assert.Contains("\"target\": \"Kutu.z\"", File.ReadAllText(files.Single(f => f.EndsWith("optimize.json", StringComparison.Ordinal))));
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Fact]
        public void TheCriteriaAreConstraints()
        {
            // as high as it goes while it still lands within 0.35 s: the best lies on the criterion's edge
            using var s = Drop();
            var r = Ok(s, "experiment.optimize", "{\"spec\":{\"duration\":0.6,\"sample_interval\":0.002,\"firmware\":false,"
                + "\"variables\":[{\"target\":\"Kutu.z\",\"min\":0.3,\"max\":2.0,\"start\":0.5}],\"metrics\":[" + Landing + ",\"accept\":\"<= 0.35\"},"
                + "{\"name\":\"height\",\"source\":\"Kutu.z\",\"reduce\":\"max\"}],"
                + "\"objective\":{\"metric\":\"height\",\"goal\":\"max\"},\"budget\":40}}");
            var best = r["best"]!;
            double z = (double)best["levels"]!["Kutu.z"]!;
            double edge = 0.03 + 0.5 * 9.81 * 0.35 * 0.35;
            _out.WriteLine($"best z {z:F4} m (edge {edge:F4}), landing {(double)best["values"]!["landing"]!:F4} s");
            Assert.True((bool)best["feasible"]!);
            Assert.True((double)best["values"]!["landing"]! <= 0.35);
            Assert.InRange(z, edge - 0.03, edge + 0.01);
            Assert.Contains(((JsonArray)r["trials"]!).Select(x => x!["feasible"]!.GetValue<bool>()), f => !f);   // it did try beyond the edge
        }

        [Fact]
        public void BayesianOptimizationNeedsFewTrials()
        {
            // a slow run's way: a Gaussian process of the trials so far picks the next where the expected improvement is largest
            using var s = Drop();
            var r = Ok(s, "experiment.optimize", "{\"spec\":{\"duration\":0.6,\"sample_interval\":0.002,\"firmware\":false,\"method\":\"bayes\",\"seed\":2,"
                + "\"variables\":[{\"target\":\"Kutu.z\",\"min\":0.3,\"max\":2.0}],\"metrics\":[" + Landing + "}],"
                + "\"objective\":{\"metric\":\"landing\",\"goal\":\"target\",\"target\":0.4},\"budget\":12}}");
            var best = r["best"]!;
            double z = (double)best["levels"]!["Kutu.z"]!, t = (double)best["values"]!["landing"]!;
            _out.WriteLine($"bayes: z {z:F4} m, landing {t:F4} s in {(int)r["trials_total"]!} trials; {r["history"]!.ToJsonString()}");
            Assert.Equal(12, (int)r["trials_total"]!);
            Assert.True(Math.Abs(t - 0.4) < 0.005, "landing " + t);
            Assert.InRange(z, 0.80, 0.83);   // free fall: 0.815 m, found in a third of the trials CMA-ES takes
        }

        [Fact]
        public void TwoObjectivesGiveTheirParetoFront()
        {
            // a shorter fall and a higher start pull apart: every tried height is on the front
            string dir = Path.Combine(Path.GetTempPath(), "rw-pareto-" + Guid.NewGuid().ToString("N"));
            using var s = Drop();
            var r = Ok(s, "experiment.optimize", "{\"spec\":{\"duration\":0.8,\"sample_interval\":0.002,\"firmware\":false,\"method\":\"random\",\"seed\":3,"
                + "\"variables\":[{\"target\":\"Kutu.z\",\"min\":0.3,\"max\":1.5}],\"metrics\":[" + Landing + "},{\"name\":\"height\",\"source\":\"Kutu.z\",\"reduce\":\"max\"}],"
                + "\"objectives\":[{\"metric\":\"landing\",\"goal\":\"min\"},{\"metric\":\"height\",\"goal\":\"max\"}],\"budget\":8},"
                + "\"out\":" + JsonValue.Create(dir)!.ToJsonString() + "}");
            Assert.Equal(8, (int)r["trials_total"]!);
            Assert.Equal(8, ((JsonArray)r["pareto"]!).Count);
            try
            {
                // the front drawn: every point, the front joined; the report shows it
                string svg = File.ReadAllText(Path.Combine(dir, "pareto.svg"));
                Assert.Equal(8, svg.Split("<circle").Length - 1 - 8);   // grey and blue: each point twice
                Assert.Contains("<polyline", svg);
                Assert.Contains("![Pareto front](pareto.svg)", File.ReadAllText(Path.Combine(dir, "report.md")));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
            // the best by the first objective is the lowest drop
            double z = (double)r["best"]!["levels"]!["Kutu.z"]!;
            Assert.Equal(((JsonArray)r["trials"]!).Min(x => (double)x!["levels"]!["Kutu.z"]!), z);

            // a point beaten in both is off the front; two that trade are both on it
            var front = ExperimentOptimizer.ParetoFront(new List<double[]> { new[] { 1.0, 5.0 }, new[] { 2.0, 2.0 }, new[] { 3.0, 3.0 }, new[] { 4.0, 1.0 } });
            Assert.Equal(new[] { 0, 1, 3 }, front);
        }

        [Fact]
        public void AWrongDefinitionSaysEverythingAtOnce()
        {
            using var s = Drop();
            var r = Request(s, "experiment.optimize", "{\"spec\":{\"variables\":[{\"target\":\"Kutu.z\",\"min\":1,\"max\":0.5}],\"metrics\":[" + Landing + "}],"
                + "\"objective\":{\"metric\":\"speed\",\"goal\":\"smallest\"},\"budget\":0}}");
            string message = (string)r["error"]!["message"]!;
            _out.WriteLine(message);
            Assert.Equal("invalid_param", (string)r["error"]!["data"]!["reason"]!);
            Assert.Contains("min and max must be two numbers", message);
            Assert.Contains("'speed' is not one of the metrics", message);
            Assert.Contains("its goal must be min, max or target", message);
            Assert.Contains("budget", message);
        }

        [Fact]
        public void TheEigenSolverDiagonalisesASymmetricMatrix()
        {
            var a = new double[,] { { 4, 1, 0.5 }, { 1, 3, 0.2 }, { 0.5, 0.2, 1 } };
            var v = new double[3, 3];
            var d = new double[3];
            ExperimentOptimizer.Eigen(a, v, d);
            for (int k = 0; k < 3; k++)
                for (int i = 0; i < 3; i++)
                {
                    double av = 0;
                    for (int j = 0; j < 3; j++) av += a[i, j] * v[j, k];
                    Assert.Equal(d[k] * v[i, k], av, 9);   // A·v = λ·v
                }

            Assert.Equal(8.0, d.Sum(), 9);   // the trace
        }
    }
}
