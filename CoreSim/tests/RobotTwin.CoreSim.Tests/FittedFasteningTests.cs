using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// A 40 W cartridge heater in a 40 × 40 × 20 mm aluminium block, as a 3D printer's hot end holds it. Fitted in the
    /// block's bore (`yuva`) its whole surface passes heat (≈ 0.87 W/K): the block warms by about 0.4 K/s and the cartridge
    /// runs some 30 K above it. Screwed to the block's face it touches 15 % of one side (0.007 W/K): the cartridge
    /// passes 400 °C within the minute while the block barely warms. Before `yuva` a world built through the API had no
    /// way to put a heater in its block.
    /// </summary>
    public class FittedFasteningTests
    {
        private readonly ITestOutputHelper _out;

        public FittedFasteningTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!;
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private (double Heater, double Block) After(string fastening, double seconds)
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            var ids = (JsonArray)Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.04,0.04,0.02],\"material\":\"aluminyum\",\"name\":\"Blok\",\"position\":[0,0,0.01]},"
                + "{\"op\":\"add_part\",\"part\":\"heater-12v-40w\",\"name\":\"H\",\"position\":[0,0,0.025]},"
                + "{\"op\":\"join\",\"a\":\"H\",\"b\":\"Blok\",\"fastening\":\"" + fastening + "\"},"
                + "{\"op\":\"add_part\",\"part\":\"psu-12v\",\"name\":\"P\",\"position\":[0.2,0,0.01]},"
                + "{\"op\":\"connect\",\"a\":\"P:+\",\"b\":\"H:A\",\"awg\":18},{\"op\":\"connect\",\"a\":\"P:-\",\"b\":\"H:B\",\"awg\":18}]}")["ids"]!;
            string block = (string)ids[0]!, heater = (string)ids[1]!;
            double hottest = 0;
            for (double t = 0; t < seconds - 1e-9; t += 1)
            {
                Ok(s, "sim.step", "{\"dt\":0.05,\"steps\":20}");
                hottest = System.Math.Max(hottest, (double)Ok(s, "circuit.part", "{\"ref\":\"" + heater + "\"}")["temperature"]!);
            }

            var temps = (JsonArray)Ok(s, "thermal.list");
            double blockC = (double)temps.First(o => (string)o!["id"]! == block)!["temperature_c"]!;
            _out.WriteLine($"{fastening}: {seconds} s, kartuş en çok {hottest:0.0} °C, blok {blockC:0.0} °C");
            return (hottest, blockC);
        }

        [Fact]
        public void ACartridgeFittedInItsBlockHeatsTheBlockAndScrewedOnItBurns()
        {
            var fitted = After("yuva", 60);
            Assert.InRange(fitted.Block, 40, 55);   // ≈ 0.4 K/s from 25 °C
            Assert.InRange(fitted.Heater - fitted.Block, 15, 45);   // 40 W across ≈ 0.87 W/K, less the block's own lag
            var screwed = After("vida-somun", 60);
            Assert.True(screwed.Heater > 400, "screwed to a face the cartridge runs away: " + screwed.Heater);
            Assert.InRange(screwed.Block, 25, 29);
        }
    }
}
