using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [cf-aktuator] A Peltier module's S, R and K from its datasheet, and at ΔT = 0 it pumps its Qmax; a cartridge heater
    /// out of its block runs away as a real one does (its power is not a heat path to the room, as a resistor's rating is).
    /// </summary>
    public class HeaterPeltierTests
    {
        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Fact]
        public void APeltierModulePumpsItsQmaxAtNoTemperatureDifference()
        {
            // TEC1-12706: Vmax 14.4 V, Imax 6.4 A, ΔTmax 66 K, Qmax 50 W at Th 25 °C → S 48.3 mV/K, R 2.06 Ω, K 0.54 W/K
            var (s, r, k, _) = Peltier.FromDatasheet(14.4, 6.4, 66, 50, 25);
            Assert.Equal(0.0483, s, 4);
            Assert.Equal(2.059, r, 3);
            Assert.Equal(0.544, k, 3);
            using var api = new ApiSession();
            Ok(api, "circuit.new");
            Ok(api, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"psu-12v\"},{\"op\":\"add_part\",\"part\":\"tec1-12706\"},{\"op\":\"connect\",\"a\":\"V1.+\",\"b\":\"TEC1.+\"},{\"op\":\"net\",\"pins\":[\"TEC1.-\",\"V1.-\"],\"name\":\"GND\"}]}");
            Ok(api, "circuit.run", "{\"firmware\":false}");
            Ok(api, "sim.step", "{\"dt\":0.01,\"steps\":5}");
            var sig = Ok(api, "circuit.part", "{\"ref\":\"TEC1\"}")["devices"]![0]!["signals"]!;
            double i = (double)sig["I"]!, qc = (double)sig["QC"]!, qh = (double)sig["QH"]!, p = (double)sig["PIN"]!;
            Assert.InRange(i, 5.6, 5.85);   // 12 V over 2.06 Ω, less the supply's own drop
            Assert.InRange(qc, 47, 50);    // the datasheet's Qmax is 50 W, at 6.4 A
            Assert.Equal(qc + p, qh, 6);   // the hot face takes the pumped heat and all the power
        }

        [Fact]
        public void ACartridgeHeaterOutOfItsBlockKeepsHeatingPastWhereAResistorWouldStop()
        {
            using var api = new ApiSession();
            Ok(api, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            var ids = (JsonArray)Ok(api, "world.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"psu-12v\",\"name\":\"P\"},{\"op\":\"add_part\",\"part\":\"heater-12v-40w\",\"name\":\"H\",\"position\":[0.1,0,0]},"
                + "{\"op\":\"connect\",\"a\":\"P:+\",\"b\":\"H:A\",\"awg\":18},{\"op\":\"connect\",\"a\":\"P:-\",\"b\":\"H:B\",\"awg\":18}]}")["ids"]!;
            string h = (string)ids[1]!;
            // 37 W into a Ø6 × 20 mm stainless sheath (4.5 g at 500 J/kgK: some 16 K/s at first): no steady state below a few
            // hundred °C in still air; out of its block it passes its 450 °C within the minute and burns open
            double hottest = 0;
            JsonNode state = null!;
            for (int k = 0; k < 60; k++)
            {
                Ok(api, "sim.step", "{\"dt\":0.05,\"steps\":20}");
                state = Ok(api, "circuit.part", "{\"ref\":\"" + h + "\"}");
                hottest = System.Math.Max(hottest, (double)state["temperature"]!);
            }

            Assert.True(hottest > 400, "the cartridge heats far past where a 40 W resistor would stop: " + hottest);
            Assert.True(hottest >= 450 || state.ToJsonString().Contains("true", System.StringComparison.Ordinal), "and burns out within the minute: " + state.ToJsonString());
        }
    }
}
