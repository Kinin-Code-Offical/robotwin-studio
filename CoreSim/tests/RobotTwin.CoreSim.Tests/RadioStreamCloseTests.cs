using System.Text;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Radio;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[kapanan-baglanti] A connection's end arrives after what was sent before it, as TCP's FIN does.</summary>
    public class RadioStreamCloseTests
    {
        private static (RadioMedium M, Esp32RadioNode A, Esp32RadioNode B, double T) Joined()
        {
            var m = new RadioMedium();
            var a = m.Add(new Esp32RadioNode("a", "a", WorldRadio.MacFor("a", new byte[] { 0x24, 0x0A, 0xC4 })));
            var b = m.Add(new Esp32RadioNode("b", "b", WorldRadio.MacFor("b", new byte[] { 0x24, 0x0A, 0xC4 })));
            b.Position = () => new Vec3(1.5, 0, 0);
            double t = 0;
            foreach (var n in new[] { a, b })
            {
                m.WifiMode(n, 1);
                m.WifiBegin(n, "ev", "12345678", t);
            }

            while (m.WifiStatus(a, t).Status != 3 || m.WifiStatus(b, t).Status != 3)
            {
                t += 0.01;
                Assert.True(t < 10, "ağa bağlanılamadı");
            }

            return (m, a, b, t);
        }

        [Fact]
        public void WhatWasSentBeforeTheCloseIsStillRead()
        {
            var (m, server, client, t) = Joined();
            m.StreamListen(server, 80, true);
            int id = m.StreamConnect(client, server.StaIp, 80, t);
            Assert.True(id > 0);
            Assert.Equal(id, m.StreamAccept(server, 80).Id);
            byte[] reply = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\n\r\n5=ac");
            Assert.Equal(reply.Length, m.StreamSend(server, id, reply, t));
            m.StreamClose(server, id);

            var into = new byte[64];
            Assert.Equal(0, m.StreamReceive(client, id, into, t));       // on its way: neither here nor lost
            Assert.True(m.StreamState(client, id, t).Connected);
            int got = 0;
            for (int i = 0; i < 1000 && got == 0; i++) got = m.StreamReceive(client, id, into, t += 1e-3);
            Assert.Equal("HTTP/1.1 200 OK\r\n\r\n5=ac", Encoding.ASCII.GetString(into, 0, got));
            Assert.Equal(-1, m.StreamReceive(client, id, into, t));
            Assert.False(m.StreamState(client, id, t).Connected);
            Assert.Equal(-1, m.StreamSend(client, id, reply, t));
        }

        [Fact]
        public void AMessageLeftByAClientThatWentIsStillTaken()
        {
            var (m, server, client, t) = Joined();
            m.StreamListen(server, 80, true);
            int id = m.StreamConnect(client, server.StaIp, 80, t);
            m.StreamSend(client, id, Encoding.ASCII.GetBytes("olay"), t);
            m.StreamClose(client, id);
            t += 0.1;
            Assert.Equal(id, m.StreamAccept(server, 80).Id);
            var into = new byte[64];
            Assert.Equal(4, m.StreamReceive(server, id, into, t));
            Assert.Equal(-1, m.StreamReceive(server, id, into, t));
            Assert.Equal(0, m.StreamAccept(server, 80).Id);
        }
    }
}
