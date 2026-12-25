using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Hil;
using RobotTwin.CoreSim.Industrial;
using RobotTwin.CoreSim.Industrial.OpcUa;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[istemci-dayanikli] What another program or a real device answers, or no longer reads, is that connection's affair: the run, its other connections and the program go on.</summary>
    public class ClientRobustnessTests
    {
        /// <summary>A server on this machine whose connections are each answered by the given code on a thread of their own.</summary>
        private sealed class Fake : IDisposable
        {
            private readonly TcpListener _listener = new TcpListener(IPAddress.Loopback, 0);
            private readonly List<TcpClient> _clients = new List<TcpClient>();
            private volatile bool _stop;

            public Fake(Action<TcpClient> serve)
            {
                _listener.Start();
                Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
                new Thread(() =>
                {
                    try
                    {
                        while (true)
                        {
                            var c = _listener.AcceptTcpClient();
                            c.NoDelay = true;
                            lock (_clients) _clients.Add(c);
                            if (_stop) c.Close();
                            Interlocked.Increment(ref Connections);
                            new Thread(() =>
                            {
                                try
                                {
                                    serve(c);
                                }
                                catch (Exception ex) when (ex is IOException || ex is SocketException || ex is ObjectDisposedException || ex is InvalidOperationException)
                                {
                                }

                                c.Close();
                            }) { IsBackground = true }.Start();
                        }
                    }
                    catch (Exception ex) when (ex is SocketException || ex is ObjectDisposedException || ex is InvalidOperationException)
                    {
                    }
                }) { IsBackground = true }.Start();
            }

            public int Connections;
            public int Port { get; }

            public void Dispose()
            {
                _stop = true;
                _listener.Stop();
                lock (_clients) _clients.ForEach(c => c.Close());
            }
        }

        private static byte[] Read(NetworkStream s, int n)
        {
            var b = new byte[n];
            s.ReadExactly(b, 0, n);
            return b;
        }

        private static void Until(Func<bool> done, string what, Func<string>? now = null)
        {
            var w = Stopwatch.StartNew();
            bool ok;   // asked once more after it held, a connection was made a second time, and a state that comes and goes was gone
            while (!(ok = done()) && w.Elapsed.TotalSeconds < 30) Thread.Sleep(2);
            Assert.True(ok, what + (now == null ? string.Empty : "; now: " + now()));
        }

        // ================================================================ Modbus

        [Theory]
        [InlineData("short", "data bytes")]
        [InlineData("fewer", "data bytes")]
        [InlineData("other function", "function 3")]
        [InlineData("length", "length")]
        [InlineData("late answers", "did not answer in 300 ms")]
        [InlineData("silence", "did not answer in 300 ms")]
        [InlineData("half an answer", "did not answer in 300 ms")]
        [InlineData("hangs up", "closed the connection")]
        [InlineData("a byte at a time", "did not answer in 300 ms")]
        public void ADevicesWrongAnswerTurnsTheOutputsOffAndTheNextRightOneIsTaken(string kind, string reason)
        {
            bool wrong = false;
            using var device = new Fake(c =>
            {
                var s = c.GetStream();
                while (true)
                {
                    var head = Read(s, 7);
                    var pdu = Read(s, (head[4] << 8 | head[5]) - 1);
                    byte[] right = pdu[0] == 1 ? new byte[] { 1, 1, 0xA5 } : pdu.Take(5).ToArray();
                    byte[] Frame(byte[] body, int transaction, int length) =>
                        new[] { (byte)(transaction >> 8), (byte)transaction, (byte)0, (byte)0, (byte)(length >> 8), (byte)length, head[6] }.Concat(body).ToArray();
                    int id = head[0] << 8 | head[1];
                    if (!Volatile.Read(ref wrong) || pdu[0] != 1)
                    {
                        s.Write(Frame(right, id, right.Length + 1));
                        continue;
                    }

                    switch (kind)
                    {
                        case "short":
                            s.Write(Frame(new byte[] { 1 }, id, 2));
                            break;
                        case "fewer":
                            s.Write(Frame(new byte[] { 1, 0, 0, 0 }, id, 5));
                            break;
                        case "other function":
                            s.Write(Frame(new byte[] { 3, 1, 0xFF }, id, 4));
                            break;
                        case "length":
                            s.Write(Frame(right, id, 60000));
                            break;
                        case "silence":
                            break;
                        case "half an answer":
                            s.Write(Frame(right, id, right.Length + 1), 0, 8);
                            break;
                        case "hangs up":
                            return;
                        case "late answers":
                            while (true)
                            {
                                s.Write(Frame(right, id + 1, 4));
                                Thread.Sleep(1);
                            }

                        default:
                            foreach (byte b in Frame(right, id, right.Length + 1))
                            {
                                s.WriteByte(b);
                                Thread.Sleep(200);
                            }

                            break;
                    }
                }
            });
            // (300 ms are for the wrong answers; on a busy computer the first connection may take longer)
            RemotePlc? connected = null;
            Until(() =>
            {
                try
                {
                    connected = new RemotePlc("127.0.0.1", device.Port, 1, "coil:0", "coil:16", 1, 300);
                    return true;
                }
                catch (TimeoutException)
                {
                    return false;
                }
            }, "a connection");
            using var plc = connected!;
            Until(() => plc.Healthy, "the device's first answer");
            Assert.Equal(new[] { true, false, true, false, false, true, false, true }, plc.Outputs());

            Volatile.Write(ref wrong, true);
            // (on a busy computer a connection may time out in between: the reason comes, whatever came before it; the system's own words never do)
            var told = new HashSet<string>();
            Until(() =>
            {
                string last = plc.LastError;
                told.Add(last);
                return plc.Errors > 2 && last.Contains(reason);
            }, "the wrong answers counted, " + reason);
            Assert.True(told.All(t => !t.Contains("transport connection")), string.Join(" | ", told));
            Assert.DoesNotContain(true, plc.Outputs());

            Volatile.Write(ref wrong, false);
            long wrongs = plc.Errors;
            Until(() => plc.Healthy, "the device answers again", () => plc.LastError + ", " + (plc.Errors - wrongs) + " errors more, " + device.Connections + " connections");
            Assert.True(plc.Outputs()[0]);
        }

        /// <summary>[sessiz-karsi] A server silent for a request has the timeout once: what it sent before it fell silent gives it no more.</summary>
        [Fact]
        public void ASilentDeviceHasItsTimeOnce()
        {
            using var device = new Fake(c =>
            {
                var s = c.GetStream();
                while (true)
                {
                    var head = Read(s, 7);
                    Read(s, (head[4] << 8 | head[5]) - 1);
                    // a byte every half of the client's time: its time anew at each of them would make 13 s of its second
                    foreach (byte b in new byte[] { head[0], head[1], 0, 0, 0, 21, 1 }.Concat(new byte[20]))
                    {
                        s.WriteByte(b);
                        Thread.Sleep(500);
                    }
                }
            });
            using var client = new ModbusTcpClient("127.0.0.1", device.Port, 1000);
            var w = Stopwatch.StartNew();
            var ex = Assert.Throws<IOException>(() => client.ReadCoils(1, 0, 8));
            Assert.Equal("the Modbus server did not answer in 1000 ms", ex.Message);
            Assert.True(w.ElapsedMilliseconds < 6000, w.ElapsedMilliseconds + " ms");
        }

        // ================================================================ OPC UA

        /// <summary>[sessiz-karsi] A server that takes the line and says nothing is told as one that did not answer, not as a system error.</summary>
        [Fact]
        public void ASilentServerIsSaidNotToAnswer()
        {
            using var silent = new Fake(c => Read(c.GetStream(), 1 << 20));
            string url = "opc.tcp://127.0.0.1:" + silent.Port;
            var ex = Assert.Throws<IOException>(() => UaClient.Connect(url, 300));
            Assert.Equal(url + " yanıt vermedi.", ex.Message);
        }

        private static UaServer Serve()
        {
            var space = new UaAddressSpace("urn:robotwin:test");
            space.AddVariable(new NodeId(1, "X"), "X", NodeId.Ns0(UaAddressSpace.ObjectsFolder), 6, () => new DataValue { Value = new Variant(UaType.Int32, 5) });
            var server = new UaServer(space, IPAddress.Loopback, 0);
            server.Start();
            return server;
        }

        /// <summary>Between a client and the server: what the server sends goes through the given change (the bytes, how many, how many went before).</summary>
        private static Fake Between(UaServer server, Func<Action<byte[], int, int>> change) => new Fake(c =>
        {
            using var up = new TcpClient();
            up.Connect(IPAddress.Loopback, server.Port);
            var down = c.GetStream();
            var from = up.GetStream();
            new Thread(() =>
            {
                try
                {
                    down.CopyTo(from);
                }
                catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException)
                {
                }

                up.Close();
            }) { IsBackground = true }.Start();
            var b = new byte[65536];
            var alter = change();
            for (int n, seen = 0; (n = from.Read(b, 0, b.Length)) > 0; seen += n)
            {
                alter(b, n, seen);
                down.Write(b, 0, n);
            }
        });

        [Fact]
        public void WhateverAServerAnswersThePlcScansOn()
        {
            using var server = Serve();
            var random = new Random(7);
            bool damage = true;
            using var line = Between(server, () =>
            {
                int at = 0;
                bool length = false;
                void Next(int from)
                {
                    lock (random)
                    {
                        at = from + random.Next(8, 900);
                        length = random.Next(2) == 0;
                    }
                }

                Next(0);
                return (b, n, seen) =>
                {
                    if (at >= seen + n) return;
                    if (at >= seen && Volatile.Read(ref damage))
                    {
                        if (length && at - seen + 4 <= n) BitConverter.GetBytes(int.MaxValue - at).CopyTo(b, at - seen);   // a length near 2^31
                        else b[at - seen] ^= 0x10;
                    }

                    Next(seen + n);
                };
            });
            var p = StProgram.Compile($"VAR Rd : UA_READ; Go : BOOL; END_VAR\nRd(REQ := Go, URL := 'opc.tcp://127.0.0.1:{line.Port}', NODE := 'ns=1;s=X');", out var errors);
            Assert.True(p != null, string.Join("\n", errors));
            var statuses = new HashSet<double>();
            var w = Stopwatch.StartNew();
            int asked = 0;
            for (; w.Elapsed.TotalSeconds < (asked > 20 && statuses.Contains(0x8007) ? 6 : 90); asked++)
            {
                p!.Write("GO", 1);
                Assert.True(p.Scan(10), p.Fault);
                Until(() =>
                {
                    Assert.True(p.Scan(10), p.Fault);
                    return p.Read("RD.BUSY") == 0;
                }, "an answer or an error");
                if (p.Read("RD.ERROR") != 0) statuses.Add(p.Read("RD.STATUS"));
                p.Write("GO", 0);
                Assert.True(p.Scan(10), p.Fault);
            }

            Assert.True(asked > 20, asked + " requests");
            Assert.Contains(0x8007, statuses);   // an answer that cannot be read

            Volatile.Write(ref damage, false);
            for (int k = 0; k < 2; k++)
            {
                p!.Write("GO", 1);
                p.Scan(10);
                Until(() => p.Scan(10) && p.Read("RD.BUSY") == 0, "the good answer");
                p.Write("GO", 0);
                p.Scan(10);
            }

            Assert.Equal((0d, 5d), (p!.Read("RD.ERROR"), p.Read("RD.VALUE")));
        }

        private static byte[] Message(string type, char chunk, byte[] body) =>
            Encoding.ASCII.GetBytes(type + chunk).Concat(BitConverter.GetBytes(body.Length + 8)).Concat(body).ToArray();

        /// <summary>A server that opens the channel and then answers the first request with the given code.</summary>
        private static Fake OpensThen(Action<NetworkStream> answer) => new Fake(c =>
        {
            var s = c.GetStream();
            void Take() => Read(s, BitConverter.ToInt32(Read(s, 8), 4) - 8);
            Take();
            var ack = new UaWriter();
            for (int i = 0; i < 5; i++) ack.UInt32(i == 1 || i == 2 ? 65536u : 0);
            s.Write(Message("ACK", 'F', ack.ToArray()));
            Take();
            var w = new UaWriter();
            w.UInt32(7);
            w.String(UaServer.SecurityPolicyNone);
            w.ByteString(null);
            w.ByteString(null);
            w.UInt32(1);
            w.UInt32(1);
            w.NodeId(NodeId.Ns0(449));
            w.DateTime(DateTime.UtcNow);
            w.UInt32(1);
            w.UInt32(0);
            w.Byte(0);
            w.Int32(0);
            w.ExtensionObject(null);
            w.UInt32(0);
            w.UInt32(7);
            w.UInt32(1);
            w.DateTime(DateTime.UtcNow);
            w.UInt32(600000);
            w.ByteString(null);
            s.Write(Message("OPN", 'F', w.ToArray()));
            Take();
            answer(s);
            Thread.Sleep(20000);
        });

        [Fact]
        public void AnAnswerWithoutAnEndIsGivenUp()
        {
            int sent = 0;
            using var server = OpensThen(s =>
            {
                for (; sent < 1000; sent++) s.Write(Message("MSG", 'C', new byte[1 << 20]));
            });
            var ex = Assert.Throws<IOException>(() => UaClient.Connect("opc.tcp://127.0.0.1:" + server.Port, 3000));
            Assert.Contains("çok uzun", ex.Message);
            Assert.InRange(sent, 60, 80);   // MB
        }

        [Fact]
        public void ALengthAnnouncedIsNotMemoryTaken()
        {
            using var server = OpensThen(s => s.Write(Message("MSG", 'F', new byte[0]).Take(4).Concat(BitConverter.GetBytes(16 * 1024 * 1024)).ToArray()));
            long before = GC.GetAllocatedBytesForCurrentThread();
            Assert.ThrowsAny<IOException>(() => UaClient.Connect("opc.tcp://127.0.0.1:" + server.Port, 300));
            Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 2_000_000);
        }

        /// <summary>The channel's key is renewed before it runs out, in use, plain and encrypted: the same connection and session go on.</summary>
        [Theory]
        [InlineData(UaSecurityMode.None)]
        [InlineData(UaSecurityMode.SignAndEncrypt)]
        public void TheChannelsKeyIsRenewedBeforeItRunsOut(UaSecurityMode mode)
        {
            string folder = Path.Combine(Path.GetTempPath(), "rwua-" + Guid.NewGuid().ToString("N"));
            try
            {
                var space = new UaAddressSpace("urn:robotwin:test");
                space.AddVariable(new NodeId(1, "X"), "X", NodeId.Ns0(UaAddressSpace.ObjectsFolder), 6, () => new DataValue { Value = new Variant(UaType.Int32, 5) });
                var options = new UaClientSecurity { Mode = mode, ChannelLifetimeMs = 1000 };   // the server gives its least: 10 s
                UaServer server;
                if (mode == UaSecurityMode.None)
                {
                    server = new UaServer(space, IPAddress.Loopback, 0);
                }
                else
                {
                    var pki = new UaPki(folder);
                    var own = pki.Own("urn:robotwin:server", "Server", new[] { "localhost" });
                    options.Certificate = new UaPki(Path.Combine(folder, "client")).Own("urn:robotwin:client", "Client", new[] { "localhost" });
                    pki.Trust(options.Certificate);
                    server = new UaServer(space, IPAddress.Loopback, 0, security: new UaServerSecurity { Certificate = own, Pki = pki });
                }

                using (server)
                {
                    server.Start();
                    using var c = UaClient.Connect("opc.tcp://127.0.0.1:" + server.Port, 5000, options);
                    var keys = new HashSet<uint>();
                    for (var w = Stopwatch.StartNew(); w.Elapsed.TotalSeconds < 9; Thread.Sleep(50))
                    {
                        var d = c.Read(new NodeId(1, "X"));
                        Assert.Equal((0u, 5), (d.Status, d.Value.Value));
                        keys.Add(c.Token);
                    }

                    Assert.Equal(2, keys.Count);   // another at 7.5 s
                    Assert.Equal((1, 1), (server.Sessions, server.Clients));
                }
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        // ================================================================ the API's events

        [Fact]
        public void ASubscriberThatDoesNotReadHoldsNoStepAndIsToldWhatItMissed()
        {
            using var session = new ApiSession();
            using var server = new ApiServer(session);
            server.Start(0);
            using var idle = new TcpClient { ReceiveBufferSize = 8192 };
            idle.Connect(IPAddress.Loopback, server.Port);
            using var reader = new StreamReader(idle.GetStream());
            idle.GetStream().Write(Encoding.UTF8.GetBytes("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"events.subscribe\"}\n"));
            Assert.Contains("\"subscribed\":true", reader.ReadLine());

            using var other = new RobotLine(server.Port);
            other.Ask("world.load", "{\"example\":\"empty\"}");
            string text = new string('x', 60_000);
            var raised = 0;
            var w = Stopwatch.StartNew();
            for (int k = 0; k < 60; k++)
            {
                for (int i = 0; i < 5; i++, raised++)
                    session.Runner!.AddEvent(new RunnerEvent(0, "test", RunnerEventKind.Info, text + raised.ToString("D6")) { English = text + raised.ToString("D6") });
                other.Ask("sim.step", "{\"dt\":0.001,\"steps\":1}");
            }

            Assert.True(w.Elapsed.TotalSeconds < 20, "the steps took " + w.Elapsed.TotalSeconds.ToString("0.0") + " s");

            // it reads at last: what is left comes in order, up to the last event, and the rest is counted
            idle.ReceiveTimeout = 10000;
            int heard = 0, missed = 0, last = -1;
            while (last < raised - 1)
            {
                var line = JsonNode.Parse(reader.ReadLine()!)!["params"]!;
                missed += (int?)line["missed"] ?? 0;
                foreach (var e in (JsonArray)line["events"]!)
                {
                    if ((string)e!["source"]! != "test") continue;
                    string message = (string)e["message"]!;
                    int number = int.Parse(message.Substring(message.Length - 6));
                    Assert.True(number > last, number + " after " + last);
                    last = number;
                    heard++;
                }
            }

            Assert.True(missed > 0, "nothing was left out");
            Assert.InRange(heard + missed, raised, raised + 60);   // (a step's own events count too)

            // and an answer comes after the events of the step it answers
            idle.GetStream().Write(Encoding.UTF8.GetBytes("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"ping\"}\n"));
            Assert.Contains("\"id\":2", reader.ReadLine());
        }

        private sealed class RobotLine : IDisposable
        {
            private readonly TcpClient _client = new TcpClient { ReceiveTimeout = 30000 };
            private readonly StreamReader _reader;
            private int _id;

            public RobotLine(int port)
            {
                _client.Connect(IPAddress.Loopback, port);
                _reader = new StreamReader(_client.GetStream());
            }

            public JsonNode Ask(string method, string parameters)
            {
                _client.GetStream().Write(Encoding.UTF8.GetBytes($"{{\"jsonrpc\":\"2.0\",\"id\":{++_id},\"method\":\"{method}\",\"params\":{parameters}}}\n"));
                var answer = JsonNode.Parse(_reader.ReadLine()!)!;
                Assert.True(answer["error"] == null, answer.ToJsonString());
                return answer["result"]!;
            }

            public void Dispose() => _client.Dispose();
        }

        // ================================================================ a real board's line

        /// <summary>A board's line whose cable is pulled: every read and write fails, as a serial port's does then.</summary>
        private sealed class Cable : IHilTransport
        {
            private readonly IHilTransport _inner;

            public Cable(IHilTransport inner) => _inner = inner;

            public bool Pulled { get; set; }
            public string Describe => "COM5 115200";
            public bool Open => true;

            public int Read(byte[] buffer) => Pulled ? throw new UnauthorizedAccessException("Access to the port 'COM5' is denied.") : _inner.Read(buffer);

            public void Write(byte[] data)
            {
                if (Pulled) throw new IOException("The device does not recognize the command.");
                _inner.Write(data);
            }

            public void Dispose() => _inner.Dispose();
        }

        private static ApiSession WithUno()
        {
            var s = new ApiSession();
            Do(s, "world.load", "{\"example\":\"empty\"}");
            Do(s, "world.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"arduino-uno\",\"position\":[0,0,0.05],\"name\":\"Uno\"}]}");
            return s;
        }

        private static JsonNode Do(ApiSession s, string method, string parameters = "{}")
        {
            bool authorized = false;
            var answer = JsonNode.Parse(s.Handle($"{{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"{method}\",\"params\":{parameters}}}", ref authorized)!)!;
            Assert.True(answer["error"] == null, answer.ToJsonString());
            return answer["result"]!;
        }

        [Fact]
        public void ABoardWhoseCableIsPulledDoesNotEndTheRun()
        {
            using var s = WithUno();
            var (sim, board) = HilPipe.Pair();
            var cable = new Cable(sim);
            s.HilTransports = _ => cable;
            board.Write(Encoding.ASCII.GetBytes(HilProtocol.Line('H', "RWHIL/1 test") + HilProtocol.Line('D', 9, 1)));
            Do(s, "hil.connect", "{\"board\":\"Uno\",\"port\":\"COM5\",\"realtime\":false}");
            Do(s, "sim.step", "{\"dt\":0.001,\"steps\":20}");
            Assert.Null(Do(s, "hil.status")["links"]![0]!["error"]);
            Do(s, "events.poll");

            cable.Pulled = true;
            Do(s, "sim.step", "{\"dt\":0.001,\"steps\":50}");
            var lost = Assert.Single((JsonArray)Do(s, "events.poll"), e => (string?)e!["code"] == EventCodes.HilLost);   // said once
            Assert.Contains("line to the real board broke", (string)lost!["message"]!);
            var link = Do(s, "hil.status")["links"]![0]!;
            Assert.False((bool)link["alive"]!);
            Assert.NotEqual(string.Empty, (string?)link["error"] ?? string.Empty);
            Assert.True((bool)Do(s, "pin.read", "{\"board\":\"Uno\",\"pin\":\"D9\"}")["overridden"]!);   // the pin stays as the board left it

            Do(s, "hil.disconnect");   // and the cable is put back
            cable.Pulled = false;
            board.Write(Encoding.ASCII.GetBytes(HilProtocol.Line('H', "RWHIL/1 test")));
            Do(s, "hil.connect", "{\"board\":\"Uno\",\"port\":\"COM5\",\"realtime\":false}");
            Do(s, "sim.step", "{\"dt\":0.001,\"steps\":5}");
            Assert.Null(Do(s, "hil.status")["links"]![0]!["error"]);
        }

        [Theory]
        [InlineData("closes")]
        [InlineData("never stops")]
        public void ABoardOnTheNetworkHoldsNoStep(string kind)
        {
            var go = new ManualResetEventSlim();
            using var board = new Fake(c =>
            {
                var s = c.GetStream();
                s.Write(Encoding.ASCII.GetBytes(HilProtocol.Line('H', "RWHIL/1 test")));
                go.Wait();
                if (kind == "closes") return;
                var flood = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat(HilProtocol.Line('D', 9, 1), 5000)));
                while (true) s.Write(flood);
            });
            using var s = WithUno();
            Do(s, "hil.connect", $"{{\"board\":\"Uno\",\"tcp\":\"127.0.0.1:{board.Port}\",\"realtime\":false}}");
            go.Set();
            if (kind == "closes") Thread.Sleep(200);
            var link = s.Runner!.HilLinks[0];
            var w = Stopwatch.StartNew();
            for (int k = 0; k < 200; k++) s.Runner.Step(0.001);
            while (kind == "never stops" && link.FramesIn <= 5000 && w.Elapsed.TotalSeconds < 25) s.Runner.Step(0.001);   // on a busy machine the steps are over before the flood begins

            Assert.True(w.Elapsed.TotalSeconds < 25, "the steps took " + w.Elapsed.TotalSeconds.ToString("0.0") + " s");
            Assert.Equal(kind == "closes", link.Failure != null);
            if (kind == "never stops") Assert.True(link.FramesIn > 5000, link.FramesIn + " frames");
        }

        [Fact]
        public void WhatABoardDoesNotReadIsNotWaitedFor()
        {
            using var stop = new ManualResetEventSlim();
            var read = new List<byte>();
            using var board = new Fake(c =>
            {
                stop.Wait();
                var b = new byte[65536];
                for (int n; (n = c.GetStream().Read(b, 0, b.Length)) > 0;)
                    lock (read) read.AddRange(b.Take(n));
            });
            using var line = new TcpHilTransport("127.0.0.1", board.Port);
            var w = Stopwatch.StartNew();
            for (int k = 0; k < 20000; k++) line.Write(Encoding.ASCII.GetBytes(HilProtocol.Line('A', 14, k) + new string(' ', 1000) + "\n"));   // 20 MB
            Assert.True(w.Elapsed.TotalSeconds < 10, "writing took " + w.Elapsed.TotalSeconds.ToString("0.0") + " s");

            stop.Set();   // it reads again: whole lines, the last one among them
            string last = HilProtocol.Line('A', 14, 19999);
            Until(() =>
            {
                lock (read) return Encoding.ASCII.GetString(read.ToArray()).Contains(last);
            }, "the last line");
            var reader = new HilLineReader();
            var frames = new List<HilFrame>();
            lock (read) reader.Feed(read.ToArray(), read.Count, frames);
            Assert.Equal(0, reader.CrcErrors);
            Assert.InRange(frames.Count, 1, 19999);   // some were left out
            Assert.Equal(frames.Select(f => f.Value).OrderBy(v => v), frames.Select(f => f.Value));
        }

        [Fact]
        public void AnInputsLineComeBackDoesNotMakeThePinAnOutput()
        {
            using var s = WithUno();
            var (sim, board) = HilPipe.Pair();
            s.HilTransports = _ => sim;
            board.Write(Encoding.ASCII.GetBytes(HilProtocol.Line('H', "RWHIL/1 test") + HilProtocol.Line('A', 14, 100) + HilProtocol.Line('I', 7, 1) + HilProtocol.Line('D', 9, 1)));
            Do(s, "hil.connect", "{\"board\":\"Uno\",\"port\":\"COM5\",\"realtime\":false}");
            Do(s, "sim.step", "{\"dt\":0.001,\"steps\":5}");
            Assert.Equal("D9", string.Join(",", ((JsonArray)Do(s, "hil.status")["links"]![0]!["outputs"]!).Select(x => (string)x!)));
        }
    }
}
