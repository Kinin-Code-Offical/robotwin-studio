using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace RobotTwin.CoreSim.Ros
{
    /// <summary>
    /// [ros] A client of ROS's rosbridge (the rosbridge v2 JSON protocol over a WebSocket, as <c>rosbridge_server</c> serves it
    /// on a ROS 2 machine, port 9090 by default): it advertises and publishes topics and subscribes to them. Sending and
    /// receiving run on their own tasks; <see cref="Publish"/> only queues, received messages wait in a queue for
    /// <see cref="TryReceive"/>, so the simulation never waits for the network. A network slower than what is published costs
    /// the oldest messages of a topic (as a ROS publisher that keeps the last ones), never memory.
    /// </summary>
    public sealed class RosBridgeClient : IDisposable
    {
        private readonly ClientWebSocket _socket = new ClientWebSocket();
        private const int MaxWaiting = 4096, MaxTopicBytes = 8 << 20, MaxMessage = 32 << 20, MaxInbox = 1024;

        /// <summary>One waiting to be sent; without a topic (an announcement, an action's answer) it is never left out.</summary>
        private sealed class Waiting
        {
            public byte[]? Bytes;   // null: left out meanwhile
            public Line? Line;
        }

        /// <summary>What waits of one topic, oldest first.</summary>
        private sealed class Line
        {
            public readonly Queue<Waiting> Messages = new Queue<Waiting>();
            public long Bytes;
        }

        private readonly object _gate = new object();
        private readonly Queue<Waiting> _outbox = new Queue<Waiting>();
        private readonly Dictionary<string, Line> _lines = new Dictionary<string, Line>(StringComparer.Ordinal);
        private readonly SemaphoreSlim _ready = new SemaphoreSlim(0);
        private int _waiting;
        private bool _closed;
        private readonly ConcurrentQueue<(string Topic, JsonNode Message)> _inbox = new ConcurrentQueue<(string, JsonNode)>();
        private readonly CancellationTokenSource _stop = new CancellationTokenSource();
        private readonly HashSet<string> _advertised = new HashSet<string>(StringComparer.Ordinal);
        private Task? _sender, _receiver;

        public RosBridgeClient(Uri address)
        {
            Address = address;
        }

        public Uri Address { get; }

        public bool Connected => _socket.State == WebSocketState.Open;

        /// <summary>Why the link stopped (null while it works).</summary>
        public string? Error => Failure?.Turkish;

        /// <summary>The same in both languages.</summary>
        public Told? Failure { get; private set; }

        /// <summary>The last error or warning rosbridge itself told of (a message type its machine does not have, a topic it refused); null before any.</summary>
        public string? ServerError { get; private set; }

        /// <summary>Messages sent and received since connecting.</summary>
        public long Sent => Interlocked.Read(ref _sent);

        public long Received => Interlocked.Read(ref _received);

        private long _sent, _received, _dropped, _unreadable;

        /// <summary>Messages left out because the network could not keep up: a topic keeps its newest 8 MB waiting, all of them 4096 messages.</summary>
        public long Dropped => Interlocked.Read(ref _dropped);

        /// <summary>Messages passed over: no JSON object, not of the protocol's shape, or longer than 32 MB.</summary>
        public long Unreadable => Interlocked.Read(ref _unreadable);

        public async Task ConnectAsync(TimeSpan timeout)
        {
            using var limit = new CancellationTokenSource(timeout);
            using var both = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, _stop.Token);
            await _socket.ConnectAsync(Address, both.Token).ConfigureAwait(false);
            _sender = Task.Run(SendLoop);
            _receiver = Task.Run(ReceiveLoop);
        }

        /// <summary>Announces a topic this side publishes (once per topic).</summary>
        public void Advertise(string topic, string type)
        {
            lock (_advertised)
                if (!_advertised.Add(topic)) return;
            Queue(new JsonObject { ["op"] = "advertise", ["topic"] = topic, ["type"] = type });
        }

        public void Publish(string topic, JsonObject message) => Queue(new JsonObject { ["op"] = "publish", ["topic"] = topic, ["msg"] = message }, topic);

        /// <summary>
        /// [ros-action] Offers an action server through rosbridge: its goals come back from <see cref="TryReceive"/> with the
        /// topic "@send_action_goal" (the whole op: id, action, args) and their cancels with "@cancel_action_goal".
        /// </summary>
        public void AdvertiseAction(string action, string type) => Queue(new JsonObject { ["op"] = "advertise_action", ["action"] = action, ["type"] = type });

        public void ActionFeedback(string id, string action, JsonObject values) =>
            Queue(new JsonObject { ["op"] = "action_feedback", ["id"] = id, ["action"] = action, ["values"] = values });

        /// <summary>[ros-action] A goal's end: <paramref name="status"/> 4 succeeded, 5 canceled, 6 aborted (action_msgs/GoalStatus).</summary>
        public void ActionResult(string id, string action, JsonObject values, int status) =>
            Queue(new JsonObject { ["op"] = "action_result", ["id"] = id, ["action"] = action, ["values"] = values, ["status"] = status, ["result"] = true });

        public void Subscribe(string topic, string type, int throttleMs = 0)
        {
            var op = new JsonObject { ["op"] = "subscribe", ["topic"] = topic, ["type"] = type };
            if (throttleMs > 0) op["throttle_rate"] = throttleMs;
            Queue(op);
        }

        /// <summary>The next message published on a subscribed topic, if one came.</summary>
        public bool TryReceive(out string topic, out JsonNode message)
        {
            if (_inbox.TryDequeue(out var m))
            {
                topic = m.Topic;
                message = m.Message;
                return true;
            }

            topic = string.Empty;
            message = null!;
            return false;
        }

        // base64's '+' stays one character, where the default writer makes six of it in every picture
        private static readonly JsonWriterOptions Plain = new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, SkipValidation = true };

        private void Queue(JsonObject op, string? topic = null)
        {
            var text = new MemoryStream();
            using (var writer = new Utf8JsonWriter(text, Plain)) op.WriteTo(writer);
            var message = new Waiting { Bytes = text.ToArray() };
            lock (_gate)
            {
                if (_closed) return;
                if (topic != null)
                {
                    if (!_lines.TryGetValue(topic, out var line)) _lines[topic] = line = new Line();
                    while (line.Messages.Count > 0 && (line.Bytes + message.Bytes.Length > MaxTopicBytes || _waiting >= MaxWaiting)) LeaveOut(line);
                    line.Messages.Enqueue(message);
                    line.Bytes += message.Bytes.Length;
                    message.Line = line;
                }

                _outbox.Enqueue(message);
                _waiting++;
            }

            _ready.Release();
        }

        /// <summary>The topic's oldest waiting message makes room for a newer one.</summary>
        private void LeaveOut(Line line)
        {
            var old = line.Messages.Dequeue();
            line.Bytes -= old.Bytes!.Length;
            old.Bytes = null;
            _waiting--;
            Interlocked.Increment(ref _dropped);
        }

        /// <summary>The next one to send; null: the one this turn was for has been left out.</summary>
        private byte[]? Next()
        {
            lock (_gate)
            {
                if (_outbox.Count == 0) return null;
                var message = _outbox.Dequeue();
                if (message.Bytes == null) return null;
                _waiting--;
                if (message.Line is { } line)
                {
                    line.Messages.Dequeue();   // the oldest of its topic: both queues keep the order
                    line.Bytes -= message.Bytes.Length;
                }

                return message.Bytes;
            }
        }

        private async Task SendLoop()
        {
            try
            {
                while (true)
                {
                    await _ready.WaitAsync(_stop.Token).ConfigureAwait(false);
                    if (_socket.State != WebSocketState.Open) break;
                    if (!(Next() is { } bytes)) continue;
                    await _socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, _stop.Token).ConfigureAwait(false);
                    Interlocked.Increment(ref _sent);
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException || ex is WebSocketException || ex is ObjectDisposedException || ex is IOException)
            {
                if (!_stop.IsCancellationRequested) Failure ??= Told.Of(ex);
            }
        }

        private async Task ReceiveLoop()
        {
            var buffer = new byte[64 * 1024];
            var message = new MemoryStream();
            bool tooLong = false;
            try
            {
                while (_socket.State == WebSocketState.Open && !_stop.IsCancellationRequested)
                {
                    var r = await _socket.ReceiveAsync(new ArraySegment<byte>(buffer), _stop.Token).ConfigureAwait(false);
                    if (r.MessageType == WebSocketMessageType.Close)
                    {
                        Failure ??= new Told("rosbridge bağlantıyı kapattı.", "rosbridge closed the connection.");
                        break;
                    }

                    if (message.Length + r.Count > MaxMessage)
                    {
                        tooLong = true;   // the rest of it is read past
                        message = new MemoryStream();
                    }

                    if (!tooLong) message.Write(buffer, 0, r.Count);
                    if (!r.EndOfMessage) continue;
                    if (tooLong || !Take(Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length))) Interlocked.Increment(ref _unreadable);
                    tooLong = false;
                    if (message.Capacity > 1 << 20) message = new MemoryStream();
                    message.SetLength(0);
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException || ex is WebSocketException || ex is ObjectDisposedException || ex is IOException)
            {
                if (!_stop.IsCancellationRequested) Failure ??= Told.Of(ex);
            }
        }

        /// <summary>One message as it came; false when it is none of the protocol's.</summary>
        private bool Take(string text)
        {
            if (!(RosJson.Parse(text) is { } o) || !(RosJson.Text(o["op"]) is { } op)) return false;
            switch (op)
            {
                case "publish":
                    if (!(RosJson.Text(o["topic"]) is { } topic) || !(o["msg"] is JsonObject msg)) return false;   // every ROS message is an object
                    Keep(topic, msg);
                    return true;
                case "send_action_goal":
                case "cancel_action_goal":
                    if (RosJson.Text(o["id"]) == null || RosJson.Text(o["action"]) == null) return false;   // nobody to answer
                    Keep("@" + op, o);   // [ros-action] a goal or a cancel for an action this side serves
                    return true;
                case "status":
                    if (RosJson.Text(o["level"]) is "error" or "warning" && RosJson.Text(o["msg"]) is { } said) ServerError = said.Length > 500 ? said.Substring(0, 500) : said;
                    return true;
                default:
                    return true;   // of the protocol, and nothing asked for here
            }
        }

        private void Keep(string topic, JsonNode message)
        {
            if (_inbox.Count >= MaxInbox) _inbox.TryDequeue(out _);   // nobody reads: keep the newest
            _inbox.Enqueue((topic, message));
            Interlocked.Increment(ref _received);
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_closed) return;
                _closed = true;
                _outbox.Clear();
                _lines.Clear();
                _waiting = 0;
            }

            _stop.Cancel();
            try
            {
                if (_socket.State == WebSocketState.Open)
                    _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "RobotWin", CancellationToken.None).Wait(500);
            }
            catch (Exception ex) when (ex is WebSocketException || ex is AggregateException || ex is ObjectDisposedException)
            {
            }

            _socket.Dispose();
            _stop.Dispose();
        }
    }
}
