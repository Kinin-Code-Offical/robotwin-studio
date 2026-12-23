using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Formats;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[esp-kamera] The JPEG files a camera's sketch gets, read back by a small decoder of the test's own (ITU T.81, baseline).</summary>
    public class JpegImageTests
    {
        private readonly ITestOutputHelper _out;

        public JpegImageTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(160, 120)]
        [InlineData(97, 61)]   // neither side a whole number of blocks
        [InlineData(1, 1)]
        public void APictureComesBackAsItWas(int width, int height)
        {
            var bgra = new byte[width * height * 4];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int p = (y * width + x) * 4;
                    bgra[p] = (byte)(40 + 150 * x / width);
                    bgra[p + 1] = (byte)(200 - 120 * y / height);
                    bgra[p + 2] = (byte)(128 + 70 * Math.Sin(x * 0.09) * Math.Cos(y * 0.07));
                    bgra[p + 3] = 255;
                    if (x >= width / 2 && y >= height / 2 && x < width / 2 + 16 && y < height / 2 + 16) bgra[p] = bgra[p + 1] = bgra[p + 2] = 20;   // a black square with sharp edges
                }

            double last = double.PositiveInfinity;
            int bytes = int.MaxValue;
            foreach (int quality in new[] { 95, 83, 40 })
            {
                var file = JpegImage.Encode(bgra, width, height, quality);
                var (w, h, rgb) = Decode(file);
                Assert.Equal((width, height), (w, h));
                double sum = 0;
                for (int i = 0; i < width * height; i++)
                    for (int c = 0; c < 3; c++) sum += Math.Pow(rgb[i * 3 + c] - bgra[i * 4 + 2 - c], 2);
                double psnr = 10 * Math.Log10(255 * 255 / Math.Max(1e-3, sum / (width * height * 3)));
                _out.WriteLine($"{width}x{height} quality {quality}: {file.Length} bytes, {psnr:0.0} dB");
                Assert.InRange(psnr, quality > 90 ? 38 : quality > 80 ? 34 : 28, 200);
                Assert.True(psnr <= last + 0.5, "a lower quality is no closer");
                Assert.True(file.Length <= bytes, "a lower quality is no longer");
                (last, bytes) = (psnr, file.Length);
            }
        }

        [Fact]
        public void TheSensorsQualityNumberIsBestAtZero()
        {
            Assert.Equal(100, JpegImage.QualityOf(0));
            Assert.Equal(83, JpegImage.QualityOf(12));
            Assert.InRange(JpegImage.QualityOf(63), 5, 15);
        }

        /// <summary>A baseline JPEG file's pixels (RGB); throws where the file is not one.</summary>
        internal static (int Width, int Height, byte[] Rgb) Decode(byte[] f)
        {
            int at = 2, width = 0, height = 0;
            Assert.Equal((0xFF, 0xD8, 0xFF, 0xD9), (f[0], f[1], f[^2], f[^1]));
            var quant = new int[4][];
            var trees = new Dictionary<int, Dictionary<(int Length, int Code), byte>>();
            var parts = new List<(int Id, int H, int V, int Q)>();
            var scan = new List<(int Dc, int Ac)>();
            while (scan.Count == 0)
            {
                Assert.Equal(0xFF, f[at]);
                int marker = f[at + 1], length = f[at + 2] << 8 | f[at + 3], end = at + 2 + length, p = at + 4;
                switch (marker)
                {
                    case 0xDB:
                        while (p < end)
                        {
                            var q = quant[f[p++]] = new int[64];
                            for (int i = 0; i < 64; i++) q[i] = f[p++];
                        }

                        break;
                    case 0xC0:
                        (height, width) = (f[p + 1] << 8 | f[p + 2], f[p + 3] << 8 | f[p + 4]);
                        for (int i = 0; i < f[p + 5]; i++) parts.Add((f[p + 6 + i * 3], f[p + 7 + i * 3] >> 4, f[p + 7 + i * 3] & 15, f[p + 8 + i * 3]));
                        break;
                    case 0xC4:
                        while (p < end)
                        {
                            var tree = trees[f[p]] = new Dictionary<(int, int), byte>();
                            int counts = p + 1, value = p + 17, code = 0;
                            for (int bits = 1; bits <= 16; bits++, code <<= 1)
                                for (int i = 0; i < f[counts + bits - 1]; i++) tree[(bits, code++)] = f[value++];
                            p = value;
                        }

                        break;
                    case 0xDA:
                        for (int i = 0; i < f[p]; i++) scan.Add((f[p + 2 + i * 2] >> 4, f[p + 2 + i * 2] & 15));
                        break;
                }

                at = end;
            }

            int held = 0, left = 0;
            int Bit()
            {
                if (left == 0)
                {
                    held = f[at++];
                    if (held == 0xFF) Assert.Equal(0, f[at++]);
                    left = 8;
                }

                return held >> --left & 1;
            }

            int Bits(int n)
            {
                int v = 0;
                for (int i = 0; i < n; i++) v = v << 1 | Bit();
                return v;
            }

            int Signed(int n)
            {
                int v = Bits(n);
                return n > 0 && v < 1 << n - 1 ? v - (1 << n) + 1 : v;
            }

            byte Symbol(int tree)
            {
                int code = 0;
                for (int n = 1; n <= 16; n++)
                {
                    code = code << 1 | Bit();
                    if (trees[tree].TryGetValue((n, code), out byte s)) return s;
                }

                throw new InvalidOperationException("no such code");
            }

            int[] zigzag = new int[64];
            for (int i = 0, x = 0, y = 0; i < 64; i++)
            {
                zigzag[i] = y * 8 + x;
                if ((x + y) % 2 == 0) (x, y) = x == 7 ? (x, y + 1) : y == 0 ? (x + 1, y) : (x + 1, y - 1);
                else (x, y) = y == 7 ? (x + 1, y) : x == 0 ? (x, y + 1) : (x - 1, y + 1);
            }

            int mcuW = 8 * parts[0].H, mcuH = 8 * parts[0].V, across = (width + mcuW - 1) / mcuW, down = (height + mcuH - 1) / mcuH;
            var planes = new double[3][];
            for (int c = 0; c < 3; c++) planes[c] = new double[across * parts[c].H * 8 * down * parts[c].V * 8];
            var dc = new int[3];
            for (int m = 0; m < across * down; m++)
                for (int c = 0; c < 3; c++)
                    for (int b = 0; b < parts[c].H * parts[c].V; b++)
                    {
                        var coefficient = new double[64];
                        dc[c] += Signed(Symbol(scan[c].Dc));
                        coefficient[0] = dc[c] * quant[parts[c].Q][0];
                        for (int i = 1; i < 64; i++)
                        {
                            int s = Symbol(0x10 | scan[c].Ac);
                            if (s == 0) break;
                            i += s >> 4;
                            if (s != 0xF0) coefficient[zigzag[i]] = Signed(s & 15) * quant[parts[c].Q][i];
                        }

                        int stride = across * parts[c].H * 8, left0 = (m % across * parts[c].H + b % parts[c].H) * 8, top = (m / across * parts[c].V + b / parts[c].H) * 8;
                        for (int y = 0; y < 8; y++)
                            for (int x = 0; x < 8; x++)
                            {
                                double sum = 0;
                                for (int v = 0; v < 8; v++)
                                    for (int u = 0; u < 8; u++)
                                        if (coefficient[v * 8 + u] != 0)
                                            sum += (u == 0 ? Math.Sqrt(0.5) : 1) * (v == 0 ? Math.Sqrt(0.5) : 1) * coefficient[v * 8 + u] * Math.Cos((2 * x + 1) * u * Math.PI / 16) * Math.Cos((2 * y + 1) * v * Math.PI / 16);
                                planes[c][(top + y) * stride + left0 + x] = sum / 4 + 128;
                            }
                    }

            var rgb = new byte[width * height * 3];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    double At(int c) => planes[c][y * parts[c].V / parts[0].V * across * parts[c].H * 8 + x * parts[c].H / parts[0].H];
                    double luma = At(0), blue = At(1) - 128, red = At(2) - 128;
                    int p = (y * width + x) * 3;
                    rgb[p] = (byte)Math.Max(0, Math.Min(255, Math.Round(luma + 1.402 * red)));
                    rgb[p + 1] = (byte)Math.Max(0, Math.Min(255, Math.Round(luma - 0.344136 * blue - 0.714136 * red)));
                    rgb[p + 2] = (byte)Math.Max(0, Math.Min(255, Math.Round(luma + 1.772 * blue)));
                }

            Assert.Equal(f.Length - 2, at);
            return (width, height, rgb);
        }
    }
}
