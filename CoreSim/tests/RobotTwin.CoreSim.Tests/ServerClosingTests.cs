using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Industrial;
using RobotTwin.CoreSim.Industrial.OpcUa;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [baglanti-kopar] A server closed at the very moment a client comes in: the connection was disposed under the thread that had just begun to serve
    /// it, and the exception there took the whole program with it (here: the test run).
    /// </summary>
    public class ServerClosingTests
    {
        private static IDisposable Open(string kind, out int port)
        {
            if (kind == "modbus")
            {
                var m = new ModbusTcpServer(IPAddress.Loopback, 0);
                m.Start();
                port = m.Port;
                return m;
            }

            if (kind == "opcua")
            {
                var u = new UaServer(new UaAddressSpace("urn:t"), IPAddress.Loopback, 0);
                u.Start();
                port = u.Port;
                return u;
            }

            var a = new ApiServer(new ApiSession());
            a.Start(0);
            port = a.Port;
            return a;
        }

        /// <summary>
        /// [port-israfi] Gone with a reset: its socket itself, as TcpClient.Close says goodbye first whatever its LingerState. Each goodbye leaves a port waiting
        /// for two minutes; three thousand a run, and a few runs at once took all of the computer's sixteen thousand.
        /// </summary>
        private static void Reset(TcpClient client)
        {
            client.Client.LingerState = new LingerOption(true, 0);
            client.Client.Dispose();
        }

        [Theory]
        [InlineData("modbus", 1500)]
        [InlineData("opcua", 1500)]
        [InlineData("api", 300)]
        public void AServerClosesWhileAClientComesIn(string kind, int times)
        {
            var random = new Random(1);
            for (int k = 0; k < times; k++)
            {
                var server = Open(kind, out int port);
                using var client = new TcpClient();
                client.Connect(IPAddress.Loopback, port);
                if (k % 3 == 0) Reset(client);
                for (int i = random.Next(4000); i > 0; i--) Thread.SpinWait(1);
                server.Dispose();
                if (k % 3 != 0) Reset(client);
            }

            Thread.Sleep(100);   // the last threads: an exception on one of them ends the run
        }

        /// <summary>
        /// In at its door, however long the queue: a server gives each connection a thread, a tenth of a second where every core is taken, and one whose queue is
        /// full turns the next away. One that has ended turns all of them away.
        /// </summary>
        private static TcpClient Come(int port)
        {
            for (int tries = 1; ; tries++)
            {
                var client = new TcpClient();
                try
                {
                    client.Connect(IPAddress.Loopback, port);
                    return client;
                }
                catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused && tries < 60)
                {
                    client.Dispose();
                    Thread.Sleep(50);
                }
            }
        }

        /// <summary>Clients that come and go with a reset, many at once: the next one is still answered.</summary>
        [Fact]
        public void ClientsThatGoAsTheyComeEndNoServer()
        {
            using var server = new ModbusTcpServer(IPAddress.Loopback, 0);
            var image = new ModbusImage();
            server.Units[1] = image;
            server.Start();
            for (int round = 0; round < 20; round++)
            {
                var gone = new List<TcpClient>();
                for (int k = 0; k < 20; k++)
                {
                    var c = Come(server.Port);
                    gone.Add(c);
                }

                foreach (var c in gone) Reset(c);
            }

            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (server.Clients > 0 && watch.Elapsed.TotalSeconds < 120) Thread.Sleep(5);
            Assert.Equal(0, server.Clients);
            using var last = Come(server.Port);
            last.ReceiveTimeout = 120000;
            var stream = last.GetStream();
            stream.Write(new byte[] { 0, 7, 0, 0, 0, 6, 1, 3, 0, 0, 0, 1 }, 0, 12);   // read one holding register
            Assert.Equal((0, 7), (stream.ReadByte(), stream.ReadByte()));
            Assert.Null(server.Error);
        }
    }
}
