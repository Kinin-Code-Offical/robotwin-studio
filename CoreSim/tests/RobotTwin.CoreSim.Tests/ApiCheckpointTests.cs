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
            // every value to the bit, the books too (the ground's momentum, booked by island since 3d84b5ef, whichever way the
            // islands are solved)
            var diff = Ok(s, "sim.checkpoint_diff", "{\"a\":\"a\",\"b\":\"b\"}");
            if (!(bool)diff["equal"]!)
                foreach (var kv in diff["parts"]!.AsObject().Where(kv => !(bool)kv.Value!["equal"]!))
                    _out.WriteLine("  " + kv.Key + ": " + kv.Value!.ToJsonString().Replace("\u2192", "->"));
            Assert.True((bool)diff["equal"]!, example + " went on otherwise after the restore");
            Assert.Equal((string)a["hash"]!, (string)b["hash"]!);
        }

        /// <summary>
        /// [sivi-karismaz] Oil falling into water, solved as one: their solver's own state comes back with them. [sivi-iki-boy] In smaller particles than the water's: what
        /// has gone over to its size, and what waits to, too.
        /// </summary>
        [Theory]
        [InlineData("0.004")]
        [InlineData("0.0025")]
        public void LiquidsSolvedAsOneGoOnToTheBit(string oil)
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            static string Box(string size, string at, string more) =>
                "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[" + size + "],\"position\":[" + at + "],\"material\":\"CAM\"," + more + "}";
            Ok(s, "world.edit", "{\"ops\":[" + string.Join(",",
                Box("0.048,0.048,0.004", "0,0,0", "\"fixed\":true"),
                Box("0.004,0.048,0.05", "-0.022,0,0.004", "\"fixed\":true"), Box("0.004,0.048,0.05", "0.022,0,0.004", "\"fixed\":true"),
                Box("0.04,0.004,0.05", "0,-0.022,0.004", "\"fixed\":true"), Box("0.04,0.004,0.05", "0,0.022,0.004", "\"fixed\":true"),
                Box("0.04,0.04,0.012", "0,0,0.004", "\"params\":{\"liquid\":\"water\",\"liquid.spacing\":\"0.004\"}"),
                Box("0.02,0.02,0.012", "0,0,0.024", "\"params\":{\"liquid\":\"oil\",\"liquid.spacing\":\"" + oil + "\"}")) + "]}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":6}");
            var at = Ok(s, "sim.checkpoint", "{\"name\":\"at\"}");
            Assert.False((bool)at["replayed"]!);
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":6}");
            Ok(s, "sim.checkpoint", "{\"name\":\"a\"}");
            Ok(s, "sim.checkpoint_restore", "{\"id\":\"at\"}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":6}");
            Ok(s, "sim.checkpoint", "{\"name\":\"b\"}");
            var diff = Ok(s, "sim.checkpoint_diff", "{\"a\":\"a\",\"b\":\"b\"}");
            Assert.True((bool)diff["equal"]!, diff["parts"]!.ToJsonString());
        }

        /// <summary>[hava-kutusu] A part in its own air, boxes in one another round it: the run goes on to the bit, here and from a file.</summary>
        [Fact]
        public void ThePartsOwnAirGoesOnToTheBit()
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rw-checkpoint-" + Guid.NewGuid().ToString("N")), path = System.IO.Path.Combine(dir, "air.rwstate");
            try
            {
                string there;
                using (var s = new ApiSession())
                {
                    Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
                    Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.06,0.04,0.02],\"position\":[0,0,1],\"material\":\"PLA\"," +
                        "\"params\":{\"air3d\":\"1\",\"air3d.cells\":\"96\",\"launch\":\"4\"}}]}");
                    Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":2}");
                    var at = Ok(s, "sim.checkpoint", "{\"name\":\"at\",\"path\":" + System.Text.Json.JsonSerializer.Serialize(path) + "}");
                    Assert.False((bool)at["replayed"]!);
                    Assert.False((bool)at["file_replayed"]!);
                    Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":2}");
                    there = Poses(s);
                    Ok(s, "sim.checkpoint", "{\"name\":\"a\"}");
                    Ok(s, "sim.checkpoint_restore", "{\"id\":\"at\"}");
                    Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":2}");
                    Assert.Equal(there, Poses(s));
                    Ok(s, "sim.checkpoint", "{\"name\":\"b\"}");
                    var diff = Ok(s, "sim.checkpoint_diff", "{\"a\":\"a\",\"b\":\"b\"}");
                    Assert.True((bool)diff["equal"]!, diff["parts"]!.ToJsonString());
                }

                using var t = new ApiSession();
                Ok(t, "sim.checkpoint_restore", "{\"path\":" + System.Text.Json.JsonSerializer.Serialize(path) + "}");
                Ok(t, "sim.step", "{\"dt\":0.01,\"steps\":2}");
                Assert.Equal(there, Poses(t));
            }
            finally
            {
                if (System.IO.Directory.Exists(dir)) System.IO.Directory.Delete(dir, true);
            }
        }

        /// <summary>A .rwstate file read in another session: the same state (its digest) and the same run on from it.</summary>
        [Theory]
        [MemberData(nameof(Worlds))]
        public void AFileBringsTheRunBackInAnotherSession(string example)
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rw-checkpoint-" + Guid.NewGuid().ToString("N"));
            try
            {
                string path = System.IO.Path.Combine(dir, example + ".rwstate");
                string posesA;
                JsonNode at;
                using (var s = ApiSnapshotTests.WithFirmware())
                {
                    Ok(s, "world.load", "{\"example\":\"" + example + "\",\"seed\":5}");
                    Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":10}");
                    at = Ok(s, "sim.checkpoint", "{\"name\":\"at\",\"path\":" + System.Text.Json.JsonSerializer.Serialize(path) + "}");
                    Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":10}");
                    posesA = Poses(s);
                }

                Assert.True(System.IO.File.Exists(path));
                _out.WriteLine($"{example}: file {(long)at["file_bytes"]! / 1e6:0.00} MB, state written {!(bool)at["file_replayed"]!} {(string?)at["file_reason"]}, {(double)at["took_s"]! * 1000:0} ms");
                using var t = ApiSnapshotTests.WithFirmware();
                Ok(t, "world.load", "{\"example\":\"empty\"}");   // another world loaded: the file brings its own
                var back = Ok(t, "sim.checkpoint_restore", "{\"path\":" + System.Text.Json.JsonSerializer.Serialize(path) + "}");
                _out.WriteLine($"  restored in {(double)back["took_s"]! * 1000:0} ms, replayed {(bool)back["replayed"]!}");
                Assert.Equal("at", (string)back["id"]!);
                Assert.Equal((bool)at["file_replayed"]!, (bool)back["replayed"]!);
                if (!(bool)back["replayed"]!) Assert.Equal((string)at["hash"]!, (string)back["hash"]!);
                Ok(t, "sim.step", "{\"dt\":0.01,\"steps\":10}");
                Assert.Equal(posesA, Poses(t));
            }
            finally
            {
                if (System.IO.Directory.Exists(dir)) System.IO.Directory.Delete(dir, true);
            }
        }

        /// <summary>A damaged file is turned away with the world as it was; one of another build only by its calls, when asked.</summary>
        [Fact]
        public void ADamagedOrForeignFileIsTurnedAway()
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rw-checkpoint-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                string path = System.IO.Path.Combine(dir, "car.rwstate");
                using var s = ApiSnapshotTests.WithFirmware();
                Ok(s, "world.load", "{\"example\":\"car\",\"seed\":5}");
                Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":10}");
                Ok(s, "sim.checkpoint", "{\"path\":" + System.Text.Json.JsonSerializer.Serialize(path) + "}");
                Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":10}");
                string there = Poses(s);
                string q(string f) => System.Text.Json.JsonSerializer.Serialize(f);

                string broken = System.IO.Path.Combine(dir, "broken.rwstate");
                var bytes = System.IO.File.ReadAllBytes(path);
                System.IO.File.WriteAllBytes(broken, bytes.Take(bytes.Length / 2).ToArray());
                var bad = Request(s, "sim.checkpoint_restore", "{\"path\":" + q(broken) + "}");
                Assert.Equal("bad_checkpoint", (string)bad["error"]!["data"]!["reason"]!);
                Assert.Equal(there, Poses(s));   // nothing changed

                string foreign = System.IO.Path.Combine(dir, "foreign.rwstate");
                System.IO.File.Copy(path, foreign);
                using (var zip = System.IO.Compression.ZipFile.Open(foreign, System.IO.Compression.ZipArchiveMode.Update))
                {
                    var e = zip.GetEntry("manifest.json")!;
                    JsonObject m;
                    using (var r = new System.IO.StreamReader(e.Open())) m = JsonNode.Parse(r.ReadToEnd())!.AsObject();
                    m["build"]!["core"] = Guid.NewGuid().ToString();
                    e.Delete();
                    using var w = new System.IO.StreamWriter(zip.CreateEntry("manifest.json").Open());
                    w.Write(m.ToJsonString());
                }

                var old = Request(s, "sim.checkpoint_restore", "{\"path\":" + q(foreign) + "}");
                Assert.Equal("checkpoint_version", (string)old["error"]!["data"]!["reason"]!);
                Assert.Equal(there, Poses(s));
                var replayed = Ok(s, "sim.checkpoint_restore", "{\"path\":" + q(foreign) + ",\"replay\":true}");
                Assert.True((bool)replayed["replayed"]!);
                Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":10}");
                Assert.Equal(there, Poses(s));   // its calls made again: the same run (this build)
            }
            finally
            {
                System.IO.Directory.Delete(dir, true);
            }
        }

        /// <summary>
        /// Experiments that branch from one moment: every run starts from its own copy of the checkpoint, its factors given as
        /// commands then, and each gives what restoring the checkpoint and giving the same command by hand gives.
        /// </summary>
        [Fact]
        public void ExperimentsBranchFromACheckpoint()
        {
            using var s = ApiSnapshotTests.WithFirmware();
            Ok(s, "world.load", "{\"example\":\"car\",\"seed\":5}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":30}");
            Ok(s, "sim.checkpoint", "{\"name\":\"k\"}");
            var ex = Ok(s, "experiment.run", "{\"spec\":{\"name\":\"branch\",\"duration\":0.4,\"sample_interval\":0.01,\"repeats\":3,\"from_checkpoint\":\"k\"," +
                "\"factors\":[{\"target\":\"actuator.O2.voltage\",\"values\":[0,6]}],\"metrics\":[{\"name\":\"x\",\"source\":\"Plate.x\",\"reduce\":\"final\"}]}}");
            Assert.Equal("k", (string)ex["from_checkpoint"]!["id"]!);
            var runs = (JsonArray)ex["runs"]!;
            Assert.Equal(2, runs.Count);   // one run a level: a repeat would be the same run
            double x0 = (double)runs[0]!["values"]!["x"]!, x6 = (double)runs[1]!["values"]!["x"]!;
            Assert.NotEqual(x0, x6);
            foreach (var (volts, x) in new[] { (0, x0), (6, x6) })
            {
                Ok(s, "sim.checkpoint_restore", "{\"id\":\"k\"}");
                Ok(s, "actuator.set", "{\"name\":\"O2\",\"mode\":\"voltage\",\"value\":" + volts + "}");
                Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":40}");
                double byHand = (double)Ok(s, "object.get_pose", "{\"id\":\"O1\"}")["position"]![0]!;
                _out.WriteLine($"{volts} V: experiment {x:R}, by hand {byHand:R}");
                Assert.Equal(byHand, x, 9);
            }

            var bad = Request(s, "experiment.run", "{\"spec\":{\"duration\":0.1,\"from_checkpoint\":\"k\",\"factors\":[{\"target\":\"environment.Gravity\",\"values\":[9]}],\"metrics\":[{\"source\":\"Plate.x\"}]}}");
            Assert.Contains("actuator.", (string)bad["error"]!["message"]!);   // a world built otherwise is not a branch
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

        private sealed class Registry
        {
            public static readonly Registry Shared = new Registry();
            public readonly List<string> Types = new List<string>();
        }

        private sealed class Run
        {
            public Registry Uses = Registry.Shared;
            public double Own = 1;
        }

        /// <summary>A thing its type keeps a table of, each made the first time it is asked for: a vapour's numbers, an open model's surface.</summary>
        private sealed class Kept
        {
            public static readonly Dictionary<int, Kept> All = new Dictionary<int, Kept>();
        }

        /// <summary>[ortak-tablo] One session's checkpoint is taken while another's run fills a table both use.</summary>
        [Fact]
        public void ACheckpointIsTakenWhileAnotherSessionFillsASharedTable()
        {
            var mine = new Kept();
            lock (Kept.All) Kept.All[-1] = mine;
            bool stop = false;
            var other = new System.Threading.Thread(() =>
            {
                for (int k = 0; !System.Threading.Volatile.Read(ref stop); k++)
                    lock (Kept.All)
                    {
                        Kept.All[k % 1000] = new Kept();
                        if (k % 1000 == 999)
                            for (int j = 0; j < 1000; j++) Kept.All.Remove(j);
                    }
            });
            other.Start();
            try
            {
                for (int k = 0; k < 2000; k++)
                    Assert.NotNull(StateCopy.Locate(mine, typeof(Kept), new Dictionary<Type, Dictionary<object, (System.Reflection.FieldInfo Field, int Index)>>()));
            }
            finally
            {
                System.Threading.Volatile.Write(ref stop, true);
                other.Join();
            }
        }

        /// <summary>
        /// What a run uses but does not hold (a type's single instance, like the process's behaviour registry that scripts and
        /// plugins fill as they load) is counted by where it is kept, not by what it holds now: another session that registers
        /// a type leaves the run's digest as it was. Read whole, a checkpoint's hash and its restore's parted now and then.
        /// </summary>
        [Fact]
        public void ADigestCountsWhatTheRunHoldsOnly()
        {
            var run = new Run();
            string Of(object o) => StateDigest.Hex(StateDigest.Of(new object?[] { o })[0]);
            string before = Of(run);
            Registry.Shared.Types.Add("script:Fan");
            Assert.Equal(before, Of(run));
            Assert.True(StateDiff.Of(run, new Run(), "run", 0).Equal);
            run.Own = 2;   // the run's own still counts
            Assert.NotEqual(before, Of(run));
            Assert.False(StateDiff.Of(run, new Run(), "run", 0).Equal);
        }
    }
}
