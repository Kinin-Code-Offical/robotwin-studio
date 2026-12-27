using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// Line-delimited JSON-RPC 2.0 over TCP: each request is one UTF-8 JSON object (or batch array)
    /// terminated by '\n', each response likewise. Binds to 127.0.0.1 unless told otherwise; one
    /// simulation per server (run several processes for parallel environments). Requests from all
    /// clients are executed one at a time, in arrival order.
    /// </summary>
    public sealed class ApiServer : IDisposable
    {
        private readonly ApiSession _session;
        private readonly object _gate = new object();
        private readonly List<TcpClient> _clients = new List<TcpClient>();
        private TcpListener? _listener;
        private Thread? _accept;
        private volatile bool _stopping;

        public ApiServer(ApiSession session)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
        }

        /// <summary>[api-safe] The longest request line (characters): a line without an end grew the server to 1.68 GB.</summary>
        public int MaxLineChars { get; set; } = 32 * 1024 * 1024;

        /// <summary>[api-safe] Clients served at once; more are turned away.</summary>
        public int MaxClients { get; set; } = 16;

        /// <summary>Runs a call on the right thread (the app passes its dispatcher); null = the client's thread.</summary>
        public Func<Func<string?>, string?>? Invoker { get; set; }

        public int Port { get; private set; }

        public IPAddress Address { get; private set; } = IPAddress.Loopback;

        /// <summary>Raised when a client connects or disconnects (endpoint, connected).</summary>
        public event Action<string, bool>? ClientChanged;

        /// <summary>Starts listening; port 0 picks a free port (see <see cref="Port"/>).</summary>
        public void Start(int port, IPAddress? address = null)
        {
            Address = address ?? IPAddress.Loopback;
            _listener = new TcpListener(Address, port);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _accept = new Thread(AcceptLoop) { IsBackground = true, Name = "RobotWin API accept" };
            _accept.Start();
        }

        private void AcceptLoop()
        {
            while (!_stopping)
            {
                TcpClient client;
                try
                {
                    client = _listener!.AcceptTcpClient();
                }
                catch (SocketException)
                {
                    if (_stopping) return;
                    IPC.Accepted.Rest();
                    continue;
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch (InvalidOperationException)
                {
                    return;
                }

                if (!IPC.Accepted.Ready(client, out var stream, out string endpoint)) continue;   // [baglanti-kopar]
                var reader = new StreamReader(stream, new UTF8Encoding(false), false, 1 << 16);
                var writer = new StreamWriter(stream, new UTF8Encoding(false), 1 << 16) { NewLine = "\n", AutoFlush = false };
                lock (_clients)
                {
                    if (_clients.Count >= MaxClients)
                    {
                        client.Dispose();   // [api-safe] the cap: the next client is turned away, the served ones go on
                        continue;
                    }

                    _clients.Add(client);
                }

                var t = new Thread(() => Serve(client, reader, writer, endpoint)) { IsBackground = true, Name = "RobotWin API client" };
                t.Start();
            }
        }

        /// <summary>
        /// [api-quick] A light request's answer without waiting its turn: at once for ping and sim.cancel; for a status,
        /// as soon as the step that holds the session leaves one, or in turn when the session is free.
        /// </summary>
        private bool Quick(string line, bool authorized, out string? response)
        {
            while (true)
            {
                if (_session.TryQuick(line, authorized, out response, out bool later)) return true;
                if (!later || !_session.Busy || _stopping) return false;
                Thread.Sleep(5);
            }
        }

        private void Serve(TcpClient client, StreamReader reader, StreamWriter writer, string endpoint)
        {
            ClientChanged?.Invoke(endpoint, true);
            bool authorized = false;   // the session checks its host token (if any)
            ApiPush? push = null;
            try
            {
                // [api-anlik] the session's way to this connection unasked: subscribed events while a step runs
                push = new ApiPush(text =>
                {
                    writer.Write(text);
                    writer.Write('\n');
                    writer.Flush();
                }, beside: true);
                var pushTo = push;
                bool first = true;
                while (!_stopping)
                {
                    string? line = ReadLine(reader, MaxLineChars, out bool tooLong);
                    if (tooLong)
                    {
                        lock (pushTo.Gate)
                        {
                            writer.Write($"{{\"jsonrpc\":\"2.0\",\"id\":null,\"error\":{{\"code\":{ApiException.InvalidRequest},\"message\":\"The line is too long (at most {MaxLineChars} characters)\",\"data\":{{\"reason\":\"line_too_long\"}}}}}}\n");
                            writer.Flush();
                        }

                        break;
                    }

                    if (line == null) break;
                    string trimmed = line.Trim();
                    if (trimmed.Length == 0) continue;
                    if (first && !LooksLikeJsonRpc(trimmed)) break;   // [api-safe] an HTTP request (a web page's POST) or anything else: closed unread
                    first = false;
                    bool auth = authorized;
                    string? response;
                    try
                    {
                        if (Quick(trimmed, auth, out var quick))
                        {
                            response = quick;   // [api-quick] ping, sim.cancel, a running step's status: not in the queue
                        }
                        else if (Invoker != null)
                        {
                            response = Invoker(() =>
                            {
                                lock (_gate) return _session.Handle(line, ref auth, pushTo);
                            });
                        }
                        else
                        {
                            lock (_gate) response = _session.Handle(line, ref auth, pushTo);
                        }
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException && ex is not IOException && ex is not ObjectDisposedException)
                    {
                        // [api-safe] the session answers its own errors; anything left is still an answer, not the server's end
                        response = $"{{\"jsonrpc\":\"2.0\",\"id\":null,\"error\":{{\"code\":{ApiException.InternalError},\"message\":{System.Text.Json.JsonSerializer.Serialize(ex.GetType().Name + ": " + ex.Message)}}}}}";
                    }

                    authorized = auth;
                    if (response == null) continue;
                    lock (pushTo.Gate)
                    {
                        pushTo.Flush();   // what the step raised comes before its answer
                        writer.Write(response);
                        writer.Write('\n');
                        writer.Flush();
                    }
                }
            }
            catch (IOException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
            catch (SocketException)
            {
            }
            finally
            {
                if (push != null) _session.Unsubscribe(push);
                push?.Close();
                lock (_clients) _clients.Remove(client);
                client.Dispose();
                ClientChanged?.Invoke(endpoint, false);
            }
        }

        /// <summary>
        /// [api-safe] The first line of a connection must be a JSON-RPC request (an object or a batch). A browser's request
        /// ("POST / HTTP/1.1", its headers) is not: before this, the headers failed but a JSON line in the body ran, so any
        /// web page could drive a local API with a plain-text POST.
        /// </summary>
        internal static bool LooksLikeJsonRpc(string line) =>
            (line[0] == '{' || line[0] == '[') && line.IndexOf(" HTTP/", StringComparison.Ordinal) < 0;

        /// <summary>A line of at most <paramref name="max"/> characters (without its \n or \r\n); null at the end of the stream.</summary>
        internal static string? ReadLine(TextReader reader, int max, out bool tooLong)
        {
            tooLong = false;
            var sb = new StringBuilder();
            while (true)
            {
                int c = reader.Read();
                if (c < 0) return sb.Length == 0 ? null : sb.ToString();
                if (c == '\n') break;
                if (sb.Length >= max)
                {
                    tooLong = true;
                    return null;
                }

                sb.Append((char)c);
            }

            if (sb.Length > 0 && sb[sb.Length - 1] == '\r') sb.Length--;
            return sb.ToString();
        }

        public void Stop()
        {
            _stopping = true;
            try
            {
                _listener?.Stop();
            }
            catch (SocketException)
            {
            }

            lock (_clients)
            {
                foreach (var c in _clients) c.Dispose();
                _clients.Clear();
            }
        }

        public void Dispose() => Stop();
    }
}
