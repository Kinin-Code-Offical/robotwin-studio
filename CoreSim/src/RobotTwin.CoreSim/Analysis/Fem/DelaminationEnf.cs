using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [kompozit] Mode II delamination: the end-notched flexure test (ASTM D7905). A beam of two arms (thickness h each, width
    /// b), bonded beyond a starter crack a₀ that runs in from one support, rests on supports a span 2L apart and is pushed down
    /// at mid-span. Both arms are modelled, Euler–Bernoulli beams with their stretch (u, w, w' at each node); between them the
    /// interface slides by s = u_top − u_bottom + h/2·(w'_top + w'_bottom) and carries a bilinear shear law (τ_max, G_IIc, as
    /// <see cref="CohesiveDcb"/>'s in mode I) that never heals; across it a penalty keeps the arms together (in the starter
    /// crack only against pressing in: there they slide freely). The mid-span is pushed down step by step (displacement
    /// control, secant iterations on the interface); the force, the crack's length and the energy the interface absorbed come
    /// out at each step.
    /// </summary>
    public sealed class CohesiveEnf
    {
        /// <summary>Half the span (m): the supports at 0 and 2L, the load at L.</summary>
        public double HalfSpan { get; init; } = 0.1;

        public double Width { get; init; } = 0.02;

        /// <summary>One arm's thickness (m).</summary>
        public double ArmThickness { get; init; } = 0.00198;

        public double Modulus { get; init; } = 150e9;

        public double InitialCrack { get; init; } = 0.075;

        /// <summary>The interface's mode II toughness (J/m²).</summary>
        public double Toughness { get; init; } = 800;

        /// <summary>The interface's shear strength (Pa).</summary>
        public double Strength { get; init; } = 60e6;

        /// <summary>The interface's stiffness before it fails (Pa/m), in shear and across.</summary>
        public double Penalty { get; init; } = 1e15;

        public int Elements { get; init; } = 400;

        /// <summary>The secant iterations the last run took, all steps together.</summary>
        public int Iterations { get; private set; }

        /// <summary>Beam theory's compliance with a crack a (ASTM D7905): C = (2L³ + 3a³)/(8·E·b·h³).</summary>
        public double Compliance(double a) => (2 * Math.Pow(HalfSpan, 3) + 3 * a * a * a) / (8 * Modulus * Width * Math.Pow(ArmThickness, 3));

        /// <summary>The load at which a crack a runs (G_II = 9a²P²/(16·E·b²·h³) = G_IIc): P = 4b/(3a)·√(E·h³·G_IIc).</summary>
        public double LefmCritical(double a) => 4 * Width / (3 * a) * Math.Sqrt(Modulus * Math.Pow(ArmThickness, 3) * Toughness);

        /// <summary>
        /// The crack linear elastic fracture mechanics has running at a deflection δ (P(a)·C(a) = δ, rising in a past
        /// L/∛3, where the growth is stable), or NaN off the range a₀ … L.
        /// </summary>
        public double LefmCrack(double deflection)
        {
            double lo = Math.Max(InitialCrack, HalfSpan / Math.Cbrt(3)), hi = HalfSpan;
            double At(double a) => LefmCritical(a) * Compliance(a);
            if (deflection < At(lo) || deflection > At(hi)) return double.NaN;
            for (int i = 0; i < 80; i++)
            {
                double mid = 0.5 * (lo + hi);
                if (At(mid) < deflection) lo = mid;
                else hi = mid;
            }

            return 0.5 * (lo + hi);
        }

        /// <summary>The load on fracture mechanics' curve at a deflection δ (NaN off it).</summary>
        public double LefmLoad(double deflection)
        {
            double a = LefmCrack(deflection);
            return double.IsNaN(a) ? double.NaN : LefmCritical(a);
        }

        /// <summary>Pushes the mid-span down to <paramref name="maxDeflection"/> in <paramref name="steps"/> steps: (deflection, force, crack length, energy absorbed) at each.</summary>
        public List<(double Deflection, double Force, double Crack, double Dissipated)> Run(double maxDeflection, int steps)
        {
            int ne = Elements, nn = ne + 1, dofs = 6 * nn;
            double span = 2 * HalfSpan, le = span / ne, h = ArmThickness, b = Width;
            double ea = Modulus * b * h, ei = Modulus * b * h * h * h / 12;
            double d0 = Strength / Penalty, df = 2 * Toughness / Strength;
            // three Gauss points an element: their slip reached so far
            double[] gxi = { -Math.Sqrt(0.6), 0, Math.Sqrt(0.6) }, gw = { 5.0 / 9, 8.0 / 9, 5.0 / 9 };
            var reach = new double[3 * ne];
            var u = new double[dofs];
            int load = 6 * (ne / 2) + 1;   // the top arm's w at mid-span (ne even)
            var held = new Dictionary<int, double> { [4] = 0, [6 * ne + 4] = 0, [6 * ne + 3] = 0, [load] = 0 };   // the bottom arm on its supports, still along at one
            const int band = 11;
            Iterations = 0;
            var k = new double[dofs, 2 * band + 1];
            var r = new double[dofs];
            var rhs = new double[dofs];
            var list = new List<(double, double, double, double)>();
            for (int step = 1; step <= steps; step++)
            {
                double deflection = maxDeflection * step / steps;
                held[load] = -deflection;
                double force = 0;
                for (int it = 0; it < 200; it++)
                {
                    Iterations++;
                    Array.Clear(k, 0, k.Length);
                    Array.Clear(r, 0, r.Length);
                    for (int e = 0; e < ne; e++)
                    {
                        var ke = Element(e, le, ea, ei, h, b, gxi, gw, reach, u, d0, df, 3 * e, ne);
                        int a0 = 6 * e;
                        for (int i = 0; i < 12; i++)
                            for (int j = 0; j < 12; j++)
                            {
                                k[a0 + i, band + j - i] += ke[i, j];
                                r[a0 + i] += ke[i, j] * u[a0 + j];
                            }
                    }

                    for (int i = 0; i < dofs; i++) rhs[i] = -r[i];
                    var fix = new Dictionary<int, double>();
                    foreach (var kv in held) fix[kv.Key] = kv.Value - u[kv.Key];
                    var row = new double[2 * band + 1];   // the load point's row, before the solve takes it apart
                    for (int j = 0; j < row.Length; j++) row[j] = k[load, j];
                    var du = SolveBand(k, rhs, band, fix);
                    double change = 0, scale = 1e-12;
                    for (int i = 0; i < dofs; i++)
                    {
                        u[i] += du[i];
                        change = Math.Max(change, Math.Abs(du[i]));
                        scale = Math.Max(scale, Math.Abs(u[i]));
                    }

                    // the load point's reaction after the update
                    double s = r[load];
                    for (int j = Math.Max(0, load - band); j <= Math.Min(dofs - 1, load + band); j++) s += row[band + j - load] * du[j];
                    force = -s;
                    if (change < 1e-9 * scale && it > 0) break;
                }

                // commit the interface's history; the crack, and what it absorbed
                double crack = InitialCrack, dissipated = 0;
                for (int e = 0; e < ne; e++)
                    for (int p = 0; p < 3; p++)
                    {
                        double x = (e + 0.5 + 0.5 * gxi[p]) * le;
                        if (x < InitialCrack) continue;
                        double slip = Math.Abs(Slip(u, 6 * e, gxi[p], le, h));
                        int gp = 3 * e + p;
                        reach[gp] = Math.Max(reach[gp], slip);
                        if (reach[gp] >= df && x < HalfSpan) crack = Math.Max(crack, x);
                        dissipated += CohesiveDcb.Dissipated(reach[gp], d0, df, Toughness) * b * gw[p] * le / 2;
                    }

                list.Add((deflection, force, crack, dissipated));
            }

            return list;
        }

        /// <summary>One element's stiffness (12 dofs: u, w, w' of the top arm then the bottom at each end) with the interface's secant stiffness under it.</summary>
        private double[,] Element(int e, double le, double ea, double ei, double h, double b, double[] gxi, double[] gw, double[] reach, double[] u, double d0, double df, int gp0, int ne)
        {
            var ke = new double[12, 12];
            double c = ei / (le * le * le);
            double[,] kb =
            {
                { 12 * c, 6 * le * c, -12 * c, 6 * le * c },
                { 6 * le * c, 4 * le * le * c, -6 * le * c, 2 * le * le * c },
                { -12 * c, -6 * le * c, 12 * c, -6 * le * c },
                { 6 * le * c, 2 * le * le * c, -6 * le * c, 4 * le * le * c }
            };
            for (int arm = 0; arm < 2; arm++)
            {
                int o = 3 * arm;
                int[] ax = { o, 6 + o };
                int[] bend = { o + 1, o + 2, 6 + o + 1, 6 + o + 2 };
                ke[ax[0], ax[0]] += ea / le;
                ke[ax[1], ax[1]] += ea / le;
                ke[ax[0], ax[1]] -= ea / le;
                ke[ax[1], ax[0]] -= ea / le;
                for (int i = 0; i < 4; i++)
                    for (int j = 0; j < 4; j++) ke[bend[i], bend[j]] += kb[i, j];
            }

            for (int p = 0; p < 3; p++)
            {
                double xi = gxi[p], x = (e + 0.5 + 0.5 * xi) * le;
                var bs = SlipRow(xi, le, h);
                var bn = GapRow(xi, le);
                double weight = b * gw[p] * le / 2;
                double ks = 0, kn = Penalty;
                if (x >= InitialCrack)
                {
                    double slip = Math.Abs(Dot(bs, u, 6 * e)), smax = Math.Max(reach[gp0 + p], slip);
                    ks = (1 - CohesiveDcb.Damage(smax, d0, df)) * Penalty;
                }
                else if (Dot(bn, u, 6 * e) > 0) kn = 0;   // in the starter crack the arms only press on each other

                for (int i = 0; i < 12; i++)
                    for (int j = 0; j < 12; j++) ke[i, j] += weight * (ks * bs[i] * bs[j] + kn * bn[i] * bn[j]);
            }

            return ke;
        }

        internal static double Dot(double[] row, double[] u, int at)
        {
            double s = 0;
            for (int i = 0; i < 12; i++) s += row[i] * u[at + i];
            return s;
        }

        private static double Slip(double[] u, int at, double xi, double le, double h) => Dot(SlipRow(xi, le, h), u, at);

        /// <summary>s = u_top − u_bottom + h/2·(w'_top + w'_bottom) at ξ, as a row over the element's 12 dofs.</summary>
        internal static double[] SlipRow(double xi, double le, double h)
        {
            var row = new double[12];
            double n1 = 0.5 * (1 - xi), n2 = 0.5 * (1 + xi);
            // dH/dx of the Hermite functions (w₁, w₁', w₂, w₂')
            double[] dh =
            {
                -0.75 * (1 - xi * xi) * 2 / le,
                0.125 * (1 - xi) * (-1 - 3 * xi) * 2,
                0.75 * (1 - xi * xi) * 2 / le,
                -0.125 * (1 + xi) * (1 - 3 * xi) * 2
            };
            row[0] = n1;
            row[6] = n2;
            row[3] = -n1;
            row[9] = -n2;
            int[] top = { 1, 2, 7, 8 }, bottom = { 4, 5, 10, 11 };
            for (int i = 0; i < 4; i++)
            {
                row[top[i]] += h / 2 * dh[i];
                row[bottom[i]] += h / 2 * dh[i];
            }

            return row;
        }

        /// <summary>g = w_top − w_bottom at ξ, as a row over the element's 12 dofs.</summary>
        internal static double[] GapRow(double xi, double le)
        {
            var row = new double[12];
            double[] hm =
            {
                0.25 * (1 - xi) * (1 - xi) * (2 + xi),
                le / 8 * (1 - xi) * (1 - xi) * (1 + xi),
                0.25 * (1 + xi) * (1 + xi) * (2 - xi),
                -le / 8 * (1 + xi) * (1 + xi) * (1 - xi)
            };
            int[] top = { 1, 2, 7, 8 }, bottom = { 4, 5, 10, 11 };
            for (int i = 0; i < 4; i++)
            {
                row[top[i]] = hm[i];
                row[bottom[i]] = -hm[i];
            }

            return row;
        }

        /// <summary>A banded symmetric system with the dofs in <paramref name="held"/> fixed at their values (Gaussian elimination in the band).</summary>
        internal static double[] SolveBand(double[,] kIn, double[] rhs, int band, Dictionary<int, double> held)
        {
            int n = rhs.Length, w = 2 * band + 1;
            var k = kIn;   // eliminated in place: the caller builds it anew
            var b = rhs;
            foreach (var (d, v) in held)
            {
                // the known value's column to the right-hand side, then the row and column as identity
                for (int i = Math.Max(0, d - band); i <= Math.Min(n - 1, d + band); i++)
                {
                    if (i == d) continue;
                    b[i] -= k[i, band + d - i] * v;
                    k[i, band + d - i] = 0;
                }

                for (int j = 0; j < w; j++) k[d, j] = 0;
                k[d, band] = 1;
                b[d] = v;
            }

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
