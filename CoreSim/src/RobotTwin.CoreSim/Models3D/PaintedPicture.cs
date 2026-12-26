using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Models3D
{
    /// <summary>
    /// [bas-isik] A printed face as its pixels (sRGB, how much each hides, and how much of it is bare metal), with a chain of
    /// halved copies: seen from afar a pixel takes the mean of what it covers, and small print does not flicker.
    /// </summary>
    public sealed class PaintedPicture
    {
        private sealed class Level
        {
            public int W, H;
            public byte[] Rgba = Array.Empty<byte>();
            public byte[]? Metal;
        }

        private static readonly float[] Linear = MakeLinear();
        private readonly List<Level> _levels = new List<Level>();

        /// <param name="rgba">Red, green, blue (sRGB) and alpha of each pixel, row by row from the top; the colours not multiplied by the alpha.</param>
        /// <param name="metal">How metallic each pixel is, or null for none.</param>
        public PaintedPicture(int width, int height, byte[] rgba, byte[]? metal = null)
        {
            if (rgba.Length != width * height * 4) throw new ArgumentException("A picture's pixels are four bytes each.", nameof(rgba));
            (Width, Height) = (width, height);
            for (int i = 3; i < rgba.Length && !Clear; i += 4) Clear = rgba[i] < 254;
            _levels.Add(new Level { W = width, H = height, Rgba = rgba, Metal = metal });
            while (_levels[_levels.Count - 1] is { } last && (last.W > 1 || last.H > 1)) _levels.Add(Halved(last));
        }

        /// <summary>A picture of opaque pixels, 0xAARRGGBB each.</summary>
        public static PaintedPicture Of((int Width, int Height) size, int[] pixels)
        {
            var rgba = new byte[pixels.Length * 4];
            for (int i = 0; i < pixels.Length; i++)
                (rgba[4 * i], rgba[4 * i + 1], rgba[4 * i + 2], rgba[4 * i + 3]) = ((byte)(pixels[i] >> 16), (byte)(pixels[i] >> 8), (byte)pixels[i], 255);
            return new PaintedPicture(size.Width, size.Height, rgba);
        }

        public int Width { get; }
        public int Height { get; }

        /// <summary>Whether some of it is clear, and shows what it lies on.</summary>
        public bool Clear { get; }

        /// <summary>The picture's own pixels (sRGB and alpha).</summary>
        public ReadOnlySpan<byte> Pixels => _levels[0].Rgba;

        private static float[] MakeLinear()
        {
            var t = new float[256];
            for (int i = 0; i < 256; i++)
            {
                double c = i / 255.0;
                t[i] = (float)(c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4));
            }

            return t;
        }

        private static byte Coded(double c) => (byte)Math.Round(255 * Math.Max(0, Math.Min(1, c <= 0.0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055)));

        /// <summary>Half as many pixels each way, each the mean of all it covers (of an odd number, parts of its neighbours too).</summary>
        private static Level Halved(Level of)
        {
            int w = Math.Max(1, of.W / 2), h = Math.Max(1, of.H / 2);
            var to = new Level { W = w, H = h, Rgba = new byte[w * h * 4], Metal = of.Metal != null ? new byte[w * h] : null };
            double wide = of.W / (double)w, tall = of.H / (double)h;
            static double Share(int pixel, double from, double to) => Math.Min(pixel + 1, to) - Math.Max(pixel, from);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    double r = 0, g = 0, b = 0, a = 0, m = 0, left = x * wide, top = y * tall, right = left + wide, under = top + tall;
                    for (int py = (int)top; py < of.H && py < under - 1e-9; py++)
                        for (int px = (int)left; px < of.W && px < right - 1e-9; px++)
                        {
                            int i = py * of.W + px;
                            double share = Share(px, left, right) * Share(py, top, under) / (wide * tall), hides = share * of.Rgba[4 * i + 3] / 255.0;
                            r += Linear[of.Rgba[4 * i]] * hides;
                            g += Linear[of.Rgba[4 * i + 1]] * hides;
                            b += Linear[of.Rgba[4 * i + 2]] * hides;
                            a += hides;
                            if (of.Metal != null) m += share * of.Metal[i];
                        }

                    int o = y * w + x;
                    if (a > 0) (to.Rgba[4 * o], to.Rgba[4 * o + 1], to.Rgba[4 * o + 2]) = (Coded(r / a), Coded(g / a), Coded(b / a));
                    to.Rgba[4 * o + 3] = (byte)Math.Round(255 * a);
                    if (to.Metal != null) to.Metal[o] = (byte)Math.Round(m);
                }

            return to;
        }

        /// <summary>
        /// The picture at a place (0..1 across and down): linear light, how much it hides and how metallic it is, meant over
        /// <paramref name="wide"/> of its own pixels.
        /// </summary>
        public (double R, double G, double B, double A, double Metal) At(double u, double v, double wide)
        {
            double level = Math.Max(0, Math.Min(_levels.Count - 1, Math.Log(Math.Max(1, wide), 2)));
            int low = (int)level;
            double part = level - low;
            var a = Between(_levels[low], u, v);
            if (part < 1e-3 || low + 1 >= _levels.Count) return a;
            var b = Between(_levels[low + 1], u, v);
            double q = 1 - part;
            return (a.R * q + b.R * part, a.G * q + b.G * part, a.B * q + b.B * part, a.A * q + b.A * part, a.Metal * q + b.Metal * part);
        }

        /// <summary>[resim-hizi] The pixel at a place of the picture made 16 pixels wide at most.</summary>
        public (double R, double G, double B) MeanAt(double u, double v)
        {
            int k = 0;
            while (k + 1 < _levels.Count && Math.Max(_levels[k].W, _levels[k].H) > 16) k++;
            var l = _levels[k];
            int i = 4 * (Math.Max(0, Math.Min(l.H - 1, (int)(v * l.H))) * l.W + Math.Max(0, Math.Min(l.W - 1, (int)(u * l.W))));
            return (Linear[l.Rgba[i]], Linear[l.Rgba[i + 1]], Linear[l.Rgba[i + 2]]);
        }

        private static (double R, double G, double B, double A, double Metal) Between(Level l, double u, double v)
        {
            double x = Math.Max(0, Math.Min(1, u)) * l.W - 0.5, y = Math.Max(0, Math.Min(1, v)) * l.H - 0.5;
            int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
            double fx = x - x0, fy = y - y0, r = 0, g = 0, b = 0, a = 0, m = 0, sum = 0;
            for (int k = 0; k < 4; k++)
            {
                int px = Math.Max(0, Math.Min(l.W - 1, x0 + (k & 1))), py = Math.Max(0, Math.Min(l.H - 1, y0 + (k >> 1))), i = py * l.W + px;
                double w = ((k & 1) == 0 ? 1 - fx : fx) * ((k >> 1) == 0 ? 1 - fy : fy), hides = w * l.Rgba[4 * i + 3] / 255.0;
                r += Linear[l.Rgba[4 * i]] * hides;
                g += Linear[l.Rgba[4 * i + 1]] * hides;
                b += Linear[l.Rgba[4 * i + 2]] * hides;
                sum += hides;
                a += hides;
                if (l.Metal != null) m += w * l.Metal[i] / 255.0;
            }

            return sum > 1e-9 ? (r / sum, g / sum, b / sum, a, m) : (0, 0, 0, 0, 0);
        }
    }
}
