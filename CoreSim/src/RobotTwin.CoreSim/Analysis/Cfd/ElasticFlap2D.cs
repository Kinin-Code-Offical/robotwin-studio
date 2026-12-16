using System;

namespace RobotTwin.CoreSim.Analysis.Cfd
{
    /// <summary>
    /// [fsi] A flexible flap in the 2D flow, coupled both ways: an Euler–Bernoulli cantilever (clamped at its root, free at
    /// its tip) of bending stiffness EI per unit depth, its cells solid and tracked in the flow (<see cref="Lbm2D.Tracked"/>).
    /// Each coupling step takes the load the flow put on it, column by column (the momentum its neighbours' links gave it),
    /// bends the beam under it, and gives the flow the bent surface back through its links' wall fractions, so a deflection
    /// smaller than a cell still moves the wall the flow sees. The flow's drag along the flap pulls it straight, as a flag's
    /// does, and the friction on its two faces turns it by its half thickness. Coordinates in lattice cells (cell centres at
    /// integers), the flap's root, tip and faces where they are; loads and deflections in physical units through the
    /// lattice's dx (m), dt (s) and the fluid's density.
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
            Pull = new double[Deflection.Length];
            Couple = new double[Deflection.Length];
            lbm.Tracked ??= new bool[lbm.Nx * lbm.Ny];
        }

        public double RootX { get; }
        public double TipX { get; }

        /// <summary>Its lower and its upper face, unbent.</summary>
        public double BottomY { get; }

        public double TopY { get; }
        public double Dx { get; }
        public double Dt { get; }
        public double Density { get; }

        /// <summary>EI per unit depth (N·m).</summary>
        public double BendingStiffness { get; }

        /// <summary>Each column's deflection at its middle (m, + along y) from the root's first column, and its load across the flap (N/m of depth).</summary>
        public double[] Deflection { get; }

        public double[] Load { get; }

        /// <summary>Each column's load along the flap (N/m of depth, + towards the tip), and the moment its faces' friction gives it (N·m/m).</summary>
        public double[] Pull { get; }

        public double[] Couple { get; }

        /// <summary>How far its end has moved (m).</summary>
        public double TipDeflection => ShiftAt(TipX) * Dx;

        private int First => (int)Math.Ceiling(RootX);

        /// <summary>Its cells, solid and tracked: those whose centre lies in it (call before the flow's wall fractions).</summary>
        public void Mark()
        {
            for (int y = 0; y < _lbm.Ny; y++)
                for (int x = 0; x < _lbm.Nx; x++)
                    if (x >= RootX && x <= TipX && y > BottomY && y < TopY)
                    {
                        int i = _lbm.Index(x, y);
                        _lbm.Solid[i] = true;
                        _lbm.Tracked![i] = true;
                    }
        }

        /// <summary>
        /// Its cells marked again where the bent flap now lies (a cell is the flap's when its centre is inside it), for a
        /// deflection of half a cell or more: cells it leaves become fluid at rest at the mean density, cells it takes become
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
                    bool inside = y > BottomY + shift && y < TopY + shift;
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

        /// <summary>How far the flap has moved at a lattice x, in cells: 0 at and before the root, straight on past the last column's middle.</summary>
        public double ShiftAt(double x)
        {
            double c = x - First;
            if (x <= RootX) return 0;
            int n = Deflection.Length;
            if (c <= 0)
            {
                // from the clamp, flat there
                double near = First - RootX, part = near > 0 ? (x - RootX) / near : 1;
                return Deflection[0] * part * part / Dx;
            }

            if (n == 1) return Deflection[0] / Dx;
            int k = Math.Min(n - 2, (int)Math.Floor(c));
            return (Deflection[k] + (c - k) * (Deflection[k + 1] - Deflection[k])) / Dx;
        }

        /// <summary>
        /// The fraction of the link from cell (x, y) along direction q to the bent flap's surface, NaN when the link does not
        /// enter the flap: through a face, the end or a corner, whether the cell it leads to is the flap's or not.
        /// </summary>
        public double Fraction(int x, int y, int q)
        {
            int cx = Lbm2D.Cx[q], cy = Lbm2D.Cy[q];
            if (x + Math.Abs(cx) < RootX || x - Math.Abs(cx) > TipX) return double.NaN;
            double a = ShiftAt(x), b = ShiftAt(x + cx), from = 0, to = 1;

            // outside the upper face, below the lower one, past the end: each a line along the link (the flap's bend over one cell is one)
            bool Cut(double at0, double at1)
            {
                if (at0 > 0 && at1 > 0) return false;
                if (at0 > 0) from = Math.Max(from, at0 / (at0 - at1));
                else if (at1 > 0) to = Math.Min(to, at0 / (at0 - at1));
                return true;
            }

            if (!Cut(y - TopY - a, y + cy - TopY - b) || !Cut(BottomY + a - y, BottomY + b - y - cy) || !Cut(x - TipX, x + cx - TipX)) return double.NaN;
            return from > 0 && from < to && x + from * cx > RootX ? from : double.NaN;
        }

        /// <summary>
        /// One coupling step: the load the flow put on each column over its last step, and the cantilever's deflection under it.
        /// Returns the largest change of the deflection (m). <paramref name="relax"/>: how much of the way to it the flap goes.
        /// </summary>
        public double Update(double relax = 1)
        {
            int nx = _lbm.Nx, ny = _lbm.Ny, first = First, n = Deflection.Length;
            Array.Clear(Load, 0, n);
            Array.Clear(Pull, 0, n);
            Array.Clear(Couple, 0, n);
            double scale = Density * Dx * Dx * Dx / (Dt * Dt);   // a lattice momentum a step, one cell deep, per metre of depth → N/m
            double middle = (TopY + BottomY) / 2, half = (TopY - BottomY) / 2;
            for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++)
                {
                    int i = _lbm.Index(x, y);
                    float fx = _lbm.TrackedFx![i], fy = _lbm.TrackedFy![i];
                    if (fx == 0 && fy == 0) continue;
                    int k = Math.Max(0, Math.Min(n - 1, x - first));
                    double side = Math.Max(-half, Math.Min(half, y - middle - Deflection[k] / Dx));   // on the upper face, the lower one or the end
                    Load[k] += fy * scale;
                    Pull[k] += fx * scale;
                    Couple[k] -= fx * scale * side * Dx;
                }

            // EI·w″(s) = Σ over the loads beyond s of P·(a − s) − F·(w(a) − w(s)) + m, w = w′ = 0 at the root; what is pulled along
            // the flap straightens it, so the deflection is found with itself a few times over
            var w = (double[])Deflection.Clone();
            double At(int k) => (first + k - RootX) * Dx;
            const int parts = 4;
            for (int round = 0; round < 12; round++)
            {
                double s = 0, slope = 0, at = 0, moved = 0, bent = double.NaN;
                var next = new double[n];
                for (int k = 0; k < n; k++)
                {
                    double h = (At(k) - s) / parts;
                    for (int part = 0; part < parts && h > 0; part++)
                    {
                        // a step of the beam with the moment a straight line over it
                        double m0 = double.IsNaN(bent) ? Moment(s, 0) : bent, w1 = at + slope * h, m1 = Moment(s + h, w1);
                        at += slope * h + (2 * m0 + m1) / 6 * h * h / BendingStiffness;
                        slope += (m0 + m1) / 2 * h / BendingStiffness;
                        s += h;
                        bent = m1;
                    }

                    next[k] = at;
                    moved = Math.Max(moved, Math.Abs(at - w[k]));
                }

                w = next;
                if (moved < 1e-12) break;
            }

            double Moment(double s, double here)
            {
                double m = 0;
                for (int k = n - 1; k >= 0; k--)
                {
                    double a = At(k) - s;
                    if (a <= 0) break;
                    m += Load[k] * a - Pull[k] * (w[k] - here) + Couple[k];
                }

                return m;
            }

            double change = 0;
            for (int k = 0; k < n; k++)
            {
                change = Math.Max(change, Math.Abs(w[k] - Deflection[k]));
                Deflection[k] += relax * (w[k] - Deflection[k]);
            }

            return change;
        }
    }
}
