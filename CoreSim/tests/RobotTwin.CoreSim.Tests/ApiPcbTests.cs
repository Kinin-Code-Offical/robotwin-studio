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
    /// [d12-6] A board built through the API from the circuit draft, as the PCB page builds it: laid out (footprints and
    /// places), routed, checked, written as Gerber and saved with the project.
    /// </summary>
    public class ApiPcbTests
    {
        private readonly ITestOutputHelper _out;

        public ApiPcbTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!;
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static string Error(ApiSession s, string method, string paramsJson)
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!;
            Assert.True(r["error"] != null, method + " should be refused");
            return (string)r["error"]!["message"]!;
        }

        private static ApiSession Led()
        {
            var s = new ApiSession();
            Ok(s, "circuit.new", "{\"title\":\"LED karti\"}");
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"bat-9v\"},{\"op\":\"add_part\",\"part\":\"resistor\",\"params\":{\"resistance\":\"1k\"}},"
                + "{\"op\":\"add_part\",\"part\":\"led5-red\"},{\"op\":\"connect\",\"a\":\"BT1.+\",\"b\":\"R1.A\",\"net\":\"VBAT\"},"
                + "{\"op\":\"connect\",\"a\":\"R1.B\",\"b\":\"D1.A\",\"net\":\"LED\"},{\"op\":\"net\",\"pins\":[\"D1.K\",\"BT1.-\"],\"name\":\"GND\"}]}");
            return s;
        }

        [Fact]
        public void ADraftsBoardIsLaidOutRoutedCheckedAndWritten()
        {
            using var s = Led();
            Assert.Contains("pcb.layout", Error(s, "pcb.get", "{}"));   // no board yet: it says what to call
            var board = Ok(s, "pcb.layout");
            var comps = (JsonArray)board["components"]!;
            Assert.Equal(3, comps.Count);
            Assert.All(comps, c => Assert.False((double)c!["x"]! == 0 && (double)c["y"]! == 0));   // every part placed
            Assert.Equal(3, ((JsonArray)board["unrouted"]!).Count);   // VBAT, LED, GND: nothing drawn yet

            var routed = Ok(s, "pcb.edit", "{\"ops\":[{\"op\":\"route\"}]}");
            var result = routed["results"]![0]!;
            _out.WriteLine("route: " + result.ToJsonString() + " · " + routed["tracks"] + " tracks");
            Assert.Empty((JsonArray)result["failed"]!);
            Assert.Empty((JsonArray)routed["unrouted"]!);
            var drc = Ok(s, "pcb.drc");
            _out.WriteLine("drc: " + drc["errors"] + " errors, " + drc["warnings"] + " warnings");
            Assert.Equal(0, (int)drc["errors"]!);

            string dir = Path.Combine(Path.GetTempPath(), "rw-apipcb-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var gerber = Ok(s, "pcb.gerber", "{\"path\":" + JsonValue.Create(Path.Combine(dir, "led.zip")).ToJsonString() + "}");
                Assert.True(File.Exists(Path.Combine(dir, "led.zip")));
                Assert.Contains(((JsonArray)gerber["files"]!).Select(f => (string)f!), f => f.EndsWith(".gtl", System.StringComparison.OrdinalIgnoreCase) || f.Contains("F_Cu"));
                // saved with the project: the app opens the board as it was routed
                string proj = Path.Combine(dir, "led.rwproj");
                Ok(s, "circuit.save", "{\"path\":" + JsonValue.Create(proj).ToJsonString() + "}");
                var back = ProjectPackage.Load(proj).Schematic.Board!;
                Assert.Equal(3, back.Components.Count);
                Assert.Equal((int)routed["tracks"]!, back.Tracks.Count);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        [Fact]
        public void PartsAreMovedAndTracksDrawnByHandAllOrNone()
        {
            using var s = Led();
            Ok(s, "pcb.layout", "{\"width\":40,\"height\":30}");
            var placed = Ok(s, "pcb.edit", "{\"ops\":[{\"op\":\"place\",\"ref\":\"R1\",\"x\":20,\"y\":15,\"rotation\":90},{\"op\":\"board\",\"corner_radius\":2}]}");
            var r1 = ((JsonArray)placed["components"]!).First(c => (string)c!["ref"]! == "R1")!;
            Assert.Equal(20, (double)r1["x"]!);
            Assert.Equal(90, (int)r1["rotation"]!);
            Assert.Equal(40, (double)placed["width"]!);

            // a mistyped net or a bad edit refuses the lot: nothing of it stays
            int tracks = (int)placed["tracks"]!;
            Assert.Contains("did you mean", Error(s, "pcb.edit", "{\"ops\":[{\"op\":\"track\",\"net\":\"LED\",\"points\":[[1,1],[5,1]]},{\"op\":\"track\",\"net\":\"VBATT\",\"points\":[[1,1],[5,1]]}]}"));
            Assert.Equal(tracks, (int)Ok(s, "pcb.get")["tracks"]!);
            var drawn = Ok(s, "pcb.edit", "{\"ops\":[{\"op\":\"track\",\"net\":\"LED\",\"points\":[[1,1],[5,1],[5,6]],\"width\":0.4},{\"op\":\"via\",\"net\":\"LED\",\"x\":5,\"y\":6}]}");
            Assert.Equal(tracks + 2, (int)drawn["tracks"]!);
            Assert.Equal(1, (int)drawn["vias"]!);
            Assert.Equal(3, (int)Ok(s, "pcb.edit", "{\"ops\":[{\"op\":\"clear\",\"net\":\"LED\"}]}")["results"]![0]!);   // two segments and the via
        }
    }
}
