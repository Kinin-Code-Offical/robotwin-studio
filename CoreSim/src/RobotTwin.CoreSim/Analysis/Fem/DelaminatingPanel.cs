using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [kompozit-2] A flat panel of two sublaminates bonded by a cohesive interface, where it delaminates: two layers of
    /// <see cref="LaminateShell"/> elements on one grid of nodes (ten freedoms a node, the lower layer's five then the upper's),
    /// and between them at each node the interface over the node's share of the area (Lobatto's rule: the separations at the
    /// nodes). The separation is the upper layer's lower face less the lower layer's upper face: across, uᵤ − hᵤ/2·φxᵤ − (uₗ +
    /// hₗ/2·φxₗ) and likewise along y; opening, wᵤ − wₗ. The interface's law is bilinear (Camanho and Dávila 2002): stiff (K₀) to
    /// its onset, then softening to nothing; mixed opening and sliding by their effective separation, the onset by the strengths
    /// and the toughness by Benzeggagh and Kenane's law; the damage never heals, and pressing the layers together keeps K₀
    /// (contact). Loaded by set displacements step by step and solved by Newton–Raphson on the interface's consistent
    /// tangent (the secant where the softening leaves the whole not positive). Design: docs/gelistirici/tasarim/kompozit-2.md.
    /// </summary>
    public sealed class DelaminatingPanel
    {
        public const int Dofs = 10;

        private readonly double _a, _b, _hLower, _hUpper;
        private readonly int _nx, _ny;
        private readonly double[,] _kLower, _kUpper;
        private readonly bool[] _bonded;
        private readonly double[] _area, _reach;
        private readonly Dictionary<int, double> _set = new Dictionary<int, double>();
        private readonly double[] _load;

        public DelaminatingPanel(Laminate lower, Laminate upper, double width, double height, int nx, int ny)
        {
            _a = width;
            _b = height;
            _nx = nx;
            _ny = ny;
            _hLower = lower.Thickness;
            _hUpper = upper.Thickness;
            _kLower = new LaminateShell(lower, width, height, nx, ny).ElementStiffness(width / nx, height / ny);
            _kUpper = new LaminateShell(upper, width, height, nx, ny).ElementStiffness(width / nx, height / ny);
            int nodes = (nx + 1) * (ny + 1);
            _bonded = new bool[nodes];
            _area = new double[nodes];
            _reach = new double[nodes];
            _load = new double[nodes * Dofs];
            double cell = width / nx * height / ny / 4;
            for (int j = 0; j < ny; j++)
            for (int i = 0; i < nx; i++)
                foreach (var (di, dj) in new[] { (0, 0), (1, 0), (1, 1), (0, 1) })
                    _area[Node(i + di, j + dj)] += cell;
            for (int n = 0; n < nodes; n++) _bonded[n] = true;
        }

        /// <summary>Mode I and mode II toughness (J/m²), strengths (Pa), the stiffness before onset (Pa/m) and B–K's exponent.</summary>
        public double ToughnessI { get; init; } = 352;

        public double ToughnessII { get; init; } = 1002;

        public double StrengthI { get; init; } = 30e6;

        public double StrengthII { get; init; } = 60e6;

        public double Penalty { get; init; } = 1e15;

        public double BkExponent { get; init; } = 1.45;

        public int Nodes => (_nx + 1) * (_ny + 1);

        public int Node(int i, int j) => j * (_nx + 1) + i;

        public (double X, double Y) Position(int node) => (node % (_nx + 1) * _a / _nx, node / (_nx + 1) * _b / _ny);

        /// <summary>Where the layers are not bonded at all (a starter crack, a release film).</summary>
        public void Unbond(Func<double, double, bool> where)
        {
            for (int n = 0; n < Nodes; n++)
            {
                var (x, y) = Position(n);
                if (where(x, y)) _bonded[n] = false;
            }
        }

        /// <summary>Sets a freedom (0–4 the lower layer's u, v, w, φx, φy; 5–9 the upper's) to a value for the steps to come.</summary>
        public void Set(int node, int dof, double value) => _set[node * Dofs + dof] = value;

        /// <summary>A generalised force on a freedom.</summary>
        public void Load(int node, int dof, double value) => _load[node * Dofs + dof] += value;

        public double[] Solution { get; private set; } = Array.Empty<double>();

        /// <summary>The force the set freedoms took in the last solve, by freedom.</summary>
        public Dictionary<int, double> Reactions { get; } = new Dictionary<int, double>();

        /// <summary>How many secant iterations the last solve took.</summary>
        public int Iterations { get; private set; }

        /// <summary>A node's separation: across along x and y, and opening.</summary>
        private (double X, double Y, double Z) Separation(double[] u, int n)
        {
            int l = n * Dofs, up = l + 5;
            return (u[up] - _hUpper / 2 * u[up + 3] - (u[l] + _hLower / 2 * u[l + 3]),
                    u[up + 1] - _hUpper / 2 * u[up + 4] - (u[l + 1] + _hLower / 2 * u[l + 4]),
                    u[up + 2] - u[l + 2]);
        }

        /// <summary>
        /// The law at a separation and the largest effective one so far: the damage and, for the mixed mode the separation has,
        /// its onset and final effective separations (Camanho and Dávila 2002, B–K toughness).
        /// </summary>
        private (double Damage, double Onset, double Final) Law(double sx, double sy, double sz, double reach)
        {
            double shear = Math.Sqrt(sx * sx + sy * sy), open = Math.Max(0, sz);
            double n0 = StrengthI / Penalty, s0 = StrengthII / Penalty;
            double onset, final;
            if (open > 0)
            {
                double beta = shear / open, m2 = beta * beta / (1 + beta * beta);
                onset = n0 * s0 * Math.Sqrt((1 + beta * beta) / (s0 * s0 + beta * beta * n0 * n0));
                double gc = ToughnessI + (ToughnessII - ToughnessI) * Math.Pow(m2, BkExponent);
                final = 2 * gc / (Penalty * onset);
            }
            else
            {
                onset = s0;
                final = 2 * ToughnessII / StrengthII;
            }

            if (reach <= onset) return (0, onset, final);
            double d = reach >= final ? 1 : final * (reach - onset) / (reach * (final - onset));
            return (Math.Max(0, Math.Min(1, d)), onset, final);
        }

        private static double Effective(double sx, double sy, double sz) => Math.Sqrt(sx * sx + sy * sy + Math.Max(0, sz) * Math.Max(0, sz));

        /// <summary>
        /// Solves for the loads and set values now by Newton–Raphson on the interface's consistent tangent (where the softening
        /// leaves the whole not positive, that step takes the secant stiffness instead), then keeps the separations reached: the
        /// damage never heals. Returns the freedoms.
        /// </summary>
        public double[] Solve(int most = 60)
        {
            int n = Nodes * Dofs, band = (_nx + 3) * Dofs;
            var u = Solution.Length == n ? (double[])Solution.Clone() : new double[n];
            Iterations = 0;
            for (int it = 1; it <= most; it++)
            {
                Iterations = it;
                double[]? du;
                var (kt, internalForce) = Assemble(u, band, true);
                var residual = new double[n];
                double unbalanced = 0, held = 1e-30;
                for (int i = 0; i < n; i++)
                {
                    residual[i] = _load[i] - internalForce[i];
                    if (_set.ContainsKey(i)) held = Math.Max(held, Math.Abs(residual[i]));
                    else unbalanced = Math.Max(unbalanced, Math.Abs(residual[i]));
                }

                // stood: what is left unbalanced at the free freedoms a ten-thousandth of what the held ones carry (nodes at the
                // onset of softening chatter between loading and unloading below that)
                if (it > 1 && unbalanced < 1e-4 * held) break;
                du = Step(kt, residual, u, band);
                if (du == null)
                {
                    var (ks, _) = Assemble(u, band, false);
                    du = Step(ks, residual, u, band)!;
                }

                double change = 0, scale = 1e-15;
                for (int i = 0; i < n; i++)
                {
                    u[i] += du[i];
                    change = Math.Max(change, Math.Abs(du[i]));
                    scale = Math.Max(scale, Math.Abs(u[i]));
                }

                if (change < 1e-12 * scale) break;
            }

            Solution = u;
            var (_, final) = Assemble(u, band, false);
            Reactions.Clear();
            foreach (var (dof, _) in _set) Reactions[dof] = final[dof] - _load[dof];
            for (int node = 0; node < Nodes; node++)
            {
                if (!_bonded[node]) continue;
                var (sx, sy, sz) = Separation(u, node);
                _reach[node] = Math.Max(_reach[node], Effective(sx, sy, sz));
            }

            return u;
        }

        /// <summary>A Newton step: the set freedoms moved to their values, the others by K·Δu = r; null where K is not positive.</summary>
        private double[]? Step(double[,] kb, double[] residual, double[] u, int band)
        {
            int n = residual.Length;
            var f = (double[])residual.Clone();
            foreach (var (dof, value) in _set)
            {
                double move = value - u[dof];
                for (int d = 0; d <= band; d++)
                {
                    if (dof + d < n) f[dof + d] -= kb[dof, d] * move;
                    if (d > 0 && dof - d >= 0) f[dof - d] -= kb[dof - d, d] * move;
                }
            }

            foreach (var (dof, value) in _set)
            {
                for (int d = 0; d <= band; d++) kb[dof, d] = 0;
                for (int d = 1; d <= band && dof - d >= 0; d++) kb[dof - d, d] = 0;
                kb[dof, 0] = 1;
                f[dof] = value - u[dof];
            }

            try
            {
                return LaminateShell.BandCholesky(kb, f, band);
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        /// <summary>The energy the interface has taken (J): at each node its share of the area × what its law has dissipated.</summary>
        public double Dissipated()
        {
            double total = 0;
            for (int node = 0; node < Nodes; node++)
            {
                if (!_bonded[node] || _reach[node] <= 0) continue;
                var (sx, sy, sz) = Separation(Solution, node);
                var (d, onset, final) = Law(sx, sy, sz, _reach[node]);
                if (d <= 0) continue;
                double gc = Penalty * onset * final / 2;
                double reach = Math.Min(_reach[node], final), peak = Penalty * onset, t = peak * (final - reach) / (final - onset);
                double under = 0.5 * peak * onset + 0.5 * (peak + t) * (reach - onset), kept = 0.5 * t * reach;
                total += (_reach[node] >= final ? gc : under - kept) * _area[node];
            }

            return total;
        }

        /// <summary>The area (m²) where the interface has fully failed.</summary>
        public double Failed()
        {
            double area = 0;
            for (int node = 0; node < Nodes; node++)
            {
                if (!_bonded[node] || _reach[node] <= 0) continue;
                var (sx, sy, sz) = Separation(Solution, node);
                if (Law(sx, sy, sz, _reach[node]).Damage >= 1) area += _area[node];
            }

            return area;
        }

        private static double Row(double[,] kb, double[] u, int i, int band)
        {
            double s = 0;
            for (int d = 0; d <= band && i + d < u.Length; d++) s += kb[i, d] * u[i + d];
            for (int d = 1; d <= band && i - d >= 0; d++) s += kb[i - d, d] * u[i - d];
            return s;
        }

        /// <summary>
        /// The stiffness (band) and the internal forces at a state: the two layers' elements, and at each bonded node the interface,
        /// its tractions (1 − d)·K₀·δ (pressing together: K₀·δ) and, with <paramref name="tangent"/>, their consistent tangent where
        /// it is softening: (1 − d)·K₀·I − K₀·d′·δ·δᵀ/δm; else the secant (1 − d)·K₀.
        /// </summary>
        private (double[,] Stiffness, double[] Internal) Assemble(double[] u, int band, bool tangent)
        {
            int n = Nodes * Dofs;
            var kb = new double[n, band + 1];
            var internalForce = new double[n];
            for (int ej = 0; ej < _ny; ej++)
            for (int ei = 0; ei < _nx; ei++)
            {
                int[] corners = { Node(ei, ej), Node(ei + 1, ej), Node(ei + 1, ej + 1), Node(ei, ej + 1) };
                for (int layer = 0; layer < 2; layer++)
                {
                    var ke = layer == 0 ? _kLower : _kUpper;
                    for (int ci = 0; ci < 4; ci++)
                    for (int di = 0; di < 5; di++)
                    {
                        int gi = corners[ci] * Dofs + layer * 5 + di;
                        for (int cj = 0; cj < 4; cj++)
                        for (int dj = 0; dj < 5; dj++)
                        {
                            int gj = corners[cj] * Dofs + layer * 5 + dj;
                            double k = ke[ci * 5 + di, cj * 5 + dj];
                            internalForce[gi] += k * u[gj];
                            if (gj >= gi) kb[gi, gj - gi] += k;
                        }
                    }
                }
            }

            for (int node = 0; node < Nodes; node++)
            {
                if (!_bonded[node]) continue;
                var (sx, sy, sz) = Separation(u, node);
                double m = Effective(sx, sy, sz), reach = Math.Max(_reach[node], m);
                var (d, onset, final) = Law(sx, sy, sz, reach);
                double area = _area[node], open = sz > 0 ? 1 - d : 1;
                int l = node * Dofs, up = l + 5;
                // the separation's three parts as combinations of the node's freedoms
                var parts = new[]
                {
                    new[] { (up, 1.0), (up + 3, -_hUpper / 2), (l, -1.0), (l + 3, -_hLower / 2) },
                    new[] { (up + 1, 1.0), (up + 4, -_hUpper / 2), (l + 1, -1.0), (l + 4, -_hLower / 2) },
                    new[] { (up + 2, 1.0), (l + 2, -1.0) }
                };
                var sep = new[] { sx, sy, sz };
                var t = new[] { (1 - d) * Penalty * sx, (1 - d) * Penalty * sy, open * Penalty * sz };
                var dmat = new double[3, 3];
                dmat[0, 0] = dmat[1, 1] = (1 - d) * Penalty;
                dmat[2, 2] = open * Penalty;
                bool softening = tangent && m >= _reach[node] && m > onset && m < final;
                if (softening)
                {
                    double slope = final * onset / (m * m * (final - onset));   // ∂d/∂δm
                    var e = new[] { sx, sy, Math.Max(0, sz) };
                    for (int a = 0; a < 3; a++)
                        for (int b = 0; b < 3; b++) dmat[a, b] -= Penalty * slope * sep[a] * e[b] / m * (a == 2 && sz <= 0 ? 0 : 1);
                }

                for (int a = 0; a < 3; a++)
                {
                    foreach (var (i, ci) in parts[a]) internalForce[i] += ci * t[a] * area;
                    for (int b = 0; b < 3; b++)
                    {
                        double k = dmat[a, b] * area;
                        if (k == 0) continue;
                        foreach (var (i, ci) in parts[a])
                            foreach (var (j, cj) in parts[b])
                                if (j >= i) kb[i, j - i] += k * ci * cj;   // (the lower triangle mirrors the upper one)
                    }
                }
            }

            return (kb, internalForce);
        }
    }
}
