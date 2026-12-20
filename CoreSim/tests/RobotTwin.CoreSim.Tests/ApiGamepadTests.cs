using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox.Radio;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[api-kumanda] A world's wireless controller held through the API as a hand holds it in the app.</summary>
    public class ApiGamepadTests
    {
        private static JsonNode Request(ApiSession s, string method, string paramsJson) =>
            JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!;

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = Request(s, method, paramsJson);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static string Reason(ApiSession s, string method, string paramsJson) => (string)Request(s, method, paramsJson)["error"]!["data"]!["reason"]!;

        [Fact]
        public void TheReportGoesIntoTheControllerAndStaysUntilTheNextCall()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"ps5-car\",\"firmware\":false}");
            var list = Ok(s, "gamepad.list").AsArray();
            Assert.Single(list);
            Assert.Equal("DualSense", (string)list[0]!["model"]!);
            string id = (string)list[0]!["id"]!;
            var pad = (GamepadNode)((WorldRunner)s.Runner!).Radio!.Find(id)!;

            // half throttle, the left stick most of the way right: the controller's own numbers, R2 counted as pressed
            var set = Ok(s, "gamepad.set", "{\"throttle\":0.5,\"left\":[0.8,0]}");
            Assert.Equal(GamepadState.Trigger(0.5), pad.Input.Throttle);
            Assert.Equal(GamepadState.Axis(0.8), pad.Input.AxisX);
            Assert.True(pad.Input.Pressed(GamepadState.ButtonR2));
            Assert.Equal(0.5, (double)set["throttle"]!, 3);
            Assert.Equal(0.8, (double)set["left"]![0]!, 2);
            Assert.Equal(new[] { "r2" }, set["buttons"]!.AsArray().Select(x => (string)x!).ToArray());

            // what is not given stays: buttons named, the trigger's travel and the stick held; a run does not let go of them
            Ok(s, "gamepad.set", "{\"buttons\":[\"cross\",\"dpad_up\",\"options\"]}");
            Ok(s, "sim.step", "{\"duration\":0.05}");
            var now = Ok(s, "gamepad.get", "{\"id\":\"" + id + "\"}");
            Assert.Equal(new[] { "cross", "r2", "dpad_up", "options" }, now["buttons"]!.AsArray().Select(x => (string)x!).ToArray());
            Assert.Equal(GamepadState.Trigger(0.5), pad.Input.Throttle);
            Assert.Equal(GamepadState.Axis(0.8), pad.Input.AxisX);

            // a trigger named as a button and given no travel is pressed all the way; release lets everything go first
            Ok(s, "gamepad.set", "{\"buttons\":[\"l2\"]}");
            Assert.Equal(1023, pad.Input.Brake);
            Ok(s, "gamepad.set", "{\"release\":true,\"right\":[-1,1]}");
            Assert.True(pad.Input.Brake == 0 && pad.Input.Throttle == 0 && pad.Input.AxisX == 0 && pad.Input.Buttons == 0 && pad.Input.Dpad == 0 && pad.Input.MiscButtons == 0);
            Assert.Equal((-511, 512), (pad.Input.AxisRX, pad.Input.AxisRY));
            Ok(s, "gamepad.set", "{\"power\":false}");
            Assert.False(pad.PoweredOn);
            Assert.False((bool)Ok(s, "gamepad.get")["powered"]!);

            // refused, the report as it was: a button it does not have, a stick past its travel, an object that is no controller
            Assert.Equal("unknown_button", Reason(s, "gamepad.set", "{\"buttons\":[\"crosss\"]}"));
            Assert.Equal("invalid_param", Reason(s, "gamepad.set", "{\"left\":[1.5,0]}"));
            Assert.Equal("invalid_param", Reason(s, "gamepad.set", "{\"throttle\":2}"));
            string other = (string)Ok(s, "object.list").AsArray().First(o => (string)o!["id"]! != id)!["id"]!;
            Assert.Equal("invalid_param", Reason(s, "gamepad.get", "{\"id\":\"" + other + "\"}"));
            Assert.Equal((-511, 512), (pad.Input.AxisRX, pad.Input.AxisRY));
        }

        [Fact]
        public void AnAnalysisReplaysWhatTheSessionGaveTheRunAtItsInstants()
        {
            // [api-girdi-oynat] what the API gave the run, stamped with the simulation time, replayed by analysis.run
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"ps5-car\",\"firmware\":false}");
            string id = (string)Ok(s, "gamepad.list").AsArray()[0]!["id"]!;
            Ok(s, "gamepad.set", "{\"throttle\":0.5}");                    // 0 s
            Ok(s, "sim.step", "{\"duration\":0.1}");
            Ok(s, "gamepad.set", "{\"throttle\":0.5}");                    // the same report again: not kept twice
            Ok(s, "gamepad.set", "{\"left\":[0.8,0]}");                    // 0.1 s
            Assert.Equal("no_firmware", Reason(s, "serial.write", "{\"text\":\"ping\"}"));   // refused: not given, not kept
            Ok(s, "sim.step", "{\"duration\":0.1}");
            Ok(s, "gamepad.set", "{\"power\":false}");                     // 0.2 s: switched off, its report unchanged
            string mark = (string)Ok(s, "sim.checkpoint")["id"]!;
            Ok(s, "gamepad.set", "{\"right\":[0.5,0]}");                   // after the checkpoint: gone with its restore
            Ok(s, "sim.checkpoint_restore", "{\"id\":\"" + mark + "\"}");

            var run = Ok(s, "analysis.run", "{\"seconds\":0.15,\"accuracy\":\"fast\",\"rate\":50,\"inputs\":\"session\"}");
            var inputs = run["inputs"]!;
            Assert.Equal(3, (int)inputs["events"]!);
            Assert.Equal(2, (int)inputs["kinds"]!["gamepad"]!);
            Assert.Equal(1, (int)inputs["kinds"]!["gamepad.power"]!);
            Assert.Equal(0.2, (double)inputs["last_s"]!, 6);
            Assert.Equal(1, (int)inputs["after_end"]!);                    // past the 0.15 s analysed
            Assert.Contains(s.LastAnalysis!.Log, n => n.Contains("(2 olay uygulandı)"));
            var pad = (GamepadNode)((WorldRunner)s.Runner!).Radio!.Find(id)!;
            Assert.False(pad.PoweredOn);                                   // the session's own run stays where it was
            Assert.Equal(0.2, s.Runner!.Time, 6);

            // a journal written elsewhere (the app's format), and what is refused
            string file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rw-inputs-" + System.Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var journal = new InputJournal { Duration = 0.1 };
                journal.AddPad(0.05, id, new GamepadState { Throttle = 1023 });
                journal.Save(file);
                var fromFile = Ok(s, "analysis.run", "{\"seconds\":0.1,\"accuracy\":\"fast\",\"rate\":50,\"inputs\":" + System.Text.Json.JsonSerializer.Serialize(file) + "}");
                Assert.Equal(1, (int)fromFile["inputs"]!["events"]!);
                Assert.Contains(s.LastAnalysis!.Log, n => n.Contains("(1 olay uygulandı)"));
            }
            finally
            {
                System.IO.File.Delete(file);
            }

            Assert.Equal("invalid_param", Reason(s, "analysis.run", "{\"seconds\":0.1,\"inputs\":5}"));
            Assert.Equal("invalid_param", Reason(s, "analysis.run", "{\"seconds\":0.1,\"inputs\":\"inputs.txt\"}"));
            Assert.Equal("invalid_param", Reason(s, "analysis.run", "{\"seconds\":0.1,\"inputs\":" + System.Text.Json.JsonSerializer.Serialize(file) + "}"));

            // a world loaded anew has been given nothing; without inputs the answer has none
            Ok(s, "world.load", "{\"example\":\"ps5-car\",\"firmware\":false}");
            Assert.Equal(0, (int)Ok(s, "analysis.run", "{\"seconds\":0.05,\"accuracy\":\"fast\",\"inputs\":\"session\"}")["inputs"]!["events"]!);
            Assert.Null(Ok(s, "analysis.run", "{\"seconds\":0.05,\"accuracy\":\"fast\"}")["inputs"]);
        }
    }
}
