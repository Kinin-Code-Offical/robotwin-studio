using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>[kompozit-2] How a flat panel's edge is held.</summary>
    public enum PanelEdge
    {
        /// <summary>Nothing holds it.</summary>
        Free,

        /// <summary>
        /// Simply supported as Navier's solution has it: the deflection, the in-plane movement along the edge and the turn of the
        /// normal along the edge held; the movement across the edge and the turn about it free.
        /// </summary>
        Simple,

        /// <summary>All five held.</summary>
        Clamped
    }

    /// <summary>
    /// [kompozit-2] A flat rectangular laminate panel by four-node shell elements of first-order shear deformation
    /// (Mindlin–Reissner): at each node the in-plane movements u, v, the deflection w and the normal's turns φx, φy
    /// (u = u₀ + z·φx, v = v₀ + z·φy, γxz = ∂w/∂x + φx, γyz = ∂w/∂y + φy). Stretching and bending go through the laminate's
    /// A, B and D; the transverse shear through its A44, A45, A55, taken by MITC4 (Dvorkin and Bathe 1984) from the middles of
    /// the element's edges so that a thin panel does not lock. Solved by a banded Cholesky (the nodes row by row). Design:
    /// docs/gelistirici/tasarim/kompozit-2.md.
    /// </summary>
    public sealed class LaminateShell
    {
        public const int Dofs = 5;

        private readonly Laminate _laminate;
        private readonly double[,] _abd, _shear;
        private readonly double _a, _b;
        private readonly int _nx, _ny;
        private readonly double[] _load;
        private readonly bool[] _held;

        /// <summary>A panel <paramref name="width"/> × <paramref name="height"/> (m, along x and y) of <paramref name="nx"/> × <paramref name="ny"/> elements.</summary>
        public LaminateShell(Laminate laminate, double width, double height, int nx, int ny)
        {
            if (nx < 1 || ny < 1) throw new ArgumentOutOfRangeException(nameof(nx), "at least one element each way");
            _laminate = laminate;
            _abd = laminate.Abd();
            _shear = laminate.TransverseShear();
            _a = width;
            _b = height;
            _nx = nx;
            _ny = ny;
            _load = new double[Nodes * Dofs];
            _held = new bool[Nodes * Dofs];
        }

        public int Nodes => (_nx + 1) * (_ny + 1);

        /// <summary>
        /// A weak spring to the ground on every in-plane freedom (u, v) not held, as a share of the largest in-plane stiffness
        /// of a node (0: none). It holds the in-plane movements no edge holds (two opposite edges simply supported leave the
        /// panel free to slide along them) which a load across the panel does not reach; at a billionth it changes no
        /// deflection or stress that counts.
        /// </summary>
        public double InPlaneSpring { get; set; }

        public int Node(int i, int j) => j * (_nx + 1) + i;

        public (double X, double Y) Position(int node) => (node % (_nx + 1) * _a / _nx, node / (_nx + 1) * _b / _ny);

        /// <summary>The panel's edges held: at x = 0, x = width, y = 0 and y = height.</summary>
        public void Hold(PanelEdge left, PanelEdge right, PanelEdge bottom, PanelEdge top)
        {
            void Edge(PanelEdge how, bool alongY, Func<int, int> node, int count)
            {
                if (how == PanelEdge.Free) return;
                for (int k = 0; k < count; k++)
                {
                    int n = node(k) * Dofs;
                    if (how == PanelEdge.Clamped)
                    {
                        for (int d = 0; d < Dofs; d++) _held[n + d] = true;
                        continue;
                    }

                    // simple: w, the movement along the edge and the turn of the normal along it
                    _held[n + 2] = true;
                    _held[n + (alongY ? 1 : 0)] = true;
                    _held[n + (alongY ? 4 : 3)] = true;
                }
            }

            Edge(left, true, k => Node(0, k), _ny + 1);
            Edge(right, true, k => Node(_nx, k), _ny + 1);
            Edge(bottom, false, k => Node(k, 0), _nx + 1);
            Edge(top, false, k => Node(k, _ny), _nx + 1);
        }

        /// <summary>Holds one of a node's five freedoms (0 u, 1 v, 2 w, 3 φx, 4 φy).</summary>
        public void Hold(int node, int dof) => _held[node * Dofs + dof] = true;

        /// <summary>A pressure along +z over the panel (Pa), spread to the nodes as the elements' shape functions weigh it (3 × 3 Gauss points).</summary>
        public void Pressure(Func<double, double, double> q)
        {
            double hx = _a / _nx, hy = _b / _ny;
            var g = new[] { -Math.Sqrt(0.6), 0, Math.Sqrt(0.6) };
            var wg = new[] { 5.0 / 9, 8.0 / 9, 5.0 / 9 };
            for (int ej = 0; ej < _ny; ej++)
            for (int ei = 0; ei < _nx; ei++)
                for (int p = 0; p < 3; p++)
                for (int r = 0; r < 3; r++)
                {
                    double xi = g[p], eta = g[r], x = (ei + (xi + 1) / 2) * hx, y = (ej + (eta + 1) / 2) * hy;
                    double f = q(x, y) * wg[p] * wg[r] * hx * hy / 4;
                    var corners = Corners(ei, ej);
                    for (int c = 0; c < 4; c++) _load[corners[c] * Dofs + 2] += f * Shape(c, xi, eta);
                }
        }

        /// <summary>A force at a node (N): its x, y and z parts.</summary>
        public void Force(int node, double fx, double fy, double fz)
        {
            _load[node * Dofs] += fx;
            _load[node * Dofs + 1] += fy;
            _load[node * Dofs + 2] += fz;
        }

        /// <summary>A generalised force on one of a node's freedoms (N on u, v, w; N·m on φx, φy: an edge moment Mx is work on φx).</summary>
        public void Load(int node, int dof, double value) => _load[node * Dofs + dof] += value;

        /// <summary>
        /// An element's midplane strains and curvatures at its middle (ε⁰x, ε⁰y, γ⁰xy, κx, κy, κxy), as
        /// <see cref="Laminate.Response"/> gives them for resultants.
        /// </summary>
        public double[] Response(int ei, int ej)
        {
            double jx = _a / _nx / 2, jy = _b / _ny / 2;
            var r = new double[6];
            var corners = Corners(ei, ej);
            for (int c = 0; c < 4; c++)
            {
                double nx = 0.25 * Sx[c] / jx, ny = 0.25 * Sy[c] / jy;
                int at = corners[c] * Dofs;
                double u = Solution[at], v = Solution[at + 1], px = Solution[at + 3], py = Solution[at + 4];
                r[0] += nx * u;
                r[1] += ny * v;
                r[2] += ny * u + nx * v;
                r[3] += nx * px;
                r[4] += ny * py;
                r[5] += ny * px + nx * py;
            }

            return r;
        }

        /// <summary>An element's ply stresses at its middle and its first ply to fail, by the laminate's own criteria (<see cref="Laminate.PlyStresses"/>).</summary>
        public (System.Collections.Generic.List<(int Ply, double Z, double S1, double S2, double T12)> Stresses, int FirstPly, double Reserve) PlyStresses(int ei, int ej) =>
            _laminate.PlyStresses(Response(ei, ej));

        /// <summary>The nodes' freedoms after solving: (u, v, w, φx, φy) per node.</summary>
        public double[] Solution { get; private set; } = Array.Empty<double>();

        /// <summary>The deflection at a node.</summary>
        public double W(int node) => Solution[node * Dofs + 2];

        private int[] Corners(int ei, int ej) => new[] { Node(ei, ej), Node(ei + 1, ej), Node(ei + 1, ej + 1), Node(ei, ej + 1) };

        private static readonly int[] Sx = { -1, 1, 1, -1 }, Sy = { -1, -1, 1, 1 };

        private static double Shape(int c, double xi, double eta) => 0.25 * (1 + Sx[c] * xi) * (1 + Sy[c] * eta);

        /// <summary>
        /// The element's stiffness (20 × 20; node by node, five freedoms each) for a rectangle hx × hy: membrane, coupling and
        /// bending at 2 × 2 Gauss points; the transverse shear by MITC4's assumed strains.
        /// </summary>
        internal double[,] ElementStiffness(double hx, double hy)
        {
            var k = new double[20, 20];
            double jx = hx / 2, jy = hy / 2, det = jx * jy, gp = 1 / Math.Sqrt(3);
            foreach (double xi in new[] { -gp, gp })
            foreach (double eta in new[] { -gp, gp })
            {
                // generalised strains (ε⁰x, ε⁰y, γ⁰xy, κx, κy, κxy) and (γyz, γxz) per freedom
                var b = new double[6, 20];
                var s = new double[2, 20];
                for (int c = 0; c < 4; c++)
                {
                    double nx = 0.25 * Sx[c] * (1 + Sy[c] * eta) / jx, ny = 0.25 * Sy[c] * (1 + Sx[c] * xi) / jy;
                    int u = c * 5, v = u + 1, px = u + 3, py = u + 4;
                    b[0, u] = nx;
                    b[1, v] = ny;
                    b[2, u] = ny;
                    b[2, v] = nx;
                    b[3, px] = nx;
                    b[4, py] = ny;
                    b[5, px] = ny;
                    b[5, py] = nx;
                }

                // MITC4: γ along ξ tied at the middles of the edges η = ∓1, along η at ξ = ∓1, each as w's slope plus the normal's turn there
                for (int c = 0; c < 4; c++)
                {
                    int w = c * 5 + 2, px = c * 5 + 3, py = c * 5 + 4;
                    // γxz = γ_ξ / jx from the edges η = −1 and +1 (ξ = 0 there), interpolated along η
                    foreach (int edge in new[] { -1, 1 })
                    {
                        double weight = 0.5 * (1 + edge * eta);
                        double dndxi = 0.25 * Sx[c] * (1 + Sy[c] * edge), n = 0.25 * (1 + Sy[c] * edge);
                        s[1, w] += weight * dndxi / jx;
                        s[1, px] += weight * n;
                    }

                    // γyz = γ_η / jy from the edges ξ = −1 and +1 (η = 0 there), interpolated along ξ
                    foreach (int edge in new[] { -1, 1 })
                    {
                        double weight = 0.5 * (1 + edge * xi);
                        double dndeta = 0.25 * Sy[c] * (1 + Sx[c] * edge), n = 0.25 * (1 + Sx[c] * edge);
                        s[0, w] += weight * dndeta / jy;
                        s[0, py] += weight * n;
                    }
                }

                for (int i = 0; i < 20; i++)
                for (int j = 0; j < 20; j++)
                {
                    double sum = 0;
                    for (int p = 0; p < 6; p++)
                    {
                        if (b[p, i] == 0) continue;
                        for (int q = 0; q < 6; q++) sum += b[p, i] * _abd[p, q] * b[q, j];
                    }

                    for (int p = 0; p < 2; p++)
                    {
                        if (s[p, i] == 0) continue;
                        for (int q = 0; q < 2; q++) sum += s[p, i] * _shear[p, q] * s[q, j];
                    }

                    k[i, j] += sum * det;
                }
            }

            return k;
        }

        /// <summary>Assembles, holds the held freedoms and solves; the panel's freedoms are in <see cref="Solution"/>.</summary>
        public double[] Solve()
        {
            int n = Nodes * Dofs, band = (_nx + 3) * Dofs;   // a node's farthest neighbour is a row and a node on: (nx + 2)·5 + 4 freedoms
            var kb = new double[n, band + 1];               // kb[i, j - i] for j ≥ i
            var ke = ElementStiffness(_a / _nx, _b / _ny);
            for (int ej = 0; ej < _ny; ej++)
            for (int ei = 0; ei < _nx; ei++)
            {
                var corners = Corners(ei, ej);
                for (int ci = 0; ci < 4; ci++)
                for (int di = 0; di < Dofs; di++)
                {
                    int gi = corners[ci] * Dofs + di;
                    for (int cj = 0; cj < 4; cj++)
                    for (int dj = 0; dj < Dofs; dj++)
                    {
                        int gj = corners[cj] * Dofs + dj;
                        if (gj < gi) continue;
                        kb[gi, gj - gi] += ke[ci * Dofs + di, cj * Dofs + dj];
                    }
                }
            }

            if (InPlaneSpring > 0)
            {
                double most = 0;
                for (int i = 0; i < n; i++)
                    if (i % Dofs < 2) most = Math.Max(most, kb[i, 0]);
                for (int i = 0; i < n; i++)
                    if (i % Dofs < 2 && !_held[i]) kb[i, 0] += InPlaneSpring * most;
            }

            var f = (double[])_load.Clone();
            for (int i = 0; i < n; i++)
            {
                if (!_held[i]) continue;
                for (int d = 0; d <= band; d++) kb[i, d] = 0;
                for (int d = 1; d <= band && i - d >= 0; d++) kb[i - d, d] = 0;
                kb[i, 0] = 1;
                f[i] = 0;
            }

            Solution = BandCholesky(kb, f, band);
            return Solution;
        }

        /// <summary>Solves a symmetric positive band system (upper band stored by rows) by Cholesky.</summary>
        internal static double[] BandCholesky(double[,] kb, double[] f, int band)
        {
            int n = f.Length;
            for (int i = 0; i < n; i++)
            {
                double d = kb[i, 0];
                for (int k = Math.Max(0, i - band); k < i; k++) d -= kb[k, i - k] * kb[k, i - k];
                if (!(d > 0)) throw new InvalidOperationException("the panel is not held: its stiffness is singular (free to move or turn as a whole)");
                d = Math.Sqrt(d);
                kb[i, 0] = d;
                for (int j = i + 1; j <= Math.Min(n - 1, i + band); j++)
                {
                    double s = kb[i, j - i];
                    for (int k = Math.Max(0, j - band); k < i; k++) s -= kb[k, i - k] * kb[k, j - k];
                    kb[i, j - i] = s / d;
                }
            }

            var y = new double[n];
            for (int i = 0; i < n; i++)
            {
                double s = f[i];
                for (int k = Math.Max(0, i - band); k < i; k++) s -= kb[k, i - k] * y[k];
                y[i] = s / kb[i, 0];
            }

            var x = new double[n];
            for (int i = n - 1; i >= 0; i--)
            {
                double s = y[i];
                for (int j = i + 1; j <= Math.Min(n - 1, i + band); j++) s -= kb[i, j - i] * x[j];
                x[i] = s / kb[i, 0];
            }

            return x;
        }
    }
}
