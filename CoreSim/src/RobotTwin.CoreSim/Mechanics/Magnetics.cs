using System;
using System.Collections.Concurrent;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [cf-manyetik] Magnetic pull on steel.
    /// <para>
    /// A permanent magnet (<see cref="MagnetPull"/>): a uniformly magnetised cylinder is two sheets of magnetic charge
    /// (±M = ±Br/μ0 on its faces); a thick steel plate is a mirror that holds an opposite image of it as far behind its
    /// surface as the magnet is in front. The pull is the force between the magnet's two faces and the image's two, each
    /// pair the exact axial field of a charged disk (closed form in the radius, the angle integrated) over the other disk.
    /// A real contact is never closer than the plating and the surfaces' roughness: <see cref="ContactGap"/>.
    /// Against K&amp;J Magnetics' Case 1 pulls (N42 discs Ø12.7 mm: 6.35 mm thick 48.4 N; 3.18 mm thick 28.6 N, and 13.3 N
    /// at 0.76 mm) within 8.2 %.
    /// </para>
    /// <para>
    /// A coil (<see cref="CoilPull"/>): a magnetic circuit of the air gap in series with an iron path that saturates
    /// (Fröhlich: H = a·B / (Bs − B)); the flux for the coil's ampere-turns solved at each gap, the force the co-energy's
    /// derivative at constant current. The defaults are a Ledex B12 box-frame solenoid's (fitted to its four duty-cycle
    /// curves; the readable points within 15 %).
    /// </para>
    /// </summary>
    public static class Magnetics
    {
        public const double Mu0 = 4e-7 * Math.PI;

        /// <summary>The plating's and the surfaces' gap a magnet never closes on steel (m).</summary>
        public const double ContactGap = 0.02e-3;

        /// <summary>[api-parametre] The grades <see cref="Remanence"/> knows; any other is N42 to it.</summary>
        public static System.Collections.Generic.IReadOnlyList<string> Grades { get; } = new[] { "N35", "N38", "N40", "N42", "N45", "N48", "N50", "N52", "ferrite", "C8", "Y30", "alnico" };

        /// <summary>A grade's remanence (T): the middle of its range.</summary>
        public static double Remanence(string? grade)
        {
            switch ((grade ?? "N42").Trim().ToUpperInvariant())
            {
                case "N35": return 1.19;
                case "N38": return 1.24;
                case "N40": return 1.27;
                case "N45": return 1.34;
                case "N48": return 1.39;
                case "N50": return 1.42;
                case "N52": return 1.45;
                case "FERRITE": case "C8": case "Y30": return 0.39;
                case "ALNICO": return 1.25;
                default: return 1.29;   // N42 (1.28 … 1.32 T)
            }
        }

        private static readonly ConcurrentDictionary<(double, double, double), double[]> Tables = new ConcurrentDictionary<(double, double, double), double[]>();
        private const int TableSize = 64;
        private const double TableMin = 1e-6, TableMax = 0.3;

        /// <summary>
        /// The pull (N) of a cylindrical magnet (remanence <paramref name="br"/> T, radius <paramref name="radius"/> m,
        /// length <paramref name="length"/> m, magnetised along its axis) on a thick steel plate <paramref name="gap"/> m
        /// in front of a face (the contact gap added).
        /// </summary>
        public static double MagnetPull(double br, double radius, double length, double gap)
        {
            if (!(br > 0) || !(radius > 0) || !(length > 0)) return 0;
            var t = Tables.GetOrAdd((Math.Round(br, 4), Math.Round(radius, 7), Math.Round(length, 7)), k => Table(k.Item1, k.Item2, k.Item3));
            double g = Math.Max(TableMin, Math.Max(0, gap) + ContactGap);
            if (g >= TableMax) return 0;
            double u = Math.Log(g / TableMin) / Math.Log(TableMax / TableMin) * (TableSize - 1);
            int i = Math.Min(TableSize - 2, (int)u);
            double f = u - i;
            return Math.Exp(Math.Log(Math.Max(1e-12, t[i])) * (1 - f) + Math.Log(Math.Max(1e-12, t[i + 1])) * f);
        }

        private static double[] Table(double br, double radius, double length)
        {
            var t = new double[TableSize];
            for (int i = 0; i < TableSize; i++)
            {
                double g = TableMin * Math.Pow(TableMax / TableMin, i / (double)(TableSize - 1));
                t[i] = Math.Max(0, ImagePull(br, radius, length, g));
            }

            return t;
        }

        /// <summary>The magnet and its image in the plate: four face pairs.</summary>
        public static double ImagePull(double br, double radius, double length, double gap)
        {
            double m = br / Mu0, f = 0;
            double[] zm = { 0, length }, qm = { -1, 1 };
            double[] zi = { length + 2 * gap, 2 * length + 2 * gap }, qi = { -1, 1 };
            for (int a = 0; a < 2; a++)
                for (int b = 0; b < 2; b++)
                    f += qm[a] * qi[b] * FaceForce(radius, zi[b] - zm[a]);
            return -f * Mu0 * m * m;
        }

        /// <summary>∫ Hz dA of one unit-charged disk over another of the same radius <paramref name="dz"/> apart (m²·…).</summary>
        private static double FaceForce(double radius, double dz)
        {
            if (dz <= 0) return Math.PI * radius * radius / 2;
            double edge = radius * (1 - Math.Min(0.25, 4 * dz / radius));
            return Adapt(r => 2 * Math.PI * r * DiskHz(radius, r, dz), 0, edge, 1e-9 * radius * radius, 18)
                + Adapt(r => 2 * Math.PI * r * DiskHz(radius, r, dz), edge, radius, 1e-9 * radius * radius, 18);
        }

        /// <summary>The axial field of a disk of unit charge density at radius <paramref name="rho"/>, height <paramref name="z"/>.</summary>
        private static double DiskHz(double radius, double rho, double z)
        {
            double g(double phi)
            {
                double c = Math.Cos(phi), b = rho * c, d = rho * rho * (1 - c * c) + z * z;
                double G(double a) => (b * (a - b) - d) / (d * Math.Sqrt((a - b) * (a - b) + d));
                return G(radius) - G(0);
            }

            return z / (2 * Math.PI) * Adapt(g, 0, Math.PI, 1e-10 / Math.Max(1e-12, z), 18);
        }

        /// <summary>Adaptive Simpson.</summary>
        private static double Adapt(Func<double, double> f, double a, double b, double eps, int depth)
        {
            double fa = f(a), fb = f(b), m = (a + b) / 2, fm = f(m);
            double whole = (b - a) / 6 * (fa + 4 * fm + fb);
            return Step(f, a, b, fa, fm, fb, whole, eps, depth);
        }

        private static double Step(Func<double, double> f, double a, double b, double fa, double fm, double fb, double whole, double eps, int depth)
        {
            double m = (a + b) / 2, lm = (a + m) / 2, rm = (m + b) / 2;
            double flm = f(lm), frm = f(rm);
            double left = (m - a) / 6 * (fa + 4 * flm + fm), right = (b - m) / 6 * (fm + 4 * frm + fb);
            double delta = left + right - whole;
            if (depth <= 0 || Math.Abs(delta) <= 15 * eps) return left + right + delta / 15;
            return Step(f, a, m, fa, flm, fm, left, eps / 2, depth - 1) + Step(f, m, b, fm, frm, fb, right, eps / 2, depth - 1);
        }

        /// <summary>A coil's magnetic circuit: its pole, its gap's remainder and its iron.</summary>
        public sealed class CoilCircuit
        {
            /// <summary>The pole's area (m²): the face the flux crosses the gap through.</summary>
            public double PoleArea = Math.PI * 0.0045 * 0.0045;

            /// <summary>The gap left when the gap is closed: the plunger's fit and the stop's (m).</summary>
            public double ResidualGap = 0.848e-3;

            /// <summary>The iron path's length (m), its saturation (T) and its Fröhlich constant (A/m).</summary>
            public double IronLength = 56.5e-3, Saturation = 0.50, Frohlich = 1113;

            /// <summary>How many times the flux crosses the gap: a plunger once, a pot-core holding magnet twice (core and ring).</summary>
            public int Crossings = 1;

            /// <summary>A Ledex B12 box-frame solenoid (Ø4 mm plunger in a 10 × 8 mm frame).</summary>
            public static CoilCircuit LedexB12() => new CoilCircuit();

            /// <summary>
            /// A round holding electromagnet of <paramref name="diameter"/> m: the flux crosses to the steel through its core
            /// (half the diameter) and back through its ring, both of the core's area; mild steel saturating at 1.5 T. Its
            /// datasheet's holding force at its rated ampere-turns sets the gap it never closes (the faces' flatness).
            /// </summary>
            public static CoilCircuit Holding(double diameter, double ratedAmpereTurns, double holdingForce)
            {
                var c = new CoilCircuit { PoleArea = Math.PI * diameter * diameter / 16, IronLength = 1.5 * diameter, Saturation = 1.5, Frohlich = 300, Crossings = 2 };
                double lo = 1e-7, hi = 5e-3;
                for (int i = 0; i < 50; i++)
                {
                    c.ResidualGap = Math.Sqrt(lo * hi);
                    if (c.Pull(ratedAmpereTurns, 0) > holdingForce) lo = c.ResidualGap;
                    else hi = c.ResidualGap;
                }

                c.ResidualGap = Math.Sqrt(lo * hi);
                return c;
            }

            /// <summary>The flux density in the gap for <paramref name="ampereTurns"/> across <paramref name="gap"/> m.</summary>
            public double FluxDensity(double ampereTurns, double gap)
            {
                double ni = Math.Abs(ampereTurns), g = Crossings * Math.Max(0, gap) + ResidualGap;
                if (ni <= 0) return 0;
                double lo = 0, hi = Saturation * (1 - 1e-9);
                for (int i = 0; i < 60; i++)
                {
                    double b = (lo + hi) / 2;
                    double mmf = b * g / Mu0 + Frohlich * b / (Saturation - b) * IronLength;
                    if (mmf > ni) hi = b;
                    else lo = b;
                }

                return (lo + hi) / 2;
            }

            /// <summary>[sargi-enduktans] The inductance (H) of a winding of <paramref name="turns"/> round it at its ampere-turns and gap: N²·dΦ/d(NI).</summary>
            public double Inductance(double turns, double ampereTurns, double gap)
            {
                double step = Math.Max(1e-3, 1e-3 * Math.Abs(ampereTurns));
                double Flux(double ni) => FluxDensity(ni, gap) * PoleArea * Math.Sign(ni);
                return turns * turns * (Flux(ampereTurns + step) - Flux(ampereTurns - step)) / (2 * step);
            }

            /// <summary>The co-energy (J) at <paramref name="ampereTurns"/>: ∫ Φ d(NI).</summary>
            private double CoEnergy(double ampereTurns, double gap)
            {
                const int n = 24;
                double s = 0;
                for (int i = 0; i < n; i++) s += FluxDensity(ampereTurns * (i + 0.5) / n, gap);
                return s * PoleArea * Math.Abs(ampereTurns) / n;
            }

            /// <summary>The pull (N) on the plunger or the steel at <paramref name="gap"/> m: −∂W′/∂x at constant current.</summary>
            public double Pull(double ampereTurns, double gap)
            {
                double g = Math.Max(0, gap), h = Math.Max(1e-6, 1e-3 * (g + ResidualGap));
                double lo = Math.Max(0, g - h), hi = g + h;
                return Math.Max(0, (CoEnergy(ampereTurns, lo) - CoEnergy(ampereTurns, hi)) / (hi - lo));
            }
        }

        /// <summary>[cf-manyetik] The pull (N) of a coil's circuit at its ampere-turns and gap.</summary>
        public static double CoilPull(CoilCircuit circuit, double ampereTurns, double gap) => circuit.Pull(ampereTurns, gap);
    }
}
