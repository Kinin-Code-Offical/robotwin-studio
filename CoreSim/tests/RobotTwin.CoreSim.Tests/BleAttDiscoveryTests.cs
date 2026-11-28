using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Firmware.Xtensa;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Radio;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ble] A host stack whose GATT server the emulator does not watch being built (NimBLE): the controller finds the table
    /// over ATT when a client connects, as a client would, and the client's lookup waits for it. Here the test is the host:
    /// it answers the controller's ATT requests from a small server (one service, a readable, writable, notifying
    /// characteristic with its CCCD).
    /// </summary>
    public class BleAttDiscoveryTests
    {
        private const string Svc = "4fafc201-1fb5-459e-8fcc-c5c9c331914b", Chr = "beb5483e-36e1-4688-b7f5-ea07361b26a8";

        private static byte[] Uuid(string s) => Esp32HciController.UuidBytes(s);

        /// <summary>The firmware's server as NimBLE lays it out: 1 service (to 4), 2 declaration, 3 value, 4 CCCD.</summary>
        private static byte[] Answer(byte[] q, List<string> asked)
        {
            int H(int at) => q[at] | q[at + 1] << 8;
            byte[] Error(int handle) => new byte[] { 0x01, q[0], (byte)handle, (byte)(handle >> 8), 0x0A };
            asked.Add(q[0].ToString("X2"));
            switch (q[0])
            {
                case 0x02: return new byte[] { 0x03, 247, 0 };
                case 0x10:
                    return H(1) > 1 ? Error(H(1)) : new byte[] { 0x11, 20, 1, 0, 4, 0 }.Concat(Uuid(Svc)).ToArray();
                case 0x08:
                    return H(1) > 2 ? Error(H(1)) : new byte[] { 0x09, 21, 2, 0, 0x1A, 3, 0 }.Concat(Uuid(Chr)).ToArray();
                case 0x04:
                    return H(1) == 4 ? new byte[] { 0x05, 1, 4, 0, 0x02, 0x29 } : Error(H(1));
                case 0x0A:
                    return H(1) == 3 ? new byte[] { 0x0B }.Concat(Encoding.ASCII.GetBytes("merhaba")).ToArray() : Error(H(1));
                case 0x12: return new byte[] { 0x13 };
                default: return Error(0);
            }
        }

        private static byte[] Acl(int handle, byte[] att)
        {
            int length = att.Length + 4;
            return new byte[] { 0x02, (byte)handle, (byte)(handle >> 8 | 0x20), (byte)length, (byte)(length >> 8), (byte)att.Length, (byte)(att.Length >> 8), 4, 0 }
                .Concat(att).ToArray();
        }

        [Fact]
        public void TheControllerFindsAServerTableOverAttAndTheClientWaitsForIt()
        {
            var m = new RadioMedium();
            var serverNode = m.Add(new Esp32RadioNode("s", "s", WorldRadio.MacFor("s", new byte[] { 0x24, 0x0A, 0xC4 })));
            var clientNode = m.Add(new Esp32RadioNode("c", "c", WorldRadio.MacFor("c", new byte[] { 0x24, 0x0A, 0xC4 })));
            clientNode.Position = () => new Vec3(1.5, 0, 0);
            var hci = new Esp32HciController(new MediumWifiNetwork(m, serverNode));

            // the host advertises (connectable), its table never watched being built
            hci.FromHost(new byte[] { 0x01, 0x0A, 0x20, 0x01, 0x01 }, 0.0);
            Assert.True(serverNode.BleTableOverAtt);
            int connection = m.BleConnect(clientNode, serverNode.BluetoothMac, 0.0);
            Assert.True(connection > 0);
            Assert.Equal(-2, m.BleFindCharacteristic(connection, Svc, Chr).Handle);   // still being found: the client waits

            var asked = new List<string>();
            int link = -1;
            for (double t = 0.001; t < 0.5; t += 0.001)
            {
                hci.Service(t);
                while (hci.TakeForHost(t, out var p))
                {
                    if (p[0] == 0x04 && p[1] == 0x3E && p[3] == 0x01) link = p[5] | p[6] << 8;   // LE Connection Complete
                    if (p[0] != 0x02 || p.Length < 10 || (p[7] | p[8] << 8) != 4) continue;
                    hci.FromHost(Acl(link, Answer(p.Skip(9).ToArray(), asked)), t);
                }
            }

            Assert.True(link > 0);
            Assert.Equal(new[] { "02", "10", "10", "08", "08", "04" }, asked.Take(6).ToArray());   // MTU, services, characteristics, CCCD
            Assert.False(m.BleServerDiscovering(connection));
            Assert.False(serverNode.BleTableOverAtt);
            var (handle, props) = m.BleFindCharacteristic(connection, Svc, Chr);
            Assert.True(handle >= 0);
            Assert.Equal(1u | 2u | 4u, props & 7u);   // read, write, notify
            Assert.Contains("0A", asked);   // the controller read the value as the app answers it
            Assert.Equal("merhaba", Encoding.ASCII.GetString(m.BleRead(connection, handle) ?? Array.Empty<byte>()));
        }
    }
}
