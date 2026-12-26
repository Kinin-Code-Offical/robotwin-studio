using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [sivi-ayna-duvar] A flat wall as a mirror: beyond it stands the image of the liquid before it, each particle's own among them, with the same
    /// pressure and the same stress seen in the mirror. A wall as a half-space of liquid at rest (its share of the kernel, Φ(d)) knew nothing of how the particles
    /// before it lay: where the flow draws the liquid out along a wall the layer on it went thin, the wall went on giving what it gives an even
    /// one, and the contact at half a spacing bore the pressure instead (58 % of it at a tank's floor, where the push should bear 96 %) — a
    /// stop that only takes. Sloshing water lost 11 % of critical damping, half of it there. The image thins and gathers with the layer itself.
    /// Two walls at an angle are mirrors of each other too: a corner holds the images of images.
    /// </summary>
    public sealed partial class LiquidBody
    {
        /// <summary>
        /// The contact with a wall that mirrors, over half a spacing: the images hold the liquid off it by themselves (half a spacing, where the
        /// lattice goes on beyond it as before it), and the contact keeps a particle thrown at it, or pressed there from one side, from going through.
        /// Nearer yet (0.3) a corner's particles lay against the wall and quivered at 44 mm/s, at half a spacing its layer has no room to thin in.
        /// </summary>
        private const double MirrorTouch = 0.8;

        private bool _mirrored;                          // in this substep the flat walls are mirrors
        private int _faces = 3;                          // how many of the slots walls may take
        private double _touch;                           // the contact's distance from a wall
        private double[] _wdAt = Array.Empty<double>(), _wdSpare = Array.Empty<double>();  // the slots' distances where the round began (its corrections move its own particle's)

        /// <summary>
        /// Whether the walls are mirrors: one kept free of divergence has its walls' shares worked into its own pressures.
        /// </summary>
        private void ChooseWalls()
        {
            _mirrored = !DivergenceFree;
            _faces = _mirrored ? Slots : 3;
            _touch = _mirrored ? MirrorTouch * Radius : Radius;
        }

        /// <summary>The round's corrections write the distances beside the ones they are read from (copied, they went through one core and back each round).</summary>
        private void TurnDistances()
        {
            if (_wdSpare.Length != _wd.Length) _wdSpare = new double[_wd.Length];
            _wdAt = _wd;
            (_wd, _wdSpare) = (_wdSpare, _wd);
        }

        private bool Mirrors(int ws) => _mirrored && _wb[ws] != -1 && !_wfield[ws] && _wdAt[ws] < _h;

        /// <summary>
        /// An image by a particle: whose it is, in which of the particle's slots it is seen (a bit each), that one's own slot on each of those faces
        /// (three bits each; seen in one mirror alone, as most are, At is the particle's slot among all and Slots the other's), how much of it is there, where from it stood at the substep's start.
        /// </summary>
        private struct Seen
        {
            public int Of, In, Slots, At;
            public double There, WasX, WasY, WasZ, Was2;
        }

        /// <summary>
        /// How strongly an image pushes this round, and how long its line is now over what it was (0: it turned too far, and pushes along the line it stands on).
        /// Written anew each round, by whichever core comes to it: beside the rest, the whole list went from core to core.
        /// </summary>
        private struct ImagePush
        {
            public double F, Own;
        }

        private Seen[][] _seen = new Seen[64][];   // one for each range of particles a thread took (they start anywhere), in the order taken
        private ImagePush[][] _pushes = new ImagePush[64][];
        private int[] _seenIn = Array.Empty<int>(), _seenFrom = Array.Empty<int>(), _seenCount = Array.Empty<int>();
        private int _seenUsed;
        private readonly object _seenLock = new object();

        private void MirrorsFor(int n)
        {
            _seenUsed = 0;
            if (_seenFrom.Length >= n) return;
            _seenIn = new int[_x.Length / 3];
            _seenFrom = new int[_x.Length / 3];
            _seenCount = new int[_x.Length / 3];
        }

        /// <summary>The images within reach of each particle of a range, listed once a substep as their neighbours are.</summary>
        private void Look(int from, int to)
        {
            int mine, filled = 0;
            Seen[] list;
            lock (_seenLock)
            {
                mine = _seenUsed++;
                if (mine == _seen.Length)
                {
                    Array.Resize(ref _seen, 2 * mine);
                    Array.Resize(ref _pushes, 2 * mine);
                }

                list = _seen[mine] ?? new Seen[256];
            }

            for (int i = from; i < to; i++)
            {
                _seenIn[i] = mine;
                _seenFrom[i] = filled;
                Look(i, ref list, ref filled);
                _seenCount[i] = filled - _seenFrom[i];
            }

            lock (_seenLock)
            {
                _seen[mine] = list;
                if (_pushes[mine] is null || _pushes[mine].Length < list.Length) _pushes[mine] = new ImagePush[list.Length];
            }
        }

        private void Look(int i, ref Seen[] list, ref int filled)
        {
            int s0 = i * Slots, mirrors = MirrorsBy(s0);
            if (mirrors == 0) return;
            if ((mirrors & mirrors - 1) == 0)
            {
                for (int s = 0; s < Slots; s++)
                    if (mirrors >> s == 1) LookInOne(i, s0 + s, mirrors, ref list, ref filled);
                return;
            }

            Span<int> on = stackalloc int[Slots];
            double px = _p[3 * i], py = _p[3 * i + 1], pz = _p[3 * i + 2], h2 = _h * _h;
            int cnt = _nbCount[i], b0 = i * MaxNeighbours;
            for (int a = -1; a < cnt; a++)
            {
                int j = a < 0 ? i : _nb[b0 + a], kj = 3 * j, near = 0;   // its own image too
                double dx = px - _p[kj], dy = py - _p[kj + 1], dz = pz - _p[kj + 2], left = h2 - (dx * dx + dy * dy + dz * dz);
                for (int s = 0; s < Slots; s++)
                {
                    if ((mirrors >> s & 1) == 0) continue;
                    int ws = s0 + s, t = 3 * ws;
                    double di = _wdAt[ws];
                    // the plane by i tells most of them out of reach (a quarter of the reach more for a curved wall) before j's slots are looked through
                    if (j != i && 4 * di * (di - dx * _wn[t] - dy * _wn[t + 1] - dz * _wn[t + 2] - 0.25 * _h) >= left) continue;
                    on[s] = j == i ? s : SlotOn(j, ws);
                    if (on[s] >= 0 && 4 * di * _wdAt[j * Slots + on[s]] < left) near |= 1 << s;
                }

                for (int set = near; set != 0; set = (set - 1) & near)
                {
                    double r2 = h2 - left;
                    int slots = 0;
                    for (int s = 0; s < Slots; s++)
                    {
                        if ((set >> s & 1) == 0) continue;
                        r2 += 4 * _wdAt[s0 + s] * _wdAt[j * Slots + on[s]];
                        slots |= on[s] << 3 * s;
                    }

                    if (r2 >= h2) continue;
                    double there = There(s0, mirrors, set);
                    if (j != i)
                    {
                        // seen from j as from i, or what the pair gives each other through the mirror would not be the same both ways
                        int back = 0;
                        for (int s = 0; s < Slots; s++)
                            if ((set >> s & 1) != 0) back |= 1 << on[s];
                        there = Math.Min(there, There(j * Slots, MirrorsBy(j * Slots), back));
                    }

                    if (there <= 0) continue;
                    if (filled == list.Length) Array.Resize(ref list, 2 * filled);
                    double x = _x[3 * i] - _x[kj], y = _x[3 * i + 1] - _x[kj + 1], z = _x[3 * i + 2] - _x[kj + 2], was2 = x * x + y * y + z * z;
                    int at = -1;
                    for (int s = 0; s < Slots; s++)
                    {
                        if ((set >> s & 1) == 0) continue;
                        if (set == 1 << s) (at, slots) = (s0 + s, j * Slots + on[s]);
                        if (j != i) there *= Alike(s0 + s, j * Slots + on[s]);
                        int t = 3 * (s0 + s);
                        double two = 2 * _wdWas[j * Slots + on[s]];
                        was2 += 2 * _wdWas[s0 + s] * two;
                        x += two * _wnWas[t];
                        y += two * _wnWas[t + 1];
                        z += two * _wnWas[t + 2];
                    }

                    list[filled++] = new Seen { Of = j, In = set, Slots = slots, At = at, There = there, WasX = x, WasY = y, WasZ = z, Was2 = was2 };
                }
            }
        }

        /// <summary>The images by a particle with one mirror near it.</summary>
        private void LookInOne(int i, int ws, int mirrors, ref Seen[] list, ref int filled)
        {
            double[] at = _p, was = _x, dist = _wdAt;
            int k = 3 * i, t = 3 * ws, cnt = _nbCount[i], b0 = i * MaxNeighbours;
            double px = at[k], py = at[k + 1], pz = at[k + 2], h2 = _h * _h, di = dist[ws], nx = _wn[t], ny = _wn[t + 1], nz = _wn[t + 2];
            for (int a = -1; a < cnt; a++)
            {
                int j = a < 0 ? i : _nb[b0 + a], kj = 3 * j;
                double dx = px - at[kj], dy = py - at[kj + 1], dz = pz - at[kj + 2], left = h2 - (dx * dx + dy * dy + dz * dz);
                if (j != i && 4 * di * (di - dx * nx - dy * ny - dz * nz - 0.25 * _h) >= left) continue;
                int on = j == i ? ws : SlotOn(j, ws);
                if (on < 0) continue;
                if (j != i) on += j * Slots;
                double off = 4 * di * dist[on];
                if (off >= left || h2 - left + off >= h2) continue;
                double there = 1;
                if (j != i)
                {
                    int its = MirrorsBy(j * Slots);
                    if ((its & its - 1) != 0) there = Math.Min(there, There(j * Slots, its, 1 << on - j * Slots));
                    there *= Alike(ws, on);
                    if (there <= 0) continue;
                }

                if (filled == list.Length) Array.Resize(ref list, 2 * filled);
                double x = was[k] - was[kj], y = was[k + 1] - was[kj + 1], z = was[k + 2] - was[kj + 2], two = 2 * _wdWas[on];
                double was2 = x * x + y * y + z * z + 2 * _wdWas[ws] * two;
                x += two * _wnWas[t];
                y += two * _wnWas[t + 1];
                z += two * _wnWas[t + 2];
                list[filled++] = new Seen { Of = j, In = mirrors, Slots = on, At = ws, There = there, WasX = x, WasY = y, WasZ = z, Was2 = was2 };
            }
        }

        /// <summary>Which of a particle's slots are mirrors, a bit each.</summary>
        private int MirrorsBy(int s0)
        {
            int mirrors = 0;
            for (int s = 0; s < Slots; s++)
            {
                if (_wb[s0 + s] == -1 && s > 0) break;   // (the bodies' slots fill in turn)
                if (Mirrors(s0 + s)) mirrors |= 1 << s;
            }

            return mirrors;
        }

        /// <summary>How much of the image seen in all of a set of mirrors is there.</summary>
        private double There(int s0, int mirrors, int set)
        {
            double w = 1;
            if ((mirrors & mirrors - 1) == 0) return w;
            for (int a = 0; a < Slots; a++)
                for (int b = a + 1; b < Slots; b++)
                {
                    if ((mirrors >> a & 1) == 0 || (mirrors >> b & 1) == 0) continue;
                    bool ina = (set >> a & 1) != 0, inb = (set >> b & 1) != 0;
                    if (!ina && !inb) continue;
                    int p = 3 * (s0 + a), q = 3 * (s0 + b);
                    double c = _wn[p] * _wn[q] + _wn[p + 1] * _wn[q + 1] + _wn[p + 2] * _wn[q + 2];
                    // [sivi-duvar-birlesimi] None behind both of two walls facing each other; at a corner of 120° the two walls' own images fill all that is
                    // behind, wider yet each wall's reach to the plane between them
                    if (ina && inb) w *= Math.Max(0, c > 0 ? 1 - 2 * c : 1 + c);
                    else if (c > 0)
                    {
                        double its = _wdAt[s0 + (ina ? a : b)], other = _wdAt[s0 + (ina ? b : a)];
                        w *= Math.Max(0, Math.Min(1, 0.5 + (other - (2 * c - 1) * its) / (2 * _touch)));
                    }
                }

            return w;
        }

        /// <summary>Particle j's own slot on the face of slot <paramref name="ws"/> (another particle's), or on one that goes on in its plane (the next board of a wall), −1 without one.</summary>
        private int SlotOn(int j, int ws)
        {
            int body = _wb[ws], n = 3 * ws, s0 = j * Slots;
            for (int s = body == -2 ? 0 : 1; s < Slots && _wb[s0 + s] != -1; s++)
            {
                int t = 3 * (s0 + s);
                if (_wb[s0 + s] == body && !_wfield[s0 + s] && _wdAt[s0 + s] < _h && _wn[t] * _wn[n] + _wn[t + 1] * _wn[n + 1] + _wn[t + 2] * _wn[n + 2] > 0.9) return s;
            }

            int i = ws / Slots;
            double nx = _wn[n], ny = _wn[n + 1], nz = _wn[n + 2], off = (_p[3 * i] - _p[3 * j]) * nx + (_p[3 * i + 1] - _p[3 * j + 1]) * ny + (_p[3 * i + 2] - _p[3 * j + 2]) * nz - _wdAt[ws];
            for (int s = 0; s < Slots && (s == 0 || _wb[s0 + s] != -1); s++)
            {
                int t = 3 * (s0 + s);
                if (_wb[s0 + s] != -1 && _wb[s0 + s] != body && !_wfield[s0 + s] && _wdAt[s0 + s] < _h && _wn[t] * nx + _wn[t + 1] * ny + _wn[t + 2] * nz > 0.9999
                    && Math.Abs(off + _wdAt[s0 + s]) < 0.02 * Spacing) return s;
            }

            if (body == -2) return -1;
            // [kenar-gorus] the face it turns away from, past an edge: the likest, and only where this one is that one's likest too
            int on = Likest(j, ws);
            return on >= 0 && Likest(i, on) == ws ? on - s0 : -1;
        }

        /// <summary>Particle j's slot on the body of slot <paramref name="ws"/> (another particle's) that faces most as that does, −1 where none is within 60°.</summary>
        private int Likest(int j, int ws)
        {
            int n = 3 * ws, best = -1;
            double most = Unlike;
            for (int w = j * Slots + 1; w < j * Slots + Slots && _wb[w] != -1; w++)
            {
                int t = 3 * w;
                double c = _wn[t] * _wn[n] + _wn[t + 1] * _wn[n + 1] + _wn[t + 2] * _wn[n + 2];
                if (_wb[w] == _wb[ws] && !_wfield[w] && _wdAt[w] < _h && c > most) (best, most) = (w, c);
            }

            return best;
        }

        private const double Same = 0.9, Unlike = 0.5;

        /// <summary>
        /// [kenar-gorus] How much of an image is there by how alike the two slots it is seen in face: past an edge, or round a curve, each particle by it has a plane of its own. An image went out
        /// at 26° between one step and the next, with all it pressed with.
        /// </summary>
        private double Alike(int wa, int wb)
        {
            int a = 3 * wa, b = 3 * wb;
            double c = _wn[a] * _wn[b] + _wn[a + 1] * _wn[b + 1] + _wn[a + 2] * _wn[b + 2];
            return c >= Same ? 1 : Math.Max(0, (c - Unlike) / (Same - Unlike));
        }

        /// <summary>A vector as the mirrors an image is seen in show it, by their normals at the substep's start (<see cref="_wnWas"/>) or now (<see cref="_wn"/>).</summary>
        private static void Reflect(double[] normals, int s0, in Seen e, ref double x, ref double y, ref double z)
        {
            if (e.At >= 0)
            {
                Across(normals, 3 * e.At, ref x, ref y, ref z);
                return;
            }

            for (int s = 0; e.In >> s != 0; s++)
                if ((e.In >> s & 1) != 0) Across(normals, 3 * (s0 + s), ref x, ref y, ref z);
        }

        private static void Across(double[] normals, int t, ref double x, ref double y, ref double z)
        {
            double nx = normals[t], ny = normals[t + 1], nz = normals[t + 2], c = 2 * (x * nx + y * ny + z * nz);
            x -= c * nx;
            y -= c * ny;
            z -= c * nz;
        }

        /// <summary>What the images give particle i's density, its slope and the arrangement's stress: each from r′² = r² + 4·d_i·d_j away for every mirror it is seen in.</summary>
        private void AddImages(int i, double m, double rho0, ref double sum, ref double gx, ref double gy, ref double gz, ref double g2,
            ref double sxx, ref double syy, ref double szz, ref double sxy, ref double syz, ref double szx)
        {
            double[] p = _p, dist = _wdAt, wn = _wn;
            double px = p[3 * i], py = p[3 * i + 1], pz = p[3 * i + 2], h2 = _h * _h;
            int s0 = i * Slots, a = _seenFrom[i], all = a + _seenCount[i];
            var list = _seen[_seenIn[i]];
            var pushes = _pushes[_seenIn[i]];
            for (; a < all; a++)
            {
                ref var e = ref list[a];
                int kj = 3 * e.Of;
                double x = px - p[kj], y = py - p[kj + 1], z = pz - p[kj + 2], r2 = x * x + y * y + z * z;
                if (e.At >= 0)
                {
                    int t = 3 * e.At;
                    double two = 2 * dist[e.Slots];
                    r2 += 2 * dist[e.At] * two;
                    x += two * wn[t];
                    y += two * wn[t + 1];
                    z += two * wn[t + 2];
                }
                else
                    for (int s = 0; e.In >> s != 0; s++)
                    {
                        if ((e.In >> s & 1) == 0) continue;
                        int t = 3 * (s0 + s);
                        double two = 2 * dist[e.Of * Slots + (e.Slots >> 3 * s & 7)];
                        r2 += 2 * dist[s0 + s] * two;
                        x += two * wn[t];
                        y += two * wn[t + 1];
                        z += two * wn[t + 2];
                    }

                pushes[a].F = 0;
                if (r2 >= h2) continue;
                double r = Math.Max(1e-12, Math.Sqrt(r2));
                WAndWd(r, out double wr, out double wdr);
                sum += e.There * wr;
                double f = e.There * wdr / r * m / rho0, ex = f * x, ey = f * y, ez = f * z;
                gx += ex;
                gy += ey;
                gz += ez;
                g2 += ex * ex + ey * ey + ez * ez;
                // along the line between where the two stood, as a pair (Line)
                double e2 = e.Was2, dot = e.WasX * x + e.WasY * y + e.WasZ * z, own = 0;
                if (e2 > 1e-24 && dot > 0 && dot * dot > 0.9025 * e2 * r2)
                {
                    own = Math.Sqrt(r2 / e2);
                    if (_lean < 1)   // [sivi-adim]
                    {
                        double was = Math.Sqrt(e2), at = was + _lean * (r - was);
                        if (at < _h)
                        {
                            own = at / was;
                            WAndWd(at, out _, out wdr);
                            f = e.There * wdr / at * m / rho0;
                        }
                    }

                    x = e.WasX * own;
                    y = e.WasY * own;
                    z = e.WasZ * own;
                }

                pushes[a] = new ImagePush { F = f, Own = own };
                sxx -= f * x * x;
                syy -= f * y * y;
                szz -= f * z * z;
                sxy -= f * x * y;
                syz -= f * y * z;
                szx -= f * z * x;
            }
        }

        /// <summary>
        /// The images' pushes on particle i, each as the pair's own in <see cref="Project"/>. What two particles give each other through the
        /// mirror along their own line stays between them; the rest is the wall's, booked on it.
        /// </summary>
        private void PushImages(int i, double li, double light, ref double ux, ref double uy, ref double uz)
        {
            int s0 = i * Slots, p6 = 6 * i, k = 3 * i;
            double[] even = _even, imp = _imp;
            double ixx = even[p6], iyy = even[p6 + 1], izz = even[p6 + 2], ixy = even[p6 + 3], iyz = even[p6 + 4], izx = even[p6 + 5];
            int a = _seenFrom[i], all = a + _seenCount[i];
            var list = _seen[_seenIn[i]];
            var pushes = _pushes[_seenIn[i]];
            for (; a < all; a++)
            {
                double f = pushes[a].F * light, own = pushes[a].Own;
                if (f == 0) continue;
                ref var e = ref list[a];
                int j = e.Of, q6 = 6 * j;
                double l = li + _lam[j], x = e.WasX * own, y = e.WasY * own, z = e.WasZ * own;
                if (own == 0) From(i, e, _wdAt, out x, out y, out z);
                double vx = x, vy = y, vz = z;
                double jxx = even[q6], jyy = even[q6 + 1], jzz = even[q6 + 2], jxy = even[q6 + 3], jyz = even[q6 + 4], jzx = even[q6 + 5];
                // j's stress as the mirror shows it: M·E·M
                Reflect(_wnWas, s0, e, ref vx, ref vy, ref vz);
                double jx = jxx * vx + jxy * vy + jzx * vz, jy = jxy * vx + jyy * vy + jyz * vz, jz = jzx * vx + jyz * vy + jzz * vz;
                Reflect(_wnWas, s0, e, ref jx, ref jy, ref jz);
                double ox = f * (l * x + jx + ixx * x + ixy * y + izx * z);
                double oy = f * (l * y + jy + ixy * x + iyy * y + iyz * z);
                double oz = f * (l * z + jz + izx * x + iyz * y + izz * z);
                ux += ox;
                uy += oy;
                uz += oz;
                double dx, dy, dz;
                if (own > 0) (dx, dy, dz) = (own * (_x[k] - _x[3 * j]), own * (_x[k + 1] - _x[3 * j + 1]), own * (_x[k + 2] - _x[3 * j + 2]));
                else (dx, dy, dz) = (_p[k] - _p[3 * j], _p[k + 1] - _p[3 * j + 1], _p[k + 2] - _p[3 * j + 2]);
                ox -= f * (l * dx + (ixx + jxx) * dx + (ixy + jxy) * dy + (izx + jzx) * dz);
                oy -= f * (l * dy + (ixy + jxy) * dx + (iyy + jyy) * dy + (iyz + jyz) * dz);
                oz -= f * (l * dz + (izx + jzx) * dx + (iyz + jyz) * dy + (izz + jzz) * dz);
                if (e.At < 0) Give(s0, e.In, _wnWas, ox, oy, oz);
                else
                {
                    int t = 3 * e.At;
                    imp[t] += ox;
                    imp[t + 1] += oy;
                    imp[t + 2] += oz;
                }
            }
        }

        /// <summary>A push (or a pull) the walls of a set give, booked on them: those of a corner each take what is along their own normal, the first what is left.</summary>
        private void Give(int s0, int set, double[] normals, double x, double y, double z)
        {
            int first = -1;
            for (int s = 0; set >> s != 0; s++)
            {
                if ((set >> s & 1) == 0) continue;
                int t = 3 * (s0 + s);
                if (first < 0)
                {
                    first = t;
                    continue;
                }

                double c = x * normals[t] + y * normals[t + 1] + z * normals[t + 2];
                _imp[t] += c * normals[t];
                _imp[t + 1] += c * normals[t + 1];
                _imp[t + 2] += c * normals[t + 2];
                x -= c * normals[t];
                y -= c * normals[t + 1];
                z -= c * normals[t + 2];
            }

            _imp[first] += x;
            _imp[first + 1] += y;
            _imp[first + 2] += z;
        }

        /// <summary>Where an image stands from particle i, by the slots' distances from their walls, and how far (squared).</summary>
        private double From(int i, in Seen e, double[] dist, out double x, out double y, out double z)
        {
            int k = 3 * i, kj = 3 * e.Of;
            x = _p[k] - _p[kj];
            y = _p[k + 1] - _p[kj + 1];
            z = _p[k + 2] - _p[kj + 2];
            double r2 = x * x + y * y + z * z;
            for (int s = 0; e.In >> s != 0; s++)
            {
                if ((e.In >> s & 1) == 0) continue;
                int ws = i * Slots + s, t = 3 * ws;
                double two = 2 * dist[e.At >= 0 ? e.Slots : e.Of * Slots + (e.Slots >> 3 * s & 7)];
                r2 += 2 * dist[ws] * two;
                x += two * _wn[t];
                y += two * _wn[t + 1];
                z += two * _wn[t + 2];
            }

            return r2;
        }

        /// <summary>
        /// The other faces of a body with a distance field that particle i is by (a glass's wall when its floor is the nearest). From a point a kernel's
        /// reach off each face known so far, whatever is nearer is another, and nothing nearer is none: as near as those are only they themselves,
        /// where the field turns from one to the other through directions no face has. Each takes a slot; there are at most three.
        /// </summary>
        private void MoreFaces(int s0, int b, Field field, Vec3 from, Vec3 p, double dist, Vec3 normal)
        {
            var (bx, bq) = _now[b];
            var at = bq.InverseRotate(p - bx);
            var n = bq.InverseRotate(normal);
            var probe = at;
            for (int face = 0, tries = 0; face < 2 && tries < 5; face++, tries++)
            {
                probe += n * (_h - dist);
                if (!Face(field, _near[b], _nearShape[b], probe, _h - 0.5 * field.Cell, out double d, out n)) return;
                if (field.Turn != null)
                {
                    // [yuz-donusu] a face the first turns into is no other wall
                    n = Turned(field, probe, n, ref d);
                    dist = Math.Max(0, d - (probe - at).Dot(n));
                    if (Known(s0, b, bq.Rotate(n)))
                    {
                        face--;
                        dist = d;
                        continue;
                    }
                }

                dist = Math.Max(0, d - (probe - at).Dot(n));
                int slot = FreeSlot(s0);
                if (dist >= _h || slot < 0) return;
                var nw = bq.Rotate(n);
                SetSlot(slot, b, dist, nw, SurfaceSpeed(b, p - nw * dist));
                Stood(slot, b, from, p, probe - at);
                PlanarSlot(slot);
            }
        }

        /// <summary>Whether particle's slots (from <paramref name="s0"/>) have a face of body b that turns into one of normal n.</summary>
        private bool Known(int s0, int b, Vec3 n)
        {
            for (int s = 1; s < _faces; s++)
            {
                int t = 3 * (s0 + s);
                if (_wb[s0 + s] == b && _wn[t] * n.X + _wn[t + 1] * n.Y + _wn[t + 2] * n.Z >= Shallow) return true;
            }

            return false;
        }

        private int FreeSlot(int s0)
        {
            for (int s = 1; s < _faces; s++)
                if (_wb[s0 + s] == -1) return s0 + s;
            return -1;
        }
    }
}
