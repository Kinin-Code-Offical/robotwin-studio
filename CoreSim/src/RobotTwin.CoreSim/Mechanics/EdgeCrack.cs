using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [yarim-catlak] A straight crack from the edge of a rectangular section, as deep as a share of it: how hard a load opens it, and
    /// where one that a blow drives stops. The shape factors are Tada's for a plate cracked from one edge (at any depth; within 3 % of those for shallow ones).
    /// docs/gelistirici/tasarim/yarim-catlak.md.
    /// </summary>
    public static class EdgeCrack
    {
        /// <summary>Deeper than this it is through.</summary>
        public const double Through = 0.95;

        private static double Common(double s)
        {
            double x = Math.PI * s / 2;
            return (s < 1e-6 ? 1 : Math.Sqrt(Math.Tan(x) / x)) / Math.Cos(x);
        }

        /// <summary>K_I over σ√(πa), the section bent by σ at its edge.</summary>
        public static double Bent(double s) => Common(s) * (0.923 + 0.199 * Math.Pow(1 - Math.Sin(Math.PI * s / 2), 4));

        /// <summary>K_I over σ√(πa), the section pulled by σ all over.</summary>
        public static double Pulled(double s) => Common(s) * (0.752 + 2.02 * s + 0.37 * Math.Pow(1 - Math.Sin(Math.PI * s / 2), 3));

        /// <summary>K_II over τ√(πa), the section slid by τ all over.</summary>
        public static double Slid(double s) => (1.122 + s * (-0.561 + s * (0.085 + s * 0.18))) / Math.Sqrt(1 - s);

        /// <summary>
        /// The energy a metre squared of crack sets free (J/m²) at a share of the depth, under the edge's bending stress, the pull and the
        /// slide over the section (Pa). What presses it shut opens nothing.
        /// </summary>
        public static double Release(double s, double depth, double bends, double pulls, double slides, double stiffness)
        {
            if (!(s > 0)) return 0;
            s = Math.Min(s, 0.999);
            double one = Math.Max(0, bends * Bent(s) + pulls * Pulled(s)), two = slides * Slid(s);
            return Math.PI * s * depth * (one * one + two * two) / stiffness;
        }

        /// <summary>
        /// The share of its strength what is left of the section bears: the bend and the pull over the part the crack has not reached (a pull the
        /// crack leaves standing off its middle bends it besides), and the slide. In a section shallower than the material's own flaws are long
        /// this is what gives, however little energy a crack there sets free. <paramref name="beyond"/>: how far one from the other side has come,
        /// which a pull opens too and a bend this way presses shut.
        /// </summary>
        public static double Net(double s, double bends, double pulls, double slides, double opens, double slips, double beyond = 0)
        {
            double left = 1 - Math.Min(s, 0.999), both = Math.Max(0.001, left - beyond);
            double one = Math.Max(0, bends / (left * left) + pulls * (1 / both + 3 * Math.Max(0, s - beyond) / (both * both))) / opens, two = slides / both / slips;
            return Math.Sqrt(one * one + two * two);
        }

        /// <summary>How much of what drives the crack on it is under: 1, it goes on by itself under a load that stays. By the energy it sets free or by the strength of what is left.</summary>
        public static double Used(double s, double depth, double bends, double pulls, double slides, double stiffness, double parts, double opens, double slips, double beyond = 0) =>
            Math.Max(Math.Sqrt(Release(s, depth, bends, pulls, slides, stiffness) / parts), Net(s, bends, pulls, slides, opens, slips, beyond));

        /// <summary>
        /// Where a crack a blow drives stops, as a share of the depth; 1 where it goes through. The blow brings <paramref name="energy"/> (J) and,
        /// were nothing to crack, loads the section by these stresses at its hardest; what the crack takes and what the part, softer for it,
        /// holds at the same load leave less to drive it.
        /// </summary>
        public static double Stops(double from, double depth, double area, double bends, double pulls, double slides, double stiffness, double parts, double opens, double slips, double energy, double beyond = 0)
        {
            if (!(energy > 0) || !(area > 0) || !(depth > 0)) return from;
            const double Step = 1.0 / 512;
            double held = 0, before = Release(from, depth, bends, pulls, slides, stiffness);
            for (int i = 1; ; i++)
            {
                double s = from + i * Step;
                if (s + beyond >= Through) return 1;
                double g = Release(s, depth, bends, pulls, slides, stiffness), left = energy - parts * area * (s - from);
                held += area * Step * (before + g) / 2;
                before = g;
                if (left <= 0 || Math.Sqrt(left / (energy + held)) * Used(s, depth, bends, pulls, slides, stiffness, parts, opens, slips, beyond) <= 1) return s - Step;
            }
        }
    }
}
