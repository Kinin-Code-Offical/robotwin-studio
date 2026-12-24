using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>
    /// [esp-kamera] A picture as a baseline JPEG file, written without an imaging library: YCbCr with the colour at half the
    /// width (4:2:2, as the OV2640's own encoder gives it), the standard's quantisation and Huffman tables (ITU T.81, annex K).
    /// </summary>
    public static class JpegImage
    {
        private static readonly int[] ZigZag =
        {
            0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5, 12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14, 21, 28,
            35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51, 58, 59, 52, 45, 38, 31, 39, 46, 53, 60, 61, 54, 47, 55, 62, 63
        };

        private static readonly byte[] LumaTable =
        {
            16, 11, 10, 16, 24, 40, 51, 61, 12, 12, 14, 19, 26, 58, 60, 55, 14, 13, 16, 24, 40, 57, 69, 56, 14, 17, 22, 29, 51, 87, 80, 62,
            18, 22, 37, 56, 68, 109, 103, 77, 24, 35, 55, 64, 81, 104, 113, 92, 49, 64, 78, 87, 103, 121, 120, 101, 72, 92, 95, 98, 112, 100, 103, 99
        };

        private static readonly byte[] ChromaTable =
        {
            17, 18, 24, 47, 99, 99, 99, 99, 18, 21, 26, 66, 99, 99, 99, 99, 24, 26, 56, 99, 99, 99, 99, 99, 47, 66, 99, 99, 99, 99, 99, 99,
            99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99
        };

        // Annex K.3: how many codes there are of each length (1 … 16 bits), then the values in the codes' order.
        private static readonly Huffman LumaDc = new Huffman("00010501010101010100000000000000", "000102030405060708090a0b");
        private static readonly Huffman ChromaDc = new Huffman("00030101010101010101010000000000", "000102030405060708090a0b");

        private static readonly Huffman LumaAc = new Huffman("0002010303020403050504040000017d",
            "01020300041105122131410613516107227114328191a1082342b1c11552d1f02433627282090a161718191a25262728292a3435363738393a434445464748494a"
            + "535455565758595a636465666768696a737475767778797a838485868788898a92939495969798999aa2a3a4a5a6a7a8a9aab2b3b4b5b6b7b8b9bac2c3c4c5c6c7"
            + "c8c9cad2d3d4d5d6d7d8d9dae1e2e3e4e5e6e7e8e9eaf1f2f3f4f5f6f7f8f9fa");

        private static readonly Huffman ChromaAc = new Huffman("00020102040403040705040400010277",
            "0001020311040521310612415107617113223281081442" + "91a1b1c109233352f0156272d10a162434e125f11718191a262728292a35363738393a434445464748494a"
            + "535455565758595a636465666768696a737475767778797a82838485868788898a92939495969798999aa2a3a4a5a6a7a8a9aab2b3b4b5b6b7b8b9bac2c3c4c5c6"
            + "c7c8c9cad2d3d4d5d6d7d8d9dae2e3e4e5e6e7e8e9eaf2f3f4f5f6f7f8f9fa");

        private static readonly float[] Cos = BuildCos();
        private static readonly float[] CosAcross = Enumerable.Range(0, 64).Select(i => Cos[i % 8 * 8 + i / 8]).ToArray();

        /// <summary>The quality (1–100) an OV2640's quality number (0–63, lower is better) stands for.</summary>
        public static int QualityOf(int sensorQuality) => Math.Max(5, Math.Min(100, (int)(100 - sensorQuality * 1.4)));

        /// <summary>A camera's frame (BGRA, 4 bytes a pixel) as a JPEG file of a <paramref name="quality"/> from 1 to 100.</summary>
        public static byte[] Encode(byte[] bgra, int width, int height, int quality)
        {
            if (width < 1 || height < 1 || width > 65500 || height > 65500) throw new ArgumentException("width and height must be from 1 to 65500", nameof(width));
            if (bgra.Length < width * height * 4) throw new ArgumentException("the pixels must hold width × height × 4 bytes", nameof(bgra));
            quality = Math.Max(1, Math.Min(100, quality));
            int scale = quality < 50 ? 5000 / quality : 200 - quality * 2;
            var luma = Scaled(LumaTable, scale);
            var chroma = Scaled(ChromaTable, scale);
            using var ms = new MemoryStream(width * height / 4 + 1024);
            Header(ms, width, height, luma, chroma);

            // eight rows at a time as brightness and as the colour of each two pixels side by side; past the edge its last pixel again
            int across = (width + 15) / 16 * 16, half = across / 2;
            var lines = new float[across * 8];
            var blue = new float[half * 8];
            var red = new float[half * 8];
            float[] stepY = Steps(luma), stepC = Steps(chroma);
            var bits = new BitWriter(ms);
            Span<Vector4> block = stackalloc Vector4[16];
            int dcY = 0, dcB = 0, dcR = 0;
            for (int y = 0; y < height; y += 8)
            {
                for (int v = 0; v < 8; v++)
                {
                    int row = Math.Min(height - 1, y + v) * width * 4;
                    for (int x = 0, at = v * half; x < across; x += 2, at++)
                    {
                        int p = row + Math.Min(width - 1, x) * 4, n = row + Math.Min(width - 1, x + 1) * 4;
                        int r = bgra[p + 2], g = bgra[p + 1], u = bgra[p], r2 = bgra[n + 2], g2 = bgra[n + 1], u2 = bgra[n];
                        lines[v * across + x] = 0.299f * r + 0.587f * g + 0.114f * u - 128;
                        lines[v * across + x + 1] = 0.299f * r2 + 0.587f * g2 + 0.114f * u2 - 128;
                        (r, g, u) = (r + r2, g + g2, u + u2);
                        blue[at] = 0.5f * (-0.168736f * r - 0.331264f * g + 0.5f * u);
                        red[at] = 0.5f * (0.5f * r - 0.418688f * g - 0.081312f * u);
                    }
                }

                for (int x = 0; x < across; x += 16)
                {
                    dcY = Block(bits, block, lines, x, across, stepY, dcY, LumaDc, LumaAc);
                    dcY = Block(bits, block, lines, x + 8, across, stepY, dcY, LumaDc, LumaAc);
                    dcB = Block(bits, block, blue, x / 2, half, stepC, dcB, ChromaDc, ChromaAc);
                    dcR = Block(bits, block, red, x / 2, half, stepC, dcR, ChromaDc, ChromaAc);
                }
            }

            bits.Flush();
            ms.WriteByte(0xFF);
            ms.WriteByte(0xD9);
            return ms.ToArray();
        }

        /// <summary>A quantising table in the zigzag order.</summary>
        private static float[] Steps(int[] table)
        {
            var t = new float[64];
            for (int i = 0; i < 64; i++) t[i] = table[ZigZag[i]];
            return t;
        }

        private static int[] Scaled(byte[] table, int scale)
        {
            var t = new int[64];
            for (int i = 0; i < 64; i++) t[i] = Math.Max(1, Math.Min(255, (table[i] * scale + 50) / 100));
            return t;
        }

        private static void Header(Stream s, int width, int height, int[] luma, int[] chroma)
        {
            void Bytes(params int[] b)
            {
                foreach (int x in b) s.WriteByte((byte)x);
            }

            Bytes(0xFF, 0xD8);
            Bytes(0xFF, 0xE0, 0, 16, 'J', 'F', 'I', 'F', 0, 1, 1, 0, 0, 1, 0, 1, 0, 0);
            Bytes(0xFF, 0xDB, 0, 132);
            for (int id = 0; id < 2; id++)
            {
                Bytes(id);
                foreach (int k in ZigZag) Bytes((id == 0 ? luma : chroma)[k]);
            }

            Bytes(0xFF, 0xC0, 0, 17, 8, height >> 8, height & 255, width >> 8, width & 255, 3, 1, 0x21, 0, 2, 0x11, 1, 3, 0x11, 1);
            Table(0x00, LumaDc);
            Table(0x10, LumaAc);
            Table(0x01, ChromaDc);
            Table(0x11, ChromaAc);
            Bytes(0xFF, 0xDA, 0, 12, 3, 1, 0x00, 2, 0x11, 3, 0x11, 0, 63, 0);

            void Table(int id, Huffman h)
            {
                int length = 3 + 16 + h.Values.Length;
                Bytes(0xFF, 0xC4, length >> 8, length & 255, id);
                s.Write(h.Counts, 0, 16);
                s.Write(h.Values, 0, h.Values.Length);
            }
        }

        /// <summary>One 8 × 8 block: its cosine transform, quantised, in the zigzag order, its zeros as runs. Returns its mean's level.</summary>
        private static int Block(BitWriter bits, Span<Vector4> block, float[] plane, int at, int stride, float[] steps, int before, Huffman dc, Huffman ac)
        {
            for (int v = 0; v < 8; v++) MemoryMarshal.Cast<float, Vector4>(plane.AsSpan(at + v * stride, 8)).CopyTo(block.Slice(v * 2, 2));
            Transform(block);
            var waves = MemoryMarshal.Cast<Vector4, float>(block);
            int mean = (int)MathF.Round(waves[0] / steps[0]), step = mean - before, size = Size(step);
            bits.Put(dc.Code[size], dc.Length[size]);
            if (size > 0) bits.Put(step < 0 ? step + (1 << size) - 1 : step, size);
            int zeros = 0;
            for (int i = 1; i < 64; i++)
            {
                int level = (int)MathF.Round(waves[ZigZag[i]] / steps[i]);
                if (level == 0)
                {
                    zeros++;
                    continue;
                }

                for (; zeros > 15; zeros -= 16) bits.Put(ac.Code[0xF0], ac.Length[0xF0]);
                size = Size(level);
                int symbol = zeros << 4 | size;
                bits.Put(ac.Code[symbol], ac.Length[symbol]);
                bits.Put(level < 0 ? level + (1 << size) - 1 : level, size);
                zeros = 0;
            }

            if (zeros > 0) bits.Put(ac.Code[0], ac.Length[0]);
            return mean;
        }

        private static int Size(int level)
        {
            int n = 0;
            for (int a = Math.Abs(level); a > 0; a >>= 1) n++;
            return n;
        }

        private static float[] BuildCos()
        {
            var c = new float[64];
            for (int k = 0; k < 8; k++)
                for (int n = 0; n < 8; n++) c[k * 8 + n] = (float)((k == 0 ? Math.Sqrt(0.125) : 0.5) * Math.Cos((2 * n + 1) * k * Math.PI / 16));
            return c;
        }

        /// <summary>The cosine transform of eight rows of eight, along them and then across: four values at once.</summary>
        private static void Transform(Span<Vector4> b)
        {
            var along = MemoryMarshal.Cast<float, Vector4>(CosAcross.AsSpan());
            var across = Cos.AsSpan();
            var values = MemoryMarshal.Cast<Vector4, float>(b);
            Span<Vector4> t = stackalloc Vector4[16];
            for (int row = 0; row < 8; row++)
            {
                Vector4 left = default, right = default;
                for (int n = 0; n < 8; n++)
                {
                    float value = values[row * 8 + n];
                    left += value * along[n * 2];
                    right += value * along[n * 2 + 1];
                }

                (t[row * 2], t[row * 2 + 1]) = (left, right);
            }

            for (int k = 0; k < 8; k++)
            {
                Vector4 left = default, right = default;
                for (int n = 0; n < 8; n++)
                {
                    float wave = across[k * 8 + n];
                    left += wave * t[n * 2];
                    right += wave * t[n * 2 + 1];
                }

                (b[k * 2], b[k * 2 + 1]) = (left, right);
            }
        }

        private sealed class Huffman
        {
            public Huffman(string counts, string values)
            {
                Counts = Hex(counts);
                Values = Hex(values);
                int code = 0, k = 0;
                for (int bits = 1; bits <= 16; bits++, code <<= 1)
                    for (int i = 0; i < Counts[bits - 1]; i++, code++, k++) (Code[Values[k]], Length[Values[k]]) = (code, bits);
            }

            public byte[] Counts { get; }
            public byte[] Values { get; }
            public int[] Code { get; } = new int[256];
            public int[] Length { get; } = new int[256];

            private static byte[] Hex(string text)
            {
                var b = new byte[text.Length / 2];
                for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(text.Substring(i * 2, 2), 16);
                return b;
            }
        }

        private sealed class BitWriter
        {
            private readonly Stream _to;
            private readonly byte[] _buffer = new byte[4096];
            private int _filled;
            private ulong _held;
            private int _count;

            public BitWriter(Stream to) => _to = to;

            public void Put(int value, int bits)
            {
                _held = _held << bits | (uint)value & (1u << bits) - 1;
                _count += bits;
                while (_count >= 8)
                {
                    _count -= 8;
                    byte b = (byte)(_held >> _count);
                    _buffer[_filled++] = b;
                    if (b == 0xFF) _buffer[_filled++] = 0;   // a data byte that looks like a marker
                    if (_filled > _buffer.Length - 2) Empty();
                }
            }

            /// <summary>The last byte filled up with ones, as the standard asks.</summary>
            public void Flush()
            {
                if (_count > 0) Put((1 << 8 - _count) - 1, 8 - _count);
                Empty();
            }

            private void Empty()
            {
                _to.Write(_buffer, 0, _filled);
                _filled = 0;
            }
        }
    }
}
