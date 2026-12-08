using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Threading;

namespace RobotTwin.CoreSim.Industrial
{
    /// <summary>[hil-modbus-istemci] A Modbus server's exception answer: the function code and what the code means.</summary>
    public sealed class ModbusException : Exception
    {
        public ModbusException(int function, int code) : base(string.Format(CultureInfo.InvariantCulture, "Modbus exception {0} ({1}) to function {2}", code, Meaning(code), function))
        {
            Function = function;
            Code = code;
        }

        public int Function { get; }
        public int Code { get; }

        public static string Meaning(int code) => code switch
        {
            1 => "illegal function",
            2 => "illegal data address",
            3 => "illegal data value",
            4 => "server device failure",
            5 => "acknowledge",
            6 => "server device busy",
            10 => "gateway path unavailable",
            11 => "gateway target device failed to respond",
            _ => "unknown"
        };
    }

    /// <summary>
    /// [hil-modbus-istemci] A Modbus TCP client for a real PLC (or any server): functions 1, 2, 3, 4, 5, 6, 15, 16, one request
    /// at a time, with a timeout. A server's exception answer throws <see cref="ModbusException"/>.
    /// </summary>
    public sealed class ModbusTcpClient : IDisposable
    {
        private readonly TcpClient _client;
        private readonly NetworkStream _stream;
        private ushort _transaction;

        public ModbusTcpClient(string host, int port, int timeoutMs = 1000)
        {
            var client = new TcpClient { NoDelay = true, ReceiveTimeout = timeoutMs, SendTimeout = timeoutMs };
            // a blocking connect on a thread of its own: an asynchronous one finishes on the thread pool, which a running
            // world's physics can keep busy past the timeout even for a PLC on this machine
            Exception? failed = null;
            var connecting = new Thread(() =>
            {
                try { client.Connect(host, port); }
                catch (Exception ex) { failed = ex; }
            }) { IsBackground = true, Name = "Modbus TCP connect " + host + ":" + port };
            connecting.Start();
            bool done = connecting.Join(timeoutMs);
            if (!done || failed != null || !client.Connected)
            {
                client.Dispose();
                if (done && failed is SocketException refused) throw refused;
                throw new TimeoutException(host + ":" + port + " did not answer in " + timeoutMs + " ms");
            }

            _client = client;
            _stream = _client.GetStream();
        }

        public bool Connected => _client.Connected;

        /// <summary>How long the last request took (ms).</summary>
        public double LastRoundTripMs { get; private set; }

        public bool[] ReadCoils(byte unit, int address, int count) => Bits(Ask(unit, 1, address, count), count);

        public bool[] ReadDiscreteInputs(byte unit, int address, int count) => Bits(Ask(unit, 2, address, count), count);

        public ushort[] ReadHoldingRegisters(byte unit, int address, int count) => Words(Ask(unit, 3, address, count), count);

        public ushort[] ReadInputRegisters(byte unit, int address, int count) => Words(Ask(unit, 4, address, count), count);

        public void WriteCoil(byte unit, int address, bool value) => Ask(unit, 5, address, value ? 0xFF00 : 0);

        public void WriteRegister(byte unit, int address, ushort value) => Ask(unit, 6, address, value);

        public void WriteCoils(byte unit, int address, bool[] values)
        {
            var data = new byte[(values.Length + 7) / 8];
            for (int i = 0; i < values.Length; i++)
                if (values[i]) data[i / 8] |= (byte)(1 << (i % 8));
            var pdu = new List<byte> { 15, (byte)(address >> 8), (byte)address, (byte)(values.Length >> 8), (byte)values.Length, (byte)data.Length };
            pdu.AddRange(data);
            Send(unit, pdu.ToArray());
        }

        public void WriteRegisters(byte unit, int address, ushort[] values)
        {
            var pdu = new List<byte> { 16, (byte)(address >> 8), (byte)address, (byte)(values.Length >> 8), (byte)values.Length, (byte)(values.Length * 2) };
            foreach (var v in values)
            {
                pdu.Add((byte)(v >> 8));
                pdu.Add((byte)v);
            }

            Send(unit, pdu.ToArray());
        }

