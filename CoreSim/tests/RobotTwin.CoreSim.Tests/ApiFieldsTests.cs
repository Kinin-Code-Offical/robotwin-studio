using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [api-fields] A mistyped field of an edit ("positon") or a mistyped parameter of a part ("resistanse") is refused with
    /// the likely name, where it was quietly left out: the box fell from the floor instead of 1 m, the resistor kept 10 kΩ.
    /// Found by building worlds and circuits through the API against the outside review's "parameter syntax" slips.
    /// </summary>
    public class ApiFieldsTests
    {
        private static JsonObject Request(ApiSession s, string method, string paramsJson)
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            return JsonNode.Parse(s.Handle(line)!)!.AsObject();
        }

        private static string Error(ApiSession s, string method, string paramsJson)
        {
            var r = Request(s, method, paramsJson);
            Assert.True(r["error"] != null, method + " should be refused: " + paramsJson);
            Assert.Equal("invalid_param", (string)r["error"]!["data"]!["reason"]!);
            return (string)r["error"]!["message"]!;
        }

        [Fact]
        public void AMistypedFieldOrParameterIsRefusedWithTheLikelyName()
        {
            using var w = new ApiSession();
            Assert.Null(Request(w, "world.load", "{\"example\":\"empty\",\"firmware\":false}")["error"]);
            Assert.Contains("did you mean 'position'?", Error(w, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"positon\":[0,0,1]}]}"));
            Assert.Contains("did you mean 'awg'?", Error(w, "world.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"bat-9v\",\"name\":\"P\"},{\"op\":\"connect\",\"a\":\"P:+\",\"b\":\"P:-\",\"agw\":22}]}"));
            Assert.Contains("did you mean 'capacity'?", Error(w, "world.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"bat-9v\",\"params\":{\"capacit\":\"0.5\"}}]}"));
            Assert.Null(Request(w, "world.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"bat-9v\",\"position\":[0,0,0.1],\"params\":{\"capacity\":\"0.5\"}}]}")["error"]);

            using var c = new ApiSession();
            Assert.Null(Request(c, "circuit.new", "{}")["error"]);
            Assert.Contains("did you mean 'resistance'?", Error(c, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"resistor\",\"params\":{\"resistanse\":\"1k\"}}]}"));
            Assert.Contains("did you mean 'ref'?", Error(c, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"resistor\",\"reff\":\"R9\"}]}"));
            // a field far from every parameter is the user's own and kept
            Assert.Null(Request(c, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"resistor\",\"params\":{\"resistance\":\"1k\",\"supplier_note\":\"stock\"}}]}")["error"]);
        }

        [Fact]
        public void TheEnvironmentTakesItsHumidityAndRefusesAMistypedField()
        {
            // [vapour] a world built through the API had no way to set its room's humidity (it was 0, bone dry); [api-fields]
            // "ambient" for "ambient_c" was left out and the room stayed at its own temperature
            using var w = new ApiSession();
            Assert.Contains("did you mean 'ambient_c'?", Error(w, "world.load", "{\"example\":\"empty\",\"firmware\":false,\"environment\":{\"ambient\":40}}"));
            Assert.Null(Request(w, "world.load", "{\"example\":\"empty\",\"firmware\":false,\"environment\":{\"ambient_c\":40,\"humidity\":0.5}}")["error"]);
            // any setting an experiment can vary is taken here too, snake_case or as the setting is named (AirDensity)
            Assert.Null(Request(w, "world.load", "{\"example\":\"empty\",\"firmware\":false,\"environment\":{\"air_density\":0,\"AirDensity\":0}}")["error"]);
            Assert.Contains("did you mean 'air_density'?", Error(w, "world.load", "{\"example\":\"empty\",\"firmware\":false,\"environment\":{\"air_densty\":0}}"));
            var r = Request(w, "world.load", "{\"example\":\"empty\",\"firmware\":false,\"environment\":{\"humidity\":50}}");
            Assert.Equal("invalid_param", (string)r["error"]!["data"]!["reason"]!);   // a share, 0 … 1, not per cent
        }

        [Fact]
        public void AnUnknownPartNamesTheLikelyOneAndThoseLikeIt()
        {
            // [api-part] "Part 'cap-100ue' not found" alone: the library has some 600 ids
            using var w = new ApiSession();
            Assert.Null(Request(w, "world.load", "{\"example\":\"empty\",\"firmware\":false}")["error"]);
            var r = Request(w, "world.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"cap-100ue\"}]}");
            Assert.Equal("unknown_part", (string)r["error"]!["data"]!["reason"]!);
            Assert.Contains("did you mean 'ecap-100u'?", (string)r["error"]!["message"]!);

            using var c = new ApiSession();
            Assert.Null(Request(c, "circuit.new", "{}")["error"]);
            string m = (string)Request(c, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"18650\"}]}")["error"]!["message"]!;
            Assert.Contains("bat-18650", m);
            Assert.Contains("parts.list", m);
        }

        /// <summary>
        /// [api-malzeme] A material the world does not know is refused with the likely one (an outside tester's 0.12.0 run: a
        /// body of "xyz" was taken and ran as plastic, silently); one it knows, in either language, is taken.
        /// </summary>
        [Fact]
        public void AnUnknownMaterialIsRefusedWithTheLikelyOne()
        {
            using var w = new ApiSession();
            Assert.Null(Request(w, "world.load", "{\"example\":\"empty\",\"firmware\":false}")["error"]);
            var r = Request(w, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"material\":\"steeel\"}]}");
            Assert.Equal("unknown_material", (string)r["error"]!["data"]!["reason"]!);
            Assert.Contains("did you mean 'steel'?", (string)r["error"]!["message"]!);
            Assert.Equal("unknown_material", (string)Request(w, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"material\":\"xyz\"}]}")["error"]!["data"]!["reason"]!);
            Assert.Equal("unknown_material", (string)Request(w, "world.edit", "{\"ops\":[{\"op\":\"scatter\",\"count\":2,\"material\":\"plasstic\"}]}")["error"]!["data"]!["reason"]!);
            Assert.Null(Request(w, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"name\":\"Kutu\",\"material\":\"ÇELİK\"},{\"op\":\"add_body\",\"material\":\"aluminium\"},{\"op\":\"add_body\",\"material\":\"rubber\"}]}")["error"]);
            Assert.Equal("unknown_material", (string)Request(w, "world.edit", "{\"ops\":[{\"op\":\"set\",\"id\":\"Kutu\",\"material\":\"xyz\"}]}")["error"]!["data"]!["reason"]!);
        }

        [Fact]
        public void AnUnknownNodeIsNotFoundWithTheNetsThereAre()
        {
            // [api-node] a mistyped net, or a pin left unconnected (it has no net), was an internal error: "ArgumentException"
            using var c = new ApiSession();
            Assert.Null(Request(c, "circuit.new", "{}")["error"]);
            Assert.Null(Request(c, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"bat-9v\"},{\"op\":\"add_part\",\"part\":\"resistor\"},"
                + "{\"op\":\"connect\",\"a\":\"BT1.+\",\"b\":\"R1.1\",\"net\":\"VBAT\"},{\"op\":\"connect\",\"a\":\"R1.2\",\"b\":\"BT1.-\",\"net\":\"GND\"}]}")["error"]);
            Assert.Null(Request(c, "circuit.run", "{\"firmware\":false}")["error"]);
            Assert.True((double)Request(c, "circuit.voltage", "{\"node\":\"VBAT\"}")["result"]! > 8);
            var r = Request(c, "circuit.voltage", "{\"node\":\"VBATT\"}");
            Assert.Equal("unknown_node", (string)r["error"]!["data"]!["reason"]!);
            string message = (string)r["error"]!["message"]!;
            Assert.Contains("did you mean 'VBAT'?", message);
            Assert.DoesNotContain("Exception", message);
        }
        [Fact]
        public void ABoardsGroundAndTheBoardItselfAreFoundByTheirPlainNames()
        {
            // [api-fields] Building a thermostat through the API: "Uno:GND" was refused (an Uno's grounds are GND1 … GND3) and
            // firmware.build's board "Uno" too, where world.edit had taken the same object by that name.
            using var s = new ApiSession();
            Assert.Null(Request(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}")["error"]);
            var r = Request(s, "world.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"arduino-uno\",\"name\":\"Uno\"},"
                + "{\"op\":\"add_part\",\"part\":\"resistor\",\"name\":\"R\",\"position\":[0.1,0,0]},"
                + "{\"op\":\"connect\",\"a\":\"R:B\",\"b\":\"Uno:GND\"},{\"op\":\"connect\",\"a\":\"R:A\",\"b\":\"Uno:gnd2\"}]}");
            Assert.Null(r["error"]);
            string world = Request(s, "cable.list", "{}")["result"]!.ToJsonString();
            Assert.Contains(":GND1\"", world);   // spelt as the board has it
            Assert.Contains(":GND2\"", world);
            var board = Request(s, "firmware.set", "{\"board\":\"Uno\"}");
            Assert.Null(board["error"]);
            Assert.EndsWith("/U1", (string)board["result"]!["refdes"]!);
            // a name that is no board's still says which there are
            var missing = Request(s, "firmware.set", "{\"board\":\"Nano\"}");
            Assert.Contains("Uno U1", (string)missing["error"]!["message"]!);
            // and in a circuit: U1.GND on an Uno
            Assert.Null(Request(s, "circuit.new", "{}")["error"]);
            Assert.Null(Request(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"arduino-uno\"},{\"op\":\"add_part\",\"part\":\"resistor\"},"
                + "{\"op\":\"connect\",\"a\":\"R1.B\",\"b\":\"U1.GND\"}]}")["error"]);
        }
    }
}
