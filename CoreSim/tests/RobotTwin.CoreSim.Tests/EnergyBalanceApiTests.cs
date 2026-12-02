using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [cf-enerji-defteri] energy.balance gives a world's books: a cell into a 10 Ω resistor balances to a few hundredths of
    /// a per cent, and a coupling switched off leaves the two accounts it joins short by exactly what it moves: the audit
    /// catches a coupling that books nothing.
    /// </summary>
    public class EnergyBalanceApiTests
    {
        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static JsonNode Run(string mute)
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"bat-4aa\",\"name\":\"P\"},{\"op\":\"add_part\",\"part\":\"res-10R-2W\",\"name\":\"R\",\"position\":[0.1,0,0]},"
                + "{\"op\":\"connect\",\"a\":\"P:+\",\"b\":\"R:A\"},{\"op\":\"connect\",\"a\":\"P:-\",\"b\":\"R:B\"}]}");
            Ok(s, "energy.balance", "{\"reset\":true" + (mute.Length > 0 ? ",\"mute\":[\"" + mute + "\"]" : string.Empty) + "}");
            Ok(s, "sim.step", "{\"dt\":0.05,\"steps\":600}");
            return Ok(s, "energy.balance");
        }

        private static double Short(JsonNode b, string account) => (double)((JsonArray)b["accounts"]!).First(a => (string)a!["account"]! == account)!["unaccounted_j"]!;

        private static double Site(JsonNode b, string site) => (double)((JsonArray)b["sites"]!).First(x => (string)x!["site"]! == site)!["joules"]!;

        [Fact]
        public void ABalancedWorldAndACouplingSwitchedOff()
        {
            var all = Run("");
            Assert.True((double)all["unaccounted_share"]! < 0.002, "a cell into a resistor balances: " + all["unaccounted_share"]);
            double loss = Site(all, "part loss"), wire = Site(all, "cable");
            Assert.True(loss > 50 && wire > 0.5, $"the resistor took {loss} J, the cables {wire} J");
            Assert.Equal("parça kaybı", (string)((JsonArray)all["sites"]!).First(x => (string)x!["site"]! == "part loss")!["site_tr"]!);

            var noLoss = Run("part loss");
            Assert.Equal(-loss, Short(noLoss, "electrical"), 0);   // the circuit gave it and did not say where
            Assert.Equal(loss, Short(noLoss, "thermal"), 0);       // the parts warmed by it without being given it
            Assert.Equal("part loss", (string)((JsonArray)noLoss["muted"]!)[0]!);

            var noWire = Run("cable");
            Assert.InRange(Short(noWire, "electrical"), -wire * 1.02, -wire * 0.98);
        }

        [Fact]
        public void AnUnknownSiteIsRefusedAndACircuitHasNoBooks()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"energy.balance\",\"params\":{\"mute\":[\"cabel\"]}}")!)!;
            Assert.Contains("did you mean 'cable'?", (string)r["error"]!["message"]!);
            using var c = new ApiSession();
            Ok(c, "circuit.new");
            Ok(c, "circuit.run", "{\"firmware\":false}");
            var e = JsonNode.Parse(c.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"energy.balance\",\"params\":{}}")!)!;
            Assert.NotNull(e["error"]);
        }
    }
}
