using System;
using System.Collections.Concurrent;
using System.Net.Sockets;

namespace RobotTwin.CoreSim.Hil
{
    /// <summary>[hil-seri] The line to a real board: reads never block (what has arrived so far), writes send at once.</summary>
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

    /// <summary>[hil-seri] A board on the network (an ESP32's Wi-Fi, a serial-to-TCP bridge): the same lines over TCP.</summary>
    public sealed class TcpHilTransport : IHilTransport
    {
        private readonly TcpClient _client;
        private readonly NetworkStream _stream;

        public TcpHilTransport(string host, int port, int timeoutMs = 2000)
        {
            _client = new TcpClient { NoDelay = true };
            var connect = _client.ConnectAsync(host, port);
            if (!connect.Wait(timeoutMs) || !_client.Connected)
            {
                _client.Dispose();
                throw new TimeoutException(host + ":" + port + " did not answer in " + timeoutMs + " ms");
            }

            _stream = _client.GetStream();
            Describe = host + ":" + port;
        }

        public string Describe { get; }
        public bool Open => _client.Connected;

        public int Read(byte[] buffer)
        {
            if (!_client.Connected || _client.Available == 0) return 0;
            return _stream.Read(buffer, 0, Math.Min(buffer.Length, _client.Available));
        }

        public void Write(byte[] data)
        {
            if (_client.Connected) _stream.Write(data, 0, data.Length);
        }

        public void Dispose()
        {
            _stream.Dispose();
            _client.Dispose();
        }
    }

    /// <summary>[hil-seri] A board on a serial port (USB): 8N1, no handshake; DTR is left low so an Uno does not reset on each open.</summary>
    public sealed class SerialHilTransport : IHilTransport
    {
        private readonly System.IO.Ports.SerialPort _port;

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
            int available = _port.IsOpen ? _port.BytesToRead : 0;
            return available == 0 ? 0 : _port.Read(buffer, 0, Math.Min(buffer.Length, available));
        }

        public void Write(byte[] data)
        {
            if (_port.IsOpen) _port.Write(data, 0, data.Length);
        }

        public void Dispose() => _port.Dispose();
    }
}
