using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>
    /// [video-cikti] An H.264 (ISO/IEC 14496-10) encoder of our own, so a run can be filmed on any machine without a codec
    /// installed: constrained baseline profile, which every browser and player decodes. A key picture's macroblocks are predicted
    /// from their neighbours (Intra 16 × 16: from above, from the left, their mean), the pictures between from the one before, moved
    /// by whole pixels (what stands still costs nothing: skipped macroblocks), the rest by the 4 × 4 transform, quantised at one
    /// quality and written by CAVLC. The deblocking filter is off: the pictures are drawn, not noisy, and their edges stay sharp.
    /// </summary>
    public sealed class H264Encoder
    {
        private readonly int _w, _h, _mbW, _mbH, _qp, _keyEvery;
        private readonly byte[][] _src = new byte[3][], _rec = new byte[3][], _ref = new byte[3][];
        private readonly int[] _stride = new int[3];
        private readonly int[] _mvX, _mvY, _refOf;          // by macroblock: its motion (quarter pixels) and its reference (−1 for intra)
        private readonly byte[][] _total = new byte[3][];   // by 4 × 4 block: how many coefficients it has
        private int _frame, _frameNum, _idr;
        private BitWriter _bits = new BitWriter();

        /// <summary>An encoder of pictures of a size, <paramref name="quality"/> 1 … 100 (70 is hard to tell from the picture), a key picture every <paramref name="keyEvery"/>.</summary>
        public H264Encoder(int width, int height, int quality = 70, int keyEvery = 120)
        {
            if (width < 2 || height < 2 || width > 4096 || height > 4096) throw new ArgumentOutOfRangeException(nameof(width), "2 … 4096");
            _w = width;
            _h = height;
            _mbW = (width + 15) / 16;
            _mbH = (height + 15) / 16;
            _qp = (int)Math.Round(44 - 0.32 * Math.Max(1, Math.Min(100, quality)));   // 100 → 12, 70 → 22, 1 → 44
            _keyEvery = Math.Max(1, keyEvery);
            for (int c = 0; c < 3; c++)
            {
                _stride[c] = c == 0 ? _mbW * 16 : _mbW * 8;
                int size = _stride[c] * (c == 0 ? _mbH * 16 : _mbH * 8);
                _src[c] = new byte[size];
                _rec[c] = new byte[size];
                _ref[c] = new byte[size];
                _total[c] = new byte[(c == 0 ? 16 : 4) * _mbW * _mbH];
            }

            _mvX = new int[_mbW * _mbH];
            _mvY = new int[_mbW * _mbH];
            _refOf = new int[_mbW * _mbH];
            _seekX = new int[_mbW * _mbH];
            _seekY = new int[_mbW * _mbH];
            _seekCost = new long[_mbW * _mbH];
        }

        public int Width => _w;

        public int Height => _h;

        // ------------------------------------------------------------------ parameter sets

        private int Level => _mbW * _mbH <= 1620 ? 30 : _mbW * _mbH <= 3600 ? 31 : _mbW * _mbH <= 8192 ? 42 : _mbW * _mbH <= 22080 ? 50 : 52;

        /// <summary>The sequence parameter set (a NAL unit without its start code).</summary>
        public byte[] SequenceParameters()
        {
            var b = new BitWriter();
            b.Put(0x67, 8);
            b.Put(66, 8);      // baseline
            b.Put(0xC0, 8);    // constrained
            b.Put(Level, 8);
            b.Ue(0);
            b.Ue(4);           // frame_num in 8 bits
            b.Ue(2);           // pictures come out as they are coded
            b.Ue(1);           // one reference
            b.Put(0, 1);
            b.Ue(_mbW - 1);
            b.Ue(_mbH - 1);
            b.Put(1, 1);       // frames, not fields
            b.Put(1, 1);
            int right = (_mbW * 16 - _w) / 2, bottom = (_mbH * 16 - _h) / 2;
            b.Put(right > 0 || bottom > 0 ? 1 : 0, 1);
            if (right > 0 || bottom > 0)
            {
                b.Ue(0);
                b.Ue(right);
                b.Ue(0);
                b.Ue(bottom);
            }

            b.Put(1, 1);       // VUI: the colours are BT.709's, 16 … 235
            b.Put(0, 1);
            b.Put(0, 1);
            b.Put(1, 1);
            b.Put(5, 3);
            b.Put(0, 1);
            b.Put(1, 1);
            b.Put(1, 8);
            b.Put(1, 8);
            b.Put(1, 8);
            b.Put(0, 6);       // chroma place, timing, the two HRDs, picture structure, bitstream restriction: none
            return b.Nal();
        }

        /// <summary>The picture parameter set.</summary>
        public byte[] PictureParameters()
        {
            var b = new BitWriter();
            b.Put(0x68, 8);
            b.Ue(0);
            b.Ue(0);
            b.Put(0, 1);       // CAVLC
            b.Put(0, 1);
            b.Ue(0);
            b.Ue(0);
            b.Ue(0);
            b.Put(0, 1);
            b.Put(0, 2);
            b.Se(_qp - 26);
            b.Se(0);
            b.Se(0);
            b.Put(1, 1);       // the slice says the deblocking filter is off
            b.Put(0, 1);
            b.Put(0, 1);
            return b.Nal();
        }

        // ------------------------------------------------------------------ a picture

        /// <summary>One picture (rgb8, row by row) as a NAL unit, and whether it is a key picture (decodable alone).</summary>
        public byte[] Encode(byte[] rgb, out bool key)
        {
            if (rgb.Length < _w * _h * 3) throw new ArgumentException("a picture of " + _w + " × " + _h + " has " + _w * _h * 3 + " bytes", nameof(rgb));
            ToYuv(rgb);
            key = _frame % _keyEvery == 0;
            if (key) _frameNum = 0;
            for (int c = 0; c < 3; c++) Array.Clear(_total[c], 0, _total[c].Length);

            var b = _bits = new BitWriter();
            b.Put(key ? 0x65 : 0x61, 8);
            b.Ue(0);
            b.Ue(key ? 7 : 5);
            b.Ue(0);
            b.Put(_frameNum & 255, 8);
            if (key)
            {
                b.Ue(_idr++ & 1);
                b.Put(0, 2);
            }
            else b.Put(0, 3);  // one reference, in its order, nothing marked
            b.Se(0);
            b.Ue(1);           // no deblocking

            if (!key) Parallel.For(0, _mbH, Seek);
            int skipped = 0;
            for (int my = 0; my < _mbH; my++)
            for (int mx = 0; mx < _mbW; mx++)
                if (key) IntraBlock(mx, my, 0);
                else InterBlock(mx, my, ref skipped);
            if (!key && skipped > 0) b.Ue(skipped);
            for (int c = 0; c < 3; c++) (_rec[c], _ref[c]) = (_ref[c], _rec[c]);
            _frame++;
            _frameNum++;
            return b.Nal();
        }

        /// <summary>The last picture as a decoder has it (its planes one after the other, yuv420p), for a test against one.</summary>
        internal byte[] Decoded()
        {
            int cw = _w / 2, ch = _h / 2;
            var all = new byte[_w * _h + 2 * cw * ch];
            for (int i = 0; i < _h; i++) Buffer.BlockCopy(_ref[0], i * _stride[0], all, i * _w, _w);
            for (int c = 0; c < 2; c++)
            for (int i = 0; i < ch; i++) Buffer.BlockCopy(_ref[c + 1], i * _stride[1], all, _w * _h + (c * ch + i) * cw, cw);
            return all;
        }

        private void ToYuv(byte[] rgb)
        {
            int sy = _stride[0], sc = _stride[1], hy = _mbH * 16;
            // (whole numbers, 2¹⁶ to one: the same bytes on every machine)
            Parallel.For(0, hy, y =>
            {
                int row = Math.Min(y, _h - 1) * _w * 3;
                for (int x = 0; x < sy; x++)
                {
                    int p = row + Math.Min(x, _w - 1) * 3;
                    _src[0][y * sy + x] = (byte)((11966 * rgb[p] + 40254 * rgb[p + 1] + 4064 * rgb[p + 2] + (16 << 16) + 32768) >> 16);
                }
            });

            Parallel.For(0, hy / 2, y =>
            {
                for (int x = 0; x < sc; x++)
                {
                    int r = 0, g = 0, bl = 0;
                    for (int j = 0; j < 2; j++)
                    for (int i = 0; i < 2; i++)
                    {
                        int p = (Math.Min(2 * y + j, _h - 1) * _w + Math.Min(2 * x + i, _w - 1)) * 3;
                        r += rgb[p];
                        g += rgb[p + 1];
                        bl += rgb[p + 2];
                    }

                    _src[1][y * sc + x] = Clip((-6596 * r - 22189 * g + 28785 * bl + (128 << 18) + 131072) >> 18);
                    _src[2][y * sc + x] = Clip((28785 * r - 26145 * g - 2640 * bl + (128 << 18) + 131072) >> 18);
                }
            });
        }

        private static byte Clip(int v) => (byte)(v < 0 ? 0 : v > 255 ? 255 : v);

        // ------------------------------------------------------------------ transform and quantiser

        private static readonly int[,] Forward = { { 13107, 5243, 8066 }, { 11916, 4660, 7490 }, { 10082, 4194, 6554 }, { 9362, 3647, 5825 }, { 8192, 3355, 5243 }, { 7282, 2893, 4559 } };
        private static readonly int[,] Back = { { 10, 16, 13 }, { 11, 18, 14 }, { 13, 20, 16 }, { 14, 23, 18 }, { 16, 25, 20 }, { 18, 29, 23 } };
        private static readonly int[] ZigZag = { 0, 1, 4, 8, 5, 2, 3, 6, 9, 12, 13, 10, 7, 11, 14, 15 };
        private static readonly int[] BlockX = { 0, 1, 0, 1, 2, 3, 2, 3, 0, 1, 0, 1, 2, 3, 2, 3 }, BlockY = { 0, 0, 1, 1, 0, 0, 1, 1, 2, 2, 3, 3, 2, 2, 3, 3 };
        private static readonly int[] ChromaQp = { 29, 30, 31, 32, 32, 33, 34, 34, 35, 35, 36, 36, 37, 37, 37, 38, 38, 38, 39, 39, 39, 39 };

        /// <summary>Which of the quantiser's three steps a coefficient takes: both of its indices even, both odd, or one of each.</summary>
        private static int Place(int i) => (i & 5) == 0 ? 0 : (i & 5) == 5 ? 1 : 2;

        private static void Transform(int[] d)
        {
            for (int i = 0; i < 4; i++)
            {
                int a = d[4 * i] + d[4 * i + 3], b = d[4 * i + 1] + d[4 * i + 2], c = d[4 * i + 1] - d[4 * i + 2], e = d[4 * i] - d[4 * i + 3];
                (d[4 * i], d[4 * i + 1], d[4 * i + 2], d[4 * i + 3]) = (a + b, 2 * e + c, a - b, e - 2 * c);
            }

            for (int i = 0; i < 4; i++)
            {
                int a = d[i] + d[12 + i], b = d[4 + i] + d[8 + i], c = d[4 + i] - d[8 + i], e = d[i] - d[12 + i];
                (d[i], d[4 + i], d[8 + i], d[12 + i]) = (a + b, 2 * e + c, a - b, e - 2 * c);
            }
        }

        private static void Untransform(int[] d)
        {
            for (int i = 0; i < 4; i++)
            {
                int a = d[4 * i] + d[4 * i + 2], b = d[4 * i] - d[4 * i + 2], c = (d[4 * i + 1] >> 1) - d[4 * i + 3], e = d[4 * i + 1] + (d[4 * i + 3] >> 1);
                (d[4 * i], d[4 * i + 1], d[4 * i + 2], d[4 * i + 3]) = (a + e, b + c, b - c, a - e);
            }

            for (int i = 0; i < 4; i++)
            {
                int a = d[i] + d[8 + i], b = d[i] - d[8 + i], c = (d[4 + i] >> 1) - d[12 + i], e = d[4 + i] + (d[12 + i] >> 1);
                (d[i], d[4 + i], d[8 + i], d[12 + i]) = ((a + e + 32) >> 6, (b + c + 32) >> 6, (b - c + 32) >> 6, (a - e + 32) >> 6);
            }
        }

        /// <summary>Quantises a transformed block (from coefficient <paramref name="from"/> on); true when anything is left.</summary>
        private static bool Quantise(int[] d, int qp, int from, bool intra)
        {
            int shift = 15 + qp / 6, round = (1 << shift) / (intra ? 3 : 6), rem = qp % 6;
            bool any = false;
            for (int i = from; i < 16; i++)
            {
                int v = (int)(((long)Math.Abs(d[i]) * Forward[rem, Place(i)] + round) >> shift);
                d[i] = d[i] < 0 ? -v : v;
                any |= v != 0;
            }

            return any;
        }

        private static void Dequantise(int[] d, int qp, int from)
        {
            for (int i = from; i < 16; i++) d[i] = d[i] * Back[qp % 6, Place(i)] << qp / 6;
        }

        // ------------------------------------------------------------------ macroblocks

        private readonly int[][] _luma = NewBlocks(16), _cb = NewBlocks(4), _cr = NewBlocks(4);
        private readonly int[] _lumaDc = new int[16], _scan = new int[16];
        private readonly int[][] _chromaDc = { new int[4], new int[4] };
        private readonly byte[] _predY = new byte[256], _predU = new byte[64], _predV = new byte[64], _tryY = new byte[256], _tryC = new byte[64];

        private static int[][] NewBlocks(int n)
        {
            var b = new int[n][];
            for (int i = 0; i < n; i++) b[i] = new int[16];
            return b;
        }

        private long Sad(byte[] pred, int plane, int x0, int y0, int size)
        {
            long sum = 0;
            int st = _stride[plane];
            var s = _src[plane];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++) sum += Math.Abs(s[(y0 + y) * st + x0 + x] - pred[y * size + x]);
            return sum;
        }

        /// <summary>One of the whole block's predictions from its decoded neighbours (0 from above, 1 from the left, 2 their mean); false where they are off the picture.</summary>
        private bool Predict(byte[] into, int plane, int x0, int y0, int size, int mode)
        {
            int st = _stride[plane];
            var r = _rec[plane];
            bool up = y0 > 0, left = x0 > 0;
            if (mode == 0 && !up || mode == 1 && !left) return false;
            if (mode == 0)
            {
                for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++) into[y * size + x] = r[(y0 - 1) * st + x0 + x];
            }
            else if (mode == 1)
            {
                for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++) into[y * size + x] = r[(y0 + y) * st + x0 - 1];
            }
            else if (size == 16)
            {
                int sum = 0, n = 0;
                if (up) for (int x = 0; x < 16; x++, n++) sum += r[(y0 - 1) * st + x0 + x];
                if (left) for (int y = 0; y < 16; y++, n++) sum += r[(y0 + y) * st + x0 - 1];
                byte v = n == 0 ? (byte)128 : (byte)((sum + n / 2) / n);
                for (int i = 0; i < 256; i++) into[i] = v;
            }
            else
            {
                // chroma's mean, each 4 × 4 corner its own (8.3.4.1)
                for (int by = 0; by < 2; by++)
                for (int bx = 0; bx < 2; bx++)
                {
                    int a = 0, l = 0;
                    if (up) for (int x = 0; x < 4; x++) a += r[(y0 - 1) * st + x0 + 4 * bx + x];
                    if (left) for (int y = 0; y < 4; y++) l += r[(y0 + 4 * by + y) * st + x0 - 1];
                    int v = bx == by ? up && left ? (a + l + 4) >> 3 : up ? (a + 2) >> 2 : left ? (l + 2) >> 2 : 128
                        : bx == 1 ? up ? (a + 2) >> 2 : left ? (l + 2) >> 2 : 128
                        : left ? (l + 2) >> 2 : up ? (a + 2) >> 2 : 128;
                    for (int y = 0; y < 4; y++)
                    for (int x = 0; x < 4; x++) into[(4 * by + y) * 8 + 4 * bx + x] = (byte)v;
                }
            }

            return true;
        }

        private static void Residual(byte[] src, int st, int x0, int y0, byte[] pred, int size, int bx, int by, int[] d)
        {
            for (int y = 0; y < 4; y++)
            for (int x = 0; x < 4; x++) d[4 * y + x] = src[(y0 + by + y) * st + x0 + bx + x] - pred[(by + y) * size + bx + x];
        }

        private static void Rebuild(byte[] rec, int st, int x0, int y0, byte[] pred, int size, int bx, int by, int[] d)
        {
            for (int y = 0; y < 4; y++)
            for (int x = 0; x < 4; x++) rec[(y0 + by + y) * st + x0 + bx + x] = Clip(pred[(by + y) * size + bx + x] + d[4 * y + x]);
        }

        private void IntraBlock(int mx, int my, int typeBase)
        {
            int x0 = mx * 16, y0 = my * 16, mb = my * _mbW + mx;
            _refOf[mb] = -1;
            _mvX[mb] = _mvY[mb] = 0;
            int mode = 2;
            long best = long.MaxValue;
            for (int m = 2; m >= 0; m--)
            {
                if (!Predict(_tryY, 0, x0, y0, 16, m)) continue;
                long s = Sad(_tryY, 0, x0, y0, 16);
                if (s >= best) continue;
                (best, mode) = (s, m);
                Buffer.BlockCopy(_tryY, 0, _predY, 0, 256);
            }

            int chroma = 2;
            best = long.MaxValue;
            for (int m = 2; m >= 0; m--)
            {
                if (!Predict(_tryC, 1, x0 / 2, y0 / 2, 8, m)) continue;
                long s = Sad(_tryC, 1, x0 / 2, y0 / 2, 8);
                Predict(_tryC, 2, x0 / 2, y0 / 2, 8, m);
                s += Sad(_tryC, 2, x0 / 2, y0 / 2, 8);
                if (s < best) (best, chroma) = (s, m);
            }

            Predict(_predU, 1, x0 / 2, y0 / 2, 8, chroma);
            Predict(_predV, 2, x0 / 2, y0 / 2, 8, chroma);

            bool ac = false;
            for (int i = 0; i < 16; i++)
            {
                Residual(_src[0], _stride[0], x0, y0, _predY, 16, BlockX[i] * 4, BlockY[i] * 4, _luma[i]);
                Transform(_luma[i]);
                _lumaDc[BlockY[i] * 4 + BlockX[i]] = _luma[i][0];
                _luma[i][0] = 0;
                ac |= Quantise(_luma[i], _qp, 1, true);
            }

            // the blocks' means, by a transform of their own
            Hadamard(_lumaDc);
            int shift = 16 + _qp / 6, round = (1 << shift) / 3;
            for (int i = 0; i < 16; i++)
            {
                int v = (int)(((long)Math.Abs(_lumaDc[i] >> 1) * Forward[_qp % 6, 0] + round) >> shift);
                _lumaDc[i] = _lumaDc[i] < 0 ? -v : v;
            }

            int cc = ChromaResidual(x0 / 2, y0 / 2, true);
            var b = _bits;
            b.Ue(typeBase + 1 + mode + 4 * cc + (ac ? 12 : 0));
            b.Ue(chroma == 2 ? 0 : chroma == 1 ? 1 : 2);   // chroma's modes: the mean, from the left, from above
            b.Se(0);
            for (int i = 0; i < 16; i++) _scan[i] = _lumaDc[ZigZag[i]];
            Coefficients(_scan, 0, 16, NeighbourTotal(0, mx, my, 0, 0));
            for (int i = 0; i < 16 && ac; i++)
            {
                for (int k = 1; k < 16; k++) _scan[k] = _luma[i][ZigZag[k]];
                _total[0][mb * 16 + BlockY[i] * 4 + BlockX[i]] = (byte)Coefficients(_scan, 1, 15, NeighbourTotal(0, mx, my, BlockX[i], BlockY[i]));
            }

            WriteChroma(mx, my, cc);

            // as the decoder will have it
            Hadamard(_lumaDc);
            for (int i = 0; i < 16; i++)
            {
                int dc = _lumaDc[BlockY[i] * 4 + BlockX[i]] * Back[_qp % 6, 0];
                dc = _qp >= 12 ? dc << (_qp / 6 - 2) : (dc + (1 << (1 - _qp / 6))) >> (2 - _qp / 6);
                Dequantise(_luma[i], _qp, 1);
                _luma[i][0] = dc;
                Untransform(_luma[i]);
                Rebuild(_rec[0], _stride[0], x0, y0, _predY, 16, BlockX[i] * 4, BlockY[i] * 4, _luma[i]);
            }

            RebuildChroma(x0 / 2, y0 / 2);
        }

        private static void Hadamard(int[] d)
        {
            for (int i = 0; i < 4; i++)
            {
                int a = d[4 * i] + d[4 * i + 3], b = d[4 * i + 1] + d[4 * i + 2], c = d[4 * i + 1] - d[4 * i + 2], e = d[4 * i] - d[4 * i + 3];
                (d[4 * i], d[4 * i + 1], d[4 * i + 2], d[4 * i + 3]) = (a + b, e + c, a - b, e - c);
            }

            for (int i = 0; i < 4; i++)
            {
                int a = d[i] + d[12 + i], b = d[4 + i] + d[8 + i], c = d[4 + i] - d[8 + i], e = d[i] - d[12 + i];
                (d[i], d[4 + i], d[8 + i], d[12 + i]) = (a + b, e + c, a - b, e - c);
            }
        }

        private int QpC => _qp < 30 ? _qp : ChromaQp[_qp - 30];

        /// <summary>The colour planes' residuals, quantised: 0 nothing left, 1 only the means, 2 more.</summary>
        private int ChromaResidual(int x0, int y0, bool intra)
        {
            bool dc = false, ac = false;
            int qp = QpC;
            for (int c = 0; c < 2; c++)
            {
                var blocks = c == 0 ? _cb : _cr;
                var pred = c == 0 ? _predU : _predV;
                var m = _chromaDc[c];
                for (int i = 0; i < 4; i++)
                {
                    Residual(_src[c + 1], _stride[c + 1], x0, y0, pred, 8, (i & 1) * 4, (i >> 1) * 4, blocks[i]);
                    Transform(blocks[i]);
                    m[i] = blocks[i][0];
                    blocks[i][0] = 0;
                    ac |= Quantise(blocks[i], qp, 1, intra);
                }

                (m[0], m[1], m[2], m[3]) = (m[0] + m[1] + m[2] + m[3], m[0] - m[1] + m[2] - m[3], m[0] + m[1] - m[2] - m[3], m[0] - m[1] - m[2] + m[3]);
                int shift = 16 + qp / 6, round = (1 << shift) / (intra ? 3 : 6);
                for (int i = 0; i < 4; i++)
                {
                    int v = (int)(((long)Math.Abs(m[i]) * Forward[qp % 6, 0] + round) >> shift);
                    m[i] = m[i] < 0 ? -v : v;
                    dc |= v != 0;
                }
            }

            return ac ? 2 : dc ? 1 : 0;
        }

        private void WriteChroma(int mx, int my, int coded)
        {
            if (coded == 0) return;
            for (int c = 0; c < 2; c++) Coefficients(_chromaDc[c], 0, 4, -1);
            if (coded < 2) return;
            int mb = my * _mbW + mx;
            for (int c = 0; c < 2; c++)
            for (int i = 0; i < 4; i++)
            {
                var block = (c == 0 ? _cb : _cr)[i];
                for (int k = 1; k < 16; k++) _scan[k] = block[ZigZag[k]];
                _total[c + 1][mb * 4 + i] = (byte)Coefficients(_scan, 1, 15, NeighbourTotal(c + 1, mx, my, i & 1, i >> 1));
            }
        }

        private void RebuildChroma(int x0, int y0)
        {
            int qp = QpC;
            Span<int> f = stackalloc int[4];
            for (int c = 0; c < 2; c++)
            {
                var blocks = c == 0 ? _cb : _cr;
                var m = _chromaDc[c];
                f[0] = m[0] + m[1] + m[2] + m[3];
                f[1] = m[0] - m[1] + m[2] - m[3];
                f[2] = m[0] + m[1] - m[2] - m[3];
                f[3] = m[0] - m[1] - m[2] + m[3];
                for (int i = 0; i < 4; i++)
                {
                    Dequantise(blocks[i], qp, 1);
                    blocks[i][0] = (f[i] * Back[qp % 6, 0] << qp / 6) >> 1;
                    Untransform(blocks[i]);
                    Rebuild(_rec[c + 1], _stride[c + 1], x0, y0, c == 0 ? _predU : _predV, 8, (i & 1) * 4, (i >> 1) * 4, blocks[i]);
                }
            }
        }

        // ------------------------------------------------------------------ pictures between

        private void Moved(int x0, int y0, int dx, int dy, byte[] into)
        {
            int st = _stride[0], hy = _mbH * 16;
            var r = _ref[0];
            for (int y = 0; y < 16; y++)
            {
                int sy = Math.Max(0, Math.Min(hy - 1, y0 + y + dy)) * st;
                for (int x = 0; x < 16; x++) into[16 * y + x] = r[sy + Math.Max(0, Math.Min(st - 1, x0 + x + dx))];
            }
        }

        private void MovedChroma(int plane, int x0, int y0, int dx, int dy, byte[] into)
        {
            int st = _stride[plane], h = _mbH * 8;
            var r = _ref[plane];
            int fx = (dx & 1) * 4, fy = (dy & 1) * 4, ix = dx >> 1, iy = dy >> 1;
            int At(int x, int y) => r[Math.Max(0, Math.Min(h - 1, y)) * st + Math.Max(0, Math.Min(st - 1, x))];
            for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
            {
                int px = x0 + x + ix, py = y0 + y + iy;
                into[8 * y + x] = (byte)(((8 - fx) * (8 - fy) * At(px, py) + fx * (8 - fy) * At(px + 1, py) + (8 - fx) * fy * At(px, py + 1) + fx * fy * At(px + 1, py + 1) + 32) >> 6);
            }
        }

        /// <summary>The motion the decoder expects of a block from its neighbours' (8.4.1.3), and a skipped one's.</summary>
        private (int X, int Y, int SkipX, int SkipY) Expected(int mx, int my)
        {
            (bool There, int Ref, int X, int Y) Of(int x, int y)
            {
                if (x < 0 || y < 0 || x >= _mbW) return (false, -1, 0, 0);
                int k = y * _mbW + x;
                return (true, _refOf[k], _refOf[k] < 0 ? 0 : _mvX[k], _refOf[k] < 0 ? 0 : _mvY[k]);
            }

            var a = Of(mx - 1, my);
            var b = Of(mx, my - 1);
            var c = Of(mx + 1, my - 1);
            if (!c.There) c = Of(mx - 1, my - 1);
            int px, py;
            if (!b.There && !c.There && a.There) (px, py) = (a.X, a.Y);
            else
            {
                int same = (a.Ref == 0 ? 1 : 0) + (b.Ref == 0 ? 1 : 0) + (c.Ref == 0 ? 1 : 0);
                if (same == 1) (px, py) = a.Ref == 0 ? (a.X, a.Y) : b.Ref == 0 ? (b.X, b.Y) : (c.X, c.Y);
                else (px, py) = (Median(a.X, b.X, c.X), Median(a.Y, b.Y, c.Y));
            }

            bool still = !a.There || !b.There || a.Ref == 0 && a.X == 0 && a.Y == 0 || b.Ref == 0 && b.X == 0 && b.Y == 0;
            return (px, py, still ? 0 : px, still ? 0 : py);
        }

        private static int Median(int a, int b, int c) => Math.Max(Math.Min(a, b), Math.Min(Math.Max(a, b), c));

        private static readonly int[] InterCode = InterCodes();

        private static int[] InterCodes()
        {
            int[] of = { 0, 16, 1, 2, 4, 8, 32, 3, 5, 10, 12, 15, 47, 7, 11, 13, 14, 6, 9, 31, 35, 37, 42, 44, 33, 34, 36, 40, 39, 43, 45, 46, 17, 18, 20, 24, 19, 21, 26, 28, 23, 27, 29, 30, 22, 25, 38, 41 };
            var code = new int[48];
            for (int i = 0; i < 48; i++) code[of[i]] = i;
            return code;
        }

        private readonly int[] _seekX, _seekY;
        private readonly long[] _seekCost;

        /// <summary>How unlike a block of the picture is to the last one's, moved by whole pixels.</summary>
        private long Unlike(int x0, int y0, int dx, int dy)
        {
            int st = _stride[0], hy = _mbH * 16, rx = x0 + dx, ry = y0 + dy;
            long sum = 0;
            if (Vector<byte>.Count >= 16 && rx >= 0 && ry >= 0 && rx + Math.Max(16, Vector<byte>.Count) <= st && ry + 16 <= hy && x0 + Vector<byte>.Count <= st)
            {
                // sixteen at once: |a − b| is the larger less the smaller
                var total = Vector<uint>.Zero;
                for (int y = 0; y < 16; y++)
                {
                    var a = new Vector<byte>(_src[0], (y0 + y) * st + x0);
                    var b = new Vector<byte>(_ref[0], (ry + y) * st + rx);
                    var d = (Vector.Max(a, b) - Vector.Min(a, b)) & First16;
                    Vector.Widen(d, out var lo, out var hi);
                    Vector.Widen(lo + hi, out var l2, out var h2);
                    total += l2 + h2;
                }

                for (int i = 0; i < Vector<uint>.Count; i++) sum += total[i];
                return sum;
            }

            for (int y = 0; y < 16; y++)
            {
                int sy = Math.Max(0, Math.Min(hy - 1, ry + y)) * st, so = (y0 + y) * st + x0;
                for (int x = 0; x < 16; x++) sum += Math.Abs(_src[0][so + x] - _ref[0][sy + Math.Max(0, Math.Min(st - 1, rx + x))]);
            }

            return sum;
        }

        private static readonly Vector<byte> First16 = MaskOf16();

        private static Vector<byte> MaskOf16()
        {
            var m = new byte[Vector<byte>.Count];
            for (int i = 0; i < Math.Min(16, m.Length); i++) m[i] = 255;
            return new Vector<byte>(m);
        }

        /// <summary>
        /// Where each of a row's blocks came from: nowhere else, as it moved in the last picture, and a walk downhill from the better of
        /// them. It reads only the picture and the last one, so the rows are sought on every core.
        /// </summary>
        private void Seek(int my)
        {
            for (int mx = 0; mx < _mbW; mx++)
            {
                int x0 = mx * 16, y0 = my * 16, mb = my * _mbW + mx, bx = 0, by = 0, was = _seekX[mb], wasY = _seekY[mb];
                long best = Unlike(x0, y0, 0, 0);
                if (best > 256)
                {
                    void Look(int dx, int dy)
                    {
                        if (Math.Abs(dx) > 60 || Math.Abs(dy) > 60 || dx == bx && dy == by) return;
                        long s = Unlike(x0, y0, dx, dy) + 2 * (Math.Abs(dx) + Math.Abs(dy)) + 64;
                        if (s < best) (best, bx, by) = (s, dx, dy);
                    }

                    Look(was, wasY);
                    if (mx > 0) Look(_seekX[mb - 1], _seekY[mb - 1]);
                    for (int step = 8; step >= 1; step /= 2)
                    for (int turn = 0; turn < 8; turn++)
                    {
                        int cx = bx, cy = by;
                        Look(cx + step, cy);
                        Look(cx - step, cy);
                        Look(cx, cy + step);
                        Look(cx, cy - step);
                        if (bx == cx && by == cy) break;
                    }
                }

                (_seekX[mb], _seekY[mb], _seekCost[mb]) = (bx, by, best);
            }
        }

        private void InterBlock(int mx, int my, ref int skipped)
        {
            int x0 = mx * 16, y0 = my * 16, mb = my * _mbW + mx;
            var (px, py, sx, sy) = Expected(mx, my);
            int bx = _seekX[mb], by = _seekY[mb];
            long best = _seekCost[mb];
            Moved(x0, y0, bx, by, _predY);

            // a block that looks like nothing in the last picture is better told from its own neighbours
            if (best > 16 * 256)
            {
                long alone = long.MaxValue;
                for (int m = 0; m < 3; m++)
                    if (Predict(_tryY, 0, x0, y0, 16, m)) alone = Math.Min(alone, Sad(_tryY, 0, x0, y0, 16));
                if (alone + 512 < best)
                {
                    _bits.Ue(skipped);
                    skipped = 0;
                    IntraBlock(mx, my, 5);
                    return;
                }
            }

            MovedChroma(1, x0 / 2, y0 / 2, bx, by, _predU);
            MovedChroma(2, x0 / 2, y0 / 2, bx, by, _predV);
            int coded = 0;
            for (int i = 0; i < 16; i++)
            {
                Residual(_src[0], _stride[0], x0, y0, _predY, 16, BlockX[i] * 4, BlockY[i] * 4, _luma[i]);
                Transform(_luma[i]);
                if (Quantise(_luma[i], _qp, 0, false)) coded |= 1 << (i >> 2);
            }

            int cc = ChromaResidual(x0 / 2, y0 / 2, false);
            coded |= cc << 4;
            (_refOf[mb], _mvX[mb], _mvY[mb]) = (0, 4 * bx, 4 * by);
            if (coded == 0 && 4 * bx == sx && 4 * by == sy) skipped++;
            else
            {
                var b = _bits;
                b.Ue(skipped);
                skipped = 0;
                b.Ue(0);
                b.Se(4 * bx - px);
                b.Se(4 * by - py);
                b.Ue(InterCode[coded]);
                if (coded != 0) b.Se(0);
                for (int i = 0; i < 16; i++)
                {
                    if ((coded >> (i >> 2) & 1) == 0) continue;
                    for (int k = 0; k < 16; k++) _scan[k] = _luma[i][ZigZag[k]];
                    _total[0][mb * 16 + BlockY[i] * 4 + BlockX[i]] = (byte)Coefficients(_scan, 0, 16, NeighbourTotal(0, mx, my, BlockX[i], BlockY[i]));
                }

                WriteChroma(mx, my, cc);
            }

            for (int i = 0; i < 16; i++)
            {
                if ((coded >> (i >> 2) & 1) == 0) Array.Clear(_luma[i], 0, 16);
                else
                {
                    Dequantise(_luma[i], _qp, 0);
                    Untransform(_luma[i]);
                }

                Rebuild(_rec[0], _stride[0], x0, y0, _predY, 16, BlockX[i] * 4, BlockY[i] * 4, _luma[i]);
            }

            RebuildChroma(x0 / 2, y0 / 2);
        }

        // ------------------------------------------------------------------ CAVLC (9.2)

        /// <summary>The number the decoder expects of a block's coefficients from the blocks left of it and above it.</summary>
        private int NeighbourTotal(int plane, int mx, int my, int bx, int by)
        {
            int side = plane == 0 ? 4 : 2, per = side * side;
            int a = -1, b = -1;
            if (bx > 0) a = _total[plane][(my * _mbW + mx) * per + by * side + bx - 1];
            else if (mx > 0) a = _total[plane][(my * _mbW + mx - 1) * per + by * side + side - 1];
            if (by > 0) b = _total[plane][(my * _mbW + mx) * per + (by - 1) * side + bx];
            else if (my > 0) b = _total[plane][((my - 1) * _mbW + mx) * per + (side - 1) * side + bx];
            return a >= 0 && b >= 0 ? (a + b + 1) >> 1 : a >= 0 ? a : b >= 0 ? b : 0;
        }

        private static readonly byte[][] TokenLength =
        {
            new byte[]
            {
                1, 0, 0, 0, 6, 2, 0, 0, 8, 6, 3, 0, 9, 8, 7, 5, 10, 9, 8, 6, 11, 10, 9, 7, 13, 11, 10, 8, 13, 13, 11, 9, 13, 13, 13, 10,
                14, 14, 13, 11, 14, 14, 14, 13, 15, 15, 14, 14, 15, 15, 15, 14, 16, 15, 15, 15, 16, 16, 16, 15, 16, 16, 16, 16, 16, 16, 16, 16
            },
            new byte[]
            {
                2, 0, 0, 0, 6, 2, 0, 0, 6, 5, 3, 0, 7, 6, 6, 4, 8, 6, 6, 4, 8, 7, 7, 5, 9, 8, 8, 6, 11, 9, 9, 6, 11, 11, 11, 7,
                12, 11, 11, 9, 12, 12, 12, 11, 12, 12, 12, 11, 13, 13, 13, 12, 13, 13, 13, 13, 13, 14, 13, 13, 14, 14, 14, 13, 14, 14, 14, 14
            },
            new byte[]
            {
                4, 0, 0, 0, 6, 4, 0, 0, 6, 5, 4, 0, 6, 5, 5, 4, 7, 5, 5, 4, 7, 5, 5, 4, 7, 6, 6, 4, 7, 6, 6, 4, 8, 7, 7, 5,
                8, 8, 7, 6, 9, 8, 8, 7, 9, 9, 8, 8, 9, 9, 9, 8, 10, 9, 9, 9, 10, 10, 10, 10, 10, 10, 10, 10, 10, 10, 10, 10
            },
            new byte[] { 2, 0, 0, 0, 6, 1, 0, 0, 6, 6, 3, 0, 6, 7, 7, 6, 6, 8, 8, 7 }
        };

        private static readonly byte[][] TokenBits =
        {
            new byte[]
            {
                1, 0, 0, 0, 5, 1, 0, 0, 7, 4, 1, 0, 7, 6, 5, 3, 7, 6, 5, 3, 7, 6, 5, 4, 15, 6, 5, 4, 11, 14, 5, 4, 8, 10, 13, 4,
                15, 14, 9, 4, 11, 10, 13, 12, 15, 14, 9, 12, 11, 10, 13, 8, 15, 1, 9, 12, 11, 14, 13, 8, 7, 10, 9, 12, 4, 6, 5, 8
            },
            new byte[]
            {
                3, 0, 0, 0, 11, 2, 0, 0, 7, 7, 3, 0, 7, 10, 9, 5, 7, 6, 5, 4, 4, 6, 5, 6, 7, 6, 5, 8, 15, 6, 5, 4, 11, 14, 13, 4,
                15, 10, 9, 4, 11, 14, 13, 12, 8, 10, 9, 8, 15, 14, 13, 12, 11, 10, 9, 12, 7, 11, 6, 8, 9, 8, 10, 1, 7, 6, 5, 4
            },
            new byte[]
            {
                15, 0, 0, 0, 15, 14, 0, 0, 11, 15, 13, 0, 8, 12, 14, 12, 15, 10, 11, 11, 11, 8, 9, 10, 9, 14, 13, 9, 8, 10, 9, 8, 15, 14, 13, 13,
                11, 14, 10, 12, 15, 10, 13, 12, 11, 14, 9, 12, 8, 10, 13, 8, 13, 7, 9, 12, 9, 12, 11, 10, 5, 8, 7, 6, 1, 4, 3, 2
            },
            new byte[] { 1, 0, 0, 0, 7, 1, 0, 0, 4, 6, 1, 0, 3, 3, 2, 5, 2, 3, 2, 0 }
        };

        private static readonly byte[][] ZerosLength =
        {
            new byte[] { 1, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 9 }, new byte[] { 3, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 6, 6, 6, 6 },
            new byte[] { 4, 3, 3, 3, 4, 4, 3, 3, 4, 5, 5, 6, 5, 6 }, new byte[] { 5, 3, 4, 4, 3, 3, 3, 4, 3, 4, 5, 5, 5 },
            new byte[] { 4, 4, 4, 3, 3, 3, 3, 3, 4, 5, 4, 5 }, new byte[] { 6, 5, 3, 3, 3, 3, 3, 3, 4, 3, 6 }, new byte[] { 6, 5, 3, 3, 3, 2, 3, 4, 3, 6 },
            new byte[] { 6, 4, 5, 3, 2, 2, 3, 3, 6 }, new byte[] { 6, 6, 4, 2, 2, 3, 2, 5 }, new byte[] { 5, 5, 3, 2, 2, 2, 4 }, new byte[] { 4, 4, 3, 3, 1, 3 },
            new byte[] { 4, 4, 2, 1, 3 }, new byte[] { 3, 3, 1, 2 }, new byte[] { 2, 2, 1 }, new byte[] { 1, 1 }
        };

        private static readonly byte[][] ZerosBits =
        {
            new byte[] { 1, 3, 2, 3, 2, 3, 2, 3, 2, 3, 2, 3, 2, 3, 2, 1 }, new byte[] { 7, 6, 5, 4, 3, 5, 4, 3, 2, 3, 2, 3, 2, 1, 0 },
            new byte[] { 5, 7, 6, 5, 4, 3, 4, 3, 2, 3, 2, 1, 1, 0 }, new byte[] { 3, 7, 5, 4, 6, 5, 4, 3, 3, 2, 2, 1, 0 },
            new byte[] { 5, 4, 3, 7, 6, 5, 4, 3, 2, 1, 1, 0 }, new byte[] { 1, 1, 7, 6, 5, 4, 3, 2, 1, 1, 0 }, new byte[] { 1, 1, 5, 4, 3, 3, 2, 1, 1, 0 },
            new byte[] { 1, 1, 1, 3, 3, 2, 2, 1, 0 }, new byte[] { 1, 0, 1, 3, 2, 1, 1, 1 }, new byte[] { 1, 0, 1, 3, 2, 1, 1 }, new byte[] { 0, 1, 1, 2, 1, 3 },
            new byte[] { 0, 1, 1, 1, 1 }, new byte[] { 0, 1, 1, 1 }, new byte[] { 0, 1, 1 }, new byte[] { 0, 1 }
        };

        private static readonly byte[][] ChromaZerosLength = { new byte[] { 1, 2, 3, 3 }, new byte[] { 1, 2, 2 }, new byte[] { 1, 1 } };
        private static readonly byte[][] ChromaZerosBits = { new byte[] { 1, 1, 1, 0 }, new byte[] { 1, 1, 0 }, new byte[] { 1, 0 } };

        private static readonly byte[][] RunLength =
        {
            new byte[] { 1, 1 }, new byte[] { 1, 2, 2 }, new byte[] { 2, 2, 2, 2 }, new byte[] { 2, 2, 2, 3, 3 }, new byte[] { 2, 2, 3, 3, 3, 3 },
            new byte[] { 2, 3, 3, 3, 3, 3, 3 }, new byte[] { 3, 3, 3, 3, 3, 3, 3, 4, 5, 6, 7, 8, 9, 10, 11 }
        };

        private static readonly byte[][] RunBits =
        {
            new byte[] { 1, 0 }, new byte[] { 1, 1, 0 }, new byte[] { 3, 2, 1, 0 }, new byte[] { 3, 2, 1, 1, 0 }, new byte[] { 3, 2, 3, 2, 1, 0 },
            new byte[] { 3, 0, 1, 3, 2, 5, 4 }, new byte[] { 7, 6, 5, 4, 3, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1 }
        };

        /// <summary>
        /// Writes a block's coefficients in scan order (<paramref name="most"/> of them from <paramref name="from"/>); how many are not
        /// nought. <paramref name="expected"/>: the number its neighbours have, −1 for the colour planes' means.
        /// </summary>
        private int Coefficients(int[] scan, int from, int most, int expected)
        {
            var b = _bits;
            Span<int> level = stackalloc int[16], run = stackalloc int[16];
            int total = 0, gap = 0, last = -1;
            for (int i = most - 1; i >= 0; i--)
            {
                int v = scan[from + i];
                if (v == 0)
                {
                    gap++;
                    continue;
                }

                if (total > 0) run[total - 1] = gap;
                else last = i;
                gap = 0;
                level[total++] = v;
            }

            int ones = 0;
            while (ones < total && ones < 3 && Math.Abs(level[ones]) == 1) ones++;
            if (expected >= 8) b.Put(total == 0 ? 3 : 4 * (total - 1) + ones, 6);
            else
            {
                int table = expected < 0 ? 3 : expected < 2 ? 0 : expected < 4 ? 1 : 2, at = 4 * total + ones;
                b.Put(TokenBits[table][at], TokenLength[table][at]);
            }

            if (total == 0) return 0;
            for (int i = 0; i < ones; i++) b.Put(level[i] < 0 ? 1 : 0, 1);
            int suffix = total > 10 && ones < 3 ? 1 : 0;
            for (int i = ones; i < total; i++)
            {
                int v = level[i], code = v > 0 ? 2 * v - 2 : -2 * v - 1;
                if (i == ones && ones < 3) code -= 2;
                if (suffix == 0 && code < 14) b.Put(1, code + 1);
                else if (suffix == 0 && code < 30)
                {
                    b.Put(1, 15);
                    b.Put(code - 14, 4);
                }
                else if (suffix > 0 && code < 15 << suffix)
                {
                    b.Put(1, (code >> suffix) + 1);
                    b.Put(code & ((1 << suffix) - 1), suffix);
                }
                else
                {
                    // a prefix of 15 and 12 bits; a larger one a longer prefix each time
                    int rest = code - (suffix == 0 ? 30 : 15 << suffix), prefix = 15;
                    while (rest >= 1 << (prefix - 3))
                    {
                        rest -= 1 << (prefix - 3);
                        prefix++;
                    }

                    b.Put(1, prefix + 1);
                    b.Put(rest, prefix - 3);
                }

                if (suffix == 0) suffix = 1;
                if (Math.Abs(v) > 3 << (suffix - 1) && suffix < 6) suffix++;
            }

            int zeros = last + 1 - total;
            if (total < most)
            {
                if (expected < 0) b.Put(ChromaZerosBits[total - 1][zeros], ChromaZerosLength[total - 1][zeros]);
                else b.Put(ZerosBits[total - 1][zeros], ZerosLength[total - 1][zeros]);
            }

            for (int i = 0; i < total - 1 && zeros > 0; i++)
            {
                int table = Math.Min(zeros, 7) - 1;
                b.Put(RunBits[table][run[i]], RunLength[table][run[i]]);
                zeros -= run[i];
            }

            return total;
        }

        // ------------------------------------------------------------------ bits

        private sealed class BitWriter
        {
            private readonly List<byte> _bytes = new List<byte>(4096);
            private int _part, _held;

            public void Put(int value, int bits)
            {
                for (int i = bits - 1; i >= 0; i--)
                {
                    _part = _part << 1 | (value >> i & 1);
                    if (++_held < 8) continue;
                    _bytes.Add((byte)_part);
                    _part = _held = 0;
                }
            }

            public void Ue(int v)
            {
                int n = v + 1, bits = 0;
                while (n >> bits > 1) bits++;
                Put(0, bits);
                Put(n, bits + 1);
            }

            public void Se(int v) => Ue(v > 0 ? 2 * v - 1 : -2 * v);

            /// <summary>The unit closed with its stop bit, and kept free of start codes (00 00 00 … 03 gets an 03 put in).</summary>
            public byte[] Nal()
            {
                Put(1, 1);
                while (_held != 0) Put(0, 1);
                var safe = new List<byte>(_bytes.Count + 16);
                int zeros = 0;
                foreach (byte v in _bytes)
                {
                    if (zeros >= 2 && v <= 3)
                    {
                        safe.Add(3);
                        zeros = 0;
                    }

                    safe.Add(v);
                    zeros = v == 0 ? zeros + 1 : 0;
                }

                return safe.ToArray();
            }
        }
    }
}
