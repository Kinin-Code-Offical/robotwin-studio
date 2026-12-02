using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [cf-akiskan-guc] A compressor or a hydraulic unit with L and N wired draws its motor's power from the circuit: a
    /// 750 W compressor on 230 V mains 3.26 A (five times that while it starts), a hydraulic unit blowing its relief at
    /// 100 bar what its shaft needs; a supply too weak will not start it. Left unwired it runs as before. It drew nothing
    /// from anything: a fuse, a breaker or a supply's limit never saw a 750 W motor.
    /// </summary>
    public class MotorSupplyTests
    {
        private readonly ITestOutputHelper _out;

        public MotorSupplyTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static (double Inrush, double Running, JsonNode Machine, JsonArray Events) Run(string machine, string supply, string machineParams, bool wired = true)
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            string cables = wired ? ",{\"op\":\"connect\",\"a\":\"S:+\",\"b\":\"M:L\",\"awg\":14},{\"op\":\"connect\",\"a\":\"S:-\",\"b\":\"M:N\",\"awg\":14}" : string.Empty;
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"" + machine + "\",\"name\":\"M\",\"params\":" + machineParams + "},"
                + "{\"op\":\"add_part\",\"part\":\"" + supply + "\",\"name\":\"S\",\"position\":[1,0,0],\"params\":{\"ilimit\":\"60\"}}" + cables + "]}");
            double Irms() => (double)Ok(s, "circuit.signals", "{\"prefix\":\"O2/PS1:IRMS\",\"max\":5}")["O2/PS1:IRMS"]!;
            Ok(s, "sim.step", "{\"dt\":0.005,\"steps\":30}");
            double inrush = Irms();
            Ok(s, "sim.step", "{\"dt\":0.005,\"steps\":200}");
            return (inrush, Irms(), Ok(s, "machine.get", "{\"id\":\"O1\"}"), (JsonArray)Ok(s, "events.poll"));
        }

        [Fact]
        public void ACompressorDrawsItsMotorsCurrentAndItsStart()
        {
            var (inrush, running, m, _) = Run("compressor-24l", "ac-230v-50hz", "{\"start\":\"5\"}");
            _out.WriteLine($"inrush {inrush:F2} A, running {running:F2} A");
            Assert.Equal(1, (int)m["run"]!);
            Assert.InRange(running, 3.26 * 0.97, 3.26 * 1.03);          // 750 W / 230 V
            Assert.InRange(inrush, 5 * 3.26 * 0.9, 5 * 3.26 * 1.03);    // locked-rotor current for 0.3 s
        }

        [Fact]
        public void AHydraulicUnitsCurrentFollowsThePressureItPumpsAgainst()
        {
            // 8 cm³ × 1450 rpm over the 100 bar relief: p·Q / (0.8 / 0.93) + 50 W ≈ 2.3 kW, ~10 A at 230 V
            var (_, running, m, _) = Run("hydraulic-unit-8cc", "ac-230v-50hz", "{}");
            double watts = (double)m["power"]!;
            _out.WriteLine($"running {running:F2} A, unit {watts:F0} W, pressure {(double)m["p"]!:F1} bar");
            Assert.InRange(running, watts / 230 * 0.97, watts / 230 * 1.03);
            Assert.InRange(watts, 2000, 2700);
        }

        [Fact]
        public void ASupplyTooWeakWillNotStartItAndAnUnwiredOneRunsAsBefore()
        {
            var (_, running, m, events) = Run("compressor-24l", "ac-24v-60hz", "{\"start\":\"5\"}");
            Assert.Equal(0, (int)m["run"]!);
            Assert.True(running < 0.01);
            Assert.Contains(events, e => (string?)e!["code"] == "motor_supply_low");
            var (_, _, free, _) = Run("compressor-24l", "ac-24v-60hz", "{\"start\":\"5\"}", wired: false);
            Assert.Equal(1, (int)free["run"]!);
        }
    }
}
