using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// A NEMA 17 held by an A4988 (1 A limit) on a 12 V bench supply, built and run through the API as a user would. The
    /// supply held 12 V only on a plain source: on the bench supply, which cannot sink current, its terminals started at
    /// −78 V and swung to +341 V, and the windings carried 25 mA. Now from its operating point and from rest (the output
    /// switched on into the driver), stepped at 1 ms, it holds 12 V and 0.707 A a phase, and the rotor stops.
    /// </summary>
    public class ApiStepperSupplyTests
    {
        private readonly ITestOutputHelper _out;

        public ApiStepperSupplyTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Call(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!;
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static JsonNode Signals(ApiSession s, string part) =>
            Call(s, "circuit.part", "{\"ref\":\"" + part + "\"}")["devices"]!.AsArray().First(d => (string)d!["id"]! == part)!["signals"]!;

        [Theory]
        [InlineData("bench-psu", "steady", "3")]
        [InlineData("bench-psu", "rest", "3")]
        [InlineData("bench-psu", "rest", "0.3")]
        [InlineData("dc-source", "steady", "3")]
        public void ABenchSupplyHoldsAStepperAtTwelveVolts(string supply, string start, string limit)
        {
            using var s = new ApiSession();
            Call(s, "circuit.new");
            Call(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"" + supply + "\",\"ref\":\"PS1\",\"params\":{\"voltage\":\"12\",\"ilimit\":\"" + limit + "\"}},"
                + "{\"op\":\"add_part\",\"part\":\"dc-source\",\"ref\":\"V2\",\"params\":{\"voltage\":\"5\"}},"
                + "{\"op\":\"add_part\",\"part\":\"a4988\",\"ref\":\"U1\",\"params\":{\"imax\":\"1.0\"}},"
                + "{\"op\":\"add_part\",\"part\":\"nema17-17hs4401\",\"ref\":\"M1\"},"
                + "{\"op\":\"net\",\"pins\":[\"PS1.-\",\"V2.-\",\"U1.GND\",\"U1.GND2\",\"U1.EN\",\"U1.MS1\",\"U1.MS2\",\"U1.MS3\",\"U1.STEP\",\"U1.DIR\"],\"name\":\"GND\"},"
                + "{\"op\":\"net\",\"pins\":[\"PS1.+\",\"U1.VMOT\"],\"name\":\"VM\"},"
                + "{\"op\":\"net\",\"pins\":[\"V2.+\",\"U1.VDD\",\"U1.RST\",\"U1.SLP\"],\"name\":\"5V\"},"
                + "{\"op\":\"connect\",\"a\":\"U1.1A\",\"b\":\"M1.A+\"},{\"op\":\"connect\",\"a\":\"U1.1B\",\"b\":\"M1.A-\"},"
                + "{\"op\":\"connect\",\"a\":\"U1.2A\",\"b\":\"M1.B+\"},{\"op\":\"connect\",\"a\":\"U1.2B\",\"b\":\"M1.B-\"}]}");
            Call(s, "circuit.run", "{\"start\":\"" + start + "\"}");
            double low = 99, high = -99;
            for (int k = 0; k < 300; k++)
            {
                Call(s, "sim.step", "{\"dt\":0.001,\"steps\":1}");
                double v = (double)Call(s, "circuit.voltage", "{\"node\":\"VM\"}");
                if (k >= 100) { low = System.Math.Min(low, v); high = System.Math.Max(high, v); }
            }

            var m = Signals(s, "M1");
            var ps = Signals(s, "PS1");
            double ia = (double)m["IA"]!, ib = (double)m["IB"]!, rpm = (double)m["RPM"]!, draw = (double)ps["I"]!;
            _out.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0} {1} {2} A: VM {3:0.000}..{4:0.000} V, phases {5:0.000} / {6:0.000} A, {7:0.000} rpm, supply {8:0.000} A",
                supply, start, limit, low, high, ia, ib, rpm, draw));
            Assert.InRange(low, 11.9, 12.05);
            Assert.InRange(high, 11.9, 12.05);
            Assert.InRange(ia, 0.69, 0.72);
            Assert.InRange(ib, 0.69, 0.72);
            Assert.InRange(rpm, -0.5, 0.5);
            // the windings' copper (2 × 0.5 A² × 1.5 Ω) and the bridge's R_on·i² and logic: about 2.1 W from 12 V
            Assert.InRange(draw, 0.15, 0.19);
        }
    }
}
