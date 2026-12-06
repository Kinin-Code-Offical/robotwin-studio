using System;

namespace RobotTwin.CoreSim.Aero
{
    /// <summary>
    /// [pervane-kavitasyon] The Wageningen B-screw series in open water: thrust and torque coefficients
    /// K_T = T/(ρn²D⁴) and K_Q = Q/(ρn²D⁵) as Oosterveld and van Oossanen's (1975) regression of 120 measured propellers
    /// gives them at Rn = 2·10⁶, Σ C·J^s·(P/D)^t·(A_E/A_0)^u·Z^v with 39 terms for K_T and 47 for K_Q (the coefficients as
    /// Bernitsas, Ray and Kinley reprint them, Univ. of Michigan report 237, 1981, Table 1); the open-water efficiency
    /// η₀ = J·K_T/(2π·K_Q). Valid for 2 to 7 blades, A_E/A_0 0.30 to 1.05, P/D 0.5 to 1.4.
    /// Cavitation: the cavitation number at 0.7 R, σ = (p₀ + ρgh − p_v)/(½ρ·(V_A² + (0.7πnD)²)), against the blade's
    /// suction peak (−Cp_min ≈ σ at inception); and Keller's least expanded area ratio for a propeller free of harmful
    /// cavitation, A_E/A_0 = (1.3 + 0.3·Z)·T/((p₀ + ρgh − p_v)·D²) + k (k 0 to 0.1 for a fast single-screw ship, 0.2 for
    /// one with a poor wake).
    /// </summary>
    public static class WageningenB
    {
        // C, s (J), t (P/D), u (AE/A0), v (Z)
        private static readonly double[,] Kt =
        {
            { 0.00880496, 0, 0, 0, 0 }, { -0.204554, 1, 0, 0, 0 }, { 0.166351, 0, 1, 0, 0 }, { 0.158114, 0, 2, 0, 0 },
            { -0.147581, 2, 0, 1, 0 }, { -0.481497, 1, 1, 1, 0 }, { 0.415437, 0, 2, 1, 0 }, { 0.0144043, 0, 0, 0, 1 },
            { -0.0530054, 2, 0, 0, 1 }, { 0.0143481, 0, 1, 0, 1 }, { 0.0606826, 1, 1, 0, 1 }, { -0.0125894, 0, 0, 1, 1 },
            { 0.0109689, 1, 0, 1, 1 }, { -0.133698, 0, 3, 0, 0 }, { 0.00638407, 0, 6, 0, 0 }, { -0.00132718, 2, 6, 0, 0 },
            { 0.168496, 3, 0, 1, 0 }, { -0.0507214, 0, 0, 2, 0 }, { 0.0854559, 2, 0, 2, 0 }, { -0.0504475, 3, 0, 2, 0 },
            { 0.010465, 1, 6, 2, 0 }, { -0.00648272, 2, 6, 2, 0 }, { -0.00841728, 0, 3, 0, 1 }, { 0.0168424, 1, 3, 0, 1 },
            { -0.00102296, 3, 3, 0, 1 }, { -0.0317791, 0, 3, 1, 1 }, { 0.018604, 1, 0, 2, 1 }, { -0.00410798, 0, 2, 2, 1 },
            { -0.000606848, 0, 0, 0, 2 }, { -0.0049819, 1, 0, 0, 2 }, { 0.0025983, 2, 0, 0, 2 }, { -0.000560528, 3, 0, 0, 2 },
            { -0.00163652, 1, 2, 0, 2 }, { -0.000328787, 1, 6, 0, 2 }, { 0.000116502, 2, 6, 0, 2 }, { 0.000690904, 0, 0, 1, 2 },
            { 0.00421749, 0, 3, 1, 2 }, { 0.0000565229, 3, 6, 1, 2 }, { -0.00146564, 0, 3, 2, 2 }
        };

