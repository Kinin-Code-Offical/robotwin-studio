using System;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace RobotTwin.CoreSim.Mechanics
{
    public sealed partial class AirFlow
    {
        private float[] _line = Array.Empty<float>();

        private float[] Room(int length)
        {
            if (_line.Length < length) _line = new float[length];
            return _line;
        }

#if NET8_0_OR_GREATER
        // (the rows are as long as the lanes reach: no need to ask at each vector)
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector<float> Read(float[] a, int at) =>
            Vector.LoadUnsafe(ref System.Runtime.InteropServices.MemoryMarshal.GetArrayDataReference(a), (nuint)at);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Put(Vector<float> v, float[] a, int at) =>
            v.StoreUnsafe(ref System.Runtime.InteropServices.MemoryMarshal.GetArrayDataReference(a), (nuint)at);
#else
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector<float> Read(float[] a, int at) => new Vector<float>(a, at);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Put(Vector<float> v, float[] a, int at) => v.CopyTo(a, at);
#endif

        /// <summary>The slope of the two differences round a cell, none where they point apart (the monotonised central one): no face is given more or less than lies either side of it.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector<float> Slope(Vector<float> a, Vector<float> b)
        {
            var middle = (a + b) * new Vector<float>(0.5f);
            var least = Vector.Min(Vector.Abs(middle), new Vector<float>(2) * Vector.Min(Vector.Abs(a), Vector.Abs(b)));
            return Vector.ConditionalSelect(Vector.GreaterThan(a * b, Vector<float>.Zero), Vector.ConditionalSelect(Vector.GreaterThan(middle, Vector<float>.Zero), least, -least), Vector<float>.Zero);
        }

        // A row's work, each a method of its own and called many times a step: the compiler then makes the most of the lanes.

        /// <summary>to = a·b over a row's <paramref name="n"/> cells.</summary>
        private static void Times(float[] a, int at, float[] b, int bt, float[] to, int tt, int n)
        {
            for (int i = 0; i < n; i += Vector<float>.Count) Put(Read(a, at + i) * Read(b, bt + i), to, tt + i);
        }

        private static void Inverse(float[] a, int at, float[] to, int tt, int n)
        {
            for (int i = 0; i < n; i += Vector<float>.Count) Put(Vector<float>.One / Read(a, at + i), to, tt + i);
        }

        /// <summary>The slopes of a row of <paramref name="r"/>, its neighbours <paramref name="step"/> away, through the open faces alone.</summary>
        private static void Slopes(float[] r, int at, int step, float[] open, int face, int next, int st, int n)
        {
            for (int i = 0; i < n; i += Vector<float>.Count)
            {
                var here = Read(r, at + i);
                Put(Slope((here - Read(r, at - step + i)) * Read(open, face + i), (Read(r, at + step + i) - here) * Read(open, next + i)), r, st + i);
            }
        }

        /// <summary>What passes a row of faces: the cell upstream's, with its slope as far as the air comes in the go.</summary>
        private static void Passes(float[] r, int at, int step, int st, float[] speed, int face, float a, float b, int to, int n)
        {
            var (half, av, bv) = (new Vector<float>(0.5f), new Vector<float>(a), new Vector<float>(b));
            for (int i = 0; i < n; i += Vector<float>.Count)
            {
                var u = Read(speed, face + i);
                var ahead = Read(r, at - step + i) + half * (Vector<float>.One - u * av) * Read(r, st - step + i);
                var back = Read(r, at + i) - half * (Vector<float>.One + u * bv) * Read(r, st + i);
                Put(u * Vector.ConditionalSelect(Vector.GreaterThan(u, Vector<float>.Zero), ahead, back), r, to + i);
            }
        }

        /// <summary>The same along a row, whose cells' widths differ.</summary>
        private static void PassesX(float[] r, int at, int st, float[] speed, int face, float h, float[] inverse, int cell, int to, int n)
        {
            var (half, hv) = (new Vector<float>(0.5f), new Vector<float>(h));
            for (int i = 0; i < n; i += Vector<float>.Count)
            {
                var u = Read(speed, face + i);
                var ahead = Read(r, at - 1 + i) + half * (Vector<float>.One - u * hv * Read(inverse, cell - 1 + i)) * Read(r, st - 1 + i);
                var back = Read(r, at + i) - half * (Vector<float>.One + u * hv * Read(inverse, cell + i)) * Read(r, st + i);
                Put(u * Vector.ConditionalSelect(Vector.GreaterThan(u, Vector<float>.Zero), ahead, back), r, to + i);
            }
        }

        /// <summary>m −= a·(out − in) over a row's cells, and no further: the lanes that reach past them are put back.</summary>
        private static void Gives(float[] m, int at, float a, float[] flows, int leaves, float[] into, int comes, int n)
        {
            var (by, past) = (new Vector<float>(a), Read(m, at + n));
            for (int i = 0; i < n; i += Vector<float>.Count) Put(Read(m, at + i) - by * (Read(flows, leaves + i) - Read(into, comes + i)), m, at + i);
            Put(past, m, at + n);
        }

        private static void GivesX(float[] m, int at, float h, float[] inverse, int cell, float[] flows, int comes, int n)
        {
            var (by, past) = (new Vector<float>(h), Read(m, at + n));
            for (int i = 0; i < n; i += Vector<float>.Count) Put(Read(m, at + i) - by * Read(inverse, cell + i) * (Read(flows, comes + 1 + i) - Read(flows, comes + i)), m, at + i);
            Put(past, m, at + n);
        }

        /// <summary>How many goes the last step's carrying took.</summary>
        internal int Goes { get; private set; }

        /// <summary>
        /// The cells where the air does more than drift (warm, with eddies over the room's, or carrying something), a box in each
        /// layer with room round it: outside, the air drawn in has no swirl and what it carries of its own motion is the
        /// pressure's alone, so only the pressure works there.
        /// </summary>
        private readonly int[] _i0, _i1, _j0, _j1;

        private int _k0, _k1, _jlow, _jhigh;

        /// <summary>The share of the cells that the last step carried and mixed.</summary>
        internal double Busy
        {
            get
            {
                double n = 0;
                for (int k = _k0; k <= _k1; k++) n += (double)(_i1[k] - _i0[k] + 1) * (_j1[k] - _j0[k] + 1);
                return n / ((double)Nx * Ny * Nz);
            }
        }

        private void FindBusy()
        {
            float most = (float)(20 * RoomEnergy);
            var eddies = _carried[3];
            const int round = 3;
            var (i0, i1, j0, j1) = (new int[Nz + 2], new int[Nz + 2], new int[Nz + 2], new int[Nz + 2]);
            for (int k = 1; k <= Nz; k++)
            {
                (i0[k], i1[k], j0[k], j1[k]) = (int.MaxValue, 0, int.MaxValue, 0);
                for (int j = 1; j <= Ny; j++)
                {
                    int row = At(0, j, k);
                    for (int i = 1; i <= Nx; i++)
                    {
                        int c = row + i;
                        bool still = !(eddies[c] > most) && !(Math.Abs(Lightness[c]) > 1e-4f) && !(Source[c] != 0);
                        for (int f = 0; still && f < Fields.Length; f++) still = !(Math.Abs(Fields[f][c]) > Tells[f]);
                        if (still) continue;
                        (i0[k], i1[k]) = (Math.Min(i0[k], i), Math.Max(i1[k], i));
                        (j0[k], j1[k]) = (Math.Min(j0[k], j), Math.Max(j1[k], j));
                    }
                }
            }

            (_k0, _k1, _jlow, _jhigh) = (Nz, 1, Ny, 1);
            for (int k = 1; k <= Nz; k++)
            {
                (_i0[k], _i1[k], _j0[k], _j1[k]) = (int.MaxValue, 0, int.MaxValue, 0);
                for (int q = Math.Max(1, k - round); q <= Math.Min(Nz, k + round); q++)
                {
                    if (i1[q] == 0) continue;
                    (_i0[k], _i1[k]) = (Math.Min(_i0[k], i0[q]), Math.Max(_i1[k], i1[q]));
                    (_j0[k], _j1[k]) = (Math.Min(_j0[k], j0[q]), Math.Max(_j1[k], j1[q]));
                }

                if (_i1[k] == 0) continue;
                (_i0[k], _i1[k]) = (Math.Max(1, _i0[k] - round), Math.Min(Nx, _i1[k] + round));
                (_j0[k], _j1[k]) = (Math.Max(1, _j0[k] - round), Math.Min(Ny, _j1[k] + round));
                (_k0, _k1) = (Math.Min(_k0, k), Math.Max(_k1, k));
                (_jlow, _jhigh) = (Math.Min(_jlow, _j0[k]), Math.Max(_jhigh, _j1[k]));
            }

            if (_k1 < _k0) (_k0, _k1, _jlow, _jhigh, _i0[1], _i1[1], _j0[1], _j1[1]) = (1, 1, 1, 1, 1, 1, 1, 1);
            // (a layer between two busy ones with nothing in it: its neighbour's)
            for (int k = _k0 + 1; k <= _k1; k++)
                if (_i1[k] == 0) (_i0[k], _i1[k], _j0[k], _j1[k]) = (_i0[k - 1], _i1[k - 1], _j0[k - 1], _j1[k - 1]);
        }

        /// <summary>
        /// Carries the cells' momentum, eddies and fields with the air for <paramref name="dt"/>, one axis after the other, in as
        /// many goes as keep a cell from giving more than it has. Along each axis the cell's own share of volume is followed, so
        /// a flow that squeezes along one axis and widens along another keeps an even field even.
        /// </summary>
        private void Carry(double dt)
        {
            FindBusy();
            // the cells' own velocity, from their faces
            float fastest = 0;
            for (int k = 1; k <= Nz; k++)
                for (int j = 1; j <= Ny; j++)
                {
                    int row = At(0, j, k);
                    bool busy = k >= _k0 && k <= _k1 && j >= _j0[k] && j <= _j1[k];
                    int from = busy ? _i0[k] : 1, to = busy ? _i1[k] : 0;
                    float iy = 1 / Dy[j], iz = 1 / Dz[k];
                    for (int i = 1; i <= Nx; i++)
                    {
                        int c = row + i;
                        _carried[0][c] = _u0[c] = 0.5f * (U[c] + U[c + 1]);
                        _carried[1][c] = _v0[c] = 0.5f * (V[c] + V[c + StrideY]);
                        _carried[2][c] = _w0[c] = 0.5f * (W[c] + W[c + StrideZ]);
                        if (i < from || i > to || Air[c] == 0) continue;
                        // what would leave it along each axis
                        float x = (Math.Max(0, U[c + 1]) - Math.Min(0, U[c])) * _invDx[i];
                        float y = (Math.Max(0, V[c + StrideY]) - Math.Min(0, V[c])) * iy;
                        float z = (Math.Max(0, W[c + StrideZ]) - Math.Min(0, W[c])) * iz;
                        // and what it would be short of when the axes that empty it come before the one that fills it
                        float empty = Math.Max(0, U[c + 1] - U[c]) * _invDx[i] + Math.Max(0, V[c + StrideY] - V[c]) * iy + Math.Max(0, W[c + StrideZ] - W[c]) * iz;
                        fastest = Math.Max(fastest, Math.Max(empty, Math.Max(x, Math.Max(y, z))));
                    }
                }

            int goes = Math.Max(1, Math.Min(64, (int)Math.Ceiling(fastest * dt / 0.9)));
            Goes = goes;
            float h = (float)(dt / goes);
            var fed = new System.Collections.Generic.HashSet<int>(_fedCells);
            for (int g = 0; g < goes; g++)
            {
                if ((g & 1) == 0)
                {
                    CarryX(h);
                    CarryAcross(h, false);
                    CarryAcross(h, true);
                }
                else
                {
                    CarryAcross(h, true);
                    CarryAcross(h, false);
                    CarryX(h);
                }

                // what came in (moving as the cell's air does) fills the cell's share up again
                for (int k = _k0; k <= _k1; k++)
                    for (int j = _j0[k]; j <= _j1[k]; j++) Refill(At(_i0[k], j, k), _i1[k] - _i0[k] + 1);

                foreach (int c in fed)
                    for (int f = 0; f < Fields.Length; f++)
                        if (_fed[f] is { } rate) Fields[f][c] += rate[c] * h;
            }
        }

        private void Refill(int row, int n)
        {
            var least = new Vector<float>(1e-8f);
            for (int c = row; c < row + n; c += Vector<float>.Count)
            {
                var back = Vector<float>.One / Read(_share, c);
                for (int f = 0; f < 5; f++) Put(Read(_carried[f], c) * back, _carried[f], c);
                // (next to nothing is nothing: a processor counts the smallest numbers a hundred times slower)
                for (int f = 5; f < _carried.Length; f++)
                {
                    var v = Read(_carried[f], c);
                    Put(Vector.ConditionalSelect(Vector.GreaterThan(Vector.Abs(v), least), v, Vector<float>.Zero), _carried[f], c);
                }

                Put(Vector<float>.One, _share, c);
            }
        }

        private float Outside(int field) =>
            field == 0 ? (float)Wind.X : field == 1 ? (float)Wind.Y : field == 2 ? (float)Wind.Z : field == 3 ? (float)RoomEnergy : field == 4 ? (float)RoomLoss : 0;

        private void CarryX(float h)
        {
            int lanes = Lanes, count = _carried.Length, length = StrideY + 2 * lanes;
            var buffer = Room(4 * length);
            int r = 1, s = length, p = 2 * length, w = 3 * length;   // what a cubic metre of each cell's air holds, its slope, what passes each face, one over its share
            for (int k = _k0; k <= _k1; k++)
            {
                int i0 = _i0[k], n = _i1[k] - i0 + 1;
                for (int j = _j0[k]; j <= _j1[k]; j++)
                {
                    int row = At(i0, j, k);
                    double area = Dy[j] * Dz[k] * h;
                    Inverse(_share, row, buffer, w + i0, n);
                    for (int f = 0; f < count; f++)
                    {
                        var m = _carried[f];
                        Times(m, row, buffer, w + i0, buffer, r + i0, n);
                        buffer[r + i0 - 1] = i0 == 1 ? Outside(f) : m[row - 1];
                        buffer[r + i0 + n] = i0 + n > Nx ? Outside(f) : m[row + n];
                        Slopes(buffer, r + i0, 1, OpenX, row, row + 1, s + i0, n);
                        buffer[s + i0 - 1] = buffer[s + i0 + n] = 0;
                        PassesX(buffer, r + i0, s + i0, U, row, h, _invDx, i0, p + i0, n + 1);
                        if (f >= 5 && i0 == 1) Left[f - 5, 0] -= buffer[p + 1] * area;
                        if (f >= 5 && i0 + n > Nx) Left[f - 5, 1] += buffer[p + Nx + 1] * area;
                        GivesX(m, row, h, _invDx, i0, buffer, p + i0, n);
                    }

                    GivesX(_share, row, h, _invDx, i0, U, row, n);
                }
            }
        }

        /// <summary>Along y (a plane a layer) or z (a plane a row of j): whole rows at once, each as far as its layer is busy.</summary>
        private void CarryAcross(float h, bool up)
        {
            int n = up ? Nz : Ny, stride = up ? StrideZ : StrideY, count = _carried.Length, side0 = up ? 4 : 2;
            var speed = up ? W : V;
            var open = up ? OpenZ : OpenY;
            var width = up ? Dz : Dy;
            int length = StrideY + Lanes;
            var buffer = Room((3 * (n + 2) + 2) * length);
            int slopes = (n + 2) * length, below = 2 * (n + 2) * length, above = below + length, full = above + length;
            var (lo, hi, low, high) = (new int[n + 3], new int[n + 3], new int[n + 3], new int[n + 3]);
            for (int plane = up ? _jlow : _k0; plane <= (up ? _jhigh : _k1); plane++)
            {
                // the rows of this plane, each with its busy cells (lo … hi), and those of the rows beside it (low … high)
                int q0 = up ? _k0 : _j0[plane], q1 = up ? _k1 : _j1[plane];
                if (up)
                {
                    while (q0 <= q1 && (plane < _j0[q0] || plane > _j1[q0])) q0++;
                    while (q1 >= q0 && (plane < _j0[q1] || plane > _j1[q1])) q1--;
                    if (q0 > q1) continue;
                }

                for (int q = q0 - 1; q <= q1 + 1; q++)
                {
                    bool busy = q >= q0 && q <= q1 && (!up || plane >= _j0[q] && plane <= _j1[q]);
                    (lo[q], hi[q]) = busy ? (_i0[up ? q : plane], _i1[up ? q : plane]) : (int.MaxValue, 0);
                }

                for (int q = q0 - 1; q <= q1 + 1; q++)
                {
                    (low[q], high[q]) = (lo[q], hi[q]);
                    if (q >= q0) (low[q], high[q]) = (Math.Min(low[q], lo[q - 1]), Math.Max(high[q], hi[q - 1]));
                    if (q <= q1) (low[q], high[q]) = (Math.Min(low[q], lo[q + 1]), Math.Max(high[q], hi[q + 1]));
                }

                int start = up ? plane * StrideY : plane * StrideZ;
                float depth = up ? Dy[plane] : Dz[plane];
                for (int q = Math.Max(1, q0 - 1); q <= Math.Min(n, q1 + 1); q++) Inverse(_share, start + q * stride + 1, buffer, full + q * length + 1, Nx);
                for (int f = 0; f < count; f++)
                {
                    var m = _carried[f];
                    float outside = Outside(f);
                    for (int q = q0 - 1; q <= q1 + 1; q++)
                    {
                        // (a row's own cells, and what the rows on either side of it look at)
                        int row = start + q * stride, at = q * length;
                        int from = low[q], to = high[q];
                        if (q > q0) (from, to) = (Math.Min(from, low[q - 1]), Math.Max(to, high[q - 1]));
                        if (q < q1) (from, to) = (Math.Min(from, low[q + 1]), Math.Max(to, high[q + 1]));
                        if (q == 0 || q == n + 1)
                            for (int i = from; i <= to; i++) buffer[at + i] = outside;
                        else Times(m, row + from, buffer, full + at + from, buffer, at + from, to - from + 1);
                    }

                    Array.Clear(buffer, slopes + (q0 - 1) * length, length);
                    Array.Clear(buffer, slopes + (q1 + 1) * length, length);
                    for (int q = q0; q <= q1; q++)
                    {
                        int row = start + q * stride + low[q], at = q * length + low[q];
                        Slopes(buffer, at, length, open, row, row + stride, slopes + at, high[q] - low[q] + 1);
                    }

                    int under = below, over = above;
                    for (int q = q0; q <= q1 + 1; q++)
                    {
                        int row = start + q * stride, at = q * length, from = Math.Min(lo[q - 1], lo[q]), to = Math.Max(hi[q - 1], hi[q]);
                        float a = q > 1 ? h / width[q - 1] : 0, b = q <= n ? h / width[q] : 0;
                        Passes(buffer, at + from, length, slopes + at + from, speed, row + from, a, b, over + from, to - from + 1);
                        if (q > q0 && hi[q - 1] > 0) Gives(m, row - stride + lo[q - 1], a, buffer, over + lo[q - 1], buffer, under + lo[q - 1], hi[q - 1] - lo[q - 1] + 1);
                        if (f >= 5 && (q == 1 || q == n + 1))
                        {
                            double sum = 0;
                            for (int i = from; i <= to; i++) sum += (double)buffer[over + i] * Dx[i];
                            Left[f - 5, side0 + (q == 1 ? 0 : 1)] += (q == 1 ? -1 : 1) * sum * depth * h;
                        }

                        (under, over) = (over, under);
                    }
                }

                for (int q = q0; q <= q1; q++)
                    if (hi[q] > 0) Gives(_share, start + q * stride + lo[q], h / width[q], speed, start + (q + 1) * stride + lo[q], speed, start + q * stride + lo[q], hi[q] - lo[q] + 1);
            }
        }

        /// <summary>
        /// Spreads momentum, the eddies and what the air carries between the cells by the air's own diffusivity and its eddies',
        /// one axis after the other, each backward in time: no step is too long for it, and what one cell gives another gets.
        /// </summary>
        private void Spread(double dt)
        {
            int count = _carried.Length;
            for (int axis = 0; axis < 3; axis++)
            {
                double before = double.NaN;
                for (int f = 0; f < count; f++)
                {
                    double own = f < 5 ? Viscosity : Diffusivity, mix = f < 4 ? 1 : f == 4 ? 1 / 1.3 : EddyMixing;
                    if (own + 1000 * mix != before)
                    {
                        before = own + 1000 * mix;
                        Prepare(axis, (float)dt, (float)own, (float)mix);
                    }

                    Solve(axis, _carried[f]);
                }
            }
        }

        /// <summary>
        /// The lines along an axis of (V + Σ g)·x − g·x₋ − g·x₊ = V·x⁰, g what passes a face in the step; eliminated once for
        /// all the fields that spread alike: <see cref="_face"/> g over the pivot below, <see cref="_change"/> one over the pivot.
        /// </summary>
        private void Prepare(int axis, float dt, float own, float mix)
        {
            var top = _levels[0];
            var conduct = axis == 0 ? top.X : axis == 1 ? top.Y : top.Z;
            int step = axis == 0 ? 1 : axis == 1 ? StrideY : StrideZ;
            Array.Clear(_gap, 0, Length);
            for (int k = _k0; k <= _k1; k++)
                for (int j = _j0[k]; j <= _j1[k]; j++)
                {
                    int row = At(0, j, k), i0 = _i0[k], i1 = _i1[k];
                    for (int i = i0; i <= i1; i++)
                    {
                        int c = row + i;
                        bool below = axis == 0 ? i > i0 : axis == 1 ? j > _j0[k] : k > _k0 && Busied(i, j, k - 1);
                        bool above = axis == 0 ? i < i1 : axis == 1 ? j < _j1[k] : k < _k1 && Busied(i, j, k + 1);
                        // (nothing spreads out of the busy cells, nor out of the box)
                        float low = below ? dt * conduct[c] * (own + mix * 0.5f * (_eddy[c] + _eddy[c - step])) : 0;
                        float high = above ? dt * conduct[c + step] * (own + mix * 0.5f * (_eddy[c] + _eddy[c + step])) : 0;
                        float pivot = Volume[c] + low + high;
                        _gap[c] = low;
                        if (below)
                        {
                            float lift = low * _change[c - step];
                            _face[c] = lift;
                            pivot -= lift * low;
                        }
                        else _face[c] = 0;
                        _change[c] = 1 / pivot;
                    }
                }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool Busied(int i, int j, int k) => i >= _i0[k] && i <= _i1[k] && j >= _j0[k] && j <= _j1[k];

        private void Solve(int axis, float[] m)
        {
            if (axis == 0)
            {
                for (int k = _k0; k <= _k1; k++)
                    for (int j = _j0[k]; j <= _j1[k]; j++)
                    {
                        int row = At(0, j, k), c0 = row + _i0[k], c1 = row + _i1[k];
                        float x = 0;
                        for (int c = c0; c <= c1; c++) m[c] = x = m[c] * Volume[c] + _face[c] * x;
                        x = 0;
                        float g = 0;
                        for (int c = c1; c >= c0; c--)
                        {
                            m[c] = x = (m[c] + g * x) * _change[c];
                            g = _gap[c];
                        }
                    }

                return;
            }

            // (where the cell before or after is not busy, the share that passes between them is nothing)
            int lanes = Lanes, stride = axis == 1 ? StrideY : StrideZ;
            for (int pass = 0; pass < 2; pass++)
                for (int a = _k0; a <= _k1; a++)
                {
                    int k = pass == 0 ? a : _k1 + _k0 - a;
                    for (int b = _j0[k]; b <= _j1[k]; b++)
                    {
                        int j = pass == 0 ? b : _j1[k] + _j0[k] - b, row = At(0, j, k), c1 = row + _i1[k];
                        var past = Read(m, c1 + 1);   // (what lies past the busy cells is put back: the lanes reach over it)
                        if (pass == 0)
                            for (int c = row + _i0[k]; c <= c1; c += lanes) Put((Read(m, c) * Read(Volume, c) + Read(_face, c) * Read(m, c - stride)), m, c);
                        else
                            for (int c = row + _i0[k]; c <= c1; c += lanes) Put(((Read(m, c) + Read(_gap, c + stride) * Read(m, c + stride)) * Read(_change, c)), m, c);
                        Put(past, m, c1 + 1);
                    }
                }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float Across(float[] q, int c, int step, float d, float[] open) =>
            ((q[c + step] - q[c]) * open[c + step] + (q[c] - q[c - step]) * open[c]) / (2 * d);
    }
}
