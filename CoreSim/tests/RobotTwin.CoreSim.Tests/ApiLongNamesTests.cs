using System;
using System.Diagnostics;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [uzun-ad] A file's content sent where a name goes is answered at once and in a few lines. The "did you mean" compared it
    /// letter by letter with every name there is: 4 million characters held every client for 5 s and took 1.3 GB.
    /// </summary>
    public class ApiLongNamesTests
    {
        private readonly ITestOutputHelper _out;

        public ApiLongNamesTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ask(ApiSession api, string method, JsonObject p) =>
            JsonNode.Parse(api.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = p }.ToJsonString())!)!;

        [Theory]
        [InlineData("object.get_pose", "id")]
        [InlineData("validation.list", "id")]
        [InlineData("sensor.read", "name")]
        [InlineData("world.load", "example")]
        public void ANameOfMillionsOfCharactersIsRefusedAtOnce(string method, string param)
        {
            using var api = new ApiSession();
            api.Call("world.load", new JsonObject { ["example"] = "sarkac", ["firmware"] = false });
            string name = new string('a', 2_000_000);
            long before = GC.GetAllocatedBytesForCurrentThread();
            var watch = Stopwatch.StartNew();
            string answer = api.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = new JsonObject { [param] = name } }.ToJsonString())!;
            double took = watch.Elapsed.TotalSeconds;
            double mb = (GC.GetAllocatedBytesForCurrentThread() - before) / 1e6;
            _out.WriteLine($"{method}: {took:0.000} s, {mb:0} MB, {answer.Length} characters back: {answer.Substring(0, Math.Min(300, answer.Length))}");
            Assert.NotNull(JsonNode.Parse(answer)!["error"]);
            Assert.True(answer.Length < 12_000, $"{answer.Length} characters back");
            Assert.True(mb < 100, $"{mb:0} MB");   // the name itself, a few times over
            Assert.True(took < 2, $"{took:0.00} s");
        }

        [Fact]
        public void ASlipIsStillPutRight()
        {
            var names = new[] { "Kutu", "Masa", "Direksiyon mili" };
            Assert.Equal("Kutu", ApiException.Closest("Kuut", names));
            Assert.Equal("Direksiyon mili", ApiException.Closest("Direk", names));
            Assert.Equal("Direksiyon mili", ApiException.Closest("Direksyon mili", names));
            Assert.Null(ApiException.Closest("bambaşka bir şey", names));
        }

        [Fact]
        public void APathNoDiskTakesIsAParameterError()
        {
            using var api = new ApiSession();
            api.Call("world.load", new JsonObject { ["example"] = "sarkac", ["firmware"] = false });
            foreach (string path in new[] { new string('p', 300) + ".rwworld", string.Join("/", Enumerable.Repeat("klasor", 9000)) + "/d.rwworld" })
            {
                var e = Ask(api, "world.save", new JsonObject { ["path"] = path })["error"]!;
                _out.WriteLine(e["message"]!.ToString());
                Assert.Equal(ApiException.InvalidParams, (int)e["code"]!);
                Assert.Equal("path", (string?)e["data"]!["param"]);
            }
        }

        /// <summary>One text where a list goes is a list of it, or refused: it was taken for nothing given, and a parameter that needs another said nothing without it.</summary>
        [Fact]
        public void ATextWhereAListGoesIsNotLeftOut()
        {
            using var api = new ApiSession();
            api.Call("world.load", new JsonObject { ["example"] = "sarkac", ["firmware"] = false });
            string? Refused(string method, JsonObject p) => (string?)Ask(api, method, p)["error"]?["data"]?["param"];
            Assert.Equal("sensor_mm", Refused("render.frame", new JsonObject { ["sensor_mm"] = "zz" }));
            Assert.Equal("sensor_mm", Refused("render.frame", new JsonObject { ["sensor_mm"] = "zz", ["focal_mm"] = 50 }));
            Assert.Equal("sensor_mm", Refused("render.frame", new JsonObject { ["sensor_mm"] = new JsonArray("a", 24), ["focal_mm"] = 50 }));
            Assert.Equal("layer_objects", Refused("render.frame", new JsonObject { ["layer_objects"] = "zz" }));
            Assert.Null(Refused("render.frame", new JsonObject { ["sensor_mm"] = new JsonArray(36, 24), ["focal_mm"] = 50, ["width"] = 32, ["height"] = 24 }));
            api.Call("analysis.run", new JsonObject { ["seconds"] = 0.02 });
            Assert.Equal("results", Refused("analysis.trust", new JsonObject { ["results"] = "zz" }));
        }

        [Fact]
        public void AFaultInTheStatusSpeaksBothLanguagesLikeItsEvent()
        {
            using var api = new ApiSession();
            api.Call("world.load", new JsonObject { ["example"] = "kizaran-tel", ["firmware"] = false });
            api.Call("sim.step", new JsonObject { ["dt"] = 0.01, ["steps"] = 250 });
            var fault = api.Call("sim.status", null)!["faults"]!.AsArray().First(f => (string?)f!["code"] == EventCodes.WireMelted)!;
            var said = api.Call("events.poll", null)!.AsArray().First(e => (string?)e!["code"] == EventCodes.WireMelted)!;
            Assert.Equal((string?)said["message"], (string?)fault["message"]);
            Assert.Equal((string?)said["message_tr"], (string?)fault["message_tr"]);
            Assert.NotEqual((string?)fault["message"], (string?)fault["message_tr"]);
        }
    }
}
