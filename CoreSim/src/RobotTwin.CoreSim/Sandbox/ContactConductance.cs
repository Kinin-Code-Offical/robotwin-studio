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
    }
}
