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
            var first = physics.Scene.Bodies.ToDictionary(b => b, b => (b.Position, b.Orientation));
            var angles = arm.ToDictionary(j => j.RosName, j => physics.Scene.Joints.First(s => s.Id == j.Id).Angle);
            Drive(-0.4, 0.9, 0.5);

            // the real robot is where the world was: the shadow must put every body back there
            var twin = new TwinShadow(runner, world.Find(world.Joints.First(j => j.Axial).ObjectA)!.Name, null);
            twin.Feed("/joint_states", new JsonObject { ["name"] = new JsonArray(angles.Keys.Select(k => (JsonNode)k).ToArray()), ["position"] = new JsonArray(angles.Values.Select(v => (JsonNode)v).ToArray()) });
            double worst = 0;
            foreach (var (body, pose) in twin.Poses())
            {
                double d = (pose.Position - first[body].Position).Length;
                _out.WriteLine($"{body.Id}: {d * 1000:F2} mm");
                worst = Math.Max(worst, d);
            }

            Assert.True(worst < 0.003, "the shadow's bodies are where the joints put them: " + worst);
            Assert.True(twin.Poses().Count >= 4);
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
            for (int i = 0; i < 200 && !server.Got.Any(o => (string?)o["op"] == "subscribe"); i++) Thread.Sleep(10);
            Assert.Contains(server.Got, o => (string?)o["op"] == "subscribe" && (string?)o["topic"] == "/joint_states" && (string?)o["type"] == "sensor_msgs/msg/JointState");

            JsonObject Joints(double elbow) => new JsonObject
            {
                ["op"] = "publish", ["topic"] = "/joint_states",
                ["msg"] = new JsonObject { ["name"] = new JsonArray("j1_yaw", "j2_shoulder", "j3_elbow", "j4_wrist", "camera_tilt"), ["position"] = new JsonArray(0.0, 0.0, elbow, 0.0, 0.2) }
            };

            JsonNode StepUntil(Func<JsonNode, bool> done)
            {
                JsonNode st = null!;
                for (int i = 0; i < 400; i++)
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

            // the real robot comes back to the world's pose
            double simElbow = (double)elbow["sim"]!;
            server.Send(Joints(simElbow));
            st = StepUntil(x => !(bool)x["diverged"]!);
            Assert.False((bool)st["diverged"]!);
            events = (JsonArray)Ok(s, "events.poll", "{}");
            Assert.Contains(events, e => (string?)e!["code"] == EventCodes.TwinBack);
            Assert.True((bool)Ok(s, "twin.stop")["stopped"]!);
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
