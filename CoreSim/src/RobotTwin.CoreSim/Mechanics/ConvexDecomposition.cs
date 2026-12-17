using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// Splits a concave solid into convex pieces for collision, so that a tray, a cup, a tube or a U bracket
    /// can hold or surround other bodies the way the real part does (a single convex hull would fill the
    /// hollow). The solid is cut with planes into closed pieces (<see cref="MeshCut.Slice"/>), greedily:
    /// the piece whose hull overshoots it most is split by the plane that removes the most hull volume.
    /// Candidate planes are the axis planes through its vertex coordinates (walls and steps of CAD parts)
    /// and planes through its deepest notch (the inside of a bend or a bore). Splitting stops once every
    /// piece's hull exceeds the piece by less than <c>tolerance</c> of the whole solid's volume. Its round holes are taken out first
    /// and stay open (Mechanics/ConvexDecomposition.Holes.cs).
    /// </summary>
    public static partial class ConvexDecomposition
    {
        /// <summary>Hull volume allowed in excess of the solid, as a fraction of the solid's volume.</summary>
        public const double DefaultTolerance = 0.03;

        public const int DefaultMaxPieces = 24;

        private const int AxisCandidates = 12;

        private static readonly Dictionary<long, List<List<Vec3>>> Cache = new Dictionary<long, List<List<Vec3>>>();
        private static readonly object CacheLock = new object();

        /// <summary>
        /// Convex pieces of <paramref name="mesh"/> as point sets in the mesh frame. One set (all vertices)
        /// when the mesh is convex enough, open (not watertight) or cannot be cut cleanly.
        /// </summary>
        public static List<List<Vec3>> Decompose(MeshModel mesh, double tolerance = DefaultTolerance, int maxPieces = DefaultMaxPieces)
        {
            long key = Hash(mesh, tolerance, maxPieces);
            lock (CacheLock)
            {
                if (Cache.TryGetValue(key, out var cached)) return cached.Select(p => new List<Vec3>(p)).ToList();
            }

            string? path = DiskPath(mesh, tolerance, maxPieces);   // [kapali-ag] Mechanics/ConvexDecomposition.Disk.cs
            var result = ReadDisk(path);
            if (result == null)
            {
                result = Compute(mesh, tolerance, maxPieces);
                if (result.Count > 1) WriteDisk(path, result);   // what was cut (a solid left whole is told so at once)
            }

            lock (CacheLock)
            {
                if (Cache.Count > 256) Cache.Clear();
                Cache[key] = result.Select(p => new List<Vec3>(p)).ToList();
            }

            return result;
        }

        private sealed class Piece
        {
            public PolyMesh Mesh = null!;
            public double Volume;
            public double HullVolume;
            public bool Final;
            public double Excess => HullVolume - Volume;
        }

        private static List<List<Vec3>> Compute(MeshModel mesh, double tolerance, int maxPieces)
        {
            var whole = new List<List<Vec3>> { new List<Vec3>(mesh.Vertices) };
            if (maxPieces < 2 || mesh.Vertices.Count < 8) return whole;
            if (Prism(mesh) is { Count: > 1 } prism) return prism;   // [dr-evolvent] an extruded outline: exactly
            PolyMesh poly;
            try
            {
                poly = PolyMesh.FromMeshModel(mesh, 1.0, 1e-9 * Math.Max(1e-6, mesh.Bounds.Size.Length));
            }
            catch (ArgumentException)
            {
                return whole;
            }

            if (!Watertight(poly)) return whole;
            double volume = poly.Volume();
            if (volume <= 0) return whole;
            double hull = HullVolume(poly.Vertices);
            double allowed = tolerance * volume;
            var pieces = new List<Piece> { new Piece { Mesh = poly, Volume = volume, HullVolume = hull } };
            if (OpenHoles(mesh, pieces)) maxPieces += pieces.Count - 1;   // [carpisma-denetim] the holes first: a tolerance of the volume closes them
            else if (hull - volume <= allowed) return whole;

            while (pieces.Count < maxPieces)
            {
                Piece? worst = null;
                foreach (var p in pieces)
                {
                    if (!p.Final && p.Excess > allowed && (worst == null || p.Excess > worst.Excess)) worst = p;
                }

                if (worst == null) break;
                var split = BestSplit(worst, volume);
                if (split == null)
                {
                    worst.Final = true;
                    continue;
                }

                pieces.Remove(worst);
                pieces.AddRange(split);
            }

            return pieces.Count < 2 ? whole : pieces.Select(p => new List<Vec3>(p.Mesh.Vertices)).ToList();
        }

        /// <summary>[dr-evolvent] Most convex pieces of an extruded outline (a gear of a hundred teeth and its spaces).</summary>
        public const int MaxPrismPieces = 512;

        /// <summary>
        /// [dr-evolvent] A solid that is an outline extruded straight (a gear, a sprocket, a cam, a bracket cut from a
        /// plate: every face along one axis or across it, its points on two planes) is cut into convex prisms exactly: its
        /// top face's triangles in the plane are merged two by two while the union stays convex (Hertel and Mehlhorn), and
        /// each convex polygon stands between the two planes. Nothing of the hollow is filled: a gear's tooth spaces stay
        /// open, where planes cut greedily to a volume tolerance (and 24 pieces) closed them and the teeth met as discs.
        /// Null when the solid is not such a prism.
        /// </summary>
        internal static List<List<Vec3>>? Prism(MeshModel mesh)
        {
            var v = mesh.Vertices;
            var ix = mesh.Indices;
            int tris = ix.Count / 3;
            if (tris < 4) return null;
            double size = Math.Max(1e-12, mesh.Bounds.Size.Length);

            // the axis: of the directions the faces' area gathers in most (a top and a bottom share one, however finely they are
            // cut into triangles; a gear's flank faces each have their own), the one every face lies along or across
            var normals = new Vec3[tris];
            var areas = new double[tris];
            for (int t = 0; t < tris; t++)
            {
                var n = (v[ix[3 * t + 1]] - v[ix[3 * t]]).Cross(v[ix[3 * t + 2]] - v[ix[3 * t]]);
                double a = n.Length;
                areas[t] = a / 2;
                normals[t] = a > 0 ? n / a : default;
            }

            var gathered = new Dictionary<(long, long, long), (double Area, int Face)>();
            for (int t = 0; t < tris; t++)
            {
                if (!(areas[t] > 0)) continue;
                var n = normals[t];
                // one key for both senses: the first component that is not nought made positive
                if (n.X < -1e-9 || Math.Abs(n.X) <= 1e-9 && (n.Y < -1e-9 || Math.Abs(n.Y) <= 1e-9 && n.Z < 0)) n = -n;
                var key = ((long)Math.Round(n.X * 1e5), (long)Math.Round(n.Y * 1e5), (long)Math.Round(n.Z * 1e5));
                gathered[key] = gathered.TryGetValue(key, out var g) ? (g.Area + areas[t], g.Face) : (areas[t], t);
            }

            Vec3 axis = default;
            bool found = false;
            foreach (var group in gathered.Values.OrderByDescending(g => g.Area).Take(6))
            {
                var candidate = normals[group.Face];
                bool straight = true;
                for (int t = 0; t < tris && straight; t++)
                {
                    if (areas[t] < 1e-14 * size * size) continue;
                    double d = Math.Abs(normals[t].Dot(candidate));
                    if (d < 1 - 1e-6 && d > 1e-6) straight = false;   // a face neither across nor along
                }

                if (!straight) continue;
                // along it the solid must have faces (its top and bottom), not only sides
                bool capped = false;
                for (int t = 0; t < tris && !capped; t++)
                    if (areas[t] >= 1e-14 * size * size && Math.Abs(normals[t].Dot(candidate)) > 1 - 1e-6 && normals[t].Dot(candidate) > 0) capped = true;
                if (!capped) continue;
                axis = candidate;
                found = true;
                break;
            }

            if (!found) return null;

            // its points on two planes
            double lo = double.MaxValue, hi = double.MinValue, eps = 1e-7 * size;
            foreach (var q in v)
            {
                double z = q.Dot(axis);
                lo = Math.Min(lo, z);
                hi = Math.Max(hi, z);
            }

            if (hi - lo < 1e-6 * size) return null;
            foreach (var q in v)
            {
                double z = q.Dot(axis);
                if (Math.Abs(z - lo) > eps && Math.Abs(z - hi) > eps) return null;
            }

            // the top face's triangles in its plane, their corners shared by position
            var u = (Math.Abs(axis.X) < 0.9 ? new Vec3(1, 0, 0) : new Vec3(0, 1, 0)).Cross(axis).Normalized();
            var w = axis.Cross(u);
            var points = new List<(double X, double Y)>();
            var index = new Dictionary<(long, long), int>();
            int Corner(Vec3 q)
            {
                double x = q.Dot(u), y = q.Dot(w);
                var key = ((long)Math.Round(x / eps), (long)Math.Round(y / eps));
                if (index.TryGetValue(key, out int at)) return at;
                index[key] = points.Count;
                points.Add((x, y));
                return points.Count - 1;
            }

            var polys = new List<List<int>?>();
            for (int t = 0; t < tris; t++)
            {
                if (areas[t] < 1e-14 * size * size) continue;
                var a = v[ix[3 * t]];
                var b = v[ix[3 * t + 1]];
                var c = v[ix[3 * t + 2]];
                if (Math.Abs(a.Dot(axis) - hi) > eps || Math.Abs(b.Dot(axis) - hi) > eps || Math.Abs(c.Dot(axis) - hi) > eps) continue;
                var tri = new List<int> { Corner(a), Corner(b), Corner(c) };
                if (tri[0] == tri[1] || tri[1] == tri[2] || tri[0] == tri[2]) continue;
                if (Cross(points, tri[0], tri[1], tri[2]) < 0) tri.Reverse();   // counter-clockwise about the axis
                polys.Add(tri);
            }

            if (polys.Count < 2) return null;

            // Hertel–Mehlhorn: across each inner edge, the two polygons become one while the union stays convex
            var edges = new Dictionary<(int, int), int>();   // directed edge → its polygon
            for (int k = 0; k < polys.Count; k++)
            {
                var poly = polys[k]!;
                for (int e = 0; e < poly.Count; e++) edges[(poly[e], poly[(e + 1) % poly.Count])] = k;
            }

            var inner = edges.Keys.Where(e => e.Item1 < e.Item2 && edges.ContainsKey((e.Item2, e.Item1)))
                .OrderByDescending(e => Length(points, e.Item1, e.Item2)).ToList();
            var owner = Enumerable.Range(0, polys.Count).ToArray();
            int Owner(int k)
            {
                while (owner[k] != k) k = owner[k] = owner[owner[k]];
                return k;
            }

            foreach (var (a, b) in inner)
            {
                int pa = Owner(edges[(a, b)]), pb = Owner(edges[(b, a)]);
                if (pa == pb) continue;
                var merged = Merge(polys[pa]!, polys[pb]!, a, b);
                if (merged == null || !Convex(points, merged)) continue;
                polys[pa] = merged;
                polys[pb] = null;
                owner[pb] = pa;
            }

            var pieces = new List<List<Vec3>>();
            foreach (var poly in polys)
            {
                if (poly == null) continue;
                var piece = new List<Vec3>(2 * poly.Count);
                foreach (int k in poly)
                {
                    var flat = u * points[k].X + w * points[k].Y;
                    piece.Add(flat + axis * lo);
                    piece.Add(flat + axis * hi);
                }

                pieces.Add(piece);
            }

            return pieces.Count <= MaxPrismPieces ? pieces : null;
        }

        private static double Cross(List<(double X, double Y)> p, int a, int b, int c) =>
            (p[b].X - p[a].X) * (p[c].Y - p[a].Y) - (p[b].Y - p[a].Y) * (p[c].X - p[a].X);

        private static double Length(List<(double X, double Y)> p, int a, int b) =>
            Math.Sqrt((p[b].X - p[a].X) * (p[b].X - p[a].X) + (p[b].Y - p[a].Y) * (p[b].Y - p[a].Y));

        /// <summary>Two counter-clockwise polygons sharing the edge a→b (in the first) and b→a (in the second) as one.</summary>
        private static List<int>? Merge(List<int> first, List<int> second, int a, int b)
        {
            int i = first.IndexOf(b), j = second.IndexOf(a);
            if (i < 0 || j < 0) return null;
            var merged = new List<int>(first.Count + second.Count - 2);
            // the first from b round to a, then the second from a's next round to the vertex before b
            for (int k = 0; k < first.Count; k++) merged.Add(first[(i + k) % first.Count]);
            for (int k = 1; k < second.Count - 1; k++) merged.Add(second[(j + k) % second.Count]);
            return merged;
        }

        /// <summary>Whether a counter-clockwise polygon turns left (or goes straight) at every corner.</summary>
        private static bool Convex(List<(double X, double Y)> p, List<int> poly)
        {
            int n = poly.Count;
            double scale = 0;
            for (int k = 0; k < n; k++) scale = Math.Max(scale, Length(p, poly[k], poly[(k + 1) % n]));
            for (int k = 0; k < n; k++)
                if (Cross(p, poly[k], poly[(k + 1) % n], poly[(k + 2) % n]) < -1e-12 * scale * scale) return false;
            return true;
        }

        /// <summary>
        /// The cut that leaves the least hull volume (the pieces on each side split into their separate parts:
        /// a plane through a U leaves two arms, never one piece whose hull bridges the gap). A cut along the plane
        /// of a face at an inside corner wins a near tie, and goes ahead even when no cut shaves off hull yet
        /// (a tray's floor and walls only lose hull volume once all of them are apart).
        /// </summary>
        private static List<Piece>? BestSplit(Piece piece, double total)
        {
            double size = Math.Max(1e-9, piece.Mesh.Bounds.Size.Length);
            var reflex = ReflexPlanes(piece.Mesh, size);
            // A part with a few flat inside faces (a tray, a bracket, a box with a pocket) is taken apart exactly
            // along those faces; curved insides (a bore, a bend) have many and are searched for the best plane.
            if (reflex.Count > 0 && reflex.Count <= MaxStructural)
            {
                var exact = Evaluate(piece, total, reflex.Select(r => (r.Point, r.Normal, true)), double.MaxValue, out _);
                if (exact != null) return exact;
            }

            var candidates = Candidates(piece.Mesh).Concat(reflex.Take(AxisCandidates).Select(r => (r.Point, r.Normal, true)));
            var best = Evaluate(piece, total, candidates, piece.HullVolume * (1 - 1e-3) - 1e-4 * total, out var structural);
            return best ?? structural;
        }

        private const int MaxStructural = 8;

        /// <summary>
        /// Tries the planes; returns the parts of the cut with the least hull volume below <paramref name="limit"/>
        /// (null if none), and in <paramref name="structural"/> the best cut along an inside face whatever its score.
        /// </summary>
        private static List<Piece>? Evaluate(Piece piece, double total, IEnumerable<(Vec3 Point, Vec3 Normal, bool Structural)> planes, double limit, out List<Piece>? structural)
        {
            List<Piece>? best = null;
            structural = null;
            double bestScore = limit;
            double structuralScore = double.MaxValue;
            // [kapali-ag] each plane's cut on its own, side by side; chosen in the planes' order as before (the same pieces on any
            // number of cores)
            var list = planes.ToList();
            var cuts = new List<Piece>?[list.Count];
            if (list.Count > 1) System.Threading.Tasks.Parallel.For(0, list.Count, i => cuts[i] = Cut(piece, total, list[i].Point, list[i].Normal));
            else if (list.Count == 1) cuts[0] = Cut(piece, total, list[0].Point, list[0].Normal);
            for (int i = 0; i < list.Count; i++)
            {
                var parts = cuts[i];
                if (parts == null) continue;
                bool isStructural = list[i].Structural;
                double score = parts.Sum(x => x.HullVolume);
                if (isStructural && score < structuralScore)
                {
                    structuralScore = score;
                    structural = parts;
                }

                if (score >= bestScore) continue;
                bestScore = score;
                best = parts;
            }

            if (structural != null && best != null && structuralScore <= bestScore + 0.01 * piece.HullVolume) return structural;
            return best;
        }

        /// <summary>[kapali-ag] The parts a plane cuts a piece into (each a solid of its own), or null where it does not cut it cleanly in two.</summary>
        private static List<Piece>? Cut(Piece piece, double total, Vec3 point, Vec3 normal)
        {
            PolyMesh a, b;
            try
            {
                (a, b) = MeshCut.Slice(piece.Mesh, point, normal);
            }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException || e is IndexOutOfRangeException)
            {
                return null;
            }

            if (a.IsEmpty || b.IsEmpty || !Watertight(a) || !Watertight(b)) return null;
            double va = a.Volume(), vb = b.Volume();
            if (va <= 1e-6 * total || vb <= 1e-6 * total || Math.Abs(va + vb - piece.Volume) > 1e-6 * total + 1e-9 * piece.Volume) return null;
            var parts = Parts(a).Concat(Parts(b)).Where(x => x.Volume > 1e-7 * total).ToList();
            return parts.Count < 2 ? null : parts;
        }

        /// <summary>The separate solids of a mesh (vertex-connected face groups), each with its volume and hull.</summary>
        private static IEnumerable<Piece> Parts(PolyMesh m)
        {
            var parent = Enumerable.Range(0, m.Vertices.Count).ToArray();
            int Find(int x)
            {
                while (parent[x] != x) x = parent[x] = parent[parent[x]];
                return x;
            }

            foreach (var f in m.Faces)
            {
                for (int k = 1; k < f.Length; k++)
                {
                    int ra = Find(f[0]), rb = Find(f[k]);
                    if (ra != rb) parent[ra] = rb;
                }
            }

            var groups = new Dictionary<int, List<int[]>>();
            foreach (var f in m.Faces)
            {
                int r = Find(f[0]);
                if (!groups.TryGetValue(r, out var l)) groups[r] = l = new List<int[]>();
                l.Add(f);
            }

            if (groups.Count == 1)
            {
                yield return new Piece { Mesh = m, Volume = m.Volume(), HullVolume = HullVolume(m.Vertices) };
                yield break;
            }

            foreach (var g in groups.Values)
            {
                var sub = new PolyMesh();
                var map = new Dictionary<int, int>();
                foreach (var f in g)
                {
                    var nf = new int[f.Length];
                    for (int k = 0; k < f.Length; k++)
                    {
                        if (!map.TryGetValue(f[k], out int nv)) map[f[k]] = nv = sub.AddVertex(m.Vertices[f[k]]);
                        nf[k] = nv;
                    }

                    sub.Faces.Add(nf);
                }

                yield return new Piece { Mesh = sub, Volume = sub.Volume(), HullVolume = HullVolume(sub.Vertices) };
            }
        }

        private static IEnumerable<(Vec3 Point, Vec3 Normal, bool Structural)> Candidates(PolyMesh m)
        {
            var bounds = m.Bounds;
            double size = Math.Max(1e-9, bounds.Size.Length);
            for (int axis = 0; axis < 3; axis++)
            {
                var n = axis == 0 ? Vec3.UnitX : axis == 1 ? Vec3.UnitY : Vec3.UnitZ;
                double lo = Coord(bounds.Min, axis), hi = Coord(bounds.Max, axis);
                double tol = 1e-6 * size;
                var coords = m.Vertices.Select(v => Coord(v, axis)).Where(c => c > lo + tol && c < hi - tol).OrderBy(c => c).ToList();
                var distinct = new List<double>();
                foreach (double c in coords)
                {
                    if (distinct.Count == 0 || c - distinct[distinct.Count - 1] > tol) distinct.Add(c);
                }

                if (distinct.Count > AxisCandidates)
                {
                    var thin = new List<double>(AxisCandidates);
                    for (int k = 0; k < AxisCandidates; k++) thin.Add(distinct[(int)((k + 0.5) * distinct.Count / AxisCandidates)]);
                    distinct = thin;
                }

                foreach (double c in distinct) yield return (WithCoord(bounds.Center, axis, c), n, false);
            }

            // planes through the deepest notch: the inside of a bend, the wall of a bore
            var hull = ConvexHull.Compute(m.Vertices);
            if (hull.IsDegenerate) yield break;
            Vec3 notch = default;
            double deepest = 0;
            foreach (var v in m.Vertices)
            {
                double d = hull.SignedDistance(v);
                if (d < deepest)
                {
                    deepest = d;
                    notch = v;
                }
            }

            if (deepest > -1e-6 * size) yield break;
            var centroid = Vec3.Zero;
            foreach (var v in hull.Vertices) centroid += v;
            centroid /= hull.Vertices.Count;
            var toNotch = notch - centroid;
            for (int axis = 0; axis < 3; axis++)
            {
                var e = axis == 0 ? Vec3.UnitX : axis == 1 ? Vec3.UnitY : Vec3.UnitZ;
                yield return (notch, e, false);
                var radial = toNotch.Cross(e);
                if (radial.Length > 1e-9 * size) yield return (notch, radial.Normalized(), false);
            }
        }

        /// <summary>
        /// Planes of the faces at reflex (inside) edges, where the surface folds inward: cutting along them is
        /// how a polyhedron is taken apart into convex pieces. Largest faces first, duplicates merged.
        /// </summary>
        private static List<(Vec3 Point, Vec3 Normal)> ReflexPlanes(PolyMesh m, double size)
        {
            var faceOf = new Dictionary<long, int>();
            for (int f = 0; f < m.Faces.Count; f++)
            {
                var loop = m.Faces[f];
                for (int k = 0; k < loop.Length; k++) faceOf[PairKeys.Way(loop[k], loop[(k + 1) % loop.Length])] = f;
            }

            var normals = new Vec3[m.Faces.Count];
            var centres = new Vec3[m.Faces.Count];
            for (int f = 0; f < m.Faces.Count; f++)
            {
                normals[f] = m.FaceNormal(f);
                centres[f] = m.FaceCenter(f);
            }

            var faces = new HashSet<int>();
            double tol = 1e-7 * size;
            foreach (var kv in faceOf)
            {
                var (a, b) = PairKeys.Of(kv.Key);
                if (a > b || !faceOf.TryGetValue(PairKeys.Way(b, a), out int g)) continue;
                int f = kv.Value;
                // reflex: each face's centre lies outside the other's plane
                if ((centres[g] - m.Vertices[a]).Dot(normals[f]) > tol && (centres[f] - m.Vertices[a]).Dot(normals[g]) > tol)
                {
                    faces.Add(f);
                    faces.Add(g);
                }
            }

            var planes = new List<(Vec3, Vec3, double Area)>();
            foreach (int f in faces.OrderByDescending(m.FaceArea))
            {
                var n = normals[f];
                bool dup = false;
                foreach (var (pp, pn, _) in planes)
                {
                    if (Math.Abs(pn.Dot(n)) > 1 - 1e-9 && Math.Abs(pn.Dot(centres[f] - pp)) < tol)
                    {
                        dup = true;
                        break;
                    }
                }

                if (dup) continue;
                planes.Add((centres[f], n, m.FaceArea(f)));
            }

            return planes.Select(p => (p.Item1, p.Item2)).ToList();
        }

        private static double Coord(Vec3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;

        private static Vec3 WithCoord(Vec3 v, int axis, double c) => axis == 0 ? new Vec3(c, v.Y, v.Z) : axis == 1 ? new Vec3(v.X, c, v.Z) : new Vec3(v.X, v.Y, c);

        /// <summary>Volume of the convex hull of the points (0 when they span no volume).</summary>
        public static double HullVolume(IReadOnlyList<Vec3> points)
        {
            if (points.Count < 4) return 0;
            var hull = ConvexHull.Compute(points);
            if (hull.IsDegenerate) return 0;
            var v = hull.Vertices;
            var idx = hull.Indices;
            double six = 0;
            for (int i = 0; i + 2 < idx.Count; i += 3) six += v[idx[i]].Dot(v[idx[i + 1]].Cross(v[idx[i + 2]]));
            return Math.Abs(six) / 6;
        }

        /// <summary>Every edge used once in each direction: a closed, consistently wound surface.</summary>
        private static bool Watertight(PolyMesh m)
        {
            if (m.Faces.Count < 4) return false;
            var directed = new Dictionary<long, int>();
            foreach (var f in m.Faces)
            {
                for (int k = 0; k < f.Length; k++)
                {
                    int a = f[k], b = f[(k + 1) % f.Length];
                    if (a == b) continue;
                    long key = PairKeys.Way(a, b);
                    directed[key] = directed.TryGetValue(key, out int c) ? c + 1 : 1;
                }
            }

            foreach (var kv in directed)
            {
                if (kv.Value != 1) return false;
                var (a, b) = PairKeys.Of(kv.Key);
                if (!directed.TryGetValue(PairKeys.Way(b, a), out int back) || back != 1) return false;
            }

            return true;
        }

        /// <summary>[gpu-toplu-deney] A mesh's key for caches of what follows from it alone (its vertices and triangles).</summary>
        internal static long KeyOf(MeshModel mesh) => Hash(mesh, DefaultTolerance, DefaultMaxPieces);

        private static long Hash(MeshModel mesh, double tolerance, int maxPieces)
        {
            unchecked
            {
                long h = 1469598103934665603L;
                void Mix(double x)
                {
                    h ^= BitConverter.DoubleToInt64Bits(x);
                    h *= 1099511628211L;
                }

                Mix(tolerance);
                Mix(maxPieces);
                Mix(mesh.Vertices.Count);
                foreach (var v in mesh.Vertices)
                {
                    Mix(v.X);
                    Mix(v.Y);
                    Mix(v.Z);
                }

                foreach (int i in mesh.Indices) Mix(i);
                return h;
            }
        }
    }
}
