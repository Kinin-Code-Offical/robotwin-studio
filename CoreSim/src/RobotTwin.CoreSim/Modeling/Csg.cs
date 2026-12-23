using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Modeling
{
    public enum BooleanOp
    {
        /// <summary>A ∪ B</summary>
        Union,

        /// <summary>A − B</summary>
        Difference,

        /// <summary>A ∩ B</summary>
        Intersection
    }

    /// <summary>
    /// Constructive solid geometry on polygon meshes: the faces of two closed solids cut each other where they meet
    /// (<see cref="Solid"/>), an open surface is cut by the tree of its planes, and welding, T-junction repair and
    /// coplanar-face dissolving follow, so the result is a clean, watertight <see cref="PolyMesh"/>.
    /// Only the polygons near the other operand's bounding box take part in clipping,
    /// which keeps large meshes fast and untouched faces exact.
    /// </summary>
    public static partial class Csg
    {
        private readonly struct Plane
        {
            public Plane(Vec3 n, double w)
            {
                N = n;
                W = w;
            }

            public readonly Vec3 N;
            public readonly double W;
            public Plane Flipped => new Plane(-N, -W);
        }

        private sealed class Poly
        {
            public Poly(Vec3[] v, Plane p)
            {
                V = v;
                P = p;
                Vec3 lo = v[0], hi = v[0];
                for (int i = 1; i < v.Length; i++)
                {
                    lo = new Vec3(Math.Min(lo.X, v[i].X), Math.Min(lo.Y, v[i].Y), Math.Min(lo.Z, v[i].Z));
                    hi = new Vec3(Math.Max(hi.X, v[i].X), Math.Max(hi.Y, v[i].Y), Math.Max(hi.Z, v[i].Z));
                }

                C = (lo + hi) * 0.5;
                double far = 0;
                foreach (var q in v) far = Math.Max(far, (q - C).LengthSquared);
                R = Math.Sqrt(far) * (1 + 1e-12) + 1e-12 * (1 + C.Length);
            }

            private Poly(Vec3[] v, Plane p, Vec3 c, double r) => (V, P, C, R) = (v, p, c, r);

            public readonly Vec3[] V;
            public readonly Plane P;

            /// <summary>[kati-hiz] A ball round the polygon (the rounding of a distance to a plane in its radius): a plane that misses it misses the polygon.</summary>
            public readonly Vec3 C;
            public readonly double R;

            public Poly Flipped()
            {
                var r = (Vec3[])V.Clone();
                Array.Reverse(r);
                return new Poly(r, P.Flipped, C, R);
            }
        }

        /// <summary>Lists used again: a tree of n faces hands them on n times.</summary>
        private sealed class Spare
        {
            private readonly Stack<List<Poly>> _free = new Stack<List<Poly>>();

            public List<Poly> Take() => _free.Count > 0 ? _free.Pop() : new List<Poly>();

            public void Give(List<Poly> list)
            {
                list.Clear();
                _free.Push(list);
            }
        }

        private sealed class Node
        {
            public Plane Plane;
            public Node? Front, Back;
        }

        private const int Coplanar = 0, Front = 1, Back = 2, Spanning = 3;

        public static PolyMesh Union(PolyMesh a, PolyMesh b) => Apply(a, b, BooleanOp.Union);
        public static PolyMesh Difference(PolyMesh a, PolyMesh b) => Apply(a, b, BooleanOp.Difference);
        public static PolyMesh Intersection(PolyMesh a, PolyMesh b) => Apply(a, b, BooleanOp.Intersection);

        /// <summary>Applies the operation with each tool in turn (A − B − C …, A ∪ B ∪ C …).</summary>
        public static PolyMesh Apply(PolyMesh target, IEnumerable<PolyMesh> tools, BooleanOp op)
        {
            var result = target;
            if (op == BooleanOp.Intersection)
            {
                foreach (var t in tools) result = Apply(result, t, op);
                return result;
            }

            // [desen-tek] tools that do not reach each other are one tool: a plate's sixty-four holes are cut at once, not each from the whole plate
            var sets = new List<(PolyMesh Tool, List<Aabb> Boxes)>();
            foreach (var t in tools)
            {
                var box = t.Bounds;
                if (!t.IsEmpty && Whole(t))
                {
                    var room = box.Expanded(Math.Max(1e-5, 1e-3 * MaxExtent(box)));
                    int at = sets.FindIndex(s => s.Boxes.Count > 0 && !s.Boxes.Exists(b => b.Intersects(room)));
                    if (at >= 0)
                    {
                        sets[at].Tool.Append(t);
                        sets[at].Boxes.Add(room);
                        continue;
                    }

                    sets.Add((t.Clone(), new List<Aabb> { room }));
                    continue;
                }

                sets.Add((t, new List<Aabb>()));   // an open surface goes by itself
            }

            foreach (var (tool, _) in sets) result = Apply(result, tool, op);
            return result;
        }

        public static PolyMesh Apply(PolyMesh a, PolyMesh b, BooleanOp op)
        {
            var ba = a.Bounds;
            var bb = b.Bounds;
            double size = Math.Max(1e-9, Math.Max(MaxExtent(ba), MaxExtent(bb)));
            double eps = Math.Max(1e-8, size * 1e-7);
            double weldTol = Math.Max(1e-6, size * 1e-6);

            if (a.IsEmpty || b.IsEmpty || !ba.Expanded(weldTol).Intersects(bb))
            {
                // Disjoint operands: trivial results without any clipping.
                switch (op)
                {
                    case BooleanOp.Union:
                        var u = a.Clone();
                        u.Append(b);
                        return u;
                    case BooleanOp.Difference:
                        return a.Clone();
                    default:
                        return new PolyMesh();
                }
            }

            bool closed = Whole(a) && Whole(b);
            var mesh = ToMesh(Clipped(0, eps, b), weldTol);
            if (!closed || Whole(mesh)) return mesh;

            // [api-cad] Two closed solids have to leave one. Where they did not, a sliver about as thin as the weld was closed on one side only
            // (a thread's crest running out of a face at a grazing angle): welded finer or coarser, or cut in another order, it is whole. The
            // last resort moves the tool by a few millionths of the part's size.
            // [kati-kayik] What came open says little of the volume (what it lacks counts by how far away it lies), so another whole one is
            // as good a witness; and what is thinner than the weld all over is nothing.
            double volume = mesh.Volume(), whole = Math.Abs(a.Volume()), part = Math.Abs(b.Volume()), room = size * size * weldTol;
            double least = op == BooleanOp.Union ? Math.Max(whole, part) : op == BooleanOp.Difference ? Math.Max(0, whole - part) : 0;
            double most = op == BooleanOp.Union ? whole + part : op == BooleanOp.Difference ? whole : Math.Min(whole, part);
            PolyMesh? other = null;
            double others = 0;
            foreach (var (order, fine, move) in new[] { (0, 1.0, 0.0), (0, 0.1, 0), (1, 1, 0), (1, 0.1, 0), (2, 1, 0), (0, 1, 1), (0, 1, -2), (1, 1, 3), (0, 1, 10), (1, 1, -20), (0, 1, 40), (1, 1, -60) })
            {
                var tool = move == 0 ? b : b.Clone().Translate(new Vec3(0.61, -0.47, 0.64) * (1e-6 * size * move));
                var pieces = Clipped(order, eps * fine, tool);
                foreach (double weld in new[] { 1, 0.3, 3, 0.1, 10 })
                {
                    if (order == 0 && fine == 1 && move == 0 && weld == 1) continue;   // that was the first
                    var again = ToMesh(pieces, weldTol * weld);
                    bool nothing = again.Faces.Count == 0;
                    if (!nothing && !Whole(again)) continue;
                    double v = nothing ? 0 : again.Volume(), near = Math.Max(1e-5 * Math.Max(Math.Abs(volume), v), room);
                    if (v < least - near || v > most + near) continue;
                    if (Math.Abs(v - volume) <= near || other != null && Math.Abs(v - others) <= near) return again;
                    if (other == null) (other, others) = (again, v);
                }
            }

            return other ?? mesh;

            List<Poly> Clipped(int order, double eps, PolyMesh b)
            {
                var polysA = ToPolys(a, eps);
                var polysB = ToPolys(b, eps);
                var boxA = ba.Expanded(weldTol * 10);
                var boxB = bb.Expanded(weldTol * 10);
                Split(polysA, boxB, out var nearA, out var farA);
                Split(polysB, boxA, out var nearB, out var farB);

                var result = new List<Poly>();
                if (closed)
                {
                    if (op != BooleanOp.Intersection) result.AddRange(farA);
                    if (op == BooleanOp.Union) result.AddRange(farB);
                    var side = op == BooleanOp.Intersection ? Place.Inside : Place.Outside;
                    var on = op == BooleanOp.Difference ? Place.OnOpposite : Place.OnSame;
                    result.AddRange(new Solid(polysB, eps, order).Keep(nearA, at => at == side || at == on));
                    // where the faces of both lie together, one is enough: A's
                    var inner = new Solid(polysA, eps, order).Keep(nearB, at => at == (op == BooleanOp.Union ? Place.Outside : Place.Inside));
                    result.AddRange(op == BooleanOp.Difference ? Flip(inner) : inner);
                    return result;
                }

                // a surface with holes in it has no inside a line could find: its planes close them as they run on
                var treeA = Build(polysA, eps, order);
                var treeB = Build(polysB, eps, order);
                switch (op)
                {
                    case BooleanOp.Union:
                    {
                        result.AddRange(farA);
                        result.AddRange(farB);
                        result.AddRange(Clip(treeB, nearA, false, eps));
                        var bOut = Clip(treeA, nearB, false, eps);
                        // Drop B faces coplanar with (and facing the same way as) A faces.
                        result.AddRange(Flip(Clip(treeA, Flip(bOut), false, eps)));
                        break;
                    }

                    case BooleanOp.Difference:
                    {
                        result.AddRange(farA);
                        result.AddRange(Flip(Clip(treeB, Flip(nearA), false, eps)));
                        var bIn = Clip(treeA, nearB, true, eps);
                        result.AddRange(Clip(treeA, Flip(bIn), true, eps));
                        break;
                    }

                    default:
                    {
                        var bIn = Clip(treeA, nearB, true, eps);
                        result.AddRange(Flip(Clip(treeB, Flip(nearA), true, eps)));
                        result.AddRange(Flip(Clip(treeA, Flip(bIn), true, eps)));
                        break;
                    }
                }

                return result;
            }
        }

        /// <summary>Every edge between two faces, one each way: a closed solid.</summary>
        private static bool Whole(PolyMesh m)
        {
            var edges = new Dictionary<long, int>();
            foreach (var f in m.Faces)
                for (int i = 0; i < f.Length; i++)
                {
                    int u = f[i], v = f[(i + 1) % f.Length];
                    long key = PolyMesh.EdgeKey(u, v);
                    // one way counts 1, the other 16: a whole edge is 17
                    edges[key] = (edges.TryGetValue(key, out int n) ? n : 0) + (u < v ? 1 : 16);
                }

            foreach (int n in edges.Values)
                if (n != 17) return false;
            return edges.Count > 0 && m.IsClosed;   // and no two of its vertices in one place
        }

        private static double MaxExtent(Aabb b) => b.IsEmpty ? 0 : Math.Max(b.Size.X, Math.Max(b.Size.Y, b.Size.Z));

        private static List<Poly> Flip(List<Poly> polys)
        {
            var r = new List<Poly>(polys.Count);
            foreach (var p in polys) r.Add(p.Flipped());
            return r;
        }

        private static void Split(List<Poly> polys, Aabb box, out List<Poly> near, out List<Poly> far)
        {
            near = new List<Poly>();
            far = new List<Poly>();
            foreach (var p in polys)
            {
                var b = Aabb.FromPoints(p.V);
                if (b.Intersects(box)) near.Add(p);
                else far.Add(p);
            }
        }

        private static List<Poly> ToPolys(PolyMesh m, double eps)
        {
            var list = new List<Poly>(m.Faces.Count);
            for (int fi = 0; fi < m.Faces.Count; fi++)
            {
                var f = m.Faces[fi];
                if (f.Length < 3) continue;
                var pts = new Vec3[f.Length];
                for (int i = 0; i < f.Length; i++) pts[i] = m.Vertices[f[i]];
                var n = PolyMesh.NewellNormal(pts);
                if (n.Length < eps * eps) continue;
                if (IsConvexPlanar(pts, n.Normalized(), eps))
                {
                    var nn = n.Normalized();
                    list.Add(new Poly(pts, new Plane(nn, nn.Dot(Centroid(pts)))));
                    continue;
                }

                // Concave or non-planar faces: use triangles (each exactly planar).
                var tri = Triangulator.TriangulatePolygon(pts, n);
                for (int t = 0; t + 2 < tri.Count; t += 3)
                {
                    var tp = new[] { pts[tri[t]], pts[tri[t + 1]], pts[tri[t + 2]] };
                    var tn = (tp[1] - tp[0]).Cross(tp[2] - tp[0]);
                    if (tn.Length < eps * eps) continue;
                    tn = tn.Normalized();
                    list.Add(new Poly(tp, new Plane(tn, tn.Dot(tp[0]))));
                }
            }

            return list;
        }

        private static Vec3 Centroid(Vec3[] pts)
        {
            var c = Vec3.Zero;
            foreach (var p in pts) c += p;
            return c / pts.Length;
        }

        private static bool IsConvexPlanar(Vec3[] pts, Vec3 n, double eps)
        {
            double w = n.Dot(pts[0]);
            foreach (var p in pts)
            {
                if (Math.Abs(n.Dot(p) - w) > eps * 0.25) return false;
            }

            for (int i = 0; i < pts.Length; i++)
            {
                var a = pts[(i - 1 + pts.Length) % pts.Length];
                var b = pts[i];
                var c = pts[(i + 1) % pts.Length];
                Vec3 come = b - a, go = c - b;
                // how far the corner stands inwards, a length like eps: the cross product is an area, and small faces with a notch passed by it
                if (come.Cross(go).Dot(n) < -eps * Math.Sqrt(Math.Max(come.LengthSquared, go.LengthSquared))) return false;
            }

            return true;
        }

        // ------------------------------------------------------------------ BSP

        private static Node? Build(List<Poly> polys, double eps, int order)
        {
            if (polys.Count == 0) return null;
            var root = new Node();
            var stack = new Stack<(Node Node, List<Poly> Polys)>();
            stack.Push((root, polys));
            var spare = new Spare();
            while (stack.Count > 0)
            {
                var (node, list) = stack.Pop();
                int splitter = ChooseSplitter(list, eps, order);
                node.Plane = list[splitter].P;
                List<Poly> front = spare.Take(), back = spare.Take(), coplanar = spare.Take();
                // The splitter always stays in this node, so every level consumes a polygon (termination).
                for (int i = 0; i < list.Count; i++)
                {
                    if (i == splitter) continue;
                    SplitPoly(node.Plane, list[i], coplanar, coplanar, front, back, eps);
                }
                if (front.Count > 0)
                {
                    node.Front = new Node();
                    stack.Push((node.Front, front));
                }
                else spare.Give(front);

                if (back.Count > 0)
                {
                    node.Back = new Node();
                    stack.Push((node.Back, back));
                }
                else spare.Give(back);

                spare.Give(coplanar);
                if (!ReferenceEquals(list, polys)) spare.Give(list);
            }

            return root;
        }

        /// <summary>Picks, among a few candidates, the plane that splits the fewest polygons; <paramref name="order"/> other than 0 looks at other ones.</summary>
        private static int ChooseSplitter(List<Poly> list, double eps, int order)
        {
            if (list.Count <= 3) return order % list.Count;
            int candidates = Math.Min(5, list.Count);
            int best = 0;
            int bestScore = int.MaxValue;
            int sample = Math.Min(list.Count, 64);
            for (int c = 0; c < candidates; c++)
            {
                int idx = (c * list.Count / candidates + order * 7919) % list.Count;
                var plane = list[idx].P;
                int splits = 0, front = 0, back = 0;
                for (int s = 0; s < sample; s++)
                {
                    var p = list[s * list.Count / sample];
                    double away = plane.N.Dot(p.C) - plane.W;
                    if (away > p.R + eps)
                    {
                        front++;
                        continue;
                    }

                    if (away < -p.R - eps)
                    {
                        back++;
                        continue;
                    }

                    int type = 0;
                    foreach (var v in p.V)
                    {
                        double t = plane.N.Dot(v) - plane.W;
                        type |= t < -eps ? Back : t > eps ? Front : Coplanar;
                    }

                    if (type == Spanning) splits++;
                    else if (type == Front) front++;
                    else if (type == Back) back++;
                }

                int score = splits * 8 + Math.Abs(front - back);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = idx;
                }
            }

            return best;
        }

        /// <summary>
        /// Splits a polygon by a plane. Coplanar polygons go to coplanarFront/coplanarBack by
        /// orientation (or to front/back when those lists are null).
        /// </summary>
        private static void SplitPoly(Plane plane, Poly poly, List<Poly>? coFront, List<Poly>? coBack, List<Poly> front, List<Poly> back, double eps)
        {
            // most polygons lie wholly to one side: seen from the ball round them, the corners are not asked
            double away = plane.N.Dot(poly.C) - plane.W;
            if (away > poly.R + eps)
            {
                front.Add(poly);
                return;
            }

            if (away < -poly.R - eps)
            {
                back.Add(poly);
                return;
            }

            int n = poly.V.Length;
            int polyType = 0;
            Span<int> types = n <= 64 ? stackalloc int[n] : new int[n];
            for (int i = 0; i < n; i++)
            {
                double t = plane.N.Dot(poly.V[i]) - plane.W;
                int type = t < -eps ? Back : t > eps ? Front : Coplanar;
                polyType |= type;
                types[i] = type;
            }

            switch (polyType)
            {
                case Coplanar:
                    if (plane.N.Dot(poly.P.N) > 0) (coFront ?? front).Add(poly);
                    else (coBack ?? back).Add(poly);
                    break;
                case Front:
                    front.Add(poly);
                    break;
                case Back:
                    back.Add(poly);
                    break;
                default:
                {
                    var f = new List<Vec3>(n + 1);
                    var b = new List<Vec3>(n + 1);
                    for (int i = 0; i < n; i++)
                    {
                        int j = (i + 1) % n;
                        int ti = types[i], tj = types[j];
                        var vi = poly.V[i];
                        var vj = poly.V[j];
                        if (ti != Back) f.Add(vi);
                        if (ti != Front) b.Add(vi);
                        if ((ti | tj) == Spanning)
                        {
                            // Interpolate from the lexicographically smaller end so both faces
                            // sharing this edge compute bit-identical points.
                            Vec3 p0 = vi, p1 = vj;
                            if (Less(vj, vi)) (p0, p1) = (vj, vi);
                            double t = (plane.W - plane.N.Dot(p0)) / plane.N.Dot(p1 - p0);
                            var v = p0 + (p1 - p0) * t;
                            f.Add(v);
                            b.Add(v);
                        }
                    }

                    if (f.Count >= 3) front.Add(new Poly(f.ToArray(), poly.P));
                    if (b.Count >= 3) back.Add(new Poly(b.ToArray(), poly.P));
                    break;
                }
            }
        }

        private static bool Less(Vec3 a, Vec3 b) => a.X != b.X ? a.X < b.X : a.Y != b.Y ? a.Y < b.Y : a.Z < b.Z;

        /// <summary>
        /// Removes the parts of <paramref name="polys"/> inside the solid of the tree
        /// (inside its complement when <paramref name="inverted"/>).
        /// </summary>
        private static List<Poly> Clip(Node? root, List<Poly> polys, bool inverted, double eps)
        {
            var result = new List<Poly>();
            if (root == null)
            {
                // Empty solid: everything is outside (inverted: everything is inside the complement).
                if (!inverted) result.AddRange(polys);
                return result;
            }

            var stack = new Stack<(Node Node, List<Poly> Polys)>();
            stack.Push((root, polys));
            var spare = new Spare();
            while (stack.Count > 0)
            {
                var (node, list) = stack.Pop();
                var plane = inverted ? node.Plane.Flipped : node.Plane;
                var frontChild = inverted ? node.Back : node.Front;
                var backChild = inverted ? node.Front : node.Back;
                List<Poly> front = spare.Take(), back = spare.Take();
                foreach (var p in list) SplitPoly(plane, p, front, back, front, back, eps);
                if (front.Count > 0 && frontChild != null) stack.Push((frontChild, front));
                else
                {
                    result.AddRange(front);
                    spare.Give(front);
                }

                if (back.Count > 0 && backChild != null) stack.Push((backChild, back));
                else spare.Give(back);
                if (!ReferenceEquals(list, polys)) spare.Give(list);
            }

            return result;
        }

        // ------------------------------------------------------------------ result

        private static PolyMesh ToMesh(List<Poly> polys, double tol)
        {
            var m = new PolyMesh();
            foreach (var p in polys)
            {
                int[] f = new int[p.V.Length];
                for (int i = 0; i < f.Length; i++) f[i] = m.AddVertex(p.V[i]);
                m.Faces.Add(f);
            }

            Cleanup(m, tol);
            return m;
        }

        /// <summary>Weld, T-junction repair, coplanar dissolve and collinear-vertex removal.</summary>
        public static void Cleanup(PolyMesh m, double tol)
        {
            m.Weld(tol);
            m.RemoveDegenerateFaces(tol * tol);
            for (int pass = 0; pass < 3; pass++)
            {
                if (m.FixTJunctions(tol) == 0) break;
            }

            m.Unfold();
            m.DissolveCoplanar(1e-3, tol * 10);
            m.RemoveCollinearVertices(tol);
            m.RemoveDegenerateFaces(tol * tol);
        }
    }
}
