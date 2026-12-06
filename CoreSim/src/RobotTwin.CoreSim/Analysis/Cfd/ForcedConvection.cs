using System;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Cfd
{
    /// <summary>
    /// [cht] Forced convection off a whole part by the published correlations, for a part the flow grid cannot resolve: a
    /// cylinder in cross flow by Churchill and Bernstein (1977), a sphere by Whitaker (1972), a plate along the flow by Churchill
    /// and Ozoe's laminar average (1973) and the mixed laminar–turbulent average past Re 5·10⁵, a bluff block as a cylinder of
    /// its width across the flow (as the world's own convection takes it).
    /// </summary>
    public static class ForcedConvection
    {
        /// <summary>Churchill–Bernstein: Nu_D = 0.3 + 0.62·Re^½·Pr^⅓/[1 + (0.4/Pr)^⅔]^¼·[1 + (Re/282000)^⅝]^⅘.</summary>
        public static double Cylinder(double re, double pr) =>
            re <= 0 ? 0 : 0.3 + 0.62 * Math.Sqrt(re) * Math.Cbrt(pr) / Math.Pow(1 + Math.Pow(0.4 / pr, 2.0 / 3), 0.25) * Math.Pow(1 + Math.Pow(re / 282000, 5.0 / 8), 0.8);

        /// <summary>Whitaker: Nu_D = 2 + (0.4·Re^½ + 0.06·Re^⅔)·Pr^0.4 (the viscosity ratio 1).</summary>
        public static double Sphere(double re, double pr) =>
            2 + (0.4 * Math.Sqrt(Math.Max(re, 0)) + 0.06 * Math.Pow(Math.Max(re, 0), 2.0 / 3)) * Math.Pow(pr, 0.4);

        /// <summary>
        /// A plate's average over its length: Churchill and Ozoe's laminar Nu_L = 0.6774·Re^½·Pr^⅓/[1 + (0.0468/Pr)^⅔]^¼, and past
        /// Re 5·10⁵ the mixed layer's (0.037·Re^0.8 − 871)·Pr^⅓.
        /// </summary>
        public static double Plate(double re, double pr)
        {
            if (re <= 0) return 0;
            double laminar = 0.6774 * Math.Sqrt(re) * Math.Cbrt(pr) / Math.Pow(1 + Math.Pow(0.0468 / pr, 2.0 / 3), 0.25);
            return re < 5e5 ? laminar : Math.Max(laminar, (0.037 * Math.Pow(re, 0.8) - 871) * Math.Cbrt(pr));
        }

        /// <summary>
        /// A part's h (W/m²K) in air coming at it with <paramref name="approach"/> (m/s, relative to it): its shape ("cylinder"
        /// round its own z, "sphere", else a block), its half extents in its own frame, turned by <paramref name="turn"/>; ν, k and
        /// Pr the air's. A cylinder takes the larger of its cross flow (the part of the air across its axis, over its diameter) and
        /// its length as a plate (the part along it); a block thinner than a third of its middle side is a plate along the flow,
        /// else a cylinder its middle side across. The law's name comes with it.
        /// </summary>
        public static (double H, string Law) Part(string shape, Vec3 halfSize, Quat turn, Vec3 approach, double nu, double k, double pr)
        {
            double u = approach.Length;
            if (u <= 0) return (0, string.Empty);
            if (shape == "sphere")
            {
                double d = 2 * Math.Max(halfSize.X, Math.Max(halfSize.Y, halfSize.Z));
                return (Sphere(u * d / nu, pr) * k / d, "küre, Whitaker");
            }

            if (shape == "cylinder")
            {
                var axis = turn.Rotate(new Vec3(0, 0, 1)).Normalized();
                double along = Math.Abs(approach.Dot(axis)), across = (approach - axis * approach.Dot(axis)).Length;
                double d = 2 * Math.Max(halfSize.X, halfSize.Y), l = 2 * halfSize.Z;
                double cross = across > 0 ? Cylinder(across * d / nu, pr) * k / d : 0, axial = along > 0 && l > 0 ? Plate(along * l / nu, pr) * k / l : 0;
                return cross >= axial ? (cross, "silindir, Churchill–Bernstein") : (axial, "silindir boyunca, Churchill–Ozoe");
            }

            double a = Math.Abs(halfSize.X), b = Math.Abs(halfSize.Y), c = Math.Abs(halfSize.Z);
            double thin = Math.Min(a, Math.Min(b, c)), middle = Math.Max(Math.Min(a, b), Math.Min(Math.Max(a, b), c));
            if (thin < middle / 3)
            {
                // a plate: its length along the flow, the flow's direction in the part's own frame
                var local = turn.Conjugate.Rotate(approach / u);
                double l = 2 * (Math.Abs(local.X) * a + Math.Abs(local.Y) * b + Math.Abs(local.Z) * c);
                return (Plate(u * l / nu, pr) * k / l, "levha, Churchill–Ozoe");
            }

            double w = 2 * middle;
            return (Cylinder(u * w / nu, pr) * k / w, "blok, Churchill–Bernstein");
        }
    }
}
