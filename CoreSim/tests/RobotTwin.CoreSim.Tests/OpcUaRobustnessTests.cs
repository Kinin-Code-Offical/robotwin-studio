using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using RobotTwin.CoreSim.Industrial;
using RobotTwin.CoreSim.Industrial.OpcUa;
using Xunit;
using Client = RobotTwin.CoreSim.Tests.OpcUaTests.Client;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[opcua-dayanikli] The OPC UA server is open to a network: what a client sends, or a client that is suddenly gone, is that client's affair alone.</summary>
    public class OpcUaRobustnessTests
    {
        private const uint BadSecureChannelIdInvalid = 0x80220000, BadSessionIdInvalid = 0x80250000;

        private static UaServer Serve(Func<string>? text = null)
        {
            var space = new UaAddressSpace("urn:robotwin:test");
            int count = 0;
            space.AddVariable(new NodeId(1, "COUNT"), "COUNT", NodeId.Ns0(UaAddressSpace.ObjectsFolder), 6, () => new DataValue { Value = new Variant(UaType.Int32, Interlocked.Increment(ref count)) });
            space.AddVariable(new NodeId(1, "TEXT"), "TEXT", NodeId.Ns0(UaAddressSpace.ObjectsFolder), 12, () => new DataValue { Value = new Variant(UaType.String, text?.Invoke() ?? "a") });
            var server = new UaServer(space, IPAddress.Loopback, 0);
            server.Start();
            return server;
        }

        private static Client Open(UaServer server, double timeout = 60000)
        {
            var c = new Client(server.Port, server.EndpointUrl);
            OpcUaTests.Session(c, server.EndpointUrl, timeout);
            return c;
        }

        /// <summary>A subscription watching a variable, with so many Publish requests waiting.</summary>
        private static void Watch(Client c, string node, int publishes, double interval = 20, double sampling = 20)
        {
            uint sub = c.Call(787, w =>
            {
                w.Double(interval);
                w.UInt32(1000);
                w.UInt32(10);
                w.UInt32(0);
                w.Boolean(true);
                w.Byte(0);
            }, out _, out _).UInt32();
            c.Call(751, w =>
            {
                w.UInt32(sub);
                w.UInt32(0);
                w.Int32(1);
                w.NodeId(new NodeId(1, node));
                w.UInt32(13);
                w.String(null);
                w.QualifiedName(new QualifiedName(0, string.Empty));
                w.Int32(2);
                w.UInt32(1);
                w.Double(sampling);
                w.ExtensionObject(null);
                w.UInt32(1);
                w.Boolean(true);
            }, out uint type, out uint status);
            Assert.Equal((754u, 0u), (type, status));
            for (int i = 0; i < publishes; i++) c.Call(826, w => w.Int32(0), out _, out _, wait: false);
        }

        private static uint ReadStatus(Client c, out uint type)
        {
            c.Call(631, w =>
            {
                w.Double(0);
                w.Int32(0);
                w.Int32(1);
                w.NodeId(new NodeId(1, "COUNT"));
                w.UInt32(13);
                w.String(null);
                w.QualifiedName(new QualifiedName(0, string.Empty));
            }, out type, out uint status);
            return status;
        }

        private static void Alive(UaServer server)
        {
            using var c = Open(server);
            Assert.Equal(0u, ReadStatus(c, out _));
        }

        private static void Until(Func<bool> done, string what)
        {
            for (var w = Stopwatch.StartNew(); !done(); Thread.Sleep(10)) Assert.True(w.Elapsed.TotalSeconds < 30, what);
        }

        /// <summary>The cable is pulled, the program is killed: its values had nowhere to go, and the thread that sent them ended the program.</summary>
        [Fact]
        public void AClientThatIsGoneTakesNobodyWithIt()
        {
            using var server = Serve();
            for (int i = 0; i < 5; i++)
            {
                var gone = Open(server);
                Watch(gone, "COUNT", 20);
                gone.Answer(out _, out _);
                gone.Tcp.LingerState = new LingerOption(true, 0);   // the connection is torn, not closed
                gone.Dispose();
            }

            Until(() => server.Clients == 0, "the torn connections are still counted");
            Thread.Sleep(300);   // several publishing intervals
            Alive(server);
        }

        [Theory]
        [InlineData("long-text")]
        [InlineData("long-policy")]
        [InlineData("nested")]
        [InlineData("nested-diagnostics")]
        [InlineData("array")]
        [InlineData("intervals")]
        [InlineData("no-channel")]
        [InlineData("chunks")]
        [InlineData("announced")]
        public void WhatAClientSendsDoesNotEndTheServer(string kind)
        {
            using var server = Serve();
            var notices = new List<Told>();
            server.Notice += notices.Add;
            using (var c = Open(server))
            {
                void Write(Action<UaWriter> value)
                {
                    c.Call(673, w =>
                    {
                        w.Int32(1);
                        w.NodeId(new NodeId(1, "COUNT"));
                        w.UInt32(13);
                        w.String(null);
                        w.Byte(1);
                        value(w);
                    }, out uint type, out uint status);
                    Assert.Equal((397u, 0x80070000u), (type, status));   // ServiceFault, BadDecodingError
                    Assert.Equal(0u, ReadStatus(c, out _));   // and the conversation goes on
                }

                switch (kind)
                {
                    case "long-text":
                        // a request header whose audit entry says it is 2³¹−1 bytes long, before any session
                        var w = new UaWriter();
                        w.UInt32(0);
                        w.UInt32(1);
                        w.UInt32(90);
                        w.UInt32(90);
                        w.NodeId(NodeId.Ns0(422));
                        w.NodeId(NodeId.Null);
                        w.DateTime(DateTime.UtcNow);
                        w.UInt32(1);
                        w.UInt32(0);
                        w.Int32(int.MaxValue);
                        w.UInt32(0);
                        c.Frame("MSG", w.ToArray());
                        c.Answer(out uint answer, out uint fault);
                        Assert.Equal((397u, 0x80070000u), (answer, fault));
                        break;
                    case "long-policy":
                        var policy = new UaWriter();
                        policy.UInt32(0);
                        policy.Int32(int.MaxValue);
                        policy.UInt32(0);
                        c.Frame("OPN", policy.ToArray());
                        Assert.ThrowsAny<IOException>(() => c.Receive());
                        break;
                    case "nested":
                        Write(v =>
                        {
                            for (int i = 0; i < 100_000; i++) v.Byte(24);   // a Variant in a Variant in …
                            v.Byte(1);
                            v.Byte(1);
                        });
                        break;
                    case "nested-diagnostics":
                        Write(v =>
                        {
                            v.Byte(25);
                            for (int i = 0; i < 100_000; i++) v.Byte(0x40);
                            v.Byte(0);
                        });
                        break;
                    case "array":
                        Write(v =>
                        {
                            v.Byte(0x80 | 1);
                            v.Int32(1_000_000);
                        });
                        break;
                    case "intervals":
                        Watch(c, "COUNT", 0, double.NaN, double.NaN);   // (a Publish waiting here could be answered in the next request's place)
                        Watch(c, "COUNT", 0, 1e300, 1e300);
                        Watch(c, "COUNT", 1, 20, 1e300);
                        c.Answer(out answer, out fault);
                        Assert.Equal((829u, 0u), (answer, fault));
                        Thread.Sleep(100);
                        break;
                    case "no-channel":
                        using (var t = new TcpClient())
                        {
                            t.Connect(IPAddress.Loopback, server.Port);
                            t.GetStream().Write(new byte[] { (byte)'M', (byte)'S', (byte)'G', (byte)'F', 24, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0 });
                            t.ReceiveTimeout = 5000;
                            var head = new byte[12];
                            t.GetStream().ReadExactly(head);
                            Assert.Equal(("ERR", 0x807F0000u), (System.Text.Encoding.ASCII.GetString(head, 0, 3), BitConverter.ToUInt32(head, 8)));
                        }

                        break;
                    case "chunks":
                        // chunk after chunk and never the last one: closed at the 16 MB the server said it takes
                        long sent = 0;
                        try
                        {
                            for (int i = 0; i < 100; i++, sent++) c.Frame("MSG", new byte[1 << 20], 'C');
                        }
                        catch (IOException)
                        {
                        }

                        Assert.InRange(sent, 15, 60);   // what the two sockets hold comes on top
                        break;
                    case "announced":
                        // many that announce 16 MB and send nothing: no room is made for it
                        var waiting = Enumerable.Range(0, 40).Select(_ => new Client(server.Port, server.EndpointUrl)).ToList();
                        foreach (var x in waiting) x.Tcp.GetStream().Write(new byte[] { (byte)'M', (byte)'S', (byte)'G', (byte)'F', 0, 0, 0, 1 });
                        const long first = 40 * 65536;
                        for (var clock = Stopwatch.StartNew(); server.RoomForMessages < first && clock.Elapsed.TotalSeconds < 30;) Thread.Sleep(10);
                        long made = server.RoomForMessages;
                        waiting.ForEach(x => x.Dispose());
                        Assert.InRange(made, first, first + 65536);   // (of 640 MB announced; the server's own count: the process's memory has the tests beside it in it)
                        break;
                }
            }

            Alive(server);
            Assert.True(notices.Count == 0, string.Join("; ", notices.Select(n => n.English)));   // refused by the reader, not caught at the end
        }

        /// <summary>Requests with some bytes changed, three seconds of them and 300 at least (a loaded machine takes longer over them): the server serves on, and meets nothing it did not foresee.</summary>
        [Fact]
        public void DamagedRequestsAreRefused()
        {
            using var server = Serve();
            var notices = new List<Told>();
            server.Notice += n => { lock (notices) notices.Add(n); };
            var rnd = new Random(5);
            int sent = 0, answered = 0;
            for (var clock = Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < 3 || (answered <= 300 && clock.Elapsed.TotalSeconds < 60);)
            {
                using var c = Open(server);
                try
                {
                    for (int i = 0; i < 40; i++, sent++)
                    {
                        uint type = new uint[] { 422, 428, 461, 467, 527, 554, 631, 673, 751, 763, 787, 793, 799, 826, 847 }[rnd.Next(15)];
                        var body = new byte[rnd.Next(4, 120)];
                        if (rnd.Next(2) == 0) rnd.NextBytes(body);
                        for (int k = rnd.Next(1, 5); k > 0; k--) BitConverter.GetBytes(rnd.Next(3) == 0 ? int.MaxValue - rnd.Next(4) : rnd.Next(-1, 30)).CopyTo(body, rnd.Next(body.Length - 3));
                        if (rnd.Next(4) == 0) BitConverter.GetBytes(new[] { double.NaN, double.PositiveInfinity, 1e300, -1e300 }[rnd.Next(4)]).AsSpan(0, Math.Min(8, body.Length)).CopyTo(body);
                        c.Call(type, w => w.Bytes(body), out _, out _, wait: type != 826);
                        answered++;
                    }
                }
                catch (IOException)   // a connection closed, or a Publish answered in another's place
                {
                }
                catch (Xunit.Sdk.XunitException)
                {
                }
            }

            Assert.True(answered > 300, $"{answered} of {sent}");
            Alive(server);
            Assert.True(notices.Count == 0, string.Join("; ", notices.Select(n => n.English)));
        }

        [Fact]
        public void ASessionAnswersOnItsOwnChannelOnly()
        {
            using var server = Serve();
            using var mine = Open(server);
            using var next = Open(server);
            Assert.NotNull(mine.Auth.Text);
            Assert.True(mine.Auth.Text!.Length >= 43 && mine.Auth != next.Auth);   // 32 random bytes: not to be guessed from one's own

            // somebody who has the key all the same cannot use the session from another connection, nor close it
            using var other = new Client(server.Port, server.EndpointUrl) { Auth = mine.Auth };
            Assert.Equal(BadSecureChannelIdInvalid, ReadStatus(other, out _));
            other.Call(473, w => w.Boolean(true), out _, out uint closing);
            Assert.Equal(BadSecureChannelIdInvalid, closing);
            Assert.Equal(2, server.Sessions);
            Assert.Equal(0u, ReadStatus(mine, out _));
        }

        /// <summary>A client whose connection broke takes its session up on a new one, and what it watches is told again.</summary>
        [Fact]
        public void ASessionGoesOnOnANewConnection()
        {
            using var server = Serve(() => "constant");
            var first = Open(server);
            Watch(first, "TEXT", 3);
            Assert.Contains("constant", System.Text.Encoding.UTF8.GetString(first.Receive().Body));
            using var second = new Client(server.Port, server.EndpointUrl) { Auth = first.Auth };
            first.Dispose();
            second.Call(467, w =>
            {
                w.String(null);
                w.ByteString(null);
                w.Int32(0);
                w.Int32(0);
                w.ExtensionObject(NodeId.Ns0(321), b => b.String("anonymous"));
                w.String(null);
                w.ByteString(null);
            }, out uint type, out uint status);
            Assert.Equal((470u, 0u), (type, status));
            Assert.Equal(0u, ReadStatus(second, out _));
            second.Call(826, w => w.Int32(0), out _, out _, wait: false);
            Assert.Contains("constant", System.Text.Encoding.UTF8.GetString(second.Receive().Body));
        }

        [Fact]
        public void ASessionNobodyAsksForIsClosedInItsTime()
        {
            using var server = Serve();
            server.ShortestSession = 400;
            using var asks = Open(server, 1);
            using (Open(server, 1)) Assert.Equal(2, server.Sessions);
            var clock = Stopwatch.StartNew();
            while (server.Sessions > 1)
            {
                Assert.True(clock.Elapsed.TotalSeconds < 30, "the session of a client that is gone is still open");
                Assert.Equal(0u, ReadStatus(asks, out _));
                Thread.Sleep(20);
            }

            while (clock.Elapsed.TotalSeconds < 1.5)   // one that asks lives on
            {
                Assert.Equal(0u, ReadStatus(asks, out _));
                Thread.Sleep(20);
            }

            Until(() => server.Sessions == 0, "the session is still open");
            Assert.Equal(BadSessionIdInvalid, ReadStatus(asks, out _));
        }

        /// <summary>The sessions of clients that never said goodbye make room for new ones.</summary>
        [Fact]
        public void AbandonedSessionsMakeRoom()
        {
            using var server = Serve();
            for (int i = 0; i < 130; i++) Open(server).Dispose();
            Assert.InRange(server.Sessions, 90, 100);
            Alive(server);
        }

        /// <summary>A client that asked for much and stopped reading: the others' values still come.</summary>
        [Fact]
        public void AClientThatDoesNotReadHoldsUpNobody()
        {
            string much = new string('x', 3_000_000);
            int n = 0;
            using var server = Serve(() => Interlocked.Increment(ref n) + much);
            using var stopped = Open(server);
            Watch(stopped, "TEXT", 30);
            Thread.Sleep(500);
            using var c = Open(server);
            Watch(c, "COUNT", 0);
            var clock = Stopwatch.StartNew();
            for (int i = 0; i < 20; i++)
            {
                c.Call(826, w => w.Int32(0), out uint type, out uint status);
                Assert.Equal((829u, 0u), (type, status));
            }

            Assert.True(clock.Elapsed.TotalSeconds < 5, $"20 publishes in {clock.Elapsed.TotalSeconds:0.0} s");
        }

        /// <summary>Whoever can write into the connection must not switch its encryption off by renewing the channel without any.</summary>
        [Fact]
        public void ASecuredChannelIsNotRenewedWithoutSecurity()
        {
            var space = new UaAddressSpace("urn:robotwin:test");
            using var server = new UaServer(space, IPAddress.Loopback, 0, "test", new UaServerSecurity { Certificate = UaCertificates.CreateSelfSigned("urn:robotwin:test", "server") });
            server.Start();
            using var c = UaClient.Connect(server.EndpointUrl, 5000, new UaClientSecurity { Mode = UaSecurityMode.SignAndEncrypt, Certificate = UaCertificates.CreateSelfSigned("urn:robotwin:plc", "plc client") });
            var tcp = (TcpClient)typeof(UaClient).GetField("_tcp", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(c)!;
            var w = new UaWriter();
            w.UInt32(1);
            w.String(UaServer.SecurityPolicyNone);
            w.ByteString(null);
            w.ByteString(null);
            w.UInt32(900);
            w.UInt32(900);
            w.NodeId(NodeId.Ns0(446));
            w.NodeId(NodeId.Null);
            w.DateTime(DateTime.UtcNow);
            w.UInt32(1);
            w.UInt32(0);
            w.String(null);
            w.UInt32(0);
            w.ExtensionObject(null);
            w.UInt32(0);
            w.Int32(1);   // renew
            w.Int32(1);   // None
            w.ByteString(null);
            w.UInt32(600000);
            var body = w.ToArray();
            var message = new MemoryStream();
            message.Write(System.Text.Encoding.ASCII.GetBytes("OPNF"));
            message.Write(BitConverter.GetBytes(body.Length + 8));
            message.Write(body);
            tcp.GetStream().Write(message.ToArray());
            var head = new byte[12];
            tcp.GetStream().ReadExactly(head);
            Assert.Equal(("ERR", 0x80130000u), (System.Text.Encoding.ASCII.GetString(head, 0, 3), BitConverter.ToUInt32(head, 8)));
        }

        /// <summary>The line's server is started again between two requests: the PLC's next one connects by itself, without an ERROR.</summary>
        [Fact]
        public void APlcConnectsAgainWhenItsServerWasStartedAgain()
        {
            OpcUaHost Host(int port, double speed)
            {
                var image = new UaTagImage("Line", "127.0.0.1", port);
                image.Publish(new[] { new UaTagImage.Tag("SPEED", StType.Real, "REAL", true, speed) }, true);
                var h = new OpcUaHost(new[] { image });
                Assert.Empty(h.Problems);
                return h;
            }

            var host = Host(0, 12.5);
            int at = host.Servers[0].Port;
            var p = StProgram.Compile($@"
VAR
    R : UA_READ;
    Go : BOOL;
    Speed : REAL;
    Errors : INT;
END_VAR
R(REQ := Go, URL := 'opc.tcp://127.0.0.1:{at}', NODE := 'ns=1;s=Line.SPEED');
IF R.DONE THEN Speed := R.VALUE; END_IF;
IF R.ERROR THEN Errors := Errors + 1; END_IF;
", out var errors)!;
            Assert.True(p != null, string.Join("; ", errors));
            void Ask(double expected)
            {
                p!.Write("GO", 0);
                Assert.True(p.Scan(10));
                p.Write("GO", 1);
                Until(() => p.Scan(10) && p.Read("SPEED") == expected || p.Read("ERRORS") > 0, "no answer");
                Assert.Equal((expected, 0.0), (p.Read("SPEED"), p.Read("ERRORS")));
            }

            try
            {
                Ask(12.5);
                host.Dispose();
                host = Host(at, 40);
                Ask(40);
            }
            finally
            {
                host.Dispose();
            }
        }
    }
}
