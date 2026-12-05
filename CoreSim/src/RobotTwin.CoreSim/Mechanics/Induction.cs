using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [em-induksiyon] Inductances and flux linkages in closed form: two coaxial loops' mutual inductance (Maxwell), a thin
    /// ring's own (its rectangular section's geometric mean distance), a finite solenoid's own (Nagaoka's coefficient), a
    /// uniformly magnetised cylinder's flux through a coaxial loop, and the flux through a disc of any field (Gauss over
    /// the disc). The complete elliptic integrals are Bulirsch's cel (<see cref="MagneticField.Cel"/>).
    /// </summary>
    public static class Induction
    {
        private const double Mu0 = MagneticField.Mu0;

        /// <summary>K(k) and E(k), the complete elliptic integrals of the first and second kind, of modulus k.</summary>
        public static (double K, double E) Elliptic(double k)
        {
            double kc = Math.Sqrt(Math.Max(1e-300, 1 - k * k));
            return (MagneticField.Cel(kc, 1, 1, 1), MagneticField.Cel(kc, 1, 1, kc * kc));
        }

        /// <summary>The mutual inductance (H) of two coaxial circular loops of radii <paramref name="r1"/>, <paramref name="r2"/> a distance <paramref name="d"/> apart (Maxwell).</summary>
        public static double LoopMutual(double r1, double r2, double d)
        {
            double k2 = 4 * r1 * r2 / ((r1 + r2) * (r1 + r2) + d * d);
            if (k2 <= 0) return 0;
            double k = Math.Sqrt(Math.Min(k2, 1 - 1e-15));
            var (kk, ee) = Elliptic(k);
            return Mu0 * Math.Sqrt(r1 * r2) * ((2 / k - k) * kk - 2 / k * ee);
        }

        /// <summary>A thin ring's own inductance (H): radius <paramref name="r"/>, section <paramref name="w"/> × <paramref name="h"/> (its geometric mean distance 0.2235·(w + h)).</summary>
        public static double RingSelf(double r, double w, double h)
        {
            double gmd = 0.2235 * (w + h);
            return Mu0 * r * (Math.Log(8 * r / gmd) - 2);
        }

        /// <summary>
        /// Nagaoka's coefficient of a solenoid of radius <paramref name="a"/> and length <paramref name="length"/>:
        /// k = 4/(3π·k′)·[(k′²/k²)·(K − E) + E − k], k = 2a/√(4a² + ℓ²).
        /// </summary>
        public static double Nagaoka(double a, double length)
        {
            double k = 2 * a / Math.Sqrt(4 * a * a + length * length);
            double kp = Math.Sqrt(1 - k * k);
            var (kk, ee) = Elliptic(k);
            return 4 / (3 * Math.PI * kp) * (kp * kp / (k * k) * (kk - ee) + ee - k);
        }

        /// <summary>A finite single-layer solenoid's own inductance (H): Nagaoka × μ0·N²·π·a²/ℓ.</summary>
        public static double SolenoidSelf(double turns, double a, double length) =>
            Nagaoka(a, length) * Mu0 * turns * turns * Math.PI * a * a / length;

        private static readonly double[] G8X = { -0.9602898564975363, -0.7966664774136267, -0.5255324099163290, -0.1834346424956498, 0.1834346424956498, 0.5255324099163290, 0.7966664774136267, 0.9602898564975363 };
        private static readonly double[] G8W = { 0.1012285362903763, 0.2223810344533745, 0.3137066458778873, 0.3626837833783620, 0.3626837833783620, 0.3137066458778873, 0.2223810344533745, 0.1012285362903763 };

        /// <summary>
        /// The flux (Wb) through a loop of radius <paramref name="r"/> of a magnet coaxial with it: a cylinder of radius
        /// <paramref name="a"/> and half-length <paramref name="b"/> whose sheet current <paramref name="sheet"/> (A/m, Br/μ0)
        /// circulates round its side, its middle <paramref name="z"/> from the loop's plane: K·∫ M_loop dz over its length.
        /// </summary>
        public static double MagnetFluxThroughLoop(double r, double a, double b, double sheet, double z)
        {
            double sum = 0;
            for (int g = 0; g < 8; g++) sum += G8W[g] * LoopMutual(r, a, z + b * G8X[g]);
            return sheet * b * sum;
        }

        /// <summary>
        /// The flux (Wb) of <paramref name="field"/> through a disc: centre <paramref name="centre"/>, normal
        /// <paramref name="axis"/> (unit), radius <paramref name="radius"/>; Gauss over the radius (4 points) and around it
        /// (8), averaged over <paramref name="slices"/> planes spread along the axis over ±<paramref name="half"/> (a
        /// winding's length; 1: the plane through the centre).
        /// </summary>
        public static double FluxThroughDisc(Vec3 centre, Vec3 axis, double radius, double half, int slices, Func<Vec3, Vec3> field)
        {
            var u = Perpendicular(axis);
            var v = axis.Cross(u);
            double[] rx = { 0.0694318442029737, 0.3300094782075719, 0.6699905217924281, 0.9305681557970263 };
            double[] rw = { 0.1739274225687269, 0.3260725774312731, 0.3260725774312731, 0.1739274225687269 };
            double total = 0;
            for (int s = 0; s < slices; s++)
            {
                double zs = slices == 1 ? 0 : half * (2 * (s + 0.5) / slices - 1);
                var c = centre + axis * zs;
                double flux = 0;
                for (int i = 0; i < 4; i++)
                {
                    double rr = radius * rx[i];
                    double ring = 0;
                    for (int j = 0; j < 8; j++)
                    {
                        double t = 2 * Math.PI * (j + 0.5) / 8;
                        ring += field(c + (u * Math.Cos(t) + v * Math.Sin(t)) * rr).Dot(axis);
                    }

                    flux += rw[i] * rr * ring / 8 * 2 * Math.PI;
                }

                total += flux * radius;
            }

            return total / slices;
        }

        /// <summary>
        /// The mutual inductance (H) of two circles anywhere (Neumann): μ0/4π·∮∮ dl₁·dl₂/|r₁ − r₂|, each circle in
        /// <paramref name="samples"/> pieces (the integrand is periodic and smooth while the circles do not touch, so the sum
        /// converges fast).
        /// </summary>
        public static double CircleMutual(Vec3 c1, Vec3 n1, double r1, Vec3 c2, Vec3 n2, double r2, int samples = 32)
        {
            var u1 = Perpendicular(n1);
            var v1 = n1.Cross(u1);
            var u2 = Perpendicular(n2);
            var v2 = n2.Cross(u2);
            var p2 = new Vec3[samples];
            var t2 = new Vec3[samples];
            for (int j = 0; j < samples; j++)
            {
                double b = 2 * Math.PI * j / samples;
                p2[j] = c2 + (u2 * Math.Cos(b) + v2 * Math.Sin(b)) * r2;
                t2[j] = (v2 * Math.Cos(b) - u2 * Math.Sin(b)) * r2;
            }

            double sum = 0;
            for (int i = 0; i < samples; i++)
            {
                double a = 2 * Math.PI * i / samples;
                var p1 = c1 + (u1 * Math.Cos(a) + v1 * Math.Sin(a)) * r1;
                var t1 = (v1 * Math.Cos(a) - u1 * Math.Sin(a)) * r1;
                for (int j = 0; j < samples; j++)
                {
                    double d = (p1 - p2[j]).Length;
                    if (d > 1e-12) sum += t1.Dot(t2[j]) / d;
                }
            }

            double step = 2 * Math.PI / samples;
            return 1e-7 * sum * step * step;
        }

        private static readonly double[] G4X = { -0.8611363115940526, -0.3399810435848563, 0.3399810435848563, 0.8611363115940526 };
        private static readonly double[] G4W = { 0.3478548451374538, 0.6521451548625461, 0.6521451548625461, 0.3478548451374538 };

        /// <summary>
        /// A winding's flux linkage (Wb-turns) of a magnet anywhere: its <paramref name="turns"/> spread along its length (four
        /// Gauss planes) against the magnet's side as eight Gauss rings of its sheet current, circle to circle (Neumann).
        /// </summary>
        public static double CoilMagnetLinkage(Vec3 coilCentre, Vec3 coilAxis, double coilRadius, double coilHalf, double turns,
            Vec3 magnetCentre, Vec3 magnetAxis, double magnetRadius, double magnetHalf, double sheet)
        {
            double sum = 0;
            for (int s = 0; s < 4; s++)
            {
                var cs = coilCentre + coilAxis * (coilHalf * G4X[s]);
                double plane = 0;
                for (int g = 0; g < 8; g++)
                    plane += G8W[g] * CircleMutual(cs, coilAxis, coilRadius, magnetCentre + magnetAxis * (magnetHalf * G8X[g]), magnetAxis, magnetRadius);
                sum += G4W[s] / 2 * plane * sheet * magnetHalf;
            }

            return turns * sum;
        }

        /// <summary>Two windings' mutual inductance (H): each one's turns spread along its length (four Gauss planes), circle to circle.</summary>
        public static double CoilMutual(Vec3 ca, Vec3 na, double ra, double ha, double turnsA, Vec3 cb, Vec3 nb, double rb, double hb, double turnsB)
        {
            double sum = 0;
            for (int s = 0; s < 4; s++)
                for (int t = 0; t < 4; t++)
                    sum += G4W[s] / 2 * G4W[t] / 2 * CircleMutual(ca + na * (ha * G4X[s]), na, ra, cb + nb * (hb * G4X[t]), nb, rb);
            return turnsA * turnsB * sum;
        }

        internal static Vec3 Perpendicular(Vec3 n)
        {
            var a = Math.Abs(n.X) < 0.9 ? new Vec3(1, 0, 0) : new Vec3(0, 1, 0);
            var u = a - n * a.Dot(n);
            return u * (1 / Math.Max(1e-12, u.Length));
        }
    }
}