        private byte[] Ask(byte unit, byte function, int address, int value) =>
            Send(unit, new[] { function, (byte)(address >> 8), (byte)address, (byte)(value >> 8), (byte)value });

        /// <summary>One request and its answer's PDU (function code first).</summary>
        private byte[] Send(byte unit, byte[] pdu)
        {
            var watch = Stopwatch.StartNew();
            ushort tid = ++_transaction;
            var frame = new byte[7 + pdu.Length];
            frame[0] = (byte)(tid >> 8);
            frame[1] = (byte)tid;
            frame[4] = (byte)((pdu.Length + 1) >> 8);
            frame[5] = (byte)(pdu.Length + 1);
            frame[6] = unit;
            Array.Copy(pdu, 0, frame, 7, pdu.Length);
            _stream.Write(frame, 0, frame.Length);
            while (true)
            {
                var header = ReadExactly(7);
                int length = (header[4] << 8 | header[5]) - 1;
                if (length < 1 || length > 260) throw new System.IO.IOException("a Modbus answer with a length of " + length);
                var reply = ReadExactly(length);
                if ((header[0] << 8 | header[1]) != tid) continue;   // a late answer to an earlier request
                LastRoundTripMs = watch.Elapsed.TotalMilliseconds;
                if ((reply[0] & 0x80) != 0) throw new ModbusException(reply[0] & 0x7F, reply.Length > 1 ? reply[1] : 0);
                return reply;
            }
        }

        private byte[] ReadExactly(int n)
        {
            var buf = new byte[n];
            for (int got = 0; got < n;)
            {
                int k = _stream.Read(buf, got, n - got);
                if (k <= 0) throw new System.IO.IOException("the Modbus server closed the connection");
                got += k;
            }

            return buf;
        }

        private static bool[] Bits(byte[] reply, int count)
        {
            var bits = new bool[count];
            for (int i = 0; i < count; i++) bits[i] = (reply[2 + i / 8] & (1 << (i % 8))) != 0;
            return bits;
        }

        private static ushort[] Words(byte[] reply, int count)
        {
            var words = new ushort[count];
            for (int i = 0; i < count; i++) words[i] = (ushort)(reply[2 + 2 * i] << 8 | reply[3 + 2 * i]);
            return words;
        }

        public void Dispose()
        {
            _stream.Dispose();
            _client.Dispose();
        }
    }

    /// <summary>
    /// [hil-modbus-istemci] A real PLC standing in for a world PLC over Modbus TCP. A background thread, every period: the
    /// world PLC's input levels (I0–I7) are written to the real PLC (8 coils, or the low 8 bits of a holding register), and
    /// its outputs (Q0–Q7) are read back (8 coils or discrete inputs, or the low 8 bits of a register). The world's scan takes
    /// the latest outputs; a lost connection turns them off, as a PLC whose bus failed.
    /// </summary>
    public sealed class RemotePlc : IDisposable
    {
        private readonly object _gate = new object();
        private readonly Thread _thread;
        private readonly bool[] _inputs = new bool[8];
        private readonly bool[] _outputs = new bool[8];
        private volatile bool _stop;
        private ModbusTcpClient? _client;

        public RemotePlc(string host, int port, byte unit, string outputs, string inputs, int periodMs, int timeoutMs = 1000)
        {
            TimeoutMs = Math.Max(10, timeoutMs);
            Host = host;
            Port = port;
            Unit = unit;
            OutputsFrom = Address.Parse(outputs, read: true);
            InputsTo = Address.Parse(inputs, read: false);
            PeriodMs = Math.Max(1, periodMs);
            _client = new ModbusTcpClient(host, port, TimeoutMs);   // the first connection fails the call; later ones retry
            _thread = new Thread(Run) { IsBackground = true, Name = "RemotePlc " + host + ":" + port };
            _thread.Start();
        }

        public string Host { get; }
        public int Port { get; }

        /// <summary>How long one request may wait for its answer before it counts as an error (ms).</summary>
        public int TimeoutMs { get; }
        public byte Unit { get; }
        public Address OutputsFrom { get; }
        public Address InputsTo { get; }
        public int PeriodMs { get; }
        public long Polls { get; private set; }
        public long Errors { get; private set; }
        public string LastError { get; private set; } = string.Empty;
        public double RoundTripMs { get; private set; }
        public bool Connected { get; private set; } = true;

