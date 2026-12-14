using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace RobotTwin.CoreSim.Mechanics
{
    public sealed partial class AirFlow
    {
        /// <summary>
        /// A grid of the pressure's equation: how easily each lower face lets it through (its area over the distance between the
        /// middles), each cell's sum, and the cells' values. The next one down joins the cells two by two along each axis.
        /// </summary>
        private sealed class Level
        {
            public readonly int Nx, Ny, Nz, Sy, Sz, Length;
            public readonly float[] X, Y, Z, Diagonal, Inverse, Value, Right, Rest, Line;

            public Level(int nx, int ny, int nz)
            {
                (Nx, Ny, Nz) = (nx, ny, nz);
                Sy = nx + 1 + Math.Max(8, Lanes);
                Sz = Sy * (ny + 2);
                Length = Sz * (nz + 2) + Lanes;
                (X, Y, Z, Diagonal) = (new float[Length], new float[Length], new float[Length], new float[Length]);
                Line = new float[Sy + Lanes];
                (Inverse, Value, Right, Rest) = (new float[Length], new float[Length], new float[Length], new float[Length]);
            }

            public void Sum()
            {
                for (int k = 1; k <= Nz; k++)
                    for (int j = 1; j <= Ny; j++)
                        for (int i = 1; i <= Nx; i++)
                        {
                            int c = i + j * Sy + k * Sz;
                            float d = X[c] + X[c + 1] + Y[c] + Y[c + Sy] + Z[c] + Z[c + Sz];
                            Diagonal[c] = d;
                            Inverse[c] = d > 0 ? 1 / d : 0;
                        }
            }
        }

        private readonly List<Level> _levels = new List<Level>();
        private float[]? _direction, _image, _residual;
        private int[]? _closed;                         // the closed room a cell is in (from 1), 0 where it reaches the open
        private double[] _closedVolume = Array.Empty<double>();
        private static readonly Vector<float> Evens = Alternate(0), Odds = Alternate(1);

        private static Vector<float> Alternate(int first)
        {
            var v = new float[Vector<float>.Count];
            for (int i = 0; i < v.Length; i++) v[i] = (i & 1) == first ? 1 : 0;
            return new Vector<float>(v);
        }

        private static double Gap(double[] faces, int i)
        {
            int n = faces.Length - 1;
            // between the middles; from a middle to the box's own side
            return i == 1 ? 0.5 * (faces[1] - faces[0]) : i == n + 1 ? 0.5 * (faces[n] - faces[n - 1]) : 0.5 * (faces[i] - faces[i - 2]);
        }

        private void BuildPressure()
        {
            if (_levels.Count == 0)
            {
                var l = new Level(Nx, Ny, Nz);
                _levels.Add(l);
                static int Half(int n) => n > 2 ? (n + 1) / 2 : n;
                while (l.Nx * l.Ny * l.Nz > 60 && Math.Max(l.Nx, Math.Max(l.Ny, l.Nz)) > 3) _levels.Add(l = new Level(Half(l.Nx), Half(l.Ny), Half(l.Nz)));
            }

            var top = _levels[0];
            for (int k = 1; k <= Nz + 1; k++)
                for (int j = 1; j <= Ny + 1; j++)
                    for (int i = 1; i <= Nx + 1; i++)
                    {
                        int c = At(i, j, k);
                        top.X[c] = j <= Ny && k <= Nz ? OpenX[c] * Dy[j] * Dz[k] / (float)Gap(FacesX, i) : 0;
                        top.Y[c] = i <= Nx && k <= Nz ? OpenY[c] * Dx[i] * Dz[k] / (float)Gap(FacesY, j) : 0;
                        top.Z[c] = i <= Nx && j <= Ny ? OpenZ[c] * Dx[i] * Dy[j] / (float)Gap(FacesZ, k) : 0;
                    }

            top.Sum();
            for (int n = 1; n < _levels.Count; n++)
            {
                var (f, l) = (_levels[n - 1], _levels[n]);
                Array.Clear(l.X, 0, l.Length);
                Array.Clear(l.Y, 0, l.Length);
                Array.Clear(l.Z, 0, l.Length);
                int hx = l.Nx < f.Nx ? 2 : 1, hy = l.Ny < f.Ny ? 2 : 1, hz = l.Nz < f.Nz ? 2 : 1;
                float wx = 1f / hx, wy = 1f / hy, wz = 1f / hz;
                // a face of the coarse cell: the fine ones in it, twice as far across
                for (int k = 1; k <= f.Nz + 1; k++)
                    for (int j = 1; j <= f.Ny + 1; j++)
                        for (int i = 1; i <= f.Nx + 1; i++)
                        {
                            int c = i + j * f.Sy + k * f.Sz;
                            int a = (i - 1) / hx + 1, b = (j - 1) / hy + 1, d = (k - 1) / hz + 1;
                            if (j <= f.Ny && k <= f.Nz && (i == f.Nx + 1 || (i - 1) % hx == 0)) l.X[(i == f.Nx + 1 ? l.Nx + 1 : a) + b * l.Sy + d * l.Sz] += f.X[c] * wx;
                            if (i <= f.Nx && k <= f.Nz && (j == f.Ny + 1 || (j - 1) % hy == 0)) l.Y[a + (j == f.Ny + 1 ? l.Ny + 1 : b) * l.Sy + d * l.Sz] += f.Y[c] * wy;
                            if (i <= f.Nx && j <= f.Ny && (k == f.Nz + 1 || (k - 1) % hz == 0)) l.Z[a + b * l.Sy + (k == f.Nz + 1 ? l.Nz + 1 : d) * l.Sz] += f.Z[c] * wz;
                        }

                l.Sum();
            }

            FindClosed();
        }

        /// <summary>
        /// The rooms shut off from the box's open sides (a pot under its lid): nothing can leave them, so the volume that comes in
        /// there presses and does not flow.
        /// </summary>
        private void FindClosed()
        {
            var room = new int[Length];
            var queue = new Queue<int>();
            int[] steps = { 1, StrideY, StrideZ };
            float[][] faces = { OpenX, OpenY, OpenZ };
            void Flood(int mark)
            {
                while (queue.Count > 0)
                {
                    int c = queue.Dequeue();
                    for (int a = 0; a < 3; a++)
                        for (int side = 0; side < 2; side++)
                        {
                            int to = side == 0 ? c - steps[a] : c + steps[a];
                            if (!(faces[a][side == 0 ? c : to] > 0) || !(Volume[to] > 0) || room[to] != 0) continue;
                            room[to] = mark;
                            queue.Enqueue(to);
                        }
                }
            }

            int count = 0;
            for (int pass = 0; pass < 2; pass++)
                for (int k = 1; k <= Nz; k++)
                    for (int j = 1; j <= Ny; j++)
                        for (int i = 1; i <= Nx; i++)
                        {
                            int c = At(i, j, k);
                            if (room[c] != 0 || Air[c] == 0) continue;
                            bool open = i == 1 && OpenX[c] > 0 || i == Nx && OpenX[c + 1] > 0 || j == 1 && OpenY[c] > 0 || j == Ny && OpenY[c + StrideY] > 0 ||
                                        k == 1 && OpenZ[c] > 0 || k == Nz && OpenZ[c + StrideZ] > 0;
                            if (pass == 0 && !open) continue;
                            int mark = pass == 0 ? -1 : ++count;
                            room[c] = mark;
                            queue.Enqueue(c);
                            Flood(mark);
                        }

            _closedVolume = new double[count + 1];
            for (int c = 0; c < Length; c++)
                if (room[c] > 0) _closedVolume[room[c]] += Volume[c];
                else room[c] = 0;
            _closed = count > 0 ? room : null;
        }

        /// <summary>Whether a cell is in a room shut off from the box's open sides.</summary>
        internal bool ShutIn(int c) => _closed != null && _closed[c] > 0;

        // The hot loops are methods of their own, each called many times a step: the compiler then knows the vectors' width in them.

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector<float> Around(float[] lx, float[] ly, float[] lz, float[] x, int c, int sy, int sz) =>
            Read(lx, c) * Read(x, c - 1) + Read(lx, c + 1) * Read(x, c + 1) +
            Read(ly, c) * Read(x, c - sy) + Read(ly, c + sy) * Read(x, c + sy) +
            Read(lz, c) * Read(x, c - sz) + Read(lz, c + sz) * Read(x, c + sz);

        /// <summary>One colour of the red-black relaxation on a plane.</summary>
        private static void Relax(Level l, int k, int colour)
        {
            var (x, b, lx, ly, lz, inverse, sy, sz, line) = (l.Value, l.Right, l.X, l.Y, l.Z, l.Inverse, l.Sy, l.Sz, l.Line);
            for (int j = 1; j <= l.Ny; j++)
            {
                int row = j * sy + k * sz, n = l.Nx;
                var mask = ((j + k + colour) & 1) == 0 ? Evens : Odds;
                // (a row at a time, put down when it is done: read back while it is being written, it would wait for itself)
                for (int i = 0; i < n; i += Vector<float>.Count)
                {
                    int c = row + 1 + i;
                    var old = Read(x, c);
                    var now = (Read(b, c) + Around(lx, ly, lz, x, c, sy, sz)) * Read(inverse, c);
                    Put((old + (now - old) * mask), line, i);
                }

                Array.Copy(line, 0, x, row + 1, n);
            }
        }

        /// <summary><paramref name="to"/> = <paramref name="from"/> − A·x on a plane.</summary>
        private static void Rest(Level l, int k, float[] from, float[] x, float[] to)
        {
            var (lx, ly, lz, diagonal, sy, sz) = (l.X, l.Y, l.Z, l.Diagonal, l.Sy, l.Sz);
            for (int j = 1; j <= l.Ny; j++)
            {
                int row = j * sy + k * sz, end = row + l.Nx;
                for (int c = row + 1; c <= end; c += Vector<float>.Count)
                    Put((Read(from, c) + Around(lx, ly, lz, x, c, sy, sz) - Read(diagonal, c) * Read(x, c)), to, c);
            }
        }

        /// <summary><paramref name="to"/> = A·x; x·A·x on a plane.</summary>
        private static double Image(Level l, int k, float[] x, float[] to)
        {
            var (lx, ly, lz, diagonal, sy, sz) = (l.X, l.Y, l.Z, l.Diagonal, l.Sy, l.Sz);
            var sum = Vector<double>.Zero;
            for (int j = 1; j <= l.Ny; j++)
            {
                int row = j * sy + k * sz, end = row + l.Nx;
                for (int c = row + 1; c <= end; c += Vector<float>.Count)
                {
                    var here = Read(x, c);
                    var image = Read(diagonal, c) * here - Around(lx, ly, lz, x, c, sy, sz);
                    Put(image, to, c);
                    Vector.Widen(here, out var a0, out var a1);
                    Vector.Widen(image, out var b0, out var b1);
                    sum += a0 * b0 + a1 * b1;
                }
            }

            return Vector.Dot(sum, Vector<double>.One);
        }

        /// <summary>A plane's left-overs summed into the coarser grid's cells.</summary>
        private static void Down(Level l, Level next, int k)
        {
            int hy = next.Ny < l.Ny ? 2 : 1, hz = next.Nz < l.Nz ? 2 : 1;
            bool half = next.Nx < l.Nx;
            var (rest, right) = (l.Rest, next.Right);
            for (int j = 1; j <= l.Ny; j++)
            {
                int fine = j * l.Sy + k * l.Sz, row = ((j - 1) / hy + 1) * next.Sy + ((k - 1) / hz + 1) * next.Sz;
                if (half)
                    for (int i = 1; i <= l.Nx; i++) right[row + ((i + 1) >> 1)] += rest[fine + i];
                else
                    for (int i = 1; i <= l.Nx; i++) right[row + i] += rest[fine + i];
            }
        }

        private static void Up(Level l, Level next, int k)
        {
            int hy = next.Ny < l.Ny ? 2 : 1, hz = next.Nz < l.Nz ? 2 : 1, half = next.Nx < l.Nx ? 1 : 0;
            var (value, coarse, inverse) = (l.Value, next.Value, l.Inverse);
            for (int j = 1; j <= l.Ny; j++)
            {
                int row = j * l.Sy + k * l.Sz, from = ((j - 1) / hy + 1) * next.Sy + ((k - 1) / hz + 1) * next.Sz;
                for (int i = 1; i <= l.Nx; i++)
                    if (inverse[row + i] > 0) value[row + i] += coarse[from + ((i + half) >> half)];
            }
        }

        /// <summary>
        /// A multigrid cycle for a level's equation from nothing: relaxed, what is left over solved on the coarser grid, relaxed
        /// the other way round (so the whole is symmetric, as conjugate gradients need). Each way goes through the planes once,
        /// every pass a plane behind the one before it: the numbers stay in the processor's cache.
        /// </summary>
        private void Cycle(int n)
        {
            var l = _levels[n];
            int nz = l.Nz;
            Array.Clear(l.Value, 0, l.Length);
            if (n == _levels.Count - 1)
            {
                for (int s = 0; s < 24; s++)
                    for (int k = 1; k <= nz; k++) Relax(l, k, s < 12 ? s & 1 : (s + 1) & 1);
                return;
            }

            var next = _levels[n + 1];
            Array.Clear(next.Right, 0, next.Length);
            for (int k = 1; k <= nz + 2; k++)
            {
                if (k <= nz) Relax(l, k, 0);
                if (k >= 2 && k <= nz + 1) Relax(l, k - 1, 1);
                if (k < 3) continue;
                Rest(l, k - 2, l.Right, l.Value, l.Rest);
                Down(l, next, k - 2);
            }

            Cycle(n + 1);
            for (int k = 1; k <= nz + 2; k++)
            {
                if (k <= nz) Up(l, next, k);
                if (k >= 2 && k <= nz + 1) Relax(l, k - 1, 1);
                if (k >= 3) Relax(l, k - 2, 0);
            }
        }

        private static double Dot(Level l, float[] a, float[] b)
        {
            var sum = Vector<double>.Zero;
            for (int k = 1; k <= l.Nz; k++)
                for (int j = 1; j <= l.Ny; j++)
                {
                    int row = j * l.Sy + k * l.Sz, end = row + l.Nx;
                    for (int c = row + 1; c <= end; c += Vector<float>.Count)
                    {
                        Vector.Widen(Read(a, c), out var a0, out var a1);
                        Vector.Widen(Read(b, c), out var b0, out var b1);
                        sum += a0 * b0 + a1 * b1;
                    }
                }

            return Vector.Dot(sum, Vector<double>.One);
        }

        /// <summary><paramref name="to"/> = <paramref name="a"/> + <paramref name="by"/>·<paramref name="b"/>.</summary>
        private static void Add(Level l, float[] a, float by, float[] b, float[] to)
        {
            var times = new Vector<float>(by);
            for (int k = 1; k <= l.Nz; k++)
                for (int j = 1; j <= l.Ny; j++)
                {
                    int row = j * l.Sy + k * l.Sz, end = row + l.Nx;
                    for (int c = row + 1; c <= end; c += Vector<float>.Count) Put((Read(a, c) + times * Read(b, c)), to, c);
                }
        }

        private double Worst(float[] r, double dt)
        {
            var all = Vector<float>.Zero;
            var inverse = _invDx;
            for (int k = 1; k <= Nz; k++)
                for (int j = 1; j <= Ny; j++)
                {
                    var per = new Vector<float>(1 / (Dy[j] * Dz[k]));
                    int start = At(0, j, k);
                    for (int i = 1; i <= Nx; i += Vector<float>.Count) all = Vector.Max(all, Vector.Abs(Read(r, start + i)) * Read(inverse, i) * per);
                }

            float most = 0;
            for (int v = 0; v < Vector<float>.Count; v++) most = Math.Max(most, all[v]);
            return most * dt;
        }

        /// <summary>How far a step's flow may be from keeping its volume: a cell's share.</summary>
        internal double Tolerance { get; set; } = 3e-3;

        internal int MostIterations { get; set; } = 40;

        /// <summary>Makes the velocity carry away just what came in: the pressure's equation, and its slope taken off the faces.</summary>
        private void Project(double dt)
        {
            var top = _levels[0];
            var d = _direction ??= new float[Length];
            var q = _image ??= new float[Length];
            var r = _residual ??= new float[Length];
            var x = _phi;
            // what comes into each cell and does not leave it
            for (int k = 1; k <= top.Nz; k++)
            {
                for (int j = 1; j <= Ny; j++)
                {
                    int row = At(0, j, k);
                    float ax = Dy[j] * Dz[k];
                    for (int i = 1; i <= Nx; i++)
                    {
                        int c = row + i;
                        r[c] = Air[c] * (Source[c] - ax * (U[c + 1] - U[c]) - Dx[i] * Dz[k] * (V[c + StrideY] - V[c]) - Dx[i] * Dy[j] * (W[c + StrideZ] - W[c]));
                    }
                }
            }
            if (_closed != null)
            {
                var rooms = new double[_closedVolume.Length];
                for (int c = 0; c < Length; c++)
                    if (_closed[c] > 0) rooms[_closed[c]] += r[c];
                for (int c = 0; c < Length; c++)
                    if (_closed[c] > 0) r[c] -= (float)(rooms[_closed[c]] / _closedVolume[_closed[c]] * Volume[c]);
            }

            for (int k = 1; k <= Nz; k++) Rest(top, k, r, x, r);
            double before = 0;
            Iterations = 0;
            for (int it = 0; ; it++)
            {
                Error = Worst(r, dt);
                if (Error < Tolerance || it >= MostIterations) break;
                Array.Copy(r, top.Right, Length);
                Cycle(0);
                var z = top.Value;
                double now = Dot(top, r, z);
                if (!(now > 0)) break;
                Add(top, z, before > 0 ? (float)(now / before) : 0, d, d);
                before = now;
                double along = 0;
                for (int k = 1; k <= Nz; k++) along += Image(top, k, d, q);
                if (!(along > 0)) break;
                float step = (float)(now / along);
                Add(top, x, step, d, x);
                Add(top, r, -step, q, r);
                Iterations = it + 1;
            }

            Array.Clear(d, 0, Length);
            for (int k = 1; k <= Nz + 1; k++)
            {
                for (int j = 1; j <= Ny + 1; j++)
                    for (int i = 1; i <= Nx + 1; i++)
                    {
                        int c = At(i, j, k);
                        // (the face's share over its area is one over the distance)
                        if (top.X[c] > 0) U[c] -= (x[c] - x[c - 1]) * top.X[c] / (Dy[j] * Dz[k]);
                        if (top.Y[c] > 0) V[c] -= (x[c] - x[c - StrideY]) * top.Y[c] / (Dx[i] * Dz[k]);
                        if (top.Z[c] > 0) W[c] -= (x[c] - x[c - StrideZ]) * top.Z[c] / (Dx[i] * Dy[j]);
                    }
            }
        }
    }
}
