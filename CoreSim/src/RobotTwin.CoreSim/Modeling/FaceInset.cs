using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Modeling
{
    /// <summary>
    /// [ice-al-acik] The inset of a group of faces: its border moves in over the faces at one speed, every side staying parallel to itself.
    /// In a plane a side that shortens to nothing goes, and its neighbours meet (the straight skeleton's edge events); where two stretches of the
    /// border would run into one another, or the face would be used up, the inset stops. Over faces that are not in one plane it stops at the first
    /// face that would turn over. The solid stays closed at any thickness asked for.
    /// </summary>
    internal static class FaceInset
    {
        /// <summary>How near the inset goes to the thickness at which there is nothing left of the face, or its borders touch.</summary>
        private const double Short = 1 - 1e-3;

        /// <summary>A corner of the border: the corners of the group's faces round it, from one side with none of them beyond it to the next.</summary>
        private sealed class Corner
        {
            public int V;
            public readonly List<(int Face, int At)> Of = new List<(int, int)>();
        }

        /// <summary>Insets the faces, as one group for each piece of them that hangs together, and says how far the farthest went.</summary>
        public static double Apply(PolyMesh m, HashSet<int> sel, double thickness, EditResult result)
        {
            if (thickness < 0 || double.IsNaN(thickness)) thickness = 0;
            double most = 0;
            var faces = new List<int[]?>(m.Faces);
            var kept = new HashSet<int>(sel);
            bool loose = false;
            foreach (var group in Groups(m, sel))
            {
                var loops = Border(m, group);
                if (loops == null || loops.Count == 0) continue;
                var n = Vec3.Zero;
                foreach (int f in group) n += m.FaceNormalRaw(f);
                n = n.Normalized();
                double applied = InPlane(m, group, n)
                    ? Flat(m, group, loops, n, thickness, faces, kept, ref loose)
                    : Curved(m, group, loops, thickness, faces);
                most = Math.Max(most, applied);
            }

            var at = new int[faces.Count];
            m.Faces.Clear();
            for (int f = 0; f < faces.Count; f++)
            {
                at[f] = m.Faces.Count;
                if (faces[f] is { } loop) m.Faces.Add(loop);
                else kept.Remove(f);
            }

            result.Faces.AddRange(kept.Select(f => at[f]).OrderBy(f => f));
            if (loose) m.RemoveUnusedVertices();
            return most;
        }

        /// <summary>The selection's pieces: faces joined over a side they share.</summary>
        private static List<List<int>> Groups(PolyMesh m, HashSet<int> sel)
        {
            var sides = new Dictionary<long, int>();
            foreach (int f in sel)
                for (int k = 0; k < m.Faces[f].Length; k++) sides[Side(m, f, k)] = f;
            var groups = new List<List<int>>();
            var seen = new HashSet<int>();
            foreach (int first in sel.OrderBy(f => f))
            {
                if (!seen.Add(first)) continue;
                var group = new List<int> { first };
                for (int i = 0; i < group.Count; i++)
                    for (int k = 0; k < m.Faces[group[i]].Length; k++)
                        if (sides.TryGetValue(Back(m, group[i], k), out int g) && seen.Add(g)) group.Add(g);
                groups.Add(group);
            }

            return groups;
        }

        private static long Side(PolyMesh m, int f, int k) => PairKeys.Way(m.Faces[f][k], m.Faces[f][(k + 1) % m.Faces[f].Length]);

        private static long Back(PolyMesh m, int f, int k) => PairKeys.Way(m.Faces[f][(k + 1) % m.Faces[f].Length], m.Faces[f][k]);

        /// <summary>The loops of a group's border, corner by corner; null where two of its faces run along one side the same way.</summary>
        private static List<List<Corner>>? Border(PolyMesh m, List<int> group)
        {
            var sides = new Dictionary<long, (int Face, int At)>();
            foreach (int f in group)
                for (int k = 0; k < m.Faces[f].Length; k++)
                    if (!sides.TryAdd(Side(m, f, k), (f, k))) return null;

            var loops = new List<List<Corner>>();
            var walked = new HashSet<(int, int)>();
            foreach (int first in group)
                for (int s = 0; s < m.Faces[first].Length; s++)
                {
                    if (walked.Contains((first, s)) || sides.ContainsKey(Back(m, first, s))) continue;
                    var loop = new List<Corner>();
                    var (f, k) = (first, s);
                    while (walked.Add((f, k)))
                    {
                        // round the corner at the side's end, over the group's faces, to the next side with none of them beyond it
                        k = (k + 1) % m.Faces[f].Length;
                        var corner = new Corner { V = m.Faces[f][k] };
                        corner.Of.Add((f, k));
                        while (sides.TryGetValue(Back(m, f, k), out var over))
                        {
                            if (corner.Of.Count > sides.Count) return null;
                            (f, k) = (over.Face, (over.At + 1) % m.Faces[over.Face].Length);
                            corner.Of.Add((f, k));
                        }

                        loop.Add(corner);
                    }

                    if (loop.Count >= 3) loops.Add(loop);
                    else return null;
                }

            return loops;
        }

        private static bool InPlane(PolyMesh m, List<int> group, Vec3 n)
        {
            if (n.Length < 0.5) return false;
            var p0 = m.Vertices[m.Faces[group[0]][0]];
            double size = 0, off = 0;
            foreach (int f in group)
            {
                if (m.FaceNormalRaw(f).Normalized().Dot(n) < 0.99999) return false;
                foreach (int v in m.Faces[f])
                {
                    var d = m.Vertices[v] - p0;
                    size = Math.Max(size, d.Length);
                    off = Math.Max(off, Math.Abs(d.Dot(n)));
                }
            }

            return off <= 1e-6 * size;
        }

        // ------------------------------------------------------------------ in a plane

        private static double Flat(PolyMesh m, List<int> group, List<List<Corner>> loops, Vec3 n, double thickness, List<int[]?> faces, HashSet<int> kept, ref bool loose)
        {
            var (u, v) = Triangulator.Basis(n);
            var o = m.Vertices[loops[0][0].V];
            var start = loops.ConvertAll(l => l.ConvertAll(c => new Vec2((m.Vertices[c.V] - o).Dot(u), (m.Vertices[c.V] - o).Dot(v))));
            var front = new Front(start);
            double t = thickness, limit = front.Run(t);
            int before = m.Vertices.Count;
            for (int again = 0; again < 40; again++)
            {
                if (limit < double.PositiveInfinity)
                {
                    t = Math.Min(t, limit * Short);
                    front = new Front(start);
                    front.Run(t);
                }

                if (Build(ref loose)) return t;
                // rounding found the borders over one another where the events did not: a little less
                m.Vertices.RemoveRange(before, m.Vertices.Count - before);
                limit = t * 0.97;
            }

            return 0;

            bool Build(ref bool unused)
            {
                Vec3 In3(Vec2 p) => o + u * p.X + v * p.Y;
                // the corners that never met another keep their own height above the plane, the others lie in it
                var made = new int[front.Nodes.Count];
                for (int i = 0; i < made.Length; i++) made[i] = -1;
                int c = 0;
                foreach (var loop in loops)
                    foreach (var corner in loop) made[c++] = corner.V;
                int Met(int node)
                {
                    if (made[node] < 0) made[node] = m.AddVertex(In3(front.Nodes[node].At));
                    return made[node];
                }

                var last = new Dictionary<int, int>();
                int Last(int node)
                {
                    if (last.TryGetValue(node, out int have)) return have;
                    var nd = front.Nodes[node];
                    int id = node < c ? m.AddVertex(m.Vertices[made[node]] + u * (nd.Speed.X * t) + v * (nd.Speed.Y * t))
                        : t - nd.Since <= 1e-12 * Math.Max(1, t) ? Met(node)
                        : m.AddVertex(In3(nd.At + nd.Speed * (t - nd.Since)));
                    return last[node] = id;
                }

                var ring = new List<int[]>();
                foreach (var e in front.Edges)
                {
                    var poly = new List<int>();
                    void Add(int id)
                    {
                        if (poly.Count == 0 || (poly[poly.Count - 1] != id && poly[0] != id)) poly.Add(id);
                    }

                    Add(Met(e.Starts[0]));
                    foreach (int node in e.Ends) Add(Met(node));
                    if (e.Alive)
                    {
                        Add(Last(e.Ends[e.Ends.Count - 1]));
                        Add(Last(e.Starts[e.Starts.Count - 1]));
                    }

                    for (int i = e.Starts.Count - 1; i > 0; i--) Add(Met(e.Starts[i]));
                    if (poly.Count >= 3) ring.Add(poly.ToArray());
                }

                var inner = front.Loops().ConvertAll(l => l.ConvertAll(Last));
                double whole = 0, got = 0;
                foreach (int f in group) whole += m.FaceNormalRaw(f).Dot(n);
                List<int[]>? pieces = null;
                if (group.Count == 1 && inner.Count == 1) pieces = new List<int[]> { inner[0].ToArray() };
                else if (!front.Met) pieces = Moved(last);
                bool filled = pieces == null;
                pieces ??= m.FillRings(n, inner);
                if (pieces == null || pieces.Count == 0) return false;
                foreach (var p in ring) got += PolyMesh.NewellNormal(p, m.Vertices).Dot(n);
                foreach (var p in pieces)
                {
                    double a = PolyMesh.NewellNormal(p, m.Vertices).Dot(n);
                    if (!(a > 0)) return false;
                    got += a;
                }

                if (Math.Abs(got - whole) > 1e-6 * whole || (thickness > 0 && ring.Exists(p => PolyMesh.NewellNormal(p, m.Vertices).Dot(n) < -1e-9 * whole))) return false;
                foreach (int f in group) faces[f] = null;
                for (int i = 0; i < pieces.Count; i++)
                {
                    if (i < group.Count) faces[group[i]] = pieces[i];
                    else
                    {
                        kept.Add(faces.Count);
                        faces.Add(pieces[i]);
                    }
                }

                faces.AddRange(ring);
                unused |= filled;
                return true;
            }

            // the group's own pieces with their corners where the border now is; null when one of them is no longer convex
            List<int[]>? Moved(Dictionary<int, int> last)
            {
                var own = group.ConvertAll(f => (int[])m.Faces[f].Clone());
                var index = new Dictionary<int, int>();
                for (int i = 0; i < group.Count; i++) index[group[i]] = i;
                int c = 0;
                foreach (var loop in loops)
                    foreach (var corner in loop)
                    {
                        foreach (var (f, k) in corner.Of) own[index[f]][k] = last[c];
                        c++;
                    }

                foreach (var p in own)
                    for (int k = 0; k < p.Length; k++)
                    {
                        Vec3 a = m.Vertices[p[k]], b = m.Vertices[p[(k + 1) % p.Length]], d = m.Vertices[p[(k + 2) % p.Length]];
                        if ((b - a).Cross(d - b).Dot(n) < -1e-9 * (b - a).Length * (d - b).Length || (b - a).Dot(m.Vertices[p[(k + p.Length - 1) % p.Length]] - a) > 0.9999999999 * (b - a).Length * (m.Vertices[p[(k + p.Length - 1) % p.Length]] - a).Length) return null;
                    }

                return own;
            }
        }

        /// <summary>A border on its way in: its corners and sides, and what became of each.</summary>
        private sealed class Front
        {
            public sealed class Node
            {
                public Vec2 At, Speed;
                public double Since;
                public int In, Out;
                public bool Alive = true;
            }

            public sealed class Edge
            {
                public Vec2 Along, Normal;
                public double Level;
                public int Loop;
                public bool Alive = true;

                /// <summary>The corners at its two ends, one after another as they met others.</summary>
                public readonly List<int> Starts = new List<int>(), Ends = new List<int>();

                public int Start => Starts[Starts.Count - 1];
                public int End => Ends[Ends.Count - 1];
            }

            public readonly List<Node> Nodes = new List<Node>();
            public readonly List<Edge> Edges = new List<Edge>();
            private readonly List<int> _sides = new List<int>();
            private readonly double _size;
            private readonly SortedSet<(double T, int Kind, int A, int B)> _ahead = new SortedSet<(double, int, int, int)>();
            private double _until;

            /// <summary>Two of its corners have met.</summary>
            public bool Met { get; private set; }

            public Front(List<List<Vec2>> loops)
            {
                foreach (var l in loops)
                {
                    int first = Nodes.Count;
                    for (int i = 0; i < l.Count; i++)
                    {
                        var d = l[(i + 1) % l.Count] - l[i];
                        double length = d.Length;
                        d = length > 0 ? d * (1 / length) : new Vec2(1, 0);
                        var e = new Edge { Along = d, Normal = new Vec2(-d.Y, d.X), Loop = _sides.Count };
                        e.Level = e.Normal.Dot(l[i]);
                        e.Starts.Add(first + i);
                        e.Ends.Add(first + (i + 1) % l.Count);
                        Edges.Add(e);
                        Nodes.Add(new Node { At = l[i], In = first + (i + l.Count - 1) % l.Count, Out = first + i });
                        _size = Math.Max(_size, (l[i] - loops[0][0]).Length);
                    }

                    _sides.Add(l.Count);
                }
            }

            /// <summary>Moves the border in by a thickness. The thickness at which it runs into itself or is used up, if that is not beyond it; else infinity.</summary>
            public double Run(double thickness)
            {
                _until = thickness;
                foreach (var nd in Nodes)
                    if (!Speed(nd)) return 0;
                for (int e = 0; e < Edges.Count; e++) Shortens(e);
                for (int i = 0; i < Nodes.Count; i++) Strikes(i);
                while (_ahead.Count > 0)
                {
                    var next = _ahead.Min;
                    _ahead.Remove(next);
                    if (next.Kind == 0)
                    {
                        var e = Edges[next.A];
                        if (!e.Alive || e.Starts.Count + e.Ends.Count != next.B) continue;
                        if (_sides[e.Loop] <= 3 || !Close(next.A, next.T)) return next.T;
                    }
                    else if (Nodes[next.A].Alive && Edges[next.B].Alive && Struck(next.A, next.B, next.T)) return next.T;
                }

                return double.PositiveInfinity;
            }

            /// <summary>The loops of what is left.</summary>
            public List<List<int>> Loops()
            {
                var loops = new List<List<int>>();
                var seen = new HashSet<int>();
                for (int i = 0; i < Edges.Count; i++)
                {
                    if (!Edges[i].Alive || !seen.Add(i)) continue;
                    var loop = new List<int>();
                    int e = i;
                    do
                    {
                        loop.Add(Edges[e].Start);
                        e = Nodes[Edges[e].End].Out;
                    }
                    while (seen.Add(e));
                    loops.Add(loop);
                }

                return loops;
            }

            private Vec2 Position(int node, double t) => Nodes[node].At + Nodes[node].Speed * (t - Nodes[node].Since);

            /// <summary>A corner goes with both its sides; false where they lie over one another.</summary>
            private bool Speed(Node nd)
            {
                Vec2 a = Edges[nd.In].Normal, b = Edges[nd.Out].Normal;
                double both = 1 + a.Dot(b);
                if (both < 1e-9) return false;
                nd.Speed = (a + b) * (1 / both);
                return true;
            }

            /// <summary>When a side will have come to nothing.</summary>
            private void Shortens(int e)
            {
                var edge = Edges[e];
                double rate = edge.Along.Dot(Nodes[edge.End].Speed - Nodes[edge.Start].Speed);
                if (rate >= 0) return;
                double since = Math.Max(Nodes[edge.Start].Since, Nodes[edge.End].Since);
                double length = edge.Along.Dot(Position(edge.End, since) - Position(edge.Start, since));
                double t = since + Math.Max(0, length) / -rate;
                if (t <= _until) _ahead.Add((t, 0, e, edge.Starts.Count + edge.Ends.Count));
            }

            /// <summary>When a corner that points into the face will reach the line of each side it is not on.</summary>
            private void Strikes(int node)
            {
                var nd = Nodes[node];
                if (Edges[nd.In].Along.Cross(Edges[nd.Out].Along) >= 0) return;
                for (int e = 0; e < Edges.Count; e++)
                {
                    if (!Edges[e].Alive || e == nd.In || e == nd.Out) continue;
                    double gap = Edges[e].Normal.Dot(nd.At) - Edges[e].Level - nd.Since;
                    double rate = 1 - Edges[e].Normal.Dot(nd.Speed);
                    if (gap < -1e-9 * _size || rate <= 0) continue;
                    double t = nd.Since + Math.Max(0, gap) / rate;
                    if (t <= _until) _ahead.Add((t, 1, node, e));
                }
            }

            /// <summary>Whether the side is where the corner comes to its line. A corner at the end of one of its own sides is that side come to nothing.</summary>
            private bool Struck(int node, int e, double t)
            {
                Vec2 p = Position(node, t), a = Position(Edges[e].Start, t), b = Position(Edges[e].End, t);
                double hair = 1e-9 * _size;
                double s = Edges[e].Along.Dot(p - a), whole = Edges[e].Along.Dot(b - a);
                if (s < -hair || s > whole + hair) return false;
                var nd = Nodes[node];
                if (Edges[nd.Out].End == Edges[e].Start && (p - a).Length <= hair) return false;
                return Edges[nd.In].Start != Edges[e].End || (p - b).Length > hair;
            }

            /// <summary>A side has come to nothing: the two beside it meet. False where those lie over one another.</summary>
            private bool Close(int e, double t)
            {
                var edge = Edges[e];
                Node a = Nodes[edge.Start], b = Nodes[edge.End];
                int before = a.In, after = b.Out;
                var met = new Node { At = (Position(edge.Start, t) + Position(edge.End, t)) * 0.5, Since = t, In = before, Out = after };
                if (!Speed(met)) return false;
                Met = true;
                int id = Nodes.Count;
                Nodes.Add(met);
                a.Alive = b.Alive = edge.Alive = false;
                _sides[edge.Loop]--;
                edge.Ends.Add(id);
                Edges[before].Ends.Add(id);
                Edges[after].Starts.Add(id);
                Shortens(before);
                Shortens(after);
                Strikes(id);
                return true;
            }
        }

        // ------------------------------------------------------------------ over faces that are not in one plane

        private static double Curved(PolyMesh m, List<int> group, List<List<Corner>> loops, double thickness, List<int[]?> faces)
        {
            var speed = new Dictionary<(int Face, int At), Vec3>();
            var of = new Dictionary<(int Face, int At), int>();
            var way = new List<Vec3>();
            foreach (var loop in loops)
                for (int i = 0; i < loop.Count; i++)
                {
                    var p = m.Vertices[loop[(i + loop.Count - 1) % loop.Count].V];
                    var c = m.Vertices[loop[i].V];
                    var q = m.Vertices[loop[(i + 1) % loop.Count].V];
                    var n = Vec3.Zero;
                    foreach (var (f, _) in loop[i].Of) n += m.FaceNormalRaw(f);
                    n = n.Normalized();
                    Vec3 a = n.Cross((c - p).Normalized()).Normalized(), b = n.Cross((q - c).Normalized()).Normalized();
                    double both = 1 + a.Dot(b);
                    var go = both > 0.05 ? (a + b) * (1 / both) : (a + b).Normalized();
                    foreach (var at in loop[i].Of)
                    {
                        speed[at] = go;
                        of[at] = way.Count;
                    }

                    way.Add(go);
                }

            // each corner of a face turns the way it did until its two sides are in line
            double t = thickness;
            foreach (int f in group)
            {
                var loop = m.Faces[f];
                var n = m.FaceNormalRaw(f).Normalized();
                Vec3 Go(int k) => speed.TryGetValue((f, k % loop.Length), out var s) ? s : Vec3.Zero;
                for (int k = 0; k < loop.Length; k++)
                {
                    Vec3 e1 = m.Vertices[loop[(k + 1) % loop.Length]] - m.Vertices[loop[k]], e2 = m.Vertices[loop[(k + 2) % loop.Length]] - m.Vertices[loop[(k + 1) % loop.Length]];
                    Vec3 d1 = Go(k + 1) - Go(k), d2 = Go(k + 2) - Go(k + 1);
                    double c0 = e1.Cross(e2).Dot(n), c1 = (e1.Cross(d2) + d1.Cross(e2)).Dot(n), c2 = d1.Cross(d2).Dot(n);
                    if (Math.Abs(c0) <= 1e-9 * e1.Length * e2.Length) continue;
                    t = Math.Min(t, FirstRoot(c0, c1, c2) * Short);
                }
            }

            // and no face leans more than 60° from how it lay: one that stands on edge covers nothing
            for (int again = 0; again < 60 && group.Exists(f => Leans(f, t)); again++) t *= 0.9;

            var moved = new int[way.Count];
            int at0 = 0;
            foreach (var loop in loops)
                foreach (var corner in loop) moved[at0] = m.AddVertex(m.Vertices[corner.V] + way[at0++] * t);
            at0 = 0;
            foreach (var loop in loops)
            {
                for (int i = 0; i < loop.Count; i++)
                {
                    int j = (i + 1) % loop.Count;
                    faces.Add(new[] { loop[i].V, loop[j].V, moved[at0 + j], moved[at0 + i] });
                }

                at0 += loop.Count;
            }

            foreach (int f in group)
            {
                var own = (int[])m.Faces[f].Clone();
                for (int k = 0; k < own.Length; k++)
                    if (of.TryGetValue((f, k), out int i)) own[k] = moved[i];
                faces[f] = own;
            }

            return t;

            bool Leans(int f, double by)
            {
                var loop = m.Faces[f];
                var at = new Vec3[loop.Length];
                for (int k = 0; k < loop.Length; k++) at[k] = m.Vertices[loop[k]] + (speed.TryGetValue((f, k), out var go) ? go * by : Vec3.Zero);
                return PolyMesh.NewellNormal(at).Normalized().Dot(m.FaceNormalRaw(f).Normalized()) < 0.5;
            }
        }

        /// <summary>The first positive t at which c0 + c1·t + c2·t² is nought; infinity where there is none.</summary>
        private static double FirstRoot(double c0, double c1, double c2)
        {
            if (Math.Abs(c2) < 1e-300) return c0 * c1 < 0 ? -c0 / c1 : double.PositiveInfinity;
            double under = c1 * c1 - 4 * c0 * c2;
            if (under < 0) return double.PositiveInfinity;
            double q = -0.5 * (c1 + (c1 < 0 ? -Math.Sqrt(under) : Math.Sqrt(under)));
            double a = q / c2, b = q != 0 ? c0 / q : double.PositiveInfinity;
            if (!(a > 0)) a = double.PositiveInfinity;
            if (!(b > 0)) b = double.PositiveInfinity;
            return Math.Min(a, b);
        }
    }
}