        /// <summary>Whether the outputs are fresh: false after an error, until a poll succeeds again.</summary>
        public bool Healthy { get; private set; }

        public void SetInputs(bool[] levels)
        {
            lock (_gate) Array.Copy(levels, _inputs, Math.Min(8, levels.Length));
        }

        public bool[] Outputs()
        {
            lock (_gate) return Healthy ? (bool[])_outputs.Clone() : new bool[8];
        }

        /// <summary>Waits (wall clock) until a poll has gone through, for a caller that needs the first outputs.</summary>
        public bool WaitPoll(int timeoutMs)
        {
            var until = Environment.TickCount + timeoutMs;
            long start = Polls;
            while (Environment.TickCount < until)
            {
                if (Polls > start && Healthy) return true;
                Thread.Sleep(2);
            }

            return false;
        }

        private void Run()
        {
            while (!_stop)
            {
                var t0 = Stopwatch.StartNew();
                try
                {
                    _client ??= new ModbusTcpClient(Host, Port, TimeoutMs);
                    bool[] inputs;
                    lock (_gate) inputs = (bool[])_inputs.Clone();
                    if (InputsTo.Table == "coil") _client.WriteCoils(Unit, InputsTo.Offset, inputs);
                    else _client.WriteRegister(Unit, InputsTo.Offset, Pack(inputs));
                    bool[] outputs = OutputsFrom.Table switch
                    {
                        "coil" => _client.ReadCoils(Unit, OutputsFrom.Offset, 8),
                        "di" => _client.ReadDiscreteInputs(Unit, OutputsFrom.Offset, 8),
                        "hr" => Unpack(_client.ReadHoldingRegisters(Unit, OutputsFrom.Offset, 1)[0]),
                        _ => Unpack(_client.ReadInputRegisters(Unit, OutputsFrom.Offset, 1)[0])
                    };
                    lock (_gate)
                    {
                        Array.Copy(outputs, _outputs, 8);
                        Healthy = true;
                    }

                    RoundTripMs = t0.Elapsed.TotalMilliseconds;
                    Connected = true;
                    Polls++;
                }
                catch (Exception ex) when (ex is ModbusException or System.IO.IOException or SocketException or TimeoutException or ObjectDisposedException or AggregateException)
                {
                    Errors++;
                    LastError = ex.Message;
                    lock (_gate) Healthy = false;
                    if (ex is not ModbusException)
                    {
                        Connected = false;
                        _client?.Dispose();
                        _client = null;
                    }

                    Polls++;
                }

                int rest = PeriodMs - (int)t0.ElapsedMilliseconds;
                if (rest > 0 && !_stop) Thread.Sleep(rest);
            }
        }

        private static ushort Pack(bool[] bits)
        {
            int v = 0;
            for (int i = 0; i < 8; i++)
                if (bits[i]) v |= 1 << i;
            return (ushort)v;
        }

        private static bool[] Unpack(ushort v)
        {
            var bits = new bool[8];
            for (int i = 0; i < 8; i++) bits[i] = (v & (1 << i)) != 0;
            return bits;
        }

        public void Dispose()
        {
            _stop = true;
            _thread.Join(2000);
            _client?.Dispose();
        }

        /// <summary>"coil:16", "di:0", "hr:10", "ir:2".</summary>
        public readonly struct Address
        {
            public Address(string table, int offset)
            {
                Table = table;
                Offset = offset;
            }

            public string Table { get; }
            public int Offset { get; }

            public override string ToString() => Table + ":" + Offset.ToString(CultureInfo.InvariantCulture);

            public static Address Parse(string text, bool read)
            {
                var parts = (text ?? string.Empty).Trim().ToLowerInvariant().Split(':');
                if (parts.Length != 2 || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int offset) || offset > 65535)
                    throw new FormatException("an address as table:offset (coil:0, di:0, hr:10, ir:2)");
                string table = parts[0];
                bool ok = read ? table is "coil" or "di" or "hr" or "ir" : table is "coil" or "hr";
                if (!ok) throw new FormatException(read ? "the outputs are read from coil, di, hr or ir" : "the inputs are written to coil or hr");
                return new Address(table, offset);
            }
        }
    }
}
