using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Formats;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d12-6] A circuit built through the API: parts added and joined pin to pin, read back as a netlist, run as the
    /// session's simulation (a battery lighting an LED, an Arduino blinking one), saved as a project the app opens; edits all
    /// or none, a short between two named nets refused.
    /// </summary>
    public class ApiCircuitTests
    {
        private readonly ITestOutputHelper _out;

        public ApiCircuitTests(ITestOutputHelper output) => _out = output;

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

        private static string Fails(ApiSession s, string method, string paramsJson)
        {
            var r = Request(s, method, paramsJson);
            Assert.True(r["error"] != null, method + " should fail: " + r.ToJsonString());
            return (string)r["error"]!["data"]!["reason"]!;
        }

        private static JsonObject Net(JsonNode draft, string name) =>
            ((JsonArray)draft["nets"]!).Select(x => x!.AsObject()).Single(x => (string)x["name"]! == name);

        private static string[] Pins(JsonObject net) => ((JsonArray)net["pins"]!).Select(x => (string)x!).OrderBy(x => x, StringComparer.Ordinal).ToArray();

        private const string LedCircuit = "{\"ops\":["
            + "{\"op\":\"add_part\",\"part\":\"bat-9v\"},"
            + "{\"op\":\"add_part\",\"part\":\"resistor\",\"params\":{\"resistance\":\"470\"}},"
            + "{\"op\":\"add_part\",\"part\":\"led5-red\"},"
            + "{\"op\":\"connect\",\"a\":\"BT1.+\",\"b\":\"R1.A\"},"
            + "{\"op\":\"connect\",\"a\":\"R1.B\",\"b\":\"D1.A\",\"net\":\"LED_A\"},"
            + "{\"op\":\"net\",\"pins\":[\"D1.K\",\"BT1.-\"],\"name\":\"GND\"}]}";

        [Fact]
        public void ABuiltCircuitRunsAndSaves()
        {
            using var s = new ApiSession();
            Ok(s, "circuit.new", "{\"title\":\"LED\"}");
            var draft = Ok(s, "circuit.edit", LedCircuit);
            _out.WriteLine(draft.ToJsonString());
            Assert.Equal(new[] { "BT1", "R1", "D1", "N1", "LED_A", "GND" }, ((JsonArray)draft["results"]!).Select(x => (string)x!).ToArray());
            Assert.Equal(new[] { "BT1.+", "R1.A" }, Pins(Net(draft, "N1")));
            Assert.Equal(new[] { "D1.A", "R1.B" }, Pins(Net(draft, "LED_A")));
            var gnd = Net(draft, "GND");
            Assert.True((bool)gnd["ground"]!);
            Assert.Equal(new[] { "BT1.-", "D1.K" }, Pins(gnd));
            Assert.Empty((JsonArray)draft["unconnected"]!);
            Assert.Equal("LED_A", (string)draft["parts"]![2]!["pins"]!["A"]!);

            // run: 9 V through 470 Ω into a red LED: the LED's forward drop at its anode, about 15 mA through the resistor
            var described = Ok(s, "circuit.run", "{\"firmware\":false}");
            Assert.Equal("circuit", (string)described["kind"]!);
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":5}");
            double supply = (double)Ok(s, "circuit.voltage", "{\"node\":\"N1\"}");
            double anode = (double)Ok(s, "circuit.voltage", "{\"node\":\"LED_A\"}");
            double ma = (supply - anode) / 470 * 1000;
            _out.WriteLine($"supply {supply:F3} V, anode {anode:F3} V, {ma:F2} mA");
            Assert.InRange(supply, 8.0, 9.8);
            Assert.InRange(anode, 1.7, 2.4);
            Assert.InRange(ma, 12, 17);

            // a snapshot restores this circuit, not the draft as it is later
            Ok(s, "sim.snapshot", "{\"name\":\"lit\"}");
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"set\",\"ref\":\"R1\",\"params\":{\"resistance\":\"10k\"}}]}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":5}");
            Ok(s, "sim.restore", "{\"id\":\"lit\"}");
            Assert.Equal(anode, (double)Ok(s, "circuit.voltage", "{\"node\":\"LED_A\"}"), 6);

            // saved as a project and loaded as one: the same circuit
            string dir = Path.Combine(Path.GetTempPath(), "rw-circuit-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"set\",\"ref\":\"R1\",\"params\":{\"resistance\":\"470\"}}]}");
                string path = (string)Ok(s, "circuit.save", "{\"path\":" + JsonValue.Create(Path.Combine(dir, "led.rwproj"))!.ToJsonString() + "}")!;
                Assert.True(File.Exists(path));
                Ok(s, "world.load", "{\"path\":" + JsonValue.Create(path)!.ToJsonString() + ",\"firmware\":false}");
                Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":5}");
                Assert.Equal(anode, (double)Ok(s, "circuit.voltage", "{\"node\":\"LED_A\"}"), 3);

                // and the loaded circuit opens as the draft again
                var opened = Ok(s, "circuit.open");
                Assert.Equal("LED", (string)opened["title"]!);
                Assert.Equal(3, ((JsonArray)opened["parts"]!).Count);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        [Fact]
        public void AnArduinoBuiltThroughTheApiBlinks()
        {
            string? hex = null;
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null && hex == null; d = d.Parent)
            {
                string candidate = Path.Combine(d.FullName, "Studio", "RobotWin.Studio", "Firmware", "blink-serial.hex");
                if (File.Exists(candidate)) hex = candidate;
            }

            Assert.NotNull(hex);
            using var s = new ApiSession();
            Ok(s, "circuit.new");
            var draft = Ok(s, "circuit.edit", "{\"ops\":["
                + "{\"op\":\"add_part\",\"part\":\"arduino-uno\"},"
                + "{\"op\":\"add_part\",\"part\":\"resistor\",\"params\":{\"resistance\":220}},"
                + "{\"op\":\"add_part\",\"part\":\"led5-green\"},"
                + "{\"op\":\"connect\",\"a\":\"U1.D13\",\"b\":\"R1.1\"},"
                + "{\"op\":\"connect\",\"a\":\"R1.2\",\"b\":\"D1.A\"},"
                + "{\"op\":\"net\",\"pins\":[\"D1.K\",\"U1.GND1\"],\"name\":\"GND\"},"
                + "{\"op\":\"firmware\",\"board\":\"U1\",\"path\":" + JsonValue.Create(hex)!.ToJsonString() + "}]}");
            string pin13 = (string)draft["parts"]![0]!["pins"]!["D13"]!;
            Assert.Equal("N1", pin13);
            var fw = Assert.Single((JsonArray)draft["firmware"]!);
            Assert.Equal("U1", (string)fw!["board"]!);
            Assert.True((bool)fw["hex"]!);

            var described = Ok(s, "circuit.run");
            _out.WriteLine(described["boards"]?.ToJsonString());
            Ok(s, "sim.step", "{\"dt\":0.05,\"steps\":10}");   // 0.5 s: D13 high (the sketch's first second)
            double high = (double)Ok(s, "circuit.voltage", "{\"node\":\"" + pin13 + "\"}");
            Ok(s, "sim.step", "{\"dt\":0.05,\"steps\":20}");   // 1.5 s: low
            double low = (double)Ok(s, "circuit.voltage", "{\"node\":\"" + pin13 + "\"}");
            _out.WriteLine($"D13 at 0.5 s {high:F3} V, at 1.5 s {low:F3} V");
            Assert.True(high > 4.0, "D13 high at 0.5 s: " + high);
            Assert.True(low < 0.5, "D13 low at 1.5 s: " + low);
        }

        [Fact]
        public void APackageKeepsABoardsBuiltCodeAndIdentity()
        {
            // a board given only its built code ("blink.hex") and one with its sketch and build: both read back whole,
            // with the board's identity and the build's toolchain
            var pkg = new ProjectPackage();
            pkg.Firmware.Add(new FirmwareSource { BoardRefDes = "U1", BoardUid = "u1-uid", FileName = "blink.hex", Hex = ":00000001FF\n", Toolchain = "arduino-cli 1.1.1" });
            pkg.Firmware.Add(new FirmwareSource { BoardRefDes = "U2", BoardUid = "u2-uid", FileName = "main.ino", Source = "void setup() {}\nvoid loop() {}\n", Hex = ":00000001FF\n" });
            var back = ProjectPackage.FromBytes(pkg.ToBytes());
            var u1 = back.FirmwareFor("U1")!;
            Assert.Equal(":00000001FF\n", u1.Hex);
            Assert.Equal(string.Empty, u1.Source);
            Assert.Equal("u1-uid", u1.BoardUid);
            Assert.Equal("arduino-cli 1.1.1", u1.Toolchain);
            var u2 = back.FirmwareFor("U2")!;
            Assert.Equal("void setup() {}\nvoid loop() {}\n", u2.Source);
            Assert.Equal(":00000001FF\n", u2.Hex);
            Assert.Equal("u2-uid", u2.BoardUid);
        }

        /// <summary>[api-dil] circuit.netlist gave its warnings in Turkish.</summary>
        [Fact]
        public void TheNetlistsWarningsAreInEnglish()
        {
            using var s = new ApiSession();
            Ok(s, "circuit.new");
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"resistor\",\"ref\":\"R1\"}]}");
            var warnings = ((JsonArray)Ok(s, "circuit.netlist")["warnings"]!).Select(x => (string)x!).ToList();
            Assert.Contains("R1.A isn't connected anywhere.", warnings);
            Assert.All(warnings, m => Assert.DoesNotMatch("[çğıöşüÇĞİÖŞÜ]", m));
        }

        [Fact]
        public void EditsAreAllOrNoneAndChecked()
        {
            using var s = new ApiSession();
            Assert.Equal("no_draft", Fails(s, "circuit.netlist", "{}"));
            Ok(s, "circuit.new");
            Ok(s, "circuit.edit", LedCircuit);

            Assert.Equal("unknown_part", Fails(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"flux-capacitor\"}]}"));
            var r = Request(s, "circuit.edit", "{\"ops\":[{\"op\":\"connect\",\"a\":\"R1.A\",\"b\":\"D1.X\"}]}");
            Assert.Equal("unknown_pin", (string)r["error"]!["data"]!["reason"]!);
            Assert.Contains("its pins: A, K", (string)r["error"]!["message"]!);
            Assert.Equal("invalid_param", Fails(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"resistor\",\"ref\":\"R1\"}]}"));
            Assert.Equal("invalid_param", Fails(s, "circuit.edit", "{\"ops\":[{\"op\":\"connect\",\"a\":\"R1\",\"b\":\"D1.A\"}]}"));

            // the battery's + joined to the ground: a short between two named nets, refused
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"net\",\"pin\":\"BT1.+\",\"name\":\"VBAT\"}]}");
            Assert.Equal("net_conflict", Fails(s, "circuit.edit", "{\"ops\":[{\"op\":\"connect\",\"a\":\"BT1.+\",\"b\":\"D1.K\"}]}"));

            // a part placed with its A on the battery's + would join it by chance: refused
            var draft = Ok(s, "circuit.netlist");
            Assert.Equal("invalid_param", Fails(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"resistor\",\"x\":3,\"y\":-3}]}"));

            // all or none: the second edit fails, the first is not kept
            Assert.Equal("unknown_part", Fails(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"capacitor\"},{\"op\":\"remove\",\"ref\":\"Q9\"}]}"));
            Assert.Equal(3, ((JsonArray)Ok(s, "circuit.netlist")["parts"]!).Count);

            // a connected part moved and turned takes its nets with it (its own labels are no obstacle to it)
            var moved = Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"set\",\"ref\":\"R1\",\"x\":40,\"y\":20,\"rotation\":90}]}");
            Assert.Equal(new[] { "BT1.+", "R1.A" }, Pins(Net(moved, "VBAT")));
            Assert.Equal(new[] { "D1.A", "R1.B" }, Pins(Net(moved, "LED_A")));

            // renamed, disconnected, removed: the nets follow
            var after = Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"set\",\"ref\":\"D1\",\"new_ref\":\"LED1\"},{\"op\":\"disconnect\",\"pin\":\"LED1.K\"}]}");
            Assert.Equal(new[] { "BT1.-" }, Pins(Net(after, "GND")));
            Assert.Contains("LED1.K", ((JsonArray)after["unconnected"]!).Select(x => (string)x!));
            after = Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"remove\",\"ref\":\"R1\"}]}");
            Assert.Equal(new[] { "BT1.+" }, Pins(Net(after, "VBAT")));
            Assert.Equal(new[] { "LED1.A" }, Pins(Net(after, "LED_A")));
            Assert.Equal(2, ((JsonArray)after["parts"]!).Count);
            _out.WriteLine(draft["erc"]!.ToJsonString());
        }
    }
}
