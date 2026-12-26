using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[h12] A PLC through the API: listed, read whole (I/O, variables, state) and written as an HMI writes it.</summary>
    public class ApiPlcTests
    {
        private static JsonObject Request(ApiSession s, string method, string paramsJson)
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            return JsonNode.Parse(s.Handle(line)!)!.AsObject();
        }

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = Request(s, method, paramsJson);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static string Reason(ApiSession s, string method, string paramsJson) => (string)Request(s, method, paramsJson)["error"]!["data"]!["reason"]!;

        [Fact]
        public void ThePressPlcIsReadAndWritten()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"hydraulic-press\"}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":30}");
            var list = (JsonArray)Ok(s, "plc.list");
            Assert.Single(list);
            string id = (string)list[0]!["id"]!;
            Assert.True((bool)list[0]!["running"]!);

            var plc = Ok(s, "plc.get", "{\"id\":\"" + id + "\"}");
            Assert.True((bool)plc["running"]!);
            Assert.True((long)plc["scans"]! > 10, "scans: " + plc["scans"]);
            Assert.Equal(8, ((JsonArray)plc["inputs"]!).Count);
            Assert.Equal(8, ((JsonArray)plc["outputs"]!).Count);
            var vars = (JsonObject)plc["variables"]!;
            Assert.Contains("STEPNO", vars.Select(kv => kv.Key));
            Assert.True(vars["EXTEND"] is JsonValue v && v.TryGetValue(out bool _), "a BOOL reads as true or false");
            // the program's step and the valve output it drives agree
            Assert.Equal((double)vars["STEPNO"]! == 10, (bool)vars["EXTEND"]!);
            Assert.Equal((bool)((JsonArray)plc["outputs"]!)[0]!, (bool)vars["EXTEND"]!);

            var written = Ok(s, "plc.set", "{\"id\":\"" + id + "\",\"name\":\"Strokes\",\"value\":41}");
            Assert.Equal(41, (double)written["variables"]!["STROKES"]!);
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":5}");
            Assert.Equal(41, (double)Ok(s, "plc.get", "{\"id\":\"" + id + "\"}")["variables"]!["STROKES"]!);   // it holds until the program changes it

            Assert.Equal("invalid_param", Reason(s, "plc.set", "{\"id\":\"" + id + "\",\"name\":\"Retracted\",\"value\":true}"));   // an input: its pin sets it
            Assert.Equal("unknown_variable", Reason(s, "plc.set", "{\"id\":\"" + id + "\",\"name\":\"Missing\",\"value\":1}"));
            Assert.Equal("invalid_param", Reason(s, "plc.set", "{\"id\":\"" + id + "\",\"name\":\"Strokes\",\"value\":1e300}"));
        }

        /// <summary>[plc-dil] A PLC that stopped, or whose program does not build, says why in the API's language.</summary>
        [Theory]
        [InlineData("VAR n, d : INT; END_VAR\\nn := 1 / d;", "Line 2: division by zero.", "plc_stop")]
        [InlineData("VAR n : INT; END_VAR\\nn := m;", "line 2: 'M' is not declared", "plc_build_failed")]
        public void AStoppedPlcSaysWhyInEnglish(string program, string why, string code)
        {
            using var s = new ApiSession();
            var w = new RobotTwin.CoreSim.Sandbox.WorldDocument();
            var plc = w.AddComponent(RobotTwin.CoreSim.Design.PartLibrary.Default, "plc-st-8di8do", new RobotTwin.CoreSim.Sandbox.WorldPose());
            plc.Parameters["program"] = program.Replace("\\n", "\n");
            string id = plc.Id;
            Ok(s, "world.load", new JsonObject { ["world_json"] = w.ToJson() }.ToJsonString());
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":10}");
            Assert.Contains(why, (string)Ok(s, "plc.get", "{\"id\":\"" + id + "\"}")["fault"]!);
            var told = ((JsonArray)Ok(s, "events.poll")).Single(e => (string?)e!["code"] == code)!;
            Assert.Contains(why, (string)told["message"]!);
            Assert.Matches("[çğıöşü]", (string)told["message_tr"]!);
        }

        [Fact]
        public void CablesGiveTheirCurrentAndPlugs()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"servo-arm\",\"firmware\":false}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":10}");
            var cables = (JsonArray)Ok(s, "cable.list");
            Assert.NotEmpty(cables);
            foreach (var c in cables)
            {
                Assert.Contains(":", (string)c!["a"]!);
                Assert.True((double)c["awg"]! > 0);
                Assert.False((bool)c["burnt"]!);
                Assert.True(c["current_a"] is JsonValue, "every cable is in the circuit");
            }

            string id = (string)cables[0]!["id"]!;
            Assert.Equal(id, (string)Ok(s, "cable.get", "{\"id\":\"" + id + "\"}")["id"]!);
            Assert.Equal("unknown_cable", Reason(s, "cable.get", "{\"id\":\"nope\"}"));
            using var v = new ApiSession();
            Ok(v, "world.load", "{\"example\":\"line-follower\",\"firmware\":false}");
            Assert.Equal("unsupported", Reason(v, "cable.list", "{}"));
        }

        [Fact]
        public void FlexibleBodiesGiveTheirDeflectionAndStress()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"esnek-govdeler\"}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":3}");   // the bodies carry their weight from the first step (flexible bodies are dear: a short run)
            var bodies = (JsonArray)Ok(s, "flex.list");
            Assert.True(bodies.Count >= 3, "flexible bodies: " + bodies.Count);
            int beams = 0;
            foreach (var b in bodies)
            {
                var f = Ok(s, "flex.get", "{\"id\":\"" + (string)b!["id"]! + "\"}");
                Assert.True((double)f["yield_pa"]! > 0);
                if (f["pieces_stress_pa"] is not JsonArray pieces) continue;
                beams++;
                Assert.True(pieces.Count >= 2);
                Assert.True((double)f["tip_deflection_m"]! >= 0);
                Assert.True((double)f["safety"]! > 1, (string)b["name"]! + " should not yield under its own load");
            }

            Assert.True(beams >= 1, "at least the ruler keeps its stress piece by piece");
            var first = Ok(s, "flex.get", "{\"id\":\"" + (string)bodies[0]!["id"]! + "\"}");
            Assert.True(((JsonArray)first["pieces"]!).Count >= 2, "the pieces' poses");
            Assert.Equal(3, ((JsonArray)first["pieces"]![0]!["position"]!).Count);
            Assert.Equal("unknown_object", Reason(s, "flex.get", "{\"id\":\"nope\"}"));
        }

        [Fact]
        public void TemperaturesLiquidsAndSteamAreRead()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"surfaces\"}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":2}");
            var temps = (JsonArray)Ok(s, "thermal.list");
            Assert.Contains(temps, t => (double)t!["temperature_c"]! > 100);   // the two blocks set out at 150 °C
            Assert.Empty((JsonArray)Ok(s, "liquid.list"));

            using var steam = new ApiSession();
            Ok(steam, "world.load", "{\"example\":\"buhar-kapak\"}");
            Ok(steam, "sim.step", "{\"dt\":0.01,\"steps\":3}");
            var liquids = (JsonArray)Ok(steam, "liquid.list");
            Assert.Single(liquids);
            Assert.InRange((double)liquids[0]!["temperature_c"]!, 80, 101);   // water just off the boil
            Assert.InRange((double)liquids[0]!["boiling_c"]!, 95, 101);
            var v = Ok(steam, "vapour.get", "{\"max\":5}");
            Assert.True((int)v["parcels"]! >= ((JsonArray)v["field"]!).Count);
            Assert.True(((JsonArray)v["field"]!).Count <= 5);
            Assert.Equal("invalid_param", Reason(steam, "vapour.get", "{\"max\":2.5}"));
        }

        [Fact]
        public void AWorldWithoutAPlcHasNone()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"car\",\"firmware\":false}");
            Assert.Empty((JsonArray)Ok(s, "plc.list"));
            Assert.Equal("unknown_plc", Reason(s, "plc.get", "{\"id\":\"O1\"}"));
        }
    }
}
