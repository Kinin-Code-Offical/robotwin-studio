using System;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>The kind of a microcontroller's clock source, which sets how its frequency follows temperature.</summary>
    public enum ClockSource
    {
        /// <summary>An ideal clock (no drift).</summary>
        Ideal,

        /// <summary>A ceramic resonator (an Arduino Uno's 16 MHz): Murata CSTCE, ±0.2 % over −20…80 °C.</summary>
        CeramicResonator,

        /// <summary>An AT-cut quartz crystal (a Nano's 16 MHz HC-49): Bechmann's cubic, within ±10 ppm over −20…70 °C.</summary>
        AtCutCrystal,

        /// <summary>A 32.768 kHz tuning-fork crystal (a real-time clock's): the parabola −0.034 ppm/K² about 25 °C.</summary>
        TuningFork
    }

    /// <summary>
    /// [isi-etken] What temperature does to electrical parts, from their manufacturers' curves:
    /// an LED's light (Broadcom's Moonstone AlInGaP and InGaN curves, AV02-0129EN figures 8 and 17: red falls as
    /// e^(−ΔT/107 K), amber e^(−ΔT/62 K), green e^(−ΔT/650 K), blue flat), a ceramic capacitor's value by its EIA class
    /// (C0G flat; X7R, X5R within ±15 % over their ranges, Y5V +22/−82 %), an aluminium electrolytic's value and its ESR in
    /// the cold (the usual low-temperature ratio Z(−25 °C)/Z(20 °C) ≤ 4, Z(−40 °C)/Z(20 °C) ≤ 8), a clock's frequency by
    /// its source, and a liquid-crystal display's response (its viscosity, Arrhenius, about 0.4 eV).
    /// </summary>
    public static class TemperatureEffects
    {
        /// <summary>An LED's light relative to 25 °C at its junction temperature, for its material's characteristic temperature T0 (K; infinite: flat).</summary>
        public static double LedLight(double tempC, double t0) => double.IsInfinity(t0) || !(t0 > 0) ? 1 : Math.Exp(-(tempC - 25) / t0);

        /// <summary>An LED's characteristic temperature (K) by its colour; by its forward voltage when it has none (below 2.6 V: AlInGaP red).</summary>
        public static double LedT0(string? color, double forwardVoltage) => (color ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "red" or "kırmızı" => 107,
            "orange" or "turuncu" or "yellow" or "sarı" or "amber" => 62,
            "green" or "yeşil" => 650,
            "blue" or "mavi" or "white" or "beyaz" or "warm" or "uv" => double.PositiveInfinity,
            "ir" => 107,
            _ => forwardVoltage < 2.6 ? 107 : 650
        };

        /// <summary>An LED's forward voltage drift (V/K): AlInGaP −1.8 mV/K, InGaN −2.0 mV/K (the same datasheet, figures 7 and 16).</summary>
        public static double LedVfTempco(double forwardVoltage) => forwardVoltage < 2.6 ? -1.8e-3 : -2.0e-3;

        private static double Table(double[] t, double[] v, double x)
        {
            if (x <= t[0]) return v[0];
            for (int i = 1; i < t.Length; i++)
                if (x <= t[i])
                    return v[i - 1] + (v[i] - v[i - 1]) * (x - t[i - 1]) / (t[i] - t[i - 1]);
            return v[v.Length - 1];
        }

        private static readonly double[] X7rT = { -55, -25, 0, 25, 50, 85, 125 }, X7rC = { -0.09, -0.04, -0.01, 0, 0.01, -0.02, -0.12 };
        private static readonly double[] X5rT = { -55, -25, 0, 25, 50, 85 }, X5rC = { -0.11, -0.05, -0.015, 0, 0.005, -0.09 };
        private static readonly double[] Y5vT = { -30, 0, 25, 50, 85 }, Y5vC = { -0.75, -0.40, 0, -0.35, -0.78 };
        private static readonly double[] Z5uT = { 10, 25, 50, 85 }, Z5uC = { -0.30, 0, -0.25, -0.50 };
        private static readonly double[] AlT = { -40, -25, 0, 25, 85, 105 }, AlC = { -0.18, -0.10, -0.03, 0, 0.05, 0.06 };
        private static readonly double[] AlEsr = { 7.5, 3.6, 1.6, 1, 0.55, 0.5 };

        /// <summary>A capacitor's value relative to 25 °C by its dielectric ("C0G", "X7R", "X5R", "Y5V", "Z5U", "electrolytic"; else flat).</summary>
        public static double CapacitanceFactor(string? dielectric, double tempC) => 1 + (dielectric ?? string.Empty).Trim().ToUpperInvariant() switch
        {
            "X7R" => Table(X7rT, X7rC, tempC),
            "X5R" => Table(X5rT, X5rC, tempC),
            "Y5V" => Table(Y5vT, Y5vC, tempC),
            "Z5U" => Table(Z5uT, Z5uC, tempC),
            "ELECTROLYTIC" => Table(AlT, AlC, tempC),
            "C0G" or "NP0" => 30e-6 * (tempC - 25) * 0,   // ±30 ppm/K: flat for the circuit
            _ => 0
        };

        /// <summary>An aluminium electrolytic's ESR relative to 25 °C (1 for other dielectrics).</summary>
        public static double EsrFactor(string? dielectric, double tempC) =>
            string.Equals((dielectric ?? string.Empty).Trim(), "electrolytic", StringComparison.OrdinalIgnoreCase) ? Table(AlT, AlEsr, tempC) : 1;

        /// <summary>A clock's frequency error (fraction) at <paramref name="tempC"/> by its source.</summary>
        public static double ClockError(ClockSource source, double tempC)
        {
            double x = tempC - 25;
            switch (source)
            {
                case ClockSource.CeramicResonator:
                    // its datasheet's ±0.2 % over −20…80 °C taken as a straight slope through 25 °C: −36 ppm/K
                    return -36e-6 * x;
                case ClockSource.AtCutCrystal:
                    // Bechmann: a1·x + a3·x³ about its inflection (26 °C), a3 = 1.0·10⁻⁴ ppm/K³, a cut giving a1 = −0.3 ppm/K
                    double u = tempC - 26;
                    return (-0.3 * u + 1.0e-4 * u * u * u) * 1e-6;
                case ClockSource.TuningFork:
                    return -0.034e-6 * x * x;
                default:
                    return 0;
            }
        }

        /// <summary>A liquid-crystal display's response time relative to 25 °C: its viscosity's Arrhenius rise in the cold, 0.4 eV.</summary>
        public static double LcdResponseFactor(double tempC)
        {
            double t = Math.Max(-60, tempC) + 273.15;
            return Math.Exp(0.4 / 8.617e-5 * (1 / t - 1 / 298.15));
        }
    }
}
