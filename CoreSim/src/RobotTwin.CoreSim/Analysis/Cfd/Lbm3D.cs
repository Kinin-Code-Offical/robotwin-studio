using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace RobotTwin.CoreSim.Analysis.Cfd
{
    /// <summary>How the four lateral sides of the 3D domain treat the flow.</summary>
    public enum LbmFarField
    {
        /// <summary>Equilibrium at the free-stream velocity (a velocity boundary: confines the flow like a moving wall).</summary>
        FreeStream,

        /// <summary>Open: ambient pressure (ρ = 1) outside, the velocity the edge already has; flow displaced by the body
        /// leaves sideways, as in unbounded air, and what is drawn in comes along with the stream (<see cref="Outer"/>).</summary>
        Open
    }

    /// <summary>
    /// [analysis] Three-dimensional lattice-Boltzmann flow solver (D3Q19). Collision: regularized BGK (Latt &amp; Chopard
    /// 2006: the non-equilibrium part is rebuilt from its second moment, which keeps the scheme stable down to τ → ½, i.e.
    /// at the real Reynolds number) with a Smagorinsky sub-grid eddy viscosity (LES). Walls: interpolated bounce-back
    /// (Bouzidi, Firdaouss &amp; Lallemand 2001) where the distance to the true surface along each link is known, which makes
    /// curved walls second-order accurate instead of a staircase; half-way bounce-back elsewhere. Force on the body by
    /// momentum exchange over every fluid–solid link. Inflow at −x, zero-gradient outflow at +x, far field on the four
    /// lateral sides (<see cref="FarField"/>). Parallel over z slices, deterministic.
    /// </summary>
    public sealed partial class Lbm3D
    {
        public static readonly int[] Cx = { 0, 1, -1, 0, 0, 0, 0, 1, -1, 1, -1, 1, -1, 1, -1, 0, 0, 0, 0 };
        public static readonly int[] Cy = { 0, 0, 0, 1, -1, 0, 0, 1, -1, -1, 1, 0, 0, 0, 0, 1, -1, 1, -1 };
        public static readonly int[] Cz = { 0, 0, 0, 0, 0, 1, -1, 0, 0, 0, 0, 1, -1, -1, 1, 1, -1, -1, 1 };
        public static readonly double[] W;
        public static readonly int[] Opp = new int[19];

        static Lbm3D()
        {
            W = new double[19];
            for (int q = 0; q < 19; q++)
            {
                int s = Math.Abs(Cx[q]) + Math.Abs(Cy[q]) + Math.Abs(Cz[q]);
                W[q] = s == 0 ? 1.0 / 3 : s == 1 ? 1.0 / 18 : 1.0 / 36;
                for (int p = 0; p < 19; p++)
                    if (Cx[p] == -Cx[q] && Cy[p] == -Cy[q] && Cz[p] == -Cz[q])
                        Opp[q] = p;
            }

            BuildSimdTables();   // [per-simd] Analysis/Cfd/Lbm3D.Simd.cs
        }

        static partial void BuildSimdTables();

        private float[] _f, _g;
        private readonly double[] _sliceF;

        // [walls] Per boundary cell, 19 wall fractions Δ (NaN = no interpolation on that link): the true surface lies Δ·|c|
        // from the fluid node along the link into the solid.
        private int[]? _wallBase;
        private float[] _wall = Array.Empty<float>();

        public Lbm3D(int nx, int ny, int nz, double tau, double inletUx)
        {
            Nx = nx;
            Ny = ny;
            Nz = nz;
            Tau = tau;
            Ux0 = inletUx;
            long n = (long)nx * ny * nz;
            if (n * 19 > int.MaxValue) throw new ArgumentException("ızgara çok büyük");
            Solid = new bool[n];
            _f = new float[19 * n];
            _g = new float[19 * n];
            _ux = new float[n];
            _uy = new float[n];
            _uz = new float[n];
            _rho = new float[n];
            _sliceF = new double[nz * 3];
            int cells = (int)n;
            for (int i = 0; i < cells; i++)
            {
                for (int q = 0; q < 19; q++) _f[q * cells + i] = (float)Equilibrium(q, 1, inletUx, 0, 0);
                Ux[i] = (float)inletUx;
                Rho[i] = 1;
            }
        }

        public int Nx { get; }
        public int Ny { get; }
        public int Nz { get; }

        /// <summary>Molecular relaxation time τ0 (ν = (τ0 − ½)/3 in lattice units).</summary>
        public double Tau { get; set; }

        /// <summary>
        /// [girdap-gucu] The sub-grid model's constant for air that flows round a body, sheared by it: a tenth, as the literature has it for such flows (0.17 is that of turbulence with no body near).
        /// With 0.17 the eddies' viscosity thickened the air next to a round body, and it left the body too soon: a ball on 13 cells took 45 % too much, with a tenth 34 %, on 20 cells 20 and 11 %.
        /// Less than this costs what has edges its drag (a plate −15 % at 0.05), and with none at all a cube's and a cylinder's air blows up.
        /// </summary>
        public const double Eddies = 0.1;

        /// <summary>Smagorinsky constant of the sub-grid model (0 = none: direct simulation).</summary>
        public double Smagorinsky { get; set; } = Eddies;

        /// <summary>Regularized collision (default); false = plain BGK.</summary>
        public bool Regularized { get; set; } = true;

        public LbmFarField FarField { get; set; } = LbmFarField.FreeStream;

        /// <summary>
        /// [d3-5] The two z faces wrap onto each other: a body spanning the box in z is infinitely long (a cylinder across a
        /// wind tunnel, a wing section), with no ends and no far field there.
        /// </summary>
        public bool PeriodicZ { get; set; }

        /// <summary>
        /// Width (cells) of the absorbing layer along the inlet, outlet and the four sides: the viscosity rises smoothly to
        /// <see cref="SpongeViscosity"/> there, so pressure waves and eddies die out before they reach the boundary instead of
        /// reflecting back at the body (needed at high Reynolds numbers, where the fluid itself barely damps them).
        /// 0 = none.
        /// </summary>
        public int Sponge { get; set; }

        /// <summary>[d3-1] Whether the absorbing layer also lines the bottom face (false over a ground plane: a road, a floor).</summary>
        public bool SpongeBottom { get; set; } = true;

        /// <summary>
        /// [d3-1] The bottom face is a free-slip ground (specular reflection half a cell below the first row): the air slides
        /// along it with no boundary layer, as over a road moving with it. A resting no-slip floor's boundary layer is far
        /// thinner than a cell at a car's Reynolds number and, unresolved, ran away.
        /// </summary>
        public bool FloorSlip { get; set; }

        private static readonly int[] MirrorZ = BuildMirrorZ();

        private static int[] BuildMirrorZ()
        {
            var m = new int[19];
            for (int q = 0; q < 19; q++)
                for (int p = 0; p < 19; p++)
                    if (Cx[p] == Cx[q] && Cy[p] == Cy[q] && Cz[p] == -Cz[q]) m[q] = p;
            return m;
        }

        /// <summary>Kinematic viscosity (lattice units) at the outer edge of the absorbing layer.</summary>
        public double SpongeViscosity { get; set; } = 0.03;

        public double Ux0 { get; set; }

        /// <summary>
        /// [cfd-sinir] The density the x− face is held at (p = c_s²·ρ, lattice units), or NaN for the velocity inlet
        /// (<see cref="Ux0"/>). Zou and He's pressure boundary (as Hecht and Harting give it for D3Q19): the five populations that
        /// enter through the face are set after streaming from those that leave, so that the cell's density is the one given,
        /// its velocity along the face nothing, and the flow through it whatever the pressures and the duct make it.
        /// </summary>
        public double InletDensity { get; set; } = double.NaN;

        /// <summary>[cfd-sinir] The density the x+ face is held at, as <see cref="InletDensity"/>, or NaN for the zero-gradient outflow.</summary>
        public double OutletDensity { get; set; } = double.NaN;

        /// <summary>
        /// [cfd-sinir] The densities the y− and y+, z− and z+ faces are held at by the same pressure boundary, or NaN for what
        /// those faces otherwise are (the far field; z wraps when <see cref="PeriodicZ"/>, which takes precedence).
        /// </summary>
        public double YMinDensity { get; set; } = double.NaN;

        public double YMaxDensity { get; set; } = double.NaN;

        public double ZMinDensity { get; set; } = double.NaN;

        public double ZMaxDensity { get; set; } = double.NaN;

        /// <summary>
        /// [cfd-sinir] Faces held at a velocity (lattice units), in the order x−, x+, y−, y+, z−, z+; null where a face is not.
        /// Each of its cells takes, after streaming, the equilibrium at that velocity and the density of the cell just inside
        /// it at the last step: a velocity inlet, or an outlet that draws a given flow.
        /// </summary>
        public (double X, double Y, double Z)?[] FaceVelocity { get; } = new (double, double, double)?[6];

        /// <summary>
        /// [cfd-sinir] Each cell's drag (lattice units, per step; null or 0: none): Brinkman's force −σ·ρ·u, by Guo's forcing
        /// (the velocity taken half a step on, the populations given the force's moments). A porous region's resistance:
        /// σ = μ·Δt/(K·ρ) for a permeability K.
        /// </summary>
        public float[]? Resistance { get; set; }

        /// <summary>[cfd-sinir] The flow through a slice across an axis (0 x, 1 y, 2 z) at <paramref name="index"/>: Σ ρ·u along it over its fluid cells.</summary>
        public double FlowRate(int axis, int index)
        {
            double q = 0;
            ForSlice(axis, index, i => q += Rho[i] * (axis == 0 ? Ux[i] : axis == 1 ? Uy[i] : Uz[i]));
            return q;
        }

        /// <summary>
        /// [cift-adim] The mass these cells give the fluid cells round them in the step to come, less what those give them (lattice
        /// units), each cell's by its <paramref name="share"/>: what flows in through a face whose layer they are, a cell of two faces
        /// shared between them. Mass goes from cell to cell and none is lost, so in a settled flow the faces' sum is nought, whichever
        /// way they meet; the flows through slices across the box are not, where a corner lies between two open faces. (Without the
        /// GPU only: it reads the populations.)
        /// </summary>
        public double Given(int[] cells, double[] share)
        {
            int nx = Nx, ny = Ny, nz = Nz, n = nx * ny * nz;
            double sum = 0;
            for (int c = 0; c < cells.Length; c++)
            {
                int i = cells[c], x = i % nx, y = i / nx % ny, z = i / (nx * ny);
                if (Solid[i]) continue;
                double given = 0;
                for (int q = 1; q < 19; q++)
                {
                    int tx = x + Cx[q], ty = y + Cy[q], tz = z + Cz[q];
                    if (PeriodicZ) tz = (tz + nz) % nz;
                    if (tx < 0 || ty < 0 || tz < 0 || tx >= nx || ty >= ny || tz >= nz) continue;
                    int j = (tz * ny + ty) * nx + tx;
                    if (!Solid[j]) given += _f[q * n + i] - _f[Opp[q] * n + j];
                }

                sum += share[c] * given;
            }

            return sum;
        }

        /// <summary>[cfd-sinir] The mean pressure over a slice across an axis (c_s²·ρ, lattice units).</summary>
        public double MeanPressure(int axis, int index)
        {
            double p = 0;
            int n = 0;
            ForSlice(axis, index, i =>
            {
                p += Rho[i] / 3.0;
                n++;
            });
            return n > 0 ? p / n : double.NaN;
        }

        private void ForSlice(int axis, int index, Action<int> fluid)
        {
            int na = axis == 0 ? Ny : Nx, nb = axis == 2 ? Ny : Nz;
            for (int b = 0; b < nb; b++)
                for (int a = 0; a < na; a++)
                {
                    int i = axis == 0 ? Index(index, a, b) : axis == 1 ? Index(a, index, b) : Index(a, b, index);
                    if (!Solid[i]) fluid(i);
                }
        }

        /// <summary>[cfd-sinir] The flow through the slice at <paramref name="x"/> (Σ ρ·u_x over its fluid cells: mass per step, lattice units).</summary>
        public double FlowRate(int x)
        {
            double q = 0;
            for (int z = 0; z < Nz; z++)
                for (int y = 0; y < Ny; y++)
                {
                    int i = Index(x, y, z);
                    if (!Solid[i]) q += Rho[i] * Ux[i];
                }

            return q;
        }

        /// <summary>[cfd-sinir] The mean pressure over the slice at <paramref name="x"/>'s fluid cells (c_s²·ρ, lattice units).</summary>
        public double MeanPressure(int x)
        {
            double p = 0;
            int n = 0;
            for (int z = 0; z < Nz; z++)
                for (int y = 0; y < Ny; y++)
                {
                    int i = Index(x, y, z);
                    if (Solid[i]) continue;
                    p += Rho[i] / 3.0;
                    n++;
                }

            return n > 0 ? p / n : double.NaN;
        }

        /// <summary>
        /// [cfd-sinir] Zou and He on an x face: the populations entering through it (side +1: the x− face, entering along +x;
        /// −1: the x+ face) from the others, for density <paramref name="rho"/> and no velocity along the face.
        /// </summary>
        private static readonly int[][] Axes = { Cx, Cy, Cz };

        private static readonly int[] Opposite = BuildOpposite();

        private static int[] BuildOpposite()
        {
            var o = new int[19];
            for (int q = 0; q < 19; q++)
                for (int p = 0; p < 19; p++)
                    if (Cx[p] == -Cx[q] && Cy[p] == -Cy[q] && Cz[p] == -Cz[q]) o[q] = p;
            return o;
        }

        /// <summary>
        /// [cfd-sinir] Zou and He on any face (Hecht and Harting's D3Q19 form): <paramref name="axis"/> 0, 1, 2 for x, y, z;
        /// <paramref name="side"/> +1 the face at 0 (entering along +axis), −1 the far one. The normal velocity from the known
        /// populations, u_n = side·(1 − (Σ_{c_n=0} f + 2·Σ_{c_n=−side} f)/ρ); each entering population its opposite plus
        /// c_n·ρu_n/3 (along the axis) or /6 (diagonal), less the half of the face's own tangential momentum along its tangent.
        /// </summary>
        private static void ZouHe(Span<double> f, double rho, int axis, int side)
        {
            var cn = Axes[axis];
            double s0 = 0, sOut = 0;
            Span<double> nt = stackalloc double[3];
            for (int q = 0; q < 19; q++)
            {
                if (cn[q] == 0)
                {
                    s0 += f[q];
                    for (int t = 0; t < 3; t++)
                        if (t != axis) nt[t] += 0.5 * Axes[t][q] * f[q];
                }
                else if (cn[q] == -side) sOut += f[q];
            }

            double m = rho * side * (1 - (s0 + 2 * sOut) / rho);
            for (int q = 0; q < 19; q++)
            {
                if (cn[q] != side) continue;
                bool along = Axes[0][q] * Axes[0][q] + Axes[1][q] * Axes[1][q] + Axes[2][q] * Axes[2][q] == 1;
                double v = f[Opposite[q]] + cn[q] * m / (along ? 3 : 6);
                for (int t = 0; t < 3; t++)
                    if (t != axis) v -= Axes[t][q] * nt[t];
                f[q] = v;
            }
        }

        private static void ZouHeX(Span<double> f, double rho, int side)
        {
            double s0 = f[0] + f[3] + f[4] + f[5] + f[6] + f[15] + f[16] + f[17] + f[18];
            double nxy = 0.5 * (f[3] - f[4] + f[15] - f[16] + f[17] - f[18]);
            double nxz = 0.5 * (f[5] - f[6] + f[15] - f[16] - f[17] + f[18]);
            if (side > 0)
            {
                double ux = 1 - (s0 + 2 * (f[2] + f[8] + f[10] + f[12] + f[14])) / rho, m = rho * ux;
                f[1] = f[2] + m / 3;
                f[7] = f[8] + m / 6 - nxy;
                f[9] = f[10] + m / 6 + nxy;
                f[11] = f[12] + m / 6 - nxz;
                f[13] = f[14] + m / 6 + nxz;
            }
            else
            {
                double ux = -1 + (s0 + 2 * (f[1] + f[7] + f[9] + f[11] + f[13])) / rho, m = rho * ux;
                f[2] = f[1] - m / 3;
                f[8] = f[7] - m / 6 + nxy;
                f[10] = f[9] - m / 6 - nxy;
                f[12] = f[11] - m / 6 + nxz;
                f[14] = f[13] - m / 6 - nxz;
            }
        }

        /// <summary>
        /// [air] A box in still or moving ambient air instead of a wind tunnel: there is no inlet, and every face is a far
        /// field. A population entering along the ambient air's direction carries the ambient air
        /// (<see cref="AmbientX"/>, …); every other one enters at ambient pressure (ρ = 1) with the velocity the edge
        /// already has, so air pushed by a moving part leaves the box freely.
        /// </summary>
        public bool WorldBox { get; set; }

        /// <summary>[air] Ambient air velocity at the faces of a <see cref="WorldBox"/> (lattice units).</summary>
        public double AmbientX { get; set; }

        public double AmbientY { get; set; }
        public double AmbientZ { get; set; }

        /// <summary>
        /// [air] Velocity of the solid surface in each solid cell (lattice units, x, y, z per cell; null = every wall at
        /// rest). A moving wall gives the air its own velocity (Ladd 1994): air is pushed and dragged by moving parts.
        /// </summary>
        public float[]? WallVelocity { get; set; }

        /// <summary>
        /// [air] Signed distance to the nearest solid surface per cell (cells; negative inside). When set and no
        /// <see cref="SetWallFractions"/> table exists, each fluid–solid link takes its true wall position Δ = d₀/(d₀ − d₁)
        /// from it, so a moving part keeps a curved wall without rebuilding a table.
        /// </summary>
        public float[]? WallDistance { get; set; }

        /// <summary>
        /// [d3-10] A box nested in a coarser one (<see cref="LbmNest"/>): per cell, ρ, ux, uy, uz of the air just outside
        /// the box at that cell (4 floats per cell, read only at the box's faces). When set, every population entering through
        /// a face is the equilibrium of that state, whatever the inlet, far field or world-box settings say.
        /// </summary>
        public float[]? Nest { get; set; }

        /// <summary>
        /// [d3-8] Which piece each solid cell belongs to (−1: none), for <see cref="PieceForce"/>: the force and the moment
        /// (about the lattice origin, cell centres at integer + ½) the air puts on each piece this step, 6 per piece.
        /// </summary>
        public int[]? Owner { get; set; }

        /// <summary>[d3-8] How many pieces <see cref="Owner"/> names.</summary>
        public int Pieces { get; set; }

        /// <summary>[d3-8] Fx, Fy, Fz, Mx, My, Mz per piece (lattice units), from the last step.</summary>
        public double[] PieceForce { get; private set; } = Array.Empty<double>();

        private double[] _slicePieces = Array.Empty<double>();

        /// <summary>
        /// [zemin-yasasi] The solid cells of a floor facing up (null: none). The air goes back up from it as it came down and loses along it what the
        /// wall law takes (<see cref="WallDrag"/>): held still at the wall, a cell's own eddy viscosity, which knows no wall, dragged the air ten
        /// times as hard, and the slow air over a floor stood as high as the parts on it. A part's own surface holds the air still: its edges part
        /// the air from it long before a law for long flat walls could hold.
        /// </summary>
        public bool[]? Floor { get; set; }

        /// <summary>
        /// [dama] What share of its velocity's jump over a step a cell beside a moving wall gives back. A lattice keeps a chequerboard of velocities and
        /// densities that changes sign at every step, which no viscosity wears down: a wall moving through the cells, or along them, filled the air
        /// with one a sixth of its speed high, and it carried the wall's push the wrong way (a floor going under still air drove it backwards at
        /// half its speed, and a cube on 24 cells took half of what the same wind gives it). Worn down where it starts it is gone everywhere;
        /// in every cell it would hold back a wake's eddies as well (a cylinder's shed 13 % slower). The weaker the eddies finer than a cell are taken, the
        /// more of it is left to wear down: with <see cref="Eddies"/> a cube going through the cells took 0.14 less than standing with a share of 0.05,
        /// what it takes standing with 0.15 to 0.3 (on 16 cells and on 24, where 0.05 left 0.22 out; 0.04 less on 10 with 0.2).
        /// </summary>
        internal const double Calm = 0.2;

        /// <summary>[air] Only links into these solid cells add to <see cref="BodyFx"/> (null = every solid).</summary>
        public bool[]? ForceMask { get; set; }

        public bool[] Solid { get; }

        /// <summary>
        /// [yuzey-hucre] How far beside a cell's middle (cells, along each axis) its distance to a part's surface is read. A part laid out with the cells has its faces
        /// right through their middles: no wall stood there, the cells behind took the air for half a cell further on every side, and a cube of 12 cells
        /// was pushed with 0.85 of what it is at any other place; counted as solid they made it as much too big. So read, one face of two has its
        /// cells in the part and the other in the air.
        /// </summary>
        public const double Aside = 1e-3;

        private readonly float[] _ux, _uy, _uz, _rho;

        /// <summary>
        /// The air's velocity and density in every cell (lattice units). [hava-hiz] With the steps on the GPU they come back when they are read,
        /// not after every step: read them from here each time rather than keeping the array over a <see cref="Step"/>.
        /// </summary>
        public float[] Ux => Back(_ux);

        public float[] Uy => Back(_uy);

        public float[] Uz => Back(_uz);

        public float[] Rho => Back(_rho);

        private float[] Back(float[] field)
        {
            if (_stale) Bring();
            return field;
        }

        /// <summary>
        /// [hava-hiz] The forces are added up over the steps for <see cref="TakeForces"/>: on the GPU they stay there until then, and
        /// <see cref="BodyFx"/>… are not kept (with <see cref="Owner"/>'s pieces they come back each step all the same).
        /// </summary>
        public bool SumsForces { get; set; }

        private double _sumFx, _sumFy, _sumFz;

        private void AddForces() => (_sumFx, _sumFy, _sumFz) = (_sumFx + BodyFx, _sumFy + BodyFy, _sumFz + BodyFz);

        /// <summary>[hava-hiz] The body's force summed over the steps since the last call (<see cref="SumsForces"/>).</summary>
        public (double X, double Y, double Z) TakeForces()
        {
            var sum = (_sumFx, _sumFy, _sumFz);
            if (_gpu?.TakeForces() is { } there) sum = (sum._sumFx + there.X, sum._sumFy + there.Y, sum._sumFz + there.Z);
            (_sumFx, _sumFy, _sumFz) = (0, 0, 0);
            return sum;
        }

        public double BodyFx { get; private set; }
        public double BodyFy { get; private set; }
        public double BodyFz { get; private set; }
        public long Steps { get; private set; }

        /// <summary>Fluid–solid links that use the interpolated (curved) wall.</summary>
        public int CurvedLinks { get; private set; }

        public int Index(int x, int y, int z) => (z * Ny + y) * Nx + x;

        public static double Equilibrium(int q, double rho, double ux, double uy, double uz)
        {
            double cu = Cx[q] * ux + Cy[q] * uy + Cz[q] * uz;
            double uu = ux * ux + uy * uy + uz * uz;
            return W[q] * rho * (1 + 3 * cu + 4.5 * cu * cu - 1.5 * uu);
        }

        public void SetCell(int x, int y, int z, double ux, double uy, double uz)
        {
            int n = Nx * Ny * Nz, i = Index(x, y, z);
            if (_gpu != null)
            {
                _gpu.SetEquilibrium(i, 1, ux, uy, uz);   // [per-gpu]
                return;
            }

            for (int q = 0; q < 19; q++) _f[q * n + i] = (float)Equilibrium(q, 1, ux, uy, uz);
            (Rho[i], Ux[i], Uy[i], Uz[i]) = (1, (float)ux, (float)uy, (float)uz);
        }

        /// <summary>
        /// [yan-emis] What the air outside a tunnel's open sides holds back the air drawn in through them with, in ρ·U times its speed. Chosen by trial, not derived: the width of the tunnel hardly matters with it, a cube
        /// takes 1.04 and 1.05 of ½ρv²A in one 4 and 8 cubes wide, a plate 1.15 in both (other first gusts change either by some 0.03). With nought an eddy going by a side draws in more and more; with the lattice's own (some ten) the
        /// side is as good as a wall (a cylinder in a tunnel 5 and 12 of its diameters wide: 1.70 and 1.43).
        /// </summary>
        private const double Outer = 2;

        /// <summary>[iz-uyanis] How strong the first gusts are, as a share of the speed the air is met at (<see cref="Gust"/>); a room's and the open air's are some times stronger.</summary>
        public const double Gusts = 0.01;

        private static readonly double[] GustPhase = { 0.3, 1.9, 4.1, 2.6, 5.7, 0.9, 3.3, 1.2, 5.1, 2.2, 4.6, 0.1, 3.8, 5.5, 1.5, 2.9, 4.9, 0.6 };

        /// <summary>
        /// [iz-uyanis] The small eddies any air has, at a place in a box <paramref name="length"/> long: six sizes of them, down to a sixth of the box, 1 in the mean square each way, no air pressed
        /// together. Air begun perfectly even flowed round an even body (a cube, a ball, a plate) as evenly for ever: its wake never woke, what lies behind it was sucked back a quarter
        /// as hard, and a cube had 0.77 of ½ρv²A for 1.05. Laid once they go out with the air; a wake they woke goes on by itself, and a slow flow damps them.
        /// </summary>
        public static Mechanics.Vec3 Gust(double x, double y, double z, double length)
        {
            double a = 0, b = 0, c = 0;
            for (int m = 1; m <= 6; m++)
            {
                double k = 2 * Math.PI * m / length;
                int p = 3 * (m - 1);
                a += Math.Sin(k * z + GustPhase[p]) + Math.Cos(k * y + GustPhase[p + 1]);
                b += Math.Sin(k * x + GustPhase[p + 2]) + Math.Cos(k * z + GustPhase[p]);
                c += Math.Sin(k * y + GustPhase[p + 1]) + Math.Cos(k * x + GustPhase[p + 2]);
            }

            return new Mechanics.Vec3(a, b, c) / Math.Sqrt(6);
        }

        /// <summary>
        /// [iz-uyanis] Lays the first gusts (<see cref="Gust"/>) over the air as it goes, for air met at <paramref name="speed"/> (lattice units). For boxes in one another: the
        /// first cell's corner, a cell and the outermost box's length, all in one unit.
        /// </summary>
        public void Stir(double speed, Mechanics.Vec3 corner = default, double cell = 1, double length = 0)
        {
            if (!(speed > 0)) return;
            if (!(length > 0)) length = cell * Math.Max(Nx, Math.Max(Ny, Nz));
            for (int z = 0, i = 0; z < Nz; z++)
            for (int y = 0; y < Ny; y++)
            for (int x = 0; x < Nx; x++, i++)
            {
                if (Solid[i]) continue;
                var g = Gust(corner.X + (x + 0.5) * cell, corner.Y + (y + 0.5) * cell, corner.Z + (z + 0.5) * cell, length) * (Gusts * speed);
                AddMomentum(i, g.X, g.Y, g.Z);
            }
        }

        /// <summary>
        /// [air] A cell a moving part has just left becomes air again: what its neighbours of air hold, the mean of their populations
        /// ([hava-cerceve] their stress with their speed: started again at rest with the wall, the thin layers behind a part lost theirs at every
        /// cell it left); the wall's speed where it has none. The cells left
        /// together are all still <see cref="Solid"/> while they are filled; they are air once the caller sets them so.
        /// </summary>
        public void Uncover(int i, double ux, double uy, double uz)
        {
            int nx = Nx, ny = Ny, nz = Nz, n = nx * ny * nz;
            int x = i % nx, y = i / nx % ny, z = i / (nx * ny), count = 0, from = 0;
            double rho = 0, mx = 0, my = 0, mz = 0;
            for (int q = 1; q < 7; q++)
            {
                int ax = x + Cx[q], ay = y + Cy[q], az = z + Cz[q];
                if (ax < 0 || ay < 0 || az < 0 || ax >= nx || ay >= ny || az >= nz) continue;
                int a = (az * ny + ay) * nx + ax;
                if (Solid[a]) continue;
                from |= 1 << q;
                count++;
                rho += Rho[a];
                mx += Rho[a] * (double)Ux[a];
                my += Rho[a] * (double)Uy[a];
                mz += Rho[a] * (double)Uz[a];
            }

            if (count == 0)
            {
                rho = 1;
                if (_gpu != null) _gpu.SetEquilibrium(i, rho, ux, uy, uz);   // [per-gpu]
                else
                    for (int q = 0; q < 19; q++) _f[q * n + i] = (float)Equilibrium(q, rho, ux, uy, uz);
            }
            else
            {
                (ux, uy, uz) = (mx / rho, my / rho, mz / rho);
                rho /= count;
                if (_gpu != null) _gpu.Refill(i, from);
                else
                    for (int q = 0; q < 19; q++)
                    {
                        double sum = 0;
                        for (int k = 1; k < 7; k++)
                            if ((from & (1 << k)) != 0) sum += _f[q * n + i + Cx[k] + nx * (Cy[k] + ny * Cz[k])];
                        _f[q * n + i] = (float)(sum / count);
                    }
            }

            Rho[i] = (float)rho;
            Ux[i] = (float)ux;
            Uy[i] = (float)uy;
            Uz[i] = (float)uz;
            _gpu?.FieldChanged(i);
        }

        /// <summary>
        /// [hava-cerceve] All the air's velocity changed by the same (lattice units), as it is when the box that looks at it goes faster or
        /// slower: each cell keeps its density and its stress, f_q += f_eq(ρ, u + Δu) − f_eq(ρ, u). With it a box goes along with what flies
        /// through the air and solves the air as the flyer meets it, its walls standing still in their cells.
        /// </summary>
        public void Boost(double dux, double duy, double duz)
        {
            if (dux == 0 && duy == 0 && duz == 0) return;
            if (_gpu != null)
            {
                _gpu.Boost(dux, duy, duz);
                _stale = true;   // [hava-hiz]
                return;
            }

            int nx = Nx, ny = Ny, n = nx * ny * Nz;
            var f = _f;
            double dd = dux * dux + duy * duy + duz * duz;
            Parallel.For(0, Nz, z =>
            {
                for (int i = z * nx * ny; i < (z + 1) * nx * ny; i++)
                {
                    if (Solid[i]) continue;
                    double rho = Rho[i], ux = Ux[i], uy = Uy[i], uz = Uz[i], along = 1.5 * (2 * (ux * dux + uy * duy + uz * duz) + dd);
                    for (int q = 0; q < 19; q++)
                    {
                        double cu = Cx[q] * ux + Cy[q] * uy + Cz[q] * uz, cd = Cx[q] * dux + Cy[q] * duy + Cz[q] * duz;
                        f[q * n + i] = (float)(f[q * n + i] + W[q] * rho * (3 * cd + 4.5 * cd * (2 * cu + cd) - along));
                    }

                    Ux[i] = (float)(Ux[i] + dux);
                    Uy[i] = (float)(Uy[i] + duy);
                    Uz[i] = (float)(Uz[i] + duz);
                }
            });
        }

        /// <summary>
        /// [zemin-yasasi] What a long flat wall takes a step from air going at <paramref name="u"/> along it half a cell off, u_τ² at unit density: ν·u/y up
        /// to y⁺ = 11.8, and past it (u/8.3)^(7/4)·(ν/y)^(1/4), from u⁺ = 8.3·y⁺^(1/7) (Werner and Wengle 1991).
        /// </summary>
        public static double WallDrag(double u, double nu) => !(u > 0) ? 0 : 0.5 * u > 139 * nu ? Math.Pow(u / 8.3, 1.75) * Math.Pow(2 * nu, 0.25) : 2 * nu * u;

        /// <summary>
        /// [walls] Where the true surface lies on each link from a fluid cell into a solid one: <paramref name="fraction"/>
        /// (x, y, z, q) gets the fluid cell and the direction q pointing into the solid and returns Δ ∈ (0, 1], the
        /// fraction of the link length to the surface, or NaN when it is not known (that link keeps the half-way wall).
        /// Call after <see cref="Solid"/> is set.
        /// </summary>
        public void SetWallFractions(Func<int, int, int, int, double> fraction)
        {
            int nx = Nx, ny = Ny, nz = Nz, n = nx * ny * nz;
            var bases = new int[n];
            var list = new List<float>();
            int curved = 0;
            for (int i = 0; i < n; i++) bases[i] = -1;
            for (int z = 0; z < nz; z++)
            for (int y = 0; y < ny; y++)
            for (int x = 0; x < nx; x++)
            {
                int i = (z * ny + y) * nx + x;
                if (Solid[i]) continue;
                int start = -1;
                for (int q = 1; q < 19; q++)
                {
                    int sx = x + Cx[q], sy = y + Cy[q], sz = z + Cz[q];
                    if (sx < 0 || sy < 0 || sz < 0 || sx >= nx || sy >= ny || sz >= nz || !Solid[(sz * ny + sy) * nx + sx]) continue;
                    double d = fraction(x, y, z, q);
                    if (double.IsNaN(d)) continue;
                    if (start < 0)
                    {
                        start = list.Count;
                        for (int k = 0; k < 19; k++) list.Add(float.NaN);
                    }

                    list[start + q] = (float)Math.Max(1e-3, Math.Min(1, d));
                    curved++;
                }

                bases[i] = start;
            }

            _wallBase = bases;
            _wall = list.ToArray();
            CurvedLinks = curved;
        }

        /// <summary>
        /// [air-follow] Moves the box over the world by whole cells: cell (x, y, z) takes what was at (x + sx, y + sy, z + sz),
        /// so every bit of air keeps its place in the world while the box goes with what flies through it. Cells the box
        /// leaves are dropped; those it enters start as the undisturbed air, at rest density with the ambient velocity
        /// (<see cref="AmbientX"/>…). <see cref="Solid"/> moves with it; the caller lays its parts and walls out again.
        /// </summary>
        public void Shift(int sx, int sy, int sz)
        {
            if (sx == 0 && sy == 0 && sz == 0) return;
            int nx = Nx, ny = Ny, nz = Nz, n = nx * ny * nz;
            double ax = AmbientX, ay = AmbientY, az = AmbientZ;
            if (_gpu != null) _gpu.Shift(sx, sy, sz);   // [per-gpu]
            else
            {
                var feq = new float[19];
                for (int q = 0; q < 19; q++) feq[q] = (float)Equilibrium(q, 1, ax, ay, az);
                var dst = _g;
                Parallel.For(0, nz, z =>
                {
                    for (int y = 0; y < ny; y++)
                    for (int x = 0; x < nx; x++)
                    {
                        int i = (z * ny + y) * nx + x, ox = x + sx, oy = y + sy, oz = z + sz;
                        bool inside = ox >= 0 && oy >= 0 && oz >= 0 && ox < nx && oy < ny && oz < nz;
                        int o = inside ? (oz * ny + oy) * nx + ox : -1;
                        for (int q = 0; q < 19; q++) dst[q * n + i] = inside ? _f[q * n + o] : feq[q];
                    }
                });
                (_f, _g) = (_g, _f);
            }

            Touch();
            Shifted(Solid, sx, sy, sz, false);
            Shifted(Rho, sx, sy, sz, 1f);
            Shifted(Ux, sx, sy, sz, (float)ax);
            Shifted(Uy, sx, sy, sz, (float)ay);
            Shifted(Uz, sx, sy, sz, (float)az);
            _gpu?.FieldsChanged();
            _wallBase = null;   // the walls are laid out again
            _wall = Array.Empty<float>();
        }

        /// <summary>
        /// [air-disk] Momentum added to a cell's air (lattice units: the change of its velocity at its density), as a propeller's
        /// disc pushes it: f_q += 3·w_q·ρ·(c_q · Δu), which adds ρ·Δu and no mass. The collision keeps it.
        /// </summary>
        public void AddMomentum(int i, double dux, double duy, double duz)
        {
            if (_gpu != null)
            {
                _gpu.AddMomentum(i, dux, duy, duz);   // [per-gpu]
                return;
            }

            int n = Nx * Ny * Nz;
            double rho = Rho[i];
            for (int q = 1; q < 19; q++)
            {
                double cu = Cx[q] * dux + Cy[q] * duy + Cz[q] * duz;
                if (cu != 0) _f[q * n + i] += (float)(3 * W[q] * rho * cu);
            }
        }

        /// <summary>[air-follow] One of the box's fields moved by whole cells as <see cref="Shift"/> moves the air, <paramref name="fill"/> where it enters.</summary>
        public void Shifted<T>(T[] a, int sx, int sy, int sz, T fill)
        {
            int nx = Nx, ny = Ny, nz = Nz;
            var copy = (T[])a.Clone();
            Parallel.For(0, nz, z =>
            {
                for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++)
                {
                    int ox = x + sx, oy = y + sy, oz = z + sz;
                    a[(z * ny + y) * nx + x] = ox >= 0 && oy >= 0 && oz >= 0 && ox < nx && oy < ny && oz < nz ? copy[(oz * ny + oy) * nx + ox] : fill;
                }
            });
        }

        public void Step(int count = 1, CancellationToken cancel = default)
        {
            if (_gpu != null)
            {
                // [per-gpu] the steps on the GPU, the forces back after the last and the fields when they are read
                if (count <= 0) return;
                _gpu.Step(count, cancel);
                Steps += count;
                return;
            }

            for (int s = 0; s < count; s++)
            {
                if ((s & 7) == 0) cancel.ThrowIfCancellationRequested();
                StepOnce();
                if (SumsForces) AddForces();
            }
        }

        /// <summary>
        /// [d3-10] What comes into a nested box in direction <paramref name="q"/> at its cell (x, y, z): the equilibrium of the coarse box's air half a cell back along that direction
        /// (with next to no viscosity that is what the cell there would send, its stress and all).
        /// [hava-yuzu] Along the face too: a population that comes in aslant had the air straight out from the cell, and where the wind changes along the face that was air put in or
        /// taken out at every cell of it.
        /// </summary>
        private double Entering(float[] nest, int q, int x, int y, int z)
        {
            var (ox, kx) = Beside(x, Cx[q], Nx);
            var (oy, ky) = Beside(y, Cy[q], Ny);
            var (oz, kz) = Beside(z, Cz[q], Nz);
            double rho = 0, ux = 0, uy = 0, uz = 0;
            for (int k = 0; k < 8; k++)
            {
                double w = ((k & 1) != 0 ? kx : 6 - kx) * ((k & 2) != 0 ? ky : 6 - ky) * ((k & 4) != 0 ? kz : 6 - kz) / 216.0;
                if (w == 0) continue;
                int j = 4 * (((z + ((k & 4) != 0 ? oz : 0)) * Ny + y + ((k & 2) != 0 ? oy : 0)) * Nx + x + ((k & 1) != 0 ? ox : 0));
                rho += w * nest[j];
                ux += w * nest[j + 1];
                uy += w * nest[j + 2];
                uz += w * nest[j + 3];
            }

            return Equilibrium(q, rho, ux, uy, uz);
        }

        /// <summary>Along one axis: which way the other air to read lies, and how many sixths of it. (The air kept for a cell on a face lies half a cell out from it, any other's at the cell.)</summary>
        private static (int To, int Sixths) Beside(int at, int c, int count)
        {
            bool low = at == 0, high = at == count - 1;
            if ((low && c > 0) || (high && c < 0)) return (0, 0);   // it comes in through this face
            if (low || high) return (low ? 1 : -1, c == 0 ? 2 : 4);
            if (c == 0) return (0, 0);
            return (-c, at - c == 0 || at - c == count - 1 ? 2 : 3);
        }

        private void StepOnce()
        {
            int nx = Nx, ny = Ny, nz = Nz, n = nx * ny * nz;
            var src = _f;
            var dst = _g;
            double tau0 = Tau, cs = Smagorinsky, u0 = Ux0;
            double rhoIn = InletDensity, rhoOut = OutletDensity;   // [cfd-sinir] NaN: the velocity inlet, the outflow
            double rhoY0 = YMinDensity, rhoY1 = YMaxDensity, rhoZ0 = ZMinDensity, rhoZ1 = ZMaxDensity;
            int sponge = Sponge;
            bool spongeBottom = SpongeBottom;
            double tauSponge = Math.Max(tau0, 3 * SpongeViscosity + 0.5);
            bool regularized = Regularized, open = FarField == LbmFarField.Open;
            var wallBase = _wallBase;
            var wall = _wall;
            var feqIn = new double[19];
            for (int q = 0; q < 19; q++) feqIn[q] = Equilibrium(q, 1, u0, 0, 0);
            bool box = WorldBox;
            double ax0 = AmbientX, ay0 = AmbientY, az0 = AmbientZ;
            var feqAmb = new double[19];
            for (int q = 0; q < 19; q++) feqAmb[q] = Equilibrium(q, 1, ax0, ay0, az0);
            var wv = WallVelocity;
            var nest = Nest;
            bool perZ = PeriodicZ;
            bool slipFloor = FloorSlip && !PeriodicZ;
            var wd = wallBase == null ? WallDistance : null;
            var mask = ForceMask;
            var solid = Solid;
            float[] uxA = Ux, uyA = Uy, uzA = Uz, rhoA = Rho;
            var resA = Resistance;   // [cfd-sinir]
            var fvA = FaceVelocity;
            bool fvAny = Array.Exists(fvA, v => v != null);
            var sliceF = _sliceF;
            var owner = Owner;
            int pieces = owner != null ? Math.Max(0, Pieces) : 0;
            if (pieces > 0 && _slicePieces.Length != nz * pieces * 6) _slicePieces = new double[nz * pieces * 6];
            if (pieces > 0) Array.Clear(_slicePieces, 0, _slicePieces.Length);
            var slicePieces = _slicePieces;
            // [perf] Where each population comes from, as an offset: a cell off the box's faces needs no edge test.
            var off = new int[19];
            for (int q = 0; q < 19; q++) off[q] = Cx[q] + Cy[q] * nx + Cz[q] * nx * ny;
            Mechanics.WorkTeam.For(nz, 1, z =>   // [perf] threads that stay awake from one step to the next
            {
                // [perf] Everything the loop reads as locals of this thread: a captured variable is a field of the closure,
                // loaded again at every use. The arithmetic is the same, in the same order: the results are bit for bit.
                var srcL = src;
                var dstL = dst;
                var solidL = solid;
                var offL = off;
                var cxL = Cx;
                var cyL = Cy;
                var czL = Cz;
                var wL = W;
                var oppL = Opp;
                float[] uxL = uxA, uyL = uyA, uzL = uzA, rhoL = rhoA;
                var wbL = wallBase;
                var wallL = wall;
                var wvL = wv;
                var wdL = wd;
                var resL = resA;
                var fvL = fvA;
                bool fvOn = fvAny;
                var maskL = mask;
                var floorL = Floor;
                double nuL = (tau0 - 0.5) / 3;
                int nxL = nx, nyL = ny, nzL = nz, nL = n, spongeL = sponge;
                bool boxL = box, openL = open, regL = regularized;
                double t0L = tau0, csL = cs, u0L = u0, tauSpongeL = tauSponge;
                double smagL = 18 * Math.Sqrt(2) * csL * csL;   // [per-simd] the eddy viscosity's factor, as the scalar path forms it
#if NET7_0_OR_GREATER
                bool simdL = SimdReady && resA == null;   // [cfd-sinir] cells with drag go the scalar way
#endif
                Span<double> fq = stackalloc double[19];
                Span<double> fe = stackalloc double[19];
                Span<double> lanes = stackalloc double[4];
                double sfx = 0, sfy = 0, sfz = 0;
                bool zInner = z > 0 && z < nzL - 1;
                for (int y = 0; y < nyL; y++)
                {
                    bool yzInner = zInner && y > 0 && y < nyL - 1;
                    for (int x = 0; x < nxL; x++)
                    {
                        int i = (z * nyL + y) * nxL + x;
#if NET7_0_OR_GREATER
                        // [per-simd] four plain interior cells at once, bit for bit as below (Analysis/Cfd/Lbm3D.Simd.cs)
                        if (simdL && yzInner && x >= 1 && x + 4 <= nxL - 1 && Plain4(solidL, offL, i))
                        {
                            for (int k = 0; k < 4; k++)
                            {
                                int xk = x + k;
                                double tk = t0L;
                                if (spongeL > 0)
                                {
                                    int edge = Math.Min(Math.Min(Math.Min(y, nyL - 1 - y), perZ ? int.MaxValue : Math.Min(spongeBottom ? z : int.MaxValue, nzL - 1 - z)), Math.Min(xk, nxL - 1 - xk));
                                    if (edge < spongeL)
                                    {
                                        double r = (spongeL - edge) / (double)spongeL;
                                        tk = t0L + (tauSpongeL - t0L) * r * r;
                                    }
                                }

                                lanes[k] = tk;
                            }

                            Collide4(srcL, dstL, nL, offL, i, System.Runtime.Intrinsics.Vector256.Create(lanes[0], lanes[1], lanes[2], lanes[3]), smagL, csL > 0, regL, rhoL, uxL, uyL, uzL);
                            x += 3;
                            continue;
                        }
#endif
                        if (solidL[i])
                        {
                            for (int q = 0; q < 19; q++) dstL[q * nL + i] = 0;
                            continue;
                        }

                        bool inner = yzInner && x > 0 && x < nxL - 1;
                        int wb = wbL != null ? wbL[i] : -1;
                        bool byMoving = false;
                        double takenX = 0, takenY = 0;   // [zemin-yasasi] what the floor under it takes from the air here
                        if (floorL != null && z > 0 && i - nxL * nyL is var under && solidL[under] && floorL[under])
                        {
                            double rx = uxL[i] - (wvL != null ? wvL[3 * under] : 0), ry = uyL[i] - (wvL != null ? wvL[3 * under + 1] : 0), along = Math.Sqrt(rx * rx + ry * ry);
                            if (along > 1e-9) (takenX, takenY) = (rx * WallDrag(along, nuL) / along, ry * WallDrag(along, nuL) / along);
                        }

                        bool zouIn = false, zouOut = false, zouY0 = false, zouY1 = false, zouZ0 = false, zouZ1 = false;
                        for (int q = 0; q < 19; q++)
                        {
                            int j;
                            if (inner) j = i - offL[q];
                            else
                            {
                                int sx = x - cxL[q], sy = y - cyL[q], sz = z - czL[q];
                                if (perZ)
                                {
                                    if (sz < 0) sz += nzL;
                                    else if (sz >= nzL) sz -= nzL;
                                }

                                if (nest != null && (sx < 0 || sx >= nxL || sy < 0 || sy >= nyL || sz < 0 || sz >= nzL))
                                {
                                    fq[q] = Entering(nest, q, x, y, z);
                                    continue;
                                }

                                if (slipFloor && sz < 0)
                                {
                                    // [d3-1] free-slip ground: what left the neighbour beside it downward comes back up, mirrored (before a
                                    // world box's far field: a box asked for a slip floor has its floor as the ground)
                                    int rx = Math.Max(0, Math.Min(nxL - 1, x - cxL[q])), ry = Math.Max(0, Math.Min(nyL - 1, y - cyL[q]));
                                    int r = (z * nyL + ry) * nxL + rx;
                                    fq[q] = solidL[r] ? srcL[oppL[q] * nL + i] : srcL[MirrorZ[q] * nL + r];
                                    continue;
                                }

                                if (boxL && (sx < 0 || sx >= nxL || sy < 0 || sy >= nyL || sz < 0 || sz >= nzL))
                                {
                                    // [air] Ambient air flows in along its own direction; elsewhere the face is open at ambient pressure, the air
                                    // leaving with the velocity it has. [air-disk] Where the edge's air flows in, it comes from the ambient air
                                    // at rest (or the wind): fed the edge's own inflow back, a propeller's slipstream drawing air in through a
                                    // face ran away to 0.3 of the lattice's speed there. The two blend over ±10⁻³ of the inflow (lattice
                                    // units), so an edge whose air is all but still does not hang on the rounding of its sign (float and
                                    // double took different sides and two runs of a box starting still parted by up to 4 %)
                                    double inflow = (sx < 0 ? uxL[i] : sx >= nxL ? -uxL[i] : 0) + (sy < 0 ? uyL[i] : sy >= nyL ? -uyL[i] : 0) + (sz < 0 ? uzL[i] : sz >= nzL ? -uzL[i] : 0);
                                    if (cxL[q] * ax0 + cyL[q] * ay0 + czL[q] * az0 > 0) fq[q] = feqAmb[q];
                                    else
                                    {
                                        double wIn = Math.Max(0, Math.Min(1, 0.5 + inflow * 500));
                                        fq[q] = wIn == 1 ? feqAmb[q] : wIn == 0 ? Equilibrium(q, 1, uxL[i], uyL[i], uzL[i]) : wIn * feqAmb[q] + (1 - wIn) * Equilibrium(q, 1, uxL[i], uyL[i], uzL[i]);
                                    }

                                    continue;
                                }

                                if (sx < 0 && !double.IsNaN(rhoIn))
                                {
                                    zouIn = true;   // [cfd-sinir] set below, once the populations leaving are in
                                    fq[q] = 0;
                                    continue;
                                }

                                if (sx >= nxL && !double.IsNaN(rhoOut))
                                {
                                    zouOut = true;
                                    fq[q] = 0;
                                    continue;
                                }

                                // [cfd-sinir] the pressure faces across y and z
                                if (sy < 0 && !double.IsNaN(rhoY0))
                                {
                                    zouY0 = true;
                                    fq[q] = 0;
                                    continue;
                                }

                                if (sy >= nyL && !double.IsNaN(rhoY1))
                                {
                                    zouY1 = true;
                                    fq[q] = 0;
                                    continue;
                                }

                                if (sz < 0 && !double.IsNaN(rhoZ0))
                                {
                                    zouZ0 = true;
                                    fq[q] = 0;
                                    continue;
                                }

                                if (sz >= nzL && !double.IsNaN(rhoZ1))
                                {
                                    zouZ1 = true;
                                    fq[q] = 0;
                                    continue;
                                }

                                if (sx < 0)
                                {
                                    // Velocity inlet as a moving wall half a cell upstream (Ladd): the mass flux is exactly ρ·u0.
                                    fq[q] = srcL[oppL[q] * nL + i] + 6 * wL[q] * cxL[q] * u0L;
                                    continue;
                                }

                                if (sy < 0 || sy >= nyL || sz < 0 || sz >= nzL)
                                {
                                    if (!openL)
                                    {
                                        fq[q] = feqIn[q];
                                        continue;
                                    }

                                    // Open far field: ambient pressure (ρ = 1) outside, the velocity this edge already has. [yan-emis] What it draws
                                    // in comes along with the stream, and the faster it is drawn the lower its pressure: by its own ½ρv² and by the
                                    // 2ρUv the air farther out, which has to follow, costs to move (<see cref="Outer"/>). Fed the edge's own inflow
                                    // back at the ambient pressure a tunnel's sides ran away as the first eddies went by them; let in at the stream's
                                    // velocity alone they were as good as walls, and pressed the air on what stands in it.
                                    double vy = sy < 0 || sy >= nyL ? uyL[i] : 0, vz = sz < 0 || sz >= nzL ? uzL[i] : 0;
                                    double inflow = (sy < 0 ? vy : -vy) + (sz < 0 ? vz : -vz), wIn = Math.Max(0, Math.Min(1, 0.5 + inflow * 500));
                                    fq[q] = wIn == 0 ? Equilibrium(q, 1, uxL[i], uyL[i], uzL[i]) : wIn * Equilibrium(q, 1 - 1.5 * (vy * vy + vz * vz) - 3 * Outer * u0L * inflow, u0L, vy, vz) + (1 - wIn) * Equilibrium(q, 1, uxL[i], uyL[i], uzL[i]);
                                    continue;
                                }

                                if (sx >= nxL) sx = x;   // outflow: zero gradient
                                j = (sz * nyL + sy) * nxL + sx;
                            }

                            if (!solidL[j])
                            {
                                fq[q] = srcL[q * nL + j];
                                continue;
                            }

                            // The population arriving from the wall. o points from this node into the solid.
                            int o = oppL[q];
                            double fo = srcL[o * nL + i];
                            double fin = fo;
                            double delta = wb >= 0 ? wallL[wb + o] : double.NaN;
                            if (wdL != null)
                            {
                                // [air] The signed distance is linear along a link across a flat face: Δ where it crosses zero.
                                double d0 = wdL[i], d1 = wdL[j];
                                if (d0 > 0 && d1 < 0) delta = Math.Max(1e-3, Math.Min(1, d0 / (d0 - d1)));
                            }

                            if (!double.IsNaN(delta))
                            {
                                if (delta < 0.5)
                                {
                                    // f_q(x) = 2Δ f*_o(x) + (1 − 2Δ) f*_o(x + c_q): needs the next fluid node away from the wall.
                                    int ax = x + cxL[q], ay = y + cyL[q], az = z + czL[q];
                                    if (ax >= 0 && ay >= 0 && az >= 0 && ax < nxL && ay < nyL && az < nzL)
                                    {
                                        int a = (az * nyL + ay) * nxL + ax;
                                        if (!solidL[a]) fin = 2 * delta * fo + (1 - 2 * delta) * srcL[o * nL + a];
                                    }
                                }
                                else
                                {
                                    // f_q(x) = f*_o(x) / 2Δ + (2Δ − 1)/2Δ · f*_q(x)
                                    fin = fo / (2 * delta) + (2 * delta - 1) / (2 * delta) * srcL[q * nL + i];
                                }
                            }

                            double uwx = 0, uwy = 0, uwz = 0;
                            bool up = floorL != null && floorL[j] && czL[q] > 0;
                            if (up) fin = srcL[MirrorZ[q] * nL + i] + rhoL[i] * ((wvL != null ? 6 * wL[q] * wvL[3 * j + 2] : 0) - 0.5 * (cxL[q] * takenX + cyL[q] * takenY));   // (a floor that comes up in the box's frame pushes the air up)
                            else if (wvL != null)
                            {
                                // [air] Moving wall (Ladd): + 2 w ρ (c_q·u_w)/c_s²; Bouzidi's far-side rule scales it by 1/2Δ.
                                uwx = wvL[3 * j];
                                uwy = wvL[3 * j + 1];
                                uwz = wvL[3 * j + 2];
                                double cu = cxL[q] * uwx + cyL[q] * uwy + czL[q] * uwz;
                                if (uwx != 0 || uwy != 0 || uwz != 0) byMoving = true;
                                if (cu != 0)
                                {
                                    double add = 6 * wL[q] * rhoL[i] * cu;
                                    if (!double.IsNaN(delta) && delta >= 0.5) add /= 2 * delta;
                                    fin += add;
                                }
                            }

                            fq[q] = fin;
                            if (maskL != null && !maskL[j]) continue;
                            // Momentum given to the body over this link (Mei et al.): (f*_o + f_q) c_o; on a moving wall the
                            // Galilean-invariant form of Wen et al. (2014) subtracts u_w (f*_o − f_q).
                            double mom = fo + fin, slip = fo - fin;
                            // [air] Gauge force: the ambient pressure (ρ = 1 at rest: 2 w_o per link) pushes on every side of a
                            // part in air; on a part resting on the ground it would otherwise press it down through the floor.
                            if (boxL) mom -= 2 * wL[o];
                            double lfx = cxL[o] * mom - uwx * slip, lfy = cyL[o] * mom - uwy * slip, lfz = czL[o] * mom - uwz * slip;
                            sfx += lfx;
                            sfy += lfy;
                            sfz += lfz;
                            if (pieces > 0 && owner![j] is var pc && pc >= 0 && pc < pieces)
                            {
                                // [d3-8] the piece this solid cell is part of, and the moment about the lattice origin at the
                                // link's middle (the wall half a cell from the fluid node)
                                double px = x + 0.5 + 0.5 * cxL[o], py = y + 0.5 + 0.5 * cyL[o], pz = z + 0.5 + 0.5 * czL[o];
                                int b = (z * pieces + pc) * 6;
                                slicePieces[b] += lfx;
                                slicePieces[b + 1] += lfy;
                                slicePieces[b + 2] += lfz;
                                slicePieces[b + 3] += py * lfz - pz * lfy;
                                slicePieces[b + 4] += pz * lfx - px * lfz;
                                slicePieces[b + 5] += px * lfy - py * lfx;
                            }
                        }

                        // [cfd-sinir] the pressure faces, after streaming: the entering populations from the leaving ones
                        int held = (zouIn ? 1 : 0) + (zouOut ? 1 : 0) + (zouY0 ? 1 : 0) + (zouY1 ? 1 : 0) + (zouZ0 ? 1 : 0) + (zouZ1 ? 1 : 0);
                        if (held > 1)
                        {
                            // [basinc-kosesi] where two such faces meet each one's rule lacks what comes in through the other (counted as
                            // none, it ran away at any speed): the edge rests at the mean of the pressures. Moving as the cell inside it
                            // does, it drove a flow of its own round the corner
                            double mean = ((zouIn ? rhoIn : 0) + (zouOut ? rhoOut : 0) + (zouY0 ? rhoY0 : 0) + (zouY1 ? rhoY1 : 0) + (zouZ0 ? rhoZ0 : 0) + (zouZ1 ? rhoZ1 : 0)) / held;
                            for (int q = 0; q < 19; q++) fq[q] = wL[q] * mean;
                        }
                        else if (zouIn) ZouHeX(fq, rhoIn, 1);
                        else if (zouOut) ZouHeX(fq, rhoOut, -1);
                        else if (zouY0) ZouHe(fq, rhoY0, 1, 1);
                        else if (zouY1) ZouHe(fq, rhoY1, 1, -1);
                        else if (zouZ0) ZouHe(fq, rhoZ0, 2, 1);
                        else if (zouZ1) ZouHe(fq, rhoZ1, 2, -1);
                        if (fvOn)
                        {
                            // [cfd-sinir] a face held at a velocity: the equilibrium there at the cell's last density
                            // ([hiz-kosesi] where two such faces meet, the mean of their velocities: the x face's went before the others')
                            int faces = 0, j = i;
                            (double X, double Y, double Z) v = (0, 0, 0);
                            void Held(bool there, int face, int inwards)
                            {
                                if (!there || !(fvL[face] is { } w)) return;
                                faces++;
                                j += inwards;
                                v = (v.X + w.X, v.Y + w.Y, v.Z + w.Z);
                            }

                            Held(x == 0, 0, 1);
                            Held(x == nxL - 1, 1, -1);
                            Held(y == 0, 2, nxL);
                            Held(y == nyL - 1, 3, -nxL);
                            Held(z == 0, 4, nxL * nyL);
                            Held(z == nzL - 1, 5, -nxL * nyL);
                            if (faces > 0)
                            {
                                // the density the flow has just inside, from that cell's populations of the last step
                                if (faces > 1) v = (v.X / faces, v.Y / faces, v.Z / faces);
                                double rb = 0;
                                for (int q = 0; q < 19; q++) rb += srcL[q * nL + j];
                                if (!(rb > 0)) rb = 1;
                                for (int q = 0; q < 19; q++) fq[q] = Equilibrium(q, rb, v.X, v.Y, v.Z);
                            }
                        }

                        double rho = 0, mx = 0, my = 0, mz = 0;
                        for (int q = 0; q < 19; q++)
                        {
                            double v = fq[q];
                            rho += v;
                            mx += cxL[q] * v;
                            my += cyL[q] * v;
                            mz += czL[q] * v;
                        }

                        double ux = mx / rho, uy = my / rho, uz = mz / rho;
                        // [cfd-sinir] a drag −σρu: the velocity half a step on, u = (m/ρ)/(1 + σ/2) (Guo)
                        double sigma = resL != null ? resL[i] : 0, gfx = 0, gfy = 0, gfz = 0;
                        if (sigma > 0)
                        {
                            double k = 1 / (1 + 0.5 * sigma);
                            ux *= k;
                            uy *= k;
                            uz *= k;
                            gfx = -sigma * rho * ux;
                            gfy = -sigma * rho * uy;
                            gfz = -sigma * rho * uz;
                        }

                        double uu = ux * ux + uy * uy + uz * uz;
                        double pxx = 0, pyy = 0, pzz = 0, pxy = 0, pyz = 0, pzx = 0;
                        for (int q = 0; q < 19; q++)
                        {
                            // Equilibrium(q, rho, ux, uy, uz), the same expression
                            double cq = cxL[q] * ux + cyL[q] * uy + czL[q] * uz;
                            fe[q] = wL[q] * rho * (1 + 3 * cq + 4.5 * cq * cq - 1.5 * uu);
                            double neq = fq[q] - fe[q];
                            pxx += cxL[q] * cxL[q] * neq;
                            pyy += cyL[q] * cyL[q] * neq;
                            pzz += czL[q] * czL[q] * neq;
                            pxy += cxL[q] * cyL[q] * neq;
                            pyz += cyL[q] * czL[q] * neq;
                            pzx += czL[q] * cxL[q] * neq;
                        }

                        double t0 = t0L;
                        if (spongeL > 0)
                        {
                            int edge = Math.Min(Math.Min(Math.Min(y, nyL - 1 - y), perZ ? int.MaxValue : Math.Min(spongeBottom ? z : int.MaxValue, nzL - 1 - z)), Math.Min(x, nxL - 1 - x));   // [d3-5] no layer across a periodic z; [d3-1] none on a ground
                            if (edge < spongeL)
                            {
                                double r = (spongeL - edge) / (double)spongeL;
                                t0 = t0L + (tauSpongeL - t0L) * r * r;
                            }
                        }

                        double tau = t0;
                        if (csL > 0)
                        {
                            double qn = Math.Sqrt(pxx * pxx + pyy * pyy + pzz * pzz + 2 * (pxy * pxy + pyz * pyz + pzx * pzx));
                            tau = 0.5 * (t0 + Math.Sqrt(t0 * t0 + 18 * Math.Sqrt(2) * csL * csL * qn / rho));
                        }

                        double keep = 1 - 1 / tau;
                        // [dama] a share of the step's jump given back
                        double calm = byMoving ? Calm : 0, jx = calm * (uxL[i] - ux), jy = calm * (uyL[i] - uy), jz = calm * (uzL[i] - uz), ju = ux * jx + uy * jy + uz * jz;
                        for (int q = 0; q < 19; q++)
                        {
                            double feq = fe[q];
                            double neq;
                            if (regL && sigma <= 0)   // [cfd-sinir] a cell with drag keeps its whole non-equilibrium: Guo's half-force is in its first moment
                            {
                                // Q_q : Π_neq with Q = c c − I/3; f_neq = w/(2 c_s⁴) Q:Π = 4.5 w Q:Π.
                                double cx = cxL[q], cy = cyL[q], cz = czL[q];
                                double qp = (cx * cx - 1.0 / 3) * pxx + (cy * cy - 1.0 / 3) * pyy + (cz * cz - 1.0 / 3) * pzz
                                            + 2 * (cx * cy * pxy + cy * cz * pyz + cz * cx * pzx);
                                neq = 4.5 * wL[q] * qp;
                            }
                            else
                            {
                                neq = fq[q] - feq;
                            }

                            double source = 0;
                            if (sigma > 0)
                            {
                                // Guo's source: (1 − 1/(2τ))·w·[3(c − u) + 9(c·u)c]·F
                                double cx = cxL[q], cy = cyL[q], cz = czL[q], cu = cx * ux + cy * uy + cz * uz;
                                source = (1 - 0.5 / tau) * wL[q] * (3 * ((cx - ux) * gfx + (cy - uy) * gfy + (cz - uz) * gfz) + 9 * cu * (cx * gfx + cy * gfy + cz * gfz));
                            }

                            double cj = cxL[q] * jx + cyL[q] * jy + czL[q] * jz, cv = cxL[q] * ux + cyL[q] * uy + czL[q] * uz;
                            dstL[q * nL + i] = (float)(feq + keep * neq + source + 3 * wL[q] * rho * (cj + 3 * cv * cj - ju));
                        }

                        rhoL[i] = (float)rho;
                        uxL[i] = (float)ux;
                        uyL[i] = (float)uy;
                        uzL[i] = (float)uz;
                    }
                }

                sliceF[3 * z] = sfx;
                sliceF[3 * z + 1] = sfy;
                sliceF[3 * z + 2] = sfz;
            });

            double fx = 0, fy = 0, fz = 0;
            for (int z = 0; z < nz; z++)
            {
                fx += _sliceF[3 * z];
                fy += _sliceF[3 * z + 1];
                fz += _sliceF[3 * z + 2];
            }

            BodyFx = fx;
            BodyFy = fy;
            BodyFz = fz;
            if (pieces > 0)
            {
                var pf = new double[pieces * 6];
                for (int z = 0; z < nz; z++)
                    for (int k = 0; k < pieces * 6; k++)
                        pf[k] += _slicePieces[z * pieces * 6 + k];
                PieceForce = pf;
            }
            (_f, _g) = (_g, _f);
            Steps++;
            if (SettleShare is var share && share > 0) Settle(share);
        }
    }
}
