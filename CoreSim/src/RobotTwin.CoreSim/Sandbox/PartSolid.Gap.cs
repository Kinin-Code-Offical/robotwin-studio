using System;
using System.Collections.Generic;
using System.Threading;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    internal sealed partial class PartSolid
    {
        private BoxTree? _tree;

        private BoxTree Tree => LazyInitializer.EnsureInitialized(ref _tree, () => new BoxTree(At, Faces));   // (pairs are looked at side by side)

        /// <summary>The nearest points of two parts' surfaces when they are nearer than the limit (m); null otherwise.</summary>
        public static (double Distance, Vec3 OnA, Vec3 OnB)? Gap(PartSolid a, PartSolid b, double limit)
        {
            if (!(limit > 0) || !(BoxGap(a, b) < limit)) return null;
            double best = limit * limit;
            (double Distance, Vec3 OnA, Vec3 OnB)? found = null;
            BoxTree ta = a.Tree, tb = b.Tree;
            var open = new Stack<(int A, int B, double Least)>();
            open.Push((0, 0, ta.Apart(0, tb, 0)));
            while (open.Count > 0)
            {
                var (i, k, least) = open.Pop();
                if (least >= best) continue;
                if (ta.IsLeaf(i) && tb.IsLeaf(k))
                {
                    for (int f = ta.Start(i); f < ta.End(i); f++)
                        for (int g = tb.Start(k); g < tb.End(k); g++) Nearest(3 * ta.Order[f], 3 * tb.Order[g]);
                    continue;
                }

                // the larger of the two opened, its nearer half looked at first
                bool first = !ta.IsLeaf(i) && (tb.IsLeaf(k) || ta.Size(i) >= tb.Size(k));
                var (x, y) = first ? ((ta.Left(i), k), (ta.Right(i), k)) : ((i, tb.Left(k)), (i, tb.Right(k)));
                double dx = ta.Apart(x.Item1, tb, x.Item2), dy = ta.Apart(y.Item1, tb, y.Item2);
                if (dx < dy) ((x, dx), (y, dy)) = ((y, dy), (x, dx));
                if (dx < best) open.Push((x.Item1, x.Item2, dx));
                if (dy < best) open.Push((y.Item1, y.Item2, dy));
            }

            return found;

            void Keep(Vec3 p, Vec3 q)
            {
                double d = (p - q).LengthSquared;
                if (d >= best) return;
                best = d;
                found = (Math.Sqrt(d), p, q);
            }

            void Nearest(int f, int g)
            {
                Vec3 a0 = a.At[a.Faces[f]], a1 = a.At[a.Faces[f + 1]], a2 = a.At[a.Faces[f + 2]], b0 = b.At[b.Faces[g]], b1 = b.At[b.Faces[g + 1]], b2 = b.At[b.Faces[g + 2]];
                Keep(a0, CollisionFit.ClosestOnTriangle(a0, b0, b1, b2));
                Keep(a1, CollisionFit.ClosestOnTriangle(a1, b0, b1, b2));
                Keep(a2, CollisionFit.ClosestOnTriangle(a2, b0, b1, b2));
                Keep(CollisionFit.ClosestOnTriangle(b0, a0, a1, a2), b0);
                Keep(CollisionFit.ClosestOnTriangle(b1, a0, a1, a2), b1);
                Keep(CollisionFit.ClosestOnTriangle(b2, a0, a1, a2), b2);
                Edges(a0, a1);
                Edges(a1, a2);
                Edges(a2, a0);

                void Edges(Vec3 p, Vec3 q)
                {
                    Edge(p, q, b0, b1);
                    Edge(p, q, b1, b2);
                    Edge(p, q, b2, b0);
                }
            }

            void Edge(Vec3 p0, Vec3 p1, Vec3 q0, Vec3 q1)
            {
                Vec3 d1 = p1 - p0, d2 = q1 - q0, r = p0 - q0;
                double e1 = d1.LengthSquared, e2 = d2.LengthSquared;
                if (!(e1 > 0) || !(e2 > 0)) return;   // (a corner: taken with the faces)
                double m = d1.Dot(d2), c = d1.Dot(r), h = d2.Dot(r), det = e1 * e2 - m * m;
                double s = det > 1e-14 * e1 * e2 ? Clamp((m * h - c * e2) / det) : 0, t = (m * s + h) / e2;
                if (t < 0) (s, t) = (Clamp(-c / e1), 0);
                else if (t > 1) (s, t) = (Clamp((m - c) / e1), 1);
                Keep(p0 + d1 * s, q0 + d2 * t);
            }

            static double Clamp(double x) => x < 0 ? 0 : x > 1 ? 1 : x;
        }

        /// <summary>The gap between two parts' boxes (0 when they meet): the parts are no nearer than this.</summary>
        public static double BoxGap(PartSolid a, PartSolid b)
        {
            double dx = Math.Max(0, Math.Max(a.Min.X - b.Max.X, b.Min.X - a.Max.X));
            double dy = Math.Max(0, Math.Max(a.Min.Y - b.Max.Y, b.Min.Y - a.Max.Y));
            double dz = Math.Max(0, Math.Max(a.Min.Z - b.Max.Z, b.Min.Z - a.Max.Z));
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        /// <summary>A part's triangles in boxes within boxes.</summary>
        private sealed class BoxTree
        {
            private const int Few = 4;
            private readonly List<(Vec3 Min, Vec3 Max, int Start, int End, int Left)> _nodes = new List<(Vec3, Vec3, int, int, int)>();
            private readonly Vec3[] _min, _max;

            public int[] Order { get; }

            public BoxTree(Vec3[] at, int[] faces)
            {
                int n = faces.Length / 3;
                Order = new int[n];
                (_min, _max) = (new Vec3[n], new Vec3[n]);
                for (int f = 0; f < n; f++)
                {
                    Vec3 a = at[faces[3 * f]], b = at[faces[3 * f + 1]], c = at[faces[3 * f + 2]];
                    Order[f] = f;
                    _min[f] = Lesser(a, Lesser(b, c));
                    _max[f] = Greater(a, Greater(b, c));
                }

                _nodes.Add(default);
                var open = new Stack<(int Node, int Start, int End)>();
                open.Push((0, 0, n));
                var keys = new double[n];
                while (open.Count > 0)
                {
                    var (node, start, end) = open.Pop();
                    Vec3 lo = _min[Order[start]], hi = _max[Order[start]];
                    for (int i = start + 1; i < end; i++) (lo, hi) = (Lesser(lo, _min[Order[i]]), Greater(hi, _max[Order[i]]));
                    if (end - start <= Few)
                    {
                        _nodes[node] = (lo, hi, start, end, -1);
                        continue;
                    }

                    var size = hi - lo;
                    int axis = size.X >= size.Y && size.X >= size.Z ? 0 : size.Y >= size.Z ? 1 : 2;
                    for (int i = start; i < end; i++) keys[i] = Of(_min[Order[i]], axis) + Of(_max[Order[i]], axis);
                    Array.Sort(keys, Order, start, end - start);
                    int middle = (start + end) / 2, left = _nodes.Count;
                    _nodes[node] = (lo, hi, start, end, left);
                    _nodes.Add(default);
                    _nodes.Add(default);
                    open.Push((left, start, middle));
                    open.Push((left + 1, middle, end));
                }
            }

            public bool IsLeaf(int node) => _nodes[node].Left < 0;

            public int Left(int node) => _nodes[node].Left;

            public int Right(int node) => _nodes[node].Left + 1;

            public int Start(int node) => _nodes[node].Start;

            public int End(int node) => _nodes[node].End;

            public double Size(int node) => (_nodes[node].Max - _nodes[node].Min).LengthSquared;

            /// <summary>How far apart two boxes are, squared.</summary>
            public double Apart(int node, BoxTree other, int its)
            {
                var (a0, a1, _, _, _) = _nodes[node];
                var (b0, b1, _, _, _) = other._nodes[its];
                double x = Math.Max(0, Math.Max(a0.X - b1.X, b0.X - a1.X)), y = Math.Max(0, Math.Max(a0.Y - b1.Y, b0.Y - a1.Y)), z = Math.Max(0, Math.Max(a0.Z - b1.Z, b0.Z - a1.Z));
                return x * x + y * y + z * z;
            }

            /// <summary>Every two triangles of the two trees whose boxes meet.</summary>
            public void Meeting(BoxTree other, Action<int, int> each)
            {
                var open = new Stack<(int, int)>();
                open.Push((0, 0));
                while (open.Count > 0)
                {
                    var (i, k) = open.Pop();
                    if (Apart(i, other, k) > 0) continue;
                    if (IsLeaf(i) && other.IsLeaf(k))
                    {
                        for (int f = Start(i); f < End(i); f++)
                            for (int g = other.Start(k); g < other.End(k); g++)
                            {
                                int a = Order[f], b = other.Order[g];
                                Vec3 a0 = _min[a], a1 = _max[a], b0 = other._min[b], b1 = other._max[b];
                                if (a0.X <= b1.X && b0.X <= a1.X && a0.Y <= b1.Y && b0.Y <= a1.Y && a0.Z <= b1.Z && b0.Z <= a1.Z) each(a, b);
                            }
                    }
                    else if (!IsLeaf(i) && (other.IsLeaf(k) || Size(i) >= other.Size(k)))
                    {
                        open.Push((Left(i), k));
                        open.Push((Right(i), k));
                    }
                    else
                    {
                        open.Push((i, other.Left(k)));
                        open.Push((i, other.Right(k)));
                    }
                }
            }
        }
    }
}
