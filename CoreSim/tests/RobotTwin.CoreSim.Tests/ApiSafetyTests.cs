using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [api-safe] H5 and H7 of the 0.8.0 review, as they were found: a bad request never takes the server down, files stay in
    /// the workspace, a web page's request is not run, lines, batches and clients are bounded, worlds' servers stay local,
    /// and a server makes its own token.
    /// </summary>
    public class ApiSafetyTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "rw-api-safe-" + Guid.NewGuid().ToString("N").Substring(0, 8));

        public ApiSafetyTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            try
            {
                Directory.Delete(_dir, true);
            }
            catch (IOException)
            {
            }
        }

        private static JsonObject Request(ApiSession s, string method, object? args = null, int id = 1)
        {
            var req = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method };
            if (args != null) req["params"] = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(args));
            return JsonNode.Parse(s.Handle(req.ToJsonString())!)!.AsObject();
        }

        [Fact]
        public void AFileThatIsNotAWorldIsAnErrorNotACrash()
        {
            string path = Path.Combine(_dir, "passwd.rwworld");
            File.WriteAllText(path, "root:x:0:0:root:/root:/bin/bash\n");
            using var s = new ApiSession(new ApiHostOptions { Workspace = _dir });
            var r = Request(s, "world.load", new { path });
            Assert.NotNull(r["error"]);
            Assert.Equal(ApiException.InvalidParams, (int)r["error"]!["code"]!);
            File.WriteAllText(Path.Combine(_dir, "g.json"), "not json");
            var g = Request(s, "world.load", new { example = "car", geometry = "g.json" });
            Assert.NotNull(g["error"]);
            Assert.Null(Request(s, "hello")["error"]);   // the session goes on
        }

        /// <summary>[api-yol] A render's checkpoint, the file it goes on from and a named connection model stay in the workspace too.</summary>
        [Fact]
        public void CheckpointsAndModelsStayInTheWorkspace()
        {
            using var s = new ApiSession(new ApiHostOptions { Workspace = _dir });
            Assert.Null(Request(s, "world.load", new { example = "empty" })["error"]);
            string outside = Path.Combine(Path.GetTempPath(), "rw-outside-" + Guid.NewGuid().ToString("N").Substring(0, 6));
            File.WriteAllText(outside, "kept");
            try
            {
                foreach (var path in new[] { outside, "../" + Path.GetFileName(outside) })
                {
                    foreach (var r in new[]
                    {
                        Request(s, "analysis.run", new { seconds = 0.01, checkpoint = new { path } }),
                        Request(s, "analysis.resume", new { path }),
                        Request(s, "analysis.open", new { path }),
                        Request(s, "world.couplings", new { model = path }),
                    })
                    {
                        Assert.Equal(ApiException.Unauthorized, (int)r["error"]!["code"]!);
                        Assert.Contains("outside_workspace", r.ToJsonString());
                    }
                }

                Assert.Equal("kept", File.ReadAllText(outside));
            }
            finally
            {
                File.Delete(outside);
            }
        }

        [Fact]
        public void FilesStayInTheWorkspaceWithTheirExtensions()
        {
            using var s = new ApiSession(new ApiHostOptions { Workspace = _dir });
            Assert.Null(Request(s, "world.load", new { example = "car" })["error"]);
            var inside = Request(s, "world.save", new { path = "robot" });
            Assert.Null(inside["error"]);
            Assert.True(File.Exists(Path.Combine(_dir, "robot.rwworld")));

            string outside = Path.Combine(Path.GetTempPath(), "rw-outside-" + Guid.NewGuid().ToString("N").Substring(0, 6));
            var refused = Request(s, "world.save", new { path = outside });
            Assert.Equal(ApiException.Unauthorized, (int)refused["error"]!["code"]!);
            Assert.False(File.Exists(outside + ".rwworld"));
            Assert.Equal(ApiException.Unauthorized, (int)Request(s, "world.save", new { path = "../escape" })["error"]!["code"]!);

            var cfg = Request(s, "world.export_geometry", new { path = "overwrite.cfg" });
            Assert.Equal(ApiException.InvalidParams, (int)cfg["error"]!["code"]!);
            Assert.False(File.Exists(Path.Combine(_dir, "overwrite.cfg")));
            Assert.Null(Request(s, "world.export_geometry", new { path = "g.json" })["error"]);

            // a folder may be the workspace itself, but not a sibling whose name begins as the workspace's does
            Assert.Null(Request(s, "world.load", new { example = "empty" })["error"]);
            Assert.Null(Request(s, "world.edit", new { ops = new[] { new { op = "add_body", shape = "box", name = "B" } } })["error"]);
            object Spec(string folder) => new { spec = new { duration = 0.01, repeats = 1, firmware = false, metrics = new[] { new { source = "B.z" } } }, @out = folder };
            Assert.Null(Request(s, "experiment.run", Spec(_dir))["error"]);
            Assert.True(File.Exists(Path.Combine(_dir, "junit.xml")));
            Assert.Equal(ApiException.Unauthorized, (int)Request(s, "experiment.run", Spec(_dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + "2"))["error"]!["code"]!);

            // reading: outside is refused before anything looks at the file (it does not say whether it exists)
            var read = Request(s, "world.load", new { path = Path.Combine(Path.GetTempPath(), "no-such-file.rwworld") });
            Assert.Equal(ApiException.Unauthorized, (int)read["error"]!["code"]!);
        }

        [Fact]
        public void WorldsLoadedThroughTheApiServeOnThisComputerOnly()
        {
            var w = new WorldDocument();
            var plc = w.AddComponent(PartLibrary.Default, "plc-st-8di8do", new WorldPose());
            plc.Parameters["bind"] = "0.0.0.0";
            using var s = new ApiSession(new ApiHostOptions());
            Assert.Null(Request(s, "world.load", new { world_json = w.ToJson() })["error"]);
            Assert.Equal("127.0.0.1", ((WorldRunner)s.Runner!).World.Find(plc.Id)!.Parameters["bind"]);

            using var remote = new ApiSession(new ApiHostOptions { AllowRemoteServers = true });
            Assert.Null(Request(remote, "world.load", new { world_json = w.ToJson() })["error"]);
            Assert.Equal("0.0.0.0", ((WorldRunner)remote.Runner!).World.Find(plc.Id)!.Parameters["bind"]);
        }

        [Fact]
        public void BatchesAreBounded()
        {
            using var s = new ApiSession(new ApiHostOptions { MaxBatch = 4 });
            string one = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"hello\"}";
            var big = JsonNode.Parse(s.Handle("[" + string.Join(",", Enumerable.Repeat(one, 5)) + "]")!)!;
            Assert.Equal(ApiException.InvalidRequest, (int)big["error"]!["code"]!);
            Assert.Equal(ApiException.InvalidRequest, (int)JsonNode.Parse(s.Handle("[]")!)!["error"]!["code"]!);
            Assert.Equal(4, JsonNode.Parse(s.Handle("[" + string.Join(",", Enumerable.Repeat(one, 4)) + "]")!)!.AsArray().Count);
        }

        [Fact]
        public void AWebPagesRequestIsNotRun()
        {
            using var session = new ApiSession(new ApiHostOptions());
            using var server = new ApiServer(session);
            server.Start(0);
            using var client = new TcpClient("127.0.0.1", server.Port);
            using var stream = client.GetStream();
            stream.ReadTimeout = 5000;
            var post = "POST / HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Type: text/plain\r\n\r\n{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"hello\"}\n";
            var bytes = Encoding.UTF8.GetBytes(post);
            stream.Write(bytes, 0, bytes.Length);
            var reader = new StreamReader(stream, Encoding.UTF8);
            Assert.Null(reader.ReadLine());   // closed, the body's request never answered
        }

        [Fact]
        public void AnEndlessLineIsCutAndTheServerGoesOn()
        {
            using var session = new ApiSession(new ApiHostOptions());
            using var server = new ApiServer(session) { MaxLineChars = 1000 };
            server.Start(0);
            using (var client = new TcpClient("127.0.0.1", server.Port))
            {
                var stream = client.GetStream();
                stream.ReadTimeout = 5000;
                var bytes = Encoding.UTF8.GetBytes("{\"x\":\"" + new string('a', 5000));
                stream.Write(bytes, 0, bytes.Length);
                var reader = new StreamReader(stream, Encoding.UTF8);
                var answer = JsonNode.Parse(reader.ReadLine()!)!;
                Assert.Equal(ApiException.InvalidRequest, (int)answer["error"]!["code"]!);
                Assert.Null(reader.ReadLine());
            }

            using var next = new TcpClient("127.0.0.1", server.Port);   // the server still serves
            var ns = next.GetStream();
            ns.ReadTimeout = 5000;
            var hello = Encoding.UTF8.GetBytes("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"hello\"}\n");
            ns.Write(hello, 0, hello.Length);
            Assert.NotNull(JsonNode.Parse(new StreamReader(ns, Encoding.UTF8).ReadLine()!)!["result"]);
        }

        [Fact]
        public void AServerMakesItsOwnTokenAndSaysItOnce()
        {
            var host = new ApiHostOptions();
            Assert.Null(ApiServerSetup.Secure(host, IPAddress.Loopback, _dir, false, false));
            Assert.Matches("^[0-9a-f]{32}$", host.Token);
            Assert.Equal(Path.GetFullPath(_dir), host.Workspace);
            Assert.Equal(ApiServerSetup.StepWallSeconds, host.MaxStepWallSeconds);
            Assert.NotNull(ApiServerSetup.Secure(new ApiHostOptions(), IPAddress.Any, _dir, false, false));   // remote needs --allow-remote
            Assert.NotNull(ApiServerSetup.Secure(new ApiHostOptions(), IPAddress.Any, _dir, true, true));   // and never without a token
            var open = new ApiHostOptions();
            Assert.Null(ApiServerSetup.Secure(open, IPAddress.Loopback, _dir, false, true));
            Assert.Null(open.Token);

            using var session = new ApiSession(host);
            using var server = new ApiServer(session);
            server.Start(0);
            Assert.EndsWith(" token=" + host.Token, ApiServerSetup.ReadyLine(server, host));
            var denied = JsonNode.Parse(session.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"shutdown\"}", ref Unauthorized())!)!;
            Assert.Equal(ApiException.Unauthorized, (int)denied["error"]!["code"]!);
        }

        private static bool _no;

        private static ref bool Unauthorized()
        {
            _no = false;
            return ref _no;
        }
    }
}
