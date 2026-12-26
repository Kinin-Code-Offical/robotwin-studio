using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [durum-imza] A .rwstate file somebody else wrote, or one changed since, runs nothing of its own: a state holds methods by
    /// name, so only a file this user signed is read. [geri-donus-dosya] A run brought back is the run alone: the files, the
    /// drafts, the experiments and the film stay as they are.
    /// </summary>
    public sealed class CheckpointSafetyTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "rw-checkpoint-safe-" + Guid.NewGuid().ToString("N"));

        public CheckpointSafetyTests() => Directory.CreateDirectory(_dir);

        public void Dispose() => Directory.Delete(_dir, true);

        private static string Q(string text) => JsonSerializer.Serialize(text);

        private static JsonObject Request(ApiSession s, string method, string paramsJson = "{}") =>
            JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!.AsObject();

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = Request(s, method, paramsJson);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static string Reason(JsonObject answer) => (string?)answer["error"]?["data"]?["reason"] ?? "no error";

        private static int _ran;

        /// <summary>A method of the program a state file can name.</summary>
        internal static void Ran(double time) => Interlocked.Increment(ref _ran);

        /// <summary>A file whose state calls <see cref="Ran"/> at every step.</summary>
        private string Planted()
        {
            string path = Path.Combine(_dir, "a.rwstate");
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":3}");
            s.Runner!.AddPump(Ran);
            Assert.False((bool)Ok(s, "sim.checkpoint", "{\"path\":" + Q(path) + "}")["file_replayed"]!);
            return path;
        }

        private static void Rewrite(string path, string entry, Func<byte[], byte[]?> change)
        {
            using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
            var e = zip.GetEntry(entry)!;
            using var ms = new MemoryStream();
            using (var s = e.Open()) s.CopyTo(ms);
            e.Delete();
            if (change(ms.ToArray()) is not { } bytes) return;
            using var w = zip.CreateEntry(entry).Open();
            w.Write(bytes, 0, bytes.Length);
        }

        [Fact]
        public void AStateIsReadOnlyFromAFileOfOnesOwn()
        {
            string path = Planted();
            using (var own = new ApiSession())
            {
                int before = _ran;
                Assert.False((bool)Ok(own, "sim.checkpoint_restore", "{\"path\":" + Q(path) + "}")["replayed"]!);
                Ok(own, "sim.step", "{\"dt\":0.01,\"steps\":2}");
                Assert.True(_ran > before);   // one's own state is the run as it was, what listened to it too
            }

            int since = _ran;
            var changes = new (string Entry, Func<byte[], byte[]?> Change)[]
            {
                ("signature", _ => null),
                ("signature", _ => Array.Empty<byte>()),
                ("signature", x => x.Reverse().ToArray()),   // another user's key gives another signature
                ("state.bin", x => { x[x.Length / 2] ^= 1; return x; }),
                ("manifest.json", x => Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(x).Replace("\"id\": \"c1\"", "\"id\": \"c2\""))),
                ("calls.json", x => Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(x) + " ")),
            };
            foreach (var (entry, change) in changes)
            {
                string other = Path.Combine(_dir, "b.rwstate");
                File.Copy(path, other, true);
                Rewrite(other, entry, change);
                using var s = new ApiSession();
                Ok(s, "world.load", "{\"example\":\"empty\"}");
                Assert.Equal("checkpoint_foreign", Reason(Request(s, "sim.checkpoint_restore", "{\"path\":" + Q(other) + "}")));
                Assert.Equal(0.0, (double)Ok(s, "sim.status")["time"]!);   // the loaded world as it was
                var back = Ok(s, "sim.checkpoint_restore", "{\"path\":" + Q(other) + ",\"replay\":true}");
                Assert.True((bool)back["replayed"]!);
                Assert.Equal(0.03, (double)back["time"]!, 9);
                Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":2}");
            }

            Assert.Equal(since, _ran);
        }

        /// <summary>The calls of somebody else's file: the run's own are made, no other is.</summary>
        [Fact]
        public void AFilesCallsReachNothingButTheRun()
        {
            string path = Planted(), written = Path.Combine(_dir, "written.rwworld"), film = Path.Combine(_dir, "film.mp4");
            Rewrite(path, "calls.json", x =>
            {
                var o = JsonNode.Parse(x)!.AsObject();
                var calls = (JsonArray)o["calls"]!;
                foreach (string call in new[]
                {
                    "{\"method\":\"shutdown\"}", "{\"method\":\"no.such.method\"}",
                    "{\"method\":\"world.save\",\"params\":{\"path\":" + Q(written) + "}}",
                    "{\"method\":\"sim.checkpoint\",\"params\":{\"path\":" + Q(written) + "}}",
                    "{\"method\":\"render.record\",\"params\":{\"path\":" + Q(film) + ",\"width\":64,\"height\":48}}",
                    "{\"method\":\"hil.connect\",\"params\":{\"board\":\"Uno\",\"tcp\":\"127.0.0.1:9\"}}",
                    "{\"method\":\"modbus.client\",\"params\":{\"plc\":\"PLC\",\"host\":\"127.0.0.1\",\"port\":9}}",
                    "{\"method\":\"sim.step\",\"params\":{\"dt\":0.01,\"steps\":4}}",
                }) calls.Add(JsonNode.Parse(call));
                return Encoding.UTF8.GetBytes(o.ToJsonString());
            });
            bool closed = false;
            using var s = new ApiSession(new ApiHostOptions { Shutdown = () => closed = true });
            var back = Ok(s, "sim.checkpoint_restore", "{\"path\":" + Q(path) + ",\"replay\":true}");
            Assert.Equal(0.07, (double)back["time"]!, 9);
            Assert.Equal(new[] { "hil.connect", "modbus.client" }, ((JsonArray)back["left_out"]!).Select(x => (string)x!));
            Assert.False(closed);
            Assert.Equal(new[] { "a.rwstate" }, Directory.GetFiles(_dir).Select(Path.GetFileName));

            Rewrite(path, "calls.json", x => Encoding.UTF8.GetBytes("{\"load\":{\"example\":\"empty\"},\"calls\":[7]}"));
            Assert.Equal("bad_checkpoint", Reason(Request(s, "sim.checkpoint_restore", "{\"path\":" + Q(path) + ",\"replay\":true}")));
            Assert.Equal(0.07, (double)Ok(s, "sim.status")["time"]!, 9);
        }

        /// <summary>One key for a user, whichever of the user's programs asks for it first; a damaged one is made anew.</summary>
        [Fact]
        public void EveryProgramOfAUserHasTheSameKey()
        {
            string file = Path.Combine(_dir, "keys", "state.key");
            var keys = new byte[]?[16];
            Parallel.For(0, keys.Length, new ParallelOptions { MaxDegreeOfParallelism = keys.Length }, i => keys[i] = StateSeal.Kept(file));
            Assert.All(keys, k => Assert.Equal(File.ReadAllBytes(file), k));
            Assert.Equal(32, keys[0]!.Length);
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(file)!, "*.tmp"));
            File.WriteAllBytes(file, new byte[5]);
            var again = StateSeal.Kept(file)!;
            Assert.Equal(32, again.Length);
            Assert.Equal(again, StateSeal.Kept(file));
            Assert.Null(StateSeal.Kept(Path.Combine(file, "under-a-file", "state.key")));   // nowhere to keep it: the process's own is used
        }

        /// <summary>
        /// Every call a restore makes again and that takes a file only reads it, or is made again without it. A new method that
        /// writes one fails here until it is put in Pure or in WritesFile (ApiSession.Snapshot.cs).
        /// </summary>
        [Fact]
        public void WhatIsMadeAgainWritesNoFile()
        {
            var reads = new HashSet<string> { "firmware.build", "firmware.set", "task.open", "load.add", "load.set", "world.couplings" };
            using var s = new ApiSession();
            var found = new List<string>();
            foreach (var m in ((JsonObject)Ok(s, "methods")).Select(kv => kv.Key).Where(ApiSession.Journaled))
            {
                var names = ((JsonObject)Ok(s, "api.schema", "{\"method\":\"" + m + "\"}")["params"]!["properties"]!).Select(kv => kv.Key);
                if (names.Any(n => n is "path" or "paths" or "out" or "file" or "folder" or "checkpoint" or "resume") && !reads.Contains(m) && !ApiSession.WritesFile.ContainsKey(m)) found.Add(m);
            }

            Assert.True(found.Count == 0, string.Join(", ", found));
        }

        [Fact]
        public void ARestoreLeavesTheFilesAsTheyAre()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"line-follower\"}");
            Ok(s, "circuit.new");
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"resistor\",\"ref\":\"R1\"}]}");
            Ok(s, "pcb.layout");
            Ok(s, "model.new");
            Ok(s, "model.edit", "{\"ops\":[{\"op\":\"add_shape\",\"kind\":\"box\",\"params\":{\"x\":60,\"y\":40,\"z\":20}}]}");
            var made = new List<string>();
            foreach (var (method, name, more) in new[]
            {
                ("pcb.gerber", "board.zip", ""), ("doc.render", "sheet.svg", ",\"kind\":\"schematic\",\"format\":\"svg\""), ("model.save", "part.rwmodel", ""), ("model.export", "part.stl", ""),
                ("sensors.record", "log.csv", ",\"duration_s\":0.05"),
            })
            {
                string path = Path.Combine(_dir, name);
                Ok(s, method, "{\"path\":" + Q(path) + more + "}");
                Assert.True(File.Exists(path), method);
                File.WriteAllText(path, "what the user made of it since");
                made.Add(path);
            }

            double time = (double)Ok(s, "sim.status")["time"]!;
            Assert.True(time >= 0.05 - 1e-9);   // the record moved the run: it is made again, without its file
            Ok(s, "sim.snapshot", "{\"name\":\"a\"}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":2}");
            Assert.Equal(time, (double)Ok(s, "sim.restore", "{\"id\":\"a\"}")["time"]!, 9);
            Assert.All(made, path => Assert.Equal("what the user made of it since", File.ReadAllText(path)));
        }

        /// <summary>The part, the board and the assembly drafts are the user's, not the run's.</summary>
        [Fact]
        public void ARestoreLeavesTheDraftsAndTheirUndoAsTheyAre()
        {
            using var s = new ApiSession();
            Ok(s, "model.new");
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            string add = "{\"ops\":[{\"op\":\"add_shape\",\"kind\":\"box\",\"params\":{\"x\":60,\"y\":40,\"z\":20}}]}";
            Ok(s, "model.edit", add);
            Ok(s, "sim.snapshot", "{\"name\":\"a\"}");
            Ok(s, "model.edit", add);
            Ok(s, "sim.restore", "{\"id\":\"a\"}");
            Assert.Equal(2, ((JsonArray)Ok(s, "model.get")["objects"]!).Count);
            Assert.Equal("model.edit", (string)Ok(s, "edit.undo")["undone"]!);
            Assert.Single((JsonArray)Ok(s, "model.get")["objects"]!);
        }

        /// <summary>An assembly opened is a world of its own: what was done to the world before is not done to it.</summary>
        [Fact]
        public void AnOpenedAssemblyStartsFromItself()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":5}");
            Ok(s, "circuit.new");
            Ok(s, "assembly.open");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.1,0.1,0.1],\"position\":[0,0,0.5],\"name\":\"Kutu\"}]}");
            Ok(s, "assembly.save");
            Ok(s, "circuit.new");
            Ok(s, "assembly.open");
            Assert.Equal(0, (int)Ok(s, "sim.snapshot", "{\"name\":\"empty\"}")["calls"]!);
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.1,0.1,0.1],\"position\":[0,0,0.5],\"name\":\"Kutu\"}]}");
            Ok(s, "assembly.save");
            Ok(s, "sim.restore", "{\"id\":\"empty\"}");
            Assert.Empty((JsonArray)Ok(s, "object.list"));   // the assembly as it was opened, not as it was saved later
            Assert.Single((JsonArray)Ok(s, "assembly.open")["objects"]!);   // and the draft's as it was saved last
        }

        /// <summary>What a restore no longer makes again leaves the run as it is, value by value.</summary>
        [Theory]
        [InlineData("dataset.generate", "{\"path\":\"set\",\"frames\":1,\"width\":64,\"height\":48,\"outputs\":[\"rgb\",\"instance\",\"physics\"],\"predict_s\":0.1}")]
        [InlineData("doc.render", "{\"kind\":\"assembly\"}")]
        [InlineData("render.frame", "{\"width\":64,\"height\":48}")]
        [InlineData("render.record", "{\"width\":64,\"height\":48}")]
        [InlineData("render.queue", "{\"jobs\":[{\"path\":\"one.png\",\"width\":64,\"height\":48}]}")]
        [InlineData("experiment.start", "{\"spec\":{\"name\":\"n\",\"duration\":0.05,\"metrics\":[{\"name\":\"t\",\"source\":\"time\",\"reduce\":\"final\"}]}}")]
        [InlineData("cfd.solve", "{\"box\":[[0,0,1],[0.1,0.1,1.1]],\"cell_mm\":20,\"faces\":{\"x_min\":{\"pressure_pa\":0.01},\"x_max\":{\"pressure_pa\":0}},\"max_steps\":20}")]
        public void WhatIsNotMadeAgainLeavesTheRunAsItIs(string method, string paramsJson)
        {
            using var s = new ApiSession(new ApiHostOptions { Workspace = _dir });
            Ok(s, "world.load", "{\"example\":\"sarkac\",\"world\":true}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":5}");
            Ok(s, "sim.checkpoint", "{\"name\":\"before\"}");
            Ok(s, method, paramsJson);
            var diff = Ok(s, "sim.checkpoint_diff", "{\"a\":\"before\",\"b\":\"now\"}");
            Assert.True((bool)diff["equal"]!, string.Join("\n", ((JsonObject)diff["parts"]!).Where(kv => !(bool)kv.Value!["equal"]!).Select(kv => kv.Key + " " + kv.Value!.ToJsonString())));
            if (method == "experiment.start")   // (it reads the workspace the test removes)
                for (int i = 0; i < 600 && (string)((JsonArray)Ok(s, "experiment.status"))[0]!["state"]! == "running"; i++) Thread.Sleep(50);
            if (method == "render.queue")
                for (int i = 0; i < 600 && !File.Exists(Path.Combine(_dir, "one.png")); i++) Thread.Sleep(50);
        }

        /// <summary>
        /// [bakilan-kosu] Every method that needs nothing said and is not made again on a restore leaves a circuit, a vehicle and
        /// a world as they are: the first look at the signals or the first save of the world made another state of the run.
        /// </summary>
        [Theory]
        [InlineData("{\"example\":\"obstacle-avoider\"}")]
        [InlineData("{\"example\":\"servo-arm\",\"world\":true}")]
        [InlineData("{\"example\":\"arduino-blink\",\"world\":false}")]
        public void ARunLookedAtIsTheRun(string load)
        {
            using var s = new ApiSession(new ApiHostOptions { Workspace = _dir });
            Ok(s, "world.load", load);
            Ok(s, "sim.step", "{\"dt\":0.02,\"steps\":5}");
            Ok(s, "circuit.new");
            JsonObject Run()
            {
                var state = Ok(s, "sim.checkpoint");
                Ok(s, "sim.checkpoint_forget", "{\"id\":\"" + (string)state["id"]! + "\"}");
                var parts = (JsonObject)state["parts"]!.DeepClone();
                parts.Remove("session");   // (the drafts)
                return parts;
            }

            var before = Run();
            Assert.Equal(before.ToJsonString(), Run().ToJsonString());
            var changed = new List<string>();
            int asked = 0;
            foreach (var m in (JsonArray)Ok(s, "api.openrpc")["methods"]!)
            {
                string method = (string)m!["name"]!;
                if (ApiSession.Journaled(method) || ((JsonArray)m["params"]!).Any(p => (bool?)p!["required"] == true)) continue;
                if (method is "shutdown" or "world.reset" or "circuit.run" or "circuit.new" or "assembly.open" || method.StartsWith("sim.checkpoint") || method.StartsWith("edit.") || method.StartsWith("world.un") || method.StartsWith("world.re")) continue;   // they load another run, or are asked with above
                if (Request(s, method)["error"] != null) continue;
                asked++;
                var after = Run();
                if (JsonNode.DeepEquals(before, after)) continue;
                changed.Add(method + ": " + string.Join(", ", after.Where(kv => !JsonNode.DeepEquals(kv.Value, before[kv.Key])).Select(kv => kv.Key)));
                before = after;
            }

            Assert.Empty(changed);
            Assert.True(asked > 30, asked + " methods answered");
        }

        /// <summary>
        /// [zemin-kosunun] A run looked at is the run: the first picture of soil laid the cables with a second physics on the same
        /// world, and the ruts the run had made were gone from under its wheels.
        /// </summary>
        [Fact]
        public void APictureLeavesTheGroundTheRunStandsOn()
        {
            string Poses(bool looked)
            {
                using var s = new ApiSession();
                Ok(s, "world.load", "{\"example\":\"toprak-alani\",\"seed\":3}");
                for (int i = 0; i < 3; i++)
                {
                    Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":4}");
                    if (looked) Ok(s, "render.frame", "{\"width\":48,\"height\":32}");
                }

                return string.Join("\n", ((JsonArray)Ok(s, "object.list")).Select(o => (string)o!["id"]!).Select(id => id + " " + Request(s, "object.get_pose", "{\"id\":\"" + id + "\"}").ToJsonString()));
            }

            Assert.Equal(Poses(false), Poses(true));
        }

        /// <summary>
        /// [ayni-ozet] The digest is the state's: a world opened twice and run the same is the same state, whatever the computer
        /// was busy with, and a picture of one of them changes nothing.
        /// </summary>
        [Theory]
        [InlineData("line-follower")]
        [InlineData("quadcopter")]
        [InlineData("two-boards")]
        [InlineData("lights")]
        [InlineData("toprak-alani")]
        [InlineData("buhar-kapak")]
        [InlineData("kagit-dusurme")]
        public void TwoRunsOfOneWorldAreTheSameState(string example)
        {
            using var first = new ApiSession();
            string was = Digest(first, false);
            foreach (bool looked in new[] { false, true })
            {
                using var again = new ApiSession();
                if (Digest(again, looked) == was) continue;
                var d = StateDiff.Of(first.Runner, again.Runner, "run", 0);   // (says where: it has been seen once in some seven hundred runs)
                Assert.Fail($"{example}{(looked ? ", looked at" : "")}: {d.Differences} differences, at {d.FirstKey}: {d.FirstA} / {d.FirstB}; {string.Join(" ", d.Fields.Take(20))}");
            }

            string Digest(ApiSession s, bool looked)
            {
                Ok(s, "world.load", "{\"example\":\"" + example + "\",\"world\":" + (example == "quadcopter" ? "false" : "true") + ",\"seed\":3,\"clock\":1700000000}");
                Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":12}");
                if (looked) Ok(s, "render.frame", "{\"width\":48,\"height\":32}");
                return ((JsonObject)Ok(s, "sim.checkpoint", "{\"name\":\"k\"}")!["parts"]!).ToJsonString();
            }
        }

        /// <summary>
        /// [ortak-sekil] The runs of a process share the shapes of equal parts, and what is worked out on a shape when somebody first
        /// asks for it is there for all of them: another run's asking is no change of this one's state.
        /// </summary>
        [Theory]
        [InlineData("lights")]
        [InlineData("servo-arm")]
        [InlineData("car")]
        public void WhatAnotherRunAsksASharedShapeIsNoPartOfThisOnesState(string example)
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"" + example + "\",\"world\":true,\"seed\":3,\"clock\":1700000000}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":2}");
            var core = typeof(CollisionShape).GetField("_core", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var shapes = ((WorldRunner)s.Runner!).Physics!.Scene.Bodies.SelectMany(b => (b.Pieces ?? Array.Empty<CollisionShape>()).Append(b.Shape)).Where(x => x != null).ToList();
            foreach (var shape in shapes) core.SetValue(shape, null);
            string was = Digest();
            foreach (var shape in shapes) Assert.NotNull(shape!.Core);
            Assert.Equal(was, Digest());

            string Digest() => ((JsonObject)Ok(s, "sim.checkpoint", "{\"name\":\"k\"}")!["parts"]!).ToJsonString();
        }

        /// <summary>
        /// [ayni-ozet] The parts of a circuit are solved side by side or in turn, whichever was measured to be cheaper: how busy the
        /// computer was is no part of the state.
        /// </summary>
        [Fact]
        public void HowTheCircuitsPartsWereSolvedIsNoPartOfTheState()
        {
            string Digest(bool sideBySide)
            {
                using var s = new ApiSession();
                Ok(s, "world.load", "{\"example\":\"lights\",\"world\":true,\"seed\":3,\"clock\":1700000000}");
                var sim = s.Runner!.Simulator!;
                sim.ForceSideBySide = sideBySide;
                Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":4}");
                Assert.Equal(sideBySide, sim.PartsSideBySide);
                Assert.True(sim.PartCount > 1, sim.PartCount + " part");
                sim.ForceSideBySide = null;
                return ((JsonObject)Ok(s, "sim.checkpoint", "{\"name\":\"k\"}")!["parts"]!).ToJsonString();
            }

            string inTurn = Digest(false);
            for (int i = 0; i < 6; i++) Assert.Equal(inTurn, Digest(true));   // (the parts come in another order each time)
        }

        /// <summary>
        /// [buhar-bekle] The air over a boiling pot is solved beside the step: a checkpoint taken the moment the step has ended waits
        /// for it, and holds the state itself.
        /// </summary>
        [Fact]
        public void TheAirStillBeingSolvedIsWaitedFor()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"buhar-kapak\",\"world\":true,\"seed\":3,\"clock\":1700000000}");
            for (int k = 0; k < 12; k++)
            {
                Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":1}");
                var kept = Ok(s, "sim.checkpoint", "{\"name\":\"k\"}");
                Assert.False((bool)kept["replayed"]!, "after step " + (k + 1) + ": " + (string?)kept["replay_reason"]);
                Assert.Equal((string)kept["hash"]!, (string)Ok(s, "sim.checkpoint", "{\"name\":\"again\"}")["hash"]!);
            }
        }

        /// <summary>A film goes on over a restore and a new episode, and is no part of the run's state.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AFilmGoesOnWithTheRunBroughtBack(bool toFile)
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            string path = Path.Combine(_dir, "film.mp4");
            Ok(s, "render.record", "{\"fps\":50,\"width\":64,\"height\":48" + (toFile ? ",\"path\":" + Q(path) : "") + "}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":8}");   // t = 0 … 0.08: 5 pictures
            Ok(s, "sim.snapshot", "{\"name\":\"a\"}");
            var kept = Ok(s, "sim.checkpoint", "{\"name\":\"a\"}");
            Assert.False((bool)kept["replayed"]!);   // an open film file kept the run from being copied
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":4}");   // 7
            Ok(s, "sim.checkpoint_restore", "{\"id\":\"a\"}");
            Assert.Equal((string)kept["hash"]!, (string)Ok(s, "sim.checkpoint", "{\"name\":\"b\"}")["hash"]!);
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":6}");   // three pictures, and the moment it was put back to
            Ok(s, "sim.restore", "{\"id\":\"a\"}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":6}");
            Ok(s, "world.reset");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":6}");
            var film = Ok(s, "render.record_stop");
            Assert.InRange((int)film["frames"]!, 7 + 3 * 3, 7 + 3 * 4);
            if (toFile) Assert.Equal((long)film["bytes"]!, new FileInfo(path).Length);
        }
    }
}
