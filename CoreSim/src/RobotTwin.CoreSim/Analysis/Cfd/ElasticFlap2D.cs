using System;

namespace RobotTwin.CoreSim.Analysis.Cfd
{
    /// <summary>
    /// [fsi] A flexible flap in the 2D flow, coupled both ways: an Euler–Bernoulli cantilever (clamped at its root, free at
    /// its tip) of bending stiffness EI per unit depth, its cells solid and tracked in the flow (<see cref="Lbm2D.Tracked"/>).
    /// Each coupling step takes the load the flow put on it, column by column (the momentum its neighbours' links gave it),
    /// solves the beam's deflection by integrating shear and moment from the tip (V' = −q, M' = V, EI·w'' = M, w(0) = w'(0) = 0)
    /// and gives the flow the bent surface back through its links' wall fractions, so a deflection smaller than a cell
    /// still moves the wall the flow sees. Coordinates in lattice cells (cell centres at integers, the faces at ±½); loads
    /// and deflections in physical units through the lattice's dx (m), dt (s) and the fluid's density.
    /// </summary>
    public sealed class ElasticFlap2D
    {
        private readonly Lbm2D _lbm;

        public ElasticFlap2D(Lbm2D lbm, double rootX, double tipX, double bottomY, double topY, double dx, double dt, double density, double bendingStiffness)
        {
            _lbm = lbm;
            RootX = rootX;
            TipX = tipX;
            BottomY = bottomY;
            TopY = topY;
            Dx = dx;
            Dt = dt;
            Density = density;
            BendingStiffness = bendingStiffness;
            int columns = (int)Math.Floor(tipX) - (int)Math.Ceiling(rootX) + 1;
            Deflection = new double[Math.Max(1, columns)];
            Load = new double[Deflection.Length];
            lbm.Tracked ??= new bool[lbm.Nx * lbm.Ny];
        }

        public double RootX { get; }
        public double TipX { get; }
        public double BottomY { get; }
        public double TopY { get; }
        public double Dx { get; }
        public double Dt { get; }
        public double Density { get; }

        /// <summary>EI per unit depth (N·m).</summary>
        public double BendingStiffness { get; }

        /// <summary>Each column's deflection (m, + along y) from the root's first column, and its load (N/m of depth).</summary>
        public double[] Deflection { get; }

        public double[] Load { get; }

        public double TipDeflection => Deflection[^1];

        private int First => (int)Math.Ceiling(RootX);

        /// <summary>Its cells, solid and tracked: those whose centre lies in it (call before the flow's wall fractions).</summary>
        public void Mark()
        {
            for (int y = 0; y < _lbm.Ny; y++)
                for (int x = 0; x < _lbm.Nx; x++)
                    if (x >= RootX && x <= TipX && y >= BottomY && y <= TopY)
                    {
                        int i = _lbm.Index(x, y);
                        _lbm.Solid[i] = true;
                        _lbm.Tracked![i] = true;
                    }
        }

        /// <summary>
        /// Its cells marked again where the bent flap now lies (a cell is the flap's when its centre is inside it), for a
        /// deflection of a cell or more: cells it leaves become fluid at rest at the mean density, cells it takes become
        /// solid. Returns how many cells changed.
        /// </summary>
        public int Remark()
        {
            int changed = 0;
            for (int x = (int)Math.Floor(RootX); x <= (int)Math.Ceiling(TipX); x++)
            {
                if (x < 0 || x >= _lbm.Nx || x < RootX || x > TipX) continue;
                double shift = ShiftAt(x);
                for (int y = 0; y < _lbm.Ny; y++)
                {
                    int i = _lbm.Index(x, y);
                    bool inside = y > BottomY - 0.5 + shift && y < TopY + 0.5 + shift;   // its centre between the bent faces
                    if (inside == _lbm.Tracked![i] || (_lbm.Solid[i] && !_lbm.Tracked[i])) continue;   // as it was, or another solid
                    changed++;
                    if (inside)
                    {
                        _lbm.Solid[i] = true;
                        _lbm.Tracked[i] = true;
                    }
                    else
                    {
                        _lbm.Solid[i] = false;
                        _lbm.Tracked[i] = false;
                        _lbm.SetCell(x, y, 1, 0, 0);
                    }
                }
            }

            return changed;
        }

        /// <summary>The column's deflection in cells at a lattice x (0 at and before the root).</summary>
        public double ShiftAt(double x)
        {
            double c = x - First;
            if (c <= 0) return 0;
            int k = Math.Min(Deflection.Length - 1, (int)Math.Floor(c));
            double next = Deflection[Math.Min(Deflection.Length - 1, k + 1)];
            double w = Deflection[k] + (c - k) * (next - Deflection[k]);
            return w / Dx;
        }

        /// <summary>
        /// The fraction of the link from fluid cell (x, y) along direction q to the flap's bent surface, NaN when the link does
        /// not enter the flap (another solid's, or the half-way wall).
        /// </summary>
        public double Fraction(int x, int y, int q)
        {
            int cx = Lbm2D.Cx[q], cy = Lbm2D.Cy[q];
            int sx = x + cx, sy = y + cy;
            if (sx < 0 || sy < 0 || sx >= _lbm.Nx || sy >= _lbm.Ny || _lbm.Tracked == null || !_lbm.Tracked[_lbm.Index(sx, sy)]) return double.NaN;
            double best = double.NaN;
            double shift = ShiftAt(x + 0.5 * cx);
            // its top and bottom faces (moved by the deflection), and its tip
            if (cy != 0)
            {
                double face = cy < 0 ? TopY + 0.5 + shift : BottomY - 0.5 + shift;
                double t = (face - y) / cy;
                double hx = x + t * cx;
                if (t > 0 && t <= 1 && hx >= RootX - 0.5 && hx <= TipX + 0.5) best = t;
            }

            if (cx < 0)
            {
                double t = (TipX + 0.5 - x) / cx;
                double hy = y + t * cy - ShiftAt(TipX);
                if (t > 0 && t <= 1 && hy >= BottomY - 0.5 && hy <= TopY + 0.5 && (double.IsNaN(best) || t < best)) best = t;
            }

            return best;
        }

        /// <summary>
        /// One coupling step: the load the flow put on each column over its last step, and the cantilever's deflection under it.
        /// Returns the largest change of the deflection (m).
        /// </summary>
        public double Update()
        {
            int nx = _lbm.Nx, ny = _lbm.Ny, first = First, n = Deflection.Length;
            Array.Clear(Load, 0, n);
            double scale = Density * Dx * Dx * Dx / (Dt * Dt);   // a lattice momentum a step, one cell deep, per metre of depth → N/m
            for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++)
                {
                    float fy = _lbm.TrackedFy![_lbm.Index(x, y)];
                    if (fy == 0) continue;
                    int k = Math.Max(0, Math.Min(n - 1, x - first));
                    Load[k] += fy * scale;
                }

            // shear and moment from the free tip back to the root, then slope and deflection from the clamped root out
            var shear = new double[n];
            var moment = new double[n];
            double v = 0, m = 0;
            for (int k = n - 1; k >= 0; k--)
            {
                m += v * Dx + 0.5 * Load[k] * Dx;   // the loads beyond pull this section's moment along their arm
                v += Load[k];
                shear[k] = v;
                moment[k] = m;
            }

            double slope = 0, w = 0, change = 0;
            for (int k = 0; k < n; k++)
            {
                slope += moment[k] / BendingStiffness * Dx;
                w += slope * Dx;
                change = Math.Max(change, Math.Abs(w - Deflection[k]));
                Deflection[k] = w;
            }

            return change;
        }
    }
}