        private static readonly double[,] Kq =
        {
            { 0.00379368, 0, 0, 0, 0 }, { 0.00886523, 2, 0, 0, 0 }, { -0.032241, 1, 1, 0, 0 }, { 0.00344778, 0, 2, 0, 0 },
            { -0.0408811, 0, 1, 1, 0 }, { -0.108009, 1, 1, 1, 0 }, { -0.0885381, 2, 1, 1, 0 }, { 0.188561, 0, 2, 1, 0 },
            { -0.00370871, 1, 0, 0, 1 }, { 0.00513696, 0, 1, 0, 1 }, { 0.0209449, 1, 1, 0, 1 }, { 0.00474319, 2, 1, 0, 1 },
            { -0.00723408, 2, 0, 1, 1 }, { 0.00438388, 1, 1, 1, 1 }, { -0.0269403, 0, 2, 1, 1 }, { 0.0558082, 3, 0, 1, 0 },
            { 0.0161886, 0, 3, 1, 0 }, { 0.00318086, 1, 3, 1, 0 }, { 0.015896, 0, 0, 2, 0 }, { 0.0471729, 1, 0, 2, 0 },
            { 0.0196283, 3, 0, 2, 0 }, { -0.0502782, 0, 1, 2, 0 }, { -0.030055, 3, 1, 2, 0 }, { 0.0417122, 2, 2, 2, 0 },
            { -0.0397722, 0, 3, 2, 0 }, { -0.00350024, 0, 6, 2, 0 }, { -0.0106854, 3, 0, 0, 1 }, { 0.00110903, 3, 3, 0, 1 },
            { -0.000313912, 0, 6, 0, 1 }, { 0.0035985, 3, 0, 1, 1 }, { -0.00142121, 0, 6, 1, 1 }, { -0.00383637, 1, 0, 2, 1 },
            { 0.0126803, 0, 2, 2, 1 }, { -0.00318278, 2, 3, 2, 1 }, { 0.00334268, 0, 6, 2, 1 }, { -0.00183491, 1, 1, 0, 2 },
            { 0.000112451, 3, 2, 0, 2 }, { -0.0000297228, 3, 6, 0, 2 }, { 0.000269551, 1, 0, 1, 2 }, { 0.00083265, 2, 0, 1, 2 },
            { 0.00155334, 0, 2, 1, 2 }, { 0.000302683, 0, 6, 1, 2 }, { -0.0001843, 0, 0, 2, 2 }, { -0.000425399, 0, 3, 2, 2 },
            { 0.0000869243, 3, 3, 2, 2 }, { -0.0004659, 0, 6, 2, 2 }, { 0.0000554194, 1, 6, 2, 2 }
        };

        public static int ThrustTerms => Kt.GetLength(0);

        public static int TorqueTerms => Kq.GetLength(0);

        private static double Sum(double[,] c, double j, double pd, double ae, double z)
        {
            double sum = 0;
            for (int k = 0; k < c.GetLength(0); k++)
                sum += c[k, 0] * Math.Pow(j, c[k, 1]) * Math.Pow(pd, c[k, 2]) * Math.Pow(ae, c[k, 3]) * Math.Pow(z, c[k, 4]);
            return sum;
        }

        /// <summary>K_T at advance coefficient J, pitch ratio P/D, expanded area ratio A_E/A_0 and Z blades.</summary>
        public static double ThrustCoefficient(double j, double pitchRatio, double areaRatio, int blades) => Sum(Kt, j, pitchRatio, areaRatio, blades);

        public static double TorqueCoefficient(double j, double pitchRatio, double areaRatio, int blades) => Sum(Kq, j, pitchRatio, areaRatio, blades);

        /// <summary>η₀ = J·K_T/(2π·K_Q); NaN where the torque vanishes.</summary>
        public static double Efficiency(double j, double pitchRatio, double areaRatio, int blades)
        {
            double kq = TorqueCoefficient(j, pitchRatio, areaRatio, blades);
            return Math.Abs(kq) > 1e-12 ? j * ThrustCoefficient(j, pitchRatio, areaRatio, blades) / (2 * Math.PI * kq) : double.NaN;
        }

        /// <summary>The cavitation number at 0.7 R: (p₀ + ρgh − p_v) over the dynamic pressure of the blade section's inflow there.</summary>
        public static double CavitationNumber(double ambientPressure, double depth, double vapourPressure, double density, double advanceSpeed, double revsPerSecond, double diameter)
        {
            double v2 = advanceSpeed * advanceSpeed + Math.Pow(0.7 * Math.PI * revsPerSecond * diameter, 2);
            return (ambientPressure + density * 9.81 * depth - vapourPressure) / (0.5 * density * Math.Max(1e-12, v2));
        }

        /// <summary>
        /// Carmichael's correlation (as MIT 2.611's notes give it): the share of the blades' back cavitating (%) at blade
        /// loading τ_c = T/(A_P·½ρV_R²) and cavitation number σ at 0.7 R, (τ_c + 0.3064 − 0.523·σ^0.2)/(0.0305·σ^0.2 − 0.0174);
        /// valid to about 25 %, 0 when free of cavitation.
        /// </summary>
        public static double CarmichaelPercent(double bladeLoading, double sigma)
        {
            double s02 = Math.Pow(Math.Max(0, sigma), 0.2), den = 0.0305 * s02 - 0.0174;
            return den > 0 ? Math.Max(0, (bladeLoading + 0.3064 - 0.523 * s02) / den) : 100;
        }

        /// <summary>A screw's projected blade area over its developed (≈ expanded) area, Taylor's 1.067 − 0.229·P/D.</summary>
        public static double ProjectedShare(double pitchRatio) => 1.067 - 0.229 * pitchRatio;

        /// <summary>Keller's least expanded area ratio for a propeller of Z blades and diameter D giving thrust T at depth h.</summary>
        public static double KellerAreaRatio(int blades, double thrust, double ambientPressure, double depth, double vapourPressure, double density, double diameter, double k = 0.2) =>
            (1.3 + 0.3 * blades) * thrust / ((ambientPressure + density * 9.81 * depth - vapourPressure) * diameter * diameter) + k;
    }
}
