using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Modeling
{
    /// <summary>
    /// [islem-yuz] One of the three things a feature keeps its place from when the part changes: a face it stands on or is nearest to,
    /// its share of the way between two faces, or the middle of a face or of the whole body along one axis of the part.
    /// </summary>
    public sealed class StandRef
    {
        /// <summary>Whose face it is: -1 the part's base, else the place in the history of the feature whose tool it is on.</summary>
        public int Of { get; set; } = -1;

        /// <summary>The face's outward normal in the part's frame; null (with <see cref="Axis"/>): the whole body.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double[]? Face { get; set; }

        /// <summary>The face's distance from the part's origin along its normal (mm).</summary>
        public double At { get; set; }

        /// <summary>The other face's normal, when the feature is kept between the two (<see cref="Share"/>).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double[]? Other { get; set; }

        /// <summary>The other face's distance from the part's origin along its own normal (mm).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double OtherAt { get; set; }

        /// <summary>Where between the two faces: 0 at the first, 1 at the other.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double Share { get; set; }

        /// <summary>0 x, 1 y, 2 z: kept from the middle of the face along this axis of the part.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? Axis { get; set; }

        /// <summary>How far from the face, from the place between the two, or from the middle along the axis (mm).</summary>
        public double Away { get; set; }

        public StandRef Clone()
        {
            var c = (StandRef)MemberwiseClone();
            c.Face = (double[]?)Face?.Clone();
            c.Other = (double[]?)Other?.Clone();
            return c;
        }
    }

    /// <summary>
    /// [islem-yuz] A part's features follow it when it changes size: a hole stays on its face and, each way, as far from the nearest edge
    /// or from the middle between two, whichever it is nearer to; a bevel stays on its edges, what is built on the part goes with the side
    /// it is nearest to, and a ring of holes keeps its radius. Faces are known by their planes, not by their numbers: a plate with holes is divided anew at every size.
    /// </summary>
    public static partial class ModelFeatures
    {
        private const int MostFaces = 20000;
        private static readonly double Smooth = Math.Cos(30.01 * Math.PI / 180);

        /// <summary>
        /// Makes a change to a part's base or to one of its features and carries the features after it along. Returns those that were
        /// placed anew (or found to stay where they are).
        /// </summary>
        public static ISet<ModelFeature> Following(ModelObject o, Action change)
        {
            var placed = new HashSet<ModelFeature>();
            var list = o.Features?.ToList() ?? new List<ModelFeature>();
            var spec = o.Primitive?.Clone();
            var was = list.ConvertAll(f => f.Clone());
            change();
            o.Invalidate();
            if (list.Count == 0 || o.Features == null || !o.Features.SequenceEqual(list)) return placed;
            bool changed = spec != null && o.Primitive != null && spec.CacheKey() != o.Primitive.CacheKey();
            Shapes? before = null, after = null;
            for (int i = 0; i < list.Count; i++)
            {
                if (changed)
                {
                    before ??= new Shapes(o, spec, was);
                    after ??= new Shapes(o, o.Primitive, list);
                    if (Follow(list[i], i, before, after, Ring(list, i, before, after))) placed.Add(list[i]);
                }

                changed |= Stamp(new[] { was[i] }) != Stamp(new[] { list[i] });
            }

            return placed;
        }

        /// <summary>The axis a feature is repeated round, and how far it goes: what is repeated keeps its distance from it.</summary>
        private static (Vec3 Along, Vec3 By)? Ring(List<ModelFeature> list, int index, Shapes before, Shapes after)
        {
            if (list[index].Id is not { } id) return null;
            for (int k = index + 1; k < list.Count; k++)
                if (list[k].Pattern is { Kind: PatternKind.Circular, Axis: { Length: >= 6 } a } p && p.Sources.Contains(id))
                {
                    var at = new Vec3(a[0], a[1], a[2]);
                    var along = new Vec3(a[3], a[4], a[5]);
                    return along.Length > 1e-12 && Place(list[k], k, at, null, before, after, out _, out _) is { } to ? (along.Normalized(), to - at) : null;
                }

            return null;
        }

        private static bool Follow(ModelFeature f, int index, Shapes before, Shapes after, (Vec3 Along, Vec3 By)? ring)
        {
            // round an axis: along it with its face, across it with the axis
            Vec3 Turning(Vec3 from, Vec3 to, ref List<StandRef>? stand)
            {
                if (ring is not { } r) return to;
                var off = r.By - (to - from);
                off -= r.Along * off.Dot(r.Along);
                if (off.Length > 1e-9) stand = null;
                return off.Length > 1e-9 ? to + off : to;
            }

            if (f.Edges is { Length: >= 6 } edges)
            {
                if (f.EdgeRule != null) return false;
                var ends = new double[edges.Length];
                for (int i = 0; i + 2 < edges.Length; i += 3)
                {
                    var p = new Vec3(edges[i], edges[i + 1], edges[i + 2]);
                    if (!(Choose(before, index, p, null, true, 1) is { } refs) || !(Carry(refs, before, after, out _) is { } q)) return false;
                    (ends[i], ends[i + 1], ends[i + 2]) = (q.X, q.Y, q.Z);
                }

                f.Edges = ends;
                return true;
            }

            if (f.Rib is { Length: 9 } r)
            {
                Vec3? End(int at) => Choose(before, index, new Vec3(r[at], r[at + 1], r[at + 2]), null, true, 0) is { } refs ? Carry(refs, before, after, out _) : null;
                if (!(End(0) is { } a) || !(End(3) is { } b)) return false;
                f.Rib = new[] { a.X, a.Y, a.Z, b.X, b.Y, b.Z, r[6], r[7], r[8] };
                return true;
            }

            if (f.Pattern != null)
            {
                if (!(f.Pattern.Axis is { Length: >= 6 } axis)) return false;
                if (!(Place(f, index, new Vec3(axis[0], axis[1], axis[2]), null, before, after, out var from, out _) is { } q)) return false;
                (axis[0], axis[1], axis[2]) = (q.X, q.Y, q.Z);
                f.Stand = from;
                return true;
            }

            if (f.Drill == null && f.Primitive == null && f.Mesh == null) return false;
            var m = f.Placement;
            if (f.Drill == null && !f.OnFace)
            {
                // a body cut from the part or joined to it: by its middle, as it lies to the base's sides
                var b = ToolMesh(f).Bounds;
                if (b.IsEmpty) return false;
                var middle = (b.Min + b.Max) * 0.5;
                if (!(Place(f, index, middle, null, before, after, out var by, out _) is { } to)) return false;
                Move(f, m, Turning(middle, to, ref by) - middle, null);
                f.Stand = by;
                return true;
            }

            var at = m.Translation;
            var along = m.ApplyVector(Vec3.UnitZ).Normalized();
            if (!(Place(f, index, at, along, before, after, out var stand, out var tilt) is { } point)) return false;
            if (ring is { } round && Math.Abs(round.Along.Dot(along)) > 1 - 1e-6) point = Turning(at, point, ref stand);
            Move(f, m, point - at, tilt);
            f.Stand = stand;
            return true;
        }

        private static void Move(ModelFeature f, Affine m, Vec3 by, Quat? tilt)
        {
            if (by.Length < 1e-10 && tilt == null) return;   // it stays, to the last digit
            var to = m.Translation + by;
            var turned = tilt is { } q ? Affine.FromQuat(q) * m : m;
            f.Placement = new Affine(turned.M00, turned.M01, turned.M02, turned.M10, turned.M11, turned.M12, turned.M20, turned.M21, turned.M22, to.X, to.Y, to.Z);
        }

        /// <summary>
        /// Where a feature's point is on the part as it is now. What it is kept from stays with the feature, so a size taken through one
        /// that is too small for it and back leaves it where it was; it is chosen again once the feature has been put elsewhere.
        /// </summary>
        private static Vec3? Place(ModelFeature f, int index, Vec3 p, Vec3? along, Shapes before, Shapes after, out List<StandRef>? stand, out Quat? tilt)
        {
            stand = null;
            tilt = null;
            var refs = f.Stand is { Count: 3 } kept && kept.All(r => r.Of < index && before.Value(r) is { } v && Math.Abs(v.Normal.Dot(p) - v.Value) < 1e-6) ? kept
                : Choose(before, index, p, along, along != null, 0);
            if (refs == null || !(Carry(refs, before, after, out var now) is { } q) || (q - p).Length > Shapes.MostMove(index, before, after)) return null;
            if (along is { } a && refs[0] is { Face: { } n0, Other: null, Axis: null } && now[0].Face is { } n1)
            {
                Vec3 from = V(n0), to = V(n1);
                if (Math.Abs(from.Dot(a)) > 1 - 1e-8 && from.Dot(to) < 1 - 1e-14)
                {
                    var axis = from.Cross(to);
                    if (axis.Length > 1e-9) tilt = Quat.FromAxisAngle(axis.Normalized(), Math.Atan2(axis.Length, from.Dot(to)));
                }
            }

            stand = now;
            return q;
        }

        /// <summary>The point the three things fix once each is where it is now; null when one is gone or they no longer meet.</summary>
        private static Vec3? Carry(List<StandRef> refs, Shapes before, Shapes after, out List<StandRef> now)
        {
            now = new List<StandRef>();
            var n = new Vec3[3];
            var v = new double[3];
            for (int i = 0; i < 3; i++)
            {
                if (!(Shapes.Map(refs[i], before, after) is { } r) || !(after.Value(r) is { } line)) return null;
                now.Add(r);
                (n[i], v[i]) = line;
            }

            double det = n[0].Dot(n[1].Cross(n[2]));
            return Math.Abs(det) < 1e-4 ? null : (n[1].Cross(n[2]) * v[0] + n[2].Cross(n[0]) * v[1] + n[0].Cross(n[1]) * v[2]) / det;
        }

        /// <summary>
        /// What a point of the part is kept from: the faces it lies on (the one square to <paramref name="along"/> first), then the
        /// nearest flat sides, each as far as it is or, nearer to the middle between it and the opposite one, from there, then on a round face its share of the way from one
        /// neighbouring flat to the other, then the middle of the face it is on. Null when it lies on fewer than
        /// <paramref name="least"/> faces.
        /// </summary>
        private static List<StandRef>? Choose(Shapes s, int index, Vec3 p, Vec3? along, bool faces, int least)
        {
            double tol = Math.Max(1e-3, 1e-6 * s.Size);
            var refs = new List<StandRef>();
            var basis = new List<Vec3>();
            double Free(Vec3 n)
            {
                foreach (var b in basis) n -= b * b.Dot(n);
                return n.Length;
            }

            void Add(StandRef r, Vec3 n)
            {
                refs.Add(r);
                foreach (var b in basis) n -= b * b.Dot(n);
                basis.Add(n.Normalized());
            }

            var on = new List<(int Of, Region R)>();
            if (faces)
                for (int k = index - 1; k >= -1; k--)
                    on.AddRange(s.Regions(k).Where(r => Math.Abs(r.N.Dot(p) - r.C) <= tol && s.Distance(k, r, p) <= tol).Select(r => (k, r)));
            if (along is { } a) on = on.OrderByDescending(x => Math.Round(Math.Abs(x.R.N.Dot(a)), 6)).ToList();
            foreach (var (k, r) in on)
                if (refs.Count < 3 && Free(r.N) > 0.02) Add(new StandRef { Of = k, Face = A(r.N), At = r.C, Away = r.N.Dot(p) - r.C }, r.N);
            if (refs.Count < least) return null;

            var whose = refs.Count > 0 ? refs.Select(r => r.Of).Distinct().ToList() : new List<int> { -1 };
            var sides = whose.SelectMany(k => s.Regions(k).Where(r => !r.Curved).Select(r => (Of: k, R: r, Far: s.Distance(k, r, p), Off: r.N.Dot(p) - r.C)))
                .OrderBy(x => Math.Round(x.Far, 6)).ThenBy(x => Math.Round(Math.Abs(x.Off), 6)).ToList();
            foreach (var x in sides)
            {
                if (refs.Count == 3) break;
                if (Free(x.R.N) < 0.3) continue;
                var y = x.Off < 0 ? sides.FirstOrDefault(y => y.Of == x.Of && y.R.N.Dot(x.R.N) < -1 + 1e-9 && y.Off < 0) : default;
                double middle = (x.Off - y.Off) / 2, edge = -(x.Off + y.Off) / 2 - Math.Abs(middle);   // how far from the one, and from the other
                StandRef r;
                if (y.R != null && Math.Abs(middle) < edge - 1e-6)
                {
                    r = Between(x.Of, x.R, y.R, 0.5);
                    r.Away = Math.Abs(middle) < 1e-9 ? 0 : middle;
                }
                else r = new StandRef { Of = x.Of, Face = A(x.R.N), At = x.R.C, Away = x.Off };
                Add(r, x.R.N);
            }

            static StandRef Between(int of, Region a, Region b, double share) =>
                new StandRef { Of = of, Face = A(a.N), At = a.C, Other = A(b.N), OtherAt = b.C, Share = share };

            var face = on.Count > 0 ? on[0] : (Of: -1, R: null!);
            if (refs.Count < 3 && face.R != null)
            {
                var round = face.R.Round.Select(r => (R: r, Out: (r.N - face.R.N * r.N.Dot(face.R.N)).Normalized())).ToList();
                var pairs = round.SelectMany((x, i) => round.Skip(i + 1).Select(y => (A: x, B: y, Turn: x.Out.Dot(y.Out)))).Where(x => x.Turn < -0.5).OrderBy(x => Math.Round(x.Turn, 6));
                foreach (var pair in pairs)
                {
                    double da = pair.A.R.N.Dot(p) - pair.A.R.C, db = pair.B.R.N.Dot(p) - pair.B.R.C;
                    if (refs.Count == 3 || Math.Abs(da + db) < 1e-12) continue;
                    double share = da / (da + db);
                    var n = pair.A.R.N * (1 - share) - pair.B.R.N * share;
                    if (n.Length > 1e-6 && share > -0.01 && share < 1.01 && Free(n.Normalized()) > 0.01) Add(Between(face.Of, pair.A.R, pair.B.R, share), n.Normalized());
                }
            }

            while (refs.Count < 3)
            {
                int axis = Enumerable.Range(0, 3).OrderByDescending(i => Free(Unit(i))).First();
                if (Free(Unit(axis)) < 0.02) return null;
                var r = new StandRef { Of = face.Of, Axis = axis };
                if (face.R != null) (r.Face, r.At) = (A(face.R.N), face.R.C);
                if (!(s.Middle(r) is { } middle)) return null;
                r.Away = p.Dot(Unit(axis)) - middle;
                Add(r, Unit(axis));
            }

            return refs;
        }

        private static Vec3 Unit(int axis) => axis == 0 ? Vec3.UnitX : axis == 1 ? Vec3.UnitY : Vec3.UnitZ;

        /// <summary>A flat of a body: its faces that lie in one plane and meet.</summary>
        private sealed class Region
        {
            public Vec3 N;
            public double C, Area;
            public List<int> Faces = new List<int>();

            /// <summary>One of a round face's flats (a neighbour as large turns only a little): no side to keep a distance from.</summary>
            public bool Curved;

            /// <summary>The neighbours that turn only a little from it: a round face goes on into them.</summary>
            public readonly List<Region> Round = new List<Region>();
        }

        /// <summary>A part's base and its features' tools, each where it is, at one state of the part.</summary>
        private sealed class Shapes
        {
            private readonly ModelObject _o;
            private readonly PrimitiveSpec? _spec;
            private readonly IReadOnlyList<ModelFeature> _features;
            private readonly Dictionary<int, PolyMesh> _meshes = new Dictionary<int, PolyMesh>();
            private readonly Dictionary<int, (Vec3 N, double C, double Area)[]> _planes = new Dictionary<int, (Vec3, double, double)[]>();
            private readonly Dictionary<int, (PolyMesh Mesh, List<Region> Regions)> _regions = new Dictionary<int, (PolyMesh, List<Region>)>();

            public Shapes(ModelObject o, PrimitiveSpec? spec, IReadOnlyList<ModelFeature> features)
            {
                (_o, _spec, _features) = (o, spec, features);
                var b = Mesh(-1).Bounds;
                Size = b.IsEmpty ? 1 : (b.Max - b.Min).Length;
            }

            public double Size { get; }

            /// <summary>The base (-1) or the tool of a feature; empty for one that has none, or whose faces are no place to stand (a thread's).</summary>
            private PolyMesh Mesh(int of)
            {
                if (_meshes.TryGetValue(of, out var have)) return have;
                PolyMesh m;
                if (of < 0) m = _spec != null ? PrimitiveBuilder.Build(_spec) : _o.Mesh?.ToPolyMesh() ?? new PolyMesh();
                else
                {
                    var f = _features[of];
                    m = new PolyMesh();
                    if ((f.Primitive != null || f.Mesh != null || f.Drill != null) && !IsThread(f) && f.Drill?.Type != HoleType.Threaded)
                    {
                        var reach = Mesh(-1).Clone();   // how deep one that goes through goes
                        for (int k = 0; k < of; k++)
                            if (_features[k].Kind == FeatureKind.Join) reach.Append(Mesh(k));
                        if (f.Drill != null)
                            foreach (var tool in HoleTools(reach, f)) m.Append(tool);
                        else m = ToolMesh(f, reach);
                    }
                }

                if (m.Faces.Count > MostFaces) m = new PolyMesh();
                return _meshes[of] = m;
            }

            private (Vec3 N, double C, double Area)[] Planes(int of)
            {
                if (_planes.TryGetValue(of, out var have)) return have;
                var m = Mesh(of);
                var list = new (Vec3, double, double)[m.Faces.Count];
                for (int i = 0; i < list.Length; i++) list[i] = PlaneOf(m, i);
                return _planes[of] = list;
            }

            private static (Vec3 N, double C, double Area) PlaneOf(PolyMesh m, int face)
            {
                var raw = m.FaceNormalRaw(face);
                double l = raw.Length;
                if (l < 1e-12) return (Vec3.Zero, 0, 0);
                var n = raw / l;
                double c = 0;
                foreach (int v in m.Faces[face]) c += n.Dot(m.Vertices[v]);
                return (n, c / m.Faces[face].Length, l / 2);
            }

            public List<Region> Regions(int of) => Split(of).Regions;

            private (PolyMesh Mesh, List<Region> Regions) Split(int of)
            {
                if (_regions.TryGetValue(of, out var have)) return have;
                var m = Mesh(of).Clone();
                m.Weld(1e-6);
                var planes = Enumerable.Range(0, m.Faces.Count).Select(i => PlaneOf(m, i)).ToArray();
                var near = new List<int>[planes.Length];
                for (int i = 0; i < near.Length; i++) near[i] = new List<int>();
                foreach (var kv in m.EdgeFaces())
                    foreach (int x in kv.Value)
                        foreach (int y in kv.Value)
                            if (x != y) near[x].Add(y);
                var mine = Enumerable.Repeat(-1, planes.Length).ToArray();
                var list = new List<Region>();
                for (int i = 0; i < planes.Length; i++)
                {
                    if (mine[i] >= 0 || planes[i].Area <= 0) continue;
                    var r = new Region { N = planes[i].N, C = planes[i].C };
                    var next = new Stack<int>();
                    next.Push(i);
                    mine[i] = list.Count;
                    while (next.Count > 0)
                    {
                        int x = next.Pop();
                        r.Faces.Add(x);
                        r.Area += planes[x].Area;
                        foreach (int y in near[x])
                            if (mine[y] < 0 && planes[y].Area > 0 && planes[y].N.Dot(r.N) > 1 - 1e-9 && Math.Abs(planes[y].C - r.C) < 1e-5)
                            {
                                mine[y] = list.Count;
                                next.Push(y);
                            }
                    }

                    list.Add(r);
                }

                for (int x = 0; x < planes.Length; x++)
                    foreach (int y in near[x])
                    {
                        if (mine[x] < 0 || mine[y] < 0 || mine[x] == mine[y]) continue;
                        Region a = list[mine[x]], b = list[mine[y]];
                        if (a.N.Dot(b.N) < Smooth) continue;
                        if (!a.Round.Contains(b)) a.Round.Add(b);
                        if (a.Area < 3 * b.Area && b.Area < 3 * a.Area) a.Curved = b.Curved = true;
                    }

                return _regions[of] = (m, list);
            }

            /// <summary>How far a point is from a region (mm).</summary>
            public double Distance(int of, Region r, Vec3 p)
            {
                var m = Split(of).Mesh;
                double off = r.N.Dot(p) - r.C, best = double.PositiveInfinity;
                var q = p - r.N * off;
                double ax = Math.Abs(r.N.X), ay = Math.Abs(r.N.Y), az = Math.Abs(r.N.Z);
                (double U, double V) Flat(Vec3 x) => az >= ax && az >= ay ? (x.X, x.Y) : ay >= ax ? (x.X, x.Z) : (x.Y, x.Z);
                var (qu, qv) = Flat(q);
                foreach (int fi in r.Faces)
                {
                    var f = m.Faces[fi];
                    bool inside = false;
                    for (int i = 0, j = f.Length - 1; i < f.Length; j = i++)
                    {
                        Vec3 a = m.Vertices[f[j]], b = m.Vertices[f[i]];
                        var (au, av) = Flat(a);
                        var (bu, bv) = Flat(b);
                        if ((av > qv) != (bv > qv) && qu < (bu - au) * (qv - av) / (bv - av) + au) inside = !inside;
                        var d = b - a;
                        double l2 = d.Dot(d), t = l2 > 0 ? Math.Max(0, Math.Min(1, (p - a).Dot(d) / l2)) : 0;
                        best = Math.Min(best, (p - (a + d * t)).Length);
                    }

                    if (inside) return Math.Abs(off);
                }

                return best;
            }

            private const double Same = 1e-5;

            /// <summary>The largest face lying in a plane; -1 when none does.</summary>
            private int FaceOn(int of, Vec3 n, double c)
            {
                var planes = Planes(of);
                int best = -1;
                for (int i = 0; i < planes.Length; i++)
                    if (planes[i].N.Dot(n) > 1 - 1e-9 && Math.Abs(planes[i].C - c) < Same && (best < 0 || planes[i].Area > planes[best].Area)) best = i;
                return best;
            }

            /// <summary>The middle of a face, or of the whole body, along an axis of the part.</summary>
            public double? Middle(StandRef r)
            {
                if (r.Of >= _features.Count) return null;
                var m = Mesh(r.Of);
                var u = Unit(r.Axis ?? 0);
                double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
                if (r.Face == null)
                    foreach (var x in m.Vertices) (lo, hi) = (Math.Min(lo, x.Dot(u)), Math.Max(hi, x.Dot(u)));
                else
                {
                    var planes = Planes(r.Of);
                    var n = V(r.Face);
                    for (int i = 0; i < planes.Length; i++)
                        if (planes[i].N.Dot(n) > 1 - 1e-9 && Math.Abs(planes[i].C - r.At) < Same)
                            foreach (int v in m.Faces[i]) (lo, hi) = (Math.Min(lo, m.Vertices[v].Dot(u)), Math.Max(hi, m.Vertices[v].Dot(u)));
                }

                return hi < lo ? null : (lo + hi) / 2;
            }

            /// <summary>The plane a reference keeps its point in: its normal and how far along it. Null when what it refers to is not there.</summary>
            public (Vec3 Normal, double Value)? Value(StandRef r)
            {
                if (r.Of >= _features.Count) return null;
                if (r.Axis is { } axis) return Middle(r) is { } middle ? (Unit(axis), middle + r.Away) : null;
                if (r.Face == null || FaceOn(r.Of, V(r.Face), r.At) < 0) return null;
                if (r.Other == null) return (V(r.Face), r.At + r.Away);
                if (FaceOn(r.Of, V(r.Other), r.OtherAt) < 0) return null;
                var n = V(r.Face) * (1 - r.Share) - V(r.Other) * r.Share;   // as much of the way from one as it was, whatever they are apart
                double l = n.Length;
                return l < 1e-9 ? null : (n / l, (r.At * (1 - r.Share) - r.OtherAt * r.Share) / l + r.Away);
            }

            /// <summary>The same reference once the part has changed.</summary>
            public static StandRef? Map(StandRef r, Shapes before, Shapes after)
            {
                var c = r.Clone();
                if (r.Face == null) return c;
                if (!(Plane(r.Of, V(r.Face), r.At, before, after) is { } p)) return null;
                (c.Face, c.At) = (A(p.N), p.C);
                if (r.Other == null) return c;
                if (!(Plane(r.Of, V(r.Other), r.OtherAt, before, after) is { } q)) return null;
                (c.Other, c.OtherAt) = (A(q.N), q.C);
                return c;
            }

            /// <summary>
            /// How far a place on the part can have gone: with a body divided as before wherever its faces are, else not much more than its
            /// sizes changed. A thread's flats, divided anew, may be taken for one another, and a hole must not jump along it.
            /// </summary>
            public static double MostMove(int index, Shapes before, Shapes after)
            {
                double most = 0;
                bool same = true;
                for (int k = -1; k < index; k++)
                {
                    PolyMesh a = before.Mesh(k), b = after.Mesh(k);
                    if (Alike(a, b)) continue;
                    same = false;
                    Aabb x = a.Bounds, y = b.Bounds;
                    if (!x.IsEmpty && !y.IsEmpty) most = Math.Max(most, Math.Max((x.Min - y.Min).Length, (x.Max - y.Max).Length));
                }

                if (same) return double.PositiveInfinity;
                if (before._spec != null && after._spec != null)
                    foreach (var s in PrimitiveSchema.For(after._spec)) most = Math.Max(most, Math.Abs(after._spec.Get(s.Key) - before._spec.Get(s.Key)));
                return 2 * most;
            }

            private static bool Alike(PolyMesh a, PolyMesh b) =>
                a.Vertices.Count == b.Vertices.Count && a.Faces.Count == b.Faces.Count && !a.Faces.Where((f, i) => !f.AsSpan().SequenceEqual(b.Faces[i])).Any();

            /// <summary>
            /// Where a plane of a body is on its new form: the same face's when the body is divided as before; else the plane of that
            /// normal that has the same place among its like (the outermost stay the outermost).
            /// </summary>
            private static (Vec3 N, double C)? Plane(int of, Vec3 n, double c, Shapes before, Shapes after)
            {
                int face = before.FaceOn(of, n, c);
                if (face < 0) return null;
                if (Alike(before.Mesh(of), after.Mesh(of)))
                {
                    var p = after.Planes(of)[face];
                    return p.Area > 0 ? (p.N, p.C) : null;
                }

                List<double> Like(Shapes s)
                {
                    var all = s.Planes(of).Where(x => x.Area > 0 && x.N.Dot(n) > 1 - 1e-9).Select(x => x.C).OrderBy(x => x).ToList();
                    var apart = new List<double>();
                    foreach (double x in all)
                        if (apart.Count == 0 || x - apart[apart.Count - 1] > Same) apart.Add(x);
                    return apart;
                }

                List<double> old = Like(before), now = Like(after);
                if (now.Count == 0) return null;
                int rank = Enumerable.Range(0, old.Count).OrderBy(i => Math.Abs(old[i] - c)).First();
                if (old.Count == now.Count || rank == 0) return (n, now[rank]);
                if (rank == old.Count - 1) return (n, now[now.Count - 1]);
                double part = (old[rank] - old[0]) / (old[old.Count - 1] - old[0]);
                return (n, now.OrderBy(x => Math.Abs(x - (now[0] + part * (now[now.Count - 1] - now[0])))).First());
            }
        }

        // ------------------------------------------------------------------ a hole closed inside the part

        /// <summary>[islem-yuz] Why a hole or a pocket that cut something is still wrong: all of it lies inside the part, open nowhere.</summary>
        private static Told? Enclosed(PolyMesh part, ModelFeature f)
        {
            if (f.Kind != FeatureKind.Hole && !(f.Kind == FeatureKind.Cut && f.OnFace)) return null;
            var tools = CutTools(part, f).ToList();
            foreach (var t in tools)
                foreach (var v in t.Vertices)
                    if (!Holds(part, v)) return null;
            if (tools.Count == 0 || tools.Any(t => !Csg.Apply(t, part, BooleanOp.Difference).IsEmpty)) return null;   // it opens into another hole
            return f.Kind == FeatureKind.Hole ? new Told("Delik parçanın içinde kapalı kalıyor: yüzeye açılmıyor.", "The hole is closed inside the part: it does not open at its surface.")
                : new Told("Kesme parçanın içinde kapalı kalıyor: yüzeye açılmıyor.", "The cut is closed inside the part: it does not open at its surface.");
        }

        /// <summary>Whether a point is inside a closed mesh: a ray from it leaves through an odd number of faces.</summary>
        private static bool Holds(PolyMesh m, Vec3 p)
        {
            var dir = new Vec3(0.35741, 0.58127, 0.73103).Normalized();
            bool inside = false;
            foreach (var face in m.Faces)
                for (int k = 1; k + 1 < face.Length; k++)
                {
                    var v0 = m.Vertices[face[0]];
                    Vec3 e1 = m.Vertices[face[k]] - v0, e2 = m.Vertices[face[k + 1]] - v0;
                    var pv = dir.Cross(e2);
                    double det = e1.Dot(pv);
                    if (Math.Abs(det) < 1e-14) continue;
                    var tv = p - v0;
                    double u = tv.Dot(pv) / det;
                    if (u < 0 || u > 1) continue;
                    var qv = tv.Cross(e1);
                    double w = dir.Dot(qv) / det;
                    if (w < 0 || u + w > 1) continue;
                    if (e2.Dot(qv) / det > 0) inside = !inside;
                }

            return inside;
        }
    }
}
