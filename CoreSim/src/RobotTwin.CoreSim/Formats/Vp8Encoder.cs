using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>
    /// [video-cikti] The engine's own VP8 encoder (RFC 6386), for WebM films. A key picture now and then, the others from the last:
    /// each 16 × 16 block is predicted either where it stood in the picture before (no motion) or from its neighbours already coded
    /// (DC, vertical, horizontal or TrueMotion), whichever comes nearer; its difference turned (4 × 4 DCT, the blocks' DCs once more by a
    /// Walsh–Hadamard), quantized by the quality, and coded by the standard's boolean coder with its default probabilities; a block
    /// that has not changed is skipped. The loop filter is off, so the picture the encoder keeps is the one a decoder makes, to the bit
    /// (<see cref="Decoded"/>). Colours as BT.601 (the colour space VP8 names).
    /// </summary>
    public sealed class Vp8Encoder
    {
        private readonly int _w, _h, _mbW, _mbH, _qi, _keyEvery;
        private readonly byte[][] _src = new byte[3][], _rec = new byte[3][], _last = new byte[3][];
        private int _frame;
        private bool _key;
        private readonly int[] _stride = new int[3];
        private readonly int _y1Dc, _y1Ac, _y2Dc, _y2Ac, _uvDc, _uvAc;

        // by macroblock: its modes, whether it has no coefficients, and its 25 blocks' quantized coefficients (natural order)
        private readonly int[] _yMode, _uvMode;
        private readonly bool[] _skip, _inter;
        private readonly short[] _coeffs;

        private const int DcPred = 0, VPred = 1, HPred = 2, TmPred = 3;

        /// <summary>An encoder of pictures of a size, <paramref name="quality"/> 1 … 100 (70: hard to tell from the picture), a key picture every <paramref name="keyEvery"/>.</summary>
        public Vp8Encoder(int width, int height, int quality = 70, int keyEvery = 120)
        {
            _keyEvery = Math.Max(1, keyEvery);
            if (width < 2 || height < 2 || width > 16383 || height > 16383) throw new ArgumentOutOfRangeException(nameof(width), "2 … 16383");
            _w = width;
            _h = height;
            _mbW = (width + 15) / 16;
            _mbH = (height + 15) / 16;
            // the standard's quantizer index 0 … 127 along the quality: 100 → 0, 70 → 38, 1 → 127
            _qi = (int)Math.Round((100 - Math.Max(1, Math.Min(100, quality))) * 127.0 / 99);
            _y1Dc = Vp8Tables.DcQuant[_qi];
            _y1Ac = Vp8Tables.AcQuant[_qi];
            _y2Dc = Vp8Tables.DcQuant[_qi] * 2;
            _y2Ac = Math.Max(8, Vp8Tables.AcQuant[_qi] * 155 / 100);
            _uvDc = Math.Min(132, (int)Vp8Tables.DcQuant[_qi]);
            _uvAc = Vp8Tables.AcQuant[_qi];
            for (int c = 0; c < 3; c++)
            {
                _stride[c] = c == 0 ? _mbW * 16 : _mbW * 8;
                int size = _stride[c] * (c == 0 ? _mbH * 16 : _mbH * 8);
                _src[c] = new byte[size];
                _rec[c] = new byte[size];
                _last[c] = new byte[size];
            }

            int mbs = _mbW * _mbH;
            _yMode = new int[mbs];
            _uvMode = new int[mbs];
            _skip = new bool[mbs];
            _inter = new bool[mbs];
            _coeffs = new short[mbs * 25 * 16];
        }

        public int Width => _w;

        public int Height => _h;

        /// <summary>The quantizer step index the quality gives (0 … 127).</summary>
        internal int QuantizerIndex => _qi;

        /// <summary>A picture (rgb8, row by row) as one VP8 frame.</summary>
        public byte[] Encode(byte[] rgb) => Encode(rgb, out _);

        /// <summary>A picture (rgb8, row by row) as one VP8 frame; <paramref name="key"/>: whether it is a key picture.</summary>
        public byte[] Encode(byte[] rgb, out bool key)
        {
            if (rgb == null || rgb.Length < _w * _h * 3) throw new ArgumentException("rgb8 of the encoder's size", nameof(rgb));
            key = _key = _frame % _keyEvery == 0;
            _frame++;
            ToYuv(rgb);
            Array.Clear(_coeffs, 0, _coeffs.Length);
            int skips = 0, inters = 0;
            for (int my = 0; my < _mbH; my++)
            for (int mx = 0; mx < _mbW; mx++)
            {
                int m = my * _mbW + mx;
                _inter[m] = !_key && StillNearer(mx, my);
                if (_inter[m]) inters++;
                Luma(mx, my, m);
                Chroma(mx, my, m);
                bool none = true;
                for (int i = m * 400, end = i + 400; i < end && none; i++) none = _coeffs[i] == 0;
                _skip[m] = none;
                if (none) skips++;
            }

            // the first partition: the frame's header, then each macroblock's
            var head = new BoolWriter();
            if (_key)
            {
                head.Literal(0, 1);   // colour space: BT.601
                head.Literal(0, 1);   // the decoder clamps
            }

            head.Literal(0, 1);   // no segments
            head.Literal(0, 1);   // the normal loop filter …
            head.Literal(0, 6);   // … at level 0: none
            head.Literal(0, 3);   // sharpness
            head.Literal(0, 1);   // no loop filter adjustments
            head.Literal(0, 2);   // one partition of coefficients
            head.Literal(_qi, 7);
            for (int i = 0; i < 5; i++) head.Literal(0, 1);   // no quantizer deltas
            if (!_key)
            {
                head.Literal(0, 1);   // the golden picture is not refreshed
                head.Literal(0, 1);   // nor the alternate
                head.Literal(0, 2);   // nothing copied to the golden …
                head.Literal(0, 2);   // … nor to the alternate
                head.Literal(0, 1);   // no sign bias, golden
                head.Literal(0, 1);   // nor alternate
            }

            head.Literal(1, 1);   // the probabilities stay (they are the defaults)
            if (!_key) head.Literal(1, 1);   // this picture is the last one for the next
            for (int i = 0; i < Vp8Tables.CoeffUpdateProbs.Length; i++) head.Bool(Vp8Tables.CoeffUpdateProbs[i], false);
            bool skipping = skips > 0;
            int probSkipFalse = Math.Max(1, Math.Min(254, (int)Math.Round(256.0 * (_skip.Length - skips) / _skip.Length)));
            head.Literal(skipping ? 1 : 0, 1);
            if (skipping) head.Literal(probSkipFalse, 8);
            int probIntra = Math.Max(1, Math.Min(254, (int)Math.Round(256.0 * (_skip.Length - inters) / _skip.Length)));
            if (!_key)
            {
                head.Literal(probIntra, 8);
                head.Literal(255, 8);   // every block that is not intra is from the last picture
                head.Literal(128, 8);   // (the golden's: not asked)
                head.Literal(0, 1);     // the default probabilities of the luma …
                head.Literal(0, 1);     // … and chroma modes
                for (int i = 0; i < 2; i++)
                for (int j = 0; j < 19; j++) head.Bool(MvUpdateProbs[i * 19 + j], false);   // nor of the motion vectors
            }

            for (int m = 0; m < _skip.Length; m++)
            {
                if (skipping) head.Bool(probSkipFalse, _skip[m]);
                int y = _yMode[m], uv = _uvMode[m];
                if (_key)
                {
                    // key picture luma modes (kf_ymode_tree, 145 156 163 128): DC 100, V 101, H 110, TM 111
                    head.Bool(145, true);
                    head.Bool(156, y >= HPred);
                    if (y < HPred) head.Bool(163, y == VPred);
                    else head.Bool(128, y == TmPred);
                    UvMode(head, uv, 142, 114, 183);
                    continue;
                }

                head.Bool(probIntra, _inter[m]);
                if (_inter[m])
                {
                    head.Bool(255, false);   // from the last picture
                    head.Bool(ModeContexts[ZeroCount(m) * 4], false);   // no motion (mv_ref_tree: zero = 0)
                    continue;
                }

                // luma modes of an intra block among others (ymode_tree, 112 86 140 37): DC 0, V 100, H 101, TM 110
                head.Bool(112, y != DcPred);
                if (y != DcPred)
                {
                    head.Bool(86, y == TmPred);
                    if (y != TmPred) head.Bool(140, y == HPred);
                    else head.Bool(37, false);
                }

                UvMode(head, uv, 162, 101, 204);
            }

            var first = head.Finish();
            var tokens = Tokens(skipping);
            int size = first.Length, lead = _key ? 10 : 3;
            if (size >= 1 << 19) throw new InvalidOperationException("the frame's first partition is too large");
            var frame = new byte[lead + first.Length + tokens.Length];
            int tag = (_key ? 0 : 1) | (0 << 1) | (1 << 4) | (size << 5);   // key or not, version 0, shown
            frame[0] = (byte)tag;
            frame[1] = (byte)(tag >> 8);
            frame[2] = (byte)(tag >> 16);
            if (_key)
            {
                frame[3] = 0x9d;
                frame[4] = 0x01;
                frame[5] = 0x2a;
                frame[6] = (byte)_w;
                frame[7] = (byte)(_w >> 8);
                frame[8] = (byte)_h;
                frame[9] = (byte)(_h >> 8);
            }

            Buffer.BlockCopy(first, 0, frame, lead, first.Length);
            Buffer.BlockCopy(tokens, 0, frame, lead + first.Length, tokens.Length);
            for (int c = 0; c < 3; c++) Buffer.BlockCopy(_rec[c], 0, _last[c], 0, _rec[c].Length);   // the next picture's reference
            return frame;
        }

        private static void UvMode(BoolWriter head, int uv, int p0, int p1, int p2)
        {
            // uv_mode_tree: DC 0, V 10, H 110, TM 111
            head.Bool(p0, uv != DcPred);
            if (uv == DcPred) return;
            head.Bool(p1, uv != VPred);
            if (uv != VPred) head.Bool(p2, uv == TmPred);
        }

        /// <summary>RFC 6386 §16.3's census for a block whose neighbours have no motion: 2 for the one above and the one left, 1 for the one above-left, if not intra (out of the picture: intra).</summary>
        private int ZeroCount(int m)
        {
            int mx = m % _mbW, my = m / _mbW, n = 0;
            if (my > 0 && _inter[m - _mbW]) n += 2;
            if (mx > 0 && _inter[m - 1]) n += 2;
            if (mx > 0 && my > 0 && _inter[m - _mbW - 1]) n += 1;
            return n;
        }

        /// <summary>vp8_mode_contexts [6][4] (RFC 6386 §16.3).</summary>
        private static readonly byte[] ModeContexts = { 7, 1, 1, 143, 14, 18, 14, 107, 135, 64, 57, 68, 60, 56, 128, 65, 159, 134, 128, 34, 234, 188, 128, 28 };

        /// <summary>vp8_mv_update_probs [2][19] (RFC 6386 §17.2).</summary>
        private static readonly byte[] MvUpdateProbs =
        {
            237, 246, 253, 253, 254, 254, 254, 254, 254, 254, 254, 254, 254, 254, 250, 250, 252, 254, 254,
            231, 243, 245, 253, 254, 254, 254, 254, 254, 254, 254, 254, 254, 254, 251, 251, 254, 254, 254
        };

        /// <summary>Whether the block where it stood in the last picture comes nearer than any prediction from its neighbours.</summary>
        private bool StillNearer(int mx, int my)
        {
            int still = 0, x0 = mx * 16, y0 = my * 16, s = _stride[0];
            for (int j = 0; j < 16; j++)
            for (int i = 0; i < 16; i++)
            {
                int k = (y0 + j) * s + x0 + i;
                still += Math.Abs(_src[0][k] - _last[0][k]);
            }

            int best = int.MaxValue;
            for (int mode = 0; mode < 4; mode++)
            {
                Predict(0, x0, y0, 16, mode, _try16);
                best = Math.Min(best, Cost(0, x0, y0, 16, _try16));
            }

            return still <= best;
        }

        /// <summary>The last picture as a decoder has it (its planes one after the other, yuv420p), for a test against one.</summary>
        internal byte[] Decoded()
        {
            int cw = (_w + 1) / 2, ch = (_h + 1) / 2;
            var all = new byte[_w * _h + 2 * cw * ch];
            for (int i = 0; i < _h; i++) Buffer.BlockCopy(_rec[0], i * _stride[0], all, i * _w, _w);
            for (int c = 0; c < 2; c++)
            for (int i = 0; i < ch; i++) Buffer.BlockCopy(_rec[c + 1], i * _stride[1], all, _w * _h + (c * ch + i) * cw, cw);
            return all;
        }

        // ------------------------------------------------------------------ colour

        private void ToYuv(byte[] rgb)
        {
            int sy = _stride[0], sc = _stride[1], hy = _mbH * 16;
            // BT.601 in whole numbers, 2¹⁶ to one: the same bytes on every machine
            Parallel.For(0, hy, y =>
            {
                int row = Math.Min(y, _h - 1) * _w * 3;
                for (int x = 0; x < sy; x++)
                {
                    int p = row + Math.Min(x, _w - 1) * 3;
                    _src[0][y * sy + x] = (byte)((16843 * rgb[p] + 33030 * rgb[p + 1] + 6423 * rgb[p + 2] + (16 << 16) + 32768) >> 16);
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

                    _src[1][y * sc + x] = Clip((-9699 * r - 19071 * g + 28770 * bl + (128 << 18) + 131072) >> 18);
                    _src[2][y * sc + x] = Clip((28770 * r - 24117 * g - 4653 * bl + (128 << 18) + 131072) >> 18);
                }
            });
        }

        private static byte Clip(int v) => (byte)(v < 0 ? 0 : v > 255 ? 255 : v);

        // ------------------------------------------------------------------ prediction

        /// <summary>
        /// A block's prediction from the picture as decoded so far (RFC 6386 §12): out of the picture the row above is 127 and the
        /// column to the left 129, the corner 127 on the top row and 129 on the left; DC averages what there is (128 with nothing).
        /// </summary>
        private void Predict(int plane, int x0, int y0, int n, int mode, byte[] into)
        {
            var rec = _rec[plane];
            int s = _stride[plane];
            bool top = y0 > 0, left = x0 > 0;
            int Above(int i) => top ? rec[(y0 - 1) * s + x0 + i] : 127;
            int Left(int j) => left ? rec[(y0 + j) * s + x0 - 1] : 129;
            switch (mode)
            {
                case DcPred:
                {
                    int sum = 0, shift = n == 16 ? 3 : 2, dc;
                    if (top) for (int i = 0; i < n; i++) sum += Above(i);
                    if (left) for (int j = 0; j < n; j++) sum += Left(j);
                    dc = top && left ? (sum + n) >> (shift + 2) : top || left ? (sum + n / 2) >> (shift + 1) : 128;
                    for (int k = 0; k < n * n; k++) into[k] = (byte)dc;
                    break;
                }
                case VPred:
                    for (int j = 0; j < n; j++)
                    for (int i = 0; i < n; i++) into[j * n + i] = (byte)Above(i);
                    break;
                case HPred:
                    for (int j = 0; j < n; j++)
                    for (int i = 0; i < n; i++) into[j * n + i] = (byte)Left(j);
                    break;
                default:
                {
                    int p = !top ? 127 : !left ? 129 : rec[(y0 - 1) * s + x0 - 1];
                    for (int j = 0; j < n; j++)
                    for (int i = 0; i < n; i++) into[j * n + i] = Clip(Left(j) + Above(i) - p);
                    break;
                }
            }
        }

        private int Cost(int plane, int x0, int y0, int n, byte[] predicted)
        {
            var src = _src[plane];
            int s = _stride[plane], cost = 0;
            for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++) cost += Math.Abs(src[(y0 + j) * s + x0 + i] - predicted[j * n + i]);
            return cost;
        }

        private readonly byte[] _pred16 = new byte[256], _try16 = new byte[256], _predU = new byte[64], _predV = new byte[64], _tryU = new byte[64], _tryV = new byte[64];

        private void Luma(int mx, int my, int m)
        {
            int x0 = mx * 16, y0 = my * 16, best = int.MaxValue;
            if (_inter[m])
            {
                // where it stood: the last picture's block, as it is
                for (int j = 0; j < 16; j++) Buffer.BlockCopy(_last[0], (y0 + j) * _stride[0] + x0, _pred16, j * 16, 16);
                best = -1;
            }

            for (int mode = 0; mode < 4 && best >= 0; mode++)
            {
                Predict(0, x0, y0, 16, mode, _try16);
                int c = Cost(0, x0, y0, 16, _try16);
                if (c >= best) continue;
                best = c;
                _yMode[m] = mode;
                Buffer.BlockCopy(_try16, 0, _pred16, 0, 256);
            }

            // each 4 × 4 block's transform; their DCs once more through the second-order block
            var src = _src[0];
            int s = _stride[0];
            var dct = new int[16][];
            var dcs = new double[16];
            var residual = new int[16];
            for (int b = 0; b < 16; b++)
            {
                int bx = (b & 3) * 4, by = (b >> 2) * 4;
                for (int j = 0; j < 4; j++)
                for (int i = 0; i < 4; i++) residual[j * 4 + i] = src[(y0 + by + j) * s + x0 + bx + i] - _pred16[(by + j) * 16 + bx + i];
                dct[b] = ForwardDct(residual, out dcs[b]);
            }

            int baseY2 = (m * 25 + 24) * 16;
            var y2 = ForwardWalsh(dcs);
            var y2Dequant = new short[16];
            for (int k = 0; k < 16; k++)
            {
                int step = k == 0 ? _y2Dc : _y2Ac, q = Quantize(y2[k], step, 0.5);
                _coeffs[baseY2 + k] = (short)q;
                y2Dequant[k] = (short)(q * step);
            }

            var dcOut = InverseWalsh(y2Dequant);
            var coeffs = new short[16];
            for (int b = 0; b < 16; b++)
            {
                int baseB = (m * 25 + b) * 16;
                coeffs[0] = dcOut[b];
                for (int k = 1; k < 16; k++)
                {
                    int q = Quantize(dct[b][k], _y1Ac, 0.4);
                    _coeffs[baseB + k] = (short)q;
                    coeffs[k] = (short)(q * _y1Ac);
                }

                int bx = (b & 3) * 4, by = (b >> 2) * 4;
                InverseDctAdd(coeffs, _pred16, by * 16 + bx, 16, _rec[0], (y0 + by) * s + x0 + bx, s);
            }
        }

        private void Chroma(int mx, int my, int m)
        {
            int x0 = mx * 8, y0 = my * 8, best = int.MaxValue;
            if (_inter[m])
            {
                for (int j = 0; j < 8; j++)
                {
                    Buffer.BlockCopy(_last[1], (y0 + j) * _stride[1] + x0, _predU, j * 8, 8);
                    Buffer.BlockCopy(_last[2], (y0 + j) * _stride[1] + x0, _predV, j * 8, 8);
                }

                best = -1;
            }

            for (int mode = 0; mode < 4 && best >= 0; mode++)
            {
                Predict(1, x0, y0, 8, mode, _tryU);
                Predict(2, x0, y0, 8, mode, _tryV);
                int c = Cost(1, x0, y0, 8, _tryU) + Cost(2, x0, y0, 8, _tryV);
                if (c >= best) continue;
                best = c;
                _uvMode[m] = mode;
                Buffer.BlockCopy(_tryU, 0, _predU, 0, 64);
                Buffer.BlockCopy(_tryV, 0, _predV, 0, 64);
            }

            int s = _stride[1];
            var residual = new int[16];
            var coeffs = new short[16];
            for (int plane = 1; plane <= 2; plane++)
            {
                var src = _src[plane];
                var pred = plane == 1 ? _predU : _predV;
                for (int b = 0; b < 4; b++)
                {
                    int bx = (b & 1) * 4, by = (b >> 1) * 4, baseB = (m * 25 + 16 + (plane - 1) * 4 + b) * 16;
                    for (int j = 0; j < 4; j++)
                    for (int i = 0; i < 4; i++) residual[j * 4 + i] = src[(y0 + by + j) * s + x0 + bx + i] - pred[(by + j) * 8 + bx + i];
                    var dct = ForwardDct(residual, out _);
                    for (int k = 0; k < 16; k++)
                    {
                        int step = k == 0 ? _uvDc : _uvAc, q = Quantize(dct[k], step, k == 0 ? 0.5 : 0.4);
                        _coeffs[baseB + k] = (short)q;
                        coeffs[k] = (short)(q * step);
                    }

                    InverseDctAdd(coeffs, pred, by * 8 + bx, 8, _rec[plane], (y0 + by) * s + x0 + bx, s);
                }
            }
        }

        // ------------------------------------------------------------------ transforms

        private static readonly double[,] Basis = MakeBasis();

        private static double[,] MakeBasis()
        {
            var c = new double[4, 4];
            for (int k = 0; k < 4; k++)
            for (int n = 0; n < 4; n++) c[k, n] = (k == 0 ? 0.5 : Math.Sqrt(0.5)) * Math.Cos((2 * n + 1) * k * Math.PI / 8);
            return c;
        }

        /// <summary>
        /// A 4 × 4 block's DCT in VP8's scale: twice the orthonormal one (its inverse gives (X + 4) ≫ 3 for a lone DC). Row by row in
        /// the natural order; <paramref name="dc"/> the DC unrounded, for the second-order block.
        /// </summary>
        private static int[] ForwardDct(int[] x, out double dc)
        {
            var t = new double[16];
            for (int j = 0; j < 4; j++)
            for (int k = 0; k < 4; k++)
            {
                double sum = 0;
                for (int n = 0; n < 4; n++) sum += Basis[k, n] * x[j * 4 + n];
                t[j * 4 + k] = sum;
            }

            var result = new int[16];
            dc = 0;
            for (int k = 0; k < 4; k++)
            for (int col = 0; col < 4; col++)
            {
                double sum = 0;
                for (int n = 0; n < 4; n++) sum += Basis[k, n] * t[n * 4 + col];
                sum *= 2;
                if (k == 0 && col == 0) dc = sum;
                result[k * 4 + col] = (int)Math.Round(sum, MidpointRounding.AwayFromZero);
            }

            return result;
        }

        /// <summary>The second-order block: the 16 DCs through the transform whose inverse (RFC 6386 §14.3) gives them back, (Mᵀ·D·M) / 2.</summary>
        private static double[] ForwardWalsh(double[] dcs)
        {
            int[,] mat = { { 1, 1, 1, 1 }, { 1, 1, -1, -1 }, { 1, -1, -1, 1 }, { 1, -1, 1, -1 } };
            var t = new double[16];
            var y = new double[16];
            // D is laid out as the blocks are: D[row, col] = dcs[row * 4 + col]; Y = Mᵀ D M / 2
            for (int r = 0; r < 4; r++)
            for (int c = 0; c < 4; c++)
            {
                double sum = 0;
                for (int k = 0; k < 4; k++) sum += mat[k, r] * dcs[k * 4 + c];
                t[r * 4 + c] = sum;
            }

            for (int r = 0; r < 4; r++)
            for (int c = 0; c < 4; c++)
            {
                double sum = 0;
                for (int k = 0; k < 4; k++) sum += t[r * 4 + k] * mat[k, c];
                y[r * 4 + c] = sum / 2;
            }

            return y;
        }

        /// <summary>The decoder's inverse Walsh–Hadamard (RFC 6386 §14.3, dixie's): the DCs of the 16 blocks.</summary>
        private static short[] InverseWalsh(short[] input)
        {
            var output = new int[16];
            for (int i = 0; i < 4; i++)
            {
                int a1 = input[i] + input[12 + i], b1 = input[4 + i] + input[8 + i], c1 = input[4 + i] - input[8 + i], d1 = input[i] - input[12 + i];
                output[i] = a1 + b1;
                output[4 + i] = c1 + d1;
                output[8 + i] = a1 - b1;
                output[12 + i] = d1 - c1;
            }

            var result = new short[16];
            for (int i = 0; i < 4; i++)
            {
                int a1 = (short)output[i * 4] + (short)output[i * 4 + 3], b1 = (short)output[i * 4 + 1] + (short)output[i * 4 + 2];
                int c1 = (short)output[i * 4 + 1] - (short)output[i * 4 + 2], d1 = (short)output[i * 4] - (short)output[i * 4 + 3];
                result[i * 4] = (short)((a1 + b1 + 3) >> 3);
                result[i * 4 + 1] = (short)((c1 + d1 + 3) >> 3);
                result[i * 4 + 2] = (short)((a1 - b1 + 3) >> 3);
                result[i * 4 + 3] = (short)((d1 - c1 + 3) >> 3);
            }

            return result;
        }

        private const int CosPi8Sqrt2Minus1 = 20091, SinPi8Sqrt2 = 35468;

        /// <summary>The decoder's inverse DCT added to the prediction (RFC 6386 §14.4, dixie's idct_add), into the picture kept.</summary>
        private static void InverseDctAdd(short[] coeffs, byte[] pred, int predAt, int predStride, byte[] into, int at, int stride)
        {
            var tmp = new short[16];
            for (int i = 0; i < 4; i++)
            {
                int a1 = coeffs[i] + coeffs[8 + i], b1 = coeffs[i] - coeffs[8 + i];
                int temp1 = (coeffs[4 + i] * SinPi8Sqrt2) >> 16, temp2 = coeffs[12 + i] + ((coeffs[12 + i] * CosPi8Sqrt2Minus1) >> 16);
                int c1 = temp1 - temp2;
                temp1 = coeffs[4 + i] + ((coeffs[4 + i] * CosPi8Sqrt2Minus1) >> 16);
                temp2 = (coeffs[12 + i] * SinPi8Sqrt2) >> 16;
                int d1 = temp1 + temp2;
                tmp[i] = (short)(a1 + d1);
                tmp[12 + i] = (short)(a1 - d1);
                tmp[4 + i] = (short)(b1 + c1);
                tmp[8 + i] = (short)(b1 - c1);
            }

            for (int i = 0; i < 4; i++)
            {
                int c0 = tmp[i * 4], c1v = tmp[i * 4 + 1], c2 = tmp[i * 4 + 2], c3 = tmp[i * 4 + 3];
                int a1 = c0 + c2, b1 = c0 - c2;
                int temp1 = (c1v * SinPi8Sqrt2) >> 16, temp2 = c3 + ((c3 * CosPi8Sqrt2Minus1) >> 16);
                int c1 = temp1 - temp2;
                temp1 = c1v + ((c1v * CosPi8Sqrt2Minus1) >> 16);
                temp2 = (c3 * SinPi8Sqrt2) >> 16;
                int d1 = temp1 + temp2;
                int p = predAt + i * predStride, o = at + i * stride;
                into[o] = Clip(pred[p] + ((a1 + d1 + 4) >> 3));
                into[o + 3] = Clip(pred[p + 3] + ((a1 - d1 + 4) >> 3));
                into[o + 1] = Clip(pred[p + 1] + ((b1 + c1 + 4) >> 3));
                into[o + 2] = Clip(pred[p + 2] + ((b1 - c1 + 4) >> 3));
            }
        }

        /// <summary>A coefficient over its step, rounded with <paramref name="round"/> of a step (½ to the nearest; less leaves small ones out), at most what a token holds.</summary>
        private static int Quantize(double x, int step, double round)
        {
            int q = (int)((Math.Abs(x) + round * step) / step);
            q = Math.Min(q, Math.Min(2048, 32767 / step));
            return x < 0 ? -q : q;
        }

        // ------------------------------------------------------------------ the coefficients' tokens

        private static readonly int[] ZigZag = { 0, 1, 4, 8, 5, 2, 3, 6, 9, 12, 13, 10, 7, 11, 14, 15 };
        private static readonly int[] Bands = { 0, 1, 2, 3, 6, 4, 5, 6, 6, 6, 6, 6, 6, 6, 6, 7 };
        private static readonly byte[][] Extra =
        {
            new byte[] { 159 }, new byte[] { 165, 145 }, new byte[] { 173, 148, 140 }, new byte[] { 176, 155, 140, 135 },
            new byte[] { 180, 157, 141, 134, 130 }, new byte[] { 254, 254, 243, 230, 196, 177, 153, 140, 133, 130, 129 }
        };

        private static readonly int[] ExtraFrom = { 5, 7, 11, 19, 35, 67 };

        /// <summary>The second partition: each macroblock's blocks, Y2, then Y from its second coefficient, then U and V (RFC 6386 §13).</summary>
        private byte[] Tokens(bool skipping)
        {
            var w = new BoolWriter();
            var above = new byte[_mbW * 9];
            var left = new byte[9];
            for (int my = 0; my < _mbH; my++)
            {
                Array.Clear(left, 0, 9);
                for (int mx = 0; mx < _mbW; mx++)
                {
                    int m = my * _mbW + mx, a = mx * 9;
                    if (skipping && _skip[m])
                    {
                        // nothing coded: the blocks' neighbours see none (the second-order one too, for a mode that has it)
                        Array.Clear(left, 0, 9);
                        Array.Clear(above, a, 9);
                        continue;
                    }

                    Block(w, m, 24, 1, 0, ref left[8], ref above[a + 8]);
                    for (int b = 0; b < 16; b++) Block(w, m, b, 0, 1, ref left[b >> 2], ref above[a + (b & 3)]);
                    for (int b = 0; b < 4; b++) Block(w, m, 16 + b, 2, 0, ref left[4 + (b >> 1)], ref above[a + 4 + (b & 1)]);
                    for (int b = 0; b < 4; b++) Block(w, m, 20 + b, 2, 0, ref left[6 + (b >> 1)], ref above[a + 6 + (b & 1)]);
                }
            }

            return w.Finish();
        }

        private void Block(BoolWriter w, int m, int block, int type, int first, ref byte left, ref byte above)
        {
            int at = (m * 25 + block) * 16, last = first - 1;
            for (int c = 15; c >= first; c--)
                if (_coeffs[at + ZigZag[c]] != 0)
                {
                    last = c;
                    break;
                }

            int ctx = left + above;
            bool afterZero = false;
            var probs = Vp8Tables.DefaultCoeffProbs;
            for (int c = first; c <= last; c++)
            {
                int p = ((type * 8 + Bands[c]) * 3 + ctx) * 11, v = _coeffs[at + ZigZag[c]], size = Math.Abs(v);
                if (!afterZero) w.Bool(probs[p], true);   // not the end of the block
                if (size == 0)
                {
                    w.Bool(probs[p + 1], false);
                    ctx = 0;
                    afterZero = true;
                    continue;
                }

                w.Bool(probs[p + 1], true);
                if (size == 1) w.Bool(probs[p + 2], false);
                else
                {
                    w.Bool(probs[p + 2], true);
                    if (size <= 4)
                    {
                        w.Bool(probs[p + 3], false);
                        w.Bool(probs[p + 4], size != 2);
                        if (size != 2) w.Bool(probs[p + 5], size == 4);
                    }
                    else
                    {
                        w.Bool(probs[p + 3], true);
                        int cat = size <= 6 ? 0 : size <= 10 ? 1 : size <= 18 ? 2 : size <= 34 ? 3 : size <= 66 ? 4 : 5;
                        w.Bool(probs[p + 6], cat >= 2);
                        if (cat < 2) w.Bool(probs[p + 7], cat == 1);
                        else
                        {
                            w.Bool(probs[p + 8], cat >= 4);
                            if (cat < 4) w.Bool(probs[p + 9], cat == 3);
                            else w.Bool(probs[p + 10], cat == 5);
                        }

                        int extra = size - ExtraFrom[cat], bits = Extra[cat].Length;
                        for (int i = 0; i < bits; i++) w.Bool(Extra[cat][i], ((extra >> (bits - 1 - i)) & 1) != 0);
                    }
                }

                w.Bool(128, v < 0);
                ctx = size == 1 ? 1 : 2;
                afterZero = false;
            }

            if (last < 15) w.Bool(probs[((type * 8 + Bands[last + 1]) * 3 + ctx) * 11], false);   // the end of the block
            byte any = (byte)(last >= first ? 1 : 0);
            left = any;
            above = any;
        }

        // ------------------------------------------------------------------ the boolean coder

        /// <summary>RFC 6386 §7.3's boolean encoder.</summary>
        private sealed class BoolWriter
        {
            private readonly List<byte> _out = new List<byte>(4096);
            private uint _range = 255, _bottom;
            private int _bitCount = 24;

            public void Bool(int prob, bool value)
            {
                uint split = 1 + (((_range - 1) * (uint)prob) >> 8);
                if (value)
                {
                    _bottom += split;
                    _range -= split;
                }
                else _range = split;

                while (_range < 128)
                {
                    _range <<= 1;
                    if ((_bottom & (1u << 31)) != 0) Carry();
                    _bottom <<= 1;
                    if (--_bitCount == 0)
                    {
                        _out.Add((byte)(_bottom >> 24));
                        _bottom &= (1u << 24) - 1;
                        _bitCount = 8;
                    }
                }
            }

            /// <summary>An unsigned number of <paramref name="bits"/> bits, the highest first, each at even odds.</summary>
            public void Literal(int value, int bits)
            {
                for (int i = bits - 1; i >= 0; i--) Bool(128, ((value >> i) & 1) != 0);
            }

            private void Carry()
            {
                int i = _out.Count - 1;
                while (i >= 0 && _out[i] == 255)
                {
                    _out[i] = 0;
                    i--;
                }

                if (i >= 0) _out[i]++;
            }

            public byte[] Finish()
            {
                int c = _bitCount;
                uint v = _bottom;
                if ((v & (1u << (32 - c))) != 0) Carry();
                v <<= c & 7;
                c >>= 3;
                while (--c >= 0) v <<= 8;
                c = 4;
                while (--c >= 0)
                {
                    _out.Add((byte)(v >> 24));
                    v <<= 8;
                }

                return _out.ToArray();
            }
        }
    }
}
