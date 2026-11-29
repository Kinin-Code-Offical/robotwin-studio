using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [gif] An animated GIF89a from BGRA frames, for the guide's moving pictures (--snapshot out.gif --frames N): one
    /// palette of 256 colours for the whole animation (median cut over the frames' pixels), each frame LZW-coded at its
    /// delay, looping. WPF's GIF encoder writes neither delays nor a loop.
    /// </summary>
    internal static class GifWriter
    {
        public static void Write(Stream output, int width, int height, IReadOnlyList<byte[]> bgraFrames, int delayMs)
        {
            if (bgraFrames.Count == 0) throw new ArgumentException("no frames");
            var palette = Palette(bgraFrames, 256);
            var w = new BinaryWriter(output);
            w.Write(new[] { (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'9', (byte)'a' });
            w.Write((ushort)width);
            w.Write((ushort)height);
            w.Write((byte)0xF7);   // a global colour table of 256 entries, 8 bits per channel
            w.Write((byte)0);
            w.Write((byte)0);
            foreach (var c in palette)
            {
                w.Write((byte)(c >> 16));
                w.Write((byte)(c >> 8));
                w.Write((byte)c);
            }

            // NETSCAPE2.0: loop for ever
            w.Write(new byte[] { 0x21, 0xFF, 0x0B });
            w.Write(System.Text.Encoding.ASCII.GetBytes("NETSCAPE2.0"));
            w.Write(new byte[] { 0x03, 0x01, 0x00, 0x00, 0x00 });
            var lookup = new Dictionary<int, byte>();
            ushort delay = (ushort)Math.Max(2, Math.Round(delayMs / 10.0));
            foreach (var frame in bgraFrames)
            {
                w.Write(new byte[] { 0x21, 0xF9, 0x04, 0x04 });   // graphic control: keep the frame, no transparency
                w.Write(delay);
                w.Write(new byte[] { 0x00, 0x00 });
                w.Write((byte)0x2C);
                w.Write((ushort)0);
                w.Write((ushort)0);
                w.Write((ushort)width);
                w.Write((ushort)height);
                w.Write((byte)0);
                var indices = new byte[width * height];
                for (int i = 0; i < indices.Length; i++)
                {
                    int rgb = (frame[i * 4 + 2] << 16) | (frame[i * 4 + 1] << 8) | frame[i * 4];
                    if (!lookup.TryGetValue(rgb, out byte idx)) lookup[rgb] = idx = Nearest(palette, rgb);
                    indices[i] = idx;
                }

                Lzw(w, indices, 8);
            }

            w.Write((byte)0x3B);
            w.Flush();
        }

        /// <summary>Median cut: the colour boxes split along their widest channel until there are <paramref name="count"/>.</summary>
        private static int[] Palette(IReadOnlyList<byte[]> frames, int count)
        {
            var hist = new Dictionary<int, int>();
            foreach (var f in frames)
            {
                for (int i = 0; i + 3 < f.Length; i += 4)   // every pixel: up to 256 colours come back exactly
                {
                    int rgb = (f[i + 2] << 16) | (f[i + 1] << 8) | f[i];
                    hist[rgb] = hist.TryGetValue(rgb, out int n) ? n + 1 : 1;
                }
            }

            var boxes = new List<List<KeyValuePair<int, int>>> { hist.ToList() };
            while (boxes.Count < count)
            {
                int best = -1, bestRange = 0, bestChannel = 0;
                for (int b = 0; b < boxes.Count; b++)
                {
                    if (boxes[b].Count < 2) continue;
                    for (int ch = 0; ch < 3; ch++)
                    {
                        int shift = 16 - 8 * ch, lo = 255, hi = 0;
                        foreach (var kv in boxes[b])
                        {
                            int v = (kv.Key >> shift) & 0xFF;
                            lo = Math.Min(lo, v);
                            hi = Math.Max(hi, v);
                        }

                        if (hi - lo > bestRange)
                        {
                            bestRange = hi - lo;
                            best = b;
                            bestChannel = ch;
                        }
                    }
                }

                if (best < 0) break;
                int s = 16 - 8 * bestChannel;
                var sorted = boxes[best].OrderBy(kv => (kv.Key >> s) & 0xFF).ToList();
                long total = sorted.Sum(kv => (long)kv.Value), acc = 0;
                int cut = 1;
                for (int i = 0; i < sorted.Count - 1; i++)
                {
                    acc += sorted[i].Value;
                    if (acc * 2 >= total)
                    {
                        cut = i + 1;
                        break;
                    }
                }

                boxes[best] = sorted.Take(cut).ToList();
                boxes.Add(sorted.Skip(cut).ToList());
            }

            var palette = new int[count];
            for (int b = 0; b < boxes.Count && b < count; b++)
            {
                long r = 0, g = 0, bl = 0, n = 0;
                foreach (var kv in boxes[b])
                {
                    r += ((kv.Key >> 16) & 0xFF) * (long)kv.Value;
                    g += ((kv.Key >> 8) & 0xFF) * (long)kv.Value;
                    bl += (kv.Key & 0xFF) * (long)kv.Value;
                    n += kv.Value;
                }

                if (n > 0) palette[b] = (int)((r / n) << 16 | (g / n) << 8 | (bl / n));
            }

            return palette;
        }

        private static byte Nearest(int[] palette, int rgb)
        {
            int r = (rgb >> 16) & 0xFF, g = (rgb >> 8) & 0xFF, b = rgb & 0xFF, best = 0, bestD = int.MaxValue;
            for (int i = 0; i < palette.Length; i++)
            {
                int dr = r - ((palette[i] >> 16) & 0xFF), dg = g - ((palette[i] >> 8) & 0xFF), db = b - (palette[i] & 0xFF);
                int d = 2 * dr * dr + 4 * dg * dg + 3 * db * db;
                if (d < bestD)
                {
                    bestD = d;
                    best = i;
                }
            }

            return (byte)best;
        }

        /// <summary>GIF's variable-width LZW over the indices, in sub-blocks of at most 255 bytes.</summary>
        private static void Lzw(BinaryWriter w, byte[] indices, int minCodeSize)
        {
            w.Write((byte)minCodeSize);
            int clear = 1 << minCodeSize, end = clear + 1, next = end + 1, size = minCodeSize + 1;
            var table = new Dictionary<int, int>();
            var block = new List<byte>(255);
            int bits = 0, buffer = 0;

            void Emit(int code)
            {
                buffer |= code << bits;
                bits += size;
                while (bits >= 8)
                {
                    block.Add((byte)(buffer & 0xFF));
                    buffer >>= 8;
                    bits -= 8;
                    if (block.Count == 255) Flush();
                }
            }

            void Flush()
            {
                if (block.Count == 0) return;
                w.Write((byte)block.Count);
                w.Write(block.ToArray());
                block.Clear();
            }

            Emit(clear);
            int prefix = indices[0];
            for (int i = 1; i < indices.Length; i++)
            {
                int k = indices[i], key = (prefix << 8) | k;
                if (table.TryGetValue(key, out int code))
                {
                    prefix = code;
                    continue;
                }

                Emit(prefix);
                if (next < 4096)
                {
                    table[key] = next++;
                    if (next > (1 << size) && size < 12) size++;
                }
                else
                {
                    Emit(clear);
                    table.Clear();
                    next = end + 1;
                    size = minCodeSize + 1;
                }

                prefix = k;
            }

            Emit(prefix);
            Emit(end);
            if (bits > 0) block.Add((byte)(buffer & 0xFF));
            Flush();
            w.Write((byte)0);
        }
    }
}
