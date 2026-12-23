using System;
#if NET7_0_OR_GREATER
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
#endif

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [sivi-degme-cizgisi] What holds a drop where it lies: its edge moves out only past the advancing angle and back only under the receding one, so a metre
    /// of it takes σ·(cos θ_r − cos θ_a)/2 either way before it moves, square to itself (along itself it costs nothing), and as much while it does. Over a drop w
    /// wide that is Furmidge's σ·w·(cos θ_r − cos θ_a). The edge is read off the layer that lies on the wall: how far the middle of a particle's neighbours in it
    /// stands from the particle, over a disc three spacings wide. In the middle of a floor that is nothing, however the particles lie; at an edge it is 0.29 of the
    /// disc's radius, square to the edge.
    /// </summary>
    public sealed partial class LiquidBody
    {
        /// <summary>The disc's radius (spacings); from how far off its middle a particle is by an edge, and how far off is all the way at it (radii).</summary>
        private const double EdgeReach = 3, EdgeFrom = 0.08, EdgeWhole = 0.24;
        /// <summary>What b·(b − EdgeFrom) comes to over the rows in from a straight edge (spacings).</summary>
        private const double EdgeSum = 0.02428;
        /// <summary>
        /// How much of it the edge holds along itself. A true line slides along itself for nothing, but a row of particles that does lets the row behind it through:
        /// pushed aside one at a time, a drop crept down a slope that should hold it, at 2 to 6 mm/s.
        /// </summary>
        private const double Along = 0.3;
        /// <summary>Under this much of a full layer round it a particle lies in a drop of one to three, held whichever way it goes.</summary>
        private const double Alone = 0.35;
        private const int Edges = 2;

        private struct Edge
        {
            public float X, Y, Z;      // square to the edge, along the wall
            public float Nx, Ny, Nz;   // the wall's normal
            public float Holds, Lone;  // the most it takes to move it that way, and any way (m/s²)
        }

        /// <summary>How hard the edge of the liquid holds to what it wets, over what the measured angles give (1).</summary>
        public double ContactHoldFactor { get; set; } = 1;

        private Edge[] _edges = Array.Empty<Edge>();   // by lasting number, as the last substep left them
        private double[] _nearHolds = Array.Empty<double>();
        private double[] _groundHolds = new double[1];
        private bool _holds;

        /// <summary>
        /// cos θ_r − cos θ_a of water on a material: how far apart its receding and advancing angles are. Measured pairs: glass 36/12° and acrylic 75/58° (arXiv
        /// 2407.14555; Accu Dyne Test's compilation), nylon 69/42° (Gotoh 2004), PTFE 109/106, 116/92 and 106/90° (Wu 1982, Sperati 1989, Brewis 1998), PET 70–83/49–57°,
        /// silicone rubber 110/71° (Owen), PLA 86/55°. A superhydrophobic coating's are within 10° by its definition. For the rest θ_r = 0.9·θ_a − 11.5°, a line
        /// through many surfaces' angles (arXiv 2302.10438), about the <see cref="ContactAngle"/>. Oils and alcohol: 10° either way.
        /// </summary>
        public static double ContactHold(string? material, LiquidKind kind)
        {
            double theta = ContactAngle(material, kind);
            if (kind == LiquidKind.Ethanol || kind == LiquidKind.Oil) return 2 * Math.Sin(theta * Math.PI / 180) * Math.Sin(Math.PI / 18);
            switch (material ?? string.Empty)
            {
                case "glass": return 0.17;
                case "acrylic": return 0.28;
                case "nylon": return 0.38;
                case "ptfe": return 0.24;
                case "pla": return 0.51;
                case "petg": return 0.36;
                case "rubber": return 0.6;
                case "superhydrophobic": return 0.06;
            }

            // the advancing angle about which the two cosines' mean is cos θ
            double want = 2 * Math.Cos(theta * Math.PI / 180), lo = theta, hi = 180;
            for (int i = 0; i < 40; i++)
            {
                double a = 0.5 * (lo + hi);
                if (Math.Cos(a * Math.PI / 180) + Math.Cos(Receding(a) * Math.PI / 180) > want) lo = a;
                else hi = a;
            }

            return Math.Cos(Receding(lo) * Math.PI / 180) - Math.Cos(lo * Math.PI / 180);
        }

        private static double Receding(double advancing) => Math.Max(0, 0.9 * advancing - 11.5);

        /// <summary>The edges particle i stands at, among the walls that pull it (<paramref name="cx"/>…: the places round its cell's middle, as for the pull).</summary>
        private void FindEdges(int i, double sigma, float[] cx, float[] cy, float[] cz, int count, float px, float py, float pz)
        {
            int at = Edges * _id[i], found = 0, e = PullWalls * i;
            for (int a = 0; a < Edges; a++) _edges[at + a] = default;
            double reach = EdgeReach * Spacing, inv = 1 / (reach * reach), mass = _members == null ? Mass : _members[_of[i]].Mass;
            int its = _members == null ? 0 : _of[i];
            Span<double> mx = stackalloc double[4], my = stackalloc double[4], mz = stackalloc double[4], mt = stackalloc double[4];
            for (int a = 0; a < PullWalls && found < Edges; a++)
            {
                int b = _pullBy[e + a], t = 7 * (e + a);
                double d = b == -1 ? double.MaxValue : _pullPush[t + 6];
                double holds = b == -1 ? 0 : b == -2 ? _groundHolds[its] : _nearHolds[its * _near.Count + b];
                if (!(d < Spacing) || holds <= 0) continue;
                var n = new Vec3(_pullPush[t + 3], _pullPush[t + 4], _pullPush[t + 5]);
                double all = 0, sx = 0, sy = 0, sz = 0;
                Layer(cx, cy, cz, count, px, py, pz, n, d, inv, Vec3.Zero, 0, Vec3.Zero, 0, ref all, ref sx, ref sy, ref sz);

                // where another wall ends the layer the liquid goes on as its image: a full tank's corner is no edge
                int others = 0;
                for (int c = 0; c < PullWalls && others < 2; c++)
                {
                    if (c == a || _pullBy[e + c] == -1) continue;
                    int o = 7 * (e + c);
                    var m = new Vec3(_pullPush[o + 3], _pullPush[o + 4], _pullPush[o + 5]);
                    m -= n * m.Dot(n);
                    double sine = m.Length, off = _pullPush[o + 6] / Math.Max(1e-9, sine);
                    if (sine < 0.3 || off >= reach) continue;
                    (mx[others], my[others], mz[others], mt[others]) = (m.X / sine, m.Y / sine, m.Z / sine, Math.Max(0, off));
                    others++;
                }

                for (int c = 0; c < others; c++)
                {
                    var m = new Vec3(mx[c], my[c], mz[c]);
                    Layer(cx, cy, cz, count, px, py, pz, n, d, inv, m, mt[c], Vec3.Zero, 0, ref all, ref sx, ref sy, ref sz);
                    if (c == 1) Layer(cx, cy, cz, count, px, py, pz, n, d, inv, new Vec3(mx[0], my[0], mz[0]), mt[0], m, mt[1], ref all, ref sx, ref sy, ref sz);
                }

                if (all <= 0) continue;
                var middle = new Vec3(sx, sy, sz);
                middle -= n * middle.Dot(n);
                double away = middle.Length / (all * reach), full = all * 3 / (Math.PI * EdgeReach * EdgeReach);   // (of a layer with a particle to each s²)
                double lone = Math.Max(0, 1 - full / Alone), length = 0;
                if (away > EdgeFrom)
                {
                    // the share of the disc on this side of the edge, by how far off its middle is, and so the floor each particle stands for
                    double u = Math.Min(away, 0.291), side = 1.00071 + u * (-1.33263 + u * (-2.89179 + u * 5.41399)), w = Math.Min(away, EdgeWhole);
                    length = Math.Min(1.6, side / full) * w * (w - EdgeFrom) / EdgeSum;
                }

                if (length <= 0 && lone <= 0) continue;
                double each = 0.5 * sigma * holds * ContactHoldFactor * Spacing / mass;
                double back = away > EdgeFrom ? -1 / middle.Length : 0;
                _edges[at + found++] = new Edge
                {
                    X = (float)(middle.X * back), Y = (float)(middle.Y * back), Z = (float)(middle.Z * back), Nx = (float)n.X, Ny = (float)n.Y, Nz = (float)n.Z,
                    Holds = (float)(each * length), Lone = (float)(2 * each * lone)
                };
            }
        }

        /// <summary>
        /// Σ w·(1 − r²/R²)² over the particles of the layer on a wall, and that times where they stand, r along the wall; past one mirror or two
        /// (<paramref name="m1"/> at <paramref name="t1"/>, <paramref name="m2"/> at <paramref name="t2"/>; none where it is zero), their images.
        /// </summary>
        private void Layer(float[] cx, float[] cy, float[] cz, int count, float px, float py, float pz, Vec3 n, double d, double inv, Vec3 m1, double t1, Vec3 m2, double t2,
            ref double all, ref double sx, ref double sy, ref double sz)
        {
            Span<float> s = stackalloc float[4 * Lanes];
            s.Clear();
            float nx = (float)n.X, ny = (float)n.Y, nz = (float)n.Z, d0 = (float)d, h2 = (float)inv, top = 1.5f * (float)Spacing, by = 2 / (float)Spacing;
            float ax = (float)m1.X, ay = (float)m1.Y, az = (float)m1.Z, at = (float)t1, bx = (float)m2.X, by2 = (float)m2.Y, bz = (float)m2.Z, bt = (float)t2;
            bool one = m1.LengthSquared > 0, two = m2.LengthSquared > 0;
#if NET7_0_OR_GREATER
            if (SimdReady)
            {
                ref float x0 = ref MemoryMarshal.GetArrayDataReference(cx), y0 = ref MemoryMarshal.GetArrayDataReference(cy), z0 = ref MemoryMarshal.GetArrayDataReference(cz);
                Vector256<float> sa = Vector256<float>.Zero, vx = sa, vy = sa, vz = sa, ones = Vector256<float>.One, zero = Vector256<float>.Zero;
                for (int a = 0; a < count; a += Lanes)
                {
                    var x = Vector256.LoadUnsafe(ref x0, (nuint)a) - Vector256.Create(px);
                    var y = Vector256.LoadUnsafe(ref y0, (nuint)a) - Vector256.Create(py);
                    var z = Vector256.LoadUnsafe(ref z0, (nuint)a) - Vector256.Create(pz);
                    var up = x * nx + y * ny + z * nz;
                    var r2 = x * x + y * y + z * z - up * up;
                    if (one)
                    {
                        var f = (x * ax + y * ay + z * az + Vector256.Create(at)) * 2f;
                        x -= f * ax;
                        y -= f * ay;
                        z -= f * az;
                        if (two)
                        {
                            f = (x * bx + y * by2 + z * bz + Vector256.Create(bt)) * 2f;
                            x -= f * bx;
                            y -= f * by2;
                            z -= f * bz;
                        }

                        r2 = x * x + y * y + z * z - up * up;
                    }

                    var u = ones - r2 * h2;
                    u &= Vector256.GreaterThan(u, zero);
                    u *= u * Vector256.Min(ones, Vector256.Max(zero, (Vector256.Create(top - d0) - up) * by));
                    sa += u;
                    vx += u * x;
                    vy += u * y;
                    vz += u * z;
                }

                sa.CopyTo(s);
                vx.CopyTo(s.Slice(Lanes));
                vy.CopyTo(s.Slice(2 * Lanes));
                vz.CopyTo(s.Slice(3 * Lanes));
                count = 0;
            }
#endif
            for (int a = 0; a < count; a++)
            {
                float x = cx[a] - px, y = cy[a] - py, z = cz[a] - pz, up = x * nx + y * ny + z * nz;
                if (one)
                {
                    float f = (x * ax + y * ay + z * az + at) * 2f;
                    x -= f * ax;
                    y -= f * ay;
                    z -= f * az;
                    if (two)
                    {
                        f = (x * bx + y * by2 + z * bz + bt) * 2f;
                        x -= f * bx;
                        y -= f * by2;
                        z -= f * bz;
                    }
                }

                float u = 1 - (x * x + y * y + z * z - up * up) * h2;
                if (!(u > 0)) continue;
                u *= u * Math.Min(1f, Math.Max(0f, (top - d0 - up) * by));
                int lane = a % Lanes;
                s[lane] += u;
                s[Lanes + lane] += u * x;
                s[2 * Lanes + lane] += u * y;
                s[3 * Lanes + lane] += u * z;
            }

            all += Sum(s.Slice(0, Lanes));
            sx += Sum(s.Slice(Lanes, Lanes));
            sy += Sum(s.Slice(2 * Lanes, Lanes));
            sz += Sum(s.Slice(3 * Lanes, Lanes));
        }

        /// <summary>
        /// Holds a particle at the edge where it stood on its wall, up to what its share of the edge takes, once the pressure has moved it: held before, it crept by
        /// what the pressure pushed it each substep.
        /// </summary>
        private void Hold(int i, double h)
        {
            int k = 3 * i, at = Edges * _id[i];
            for (int a = at; a < at + Edges; a++)
            {
                if (a >= _edges.Length) return;
                ref readonly var e = ref _edges[a];
                if (e.Holds <= 0 && e.Lone <= 0) continue;
                for (int s = 0; s < Slots; s++)
                {
                    int ws = i * Slots + s, t = 3 * ws;
                    if (_wb[ws] == -1 || _wd[ws] > 1.25 * Spacing || _wn[t] * e.Nx + _wn[t + 1] * e.Ny + _wn[t + 2] * e.Nz < 0.9) continue;
                    double x = _p[k] - _x[k] - _corr[k] - h * _wv[t], y = _p[k + 1] - _x[k + 1] - _corr[k + 1] - h * _wv[t + 1], z = _p[k + 2] - _x[k + 2] - _corr[k + 2] - h * _wv[t + 2];
                    double up = x * _wn[t] + y * _wn[t + 1] + z * _wn[t + 2];
                    (x, y, z) = (x - up * _wn[t], y - up * _wn[t + 1], z - up * _wn[t + 2]);
                    double bx = 0, by = 0, bz = 0, most = e.Holds * h * h;
                    if (most > 0)
                    {
                        // whole inside the ellipse, along its normal past it, and never more than takes it back to where it stood
                        double across = x * e.X + y * e.Y + z * e.Z, ax = x - across * e.X, ay = y - across * e.Y, az = z - across * e.Z, a2 = ax * ax + ay * ay + az * az, f = 1, g = 1;
                        if (across * across + a2 / (Along * Along) > most * most)
                        {
                            double share = most / Math.Sqrt(across * across + Along * Along * a2);
                            f = Math.Min(1, share);
                            g = Math.Min(1, Along * Along * share);
                        }

                        bx = -f * across * e.X - g * ax;
                        by = -f * across * e.Y - g * ay;
                        bz = -f * across * e.Z - g * az;
                    }

                    if (e.Lone > 0)
                    {
                        (x, y, z) = (x + bx, y + by, z + bz);
                        double far = Math.Sqrt(x * x + y * y + z * z), share = far > 0 ? Math.Min(1, e.Lone * h * h / far) : 0;
                        bx -= share * x;
                        by -= share * y;
                        bz -= share * z;
                    }

                    _p[k] += bx;
                    _p[k + 1] += by;
                    _p[k + 2] += bz;
                    _imp[t] += bx;
                    _imp[t + 1] += by;
                    _imp[t + 2] += bz;
                    break;
                }
            }
        }
    }
}
