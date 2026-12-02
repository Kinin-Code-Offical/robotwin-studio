using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d7-8] A part-value sweep: a divider's output against its lower resistor (by decades) and a potentiometer's wiper along
    /// its travel, each point the circuit's operating point, the draft left as it was.
    /// </summary>
    public class ParameterSweepTests
    {
        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!;
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static string Error(ApiSession s, string method, string paramsJson)
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!;
            Assert.True(r["error"] != null, method + " should be refused");
            return (string)r["error"]!["message"]!;
        }

        [Fact]
        public void ADividersOutputFollowsItsLowerResistor()
        {
            using var s = new ApiSession();
            Ok(s, "circuit.new");
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"dc-source\",\"params\":{\"voltage\":\"10\",\"rs\":\"0\"}},"
                + "{\"op\":\"add_part\",\"part\":\"resistor\",\"params\":{\"resistance\":\"1k\"}},{\"op\":\"add_part\",\"part\":\"resistor\",\"params\":{\"resistance\":\"4k7\"}},"
                + "{\"op\":\"connect\",\"a\":\"V1.+\",\"b\":\"R1.A\",\"net\":\"IN\"},{\"op\":\"connect\",\"a\":\"R1.B\",\"b\":\"R2.A\",\"net\":\"OUT\"},"
                + "{\"op\":\"net\",\"pins\":[\"R2.B\",\"V1.-\"],\"name\":\"GND\"}]}");
            var sweep = Ok(s, "circuit.param_sweep", "{\"ref\":\"R2\",\"param\":\"resistance\",\"from\":100,\"to\":10000,\"points\":21,\"log\":true,\"nets\":[\"OUT\"]}");
            var x = ((JsonArray)sweep["values"]!).Select(v => (double)v!).ToArray();
            var outV = ((JsonArray)sweep["nets"]!["OUT"]!).Select(v => (double)v!).ToArray();
            var i = ((JsonArray)sweep["current"]!).Select(v => (double)v!).ToArray();
            Assert.Equal(1000, x[10], 6);   // by decades: the middle of 100 … 10k is 1k
            for (int k = 0; k < x.Length; k++)
            {
                Assert.Equal(10 * x[k] / (1000 + x[k]), outV[k], 2);
                Assert.Equal(outV[k] / x[k], Math.Abs(i[k]), 4);   // the swept resistor's own current
            }

            // the draft keeps its 4k7
            var r2 = ((JsonArray)Ok(s, "circuit.netlist")["parts"]!).First(p => (string)p!["ref"]! == "R2")!;
            Assert.Equal("4k7", (string)r2["params"]!["resistance"]!);
            Assert.Contains("did you mean", Error(s, "circuit.param_sweep", "{\"ref\":\"R2\",\"param\":\"resistanse\",\"from\":1,\"to\":2}"));
        }

        [Fact]
        public void APotentiometersWiperRunsAlongItsTravel()
        {
            using var s = new ApiSession();
            Ok(s, "circuit.new");
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"dc-source\",\"params\":{\"voltage\":\"5\",\"rs\":\"0\"}},{\"op\":\"add_part\",\"part\":\"potentiometer\"},"
                + "{\"op\":\"connect\",\"a\":\"V1.+\",\"b\":\"RV1.A\",\"net\":\"TOP\"},{\"op\":\"net\",\"pin\":\"RV1.W\",\"name\":\"WIPER\"},"
                + "{\"op\":\"net\",\"pins\":[\"RV1.B\",\"V1.-\"],\"name\":\"GND\"}]}");
            var sweep = Ok(s, "circuit.param_sweep", "{\"ref\":\"RV1\",\"param\":\"position\",\"from\":0,\"to\":1,\"points\":11,\"nets\":[\"WIPER\"]}");
            var w = ((JsonArray)sweep["nets"]!["WIPER"]!).Select(v => (double)v!).ToArray();
            Assert.Equal(2.5, w[5], 2);   // the middle
            Assert.True(Math.Abs(w[10] - w[0]) > 4.9, "end to end: the whole 5 V");
            for (int k = 1; k < w.Length; k++) Assert.True(Math.Sign(w[k] - w[k - 1]) == Math.Sign(w[10] - w[0]), "monotonic along its travel");
        }
    }
}
