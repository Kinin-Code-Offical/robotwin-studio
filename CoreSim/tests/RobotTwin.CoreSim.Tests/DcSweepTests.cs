using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d7-8] A DC sweep (circuit.dc_sweep, SPICE's .DC): a divider follows its source on a straight line, a diode behind a
    /// resistor holds near 0.6–0.7 V once it conducts and its current is what the resistor's drop says, and the source's
    /// value is given back as it was.
    /// </summary>
    public class DcSweepTests
    {
        private readonly ITestOutputHelper _out;

        public DcSweepTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            var r = JsonNode.Parse(s.Handle(line)!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Fact]
        public void ADiodesCurveAndADividersLine()
        {
            using var s = new ApiSession();
            Ok(s, "circuit.new");
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"psu-5v\"},{\"op\":\"add_part\",\"part\":\"resistor\",\"params\":{\"resistance\":\"1k\"}},{\"op\":\"add_part\",\"part\":\"1n4148\"},"
                + "{\"op\":\"add_part\",\"part\":\"resistor\",\"params\":{\"resistance\":\"10k\"}},{\"op\":\"add_part\",\"part\":\"resistor\",\"params\":{\"resistance\":\"10k\"}},"
                + "{\"op\":\"connect\",\"a\":\"V1.+\",\"b\":\"R1.A\",\"net\":\"VIN\"},{\"op\":\"connect\",\"a\":\"R1.B\",\"b\":\"D1.A\",\"net\":\"VD\"},"
                + "{\"op\":\"connect\",\"a\":\"V1.+\",\"b\":\"R2.A\"},{\"op\":\"connect\",\"a\":\"R2.B\",\"b\":\"R3.A\",\"net\":\"MID\"},"
                + "{\"op\":\"net\",\"pins\":[\"D1.K\",\"R3.B\",\"V1.-\"],\"name\":\"GND\"}]}");
            var r = Ok(s, "circuit.dc_sweep", "{\"source\":\"V1\",\"from\":0,\"to\":5,\"points\":51,\"nets\":[\"VD\",\"MID\"]}");
            Assert.Equal(0, (int)r["failed"]!);
            var v = ((JsonArray)r["values"]!).Select(x => (double)x!).ToArray();
            var vd = ((JsonArray)r["nets"]!["VD"]!).Select(x => (double)x!).ToArray();
            var mid = ((JsonArray)r["nets"]!["MID"]!).Select(x => (double)x!).ToArray();
            var i = ((JsonArray)r["current"]!).Select(x => (double)x!).ToArray();
            Assert.Equal(51, v.Length);
            Assert.Equal(5.0, v[^1], 9);
            _out.WriteLine($"at 5 V: V_D {vd[^1]:F4} V, I {i[^1] * 1000:F3} mA; at 0.3 V: V_D {vd[3]:F4}");
            // the divider is half the source everywhere
            for (int k = 0; k < v.Length; k++) Assert.Equal(v[k] / 2, mid[k], 3);
            // below its knee the diode takes nearly all of the source; above it, it holds ~0.6–0.75 V
            Assert.True(v[3] - vd[3] < 0.01, "0.3 V: the diode barely conducts");
            Assert.InRange(vd[^1], 0.6, 0.75);
            // the source's current: the diode branch (5 − V_D)/1 kΩ and the divider 5 V/20 kΩ
            Assert.Equal((5 - vd[^1]) / 1000 + 5.0 / 20000, i[^1], 5);
            // the curve rises all the way
            for (int k = 1; k < vd.Length; k++) Assert.True(vd[k] >= vd[k - 1] - 1e-9);

            // the draft and the source as they were: the run after the sweep still sees 5 V
            Ok(s, "circuit.run", "{\"firmware\":false}");
            Ok(s, "sim.step", "{\"dt\":0.001,\"steps\":5}");
            Assert.Equal(2.5, (double)Ok(s, "circuit.voltage", "{\"node\":\"MID\"}"), 3);
        }

        [Fact]
        public void AnUnknownSourceOrNetAndEqualEndsAreRefused()
        {
            using var s = new ApiSession();
            Ok(s, "circuit.new");
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"psu-5v\"},{\"op\":\"add_part\",\"part\":\"resistor\"},{\"op\":\"connect\",\"a\":\"V1.+\",\"b\":\"R1.A\",\"net\":\"OUT\"},{\"op\":\"net\",\"pins\":[\"R1.B\",\"V1.-\"],\"name\":\"GND\"}]}");
            string Fail(string p) => (string)JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"circuit.dc_sweep\",\"params\":" + p + "}")!)!["error"]!["message"]!;
            Assert.Contains("did you mean 'V1'?", Fail("{\"source\":\"V2\",\"from\":0,\"to\":5}"));
            Assert.Contains("did you mean 'OUT'?", Fail("{\"source\":\"V1\",\"from\":0,\"to\":5,\"nets\":[\"OUTT\"]}"));
            Assert.Contains("must differ", Fail("{\"source\":\"V1\",\"from\":1,\"to\":1}"));
            Assert.Contains("2 … 10001", Fail("{\"source\":\"V1\",\"from\":0,\"to\":1,\"points\":1}"));
        }
    }
}
