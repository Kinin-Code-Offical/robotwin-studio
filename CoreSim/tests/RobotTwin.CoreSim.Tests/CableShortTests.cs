using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [cable-heat] A 3S LiPo shorted through 20 cm of wire, as a slip of a battery lead does. A cable heats with its own
    /// copper and insulation: AWG 30 (0.05 mm²) burns within milliseconds, AWG 12 (3.3 mm²) carries the short for seconds.
    /// Every cable had a 4 s time constant at its rating and a Dupont socket's 25 mΩ at each end, so AWG 12 burnt under a
    /// second while its contacts made eight times the heat of its copper. [tel-isinma] Burnt is its insulation burnt off
    /// (300 °C); the copper melts through later, or not at all below its fusing current.
    /// </summary>
    public class CableShortTests
    {
        private readonly ITestOutputHelper _out;

        public CableShortTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!;
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        /// <summary>
        /// When the cable burnt (its insulation, s; NaN: it held for <paramref name="seconds"/>), when its copper melted through
        /// (NaN: it did not) and its current at the start (A).
        /// </summary>
        private (double BurntAt, double MeltedAt, double Current) Short(int awg, double seconds, double dt)
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"bat-3s-lipo\",\"name\":\"Bat\"},{\"op\":\"connect\",\"a\":\"Bat:+\",\"b\":\"Bat:-\",\"awg\":" + awg + ",\"length\":0.2}]}");
            double first = double.NaN, burnt = double.NaN, melted = double.NaN;
            for (double t = dt; t <= seconds + 1e-9 && double.IsNaN(melted); t += dt)
            {
                Ok(s, "sim.step", "{\"dt\":" + dt.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\"steps\":1}");
                var c = ((JsonArray)Ok(s, "cable.list"))[0]!;
                if (double.IsNaN(first)) first = (double)c["current_a"]!;
                if (double.IsNaN(burnt) && (bool)c["burnt"]!) burnt = t;
                if ((bool)c["melted"]!) melted = t;
            }

            _out.WriteLine($"AWG {awg}: {first:0} A, insulation burnt at {burnt:0.000} s, copper melted at {melted:0.000} s (of {seconds} s)");
            return (burnt, melted, first);
        }

        [Fact]
        public void AThinLeadBurnsInMillisecondsAndABatteryLeadInSeconds()
        {
            var thin = Short(30, 1.0, 0.002);
            Assert.InRange(thin.Current, 50, 90);   // 11.1 V over the pack's 60 mΩ, 2 × 25 mΩ of Dupont and 68 mΩ of copper
            Assert.InRange(thin.BurntAt, 0.02, 0.15);   // ≈ 5 kK/s to 300 °C in its 0.09 g of copper and its insulation
            Assert.InRange(thin.MeltedAt, thin.BurntAt, 1.0);   // seven times its fusing current: the copper parts soon after
            var thick = Short(12, 8, 0.05);
            Assert.InRange(thick.Current, 150, 230);   // the pack's resistance holds it: the lead and its XT60s are 1.6 mΩ
            Assert.InRange(thick.BurntAt, 1.5, 7);   // ≈ 40 K/s at 200 A in its 2.3 g of copper and 1.1 g of PVC
            Assert.True(double.IsNaN(thick.MeltedAt), "below its ≈ 235 A fusing current (Preece) the copper holds");
        }

        [Fact]
        public void AThickWiresPlugIsSizedForIt()
        {
            Assert.Equal(WorldCable.PlugContactResistance, WorldCable.PlugContactFor(24), 9);
            Assert.Equal(WorldCable.PlugContactResistance, WorldCable.PlugContactFor(22), 9);
            Assert.InRange(WorldCable.PlugContactFor(16), 0.001, 0.0025);   // an XT30
            Assert.InRange(WorldCable.PlugContactFor(12), 0.0003, 0.0006);   // an XT60
            // copper and PVC of 1 m: AWG 12 ≈ 11.4 + 5.7 J/K, AWG 30 ≈ 0.18 + 0.4 J/K
            Assert.InRange(WorldCable.HeatCapacity(12, 1), 14, 20);
            Assert.InRange(WorldCable.HeatCapacity(30, 1), 0.4, 0.8);
        }
    }
}
