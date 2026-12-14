using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Analysis
{
    /// <summary>
    /// [buhar-hacim] Steam as light sees it: how much a metre of it takes out of a ray (its droplets' extinction,
    /// 3·LWC/(2·ρ·r)), how much of the sun and of the sky comes to each place through the rest of it, and how the air moves it.
    /// Made from the solved air's cells, each split in eight by what the cells beside it hold, but not across a wall: steam
    /// under a lid does not show over it. The app's renderer marches it on the graphics card and the headless camera on the
    /// processor, both with the same eddies (<see cref="Noise"/>) for what is finer than a cell.
    /// </summary>
    public sealed class SteamVolume
    {
        /// <summary>The cells along each axis, and their middles (m).</summary>
        public int Nx { get; private set; }

        public int Ny { get; private set; }
        public int Nz { get; private set; }
        public float[] X { get; private set; } = Array.Empty<float>();
        public float[] Y { get; private set; } = Array.Empty<float>();
        public float[] Z { get; private set; } = Array.Empty<float>();

        /// <summary>The box (m).</summary>
        public Vec3 Min { get; private set; }

        public Vec3 Max { get; private set; }

        /// <summary>When (s of simulated time).</summary>
        public double Time { get; private set; }

        /// <summary>Each cell's extinction (1/m), the share of the sun's and of the sky's light that comes to it, and the speed of its eddies (m/s); x first.</summary>
        public float[] Extinction { get; private set; } = Array.Empty<float>();

        public float[] Sun { get; private set; } = Array.Empty<float>();
        public float[] Sky { get; private set; } = Array.Empty<float>();

        /// <summary>Four numbers a cell: the air's velocity and the speed of its eddies (m/s).</summary>
        public float[] Motion { get; private set; } = Array.Empty<float>();

        /// <summary>How far each cell is from the nearest surface (m): no eddy carries anything farther, or it would go through it.</summary>
        public float[] Clear { get; private set; } = Array.Empty<float>();

        /// <summary>Four numbers a cell when it is drawn in colours of its own (a density or a temperature view) instead of lit: r, g, b (0–1) and extinction (1/m); null when it is lit.</summary>
        public float[]? Colours { get; private set; }

        /// <summary>The size of its largest eddies (m).</summary>
        public float Grain { get; private set; }

        /// <summary>The densest cell's extinction (1/m); a volume under <see cref="Faint"/> shows nothing.</summary>
        public float Densest { get; private set; }

        public const float Faint = 0.02f;

        /// <summary>A mist's extinction (1/m) for its droplets' density (kg/m³), fresh steam's 5 µm ones.</summary>
        public static double ExtinctionOf(double mist) => 1.5 * mist / (1000 * WorldPhysics.MistDropletRadius);

        /// <summary>
        /// The volume of an air as it is. <paramref name="sun"/> is the way to the sun. With <paramref name="colour"/> it is drawn in
        /// colours of its own: from a cell's vapour over the room's (kg/m³), mist (kg/m³) and temperature (°C) to a colour and an
        /// extinction. Null when there is nothing to see.
        /// </summary>
        /// <remarks>What <paramref name="spent"/> was made in is used again when it is as large: a volume is made 20 times a second.</remarks>
        public static SteamVolume? Of(WorldPhysics.SteamView air, Vec3 sun, Func<float, float, float, (float R, float G, float B, float Extinction)>? colour = null, SteamVolume? spent = null)
        {
            int nx = air.Nx, ny = air.Ny, nz = air.Nz;
            // the cells with something in them, and one round them
            var (i0, i1, j0, j1, k0, k1) = (nx, -1, ny, -1, nz, -1);
            float least = colour == null ? (float)(Faint / ExtinctionOf(1)) : 0;
            for (int k = 0, c = 0; k < nz; k++)
                for (int j = 0; j < ny; j++)
                    for (int i = 0; i < nx; i++, c++)
                    {
                        if (colour == null ? air.Mist[c] < least : !(colour(air.Vapour[c], air.Mist[c], air.Temperature[c]).Extinction > Faint)) continue;
                        (i0, i1) = (Math.Min(i0, i), Math.Max(i1, i));
                        (j0, j1) = (Math.Min(j0, j), Math.Max(j1, j));
                        (k0, k1) = (Math.Min(k0, k), Math.Max(k1, k));
                    }

            if (i1 < 0) return null;
            (i0, i1) = (Math.Max(0, i0 - 2), Math.Min(nx - 1, i1 + 2));
            (j0, j1) = (Math.Max(0, j0 - 2), Math.Min(ny - 1, j1 + 2));
            (k0, k1) = (Math.Max(0, k0 - 2), Math.Min(nz - 1, k1 + 2));
            var v = new SteamVolume
            {
                Nx = 2 * (i1 - i0 + 1),
                Ny = 2 * (j1 - j0 + 1),
                Nz = 2 * (k1 - k0 + 1),
                X = Middles(air.FacesX, i0, i1),
                Y = Middles(air.FacesY, j0, j1),
                Z = Middles(air.FacesZ, k0, k1),
                Min = new Vec3(air.FacesX[i0], air.FacesY[j0], air.FacesZ[k0]),
                Max = new Vec3(air.FacesX[i1 + 1], air.FacesY[j1 + 1], air.FacesZ[k1 + 1]),
                Time = air.Time,
                Grain = (float)air.Grain
            };
            int n = v.Nx * v.Ny * v.Nz;
            v.Count = n;
            v.Extinction = Again(spent?.Extinction, n, true);
            v.Motion = Again(spent?.Motion, 4 * n, false);
            v.Clear = Again(spent?.Clear, n, false);
            (v.Sun, v.Sky, v._sweep) = (Again(spent?.Sun, n, false), Again(spent?.Sky, n, true), Again(spent?._sweep, n, false));
            var clear = Clearance(air);
            if (colour != null) v.Colours = new float[4 * n];
            float by = (float)ExtinctionOf(1), high = (float)v.Max.Z, fade = (float)(0.12 * (v.Max.Z - v.Min.Z));
            bool cut = k1 == nz - 1;
            var shut = air.Shut;
            for (int k = k0; k <= k1; k++)
                for (int j = j0; j <= j1; j++)
                    for (int i = i0; i <= i1; i++)
                    {
                        int c = i + nx * (j + ny * k);
                        bool solid = (shut[c] & WorldPhysics.SteamView.Solid) != 0;
                        // the cells beside it that air passes to
                        int xa = !solid && i > 0 && (shut[c] & 1) == 0 ? c - 1 : c, xb = !solid && i < nx - 1 && (shut[c + 1] & 1) == 0 ? c + 1 : c;
                        int ya = !solid && j > 0 && (shut[c] & 2) == 0 ? c - nx : c, yb = !solid && j < ny - 1 && (shut[c + nx] & 2) == 0 ? c + nx : c;
                        int za = !solid && k > 0 && (shut[c] & 4) == 0 ? c - nx * ny : c, zb = !solid && k < nz - 1 && (shut[c + nx * ny] & 4) == 0 ? c + nx * ny : c;
                        for (int w = 0; w < 8; w++)
                        {
                            int to = 2 * (i - i0) + (w & 1) + v.Nx * (2 * (j - j0) + (w >> 1 & 1) + v.Ny * (2 * (k - k0) + (w >> 2)));
                            int x = (w & 1) == 0 ? xa : xb, y = (w & 2) == 0 ? ya : yb, z = (w & 4) == 0 ? za : zb;
                            float Split(float[] f) => Math.Max(0, f[c] + 0.25f * (f[x] + f[y] + f[z] - 3 * f[c]));
                            if (!solid && (air.Cut[c] >> w & 1) == 0)
                            {
                                float mist = Split(air.Mist);
                                v.Extinction[to] = by * mist;
                                if (colour != null)
                                {
                                    var (r, g, b, e) = colour(Split(air.Vapour), mist, air.Temperature[c] + 0.25f * (air.Temperature[x] + air.Temperature[y] + air.Temperature[z] - 3 * air.Temperature[c]));
                                    (v.Colours![4 * to], v.Colours[4 * to + 1], v.Colours[4 * to + 2], v.Colours[4 * to + 3]) = (r, g, b, e);
                                    v.Extinction[to] = e;
                                }
                            }

                            // what goes out of the top of the box thins out to it instead of being cut off
                            if (cut && fade > 0)
                            {
                                float left = Math.Max(0, Math.Min(1, (high - v.Z[2 * (k - k0) + (w >> 2)]) / fade));
                                v.Extinction[to] *= left;
                                if (v.Colours != null) v.Colours[4 * to + 3] *= left;
                            }

                            v.Densest = Math.Max(v.Densest, v.Extinction[to]);
                            for (int a = 0; a < 3; a++) v.Motion[4 * to + a] = air.Velocity[3 * c + a];
                            v.Motion[4 * to + 3] = air.Eddy[c];
                            v.Clear[to] = clear[c];
                        }
                    }

            if (v.Densest < Faint) return null;
            v.Light(sun);
            return v;
        }

        /// <summary>How far each cell's middle is from the nearest cell a surface is at (m), along the axes; 0 at one.</summary>
        private static float[] Clearance(WorldPhysics.SteamView air)
        {
            int nx = air.Nx, ny = air.Ny, nz = air.Nz;
            var d = new float[nx * ny * nz];
            for (int k = 0, c = 0; k < nz; k++)
                for (int j = 0; j < ny; j++)
                    for (int i = 0; i < nx; i++, c++)
                    {
                        int s = air.Shut[c] | air.Cut[c];
                        if (i < nx - 1) s |= air.Shut[c + 1] & 1;
                        if (j < ny - 1) s |= air.Shut[c + nx] & 2;
                        if (k < nz - 1) s |= air.Shut[c + nx * ny] & 4;
                        d[c] = s != 0 ? 0 : 1;
                    }

            // from cell to cell along each axis, there and back
            void Along(int count, int step, double[] faces, Func<int, int> line, int lines)
            {
                for (int q = 0; q < lines; q++)
                {
                    int first = line(q);
                    for (int i = 1; i < count; i++) d[first + i * step] = Math.Min(d[first + i * step], d[first + (i - 1) * step] + (float)(0.5 * (faces[i + 1] - faces[i - 1])));
                    for (int i = count - 2; i >= 0; i--) d[first + i * step] = Math.Min(d[first + i * step], d[first + (i + 1) * step] + (float)(0.5 * (faces[i + 2] - faces[i])));
                }
            }

            Along(nx, 1, air.FacesX, q => q * nx, ny * nz);
            Along(ny, nx, air.FacesY, q => q % nx + q / nx * nx * ny, nx * nz);
            Along(nz, nx * ny, air.FacesZ, q => q, nx * ny);
            return d;
        }

        /// <summary>How many cells it has (its arrays may be longer).</summary>
        public int Count { get; private set; }

        private float[] _sweep = Array.Empty<float>();

        private static float[] Again(float[]? spent, int length, bool clean)
        {
            if (spent == null || spent.Length < length) return new float[length + length / 4];
            if (clean) Array.Clear(spent, 0, spent.Length);
            return spent;
        }

        private static float[] Middles(double[] faces, int from, int to)
        {
            var m = new float[2 * (to - from + 1)];
            for (int i = from; i <= to; i++)
            {
                double w = faces[i + 1] - faces[i];
                m[2 * (i - from)] = (float)(faces[i] + 0.25 * w);
                m[2 * (i - from) + 1] = (float)(faces[i] + 0.75 * w);
            }

            return m;
        }

        /// <summary>
        /// How much of the sun and of the sky comes to each cell through the steam before it: a sweep from the side the light
        /// comes from, each layer read from the one before it where the ray came through.
        /// </summary>
        private void Light(Vec3 sun)
        {
            Sweep(sun.Normalized(), Sun);
            // the sky: straight down and from four sides, a mean of them
            foreach (var d in new[] { new Vec3(0, 0, 1), new Vec3(0.75, 0, 0.66), new Vec3(-0.75, 0, 0.66), new Vec3(0, 0.75, 0.66), new Vec3(0, -0.75, 0.66) })
            {
                Sweep(d, _sweep);
                for (int c = 0; c < Count; c++) Sky[c] += 0.2f * _sweep[c];
            }
        }

        private void Sweep(Vec3 to, float[] through)
        {
            double ax = Math.Abs(to.X), ay = Math.Abs(to.Y), az = Math.Abs(to.Z);
            int axis = az >= ax && az >= ay ? 2 : ax >= ay ? 0 : 1;
            float[][] middles = { X, Y, Z };
            int[] counts = { Nx, Ny, Nz }, steps = { 1, Nx, Nx * Ny };
            double[] d = { to.X, to.Y, to.Z };
            int a = (axis + 1) % 3, b = (axis + 2) % 3, n = counts[axis];
            bool up = d[axis] > 0;
            float sa = (float)(d[a] / Math.Abs(d[axis])), sb = (float)(d[b] / Math.Abs(d[axis])), along = (float)(1 / Math.Abs(d[axis]));
            var ia = new int[counts[a]];
            var fa = new float[counts[a]];
            var ib = new int[counts[b]];
            var fb = new float[counts[b]];
            for (int s = 0; s < n; s++)
            {
                int q = up ? n - 1 - s : s, before = up ? q + 1 : q - 1;
                if (s == 0)
                {
                    for (int v = 0; v < counts[b]; v++)
                        for (int u = 0; u < counts[a]; u++) through[q * steps[axis] + u * steps[a] + v * steps[b]] = 1;
                    continue;
                }

                // where the ray to the light crosses the layer before
                float gap = Math.Abs(middles[axis][before] - middles[axis][q]);
                Places(middles[a], sa * gap, ia, fa);
                Places(middles[b], sb * gap, ib, fb);
                for (int v = 0; v < counts[b]; v++)
                    for (int u = 0; u < counts[a]; u++)
                    {
                        int here = q * steps[axis] + u * steps[a] + v * steps[b];
                        if (ia[u] < 0 || ib[v] < 0)
                        {
                            through[here] = 1;   // it came in by the side
                            continue;
                        }

                        int c = before * steps[axis] + ia[u] * steps[a] + ib[v] * steps[b];
                        float Mix(float[] f) => (f[c] * (1 - fa[u]) + f[c + steps[a]] * fa[u]) * (1 - fb[v]) + (f[c + steps[b]] * (1 - fa[u]) + f[c + steps[a] + steps[b]] * fa[u]) * fb[v];
                        through[here] = Mix(through) * (float)Math.Exp(-0.5 * (Extinction[here] + Mix(Extinction)) * gap * along);
                    }
            }
        }

        private static void Places(float[] middles, float off, int[] at, float[] share)
        {
            int n = middles.Length;
            for (int u = 0, i = 0; u < n; u++)
            {
                float x = middles[u] + off;
                if (n < 2 || x < middles[0] - 1e-6f || x > middles[n - 1] + 1e-6f)
                {
                    at[u] = -1;
                    continue;
                }

                while (i < n - 2 && middles[i + 1] < x) i++;
                at[u] = i;
                share[u] = Math.Max(0, Math.Min(1, (x - middles[i]) / Math.Max(1e-9f, middles[i + 1] - middles[i])));
            }
        }

        // ------------------------------------------------------------------ what is finer than a cell

        /// <summary>The noise's cells along an axis, and how many of its largest eddies they hold.</summary>
        public const int NoiseSize = 64, NoiseEddies = 4;

        private static float[]? _noise;

        /// <summary>
        /// Eddies that fit together on every side: four numbers a cell, the first three how far an eddy carries what is in it
        /// (−1 … 1 along each axis), the fourth how much denser it is there (mean 0, spread 1). The same everywhere.
        /// </summary>
        public static float[] Noise
        {
            get
            {
                if (_noise != null) return _noise;
                const int n = NoiseSize;
                var made = new float[4 * n * n * n];
                for (int f = 0; f < 4; f++)
                {
                    double sum = 0, square = 0;
                    for (int k = 0, c = f; k < n; k++)
                        for (int j = 0; j < n; j++)
                            for (int i = 0; i < n; i++, c += 4)
                            {
                                double v = 0, high = 1;
                                // each size of eddy half the last and, as in turbulence (k^−5/3), a third less strong in speed
                                for (int cells = NoiseEddies, o = 0; cells <= (f < 3 ? 8 : 32); cells *= 2, o++, high *= 0.63)
                                    v += high * Gradient(i * cells / (double)n, j * cells / (double)n, k * cells / (double)n, cells, 101 * f + 17 * o + 5);
                                made[c] = (float)v;
                                sum += v;
                                square += v * v;
                            }

                    double mean = sum / (n * n * n), spread = Math.Sqrt(Math.Max(1e-12, square / (n * n * n) - mean * mean)) * (f < 3 ? 2.2 : 1);
                    for (int c = f; c < made.Length; c += 4) made[c] = (float)((made[c] - mean) / spread);
                }

                return _noise = made;
            }
        }

        /// <summary>Perlin's gradient noise on a lattice that repeats after <paramref name="cells"/>.</summary>
        private static double Gradient(double x, double y, double z, int cells, int seed)
        {
            int i = (int)Math.Floor(x), j = (int)Math.Floor(y), k = (int)Math.Floor(z);
            double u = x - i, v = y - j, w = z - k;
            static double Ease(double t) => t * t * t * (t * (6 * t - 15) + 10);
            double a = Ease(u), b = Ease(v), c = Ease(w), sum = 0;
            for (int q = 0; q < 8; q++)
            {
                int di = q & 1, dj = q >> 1 & 1, dk = q >> 2;
                unchecked
                {
                    uint h = (uint)((i + di) % cells * 73856093) ^ (uint)((j + dj) % cells * 19349663) ^ (uint)((k + dk) % cells * 83492791) ^ (uint)(seed * 0x9E3779B1);
                    h = (h ^ h >> 15) * 0x85EBCA6B;
                    h = (h ^ h >> 13) * 0xC2B2AE35;
                    h ^= h >> 16;
                    double t = (h & 0xFFFF) / 65536.0 * 2 * Math.PI, p = (h >> 16) / 65536.0 * 2 - 1, r = Math.Sqrt(Math.Max(0, 1 - p * p));
                    double dot = r * Math.Cos(t) * (u - di) + r * Math.Sin(t) * (v - dj) + p * (w - dk);
                    sum += dot * (di == 0 ? 1 - a : a) * (dj == 0 ? 1 - b : b) * (dk == 0 ? 1 - c : c);
                }
            }

            return sum;
        }

        /// <summary>How long the eddies are carried along before they are drawn afresh (s); two sets, half of it apart, hand over to each other.</summary>
        public const double Carried = 0.5;

        /// <summary>How unevenly the mist lies in its eddies (the spread of its density's logarithm), and how far an eddy of a speed carries it (s).</summary>
        public const double Uneven = 0.75, Reach = 0.12;

        /// <summary>The share of the way to the nearest surface an eddy may carry it (along the axes it is up to √3 times nearer).</summary>
        public const double Within = 0.55;

        // ------------------------------------------------------------------ on the processor

        private static int Find(float[] middles, double x, out float share)
        {
            int lo = 0, hi = middles.Length - 2;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (middles[mid] <= x) lo = mid;
                else hi = mid - 1;
            }

            share = (float)Math.Max(0, Math.Min(1, (x - middles[lo]) / (middles[lo + 1] - middles[lo])));
            return lo;
        }

        private struct Place
        {
            public int C, Sy, Sz;
            public float X, Y, Z;

            public readonly float Of(float[] f, int size = 1, int at = 0)
            {
                int c = C * size + at, sx = size, sy = Sy * size, sz = Sz * size;
                float a = (f[c] * (1 - X) + f[c + sx] * X) * (1 - Y) + (f[c + sy] * (1 - X) + f[c + sx + sy] * X) * Y;
                c += sz;
                float b = (f[c] * (1 - X) + f[c + sx] * X) * (1 - Y) + (f[c + sy] * (1 - X) + f[c + sx + sy] * X) * Y;
                return a * (1 - Z) + b * Z;
            }
        }

        private bool At(Vec3 p, out Place at)
        {
            at = default;
            if (p.X < Min.X || p.Y < Min.Y || p.Z < Min.Z || p.X > Max.X || p.Y > Max.Y || p.Z > Max.Z) return false;
            int i = Find(X, p.X, out at.X), j = Find(Y, p.Y, out at.Y), k = Find(Z, p.Z, out at.Z);
            (at.Sy, at.Sz) = (Nx, Nx * Ny);
            at.C = i + at.Sy * j + at.Sz * k;
            return true;
        }

        private static float Grains(Vec3 p, int f)
        {
            const int n = NoiseSize;
            var noise = Noise;
            static double Wrap(double x) => (x - Math.Floor(x)) * n;
            double x = Wrap(p.X), y = Wrap(p.Y), z = Wrap(p.Z);
            int i = (int)x, j = (int)y, k = (int)z;
            float u = (float)(x - i), v = (float)(y - j), w = (float)(z - k), sum = 0;
            for (int q = 0; q < 8; q++)
                sum += noise[4 * (((i + (q & 1)) % n) + n * (((j + (q >> 1 & 1)) % n) + n * ((k + (q >> 2)) % n))) + f] *
                       ((q & 1) == 0 ? 1 - u : u) * ((q & 2) == 0 ? 1 - v : v) * ((q & 4) == 0 ? 1 - w : w);
            return sum;
        }

        /// <summary>
        /// The extinction at a point (1/m) with its eddies: the cells' own, read where the eddies have carried it from, and as
        /// uneven as turbulence makes it; its mean is the cells'. And how much of the sun's and of the sky's light comes there.
        /// </summary>
        public float Read(Vec3 p, out float sun, out float sky)
        {
            sun = sky = 1;
            if (!At(p, out var at)) return 0;
            var motion = new Vec3(at.Of(Motion, 4, 0), at.Of(Motion, 4, 1), at.Of(Motion, 4, 2));
            float eddy = at.Of(Motion, 4, 3);
            double turn = Time / Carried, first = turn - Math.Floor(turn), second = first + 0.5 - Math.Floor(first + 0.5);
            double tile = Grain * NoiseEddies, share = 1 - Math.Abs(2 * first - 1);
            Vec3 shift = default;
            double dense = 0;
            for (int s = 0; s < 2; s++)
            {
                double phase = s == 0 ? first : second, weight = s == 0 ? share : 1 - share, jump = 0.37 * Math.Floor(turn + 0.5 * s) + 0.5 * s;
                var q = (p - motion * ((phase - 0.5) * Carried)) / tile + new Vec3(jump, 1.7 * jump, 2.3 * jump);
                shift += new Vec3(Grains(q, 0), Grains(q, 1), Grains(q, 2)) * weight;
                dense += Grains(q, 3) * weight;
            }

            // (two sets mixed vary less than one)
            double even = Math.Sqrt(share * share + (1 - share) * (1 - share)), spread = Uneven * Math.Min(1, eddy / 0.08);
            dense *= spread / even;
            shift *= Reach * eddy / even;
            double most = Within * at.Of(Clear);
            if (shift.Length > most) shift *= most / shift.Length;
            if (!At(p + shift, out var from)) from = at;
            sun = at.Of(Sun);
            sky = at.Of(Sky);
            return from.Of(Extinction) * (float)Math.Exp(dense - 0.5 * spread * spread);
        }

        /// <summary>Where a ray goes through the box: from and to (m along it), false when it misses.</summary>
        public bool Crosses(Vec3 from, Vec3 dir, double reach, out double near, out double far)
        {
            (near, far) = (0, reach);
            for (int a = 0; a < 3; a++)
            {
                double o = a == 0 ? from.X : a == 1 ? from.Y : from.Z, d = a == 0 ? dir.X : a == 1 ? dir.Y : dir.Z;
                double lo = a == 0 ? Min.X : a == 1 ? Min.Y : Min.Z, hi = a == 0 ? Max.X : a == 1 ? Max.Y : Max.Z;
                if (Math.Abs(d) < 1e-12)
                {
                    if (o < lo || o > hi) return false;
                    continue;
                }

                double t0 = (lo - o) / d, t1 = (hi - o) / d;
                (near, far) = (Math.Max(near, Math.Min(t0, t1)), Math.Min(far, Math.Max(t0, t1)));
            }

            return far > near;
        }
    }
}
