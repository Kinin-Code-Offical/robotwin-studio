using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware.Esp32;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [hazir-devre-api] The app's ready circuits through the API: each opens by its name, its board runs its program, and nothing in it
    /// fails on its own. (That each loads, steps and comes back from a checkpoint to the bit: ApiTemplateTests, ApiCheckpointTests.)
    /// </summary>
    public class CircuitExampleTests
    {
        private readonly ITestOutputHelper _out;

        public CircuitExampleTests(ITestOutputHelper output) => _out = output;

        private static JsonObject Request(ApiSession s, string method, string paramsJson = "{}") =>
            JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!.AsObject();

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = Request(s, method, paramsJson);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        public static IEnumerable<object[]> Names() => CircuitExamples.Names.Select(n => new object[] { n });

        [Theory]
        [MemberData(nameof(Names))]
        public void AReadyCircuitRunsWithoutAFailureOfItsOwn(string name)
        {
            using var s = ApiSnapshotTests.WithFirmware(Esp32SketchCache.Builder(), Esp32SketchCache.Builder(target: "rp2040"));
            var circuit = Ok(s, "world.load", "{\"example\":\"" + name + "\",\"world\":false}");
            Assert.Equal("circuit", (string)circuit["kind"]!);
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":100}");
            var events = ((JsonArray)Ok(s, "events.poll")).Select(e => e!).ToList();
            foreach (var e in events) _out.WriteLine(e.ToJsonString());
            Assert.DoesNotContain(events, e => (string?)e["kind"] == "failure" || (string?)e["code"] == EventCodes.CompilerWarning);
            foreach (var board in Ok(s, "sim.status")["boards"]!.AsArray())
                if ((string?)board!["mcu"] == "atmega328p" || Esp32SketchCompiler.IsToolchainAvailable) Assert.Equal(BoardInfo.Runs, (string?)board["state"]);
        }

        /// <summary>A name that is a world's too is the world, as before; "world": false is the circuit. A circuit asked for as a world says what it is.</summary>
        [Fact]
        public void ANameAWorldSharesIsTheWorldUnlessTheCircuitIsAskedFor()
        {
            Assert.Equal(new[] { "esp32-neopixel" }, CircuitExamples.Names.Intersect(Sandbox.WorldCatalog.Names));
            using var s = new ApiSession();
            Assert.Equal("world", (string)Ok(s, "world.load", "{\"example\":\"esp32-neopixel\",\"firmware\":false}")["kind"]!);
            Assert.Equal("circuit", (string)Ok(s, "world.load", "{\"example\":\"esp32-neopixel\",\"firmware\":false,\"world\":false}")["kind"]!);
            Assert.Contains("'rc-filter' is a circuit", (string)Request(s, "world.load", "{\"example\":\"rc-filter\",\"world\":true}")["error"]!["message"]!);
        }

        /// <summary>
        /// The RC filter's output, a 200 Hz square wave of 5 V through the generator's 50 Ω, 1 kΩ and 1 µF, swings by 5·tanh(T/4RC): the closed form.
        /// </summary>
        [Fact]
        public void TheRcFiltersSwingIsTheClosedForms()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"rc-filter\"}");
            Ok(s, "sim.step", "{\"dt\":0.05}");
            double high = double.MinValue, low = double.MaxValue;
            for (int i = 0; i < 1000; i++)
            {
                Ok(s, "sim.step", "{\"dt\":0.00001}");
                double y = Volts(s, "OUTPUT");
                (high, low) = (System.Math.Max(high, y), System.Math.Min(low, y));
            }

            double swing = 5 * System.Math.Tanh(1 / (4 * 200 * 1050 * 1e-6));
            _out.WriteLine($"{low:F4} … {high:F4} V, a swing of {high - low:F4} V; by the closed form {swing:F4} V");
            Assert.InRange(high - low, swing * 0.998, swing * 1.002);
        }

        private static double Volts(ApiSession s, string net) => (double)Ok(s, "circuit.voltage", "{\"node\":\"" + net + "\"}");
    }
}
