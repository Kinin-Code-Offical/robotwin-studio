using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [gpu-toplu-deney] An experiment as a batch: the same values as run one after another, the runs spread over every
    /// core, and the throughput said — runs a second and the speed-up over one core, which the cores bring. Run alone: beside
    /// the other tests' threads the cores bring nothing to measure (CI's runner gave 0.997).
    /// </summary>
    [Collection("Alone")]
    public sealed class ExperimentBatchTests
    {
        private readonly ITestOutputHelper _out;

        public ExperimentBatchTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            var r = JsonNode.Parse(s.Handle(line)!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Fact]
        public void ABatchGivesTheSameValuesFasterAndSaysHowFast()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.1,0.1,0.1],\"position\":[0,0,0.6],\"name\":\"Kutu\"}]}");
            JsonNode Run(string how) => Ok(s, "experiment.run", "{\"spec\":{\"name\":\"drop\",\"duration\":0.4,\"repeats\":1,\"firmware\":false," + how
                + "\"factors\":[{\"target\":\"environment.Gravity\",\"values\":[1.62,3.7,9.81,24.8,5,6,7,8]}],"
                + "\"metrics\":[{\"name\":\"z\",\"source\":\"Kutu.z\",\"reduce\":\"final\"}]}}");
            var serial = Run("\"parallel\":false,");
            var batch = Run("\"batch\":true,");
            var st = serial["throughput"]!;
            var bt = batch["throughput"]!;
            _out.WriteLine("serial " + st.ToJsonString());
            _out.WriteLine("batch  " + bt.ToJsonString());
            Assert.Equal(1, (int)st["cores"]!);
            Assert.False((bool)st["batch"]!);
            Assert.True((bool)bt["batch"]!);
            Assert.Equal(Math.Min(Environment.ProcessorCount, 8), (int)bt["cores"]!);
            Assert.InRange((double)st["speedup"]!, 0.8, 1.05);   // one after another: the runs' time is the wall time
            if (Environment.ProcessorCount >= 4) Assert.True((double)bt["speedup"]! > 1.5, "the cores bring speed: " + bt["speedup"]);
            Assert.Equal(8.0 / (double)bt["wall_s"]!, (double)bt["runs_per_s"]!, 6);

            // the same values, run for run
            string Values(JsonNode r) => string.Join(";", ((JsonArray)r["runs"]!).Select(x => x!["values"]!.ToJsonString()));
            Assert.Equal(Values(serial), Values(batch));
        }
    }
}
