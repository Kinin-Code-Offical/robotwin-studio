using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [buhar-hava] Air moving in a box of cells, solved as an incompressible gas whose own weight drives it (low Mach number):
    /// its velocity on the cells' faces, what it carries (a vapour, a mist, heat) in the cells. A step carries everything,
    /// momentum too, with the air through the faces, split along the axes, second order and limited, so what is carried is kept
    /// and never falls below nothing; spreads it by its eddies (k–ε); lifts what is lighter; and makes the velocity
    /// divergence-free again but for the volume that came in (<see cref="Source"/>) by the pressure, solved by conjugate
    /// gradients with a multigrid preconditioner from the last step's. A face between two cells is shut when a surface lies
    /// between their middles: a wall far thinner than a cell holds. The box's own sides are open to still air or a wind. It runs
    /// on one core (beside the rest of the world's physics), a vector's lanes at a time.
    /// Design: docs/gelistirici/tasarim/buhar-hava.md.
    /// </summary>
    public sealed partial class AirFlow
    {
        /// <summary>Cells along each axis, and the arrays' strides: a cell (i, j, k), each from 1, is at i + j·StrideY + k·StrideZ.</summary>
        public int Nx { get; }

        public int Ny { get; }
        public int Nz { get; }
        public int StrideY { get; }
        public int StrideZ { get; }
        public int Length { get; }

        /// <summary>The cells' faces along each axis (m), one more than the cells.</summary>
        public double[] FacesX { get; }

        public double[] FacesY { get; }
        public double[] FacesZ { get; }

        /// <summary>The air's velocity through each cell's lower face along x, y and z (m/s); 0 at a shut face.</summary>
        internal readonly float[] U, V, W;

        /// <summary>1 where a cell's lower face along x, y and z lets air through, 0 where it is shut.</summary>
        internal readonly float[] OpenX, OpenY, OpenZ;

        /// <summary>1 in a cell of air, 0 in a solid or a liquid.</summary>
        internal readonly float[] Air;

        /// <summary>What the air carries: each field's amount per cubic metre over the still air's.</summary>
        internal readonly float[][] Fields;

        /// <summary>How much lighter than the still air each cell's is, as a share of the still air's density: what lifts it.</summary>
        internal readonly float[] Lightness;

        /// <summary>The volume that comes into each cell (m³/s).</summary>
        internal readonly float[] Source;

        /// <summary>What walls slow the air beside them by (1/s).</summary>
        internal readonly float[] Drag;

        /// <summary>The wind round the box (m/s).</summary>
        public Vec3 Wind { get; set; }

        public Vec3 Gravity { get; set; } = new Vec3(0, 0, -9.81);

        /// <summary>What has left through the box's open sides of each field in the last <see cref="Step"/> (its units × m³), by side (x−, x+, y−, y+, z−, z+).</summary>
        internal readonly double[,] Left;

        /// <summary>Air's own diffusivity of momentum and of what it carries (m²/s).</summary>
        internal double Viscosity { get; set; } = 1.55e-5;

        internal double Diffusivity { get; set; } = 2.4e-5;

        /// <summary>How much better eddies carry heat and vapour than momentum (one over the turbulent Prandtl number).</summary>
        internal double EddyMixing { get; set; } = 1 / 0.85;

        /// <summary>The pressure's iterations in the last solve, and how far the flow was from keeping its volume (a cell's share in a step).</summary>
        public int Iterations { get; private set; }

        public double Error { get; private set; }

        internal readonly float[] Dx, Dy, Dz;          // each cell's width along an axis, by its index (1 …)
        internal readonly float[] Volume;
        private readonly float[] _invDx;
        private readonly float[][] _carried;           // the cells' own velocity, their eddies, then the fields
        private readonly float[] _share, _u0, _v0, _w0, _eddy, _phi, _face, _change, _gap;

        private static readonly int Lanes = System.Numerics.Vector<float>.Count;

        public AirFlow(double[] facesX, double[] facesY, double[] facesZ, int fields)
        {
            FacesX = facesX;
            FacesY = facesY;
            FacesZ = facesZ;
            (Nx, Ny, Nz) = (facesX.Length - 1, facesY.Length - 1, facesZ.Length - 1);
            StrideY = Nx + 1 + Math.Max(8, Lanes);   // a row's end may be read and written a whole vector on
            StrideZ = StrideY * (Ny + 2);
            Length = StrideZ * (Nz + 2) + Lanes;
            float[] New() => new float[Length];
            (U, V, W, OpenX, OpenY, OpenZ) = (New(), New(), New(), New(), New(), New());
            (Air, Lightness, Source, Drag, Volume) = (New(), New(), New(), New(), New());
            (_share, _u0, _v0, _w0, _eddy, _phi, _face, _change, _gap) = (New(), New(), New(), New(), New(), New(), New(), New(), New());
            Fields = new float[fields][];
            for (int f = 0; f < fields; f++) Fields[f] = New();
            Near = New();
            _carried = new float[5 + fields][];
            for (int f = 0; f < 5; f++) _carried[f] = New();
            for (int f = 0; f < fields; f++) _carried[5 + f] = Fields[f];
            Left = new double[fields, 6];
            _fed = new float[]?[fields];
            Tells = new float[fields];
            for (int f = 0; f < fields; f++) Tells[f] = float.MaxValue;
            float[] Widths(double[] faces, int length)
            {
                var d = new float[length];
                for (int i = 1; i < faces.Length; i++) d[i] = (float)(faces[i] - faces[i - 1]);
                return d;
            }

            Dx = Widths(facesX, StrideY + Lanes);
            Dy = Widths(facesY, Ny + 2);
            Dz = Widths(facesZ, Nz + 2);
            (_i0, _i1, _j0, _j1) = (new int[Nz + 2], new int[Nz + 2], new int[Nz + 2], new int[Nz + 2]);
            _invDx = new float[Dx.Length];
            for (int i = 1; i <= Nx; i++) _invDx[i] = 1 / Dx[i];
            for (int c = 0; c < Length; c++) _share[c] = 1;
            for (int k = 1; k <= Nz; k++)
                for (int j = 1; j <= Ny; j++)
                    for (int i = 1; i <= Nx; i++)
                    {
                        int c = At(i, j, k);
                        Volume[c] = Dx[i] * Dy[j] * Dz[k];
                        Air[c] = 1;
                    }

            StillEddies();
            Shut(null);
        }

        internal int At(int i, int j, int k) => i + j * StrideY + k * StrideZ;

        /// <summary>The middle of a cell (indices from 1).</summary>
        internal Vec3 Middle(int i, int j, int k) =>
            new Vec3(0.5 * (FacesX[i - 1] + FacesX[i]), 0.5 * (FacesY[j - 1] + FacesY[j]), 0.5 * (FacesZ[k - 1] + FacesZ[k]));

        /// <summary>The cell along an axis a coordinate falls in (from 1), or 0 outside.</summary>
        internal static int Find(double[] faces, double x)
        {
            if (!(x >= faces[0]) || !(x < faces[faces.Length - 1])) return 0;
            int at = Array.BinarySearch(faces, x);
            return at >= 0 ? at + 1 : ~at;
        }

        /// <summary>The cell a point is in, or 0 when it is outside the box.</summary>
        internal int CellAt(Vec3 p)
        {
            int i = Find(FacesX, p.X), j = Find(FacesY, p.Y), k = Find(FacesZ, p.Z);
            return i == 0 || j == 0 || k == 0 ? 0 : At(i, j, k);
        }

        /// <summary>The air's velocity in the middle of a cell, as it moved in the last step.</summary>
        internal Vec3 VelocityIn(int c) => new Vec3(_u0[c], _v0[c], _w0[c]);

        /// <summary>
        /// Shuts the faces for the cells of <see cref="Air"/> as they are and, where <paramref name="through"/> (the axis, the
        /// cell above the face) is given, those it says a surface crosses; then prepares the pressure's solve for them. The
        /// velocity at a face newly shut is stilled.
        /// </summary>
        internal void Shut(Func<int, int, bool>? through)
        {
            // (outside the box there is air)
            bool In(int a, int b, int d) => a < 1 || b < 1 || d < 1 || a > Nx || b > Ny || d > Nz || Air[At(a, b, d)] > 0;
            Each(Nz + 1, k0 =>
            {
                int k = k0 + 1;
                for (int j = 1; j <= Ny + 1; j++)
                    for (int i = 1; i <= Nx + 1; i++)
                    {
                        int c = At(i, j, k);
                        bool here = In(i, j, k);
                        if (j <= Ny && k <= Nz) OpenX[c] = here && In(i - 1, j, k) && !(through != null && through(0, c)) ? 1 : 0;
                        if (i <= Nx && k <= Nz) OpenY[c] = here && In(i, j - 1, k) && !(through != null && through(1, c)) ? 1 : 0;
                        if (i <= Nx && j <= Ny) OpenZ[c] = here && In(i, j, k - 1) && !(through != null && through(2, c)) ? 1 : 0;
                        U[c] *= OpenX[c];
                        V[c] *= OpenY[c];
                        W[c] *= OpenZ[c];
                    }
            });
            BuildPressure();
        }

        /// <summary>Fills the box with the wind.</summary>
        internal void Fill(Vec3 velocity)
        {
            for (int c = 0; c < Length; c++)
            {
                U[c] = (float)velocity.X * OpenX[c];
                V[c] = (float)velocity.Y * OpenY[c];
                W[c] = (float)velocity.Z * OpenZ[c];
            }
        }

        private static void Each(int slabs, Action<int> body)
        {
            for (int k = 0; k < slabs; k++) body(k);
        }

        // ------------------------------------------------------------------ what comes in, and what the cells hold

        private readonly System.Collections.Generic.List<int> _fedCells = new System.Collections.Generic.List<int>();
        private readonly float[]?[] _fed;

        /// <summary>Lets a field come into a cell at a rate (its units a second), through the next step.</summary>
        internal void Feed(int cell, int field, double rate)
        {
            (_fed[field] ??= new float[Length])[cell] += (float)rate;
            _fedCells.Add(cell);
        }

        /// <summary>Lets air come into a cell (m³/s; negative: out of it) through the next step.</summary>
        internal void Draw(int cell, double rate)
        {
            Source[cell] += (float)rate;
            _fedCells.Add(cell);
        }

        /// <summary>The step is over: nothing comes in until it is fed again.</summary>
        internal void Fed()
        {
            foreach (int c in _fedCells)
            {
                Source[c] = 0;
                foreach (var f in _fed)
                    if (f != null) f[c] = 0;
            }

            _fedCells.Clear();
        }

        /// <summary>From how much of each field (its amount per cubic metre) a cell counts as more than the room's air.</summary>
        internal readonly float[] Tells;

        /// <summary>All of a field in the box (its units × m³).</summary>
        internal double Total(float[] field)
        {
            double sum = 0;
            for (int k = 1; k <= Nz; k++)
                for (int j = 1; j <= Ny; j++)
                {
                    int row = At(0, j, k);
                    double line = 0;
                    for (int i = 1; i <= Nx; i++) line += field[row + i] * Dx[i];
                    sum += line * Dy[j] * Dz[k];
                }

            return sum;
        }

        internal void Scale(int field, float by)
        {
            var f = Fields[field];
            for (int c = 0; c < f.Length; c++) f[c] *= by;
        }

        /// <summary>A field that counts how long the first <paramref name="carriers"/> fields after the heat have been here: each second adds what they hold.</summary>
        internal void Age(int field, int carriers, double dt)
        {
            var age = Fields[field];
            for (int n = 1; n <= carriers; n++)
            {
                var f = Fields[n];
                for (int c = 0; c < age.Length; c++) age[c] += (float)dt * f[c];
            }
        }

        /// <summary>Every cell of air the last step worked on.</summary>
        internal void EachBusy(Action<int> body)
        {
            for (int k = _k0; k <= _k1; k++)
                for (int j = _j0[k]; j <= _j1[k]; j++)
                {
                    int row = At(0, j, k);
                    for (int c = row + _i0[k]; c <= row + _i1[k]; c++)
                        if (Air[c] > 0) body(c);
                }
        }

        /// <summary>The cells air leaves the box from through a side (x−, x+, y−, y+, z−, z+): the cell, its middle, and how much leaves (m³/s).</summary>
        internal void EachAtSide(int side, Action<int, Vec3, double> body)
        {
            int axis = side / 2, last = axis == 0 ? Nx : axis == 1 ? Ny : Nz, at = (side & 1) == 0 ? 1 : last;
            for (int b = 1; b <= (axis == 2 ? Ny : Nz); b++)
                for (int a = 1; a <= (axis == 0 ? Ny : Nx); a++)
                {
                    var (i, j, k) = axis == 0 ? (at, a, b) : axis == 1 ? (a, at, b) : (a, b, at);
                    int c = At(i, j, k);
                    double v = (side & 1) == 0 ? -(axis == 0 ? _u0[c] : axis == 1 ? _v0[c] : _w0[c]) : axis == 0 ? _u0[c] : axis == 1 ? _v0[c] : _w0[c];
                    if (v > 0) body(c, Middle(i, j, k), v * (axis == 0 ? Dy[j] * Dz[k] : axis == 1 ? Dx[i] * Dz[k] : Dx[i] * Dy[j]));
                }
        }

        /// <summary>
        /// Takes the air <paramref name="dt"/> on: the pressure first, for what comes in and what stands in the box now, then
        /// everything moves with it. <paramref name="react"/> sets <see cref="Lightness"/> from what the cells carry after that.
        /// </summary>
        internal void Step(double dt, Action? react)
        {
            Array.Clear(Left, 0, Left.Length);
            Project(dt);
            Carry(dt);
            Stir(dt);
            Spread(dt);
            react?.Invoke();
            Push(dt);
        }

        /// <summary>The cells' change of velocity put on the faces, and the weight's part of it.</summary>
        private void Push(double dt)
        {
            float gx = (float)(-Gravity.X * dt), gy = (float)(-Gravity.Y * dt), gz = (float)(-Gravity.Z * dt);
            var (mu, mv, mw) = (_carried[0], _carried[1], _carried[2]);
            Each(Nz, k0 =>
            {
                for (int j = 1; j <= Ny; j++)
                {
                    int row = At(0, j, k0 + 1);
                    for (int c = row + 1; c <= row + Nx; c++)
                    {
                        float keep = 1 / (1 + Drag[c] * (float)dt);
                        mu[c] = (mu[c] * keep - _u0[c]) * Air[c];
                        mv[c] = (mv[c] * keep - _v0[c]) * Air[c];
                        mw[c] = (mw[c] * keep - _w0[c]) * Air[c];
                    }
                }
            });
            Each(Nz + 1, k0 =>
            {
                int k = k0 + 1;
                for (int j = 1; j <= Ny + 1; j++)
                    for (int i = 1; i <= Nx + 1; i++)
                    {
                        int c = At(i, j, k);
                        // (at the box's own side the cell inside it alone)
                        if (OpenX[c] > 0 && j <= Ny && k <= Nz) U[c] += (mu[c] + mu[c - 1] + gx * (Lightness[c] + Lightness[c - 1])) * (i == 1 || i > Nx ? 1f : 0.5f);
                        if (OpenY[c] > 0 && i <= Nx && k <= Nz) V[c] += (mv[c] + mv[c - StrideY] + gy * (Lightness[c] + Lightness[c - StrideY])) * (j == 1 || j > Ny ? 1f : 0.5f);
                        if (OpenZ[c] > 0 && i <= Nx && j <= Ny) W[c] += (mw[c] + mw[c - StrideZ] + gz * (Lightness[c] + Lightness[c - StrideZ])) * (k == 1 || k > Nz ? 1f : 0.5f);
                    }
            });
        }
    }
}
