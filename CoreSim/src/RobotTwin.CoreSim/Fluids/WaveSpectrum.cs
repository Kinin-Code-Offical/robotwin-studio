using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Fluids
{
    /// <summary>
    /// [dalga-spektrum] An irregular sea's energy over frequency, S(ω) (m²·s), from its significant wave height Hs and its
    /// peak period Tp. Pierson–Moskowitz, a fully developed sea: S(ω) = (5/16)·Hs²·ωp⁴·ω⁻⁵·exp(−(5/4)(ωp/ω)⁴). JONSWAP, a
    /// growing one: the same times γ^exp(−(ω − ωp)²/(2σ²ωp²)) (σ 0.07 below the peak, 0.09 above), scaled by
    /// 1 − 0.287·ln γ so its area stays Hs²/16 (DNV-RP-C205, 3.5.5). γ = 1 is Pierson–Moskowitz; 3.3 the North Sea mean.
    /// </summary>
    public static class WaveSpectrum
    {
        /// <summary>Pierson–Moskowitz S(ω) (m²·s) for <paramref name="hs"/> (m) and <paramref name="tp"/> (s), ω in rad/s.</summary>
        public static double PiersonMoskowitz(double omega, double hs, double tp)
        {
            if (!(omega > 0) || !(tp > 0)) return 0;
            double wp = 2 * Math.PI / tp, r = wp / omega;
            return 5.0 / 16 * hs * hs * Math.Pow(wp, 4) * Math.Pow(omega, -5) * Math.Exp(-1.25 * r * r * r * r);
        }

        /// <summary>JONSWAP S(ω) (m²·s) with peak enhancement <paramref name="gamma"/>.</summary>
        public static double Jonswap(double omega, double hs, double tp, double gamma = 3.3)
        {
            if (!(omega > 0) || !(tp > 0)) return 0;
            gamma = Math.Max(1, gamma);
            double wp = 2 * Math.PI / tp, sigma = omega <= wp ? 0.07 : 0.09;
            double peak = Math.Exp(-(omega - wp) * (omega - wp) / (2 * sigma * sigma * wp * wp));
            return (1 - 0.287 * Math.Log(gamma)) * PiersonMoskowitz(omega, hs, tp) * Math.Pow(gamma, peak);
        }

        /// <summary>The wave number k (rad/m) of frequency ω in water of depth d: ω² = g·k·tanh(k·d), by Newton's method.</summary>
        public static double WaveNumber(double omega, double depth, double g = 9.81)
        {
            double k = omega * omega / g;   // deep water
            if (!(depth > 0)) return k;
            for (int i = 0; i < 40; i++)
            {
                double t = Math.Tanh(k * depth), f = g * k * t - omega * omega;
                double df = g * t + g * k * depth * (1 - t * t);
                double next = k - f / df;
                if (!(next > 0)) next = k / 2;
                if (Math.Abs(next - k) < 1e-12 * k) return next;
                k = next;
            }

            return k;
        }

        /// <summary>
        /// The sea as <paramref name="count"/> waves: the spectrum from 0.5·ωp to 4·ωp in equal bands, each wave at a frequency
        /// drawn within its band (so the sea never repeats), its amplitude √(2·S(ω)·Δω) and a phase drawn at random, both from
        /// <paramref name="seed"/> (the same seed, the same sea).
        /// </summary>
        public static List<WaveComponent> Components(Func<double, double> spectrum, double tp, int count, double depth, double directionDeg, int seed, double g = 9.81)
        {
            var list = new List<WaveComponent>();
            if (!(tp > 0) || count < 1) return list;
            double wp = 2 * Math.PI / tp, lo = 0.5 * wp, hi = 4 * wp, dw = (hi - lo) / count;
            var rng = new Random(seed);
            for (int i = 0; i < count; i++)
            {
                double w = lo + (i + rng.NextDouble()) * dw;
                double a = Math.Sqrt(2 * spectrum(w) * dw);
                list.Add(new WaveComponent(a, w, WaveNumber(w, depth, g), directionDeg * Math.PI / 180, 2 * Math.PI * rng.NextDouble()));
            }

            return list;
        }
    }

    /// <summary>[dalga-spektrum] One wave of an irregular sea: amplitude (m), frequency (rad/s), wave number (rad/m), direction (rad) and phase (rad).</summary>
    public readonly struct WaveComponent
    {
        public WaveComponent(double amplitude, double omega, double k, double direction, double phase)
        {
            Amplitude = amplitude;
            Omega = omega;
            K = k;
            Direction = direction;
            Phase = phase;
            Cos = Math.Cos(direction);
            Sin = Math.Sin(direction);
        }

        public double Amplitude { get; }
        public double Omega { get; }
        public double K { get; }
        public double Direction { get; }
        public double Phase { get; }
        public double Cos { get; }
        public double Sin { get; }
    }
}
