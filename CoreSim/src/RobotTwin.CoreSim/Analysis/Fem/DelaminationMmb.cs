using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [kompozit] Mixed-mode delamination: the mixed-mode bending test (ASTM D6671; Reeder and Crews 1990). The beam of
    /// <see cref="CohesiveEnf"/> (two arms with their stretch, bonded beyond a starter crack a₀ that runs in from one end, the
    /// bottom arm on supports a span 2L apart) is loaded through a rigid lever: a hinge pulls the top arm up at the cracked
    /// end with P·c/L and the lever's saddle pushes it down at mid-span with P·(c + L)/L, P the load at the lever's end a
    /// distance c beyond the saddle. The lever's length sets the mix of the modes, G_II/G = 3(c + L)²/(4(3c − L)² + 3(c + L)²)
    /// for c ≥ L/3, the same for every crack and load. The interface carries Camanho and Dávila's (2002) mixed-mode bilinear
    /// law: one penalty K across and along it, the opening and the slip together δ_m = √(⟨δ_n⟩² + δ_s²), the onset
    /// δ₀ = √(δ₀,I² + (δ₀,II² − δ₀,I²)·B^η) and the toughness Benzeggagh and Kenane's (1996)
    /// G_c = G_Ic + (G_IIc − G_Ic)·B^η, B = δ_s²/δ_m² (the mode II share, as G_II/G for one penalty); the damage never heals
    /// and the arms pressing on each other keep the penalty. The lever's end is moved down step by step (its displacement
    /// δ = (c + L)/L·(−w at the saddle) + c/L·(w at the hinge), held exactly by solving for P); the load, the crack and the
    /// energy absorbed come out at each step.
    /// </summary>
    public sealed class CohesiveMmb
    {
        /// <summary>Half the span (m): the supports at 0 and 2L, the saddle at L, the hinge at 0.</summary>
        public double HalfSpan { get; init; } = 0.1;

        public double Width { get; init; } = 0.02;

        /// <summary>One arm's thickness (m).</summary>
        public double ArmThickness { get; init; } = 0.00198;

        public double Modulus { get; init; } = 150e9;

        public double InitialCrack { get; init; } = 0.07;

        /// <summary>The lever's length c (m) from the saddle to the load; c ≥ L/3 (c = L/3 is pure mode II).</summary>
        public double Lever { get; init; } = 0.0875;

        /// <summary>The interface's mode I and mode II toughness (J/m²).</summary>
        public double ToughnessI { get; init; } = 352;

        public double ToughnessII { get; init; } = 800;

        /// <summary>The Benzeggagh–Kenane exponent η.</summary>
        public double Eta { get; init; } = 2;

        /// <summary>The interface's strength across (Pa).</summary>
        public double StrengthI { get; init; } = 30e6;

        /// <summary>
        /// The interface's shear strength (Pa); NaN: τ₀ = σ₀·√(G_IIc/G_Ic), the one that keeps the mixed law consistent with
        /// one penalty both ways (Turon, Camanho, Costa and Renart 2010): the mode II share the interface fails at is then
        /// the one fracture mechanics gives.
        /// </summary>
        public double StrengthII { get; init; } = double.NaN;

        private double ShearStrength => double.IsNaN(StrengthII) ? StrengthI * Math.Sqrt(ToughnessII / ToughnessI) : StrengthII;

        /// <summary>The interface's stiffness before it fails (Pa/m), across and along.</summary>
        public double Penalty { get; init; } = 1e15;

        public int Elements { get; init; } = 400;

        /// <summary>The secant iterations the last run took, all steps together.</summary>
        public int Iterations { get; private set; }

        private double L => HalfSpan;

        private double BeamFactor => Modulus * Width * Math.Pow(ArmThickness, 3);

        /// <summary>Σ of the modes' factors: G = P²·a²·k/(b²·h³·E), k = 3(3c − L)²/(4L²) + 9(c + L)²/(16L²) (Reeder and Crews 1990).</summary>
        private double ModeFactor => ModeI + ModeII;

        private double ModeI => 3 * Math.Pow(3 * Lever - L, 2) / (4 * L * L);

        private double ModeII => 9 * Math.Pow(Lever + L, 2) / (16 * L * L);

        /// <summary>The mode II share G_II/G the lever gives.</summary>
        public double Mixity => ModeII / ModeFactor;

        /// <summary>The lever c that gives a mode II share B: 2√B·(3c − L) = √(3(1 − B))·(c + L).</summary>
        public static double LeverFor(double mixity, double halfSpan)
        {
            double s = 2 * Math.Sqrt(mixity), t = Math.Sqrt(3 * (1 - mixity));
            return halfSpan * (s + t) / (3 * s - t);
        }

        /// <summary>Benzeggagh and Kenane's toughness at a mode II share B.</summary>
        public double Toughness(double mixity) => ToughnessI + (ToughnessII - ToughnessI) * Math.Pow(mixity, Eta);

        /// <summary>
        /// Beam theory's compliance of the lever's end with a crack a: (c + L)²·L/(4·E·b·h³) for the bonded beam under the saddle,
        /// plus 2a³·k/(3·E·b·h³) for the crack (dC/da = 2b·G/P²).
        /// </summary>
        public double Compliance(double a) => (Math.Pow(Lever + L, 2) * L / 4 + 2 * a * a * a * ModeFactor / 3) / BeamFactor;

        /// <summary>The lever load at which a crack a runs: P = b/a·√(E·h³·G_c(B)/k).</summary>
        public double LefmCritical(double a) => Width / a * Math.Sqrt(Modulus * Math.Pow(ArmThickness, 3) * Toughness(Mixity) / ModeFactor);

        /// <summary>Where the growth turns stable under the lever's displacement: P_c·C rises past a = ∛(3(c + L)²L/(16k)).</summary>
        public double StableFrom => Math.Cbrt(3 * Math.Pow(Lever + L, 2) * L / (16 * ModeFactor));

        /// <summary>The crack fracture mechanics has running at the lever's displacement δ (NaN off its stable range up to L).</summary>
        public double LefmCrack(double deflection)
        {
            double lo = Math.Max(InitialCrack, StableFrom), hi = HalfSpan;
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

        /// <summary>The load on fracture mechanics' curve at a displacement δ (NaN off it).</summary>
        public double LefmLoad(double deflection)
        {
            double a = LefmCrack(deflection);
            return double.IsNaN(a) ? double.NaN : LefmCritical(a);
        }

        /// <summary>
        /// Moves the lever's end down to <paramref name="maxDeflection"/> in <paramref name="steps"/> steps: (displacement,
        /// load, crack length, energy the interface absorbed, and the work its tractions have taken across it and along it so
        /// far) at each. Between two moments of steady growth the shear work's share of both is the mode II share the
        /// interface failed at.
        /// </summary>
        public List<(double Deflection, double Force, double Crack, double Dissipated, double OpeningWork, double ShearWork)> Run(double maxDeflection, int steps)
        {
            if (Lever < HalfSpan / 3) throw new ArgumentOutOfRangeException(nameof(Lever), "c ≥ L/3");
            int ne = Elements, nn = ne + 1, dofs = 6 * nn;
            double span = 2 * HalfSpan, le = span / ne, h = ArmThickness, b = Width;
            double[] gxi = { -Math.Sqrt(0.6), 0, Math.Sqrt(0.6) }, gw = { 5.0 / 9, 8.0 / 9, 5.0 / 9 };
            var reach = new double[3 * ne];
            var share = new double[3 * ne];   // each point's mode II share, as it last opened
            var opened = new double[6 * ne];   // each point's opening and slip, and its tractions, at the last step
            var traction = new double[6 * ne];
            double openingWork = 0, shearWork = 0;
            var u = new double[dofs];
            int hinge = 1, saddle = 6 * (ne / 2) + 1;   // the top arm's w at the cracked end and at mid-span (ne even)
            var g = new double[dofs];
            g[hinge] = Lever / HalfSpan;
            g[saddle] = -(Lever + HalfSpan) / HalfSpan;
            var held = new Dictionary<int, double> { [4] = 0, [6 * ne + 4] = 0, [6 * ne + 3] = 0 };   // the bottom arm on its supports, still along at one
            const int band = 11;
            Iterations = 0;
            var k = new double[dofs, 2 * band + 1];
            var list = new List<(double, double, double, double, double, double)>();
            for (int step = 1; step <= steps; step++)
            {
                double deflection = maxDeflection * step / steps, force = 0;
                for (int it = 0; it < 200; it++)
                {
                    Iterations++;
                    Array.Clear(k, 0, k.Length);
                    for (int e = 0; e < ne; e++)
                    {
                        var ke = Element(e, le, h, b, gxi, gw, reach, share, u);
                        int a0 = 6 * e;
                        for (int i = 0; i < 12; i++)
                            for (int j = 0; j < 12; j++) k[a0 + i, band + j - i] += ke[i, j];
                    }

                    // the secant system K·u = P·g with gᵀu = δ: u = P·x, K·x = g, P = δ/(gᵀx)
                    var x = CohesiveEnf.SolveBand(k, (double[])g.Clone(), band, new Dictionary<int, double>(held));
                    double gx = 0;
                    for (int i = 0; i < dofs; i++) gx += g[i] * x[i];
                    force = deflection / gx;
                    double change = 0, scale = 1e-12;
                    for (int i = 0; i < dofs; i++)
                    {
                        double next = force * x[i];
                        change = Math.Max(change, Math.Abs(next - u[i]));
                        scale = Math.Max(scale, Math.Abs(next));
                        u[i] = next;
                    }

                    if (change < 1e-9 * scale && it > 0) break;
                }

                // commit the interface's history; the crack; the work its tractions took across and along it (the trapezoid
                // over the step), and what it absorbed: that work less what it would give back unloading on its secant
                double crack = InitialCrack, recoverable = 0;
                for (int e = 0; e < ne; e++)
                    for (int p = 0; p < 3; p++)
                    {
                        double x = (e + 0.5 + 0.5 * gxi[p]) * le;
                        if (x < InitialCrack) continue;
                        int gp = 3 * e + p;
                        var (dm, mix) = Separation(u, 6 * e, gxi[p], le, h);
                        bool failed = reach[gp] > 0 && reach[gp] >= Law(share[gp]).Df;
                        if (!failed)
                        {
                            // the share it opens at, kept once it has failed (its arms then open as they like)
                            if (dm > 0) share[gp] = mix;
                            reach[gp] = Math.Max(reach[gp], dm);
                        }

                        var (d0, df, _) = Law(share[gp]);
                        if (reach[gp] >= df && x < HalfSpan) crack = Math.Max(crack, x);
                        double d = CohesiveDcb.Damage(reach[gp], d0, df);
                        double gap = CohesiveEnf.Dot(CohesiveEnf.GapRow(gxi[p], le), u, 6 * e), slip = CohesiveEnf.Dot(CohesiveEnf.SlipRow(gxi[p], le, h), u, 6 * e);
                        double sigma = (gap > 0 ? 1 - d : 1) * Penalty * gap, tau = (1 - d) * Penalty * slip, area = b * gw[p] * le / 2;
                        openingWork += 0.5 * (traction[2 * gp] + sigma) * (gap - opened[2 * gp]) * area;
                        shearWork += 0.5 * (traction[2 * gp + 1] + tau) * (slip - opened[2 * gp + 1]) * area;
                        (opened[2 * gp], opened[2 * gp + 1], traction[2 * gp], traction[2 * gp + 1]) = (gap, slip, sigma, tau);
                        recoverable += 0.5 * (sigma * gap + tau * slip) * area;
                    }

                list.Add((deflection, force, crack, openingWork + shearWork - recoverable, openingWork, shearWork));
            }

            return list;
        }

        /// <summary>The mixed law at a mode II share: its onset δ₀, its end δ_f = 2G_c/(K·δ₀) and its toughness G_c.</summary>
        private (double D0, double Df, double Gc) Law(double mixity)
        {
            double b = Math.Pow(mixity, Eta), d0i = StrengthI / Penalty, d0ii = ShearStrength / Penalty;
            double d0 = Math.Sqrt(d0i * d0i + (d0ii * d0ii - d0i * d0i) * b), gc = Toughness(mixity);
            return (d0, 2 * gc / (Penalty * d0), gc);
        }

        /// <summary>The separation δ_m = √(⟨δ_n⟩² + δ_s²) at ξ and its mode II share δ_s²/δ_m².</summary>
        private static (double Dm, double Mixity) Separation(double[] u, int at, double xi, double le, double h)
        {
            double s = CohesiveEnf.Dot(CohesiveEnf.SlipRow(xi, le, h), u, at), n = Math.Max(0, CohesiveEnf.Dot(CohesiveEnf.GapRow(xi, le), u, at));
            double m2 = s * s + n * n;
            return (Math.Sqrt(m2), m2 > 0 ? s * s / m2 : 0);
        }

        /// <summary>One element's stiffness (12 dofs: u, w, w' of the top arm then the bottom at each end) with the interface's secant stiffness under it.</summary>
        private double[,] Element(int e, double le, double h, double b, double[] gxi, double[] gw, double[] reach, double[] share, double[] u)
        {
            var ke = new double[12, 12];
            double ea = Modulus * b * h, ei = Modulus * b * h * h * h / 12, c = ei / (le * le * le);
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
                int[] bend = { o + 1, o + 2, 6 + o + 1, 6 + o + 2 };
                ke[o, o] += ea / le;
                ke[6 + o, 6 + o] += ea / le;
                ke[o, 6 + o] -= ea / le;
                ke[6 + o, o] -= ea / le;
                for (int i = 0; i < 4; i++)
                    for (int j = 0; j < 4; j++) ke[bend[i], bend[j]] += kb[i, j];
            }

            for (int p = 0; p < 3; p++)
            {
                double xi = gxi[p], x = (e + 0.5 + 0.5 * xi) * le;
                var bs = CohesiveEnf.SlipRow(xi, le, h);
                var bn = CohesiveEnf.GapRow(xi, le);
                double weight = b * gw[p] * le / 2, gap = CohesiveEnf.Dot(bn, u, 6 * e);
                double ks = 0, kn = Penalty;
                if (x >= InitialCrack)
                {
                    int gp = 3 * e + p;
                    var (dm, mix) = Separation(u, 6 * e, xi, le, h);
                    bool failed = reach[gp] > 0 && reach[gp] >= Law(share[gp]).Df;
                    var (d0, df, _) = Law(failed || dm <= 0 ? share[gp] : mix);
                    double d = failed ? 1 : CohesiveDcb.Damage(Math.Max(reach[gp], dm), d0, df);
                    ks = (1 - d) * Penalty;
                    if (gap > 0) kn = (1 - d) * Penalty;   // pressing in, the arms keep the penalty
                }
                else if (gap > 0) kn = 0;   // in the starter crack the arms only press on each other

                for (int i = 0; i < 12; i++)
                    for (int j = 0; j < 12; j++) ke[i, j] += weight * (ks * bs[i] * bs[j] + kn * bn[i] * bn[j]);
            }

            return ke;
        }
    }
}
