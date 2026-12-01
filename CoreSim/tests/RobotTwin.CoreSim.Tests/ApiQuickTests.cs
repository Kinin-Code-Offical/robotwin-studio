using System;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [api-quick] H16 of the 0.8.0 review: one client's long step held every other client's ping (1.9 s behind a 30 s
    /// step). A watcher's ping, status and cancel are answered at once while the step runs.
    /// </summary>
    public class ApiQuickTests
    {
        private sealed class Line : IDisposable
        {
            private readonly TcpClient _client;
            private readonly StreamReader _reader;
            private readonly StreamWriter _writer;

            public Line(int port)
            {
                _client = new TcpClient("127.0.0.1", port);
                var stream = _client.GetStream();
                stream.ReadTimeout = 60000;
                _reader = new StreamReader(stream, new UTF8Encoding(false));
                _writer = new StreamWriter(stream, new UTF8Encoding(false)) { NewLine = "\n", AutoFlush = true };
            }

            public JsonObject Call(string method, string paramsJson = "{}")
            {
                _writer.WriteLine("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}");
                return JsonNode.Parse(_reader.ReadLine()!)!.AsObject();
            }

            public void Dispose() => _client.Dispose();
        }

        [Fact]
        public void AWatchersRequestsAreAnsweredWhileAStepRuns()
        {
            using var session = new ApiSession(new ApiHostOptions());
            using var server = new ApiServer(session);
            server.Start(0);
            using var runner = new Line(server.Port);
            using var watcher = new Line(server.Port);
            // without the boards' code: the test is about the server, and a loaded CI machine emulates an AVR slowly
            Assert.Null(runner.Call("world.load", "{\"example\":\"car\",\"firmware\":false}")["error"]);

            // 30 s of simulation at real time: half a minute of wall clock unless it is cancelled. On a thread of its own:
            // a pool task waited behind the other tests' work on a loaded CI machine, and the step had not begun a minute on.
            JsonNode? stepAnswer = null;
            var step = new System.Threading.Thread(() => stepAnswer = runner.Call("sim.step", "{\"dt\":0.01,\"steps\":3000,\"pace\":1}")) { IsBackground = true };
            step.Start();
            var wait = Stopwatch.StartNew();
            JsonObject? status = null;
            while (wait.Elapsed.TotalSeconds < 60)
            {
                var s = watcher.Call("sim.status")["result"]!.AsObject();
                if (s["stepping"] is JsonObject st && (int)st["done"]! >= 3)
                {
                    status = s;
                    break;
                }

                System.Threading.Thread.Sleep(50);
            }

            Assert.NotNull(status);   // the running step's status, with how far it is
            Assert.Equal(3000, (int)status!["stepping"]!["of"]!);
            Assert.True((double)status["time"]! > 0);

            var ping = Stopwatch.StartNew();
            Assert.Equal("pong", (string)watcher.Call("ping")["result"]!);
            Assert.True(ping.Elapsed.TotalSeconds < 0.5, "a ping waited " + ping.Elapsed.TotalSeconds + " s behind the step");

            Assert.True((bool)watcher.Call("sim.cancel")["result"]!);
            Assert.True(step.Join(TimeSpan.FromSeconds(5)), "the step went on after sim.cancel");
            var result = stepAnswer!["result"]!;
            Assert.True((bool)result["cancelled"]!);
            Assert.True((int)result["steps"]! < 3000);

            // Nothing running: cancel says so, and status comes from the session in turn (no "stepping").
            Assert.False((bool)watcher.Call("sim.cancel")["result"]!);
            Assert.Null(watcher.Call("sim.status")["result"]!["stepping"]);
        }
    }
}
