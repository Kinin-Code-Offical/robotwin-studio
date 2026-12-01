using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RobotTwin.CoreSim.Analysis.Reports
{
    /// <summary>
    /// [gif] An animated GIF89a from BGRA frames, for the guide's moving pictures (--snapshot out.gif --frames N), the render's
    /// export and the API's replay video (analysis.video, a report's replay: plain C#, so a headless run makes it too): each
    /// frame with its own palette of 256 colours (median cut over its pixels: a sky and a field in one frame do not take
    /// the colours a white plane needs in another), LZW-coded at its delay, looping. WPF's GIF encoder writes neither
    /// delays nor a loop.
    /// </summary>
    public static class GifWriter
    {
        public static void Write(Stream output, int width, int height, IReadOnlyList<byte[]> bgraFrames, int delayMs)
        {
            if (bgraFrames.Count == 0) throw new ArgumentException("no frames");
            var palettes = bgraFrames.Select(f => Palette(new[] { f }, 256)).ToList();
            var palette = palettes[0];   // the global table, for readers that look only there: the first frame's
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
            ushort delay = (ushort)Math.Max(2, Math.Round(delayMs / 10.0));
            for (int f = 0; f < bgraFrames.Count; f++)
            {
                var frame = bgraFrames[f];
                var local = palettes[f];
                var lookup = new Dictionary<int, byte>();
                w.Write(new byte[] { 0x21, 0xF9, 0x04, 0x04 });   // graphic control: keep the frame, no transparency
                w.Write(delay);
                w.Write(new byte[] { 0x00, 0x00 });
                w.Write((byte)0x2C);
                w.Write((ushort)0);
                w.Write((ushort)0);
                w.Write((ushort)width);
                w.Write((ushort)height);
                w.Write((byte)0x87);   // a local colour table of 256 entries
                foreach (var c in local)
                {
                    w.Write((byte)(c >> 16));
                    w.Write((byte)(c >> 8));
                    w.Write((byte)c);
                }

                var indices = new byte[width * height];
                for (int i = 0; i < indices.Length; i++)
                {
                    int rgb = (frame[i * 4 + 2] << 16) | (frame[i * 4 + 1] << 8) | frame[i * 4];
                    if (!lookup.TryGetValue(rgb, out byte idx)) lookup[rgb] = idx = Nearest(local, rgb);
                    indices[i] = idx;
                }

                Lzw(w, indices, 8);
            }

            w.Write((byte)0x3B);
            w.Flush();
        }

        /// <summary>
        /// Median cut by variance: the box whose colours stray most from their mean (weighted by how many pixels have them)
        /// is cut along its most spread channel where the two halves stray least, until there are <paramref name="count"/>.
        /// A large area of one colour (a sky) keeps a colour of its own; cutting the widest box at its pixel median merged
        /// it with the greys around it.
        /// </summary>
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

            var boxes = new List<Box> { new Box(hist.ToArray()) };
            while (boxes.Count < count)
            {
                int best = -1;
                for (int b = 0; b < boxes.Count; b++)
                    if (boxes[b].Colours.Length > 1 && boxes[b].Error > 0 && (best < 0 || boxes[b].Error > boxes[best].Error)) best = b;
                if (best < 0) break;
                var (a, c) = boxes[best].Split();
                boxes[best] = a;
                boxes.Add(c);
            }

            var palette = new int[count];
            for (int b = 0; b < boxes.Count && b < count; b++) palette[b] = boxes[b].Mean;
            return palette;
        }

        /// <summary>Colours with their pixel counts, and how far they stray from their mean (the sum over the three channels).</summary>
        private sealed class Box
        {
            public readonly KeyValuePair<int, int>[] Colours;
            public readonly double Error;
            private readonly int _channel;   // the most spread one: 0 red, 1 green, 2 blue
            public readonly int Mean;

            public Box(KeyValuePair<int, int>[] colours)
            {
                Colours = colours;
                double n = 0;
                var sum = new double[3];
                var sq = new double[3];
                foreach (var kv in colours)
                {
                    n += kv.Value;
                    for (int ch = 0; ch < 3; ch++)
                    {
                        double v = (kv.Key >> (16 - 8 * ch)) & 0xFF;
                        sum[ch] += v * kv.Value;
                        sq[ch] += v * v * kv.Value;
                    }
                }

                double worst = -1;
                for (int ch = 0; ch < 3; ch++)
                {
                    double e = n > 0 ? sq[ch] - sum[ch] * sum[ch] / n : 0;
                    Error += e;
                    if (e > worst)
                    {
                        worst = e;
                        _channel = ch;
                    }
                }

                Mean = n > 0 ? ((int)Math.Round(sum[0] / n) << 16) | ((int)Math.Round(sum[1] / n) << 8) | (int)Math.Round(sum[2] / n) : 0;
            }

            /// <summary>The cut along the most spread channel that leaves the least error on that channel in the two halves.</summary>
            public (Box, Box) Split()
            {
                int shift = 16 - 8 * _channel;
                var sorted = Colours.OrderBy(kv => (kv.Key >> shift) & 0xFF).ToArray();
                double totalN = 0, totalS = 0;
                foreach (var kv in sorted)
                {
                    totalN += kv.Value;
                    totalS += (double)((kv.Key >> shift) & 0xFF) * kv.Value;
                }

                double n = 0, s = 0, bestScore = double.MinValue;
                int cut = 1;
                for (int i = 0; i < sorted.Length - 1; i++)
                {
                    n += sorted[i].Value;
                    s += (double)((sorted[i].Key >> shift) & 0xFF) * sorted[i].Value;
                    if (((sorted[i].Key >> shift) & 0xFF) == ((sorted[i + 1].Key >> shift) & 0xFF)) continue;   // a cut between equal values splits nothing
                    // least error left = most of s^2/n kept on both sides (the squares' sum does not depend on the cut)
                    double score = s * s / n + (totalS - s) * (totalS - s) / (totalN - n);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        cut = i + 1;
                    }
                }

                if (bestScore == double.MinValue)   // one value on this channel: cut by count, the others differ
                    cut = sorted.Length / 2;
                return (new Box(sorted.Take(cut).ToArray()), new Box(sorted.Skip(cut).ToArray()));
            }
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
