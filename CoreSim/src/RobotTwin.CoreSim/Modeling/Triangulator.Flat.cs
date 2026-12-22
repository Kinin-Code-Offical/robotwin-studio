using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Modeling
{
    public static partial class Triangulator
    {
        /// <summary>[desen-tek] A ring's corners by place, for the corners inside an ear: each ear looked through the whole ring.</summary>
        private sealed class Near
        {
            private const int Few = 64;
            private readonly double _x, _y, _cell;
            private readonly int _w, _h;
            private readonly int[] _start;
            private readonly Node[] _nodes;

            private Near(List<Node> ring, double x0, double y0, double x1, double y1)
            {
                double w = x1 - x0, h = y1 - y0;
                _cell = Math.Max(Math.Sqrt(w * h / ring.Count), Math.Max(w, h) / ring.Count);
                (_x, _y) = (x0, y0);
                _w = 1 + (int)(w / _cell);
                _h = 1 + (int)(h / _cell);
                _start = new int[_w * _h + 1];
                _nodes = new Node[ring.Count];
                foreach (var n in ring) _start[Cell(n) + 1]++;
                for (int i = 1; i < _start.Length; i++) _start[i] += _start[i - 1];
                var at = (int[])_start.Clone();
                foreach (var n in ring) _nodes[at[Cell(n)]++] = n;
            }

            /// <summary>Null for a ring of few corners, or one without a size.</summary>
            public static Near? Of(Node start)
            {
                var ring = new List<Node>();
                double x0 = start.X, y0 = start.Y, x1 = x0, y1 = y0;
                var p = start;
                do
                {
                    ring.Add(p);
                    (x0, y0, x1, y1) = (Math.Min(x0, p.X), Math.Min(y0, p.Y), Math.Max(x1, p.X), Math.Max(y1, p.Y));
                    p = p.Next;
                } while (p != start);

                double size = Math.Max(x1 - x0, y1 - y0);
                return ring.Count <= Few || !(size > 0) || double.IsInfinity(size) ? null : new Near(ring, x0, y0, x1, y1);
            }

            /// <summary>Whether a corner that turns inward lies in the ear (a, b, c), whose box is given.</summary>
            public bool Any(Node a, Node b, Node c, double x0, double y0, double x1, double y1)
            {
                int i0 = Column(x0), i1 = Column(x1), j1 = Row(y1);
                for (int j = Row(y0); j <= j1; j++)
                    for (int k = _start[j * _w + i0]; k < _start[j * _w + i1 + 1]; k++)
                    {
                        var p = _nodes[k];
                        if (!p.Gone && p.X >= x0 && p.X <= x1 && p.Y >= y0 && p.Y <= y1 &&
                            !EqualsPt(p, a) && !EqualsPt(p, b) && !EqualsPt(p, c) &&
                            PointInTriangle(a.X, a.Y, b.X, b.Y, c.X, c.Y, p.X, p.Y) && Area(p.Prev, p, p.Next) >= 0) return true;
                    }

                return false;
            }

            private int Column(double x) => Math.Min(_w - 1, (int)((x - _x) / _cell));

            private int Row(double y) => Math.Min(_h - 1, (int)((y - _y) / _cell));

            private int Cell(Node n) => Row(n.Y) * _w + Column(n.X);
        }

        /// <summary>
        /// [desen-tek] The triangles without an area turned into the ones across their long side. Their corners lie on one line, as the lowest
        /// points of a row of bores do; taken away later as nothing, each left its three sides open.
        /// </summary>
        private static void TurnFlat(List<int> tris, IReadOnlyList<Vec2> outer, IReadOnlyList<IReadOnlyList<Vec2>>? holes)
        {
            const double flat = 1e-6;   // height to length
            var points = new List<Vec2>(outer);
            if (holes != null)
                foreach (var h in holes) points.AddRange(h);
            var todo = new Queue<int>();
            for (int t = 0; t + 2 < tris.Count; t += 3)
                if (Shape(tris[t], tris[t + 1], tris[t + 2]) < flat) todo.Enqueue(t);
            if (todo.Count == 0) return;
            var owner = new Dictionary<long, int>(tris.Count);
            for (int t = 0; t + 2 < tris.Count; t += 3) Own(t);
            for (int left = 4 * tris.Count; todo.Count > 0 && left > 0; left--)
            {
                int t = todo.Dequeue();
                double was = Shape(tris[t], tris[t + 1], tris[t + 2]);
                if (was >= flat) continue;
                int k = Longest(t);
                int a = tris[t + k], c = tris[t + (k + 1) % 3], b = tris[t + (k + 2) % 3];
                if (!owner.TryGetValue(PairKeys.Way(c, a), out int n) || n == t) continue;
                int d = tris[n] != a && tris[n] != c ? tris[n] : tris[n + 1] != a && tris[n + 1] != c ? tris[n + 1] : tris[n + 2];
                if (d == b || Math.Min(Shape(a, d, b), Shape(d, c, b)) <= Math.Min(was, Shape(c, a, d))) continue;
                owner.Remove(PairKeys.Way(a, c));
                owner.Remove(PairKeys.Way(c, a));
                (tris[t], tris[t + 1], tris[t + 2]) = (a, d, b);
                (tris[n], tris[n + 1], tris[n + 2]) = (d, c, b);
                Own(t);
                Own(n);
                foreach (var side in new[] { (d, a), (b, d), (a, b), (c, d), (b, c), (d, b) })
                    if (owner.TryGetValue(PairKeys.Way(side.Item1, side.Item2), out int beside)) todo.Enqueue(beside);
            }

            void Own(int t)
            {
                for (int k = 0; k < 3; k++) owner[PairKeys.Way(tris[t + k], tris[t + (k + 1) % 3])] = t;
            }

            int Longest(int t)
            {
                int most = 0;
                double length = -1;
                for (int k = 0; k < 3; k++)
                {
                    double l = (points[tris[t + (k + 1) % 3]] - points[tris[t + k]]).Length;
                    if (l > length) (most, length) = (k, l);
                }

                return most;
            }

            // its height over its longest side; below zero for one turned over
            double Shape(int a, int b, int c)
            {
                Vec2 ab = points[b] - points[a], bc = points[c] - points[b], ca = points[a] - points[c];
                double longest = Math.Max(ab.Length, Math.Max(bc.Length, ca.Length));
                return longest > 0 ? ab.Cross(bc) / (longest * longest) : 0;
            }
        }
    }
}
