using System;
using System.Threading;
#if NET9_0_OR_GREATER
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
#endif

namespace RobotTwin.CoreSim.Mechanics
{
    public sealed partial class MeshBvh
    {
        /// <summary>
        /// [genis-agac] How far past the nearest hit so far a box is still looked into (a share of the distance): two faces met at the same
        /// place are both asked, so which of them is given does not hang on the order they were come to.
        /// </summary>
        private const double Slack = 1e-12;

        /// <summary>
        /// [genis-agac] A ray leaves a box this much later than the arithmetic says (three roundings of a slab's two distances, twice): a
        /// flat face's box has no thickness, and without it a ray that meets the face near its edge could be told it passes the box by,
        /// and go through the surface (Ize 2013, "Robust BVH Ray Traversal").
        /// </summary>
        private const double Later = 1 + 8e-16;

        /// <summary>One over a direction's part; along a plane as good as nothing, so that a ray in the plane itself is no 0 · ∞.</summary>
        private static double Over(double part) => Math.Abs(part) < 1e-300 ? 1e300 : 1 / part;

        /// <summary>For tests and measurements: rays go down the tree of twos, box by box.</summary>
        [ThreadStatic] internal static bool Narrow;

#if NET9_0_OR_GREATER
        /// <summary>
        /// [genis-agac] The same tree with four boxes to a node: the ray is taken against all four at once, and goes down half as many
        /// steps. The boxes are the tree of twos' own and the arithmetic its own, so the same faces are asked and the same one is met.
        /// </summary>
        private sealed class Wide
        {
            /// <summary>24 a node: the four boxes' least x, y and z, then their greatest.</summary>
            public double[] Box = Array.Empty<double>();

            /// <summary>Four a node: a node of this tree, or ~ a leaf of the tree of twos.</summary>
            public int[] Kids = Array.Empty<int>();

            /// <summary>A bit for each box a node has.</summary>
            public byte[] Has = Array.Empty<byte>();

            public int Nodes, Depth;
        }

        private Wide? _wide;

        private Wide WideTree()
        {
            var w = Volatile.Read(ref _wide);
            if (w != null) return w;
            w = new Wide();
            Widen(w, 0, 1);
            Array.Resize(ref w.Box, 24 * w.Nodes);
            Array.Resize(ref w.Kids, 4 * w.Nodes);
            Array.Resize(ref w.Has, w.Nodes);
            Volatile.Write(ref _wide, w);   // (two threads may both have made it: the same one)
            return w;
        }

        private double Surface(int node)
        {
            int b = 6 * node;
            double x = _box[b + 3] - _box[b], y = _box[b + 4] - _box[b + 1], z = _box[b + 5] - _box[b + 2];
            return x * y + y * z + z * x;
        }

        private int Widen(Wide w, int node, int depth)
        {
            int at = w.Nodes++;
            w.Depth = Math.Max(w.Depth, depth);
            if (at >= w.Has.Length)
            {
                int room = Math.Max(16, 2 * w.Has.Length);
                Array.Resize(ref w.Box, 24 * room);
                Array.Resize(ref w.Kids, 4 * room);
                Array.Resize(ref w.Has, room);
            }

            // its two halves, and the larger of what it has in two again until there are four
            Span<int> has = stackalloc int[4];
            int n = 0;
            if (_left[node] < 0) has[n++] = node;
            else
            {
                has[n++] = _left[node];
                has[n++] = _right[node];
            }

            while (n < 4)
            {
                int most = -1;
                for (int k = 0; k < n; k++)
                    if (_left[has[k]] >= 0 && (most < 0 || Surface(has[k]) > Surface(has[most]))) most = k;
                if (most < 0) break;
                int open = has[most];
                has[most] = _left[open];
                has[n++] = _right[open];
            }

            w.Has[at] = (byte)((1 << n) - 1);
            for (int k = 0; k < n; k++)
            {
                for (int c = 0; c < 6; c++) w.Box[24 * at + 4 * c + k] = _box[6 * has[k] + c];
                int kid = _left[has[k]] < 0 ? ~has[k] : Widen(w, has[k], depth + 1);
                w.Kids[4 * at + k] = kid;
            }

            return at;
        }

