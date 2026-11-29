using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Sandbox.Sensing
{
    /// <summary>
    /// [lidar-uart] An RPLIDAR A1's serial protocol (Slamtec's, 115 200 baud 8N1): a request is 0xA5 and a command byte (with
    /// a size, a payload and an XOR checksum when the command's top bit is set); an answer starts with a descriptor (0xA5
    /// 0x5A, a 30-bit length with a 2-bit send mode, a data type). SCAN (0x20, or FORCE_SCAN 0x21) answers once and then
    /// sends a 5-byte node for every measurement until STOP (0x25) or RESET (0x40): quality and the start-of-turn flag S
    /// with its complement, the check bit and the angle in 1/64°, the distance in 1/4 mm (0: no return). GET_INFO (0x50),
    /// GET_HEALTH (0x52) and GET_SAMPLERATE (0x59) answer once. In the standard SCAN the A1 measures 2000 times a second
    /// (500 µs each), which its 5-byte nodes fill 87 % of the line with. EXPRESS_SCAN (0x82) is not answered here.
    /// </summary>
    public sealed class RplidarA1
    {
        public const int Baud = 115200;
        public const double StandardSampleRate = 2000, ExpressSampleRate = 4000;

        public RplidarA1(uint serial) => _serial = serial;

        private readonly uint _serial;
        private readonly List<byte> _request = new List<byte>();

        /// <summary>Sending measurements (after SCAN, until STOP or RESET).</summary>
        public bool Scanning { get; private set; }

        /// <summary>The next node starts a new turn.</summary>
        private bool _newTurn = true;

        private float _lastAngle = float.NaN;

        /// <summary>Raised when SCAN starts or stops (the sample rate of the scan mode, 0 when stopped).</summary>
        public event Action<double>? ScanModeChanged;

        /// <summary>A byte from the host: the answer to a request it completes (null: none, or not yet).</summary>
        public byte[]? Receive(byte b)
        {
            if (_request.Count == 0 && b != 0xA5) return null;   // outside a request: ignored, as the device does
            _request.Add(b);
            if (_request.Count < 2) return null;
            byte cmd = _request[1];
            if ((cmd & 0x80) != 0)
            {
                // a request with a payload: size, payload, checksum (XOR of every byte before it)
                if (_request.Count < 3) return null;
                int size = _request[2];
                if (_request.Count < 3 + size + 1) return null;
                byte check = 0;
                for (int i = 0; i < 3 + size; i++) check ^= _request[i];
                bool ok = check == _request[3 + size];
                _request.Clear();
                return ok ? Answer(cmd) : null;
            }

            _request.Clear();
            return Answer(cmd);
        }

        /// <summary>Forgets a half-received request and stops (power lost).</summary>
        public void Reset()
        {
            _request.Clear();
            SetScanning(false);
        }

        private void SetScanning(bool on)
        {
            if (Scanning == on) return;
            Scanning = on;
            _newTurn = true;
            _lastAngle = float.NaN;
            ScanModeChanged?.Invoke(on ? StandardSampleRate : 0);
        }

        private static byte[] Descriptor(int length, int mode, byte type) =>
            new byte[] { 0xA5, 0x5A, (byte)length, (byte)(length >> 8), (byte)(length >> 16), (byte)(((length >> 24) & 0x3F) | (mode << 6)), type };

        private byte[]? Answer(byte cmd)
        {
            switch (cmd)
            {
                case 0x20:   // SCAN
                case 0x21:   // FORCE_SCAN
                    SetScanning(true);
                    return Descriptor(5, 1, 0x81);
                case 0x25:   // STOP
                case 0x40:   // RESET
                    SetScanning(false);
                    return null;
                case 0x50:   // GET_INFO: model, firmware minor and major, hardware, a 16-byte serial number
                {
                    var d = Descriptor(20, 0, 0x04);
                    var a = new byte[d.Length + 20];
                    d.CopyTo(a, 0);
                    a[7] = 0x18;   // A1M8
                    a[8] = 29;
                    a[9] = 1;      // firmware 1.29
                    a[10] = 7;     // hardware 7
                    for (int i = 0; i < 16; i++) a[11 + i] = (byte)(_serial >> (8 * (i % 4)) ^ (uint)(i * 0x3D));
                    return a;
                }

                case 0x52:   // GET_HEALTH: status 0 (good), error code 0
                {
                    var d = Descriptor(3, 0, 0x06);
                    var a = new byte[d.Length + 3];
                    d.CopyTo(a, 0);
                    return a;
                }

                case 0x59:   // GET_SAMPLERATE: µs a measurement in the standard and the express scan
                {
                    var d = Descriptor(4, 0, 0x15);
                    var a = new byte[d.Length + 4];
                    d.CopyTo(a, 0);
                    int ts = (int)Math.Round(1e6 / StandardSampleRate), te = (int)Math.Round(1e6 / ExpressSampleRate);
                    a[7] = (byte)ts;
                    a[8] = (byte)(ts >> 8);
                    a[9] = (byte)te;
                    a[10] = (byte)(te >> 8);
                    return a;
                }

                default:
                    return null;   // EXPRESS_SCAN and the rest: no answer here
            }
        }

        /// <summary>One measurement as the 5-byte node SCAN sends (null while not scanning).</summary>
        public byte[]? Node(float angleDeg, float rangeM, byte intensity)
        {
            if (!Scanning) return null;
            bool start = _newTurn || (!float.IsNaN(_lastAngle) && angleDeg < _lastAngle);
            _newTurn = false;
            _lastAngle = angleDeg;
            bool hit = !float.IsNaN(rangeM);
            int quality = hit ? Math.Max(1, Math.Min(63, intensity >> 2)) : 0;
            double a = angleDeg % 360.0;
            if (a < 0) a += 360;
            int angleQ6 = (int)Math.Round(a * 64) & 0x7FFF;
            int distQ2 = hit ? (int)Math.Round(Math.Min(16383.75, rangeM * 1000) * 4) : 0;
            return new[]
            {
                (byte)(quality << 2 | (start ? 0 : 2) | (start ? 1 : 0)),
                (byte)((angleQ6 & 0x7F) << 1 | 1),
                (byte)(angleQ6 >> 7),
                (byte)distQ2,
                (byte)(distQ2 >> 8)
            };
        }
    }
}
