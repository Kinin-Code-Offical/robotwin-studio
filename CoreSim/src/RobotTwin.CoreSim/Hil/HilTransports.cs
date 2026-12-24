using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using RobotTwin.CoreSim.IPC;

namespace RobotTwin.CoreSim.Hil
{
    /// <summary>[hil-seri] The line to a real board: reads and writes never block (what has arrived so far; what is sent waits its turn), and one that is gone throws.</summary>
    public interface IHilTransport : IDisposable
    {
        /// <summary>"COM5 115200", "192.168.1.20:7000", "pipe".</summary>
        string Describe { get; }

        /// <summary>Copies what has arrived into the buffer; 0 when nothing has.</summary>
        int Read(byte[] buffer);

        void Write(byte[] data);

        bool Open { get; }
    }

    /// <summary>
    /// [hil-seri] Two ends of an in-memory line: what one end writes the other reads. Tests put a board written in C# or an
    /// emulated board's serial port on one end.
    /// </summary>
    public sealed class HilPipe : IHilTransport
    {
        private readonly ConcurrentQueue<byte> _in;
        private readonly ConcurrentQueue<byte> _out;
        private bool _closed;

        private HilPipe(ConcurrentQueue<byte> input, ConcurrentQueue<byte> output)
        {
            _in = input;
            _out = output;
        }

        public static (HilPipe Sim, HilPipe Board) Pair()
        {
            var a = new ConcurrentQueue<byte>();
            var b = new ConcurrentQueue<byte>();
            return (new HilPipe(a, b), new HilPipe(b, a));
        }

        public string Describe => "pipe";
        public bool Open => !_closed;

        /// <summary>Bytes the other end loses on the way (for the tests of loss and noise): called on each byte written.</summary>
        public Func<byte, byte?>? Line { get; set; }

        public int Read(byte[] buffer)
        {
            int n = 0;
            while (n < buffer.Length && _in.TryDequeue(out byte b)) buffer[n++] = b;
            return n;
        }

        public void Write(byte[] data)
        {
            if (_closed) return;
            foreach (byte b in data)
            {
                if (Line == null)
                {
                    _out.Enqueue(b);
                    continue;
                }

                if (Line(b) is byte kept) _out.Enqueue(kept);
            }
        }

        public void Dispose() => _closed = true;
    }

    /// <summary>
    /// [istemci-dayanikli] What goes out to a real board, written on a thread of its own: a board that does not read just now, or
    /// a line slower than the world's inputs change, holds nothing up. Past the limit the oldest go; every input is sent again
    /// within a tenth of a second.
    /// </summary>
    internal sealed class HilSender : IDisposable
    {
        private readonly Queue<byte[]> _waiting = new Queue<byte[]>();
        private readonly Action<byte[]> _write;
        private readonly int _limit;
        private int _bytes;
        private bool _stop, _started;
        private Exception? _failed;

        public HilSender(Action<byte[]> write, int limit)
        {
            _write = write;
            _limit = limit;
        }

        public void Send(byte[] data)
        {
            lock (_waiting)
            {
                if (_failed != null) throw new IOException(_failed.Message, _failed);
                if (_stop) return;
                while (_waiting.Count > 0 && _bytes + data.Length > _limit) _bytes -= _waiting.Dequeue().Length;
                _waiting.Enqueue(data);
                _bytes += data.Length;
                if (!_started)
                {
                    _started = true;
                    new Thread(Run) { IsBackground = true, Name = "HIL, sending" }.Start();
                }

                Monitor.Pulse(_waiting);
            }
        }

        private void Run()
        {
            while (true)
            {
                byte[] data;
                lock (_waiting)
                {
                    while (_waiting.Count == 0 && !_stop) Monitor.Wait(_waiting);
                    if (_stop) return;
                    data = _waiting.Dequeue();
                    _bytes -= data.Length;
                }

                try
                {
                    _write(data);
                }
                catch (TimeoutException)
                {
                    // the board does not read just now: a torn line fails its checksum there
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    lock (_waiting)
                    {
                        _failed = ex;
                        _waiting.Clear();
                        _bytes = 0;
                    }

                    return;
                }
            }
        }

        public void Dispose()
        {
            lock (_waiting)
            {
                _stop = true;
                Monitor.PulseAll(_waiting);
            }
        }
    }

    /// <summary>[hil-seri] A board on the network (an ESP32's Wi-Fi, a serial-to-TCP bridge): the same lines over TCP.</summary>
    public sealed class TcpHilTransport : IHilTransport
    {
        private readonly TcpClient _client;
        private readonly NetworkStream _stream;
        private readonly HilSender _sender;

        public TcpHilTransport(string host, int port, int timeoutMs = 2000)
        {
            _client = PoolFree.Connect(host, port, timeoutMs);   // off the thread pool, which a running world can keep busy
            _stream = _client.GetStream();
            _sender = new HilSender(data => _stream.Write(data, 0, data.Length), 16 * 1024);
            Describe = host + ":" + port;
        }

        public string Describe { get; }
        public bool Open => _client.Connected;

        public int Read(byte[] buffer)
        {
            int available = _client.Available;
            if (available == 0 && !_client.Client.Poll(0, SelectMode.SelectRead)) return 0;
            int n = _stream.Read(buffer, 0, available == 0 ? 1 : Math.Min(buffer.Length, available));
            return n > 0 ? n : throw new IOException(Describe + " closed the connection");   // readable with nothing in it: the other end is gone
        }

        public void Write(byte[] data) => _sender.Send(data);

        public void Dispose()
        {
            _sender.Dispose();
            _stream.Dispose();
            _client.Dispose();
        }
    }

    /// <summary>[hil-seri] A board on a serial port (USB): 8N1, no handshake; DTR is left low so an Uno does not reset on each open.</summary>
    public sealed class SerialHilTransport : IHilTransport
    {
        private readonly System.IO.Ports.SerialPort _port;
        private readonly HilSender _sender;

        public SerialHilTransport(string name, int baud)
        {
            _port = new System.IO.Ports.SerialPort(name, baud, System.IO.Ports.Parity.None, 8, System.IO.Ports.StopBits.One)
            {
                Handshake = System.IO.Ports.Handshake.None,
                ReadTimeout = 1,
                WriteTimeout = 500,
                DtrEnable = false,
                RtsEnable = false
            };
            _port.Open();
            // a tenth of a second's worth of the line (ten bits a byte): what waits longer is old news
            _sender = new HilSender(data => _port.Write(data, 0, data.Length), Math.Max(512, baud / 100));
            Describe = name + " " + baud;
        }

        public string Describe { get; }
        public bool Open => _port.IsOpen;

        public static string[] Ports()
        {
            try
            {
                return System.IO.Ports.SerialPort.GetPortNames();
            }
            catch (Exception ex) when (ex is PlatformNotSupportedException or InvalidOperationException or System.IO.IOException or UnauthorizedAccessException)
            {
                return Array.Empty<string>();
            }
        }

        public int Read(byte[] buffer)
        {
            int available = _port.BytesToRead;   // throws when the cable has been pulled
            return available == 0 ? 0 : _port.Read(buffer, 0, Math.Min(buffer.Length, available));
        }

        public void Write(byte[] data) => _sender.Send(data);

        public void Dispose()
        {
            _sender.Dispose();
            try
            {
                _port.Dispose();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException)
            {
                // a port whose cable has been pulled fails to close: there is nothing left to close
            }
        }
    }
}
