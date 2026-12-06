using System;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [kirilma-mekanigi] Linear elastic fracture mechanics: the mode I stress intensity K_I = Y·σ·√(πa) of the handbook's
    /// cracks (Tada, Paris and Irwin, The Stress Analysis of Cracks Handbook), the energy release rate G = K²/E' (E' = E in
    /// plane stress, E/(1 − ν²) in plane strain; J = G for a linear elastic body), the onset of fracture at K_IC, and fatigue
    /// crack growth by Paris's law da/dN = C·ΔK^m integrated from an initial to a final crack.
    /// </summary>
    public static class Fracture
    {
        /// <summary>A single edge crack a deep in a strip of width b under tension (Tada's fit, within 0.5 % to a/b = 0.6).</summary>
        public static double EdgeCrackFactor(double a, double width)
        {
            double r = a / width;
            return 1.12 - 0.231 * r + 10.55 * r * r - 21.72 * r * r * r + 30.39 * r * r * r * r;
        }

        /// <summary>A centre crack 2a long in a plate of width W under tension (Feddersen's secant correction, within 0.3 % to 2a/W = 0.7).</summary>
        public static double CentreCrackFactor(double a, double width) => Math.Sqrt(1 / Math.Cos(Math.PI * a / width));

        /// <summary>An edge crack in a half-plane: 1.12 (the free surface's correction).</summary>
        public const double SurfaceCrackFactor = 1.1215;

        /// <summary>K_I (Pa·√m) of a crack of depth or half-length a (m) under σ (Pa) with geometry factor Y.</summary>
        public static double StressIntensity(double factor, double stress, double a) => factor * stress * Math.Sqrt(Math.PI * a);

        /// <summary>A penny-shaped crack of radius a inside a body: K_I = 2σ·√(a/π).</summary>
        public static double PennyCrack(double stress, double a) => 2 * stress * Math.Sqrt(a / Math.PI);

        /// <summary>The energy release rate (J/m²): K²/E', plane strain dividing E by 1 − ν².</summary>
        public static double EnergyRelease(double k, double modulus, double poisson, bool planeStrain) =>
            k * k / (planeStrain ? modulus / (1 - poisson * poisson) : modulus);

        /// <summary>The crack depth (m) at which it fractures under σ: K_I = K_IC, solved for a.</summary>
        public static double CriticalCrack(Func<double, double> factor, double stress, double toughness, double upTo)
        {
            double lo = 1e-9, hi = upTo;
            if (StressIntensity(factor(hi), stress, hi) < toughness) return double.PositiveInfinity;
            for (int k = 0; k < 200; k++)
            {
                double mid = 0.5 * (lo + hi);
                if (StressIntensity(factor(mid), stress, mid) < toughness) lo = mid;
                else hi = mid;
            }

            return 0.5 * (lo + hi);
        }

        /// <summary>
        /// The cycles a crack takes to grow from a0 to a1 (m) under a stress range Δσ (Pa) by Paris's law, C in m/cycle per
        /// (Pa·√m)^m: ∫ da / (C·(Y(a)·Δσ·√(πa))^m), Simpson over the logarithm of a.
        /// </summary>
        public static double ParisCycles(Func<double, double> factor, double stressRange, double a0, double a1, double c, double m, int intervals = 2000)
        {
            if (intervals % 2 == 1) intervals++;
            double l0 = Math.Log(a0), l1 = Math.Log(a1), h = (l1 - l0) / intervals, sum = 0;
            double F(double l)
            {
                double a = Math.Exp(l);
                return a / (c * Math.Pow(StressIntensity(factor(a), stressRange, a), m));   // da = a·d(ln a)
            }

            for (int k = 0; k <= intervals; k++) sum += (k == 0 || k == intervals ? 1 : k % 2 == 1 ? 4 : 2) * F(l0 + k * h);
            return sum * h / 3;
        }

        /// <summary>Paris's cycles for a constant geometry factor, its closed form (m ≠ 2).</summary>
        public static double ParisCyclesConstant(double factor, double stressRange, double a0, double a1, double c, double m) =>
            (Math.Pow(a1, 1 - m / 2) - Math.Pow(a0, 1 - m / 2)) / (c * Math.Pow(factor * stressRange * Math.Sqrt(Math.PI), m) * (1 - m / 2));
    }
}
