using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [topoloji] Minimum-compliance topology optimisation in 2D by SIMP, as Andreassen, Clausen, Schevenels, Lazarov and
    /// Sigmund's 88-line code (2011, after Sigmund's 99 lines of 2001): a grid of unit bilinear plane-stress elements,
    /// each of stiffness E_min + xᵖ·(E₀ − E_min), the compliance c = UᵀKU and its sensitivity −p·xᵖ⁻¹·(E₀ − E_min)·uᵀk₀u,
    /// a sensitivity filter (Sigmund's) or a density filter (Bruns and Tortorelli's) over a cone of radius r_min, and the
    /// optimality-criteria update (move 0.2, the volume's multiplier by bisection) until no density moves more than 0.01.
    /// Elements numbered column by column from the top-left, nodes likewise (as the code's edofMat); the solve is a banded
    /// Cholesky of the global stiffness.
    /// </summary>
    public sealed class Simp2D
    {
        private readonly double[,] _ke;
        private readonly int[][] _edof;
        private readonly List<(int Element, double Weight)>[] _h;
        private readonly double[] _hs;

        public Simp2D(int nelx, int nely, double volumeFraction, double penalty, double filterRadius, bool densityFilter, double poisson = 0.3)
        {
            Nelx = nelx;
            Nely = nely;
            VolumeFraction = volumeFraction;
            Penalty = penalty;
            DensityFilter = densityFilter;
            _ke = ElementStiffness(poisson);
            int ne = nelx * nely;
            _edof = new int[ne][];
            for (int ex = 0; ex < nelx; ex++)
                for (int ey = 0; ey < nely; ey++)
                {
                    int n1 = (nely + 1) * ex + ey, n2 = (nely + 1) * (ex + 1) + ey;   // the element's top-left and top-right nodes
                    _edof[ey + ex * nely] = new[] { 2 * n1 + 2, 2 * n1 + 3, 2 * n2 + 2, 2 * n2 + 3, 2 * n2, 2 * n2 + 1, 2 * n1, 2 * n1 + 1 };
                }

            // the filter's cone weights max(0, r_min − distance)
            _h = new List<(int, double)>[ne];
            _hs = new double[ne];
            int reach = (int)Math.Ceiling(filterRadius) - 1;
            for (int i1 = 0; i1 < nelx; i1++)
                for (int j1 = 0; j1 < nely; j1++)
                {
                    int e1 = i1 * nely + j1;
                    _h[e1] = new List<(int, double)>();
                    for (int i2 = Math.Max(i1 - reach, 0); i2 <= Math.Min(i1 + reach, nelx - 1); i2++)
                        for (int j2 = Math.Max(j1 - reach, 0); j2 <= Math.Min(j1 + reach, nely - 1); j2++)
                        {
                            double w = Math.Max(0, filterRadius - Math.Sqrt((i1 - i2) * (i1 - i2) + (j1 - j2) * (j1 - j2)));
                            if (w <= 0) continue;
                            _h[e1].Add((i2 * nely + j2, w));
                            _hs[e1] += w;
                        }
                }

            Density = new double[ne];
            Physical = new double[ne];
            Array.Fill(Density, volumeFraction);
            Array.Fill(Physical, volumeFraction);
            Dofs = 2 * (nelx + 1) * (nely + 1);
            Force = new double[Dofs];
            Fixed = new bool[Dofs];
        }

        public int Nelx { get; }
        public int Nely { get; }
        public double VolumeFraction { get; }
        public double Penalty { get; }
        public bool DensityFilter { get; }

        public double E0 { get; set; } = 1;
        public double Emin { get; set; } = 1e-9;

        public int Dofs { get; }

        /// <summary>The loads on each degree of freedom (x then y of each node, nodes column by column from the top) and the fixed ones.</summary>
        public double[] Force { get; }

        public bool[] Fixed { get; }

        /// <summary>The design variables and the physical densities (the filtered ones with a density filter), element by element.</summary>
        public double[] Density { get; }

        public double[] Physical { get; }

        public double Compliance { get; private set; }

        public int Iterations { get; private set; }

        /// <summary>Node (column x from the left, row y from the top)'s degree of freedom, direction 0 = x, 1 = y.</summary>
        public int Dof(int x, int y, int direction) => 2 * ((Nely + 1) * x + y) + direction;

        /// <summary>The MBB beam's half: the load −1 down at the top-left corner, the left edge held in x (its symmetry line), the bottom-right corner in y.</summary>
        public Simp2D Mbb()
        {
            Force[Dof(0, 0, 1)] = -1;
            for (int y = 0; y <= Nely; y++) Fixed[Dof(0, y, 0)] = true;
            Fixed[Dof(Nelx, Nely, 1)] = true;
            return this;
        }

        /// <summary>The 88-line code's k₀ for a unit square element of unit modulus and Poisson's ratio ν (plane stress).</summary>
        public static double[,] ElementStiffness(double nu)
        {
            double[,] a11 = { { 12, 3, -6, -3 }, { 3, 12, 3, 0 }, { -6, 3, 12, -3 }, { -3, 0, -3, 12 } };
            double[,] a12 = { { -6, -3, 0, 3 }, { -3, -6, -3, -6 }, { 0, -3, -6, 3 }, { 3, -6, 3, -6 } };
            double[,] b11 = { { -4, 3, -2, 9 }, { 3, -4, -9, 4 }, { -2, -9, -4, -3 }, { 9, 4, -3, -4 } };
            double[,] b12 = { { 2, -3, 4, -9 }, { -3, 2, 9, -2 }, { 4, 9, 2, 3 }, { -9, -2, 3, 2 } };
            var k = new double[8, 8];
            for (int i = 0; i < 4; i++)
                for (int j = 0; j < 4; j++)
                {
                    k[i, j] = a11[i, j] + nu * b11[i, j];
                    k[i, j + 4] = a12[i, j] + nu * b12[i, j];
                    k[i + 4, j] = a12[j, i] + nu * b12[j, i];
                    k[i + 4, j + 4] = a11[i, j] + nu * b11[i, j];
                }

            double s = 1 / (1 - nu * nu) / 24;
            for (int i = 0; i < 8; i++)
                for (int j = 0; j < 8; j++) k[i, j] *= s;
            return k;
        }

        /// <summary>The displacements under the present physical densities (banded Cholesky over the free degrees of freedom).</summary>
        public double[] Solve()
        {
            int n = Dofs;
            var map = new int[n];
            int free = 0;
            for (int d = 0; d < n; d++) map[d] = Fixed[d] ? -1 : free++;
            int band = 0;
            foreach (var e in _edof)
                foreach (int a in e)
                    foreach (int b in e)
                        if (map[a] >= 0 && map[b] >= 0) band = Math.Max(band, Math.Abs(map[a] - map[b]));
            var k = new double[free, band + 1];   // k[i, j] holds K(i, i + j)
            for (int el = 0; el < _edof.Length; el++)
            {
                double s = Emin + Math.Pow(Physical[el], Penalty) * (E0 - Emin);
                var e = _edof[el];
                for (int a = 0; a < 8; a++)
                {
                    int ia = map[e[a]];
                    if (ia < 0) continue;
                    for (int b = 0; b < 8; b++)
                    {
                        int ib = map[e[b]];
                        if (ib < ia) continue;
                        k[ia, ib - ia] += s * _ke[a, b];
                    }
                }
            }

            // Cholesky of the band: L Lᵀ, L stored in place of the upper band transposed
            for (int i = 0; i < free; i++)
            {
                for (int j = Math.Max(0, i - band); j < i; j++)
                {
                    double l = k[j, i - j];
                    if (l == 0) continue;
                    for (int c = i; c <= Math.Min(free - 1, j + band); c++) k[i, c - i] -= l * k[j, c - j];
                }

                double d = Math.Sqrt(k[i, 0]);
                for (int c = i; c <= Math.Min(free - 1, i + band); c++) k[i, c - i] /= d;
            }

            var y = new double[free];
            for (int dof = 0; dof < n; dof++)
                if (map[dof] >= 0) y[map[dof]] = Force[dof];
            for (int i = 0; i < free; i++)
            {
                for (int j = Math.Max(0, i - band); j < i; j++) y[i] -= k[j, i - j] * y[j];
                y[i] /= k[i, 0];
            }

            for (int i = free - 1; i >= 0; i--)
            {
                for (int c = i + 1; c <= Math.Min(free - 1, i + band); c++) y[i] -= k[i, c - i] * y[c];
                y[i] /= k[i, 0];
            }

            var u = new double[n];
            for (int dof = 0; dof < n; dof++)
                if (map[dof] >= 0) u[dof] = y[map[dof]];
            return u;
        }

        private double[] Filter(double[] v, bool divideFirst)
        {
            var r = new double[v.Length];
            for (int e = 0; e < v.Length; e++)
            {
                double s = 0;
                foreach (var (o, w) in _h[e]) s += w * (divideFirst ? v[o] / _hs[o] : v[o]);
                r[e] = divideFirst ? s : s / _hs[e];
            }

            return r;
        }

        /// <summary>Runs the optimisation until no design variable moves more than <paramref name="tolerance"/> (or <paramref name="maxIterations"/>).</summary>
        public void Optimise(double tolerance = 0.01, int maxIterations = 500)
        {
            int ne = Density.Length;
            double change = 1;
            Iterations = 0;
            while (change > tolerance && Iterations < maxIterations)
            {
                Iterations++;
                var u = Solve();
                var dc = new double[ne];
                double c = 0;
                for (int el = 0; el < ne; el++)
                {
                    var e = _edof[el];
                    double ce = 0;
                    for (int a = 0; a < 8; a++)
                    {
                        double s = 0;
                        for (int b = 0; b < 8; b++) s += _ke[a, b] * u[e[b]];
                        ce += u[e[a]] * s;
                    }

                    c += (Emin + Math.Pow(Physical[el], Penalty) * (E0 - Emin)) * ce;
                    dc[el] = -Penalty * (E0 - Emin) * Math.Pow(Physical[el], Penalty - 1) * ce;
                }

                Compliance = c;
                var dv = new double[ne];
                Array.Fill(dv, 1.0);
                if (DensityFilter)
                {
                    dc = Filter(dc, true);
                    dv = Filter(dv, true);
                }
                else
                {
                    var xd = new double[ne];
                    for (int el = 0; el < ne; el++) xd[el] = Density[el] * dc[el];
                    var f = Filter(xd, false);
                    for (int el = 0; el < ne; el++) dc[el] = f[el] / Math.Max(1e-3, Density[el]);
                }

                // optimality criteria: bisection on the volume's multiplier
                double l1 = 0, l2 = 1e9, move = 0.2;
                var xnew = new double[ne];
                while ((l2 - l1) / (l1 + l2) > 1e-3)
                {
                    double lmid = 0.5 * (l2 + l1);
                    for (int el = 0; el < ne; el++)
                        xnew[el] = Math.Max(0, Math.Max(Density[el] - move, Math.Min(1, Math.Min(Density[el] + move, Density[el] * Math.Sqrt(-dc[el] / dv[el] / lmid)))));
                    var phys = DensityFilter ? Filter(xnew, false) : xnew;
                    double volume = 0;
                    foreach (double x in phys) volume += x;
                    if (volume > VolumeFraction * ne) l1 = lmid;
                    else l2 = lmid;
                }

                change = 0;
                for (int el = 0; el < ne; el++) change = Math.Max(change, Math.Abs(xnew[el] - Density[el]));
                Array.Copy(xnew, Density, ne);
                var p = DensityFilter ? Filter(Density, false) : Density;
                Array.Copy(p, Physical, ne);
            }
        }
    }
}
