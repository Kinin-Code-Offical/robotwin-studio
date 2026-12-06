using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [topoloji] Minimum-compliance topology optimisation in 3D by SIMP, as Liu and Tovar's 169-line code (top3d, 2014) does
    /// it: a grid of unit trilinear hexahedra, each of stiffness E_min + xᵖ·(E₀ − E_min), the compliance and its sensitivity,
    /// a sensitivity or density filter over a cone of radius r_min, and the optimality-criteria update (move 0.2) until no
    /// density moves more than the tolerance — <see cref="Simp2D"/>'s steps on a third axis. Elements numbered x fastest,
    /// then y, then z; nodes z fastest and x slowest on the (nelx + 1)·(nely + 1)·(nelz + 1) grid. The solve is a banded Cholesky of the
    /// global stiffness.
    /// </summary>
    public sealed class Simp3D
    {
        private readonly double[,] _ke;
        private readonly int[][] _edof;
        private readonly List<(int Element, double Weight)>[] _h;
        private readonly double[] _hs;

        public Simp3D(int nelx, int nely, int nelz, double volumeFraction, double penalty, double filterRadius, bool densityFilter, double poisson = 0.3)
        {
            Nelx = nelx;
            Nely = nely;
            Nelz = nelz;
            VolumeFraction = volumeFraction;
            Penalty = penalty;
            DensityFilter = densityFilter;
            _ke = ElementStiffness(poisson);
            int ne = nelx * nely * nelz;
            _edof = new int[ne][];
            for (int ez = 0; ez < nelz; ez++)
                for (int ey = 0; ey < nely; ey++)
                    for (int ex = 0; ex < nelx; ex++)
                    {
                        var d = new int[24];
                        for (int c = 0; c < 8; c++)
                        {
                            var (ox, oy, oz) = Corner(c);
                            int node = Node(ex + ox, ey + oy, ez + oz);
                            for (int k = 0; k < 3; k++) d[3 * c + k] = 3 * node + k;
                        }

                        _edof[Element(ex, ey, ez)] = d;
                    }

            _h = new List<(int, double)>[ne];
            _hs = new double[ne];
            int reach = (int)Math.Ceiling(filterRadius) - 1;
            for (int z1 = 0; z1 < nelz; z1++)
                for (int y1 = 0; y1 < nely; y1++)
                    for (int x1 = 0; x1 < nelx; x1++)
                    {
                        int e1 = Element(x1, y1, z1);
                        _h[e1] = new List<(int, double)>();
                        for (int z2 = Math.Max(z1 - reach, 0); z2 <= Math.Min(z1 + reach, nelz - 1); z2++)
                            for (int y2 = Math.Max(y1 - reach, 0); y2 <= Math.Min(y1 + reach, nely - 1); y2++)
                                for (int x2 = Math.Max(x1 - reach, 0); x2 <= Math.Min(x1 + reach, nelx - 1); x2++)
                                {
                                    double w = filterRadius - Math.Sqrt((x1 - x2) * (x1 - x2) + (y1 - y2) * (y1 - y2) + (z1 - z2) * (z1 - z2));
                                    if (w <= 0) continue;
                                    _h[e1].Add((Element(x2, y2, z2), w));
                                    _hs[e1] += w;
                                }
                    }

            Density = new double[ne];
            Physical = new double[ne];
            Array.Fill(Density, volumeFraction);
            Array.Fill(Physical, volumeFraction);
            Dofs = 3 * (nelx + 1) * (nely + 1) * (nelz + 1);
            Force = new double[Dofs];
            Fixed = new bool[Dofs];
        }

        public int Nelx { get; }
        public int Nely { get; }
        public int Nelz { get; }
        public double VolumeFraction { get; }
        public double Penalty { get; }
        public bool DensityFilter { get; }
        public double E0 { get; set; } = 1;
        public double Emin { get; set; } = 1e-9;
        public int Dofs { get; }
        public double[] Force { get; }
        public bool[] Fixed { get; }
        public double[] Density { get; }
        public double[] Physical { get; }
        public double Compliance { get; private set; }
        public int Iterations { get; private set; }

        public int Element(int x, int y, int z) => (z * Nely + y) * Nelx + x;

        /// <summary>Nodes numbered z fastest, x slowest: with x the longest side, the stiffness's band is narrowest.</summary>
        public int Node(int x, int y, int z) => (x * (Nely + 1) + y) * (Nelz + 1) + z;

        /// <summary>Node (x, y, z)'s degree of freedom along direction 0 = x, 1 = y, 2 = z.</summary>
        public int Dof(int x, int y, int z, int direction) => 3 * Node(x, y, z) + direction;

        /// <summary>The hexahedron's corners: (0,0,0), (1,0,0), (1,1,0), (0,1,0), then the same at z = 1.</summary>
        public static (int X, int Y, int Z) Corner(int c) => (c == 1 || c == 2 || c == 5 || c == 6 ? 1 : 0, c == 2 || c == 3 || c == 6 || c == 7 ? 1 : 0, c >= 4 ? 1 : 0);

        /// <summary>A unit cube's trilinear stiffness (unit modulus, Poisson's ratio ν), by 2 × 2 × 2 Gauss points; 24 × 24 in the corners' order.</summary>
        public static double[,] ElementStiffness(double nu)
        {
            double lam = nu / ((1 + nu) * (1 - 2 * nu)), mu = 1 / (2 * (1 + nu));
            var k = new double[24, 24];
            double g = 0.5 / Math.Sqrt(3);
            var b = new double[6, 24];
            foreach (double px in new[] { 0.5 - g, 0.5 + g })
                foreach (double py in new[] { 0.5 - g, 0.5 + g })
                    foreach (double pz in new[] { 0.5 - g, 0.5 + g })
                    {
                        Array.Clear(b, 0, b.Length);
                        for (int c = 0; c < 8; c++)
                        {
                            var (cx, cy, cz) = Corner(c);
                            double fx = cx == 1 ? px : 1 - px, fy = cy == 1 ? py : 1 - py, fz = cz == 1 ? pz : 1 - pz;
                            double sx = cx == 1 ? 1 : -1, sy = cy == 1 ? 1 : -1, sz = cz == 1 ? 1 : -1;
                            double dx = sx * fy * fz, dy = fx * sy * fz, dz = fx * fy * sz;
                            int a = 3 * c;
                            b[0, a] = dx;
                            b[1, a + 1] = dy;
                            b[2, a + 2] = dz;
                            b[3, a] = dy; b[3, a + 1] = dx;           // γ_xy
                            b[4, a + 1] = dz; b[4, a + 2] = dy;       // γ_yz
                            b[5, a] = dz; b[5, a + 2] = dx;           // γ_zx
                        }

                        for (int i = 0; i < 24; i++)
                            for (int j = 0; j < 24; j++)
                            {
                                double n0 = b[0, j], n1 = b[1, j], n2 = b[2, j], tr = n0 + n1 + n2;
                                // Bᵢᵀ·D·Bⱼ with D isotropic: λ·tr(ε) on the normals, 2μ·ε on the normals, μ·γ on the shears
                                double s = b[0, i] * (lam * tr + 2 * mu * n0) + b[1, i] * (lam * tr + 2 * mu * n1) + b[2, i] * (lam * tr + 2 * mu * n2)
                                    + mu * (b[3, i] * b[3, j] + b[4, i] * b[4, j] + b[5, i] * b[5, j]);
                                k[i, j] += s / 8;   // weight ⅛ each on the unit cube
                            }
                    }

            return k;
        }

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
            var k = new double[free, band + 1];
            for (int el = 0; el < _edof.Length; el++)
            {
                double s = Emin + Math.Pow(Physical[el], Penalty) * (E0 - Emin);
                var e = _edof[el];
                for (int a = 0; a < 24; a++)
                {
                    int ia = map[e[a]];
                    if (ia < 0) continue;
                    for (int b = 0; b < 24; b++)
                    {
                        int ib = map[e[b]];
                        if (ib < ia) continue;
                        k[ia, ib - ia] += s * _ke[a, b];
                    }
                }
            }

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

        public void Optimise(double tolerance = 0.01, int maxIterations = 200)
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
                    for (int a = 0; a < 24; a++)
                    {
                        double s = 0;
                        for (int b = 0; b < 24; b++) s += _ke[a, b] * u[e[b]];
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
