using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [api-sinir] Numbers a method took though nothing has them: a bolt with a friction of −1 answered a preload of 0, a wheel −1 m in
    /// radius drove the car backwards, a circuit was solved at −500 °C, and 65536 × 65536 elements passed a limit of 40000.
    /// </summary>
    public class ApiNumberBoundTests
    {
        private static JsonObject Send(ApiSession s, string method, string args) =>
            JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args + "}")!)!.AsObject();

        private static void Refused(ApiSession s, string method, string args, string param)
        {
            var e = Send(s, method, args)["error"];
            Assert.True(e != null, method + " took " + args);
            Assert.Equal("invalid_param", (string?)e!["data"]!["reason"]);
            Assert.Contains(param, (string)e["message"]!);
        }

        private static JsonNode Ok(ApiSession s, string method, string args)
        {
            var r = Send(s, method, args);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Theory]
        [InlineData("assembly.bolt", "{\"thread_friction\":-1}", "thread_friction")]
        [InlineData("assembly.bolt", "{\"head_friction\":-1}", "head_friction")]
        [InlineData("assembly.bolt", "{\"face_friction\":-1}", "face_friction")]
        [InlineData("assembly.bolt", "{\"torque_nm\":-1}", "torque_nm")]
        [InlineData("assembly.bolt", "{\"delta_t\":1e300}", "delta_t")]
        [InlineData("assembly.fit", "{\"size_mm\":20,\"fit\":\"H7/g6\",\"hole_c\":-500}", "hole_c")]
        [InlineData("analysis.topology", "{\"nelx\":65536,\"nely\":65536,\"preset\":\"mbb\"}", "nelx")]
        [InlineData("analysis.topology", "{\"nelx\":2048,\"nely\":2048,\"nelz\":1024,\"preset\":\"mbb\"}", "nelz")]
        [InlineData("analysis.topology", "{\"penalty\":-3,\"preset\":\"mbb\"}", "penalty")]
        [InlineData("analysis.topology", "{\"radius\":0,\"preset\":\"mbb\"}", "radius")]
        [InlineData("analysis.topology", "{\"radius\":1e9,\"preset\":\"mbb\"}", "radius")]
        [InlineData("analysis.topology", "{\"max_iterations\":0,\"preset\":\"mbb\"}", "max_iterations")]
        public void ACalculationRefusesWhatNothingHas(string method, string args, string param)
        {
            using var s = new ApiSession();
            Refused(s, method, args, param);
        }

        /// <summary>A material misspelt was reckoned with as PLA, and a temperature without a material was left out.</summary>
        [Fact]
        public void APartIsOfAKnownMaterial()
        {
            using var s = new ApiSession();
            foreach (var (method, args) in new[]
                     {
                         ("assembly.bolt", "{\"part_material\":\"stel\"}"), ("assembly.contact", "{\"material_a\":\"stel\",\"pressure_kpa\":100}"),
                         ("assembly.contact", "{\"material_a\":\"steel\",\"material_b\":\"stel\",\"pressure_kpa\":100}"),
                         ("assembly.fit", "{\"size_mm\":20,\"fit\":\"H7/p6\",\"hole_material\":\"stel\"}"),
                         ("assembly.tolerance", "{\"dims\":[{\"nominal_mm\":10,\"lower_mm\":-0.1,\"upper_mm\":0.1,\"material\":\"stel\"}]}"),
                     })
                Assert.Contains("did you mean 'steel'?", (string)Send(s, method, args)["error"]!["message"]!);
            Refused(s, "assembly.fit", "{\"size_mm\":20,\"fit\":\"H7/p6\",\"hole_c\":120}", "hole_material");
            var cold = Ok(s, "assembly.fit", "{\"size_mm\":20,\"fit\":\"H7/p6\",\"hole_material\":\"steel\"}");
            var hot = Ok(s, "assembly.fit", "{\"size_mm\":20,\"fit\":\"H7/p6\",\"hole_material\":\"steel\",\"hole_c\":120}")["at_temperature"]!;
            double wider = (double)hot["min_um"]! - (double)cold["min_um"]!;
            Assert.InRange(wider, 20, 28);   // 20 mm of steel, 100 K: about 24 µm
        }

        [Fact]
        public void ACircuitIsNotSolvedBelowAbsoluteZero()
        {
            using var s = new ApiSession();
            Ok(s, "circuit.new", "{}");
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"psu-5v\"},{\"op\":\"add_part\",\"part\":\"resistor\"},{\"op\":\"connect\",\"a\":\"V1.+\",\"b\":\"R1.A\",\"net\":\"VIN\"},"
                + "{\"op\":\"net\",\"pins\":[\"R1.B\",\"V1.-\"],\"name\":\"GND\"}]}");
            Refused(s, "circuit.dc_sweep", "{\"source\":\"V1\",\"from\":1,\"to\":5,\"ambient\":-500}", "ambient");
            Refused(s, "circuit.param_sweep", "{\"ref\":\"R1\",\"param\":\"resistance\",\"from\":10,\"to\":50,\"ambient\":-500}", "ambient");
            Ok(s, "circuit.dc_sweep", "{\"source\":\"V1\",\"from\":1,\"to\":5,\"ambient\":-40}");
        }

        [Fact]
        public void AWheelATrackAndASpeedAreAboveNothing()
        {
            using var w = new ApiSession();
            Ok(w, "world.load", "{\"example\":\"car\",\"world\":true,\"firmware\":false}");
            foreach (string bad in new[] { "\"wheel_radius\":-1", "\"wheel_radius\":0", "\"track\":-1", "\"track\":1e300", "\"supply\":-1", "\"max_torque\":-1" })
                Refused(w, "drive.differential", "{\"v\":0.2," + bad + "}", bad.Split('"')[1]);
            var said = Ok(w, "drive.differential", "{\"v\":0.2,\"max_speed\":1}")["warnings"]!.AsArray();
            Assert.Contains("max_speed", (string)Assert.Single(said)!);
            Assert.Null(Ok(w, "drive.differential", "{\"v\":0.2,\"w\":0.1}")["warnings"]);

            using var v = new ApiSession();
            Ok(v, "world.load", "{\"example\":\"line-follower\",\"firmware\":false}");
            Refused(v, "drive.differential", "{\"v\":0.2,\"max_speed\":0}", "max_speed");
            Refused(v, "drive.differential", "{\"v\":0.2,\"track\":-1}", "track");
            said = Ok(v, "drive.differential", "{\"v\":0.2,\"max_speed\":0.5,\"supply\":9,\"wheel_radius\":0.03}")["warnings"]!.AsArray();
            Assert.Equal(2, said.Count);   // what a vehicle's one-way drivers have no use for
        }

        [Fact]
        public void ARecordingAndAListAreAtLeastOne()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"car\",\"world\":true,\"firmware\":false}");
            Refused(s, "render.record", "{\"max_frames\":-1}", "max_frames");
            Refused(s, "render.record", "{\"quality\":-1}", "quality");
            Ok(s, "analysis.run", "{\"seconds\":0.05}");
            Refused(s, "analysis.events", "{\"max\":-5}", "max");
        }

        /// <summary>
        /// [kesik-liste] A list has nowhere to say that it was cut: parts.list gave 200 of its 494 parts and a circuit 500 of its
        /// signals, as if there were no more. It is cut only when max asks.
        /// </summary>
        [Fact]
        public void AListIsWholeUnlessTheFirstFewAreAsked()
        {
            using var s = new ApiSession();
            var parts = Ok(s, "parts.list", "{}").AsArray();
            Assert.True(parts.Count > 200, parts.Count + " parts");
            var ids = parts.Select(r => (string?)r!["id"]).ToHashSet();
            var library = RobotTwin.CoreSim.Design.PartLibrary.Default;
            Assert.Empty(library.Parts.Select(d => d.Id).Concat(library.Presets.Select(x => x.Id)).Where(x => !ids.Contains(x)));
            Assert.Equal(parts.Take(7).Select(r => (string?)r!["id"]), Ok(s, "parts.list", "{\"max\":7}").AsArray().Select(r => (string?)r!["id"]));

            Ok(s, "world.load", "{\"example\":\"car\",\"world\":true,\"firmware\":false}");
            int signals = Ok(s, "circuit.signals", "{}").AsObject().Count;
            Assert.True(signals > 5, signals + " signals");
            Assert.Equal(5, Ok(s, "circuit.signals", "{\"max\":5}").AsObject().Count);
            Refused(s, "circuit.signals", "{\"max\":0}", "max");
            Ok(s, "analysis.run", "{\"seconds\":0.05}");
            Assert.True(Ok(s, "analysis.channels", "{}").AsArray().Count > 3);
            Assert.Equal(3, Ok(s, "analysis.channels", "{\"max\":3}").AsArray().Count);
        }

        /// <summary>[kesik-liste] No method that answers with a bare list cuts it by a number of its own.</summary>
        [Fact]
        public void NoListIsCutByANumberOfItsOwn()
        {
            using var s = new ApiSession();
            var help = Ok(s, "methods", "{}");
            var lines = Texts(help).Where(x => x.Contains("→ [{")).ToList();
            Assert.True(lines.Count > 10, lines.Count + " methods that answer with a list");
            Assert.DoesNotContain(lines, x => System.Text.RegularExpressions.Regex.IsMatch(x.Substring(0, x.IndexOf('→')), @"\bmax=\d"));
        }

        private static System.Collections.Generic.IEnumerable<string> Texts(JsonNode? n) => n switch
        {
            JsonObject o => o.SelectMany(kv => Texts(kv.Value)),
            JsonArray a => a.SelectMany(Texts),
            JsonValue v when v.TryGetValue<string>(out var text) => new[] { text },
            _ => Enumerable.Empty<string>()
        };
    }
}
