using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Ros;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;
using FakeRosbridge = RobotTwin.CoreSim.Tests.RosBridgeTests.FakeRosbridge;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[ros-dayanikli] What comes over the ROS link is another program's: a message of another shape is passed over, and a slow network costs messages, not memory.</summary>
    public class RosRobustnessTests
    {
        private readonly ITestOutputHelper _out;

        public RosRobustnessTests(ITestOutputHelper output) => _out = output;

        private const string Action = RosWorldLink.DefaultTrajectoryAction;

        private sealed class Arm : IDisposable
        {
            public readonly FakeRosbridge Server = new FakeRosbridge();
            public readonly WorldRunner Runner;
            public readonly RosBridgeClient Ros;
            public readonly RosWorldLink Link;

            public Arm()
            {
                var world = new WorldDocument();
                UrdfImport.Import(Path.Combine(AppContext.BaseDirectory, "Fixtures", "rw_arm4.urdf.xacro"), world);
                Runner = new WorldRunner(world, new RunnerOptions { Firmware = false });
                Ros = new RosBridgeClient(new Uri($"ws://localhost:{Server.Port}/"));
                Ros.ConnectAsync(TimeSpan.FromSeconds(60)).GetAwaiter().GetResult();
                Link = new RosWorldLink(Ros, world, Runner.Physics!);
                Elbow = world.Joints.Single(j => j.RosName == "j3_elbow").Id;
            }

            public string Elbow { get; }

            public double ElbowRad => Runner.Physics!.Scene.Joints.Single(j => j.Id == Elbow).Angle;

            public double ElbowTarget => Runner.Physics!.JointDriveState(Elbow)!.Value.Target * Math.PI / 180;

            public async Task Until(Func<bool> done, double seconds = 240)
            {
                for (var w = Stopwatch.StartNew(); !done() && w.Elapsed.TotalSeconds < seconds; await Task.Delay(2)) Link.Step(Runner.Time);
            }

            public void Run(double seconds)
            {
                for (double end = Runner.Time + seconds; Runner.Time < end;)
                {
                    Runner.Step(0.01);
                    Link.Step(Runner.Time);
                }
            }

            public void Dispose()
            {
                Ros.Dispose();
                Runner.Dispose();
                Server.Dispose();
            }
        }

        private static string Command(string msg) => "{\"op\":\"publish\",\"topic\":\"/joint_command\",\"msg\":" + msg + "}";

        private static string Path1(string msg) => "{\"op\":\"publish\",\"topic\":\"/joint_trajectory\",\"msg\":" + msg + "}";

        private static string Goal(string id, string args) => "{\"op\":\"send_action_goal\",\"id\":" + id + ",\"action\":\"" + Action + "\",\"args\":" + args + "}";

        private const string Good = "{\"joint_names\":[\"j3_elbow\"],\"points\":[{\"positions\":[0.2],\"time_from_start\":{\"sec\":0,\"nanosec\":500000000}}]}";

        public static TheoryData<string, string> Strange() => new TheoryData<string, string>
        {
            { "not json", "hello" },
            { "a number", "7" },
            { "a list", "[1,2,3]" },
            { "op is a number", "{\"op\":5}" },
            { "op is an object", "{\"op\":{\"a\":1}}" },
            { "op twice", "{\"op\":\"publish\",\"op\":\"publish\",\"topic\":\"/joint_command\",\"msg\":{}}" },
            { "topic is a number", "{\"op\":\"publish\",\"topic\":7,\"msg\":{}}" },
            { "msg is null", Command("null") },
            { "msg is a number", Command("5") },
            { "msg is a list", Command("[1]") },
            { "a field twice", Command("{\"name\":[\"j3_elbow\"],\"name\":[\"j3_elbow\"],\"position\":[1]}") },
            { "names are numbers", Command("{\"name\":[5],\"position\":[1]}") },
            { "names are objects", Command("{\"name\":[{}],\"position\":[1]}") },
            { "position is text", Command("{\"name\":[\"j3_elbow\"],\"position\":[\"1\"]}") },
            { "position is null", Command("{\"name\":[\"j3_elbow\"],\"position\":[null]}") },
            { "position is NaN", Command("{\"name\":[\"j3_elbow\"],\"position\":[NaN]}") },
            { "position is infinite", Command("{\"name\":[\"j3_elbow\"],\"position\":[1e999]}") },
            { "position too large in degrees", Command("{\"name\":[\"j3_elbow\"],\"position\":[1e308]}") },
            { "trajectory: a number", Path1("5") },
            { "trajectory: names are numbers", Path1("{\"joint_names\":[5],\"points\":[{}]}") },
            { "trajectory: points are numbers", Path1("{\"joint_names\":[\"j3_elbow\"],\"points\":[5]}") },
            { "trajectory: time is a number", Path1("{\"joint_names\":[\"j3_elbow\"],\"points\":[{\"positions\":[1],\"time_from_start\":5}]}") },
            { "trajectory: a position is null", Path1("{\"joint_names\":[\"j3_elbow\"],\"points\":[{\"positions\":[null],\"time_from_start\":{\"sec\":0,\"nanosec\":1}}]}") },
            { "trajectory: infinite", Path1("{\"joint_names\":[\"j3_elbow\"],\"points\":[{\"positions\":[1e999],\"time_from_start\":{\"sec\":0,\"nanosec\":1}}]}") },
            { "goal: id is a number", Goal("5", "{\"trajectory\":" + Good + "}") },
            { "goal: args is a number", Goal("\"g\"", "5") },
            { "goal: trajectory is a number", Goal("\"g\"", "{\"trajectory\":5}") },
            { "goal: a tolerance is a number", Goal("\"g\"", "{\"trajectory\":{\"joint_names\":[5],\"points\":[]},\"goal_tolerance\":[5]}") },
            { "goal: action is a number", "{\"op\":\"send_action_goal\",\"id\":\"g\",\"action\":5}" },
            { "cancel: id is an object", "{\"op\":\"cancel_action_goal\",\"id\":{},\"action\":\"" + Action + "\"}" }
        };

        [Theory]
        [MemberData(nameof(Strange))]
        public async Task AMessageOfAnotherShapeIsPassedOver(string what, string text)
        {
            using var a = new Arm();
            double target = a.ElbowTarget;
            await a.Server.Send(text);
            await a.Server.Send(Path1("{\"joint_names\":[\"marker\"],\"points\":[{}]}"));   // (it takes over from nothing that is running)
            await a.Until(() => a.Link.UnknownNames.Contains("marker"));   // what came after it is read
            Assert.True(a.Link.UnknownNames.Contains("marker"), what + ": nothing is received any more");
            a.Run(0.05);
            Assert.True(a.Ros.Connected && a.Ros.Error == null, a.Ros.Error);
            Assert.Equal(target, a.ElbowTarget);   // and it moved nothing
            Assert.Equal((0L, 0L), (a.Link.Commands, a.Link.Trajectories));
            Assert.True(a.Ros.Unreadable + a.Link.Refused + a.Link.UnknownNames.Count + a.Link.GoalResults.Count >= 2, "nothing tells of it");   // (the marker is one)
        }

        /// <summary>rosbridge sends a NaN as null; ros2_control's controller refuses such a trajectory, it does not take it for zero.</summary>
        [Fact]
        public async Task ANaNInATrajectoryIsNotZero()
        {
            using var a = new Arm();
            await a.Server.Send(Command("{\"name\":[\"j3_elbow\"],\"position\":[0.5]}"));
            await a.Until(() => a.Link.Commands == 1);
            a.Run(1);
            Assert.InRange(a.ElbowRad, 0.45, 0.55);
            await a.Server.Send(Goal("\"g1\"", "{\"trajectory\":{\"joint_names\":[\"j3_elbow\"],\"points\":[{\"positions\":[null],\"time_from_start\":{\"sec\":0,\"nanosec\":200000000}}]}}"));
            await a.Until(() => a.Link.Goals == 1);
            a.Run(1);
            Assert.InRange(a.ElbowRad, 0.45, 0.55);
            Assert.Equal(("g1", 6, RosWorldLink.InvalidGoal), a.Link.GoalResults.Single());
            Assert.Contains("Point 1", a.Link.Refusal!.Value.English);

            // nor is a trajectory followed around its bad point
            await a.Server.Send(Path1("{\"joint_names\":[\"j3_elbow\"],\"points\":[{\"positions\":[0.6],\"time_from_start\":{\"sec\":1}},{\"positions\":[null],\"time_from_start\":{\"sec\":2}},{\"positions\":[-0.6],\"time_from_start\":{\"sec\":3}}]}"));
            await a.Until(() => a.Link.Refused == 2);
            Assert.False(a.Link.Following);
            Assert.Contains("Point 2", a.Link.Refusal!.Value.English);
        }

        /// <summary>The same for a rover's speed: the message is left out, and a base nobody drives stops by itself.</summary>
        [Theory]
        [InlineData("{\"linear\":5}")]
        [InlineData("{\"linear\":{\"x\":null},\"angular\":{\"z\":0}}")]
        [InlineData("{\"linear\":{\"x\":1e999}}")]
        [InlineData("{\"linear\":{\"x\":1e308}}")]
        [InlineData("{\"linear\":{\"x\":\"1\"}}")]
        public async Task ARoversSpeedThatIsNoNumberIsLeftOut(string twist)
        {
            using var server = new FakeRosbridge();
            var world = new WorldDocument();
            UrdfImport.Import(Path.Combine(AppContext.BaseDirectory, "Fixtures", "rw_rover.urdf"), world);
            using var runner = new WorldRunner(world, new RunnerOptions { Firmware = false });
            using var ros = new RosBridgeClient(new Uri($"ws://localhost:{server.Port}/"));
            await ros.ConnectAsync(TimeSpan.FromSeconds(60));
            var link = new RosWorldLink(ros, world, runner.Physics!);
            var rover = link.Bases.Single();
            async Task Send(string msg, Func<bool> came)
            {
                await server.Send("{\"op\":\"publish\",\"topic\":\"/cmd_vel\",\"msg\":" + msg + "}");
                for (var w = Stopwatch.StartNew(); !came() && w.Elapsed.TotalSeconds < 10; await Task.Delay(2)) link.Step(runner.Time);
            }

            await Send("{\"linear\":{\"x\":0.2}}", () => rover.Twists == 1);   // a field left out is zero
            Assert.Equal((0.2, 0.0), (rover.Speed, rover.TurnRate));
            await Send(twist, () => link.Refused == 1);
            Assert.Equal((1L, 1L, 0.2), (link.Refused, rover.Twists, rover.Speed));
            for (int i = 0; i < 100; i++)
            {
                runner.Step(0.01);
                link.Step(runner.Time);
            }

            Assert.Equal(0, rover.Speed);
            Assert.All(runner.Physics!.Scene.Bodies, b => Assert.False(double.IsNaN(b.Position.X + b.Position.Z)));
        }

        /// <summary>Two seconds of good messages with something in them changed: the world steps on, and every joint stays where a number can say.</summary>
        [Fact]
        public async Task ChangedMessagesDoNotStopTheWorld()
        {
            using var a = new Arm();
            var rnd = new Random(3);
            var good = new[] { Command("{\"name\":[\"j3_elbow\",\"j2_shoulder\"],\"position\":[0.1,-0.2],\"velocity\":[1,2]}"), Path1(Good), Goal("\"g\"", "{\"trajectory\":" + Good + ",\"goal_tolerance\":[{\"name\":\"j3_elbow\",\"position\":0.1}],\"goal_time_tolerance\":{\"sec\":1}}") };
            var pieces = new[] { "null", "5", "-1", "1e308", "1e999", "\"x\"", "[]", "{}", "true", "[null]", "{\"sec\":null}" };
            int sent = 0;
            for (; sent < 150; sent++)   // (a count, not two seconds: with every core taken 29 went out in them)
            {
                var o = JsonNode.Parse(good[rnd.Next(good.Length)])!;
                var places = new List<(JsonNode Parent, string? Key, int Index)>();
                void Collect(JsonNode? n)
                {
                    if (n is JsonObject x) foreach (var f in x) { places.Add((x, f.Key, 0)); Collect(f.Value); }
                    if (n is JsonArray y) for (int i = 0; i < y.Count; i++) { places.Add((y, null, i)); Collect(y[i]); }
                }

                Collect(o);
                var (parent, key, index) = places[rnd.Next(places.Count)];
                var other = JsonNode.Parse(pieces[rnd.Next(pieces.Length)]);
                if (parent is JsonObject po) po[key!] = other;
                else ((JsonArray)parent)[index] = other;
                string text = o.ToJsonString();
                if (rnd.Next(5) == 0) text = text.Remove(rnd.Next(text.Length), 1);
                await a.Server.Send(text);
                a.Run(0.02);
            }

            Assert.True(a.Ros.Connected, a.Ros.Error);
            long before = a.Link.Commands;
            await a.Server.Send(Command("{\"name\":[\"j3_elbow\"],\"position\":[0.5]}"));
            await a.Until(() => a.Link.Commands > before);
            _out.WriteLine($"{sent} sent: {a.Ros.Unreadable} unreadable, {a.Link.Refused} refused, {a.Link.Commands} commands, {a.Link.Trajectories} trajectories; {a.Link.Refusal?.English}");
            Assert.True(a.Link.Commands > before && !double.IsNaN(a.ElbowRad), $"{sent}");
        }

        /// <summary>What rosbridge complains of (a message type its machine does not have) is kept for whoever looks.</summary>
        [Fact]
        public async Task WhatRosbridgeComplainsOfIsKept()
        {
            using var a = new Arm();
            await a.Server.Send("{\"op\":\"status\",\"level\":\"info\",\"msg\":\"hello\"}");
            await a.Server.Send("{\"op\":\"status\",\"level\":\"error\",\"msg\":\"advertise: Unable to import control_msgs\"}");
            await a.Until(() => a.Ros.ServerError != null);
            Assert.Equal("advertise: Unable to import control_msgs", a.Ros.ServerError);
            Assert.Equal(0, a.Ros.Unreadable);
        }

        /// <summary>What does arrive arrives in its order, the newest always, and an announcement or an action's answer is never the one left out.</summary>
        [Fact]
        public async Task WhatIsLeftOutIsTheOldestOfItsTopic()
        {
            using var server = new FakeRosbridge();
            using var ros = new RosBridgeClient(new Uri($"ws://localhost:{server.Port}/"));
            await ros.ConnectAsync(TimeSpan.FromSeconds(60));
            var rnd = new Random(1);
            string large = new string('+', 1_500_000);   // (and a '+' is one byte: six would hold two pictures, not five)
            const int N = 6000;
            for (int i = 0; i < N; i++)
            {
                if (i % 100 == 0) ros.ActionResult("g" + i, "/a", new JsonObject(), 4);
                if (i % 40 == 0) ros.Publish("/large", new JsonObject { ["n"] = i, ["data"] = large });
                ros.Publish("/t" + rnd.Next(3), new JsonObject { ["n"] = i });
            }

            const int All = N + N / 100 + N / 40;
            for (var w = Stopwatch.StartNew(); ros.Sent + ros.Dropped < All && w.Elapsed.TotalSeconds < 60;) await Task.Delay(10);
            for (var w = Stopwatch.StartNew(); server.Got.Count < ros.Sent && w.Elapsed.TotalSeconds < 60;) await Task.Delay(10);
            var got = server.Got.ToList();
            _out.WriteLine($"{ros.Sent} sent, {ros.Dropped} left out");
            Assert.Equal((All, All), (ros.Sent + ros.Dropped, got.Count + ros.Dropped));
            Assert.Equal(Enumerable.Range(0, N / 100).Select(i => "g" + i * 100), got.Where(o => (string?)o["op"] == "action_result").Select(o => (string)o["id"]!));
            foreach (var topic in got.Where(o => (string?)o["op"] == "publish").GroupBy(o => (string)o["topic"]!))
            {
                var n = topic.Select(o => (int)o["msg"]!["n"]!).ToList();
                Assert.Equal(n.OrderBy(x => x), n);
                Assert.True(n.Last() >= N - 50, topic.Key + " ends at " + n.Last());
            }
        }

        /// <summary>A real robot's driver sends NaN for what it does not know: the shadow keeps what it had.</summary>
        [Fact]
        public void TheShadowTakesNumbersOnly()
        {
            var world = new WorldDocument();
            UrdfImport.Import(Path.Combine(AppContext.BaseDirectory, "Fixtures", "rw_arm4.urdf.xacro"), world);
            using var runner = new WorldRunner(world, new RunnerOptions { Firmware = false });
            var twin = new TwinShadow(runner, world.Find(world.Joints.First(j => j.Axial).ObjectA)!.Name, null, poseTopic: "/pose");
            bool Feed(string topic, string text) => twin.Feed(topic, JsonNode.Parse(text)!);
            Assert.True(Feed("/joint_states", "{\"name\":[\"j3_elbow\",\"j2_shoulder\"],\"position\":[0.4,0.1]}"));
            Assert.True(Feed("/pose", "{\"pose\":{\"position\":{\"x\":1,\"y\":2,\"z\":0},\"orientation\":{\"x\":0,\"y\":0,\"z\":0,\"w\":0}}}"));   // an orientation nobody filled in
            string Now() => string.Join(" ", twin.Poses().Select(p => $"{p.Position} {p.Orientation.W:R} {p.Orientation.Z:R}"));
            string kept = Now();
            foreach (string s in new[] { "{\"name\":[\"j3_elbow\",5,{}],\"position\":[null,\"1\",1]}", "{\"name\":[\"j3_elbow\"],\"position\":[1e999]}", "{\"name\":[\"j3_elbow\"],\"position\":[\"0.1\"]}" }) Assert.True(Feed("/joint_states", s));
            foreach (string s in new[] { "{\"pose\":{\"position\":{\"x\":null,\"y\":0,\"z\":0}}}", "{\"pose\":{\"pose\":{\"position\":{\"x\":0,\"y\":0,\"z\":0},\"orientation\":{\"w\":null}}}}", "{\"pose\":{\"position\":{\"x\":1e999}}}" }) Assert.True(Feed("/pose", s));
            foreach (string s in new[] { "{}", "5", "[1]", "{\"name\":5,\"position\":[1]}" }) Assert.False(Feed("/joint_states", s));
            foreach (string s in new[] { "{}", "5", "{\"pose\":5}", "{\"pose\":{\"pose\":5}}" }) Assert.False(Feed("/pose", s));
            Assert.False(Feed("/other", "{\"name\":[\"j3_elbow\"],\"position\":[1]}"));
            twin.Pump(0);
            Assert.Equal(kept, Now());
        }

        [Fact]
        public void ARecordingsLinesWithoutAMessageAreCounted()
        {
            var r = TwinRecording.Parse(new[]
            {
                "{\"t\":5,\"message\":{\"name\":[\"a\"],\"position\":[1]}}", "{\"name\":[\"a\"],\"position\":[1]}", string.Empty,
                "{\"topic\":7,\"message\":{}}", "{\"message\":5}", "{\"message\":{\"name\":[],\"name\":[]}}", "[1]", "nothing", "{\"t\":"
            }, out int skipped);
            Assert.Equal((2, 6), (r.Count, skipped));
        }

        /// <summary>A message that never ends (or is as large as memory) is not gathered.</summary>
        [Fact]
        public async Task AMessageWithoutEndIsNotGathered()
        {
            using var a = new Arm();
            long before = GC.GetTotalMemory(true);
            string part = new string(' ', 1 << 20);
            for (int i = 0; i < 300; i++) await a.Server.Send(part, end: false);
            long held = GC.GetTotalMemory(true) - before;
            _out.WriteLine($"held {held / 1e6:0} MB");
            await a.Server.Send("{}", end: true);
            await a.Server.Send(Command("{\"name\":[\"j3_elbow\"],\"position\":[0.5]}"));
            await a.Until(() => a.Link.Commands == 1);
            Assert.Equal(1, a.Link.Commands);
            Assert.True(held < 150_000_000, $"{held / 1e6:0} MB gathered");
        }
    }

    /// <summary>What a slow ROS network costs in memory, counted with no other test beside it.</summary>
    [Collection("Alone")]
    public class RosMemoryTests
    {
        private readonly ITestOutputHelper _out;

        public RosMemoryTests(ITestOutputHelper output) => _out = output;

        /// <summary>A camera over a slow network: what could not be sent makes room for what is new.</summary>
        [Fact]
        public async Task ASlowNetworkCostsPicturesNotMemory()
        {
            using var server = new FakeRosbridge(reads: false);
            using var ros = new RosBridgeClient(new Uri($"ws://localhost:{server.Port}/"));
            await ros.ConnectAsync(TimeSpan.FromSeconds(60));
            ros.Advertise("/camera", "sensor_msgs/msg/Image");
            ros.Advertise("/clock", "rosgraph_msgs/msg/Clock");
            long before = GC.GetTotalMemory(true);
            var data = new byte[640 * 480 * 3];
            for (int i = 0; i < 300; i++)   // ten seconds of 640 x 480 at 30 Hz
            {
                ros.Publish("/camera", new JsonObject { ["width"] = 640, ["n"] = i, ["data"] = Convert.ToBase64String(data) });
                ros.Publish("/clock", new JsonObject { ["n"] = i });
            }

            long held = GC.GetTotalMemory(true) - before;
            _out.WriteLine($"held {held / 1e6:0} MB, dropped {ros.Dropped}");
            Assert.True(held < 30_000_000, $"{held / 1e6:0} MB wait to be sent");
            Assert.InRange(ros.Dropped, 285, 299);   // of the pictures; the clock's small messages all wait
            var clock = Stopwatch.StartNew();
            ros.Dispose();
            Assert.True(clock.Elapsed.TotalSeconds < 3);
        }
    }
}