        [SkipLocalsInit]
        private int DownWide(Vec3 origin, Vec3 d, double maxDistance, bool cull, out double best, out double bu, out double bv)
        {
            var tree = WideTree();
            best = maxDistance;
            bu = bv = 0;
            int bestTri = -1;
            double limit = best + Math.Abs(best) * Slack;
            Vector256<double> ox = Vector256.Create(origin.X), oy = Vector256.Create(origin.Y), oz = Vector256.Create(origin.Z);
            Vector256<double> ix = Vector256.Create(Over(d.X)), iy = Vector256.Create(Over(d.Y)), iz = Vector256.Create(Over(d.Z));
            ref double box = ref MemoryMarshal.GetArrayDataReference(tree.Box);
            ref int kids = ref MemoryMarshal.GetArrayDataReference(tree.Kids);
            Span<int> stack = stackalloc int[3 * tree.Depth + 4];
            Span<double> from = stackalloc double[3 * tree.Depth + 4];
            Span<double> enter = stackalloc double[4];
            int sp = 0;
            stack[sp] = 0;
            from[sp++] = double.NegativeInfinity;
            while (sp > 0)
            {
                int node = stack[--sp];
                if (from[sp] > limit) continue;
                if (node < 0)
                {
                    int leaf = ~node, end = _start[leaf] + _count[leaf];
                    for (int i = _start[leaf]; i < end; i++)
                    {
                        if (!Nearer(i, origin, d, cull, bestTri, ref best, ref bu, ref bv)) continue;
                        bestTri = i;
                        limit = best + Math.Abs(best) * Slack;
                    }

                    continue;
                }

                ref double b = ref Unsafe.Add(ref box, 24 * node);
                var t1 = (Vector256.LoadUnsafe(ref b) - ox) * ix;
                var t2 = (Vector256.LoadUnsafe(ref b, 12) - ox) * ix;
                var near = Vector256.MinNative(t1, t2);
                var far = Vector256.MaxNative(t1, t2);
                t1 = (Vector256.LoadUnsafe(ref b, 4) - oy) * iy;
                t2 = (Vector256.LoadUnsafe(ref b, 16) - oy) * iy;
                near = Vector256.MaxNative(near, Vector256.MinNative(t1, t2));
                far = Vector256.MinNative(far, Vector256.MaxNative(t1, t2));
                t1 = (Vector256.LoadUnsafe(ref b, 8) - oz) * iz;
                t2 = (Vector256.LoadUnsafe(ref b, 20) - oz) * iz;
                near = Vector256.MaxNative(near, Vector256.MinNative(t1, t2));
                far = Vector256.MinNative(far, Vector256.MaxNative(t1, t2));
                far *= Later;
                uint met = (Vector256.GreaterThanOrEqual(far, Vector256.MaxNative(near, Vector256<double>.Zero)) & Vector256.LessThanOrEqual(near, Vector256.Create(limit)))
                    .ExtractMostSignificantBits() & tree.Has[node];
                if (met == 0) continue;
                near.CopyTo(enter);
                int bottom = sp;
                do
                {
                    int k = BitOperations.TrailingZeroCount(met);
                    met &= met - 1;
                    // the farthest at the bottom, so the nearest comes first
                    double t = enter[k];
                    int j = sp++;
                    while (j > bottom && from[j - 1] < t)
                    {
                        (stack[j], from[j]) = (stack[j - 1], from[j - 1]);
                        j--;
                    }

                    (stack[j], from[j]) = (Unsafe.Add(ref kids, 4 * node + k), t);
                }
                while (met != 0);
            }

            return bestTri;
        }
#endif

        /// <summary>Whether a triangle is met nearer than the best so far, or as near and stands before it in the tree.</summary>
        private bool Nearer(int i, Vec3 origin, Vec3 d, bool cull, int bestTri, ref double best, ref double bu, ref double bv)
        {
            if (!Intersect(i, origin, d, double.PositiveInfinity, cull, out double t, out double u, out double v) || !(t < best || t == best && i < bestTri)) return false;
            (best, bu, bv) = (t, u, v);
            return true;
        }

        private int DownNarrow(Vec3 origin, Vec3 d, double maxDistance, bool cull, out double best, out double bu, out double bv)
        {
            best = maxDistance;
            bu = bv = 0;
            int bestTri = -1;
            double limit = best + Math.Abs(best) * Slack, ix = Over(d.X), iy = Over(d.Y), iz = Over(d.Z);
            Span<int> stack = stackalloc int[2 * _depth + 4];   // [perf] asked a million times a second by wires: not from the heap
            Span<double> from = stackalloc double[2 * _depth + 4];   // (where the ray enters each: its box is asked once)
            int sp = 0;
            stack[sp] = 0;
            from[sp++] = double.NegativeInfinity;
            while (sp > 0)
            {
                int node = stack[--sp];
                if (from[sp] > limit) continue;
                if (_left[node] < 0)
                {
                    int end = _start[node] + _count[node];
                    for (int i = _start[node]; i < end; i++)
                    {
                        if (!Nearer(i, origin, d, cull, bestTri, ref best, ref bu, ref bv)) continue;
                        bestTri = i;
                        limit = best + Math.Abs(best) * Slack;
                    }

                    continue;
                }

                int l = _left[node], r = _right[node];
                bool hl = BoxHit(l, origin, ix, iy, iz, limit, out double tl);
                bool hr = BoxHit(r, origin, ix, iy, iz, limit, out double tr);
                // Push the far child first so the near one is processed first.
                if (hl && hr)
                {
                    bool first = tl <= tr;
                    (stack[sp], from[sp]) = first ? (r, tr) : (l, tl);
                    sp++;
                    (stack[sp], from[sp]) = first ? (l, tl) : (r, tr);
                    sp++;
                }
                else if (hl) (stack[sp], from[sp++]) = (l, tl);
                else if (hr) (stack[sp], from[sp++]) = (r, tr);
            }

            return bestTri;
        }
    }
}
