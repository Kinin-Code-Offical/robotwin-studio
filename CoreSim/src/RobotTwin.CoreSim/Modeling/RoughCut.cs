using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Modeling
{
    /// <summary>
    /// [kirik-yuzey] A closed mesh parted along a surface that is no plane: a height over a plane, as a break leaves it. Both sides get the very same
    /// surface, so they fit; everything farther from the plane than the surface reaches stays as it was.
    /// </summary>
    public static class RoughCut
    {
        /// <summary>The surface: how far it stands off the plane (m, along its normal) over a place, given across the plane's two directions from its point and how far that is from the cut's edge.</summary>
        public delegate double Height(double u, double v, double edge);

        private const int MostTriangles = 60000;

        /// <summary>
        /// The pieces on either side (m), each closed; null where the surface does not part the mesh cleanly. <paramref name="most"/>: the farthest
        /// <paramref name="height"/> goes (m); <paramref name="fine"/>: how long the surface's triangles are (m);
        /// <paramref name="edged"/> false: the height does not ask how far the edge is.
        /// </summary>
        public static (List<MeshModel> Ahead, List<MeshModel> Behind)? Along(MeshModel mesh, Vec3 point, Vec3 normal, Vec3 u, Height height, double most, double fine, bool edged = true)
        {
            var n = normal.Normalized();
            u = (u - n * u.Dot(n)).Normalized();
            var v = n.Cross(u);
            var poly = PolyMesh.FromMeshModel(mesh, 1000, 1e-4);

            // (cut off where the surface reaches to: what lies farther stays in the triangles it had)
            double reach = 1.02 * most + 1e-9;
            foreach (double off in new[] { -1.05 * reach, 1.05 * reach }) MeshCut.Bisect(poly, (point + n * off) * 1000, n, null, BisectMode.Cut, false);
            poly = PolyMesh.FromMeshModel(poly.ToMeshModel(0.001), 1000, 1e-4);
            var at = poly.Vertices.Select(p => p / 1000 - point).ToList();
            var faces = poly.Faces.Where(f => f.Length == 3 && f[0] != f[1] && f[1] != f[2] && f[2] != f[0]).Select(f => (A: f[0], B: f[1], C: f[2])).ToList();
            if (faces.Count == 0) return null;

            // the plane's own outline, for how far from the edge a place is
            var rim = new List<(double U0, double V0, double U1, double V1)>();
            foreach (var (a, b, c) in faces)
            {
                var cut = new List<(double U, double V)>();
                foreach (var (p, q) in new[] { (a, b), (b, c), (c, a) })
                {
                    double dp = at[p].Dot(n) + 1e-10, dq = at[q].Dot(n) + 1e-10;
                    if (dp > 0 == dq > 0) continue;
                    var x = at[p] + (at[q] - at[p]) * (dp / (dp - dq));
                    cut.Add((x.Dot(u), x.Dot(v)));
                }

                if (cut.Count == 2) rim.Add((cut[0].U, cut[0].V, cut[1].U, cut[1].V));
            }

            if (rim.Count < 3) return null;
            double Edge(double pu, double pv, bool asked = false)
            {
                if (!edged && !asked) return 0;
                double least = double.PositiveInfinity;
                foreach (var (u0, v0, u1, v1) in rim)
                {
                    double du = u1 - u0, dv = v1 - v0, l = du * du + dv * dv, t = l > 0 ? Math.Max(0, Math.Min(1, ((pu - u0) * du + (pv - v0) * dv) / l)) : 0;
                    double x = pu - u0 - t * du, y = pv - v0 - t * dv;
                    least = Math.Min(least, x * x + y * y);
                }

                return Math.Sqrt(least);
            }

            double Over(double pu, double pv, double edge) => Math.Max(-most, Math.Min(most, height(pu, pv, edge)));
            double Off(Vec3 p)
            {
                double d = p.Dot(n);
                if (Math.Abs(d) > reach) return d;
                double pu = p.Dot(u), pv = p.Dot(v), off = d - Over(pu, pv, Edge(pu, pv));
                return Math.Abs(off) < 1e-10 ? 1e-10 : off;
            }

            // the walls finely divided along the line it runs through them: first where it may, then where it does
            var offs = at.Select(Off).ToList();
            bool Asks(int a, int b)
            {
                double long1 = (at[a] - at[b]).Length;
                if (long1 <= fine) return false;
                double da = at[a].Dot(n), db = at[b].Dot(n);
                if (Math.Min(da, db) > reach || Math.Max(da, db) < -reach) return false;
                return long1 > 5 * fine || offs[a] > 0 != offs[b] > 0 || Math.Min(Math.Abs(offs[a]), Math.Abs(offs[b])) < 0.6 * long1;
            }

            for (int pass = 0; pass < 60 && faces.Count < MostTriangles; pass++)
            {
                if (!Divide(at, faces, Asks)) break;
                while (offs.Count < at.Count) offs.Add(Off(at[offs.Count]));
            }

            // a spot on a wall cut off from its own side (a splinter narrower than the triangles) goes with what is round it
            for (int side = 0; side < 2; side++)
            {
                var root = Enumerable.Range(0, at.Count).ToArray();
                int Root(int i)
                {
                    while (root[i] != i) i = root[i] = root[root[i]];
                    return i;
                }

                foreach (var (a, b, c) in faces)
                    foreach (var (p, q) in new[] { (a, b), (b, c), (c, a) })
                        if (offs[p] > 0 == offs[q] > 0) root[Root(p)] = Root(q);
                var whole = new HashSet<int>();
                for (int i = 0; i < at.Count; i++)
                    if (Math.Abs(at[i].Dot(n)) > reach) whole.Add(Root(i));
                bool any = false;
                for (int i = 0; i < at.Count; i++)
                    if (!whole.Contains(Root(i))) (offs[i], any) = (offs[i] > 0 ? -1e-10 : 1e-10, true);
                if (!any) break;
            }

            // each wall triangle it runs through parted, and the line it leaves there
            var crossed = new Dictionary<long, int>();
            int Cross(int a, int b)
            {
                long key = PolyMesh.EdgeKey(a, b);
                if (crossed.TryGetValue(key, out int known)) return known;
                int lo = Math.Min(a, b), hi = Math.Max(a, b);
                double f0 = offs[lo], f1 = offs[hi], t0 = 0, t1 = 1, t = 0.5;
                for (int i = 0; i < 12; i++)
                {
                    t = i % 3 == 2 ? (t0 + t1) / 2 : t0 + (t1 - t0) * f0 / (f0 - f1);
                    double f = Off(at[lo] + (at[hi] - at[lo]) * t);
                    if (f > 0 == f0 > 0) (t0, f0) = (t, f);
                    else (t1, f1) = (t, f);
                }

                at.Add(at[lo] + (at[hi] - at[lo]) * Math.Max(1e-6, Math.Min(1 - 1e-6, t)));
                offs.Add(0);
                return crossed[key] = at.Count - 1;
            }

            List<(int A, int B, int C)> ahead = new List<(int, int, int)>(), behind = new List<(int, int, int)>();
            var next = new Dictionary<int, int>();   // the cut's line, the side ahead on its left seen from ahead
            foreach (var (a, b, c) in faces)
            {
                bool pa = offs[a] > 0, pb = offs[b] > 0, pc = offs[c] > 0;
                if (pa == pb && pb == pc)
                {
                    (pa ? ahead : behind).Add((a, b, c));
                    continue;
                }

                // the corner that is alone first
                var (x, y, z) = pb == pc ? (a, b, c) : pa == pc ? (b, c, a) : (c, a, b);
                int xy = Cross(x, y), zx = Cross(z, x);
                bool alone = offs[x] > 0;
                (alone ? ahead : behind).Add((x, xy, zx));
                (alone ? behind : ahead).Add((xy, y, z));
                (alone ? behind : ahead).Add((xy, z, zx));
                // (the piece ahead has its edge xy→zx or zx→xy there: its lid runs the other way)
                var (from, to) = alone ? (zx, xy) : (xy, zx);
                if (next.ContainsKey(from)) return null;
                next[from] = to;
            }

            if (next.Count < 3) return null;
            var loops = new List<List<int>>();
            while (next.Count > 0)
            {
                int start = next.Keys.First(), now = start;
                var loop = new List<int>();
                do
                {
                    if (!next.TryGetValue(now, out int to)) return null;   // the mesh is open there
                    next.Remove(now);
                    loop.Add(now);
                    now = to;
                }
                while (now != start);
                if (loop.Count >= 3) loops.Add(loop);
            }

            // the surface between those lines: seen against the normal, the outer lines run one way and the holes the other
            var flat = new Dictionary<int, Vec2>();
            Vec2 On(int i) => flat.TryGetValue(i, out var set) ? set : new Vec2(at[i].Dot(u), at[i].Dot(v));

            // (along a wall square to the plane a steep step may come out a hair backwards: set between its neighbours)
            foreach (var loop in loops)
                for (int round = 0, count = loop.Count; round < 200; round++)
                {
                    bool any = false;
                    for (int i = 0; i < count; i++)
                    {
                        Vec2 a = On(loop[(i + count - 1) % count]), b = On(loop[i]), c = On(loop[(i + 1) % count]), x = b - a, y = c - b;
                        double lx = x.Length, ly = y.Length;
                        bool still = lx < 1e-9 || ly < 1e-9;
                        if (!still && (x.X * y.X + x.Y * y.Y > 0 || Math.Abs(x.X * y.Y - x.Y * y.X) > 0.05 * lx * ly)) continue;
                        if ((c - a).Length < 1e-12) continue;
                        flat[loop[i]] = (a + c) * 0.5;
                        any = true;
                    }

                    if (!any) break;
                }

            double Area(List<int> loop)
            {
                double sum = 0;
                for (int i = 0; i < loop.Count; i++)
                {
                    Vec2 p = On(loop[i]), q = On(loop[(i + 1) % loop.Count]);
                    sum += p.X * q.Y - q.X * p.Y;
                }

                return sum / 2;
            }

            var sized = loops.Select(l => (Loop: l, Area: Area(l))).ToList();
            double way = Math.Sign(sized.OrderByDescending(l => Math.Abs(l.Area)).First().Area);
            var lid = new List<(int A, int B, int C)>();
            var outers = sized.Where(l => l.Area * way > 0).ToList();
            foreach (var outer in outers)
            {
                var holes = sized.Where(l => l.Area * way < 0 && outers.Where(o => Inside(On(l.Loop[0]), o.Loop)).OrderBy(o => Math.Abs(o.Area)).Select(o => o.Loop).FirstOrDefault() == outer.Loop).Select(l => l.Loop).ToList();
                var all = outer.Loop.Concat(holes.SelectMany(h => h)).ToList();
                var made = Triangulator.Triangulate(outer.Loop.Select(On).ToList(), holes.Select(h => (IReadOnlyList<Vec2>)h.Select(On).ToList()).ToList());
                for (int i = 0; i + 2 < made.Count; i += 3) lid.Add((all[made[i]], all[made[i + 1]], all[made[i + 2]]));
            }

            bool Inside(Vec2 p, List<int> loop)
            {
                bool inside = false;
                for (int i = 0, j = loop.Count - 1; i < loop.Count; j = i++)
                {
                    Vec2 a = On(loop[i]), b = On(loop[j]);
                    if (a.Y > p.Y != b.Y > p.Y && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
                }

                return inside;
            }

            if (lid.Count == 0) return null;
            var line = new HashSet<long>();
            foreach (var loop in loops)
                for (int i = 0; i < loop.Count; i++) line.Add(PolyMesh.EdgeKey(loop[i], loop[(i + 1) % loop.Count]));

            // (its sides are the walls' already; within them points as far apart as it is fine, and no slivers)
            if (!Even(On, lid, line)) return null;
            double lowU = rim.Min(r => Math.Min(r.U0, r.U1)), highU = rim.Max(r => Math.Max(r.U0, r.U1)), lowV = rim.Min(r => Math.Min(r.V0, r.V1)), highV = rim.Max(r => Math.Max(r.V0, r.V1));
            double row = fine * Math.Sqrt(3) / 2;
            int last = 0;
            for (int j = 0; lowV + j * row < highV && lid.Count < MostTriangles / 4; j++)
                for (double pu = lowU + (j % 2) * fine / 2; pu < highU; pu += fine)
                {
                    double pv = lowV + j * row;
                    var p = new Vec2(pu, pv);
                    int on = -1;
                    for (int k = 0; k < lid.Count && on < 0; k++)
                    {
                        int f = (last + k) % lid.Count;
                        var (a, b, c) = lid[f];
                        if (Turn(On(a), On(b), p) > 0 && Turn(On(b), On(c), p) > 0 && Turn(On(c), On(a), p) > 0) on = f;
                    }

                    if (on < 0) continue;
                    last = on;
                    var (x, y, z) = lid[on];
                    if (Edge(pu, pv, true) < 0.55 * fine) continue;
                    at.Add(u * pu + v * pv + n * Over(pu, pv, Edge(pu, pv)));
                    int m = at.Count - 1;
                    lid[on] = (x, y, m);
                    lid.Add((y, z, m));
                    lid.Add((z, x, m));
                }

            if (!Even(On, lid, line)) return null;

            // counter-clockwise seen from ahead is the lid of the piece behind
            foreach (var (a, b, c) in lid)
            {
                bool left = Turn(On(a), On(b), On(c)) > 0;
                behind.Add(left ? (a, b, c) : (a, c, b));
                ahead.Add(left ? (a, c, b) : (a, b, c));
            }

            return (Pieces(at, ahead, point), Pieces(at, behind, point));
        }

        private static double Turn(Vec2 a, Vec2 b, Vec2 c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

        /// <summary>
        /// The longest edge of every triangle with one that asks halved, in all the triangles that share it: no gap opens, and a sliver comes nearer to even
        /// each time. (Halved on all its sides at once it stays as thin as it was, and four thin ones stand for it: a pane's edge of 320 mm by 7 went from 44
        /// triangles to 29 thousand.) False when none asked.
        /// </summary>
        private static bool Divide(List<Vec3> at, List<(int A, int B, int C)> faces, Func<int, int, bool> asks)
        {
            var middle = new Dictionary<long, int>();
            var asked = new Dictionary<long, bool>();
            var halved = new HashSet<long>();
            int Of(int a, int b)
            {
                long key = PolyMesh.EdgeKey(a, b);
                if (!halved.Contains(key)) return -1;
                if (middle.TryGetValue(key, out int m)) return m;
                at.Add((at[a] + at[b]) / 2);
                return middle[key] = at.Count - 1;
            }

            bool Asked(int a, int b)
            {
                long key = PolyMesh.EdgeKey(a, b);
                return asked.TryGetValue(key, out bool yes) ? yes : asked[key] = asks(Math.Min(a, b), Math.Max(a, b));
            }

            foreach (var (a, b, c) in faces)
            {
                if (!Asked(a, b) && !Asked(b, c) && !Asked(c, a)) continue;
                double ab = (at[a] - at[b]).LengthSquared, bc = (at[b] - at[c]).LengthSquared, ca = (at[c] - at[a]).LengthSquared, most = 0.999 * Math.Max(ab, Math.Max(bc, ca));
                halved.Add(ab >= most ? PolyMesh.EdgeKey(a, b) : bc >= most ? PolyMesh.EdgeKey(b, c) : PolyMesh.EdgeKey(c, a));
            }

            if (halved.Count == 0) return false;
            int count = faces.Count;
            var made = new List<(int, int, int)>(count * 2);
            for (int i = 0; i < count; i++)
            {
                var (a, b, c) = faces[i];
                int ab = Of(a, b), bc = Of(b, c), ca = Of(c, a), split = (ab >= 0 ? 1 : 0) + (bc >= 0 ? 1 : 0) + (ca >= 0 ? 1 : 0);
                if (split == 0)
                {
                    made.Add((a, b, c));
                    continue;
                }

                if (split == 3)
                {
                    made.Add((a, ab, ca));
                    made.Add((ab, b, bc));
                    made.Add((ca, bc, c));
                    made.Add((ab, bc, ca));
                    continue;
                }

                // turned so that the first edge is halved, and with two the last is whole
                while (ab < 0 || split == 2 && ca >= 0) (a, b, c, ab, bc, ca) = (b, c, a, bc, ca, ab);
                if (split == 1)
                {
                    made.Add((a, ab, c));
                    made.Add((ab, b, c));
                    continue;
                }

                made.Add((ab, b, bc));
                if ((at[a] - at[bc]).LengthSquared < (at[ab] - at[c]).LengthSquared)
                {
                    made.Add((a, ab, bc));
                    made.Add((a, bc, c));
                }
                else
                {
                    made.Add((a, ab, c));
                    made.Add((ab, bc, c));
                }
            }

            faces.Clear();
            faces.AddRange(made);
            return true;
        }

        /// <summary>
        /// Each inner edge turned where its two triangles are less of slivers the other way (Lawson's flips, in the plane). False where the triangles do not fill
        /// the line round them without a gap.
        /// </summary>
        private static bool Even(Func<int, Vec2> On, List<(int A, int B, int C)> faces, HashSet<long> line)
        {
            for (int i = 0; i < faces.Count; i++)
                if (Turn(On(faces[i].A), On(faces[i].B), On(faces[i].C)) < 0) faces[i] = (faces[i].A, faces[i].C, faces[i].B);
            var beside = new Dictionary<long, (int One, int Other)>(faces.Count * 2);
            for (int i = 0; i < faces.Count; i++)
                for (int k = 0; k < 3; k++)
                {
                    long key = Side(faces[i], k);
                    if (!beside.TryGetValue(key, out var two)) beside[key] = (i, -1);
                    else if (two.Other < 0) beside[key] = (two.One, i);
                    else return false;
                }

            if (line.Any(k => !beside.TryGetValue(k, out var two) || two.Other >= 0) || beside.Any(k => k.Value.Other < 0 && !line.Contains(k.Key))) return false;
            var open = new Stack<long>(beside.Keys.Where(k => !line.Contains(k)));
            for (int turns = 0; open.Count > 0 && turns < 100 * faces.Count; turns++)
            {
                long key = open.Pop();
                if (!beside.TryGetValue(key, out var two) || two.Other < 0) continue;
                var (one, other) = two;
                var (a, b) = PolyMesh.EdgeOf(key);
                int c = Third(faces[one], a, b), d = Third(faces[other], a, b);
                if (c == d || beside.ContainsKey(PolyMesh.EdgeKey(c, d))) continue;
                Vec2 pa = On(a), pb = On(b), pc = On(c), pd = On(d);
                double left = Turn(pc, pd, pb), right = Turn(pd, pc, pa);
                if (left * right <= 0 || Math.Abs(left) < 1e-16 || Math.Abs(right) < 1e-16) continue;   // not convex round it
                if (Least(pc, pd, pa, pb) <= Least(pa, pb, pc, pd) + 1e-9) continue;

                // a–b goes, c–d comes: the triangle beside b takes b's two sides, the one beside a its own
                faces[one] = left > 0 ? (c, d, b) : (d, c, b);
                faces[other] = right > 0 ? (d, c, a) : (c, d, a);
                beside.Remove(key);
                beside[PolyMesh.EdgeKey(c, d)] = (one, other);
                Swap(PolyMesh.EdgeKey(d, b), other, one);
                Swap(PolyMesh.EdgeKey(c, a), one, other);
                foreach (var (p, q) in new[] { (a, c), (c, b), (b, d), (d, a) })
                    if (!line.Contains(PolyMesh.EdgeKey(p, q))) open.Push(PolyMesh.EdgeKey(p, q));
            }

            return true;

            void Swap(long key, int from, int to)
            {
                var (one, other) = beside[key];
                beside[key] = one == from ? (to, other) : other == from ? (one, to) : (one, other);
            }

            static long Side((int A, int B, int C) f, int k) => k == 0 ? PolyMesh.EdgeKey(f.A, f.B) : k == 1 ? PolyMesh.EdgeKey(f.B, f.C) : PolyMesh.EdgeKey(f.C, f.A);

            static int Third((int A, int B, int C) f, int a, int b) => f.A != a && f.A != b ? f.A : f.B != a && f.B != b ? f.B : f.C;

            // the least sine of the four angles the shared edge p–q makes with the two corners beside it
            static double Least(Vec2 p, Vec2 q, Vec2 r, Vec2 s)
            {
                static double Sine(Vec2 at, Vec2 to, Vec2 also)
                {
                    Vec2 x = to - at, y = also - at;
                    return Math.Abs(x.X * y.Y - x.Y * y.X) / Math.Max(1e-30, x.Length * y.Length);
                }

                double least = 1;
                foreach (var c in new[] { r, s }) least = Math.Min(least, Math.Min(Sine(p, q, c), Math.Min(Sine(q, p, c), Sine(c, p, q))));
                return least;
            }
        }

        /// <summary>The triangles that hang together, each lot a mesh of its own.</summary>
        private static List<MeshModel> Pieces(List<Vec3> at, List<(int A, int B, int C)> faces, Vec3 point)
        {
            var root = Enumerable.Range(0, at.Count).ToArray();
            int Root(int i)
            {
                while (root[i] != i) i = root[i] = root[root[i]];
                return i;
            }

            foreach (var (a, b, c) in faces)
            {
                root[Root(b)] = Root(a);
                root[Root(c)] = Root(a);
            }

            var made = new Dictionary<int, (MeshModel Mesh, Dictionary<int, int> Index)>();
            foreach (var (a, b, c) in faces)
            {
                if (!made.TryGetValue(Root(a), out var lot)) made[Root(a)] = lot = (new MeshModel(), new Dictionary<int, int>());
                foreach (int i in new[] { a, b, c })
                {
                    if (!lot.Index.TryGetValue(i, out int k))
                    {
                        lot.Index[i] = k = lot.Mesh.Vertices.Count;
                        lot.Mesh.Vertices.Add(at[i] + point);
                    }

                    lot.Mesh.Indices.Add(k);
                }
            }

            return made.Values.Select(m => m.Mesh).ToList();
        }
    }
}
