using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [zemin-render] The world's floor as its material looks: one metre of concrete, floorboards, asphalt, carpet, tiles,
    /// grass, sand or ice at real size (1 px ≈ 1 mm), the same for the world's scene and the realistic render.
    /// </summary>
    public static class FloorPattern
    {
        /// <summary>The metre's side (pixels).</summary>
        public const int Size = 1024;

        private static readonly Dictionary<string, Lazy<byte[]>> Metres = new Dictionary<string, Lazy<byte[]>>(StringComparer.Ordinal);
        private static readonly Dictionary<string, Lazy<float[][]>> Levels = new Dictionary<string, Lazy<float[][]>>(StringComparer.Ordinal);

        /// <summary>The material's canonical name when it has a look, or null.</summary>
        public static string? Name(string? material)
        {
            if (string.IsNullOrWhiteSpace(material)) return null;
            string m = Materials.Canonical(material!);
            return m is "concrete" or "wood" or "mdf" or "asphalt" or "carpet" or "tile" or "grass" or "sand" or "regolith" or "ice" or "steel" or "aluminium" or "rubber" or "paper" ? m : null;
        }

        /// <summary>Whether the material's look is laid in rows (boards, tiles, a plate's pattern): it is not mixed with itself turned.</summary>
        public static bool Laid(string name) => name is "wood" or "tile" or "steel" or "aluminium";

        /// <summary>How rough the floor is to light (0–1).</summary>
        public static double Roughness(string? name) => name switch
        {
            "ice" => 0.22, "tile" => 0.35, "steel" => 0.45, "aluminium" => 0.4, "wood" => 0.55,
            "asphalt" or "grass" or "carpet" or "sand" or "regolith" => 0.95,
            _ => 0.8,
        };

        /// <summary>How much of the floor reflects as metal does (0–1).</summary>
        public static double Metallic(string? name) => name is "steel" or "aluminium" ? 0.6 : 0;

        private static T Once<T>(Dictionary<string, Lazy<T>> kept, string name, Func<T> make)
        {
            Lazy<T>? made;
            lock (kept)
                if (!kept.TryGetValue(name, out made)) kept[name] = made = new Lazy<T>(make, LazyThreadSafetyMode.ExecutionAndPublication);
            return made.Value;
        }

        /// <summary>One metre of a floor (a name from <see cref="Name"/>): R, G, B a pixel, the first row at v = 0.</summary>
        public static byte[] Metre(string name) => Once(Metres, name, () =>
        {
            var px = new byte[Size * Size * 3];
            Parallel.For(0, Size, y =>
            {
                double v = (y + 0.5) / Size;
                for (int x = 0; x < Size; x++)
                {
                    int o = 3 * (y * Size + x);
                    (px[o], px[o + 1], px[o + 2]) = Shade(name, (x + 0.5) / Size, v, x, y);
                }
            });
            return px;
        });

        // the metre in light rather than in picture values, and its halves: a point seen from afar is the mean of what it covers
        private static float[][] Light(string name) => Once(Levels, name, () =>
        {
            var px = Metre(name);
            var linear = new float[256];
            for (int i = 0; i < 256; i++) linear[i] = (float)Linear(i / 255.0);
            var levels = new List<float[]> { new float[px.Length] };
            for (int i = 0; i < px.Length; i++) levels[0][i] = linear[px[i]];
            for (int n = Size / 2; n >= 1; n /= 2)
            {
                var fine = levels[levels.Count - 1];
                var half = new float[3 * n * n];
                for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                for (int c = 0; c < 3; c++)
                {
                    int a = 3 * (2 * y * 2 * n + 2 * x) + c, b = a + 3 * 2 * n;
                    half[3 * (y * n + x) + c] = (fine[a] + fine[a + 3] + fine[b] + fine[b + 3]) / 4;
                }

                levels.Add(half);
            }

            return levels.ToArray();
        });

        /// <summary>Makes a floor's picture now, so that threads drawing it later do not wait for each other.</summary>
        public static void Prepare(string? name)
        {
            if (name != null) Light(name);
        }

        private static double Linear(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);

        /// <summary>
        /// The colour at a place (m) of a floor of this size about the origin, in linear light, seen in a picture whose pixel
        /// covers <paramref name="wide"/> metres there. A floor that is not laid in rows is mixed with itself turned, so its
        /// metre does not show again and again.
        /// </summary>
        public static (double R, double G, double B) At(string name, double x, double y, double width, double depth, double wide)
        {
            var levels = Light(name);
            var a = Sample(levels, x + width / 2, width - depth / 2 - y, wide);   // the first board at the floor's edge, as the scene lays it
            if (Laid(name)) return a;
            const double s = 1 / 2.7;
            var b = Sample(levels, (0.6 * x + 0.8 * y) * s, (0.6 * y - 0.8 * x) * s, wide * s);
            double t = Math.Max(0, Math.Min(1, (Patch(x, y) - 0.25) / 0.5));
            t = t * t * (3 - 2 * t);
            double k = Tone(x, y);
            return ((a.R + (b.R - a.R) * t) * k, (a.G + (b.G - a.G) * t) * k, (a.B + (b.B - a.B) * t) * k);
        }

        /// <summary>[resim-hizi] The floor's colour about a place, meant over a sixteenth of a metre.</summary>
        internal static (double R, double G, double B) MeanAt(string name, double x, double y, double width, double depth)
        {
            var levels = Light(name);
            int l = 0;
            while (l + 1 < levels.Length && Size >> l > 16) l++;
            int n = Size >> l;
            double u = x + width / 2, v = width - depth / 2 - y;
            int k = 3 * (Math.Min(n - 1, (int)((v - Math.Floor(v)) * n)) * n + Math.Min(n - 1, (int)((u - Math.Floor(u)) * n)));
            double tone = Laid(name) ? 1 : Tone(x, y);
            return (levels[l][k] * tone, levels[l][k + 1] * tone, levels[l][k + 2] * tone);
        }

        /// <summary>How light a floor of one pour is about a place: no yard of concrete or of grass is quite as the next.</summary>
        private static double Tone(double x, double y) => 0.86 + 0.16 * Patch(x / 4, y / 4) + 0.12 * Patch(x / 32, y / 32);

        // smooth noise of one-metre cells that does not repeat
        private static double Patch(double x, double y)
        {
            int i = (int)Math.Floor(x), j = (int)Math.Floor(y);
            double u = x - i, v = y - j;
            u = u * u * (3 - 2 * u);
            v = v * v * (3 - 2 * v);
            double a = SurfacePattern.Hash(i, j, 61), b = SurfacePattern.Hash(i + 1, j, 61), c = SurfacePattern.Hash(i, j + 1, 61), d = SurfacePattern.Hash(i + 1, j + 1, 61);
            return (a + (b - a) * u) * (1 - v) + (c + (d - c) * u) * v;
        }

        private static (double R, double G, double B) Sample(float[][] levels, double u, double v, double wide)
        {
            double level = Math.Max(0, Math.Min(levels.Length - 1, Math.Log(Math.Max(1e-9, wide * Size), 2)));
            int l = Math.Min((int)level, levels.Length - 2);
            var a = Read(levels[l], Size >> l, u, v);
            double t = level - l;
            if (t <= 0) return a;
            var b = Read(levels[l + 1], Size >> (l + 1), u, v);
            return (a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t);
        }

        private static (double R, double G, double B) Read(float[] px, int n, double u, double v)
        {
            double x = (u - Math.Floor(u)) * n - 0.5, y = (v - Math.Floor(v)) * n - 0.5;
            int i = (int)Math.Floor(x), j = (int)Math.Floor(y);
            double a = x - i, b = y - j;
            int i0 = (i + n) % n, i1 = (i + 1) % n, j0 = (j + n) % n, j1 = (j + 1) % n;
            int p = 3 * (j0 * n + i0), q = 3 * (j0 * n + i1), r = 3 * (j1 * n + i0), s = 3 * (j1 * n + i1);
            double w00 = (1 - a) * (1 - b), w10 = a * (1 - b), w01 = (1 - a) * b, w11 = a * b;
            return (px[p] * w00 + px[q] * w10 + px[r] * w01 + px[s] * w11,
                px[p + 1] * w00 + px[q + 1] * w10 + px[r + 1] * w01 + px[s + 1] * w11,
                px[p + 2] * w00 + px[q + 2] * w10 + px[r + 2] * w01 + px[s + 2] * w11);
        }

        private static double Fbm(double u, double v, int c, int seed, int oct = 5) => SurfacePattern.Fbm(u, v, c, c, seed, oct);

        private static double Noise(double u, double v, int c, int seed) => SurfacePattern.Noise(u * c, v * c, c, c, seed);

        private static (byte R, byte G, byte B) Rgb(int r, int g, int b) => ((byte)r, (byte)g, (byte)b);

        private static (byte R, byte G, byte B) Times((byte R, byte G, byte B) c, double k) =>
            ((byte)Math.Max(0, Math.Min(255, c.R * k)), (byte)Math.Max(0, Math.Min(255, c.G * k)), (byte)Math.Max(0, Math.Min(255, c.B * k)));

        private static (byte R, byte G, byte B) Mix((byte R, byte G, byte B) a, (byte R, byte G, byte B) b, double t) =>
            ((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

        private static (byte R, byte G, byte B) Shade(string m, double u, double v, int x, int y)
        {
            switch (m)
            {
                case "concrete":
                {
                    // Trowelled slab: broad cloudy tone, fine sand grain, scattered aggregate.
                    double cloud = Fbm(u, v, 4, 31) - 0.5;
                    double grain = Noise(u, v, 512, 32) - 0.5;
                    double k = 1 + 0.10 * cloud + 0.06 * grain;
                    if (SurfacePattern.Hash(x / 2, y / 2, 33) > 0.996) k *= 0.8;
                    return Times(Rgb(0x8E, 0x8C, 0x88), k);
                }
                case "asphalt":
                {
                    double grain = Noise(u, v, 400, 34) - 0.5;
                    double cloud = Fbm(u, v, 6, 35) - 0.5;
                    double k = 1 + 0.25 * grain + 0.10 * cloud;
                    if (SurfacePattern.Hash(x / 3, y / 3, 36) > 0.985) return Times(Rgb(0x8A, 0x86, 0x80), 0.9 + 0.2 * grain);   // stones
                    return Times(Rgb(0x3A, 0x3A, 0x3C), k);
                }
                case "wood":
                case "mdf":
                {
                    if (m == "mdf")
                        return Times(Rgb(0xA8, 0x86, 0x5E), 1 + 0.05 * (Fbm(u, v, 8, 37) - 0.5) + 0.03 * (Noise(u, v, 300, 38) - 0.5));
                    // Floorboards 10 cm wide (ten across a metre), staggered ends, each its own tone, grain along u.
                    int board = (int)(v * 10);
                    double off = SurfacePattern.Hash(board, 1, 39);
                    double along = u + off;
                    int piece = (int)Math.Floor(along * 1.0 + 0.5 * (board % 2));
                    double fv = v * 10 - board;
                    double tone = 0.88 + 0.22 * SurfacePattern.Hash(board, piece, 40);
                    double rings = v * 60 + 0.8 * (Fbm(u, v, 2, 41) - 0.5) + board * 0.37;
                    double ring = rings - Math.Floor(rings);
                    double k = tone * (1.02 - 0.16 * Math.Pow(ring, 6)) + 0.05 * (Noise(u, v, 200, 42) - 0.5);
                    double endGap = (along * 1.0 + 0.5 * (board % 2)) - piece;
                    if (fv < 0.012 || endGap < 0.002) k *= 0.55;   // the seams between boards
                    return Times(Rgb(0xB0, 0x82, 0x52), k);
                }
                case "carpet":
                {
                    double pile = Noise(u, v, 700, 43) - 0.5;
                    double cloud = Fbm(u, v, 5, 44) - 0.5;
                    return Times(Rgb(0x52, 0x5A, 0x6A), 1 + 0.18 * pile + 0.08 * cloud);
                }
                case "tile":
                {
                    // 25 × 25 cm ceramic tiles with 3 mm grout, four to the metre.
                    double tu = u * 1000 % 250, tv = v * 1000 % 250;
                    if (tu < 3 || tv < 3) return Rgb(0x9A, 0x96, 0x8E);
                    int ti = (int)(u * 4), tj = (int)(v * 4);
                    double tone = 0.96 + 0.06 * SurfacePattern.Hash(ti, tj, 45);
                    double speck = Noise(u, v, 300, 46) - 0.5;
                    return Times(Rgb(0xD8, 0xD4, 0xCC), tone + 0.04 * speck);
                }
                case "grass":
                {
                    double blades = Noise(u, v, 600, 47) - 0.5;
                    double patch = Fbm(u, v, 5, 48) - 0.5;
                    var g = Mix(Rgb(0x3E, 0x6E, 0x2C), Rgb(0x6E, 0x8A, 0x3A), Math.Max(0, Math.Min(1, 0.5 + patch * 1.6)));
                    return Times(g, 1 + 0.28 * blades);
                }
                case "sand":
                case "regolith":
                {
                    double grain = Noise(u, v, 700, 49) - 0.5;
                    double ripple = Math.Sin((v * 40 + 2 * (Fbm(u, v, 3, 50) - 0.5)) * Math.PI * 2);
                    var b = m == "sand" ? Rgb(0xC8, 0xB0, 0x82) : Rgb(0x8C, 0x8A, 0x86);
                    return Times(b, 1 + 0.12 * grain + 0.04 * ripple);
                }
                case "ice":
                {
                    double cloud = Fbm(u, v, 4, 51) - 0.5;
                    double crack = Math.Abs(Fbm(u, v, 6, 52) - 0.5) < 0.006 ? 0.85 : 1;
                    return Times(Rgb(0xC8, 0xDC, 0xE6), (1 + 0.08 * cloud) * crack);
                }
                case "steel":
                case "aluminium":
                {
                    // A chequer plate: raised teardrops in a diagonal pattern every 3 cm.
                    double row = SurfacePattern.Noise(u, v * 512, 1, 512, 53);
                    double k = 0.9 + 0.12 * row;
                    double cu = (u * 100 / 3) % 1, cv = (v * 100 / 3) % 1;
                    bool alt = ((int)(u * 100 / 3) + (int)(v * 100 / 3)) % 2 == 0;
                    double du = cu - 0.5, dv = cv - 0.5;
                    double r = alt ? (du + dv) * (du + dv) * 6 + (du - dv) * (du - dv) * 60 : (du - dv) * (du - dv) * 6 + (du + dv) * (du + dv) * 60;
                    if (r < 1) k *= 1.18;
                    return Times(m == "steel" ? Rgb(0x8C, 0x90, 0x96) : Rgb(0xB4, 0xB8, 0xBE), k);
                }
                case "rubber":
                    return Times(Rgb(0x2A, 0x2A, 0x2C), 1 + 0.10 * (Noise(u, v, 500, 54) - 0.5));
                default:
                    return Times(Rgb(0xC8, 0xA8, 0x78), 1 + 0.10 * (Noise(u, v, 300, 55) - 0.5));
            }
        }
    }
}
