using System;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [isil-temas] The heat two pressed surfaces pass, per area (W/m²K), as the rough-surface models give it. Through the
    /// touching asperities, plastic contact (Mikic; Yovanovich's correlation): h_c = 1.25·k_s·(m/σ)·(P/H_c)^0.95; elastic
    /// contact (Mikic, for polymers): h_c = 1.54·k_s·(m/σ)·(√2·P/(E'·m))^0.94. Here k_s = 2k₁k₂/(k₁ + k₂), σ = √(σ₁² + σ₂²)
    /// the surfaces' combined RMS roughness, m = √(m₁² + m₂²) their asperity slopes (Antonetti's m = 0.125·(σ/µm)^0.402
    /// when unknown), H_c the softer surface's microhardness (Tabor's H ≈ 3·σ_y), E' = 1/((1 − ν₁²)/E₁ + (1 − ν₂²)/E₂).
    /// Through the gas in the gaps (Yovanovich): h_g = k_g/(Y + M), Y = 1.185·σ·(−ln(3.132·P/H_c))^0.547 the mean plane
    /// separation, M the gas's rarefaction parameter (air at 1 atm: 0.37 µm). In a vacuum only h_c is left.
    /// </summary>
    public static class ContactConductance
    {
        /// <summary>Air's conductivity at room temperature (W/m·K) and its rarefaction parameter at 1 atm (m).</summary>
        public const double AirConductivity = 0.026, AirRarefaction = 0.37e-6;

        /// <summary>Antonetti's asperity slope for an RMS roughness (m).</summary>
        public static double Slope(double sigma) => 0.125 * Math.Pow(sigma * 1e6, 0.402);

        /// <summary>
        /// Contact conductance (W/m²K) of two surfaces pressed at <paramref name="pressure"/> (Pa): conductivities (W/m·K),
        /// RMS roughnesses (m), the softer surface's microhardness (Pa), moduli and Poisson ratios, and whether the gaps hold air.
        /// </summary>
        public static (double Solid, double Gas) Of(double k1, double k2, double sigma1, double sigma2, double hardness, double e1, double nu1, double e2, double nu2,
            double pressure, bool air = true, bool elastic = false)
        {
            double ks = 2 * k1 * k2 / (k1 + k2);
            double sigma = Math.Sqrt(sigma1 * sigma1 + sigma2 * sigma2);
            double m = Math.Sqrt(Math.Pow(Slope(sigma1), 2) + Math.Pow(Slope(sigma2), 2));
            double p = Math.Max(0, pressure), solid;
            if (elastic)
            {
                double eStar = 1 / ((1 - nu1 * nu1) / e1 + (1 - nu2 * nu2) / e2);
                solid = 1.54 * ks * (m / sigma) * Math.Pow(Math.Sqrt(2) * p / (eStar * m), 0.94);
            }
            else solid = 1.25 * ks * (m / sigma) * Math.Pow(p / hardness, 0.95);

            double gas = 0;
            if (air)
            {
                double ratio = Math.Min(0.3, Math.Max(1e-9, 3.132 * p / hardness));
                double y = 1.185 * sigma * Math.Pow(-Math.Log(ratio), 0.547);
                gas = AirConductivity / (y + AirRarefaction);
            }

            return (solid, gas);
        }

        /// <summary>
        /// [isil-temas] ISO 2768-2's general flatness tolerance, class K, for a feature's nominal length (m): 0.05 mm to 10 mm,
        /// 0.1 to 30, 0.2 to 100, 0.4 to 300, 0.6 to 1000, 0.8 to 3000.
        /// </summary>
        public static double FlatnessK(double length)
        {
            double mm = length * 1000;
            double t = mm <= 10 ? 0.05 : mm <= 30 ? 0.1 : mm <= 100 ? 0.2 : mm <= 300 ? 0.4 : mm <= 1000 ? 0.6 : 0.8;
            return t * 1e-3;
        }

        /// <summary>
        /// [isil-temas] Two flat parts pressed together by a force (N) over an apparent area (m²), each surface out of flat by
        /// its flatness δ (taken as a spherical crown over the area's radius b: R = b²/(2δ), the two crowns together half of
        /// it) and rough by σ: the crowns touch over Hertz's macro-contact radius a = (3F·R/(4E'))^⅓ (at most b); inside it the
        /// asperities pass h_c at the mean pressure F/(πa²) (Mikic–Yovanovich, plastic) and the air between them h_g; the heat then spreads out of the
        /// spot through each part, Yovanovich's constriction ψ/(2·k_s·a), ψ = (1 − a/b)^1.5; outside it the air across the
        /// crowns' mean gap δ/2 (plus its rarefaction length) carries k_air·(A − πa²)/(δ/2 + M). Returns the conductance
        /// through the contact spot and through the air (W/K) and a/b.
        /// </summary>
        public static (double Contact, double Air, double SpotShare) Flat(double k1, double k2, double e1, double nu1, double e2, double nu2, double hardness,
            double force, double area, double flatness, double sigma, bool air = true)
        {
            double b = Math.Sqrt(Math.Max(1e-12, area) / Math.PI), ks = 2 * k1 * k2 / (k1 + k2);
            double eStar = 1 / ((1 - nu1 * nu1) / e1 + (1 - nu2 * nu2) / e2);
            double radius = b * b / (2 * Math.Max(1e-9, flatness)) / 2;
            double a = Math.Min(b, Math.Cbrt(3 * Math.Max(0, force) * radius / (4 * eStar)));
            if (!(a > 0)) return (0, air ? AirConductivity * area / (flatness / 2 + AirRarefaction) : 0, 0);
            double spot = Math.PI * a * a;
            var h = Of(k1, k2, sigma, sigma, hardness, e1, nu1, e2, nu2, force / spot, air: air);
            double rMicro = 1 / (Math.Max(1e-12, h.Solid + h.Gas) * spot), rMacro = Math.Pow(1 - a / b, 1.5) / (2 * ks * a);
            double gAir = air ? AirConductivity * Math.Max(0, area - spot) / (flatness / 2 + AirRarefaction) : 0;
            return (1 / (rMicro + rMacro), gAir, a / b);
        }

        /// <summary>[isil-temas] A machined surface's RMS roughness: Ra 1.6 µm (N7), σ ≈ 1.25·Ra for a Gaussian surface.</summary>
        public const double MachinedSigma = 1.25 * 1.6e-6;
    }
}
