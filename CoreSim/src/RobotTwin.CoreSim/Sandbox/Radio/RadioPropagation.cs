using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox.Radio
{
    /// <summary>Radio technologies carried by the <see cref="RadioMedium"/>.</summary>
    public enum RadioTech
    {
        /// <summary>Bluetooth Low Energy (advertising, scanning, GATT notifications), 1 Mbit/s GFSK.</summary>
        Ble,

        /// <summary>802.11b/g/n 2.4 GHz (station / access point, UDP and stream traffic).</summary>
        WiFi,

        /// <summary>Bluetooth Classic BR/EDR (HID game controllers such as DualSense / DualShock 4).</summary>
        Bluetooth,

        /// <summary>38 kHz modulated infrared (TV remotes): line of sight only, handled by <see cref="IrChannel"/>.</summary>
        Infrared
    }

    /// <summary>[e-radyo-engel] The shape an obstacle shadows the radios with.</summary>
    public enum RadioObstacleShape
    {
        Box,

        /// <summary>A cylinder about its own Z: radius <c>HalfSize.X</c>, half height <c>HalfSize.Z</c>.</summary>
        Cylinder,

        /// <summary>A ball of radius <c>HalfSize.X</c>.</summary>
        Sphere
    }

    /// <summary>
    /// An attenuating body between radios: a world obstacle or a mechanical body. The box
    /// is axis aligned in its own frame, turned by <see cref="Turn"/> (a yaw about Z for a box
    /// standing on the floor; [shared] any turn for a body the physics has tipped or tumbling).
    /// [e-radyo-engel] It shadows with its own <see cref="Shape"/>: <see cref="RadioPropagation"/> diffracts the waves round it.
    /// </summary>
    public readonly struct RadioObstacle
    {
        public RadioObstacle(Vec3 center, Vec3 halfSize, double yawRad, double lossDb, bool opaqueToInfrared = true, string name = "", RadioObstacleShape shape = RadioObstacleShape.Box)
            : this(center, halfSize, Quat.FromYaw(yawRad), lossDb, opaqueToInfrared, name, shape)
        {
        }

        /// <summary>[shared] A box turned every way (a body's orientation).</summary>
        public RadioObstacle(Vec3 center, Vec3 halfSize, Quat turn, double lossDb, bool opaqueToInfrared = true, string name = "", RadioObstacleShape shape = RadioObstacleShape.Box)
        {
            Center = center;
            HalfSize = halfSize;
            Turn = turn.Normalized();
            LossDb = lossDb;
            OpaqueToInfrared = opaqueToInfrared;
            Name = name;
            Shape = shape;
        }

        public RadioObstacleShape Shape { get; }

        /// <summary>The same obstacle moved and turned.</summary>
        public RadioObstacle Moved(Vec3 center, Quat turn) => new RadioObstacle(center, HalfSize, turn, LossDb, OpaqueToInfrared, Name, Shape);

        /// <summary>[e-radyo-engel] How far the shape reaches from its centre along a unit direction (its support).</summary>
        public double Support(Vec3 u)
        {
            switch (Shape)
            {
                case RadioObstacleShape.Sphere:
                    return HalfSize.X;
                case RadioObstacleShape.Cylinder:
                {
                    double c = Math.Abs(u.Dot(Turn.Rotate(Vec3.UnitZ)));
                    return c * HalfSize.Z + HalfSize.X * Math.Sqrt(Math.Max(0, 1 - c * c));
                }

                default:
                    return Math.Abs(u.Dot(Turn.Rotate(Vec3.UnitX))) * HalfSize.X + Math.Abs(u.Dot(Turn.Rotate(Vec3.UnitY))) * HalfSize.Y
                        + Math.Abs(u.Dot(Turn.Rotate(Vec3.UnitZ))) * HalfSize.Z;
            }
        }

        /// <summary>Distance from a point to the obstacle's box (0 inside).</summary>
        public double DistanceTo(Vec3 p)
        {
            var l = ToLocal(p);
            double dx = Math.Max(0, Math.Abs(l.X) - HalfSize.X), dy = Math.Max(0, Math.Abs(l.Y) - HalfSize.Y), dz = Math.Max(0, Math.Abs(l.Z) - HalfSize.Z);
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        public Vec3 Center { get; }
        public Vec3 HalfSize { get; }

        /// <summary>The box's frame.</summary>
        public Quat Turn { get; }

        /// <summary>Its turn about Z (rad).</summary>
        public double YawRad => Math.Atan2(2 * (Turn.W * Turn.Z + Turn.X * Turn.Y), 1 - 2 * (Turn.Y * Turn.Y + Turn.Z * Turn.Z));

        /// <summary>Loss of the waves that pass through the body itself (2.4 GHz); round its edges they are diffracted.</summary>
        public double LossDb { get; }

        public bool OpaqueToInfrared { get; }
        public string Name { get; }

        private Vec3 ToLocal(Vec3 p) => Turn.InverseRotate(p - Center);

        public bool Contains(Vec3 p)
        {
            var l = ToLocal(p);
            return Math.Abs(l.X) <= HalfSize.X && Math.Abs(l.Y) <= HalfSize.Y && Math.Abs(l.Z) <= HalfSize.Z;
        }

        /// <summary>True when the segment a→b passes through the box (slab test in the box frame). A segment that starts or ends inside does not count.</summary>
        public bool Blocks(Vec3 a, Vec3 b)
        {
            if (Contains(a) || Contains(b)) return false;
            var la = ToLocal(a);
            var lb = ToLocal(b);
            var d = lb - la;
            double t0 = 0, t1 = 1;
            if (!Slab(la.X, d.X, HalfSize.X, ref t0, ref t1)) return false;
            if (!Slab(la.Y, d.Y, HalfSize.Y, ref t0, ref t1)) return false;
            if (!Slab(la.Z, d.Z, HalfSize.Z, ref t0, ref t1)) return false;
            return t1 >= t0;
        }

        private static bool Slab(double origin, double dir, double half, ref double t0, ref double t1)
        {
            if (Math.Abs(dir) < 1e-12) return origin >= -half && origin <= half;
            double ta = (-half - origin) / dir, tb = (half - origin) / dir;
            if (ta > tb) (ta, tb) = (tb, ta);
            t0 = Math.Max(t0, ta);
            t1 = Math.Min(t1, tb);
            return t1 >= t0;
        }
    }

    /// <summary>
    /// 2.4 GHz propagation: free-space loss up to a reference distance, log-distance beyond
    /// it (exponent ≈ 2 open space, 2.7 home, 3 office, 3.5 cluttered), plus the shadow of each
    /// obstacle near the direct ray and slow log-normal shadow fading that is a deterministic
    /// function of the link, the seed and time (identical runs give identical RSSI traces).
    /// [e-radyo-engel] An obstacle's shadow is Fresnel–Kirchhoff diffraction by its outline seen from the ray: the part of the
    /// first Fresnel zones it covers is lost but for what passes through the body itself; the waves bend round its edges
    /// (a single edge follows ITU-R P.526's knife edge), and a part small beside the wavelength takes little.
    /// </summary>
    public sealed class RadioPropagation
    {
        public const double SpeedOfLight = 299_792_458.0;

        public double FrequencyHz { get; set; } = 2.44e9;

        /// <summary>Distance up to which free-space loss applies (m).</summary>
        public double ReferenceDistance { get; set; } = 1.0;

        public double PathLossExponent { get; set; } = 3.0;

        /// <summary>Standard deviation of the log-normal shadowing (dB); 0 = no fading.</summary>
        public double ShadowingSigmaDb { get; set; } = 4.0;

        /// <summary>Time over which the fading decorrelates (s).</summary>
        public double FadingCorrelationTime { get; set; } = 0.35;

        public ulong Seed { get; set; } = 0x52574E4F49534531UL;

        /// <summary>Boxes that attenuate the direct ray (world obstacles, bodies).</summary>
        public List<RadioObstacle> Obstacles { get; } = new List<RadioObstacle>();

        /// <summary>Arena walls: a ray that leaves the arena through them loses this much (dB).</summary>
        public double PerimeterWallLossDb { get; set; } = 10.0;

        /// <summary>[e-radyo-engel] The floor's height: an obstacle standing on it lets no waves under it.</summary>
        public double GroundZ { get; set; } = 0;

        public bool HasGround { get; set; } = true;

        public double ArenaHalfWidth { get; set; } = double.PositiveInfinity;
        public double ArenaHalfDepth { get; set; } = double.PositiveInfinity;

        /// <summary>Effective noise floor of a receiver for the technology, including the processing gain of the modulation (dBm).</summary>
        public static double NoiseFloorDbm(RadioTech tech) => tech switch
        {
            RadioTech.Ble => -106.0,         // 1 Mbit/s GFSK: sensitivity ≈ −95 dBm (30.8 % PER, 37 byte PDU)
            RadioTech.WiFi => -107.0,        // 1 Mbit/s DSSS with spreading gain: sensitivity ≈ −98 dBm
            RadioTech.Bluetooth => -102.0,   // BR 1 Mbit/s: 0.1 % BER at ≈ −90 dBm
            _ => -100.0
        };

        /// <summary>Received level below which a receiver cannot even detect the preamble (dBm).</summary>
        public static double SensitivityDbm(RadioTech tech) => NoiseFloorDbm(tech) + 9.0;

        public static double FreeSpaceLossDb(double distance, double frequency) =>
            20.0 * Math.Log10(4.0 * Math.PI * Math.Max(1e-3, distance) * frequency / SpeedOfLight);

        /// <summary>Median path loss at a distance (dB).</summary>
        public double PathLossDb(double distance)
        {
            double d = Math.Max(0.01, distance);
            double d0 = Math.Max(0.01, ReferenceDistance);
            if (d <= d0) return FreeSpaceLossDb(d, FrequencyHz);
            return FreeSpaceLossDb(d0, FrequencyHz) + 10.0 * PathLossExponent * Math.Log10(d / d0);
        }

        /// <summary>Loss of the obstacles near the direct ray a→b (dB); <paramref name="crossed"/> counts those it passes through.</summary>
        public double ObstacleLossDb(Vec3 a, Vec3 b, out int crossed)
        {
            crossed = 0;
            double loss = 0;
            foreach (var o in Obstacles)
            {
                double l = ShadowDb(o, a, b, out bool through);
                loss += l;
                if (through) crossed++;
            }

            bool insideA = Math.Abs(a.X) <= ArenaHalfWidth && Math.Abs(a.Y) <= ArenaHalfDepth;
            bool insideB = Math.Abs(b.X) <= ArenaHalfWidth && Math.Abs(b.Y) <= ArenaHalfDepth;
            if (insideA != insideB)
            {
                loss += PerimeterWallLossDb;
                crossed++;
            }

            return loss;
        }

        /// <summary>
        /// [e-radyo-engel] One obstacle's shadow on the ray a→b (dB). Its outline seen along the ray, as a rectangle at the point of
        /// the ray nearest it (to the floor when it stands there), is a screen in Fresnel–Kirchhoff diffraction: by Babinet the
        /// field is 1 − (1 − τ)·A, A the field the rectangle alone would let through and τ the body's own transmission. Next to an
        /// end (within half a wavelength) the near field is not diffraction: there the body only counts when the ray passes it.
        /// </summary>
        public double ShadowDb(RadioObstacle o, Vec3 a, Vec3 b, out bool through)
        {
            through = false;
            if (o.Contains(a) || o.Contains(b)) return 0;
            var ray = b - a;
            double len = ray.Length;
            if (len < 1e-6) return 0;
            var dir = ray / len;
            double lambda = SpeedOfLight / FrequencyHz;
            double tau = Math.Pow(10, -Math.Max(0, o.LossDb) / 20);
            if (o.DistanceTo(a) < lambda / 2 || o.DistanceTo(b) < lambda / 2)
            {
                through = o.Blocks(a, b);
                return through ? o.LossDb : 0;
            }

            double t = Math.Max(1e-3 * len, Math.Min(len * (1 - 1e-3), (o.Center - a).Dot(dir)));
            double d1 = t, d2 = len - t;
            var ev = Vec3.UnitZ - dir * dir.Z;
            if (ev.Length < 1e-6) ev = Vec3.UnitX - dir * dir.X;
            ev = ev.Normalized();
            var eh = dir.Cross(ev);
            var c = o.Center - (a + dir * t);
            double ch = c.Dot(eh), cv = c.Dot(ev), sh = o.Support(eh), sv = o.Support(ev);
            if (o.Shape == RadioObstacleShape.Sphere)
            {
                sh *= Math.Sqrt(Math.PI) / 2;   // the disc as the square of its area
                sv *= Math.Sqrt(Math.PI) / 2;
            }

            double k = Math.Sqrt(2 * (d1 + d2) / (lambda * d1 * d2));
            double h1 = (ch - sh) * k, h2 = (ch + sh) * k, v1 = (cv - sv) * k, v2 = (cv + sv) * k;
            bool standing = HasGround && o.Center.Z - o.Support(Vec3.UnitZ) <= GroundZ + 0.005;
            if (standing) v1 = double.NegativeInfinity;   // nothing passes under it
            through = h1 < 0 && h2 > 0 && v1 < 0 && v2 > 0;
            double gh = Math.Max(0, Math.Max(h1, -h2)), gv = Math.Max(0, Math.Max(v1, -v2));
            double gap = Math.Sqrt(gh * gh + gv * gv);
            if (gap >= 8) return 0;   // far outside the first Fresnel zones
            double window = gap <= 6 ? 1 : (8 - gap) / 2;
            var (ar, ai) = Fresnel.Span(h1, h2);
            var (br, bi) = Fresnel.Span(v1, v2);
            // A = (j/2)·(ar − j·ai)·(br − j·bi)
            double pr = ar * br - ai * bi, pi = -(ar * bi + ai * br);
            double aRe = -pi / 2, aIm = pr / 2;
            double s = (1 - tau) * window;
            double eRe = 1 - s * aRe, eIm = -s * aIm;
            double mag = Math.Sqrt(eRe * eRe + eIm * eIm);
            return Math.Max(0, -20 * Math.Log10(Math.Max(1e-12, mag)));
        }

        /// <summary>ITU-R P.526 knife-edge diffraction loss J(ν) (dB), 0 for ν ≤ −0.78.</summary>
        public static double KnifeEdgeDb(double nu) =>
            nu <= -0.78 ? 0 : 6.9 + 20 * Math.Log10(Math.Sqrt((nu - 0.1) * (nu - 0.1) + 1) + nu - 0.1);

        /// <summary>Shadow fading of a link at a time (dB): Gaussian, σ = <see cref="ShadowingSigmaDb"/>, smooth in time, symmetric in the two ends.</summary>
        public double FadingDb(string endA, string endB, double time)
        {
            if (ShadowingSigmaDb <= 0) return 0;
            ulong key = string.CompareOrdinal(endA, endB) <= 0
                ? RadioRandom.Hash(endA + "\u0001" + endB)
                : RadioRandom.Hash(endB + "\u0001" + endA);
            double tau = Math.Max(1e-3, FadingCorrelationTime);
            double u = Math.Max(0.0, time) / tau;
            long k = (long)Math.Floor(u);
            double f = u - k;
            double g0 = RadioRandom.Gaussian(Seed, key, (ulong)k);
            double g1 = RadioRandom.Gaussian(Seed, key, (ulong)(k + 1));
            // Smoothstep interpolation keeps the variance close to σ² between knots.
            double w = f * f * (3 - 2 * f);
            double g = (g0 * (1 - w) + g1 * w) / Math.Sqrt((1 - w) * (1 - w) + w * w);
            return ShadowingSigmaDb * g;
        }

        /// <summary>Median received power (no fading) in dBm.</summary>
        public double MeanRssiDbm(double txPowerDbm, double txGainDbi, double rxGainDbi, Vec3 tx, Vec3 rx) =>
            txPowerDbm + txGainDbi + rxGainDbi - PathLossDb((rx - tx).Length) - ObstacleLossDb(tx, rx, out _);

        /// <summary>Instantaneous received power (dBm) including shadow fading.</summary>
        public double RssiDbm(double txPowerDbm, double txGainDbi, double rxGainDbi, Vec3 tx, Vec3 rx, string txId, string rxId, double time) =>
            MeanRssiDbm(txPowerDbm, txGainDbi, rxGainDbi, tx, rx) + FadingDb(txId, rxId, time);

        /// <summary>Bit error rate of non-coherent binary FSK at an Eb/N0 (dB): ½·exp(−Eb/N0 / 2).</summary>
        public static double FskBitErrorRate(double ebN0Db)
        {
            double lin = Math.Pow(10.0, ebN0Db / 10.0);
            return Math.Min(0.5, 0.5 * Math.Exp(-lin / 2.0));
        }

        /// <summary>Probability that a packet of <paramref name="bits"/> bits is lost at a received level (dBm).</summary>
        public static double PacketErrorRate(RadioTech tech, double rssiDbm, int bits)
        {
            if (rssiDbm < SensitivityDbm(tech) - 6.0) return 1.0;
            double snr = rssiDbm - NoiseFloorDbm(tech);
            double ber = FskBitErrorRate(snr);
            double per = 1.0 - Math.Pow(1.0 - ber, Math.Max(1, bits));
            return Math.Max(0.0, Math.Min(1.0, per));
        }
    }

    /// <summary>[e-radyo-engel] Fresnel integrals C(x) = ∫₀ˣ cos(πt²/2) dt and S(x) = ∫₀ˣ sin(πt²/2) dt.</summary>
    public static class Fresnel
    {
        public static (double C, double S) Integrals(double x)
        {
            if (double.IsPositiveInfinity(x)) return (0.5, 0.5);
            if (double.IsNegativeInfinity(x)) return (-0.5, -0.5);
            double ax = Math.Abs(x), c, s;
            if (ax <= 3)
            {
                // power series in z = πx²/2: C = x·Σ (−1)ⁿ z²ⁿ/((2n)!(4n+1)), S = x·Σ (−1)ⁿ z²ⁿ⁺¹/((2n+1)!(4n+3))
                double z = Math.PI * ax * ax / 2, p = 1;
                c = 0;
                s = 0;
                for (int i = 0; i < 200; i++)
                {
                    double term = p / (2 * i + 1) * ((i & 2) == 0 ? 1 : -1);
                    if ((i & 1) == 0) c += term;
                    else s += term;
                    p *= z / (i + 1);
                    if (p < 1e-18 && i > z) break;
                }

                c *= ax;
                s *= ax;
            }
            else
            {
                double w = Math.PI * ax * ax, w2 = 1 / (w * w);
                double f = (1 - 3 * w2 + 105 * w2 * w2 - 10395 * w2 * w2 * w2) / (Math.PI * ax);
                double g = (1 - 15 * w2 + 945 * w2 * w2 - 135135 * w2 * w2 * w2) / (Math.PI * Math.PI * ax * ax * ax);
                double z = w / 2, sn = Math.Sin(z), cs = Math.Cos(z);
                c = 0.5 + f * sn - g * cs;
                s = 0.5 - f * cs - g * sn;
            }

            return x < 0 ? (-c, -s) : (c, s);
        }

        /// <summary>(C(b) − C(a), S(b) − S(a)).</summary>
        public static (double C, double S) Span(double a, double b)
        {
            var (ca, sa) = Integrals(a);
            var (cb, sb) = Integrals(b);
            return (cb - ca, sb - sa);
        }
    }

    /// <summary>Deterministic hash-based random numbers (SplitMix64 / FNV-1a): reproducible noise without shared generator state.</summary>
    public static class RadioRandom
    {
        public static ulong Mix(ulong x)
        {
            x += 0x9E3779B97F4A7C15UL;
            x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
            x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
            return x ^ (x >> 31);
        }

        public static ulong Hash(string text)
        {
            ulong h = 0xCBF29CE484222325UL;
            foreach (char c in text)
            {
                h ^= c;
                h *= 0x100000001B3UL;
            }

            return Mix(h);
        }

        /// <summary>Uniform in [0, 1) from (seed, a, b).</summary>
        public static double Uniform(ulong seed, ulong a, ulong b)
        {
            ulong x = Mix(seed ^ Mix(a ^ Mix(b + 0x632BE59BD9B4E019UL)));
            return (x >> 11) * (1.0 / 9007199254740992.0);
        }

        /// <summary>Standard normal from (seed, a, b) (Box–Muller).</summary>
        public static double Gaussian(ulong seed, ulong a, ulong b)
        {
            double u1 = Math.Max(1e-12, Uniform(seed, a, b * 2 + 1));
            double u2 = Uniform(seed ^ 0x5DEECE66DUL, a, b * 2 + 2);
            return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
        }
    }
}
