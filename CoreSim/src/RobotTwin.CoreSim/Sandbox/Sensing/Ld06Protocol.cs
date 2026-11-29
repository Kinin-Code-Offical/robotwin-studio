using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Sandbox.Sensing
{
    /// <summary>
    /// [lidar-uart] The LD06's serial stream (LDROBOT's protocol): it sends by itself, without being asked, at 230 400 baud
    /// 8N1, a 47-byte packet for every 12 measurements: 0x54, 0x2C (version 1, 12 points), the speed (°/s), the first
    /// point's angle (0.01°), 12 × (distance mm, intensity), the last point's angle (0.01°), a timestamp (ms, wrapping at
    /// 30 000) and a CRC-8 (polynomial 0x4D) over the 46 bytes before it. All little-endian. A point with no return has
    /// distance 0 and intensity 0.
    /// </summary>
    public sealed class Ld06Encoder
    {
        public const int Baud = 230400;
        public const int PointsPerPacket = 12;
        public const int PacketLength = 47;

        private readonly List<(float AngleDeg, float Range, byte Intensity)> _points = new List<(float, float, byte)>(PointsPerPacket);

        /// <summary>One measurement; a whole packet when it is the twelfth, else null.</summary>
        public byte[]? Add(float angleDeg, float rangeM, byte intensity, double speedDegPerS, double timeS)
        {
            _points.Add((angleDeg, rangeM, intensity));
            if (_points.Count < PointsPerPacket) return null;
            var p = new byte[PacketLength];
            p[0] = 0x54;
            p[1] = 0x2C;
            Put(p, 2, (int)Math.Round(speedDegPerS));
            Put(p, 4, Angle(_points[0].AngleDeg));
            for (int i = 0; i < PointsPerPacket; i++)
            {
                var (_, range, strength) = _points[i];
                bool hit = !float.IsNaN(range);
                Put(p, 6 + 3 * i, hit ? (int)Math.Round(Math.Min(65535, range * 1000)) : 0);
                p[8 + 3 * i] = hit ? strength : (byte)0;
            }

            Put(p, 42, Angle(_points[PointsPerPacket - 1].AngleDeg));
            Put(p, 44, (int)(Math.Floor(timeS * 1000) % 30000));
            p[46] = Crc(p, 46);
            _points.Clear();
            return p;
        }

        public void Reset() => _points.Clear();

        private static int Angle(float deg)
        {
            double a = deg % 360.0;
            if (a < 0) a += 360;
            return (int)Math.Round(a * 100) % 36000;
        }

        private static void Put(byte[] p, int at, int value)
        {
            p[at] = (byte)(value & 0xFF);
            p[at + 1] = (byte)((value >> 8) & 0xFF);
        }

        private static readonly byte[] Table = BuildTable();

        private static byte[] BuildTable()
        {
            var t = new byte[256];
            for (int i = 0; i < 256; i++)
            {
                int c = i;
                for (int k = 0; k < 8; k++) c = (c & 0x80) != 0 ? ((c << 1) ^ 0x4D) & 0xFF : (c << 1) & 0xFF;
                t[i] = (byte)c;
            }

            return t;
        }

        /// <summary>The packet's CRC-8 (polynomial 0x4D, initial 0, MSB first) over its first <paramref name="length"/> bytes.</summary>
        public static byte Crc(byte[] data, int length)
        {
            byte crc = 0;
            for (int i = 0; i < length; i++) crc = Table[(crc ^ data[i]) & 0xFF];
            return crc;
        }
    }
}
