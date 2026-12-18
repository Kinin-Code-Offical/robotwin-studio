using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>[kompozit] One unidirectional ply's material: moduli along and across its fibres, in-plane shear, and its strengths.</summary>
    public sealed class Lamina
    {
        /// <summary>[kompozit] The ply's name and its usual cured thickness (m).</summary>
        public string Name { get; init; } = "";

        public double PlyThickness { get; init; } = 0.125e-3;

        /// <summary>
        /// [kompozit] Ply materials with their published values (Tsai and Hahn, Introduction to Composite Materials, Table 1.4:
        /// T300/5208 carbon/epoxy, AS/3501 carbon/epoxy, Scotchply 1002 E-glass/epoxy), keyed by their names.
        /// </summary>
        public static readonly IReadOnlyDictionary<string, Lamina> Library = new Dictionary<string, Lamina>(StringComparer.OrdinalIgnoreCase)
        {
            ["T300/5208"] = new Lamina { Name = "T300/5208", E1 = 181e9, E2 = 10.3e9, Nu12 = 0.28, G12 = 7.17e9, Xt = 1500e6, Xc = 1500e6, Yt = 40e6, Yc = 246e6, S = 68e6 },
            ["AS/3501"] = new Lamina { Name = "AS/3501", E1 = 138e9, E2 = 8.96e9, Nu12 = 0.30, G12 = 7.1e9, Xt = 1447e6, Xc = 1447e6, Yt = 51.7e6, Yc = 206e6, S = 93e6 },
            ["Scotchply 1002"] = new Lamina { Name = "Scotchply 1002", E1 = 38.6e9, E2 = 8.27e9, Nu12 = 0.26, G12 = 4.14e9, Xt = 1062e6, Xc = 610e6, Yt = 31e6, Yc = 118e6, S = 72e6 },
        };

        public double E1 { get; init; }
        public double E2 { get; init; }
        public double Nu12 { get; init; }
        public double G12 { get; init; }

        /// <summary>[kompozit-2] Transverse shear moduli, across the ply's thickness: G13 in the fibres' plane (G12 when not given) and G23 across them (E2 / 2.9, a ν23 of 0.45, when not given).</summary>
        public double G13 { get; init; }

        public double G23 { get; init; }

        internal double ShearAlong => G13 > 0 ? G13 : G12;

        internal double ShearAcross => G23 > 0 ? G23 : E2 / 2.9;

        /// <summary>Tensile and compressive strengths along (X) and across (Y) the fibres, and in-plane shear strength S (Pa, all positive).</summary>
        public double Xt { get; init; }
        public double Xc { get; init; }
        public double Yt { get; init; }
        public double Yc { get; init; }
        public double S { get; init; }

        /// <summary>The reduced stiffness Q (plane stress, material axes): Q11 Q12 Q22 Q66.</summary>
        public (double Q11, double Q12, double Q22, double Q66) Reduced
        {
            get
            {
                double nu21 = Nu12 * E2 / E1, d = 1 - Nu12 * nu21;
                return (E1 / d, Nu12 * E2 / d, E2 / d, G12);
            }
        }

        /// <summary>Q̄ at a ply angle θ (degrees) in laminate axes, as a 3 × 3 matrix (x, y, xy; engineering shear strain).</summary>
        public double[,] Transformed(double degrees)
        {
            var (q11, q12, q22, q66) = Reduced;
            double t = degrees * Math.PI / 180, c = Math.Cos(t), s = Math.Sin(t);
            double c2 = c * c, s2 = s * s, c4 = c2 * c2, s4 = s2 * s2, cs = c * s;
            var q = new double[3, 3];
            q[0, 0] = q11 * c4 + 2 * (q12 + 2 * q66) * s2 * c2 + q22 * s4;
            q[0, 1] = q[1, 0] = (q11 + q22 - 4 * q66) * s2 * c2 + q12 * (c4 + s4);
            q[1, 1] = q11 * s4 + 2 * (q12 + 2 * q66) * s2 * c2 + q22 * c4;
            q[0, 2] = q[2, 0] = (q11 - q12 - 2 * q66) * c2 * cs - (q22 - q12 - 2 * q66) * s2 * cs;
            q[1, 2] = q[2, 1] = (q11 - q12 - 2 * q66) * s2 * cs - (q22 - q12 - 2 * q66) * c2 * cs;
            q[2, 2] = (q11 + q22 - 2 * q12 - 2 * q66) * s2 * c2 + q66 * (s4 + c4);
            return q;
        }

        /// <summary>Tsai–Wu's failure index of a ply stress in material axes (σ1, σ2, τ12): 1 at failure. F12 = −½·√(F11·F22).</summary>
        public double TsaiWu(double s1, double s2, double t12)
        {
            double f1 = 1 / Xt - 1 / Xc, f2 = 1 / Yt - 1 / Yc, f11 = 1 / (Xt * Xc), f22 = 1 / (Yt * Yc), f66 = 1 / (S * S), f12 = -0.5 * Math.Sqrt(f11 * f22);
            return f1 * s1 + f2 * s2 + f11 * s1 * s1 + f22 * s2 * s2 + f66 * t12 * t12 + 2 * f12 * s1 * s2;
        }

        /// <summary>The load factor at which a ply stress reaches Tsai–Wu's failure (the positive root of a·R² + b·R = 1).</summary>
        public double TsaiWuReserve(double s1, double s2, double t12)
        {
            double f1 = 1 / Xt - 1 / Xc, f2 = 1 / Yt - 1 / Yc, f11 = 1 / (Xt * Xc), f22 = 1 / (Yt * Yc), f66 = 1 / (S * S), f12 = -0.5 * Math.Sqrt(f11 * f22);
            double a = f11 * s1 * s1 + f22 * s2 * s2 + f66 * t12 * t12 + 2 * f12 * s1 * s2, b = f1 * s1 + f2 * s2;
            return a > 0 ? (-b + Math.Sqrt(b * b + 4 * a)) / (2 * a) : b > 0 ? 1 / b : double.PositiveInfinity;
        }

        /// <summary>
        /// Hashin's four modes (1980, plane stress) as indices, 1 at failure: fibre tension (σ1/Xt)² + (τ12/S)², fibre
        /// compression (σ1/Xc)², matrix tension (σ2/Yt)² + (τ12/S)², matrix compression (σ2/(2S_T))² + ((Yc/(2S_T))² − 1)·σ2/Yc +
        /// (τ12/S)² with the transverse shear strength S_T taken as S.
        /// </summary>
        public (double Mode, string Name) Hashin(double s1, double s2, double t12)
        {
            double shear = (t12 / S) * (t12 / S);
            var fibre = s1 >= 0 ? ((s1 / Xt) * (s1 / Xt) + shear, "fibre tension") : ((s1 / Xc) * (s1 / Xc), "fibre compression");
            var matrix = s2 >= 0 ? ((s2 / Yt) * (s2 / Yt) + shear, "matrix tension")
                : (Math.Pow(s2 / (2 * S), 2) + (Math.Pow(Yc / (2 * S), 2) - 1) * s2 / Yc + shear, "matrix compression");
            return fibre.Item1 >= matrix.Item1 ? fibre : matrix;
        }
    }

    /// <summary>
    /// [kompozit] A laminate by classical lamination theory: plies (material, angle, thickness) from the bottom up; its A, B
    /// and D matrices (A = Σ Q̄ₖ·(zₖ − zₖ₋₁), B = ½·Σ Q̄ₖ·(zₖ² − zₖ₋₁²), D = ⅓·Σ Q̄ₖ·(zₖ³ − zₖ₋₁³)), its midplane strains and
    /// curvatures under force and moment resultants, and each ply's stresses in its material axes at its top and bottom,
    /// with the first ply to fail and its load factor.
    /// </summary>
    public sealed class Laminate
    {
        public List<(Lamina Material, double Angle, double Thickness)> Plies { get; } = new List<(Lamina, double, double)>();

        public Laminate Ply(Lamina m, double angle, double thickness)
        {
            Plies.Add((m, angle, thickness));
            return this;
        }

        public double Thickness
        {
            get
            {
                double t = 0;
                foreach (var p in Plies) t += p.Thickness;
                return t;
            }
        }

        /// <summary>The 6 × 6 ABD matrix: [A B; B D].</summary>
        public double[,] Abd()
        {
            var abd = new double[6, 6];
            double z0 = -Thickness / 2;
            foreach (var (m, angle, t) in Plies)
            {
                double z1 = z0 + t;
                var q = m.Transformed(angle);
                for (int i = 0; i < 3; i++)
                    for (int j = 0; j < 3; j++)
                    {
                        abd[i, j] += q[i, j] * (z1 - z0);
                        double b = 0.5 * q[i, j] * (z1 * z1 - z0 * z0);
                        abd[i, j + 3] += b;
                        abd[i + 3, j] += b;
                        abd[i + 3, j + 3] += q[i, j] * (z1 * z1 * z1 - z0 * z0 * z0) / 3;
                    }

                z0 = z1;
            }

            return abd;
        }

        /// <summary>
        /// [kompozit-2] The transverse shear stiffness (N/m) of first-order shear deformation: [A44 A45; A45 A55] for (γyz, γxz),
        /// k·Σ Q̄ₛ·t with the shear correction k = 5/6; a ply's Q̄44 = G23·c² + G13·s², Q̄55 = G13·c² + G23·s², Q̄45 = (G13 − G23)·c·s.
        /// </summary>
        public double[,] TransverseShear()
        {
            var a = new double[2, 2];
            foreach (var (m, angle, t) in Plies)
            {
                double th = angle * Math.PI / 180, c = Math.Cos(th), s = Math.Sin(th), g13 = m.ShearAlong, g23 = m.ShearAcross;
                a[0, 0] += (g23 * c * c + g13 * s * s) * t;
                a[1, 1] += (g13 * c * c + g23 * s * s) * t;
                a[0, 1] += (g13 - g23) * c * s * t;
            }

            a[1, 0] = a[0, 1];
            for (int i = 0; i < 2; i++)
                for (int j = 0; j < 2; j++) a[i, j] *= 5.0 / 6;
            return a;
        }

        /// <summary>The midplane strains and curvatures (ε⁰x, ε⁰y, γ⁰xy, κx, κy, κxy) under N (N/m) and M (N·m/m).</summary>
        public double[] Response(double nx, double ny, double nxy, double mx = 0, double my = 0, double mxy = 0)
        {
            var a = Abd();
            var b = new[] { nx, ny, nxy, mx, my, mxy };
            // Gaussian elimination with partial pivoting on the 6 × 6 system
            const int n = 6;
            var m = new double[n, n + 1];
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++) m[i, j] = a[i, j];
                m[i, n] = b[i];
            }

            for (int k = 0; k < n; k++)
            {
                int p = k;
                for (int i = k + 1; i < n; i++)
                    if (Math.Abs(m[i, k]) > Math.Abs(m[p, k])) p = i;
                for (int j = 0; j <= n; j++) (m[k, j], m[p, j]) = (m[p, j], m[k, j]);
                for (int i = k + 1; i < n; i++)
                {
                    double f = m[i, k] / m[k, k];
                    for (int j = k; j <= n; j++) m[i, j] -= f * m[k, j];
                }
            }

            var x = new double[n];
            for (int i = n - 1; i >= 0; i--)
            {
                double s = m[i, n];
                for (int j = i + 1; j < n; j++) s -= m[i, j] * x[j];
                x[i] = s / m[i, i];
            }

            return x;
        }

        /// <summary>
        /// Each ply's stresses in its material axes (σ1, σ2, τ12) at its bottom and top under the midplane strains and
        /// curvatures given, and the least Tsai–Wu load factor over them (the first ply to fail).
        /// </summary>
        public (List<(int Ply, double Z, double S1, double S2, double T12)> Stresses, int FirstPly, double Reserve) PlyStresses(double[] response)
        {
            var list = new List<(int, double, double, double, double)>();
            double z0 = -Thickness / 2, least = double.PositiveInfinity;
            int first = -1;
            for (int k = 0; k < Plies.Count; k++)
            {
                var (m, angle, t) = Plies[k];
                var q = m.Transformed(angle);
                double th = angle * Math.PI / 180, c = Math.Cos(th), s = Math.Sin(th);
                foreach (double z in new[] { z0, z0 + t })
                {
                    double ex = response[0] + z * response[3], ey = response[1] + z * response[4], gxy = response[2] + z * response[5];
                    double sx = q[0, 0] * ex + q[0, 1] * ey + q[0, 2] * gxy;
                    double sy = q[1, 0] * ex + q[1, 1] * ey + q[1, 2] * gxy;
                    double txy = q[2, 0] * ex + q[2, 1] * ey + q[2, 2] * gxy;
                    double s1 = c * c * sx + s * s * sy + 2 * c * s * txy;
                    double s2 = s * s * sx + c * c * sy - 2 * c * s * txy;
                    double t12 = -c * s * sx + c * s * sy + (c * c - s * s) * txy;
                    list.Add((k, z, s1, s2, t12));
                    double r = m.TsaiWuReserve(s1, s2, t12);
                    if (r < least)
                    {
                        least = r;
                        first = k;
                    }
                }

                z0 += t;
            }

            return (list, first, least);
        }
    }
}
