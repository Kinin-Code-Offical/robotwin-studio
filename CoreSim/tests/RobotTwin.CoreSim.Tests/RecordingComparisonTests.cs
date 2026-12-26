using System;
using System.Globalization;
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
    /// [ikiz-kayit] A "real" recording made from a simulated fall with a known offset and a known delay is set beside the
    /// run: the offset comes back as the bias, the delay as the lag, the errors against a tolerance as a verdict and JUnit.
    /// </summary>
    [Collection("Alone")]   // it measures time or memory: other tests beside it in one process are its noise
    public sealed class RecordingComparisonTests : IDisposable
    {
        private readonly ITestOutputHelper _out;
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "rw-compare-" + Guid.NewGuid().ToString("N"));

        public RecordingComparisonTests(ITestOutputHelper output)
        {
            _out = output;
            Directory.CreateDirectory(_dir);
        }

        public void Dispose() => Directory.Delete(_dir, true);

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

        private static string Q(string s) => JsonValue.Create(s)!.ToJsonString();

        [Fact]
        public void ARealFallIsSetBesideTheSimulatedOne()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[0,0,0.8],\"name\":\"Kutu\"}]}");
            Ok(s, "analysis.run", "{\"seconds\":0.6,\"accuracy\":\"fast\",\"rate\":500}");
            string z = ((JsonArray)Ok(s, "analysis.channels", "{\"prefix\":\"body/\"}")).Select(c => (string)c!["name"]!).First(n => n.EndsWith("/pz", StringComparison.Ordinal));
            var series = Ok(s, "analysis.channel", "{\"name\":\"" + z + "\",\"max\":5000}");
            var t = ((JsonArray)series["time"]!).Select(v => (double)v!).ToArray();
            var h = ((JsonArray)series["channels"]![0]!["values"]!).Select(v => (double)v!).ToArray();
            double At(double time)
            {
                int k = Array.BinarySearch(t, time);
                if (k >= 0) return h[k];
                k = ~k;
                if (k <= 0) return h[0];
                if (k >= t.Length) return h[^1];
                return h[k - 1] + (h[k] - h[k - 1]) * (time - t[k - 1]) / (t[k] - t[k - 1]);
            }

            // the real sensor reads 3 mm high, and a second sensor sees the fall 20 ms late; sampled at 100 Hz on its own clock
            var csv = new StringBuilder("time,height,late\n");
            for (double time = 0.03; time < 0.57; time += 0.01)
                csv.Append(time.ToString("R", CultureInfo.InvariantCulture)).Append(',').Append((At(time) + 0.003).ToString("R", CultureInfo.InvariantCulture))
                   .Append(',').Append(At(time - 0.02).ToString("R", CultureInfo.InvariantCulture)).Append('\n');
            string file = Path.Combine(_dir, "real.csv");
            File.WriteAllText(file, csv.ToString());

            var r = Ok(s, "analysis.compare", "{\"path\":" + Q(file) + ",\"channels\":{\"height\":\"" + z + "\",\"late\":\"" + z + "\"},"
                + "\"tolerance\":{\"height\":0.005,\"late\":0.001},\"out\":" + Q(Path.Combine(_dir, "out")) + "}");
            _out.WriteLine(r.ToJsonString());
            var height = r["channels"]![0]!;
            Assert.Equal(-0.003, (double)height["bias"]!, 4);   // the simulation reads 3 mm lower
            Assert.Equal(0.003, (double)height["rms"]!, 4);
            Assert.True((double)height["correlation"]! > 0.999);
            Assert.InRange((double)height["lag_s"]!, -0.002, 0.002);
            Assert.True((bool)height["passed"]!);

            var late = r["channels"]![1]!;
            Assert.InRange((double)late["lag_s"]!, -0.024, -0.016);   // the simulation 20 ms ahead of the late sensor
            Assert.False((bool)late["passed"]!);
            Assert.False((bool)r["passed"]!);

            var files = ((JsonArray)r["files"]!).Select(f => (string)f!).ToList();
            string junit = File.ReadAllText(files.Single(f => f.EndsWith("junit.xml", StringComparison.Ordinal)));
            Assert.Contains("failures=\"1\"", junit);
            Assert.Contains("| height |", File.ReadAllText(files.Single(f => f.EndsWith("report.md", StringComparison.Ordinal))));
            Assert.Equal(55, File.ReadAllLines(files.Single(f => f.EndsWith("comparison-height.csv", StringComparison.Ordinal))).Length);

            // [tablo-oku] the same recording from a logger that counts milliseconds and writes decimal commas between tabs
            var other = new StringBuilder("t_ms\theight\r\n");
            for (double time = 0.03; time < 0.57; time += 0.01)
                other.Append((time * 1000).ToString("R", CultureInfo.InvariantCulture).Replace('.', ',')).Append('\t').Append((At(time) + 0.003).ToString("R", CultureInfo.InvariantCulture).Replace('.', ',')).Append("\r\n");
            string tabbed = Path.Combine(_dir, "logger.txt");
            File.WriteAllText(tabbed, other.ToString());
            var same = Ok(s, "analysis.compare", "{\"path\":" + Q(tabbed) + ",\"time_column\":\"t_ms\",\"channels\":{\"height\":\"" + z + "\"}}")["channels"]![0]!;
            Assert.Equal((int)height["samples"]!, (int)same["samples"]!);
            Assert.Equal((double)height["rms"]!, (double)same["rms"]!, 9);
            Assert.Equal((double)height["lag_s"]!, (double)same["lag_s"]!, 6);

            Assert.Equal("invalid_param", (string)Request(s, "analysis.compare", "{\"path\":" + Q(file) + ",\"channels\":{\"nope\":\"" + z + "\"}}")["error"]!["data"]!["reason"]!);
            Assert.Equal("unknown_channel", (string)Request(s, "analysis.compare", "{\"path\":" + Q(file) + ",\"channels\":{\"height\":\"no/such\"}}")["error"]!["data"]!["reason"]!);
        }

        /// <summary>[tablo-oku] The columns keep their names as written; a cell without a number is left out, not its row.</summary>
        [Theory]
        [InlineData("time,z,Motor current (A)\n0,1.5,0.1\n0.5,1234.5,\n1,nan,0.3\n")]
        [InlineData("time;z;Motor current (A)\r\n0;1,5;0,1\r\n0,5;1.234,5;\r\n1;-;0,3\r\n")]
        [InlineData("time\tz\tMotor current (A)\n0\t1,5\t0,1\n0,5\t1234,5\t\n1\t\t0,3\n")]
        [InlineData("\"time\",\"z\",\"Motor current (A)\"\n\"0\",\"1.5\",\"0.1\"\n\"0.5\",\"1,234.5\",\"\"\n\"1\",\"\",\"0.3\"\n")]
        [InlineData("# run 12\n# time,z,Motor current (A)\n0,1.5,0.1\n0.5,1234.5,\n1,,0.3\n")]
        [InlineData("time,z,Motor current (A)\n(ms),(mm),(A)\n\n0,1.5,0.1\n500,1234.5,\n1000,,0.3\n")]
        public void ARecordingsColumnsAreReadAsWritten(string text)
        {
            var r = RobotTwin.CoreSim.Analysis.Reports.RecordingComparison.ReadCsv(text);
            Assert.Equal(new[] { "0", "1" }, RobotTwin.CoreSim.Analysis.Reports.RecordingComparison.ReadCsv("# two columns\n0,1\n5,6\n").Keys);   // names that are numbers
            Assert.Equal(new[] { "time", "z", "Motor current (A)" }, r.Keys);
            Assert.Equal(new[] { 0, 0.5, 1 }, r["time"]);
            Assert.Equal(new[] { 1.5, 1234.5, double.NaN }, r["z"]);
            Assert.Equal(new[] { 0.1, double.NaN, 0.3 }, r["Motor current (A)"]);
        }

        [Fact]
        public void AFastLoggersRecordingIsComparedQuickly()
        {
            // a 50 kHz logger: the lag search must not try every one of its 25 000 sample steps within half a second
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[0,0,0.8],\"name\":\"Kutu\"}]}");
            Ok(s, "analysis.run", "{\"seconds\":0.6,\"accuracy\":\"fast\",\"rate\":500}");
            string z = ((JsonArray)Ok(s, "analysis.channels", "{\"prefix\":\"body/\"}")).Select(c => (string)c!["name"]!).First(n => n.EndsWith("/pz", StringComparison.Ordinal));
            var series = Ok(s, "analysis.channel", "{\"name\":\"" + z + "\",\"max\":5000}");
            var t = ((JsonArray)series["time"]!).Select(v => (double)v!).ToArray();
            var h = ((JsonArray)series["channels"]![0]!["values"]!).Select(v => (double)v!).ToArray();
            double At(double time)
            {
                int k = Array.BinarySearch(t, time);
                if (k >= 0) return h[k];
                k = ~k;
                if (k <= 0) return h[0];
                if (k >= t.Length) return h[^1];
                return h[k - 1] + (h[k] - h[k - 1]) * (time - t[k - 1]) / (t[k] - t[k - 1]);
            }

            var csv = new StringBuilder("time,late\n");
            for (int i = 0; i < 27000; i++)
            {
                double time = 0.03 + i * 2e-5;
                csv.Append(time.ToString("R", CultureInfo.InvariantCulture)).Append(',').Append(At(time - 0.02).ToString("R", CultureInfo.InvariantCulture)).Append('\n');
            }

            string file = Path.Combine(_dir, "fast.csv");
            File.WriteAllText(file, csv.ToString());
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var late = Ok(s, "analysis.compare", "{\"path\":" + Q(file) + ",\"channels\":{\"late\":\"" + z + "\"}}")["channels"]![0]!;
            _out.WriteLine(clock.ElapsedMilliseconds + " ms: " + late.ToJsonString());
            Assert.Equal(27000, (int)late["samples"]!);
            Assert.InRange((double)late["lag_s"]!, -0.0205, -0.0195);
            Assert.True(clock.Elapsed.TotalSeconds < 3, clock.ElapsedMilliseconds + " ms");   // was 7.4 s trying every step; now 0.2 s
        }
    }
}
