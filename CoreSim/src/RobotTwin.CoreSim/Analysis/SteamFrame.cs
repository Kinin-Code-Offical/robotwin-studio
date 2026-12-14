using System;
using System.Collections.Generic;
using System.IO;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Analysis
{
    /// <summary>
    /// [buhar-hacim] The solved air round a steaming liquid in one recorded frame, kept small: only the cells with steam in them
    /// and those round them, a byte for each of a cell's mist, vapour and temperature, and four for the motion of every eight
    /// cells. A density lies within 0.4 % of the frame's densest times its own square root, a temperature within 0.2 % of the frame's
    /// range.
    /// </summary>
    public sealed class SteamFrame
    {
        private double[] _x = Array.Empty<double>(), _y = Array.Empty<double>(), _z = Array.Empty<double>();
        private byte[] _cells = Array.Empty<byte>(), _motion = Array.Empty<byte>(), _shut = Array.Empty<byte>(), _cut = Array.Empty<byte>();   // planes of mist, vapour, temperature; of velocity and eddies, for 2 × 2 × 2 cells
        private float _mist, _vapour, _cold, _hot, _fast, _eddy;

        /// <summary>When (s), what it carries, and the size of its eddies (m).</summary>
        public double Time { get; private set; }

        public string Species { get; private set; } = "water";
        public double Grain { get; private set; }

        /// <summary>Its size in memory (bytes).</summary>
        public int Size => _cells.Length + _motion.Length + _shut.Length + _cut.Length + 8 * (_x.Length + _y.Length + _z.Length);

        /// <summary>The densest vapour over the room's in it (kg/m³).</summary>
        public double DensestVapour => _vapour;

        private static byte Root(float v, float most) => most > 0 ? (byte)Math.Round(255 * Math.Sqrt(Math.Max(0, Math.Min(1, v / most)))) : (byte)0;

        private static byte Even(float v, float low, float high) => high > low ? (byte)Math.Round(255 * Math.Max(0, Math.Min(1, (v - low) / (high - low)))) : (byte)0;

        /// <summary>
        /// A frame of an air as it is, or null when there is nothing in it; what the one <paramref name="before"/> has the same
        /// (where the walls are) it shares with it.
        /// </summary>
        public static SteamFrame? Of(WorldPhysics.SteamView air, SteamFrame? before = null)
        {
            if (before != null && before.Time == air.Time && before.Species == air.Species) return before;
            int nx = air.Nx, ny = air.Ny, nz = air.Nz;
            var f = new SteamFrame { Time = air.Time, Species = air.Species, Grain = air.Grain, _cold = float.MaxValue, _hot = float.MinValue };
            for (int c = 0; c < air.Vapour.Length; c++)
            {
                f._vapour = Math.Max(f._vapour, air.Vapour[c]);
                f._mist = Math.Max(f._mist, air.Mist[c]);
            }

            if (!(f._vapour > 0)) return null;
            var (i0, i1, j0, j1, k0, k1) = (nx, -1, ny, -1, nz, -1);
            for (int k = 0, c = 0; k < nz; k++)
                for (int j = 0; j < ny; j++)
                    for (int i = 0; i < nx; i++, c++)
                    {
                        if (air.Vapour[c] < 1e-4f && air.Mist[c] < 2e-5f) continue;
                        (i0, i1) = (Math.Min(i0, i), Math.Max(i1, i));
                        (j0, j1) = (Math.Min(j0, j), Math.Max(j1, j));
                        (k0, k1) = (Math.Min(k0, k), Math.Max(k1, k));
                        (f._cold, f._hot) = (Math.Min(f._cold, air.Temperature[c]), Math.Max(f._hot, air.Temperature[c]));
                        f._eddy = Math.Max(f._eddy, air.Eddy[c]);
                        for (int a = 0; a < 3; a++) f._fast = Math.Max(f._fast, Math.Abs(air.Velocity[3 * c + a]));
                    }

            if (i1 < 0) return null;
            (i0, i1) = (Math.Max(0, i0 - 1), Math.Min(nx - 1, i1 + 1));
            (j0, j1) = (Math.Max(0, j0 - 1), Math.Min(ny - 1, j1 + 1));
            (k0, k1) = (Math.Max(0, k0 - 1), Math.Min(nz - 1, k1 + 1));
            static double[] Part(double[] faces, int from, int to)
            {
                var p = new double[to - from + 2];
                Array.Copy(faces, from, p, 0, p.Length);
                return p;
            }

            (f._x, f._y, f._z) = (Part(air.FacesX, i0, i1), Part(air.FacesY, j0, j1), Part(air.FacesZ, k0, k1));
            int n = (i1 - i0 + 1) * (j1 - j0 + 1) * (k1 - k0 + 1);
            f._cells = new byte[3 * n];
            (f._shut, f._cut) = (new byte[n], new byte[n]);
            int mx = (i1 - i0 + 2) / 2, my = (j1 - j0 + 2) / 2, mz = (k1 - k0 + 2) / 2, m = mx * my * mz;
            f._motion = new byte[4 * m];
            for (int k = k0, at = 0; k <= k1; k++)
                for (int j = j0; j <= j1; j++)
                    for (int i = i0; i <= i1; i++, at++)
                    {
                        int c = i + nx * (j + ny * k);
                        f._cells[at] = Root(air.Mist[c], f._mist);
                        f._cells[n + at] = Root(air.Vapour[c], f._vapour);
                        f._cells[2 * n + at] = Even(air.Temperature[c], f._cold, f._hot);
                        (f._shut[at], f._cut[at]) = (air.Shut[c], air.Cut[c]);
                        if (((i - i0) & 1) != 0 || ((j - j0) & 1) != 0 || ((k - k0) & 1) != 0) continue;
                        // the mean of the eight
                        int q = (i - i0) / 2 + mx * ((j - j0) / 2 + my * ((k - k0) / 2)), many = 0;
                        float e = 0, vx = 0, vy = 0, vz = 0;
                        for (int w = 0; w < 8; w++)
                        {
                            int x = i + (w & 1), y = j + (w >> 1 & 1), z = k + (w >> 2);
                            if (x > i1 || y > j1 || z > k1) continue;
                            int o = x + nx * (y + ny * z);
                            (e, vx, vy, vz) = (e + air.Eddy[o], vx + air.Velocity[3 * o], vy + air.Velocity[3 * o + 1], vz + air.Velocity[3 * o + 2]);
                            many++;
                        }

                        f._motion[q] = Even(vx / many, -f._fast, f._fast);
                        f._motion[m + q] = Even(vy / many, -f._fast, f._fast);
                        f._motion[2 * m + q] = Even(vz / many, -f._fast, f._fast);
                        f._motion[3 * m + q] = Even(e / many, 0, f._eddy);
                    }

            if (before != null && before._shut.AsSpan().SequenceEqual(f._shut)) f._shut = before._shut;
            if (before != null && before._cut.AsSpan().SequenceEqual(f._cut)) f._cut = before._cut;
            return f;
        }

        /// <summary>The air as it was recorded.</summary>
        public WorldPhysics.SteamView View()
        {
            int n = _shut.Length, nx = _x.Length - 1, ny = _y.Length - 1, mx = (nx + 1) / 2, my = (ny + 1) / 2, many = _motion.Length / 4;
            var (mist, vapour, temperature, eddy, velocity, shut) = (new float[n], new float[n], new float[n], new float[n], new float[3 * n], new byte[n]);
            for (int c = 0; c < n; c++)
            {
                float m = _cells[c] / 255f, v = _cells[n + c] / 255f;
                mist[c] = _mist * m * m;
                vapour[c] = _vapour * v * v;
                temperature[c] = _cold + (_hot - _cold) * _cells[2 * n + c] / 255f;
                int q = c % nx / 2 + mx * (c / nx % ny / 2 + my * (c / (nx * ny) / 2));
                eddy[c] = _eddy * _motion[3 * many + q] / 255f;
                for (int a = 0; a < 3; a++) velocity[3 * c + a] = _fast * (2 * _motion[a * many + q] / 255f - 1);
                shut[c] = _shut[c];
            }

            return new WorldPhysics.SteamView(_x, _y, _z, mist, vapour, temperature, eddy, velocity, shut, (byte[])_cut.Clone()) { Time = Time, Species = Species, Grain = Grain };
        }

        // ------------------------------------------------------------------ in a file

        internal static void Write(BinaryWriter w, List<SteamFrame[]> frames)
        {
            w.Write(1);   // version
            w.Write(frames.Count);
            SteamFrame[]? last = null;
            foreach (var all in frames)
            {
                // (the same as the frame before: the air is taken on 20 times a second, a replay may keep more)
                if (last != null && all.Length == last.Length && all.Length > 0 && Array.TrueForAll(all, f => Array.IndexOf(last, f) == Array.IndexOf(all, f)))
                {
                    w.Write(-1);
                    continue;
                }

                last = all;
                w.Write(all.Length);
                foreach (var f in all)
                {
                    w.Write(f.Time);
                    w.Write(f.Species);
                    w.Write(f.Grain);
                    foreach (float v in new[] { f._mist, f._vapour, f._cold, f._hot, f._fast, f._eddy }) w.Write(v);
                    foreach (var faces in new[] { f._x, f._y, f._z })
                    {
                        w.Write(faces.Length);
                        foreach (double x in faces) w.Write(x);
                    }

                    w.Write(f._cells);
                    w.Write(f._motion);
                    w.Write(f._shut);
                    w.Write(f._cut);
                }
            }
        }

        internal static List<SteamFrame[]> Read(BinaryReader r)
        {
            var frames = new List<SteamFrame[]>();
            if (r.ReadInt32() != 1) return frames;
            int count = r.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                int many = r.ReadInt32();
                if (many < 0)
                {
                    frames.Add(frames.Count > 0 ? frames[frames.Count - 1] : Array.Empty<SteamFrame>());
                    continue;
                }

                var all = new SteamFrame[many];
                for (int k = 0; k < all.Length; k++)
                {
                    var f = new SteamFrame { Time = r.ReadDouble(), Species = r.ReadString(), Grain = r.ReadDouble() };
                    (f._mist, f._vapour, f._cold, f._hot, f._fast, f._eddy) = (r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    double[] Faces()
                    {
                        var x = new double[r.ReadInt32()];
                        for (int q = 0; q < x.Length; q++) x[q] = r.ReadDouble();
                        return x;
                    }

                    (f._x, f._y, f._z) = (Faces(), Faces(), Faces());
                    int n = (f._x.Length - 1) * (f._y.Length - 1) * (f._z.Length - 1), m = f._x.Length / 2 * (f._y.Length / 2) * (f._z.Length / 2);
                    (f._cells, f._motion, f._shut, f._cut) = (r.ReadBytes(3 * n), r.ReadBytes(4 * m), r.ReadBytes(n), r.ReadBytes(n));
                    if (f._cells.Length != 3 * n || f._motion.Length != 4 * m || f._shut.Length != n || f._cut.Length != n) throw new InvalidDataException("steam.bin");
                    all[k] = f;
                }

                frames.Add(all);
            }

            return frames;
        }

        // ------------------------------------------------------------------ puffs on their own

        /// <summary>A puff of vapour to draw as air: where, how big, its mist and vapour (kg/m³), its temperature (°C).</summary>
        public readonly struct Puff
        {
            public Puff(Vec3 at, double radius, double mist, double vapour, double temperature) => (At, Radius, Mist, Vapour, Temperature) = (at, radius, mist, vapour, temperature);

            public readonly Vec3 At;
            public readonly double Radius, Mist, Vapour, Temperature;
        }

        /// <summary>
        /// Puffs (a liquid's that only dries, or steam gone out of its box) as air of even cells: each spread over its sphere, thick
        /// in its middle and thin at its edge, its mass kept; where they overlap they add up. Null with none.
        /// </summary>
        public static WorldPhysics.SteamView? FromPuffs(IReadOnlyList<Puff> puffs, double ambient, double time, string species = "water")
        {
            Vec3 lo = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue), hi = -lo;
            double small = double.MaxValue;
            foreach (var p in puffs)
            {
                if (!(p.Radius > 0)) continue;
                double r = 1.5 * p.Radius;
                lo = new Vec3(Math.Min(lo.X, p.At.X - r), Math.Min(lo.Y, p.At.Y - r), Math.Min(lo.Z, p.At.Z - r));
                hi = new Vec3(Math.Max(hi.X, p.At.X + r), Math.Max(hi.Y, p.At.Y + r), Math.Max(hi.Z, p.At.Z + r));
                small = Math.Min(small, p.Radius);
            }

            if (small == double.MaxValue) return null;
            double size = Math.Max(Math.Max(hi.X - lo.X, hi.Y - lo.Y), hi.Z - lo.Z), cell = Math.Max(size / 48, small / 2);
            double[] Faces(double from, double to)
            {
                int n = Math.Max(2, (int)Math.Ceiling((to - from) / cell));
                var x = new double[n + 1];
                for (int i = 0; i <= n; i++) x[i] = from + i * cell;
                return x;
            }

            var (fx, fy, fz) = (Faces(lo.X, hi.X), Faces(lo.Y, hi.Y), Faces(lo.Z, hi.Z));
            int nx = fx.Length - 1, ny = fy.Length - 1, nz = fz.Length - 1, all = nx * ny * nz;
            var (mist, vapour, warm, eddy) = (new float[all], new float[all], new float[all], new float[all]);
            foreach (var p in puffs)
            {
                if (!(p.Radius > 0)) continue;
                // (1 − (d/R)²)² over R = 1.5 r: its volume integral is 32π/105·R³, its sphere's 4π/3·r³
                double reach = 1.5 * p.Radius, by = 4.0 / 3 / (32.0 / 105 * 3.375);
                int At(double x, double from, int n) => Math.Max(0, Math.Min(n - 1, (int)Math.Floor((x - from) / cell)));
                for (int k = At(p.At.Z - reach, lo.Z, nz); k <= At(p.At.Z + reach, lo.Z, nz); k++)
                    for (int j = At(p.At.Y - reach, lo.Y, ny); j <= At(p.At.Y + reach, lo.Y, ny); j++)
                        for (int i = At(p.At.X - reach, lo.X, nx); i <= At(p.At.X + reach, lo.X, nx); i++)
                        {
                            var d = new Vec3(fx[i] + cell / 2, fy[j] + cell / 2, fz[k] + cell / 2) - p.At;
                            double s = 1 - d.LengthSquared / (reach * reach);
                            if (s <= 0) continue;
                            int c = i + nx * (j + ny * k);
                            float share = (float)(by * s * s);
                            mist[c] += (float)p.Mist * share;
                            vapour[c] += (float)p.Vapour * share;
                            warm[c] = (float)Math.Max(warm[c], (p.Temperature - ambient) * Math.Min(1, 2 * s));
                        }
            }

            for (int c = 0; c < all; c++)
            {
                warm[c] += (float)ambient;
                eddy[c] = 0.05f;
            }

            return new WorldPhysics.SteamView(fx, fy, fz, mist, vapour, warm, eddy, new float[3 * all], new byte[all], new byte[all]) { Time = time, Species = species, Grain = 2 * small };
        }
    }
}
