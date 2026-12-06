using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [kompozit] Delamination by a cohesive zone: the double cantilever beam of ASTM D5528 (mode I). Two arms of thickness h
    /// and width b, bonded along the plane between them beyond a starter crack a₀, are pulled apart at their ends; by symmetry
    /// one arm is modelled, an Euler–Bernoulli beam of Hermite elements resting on the interface. The interface carries a
    /// bilinear traction–separation law (Alfano and Crisfield 2001; Camanho and Dávila 2002): stiff (K₀) up to the strength σ_max,
    /// then softening linearly to nothing at δ_f = 2·G_c/σ_max, so it absorbs G_c per unit area as it opens; the damage never
    /// heals, and closing contact keeps the penalty. Opening the ends step by step (displacement control, Newton on the
    /// interface's secant stiffness), the force, the crack's length (where the interface has fully failed) and the energy it
    /// absorbed come out at each opening.
    /// </summary>
    public sealed class CohesiveDcb
    {
        public double Length { get; init; } = 0.15;
        public double Width { get; init; } = 0.02;

        /// <summary>One arm's thickness (m).</summary>
        public double ArmThickness { get; init; } = 0.00198;

        /// <summary>The arm's modulus along it (Pa): E₁₁ of a unidirectional laminate.</summary>
        public double Modulus { get; init; } = 150e9;

        public double InitialCrack { get; init; } = 0.055;

        /// <summary>The interface's mode I toughness (J/m²).</summary>
        public double Toughness { get; init; } = 352;

        /// <summary>The interface's strength (Pa).</summary>
        public double Strength { get; init; } = 30e6;

        /// <summary>The interface's stiffness before it fails (Pa/m).</summary>
        public double Penalty { get; init; } = 1e15;

        public int Elements { get; init; } = 600;

        /// <summary>The arm's bending stiffness E·b·h³/12.</summary>
        public double BendingStiffness => Modulus * Width * Math.Pow(ArmThickness, 3) / 12;

        /// <summary>
        /// Linear elastic fracture mechanics' load at an opening δ of the ends once the crack runs (G = P²a²/(b·EI) = G_c with
        /// each arm a cantilever, δ = 2Pa³/(3EI)): P = √(⅔)·(b·G_c)^¾·(EI)^¼/√δ.
        /// </summary>
        public double LefmLoad(double opening) => Math.Sqrt(2.0 / 3) * Math.Pow(Width * Toughness, 0.75) * Math.Pow(BendingStiffness, 0.25) / Math.Sqrt(opening);

        /// <summary>The load at which the starter crack runs by the same: P = √(b·EI·G_c)/a₀.</summary>
        public double LefmCritical => Math.Sqrt(Width * BendingStiffness * Toughness) / InitialCrack;

        /// <summary>Opens the ends to <paramref name="maxOpening"/> in <paramref name="steps"/> steps: (opening, force, crack length, energy absorbed) at each.</summary>
        public List<(double Opening, double Force, double Crack, double Dissipated)> Run(double maxOpening, int steps)
        {
            int ne = Elements, nn = ne + 1, dofs = 2 * nn;
            double le = Length / ne, ei = BendingStiffness, b = Width;
            double d0 = Strength / Penalty, df = 2 * Toughness / Strength;
            // the interface: at each element's two Gauss points, its largest opening so far (the damage follows from it)
            var gx = new double[2 * ne];
            var reach = new double[2 * ne];
            double g = 1 / Math.Sqrt(3);
            for (int e = 0; e < ne; e++)
            {
                gx[2 * e] = (e + 0.5 - 0.5 * g) * le;
                gx[2 * e + 1] = (e + 0.5 + 0.5 * g) * le;
            }

            var u = new double[dofs];
            var list = new List<(double, double, double, double)>();
            const int band = 3;   // the Hermite beam couples each dof with the next three
            for (int step = 1; step <= steps; step++)
            {
                double opening = maxOpening * step / steps, w0 = opening / 2;   // one arm moves half the opening
                double force = 0;
                for (int it = 0; it < 60; it++)
                {
                    var k = new double[dofs, 2 * band + 1];
                    var r = new double[dofs];   // internal forces
                    for (int e = 0; e < ne; e++)
                    {
                        int a0 = 2 * e;
                        // the beam's own stiffness
                        double c = ei / (le * le * le);
                        double[,] kb =
                        {
                            { 12 * c, 6 * le * c, -12 * c, 6 * le * c },
                            { 6 * le * c, 4 * le * le * c, -6 * le * c, 2 * le * le * c },
                            { -12 * c, -6 * le * c, 12 * c, -6 * le * c },
                            { 6 * le * c, 2 * le * le * c, -6 * le * c, 4 * le * le * c }
                        };
                        var ke = (double[,])kb.Clone();
                        // the interface under it (beyond the starter crack), the opening 2w, secant stiffness
                        for (int p = 0; p < 2; p++)
                        {
                            int gp = 2 * e + p;
                            if (gx[gp] < InitialCrack) continue;
                            double xi = p == 0 ? -g : g;
                            var nsh = Hermite(xi, le);
                            double w = 0;
                            for (int i = 0; i < 4; i++) w += nsh[i] * u[a0 + i];
                            double delta = 2 * w, dmax = Math.Max(reach[gp], delta);
                            double secant = delta <= 0 ? Penalty : Secant(dmax, d0, df, Penalty);
                            // traction per unit length on the arm b·t(2w), as a stiffness in w: 2·b·secant
                            double kw = 2 * b * secant * le / 2;   // Gauss weight 1 over the half element (Jacobian le/2)
                            for (int i = 0; i < 4; i++)
                                for (int j = 0; j < 4; j++) ke[i, j] += kw * nsh[i] * nsh[j];
                        }

                        for (int i = 0; i < 4; i++)
                            for (int j = 0; j < 4; j++)
                            {
                                k[a0 + i, band + (a0 + j) - (a0 + i)] += ke[i, j];
                                r[a0 + i] += ke[i, j] * u[a0 + j];
                            }
                    }

                    // the end held at w0 (its rotation free), the far end free: solve K·Δu = −r with Δu₀ = w0 − u₀
                    var rhs = new double[dofs];
                    for (int i = 0; i < dofs; i++) rhs[i] = -r[i];
                    double fix = w0 - u[0];
                    for (int i = 1; i <= band && i < dofs; i++) rhs[i] -= k[i, band - i] * fix;
                    var du = SolveBand(k, rhs, band, 0, fix);
                    double change = 0, scale = 1e-12;
                    for (int i = 0; i < dofs; i++)
                    {
                        u[i] += du[i];
                        change = Math.Max(change, Math.Abs(du[i]));
                        scale = Math.Max(scale, Math.Abs(u[i]));
                    }

                    force = r[0] + Row0(k, du, band);   // the reaction at the held end after the update
                    if (change < 1e-10 * scale) break;
                }

                // commit the interface's history and measure the crack
                double crack = InitialCrack, dissipated = 0;
                for (int e = 0; e < ne; e++)
                    for (int p = 0; p < 2; p++)
                    {
                        int gp = 2 * e + p;
                        if (gx[gp] < InitialCrack) continue;
                        var nsh = Hermite(p == 0 ? -g : g, le);
                        double w = 0;
                        for (int i = 0; i < 4; i++) w += nsh[i] * u[2 * e + i];
                        reach[gp] = Math.Max(reach[gp], 2 * w);
                        if (reach[gp] >= df) crack = Math.Max(crack, gx[gp]);
                        // the energy gone at this point: the area under the law less what unloading gives back, G_c·(δ − δ₀)/(δ_f − δ₀)
                        dissipated += Dissipated(reach[gp], d0, df, Toughness) * b * le / 2;
                    }

                list.Add((opening, force, crack, dissipated));
            }

            return list;
        }

        /// <summary>The bilinear law's damage at a largest opening: d = δ_f·(δ − δ₀)/(δ·(δ_f − δ₀)), 0 before δ₀, 1 past δ_f.</summary>
        public static double Damage(double dmax, double d0, double df) =>
            dmax <= d0 ? 0 : dmax >= df ? 1 : df * (dmax - d0) / (dmax * (df - d0));

        /// <summary>The energy per unit area a point of the bilinear law has lost at its largest opening: G_c·(δ − δ₀)/(δ_f − δ₀), 0 to G_c.</summary>
        public static double Dissipated(double dmax, double d0, double df, double toughness) =>
            dmax <= d0 ? 0 : dmax >= df ? toughness : toughness * (dmax - d0) / (df - d0);

        private static double Secant(double dmax, double d0, double df, double k0) => (1 - Damage(dmax, d0, df)) * k0;

        /// <summary>Hermite shape functions of a beam element at ξ ∈ [−1, 1]: w = N₁w₁ + N₂θ₁ + N₃w₂ + N₄θ₂.</summary>
        private static double[] Hermite(double xi, double le) => new[]
        {
            0.25 * (1 - xi) * (1 - xi) * (2 + xi),
            le / 8 * (1 - xi) * (1 - xi) * (1 + xi),
            0.25 * (1 + xi) * (1 + xi) * (2 - xi),
            -le / 8 * (1 + xi) * (1 + xi) * (1 - xi)
        };

        private static double Row0(double[,] k, double[] du, int band)
        {
            double s = 0;
            for (int j = 0; j <= band && j < du.Length; j++) s += k[0, band + j] * du[j];
            return s;
        }

        /// <summary>A banded symmetric system with dof <paramref name="held"/> fixed at <paramref name="value"/> (Gaussian elimination in the band).</summary>
        private static double[] SolveBand(double[,] kIn, double[] rhs, int band, int held, double value)
        {
            int n = rhs.Length, w = 2 * band + 1;
            var k = (double[,])kIn.Clone();
            var b = (double[])rhs.Clone();
            // the held row: identity
            for (int j = 0; j < w; j++) k[held, j] = 0;
            k[held, band] = 1;
            b[held] = value;
            for (int i = 0; i < n; i++)
                if (i != held && Math.Abs(i - held) <= band) k[i, band + held - i] = 0;
            for (int i = 0; i < n; i++)
            {
                double piv = k[i, band];
                for (int r = i + 1; r <= Math.Min(n - 1, i + band); r++)
                {
                    double f = k[r, band + i - r] / piv;
                    if (f == 0) continue;
                    for (int c = i; c <= Math.Min(n - 1, i + band); c++) k[r, band + c - r] -= f * k[i, band + c - i];
                    b[r] -= f * b[i];
                }
            }

            var x = new double[n];
            for (int i = n - 1; i >= 0; i--)
            {
                double s = b[i];
                for (int c = i + 1; c <= Math.Min(n - 1, i + band); c++) s -= k[i, band + c - i] * x[c];
                x[i] = s / k[i, band];
            }

            return x;
        }
    }
}
