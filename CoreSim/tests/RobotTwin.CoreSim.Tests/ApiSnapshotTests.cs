using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [api-anlik] A run saved and brought back: sim.restore gives the run as it was at sim.snapshot to the bit (a board's
    /// firmware, the physics, the commands sent since), and events reach a subscriber while the step runs, not when it asks.
    /// </summary>
    public class ApiSnapshotTests
    {
        private readonly ITestOutputHelper _out;

        public ApiSnapshotTests(ITestOutputHelper output) => _out = output;

        /// <summary>A session that finds the built-in firmware (the servo arm's sketch runs, as in the app and the headless tool).</summary>
        internal static ApiSession WithFirmware(System.Func<string, string?>? esp32 = null, System.Func<string, string?>? pico = null)
        {
            var host = new ApiHostOptions { Esp32Builder = esp32, Rp2040Builder = pico };
            for (var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                string candidate = System.IO.Path.Combine(dir.FullName, "Studio", "RobotWin.Studio", "Firmware");
                if (!System.IO.Directory.Exists(candidate)) continue;
                host.FirmwareSearchPath.Add(candidate);
                break;
            }

            return new ApiSession(host);
        }

        private static JsonObject Request(ApiSession s, string method, string paramsJson, ApiPush? push = null)
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            bool ok = true;
            return JsonNode.Parse(s.Handle(line, ref ok, push)!)!.AsObject();
        }

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}", ApiPush? push = null)
        {
            var r = Request(s, method, paramsJson, push);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        /// <summary>Every moving object's pose and velocities, as exact text (a restore is the same run to the last bit).</summary>
        private static string State(ApiSession s)
        {
            var ids = ((JsonArray)Ok(s, "object.list")).Where(o => o!["static"] == null || !(bool)o["static"]!).Select(o => (string)o!["id"]!).ToList();
            return string.Join("\n", ids.Select(id =>
            {
                var r = Request(s, "object.get_pose", "{\"id\":\"" + id + "\"}");
                return id + " " + (r["result"]?.ToJsonString() ?? "-");
            })) + "\nt=" + (double)Ok(s, "sim.status")["time"]!;
        }

        [Theory]
        [InlineData("servo-arm", "")]   // an Arduino's firmware drives the servo: its memory comes back too
        [InlineData("car", "{\"drive\":{\"v\":0.3,\"w\":0.8}}")]   // a vehicle under commands sent with the steps
        public void ARestoreIsTheSameRunToTheBit(string example, string action)
        {
            using var s = WithFirmware();
            Ok(s, "world.load", "{\"example\":\"" + example + "\",\"seed\":3}");
            if (example == "servo-arm")   // the Arduino's sketch runs: its memory is part of what comes back
                Assert.Contains(((JsonArray)Ok(s, "events.poll")), e => (string)e!["code"]! == "firmware_running");
            string actions = action.Length > 0 ? ",\"actions\":[" + action + "]" : string.Empty;
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":30" + actions + "}");
            var snap = Ok(s, "sim.snapshot", "{\"name\":\"half\"}");
            Assert.Equal("half", (string)snap["id"]!);
            string atSnapshot = State(s);

            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":40" + actions + "}");
            string later = State(s);
            Assert.NotEqual(atSnapshot, later);   // it moved on

            var back = Ok(s, "sim.restore", "{\"id\":\"half\"}");
            _out.WriteLine($"{example}: restored to {(double)back["time"]!} s in {(double)back["took_s"]!:F3} s ({(int)back["calls"]!} calls)");
            Assert.Equal(atSnapshot, State(s));
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":40" + actions + "}");
            Assert.Equal(later, State(s));   // the same steps from there: the same run

            // another way from the same point, then back again
            Ok(s, "sim.restore", "{\"id\":\"half\"}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":10}");
            Assert.NotEqual(later, State(s));
            Ok(s, "sim.restore", "{\"id\":\"half\"}");
            Assert.Equal(atSnapshot, State(s));
            Assert.Single((JsonArray)Ok(s, "sim.snapshots"));
            Assert.Equal("unknown_snapshot", (string)Request(s, "sim.restore", "{\"id\":\"none\"}")["error"]!["data"]!["reason"]!);
        }

        [Fact]
        public void ARestoreAfterAnEditAndAResetIsTheSameRun()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"seed\":5}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[0,0,0.4],\"name\":\"Kutu\"}]}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":20}");
            Ok(s, "world.reset", "{}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"sphere\",\"size\":[0.04,0.04,0.04],\"position\":[0.1,0,0.6],\"name\":\"Top\"}]}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":15}");
            Ok(s, "sim.snapshot");
            string at = State(s);
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"remove\",\"id\":\"Kutu\"}]}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":15}");
            Ok(s, "sim.restore", "{\"id\":\"s1\"}");
            Assert.Equal(at, State(s));
        }

        [Fact]
        public void EventsReachASubscriberWhileTheStepRuns()
        {
            using var s = new ApiSession();
            var lines = new List<string>();
            var push = new ApiPush(lines.Add);
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[0,0,0.5],\"name\":\"Kutu\"}]}");
            Ok(s, "events.poll");
            Assert.Equal("unsupported", (string)Request(s, "events.subscribe", "{}")["error"]!["data"]!["reason"]!);   // no connection to push to
            Ok(s, "events.subscribe", "{}", push);

            // the box falls and strikes the floor within the step: the event is pushed then, before the step's answer
            int answeredAfter = -1;
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":60}", new ApiPush(_ => { }));
            answeredAfter = lines.Count;
            _out.WriteLine(string.Join("\n", lines.Take(3)));
            Assert.True(answeredAfter > 0, "no event pushed");
            var first = JsonNode.Parse(lines[0])!;
            Assert.Equal("events", (string)first["method"]!);
            Assert.Null(first["id"]);   // a notification
            var events = (JsonArray)first["params"]!["events"]!;
            Assert.NotEmpty(events);
            Assert.True((double)first["params"]!["time"]! < 0.6);
            // still there for a client that polls
            Assert.NotEmpty((JsonArray)Ok(s, "events.poll"));

            // filtered by code: nothing that is not asked for
            lines.Clear();
            Assert.Equal("unknown_event", (string)Request(s, "events.subscribe", "{\"codes\":[\"no-such-code\"]}", push)["error"]!["data"]!["reason"]!);
            Ok(s, "events.subscribe", "{\"codes\":[\"wire_melted\"]}", push);
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[0.3,0,0.5],\"name\":\"Kutu2\"}]}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":60}");
            Assert.Empty(lines);
            Assert.True(s.Unsubscribe(push));
        }
    }
}
