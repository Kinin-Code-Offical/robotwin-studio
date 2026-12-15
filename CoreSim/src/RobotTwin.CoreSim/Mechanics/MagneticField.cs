using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [em-alan] Magnetic fields of currents and magnets, superposed. A straight piece of wire carrying I gives Biot–Savart's
    /// exact field of a finite segment; a coil (n·I a metre along it) and a uniformly magnetised cylinder (its sheet current
    /// M = Br/μ0 round its side) give the exact field of a finite solenoid everywhere, inside and out, by Derby and Olbert's
    /// closed form (Am. J. Phys. 78, 229, 2010) over Bulirsch's general complete elliptic integral. The force on a current
    /// in a field is I·dl × B, on each piece of the wire.
    /// </summary>
    public static class MagneticField
    {
        public const double Mu0 = 4e-7 * Math.PI;

        /// <summary>
        /// The field (T) at <paramref name="p"/> of a straight wire from <paramref name="a"/> to <paramref name="b"/> carrying
        /// <paramref name="current"/> (A) from a to b. Within <paramref name="core"/> of its axis (its conductor's radius) the
        /// current enclosed is the part inside: the field falls to zero at the axis as d/core² (Ampère's law in a round conductor).
        /// </summary>
        public static Vec3 Segment(Vec3 a, Vec3 b, double current, Vec3 p, double core = 0)
        {
            var ab = b - a;
            double len = ab.Length;
            if (len < 1e-12 || current == 0) return Vec3.Zero;
            var u = ab / len;
            var pa = p - a;
            var foot = a + u * pa.Dot(u);
            var perp = p - foot;
            double d = perp.Length;
            if (d < 1e-9) return Vec3.Zero;   // on its axis: no field there, and a singular one in the wire itself
            var pb = p - b;
            double ra = pa.Length, rb = pb.Length;
            double s = u.Dot(pa) / ra - u.Dot(pb) / rb;   // cos θ₁ − cos θ₂ along the wire
            double inside = d < core ? d * d / (core * core) : 1;
            return u.Cross(perp / d) * (Mu0 * current / (4 * Math.PI * d) * s * inside);
        }

        /// <summary>
        /// The field (T) at <paramref name="p"/> of a finite solenoid: centre <paramref name="centre"/>, axis
        /// <paramref name="axis"/> (unit), radius <paramref name="radius"/>, half-length <paramref name="halfLength"/>, with
        /// <paramref name="sheet"/> ampere-turns a metre round it (n·I; a magnet's M = Br/μ0), circulating right-handed
        /// about the axis (its field inside along +axis).
        /// </summary>
        public static Vec3 Solenoid(Vec3 centre, Vec3 axis, double radius, double halfLength, double sheet, Vec3 p)
        {
            if (sheet == 0 || !(radius > 0) || !(halfLength > 0)) return Vec3.Zero;
            var d = p - centre;
            double z = d.Dot(axis);
            var radial = d - axis * z;
            double rho = radial.Length;
            var (br, bz) = SolenoidLocal(radius, halfLength, sheet, rho, z);
            var e = rho > 1e-12 ? radial / rho : Vec3.Zero;
            return axis * bz + e * br;
        }

        /// <summary>A finite solenoid's field in its own cylindrical frame: (B_ρ, B_z) at radius ρ, height z from its middle.</summary>
        public static (double Rho, double Z) SolenoidLocal(double a, double b, double sheet, double rho, double z)
        {
            double b0 = Mu0 * sheet / Math.PI;
            double zp = z + b, zm = z - b;
            double sp = Math.Sqrt(zp * zp + (rho + a) * (rho + a)), sm = Math.Sqrt(zm * zm + (rho + a) * (rho + a));
            double alphaP = a / sp, alphaM = a / sm, betaP = zp / sp, betaM = zm / sm;
            double gamma = (a - rho) / (a + rho);
            double kp = Math.Sqrt((zp * zp + (a - rho) * (a - rho)) / (zp * zp + (a + rho) * (a + rho)));
            double km = Math.Sqrt((zm * zm + (a - rho) * (a - rho)) / (zm * zm + (a + rho) * (a + rho)));
            double bRho = b0 * (alphaP * Cel(kp, 1, 1, -1) - alphaM * Cel(km, 1, 1, -1));
            double bZ = b0 * a / (a + rho) * (betaP * Cel(kp, gamma * gamma, 1, gamma) - betaM * Cel(km, gamma * gamma, 1, gamma));
            return (bRho, bZ);
        }

        /// <summary>
        /// Bulirsch's general complete elliptic integral cel(k_c, p, c, s) = ∫₀^{π/2} (c·cos²φ + s·sin²φ) /
        /// ((cos²φ + p·sin²φ)·√(cos²φ + k_c²·sin²φ)) dφ (Derby and Olbert's appendix).
        /// </summary>
        public static double Cel(double kc, double p, double c, double s)
        {
            if (kc == 0) return double.NaN;
            const double tolerance = 1e-12;
            double k = Math.Abs(kc), pp = p, cc = c, ss = s, em = 1, f, g, kk;
            if (p > 0)
            {
                pp = Math.Sqrt(p);
                ss = s / pp;
            }
            else
            {
                f = kc * kc;
                double q = 1 - f;
                g = 1 - pp;
                f -= pp;
                q *= ss - c * pp;
                pp = Math.Sqrt(f / g);
                cc = (c - ss) / g;
                ss = -q / (g * g * pp) + cc * pp;
            }

            f = cc;
            cc += ss / pp;
            g = k / pp;
            ss = 2 * (ss + f * g);
            pp = g + pp;
            g = em;
            em = k + em;
            kk = k;
            for (int it = 0; it < 60 && Math.Abs(g - k) > g * tolerance; it++)
            {
                k = 2 * Math.Sqrt(kk);
                kk = k * em;
                f = cc;
                cc += ss / pp;
                g = kk / pp;
                ss = 2 * (ss + f * g);
                pp = g + pp;
                g = em;
                em = k + em;
            }

            return Math.PI / 2 * (ss + cc * em) / (em * (em + pp));
        }

        /// <summary>
        /// The force (N) a field puts on a wire through <paramref name="points"/> carrying <paramref name="current"/> from the
        /// first point to the last: Σ I·dl × B at each piece's Gauss points (four a piece).
        /// </summary>
        public static Vec3 ForceOnWire(IReadOnlyList<Vec3> points, double current, Func<Vec3, Vec3> field)
        {
            var total = Vec3.Zero;
            for (int i = 0; i + 1 < points.Count; i++) total += ForceOnPiece(points[i], points[i + 1], current, field);
            return total;
        }

        internal static readonly double[] GaussX = { -0.8611363115940526, -0.3399810435848563, 0.3399810435848563, 0.8611363115940526 };
        internal static readonly double[] GaussW = { 0.3478548451374538, 0.6521451548625461, 0.6521451548625461, 0.3478548451374538 };

        /// <summary>
        /// I·(b − a) × B over one straight piece, split into <paramref name="parts"/> equal pieces each sampled at its four
        /// Gauss points (a source nearer than the piece is long needs the finer split).
        /// </summary>
        public static Vec3 ForceOnPiece(Vec3 a, Vec3 b, double current, Func<Vec3, Vec3> field, int parts)
        {
            if (parts <= 1) return ForceOnPiece(a, b, current, field);
            var sum = Vec3.Zero;
            var step = (b - a) / parts;
            for (int k = 0; k < parts; k++) sum += ForceOnPiece(a + step * k, a + step * (k + 1), current, field);
            return sum;
        }

        /// <summary>The least distance (m) between the straight pieces <paramref name="a0"/>–<paramref name="a1"/> and <paramref name="b0"/>–<paramref name="b1"/>.</summary>
        public static double DistanceBetweenPieces(Vec3 a0, Vec3 a1, Vec3 b0, Vec3 b1)
        {
            // the closest points' parameters on both (Ericson, Real-Time Collision Detection, 5.1.9), clamped to the pieces
            var d1 = a1 - a0;
            var d2 = b1 - b0;
            var r = a0 - b0;
            double a = d1.LengthSquared, e = d2.LengthSquared, f = d2.Dot(r);
            double s, t;
            if (a <= 1e-24 && e <= 1e-24) return r.Length;
            if (a <= 1e-24)
            {
                s = 0;
                t = Math.Max(0, Math.Min(1, f / e));
            }
            else
            {
                double c = d1.Dot(r);
                if (e <= 1e-24)
                {
                    t = 0;
                    s = Math.Max(0, Math.Min(1, -c / a));
                }
                else
                {
                    double b = d1.Dot(d2), denom = a * e - b * b;
                    s = denom > 1e-30 ? Math.Max(0, Math.Min(1, (b * f - c * e) / denom)) : 0;
                    t = (b * s + f) / e;
                    if (t < 0)
                    {
                        t = 0;
                        s = Math.Max(0, Math.Min(1, -c / a));
                    }
                    else if (t > 1)
                    {
                        t = 1;
                        s = Math.Max(0, Math.Min(1, (b - c) / a));
                    }
                }
            }

            return (a0 + d1 * s - (b0 + d2 * t)).Length;
        }

        /// <summary>The distance (m) from <paramref name="p"/> to the straight piece from <paramref name="a"/> to <paramref name="b"/>.</summary>
        public static double DistanceToPiece(Vec3 a, Vec3 b, Vec3 p)
        {
            var ab = b - a;
            double l2 = ab.LengthSquared;
            double t = l2 > 0 ? Math.Max(0, Math.Min(1, (p - a).Dot(ab) / l2)) : 0;
            return (p - (a + ab * t)).Length;
        }

        /// <summary>
        /// [dr-miknatis-kutup] The force (N) and the torque (N·m, about its centre) on a uniformly magnetised cylinder b in the
        /// field of another, a. Near (within <paramref name="near"/> of their larger size apart): b's magnetisation as its
        /// sheet current M = Br/μ0 round its side, in rings along its height, each ring's I·dl × B at points round the circle
        /// in a's exact field (<see cref="Solenoid"/>). Farther: the two as point dipoles
        /// m = M·V, within a percent from twelve sizes apart. Poles alike repel and unlike attract, a magnet across another's
        /// field turns to line up with it. The reaction on a is −F, and −τ − (c_b − c_a) × F about its own centre.
        /// <para>
        /// [miknatis-carpisma] The rings are the narrower magnet's (the wider one's points would pass over a small one), and as
        /// many as the gap between the two surfaces asks for (<paramref name="gap"/>, m; unknown: the most). Within 0.6 % of
        /// a fine reckoning from 10 µm apart, 0.01 % from a tenth of its radius on.
        /// </para>
        /// </summary>
        public static (Vec3 Force, Vec3 Torque) MagnetOnMagnet(Vec3 ca, Vec3 axisA, double radiusA, double halfA, double brA,
            Vec3 cb, Vec3 axisB, double radiusB, double halfB, double brB, double near = 12, double gap = 0)
        {
            var r = cb - ca;
            double d = r.Length, size = 2 * Math.Max(Math.Max(radiusA, halfA), Math.Max(radiusB, halfB));
            if (!(d > 0) || brA == 0 || brB == 0) return (Vec3.Zero, Vec3.Zero);
            if (d > near * size)
            {
                var ma = axisA * (brA / Mu0 * Math.PI * radiusA * radiusA * 2 * halfA);
                var mb = axisB * (brB / Mu0 * Math.PI * radiusB * radiusB * 2 * halfB);
                var e = r / d;
                double k = 3 * Mu0 / (4 * Math.PI * d * d * d * d), ea = ma.Dot(e), eb = mb.Dot(e);
                var force = (mb * ea + ma * eb + e * ma.Dot(mb) - e * (5 * ea * eb)) * k;
                var field = (e * (3 * ea) - ma) * (Mu0 / (4 * Math.PI * d * d * d));
                return (force, mb.Cross(field));
            }

            if (radiusB > radiusA * (1 + 1e-9))
            {
                var (fa, ta) = OnSheet(cb, axisB, radiusB, halfB, brB, ca, axisA, radiusA, halfA, brA, gap);
                return (-fa, r.Cross(fa) - ta);
            }

            return OnSheet(ca, axisA, radiusA, halfA, brA, cb, axisB, radiusB, halfB, brB, gap);
        }

        /// <summary>[miknatis-carpisma] The force and the torque on b's sheet current in a's field: Gauss points along its height, evenly round its circle.</summary>
        private static (Vec3 Force, Vec3 Torque) OnSheet(Vec3 ca, Vec3 axisA, double radiusA, double halfA, double brA,
            Vec3 cb, Vec3 axisB, double radiusB, double halfB, double brB, double gap)
        {
            double sheetA = brA / Mu0, sheetB = brB / Mu0, apart = gap / radiusB;
            // where the field's least feature is the gap wide, the points lie closer than it or it is slight
            int set = apart < 0.1 ? 2 : apart < 0.4 ? 1 : 0, around = set == 2 ? 64 : set == 1 ? 48 : 24;
            var (x, w) = Legendre[set];
            int bands = Math.Max(1, Math.Min(6, (int)Math.Ceiling(0.5 * halfB / radiusB)));   // a rod's height in pieces as long as it is wide, twice over
            // the points start towards a: a pair that is alike on both sides gets a force that is
            var u = ca - cb;
            u -= axisB * u.Dot(axisB);
            if (u.Length < 1e-9 * radiusB) u = axisB.Cross(Math.Abs(axisB.X) < 0.9 ? new Vec3(1, 0, 0) : new Vec3(0, 1, 0));
            u = u / u.Length;
            var v = axisB.Cross(u);
            var f = Vec3.Zero;
            var t = Vec3.Zero;
            double band = halfB / bands, piece = 2 * Math.PI * radiusB / around;
            for (int k = 0; k < around; k++)
            {
                double at = 2 * Math.PI * (k + 0.5) / around, c = Math.Cos(at), s = Math.Sin(at);
                Vec3 side = (u * c + v * s) * radiusB, along = v * c - u * s;
                for (int i = 0; i < bands; i++)
                    for (int g = 0; g < x.Length; g++)
                    {
                        var arm = side + axisB * (-halfB + band * (2 * i + 1 + x[g]));
                        var df = along.Cross(Solenoid(ca, axisA, radiusA, halfA, sheetA, cb + arm)) * (sheetB * band * w[g] * piece);
                        f += df;
                        t += arm.Cross(df);
                    }
            }

            return (f, t);
        }

        /// <summary>[miknatis-carpisma] Gauss–Legendre points and weights on −1…1: 8, 12 and 16 of them.</summary>
        private static readonly (double[] X, double[] W)[] Legendre = { LegendrePoints(8), LegendrePoints(12), LegendrePoints(16) };

        private static readonly (double[] X, double[] W) Legendre4 = LegendrePoints(4);

        /// <summary>Gauss's places along a length from −1 to 1 and their weights: 4 or 8 of them.</summary>
        internal static (double[] X, double[] W) Gauss(int points) => points <= 4 ? Legendre4 : Legendre[0];

        private static (double[], double[]) LegendrePoints(int n)
        {
            var x = new double[n];
            var w = new double[n];
            for (int i = 0; i < n; i++)
            {
                double z = Math.Cos(Math.PI * (i + 0.75) / (n + 0.5)), slope = 1;
                for (int it = 0; it < 50; it++)
                {
                    double p = 1, before = 0;
                    for (int j = 0; j < n; j++)
                    {
                        double last = before;
                        before = p;
                        p = ((2 * j + 1) * z * before - j * last) / (j + 1);
                    }

                    slope = n * (z * p - before) / (z * z - 1);
                    double step = p / slope;
                    z -= step;
                    if (Math.Abs(step) < 1e-15) break;
                }

                x[i] = z;
                w[i] = 2 / ((1 - z * z) * slope * slope);
            }

            return (x, w);
        }

        /// <summary>I·(b − a) × B over one straight piece, B sampled at its four Gauss points.</summary>
        public static Vec3 ForceOnPiece(Vec3 a, Vec3 b, double current, Func<Vec3, Vec3> field)
        {
            var dl = b - a;
            var mid = (a + b) * 0.5;
            var sum = Vec3.Zero;
            for (int g = 0; g < 4; g++) sum += field(mid + dl * (0.5 * GaussX[g])) * (0.5 * GaussW[g]);
            return dl.Cross(sum) * current;
        }
    }
}
