using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Sandbox.Radio;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[netsrv] The world's internet server on the medium: DNS at the gateway, an MQTT broker, HTTP and NTP.</summary>
    public class NetServerTests
    {
        private static (RadioMedium M, NetServer S, double T) World(params Esp32RadioNode[] nodes)
        {
            var m = new RadioMedium();
            foreach (var n in nodes) m.Add(n);
            var s = m.AddServer(new NetServer("srv", "Sunucu", RadioMedium.Ip(10, 0, 0, 1)) { EpochAtStart = 1_800_000_000 });
            s.Hostnames.Add("sunucu.robotwin");
            double t = 0;
            foreach (var n in nodes) m.WifiBegin(n, RadioMedium.ImplicitSsid, string.Empty, t);
            while (t < 10 && nodes.Any(n => m.WifiStatus(n, t).Status != 3)) t += 0.05;
            Assert.All(nodes, n => Assert.Equal(3, m.WifiStatus(n, t).Status));
            return (m, s, t);
        }

        private static Esp32RadioNode Node(string id, byte last) => new Esp32RadioNode(id, id, new byte[] { 0x24, 0x0A, 0xC4, 0, 0, last });

        private static byte[] Str(string s)
        {
            var b = Encoding.UTF8.GetBytes(s);
            return new[] { (byte)(b.Length >> 8), (byte)b.Length }.Concat(b).ToArray();
        }

        private static byte[] Packet(byte head, params byte[][] parts)
        {
            var body = parts.SelectMany(p => p).ToArray();
            return new[] { head, (byte)body.Length }.Concat(body).ToArray();
        }

        private static byte[] Connect(string id) => Packet(0x10, Str("MQTT"), new byte[] { 4, 0x02, 0, 60 }, Str(id));

        private static byte[] Read(RadioMedium m, Esp32RadioNode n, int id, ref double t, double wait = 0.2)
        {
            var got = new List<byte>();
            var buf = new byte[1024];
            double end = t + wait;
            for (; t < end; t += 0.005)
            {
                int k = m.StreamReceive(n, id, buf, t);
                if (k > 0) got.AddRange(buf.Take(k));
            }

            return got.ToArray();
        }

        [Fact]
        public void TheGatewaysDnsGivesTheServersAddressForAnyName()
        {
            var a = Node("a", 1);
            var (m, s, t) = World(a);
            Assert.Equal(s.Ip, m.DnsResolve(a, "broker.hivemq.com"));   // "any name", as the internet would
            Assert.Equal(s.Ip, m.DnsResolve(a, "sunucu.robotwin"));
            s.AnyName = false;
            Assert.Equal(0u, m.DnsResolve(a, "broker.hivemq.com"));
            Assert.Equal(s.Ip, m.DnsResolve(a, "SUNUCU.robotwin"));

            // the same through a DNS query to the gateway (what the firmware's lwIP sends)
            m.UdpBind(a, 40000, true);
            var q = new List<byte> { 0x12, 0x34, 0x01, 0x00, 0, 1, 0, 0, 0, 0, 0, 0 };
            foreach (var label in "sunucu.robotwin".Split('.'))
            {
                q.Add((byte)label.Length);
                q.AddRange(Encoding.ASCII.GetBytes(label));
            }

            q.AddRange(new byte[] { 0, 0, 1, 0, 1 });
            m.UdpSend(a, RadioMedium.Ip(192, 168, 1, 1), 53, 40000, q.ToArray(), t);
            var reply = m.UdpReceive(a, 40000, t + 0.1)!;
            Assert.Equal(0x12, reply.Data[0]);
            Assert.Equal(0x80, reply.Data[3] & 0x8F);   // an answer, no error
            Assert.Equal(new byte[] { 10, 0, 0, 1 }, reply.Data.Skip(reply.Data.Length - 4).ToArray());
        }

        [Fact]
        public void TheBrokerPassesPublishesToSubscribersAndKeepsRetainedOnes()
        {
            var a = Node("a", 1);
            var b = Node("b", 2);
            var c = Node("c", 3);
            var (m, s, t) = World(a, b, c);
            int ia = m.StreamConnect(a, s.Ip, 1883, t);
            Assert.True(ia > 0);
            Assert.Equal(-3, m.StreamConnect(a, s.Ip, 1884, t));   // nothing listens there
            m.StreamSend(a, ia, Connect("sensor-sub"), t);
            Assert.Equal(new byte[] { 0x20, 2, 0, 0 }, Read(m, a, ia, ref t));
            m.StreamSend(a, ia, Packet(0x82, new byte[] { 0, 7 }, Str("robot/+/temp"), new byte[] { 1 }), t);
            Assert.Equal(new byte[] { 0x90, 3, 0, 7, 1 }, Read(m, a, ia, ref t));

            int ib = m.StreamConnect(b, s.Ip, 1883, t);
            m.StreamSend(b, ib, Connect("sensor-pub"), t);
            Read(m, b, ib, ref t);
            m.StreamSend(b, ib, Packet(0x31, Str("robot/1/temp"), Encoding.ASCII.GetBytes("21.5")), t);   // QoS 0, retained
            var got = Read(m, a, ia, ref t);
            Assert.Equal(0x30, got[0]);
            Assert.EndsWith("robot/1/temp21.5", Encoding.ASCII.GetString(got));
            Assert.Equal(1, s.Broker.Published);
            // what the inspector shows: the connected clients, the retained count, the log; connections go to the events
            Assert.Equal(new[] { "sensor-sub", "sensor-pub" }, s.Broker.Clients);
            Assert.Equal(1, s.Broker.RetainedCount);
            Assert.Contains(s.LogTail(20), l => l.EndsWith("MQTT: sensor-pub bağlandı"));
            Assert.Contains(m.DrainEvents(), e => e.NodeId == "srv" && e.Message == "Sunucu: MQTT: sensor-sub bağlandı");

            // a later subscriber gets the retained message at once (its retain flag set)
            int ic = m.StreamConnect(c, s.Ip, 1883, t);
            m.StreamSend(c, ic, Connect("late"), t);
            Read(m, c, ic, ref t);
            m.StreamSend(c, ic, Packet(0x82, new byte[] { 0, 1 }, Str("robot/#"), new byte[] { 0 }), t);
            var late = Read(m, c, ic, ref t);
            int pub = Array.IndexOf(late, (byte)0x31);
            Assert.True(pub >= 0, BitConverter.ToString(late));
            Assert.EndsWith("robot/1/temp21.5", Encoding.ASCII.GetString(late));

            m.StreamSend(a, ia, new byte[] { 0xC0, 0 }, t);   // PINGREQ
            Assert.Equal(new byte[] { 0xD0, 0 }, Read(m, a, ia, ref t));
            Assert.True(MqttBroker.Matches("a/+/c", "a/b/c") && MqttBroker.Matches("a/#", "a/b/c") && !MqttBroker.Matches("a/+", "a/b/c") && !MqttBroker.Matches("#", "$SYS/x"));
        }

        /// <summary>[netsrv-tls] A TLS client over the medium's stream: the server's certificate, MQTT on 8883 and HTTPS on 443 inside.</summary>
        private sealed class MediumStream : System.IO.Stream
        {
            private readonly RadioMedium _m;
            private readonly Esp32RadioNode _n;
            private readonly int _id;
            public double T;

            public MediumStream(RadioMedium m, Esp32RadioNode n, int id, double t)
            {
                _m = m;
                _n = n;
                _id = id;
                T = t;
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                var tmp = new byte[count];
                for (int k = 0; k < 4000; k++, T += 0.005)
                {
                    int got = _m.StreamReceive(_n, _id, tmp, T);
                    if (got < 0) return 0;
                    if (got > 0)
                    {
                        Array.Copy(tmp, 0, buffer, offset, got);
                        return got;
                    }
                }

                return 0;
            }

            public override void Write(byte[] buffer, int offset, int count)
            {
                var b = new byte[count];
                Array.Copy(buffer, offset, b, 0, count);
                _m.StreamSend(_n, _id, b, T);
            }

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long offset, System.IO.SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
        }

        [Fact]
        public void TlsCarriesMqttAndHttpsWithTheServersCertificate()
        {
            var a = Node("a", 1);
            var (m, s, t) = World(a);
            // the identity the world keeps: the certificate a sketch was given with setCACert() verifies the server
            s.Identity = NetServer.NewIdentity("sunucu.robotwin");
            var ca = System.Security.Cryptography.X509Certificates.X509Certificate2.CreateFromPem(NetServer.CertificateFor("sunucu.robotwin", s.Identity));
            System.Security.Cryptography.X509Certificates.X509Certificate? seen = null;
            bool verified = false;
            byte[]? seenRaw = null;
            System.Net.Security.SslStream Open(ushort port)
            {
                int id = m.StreamConnect(a, s.Ip, port, t);
                Assert.True(id > 0);
                var ssl = new System.Net.Security.SslStream(new MediumStream(m, a, id, t), false, (_, cert, _, errors) =>
                {
                    seen = cert;
                    seenRaw = cert?.GetRawCertData();
                    using var chain = new System.Security.Cryptography.X509Certificates.X509Chain();
                    chain.ChainPolicy.TrustMode = System.Security.Cryptography.X509Certificates.X509ChainTrustMode.CustomRootTrust;
                    chain.ChainPolicy.CustomTrustStore.Add(ca);
                    chain.ChainPolicy.RevocationMode = System.Security.Cryptography.X509Certificates.X509RevocationMode.NoCheck;
                    verified = cert != null && chain.Build(new System.Security.Cryptography.X509Certificates.X509Certificate2(cert))
                               && (errors & System.Net.Security.SslPolicyErrors.RemoteCertificateNameMismatch) == 0;
                    return true;   // setInsecure() takes any certificate; setCACert() is what "verified" checks
                });
                ssl.AuthenticateAsClient("sunucu.robotwin");
                return ssl;
            }

            using (var mqtt = Open(8883))
            {
                Assert.Contains("CN=sunucu.robotwin", seen!.Subject);
                Assert.True(verified, "the kept certificate, given as the CA, verifies the server under its name");
                var c = Connect("tls-client");
                mqtt.Write(c, 0, c.Length);
                mqtt.Flush();
                var ack = new byte[4];
                int n = mqtt.Read(ack, 0, 4);
                Assert.Equal(new byte[] { 0x20, 2, 0, 0 }, ack.Take(n).ToArray());
            }

            using (var https = Open(443))
            {
                var req = Encoding.ASCII.GetBytes("GET /time HTTP/1.1\r\nHost: sunucu\r\nConnection: close\r\n\r\n");
                https.Write(req, 0, req.Length);
                https.Flush();
                var buf = new byte[512];
                int n = https.Read(buf, 0, buf.Length);
                var text = Encoding.ASCII.GetString(buf, 0, n);
                Assert.StartsWith("HTTP/1.1 200 OK", text);
            }

            Assert.StartsWith("-----BEGIN CERTIFICATE-----", s.CertificatePem);
            Assert.Equal(ca.RawData, seenRaw);
            Assert.Equal("sunucu.robotwin", NetServer.IdentityName(s.Identity));
            // another server, another name: its own certificate
            Assert.NotEqual(NetServer.CertificateFor("sunucu.robotwin"), NetServer.CertificateFor("baska.robotwin"));
        }

        /// <summary>
        /// [tls-uyanma] A board's bytes are handed to the TLS engine and the world waits for it to have taken them: an engine that
        /// was done before the world began to wait was waited for all the same, for 20 s.
        /// </summary>
        [Fact]
        public void ATlsConnectionIsNotWaitedForOnceItIsDone()
        {
            var a = Node("a", 1);
            var (m, s, t) = World(a);
            s.Identity = NetServer.NewIdentity("sunucu.robotwin");
            double longest = 0;
            for (int k = 0; k < 60 && longest < 15; k++)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                int id = m.StreamConnect(a, s.Ip, 443, t);
                Assert.True(id > 0);
                using (var ssl = new System.Net.Security.SslStream(new MediumStream(m, a, id, t), false, (_, _, _, _) => true))
                {
                    ssl.AuthenticateAsClient("sunucu.robotwin");
                    var req = Encoding.ASCII.GetBytes("GET /time HTTP/1.1\r\nHost: sunucu\r\nConnection: close\r\n\r\n");
                    ssl.Write(req, 0, req.Length);
                    ssl.Flush();
                    var buf = new byte[512];
                    Assert.StartsWith("HTTP/1.1 200 OK", Encoding.ASCII.GetString(buf, 0, ssl.Read(buf, 0, buf.Length)));
                }

                m.StreamClose(a, id);
                longest = Math.Max(longest, clock.Elapsed.TotalSeconds);
            }

            Assert.True(longest < 15, $"a connection took {longest:0.0} s");   // (a few ms; a loaded machine's own delays are far under the 20 s)
        }

        [Fact]
        public void HttpAndNtpAnswerFromTheWorldsClock()
        {
            var a = Node("a", 1);
            var (m, s, t) = World(a);
            int id = m.StreamConnect(a, s.Ip, 80, t);
            m.StreamSend(a, id, Encoding.ASCII.GetBytes("POST /veri HTTP/1.1\r\nHost: sunucu\r\nContent-Length: 7\r\n\r\nsicak=1"), t);
            var r1 = Encoding.ASCII.GetString(Read(m, a, id, ref t));
            Assert.StartsWith("HTTP/1.1 200 OK", r1);
            m.StreamSend(a, id, Encoding.ASCII.GetBytes("GET /veri HTTP/1.1\r\nHost: sunucu\r\n\r\n"), t);
            Assert.EndsWith("\r\n\r\nsicak=1", Encoding.ASCII.GetString(Read(m, a, id, ref t)));
            m.StreamSend(a, id, Encoding.ASCII.GetBytes("GET /time HTTP/1.1\r\nConnection: close\r\n\r\n"), t);
            var r3 = Encoding.ASCII.GetString(Read(m, a, id, ref t, 0.3));
            Assert.Contains("\"unixtime\":18000000", r3);
            Assert.False(m.StreamState(a, id, t).Connected);   // it asked to close

            m.UdpBind(a, 40123, true);
            var ntp = new byte[48];
            ntp[0] = 0x23;   // client, version 4
            m.UdpSend(a, s.Ip, 123, 40123, ntp, t);
            var reply = m.UdpReceive(a, 40123, t + 0.1)!;
            uint sec = (uint)(reply.Data[40] << 24 | reply.Data[41] << 16 | reply.Data[42] << 8 | reply.Data[43]);
            Assert.Equal(4, reply.Data[0] & 7);
            Assert.InRange(sec - 2208988800u, 1_800_000_000u, 1_800_000_000u + (uint)t + 1);
            Assert.Equal(3, s.HttpRequests);
            Assert.Equal(1, s.NtpRequests);
        }
    }
}
