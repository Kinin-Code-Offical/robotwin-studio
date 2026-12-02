using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [rest-start] circuit.run and world.load take start: "rest" | "steady". From rest a 10 kΩ, 100 µF RC on a 9 V cell
    /// charges as V(1 − e^(−t/RC)) (6.07 V after one time constant); from its operating point it is full at once.
    /// </summary>
    public class ApiRestStartTests
    {
        private static JsonObject Request(ApiSession s, string method, string paramsJson = "{}") =>
            JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!.AsObject();

        private static double CapAfter(string start, double seconds)
        {
            using var s = new ApiSession();
            Assert.Null(Request(s, "circuit.new")["error"]);
            Assert.Null(Request(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"bat-9v\"},{\"op\":\"add_part\",\"part\":\"resistor\",\"params\":{\"resistance\":\"10k\"}},"
                + "{\"op\":\"add_part\",\"part\":\"capacitor\",\"params\":{\"capacitance\":\"100u\"}},{\"op\":\"connect\",\"a\":\"BT1.+\",\"b\":\"R1.A\"},"
                + "{\"op\":\"connect\",\"a\":\"R1.B\",\"b\":\"C1.A\",\"net\":\"VC\"},{\"op\":\"net\",\"pins\":[\"C1.B\",\"BT1.-\"],\"name\":\"GND\"}]}")["error"]);
            Assert.Null(Request(s, "circuit.run", "{\"firmware\":false" + (start.Length > 0 ? ",\"start\":\"" + start + "\"" : string.Empty) + "}")["error"]);
            int steps = (int)System.Math.Round(seconds / 1e-3);
            Assert.Null(Request(s, "sim.step", "{\"dt\":0.001,\"steps\":" + steps + "}")["error"]);
            return (double)Request(s, "circuit.voltage", "{\"node\":\"VC\"}")["result"]!;
        }

        [Fact]
        public void FromRestTheCapacitorChargesAndFromSteadyItIsFull()
        {
            Assert.InRange(CapAfter("rest", 0.001), 0, 0.05);
            double tau = CapAfter("rest", 1.0);
            Assert.InRange(tau, 5.9, 6.2);   // 9.6 V open-circuit × (1 − 1/e) = 6.07 V, less the cell's sag
            Assert.InRange(CapAfter("steady", 0.001), 9.0, 9.7);
            Assert.InRange(CapAfter("", 0.001), 9.0, 9.7);   // steady is the default
        }

        [Fact]
        public void AnyOtherStartIsRefused()
        {
            using var s = new ApiSession();
            var r = Request(s, "world.load", "{\"example\":\"empty\",\"start\":\"cold\"}");
            Assert.Equal("invalid_param", (string)r["error"]!["data"]!["reason"]!);
            Assert.Contains("rest | steady", (string)r["error"]!["message"]!);
            Assert.Null(Request(s, "world.load", "{\"example\":\"empty\",\"firmware\":false,\"start\":\"rest\"}")["error"]);
        }
    }
}
