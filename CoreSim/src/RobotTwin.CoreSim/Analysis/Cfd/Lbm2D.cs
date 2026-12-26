using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace RobotTwin.CoreSim.Analysis.Cfd
{
    public enum LbmBoundary
    {
        /// <summary>Wraps around to the opposite side.</summary>
        Periodic,

        /// <summary>Equilibrium at the free-stream velocity (far field / inlet).</summary>
        FreeStream,

        /// <summary>No-slip wall (half-way bounce-back).</summary>
        Wall,

        /// <summary>Zero-gradient outflow.</summary>
        Outflow,

        /// <summary>Open far field: ambient pressure (ρ = 1) outside, the velocity the edge already has. Flow displaced by
        /// a body leaves freely instead of being held at the free-stream speed as by <see cref="FreeStream"/>.</summary>
        Open,

        /// <summary>
        /// [cfd-sinir] A pressure boundary: the density its side is held at (<see cref="Lbm2D.LeftDensity"/> …, p = c_s²·ρ),
        /// the velocity the edge already has; the flow through it is what the pressures and the duct make it.
        /// </summary>
        Pressure
    }

    /// <summary>
    /// [analysis] Two-dimensional lattice-Boltzmann flow solver (D2Q9). Collision: regularized BGK
    /// (stable at the real Reynolds number) with a Smagorinsky sub-grid eddy viscosity. Solid cells use
    /// interpolated bounce-back (central linear) where the true surface is known (<see cref="SetWallFractions"/>),
    /// half-way bounce-back elsewhere; the force on the body comes from momentum exchange over every
    /// fluid–solid link. Lattice units: Δx = Δt = 1, c_s² = 1/3, p = c_s²·ρ. Fluid cells are updated in
    /// parallel row blocks; the result is identical for any number of threads.
    /// </summary>
    public sealed partial class Lbm2D
    {
        public static readonly int[] Cx = { 0, 1, 0, -1, 0, 1, -1, -1, 1 };
        public static readonly int[] Cy = { 0, 0, 1, 0, -1, 1, 1, -1, -1 };
        public static readonly double[] W = { 4.0 / 9, 1.0 / 9, 1.0 / 9, 1.0 / 9, 1.0 / 9, 1.0 / 36, 1.0 / 36, 1.0 / 36, 1.0 / 36 };
        public static readonly int[] Opp = { 0, 3, 4, 1, 2, 7, 8, 5, 6 };

        private float[] _f, _g;
        private readonly double[] _rowFx, _rowFy;
        private int[]? _wallBase;
        private float[] _wall = Array.Empty<float>();
        private float[]? _wallOpen;   // [fsi-kose] how much of a link past a corner stays open

        public Lbm2D(int nx, int ny, double tau, double inletUx, double inletUy = 0)
        {
            Nx = nx;
            Ny = ny;
            Tau = tau;
            Ux0 = inletUx;
            Uy0 = inletUy;
            Solid = new bool[nx * ny];
            _f = new float[9 * nx * ny];
            _g = new float[9 * nx * ny];
            _rowFx = new double[ny];
            _rowFy = new double[ny];
            Ux = new float[nx * ny];
            Uy = new float[nx * ny];
            Rho = new float[nx * ny];
            Initialise(ux: inletUx, uy: inletUy);
        }

        public int Nx { get; }
        public int Ny { get; }

        /// <summary>Molecular relaxation time τ0 (ν = (τ0 − ½)/3).</summary>
        public double Tau { get; set; }

        /// <summary>Smagorinsky constant (0 = plain BGK / DNS).</summary>
        public double Smagorinsky { get; set; }

        /// <summary>Regularized collision (default); false = plain BGK.</summary>
        public bool Regularized { get; set; } = true;

        /// <summary>Inflow profile u_x(y) at a <see cref="LbmBoundary.FreeStream"/> left edge (null = uniform <see cref="Ux0"/>).</summary>
        public Func<int, double>? InletProfile { get; set; }

        /// <summary>Fluid–solid links that use the interpolated (curved) wall.</summary>
        public int CurvedLinks { get; private set; }

        public double Ux0 { get; set; }
        public double Uy0 { get; set; }

        /// <summary>Uniform body force per unit volume (lattice units), e.g. a pressure gradient.</summary>
        public double ForceX { get; set; }

        public double ForceY { get; set; }

        public LbmBoundary Left { get; set; } = LbmBoundary.FreeStream;
        public LbmBoundary Right { get; set; } = LbmBoundary.Outflow;
        public LbmBoundary Bottom { get; set; } = LbmBoundary.FreeStream;
        public LbmBoundary Top { get; set; } = LbmBoundary.FreeStream;

        /// <summary>[cfd-sinir] The densities its pressure sides are held at (p = c_s²·ρ, lattice units).</summary>
        public double LeftDensity { get; set; } = 1;

        public double RightDensity { get; set; } = 1;

        public double BottomDensity { get; set; } = 1;

        public double TopDensity { get; set; } = 1;

        /// <summary>[cfd-sinir] The flow through column <paramref name="x"/> (Σ ρ·u_x over its fluid cells: mass per step per unit depth, lattice units).</summary>
        public double FlowRate(int x)
        {
            double q = 0;
            for (int y = 0; y < Ny; y++)
            {
                int i = Index(x, y);
                if (!Solid[i]) q += Rho[i] * Ux[i];
            }

            return q;
        }

        /// <summary>[cfd-sinir] The mean pressure over column <paramref name="x"/>'s fluid cells (c_s²·ρ, lattice units).</summary>
        public double MeanPressure(int x)
        {
            double p = 0;
            int n = 0;
            for (int y = 0; y < Ny; y++)
            {
                int i = Index(x, y);
                if (Solid[i]) continue;
                p += Rho[i] / 3;
                n++;
            }

            return n > 0 ? p / n : double.NaN;
        }

        /// <summary>
        /// [fsi] Solid cells whose load is kept apart (a flexible part beside a rigid one): each fluid cell then holds in
        /// <see cref="TrackedFx"/>, <see cref="TrackedFy"/> the momentum its links gave them over the last step, over the pressure of
        /// density 1 (lattice units): that pressure pushes nothing that is closed, but a part of a solid it would.
        /// </summary>
        public bool[]? Tracked
        {
            get => _tracked;
            set
            {
                _tracked = value;
                TrackedFx = value != null ? new float[Nx * Ny] : null;
                TrackedFy = value != null ? new float[Nx * Ny] : null;
            }
        }

        private bool[]? _tracked;

        public float[]? TrackedFx { get; private set; }

        public float[]? TrackedFy { get; private set; }

        public bool[] Solid { get; }
        public float[] Ux { get; }
        public float[] Uy { get; }
        public float[] Rho { get; }

        /// <summary>Force on the solid cells over the last step (lattice units, per unit depth).</summary>
        public double BodyFx { get; private set; }

        public double BodyFy { get; private set; }
        public long Steps { get; private set; }
        public double Viscosity => (Tau - 0.5) / 3;

        public int Index(int x, int y) => y * Nx + x;

        public void Initialise(double ux, double uy, double rho = 1)
        {
            int n = Nx * Ny;
            for (int i = 0; i < n; i++)
            {
                for (int q = 0; q < 9; q++) _f[q * n + i] = (float)Equilibrium(q, rho, ux, uy);
                Ux[i] = (float)ux;
                Uy[i] = (float)uy;
                Rho[i] = (float)rho;
            }
        }

        /// <summary>Sets one cell to equilibrium at a velocity (to seed a perturbation).</summary>
        public void SetCell(int x, int y, double rho, double ux, double uy)
        {
            int n = Nx * Ny, i = Index(x, y);
            for (int q = 0; q < 9; q++) _f[q * n + i] = (float)Equilibrium(q, rho, ux, uy);
        }

        /// <summary>
        /// [iz-uyanis] Lays the first gusts (<see cref="Lbm3D.Gust"/>, in the plane) over the air before its first step, for air met at <paramref name="speed"/>: without them the wake of an
        /// even section never woke, and a square rod had 1.65 of ½ρv²A for 2.1, with no force across the wind at all.
        /// </summary>
        public void Stir(double speed)
        {
            for (int y = 0; y < Ny; y++)
            for (int x = 0; x < Nx; x++)
            {
                int i = Index(x, y);
                if (Solid[i]) continue;
                var g = Lbm3D.Gust(x + 0.5, y + 0.5, 0, Math.Min(Nx, Ny)) * (Lbm3D.Gusts * speed);
                SetCell(x, y, Rho[i], Ux[i] + g.X, Uy[i] + g.Y);
            }
        }

        public static double Equilibrium(int q, double rho, double ux, double uy)
        {
            double cu = Cx[q] * ux + Cy[q] * uy;
            double uu = ux * ux + uy * uy;
            return W[q] * rho * (1 + 3 * cu + 4.5 * cu * cu - 1.5 * uu);
        }

        /// <summary>
        /// Where the true surface lies on each link from a fluid cell: <paramref name="fraction"/>(x, y, q) gets the cell and a
        /// direction q and returns Δ ∈ (0, 1], the fraction of the link to the surface it meets first, or NaN where it meets none
        /// (into a solid cell, that link keeps the half-way wall). [fsi-kose] Links between two fluid cells are asked for too: one
        /// that crosses a solid's corner is a wall from both sides, by as much of it as lies in the solid (half of it: all of it). Left
        /// open, the flow went through every sharp corner that did not lie half-way between the cells, and a plate moved by half a
        /// cell moved the flow by a fifth of one. Call after <see cref="Solid"/> is set.
        /// </summary>
        public void SetWallFractions(Func<int, int, int, double> fraction)
        {
            int nx = Nx, ny = Ny, n = nx * ny;
            var bases = new int[n];
            var list = new List<float>();
            int curved = 0;
            for (int y = 0; y < ny; y++)
            for (int x = 0; x < nx; x++)
            {
                int i = y * nx + x;
                bases[i] = -1;
                if (Solid[i]) continue;
                for (int q = 1; q < 9; q++)
                {
                    int sx = x + Cx[q], sy = y + Cy[q];
                    if (sx < 0 || sy < 0 || sx >= nx || sy >= ny) continue;
                    double d = fraction(x, y, q);
                    if (double.IsNaN(d)) continue;
                    Put(i, q, d);
                    curved++;
                }
            }

            void Put(int i, int q, double d)
            {
                if (bases[i] < 0)
                {
                    bases[i] = list.Count;
                    for (int k = 0; k < 9; k++) list.Add(float.NaN);
                }

                list[bases[i] + q] = (float)Math.Max(1e-3, Math.Min(1, d));
            }

            // a wall between two fluid cells is one for both (a corner that rounding lets only one of them see)
            for (int i = 0; i < n; i++)
            {
                if (bases[i] < 0) continue;
                for (int q = 1; q < 9; q++)
                {
                    float d = list[bases[i] + q];
                    if (float.IsNaN(d)) continue;
                    int j = i + Cy[q] * nx + Cx[q];
                    if (Solid[j] || bases[j] >= 0 && !float.IsNaN(list[bases[j] + Opp[q]])) continue;
                    Put(j, Opp[q], 1 - d);
                    curved++;
                }
            }

            var corner = new float[list.Count];
            for (int i = 0; i < n; i++)
            {
                if (bases[i] < 0) continue;
                int x = i % nx, y = i / nx;
                for (int q = 1; q < 9; q++)
                {
                    float d = list[bases[i] + q];
                    int j = i + Cy[q] * nx + Cx[q];
                    if (float.IsNaN(d) || Cx[q] == 0 || Cy[q] == 0 || Solid[j] || !(Solid[y * nx + x + Cx[q]] || Solid[(y + Cy[q]) * nx + x])) continue;
                    corner[bases[i] + q] = 1 - Math.Min(1, 2 * Math.Max(0, 1 - d - list[bases[j] + Opp[q]]));
                }
            }

            _wallOpen = corner;

            _wallBase = bases;
            _wall = list.ToArray();
            CurvedLinks = curved;
        }

        public void Step(int count = 1, CancellationToken cancel = default)
        {
            for (int s = 0; s < count; s++)
            {
                if ((s & 31) == 0) cancel.ThrowIfCancellationRequested();
                StepOnce();
            }
        }

        private void StepOnce()
        {
            int nx = Nx, ny = Ny, n = nx * ny;
            var src = _f;
            var dst = _g;
            double tau0 = Tau, cs = Smagorinsky;
            double fxB = ForceX, fyB = ForceY;
            bool regularized = Regularized;
            var profile = InletProfile;
            var wallBase = _wallBase;
            var tracked = _tracked;   // [fsi]
            var wall = _wall;
            var open = _wallOpen;
#if NET7_0_OR_GREATER
            bool four = SimdReady && regularized;   // [kesit-hiz]
            double les = cs > 0 ? 18 * Math.Sqrt(2) * cs * cs : 0;
#endif
            const int block = 8;
            int blocks = (ny + block - 1) / block;
            Mechanics.WorkTeam.For(blocks, 1, b =>   // [perf] threads that stay awake from one step to the next
            {
                Span<double> fq = stackalloc double[9];
                Span<double> fe = stackalloc double[9];
                int y0 = b * block, y1 = Math.Min(ny, y0 + block);
                for (int y = y0; y < y1; y++)
                {
                    double rowFx = 0, rowFy = 0;
                    for (int x = 0; x < nx; x++)
                    {
                        int i = y * nx + x;
#if NET7_0_OR_GREATER
                        // [kesit-hiz] four cells with fluid all round them at once, bit for bit as below (Lbm2D.Simd.cs)
                        if (four && y > 0 && y < ny - 1 && x > 0 && x + 6 < nx && Plain4(Solid, wallBase, nx, i))
                        {
                            Collide4(src, dst, n, nx, i, tau0, les, fxB, fyB, Rho, Ux, Uy);
                            if (tracked != null)
                                for (int k = 0; k < 4; k++) TrackedFx![i + k] = TrackedFy![i + k] = 0;
                            x += 3;
                            continue;
                        }
#endif
                        if (Solid[i])
                        {
                            for (int q = 0; q < 9; q++) dst[q * n + i] = 0;
                            continue;
                        }

                        int wb = wallBase != null ? wallBase[i] : -1;
                        double tfx = 0, tfy = 0;   // [fsi] what this cell's links give the tracked solid
                        for (int q = 0; q < 9; q++)
                        {
                            int sx = x - Cx[q], sy = y - Cy[q];
                            bool special = false;
                            if (sy < 0 || sy >= ny)
                            {
                                var bc = sy < 0 ? Bottom : Top;
                                if (bc == LbmBoundary.Periodic) sy = (sy + ny) % ny;
                                else if (bc == LbmBoundary.Wall)
                                {
                                    fq[q] = src[Opp[q] * n + i];
                                    special = true;
                                }
                                else if (bc == LbmBoundary.Outflow) sy = y;
                                else if (bc == LbmBoundary.Open)
                                {
                                    fq[q] = Equilibrium(q, 1, Ux[i], Uy[i]);
                                    special = true;
                                }
                                else if (bc == LbmBoundary.Pressure)
                                {
                                    fq[q] = Equilibrium(q, sy < 0 ? BottomDensity : TopDensity, Ux[i], Uy[i]);
                                    special = true;
                                }
                                else
                                {
                                    fq[q] = Equilibrium(q, 1, Ux0, Uy0);
                                    special = true;
                                }
                            }

                            if (!special && (sx < 0 || sx >= nx))
                            {
                                var bc = sx < 0 ? Left : Right;
                                if (bc == LbmBoundary.Periodic) sx = (sx + nx) % nx;
                                else if (bc == LbmBoundary.Wall)
                                {
                                    fq[q] = src[Opp[q] * n + i];
                                    special = true;
                                }
                                else if (bc == LbmBoundary.Outflow) sx = x;
                                else if (bc == LbmBoundary.Open)
                                {
                                    fq[q] = Equilibrium(q, 1, Ux[i], Uy[i]);
                                    special = true;
                                }
                                else if (bc == LbmBoundary.Pressure)
                                {
                                    fq[q] = Equilibrium(q, sx < 0 ? LeftDensity : RightDensity, Ux[i], Uy[i]);
                                    special = true;
                                }
                                else if (sx < 0)
                                {
                                    // Velocity inlet as a moving wall half a cell outside (Ladd): the mass flux is exactly ρ·u_in.
                                    double ui = profile != null ? profile(y) : Ux0;
                                    fq[q] = src[Opp[q] * n + i] + 6 * W[q] * (Cx[q] * ui + Cy[q] * Uy0);
                                    special = true;
                                    continue;
                                }
                                else
                                {
                                    fq[q] = Equilibrium(q, 1, Ux0, Uy0);
                                    special = true;
                                }
                            }

                            if (special) continue;
                            int j = sy * nx + sx;
                            int o = Opp[q];   // from this node into the solid
                            double delta = wb >= 0 ? wall[wb + o] : double.NaN;
                            if (Solid[j] || !double.IsNaN(delta))
                            {
                                // f*_o reflects off the wall and comes back as f_q
                                double fo = src[o * n + i];
                                double fin = fo;
                                if (!double.IsNaN(delta))
                                {
                                    int ax = x + Cx[q], ay = y + Cy[q];
                                    if (ax >= 0 && ay >= 0 && ax < nx && ay < ny && !Solid[ay * nx + ax] && double.IsNaN(wall[wb + q]))
                                    {
                                        // central linear interpolation (Ginzburg, Verhaeghe and d'Humières 2008): one rule wherever the wall is
                                        fin = fo + (1 - 2 * delta) / (1 + 2 * delta) * (src[o * n + ay * nx + ax] - src[q * n + i]);
                                    }
                                    else if (delta >= 0.5) fin = fo / (2 * delta) + (2 * delta - 1) / (2 * delta) * src[q * n + i];   // (Bouzidi's, which needs no second cell)
                                }

                                double shut = 1;
                                fq[q] = fin;
                                if (!Solid[j] && open![wb + o] is var past && past > 0)
                                {
                                    shut = 1 - past;   // [fsi-kose] a corner's link: so much of it goes on past the corner
                                    fq[q] = shut * fin + past * src[q * n + j];
                                }

                                // momentum given to the body over this link: (f*_o + f_q)·c_o
                                rowFx += Cx[o] * shut * (fo + fin);
                                rowFy += Cy[o] * shut * (fo + fin);
                                if (tracked != null && (Solid[j] ? tracked[j] : tracked[y * nx + sx] || tracked[sy * nx + x]))
                                {
                                    tfx += Cx[o] * shut * (fo + fin - 2 * W[q]);
                                    tfy += Cy[o] * shut * (fo + fin - 2 * W[q]);
                                }
                            }
                            else
                            {
                                fq[q] = src[q * n + j];
                            }
                        }

                        if (tracked != null)
                        {
                            TrackedFx![i] = (float)tfx;
                            TrackedFy![i] = (float)tfy;
                        }

                        double rho = 0, mx = 0, my = 0;
                        for (int q = 0; q < 9; q++)
                        {
                            rho += fq[q];
                            mx += Cx[q] * fq[q];
                            my += Cy[q] * fq[q];
                        }

                        double ux = mx / rho, uy = my / rho;
                        double tau = tau0;
                        double pxx = 0, pyy = 0, pxy = 0;
                        if (cs > 0 || regularized)
                        {
                            for (int q = 0; q < 9; q++)
                            {
                                double neq = fq[q] - Equilibrium(q, rho, ux, uy);
                                pxx += Cx[q] * Cx[q] * neq;
                                pyy += Cy[q] * Cy[q] * neq;
                                pxy += Cx[q] * Cy[q] * neq;
                            }
                        }

                        if (cs > 0)
                        {
                            double qn = Math.Sqrt(pxx * pxx + pyy * pyy + 2 * pxy * pxy);
                            tau = 0.5 * (tau0 + Math.Sqrt(tau0 * tau0 + 18 * Math.Sqrt(2) * cs * cs * qn / rho));
                        }

                        // body force by the velocity shift of the equilibrium (Shan–Chen); physical u = u + F/(2ρ)
                        double uex = ux + tau * fxB / rho, uey = uy + tau * fyB / rho;
                        double keep = 1 - 1 / tau;
                        for (int q = 0; q < 9; q++) fe[q] = Equilibrium(q, rho, uex, uey);
                        if (regularized && (fxB != 0 || fyB != 0))
                        {
                            // Second moment of the non-equilibrium part relative to the shifted equilibrium.
                            pxx = pyy = pxy = 0;
                            for (int q = 0; q < 9; q++)
                            {
                                double neq = fq[q] - fe[q];
                                pxx += Cx[q] * Cx[q] * neq;
                                pyy += Cy[q] * Cy[q] * neq;
                                pxy += Cx[q] * Cy[q] * neq;
                            }
                        }

                        // With a body force the non-equilibrium part also carries momentum ρ(u − u_eq) = −τF; keep it, or the
                        // force would be applied only τ times.
                        double jx = rho * (ux - uex), jy = rho * (uy - uey);
                        for (int q = 0; q < 9; q++)
                        {
                            double neq = regularized
                                ? W[q] * (3 * (Cx[q] * jx + Cy[q] * jy)
                                          + 4.5 * ((Cx[q] * Cx[q] - 1.0 / 3) * pxx + (Cy[q] * Cy[q] - 1.0 / 3) * pyy + 2 * Cx[q] * Cy[q] * pxy))
                                : fq[q] - fe[q];
                            dst[q * n + i] = (float)(fe[q] + keep * neq);
                        }
                        Rho[i] = (float)rho;
                        Ux[i] = (float)(ux + 0.5 * fxB / rho);
                        Uy[i] = (float)(uy + 0.5 * fyB / rho);
                    }

                    _rowFx[y] = rowFx;
                    _rowFy[y] = rowFy;
                }
            });

            double fx = 0, fy = 0;
            for (int y = 0; y < ny; y++)
            {
                fx += _rowFx[y];
                fy += _rowFy[y];
            }

            BodyFx = fx;
            BodyFy = fy;
            (_f, _g) = (_g, _f);
            Steps++;
        }

        /// <summary>Vorticity ∂uy/∂x − ∂ux/∂y (central differences; 0 in solids).</summary>
        public float[] Vorticity()
        {
            var w = new float[Nx * Ny];
            for (int y = 1; y < Ny - 1; y++)
            for (int x = 1; x < Nx - 1; x++)
            {
                int i = Index(x, y);
                if (Solid[i]) continue;
                w[i] = 0.5f * (Uy[i + 1] - Uy[i - 1]) - 0.5f * (Ux[i + Nx] - Ux[i - Nx]);
            }

            return w;
        }
    }
}
