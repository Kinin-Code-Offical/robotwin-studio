using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[api-ir] An infrared remote's keys pressed through the API, read back from the receiver module's pin.</summary>
    public class ApiIrTests
    {
        private readonly ITestOutputHelper _out;

        public ApiIrTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Request(ApiSession s, string method, string paramsJson) =>
            JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!;

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = Request(s, method, paramsJson);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        /// <summary>A remote looking along +X at a TSOP38238 a metre away, on four AA cells (or with its ground wire left off).</summary>
        private static (ApiSession Session, string Remote, string Receiver) Room(bool fed)
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var remote = w.AddComponent(lib, "ir-remote-nec", new WorldPose());
            remote.Parameters["address"] = "0x20";
            var tsop = w.AddComponent(lib, "tsop38238", new WorldPose { X = 1.0, Yaw = 180 });
            var bat = w.AddComponent(lib, "bat-4aa", new WorldPose { X = 1.2 });
            foreach (var o in w.Objects) o.IsStatic = true;
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = tsop.Id, Pin = "VS" });
            if (fed) w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "-" }, new CableEnd { ObjectId = tsop.Id, Pin = "GND" });
            var s = new ApiSession();
            Ok(s, "world.load", new JsonObject { ["world_json"] = w.ToJson() }.ToJsonString());
            return (s, remote.Id, tsop.Id);
        }

        /// <summary>The NEC frames on the receiver's pin over the next <paramref name="seconds"/>, each 32 bits (first bit lowest), and when each began.</summary>
        private static List<(double At, uint Bits)> Listen(ApiSession s, string receiver, double seconds)
        {
            var run = (WorldRunner)s.Runner!;
            string part = run.Circuit!.ComponentRef(receiver)!;
            var frames = new List<(double, uint)>();
            const double slice = 1e-4;
            double fell = 0, rose = 0;
            bool low = false;
            int bit = -1;
            uint bits = 0;
            double began = 0;
            for (int i = 0; i < seconds / slice; i++)
            {
                run.Step(slice);
                bool now = run.Compiled.PinVoltage(run.Simulator!, part, "OUT") < 1.5;
                if (now == low) continue;
                low = now;
                if (!now)
                {
                    rose = run.Time;
                    if (rose - fell > 7e-3) (began, bit, bits) = (fell, 0, 0);   // the 9 ms leader
                    continue;
                }

                double gap = run.Time - rose;
                fell = run.Time;
                if (bit < 0 || gap > 3.5e-3) continue;   // the leader's 4.5 ms space
                if (gap > 1.1e-3) bits |= 1u << bit;
                if (++bit < 32) continue;
                frames.Add((began, bits));
                bit = -1;
            }

            return frames;
        }

        [Fact]
        public void KeysPressedOneAfterAnotherReachTheReceiversPinAsWholeFrames()
        {
            var (s, remote, receiver) = Room(fed: true);
            using (s)
            {
                Ok(s, "sim.step", "{\"duration\":0.01}");
                var list = Ok(s, "ir.list");
                Assert.Equal((remote, 0x20), ((string)list["remotes"]!.AsArray().Single()!["id"]!, (int)list["remotes"]![0]!["address"]!));
                Assert.True((bool)list["receivers"]!.AsArray().Single()!["powered"]!);
                Assert.Equal((21, 0x1C, 0x43), (list["keys"]!.AsObject().Count, (int)list["keys"]!["5"]!, (int)list["keys"]!["play"]!));

                // both at once: the remote sends the second when the first has had its 108 ms
                var five = Ok(s, "ir.send", "{\"key\":\"5\"}");
                var play = Ok(s, "ir.send", "{\"id\":\"" + remote + "\",\"command\":67}");
                Assert.Equal((0x20, 0x1C), ((int)five["address"]!, (int)five["command"]!));
                Assert.Equal(0.108, (double)play["start_s"]! - (double)five["start_s"]!, 9);
                Assert.InRange((double)five["end_s"]! - (double)five["start_s"]!, 0.067, 0.069);
                var seen = five["seen_by"]!.AsArray().Single()!;
                Assert.True((double)seen["signal"]! > 1 && (bool)seen["powered"]!);

                var frames = Listen(s, receiver, 0.2);
                foreach (var (at, bits) in frames) _out.WriteLine($"{at * 1000:F1} ms: 0x{bits:X8}");
                Assert.Equal(new[] { 0xE31CDF20u, 0xBC43DF20u }, frames.Select(f => f.Bits));   // ~command, command, ~address, address
                Assert.InRange(frames[0].At - (double)five["start_s"]!, -2e-4, 2e-4);

                // kept with the session's inputs, so a render can press them again
                Assert.Equal(2, (int)Ok(s, "analysis.run", "{\"seconds\":0.25,\"inputs\":\"session\"}")["inputs"]!["kinds"]!["ir"]!);
            }
        }

        /// <summary>A receiver without its supply sees nothing; a headless run left it working.</summary>
        [Fact]
        public void AReceiverWithoutItsSupplyReadsNothing()
        {
            var (s, _, receiver) = Room(fed: false);
            using (s)
            {
                Ok(s, "sim.step", "{\"duration\":0.01}");
                Assert.False((bool)Ok(s, "ir.list")["receivers"]!.AsArray().Single()!["powered"]!);
                Assert.False((bool)Ok(s, "ir.send", "{\"key\":\"ch+\"}")["seen_by"]!.AsArray().Single()!["powered"]!);
                Assert.Empty(Listen(s, receiver, 0.08));
            }
        }

        [Fact]
        public void AKeyTheRemoteDoesNotHaveIsRefused()
        {
            var (s, _, receiver) = Room(fed: true);
            using (s)
            {
                JsonNode Error(string p) => Request(s, "ir.send", p)["error"]!;
                Assert.Equal("unknown_key", (string)Error("{\"key\":\"paly\"}")["data"]!["reason"]!);
                Assert.Contains("play", (string)Error("{\"key\":\"paly\"}")["message"]!);
                Assert.Contains("not both", (string)Error("{\"key\":\"5\",\"command\":3}")["message"]!);
                Assert.Contains("ir.list", (string)Error("{}")["message"]!);
                Assert.Contains("not an infrared remote", (string)Error("{\"key\":\"5\",\"id\":\"" + receiver + "\"}")["message"]!);
            }
        }
    }
}
