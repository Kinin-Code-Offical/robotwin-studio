using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox.Sensing;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [lidar-uart] An RPLIDAR A1's three scan modes read back by Slamtec's own decoding (ported from rplidar_sdk's
    /// dataunpacker handler_capsules.cpp, line for line): the points land where the scanner saw them.
    /// </summary>
    public class RplidarModeTests
    {
        private readonly ITestOutputHelper _out;

        public RplidarModeTests(ITestOutputHelper output) => _out = output;

        /// <summary>A wall across the front at x = 0.9 m, the scanner at the origin.</summary>
        private static (double, double) Wall(Vec3 o, Vec3 d, double max)
        {
            if (d.X <= 1e-9) return (double.PositiveInfinity, 0);
            double t = (0.9 - o.X) / d.X;
            return t > 0 && t <= max ? (t, 0.8) : (double.PositiveInfinity, 0);
        }

        /// <summary>
        /// The bearing a triangulation A1 measures differs from its turret's angle by Slamtec's compensation: 8° less
        /// about 24 mm / distance (the driver's k1 = 98361 in Q2 mm), as the scanner's off-axis laser gives it.
        /// </summary>
        [Fact]
        public void ATriangulationScannersBearingFollowsSlamtecsCompensation()
        {
            var pairs = new List<(double Comp, double Sdk)>();   // [d21-1b]
            foreach (double wall in new[] { 0.25, 0.5, 1.0, 3.0, 8.0 })
            {
                var spec = LidarSpec.A1;
                spec.RangeNoiseFraction = 0;
                spec.RangeNoiseFloor = 0;
                spec.Resolution = 0;
                var sc = new LidarScanner(spec, 5.5);
                var got = new List<(float Bearing, float Range, float Turret)>();
                sc.Measured = (b, r, i, t, turret) => got.Add((b, r, turret));
                sc.Advance(0, 0.002, Vec3.Zero, Quat.Identity, (o, d, max) =>
                    d.X <= 1e-9 ? (double.PositiveInfinity, 0) : ((wall - o.X) / d.X, 0.8));
                var s = got.First(g => !float.IsNaN(g.Range));
                double comp = s.Turret - s.Bearing;
                comp -= 360 * Math.Round(comp / 360);
                int distQ2 = (int)Math.Round(s.Range * 4000);
                int k2 = 98361 / distQ2;
                double sdk = (8 * Math.PI * 65536 / 180 - (k2 << 6) - k2 * k2 * k2 / 98304) / 65536 * 180 / Math.PI;
                _out.WriteLine($"wall {wall} m: range {s.Range:F4} m, turret − bearing {comp:F3}°, Slamtec {sdk:F3}°");
                pairs.Add((comp, sdk));
                Assert.InRange(comp - sdk, -0.08, 0.08);
            }

            var off = pairs.OrderByDescending(x => Math.Abs(x.Comp - x.Sdk)).First();
            ValidationRecord.Cells("el.lidar-compensation",
                ValidationRecord.Text("{0}–{1}°", "{0}–{1}°", ValidationRecord.Num(pairs.Min(x => x.Sdk), "0.000"), ValidationRecord.Num(pairs.Max(x => x.Sdk), "0.000")),
                ValidationRecord.Text("{0}–{1}°", "{0}–{1}°", ValidationRecord.Num(pairs.Min(x => x.Comp), "0.000"), ValidationRecord.Num(pairs.Max(x => x.Comp), "0.000")),
                ValidationRecord.Text("en çok {0}°", "at most {0}°", ValidationRecord.Num(off.Comp - off.Sdk, "+0.000")), ValidationRecord.Cell.Of("—"));
        }

        private static List<(double Deg, double Mm)> Run(RplidarA1.ScanMode mode, out RplidarA1 a1, out int capsules)
        {
            var spec = LidarSpec.A1;
            var sc = new LidarScanner(spec, 5.5, 0, 7);
            a1 = new RplidarA1(1);
            var dev = a1;
            dev.ScanModeChanged += rate => sc.SetSampleRate(rate);
            var stream = new List<byte>();
            void Send(params byte[] req)
            {
                foreach (byte b in req)
                    if (dev.Receive(b) is { } answer)
                        stream.AddRange(answer);
            }

            if (mode == RplidarA1.ScanMode.Standard) Send(0xA5, 0x20);
            else
            {
                var r = new List<byte> { 0xA5, 0x82, 5, (byte)mode, 0, 0, 0, 0 };
                r.Add(r.Aggregate((byte)0, (x, y) => (byte)(x ^ y)));
                Send(r.ToArray());
            }

            sc.Measured = (b, r, i, t, turret) =>
            {
                if (dev.Measure(b, r, i, turret) is { } bytes) stream.AddRange(bytes);
            };
            for (int i = 0; i < 400; i++) sc.Advance(i * 1e-3, 1e-3, Vec3.Zero, Quat.Identity, Wall);
            Assert.Equal(new byte[] { 0xA5, 0x5A }, stream.Take(2).ToArray());
            var body = stream.Skip(7).ToArray();
            var points = new List<(double, double)>();
            capsules = 0;
            if (mode == RplidarA1.ScanMode.Standard)
            {
                for (int i = 0; i + 5 <= body.Length; i += 5)
                    points.Add((((body[i + 1] >> 1) | body[i + 2] << 7) / 64.0, (body[i + 3] | body[i + 4] << 8) / 4.0));
                return points;
            }

            int size = mode == RplidarA1.ScanMode.Boost ? 132 : 84;
            byte[]? prev = null;
            for (int i = 0; i + size <= body.Length; i += size)
            {
                var cap = body.Skip(i).Take(size).ToArray();
                Assert.Equal(0xA, cap[0] >> 4);
                Assert.Equal(0x5, cap[1] >> 4);
                byte sum = 0;
                for (int k = 2; k < size; k++) sum ^= cap[k];
                Assert.Equal((byte)((cap[0] & 0xF) | (cap[1] << 4)), sum);
                if (capsules == 0) Assert.NotEqual(0, (cap[2] | cap[3] << 8) & 0x8000);   // the first after the start
                else Assert.Equal(0, (cap[2] | cap[3] << 8) & 0x8000);
                capsules++;
                if (prev != null)
                {
                    if (mode == RplidarA1.ScanMode.Boost) Ultra(prev, cap, points);
                    else Express(prev, cap, points);
                }

                prev = cap;
            }

            return points;
        }

        // ---- Slamtec's decoding (rplidar_sdk, handler_capsules.cpp), as it reads the bytes

        private static void Express(byte[] p, byte[] c, List<(double, double)> points)
        {
            int cur = ((c[2] | c[3] << 8) & 0x7FFF) << 2, prev = ((p[2] | p[3] << 8) & 0x7FFF) << 2;
            int diff = cur - prev;
            if (prev > cur) diff += 360 << 8;
            int inc = diff << 3, raw = prev << 8;
            for (int pos = 0; pos < 16; pos++)
            {
                int o = 4 + pos * 5;
                int da1 = p[o] | p[o + 1] << 8, da2 = p[o + 2] | p[o + 3] << 8, off = p[o + 4];
                int[] dist = { da1 & 0xFFFC, da2 & 0xFFFC };
                int[] offset = { (off & 0xF) | ((da1 & 0x3) << 4), (off >> 4) | ((da2 & 0x3) << 4) };
                for (int j = 0; j < 2; j++)
                {
                    int a = (raw - (offset[j] << 13)) >> 10;
                    raw += inc;
                    if (a < 0) a += 360 << 6;
                    if (a >= 360 << 6) a -= 360 << 6;
                    points.Add((a / 64.0, dist[j] / 4.0));
                }
            }
        }

        private static uint Word(byte[] b, int pos) => (uint)(b[4 + pos * 4] | b[5 + pos * 4] << 8 | b[6 + pos * 4] << 16 | b[7 + pos * 4] << 24);

        private static void Ultra(byte[] p, byte[] c, List<(double, double)> points)
        {
            int cur = ((c[2] | c[3] << 8) & 0x7FFF) << 2, prev = ((p[2] | p[3] << 8) & 0x7FFF) << 2;
            int diff = cur - prev;
            if (prev > cur) diff += 360 << 8;
            int inc = (diff << 3) / 3, raw = prev << 8;
            for (int pos = 0; pos < 32; pos++)
            {
                uint w = Word(p, pos);
                int major = (int)(w & 0xFFF);
                int p1 = (int)(w << 10) >> 22, p2 = (int)w >> 22;
                int major2 = (int)((pos == 31 ? Word(c, 0) : Word(p, pos + 1)) & 0xFFF);
                major = RplidarA1.ScaleDecode(major, out int l1);
                major2 = RplidarA1.ScaleDecode(major2, out int l2);
                int b1 = major, b2 = major2;
                if (major == 0 && major2 != 0)
                {
                    b1 = major2;
                    l1 = l2;
                }

                int[] q2 = new int[3];
                q2[0] = major << 2;
                q2[1] = p1 == unchecked((int)0xFFFFFE00) || p1 == 0x1FF ? 0 : ((p1 << l1) + b1) << 2;
                q2[2] = p2 == unchecked((int)0xFFFFFE00) || p2 == 0x1FF ? 0 : ((p2 << l2) + b2) << 2;
                for (int j = 0; j < 3; j++)
                {
                    int off = (int)(7.5 * 3.1415926535 * (1 << 16) / 180.0);
                    if (q2[j] >= 50 * 4)
                    {
                        int k2 = 98361 / q2[j];
                        off = (int)(8 * 3.1415926535 * (1 << 16) / 180) - (k2 << 6) - k2 * k2 * k2 / 98304;
                    }

                    int a = (raw - (int)(off * 180 / 3.14159265)) >> 10;
                    raw += inc;
                    if (a < 0) a += 360 << 6;
                    if (a >= 360 << 6) a -= 360 << 6;
                    points.Add((a / 64.0, q2[j] / 4.0));
                }
            }
        }

        /// <summary>
        /// Every mode at its own rate, and every point of the wall where the wall is: x = d·cos(bearing) is 0.9 m across
        /// ±40° (a bearing off by the 6–7° compensation would put the wall's points at x 0.9 ± 0.1 m there).
        /// </summary>
        [Theory]
        [InlineData(RplidarA1.ScanMode.Standard, 2000)]
        [InlineData(RplidarA1.ScanMode.Express, 4000)]
        [InlineData(RplidarA1.ScanMode.Boost, 8000)]
        public void EveryScanModeReadsTheWallWhereItIs(RplidarA1.ScanMode mode, int rate)
        {
            var points = Run(mode, out var a1, out int capsules);
            Assert.Equal(mode, a1.Mode);
            int expected = (int)(rate * 0.4);
            _out.WriteLine($"{mode}: {points.Count} points in 0.4 s ({capsules} capsules), {expected} measured");
            Assert.InRange(points.Count, expected * 0.9, expected * 1.01);
            var wall = points.Where(p => p.Mm > 0 && (p.Deg < 40 || p.Deg > 320)).Select(p =>
            {
                double b = p.Deg * Math.PI / 180;
                return (X: p.Mm * Math.Cos(b), Deg: p.Deg > 180 ? p.Deg - 360 : p.Deg);
            }).ToList();
            Assert.True(wall.Count > expected / 20, $"{wall.Count} wall points");
            double rms = Math.Sqrt(wall.Average(w => (w.X - 900) * (w.X - 900)));
            double meanX = wall.Average(w => w.X);
            _out.WriteLine($"  wall: {wall.Count} points, mean x {meanX:F1} mm, rms {rms:F1} mm");
            ValidationRecord.Gather("el.lidar-modes", (int)mode, 3, (Mean: meanX, Rms: rms), r =>   // [d21-1b] standard, Express, Boost
            {
                var far = r.OrderByDescending(x => Math.Abs(x.Mean - 900)).First();
                ValidationRecord.Cells("el.lidar-modes", ValidationRecord.Cell.Of("x = 900 mm"),
                    ValidationRecord.Text("{0}–{1} mm (saçılma {2}–{3} mm)", "{0}–{1} mm (spread {2}–{3} mm)", ValidationRecord.Num(r.Min(x => x.Mean), "0.0"), ValidationRecord.Num(r.Max(x => x.Mean), "0.0"),
                        ValidationRecord.Num(r.Min(x => x.Rms), "0.0"), ValidationRecord.Num(r.Max(x => x.Rms), "0.0")),
                    new ValidationRecord.Cell(far.Mean - 900, "+0.0", "mm"), new ValidationRecord.Cell((far.Mean / 900 - 1) * 100, "+0.00", "", true));
            });
            Assert.InRange(meanX, 895, 905);
            Assert.InRange(rms, 0, 16);   // the A1's 1 % noise (≈ 9–12 mm) and the scale's steps, no angle error on top
        }

        [Fact]
        public void TheConfigListsTheThreeModesAsFirmware129()
        {
            var a1 = new RplidarA1(1);
            byte[] Conf(uint type, int id = -1)
            {
                var r = new List<byte> { 0xA5, 0x84, (byte)(id >= 0 ? 6 : 4), (byte)type, (byte)(type >> 8), (byte)(type >> 16), (byte)(type >> 24) };
                if (id >= 0) r.AddRange(new[] { (byte)id, (byte)(id >> 8) });
                r.Add(r.Aggregate((byte)0, (x, y) => (byte)(x ^ y)));
                byte[]? answer = null;
                foreach (byte b in r) answer = a1.Receive(b) ?? answer;
                Assert.NotNull(answer);
                Assert.Equal(0x20, answer![6]);
                Assert.Equal(type, BitConverter.ToUInt32(answer, 7));
                Assert.Equal(answer.Length - 7, answer[2] | answer[3] << 8);
                return answer.Skip(11).ToArray();
            }

            Assert.Equal(3, BitConverter.ToUInt16(Conf(0x70), 0));
            Assert.Equal(2, BitConverter.ToUInt16(Conf(0x7C), 0));   // Boost, the typical one
            Assert.Equal("Standard", System.Text.Encoding.ASCII.GetString(Conf(0x7F, 0)).TrimEnd('\0'));
            Assert.Equal("Express", System.Text.Encoding.ASCII.GetString(Conf(0x7F, 1)).TrimEnd('\0'));
            Assert.Equal("Boost", System.Text.Encoding.ASCII.GetString(Conf(0x7F, 2)).TrimEnd('\0'));
            Assert.Equal(new[] { 500.0, 250.0, 125.0 }, new[] { 0, 1, 2 }.Select(m => BitConverter.ToUInt32(Conf(0x71, m), 0) / 256.0));
            Assert.Equal(12u, BitConverter.ToUInt32(Conf(0x74, 2), 0) >> 8);
            Assert.Equal(new byte[] { 0x81, 0x82, 0x84 }, new[] { 0, 1, 2 }.Select(m => Conf(0x75, m)[0]).ToArray());
            ValidationRecord.Cells("el.lidar-conf", ValidationRecord.Cell.Of("500 / 250 / 125 µs, 12 m, 81/82/84"),   // [d21-1b] what it answers, read back
                ValidationRecord.Cell.Of(string.Join(" / ", new[] { 0, 1, 2 }.Select(m => (BitConverter.ToUInt32(Conf(0x71, m), 0) / 256.0).ToString("0", System.Globalization.CultureInfo.InvariantCulture))) + " µs, " +
                    (BitConverter.ToUInt32(Conf(0x74, 2), 0) >> 8) + " m, " + string.Join("/", new[] { 0, 1, 2 }.Select(m => Conf(0x75, m)[0].ToString("X2")))),
                ValidationRecord.Cell.Of("0"), ValidationRecord.Cell.Of("—"));
        }

        [Fact]
        public void TheVariableScaleRoundTripsToItsStep()
        {
            foreach (int mm in new[] { 1, 300, 511, 512, 513, 1500, 2047, 2048, 3000, 4095, 4096, 9000, 16383, 16384, 20000 })
            {
                int back = RplidarA1.ScaleDecode(RplidarA1.ScaleEncode(mm), out int level);
                Assert.InRange(Math.Abs(back - mm), 0, (1 << level) / 2 + 1);
            }
        }
    }
}
