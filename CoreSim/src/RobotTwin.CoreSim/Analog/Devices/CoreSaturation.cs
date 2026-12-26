using System;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// [bobin-doyma] How a ferrite drum core gives way: its inductance by its current, over what it has without current, x being the
    /// current over the knee's. 1/(1+x⁶) and the 9 % that is left deep in saturation go through the 10, 20 and 30 % points of the
    /// makers' tables and a measured inductor's 70 % (docs/gelistirici/tasarim/bobin-doymasi.md). Flux and energy are its integrals.
    /// </summary>
    internal static class CoreSaturation
    {
        /// <summary>The share of its inductance that is left deep in saturation.</summary>
        public const double Left = 0.09;

        private const double Root3 = 1.7320508075688772;

        /// <summary>The knee's current over the rated one, at which a tenth of the inductance is gone.</summary>
        public static readonly double KneeOverRated = Math.Pow((1 - Left) / (0.9 - Left) - 1, -1.0 / 6);

        /// <summary>dλ/di over L₀.</summary>
        public static double Share(double x)
        {
            double three = x * x * x;
            return Left + (1 - Left) / (1 + three * three);
        }

        /// <summary>λ over L₀ times the knee's current.</summary>
        public static double Flux(double x) => Left * x + (1 - Left) * Sixth(x);

        /// <summary>∫ i dλ over L₀ times the knee's current squared.</summary>
        public static double Energy(double x)
        {
            double y = x * x;
            double core = y < 0.01
                ? y * (0.5 - y * y * y / 8)
                : 0.5 * (Math.Log((y + 1) * (y + 1) / (y * y - y + 1)) / 6 + (Math.Atan((2 * y - 1) / Root3) + Math.PI / 6) / Root3);
            return 0.5 * Left * y + (1 - Left) * core;
        }

        /// <summary>∫ dx / (1 + x⁶) from nought.</summary>
        private static double Sixth(double x)
        {
            double square = x * x;
            if (square < 0.01)
            {
                double six = square * square * square;
                return x * (1 - six * (1.0 / 7 - six / 13));   // the closed form is a difference of near equals here
            }

            return Math.Atan(x) / 3 + (Math.Atan(2 * x - Root3) + Math.Atan(2 * x + Root3)) / 6
                   + Root3 / 12 * Math.Log((square + Root3 * x + 1) / (square - Root3 * x + 1));
        }
    }
}
