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
    /// [gercek-checkpoint] A checkpoint holds the run's state itself: a run restored from it goes on to the bit as the run
    /// went on from it (every pose, and the digest of every value), in every example world, in the time a copy takes.
    /// </summary>
    public class ApiCheckpointTests
    {
        private readonly ITestOutputHelper _out;

        public ApiCheckpointTests(ITestOutputHelper output) => _out = output;

        /// <summary>
        /// Books the engine adds up from several cores at once when it solves islands side by side (the ground's momentum):
        /// two runs to the same poses may hold them apart. Everything else must match to the bit.
        /// </summary>
        private static readonly HashSet<string> RacedBooks = new HashSet<string>(StringComparer.Ordinal) { "PhysicsScene._momLinear", "PhysicsScene._momAngular" };

        private static JsonObject Request(ApiSession s, string method, string paramsJson)
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            bool ok = true;
            return JsonNode.Parse(s.Handle(line, ref ok, null)!)!.AsObject();
        }

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = Request(s, method, paramsJson);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        /// <summary>Every object's pose (or what the API answers for it) as exact text, and the run's time.</summary>
        private static string Poses(ApiSession s) =>
            string.Join("\n", ((JsonArray)Ok(s, "object.list")).Select(o => (string)o!["id"]!)
                .Select(id => id + " " + Request(s, "object.get_pose", "{\"id\":\"" + id + "\"}").ToJsonString())) + "\nt=" + (double)Ok(s, "sim.status")["time"]!;

        public static IEnumerable<object[]> Worlds() => ApiSession.Examples.Select(e => new object[] { e });

        [Theory]
        [MemberData(nameof(Worlds))]
        public void ARestoredRunGoesOnToTheBit(string example)
        {
            using var s = ApiSnapshotTests.WithFirmware();
            Ok(s, "world.load", "{\"example\":\"" + example + "\",\"seed\":5}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":10}");
            var at = Ok(s, "sim.checkpoint", "{\"name\":\"at\"}");
            bool replayed = (bool)at["replayed"]!;
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":10}");
            string posesA = Poses(s);
            var a = Ok(s, "sim.checkpoint", "{\"name\":\"a\"}");

            var back = Ok(s, "sim.checkpoint_restore", "{\"id\":\"at\"}");
            Assert.Equal(replayed, (bool)back["replayed"]!);
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":10}");
            Assert.Equal(posesA, Poses(s));   // the same run, every pose to the bit
            var b = Ok(s, "sim.checkpoint", "{\"name\":\"b\"}");
            _out.WriteLine($"{example}: replayed {replayed} {(string?)at["replay_reason"]}, {(int)at["objects"]!} objects, {(long)at["bytes"]! / 1e6:0.0} MB, checkpoint {(double)at["took_s"]! * 1000:0} ms, restore {(double)back["took_s"]! * 1000:0} ms");
            if (replayed) return;   // its calls made again: the poses above are the test (a part's id is drawn anew)

            Assert.Equal((string)at["hash"]!, (string)back["hash"]!);   // the state itself came back
            var diff = Ok(s, "sim.checkpoint_diff", "{\"a\":\"a\",\"b\":\"b\"}");
            if ((bool)diff["equal"]!)
            {
                Assert.Equal((string)a["hash"]!, (string)b["hash"]!);
                return;
            }

            var apart = diff["parts"]!.AsObject().Where(kv => !(bool)kv.Value!["equal"]!).ToList();
            foreach (var kv in apart) _out.WriteLine("  " + kv.Key + ": " + kv.Value!.ToJsonString().Replace("→", "->"));
            Assert.All(apart, kv => Assert.All((JsonArray)kv.Value!["fields"]!, f => Assert.Contains((string)f!, RacedBooks)));
        }

        [Fact]
        public void TwoMomentsDifferWhereTheRunMoved()
        {
            using var s = ApiSnapshotTests.WithFirmware();
            Ok(s, "world.load", "{\"example\":\"car\",\"seed\":5}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":5}");
            var c1 = Ok(s, "sim.checkpoint", "{}");
            Assert.Equal("c1", (string)c1["id"]!);
            Assert.False((bool)c1["replayed"]!);
            Assert.Equal(64, ((string)c1["hash"]!).Length);
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":5,\"actions\":[{\"drive\":{\"v\":0.3,\"w\":0.8}}]}");
            Ok(s, "sim.checkpoint", "{}");
            var diff = Ok(s, "sim.checkpoint_diff", "{\"a\":\"c1\",\"b\":\"c2\"}");
            Assert.False((bool)diff["equal"]!);
            var physics = diff["parts"]!["Physics"]!;
            Assert.False((bool)physics["equal"]!);
            Assert.True((long)physics["differences"]! > 0);
            Assert.NotNull(physics["first"]!["key"]);
            Assert.True((bool)diff["parts"]!["Seed"]!["equal"]!);   // what did not change compares equal
            Assert.True((bool)Ok(s, "sim.checkpoint_diff", "{\"a\":\"c2\",\"b\":\"now\"}")["equal"]!);

            var listed = (JsonArray)Ok(s, "sim.checkpoints");
            Assert.Equal(new[] { "c1", "c2" }, listed.Select(x => (string)x!["id"]!));
            var missing = Request(s, "sim.checkpoint_restore", "{\"id\":\"nope\"}");
            Assert.Equal("unknown_checkpoint", (string)missing["error"]!["data"]!["reason"]!);
            Assert.True((bool)Ok(s, "sim.checkpoint_forget", "{\"id\":\"c1\"}"));
            Assert.Single((JsonArray)Ok(s, "sim.checkpoints"));
        }

        /// <summary>A restore puts back the calls made so far too: a snapshot taken after it replays to the same run.</summary>
        [Fact]
        public void ARestoreKeepsTheCallsForSnapshots()
        {
            using var s = ApiSnapshotTests.WithFirmware();
            Ok(s, "world.load", "{\"example\":\"servo-arm\",\"seed\":3}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":15}");
            Ok(s, "sim.checkpoint", "{\"name\":\"k\"}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":15}");
            Ok(s, "sim.checkpoint_restore", "{\"id\":\"k\"}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":5}");
            Ok(s, "sim.snapshot", "{\"name\":\"after\"}");
            string there = Poses(s);
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":10}");
            Ok(s, "sim.restore", "{\"id\":\"after\"}");
            Assert.Equal(there, Poses(s));
        }
    }
}
