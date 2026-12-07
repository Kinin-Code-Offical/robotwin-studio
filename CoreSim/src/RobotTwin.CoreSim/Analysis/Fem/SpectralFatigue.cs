using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [yorulma-omur] Fatigue of a random vibration from its power spectral density, for what shakes faster than the frames
    /// sample (a motor's imbalance, a propeller's blade pass): Dirlik's (1985) empirical density of rainflow amplitudes from
    /// the spectrum's moments m0, m1, m2, m4, and the narrow-band (Rayleigh) one beside it. With an S-N line
    /// N = C·S_a^(−k) the damage per second is closed form: ν_p/C·m0^(k/2)·[D1·Q^k·Γ(1+k) + √2^k·Γ(1+k/2)·(D2·|R|^k + D3)]
    /// (Dirlik), ν0⁺/C·(√(2·m0))^k·Γ(1+k/2) (Rayleigh). A recorded stress gives its spectrum by Welch's method.
    /// </summary>
    public static class SpectralFatigue
    {
        /// <summary>The spectral moments mₙ = ∫ fⁿ·G(f) df of a one-sided density G (unit²/Hz) at frequencies f (Hz), by trapezoids.</summary>
        public static (double M0, double M1, double M2, double M4) Moments(IReadOnlyList<double> f, IReadOnlyList<double> g)
        {
            double m0 = 0, m1 = 0, m2 = 0, m4 = 0;
            for (int i = 1; i < f.Count; i++)
            {
                double df = f[i] - f[i - 1];
                double Part(int n) => 0.5 * df * (Math.Pow(f[i - 1], n) * g[i - 1] + Math.Pow(f[i], n) * g[i]);
                m0 += Part(0);
                m1 += Part(1);
                m2 += Part(2);
                m4 += Part(4);
            }

            return (m0, m1, m2, m4);
        }

        /// <summary>Dirlik's damage per second for N = c·Sa^(−k) (Sa the rainflow amplitude).</summary>
        public static double DirlikDamageRate(IReadOnlyList<double> f, IReadOnlyList<double> g, double k, double c)
        {
            var (m0, m1, m2, m4) = Moments(f, g);
            return DirlikFromMoments(m0, m1, m2, m4, k, c);
        }

        /// <summary>[yorulma-omur] Dirlik's damage per second from the density's moments m₀, m₁, m₂, m₄.</summary>
        public static double DirlikFromMoments(double m0, double m1, double m2, double m4, double k, double c)
        {
            if (!(m0 > 0) || !(m2 > 0) || !(m4 > 0)) return 0;
            double xm = m1 / m0 * Math.Sqrt(m2 / m4), gamma = m2 / Math.Sqrt(m0 * m4);
            double d1 = 2 * (xm - gamma * gamma) / (1 + gamma * gamma);
            double r = (gamma - xm - d1 * d1) / (1 - gamma - d1 + d1 * d1);
            double d2 = (1 - gamma - d1 + d1 * d1) / (1 - r);
            double d3 = 1 - d1 - d2;
            double q = 1.25 * (gamma - d3 - d2 * r) / d1;
            double peaks = Math.Sqrt(m4 / m2);
            double moment = d1 * Math.Pow(q, k) * Gamma(1 + k) + Math.Pow(Math.Sqrt(2), k) * Gamma(1 + k / 2) * (d2 * Math.Pow(Math.Abs(r), k) + d3);
            return peaks / c * Math.Pow(m0, k / 2) * moment;
        }

        /// <summary>The narrow-band (Rayleigh) damage per second: every up-crossing a cycle, its amplitude Rayleigh-distributed.</summary>
        public static double RayleighDamageRate(IReadOnlyList<double> f, IReadOnlyList<double> g, double k, double c)
        {
            var (m0, _, m2, _) = Moments(f, g);
            if (!(m0 > 0)) return 0;
            return Math.Sqrt(m2 / m0) / c * Math.Pow(Math.Sqrt(2 * m0), k) * Gamma(1 + k / 2);
        }

        /// <summary>
        /// A material's S-N line as N = c·Sa^(−k) (Sa a fully reversed amplitude, Pa): the analyses' line through 10³ cycles at
        /// 0.9·UTS and 10⁷ at the fatigue strength, or a measured Basquin fit σa = σ'f·(2N)^b.
        /// </summary>
        public static (double K, double C) SnLine(StructuralMaterial m)
        {
            if (m.BasquinCoefficient > 0 && m.BasquinExponent < 0)
            {
                double kb = -1 / m.BasquinExponent;
                return (kb, 0.5 * Math.Pow(m.BasquinCoefficient, kb));
            }

            double sUlt = 0.9 * m.Ultimate, sE = m.FatigueStrength;
            double k = 4 / Math.Log10(sUlt / sE);
            return (k, 1e3 * Math.Pow(sUlt, k));
        }

        /// <summary>
        /// Welch's estimate of a signal's one-sided power spectral density (unit²/Hz): Hann windowed segments of
        /// <paramref name="segment"/> samples overlapping by half, their periodograms averaged; the mean taken out.
        /// </summary>
        public static (double[] F, double[] G) Welch(IReadOnlyList<double> x, double dt, int segment = 1024)
        {
            int n = Math.Min(segment, x.Count);
            if (n < 8) return (Array.Empty<double>(), Array.Empty<double>());
            n = 1 << (int)Math.Floor(Math.Log(n, 2));
            double mean = x.Average();
            var w = Enumerable.Range(0, n).Select(i => 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / n)).ToArray();
            double u = w.Sum(v => v * v);
            var g = new double[n / 2 + 1];
            int count = 0;
            var re = new double[n];
            var im = new double[n];
            for (int start = 0; start + n <= x.Count; start += n / 2)
            {
                for (int i = 0; i < n; i++)
                {
                    re[i] = (x[start + i] - mean) * w[i];
                    im[i] = 0;
                }

                Fft(re, im);
                for (int i = 0; i <= n / 2; i++)
                {
                    double p = (re[i] * re[i] + im[i] * im[i]) * dt / u;
                    g[i] += i == 0 || i == n / 2 ? p : 2 * p;
                }

                count++;
            }

            for (int i = 0; i < g.Length; i++) g[i] /= Math.Max(1, count);
            return (Enumerable.Range(0, n / 2 + 1).Select(i => i / (n * dt)).ToArray(), g);
        }

        /// <summary>The damage per second a recorded stress (Pa, every <paramref name="dt"/> s) does to a material, by Dirlik from its Welch spectrum.</summary>
        public static double DamageRate(StructuralMaterial m, IReadOnlyList<double> stress, double dt, int segment = 1024)
        {
            var (f, g) = Welch(stress, dt, segment);
            var (k, c) = SnLine(m);
            return DirlikDamageRate(f, g, k, c);
        }

        /// <summary>
        /// A Gaussian signal of a one-sided density G(f) (interpolated): <paramref name="n"/> samples (a power of two) every
        /// <paramref name="dt"/> s, each frequency bin a cosine of amplitude √(2·G·Δf) at a random phase (one inverse FFT).
        /// </summary>
        public static double[] Synthesize(IReadOnlyList<double> f, IReadOnlyList<double> g, double dt, int n, int seed)
        {
            var random = new Random(seed);
            double df = 1 / (n * dt);
            var re = new double[n];
            var im = new double[n];
            for (int k = 1; k < n / 2; k++)
            {
                double fk = k * df, gk = 0;
                if (fk >= f[0] && fk <= f[f.Count - 1])
                {
                    int i = 1;
                    while (i < f.Count - 1 && f[i] < fk) i++;
                    double t = (fk - f[i - 1]) / (f[i] - f[i - 1]);
                    gk = g[i - 1] + t * (g[i] - g[i - 1]);
                }

                double a = Math.Sqrt(2 * Math.Max(0, gk) * df), phase = 2 * Math.PI * random.NextDouble();
                re[k] = a * Math.Cos(phase);
                im[k] = -a * Math.Sin(phase);   // conjugated: the forward FFT of conj(C) is the inverse's conjugate times n
            }

            Fft(re, im);
            return re;
        }

        /// <summary>Γ(x) for x &gt; 0 (Lanczos, g = 7, nine terms): 15 digits.</summary>
        public static double Gamma(double x)
        {
            if (x < 0.5) return Math.PI / (Math.Sin(Math.PI * x) * Gamma(1 - x));
            double[] p =
            {
                0.99999999999980993, 676.5203681218851, -1259.1392167224028, 771.32342877765313, -176.61502916214059,
                12.507343278686905, -0.13857109526572012, 9.9843695780195716e-6, 1.5056327351493116e-7
            };
            x -= 1;
            double a = p[0], t = x + 7.5;
            for (int i = 1; i < 9; i++) a += p[i] / (x + i);
            return Math.Sqrt(2 * Math.PI) * Math.Pow(t, x + 0.5) * Math.Exp(-t) * a;
        }

        /// <summary>An in-place radix-2 FFT (n a power of two).</summary>
        private static void Fft(double[] re, double[] im)
        {
            int n = re.Length;
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j)
                {
                    (re[i], re[j]) = (re[j], re[i]);
                    (im[i], im[j]) = (im[j], im[i]);
                }
            }

            for (int len = 2; len <= n; len <<= 1)
            {
                double ang = -2 * Math.PI / len;
                double wr = Math.Cos(ang), wi = Math.Sin(ang);
                for (int i = 0; i < n; i += len)
                {
                    double cr = 1, ci = 0;
                    for (int j = 0; j < len / 2; j++)
                    {
                        int a = i + j, b = i + j + len / 2;
                        double tr = re[b] * cr - im[b] * ci, ti = re[b] * ci + im[b] * cr;
                        re[b] = re[a] - tr;
                        im[b] = im[a] - ti;
                        re[a] += tr;
                        im[a] += ti;
                        double ncr = cr * wr - ci * wi;
                        ci = cr * wi + ci * wr;
                        cr = ncr;
                    }
                }
            }
        }
    }

    /// <summary>
    /// [yorulma-omur] A leadless solder joint's thermal cycling life by Engelmaier's model (IPC-SM-785, IPC-D-279): the joint's
    /// cyclic shear strain Δγ = F·L_D·Δα·ΔT/h (L_D the distance from the part's neutral point to the joint, Δα the part's and
    /// board's expansion mismatch, h the joint's height, F an empirical factor 0.7–1.5, 1 for leadless chip carriers), and the
    /// cycles to failure N_f = ½·(Δγ/(2ε'_f))^(1/c), ε'_f = 0.325 the fatigue ductility of eutectic tin–lead and
    /// c = −0.442 − 6·10⁻⁴·T_sj + 1.74·10⁻²·ln(1 + f) its exponent, T_sj the cycle's mean joint temperature (°C) and f the
    /// cycles a day (at most 1000). An absolute life for the mean of a population (50 % failed), without a per-package test.
    /// </summary>
    public static class SolderLife
    {
        public const double FatigueDuctility = 0.325;

        public static double Exponent(double meanC, double cyclesPerDay) => -0.442 - 6e-4 * meanC + 1.74e-2 * Math.Log(1 + Math.Min(1000, Math.Max(1, cyclesPerDay)));

        public static double ShearStrain(double distanceM, double alphaMismatch, double deltaT, double heightM, double factor = 1) =>
            factor * distanceM * Math.Abs(alphaMismatch) * Math.Abs(deltaT) / heightM;

        public static double CyclesToFailure(double shearStrain, double meanC, double cyclesPerDay) =>
            shearStrain <= 0 ? double.PositiveInfinity : 0.5 * Math.Pow(shearStrain / (2 * FatigueDuctility), 1 / Exponent(meanC, cyclesPerDay));
    }
}
