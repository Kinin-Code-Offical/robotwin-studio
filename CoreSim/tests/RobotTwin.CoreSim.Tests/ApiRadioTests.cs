using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Radio;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ekransiz-telsiz] What happens on the air reaches a program: the app's log had a wrong Wi-Fi password, a link that broke and
    /// a gamepad that paired, and a run without a window said none of it.
    /// </summary>
    public class ApiRadioTests
    {
        private readonly ITestOutputHelper _out;

        public ApiRadioTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!;
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        /// <summary>A router ("Ev", 12345678) and ESP32 boards a metre apart, their radios on and without a program.</summary>
        private static (ApiSession Session, WorldRunner Run, List<Esp32RadioNode> Boards, string Router) House(int boards)
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var router = w.AddComponent(lib, "wifi-router", new WorldPose());
            router.Parameters["ssid"] = "Ev";
            router.Parameters["password"] = "12345678";
            for (int i = 0; i < boards; i++) w.AddComponent(lib, Esp32Parts.DevKitCId, new WorldPose { X = 1 + i });
            foreach (var o in w.Objects) o.IsStatic = true;
            var s = new ApiSession();
            Ok(s, "world.load", new JsonObject { ["world_json"] = w.ToJson(), ["firmware"] = false }.ToJsonString());
            var run = (WorldRunner)s.Runner!;
            var nodes = run.Radio!.Nodes.OfType<Esp32RadioNode>().ToList();
            foreach (var n in nodes)
            {
                n.IsOn = () => true;   // as a running board's
                run.Radio.WifiMode(n, 1);
            }

            return (s, run, nodes, router.Id);
        }

        /// <summary>The radio events of the next <paramref name="seconds"/>, as a program reads them.</summary>
        private List<(string Source, string Code, string Kind, string Message)> Hear(ApiSession s, double seconds)
        {
            var heard = new List<(string Source, string Code, string Kind, string Message)>();
            for (double t = 0; t < seconds; t += 0.05)
            {
                Ok(s, "sim.step", "{\"dt\":0.05}");
                heard.AddRange(Ok(s, "events.poll").AsArray().Where(e => e!["code"]?.GetValue<string>() is { } code && code.StartsWith("radio_") && code != "radio_started")
                    .Select(e => (e!["source"]!.GetValue<string>(), e["code"]!.GetValue<string>(), e["kind"]!.GetValue<string>(), e["message"]!.GetValue<string>())));
            }

            foreach (var e in heard) _out.WriteLine(e.ToString());
            Assert.DoesNotContain(heard, e => Regex.IsMatch(e.Message, "[çğışÇĞİŞ]"));
            return heard;
        }

        private JsonNode Network(ApiSession s, int board)
        {
            var list = Ok(s, "radio.list");
            _out.WriteLine(list.ToJsonString());
            return list["nodes"]!.AsArray().Where(n => n!["kind"]!.GetValue<string>() == "esp32").ElementAt(board)!["network"]!;
        }

        [Fact]
        public void ABoardRefusedByItsNetworkIsTold()
        {
            var (s, run, boards, router) = House(1);
            using var _ = s;
            var radio = run.Radio!;
            radio.WifiBegin(boards[0], "Ev", "yanlis", run.Time);
            var refused = Assert.Single(Hear(s, 2.5));
            Assert.Equal((EventCodes.RadioFailed, "warning", "Wi-Fi: wrong password for \"Ev\""), (refused.Code, refused.Kind, refused.Message));
            Assert.Equal("refused", Network(s, 0)["status"]!.GetValue<string>());

            radio.WifiBegin(boards[0], "Cafe", "x", run.Time);
            Assert.Equal("Wi-Fi: the network \"Cafe\" was not found (out of range, or there is none)", Assert.Single(Hear(s, 4)).Message);
            Assert.Equal("not_found", Network(s, 0)["status"]!.GetValue<string>());

            radio.WifiBegin(boards[0], "Ev", "12345678", run.Time);
            var joined = Assert.Single(Hear(s, 2.5));
            Assert.Equal((EventCodes.RadioConnected, "info"), (joined.Code, joined.Kind));
            var network = Network(s, 0);
            Assert.Equal("connected", network["status"]!.GetValue<string>());
            Assert.Contains(network["ip"]!.GetValue<string>(), joined.Message);
            Assert.InRange(network["rssi_dbm"]!.GetValue<double>(), -16 - 12, -16 + 12);   // a metre from the router: 20 dBm + 2 + 2 dBi − 40.2 dB of free space, and the fading (σ 4 dB)
            var link = Assert.Single(Ok(s, "radio.list")["links"]!.AsArray())!;
            Assert.Equal((router, "wifi"), (link["a"]!.GetValue<string>(), link["tech"]!.GetValue<string>()));
            Assert.Equal(1.0, link["distance_m"]!.GetValue<double>(), 1);

            radio.Nodes.OfType<AccessPointNode>().Single().IsOn = () => false;
            var lost = Hear(s, 0.5);
            Assert.Equal((EventCodes.RadioLost, "warning"), (lost[0].Code, lost[0].Kind));
            Assert.Equal("Wi-Fi connection lost (Ev, the access point went off)", lost[0].Message);
        }

        /// <summary>An access point that takes no more stations turned a board away without a word, and its state blamed the password.</summary>
        [Fact]
        public void AFullAccessPointIsNotAWrongPassword()
        {
            var (s, run, boards, _) = House(2);
            using var _1 = s;
            run.Radio!.Nodes.OfType<AccessPointNode>().Single().Network.MaxStations = 1;
            run.Radio.WifiBegin(boards[0], "Ev", "12345678", run.Time);
            Assert.Equal(EventCodes.RadioConnected, Assert.Single(Hear(s, 2)).Code);
            run.Radio.WifiBegin(boards[1], "Ev", "12345678", run.Time);
            var told = Assert.Single(Hear(s, 5));   // it asks again and again, and is told once
            Assert.Equal((EventCodes.RadioFailed, "Wi-Fi: \"Ev\" is full, it takes 1 station at most"), (told.Code, told.Message));
            Assert.Equal("Wi-Fi: erişim noktası dolu", boards[1].Status);
            Assert.Equal("Wi-Fi: the access point is full", boards[1].StatusEnglish);
        }

        [Fact]
        public void AWorldWithoutRadiosHasNone()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            var r = Ok(s, "radio.list");
            Assert.Empty(r["nodes"]!.AsArray());
            Assert.Empty(r["links"]!.AsArray());
            Assert.Empty(r["servers"]!.AsArray());
        }
    }
}
