using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace RobotTwin.CoreSim.Sandbox.Radio
{
    /// <summary>[netsrv] One client's connection to a world server: bytes in, bytes out (queued with the time they leave).</summary>
    public interface INetSession
    {
        /// <summary>Takes what the client sent at <paramref name="t"/>; answers go to <see cref="Outbox"/>.</summary>
        void Receive(byte[] data, double t);

        Queue<(byte[] Data, double At)> Outbox { get; }

        /// <summary>The server ends the connection once its outbox is sent.</summary>
        bool Closing { get; }

        void Closed(double t);

        /// <summary>[netsrv-tls] A chance to send what came up on its own (a TLS session encrypts its session's publishes).</summary>
        void Poll(double t);
    }

    /// <summary>
    /// [netsrv] A server in the world's "internet", behind the routers: MQTT 3.1.1 broker (1883), HTTP/1.1 server (80), NTP
    /// (123, the world's clock) at its address; the gateway's DNS resolves its name (or, as the internet would, any name)
    /// to it. ESP32s reach it in either mode, through the medium's streams and datagrams.
    /// </summary>
    public sealed class NetServer
    {
        public NetServer(string id, string name, uint ip)
        {
            Id = id;
            Name = name;
            Ip = ip;
            Broker = new MqttBroker(this);
        }

        public string Id { get; }

        public string Name { get; }

        public uint Ip { get; }

        /// <summary>The names the DNS gives its address for; with <see cref="AnyName"/>, every name does.</summary>
        public List<string> Hostnames { get; } = new List<string>();

        public bool AnyName { get; set; } = true;

        public bool Mqtt { get; set; } = true;

        public bool Http { get; set; } = true;

        public bool Ntp { get; set; } = true;

        /// <summary>[netsrv-tls] MQTT over TLS on 8883 and HTTPS on 443, with a self-signed certificate.</summary>
        public bool Tls { get; set; } = true;

        /// <summary>[netsrv-tls] The server's certificate as PEM, for a sketch's setCACert().</summary>
        public string CertificatePem => TlsSession.CertificatePem(CertificateName, Identity);

        /// <summary>
        /// [netsrv-tls] The server's identity, its certificate and private key as base64 PKCS#12, as its world keeps it (the
        /// object's <see cref="IdentityKey"/> parameter); null: a certificate made for this session only.
        /// </summary>
        public string? Identity { get; set; }

        public const string IdentityKey = "tls_identity";

        /// <summary>[netsrv-tls] A new identity for a server named <paramref name="hostname"/> (see <see cref="Identity"/>).</summary>
        public static string NewIdentity(string hostname) => TlsSession.NewIdentity(hostname);

        /// <summary>[netsrv-tls] The DNS name an identity was made for (null when it does not read).</summary>
        public static string? IdentityName(string identity) => TlsSession.IdentityName(identity);

        /// <summary>[netsrv-tls] The certificate a server named <paramref name="hostname"/> presents, as PEM.</summary>
        public static string CertificateFor(string hostname, string? identity = null) => TlsSession.CertificatePem(hostname, identity);

        internal string CertificateName => Hostnames.Count > 0 ? Hostnames[0] : "sunucu.robotwin";

        /// <summary>The answer to a GET of a path nothing was posted to.</summary>
        public string HttpBody { get; set; } = "Merhaba RobotWin";

        /// <summary>The Unix time the world's clock started at (NTP and /time give it plus the world's time).</summary>
        public double EpochAtStart { get; set; }

        /// <summary>One-way latency to the server (s): the internet behind the router.</summary>
        public double Latency { get; set; } = 0.01;

        public MqttBroker Broker { get; }

        /// <summary>The last HTTP posts, by path.</summary>
        public Dictionary<string, string> Posted { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>What happened on it, newest last (the last 200 lines): connections, publishes, requests.</summary>
        public List<string> Log { get; } = new List<string>();

        /// <summary>[api-dil] The same lines in English, as the API gives them.</summary>
        private readonly List<string> _logEnglish = new List<string>();

        /// <summary>[netsrv] Connections and disconnections go to the world's events too (the medium's event list).</summary>
        internal Action<double, Told>? Say;

        private readonly object _logGate = new object();

        /// <summary>HTTP requests and NTP requests answered since the start.</summary>
        public long HttpRequests { get; internal set; }

        public long NtpRequests { get; private set; }

        internal void Note(double t, Told said, bool raise = false)
        {
            lock (_logGate)
            {
                Log.Add(string.Format(CultureInfo.InvariantCulture, "[{0:0.000} s] {1}", t, said.Turkish));
                _logEnglish.Add(string.Format(CultureInfo.InvariantCulture, "[{0:0.000} s] {1}", t, said.English));
                if (Log.Count > 200) Log.RemoveAt(0);
                if (_logEnglish.Count > 200) _logEnglish.RemoveAt(0);
            }

            if (raise) Say?.Invoke(t, said);
        }

        /// <summary>The last <paramref name="count"/> log lines, copied (the simulation writes the log on its own thread).</summary>
        public IReadOnlyList<string> LogTail(int count, bool english = false)
        {
            var log = english ? _logEnglish : Log;
            lock (_logGate) return log.Skip(Math.Max(0, log.Count - count)).ToList();
        }

        public bool Resolves(string host) =>
            AnyName || Hostnames.Any(h => string.Equals(h.TrimEnd('.'), host.TrimEnd('.'), StringComparison.OrdinalIgnoreCase));

        /// <summary>A new session for a connection to <paramref name="port"/>, or null when nothing listens there.</summary>
        public INetSession? Open(ushort port, string client, double t)
        {
            if (port == 1883 && Mqtt) return Broker.Open(client, t);
            if (port == 80 && Http) return new HttpSession(this, client);
            if (port == 8883 && Mqtt && Tls) return new TlsSession(Broker.Open(client, t), CertificateName, Latency, Identity);   // [netsrv-tls]
            if (port == 443 && Http && Tls) return new TlsSession(new HttpSession(this, client), CertificateName, Latency, Identity);
            return null;
        }

        /// <summary>An NTP (SNTP v4) server's reply to a 48-byte request: stratum 1, the world's clock.</summary>
        internal byte[]? NtpReply(byte[] request, double t)
        {
            if (!Ntp || request.Length < 48) return null;
            NtpRequests++;
            var r = new byte[48];
            r[0] = 0x24;   // no leap warning, version 4, mode 4 (server)
            r[1] = 1;      // stratum 1: a reference clock
            r[2] = request[2];
            r[3] = 0xEC;   // precision ≈ 2^-20 s
            Encoding.ASCII.GetBytes("RWLD").CopyTo(r, 12);
            double now = EpochAtStart + t;
            WriteStamp(r, 16, now);
            Array.Copy(request, 40, r, 24, 8);   // originate = the client's transmit time
            WriteStamp(r, 32, now);
            WriteStamp(r, 40, now);
            return r;
        }

        private static void WriteStamp(byte[] b, int at, double unix)
        {
            double ntp = unix + 2208988800.0;
            uint sec = (uint)Math.Floor(ntp);
            uint frac = (uint)((ntp - Math.Floor(ntp)) * 4294967296.0);
            b[at] = (byte)(sec >> 24); b[at + 1] = (byte)(sec >> 16); b[at + 2] = (byte)(sec >> 8); b[at + 3] = (byte)sec;
            b[at + 4] = (byte)(frac >> 24); b[at + 5] = (byte)(frac >> 16); b[at + 6] = (byte)(frac >> 8); b[at + 7] = (byte)frac;
        }

        /// <summary>
        /// A DNS (RFC 1035) server's answer: an A record for a name this server takes, NXDOMAIN otherwise (other record types:
        /// an empty answer). The query's id and question come back as they were.
        /// </summary>
        internal static byte[]? DnsReply(byte[] q, Func<string, uint> resolve)
        {
            if (q.Length < 17 || (q[2] & 0x80) != 0) return null;
            int qd = q[4] << 8 | q[5];
            if (qd < 1) return null;
            int i = 12;
            var labels = new List<string>();
            while (i < q.Length && q[i] != 0)
            {
                int len = q[i];
                if ((len & 0xC0) != 0 || i + 1 + len > q.Length) return null;
                labels.Add(Encoding.ASCII.GetString(q, i + 1, len));
                i += 1 + len;
            }

            i++;
            if (i + 4 > q.Length) return null;
            int qtype = q[i] << 8 | q[i + 1];
            int qend = i + 4;
            string name = string.Join(".", labels);
            uint ip = qtype == 1 ? resolve(name) : 0;
            var r = new List<byte>();
            r.AddRange(new[] { q[0], q[1] });
            bool known = resolve(name) != 0;
            r.Add((byte)(0x80 | (q[2] & 0x01)));   // a response, recursion desired as it was asked
            r.Add((byte)(known ? 0x80 : 0x83));    // recursion available; NXDOMAIN when the name is not known
            r.AddRange(new byte[] { 0, 1, 0, (byte)(ip != 0 ? 1 : 0), 0, 0, 0, 0 });
            for (int k = 12; k < qend; k++) r.Add(q[k]);
            if (ip != 0)
            {
                r.AddRange(new byte[] { 0xC0, 0x0C, 0, 1, 0, 1, 0, 0, 0, 60, 0, 4 });
                r.AddRange(new[] { (byte)ip, (byte)(ip >> 8), (byte)(ip >> 16), (byte)(ip >> 24) });   // the medium keeps addresses little-endian
            }

            return r.ToArray();
        }
    }

    /// <summary>
    /// [netsrv] An MQTT 3.1.1 broker: CONNECT, PUBLISH at QoS 0, 1 and 2, SUBSCRIBE / UNSUBSCRIBE with the + and #
    /// wildcards, retained messages, PINGREQ, DISCONNECT, and a client's will when it drops without one.
    /// </summary>
    public sealed class MqttBroker
    {
        private readonly NetServer _server;
        private readonly List<MqttSession> _sessions = new List<MqttSession>();

        internal MqttBroker(NetServer server) => _server = server;

        /// <summary>Retained messages by topic.</summary>
        public Dictionary<string, byte[]> Retained { get; } = new Dictionary<string, byte[]>(StringComparer.Ordinal);

        /// <summary>Messages published since the start.</summary>
        public long Published { get; private set; }

        /// <summary>The connected clients' ids (a copy made when one comes or goes, so another thread can read it).</summary>
        public IReadOnlyList<string> Clients { get; private set; } = Array.Empty<string>();

        public int RetainedCount { get; private set; }

        private void Refresh()
        {
            Clients = _sessions.Where(s => s.Connected).Select(s => s.ClientId).ToList();
            RetainedCount = Retained.Count;
        }

        internal INetSession Open(string client, double t)
        {
            var s = new MqttSession(this, client);
            _sessions.Add(s);
            return s;
        }

        internal void Gone(MqttSession s, double t, bool clean)
        {
            _sessions.Remove(s);
            Refresh();
            if (s.Connected) _server.Note(t, clean ? ($"MQTT: {s.ClientId} ayrıldı", $"MQTT: {s.ClientId} left") : ($"MQTT: {s.ClientId} bağlantısı koptu", $"MQTT: {s.ClientId} lost its connection"), raise: true);
            if (!clean && s.Will is { } will) Publish(will.Topic, will.Payload, will.Qos, will.Retain, t, null);
        }

        internal void Publish(string topic, byte[] payload, int qos, bool retain, double t, MqttSession? from)
        {
            Published++;
            if (retain)
            {
                if (payload.Length == 0) Retained.Remove(topic);
                else Retained[topic] = payload;
                RetainedCount = Retained.Count;
            }

            _server.Note(t, from != null ? ($"MQTT yayın {topic} = {Preview(payload)} ({from.ClientId})", $"MQTT publish {topic} = {Preview(payload)} ({from.ClientId})")
                : ($"MQTT yayın {topic} = {Preview(payload)} (vasiyet)", $"MQTT publish {topic} = {Preview(payload)} (last will)"));
            foreach (var s in _sessions.ToList())
            {
                int granted = -1;
                foreach (var (filter, q) in s.Subscriptions)
                    if (Matches(filter, topic)) granted = Math.Max(granted, q);
                if (granted < 0) continue;
                s.Deliver(topic, payload, Math.Min(qos, granted), false, t + _server.Latency);
            }
        }

        internal void Subscribed(MqttSession s, string filter, double t)
        {
            _server.Note(t, ($"MQTT: {s.ClientId} abone oldu {filter}", $"MQTT: {s.ClientId} subscribed to {filter}"));
            foreach (var kv in Retained)
                if (Matches(filter, kv.Key)) s.Deliver(kv.Key, kv.Value, 0, true, t + _server.Latency);
        }

        internal void Connected(MqttSession s, double t)
        {
            Refresh();
            _server.Note(t, ($"MQTT: {s.ClientId} bağlandı", $"MQTT: {s.ClientId} connected"), raise: true);
        }

        internal double Latency => _server.Latency;

        private static string Preview(byte[] p)
        {
            string s = Encoding.UTF8.GetString(p, 0, Math.Min(p.Length, 60));
            return p.Length > 60 ? s + "…" : s;
        }

        /// <summary>MQTT topic filters: + one level, # the rest; a $-topic is not matched by a wildcard in the first level.</summary>
        public static bool Matches(string filter, string topic)
        {
            if (topic.StartsWith("$", StringComparison.Ordinal) && (filter.StartsWith("+", StringComparison.Ordinal) || filter.StartsWith("#", StringComparison.Ordinal))) return false;
            var f = filter.Split('/');
            var tp = topic.Split('/');
            for (int i = 0; i < f.Length; i++)
            {
                if (f[i] == "#") return true;
                if (i >= tp.Length) return false;
                if (f[i] != "+" && f[i] != tp[i]) return false;
            }

            return f.Length == tp.Length;
        }
    }

    internal sealed class MqttSession : INetSession
    {
        private readonly MqttBroker _broker;
        private readonly List<byte> _in = new List<byte>();
        private ushort _nextId = 1;

        public MqttSession(MqttBroker broker, string client)
        {
            _broker = broker;
            ClientId = client;
        }

        public string ClientId { get; private set; }

        public bool Connected { get; private set; }

        public List<(string Filter, int Qos)> Subscriptions { get; } = new List<(string, int)>();

        public (string Topic, byte[] Payload, int Qos, bool Retain)? Will { get; private set; }

        public Queue<(byte[] Data, double At)> Outbox { get; } = new Queue<(byte[], double)>();

        public bool Closing { get; private set; }

        private bool _clean;

        public void Closed(double t) => _broker.Gone(this, t, _clean);

        public void Poll(double t)
        {
        }

        private void Send(double t, params byte[][] parts) => Outbox.Enqueue((parts.SelectMany(p => p).ToArray(), t + _broker.Latency));

        private static byte[] Length(int n)
        {
            var b = new List<byte>();
            do
            {
                byte d = (byte)(n % 128);
                n /= 128;
                if (n > 0) d |= 0x80;
                b.Add(d);
            }
            while (n > 0);
            return b.ToArray();
        }

        private static byte[] Str(string s)
        {
            var b = Encoding.UTF8.GetBytes(s);
            return new[] { (byte)(b.Length >> 8), (byte)b.Length }.Concat(b).ToArray();
        }

        internal void Deliver(string topic, byte[] payload, int qos, bool retained, double at)
        {
            if (!Connected) return;
            var body = new List<byte>(Str(topic));
            if (qos > 0)
            {
                ushort id = _nextId++;
                if (_nextId == 0) _nextId = 1;
                body.Add((byte)(id >> 8));
                body.Add((byte)id);
            }

            body.AddRange(payload);
            byte head = (byte)(0x30 | (qos << 1) | (retained ? 1 : 0));
            Outbox.Enqueue((new[] { head }.Concat(Length(body.Count)).Concat(body).ToArray(), at));
        }

        public void Receive(byte[] data, double t)
        {
            _in.AddRange(data);
            while (true)
            {
                // fixed header: type and flags, then the remaining length (1–4 bytes, 7 bits each)
                if (_in.Count < 2) return;
                int len = 0, mul = 1, k = 1;
                for (; k < Math.Min(_in.Count, 5); k++)
                {
                    len += (_in[k] & 0x7F) * mul;
                    mul *= 128;
                    if ((_in[k] & 0x80) == 0) break;
                }

                if (k >= _in.Count || (_in[k] & 0x80) != 0) return;
                int start = k + 1;
                if (_in.Count < start + len) return;
                byte head = _in[0];
                var p = _in.GetRange(start, len).ToArray();
                _in.RemoveRange(0, start + len);
                Packet(head, p, t);
                if (Closing) return;
            }
        }

        private static string ReadStr(byte[] p, ref int i)
        {
            if (i + 2 > p.Length) return string.Empty;
            int n = p[i] << 8 | p[i + 1];
            i += 2;
            n = Math.Min(n, p.Length - i);
            string s = Encoding.UTF8.GetString(p, i, n);
            i += n;
            return s;
        }

        private static byte[] ReadBytes(byte[] p, ref int i)
        {
            if (i + 2 > p.Length) return Array.Empty<byte>();
            int n = Math.Min(p[i] << 8 | p[i + 1], p.Length - i - 2);
            var b = new byte[n];
            Array.Copy(p, i + 2, b, 0, n);
            i += 2 + n;
            return b;
        }

        private void Packet(byte head, byte[] p, double t)
        {
            int type = head >> 4;
            int i = 0;
            switch (type)
            {
                case 1:   // CONNECT
                {
                    string protocol = ReadStr(p, ref i);
                    int level = i < p.Length ? p[i++] : 0;
                    int flags = i < p.Length ? p[i++] : 0;
                    i += 2;   // keep alive
                    bool known = (protocol == "MQTT" && level == 4) || (protocol == "MQIsdp" && level == 3);
                    if (!known)
                    {
                        Send(t, new byte[] { 0x20, 0x02, 0x00, 0x01 });   // unacceptable protocol version
                        Closing = true;
                        return;
                    }

                    string id = ReadStr(p, ref i);
                    if ((flags & 0x04) != 0)
                    {
                        string topic = ReadStr(p, ref i);
                        var msg = ReadBytes(p, ref i);
                        Will = (topic, msg, (flags >> 3) & 3, (flags & 0x20) != 0);
                    }

                    ClientId = id.Length > 0 ? id : ClientId;
                    Connected = true;
                    Send(t, new byte[] { 0x20, 0x02, 0x00, 0x00 });
                    _broker.Connected(this, t);
                    break;
                }

                case 3:   // PUBLISH
                {
                    if (!Connected) break;
                    int qos = (head >> 1) & 3;
                    bool retain = (head & 1) != 0;
                    string topic = ReadStr(p, ref i);
                    int pid = 0;
                    if (qos > 0 && i + 2 <= p.Length)
                    {
                        pid = p[i] << 8 | p[i + 1];
                        i += 2;
                    }

                    var payload = p.Skip(i).ToArray();
                    if (qos == 1) Send(t, new byte[] { 0x40, 0x02, (byte)(pid >> 8), (byte)pid });
                    else if (qos == 2) Send(t, new byte[] { 0x50, 0x02, (byte)(pid >> 8), (byte)pid });   // PUBREC
                    _broker.Publish(topic, payload, Math.Min(qos, 1), retain, t, this);
                    break;
                }

                case 6:   // PUBREL → PUBCOMP
                    if (p.Length >= 2) Send(t, new byte[] { 0x70, 0x02, p[0], p[1] });
                    break;
                case 4:   // PUBACK of what we delivered at QoS 1
                case 5:   // PUBREC
                case 7:   // PUBCOMP
                    break;
                case 8:   // SUBSCRIBE
                {
                    if (p.Length < 2) break;
                    int pid = p[0] << 8 | p[1];
                    i = 2;
                    var granted = new List<byte>();
                    var filters = new List<string>();
                    while (i < p.Length)
                    {
                        string filter = ReadStr(p, ref i);
                        int q = i < p.Length ? p[i++] & 3 : 0;
                        q = Math.Min(q, 1);
                        Subscriptions.RemoveAll(s => s.Filter == filter);
                        Subscriptions.Add((filter, q));
                        granted.Add((byte)q);
                        filters.Add(filter);
                    }

                    Send(t, new[] { (byte)0x90 }, Length(2 + granted.Count), new[] { (byte)(pid >> 8), (byte)pid }, granted.ToArray());
                    foreach (var f in filters) _broker.Subscribed(this, f, t);
                    break;
                }

                case 10:   // UNSUBSCRIBE
                {
                    if (p.Length < 2) break;
                    int pid = p[0] << 8 | p[1];
                    i = 2;
                    while (i < p.Length)
                    {
                        string filter = ReadStr(p, ref i);
                        Subscriptions.RemoveAll(s => s.Filter == filter);
                    }

                    Send(t, new byte[] { 0xB0, 0x02, (byte)(pid >> 8), (byte)pid });
                    break;
                }

                case 12:   // PINGREQ
                    Send(t, new byte[] { 0xD0, 0x00 });
                    break;
                case 14:   // DISCONNECT
                    _clean = true;
                    Closing = true;
                    break;
                default:
                    Closing = true;   // a malformed or server-only packet: the broker drops the client
                    break;
            }
        }
    }

    /// <summary>
    /// [netsrv] HTTP/1.1: GET of a path answers what was last posted there (or the server's text), GET /time the world's
    /// Unix time as JSON, POST and PUT keep the body under their path and answer {"ok":true}; keep-alive unless the client
    /// asks to close.
    /// </summary>
    internal sealed class HttpSession : INetSession
    {
        private readonly NetServer _server;
        private readonly string _client;
        private readonly List<byte> _in = new List<byte>();

        public HttpSession(NetServer server, string client)
        {
            _server = server;
            _client = client;
        }

        public Queue<(byte[] Data, double At)> Outbox { get; } = new Queue<(byte[], double)>();

        public bool Closing { get; private set; }

        public void Closed(double t)
        {
        }

        public void Poll(double t)
        {
        }

        public void Receive(byte[] data, double t)
        {
            _in.AddRange(data);
            while (!Closing)
            {
                var text = Encoding.ASCII.GetString(_in.ToArray());
                int end = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                if (end < 0) return;
                var lines = text.Substring(0, end).Split(new[] { "\r\n" }, StringSplitOptions.None);
                var request = lines[0].Split(' ');
                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var l in lines.Skip(1))
                {
                    int c = l.IndexOf(':');
                    if (c > 0) headers[l.Substring(0, c).Trim()] = l.Substring(c + 1).Trim();
                }

                int length = headers.TryGetValue("Content-Length", out var cl) && int.TryParse(cl, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? Math.Max(0, n) : 0;
                if (_in.Count < end + 4 + length) return;
                var body = Encoding.UTF8.GetString(_in.ToArray(), end + 4, length);
                _in.RemoveRange(0, end + 4 + length);
                string method = request.Length > 0 ? request[0].ToUpperInvariant() : string.Empty;
                string path = request.Length > 1 ? request[1] : "/";
                bool close = headers.TryGetValue("Connection", out var conn) && conn.Equals("close", StringComparison.OrdinalIgnoreCase);
                Answer(method, path, body, close, t);
            }
        }

        private void Answer(string method, string path, string body, bool close, double t)
        {
            int status = 200;
            string type = "text/plain; charset=utf-8", content;
            string key = path.Split('?')[0];
            if (method == "GET" || method == "HEAD")
            {
                if (key == "/time")
                {
                    type = "application/json";
                    content = string.Format(CultureInfo.InvariantCulture, "{{\"unixtime\":{0:0},\"worldtime\":{1:0.000}}}", _server.EpochAtStart + t, t);
                }
                else content = _server.Posted.TryGetValue(key, out var posted) ? posted : _server.HttpBody;
            }
            else if (method == "POST" || method == "PUT")
            {
                _server.Posted[key] = body;
                type = "application/json";
                content = "{\"ok\":true}";
            }
            else
            {
                status = 405;
                content = "Method Not Allowed";
            }

            _server.HttpRequests++;
            _server.Note(t, ($"HTTP {method} {path} → {status} ({_client})", $"HTTP {method} {path} → {status} ({_client})"));
            var bytes = Encoding.UTF8.GetBytes(content);
            var head = $"HTTP/1.1 {status} {(status == 200 ? "OK" : "Method Not Allowed")}\r\nContent-Type: {type}\r\nContent-Length: {bytes.Length}\r\nServer: RobotWin\r\nConnection: {(close ? "close" : "keep-alive")}\r\n\r\n";
            var all = Encoding.ASCII.GetBytes(head).Concat(method == "HEAD" ? Array.Empty<byte>() : bytes).ToArray();
            Outbox.Enqueue((all, t + _server.Latency));
            if (close) Closing = true;
        }
    }
}
