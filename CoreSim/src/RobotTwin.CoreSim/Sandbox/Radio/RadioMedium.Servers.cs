using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Sandbox.Radio
{
    /// <summary>
    /// [netsrv] The world's servers (<see cref="NetServer"/>) on the medium: a router's network (or the implicit home network)
    /// reaches them through its gateway, an ESP32's soft-AP does not (it has no uplink). The gateway answers DNS (UDP 53) for
    /// the servers' names; a stream to a server's address and port opens a session on it; a datagram to its port 123 gets
    /// the world's time.
    /// </summary>
    public sealed partial class RadioMedium
    {
        private readonly List<NetServer> _servers = new List<NetServer>();

        public IReadOnlyList<NetServer> Servers => _servers;

        public NetServer AddServer(NetServer s)
        {
            lock (_gate) _servers.Add(s);
            s.Say = (t, line) => Raise(t, s.Id, line.Under(s.Name + ": ", s.Name + ": "), EventCodes.RadioInfo);
            return s;
        }

        private static bool HasUplink(WifiNetwork net) => net.Implicit || net.Node is AccessPointNode;

        /// <summary>The address a name resolves to (a dotted address as it is), 0 when no server takes it.</summary>
        public uint ResolveName(string host)
        {
            if (string.IsNullOrWhiteSpace(host)) return 0;
            var parts = host.Trim().Split('.');
            if (parts.Length == 4 && parts.All(p => byte.TryParse(p, out _)))
                return Ip(byte.Parse(parts[0]), byte.Parse(parts[1]), byte.Parse(parts[2]), byte.Parse(parts[3]));
            lock (_gate) return _servers.FirstOrDefault(s => s.Resolves(host.Trim()))?.Ip ?? 0;
        }

        /// <summary>[netsrv] Fast mode's WiFi.hostByName: the gateway's DNS, when the board is on a network with an uplink.</summary>
        public uint DnsResolve(Esp32RadioNode e, string host)
        {
            WifiNetwork? net;
            lock (_gate) net = NetworkOf(e);
            return net != null && HasUplink(net) ? ResolveName(host) : 0;
        }

        /// <summary>A stream to a server: a session on it, or −3 when nothing listens on the port.</summary>
        private int ServerConnect(Esp32RadioNode e, WifiNetwork net, uint ip, ushort port, double t, bool plainTls = false)
        {
            var srv = _servers.FirstOrDefault(s => s.Ip == ip);
            if (srv == null || !HasUplink(net)) return -2;
            // [netsrv-tls] the fast mode's WiFiClientSecure has no TLS stack: it reaches the same service in plain
            ushort service = plainTls && srv.Tls ? port == 8883 ? (ushort)1883 : port == 443 ? (ushort)80 : port : port;
            var session = srv.Open(service, e.Name, t + srv.Latency);
            if (session == null) return -3;
            var c = new StreamConnection
            {
                Id = _nextConnection++, A = e, B = e, PortA = (ushort)(49152 + _nextConnection % 16000), PortB = port, Accepted = true,
                Server = srv, Session = session, LastT = t
            };
            _streams[c.Id] = c;
            return c.Id;
        }

        /// <summary>What a server session has to send goes out with its times; a session that ends closes once it is sent.</summary>
        private void ServerTick(StreamConnection c, double t)
        {
            if (c.Session == null) return;
            c.LastT = Math.Max(c.LastT, t);
            if (c.Open) c.Session.Poll(t);   // [netsrv-tls]
            while (c.Session.Outbox.Count > 0)
            {
                var (data, at) = c.Session.Outbox.Dequeue();
                double last = c.ToA.Count > 0 ? c.ToA.Last().ArriveAt : 0;
                c.ToA.Enqueue(new NetPacket { Data = data, ArriveAt = Math.Max(at, last) });
            }

            if (c.Session.Closing && double.IsNaN(c.ServerCloseAt)) c.ServerCloseAt = c.ToA.Count > 0 ? c.ToA.Last().ArriveAt : t;
            if (c.Open && !double.IsNaN(c.ServerCloseAt) && t >= c.ServerCloseAt) c.Open = false;
            if (!c.Open && !c.SessionEnded)
            {
                c.SessionEnded = true;
                c.Session.Closed(c.LastT);
            }
        }

        /// <summary>[netsrv-tls] The fast mode's secure client: a stream to a server's TLS port, the service in plain.</summary>
        public int StreamConnectSecure(Esp32RadioNode e, uint ip, ushort port, double t)
        {
            lock (_gate)
            {
                var net = NetworkOf(e);
                return net == null ? -2 : ServerConnect(e, net, ip, port, t, plainTls: true);
            }
        }

        /// <summary>The client's bytes reach the server one latency later.</summary>
        private int ServerSend(StreamConnection c, Esp32RadioNode e, byte[] data, double t)
        {
            var net = NetworkOf(e);
            if (net == null || !HasUplink(net) || !c.Open)
            {
                c.Open = false;
                ServerTick(c, t);
                return -1;
            }

            e.Stats.Sent(t, data.Length);
            Emit(e, RadioTech.WiFi, t, 0.05);
            c.Session!.Receive((byte[])data.Clone(), t + c.Server!.Latency);
            ServerTick(c, t);
            return data.Length;
        }

        /// <summary>DNS at the gateway, NTP at a server: true when the datagram was one of theirs.</summary>
        private bool ServerDatagram(Esp32RadioNode e, WifiNetwork net, uint src, uint dstIp, ushort dstPort, ushort srcPort, byte[] data, double t)
        {
            if (!HasUplink(net)) return false;
            byte[]? reply = null;
            uint from = dstIp;
            double latency = 0.005;
            if (dstIp == net.Gateway && dstPort == 53)
            {
                reply = NetServer.DnsReply(data, host => _servers.FirstOrDefault(s => s.Resolves(host))?.Ip ?? 0);
            }
            else if (dstPort == 123 && _servers.FirstOrDefault(s => s.Ip == dstIp) is { } srv)
            {
                latency = 2 * srv.Latency;
                reply = srv.NtpReply(data, t + srv.Latency);
            }
            else return false;

            e.Stats.Sent(t, data.Length);
            Emit(e, RadioTech.WiFi, t, 0.05);
            if (reply != null && e.Udp.TryGetValue(srcPort, out var q))
                q.Enqueue(new NetPacket { SrcIp = from, SrcPort = dstPort, DstIp = src, DstPort = srcPort, Data = reply, ArriveAt = t + latency });
            return true;
        }
    }
}
