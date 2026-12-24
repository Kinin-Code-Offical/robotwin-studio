using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Ros;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ikiz-ros-canli] A real robot's live shadow: its forward kinematics puts the arm's bodies where the joints' values put
    /// them; through a rosbridge the joint states pose it, the differences are right, a parting is twin_diverged and a
    /// meeting twin_back, and render.frame draws it over the picture.
    /// </summary>
    [Collection("Alone")]   // its socket's replies finish on the thread pool, which the physics tests beside it kept busy past 10 s
    public sealed class TwinShadowTests
    {
        private readonly ITestOutputHelper _out;

        public TwinShadowTests(ITestOutputHelper output) => _out = output;

        private static WorldDocument Arm()
        {
            var world = new WorldDocument();
            UrdfImport.Import(Path.Combine(AppContext.BaseDirectory, "Fixtures", "rw_arm4.urdf.xacro"), world);
            return world;
        }

        [Fact]
        public void TheShadowsKinematicsPutTheBodiesWhereTheJointsDo()
        {
            var world = Arm();
            using var runner = new WorldRunner(world, new RunnerOptions { Firmware = false });
            var physics = runner.Physics!;
            var arm = world.Joints.Where(j => j.Axial).ToList();
            void Drive(double shoulder, double elbow, double wrist)
            {
                foreach (var j in arm)
                {
                    double v = j.RosName == "j2_shoulder" ? shoulder : j.RosName == "j3_elbow" ? elbow : j.RosName == "j4_wrist" ? wrist : 0;
                    physics.SetJointTarget(j.Id, v * 180 / Math.PI);
                }

                for (int i = 0; i < 300; i++) runner.Step(0.005);
            }

            Drive(0.3, 0.4, -0.2);
            var first = physics.Scene.Bodies.ToDictionary(b => b.Id, b => (b.Position, b.Orientation));
            var angles = arm.ToDictionary(j => j.RosName, j => physics.Scene.Joints.First(s => s.Id == j.Id).Angle);
            Drive(-0.4, 0.9, 0.5);

            // the real robot is where the world was: the shadow must put every body back there
            var twin = new TwinShadow(runner, world.Find(world.Joints.First(j => j.Axial).ObjectA)!.Name, null);
            twin.Feed("/joint_states", new JsonObject { ["name"] = new JsonArray(angles.Keys.Select(k => (JsonNode)k).ToArray()), ["position"] = new JsonArray(angles.Values.Select(v => (JsonNode)v).ToArray()) });
            double worst = 0;
            foreach (var (body, position, _) in twin.Poses())
            {
                double d = (position - first[body.Id].Position).Length;
                _out.WriteLine($"{body.Id}: {d * 1000:F2} mm");
                worst = Math.Max(worst, d);
            }

            Assert.True(worst < 0.003, "the shadow's bodies are where the joints put them: " + worst);
            Assert.True(twin.Poses().Count >= 4);
        }

        /// <summary>[ikiz-golge] A host that is not the headless runner (as the studio's world session is): its events go to it.</summary>
        private sealed class OtherHost : ITwinHost
        {
            private readonly WorldRunner _runner;

            public OtherHost(WorldRunner runner) => _runner = runner;

            public WorldDocument World => _runner.World;

            public IWorldState? State => _runner.Physics;

            public System.Collections.Generic.List<RunnerEvent> Events { get; } = new System.Collections.Generic.List<RunnerEvent>();

            public void AddEvent(RunnerEvent e) => Events.Add(e);
        }

        [Fact]
        public void ARecordingPlaysTheSamePosesAsTheMessagesFedDirectly()
        {
            var world = Arm();
            using var runner = new WorldRunner(world, new RunnerOptions { Firmware = false });
            string robot = world.Find(world.Joints.First(j => j.Axial).ObjectA)!.Name!;
            var names = world.Joints.Where(j => j.Axial).Select(j => j.RosName).ToArray();
            JsonObject State(double a) => new JsonObject
            {
                ["name"] = new JsonArray(names.Select(n => (JsonNode)n).ToArray()),
                ["position"] = new JsonArray(names.Select((_, i) => (JsonNode)(a * (i + 1))).ToArray())
            };

            var direct = new TwinShadow(runner, robot, null);
            direct.Feed("/joint_states", State(0.1));
            direct.Feed("/joint_states", State(0.35));

            // a line with its topic and time, a bare message, a broken line
            var lines = new[]
            {
                new JsonObject { ["t"] = 12.0, ["topic"] = "/joint_states", ["message"] = State(0.1) }.ToJsonString(),
                "not json",
                State(0.35).ToJsonString(),
            };
            var rec = TwinRecording.Parse(lines, out int skipped);
            Assert.Equal(1, skipped);
            Assert.Equal(2, rec.Count);
            var host = new OtherHost(runner);
            var played = new TwinShadow(host, robot, null);
            Assert.Null(played.Runner);
            Assert.Equal(1, rec.Play(played, 0));   // the first at once
            Assert.False(rec.Done);
            Assert.Equal(1, rec.Play(played, 0.06));   // the bare line 1/20 s after the first
            Assert.True(rec.Done);

            var a = direct.Poses();
            var b = played.Poses();
            Assert.Equal(a.Count, b.Count);
            for (int i = 0; i < a.Count; i++) Assert.True(a[i].Body.Id == b[i].Body.Id && (a[i].Position - b[i].Position).Length < 1e-12);

            // far apart: the host's own event list takes twin_diverged
            played.Feed("/joint_states", State(1.5));
            played.Pump(runner.Time);
            Assert.Contains(host.Events, e => e.Code == EventCodes.TwinDiverged);
            Assert.True(played.Diverged);
            Assert.NotEmpty(played.Apart());
            Assert.True(played.WorstNow.Rad > played.ThresholdRad);
        }

        /// <summary>A stand-in for rosbridge_server: takes one client, sends what it is given.</summary>
        private sealed class FakeRosbridge : IDisposable
        {
            private readonly HttpListener _http = new HttpListener();
            private WebSocket? _socket;
            public readonly ConcurrentQueue<JsonObject> Got = new ConcurrentQueue<JsonObject>();
            public readonly int Port;

            public FakeRosbridge()
            {
                var probe = new TcpListener(IPAddress.Loopback, 0);
                probe.Start();
                Port = ((IPEndPoint)probe.LocalEndpoint).Port;
                probe.Stop();
                _http.Prefixes.Add($"http://localhost:{Port}/");
                _http.Start();
                new Thread(() => Serve().GetAwaiter().GetResult()) { IsBackground = true, Name = "fake rosbridge" }.Start();
            }

            private async Task Serve()
            {
                var buffer = new byte[65536];
                var text = new StringBuilder();
                try
                {
                    var ctx = await _http.GetContextAsync();
                    var ws = await ctx.AcceptWebSocketAsync(null);
                    _socket = ws.WebSocket;
                    while (_socket.State == WebSocketState.Open)
                    {
                        var r = await _socket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);
                        if (r.MessageType == WebSocketMessageType.Close) break;
                        text.Append(Encoding.UTF8.GetString(buffer, 0, r.Count));
                        if (!r.EndOfMessage) continue;
                        if (JsonNode.Parse(text.ToString()) is JsonObject o) Got.Enqueue(o);
                        text.Clear();
                    }
                }
                catch (Exception ex) when (ex is WebSocketException || ex is HttpListenerException || ex is ObjectDisposedException || ex is InvalidOperationException)
                {
                }
            }

            public void Send(JsonObject op)
            {
                for (int i = 0; i < 500 && _socket == null; i++) Thread.Sleep(10);
                var bytes = Encoding.UTF8.GetBytes(op.ToJsonString());
                _socket!.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None).GetAwaiter().GetResult();
            }

            public void Dispose()
            {
                try
                {
                    _http.Stop();
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }

        private static JsonObject Request(ApiSession s, string method, string paramsJson)
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            return JsonNode.Parse(s.Handle(line)!)!.AsObject();
        }

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = Request(s, method, paramsJson);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Fact]
        public void JointStatesFromRosPoseTheShadowAndAPartingIsAnEvent()
        {
            using var server = new FakeRosbridge();
            using var s = new ApiSession();
            var world = Arm();
            Ok(s, "world.load", new JsonObject { ["world_json"] = world.ToJson(), ["firmware"] = false }.ToJsonString());
            string part = world.Find(world.Joints.First(j => j.Axial).ObjectA)!.Name;
            var status = Ok(s, "twin.shadow", new JsonObject { ["object"] = part, ["url"] = $"ws://localhost:{server.Port}/", ["threshold_rad"] = 0.1, ["timeout_s"] = 60 }.ToJsonString());
            Assert.Equal(4, ((JsonArray)status["joints"]!).Count);
            // up to 10 s: on CI's loaded Linux runner the socket's subscribe had not come in 2 s (the list was empty)
            for (int i = 0; i < 1000 && !server.Got.Any(o => (string?)o["op"] == "subscribe"); i++) Thread.Sleep(10);
            Assert.Contains(server.Got, o => (string?)o["op"] == "subscribe" && (string?)o["topic"] == "/joint_states" && (string?)o["type"] == "sensor_msgs/msg/JointState");

            JsonObject Joints(double elbow) => new JsonObject
            {
                ["op"] = "publish", ["topic"] = "/joint_states",
                ["msg"] = new JsonObject { ["name"] = new JsonArray("j1_yaw", "j2_shoulder", "j3_elbow", "j4_wrist", "camera_tilt"), ["position"] = new JsonArray(0.0, 0.0, elbow, 0.0, 0.2) }
            };

            JsonNode StepUntil(Func<JsonNode, bool> done)
            {
                JsonNode st = null!;
                for (int i = 0; i < 2000; i++)   // breaks as soon as it is there; room for a loaded runner
                {
                    Ok(s, "sim.step", "{\"dt\":0.002,\"steps\":5}");
                    st = Ok(s, "twin.status");
                    if (done(st)) break;
                    Thread.Sleep(5);
                }

                return st;
            }

            // the real elbow at 0.6 rad while the world's stays near nought
            server.Send(Joints(0.6));
            var st = StepUntil(x => (long)x["messages"]! > 0);
            var elbow = ((JsonArray)st["joints"]!).First(j => (string)j!["name"]! == "j3_elbow")!;
            _out.WriteLine(st.ToJsonString());
            Assert.Equal(0.6, (double)elbow["real"]!, 9);
            Assert.Equal((double)elbow["real"]! - (double)elbow["sim"]!, (double)elbow["diff"]!, 9);
            Assert.True((bool)st["diverged"]!);
            Assert.Contains("camera_tilt", ((JsonArray)st["unknown"]!).Select(x => (string)x!));
            var events = (JsonArray)Ok(s, "events.poll", "{}");
            Assert.Contains(events, e => (string?)e!["code"] == EventCodes.TwinDiverged);

            // the shadow over the picture: where the real arm is
            string view = "{\"eye\":[1.2,-1.2,0.9],\"target\":[0,0,0.3],\"width\":160,\"height\":120";
            var plain = Ok(s, "render.frame", view + "}");
            var shadowed = Ok(s, "render.frame", view + ",\"shadow\":true}");
            Assert.True((int)shadowed["shadow"]!["pixels"]! > 50);
            Assert.NotEqual((string)plain["data"]!, (string)shadowed["data"]!);

            // the real robot comes back to the world's pose: the world's elbow as it is now, sent again while the world steps on
            // (on a loaded runner the message came late and the elbow had moved past the threshold from where it was first read)
            st = StepUntil(x =>
            {
                if (!(bool)x["diverged"]!) return true;
                var now = ((JsonArray)x["joints"]!).First(j => (string)j!["name"]! == "j3_elbow")!;
                server.Send(Joints((double)now["sim"]!));
                return false;
            });
            Assert.False((bool)st["diverged"]!);
            events = (JsonArray)Ok(s, "events.poll", "{}");
            Assert.Contains(events, e => (string?)e!["code"] == EventCodes.TwinBack);

            // a new episode: the shadow goes on hearing the real robot (a reset let go of everything that listened to the steps)
            Ok(s, "world.reset");
            Ok(s, "sim.step", "{\"dt\":0.002,\"steps\":5}");
            long heard = (long)Ok(s, "twin.status")["messages"]!;
            server.Send(Joints(0.6));
            st = StepUntil(x => (long)x["messages"]! > heard && (bool)x["diverged"]!);
            Assert.True((bool)st["diverged"]!);
            Assert.True((bool)Ok(s, "twin.stop")["stopped"]!);
        }

        /// <summary>A checkpoint holds the shadow with the run: brought back, it shows what it showed then and hears on.</summary>
        [Fact]
        public void TheShadowComesBackWithItsRun()
        {
            using var s = new ApiSession();
            var world = Arm();
            Ok(s, "world.load", new JsonObject { ["world_json"] = world.ToJson(), ["firmware"] = false }.ToJsonString());
            Ok(s, "twin.shadow", new JsonObject { ["object"] = world.Find(world.Joints.First(j => j.Axial).ObjectA)!.Name }.ToJsonString());
            double Real() => (double)((JsonArray)Ok(s, "twin.status")["joints"]!).First(j => (string)j!["name"]! == "j1_yaw")!["real"]!;
            Ok(s, "twin.feed", "{\"message\":{\"name\":[\"j1_yaw\"],\"position\":[0.02]}}");
            Assert.False((bool)Ok(s, "sim.checkpoint", "{\"name\":\"a\"}")["replayed"]!);
            Ok(s, "twin.feed", "{\"message\":{\"name\":[\"j1_yaw\"],\"position\":[0.03]}}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":2}");
            Ok(s, "sim.checkpoint_restore", "{\"id\":\"a\"}");
            Assert.Equal(0.02, Real(), 9);
            Ok(s, "twin.feed", "{\"message\":{\"name\":[\"j1_yaw\"],\"position\":[0.04]}}");
            Assert.Equal(0.04, Real(), 9);
            Ok(s, "twin.stop");
            Ok(s, "sim.checkpoint_restore", "{\"id\":\"a\"}");
            Assert.Equal(0.02, Real(), 9);
        }

        [Fact]
        public void ARecordedMessageCanBeFedWithoutRos()
        {
            using var s = new ApiSession();
            var world = Arm();
            Ok(s, "world.load", new JsonObject { ["world_json"] = world.ToJson(), ["firmware"] = false }.ToJsonString());
            Ok(s, "twin.shadow", new JsonObject { ["object"] = world.Find(world.Joints.First(j => j.Axial).ObjectA)!.Name }.ToJsonString());
            var st = Ok(s, "twin.feed", "{\"message\":{\"name\":[\"j1_yaw\"],\"position\":[0.02]}}");
            Assert.Equal("feed", (string)st["source"]!);
            Assert.False((bool)st["diverged"]!);   // 0.02 rad is within 0.05
            var err = Request(s, "twin.shadow", "{\"object\":\"no such part\"}")["error"]!;
            Assert.Equal("not_found", (string)err["data"]!["reason"]!);
        }
    }
}
