using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Sandbox.Sensing
{
    /// <summary>
    /// [lidar-uart] An RPLIDAR A1's serial protocol (Slamtec's, 115 200 baud 8N1): a request is 0xA5 and a command byte (with
    /// a size, a payload and an XOR checksum when the command's top bit is set); an answer starts with a descriptor (0xA5
    /// 0x5A, a 30-bit length with a 2-bit send mode, a data type). GET_INFO (0x50), GET_HEALTH (0x52), GET_SAMPLERATE (0x59)
    /// and GET_LIDAR_CONF (0x84: its scan modes, their sample time, range, answer type and name, and the typical one) answer
    /// once. Its three scan modes, as firmware 1.29's:
    /// <list type="bullet">
    /// <item>Standard (SCAN 0x20 / FORCE_SCAN 0x21): 2000 measurements a second, each a 5-byte node: quality and the
    /// start-of-turn flag S with its complement, the check bit and the angle in 1/64°, the distance in 1/4 mm (0: none).</item>
    /// <item>Express (EXPRESS_SCAN 0x82, working mode 0 or 1): 4000 a second in 84-byte capsules of 32: the sync nibbles
    /// 0xA/0x5 with a checksum (XOR of bytes 2–83), the turret's start angle (1/64°, the top bit on the first capsule after
    /// the start), 16 cabins of two distances (mm, 14 bits) with their 6-bit angle offsets (1/8°). A host reads a capsule's
    /// angles between its start angle and the next capsule's, less each offset.</item>
    /// <item>Boost (EXPRESS_SCAN working mode 2): 8000 a second in 132-byte ultra capsules of 96: 32 words of a 12-bit
    /// distance on a variable scale and two 10-bit signed differences from it and from the next word's. A host takes the
    /// angle compensation from the distance (Slamtec's formula, 8° less about 24 mm / distance) as there is no offset.</item>
    /// </list>
    /// STOP (0x25) or RESET (0x40) ends a scan. The bearing a triangulation scanner measures differs from its turret's
    /// angle by that compensation; the express capsule carries it per point, the ultra capsule leaves it to the host's
    /// formula, the standard node has the bearing itself.
    /// </summary>
    public sealed class RplidarA1
    {
        public const int Baud = 115200;
        public const double StandardSampleRate = 2000, ExpressSampleRate = 4000, BoostSampleRate = 8000;

        /// <summary>The scan modes GET_LIDAR_CONF lists (their ids), as an A1 with firmware 1.29 has them.</summary>
        public enum ScanMode { Standard = 0, Express = 1, Boost = 2 }

        public const ScanMode TypicalMode = ScanMode.Boost;

        public RplidarA1(uint serial) => _serial = serial;

        private readonly uint _serial;
        private readonly List<byte> _request = new List<byte>();

        /// <summary>Sending measurements (after a scan request, until STOP or RESET).</summary>
        public bool Scanning { get; private set; }

        public ScanMode Mode { get; private set; }

        /// <summary>The next node starts a new turn.</summary>
        private bool _newTurn = true;

        private float _lastAngle = float.NaN;

        /// <summary>Raised when a scan starts or stops (the sample rate of the scan mode, 0 when stopped).</summary>
        public event Action<double>? ScanModeChanged;

        public static double SampleRateOf(ScanMode mode) =>
            mode == ScanMode.Boost ? BoostSampleRate : mode == ScanMode.Express ? ExpressSampleRate : StandardSampleRate;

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
                var payload = _request.GetRange(3, size).ToArray();
                _request.Clear();
                return ok ? Answer(cmd, payload) : null;
            }

            _request.Clear();
            return Answer(cmd, Array.Empty<byte>());
        }

        /// <summary>Forgets a half-received request and stops (power lost).</summary>
        public void Reset()
        {
            _request.Clear();
            SetScanning(false, ScanMode.Standard);
        }

        private void SetScanning(bool on, ScanMode mode)
        {
            if (Scanning == on && (!on || Mode == mode)) return;
            Scanning = on;
            Mode = mode;
            _newTurn = true;
            _lastAngle = float.NaN;
            _samples.Clear();
            _firstCapsule = true;
            ScanModeChanged?.Invoke(on ? SampleRateOf(mode) : 0);
        }

        private static byte[] Descriptor(int length, int mode, byte type) =>
            new byte[] { 0xA5, 0x5A, (byte)length, (byte)(length >> 8), (byte)(length >> 16), (byte)(((length >> 24) & 0x3F) | (mode << 6)), type };

        private static byte[] Single(byte type, byte[] data)
        {
            var d = Descriptor(data.Length, 0, type);
            var a = new byte[d.Length + data.Length];
            d.CopyTo(a, 0);
            data.CopyTo(a, d.Length);
            return a;
        }

        private byte[]? Answer(byte cmd, byte[] payload)
        {
            switch (cmd)
            {
                case 0x20:   // SCAN
                case 0x21:   // FORCE_SCAN
                    SetScanning(true, ScanMode.Standard);
                    return Descriptor(5, 1, 0x81);
                case 0x82:   // EXPRESS_SCAN: working mode (0: the legacy express scan), flags, a parameter
                {
                    int working = payload.Length > 0 ? payload[0] : 0;
                    if (working > (int)ScanMode.Boost) return null;
                    var mode = working == (int)ScanMode.Boost ? ScanMode.Boost : ScanMode.Express;
                    SetScanning(true, mode);
                    return mode == ScanMode.Boost ? Descriptor(UltraCapsuleSize, 1, 0x84) : Descriptor(CapsuleSize, 1, 0x82);
                }

                case 0x25:   // STOP
                case 0x40:   // RESET
                    SetScanning(false, ScanMode.Standard);
                    return null;
                case 0x50:   // GET_INFO: model, firmware minor and major, hardware, a 16-byte serial number
                {
                    var a = new byte[20];
                    a[0] = 0x18;   // A1M8
                    a[1] = 29;
                    a[2] = 1;      // firmware 1.29
                    a[3] = 7;      // hardware 7
                    for (int i = 0; i < 16; i++) a[4 + i] = (byte)(_serial >> (8 * (i % 4)) ^ (uint)(i * 0x3D));
                    return Single(0x04, a);
                }

                case 0x52:   // GET_HEALTH: status 0 (good), error code 0
                    return Single(0x06, new byte[3]);
                case 0x59:   // GET_SAMPLERATE: µs a measurement in the standard and the express scan
                {
                    int ts = (int)Math.Round(1e6 / StandardSampleRate), te = (int)Math.Round(1e6 / ExpressSampleRate);
                    return Single(0x15, new[] { (byte)ts, (byte)(ts >> 8), (byte)te, (byte)(te >> 8) });
                }

                case 0x84:   // GET_LIDAR_CONF: the type (u32) and for a scan mode's entry its id (u16)
                {
                    if (payload.Length < 4) return null;
                    uint type = (uint)(payload[0] | payload[1] << 8 | payload[2] << 16 | payload[3] << 24);
                    int id = payload.Length >= 6 ? payload[4] | payload[5] << 8 : 0;
                    var data = new List<byte> { payload[0], payload[1], payload[2], payload[3] };
                    data.AddRange(Conf(type, id));
                    return Single(0x20, data.ToArray());
                }

                default:
                    return null;
            }
        }

        /// <summary>GET_LIDAR_CONF's entries: Slamtec's config types (0x70 count, 0x71 µs a sample in Q8, 0x74 range in m Q8, 0x75 answer type, 0x7C typical, 0x7F name).</summary>
        private static byte[] Conf(uint type, int id)
        {
            static byte[] U32(uint v) => new[] { (byte)v, (byte)(v >> 8), (byte)(v >> 16), (byte)(v >> 24) };
            bool known = id >= 0 && id <= (int)ScanMode.Boost;
            var mode = (ScanMode)id;
            switch (type)
            {
                case 0x70: return new byte[] { 3, 0 };   // SCAN_MODE_COUNT
                case 0x71: return known ? U32((uint)Math.Round(1e6 / SampleRateOf(mode) * 256)) : Array.Empty<byte>();   // US_PER_SAMPLE
                case 0x74: return known ? U32(12u << 8) : Array.Empty<byte>();   // MAX_DISTANCE: 12 m
                case 0x75: return known ? new[] { mode == ScanMode.Boost ? (byte)0x84 : mode == ScanMode.Express ? (byte)0x82 : (byte)0x81 } : Array.Empty<byte>();
                case 0x7C: return new[] { (byte)TypicalMode, (byte)0 };   // SCAN_MODE_TYPICAL
                case 0x7F:   // SCAN_MODE_NAME
                    if (!known) return Array.Empty<byte>();
                    var name = System.Text.Encoding.ASCII.GetBytes(mode + "\0");
                    return name;
                default: return Array.Empty<byte>();
            }
        }

        /// <summary>
        /// One measurement: its bearing and range from the axis, its strength and the turret's angle when it was taken. The
        /// bytes to send: a node in the standard scan, a capsule once one is complete in the others (null: nothing yet).
        /// </summary>
        public byte[]? Measure(float bearingDeg, float rangeM, byte intensity, float turretDeg)
        {
            if (!Scanning) return null;
            if (Mode == ScanMode.Standard) return Node(bearingDeg, rangeM, intensity, turretDeg);
            int per = Mode == ScanMode.Boost ? 96 : 32;
            // a capsule goes once the next one's first measurement is taken: its start angle (and an ultra capsule's next
            // distance) are in this one's decoding
            if (_samples.Count == per)
            {
                var next = (turretDeg, Mm(rangeM));
                var capsule = Mode == ScanMode.Boost ? Ultra(next) : Capsule(next);
                _samples.Clear();
                _samples.Add((bearingDeg, rangeM, turretDeg));
                return capsule;
            }

            _samples.Add((bearingDeg, rangeM, turretDeg));
            return null;
        }

        /// <summary>
        /// One measurement as the 5-byte node SCAN sends (null while not scanning): the bearing in it, the start-of-turn
        /// flag where the turret passes its zero.
        /// </summary>
        public byte[]? Node(float angleDeg, float rangeM, byte intensity, float turretDeg)
        {
            if (!Scanning) return null;
            bool start = _newTurn || (!float.IsNaN(_lastAngle) && turretDeg < _lastAngle);
            _newTurn = false;
            _lastAngle = turretDeg;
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

        // ================================================================ capsules

        public const int CapsuleSize = 84, UltraCapsuleSize = 132;

        private readonly List<(float Bearing, float Range, float Turret)> _samples = new List<(float, float, float)>();
        private bool _firstCapsule = true;

        private static int Mm(float rangeM) => float.IsNaN(rangeM) ? 0 : (int)Math.Round(Math.Min(16383, rangeM * 1000.0));

        private static int Q6(double deg)
        {
            deg %= 360;
            if (deg < 0) deg += 360;
            return (int)Math.Round(deg * 64) % (360 * 64);
        }

        private byte[] Header(int size, double startDeg)
        {
            var c = new byte[size];
            int start = Q6(startDeg) | (_firstCapsule ? 0x8000 : 0);
            _firstCapsule = false;
            c[2] = (byte)start;
            c[3] = (byte)(start >> 8);
            return c;
        }

        private static void Seal(byte[] c)
        {
            byte sum = 0;
            for (int i = 2; i < c.Length; i++) sum ^= c[i];
            c[0] = (byte)(0xA0 | (sum & 0xF));
            c[1] = (byte)(0x50 | (sum >> 4));
        }

        /// <summary>An express capsule of the 32 measurements taken: each point's offset from its turret angle explicit.</summary>
        private byte[] Capsule((float Turret, int Mm) next)
        {
            var c = Header(CapsuleSize, _samples[0].Turret);
            int startQ6 = Q6(_samples[0].Turret), nextQ6 = Q6(next.Turret);
            // the driver steps the angle by (Δ << 3) in Q16 a point: 32 a capsule
            int prev = startQ6 << 2, cur = nextQ6 << 2, diff = cur - prev;
            if (prev > cur) diff += 360 << 8;
            int inc = diff << 3, raw = prev << 8;
            for (int cabin = 0; cabin < 16; cabin++)
            {
                int[] dist = new int[2], off = new int[2];
                for (int j = 0; j < 2; j++)
                {
                    var s = _samples[cabin * 2 + j];
                    dist[j] = Mm(s.Range);
                    if (dist[j] > 0)
                    {
                        double rawDeg = raw / 65536.0, delta = rawDeg - s.Bearing;
                        delta -= 360 * Math.Round(delta / 360);
                        off[j] = Math.Max(0, Math.Min(63, (int)Math.Round(delta * 8)));
                    }

                    raw += inc;
                }

                int o = 4 + cabin * 5;
                int d1 = dist[0] << 2 | off[0] >> 4 & 3, d2 = dist[1] << 2 | off[1] >> 4 & 3;
                c[o] = (byte)d1;
                c[o + 1] = (byte)(d1 >> 8);
                c[o + 2] = (byte)d2;
                c[o + 3] = (byte)(d2 >> 8);
                c[o + 4] = (byte)(off[0] & 0xF | (off[1] & 0xF) << 4);
            }

            Seal(c);
            return c;
        }

        // the variable scale of an ultra capsule's 12-bit distance: Slamtec's levels (source bits 9, 11, 12, 14)
        private static readonly int[] ScaledBase = { 3328, 1792, 1280, 512, 0 };
        private static readonly int[] ScaleLevel = { 4, 3, 2, 1, 0 };
        private static readonly int[] TargetBase = { 1 << 14, 1 << 12, 1 << 11, 1 << 9, 0 };

        /// <summary>A 12-bit scaled distance back to mm, and its scale (the driver's varbitscale decode).</summary>
        public static int ScaleDecode(int scaled, out int level)
        {
            for (int i = 0; i < ScaledBase.Length; i++)
            {
                int remain = scaled - ScaledBase[i];
                if (remain >= 0)
                {
                    level = ScaleLevel[i];
                    return TargetBase[i] + (remain << level);
                }
            }

            level = 0;
            return 0;
        }

        /// <summary>A distance (mm) to the nearest 12-bit scaled value.</summary>
        public static int ScaleEncode(int mm)
        {
            if (mm <= 0) return 0;
            for (int i = 0; i < TargetBase.Length; i++)
            {
                if (mm < TargetBase[i]) continue;
                int s = ScaleLevel[i];
                int scaled = ScaledBase[i] + ((mm - TargetBase[i] + (s > 0 ? 1 << (s - 1) : 0)) >> s);
                return Math.Min(4095, scaled);
            }

            return 0;
        }

        /// <summary>A Boost scan's ultra capsule of the 96 measurements taken.</summary>
        private byte[] Ultra((float Turret, int Mm) next)
        {
            var c = Header(UltraCapsuleSize, _samples[0].Turret);
            var major = new int[33];
            for (int i = 0; i < 32; i++) major[i] = ScaleEncode(Mm(_samples[i * 3].Range));
            major[32] = ScaleEncode(next.Mm);   // the next capsule's first word: this one's last difference counts from it
            for (int cabin = 0; cabin < 32; cabin++)
            {
                int m1 = ScaleDecode(major[cabin], out int lvl1), m2 = ScaleDecode(major[cabin + 1], out int lvl2);
                int base1 = m1, base2 = m2;
                if (m1 == 0 && m2 != 0)
                {
                    base1 = m2;
                    lvl1 = lvl2;
                }

                int p1 = Predict(Mm(_samples[cabin * 3 + 1].Range), base1, lvl1);
                int p2 = Predict(Mm(_samples[cabin * 3 + 2].Range), base2, lvl2);
                uint word = (uint)(major[cabin] & 0xFFF) | (uint)(p1 & 0x3FF) << 12 | (uint)(p2 & 0x3FF) << 22;
                int o = 4 + cabin * 4;
                c[o] = (byte)word;
                c[o + 1] = (byte)(word >> 8);
                c[o + 2] = (byte)(word >> 16);
                c[o + 3] = (byte)(word >> 24);
            }

            Seal(c);
            return c;
        }

        /// <summary>A distance as its signed 10-bit difference from a base at the base's scale (0x1FF: none, or out of reach).</summary>
        private static int Predict(int mm, int baseMm, int level)
        {
            if (mm <= 0) return 0x1FF;
            int step = 1 << level;
            int p = (int)Math.Round((mm - baseMm) / (double)step);
            return p < -511 || p > 510 ? 0x1FF : p;
        }
    }
}
