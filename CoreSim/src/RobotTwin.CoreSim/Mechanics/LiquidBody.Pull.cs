using System;
using System.Threading;
using System.Threading.Tasks;
#if NET7_0_OR_GREATER
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
#endif

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [sivi-genis-cekim] The surface tension: any two of the liquid's particles within four spacings pull each other along their line, by the slope of one
    /// energy, −κ·V²·w(r) with w(r) = 315/(64πH³)·(1 − r²/H²)³, κ so that a flat surface of the rest lattice costs σ a square metre. A wall pulls as
    /// the liquid beyond it would, times 1 + cos θ (Young and Dupré: the work of drawing the liquid off it is σ(1 + cos θ)).
    /// Reaching two spacings, as the pressure does, a particle was held by its nearest few: as a wave passed and the surface's particles changed
    /// places those bonds broke and closed, and what they held turned to jitter: water sloshing in a small glass tank lost 19 % of critical
    /// damping, for real water's 1.3. Each is held by some 270 now, and the surface is as smooth as their mean. Being one energy's slope, the pulls
    /// drive no flow of their own: a stress along the surface, as good for the waves, kept still water going round at 40 to 110 mm/s.
    /// </summary>
    public sealed partial class LiquidBody
    {
        /// <summary>How far the pull reaches, in spacings: at three the same tank damped by 4.9 % and a puddle on PLA stood 9 % too high, at four by 2.9 % and 2 %.</summary>
        private const double PullReach = 4;

        private double _pullH;       // (m)
        private double _wallRows = 1; // how much harder a wall pulls for the liquid's lying in rows by it
        private double _pullLack;    // Σ over the layers under a flat surface of what each lacks of the kernel, over a particle's volume (1/m³)

        private double[] _pull = Array.Empty<double>();        // each particle's pull, as an acceleration (m/s²)
        private int[] _cellAt = Array.Empty<int>();            // the cell each stood in when its neighbours were listed
        private int[] _pullBy = Array.Empty<int>();            // the bodies whose walls pull it (−2 the ground, −1 none)
        private double[] _pullPush = Array.Empty<double>();    // by each: the move it gives over the substep (3), the wall's normal (3), its distance
        private double[] _nearWets = Array.Empty<double>();    // 1 + cos θ on each near body
        private double[] _groundWets = new double[1];
        private double[] _thin = Array.Empty<double>();        // how much harder each is held for lying in a layer one particle thick, over the pull's own (0: in the bulk, or under a flat surface)
        private double[] _film = Array.Empty<double>();        // how much harder the wall it lies on drags it for its layer being thinner than a particle (1: not)

        private const int PullWalls = 4;

        private void PullAtRest()
        {
            _pullH = PullReach * Spacing;
            // what a flat surface leaves out of the kernel, ρ·∫ z·w over the half space past it: a quarter of its mean reach, 63/512 of H. Summed over the rows of a
            // cubic lattice under its own face it is 5.4 % less, and no liquid lies so: its tension came out that much too high
            _pullLack = 63.0 / 512 * PullReach / (Spacing * Spacing * Spacing);
            // by a wall it does lie in rows, half a spacing off it and one apart: their shares of it add up to 2.6 % less than the same liquid's laid evenly
            double rows = 0;
            for (int k = 0; k < PullReach; k++) rows += PullShare((k + 0.5) * Spacing);
            _wallRows = 63.0 / 512 * PullReach / rows;
        }

        /// <summary>The share of the pull's kernel beyond a flat wall at distance d.</summary>
        private double PullShare(double d)
        {
            double q = d / _pullH;
            if (q >= 1) return 0;
            if (q < 0) return 1 - PullShare(-d);
            double q2 = q * q;
            return 0.5 - 315.0 / 256 * q * (1 + q2 * (-4.0 / 3 + q2 * (1.2 + q2 * (-4.0 / 7 + q2 / 9))));
        }

        /// <summary>How fast that share falls as the wall draws off (1/m).</summary>
        private double PullSlope(double d)
        {
            double q = d / _pullH, u = 1 - q * q;
            if (q >= 1) return 0;
            u *= u;
            return 315 / (256 * _pullH) * u * u;
        }

        /// <summary>The share of the kernel farther than r along any one direction.</summary>
        private double PullBeyond(double r)
        {
            double q = r / _pullH;
            if (q >= 1) return 0;
            double q2 = q * q;
            return 1 - 19.6875 * q * q2 * (1.0 / 3 + q2 * (-0.6 + q2 * (3.0 / 7 - q2 / 9)));
        }

        // [per-genis] the particles in the order of the grid's cells, each from the middle of its own cell, so that a cell is copied in one go
        private float[] _rowX = Array.Empty<float>(), _rowY = Array.Empty<float>(), _rowZ = Array.Empty<float>(), _rowThin = Array.Empty<float>();
        private byte[] _rowMixed = Array.Empty<byte>();        // by bucket: 1 where two cells share it, 2 where one in it lies in a thin layer

        private const int Lanes = 8;

        [ThreadStatic] private static float[]? t_pullX, t_pullY, t_pullZ, t_pullT;

        /// <summary>1 + cos θ on a body of that material.</summary>
        private static double Wets(string? material, LiquidKind kind) => 1 + Math.Cos(ContactAngle(material, kind) * Math.PI / 180);

        /// <summary>Every particle's pull: the other particles' (not in a liquid whose own cohesion is asked for) and the walls'.</summary>
        private void Pull(int n, double h, double sigma, bool pairs)
        {
            if (_pull.Length < 3 * n)
            {
                _pull = new double[_x.Length];
                _pullBy = new int[PullWalls * (_x.Length / 3)];
                _pullPush = new double[7 * PullWalls * (_x.Length / 3)];
                _thin = new double[_x.Length / 3];
                _film = new double[_x.Length / 3];
            }

            double kappa = sigma / (Spacing * _pullLack * Mass), h2 = 1 / (_pullH * _pullH);   // of an energy a particle, over its mass
            double pair = 2 * sigma * 945 / (32 * Math.PI * Math.Pow(_pullH, 5)) / (RestDensity * Spacing * _pullLack);
            int mask = GridSize(n) - 1;
            if (_groundWets.Length < Kinds) (_groundWets, _groundHolds) = (new double[Kinds], new double[Kinds]);
            for (int m = 0; m < Kinds; m++)
            {
                var kind = _members == null ? Kind : _members[m].Kind;
                _groundWets[m] = Wets("concrete", kind);
                _groundHolds[m] = ContactHold("concrete", kind);
            }

            _pullGround = _pullScene!.GroundEnabled;
            if (pairs) Rows(n, mask);
            float inH2 = (float)h2;
            float filled = (float)(315 * Spacing * Spacing * Spacing / (64 * Math.PI * _pullH * _pullH * _pullH));
            double lack = _pullLack * Spacing * Spacing * Spacing;
            bool thins = false;
            For(n, (from, to) =>
            {
                float[] cx = t_pullX ??= new float[2048], cy = t_pullY ??= new float[2048], cz = t_pullZ ??= new float[2048];
                int lastX = int.MinValue, lastY = 0, lastZ = 0, count = 0;
                bool any = false;
                for (int i = from; i < to; i++)
                {
                    int k = 3 * i;
                    double full = 1, ax = 0, ay = 0, az = 0;
                    if (pairs && _nbCount[i] < Crowded)
                    {
                        int ix = _cellAt[k], iy = _cellAt[k + 1], iz = _cellAt[k + 2];
                        if (ix != lastX || iy != lastY || iz != lastZ)
                        {
                            (lastX, lastY, lastZ) = (ix, iy, iz);
                            count = Places(ix, iy, iz, mask, ref cx, ref cy, ref cz);
                        }

                        full = filled * Fills(cx, cy, cz, count, Within(_p[k], ix), Within(_p[k + 1], iy), Within(_p[k + 2], iz), inH2);
                    }

                    double slope = WallsPull(i, h, _members == null ? kappa : _kappas[_of[i]], full, lack, ref ax, ref ay, ref az, out double drags);
                    _pull[k] = ax;
                    _pull[k + 1] = ay;
                    _pull[k + 2] = az;
                    _thin[i] = 0.5 * lack * slope;
                    _film[i] = drags;
                    any |= slope > 0;
                }

                if (any) Volatile.Write(ref thins, true);
            });

            if (!pairs) return;
            bool thin = thins, holds = _holds = ContactHoldFactor > 0;
            if (thin) RowsThin(mask);
            if (holds)
            {
                int ids = 0;
                for (int i = 0; i < n; i++) ids = Math.Max(ids, _id[i] + 1);
                if (_edges.Length < Edges * ids) Array.Resize(ref _edges, Edges * (ids + ids / 4));
            }
            For(n, (from, to) =>
            {
                float[] cx = t_pullX ??= new float[2048], cy = t_pullY ??= new float[2048], cz = t_pullZ ??= new float[2048], ct = t_pullT ??= new float[2048];
                float[] cq = t_pullQ ??= new float[2048];
                int lastX = int.MinValue, lastY = 0, lastZ = 0, count = 0, weighed = -1;
                bool near = false, apart = false;
                for (int i = from; i < to; i++)
                {
                    int k = 3 * i, ix = _cellAt[k], iy = _cellAt[k + 1], iz = _cellAt[k + 2];
                    if (ix != lastX || iy != lastY || iz != lastZ)
                    {
                        (lastX, lastY, lastZ) = (ix, iy, iz);
                        count = Places(ix, iy, iz, mask, ref cx, ref cy, ref cz);
                        near = thin && Thins(ix, iy, iz, mask, cx.Length, ref ct);
                        weighed = -1;
                    }

                    if (_members != null)   // [sivi-karismaz]
                    {
                        int its = _of[i];
                        if (weighed != its) apart = Weighed(ix, iy, iz, mask, weighed = its, cx.Length, ref cq);
                        if (holds) FindEdges(i, _sigmas[its], cx, cy, cz, count, Within(_p[k], ix), Within(_p[k + 1], iy), Within(_p[k + 2], iz));
                        double by = _pairs[its], x, y, z;
                        if (apart) Pulls(cx, cy, cz, near ? ct : null, cq, count, Within(_p[k], ix), Within(_p[k + 1], iy), Within(_p[k + 2], iz), (float)(1 + _thin[i]), inH2, out x, out y, out z);
                        else Pulls(cx, cy, cz, near ? ct : null, count, Within(_p[k], ix), Within(_p[k + 1], iy), Within(_p[k + 2], iz), (float)(1 + _thin[i]), inH2, out x, out y, out z);
                        _pull[k] -= by * x;
                        _pull[k + 1] -= by * y;
                        _pull[k + 2] -= by * z;
                        continue;
                    }

                    if (holds) FindEdges(i, sigma, cx, cy, cz, count, Within(_p[k], ix), Within(_p[k + 1], iy), Within(_p[k + 2], iz));
                    Pulls(cx, cy, cz, near ? ct : null, count, Within(_p[k], ix), Within(_p[k + 1], iy), Within(_p[k + 2], iz), (float)(1 + _thin[i]), inH2, out double sx, out double sy, out double sz);
                    _pull[k] -= pair * sx;
                    _pull[k + 1] -= pair * sy;
                    _pull[k + 2] -= pair * sz;
                }
            });
        }

        /// <summary>How far a place is from the middle of a cell (m).</summary>
        private float Within(double x, int cell) => (float)(x - (cell + 0.5) * _h);

        /// <summary>Every particle in the order of the grid's buckets, from the middle of its own cell, and which buckets two cells share.</summary>
        private void Rows(int n, int mask)
        {
            if (_rowX.Length < n) (_rowX, _rowY, _rowZ, _rowThin) = (new float[_x.Length / 3], new float[_x.Length / 3], new float[_x.Length / 3], new float[_x.Length / 3]);
            if (_rowMixed.Length < mask + 1) _rowMixed = new byte[mask + 1];
            For(mask + 1, (from, to) =>
            {
                for (int c = from; c < to; c++)
                {
                    int start = _cellStart[c], end = _cellStart[c + 1];
                    byte mixed = 0;
                    for (int a = start; a < end; a++)
                    {
                        int k = 3 * _sorted[a], k0 = 3 * _sorted[start];
                        if (_cellAt[k] != _cellAt[k0] || _cellAt[k + 1] != _cellAt[k0 + 1] || _cellAt[k + 2] != _cellAt[k0 + 2]) mixed = 1;
                        _rowX[a] = Within(_p[k], _cellAt[k]);
                        _rowY[a] = Within(_p[k + 1], _cellAt[k + 1]);
                        _rowZ[a] = Within(_p[k + 2], _cellAt[k + 2]);
                    }

                    _rowMixed[c] = mixed;
                }
            });
        }

        /// <summary>The <see cref="_thin"/> of each in that order, and which buckets hold any.</summary>
        private void RowsThin(int mask)
        {
            For(mask + 1, (from, to) =>
            {
                for (int c = from; c < to; c++)
                {
                    int end = _cellStart[c + 1];
                    bool any = false;
                    for (int a = _cellStart[c]; a < end; a++) any |= (_rowThin[a] = (float)_thin[_sorted[a]]) > 0;
                    if (any) _rowMixed[c] |= 2;
                }
            });
        }

        /// <summary>[sivi-ince-tabaka] As many within two spacings as no particle in a layer one thick has (17 under a flat surface, 26 in the bulk).</summary>
        private const int Crowded = 16;

        /// <summary>
        /// [sivi-ince-tabaka] What a particle in a layer one thick, or thinner yet, lacks of its surface's energy, in σ·s², and that energy's slope, by the share
        /// <paramref name="u"/> of its surroundings that is empty. Two layers and more have a surface's energy on either side by themselves (0.975 of it, 0.999); one
        /// has 0.74 of it, and drawn apart it lost even that, where a real film grows thinner and keeps both its surfaces: spilt water ran on for as long as
        /// it had speed. The energy a square metre is 2σ while the layer thins to 0.55 of a spacing (within 4 %), and a particle alone has a drop's, 4.84.
        /// </summary>
        private static void Thinness(double u, out double extra, out double slope)
        {
            const double starts = 0.53, steepest = 0.84, alone = 0.9755, most = 2 * 2.75 / (alone - starts);
            if (u <= starts) (extra, slope) = (0, 0);
            else if (u < steepest)
            {
                slope = most * (u - starts) / (steepest - starts);
                extra = 0.5 * slope * (u - starts);
            }
            else
            {
                slope = most * Math.Max(0, alone - u) / (alone - steepest);
                extra = 2.75 - 0.5 * slope * (alone - Math.Min(u, alone));
            }
        }

        /// <summary>
        /// [sivi-ince-tabaka] A film's floor drags it by 3ν/h² of its speed, h its thickness: how many times what the wall gives by itself, by the share of
        /// a particle's surroundings that is empty (a layer h/s thick fills 0.024 + 0.283·h/s of them). Of N layers by themselves the mean speed is (N²/3 + 1/6)·g·s²/ν for
        /// N²/3, so the wall is given 1 + 1/(2N²) of its drag, and 1.5/N² where the film is thinner than one. At a quarter of a spacing and on, the particle is a drop of
        /// its own, and what stops it is the edge it wets with: 6ν·ln(10⁵)·w/θ over its volume (de Gennes 1985), 40 to 60 ν/s², as the sixteenfold here.
        /// </summary>
        private static double Drags(double empty)
        {
            double thick = Math.Max(0.25, (0.9755 - empty) / 0.2833);
            return thick < 1 ? 1.5 / (thick * thick) : 1 + Math.Max(0, 0.5 / (thick * thick) - 0.042);   // (0.042: of 3.44 layers, where nothing is empty)
        }

        /// <summary>How far the thin layer's lack is a wall's to give back: whole where the particle lies on it, none a spacing up.</summary>
        private double Lies(double d, out double slope)
        {
            double x = Math.Max(0, Math.Min(1, 1.5 - d / Spacing));
            slope = -6 * x * (1 - x) / Spacing;
            return x * x * (3 - 2 * x);
        }

        /// <summary>The places of the particles in the cells two each way round one, from its middle, filled up with far ones to a whole number of lanes.</summary>
        private int Places(int ix, int iy, int iz, int mask, ref float[] cx, ref float[] cy, ref float[] cz)
        {
            int count = 0;
            float cell = (float)_h;
            for (int z = -2; z <= 2; z++)
            for (int y = -2; y <= 2; y++)
            for (int x = -2; x <= 2; x++)
            {
                int c = Hash(ix + x, iy + y, iz + z) & mask, a = _cellStart[c], end = _cellStart[c + 1];
                if (a == end) continue;
                if (count + (end - a) + 2 * Lanes > cx.Length)
                {
                    Array.Resize(ref cx, 2 * (cx.Length + end - a));
                    Array.Resize(ref cy, cx.Length);
                    Array.Resize(ref cz, cx.Length);
                    (t_pullX, t_pullY, t_pullZ) = (cx, cy, cz);
                }

                float ox = x * cell, oy = y * cell, oz = z * cell;
                if ((_rowMixed[c] & 1) == 0)
                {
                    if (!Stands(_sorted[a], ix + x, iy + y, iz + z)) continue;
                    Shifted(_rowX, a, end, ox, cx, count);
                    Shifted(_rowY, a, end, oy, cy, count);
                    Shifted(_rowZ, a, end, oz, cz, count);
                    count += end - a;
                    continue;
                }

                for (; a < end; a++)
                {
                    if (!Stands(_sorted[a], ix + x, iy + y, iz + z)) continue;
                    cx[count] = _rowX[a] + ox;
                    cy[count] = _rowY[a] + oy;
                    cz[count++] = _rowZ[a] + oz;
                }
            }

            while (count % Lanes != 0)
            {
                cx[count] = cy[count] = 1e9f;
                cz[count++] = 1e9f;
            }

            return count;
        }

        /// <summary>Whether a particle stood in that cell.</summary>
        private bool Stands(int j, int x, int y, int z) => _cellAt[3 * j] == x && _cellAt[3 * j + 1] == y && _cellAt[3 * j + 2] == z;

        private static void Shifted(float[] from, int a, int end, float by, float[] to, int at)
        {
#if NET7_0_OR_GREATER
            if (SimdReady)
            {
                var o = Vector256.Create(by);
                ref float f = ref MemoryMarshal.GetArrayDataReference(from), t = ref MemoryMarshal.GetArrayDataReference(to);
                for (; a + Lanes <= end; a += Lanes, at += Lanes) (Vector256.LoadUnsafe(ref f, (nuint)a) + o).StoreUnsafe(ref t, (nuint)at);
            }
#endif
            for (; a < end; a++) to[at++] = from[a] + by;
        }

        /// <summary>The <see cref="_thin"/> of the same particles <see cref="Places"/> lists, and whether any has some.</summary>
        private bool Thins(int ix, int iy, int iz, int mask, int length, ref float[] ct)
        {
            bool any = false;
            for (int z = iz - 2; z <= iz + 2 && !any; z++)
            for (int y = iy - 2; y <= iy + 2; y++)
            for (int x = ix - 2; x <= ix + 2; x++) any |= (_rowMixed[Hash(x, y, z) & mask] & 2) != 0;
            if (!any) return false;
            if (ct.Length < length) t_pullT = ct = new float[length];
            int count = 0;
            for (int z = iz - 2; z <= iz + 2; z++)
            for (int y = iy - 2; y <= iy + 2; y++)
            for (int x = ix - 2; x <= ix + 2; x++)
            {
                int c = Hash(x, y, z) & mask, end = _cellStart[c + 1];
                for (int a = _cellStart[c]; a < end; a++)
                    if (Stands(_sorted[a], x, y, z)) ct[count++] = _rowThin[a];
            }

            while (count % Lanes != 0) ct[count++] = 0;
            return true;
        }

        /// <summary>Σ (1 − r²/H²)³ over the places within H of p.</summary>
        private static float Fills(float[] cx, float[] cy, float[] cz, int count, float px, float py, float pz, float h2)
        {
            Span<float> s = stackalloc float[Lanes];
            s.Clear();
#if NET7_0_OR_GREATER
            if (SimdReady)
            {
                ref float x0 = ref MemoryMarshal.GetArrayDataReference(cx), y0 = ref MemoryMarshal.GetArrayDataReference(cy), z0 = ref MemoryMarshal.GetArrayDataReference(cz);
                Vector256<float> vx = Vector256.Create(px), vy = Vector256.Create(py), vz = Vector256.Create(pz), one = Vector256<float>.One, inv = Vector256.Create(h2), sum = Vector256<float>.Zero;
                for (int a = 0; a < count; a += Lanes)
                {
                    var dx = vx - Vector256.LoadUnsafe(ref x0, (nuint)a);
                    var dy = vy - Vector256.LoadUnsafe(ref y0, (nuint)a);
                    var dz = vz - Vector256.LoadUnsafe(ref z0, (nuint)a);
                    var u = one - (dx * dx + dy * dy + dz * dz) * inv;
                    u &= Vector256.GreaterThan(u, Vector256<float>.Zero);
                    sum += u * u * u;
                }

                sum.CopyTo(s);
                return Sum(s);
            }
#endif
            for (int a = 0; a < count; a++)
            {
                float dx = px - cx[a], dy = py - cy[a], dz = pz - cz[a], u = 1 - (dx * dx + dy * dy + dz * dz) * h2;
                if (u > 0) s[a % Lanes] += u * u * u;
            }

            return Sum(s);
        }

        private static float Sum(ReadOnlySpan<float> s) => s[0] + s[1] + (s[2] + s[3]) + (s[4] + s[5] + (s[6] + s[7]));

        /// <summary>
        /// Σ (1 − r²/H²)²·(p − c) over the places within H of p, in eight sums side by side whichever way it is worked out, so it comes out the same to the last
        /// bit; where some lie in a thin layer (<paramref name="ct"/>), each pair by what the two are held harder.
        /// </summary>
        private static void Pulls(float[] cx, float[] cy, float[] cz, float[]? ct, int count, float px, float py, float pz, float own, float h2, out double sx, out double sy, out double sz)
        {
            Span<float> x = stackalloc float[Lanes], y = stackalloc float[Lanes], z = stackalloc float[Lanes];
            x.Clear();
            y.Clear();
            z.Clear();
#if NET7_0_OR_GREATER
            if (SimdReady)
            {
                ref float x0 = ref MemoryMarshal.GetArrayDataReference(cx), y0 = ref MemoryMarshal.GetArrayDataReference(cy), z0 = ref MemoryMarshal.GetArrayDataReference(cz);
                Vector256<float> vx = Vector256.Create(px), vy = Vector256.Create(py), vz = Vector256.Create(pz), one = Vector256<float>.One, inv = Vector256.Create(h2);
                Vector256<float> ax = Vector256<float>.Zero, ay = ax, az = ax, mine = Vector256.Create(own);
                for (int a = 0; a < count; a += Lanes)
                {
                    var dx = vx - Vector256.LoadUnsafe(ref x0, (nuint)a);
                    var dy = vy - Vector256.LoadUnsafe(ref y0, (nuint)a);
                    var dz = vz - Vector256.LoadUnsafe(ref z0, (nuint)a);
                    var u = one - (dx * dx + dy * dy + dz * dz) * inv;
                    u &= Vector256.GreaterThan(u, Vector256<float>.Zero);
                    u *= u;
                    if (ct != null) u *= mine + Vector256.LoadUnsafe(ref MemoryMarshal.GetArrayDataReference(ct), (nuint)a);
                    ax += u * dx;
                    ay += u * dy;
                    az += u * dz;
                }

                ax.CopyTo(x);
                ay.CopyTo(y);
                az.CopyTo(z);
                (sx, sy, sz) = (Sum(x), Sum(y), Sum(z));
                return;
            }
#endif
            for (int a = 0; a < count; a++)
            {
                float dx = px - cx[a], dy = py - cy[a], dz = pz - cz[a], u = 1 - (dx * dx + dy * dy + dz * dz) * h2;
                if (!(u > 0)) continue;
                u *= u;
                if (ct != null) u *= own + ct[a];
                int lane = a % Lanes;
                x[lane] += u * dx;
                y[lane] += u * dy;
                z[lane] += u * dz;
            }

            (sx, sy, sz) = (Sum(x), Sum(y), Sum(z));
        }

        private struct PullingWall
        {
            public int Body;
            public double Share, Wets, D, X, Y, Z;   // the kernel's share beyond it, 1 + cos θ, its distance, and which way that share grows, by how much
            public Vec3 N;
        }

        /// <summary>
        /// The walls' pulls on particle i, and their reactions kept for <see cref="CouplePulls"/>: each the slope of the share of the kernel that lies past any of
        /// them. A wall stands for all that lies past its plane (<see cref="Standing"/>); of two at an angle, what lies past both counts once. A particle whose
        /// neighbours fill <paramref name="full"/> of its surroundings lies in a thin layer if that is little for the room its walls leave it: what a second wall
        /// takes up, in the corner of a full tank, is no lack. Of a thin layer's energy over the pull's own the wall it lies on gives back the share that leaves a
        /// film on it σ(1 − cos θ). Returned is the slope of what is left of it, and how much harder its floor drags it (<see cref="Drags"/>).
        /// </summary>
        private double WallsPull(int i, double h, double kappa, double full, double lack, ref double ax, ref double ay, ref double az, out double drags)
        {
            int k = 3 * i, e = PullWalls * i, m = 0;
            double extra, slope;
            drags = 1;
            for (int a = 0; a < PullWalls; a++) _pullBy[e + a] = -1;
            var p = new Vec3(_p[k], _p[k + 1], _p[k + 2]);
            Span<PullingWall> w = stackalloc PullingWall[2 * PullWalls];
            int its = _members == null ? 0 : _of[i], w0 = its * _near.Count;
            if (_pullGround)
            {
                var n = _pullScene!.GroundNormal(p.X, p.Y);
                double d = (p.Z - _pullScene.GroundHeight(p.X, p.Y)) * n.Z;
                if (d < _pullH) Take(w, ref m, -2, PullShare(d), _groundWets[its], d, n * -PullSlope(d), n);
            }

            for (int b = 0; b < _near.Count; b++)
            {
                var (bx, bq) = _now[b];
                var at = bq.InverseRotate(p - bx);
                Vec3 lo = _nearLo[b], hi = _nearHi[b];
                var field = _nearField[b];
                double pad = field != null ? 0 : _pullH;   // (a field's box holds its reach)
                if (at.X < lo.X - pad || at.Y < lo.Y - pad || at.Z < lo.Z - pad || at.X > hi.X + pad || at.Y > hi.Y + pad || at.Z > hi.Z + pad) continue;
                double share, d;
                Vec3 grows, n;
                if (field != null)
                {
                    if (!Sample(field, field.Pull, at, out share, out grows) || share <= 0 || grows.LengthSquared == 0) continue;
                    Distance(field, _near[b], _nearShape[b], at, double.MaxValue, out d, out n);
                    if (d > _pullH) continue;
                }
                else
                {
                    if (!_near[b].SignedDistanceSolid(_nearShape[b], at, _pullH, out d, out n) || d >= _pullH) continue;
                    share = PullShare(d);
                    grows = n * -PullSlope(d);
                }

                Take(w, ref m, b, share, _nearWets[w0 + b], d, bq.Rotate(grows), bq.Rotate(n));
            }

            if (m == 0)
            {
                Thinness(1 - full, out _, out slope);
                return slope;
            }

            if (m > 1) m = Standing(w, m, p);
            if (full < 1 && m > 1)
            {
                double room = 1, nearest = 0;
                for (int a = 0; a < m; a++)
                {
                    room *= 1 - w[a].Share;
                    nearest = Math.Max(nearest, w[a].Share);
                }

                full *= (1 - nearest) / Math.Max(room, 1e-3);
            }

            Thinness(1 - full, out extra, out slope);
            int most = -1;
            double back = 0, draws = 0, on = 0;
            for (int a = 0; a < m && full < 1; a++)
            {
                double half = 0.5 * w[a].Wets, lies = Lies(w[a].D, out double falls);
                on = Math.Max(on, lies);
                if (half * lies > back) (most, back, draws) = (a, half * lies, extra * lack * half * falls);
            }

            drags = 1 + on * (Drags(1 - full) - 1);

            for (int a = 0; a < m; a++)
            {
                double by = w[a].Wets;
                for (int b = 0; b < m; b++)
                    if (b != a) by -= 0.5 * (w[a].Wets + w[b].Wets) * PastBoth(w[b].Share, Less(w, a, b), w[a].N.Dot(w[b].N));
                by *= kappa * _wallRows;
                double x = by * w[a].X, y = by * w[a].Y, z = by * w[a].Z, hh = h * h;
                if (a == most && draws != 0)
                {
                    x += kappa * draws * w[a].N.X;
                    y += kappa * draws * w[a].N.Y;
                    z += kappa * draws * w[a].N.Z;
                }

                ax += x;
                ay += y;
                az += z;
                int t = 7 * (e + a);
                _pullBy[e + a] = w[a].Body;
                (_pullPush[t], _pullPush[t + 1], _pullPush[t + 2]) = (x * hh, y * hh, z * hh);
                (_pullPush[t + 3], _pullPush[t + 4], _pullPush[t + 5], _pullPush[t + 6]) = (w[a].N.X, w[a].N.Y, w[a].N.Z, w[a].D);
            }

            return slope * (1 - back);
        }

        /// <summary>Of the walls near a particle those that stand out of the others (<see cref="StandsOut"/>), the hardest pulling of them.</summary>
        private int Standing(Span<PullingWall> w, int m, Vec3 p)
        {
            for (int b = 0; b < m; b++)
                for (int a = 0; a < m && w[b].Share > 0; a++)
                {
                    if (a == b || w[a].Share <= 0 || !Less(w, b, a)) continue;
                    double d = w[b].D;
                    var n = w[b].N;
                    if (!StandsOut(w[a].Body, w[a].D, w[a].N, w[b].Body, ref d, ref n, p, _pullH)) w[b].Share = 0;
                    else if (d != w[b].D)
                    {
                        double slope = -PullSlope(d);
                        (w[b].D, w[b].N, w[b].Share, w[b].X, w[b].Y, w[b].Z) = (d, n, PullShare(d), n.X * slope, n.Y * slope, n.Z * slope);
                    }
                }

            int left = 0;
            for (int a = 0; a < m; a++)
                if (w[a].Share > 0) w[left++] = w[a];
            while (left > PullWalls)
            {
                int least = 0;
                for (int a = 1; a < left; a++)
                    if (w[a].Share < w[least].Share) least = a;
                w[least] = w[--left];
            }

            return left;
        }

        private static bool Less(Span<PullingWall> w, int a, int b) => w[a].Share < w[b].Share || w[a].Share == w[b].Share && a > b;

        /// <summary>
        /// How much of a wall's next share lies past another as well, which has the share <paramref name="other"/>: of two square to each other the product of the
        /// two is past both, of two that face the same way the lesser, of two that face each other nothing; between, by the angle as it is where each has half.
        /// </summary>
        private static double PastBoth(double other, bool less, double facing)
        {
            double same = 2 / Math.PI * Math.Asin(Math.Max(-1, Math.Min(1, facing)));
            return same <= 0 ? (1 + same) * other : (1 - same) * other + (less ? same : 0);
        }

        /// <summary>Among the walls that pull hardest.</summary>
        private static void Take(Span<PullingWall> w, ref int m, int body, double share, double wets, double d, Vec3 grows, Vec3 n)
        {
            int at = m;
            if (m == w.Length)
            {
                at = 0;
                for (int a = 1; a < m; a++)
                    if (w[a].Share < w[at].Share) at = a;
                if (w[at].Share >= share) return;
            }
            else m++;
            w[at] = new PullingWall { Body = body, Share = share, Wets = wets, D = d, X = grows.X, Y = grows.Y, Z = grows.Z, N = n };
        }

        private PhysicsScene? _pullScene;
        private bool _pullGround;

        /// <summary>Newton's third law for the walls' pulls: what each drew its particle by draws its body the other way, at the particle.</summary>
        private void CouplePulls(LiquidBody of, int only, double scale, Vec3[] force, Vec3[] moment, bool[] touched)
        {
            if (!_pulls) return;
            for (int e = 0; e < PullWalls * Count; e++)
            {
                int b = _pullBy[e], t = 7 * e, k = 3 * (e / PullWalls);
                if (b < 0 || only >= 0 && _of[k / 3] != only) continue;
                var f = new Vec3(_pullPush[t], _pullPush[t + 1], _pullPush[t + 2]) * -scale;
                var at = new Vec3(_x[k], _x[k + 1], _x[k + 2]);
                force[b] += f;
                moment[b] += (at - _now[b].X).Cross(f);
                touched[b] = true;
                Press(of, k / 3, b, at, new Vec3(_pullPush[t + 3], _pullPush[t + 4], _pullPush[t + 5]), _pullPush[t + 6], f, false);
            }
        }

        private void BookPulls(int only, ref Vec3 moving, ref Vec3 fixedWalls, ref Vec3 ground)
        {
            if (!_pulls) return;
            for (int e = 0; e < PullWalls * Count; e++)
            {
                int b = _pullBy[e], t = 7 * e;
                if (b == -1 || only >= 0 && _of[e / PullWalls] != only) continue;
                var by = new Vec3(_pullPush[t], _pullPush[t + 1], _pullPush[t + 2]);
                if (b == -2) ground += by;
                else if (_near[b].IsStatic) fixedWalls += by;
                else moving += by;
            }
        }

        private bool _pulls;   // in this substep

        /// <summary>
        /// The share of the pull's kernel a body's walls take from a particle at each node of its field: looked from there every way, all that lies past
        /// the first wall met, however thin the wall (how it wets hangs on its face). A corner counts once so, a narrow bore all round, and past an edge
        /// nothing. A flat wall's own share is worked out; the looking adds what is different.
        /// </summary>
        private void PullMap(Field f, SceneBody body, CollisionShape shape)
        {
            const int looks = 96;
            var ways = new Vec3[looks];
            for (int a = 0; a < looks; a++)
            {
                double z = 1 - (2 * a + 1.0) / looks, r = Math.Sqrt(1 - z * z), turn = a * Math.PI * (3 - Math.Sqrt(5));
                ways[a] = new Vec3(r * Math.Cos(turn), r * Math.Sin(turn), z);
            }

            f.Pull = new float[f.D.Length];
            Parallel.For(0, f.Nz, z =>
            {
                for (int y = 0; y < f.Ny; y++)
                for (int x = 0; x < f.Nx; x++)
                {
                    int o = (z * f.Ny + y) * f.Nx + x;
                    double d = f.D[o];
                    if (d >= _pullH) continue;
                    double share = PullShare(d);
                    var at = f.Lo + new Vec3(x * f.Cell, y * f.Cell, z * f.Cell);
                    if (d > 0 && Distance(f, body, shape, at, double.MaxValue, out _, out var n))
                    {
                        double more = 0;
                        foreach (var way in ways)
                        {
                            double toward = -way.Dot(n);
                            more += PullBeyond(FirstWall(f, body, shape, at, way, d, _pullH)) - (toward > 1e-9 ? PullBeyond(d / toward) : 0);
                        }

                        share = Math.Max(0, Math.Min(1, share + more / looks));
                    }

                    f.Pull[o] = (float)share;
                }
            });
        }

        /// <summary>How far the first wall is that way (the reach, if there is none nearer): by steps of the distance to the nearest.</summary>
        private double FirstWall(Field f, SceneBody body, CollisionShape shape, Vec3 at, Vec3 way, double d, double reach)
        {
            double t = d, was = d, from = 0;
            for (int step = 0; step < 32 && t < reach; step++)
            {
                if (!Distance(f, body, shape, at + way * t, double.MaxValue, out double left, out _)) return reach;
                if (left < 0.15 * f.Cell)
                {
                    double rate = (was - left) / Math.Max(1e-12, t - from);
                    return Math.Min(reach, t + (rate > 0.02 ? left / rate : left));
                }

                (from, was) = (t, left);
                t += left;
            }

            return Math.Min(t, reach);
        }
    }
}
