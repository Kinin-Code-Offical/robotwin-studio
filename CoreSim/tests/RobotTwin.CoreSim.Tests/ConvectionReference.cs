using System;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [convection] Still air's convection coefficient by Churchill and Chu's correlation over a body of diameter (or middle
    /// side) d: Nu = {0.6 + 0.387·Ra^⅙/[1 + (0.559/Pr)^(9/16)]^(8/27)}², the air's properties at the film temperature. The
    /// published formula, for the tests' expected values.
    /// </summary>
    internal static class ConvectionReference
    {
        /// <summary>
        /// A cube's Nusselt number on its side in air that stands still, 4π·0.6607·a over its six faces: its electrostatic
        /// capacitance, 0.6607·4πε₀·a. Churchill and Chu's 0.36 is an endless cylinder's.
        /// </summary>
        public const double CubeAtRest = 4 * Math.PI * 0.6607 / 6;

        public static double StillAir(double d, double surfaceC, double airC, double humidity = 0, double rest = 0.36)
        {
            double tf = (surfaceC + airC) / 2;
            double rho = Sdk.Atmosphere.Density(tf, 101325, humidity);
            double k = 0.0241 + 7.6e-5 * tf;
            double nu = Sdk.Atmosphere.Viscosity(tf) / rho, alpha = k / (rho * 1006), pr = nu / alpha;
            double ra = 9.81 * Math.Abs(surfaceC - airC) / (tf + 273.15) * d * d * d / (nu * alpha);
            double root = 0.6 + 0.387 * Math.Pow(ra, 1.0 / 6) / Math.Pow(1 + Math.Pow(0.559 / pr, 9.0 / 16), 8.0 / 27);
            return Math.Max(2, (root * root - 0.36 + rest) * k / d);
        }
    }
}
