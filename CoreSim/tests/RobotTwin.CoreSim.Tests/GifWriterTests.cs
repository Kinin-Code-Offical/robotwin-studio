using System;
using System.Collections.Generic;
using System.IO;
using RobotTwin.CoreSim.Analysis.Reports;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[gif] The guide's moving pictures: frames written as GIF89a read back pixel for pixel by a decoder written to the spec.</summary>
    public class GifWriterTests
    {
        private static byte[] Frame(int w, int h, Func<int, int, (byte R, byte G, byte B)> colour)
        {
            var px = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    var (r, g, b) = colour(x, y);
                    int i = (y * w + x) * 4;
                    px[i] = b;
                    px[i + 1] = g;
                    px[i + 2] = r;
                    px[i + 3] = 255;
                }

            return px;
        }

        [Fact]
        public void FramesOfUpTo256ColoursEachComeBackPixelForPixelWithTheirDelayAndLoop()
        {
            const int w = 37, h = 23;   // odd sizes: rows do not line up with the code stream
            var frames = new List<byte[]>
            {
                Frame(w, h, (x, y) => ((byte)(x % 16 * 16), (byte)(y % 8 * 32), 40)),   // 128 colours
                Frame(w, h, (x, y) => ((byte)(x % 16 * 16 + 3), 200, (byte)(y % 8 * 32 + 5))),   // 128 others
                Frame(w, h, (x, y) => ((byte)(250 - x % 16 * 9), (byte)(y % 8 * 30 + 1), 90)),   // 128 more: 384 in all, each frame its own palette
                Frame(w, h, (x, y) => x < 18 ? ((byte)255, (byte)0, (byte)0) : ((byte)0, (byte)0, (byte)255)),
                Frame(w, h, (x, y) => ((byte)((x + y) % 2 * 255), 128, 0))
            };
            var ms = new MemoryStream();
            GifWriter.Write(ms, w, h, frames, 80);
            var gif = ms.ToArray();

            var (gw, gh, loops, decoded) = Decode(gif);
            Assert.Equal((w, h), (gw, gh));
            Assert.True(loops, "a NETSCAPE2.0 loop block");
            Assert.Equal(frames.Count, decoded.Count);
            for (int f = 0; f < frames.Count; f++)
            {
                Assert.Equal(8, decoded[f].Delay);   // 80 ms in hundredths
                for (int i = 0; i < w * h; i++)
                {
                    int rgb = decoded[f].Rgb[i], src = (frames[f][i * 4 + 2] << 16) | (frames[f][i * 4 + 1] << 8) | frames[f][i * 4];
                    Assert.True(rgb == src, $"frame {f} pixel {i}: {rgb:X6} for {src:X6}");
                }
            }
        }

        /// <summary>A plain GIF89a reader: header, global table, extensions, image descriptors with their local tables, variable-width LZW.</summary>
        private static (int W, int H, bool Loops, List<(int Delay, int[] Rgb)> Frames) Decode(byte[] d)
        {
            Assert.Equal("GIF89a", System.Text.Encoding.ASCII.GetString(d, 0, 6));
            int w = d[6] | d[7] << 8, h = d[8] | d[9] << 8, p = 13;
            int tableSize = 2 << (d[10] & 7);
            var table = new int[tableSize];
            for (int i = 0; i < tableSize; i++) table[i] = d[p + 3 * i] << 16 | d[p + 3 * i + 1] << 8 | d[p + 3 * i + 2];
            p += 3 * tableSize;
            bool loops = false;
            int delay = 0;
            var frames = new List<(int, int[])>();
            while (d[p] != 0x3B)
            {
                if (d[p] == 0x21)
                {
                    byte label = d[p + 1];
                    if (label == 0xF9) delay = d[p + 4] | d[p + 5] << 8;
                    if (label == 0xFF && System.Text.Encoding.ASCII.GetString(d, p + 3, 11) == "NETSCAPE2.0") loops = true;
                    p += 2;
                    while (d[p] != 0) p += d[p] + 1;
                    p++;
                    continue;
                }

                Assert.Equal(0x2C, d[p]);
                int packed = d[p + 9];
                p += 10;
                var frameTable = table;
                if ((packed & 0x80) != 0)
                {
                    frameTable = new int[2 << (packed & 7)];
                    for (int i = 0; i < frameTable.Length; i++) frameTable[i] = d[p + 3 * i] << 16 | d[p + 3 * i + 1] << 8 | d[p + 3 * i + 2];
                    p += 3 * frameTable.Length;
                }

                int min = d[p++];
                var data = new List<byte>();
                while (d[p] != 0)
                {
                    for (int i = 1; i <= d[p]; i++) data.Add(d[p + i]);
                    p += d[p] + 1;
                }

                p++;
                frames.Add((delay, Lzw(data, min, w * h, frameTable)));
            }

            return (w, h, loops, frames);
        }

        private static int[] Lzw(List<byte> data, int min, int count, int[] palette)
        {
            int clear = 1 << min, end = clear + 1, size = min + 1, bitPos = 0;
            var dict = new List<List<int>>();
            void Reset()
            {
                dict.Clear();
                for (int i = 0; i < clear + 2; i++) dict.Add(i < clear ? new List<int> { i } : new List<int>());
                size = min + 1;
            }

            int Read()
            {
                int v = 0;
                for (int i = 0; i < size; i++, bitPos++)
                    if ((data[bitPos >> 3] >> (bitPos & 7) & 1) != 0) v |= 1 << i;
                return v;
            }

            Reset();
            var output = new List<int>(count);
            List<int>? prev = null;
            while (bitPos + size <= data.Count * 8)
            {
                int code = Read();
                if (code == clear)
                {
                    Reset();
                    prev = null;
                    continue;
                }

                if (code == end) break;
                List<int> entry;
                if (code < dict.Count) entry = dict[code];
                else
                {
                    Assert.True(code == dict.Count && prev != null, "an LZW code from nowhere");
                    entry = new List<int>(prev!) { prev![0] };
                }

                output.AddRange(entry);
                if (prev != null && dict.Count < 4096) dict.Add(new List<int>(prev) { entry[0] });
                if (dict.Count == 1 << size && size < 12) size++;
                prev = entry;
            }

            Assert.Equal(count, output.Count);
            return output.ConvertAll(i => palette[i]).ToArray();
        }
    }
}
