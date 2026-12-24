using System;
#if NET7_0_OR_GREATER
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
#endif

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [sivi-kaba-duzey] The pressure of deep water, found on coarse nodes first. A round carries a push no farther than a particle's neighbours, so a
    /// handful of them leaves the slow, wide part of the error: water stood 1 to 4 % too dense, the more the deeper and the finer it was. That part is
    /// smooth, so nodes eight spacings apart hold it: λ_i = Σ_a N_a(x_i)·Λ_a. Λ is what makes the compression each node weighs vanish under the very
    /// pushes the particles give each other (their walls' images too): A = Σ_i G_iᵀ·G_i, G_i how far particle i moves for a Λ of one at each node.
    /// The pushes of i's neighbours end a quarter of a cell away, so i sees 3 × 3 × 3 nodes at most: those that see the same 27 (a patch) are summed into one
    /// small matrix, and conjugate gradients multiply by the patches. The particles' own rounds then only have the rough rest to do.
    /// </summary>
    public sealed partial class LiquidBody
    {
        /// <summary>Spacings between two coarse nodes.</summary>
        private const int NodeStep = 8;
        /// <summary>Stretched this far a particle takes no part (it is at a free surface and carries no pressure); a quarter of it, a full one.</summary>
        private const double Slack = 0.04;
        /// <summary>How far a neighbour stands, in cells: the kernel's reach, two spacings (a hair more, for its rounding).</summary>
        private const double Reach = 2.0 / NodeStep + 1e-9;
        /// <summary>
        /// What of the stiffest node's own term every node is given besides. A vessel full to its lid has a pressure no equation holds (the same everywhere it moves
        /// nothing); this lets it go, and is too little to be seen under 200 mm of water (0.01 %).
        /// </summary>
        private const double Soft = 1e-3;
        /// <summary>The most p·h²/(ρ·s²) may come to: a particle out of its place by δ is pushed on by about that much of δ, and near a half still water flew apart.</summary>
        private const double MostPressed = 0.3;
        /// <summary>Over how long a particle's weight is a mean (s), and the most it may be.</summary>
        private const double ShapeTime = 0.02, MostShape = 1.5;
        private const int PatchNodes = 27, PatchRow = 28;

        private double[] _cAt = Array.Empty<double>(), _softAt = Array.Empty<double>(), _gAt = Array.Empty<double>(), _sAt = Array.Empty<double>();
        private double[] _wide = Array.Empty<double>();
        // each particle's part, its cell, its patch (−1: nothing it is near takes part) and its weights at its cell's eight nodes, its part in them
        private float[] _parts = Array.Empty<float>(), _shares = Array.Empty<float>();
        private int[] _cellX = Array.Empty<int>(), _patchOf = Array.Empty<int>(), _nodeOf = Array.Empty<int>(), _patchFrom = Array.Empty<int>(), _inPatch = Array.Empty<int>(), _patchIds = Array.Empty<int>();
        private double[] _patchA = Array.Empty<double>(), _shapes = Array.Empty<double>();   // (the weights by lasting number)
        private double[] _nodeD = Array.Empty<double>(), _nodeR = Array.Empty<double>(), _nodeW = Array.Empty<double>(), _nodeX = Array.Empty<double>(), _cgR = Array.Empty<double>(), _cgZ = Array.Empty<double>(), _cgD = Array.Empty<double>(), _cgQ = Array.Empty<double>();
        private readonly Places3 _nodesAt = new(), _patchesAt = new();

        /// <summary>Numbers places on a grid in the order they are first asked for, whatever their distance (a drop thrown far costs no empty nodes).</summary>
        private sealed class Places3
        {
            private long[] _keys = new long[64];
            private int[] _values = new int[64];
            public int Count { get; private set; }
            public long[] Of { get; private set; } = new long[32];

            public void Clear()
            {
                Array.Clear(_values, 0, _values.Length);
                Count = 0;
            }

            public static long Key(int x, int y, int z) => (x + 0x100000L & 0x1FFFFF) | (y + 0x100000L & 0x1FFFFF) << 21 | (z + 0x100000L & 0x1FFFFF) << 42;

            private int Slot(long key, long[] keys, int[] values)
            {
                int mask = keys.Length - 1, s = (int)((ulong)key * 0x9E3779B97F4A7C15UL >> 40) & mask;
                while (values[s] != 0 && keys[s] != key) s = s + 1 & mask;
                return s;
            }

            public int Find(long key)
            {
                int s = Slot(key, _keys, _values);
                return _values[s] - 1;
            }

            public int Add(long key)
            {
                int s = Slot(key, _keys, _values);
                if (_values[s] != 0) return _values[s] - 1;
                if (Count == Of.Length)
                {
                    var of = Of;
                    Array.Resize(ref of, 2 * Count);
                    Of = of;
                    var (keys, values) = (new long[4 * Count], new int[4 * Count]);
                    for (int i = 0; i < Count; i++)
                    {
                        int t = Slot(Of[i], keys, values);
                        (keys[t], values[t]) = (Of[i], i + 1);
                    }

                    (_keys, _values) = (keys, values);
                    s = Slot(key, _keys, _values);
                }

                Of[Count] = key;
                (_keys[s], _values[s]) = (key, ++Count);
                return Count - 1;
            }
        }

        /// <summary>
        /// The wide part of this round's λ (_wide). A round is its alone: the ones after it see what compression it left. False where no particle takes part.
        /// </summary>
        private bool Coarse(int n)
        {
            double inv = 1.0 / (NodeStep * Spacing);
            int room = _x.Length / 3;
            if (_wide.Length < n) (_wide, _parts, _shares, _cellX, _patchOf, _nodeOf, _inPatch) = (new double[room], new float[room], new float[8 * room], new int[3 * room], new int[room], new int[8 * room], new int[room]);
            For(n, (from, to) =>
            {
                for (int i = from; i < to; i++)
                {
                    int k = 3 * i, s = 8 * i;
                    float part = (float)Math.Max(0, Math.Min(1, (_cAt[i] + Slack) / (0.75 * Slack)));
                    double u = _p[k] * inv, v = _p[k + 1] * inv, w = _p[k + 2] * inv, a = Math.Floor(u), b = Math.Floor(v), c = Math.Floor(w);
                    (_cellX[k], _cellX[k + 1], _cellX[k + 2]) = ((int)a, (int)b, (int)c);
                    _parts[i] = part;
                    float x = (float)(u - a), y = (float)(v - b), z = (float)(w - c), x1 = (1 - x) * part, y1 = 1 - y, z1 = 1 - z;
                    x *= part;
                    (_shares[s], _shares[s + 1], _shares[s + 2], _shares[s + 3]) = (x1 * y1 * z1, x * y1 * z1, x1 * y * z1, x * y * z1);
                    (_shares[s + 4], _shares[s + 5], _shares[s + 6], _shares[s + 7]) = (x1 * y1 * z, x * y1 * z, x1 * y * z, x * y * z);
                }
            });

            // the nodes of the cells anyone who takes part stands in, and the patches of all they push
            _nodesAt.Clear();
            _patchesAt.Clear();
            long last = -1, lastPatch = -1;
            int lastAt = 0, patch = 0;
            for (int i = 0; i < n; i++)
            {
                if (_parts[i] <= 0) continue;
                int k = 3 * i, s = 8 * i;
                long key = Places3.Key(_cellX[k], _cellX[k + 1], _cellX[k + 2]);
                if (key == last) Array.Copy(_nodeOf, lastAt, _nodeOf, s, 8);
                else
                    for (int a = 0; a < 8; a++) _nodeOf[s + a] = _nodesAt.Add(Places3.Key(_cellX[k] + (a & 1), _cellX[k + 1] + (a >> 1 & 1), _cellX[k + 2] + (a >> 2)));
                (last, lastAt) = (key, s);
            }

            int nodes = _nodesAt.Count;
            if (nodes == 0) return false;
            if (_nodeR.Length < nodes)
            {
                int most = Math.Max(64, 2 * nodes);
                (_nodeD, _nodeR, _nodeW, _nodeX) = (new double[most], new double[most], new double[most], new double[most]);
                (_cgR, _cgZ, _cgD, _cgQ) = (new double[most], new double[most], new double[most], new double[most]);
            }

            Shape(n, nodes);
            Array.Clear(_nodeD, 0, nodes);
            Array.Clear(_nodeR, 0, nodes);
            Array.Clear(_nodeW, 0, nodes);
            for (int i = 0; i < n; i++)
            {
                if (_parts[i] <= 0 && !Beside(i))
                {
                    _patchOf[i] = -1;
                    continue;
                }

                int k = 3 * i;
                long key = Places3.Key((int)Math.Floor(_p[k] * inv - Reach), (int)Math.Floor(_p[k + 1] * inv - Reach), (int)Math.Floor(_p[k + 2] * inv - Reach));
                if (key != lastPatch) patch = _patchesAt.Add(lastPatch = key);
                _patchOf[i] = patch;
                if (_parts[i] <= 0) continue;
                for (int a = 0; a < 8; a++)
                {
                    int at = _nodeOf[8 * i + a];
                    _nodeR[at] -= _shares[8 * i + a] * _cAt[i];
                    _nodeW[at] += _shares[8 * i + a];
                }
            }

            int patches = _patchesAt.Count;
            if (_patchFrom.Length < patches + 1) (_patchFrom, _patchIds, _patchA) = (new int[2 * patches + 1], new int[2 * patches * PatchNodes], new double[2 * patches * PatchNodes * PatchRow]);
            Array.Clear(_patchFrom, 0, patches + 1);
            for (int i = 0; i < n; i++)
                if (_patchOf[i] >= 0) _patchFrom[_patchOf[i]]++;
            for (int p = 1; p <= patches; p++) _patchFrom[p] += _patchFrom[p - 1];   // each patch's end, for now
            for (int i = n - 1; i >= 0; i--)
                if (_patchOf[i] >= 0) _inPatch[--_patchFrom[_patchOf[i]]] = i;
            Each(patches, p => Patch(p, inv));
            for (int p = 0; p < patches; p++)
                for (int a = 0; a < PatchNodes; a++)
                {
                    int at = _patchIds[PatchNodes * p + a];
                    if (at >= 0) _nodeD[at] += _patchA[PatchNodes * PatchRow * p + a * (PatchRow + 1)];
                }

            if (_moving > 0) PressNodes(nodes);   // [sivi-govde]
            Solve(nodes, patches);
            For(n, (from, to) =>
            {
                for (int i = from; i < to; i++)
                {
                    double l = 0;
                    if (_parts[i] > 0)
                        for (int a = 8 * i; a < 8 * i + 8; a++) l += _shares[a] * _nodeX[_nodeOf[a]];
                    _wide[i] = l;
                }
            });
            return true;
        }

        private double _pressed;

        /// <summary>The longest substep the liquid's own pressure allows (s): 1 ms down to 120 mm of water in 2 mm particles.</summary>
        private double PressedStep() => _pressed > 0 ? Spacing * Math.Sqrt(MostPressed / _pressed) : double.MaxValue;

        /// <summary>The highest pressure at a node over the density (m²/s²): a wide one, not the knock of two particles.</summary>
        private double Pressed(int n)
        {
            int nodes = _nodesAt.Count;
            double most = 0;
            Array.Clear(_nodeR, 0, nodes);
            for (int i = 0; i < n; i++)
                if (_parts[i] > 0)
                    for (int a = 8 * i; a < 8 * i + 8; a++) _nodeR[_nodeOf[a]] -= _shares[a] * _sumLam[i];
            for (int a = 0; a < nodes; a++)
                if (_nodeW[a] > 16) most = Math.Max(most, _nodeR[a] / _nodeW[a]);
            return most * Lightest() / (_substep * _substep);
        }

        /// <summary>
        /// Weighs each particle's shares by how its pressure stands to that of its nodes: under a surface held together by its tension the pressure climbs to 200 Pa
        /// within two layers, which nodes eight spacings apart cannot follow. They pushed the top layer 0.8 % loose, and a puddle stood 5 % too high. The weight is a
        /// mean over <see cref="ShapeTime"/>: taken anew each substep it handed every knock of two particles on to the next, and deep water flew apart.
        /// </summary>
        private void Shape(int n, int nodes)
        {
            Array.Clear(_nodeR, 0, nodes);
            Array.Clear(_nodeW, 0, nodes);
            int ids = _shapes.Length;
            for (int i = 0; i < n; i++)
            {
                ids = Math.Max(ids, _id[i] + 1);
                if (_parts[i] <= 0) continue;
                double l = _lastLam[_id[i]];
                for (int a = 8 * i; a < 8 * i + 8; a++)
                {
                    _nodeR[_nodeOf[a]] += _shares[a] * l;
                    _nodeW[_nodeOf[a]] += _shares[a];
                }
            }

            if (ids > _shapes.Length)
            {
                int had = _shapes.Length;
                Array.Resize(ref _shapes, ids + ids / 4);
                for (int i = had; i < _shapes.Length; i++) _shapes[i] = 1;
            }

            double pace = Math.Min(1, _substep / ShapeTime);
            For(n, (from, to) =>
            {
                for (int i = from; i < to; i++)
                {
                    if (_parts[i] <= 0) continue;
                    double mean = 0, least = 1e-3 / _softAt[i];   // what a compression of 0.1 % asks for: below it a pressure has no shape
                    for (int a = 8 * i; a < 8 * i + 8; a++)
                        if (_nodeW[_nodeOf[a]] > 0) mean += _shares[a] * _nodeR[_nodeOf[a]] / _nodeW[_nodeOf[a]];
                    ref double shape = ref _shapes[_id[i]];
                    shape += pace * (Math.Min(MostShape, (least - _lastLam[_id[i]]) / (least - mean / _parts[i])) - shape);
                    for (int a = 8 * i; a < 8 * i + 8; a++) _shares[a] *= (float)shape;
                }
            });
        }

        /// <summary>Whether a neighbour of i takes part.</summary>
        private bool Beside(int i)
        {
            for (int a = i * MaxNeighbours, all = a + _nbCount[i]; a < all; a++)
                if (_nbw[a] != 0 && _parts[_nb[a]] > 0) return true;
            return false;
        }

        /// <summary>Runs a few uneven jobs side by side, one at a time each.</summary>
        private void Each(int count, Action<int> job)
        {
            void Some(int from, int to)
            {
                for (int i = from; i < to; i++) job(i);
            }

            if ((Cores > 0 ? WorkTeam.Wide(Cores) : WorkTeam.Shared).RunOrWait(count, 1, Some)) return;
            Some(0, count);
        }

        /// <summary>One patch's matrix: Σ G_iᵀ·G_i over the particles whose neighbours lie in its eight cells.</summary>
        private void Patch(int p, double inv)
        {
            long key = _patchesAt.Of[p];
            int bx = (int)(key & 0x1FFFFF) - 0x100000, by = (int)(key >> 21 & 0x1FFFFF) - 0x100000, bz = (int)(key >> 42 & 0x1FFFFF) - 0x100000;
            for (int a = 0; a < PatchNodes; a++) _patchIds[PatchNodes * p + a] = _nodesAt.Find(Places3.Key(bx + a % 3, by + a / 3 % 3, bz + a / 9));
            var A = new Span<double>(_patchA, PatchNodes * PatchRow * p, PatchNodes * PatchRow);
            A.Clear();
            Span<float> G = stackalloc float[8 * 3 * 8];   // by cell, direction and node of the cell
            Span<double> g = stackalloc double[3 * PatchRow];
            for (int q = _patchFrom[p]; q < _patchFrom[p + 1]; q++)
            {
                int i = _inPatch[q], k = 3 * i;
                G.Clear();
                int cells = 0;
                if (_parts[i] > 0) cells |= Lends(G, i, bx, by, bz, (float)_gAt[k], (float)_gAt[k + 1], (float)_gAt[k + 2]);
                for (int a = i * MaxNeighbours, all = a + _nbCount[i]; a < all; a++)
                {
                    double f = _nbw[a];
                    int j = _nb[a], kj = 3 * j;
                    if (f == 0 || _parts[j] <= 0) continue;
                    cells |= Lends(G, j, bx, by, bz, (float)(f * (_p[k] - _p[kj])), (float)(f * (_p[k + 1] - _p[kj + 1])), (float)(f * (_p[k + 2] - _p[kj + 2])));
                }

                if (_mirrored && _seenCount[i] > 0)
                {
                    var list = _seen[_seenIn[i]];
                    var pushes = _pushes[_seenIn[i]];
                    for (int a = _seenFrom[i], all = a + _seenCount[i]; a < all; a++)
                    {
                        double f = pushes[a].F;
                        int j = list[a].Of;
                        if (f == 0 || _parts[j] <= 0) continue;
                        From(i, list[a], _wdAt, out double x, out double y, out double z);
                        cells |= Lends(G, j, bx, by, bz, (float)(f * x), (float)(f * y), (float)(f * z));
                    }
                }

                if (cells == 0) continue;
                if (_members != null) Lighten(G, (float)Math.Sqrt(_lights[_of[i]]));   // [sivi-karismaz]
                g.Clear();
                int used = 0;
                for (int c = 0; c < 8; c++)
                {
                    if ((cells >> c & 1) == 0) continue;
                    int first = (c & 1) + 3 * (c >> 1 & 1) + 9 * (c >> 2);
                    for (int a = 0; a < 8; a++)
                    {
                        int at = first + (a & 1) + 3 * (a >> 1 & 1) + 9 * (a >> 2), from = 24 * c + a;
                        used |= 1 << at;
                        g[at] += G[from];
                        g[PatchRow + at] += G[from + 8];
                        g[2 * PatchRow + at] += G[from + 16];
                    }
                }

                for (int a = 0; a < PatchNodes; a++)
                    if ((used >> a & 1) != 0) AddRow(A.Slice(PatchRow * a, PatchRow), g, g[a], g[PatchRow + a], g[2 * PatchRow + a]);
            }
        }

        /// <summary>Row += gx·Gx + gy·Gy + gz·Gz over a patch's nodes.</summary>
        private static void AddRow(Span<double> row, Span<double> g, double gx, double gy, double gz)
        {
#if NET7_0_OR_GREATER
            ref double r = ref MemoryMarshal.GetReference(row), s = ref MemoryMarshal.GetReference(g);
            var (x, y, z) = (Vector256.Create(gx), Vector256.Create(gy), Vector256.Create(gz));
            for (int b = 0; b < PatchRow; b += 4)
                (Vector256.LoadUnsafe(ref r, (nuint)b) + x * Vector256.LoadUnsafe(ref s, (nuint)b) + y * Vector256.LoadUnsafe(ref s, (nuint)(b + PatchRow)) + z * Vector256.LoadUnsafe(ref s, (nuint)(b + 2 * PatchRow))).StoreUnsafe(ref r, (nuint)b);
#else
            for (int b = 0; b < PatchRow; b++) row[b] = row[b] + gx * g[b] + gy * g[PatchRow + b] + gz * g[2 * PatchRow + b];
#endif
        }

        /// <summary>A push along (x, y, z) for a λ of one at j, shared to the nodes of j's cell. Returns the cell's bit in the patch.</summary>
#if NET7_0_OR_GREATER
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        private int Lends(Span<float> G, int j, int bx, int by, int bz, float x, float y, float z)
        {
            int cx = _cellX[3 * j] - bx, cy = _cellX[3 * j + 1] - by, cz = _cellX[3 * j + 2] - bz, c = cx + 2 * cy + 4 * cz;
            if (((cx | cy | cz) & ~1) != 0) return 0;
#if NET7_0_OR_GREATER
            var share = Vector256.LoadUnsafe(ref _shares[8 * j]);
            ref float g = ref G[24 * c];
            (Vector256.LoadUnsafe(ref g) + share * Vector256.Create(x)).StoreUnsafe(ref g);
            (Vector256.LoadUnsafe(ref g, 8) + share * Vector256.Create(y)).StoreUnsafe(ref g, 8);
            (Vector256.LoadUnsafe(ref g, 16) + share * Vector256.Create(z)).StoreUnsafe(ref g, 16);
#else
            for (int a = 0; a < 8; a++)
            {
                float share = _shares[8 * j + a];
                G[24 * c + a] += share * x;
                G[24 * c + a + 8] += share * y;
                G[24 * c + a + 16] += share * z;
            }
#endif
            return 1 << c;
        }

        /// <summary>A·Λ = −(the nodes' compression), by conjugate gradients.</summary>
        private void Solve(int nodes, int patches)
        {
            double top = 0, rz = 0;
            for (int a = 0; a < nodes; a++) top = Math.Max(top, _nodeD[a]);
            double soft = Soft * top;
            for (int a = 0; a < nodes; a++)
            {
                _nodeD[a] += soft;
                _nodeX[a] = 0;
                _cgR[a] = _nodeR[a];
                _cgD[a] = _cgZ[a] = _nodeR[a] / _nodeD[a];
                rz += _cgR[a] * _cgZ[a];
            }

            double enough = 1e-6 * rz;
            Span<double> d = stackalloc double[PatchRow];
            for (int it = 0; it < 100 && rz > enough; it++)
            {
                double dq = 0, was = rz;
                for (int a = 0; a < nodes; a++) _cgQ[a] = soft * _cgD[a];
                for (int p = 0; p < patches; p++)
                {
                    var ids = new ReadOnlySpan<int>(_patchIds, PatchNodes * p, PatchNodes);
                    for (int a = 0; a < PatchNodes; a++) d[a] = ids[a] >= 0 ? _cgD[ids[a]] : 0;
                    for (int a = 0; a < PatchNodes; a++)
                        if (ids[a] >= 0) _cgQ[ids[a]] += Dot(_patchA, PatchRow * (PatchNodes * p + a), d);
                }

                if (_moving > 0) MoversPress(_cgD, _cgQ);
                for (int a = 0; a < nodes; a++) dq += _cgQ[a] * _cgD[a];
                double by = rz / dq;
                rz = 0;
                for (int a = 0; a < nodes; a++)
                {
                    _nodeX[a] += by * _cgD[a];
                    _cgR[a] -= by * _cgQ[a];
                    _cgZ[a] = _cgR[a] / _nodeD[a];
                    rz += _cgR[a] * _cgZ[a];
                }

                for (int a = 0; a < nodes; a++) _cgD[a] = _cgZ[a] + rz / was * _cgD[a];
            }
        }

        private static double Dot(double[] rows, int at, Span<double> d)
        {
#if NET7_0_OR_GREATER
            ref double r = ref rows[at], s = ref MemoryMarshal.GetReference(d);
            var sum = Vector256<double>.Zero;
            for (int b = 0; b < PatchRow; b += 4) sum += Vector256.LoadUnsafe(ref r, (nuint)b) * Vector256.LoadUnsafe(ref s, (nuint)b);
            return Vector256.Sum(sum);
#else
            double s0 = 0, s1 = 0, s2 = 0, s3 = 0;
            for (int b = 0; b < PatchRow; b += 4)
            {
                s0 += rows[at + b] * d[b];
                s1 += rows[at + b + 1] * d[b + 1];
                s2 += rows[at + b + 2] * d[b + 2];
                s3 += rows[at + b + 3] * d[b + 3];
            }

            return s0 + s1 + (s2 + s3);
#endif
        }
    }
}
