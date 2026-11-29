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
    /// [bt-classic] The emulated controller's BR/EDR side with the test as the host (a master): it inquires, pages, pairs,
    /// queries SDP and opens RFCOMM to a serial slave on the world's radio, frame by frame. The RFCOMM frames are checked
    /// against TS 07.10's as they appear on the air (their FCS included).
    /// </summary>
    public class BtClassicControllerTests
    {
        private static readonly byte[] Espressif = { 0x24, 0x0A, 0xC4 };

        internal sealed class Host
        {
            public readonly Esp32HciController Hci;
            public readonly List<byte[]> In = new List<byte[]>();
            public double T;

            public Host(Esp32HciController hci) => Hci = hci;

            public void Cmd(ushort op, params byte[] p) =>
                Hci.FromHost(new byte[] { 1, (byte)op, (byte)(op >> 8), (byte)p.Length }.Concat(p).ToArray(), T);

            public void Acl(int handle, int cid, params byte[] payload)
            {
                int length = payload.Length + 4;
                Hci.FromHost(new byte[] { 2, (byte)handle, (byte)(handle >> 8 | 0x20), (byte)length, (byte)(length >> 8), (byte)payload.Length, (byte)(payload.Length >> 8), (byte)cid, (byte)(cid >> 8) }
                    .Concat(payload).ToArray(), T);
            }

            /// <summary>What else moves with time (the medium's own housekeeping), called each step.</summary>
            public Action<double>? Tick;

            public void Run(double seconds)
            {
                for (double end = T + seconds; T < end; T += 0.0005)
                {
                    Tick?.Invoke(T);
                    Hci.Service(T);
                    while (Hci.TakeForHost(T, out var p)) In.Add(p);
                }
            }

            /// <summary>The first event with this code (its parameters), taken.</summary>
            public byte[] Event(byte code)
            {
                var e = In.FirstOrDefault(p => p[0] == 4 && p[1] == code);
                Assert.True(e != null, $"event 0x{code:X2} expected; got {string.Join(" | ", In.Select(p => BitConverter.ToString(p.Take(8).ToArray())))}");
                In.Remove(e!);
                return e!.Skip(3).ToArray();
            }

            public bool Has(byte code) => In.Any(p => p[0] == 4 && p[1] == code);

            /// <summary>The L2CAP frames to the host on this CID (their payloads), taken.</summary>
            public List<byte[]> Frames(int cid)
            {
                var got = In.Where(p => p[0] == 2 && (p[7] | p[8] << 8) == cid).ToList();
                foreach (var p in got) In.Remove(p);
                return got.Select(p => p.Skip(9).Take(p[5] | p[6] << 8).ToArray()).ToList();
            }
        }

        internal static byte[] Bd(byte[] msbFirst) => msbFirst.Reverse().ToArray();

        private static byte Fcs(params byte[] b)
        {
            byte f = 0xFF;
            foreach (byte x in b)
            {
                int r = f ^ x;
                for (int k = 0; k < 8; k++) r = (r & 1) != 0 ? (r >> 1) ^ 0xE0 : r >> 1;
                f = (byte)r;
            }

            return (byte)(0xFF - f);
        }

        private static (RadioMedium M, Esp32RadioNode Board, Esp32RadioNode Peer, Host H) World(string pin = "")
        {
            var m = new RadioMedium();
            var board = m.Add(new Esp32RadioNode("b", "b", WorldRadio.MacFor("b", Espressif)));
            var peer = m.Add(new Esp32RadioNode("p", "p", WorldRadio.MacFor("p", Espressif)));
            peer.Position = () => new Vec3(1.5, 0, 0);
            peer.SppPin = pin;
            m.SppBegin(peer, false, pin.Length > 0 ? "Modul" : "Peer", 0);
            var h = new Host(new Esp32HciController(new MediumWifiNetwork(m, board)));
            h.Cmd(0x0C45, 2);   // extended inquiry results
            h.Cmd(0x0C56, 1);   // Secure Simple Pairing on
            return (m, board, peer, h);
        }

        internal static int Connect(Host h, Esp32RadioNode peer)
        {
            h.Cmd(0x0405, Bd(peer.BluetoothMac).Concat(new byte[] { 0x18, 0xCC, 1, 0, 0, 0, 1 }).ToArray());
            h.Run(0.2);
            var cc = h.Event(0x03);
            Assert.Equal(0, cc[0]);
            Assert.Equal(Bd(peer.BluetoothMac), cc.Skip(3).Take(6).ToArray());
            return cc[1] | cc[2] << 8;
        }

        /// <summary>An L2CAP channel to the peer's PSM from the host's CID: connection, both configurations; the peer's CID.</summary>
        internal static int Channel(Host h, int handle, int psm, int ours, int mtu = 672)
        {
            h.Acl(handle, 1, 0x02, 0x10, 4, 0, (byte)psm, 0, (byte)ours, 0);
            h.Run(0.01);
            var sig = h.Frames(1);
            var response = sig.First(f => f[0] == 0x03);
            Assert.Equal(new byte[] { (byte)ours, 0, 0, 0, 0, 0 }, response.Skip(6).Take(6).ToArray());   // to our CID, success
            int theirs = response[4] | response[5] << 8;
            var request = sig.First(f => f[0] == 0x04);
            Assert.Equal(ours, request[4] | request[5] << 8);
            h.Acl(handle, 1, 0x04, 0x11, 8, 0, (byte)theirs, (byte)(theirs >> 8), 0, 0, 0x01, 2, (byte)mtu, (byte)(mtu >> 8));   // ours: the MTU we take
            h.Acl(handle, 1, 0x05, request[1], 6, 0, (byte)theirs, (byte)(theirs >> 8), 0, 0, 0, 0);          // theirs taken
            h.Run(0.01);
            Assert.Contains(h.Frames(1), f => f[0] == 0x05 && (f[4] | f[5] << 8) == ours && f[8] == 0);
            return theirs;
        }

        /// <summary>
        /// A master's whole way to a BluetoothSerial-like slave: the inquiry finds it with its name and the serial port's
        /// class in EIR; the page reaches it; Secure Simple Pairing runs as Just Works (its side has no input or output);
        /// its SDP record names RFCOMM channel 1; RFCOMM opens with TS 07.10's frames (UA 03 73 01 D7 …), PN with credits,
        /// and the serial port carries bytes both ways over the medium.
        /// </summary>
        [Fact]
        public void AMasterFindsPairsAndOpensTheSerialPortOfAnSspSlave()
        {
            var (m, _, peer, h) = World();
            h.Cmd(0x0401, 0x33, 0x8B, 0x9E, 2, 0);   // Inquiry: GIAC, 2.56 s
            h.Run(1.3);
            var result = h.Event(0x2F);
            Assert.Equal(Bd(peer.BluetoothMac), result.Skip(1).Take(6).ToArray());
            var eir = result.Skip(15).ToArray();
            Assert.Equal(new byte[] { 5, 0x09 }.Concat(Encoding.ASCII.GetBytes("Peer")).Concat(new byte[] { 3, 0x03, 0x01, 0x11 }).ToArray(), eir.Take(10).ToArray());
            Assert.False(h.Has(0x01));
            h.Run(1.3);
            Assert.Equal(new byte[] { 0 }, h.Event(0x01));   // Inquiry Complete after its length

            int handle = Connect(h, peer);

            // pairing: no key → IO capabilities (the peer: no input, no output) → Just Works, confirmed → an unauthenticated key
            h.Cmd(0x0411, (byte)handle, (byte)(handle >> 8));
            h.Run(0.01);
            Assert.Equal(Bd(peer.BluetoothMac), h.Event(0x17));
            h.Cmd(0x040C, Bd(peer.BluetoothMac));
            h.Run(0.01);
            Assert.Equal(Bd(peer.BluetoothMac), h.Event(0x31));
            h.Cmd(0x042B, Bd(peer.BluetoothMac).Concat(new byte[] { 1, 0, 0 }).ToArray());
            h.Run(0.01);
            Assert.Equal(new byte[] { 3, 0, 4 }, h.Event(0x32).Skip(6).ToArray());
            Assert.Equal(Bd(peer.BluetoothMac), h.Event(0x33).Take(6).ToArray());
            h.Cmd(0x042C, Bd(peer.BluetoothMac));
            h.Run(0.01);
            Assert.Equal(0, h.Event(0x36)[0]);
            Assert.Equal(4, h.Event(0x18)[22]);   // the key's type
            Assert.Equal(new byte[] { 0, (byte)handle, (byte)(handle >> 8) }, h.Event(0x06));
            h.Cmd(0x0413, (byte)handle, (byte)(handle >> 8), 1);
            h.Run(0.01);
            Assert.Equal(new byte[] { 0, (byte)handle, (byte)(handle >> 8), 1 }, h.Event(0x08));

            // SDP: the serial port's record, its protocol list naming RFCOMM channel 1
            int sdp = Channel(h, handle, 1, 0x40);
            h.Acl(handle, sdp, 0x06, 0, 1, 0, 15, 0x35, 3, 0x19, 0x11, 0x01, 0x01, 0x00, 0x35, 5, 0x0A, 0, 0, 0xFF, 0xFF, 0);
            h.Run(0.01);
            var answer = h.Frames(0x40).Single();
            Assert.Equal(0x07, answer[0]);
            var text = BitConverter.ToString(answer);
            Assert.Contains("35-03-19-01-00-35-05-19-00-03-08-01", text);   // L2CAP, then RFCOMM on channel 1
            Assert.Contains(BitConverter.ToString(Encoding.ASCII.GetBytes("ESP32SPP")), text);
            Assert.Equal(0, answer[answer.Length - 1]);   // no continuation

            // RFCOMM: the multiplexer, PN with credit-based flow control, the serial port's DLCI 2, modem status
            int rf = Channel(h, handle, 3, 0x41, 1013);   // room for 990-octet frames
            h.Acl(handle, rf, 0x03, 0x3F, 0x01, 0x1C);   // SABM 0 from the initiator
            h.Run(0.01);
            Assert.Equal(new byte[] { 0x03, 0x73, 0x01, 0xD7 }, h.Frames(0x41).Single());   // UA from the responder
            h.Acl(handle, rf, 0x03, 0xEF, 0x15, 0x83, 0x11, 0x02, 0xF0, 0x07, 0x00, 0xDE, 0x03, 0x00, 0x07, 0x70);   // PN: DLCI 2, CL 0xF, 990, 7 credits
            h.Run(0.01);
            var pn = h.Frames(0x41).Single();
            Assert.Equal(new byte[] { 0x01, 0xEF, 0x15, 0x81, 0x11, 0x02, 0xE0, 0x07, 0x00, 0xDE, 0x03, 0x00, 0x07, 0xAA }, pn);
            h.Acl(handle, rf, 0x0B, 0x3F, 0x01, 0x59);   // SABM 2
            h.Run(0.01);
            var opened = h.Frames(0x41);
            Assert.Equal(new byte[] { 0x0B, 0x73, 0x01, 0x92 }, opened[0]);   // UA 2: the slave's serial port took it
            Assert.Equal(new byte[] { 0x01, 0xEF, 0x09, 0xE3, 0x05, 0x0B, 0x8D, 0xAA }, opened[1]);   // its MSC
            var ev = m.SppPoll(peer, h.T);
            Assert.NotNull(ev);
            Assert.Equal(SppEvent.Opened, ev!.Kind);
            h.Acl(handle, rf, 0x03, 0xEF, 0x09, 0xE3, 0x05, 0x0B, 0x8D, 0x70);   // the host's MSC
            h.Run(0.01);
            Assert.Equal(new byte[] { 0x01, 0xEF, 0x09, 0xE1, 0x05, 0x0B, 0x8D, 0xAA }, h.Frames(0x41).Single());   // answered

            // bytes both ways: the host's UIH (with credits for the peer) reaches the slave; its answer comes back in a UIH
            var hello = Encoding.ASCII.GetBytes("merhaba");
            h.Acl(handle, rf, new byte[] { 0x0B, 0xFF, (byte)(hello.Length << 1 | 1), 0x05 }.Concat(hello).Concat(new[] { Fcs(0x0B, 0xFF) }).ToArray());
            h.Run(0.03);
            Assert.Equal("merhaba", Encoding.ASCII.GetString(m.SppRead(peer, ev.Connection, 100, h.T)!));
            m.SppWrite(peer, ev.Connection, Encoding.ASCII.GetBytes("MERHABA"), h.T);
            h.Run(0.03);
            var back = h.Frames(0x41).Single();
            Assert.Equal(0x09, back[0]);   // DLCI 2, a command from the responder
            Assert.Equal("MERHABA", Encoding.ASCII.GetString(back, back.Length - 8, 7));
            Assert.Equal(Fcs(back[0], back[1]), back[back.Length - 1]);

            // the host closes the serial port: UA, and the slave's link closes
            h.Acl(handle, rf, 0x0B, 0x53, 0x01, Fcs(0x0B, 0x53, 0x01));
            h.Run(0.01);
            Assert.Equal(new byte[] { 0x0B, 0x73, 0x01, 0x92 }, h.Frames(0x41).Single());
            Assert.Equal(SppEvent.Closed, m.SppPoll(peer, h.T)!.Kind);
        }

        /// <summary>
        /// A module that pairs the legacy way (an HC-05 with its PIN): no EIR (the inquiry result carries the signal, the
        /// name comes by a remote name request), the PIN asked for; a wrong one fails the authentication, the right one
        /// gives a combination key.
        /// </summary>
        [Fact]
        public void ALegacyModuleIsNamedOnRequestAndPairsOnlyWithItsPin()
        {
            var (_, _, peer, h) = World("1234");
            h.Cmd(0x0401, 0x33, 0x8B, 0x9E, 1, 0);
            h.Run(1.3);
            Assert.False(h.Has(0x2F));
            var result = h.Event(0x22);   // Inquiry Result with RSSI
            Assert.Equal(Bd(peer.BluetoothMac), result.Skip(1).Take(6).ToArray());
            h.Cmd(0x0419, Bd(peer.BluetoothMac).Concat(new byte[] { 1, 0, 0, 0 }).ToArray());
            h.Run(0.2);
            var name = h.Event(0x07);
            Assert.Equal(0, name[0]);
            Assert.Equal("Modul", Encoding.ASCII.GetString(name, 7, 5));

            int handle = Connect(h, peer);
            void Pair(string pin)
            {
                h.Cmd(0x0411, (byte)handle, (byte)(handle >> 8));
                h.Run(0.01);
                h.Event(0x17);
                h.Cmd(0x040C, Bd(peer.BluetoothMac));
                h.Run(0.01);
                Assert.Equal(Bd(peer.BluetoothMac), h.Event(0x16));   // PIN Code Request: no SSP on its side
                h.Cmd(0x040D, Bd(peer.BluetoothMac).Concat(new[] { (byte)pin.Length }).Concat(Encoding.ASCII.GetBytes(pin)).Concat(new byte[16 - pin.Length]).ToArray());
                h.Run(0.01);
            }

            Pair("0000");
            Assert.False(h.Has(0x18));
            Assert.Equal(new byte[] { 0x05, (byte)handle, (byte)(handle >> 8) }, h.Event(0x06));   // authentication failure
            Pair("1234");
            Assert.Equal(0, h.Event(0x18)[22]);   // a combination key
            Assert.Equal(new byte[] { 0, (byte)handle, (byte)(handle >> 8) }, h.Event(0x06));
        }

        /// <summary>
        /// A PIN request the host never answers (Bluedroid's, when a BluetoothSerial sketch set no PIN): after LMP's
        /// response timeout (30 s) the authentication fails and the module detaches.
        /// </summary>
        [Fact]
        public void AnUnansweredPinRequestTimesOutAndTheLinkDrops()
        {
            var (_, _, peer, h) = World("1234");
            int handle = Connect(h, peer);
            h.Cmd(0x0411, (byte)handle, (byte)(handle >> 8));
            h.Run(0.01);
            h.Event(0x17);
            h.Cmd(0x040C, Bd(peer.BluetoothMac));
            h.Run(0.01);
            h.Event(0x16);
            h.Run(29.9);
            Assert.False(h.Has(0x06));
            h.Run(0.2);
            Assert.Equal(new byte[] { 0x22, (byte)handle, (byte)(handle >> 8) }, h.Event(0x06));
            Assert.Equal(new byte[] { 0, (byte)handle, (byte)(handle >> 8), 0x22 }, h.Event(0x05));
        }

        /// <summary>A page to an address nobody answers times out after the host's page timeout.</summary>
        [Fact]
        public void APageToNobodyTimesOut()
        {
            var (_, _, _, h) = World();
            h.Cmd(0x0C18, 0x00, 0x08);   // Write Page Timeout: 2048 slots, 1.28 s
            h.Cmd(0x0405, new byte[] { 1, 2, 3, 4, 5, 6, 0x18, 0xCC, 1, 0, 0, 0, 1 });
            h.Run(1.2);
            Assert.False(h.Has(0x03));
            h.Run(0.2);
            Assert.Equal(0x04, h.Event(0x03)[0]);   // page timeout
        }
    }
}
