using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    public enum ShapeKind
    {
        /// <summary>A cloud of contact points (vehicle chassis corners); its convex hull acts as the solid others hit.</summary>
        Points,
        Box,
        Sphere,

        /// <summary>Solid cylinder along the body z axis.</summary>
        Cylinder,
        ConvexHull,

        /// <summary>Arbitrary (concave) triangle mesh, static bodies only.</summary>
        Mesh
    }

    /// <summary>
    /// Collision geometry of a body, expressed in the body frame (origin = centre of mass).
    /// Polyhedral shapes keep their vertices (contact candidates) and outward face planes
    /// (for signed distances); round shapes are handled analytically.
    /// </summary>
    public sealed partial class CollisionShape
    {
        private static readonly Vec3[] NoVerts = Array.Empty<Vec3>();
        private static readonly HullPlane[] NoPlanes = Array.Empty<HullPlane>();

        internal Vec3[] Verts = NoVerts;
        internal HullPlane[] Planes = NoPlanes;
        internal bool[] FloorPlane = Array.Empty<bool>();
        internal bool[] Caster = Array.Empty<bool>();

        /// <summary>[ince-dilim] The faces another piece of the same body lies on (Mechanics/CollisionShape.Shared.cs): no surface of the part; empty when none is.</summary>
        internal bool[] Shared = Array.Empty<bool>();
        internal MeshBvh? Bvh;

        private CollisionShape(ShapeKind kind)
        {
            Kind = kind;
        }

        public ShapeKind Kind { get; }
        public Vec3 HalfExtents { get; private set; }
        public double Radius { get; private set; }
        public double HalfHeight { get; private set; }

        /// <summary>Contact candidate vertices (body frame).</summary>
        public IReadOnlyList<Vec3> Vertices => Verts;

        private Vec3[]? _corners;
        private int[]? _faces;

        /// <summary>
        /// [zarf-yuzey] A hull's corners, all of them: <see cref="Vertices"/> has at most as many as touch things, and a face
        /// with fewer than three of its own among those was missing from the solid its heat left through and a break cut.
        /// </summary>
        internal IReadOnlyList<Vec3> AllCorners => _corners ?? Verts;

        /// <summary>[zarf-yuzey] A hull's own triangles, three of <see cref="AllCorners"/> each, outward; null for a shape not made of a hull.</summary>
        internal IReadOnlyList<int>? Faces => _faces;

        private (double Lo, double Hi)[]? _planeSpans;

        /// <summary>
        /// [perf] How far the corners reach along each face normal (normalised), lowest and highest: what a separating-axis
        /// test needs for the face axes, worked out once instead of over every corner for every axis of every test. [eksik-kose] All of
        /// them: by those that touch things alone, a hull of more than 64 ended up to 1.4 mm short of its own faces, and a taut wire sank in so far.
        /// </summary>
        internal (double Lo, double Hi)[] PlaneSpans
        {
            get
            {
                var spans = _planeSpans;
                if (spans != null && spans.Length == Planes.Length) return spans;
                spans = new (double, double)[Planes.Length];
                for (int k = 0; k < Planes.Length; k++)
                {
                    var n = Planes[k].Normal;
                    double nl = n.Length;
                    if (nl >= 1e-9) n /= nl;
                    double lo = double.MaxValue, hi = double.MinValue;
                    foreach (var v in _corners ?? Verts)
                    {
                        double q = v.Dot(n);
                        if (q < lo) lo = q;
                        if (q > hi) hi = q;
                    }

                    spans[k] = (lo, hi);
                }

                return _planeSpans = spans;
            }
        }

        private HullFaces? _sideBySide;

        /// <summary>[tel-ucuz] The faces and corners laid side by side, made when first asked for.</summary>
        internal HullFaces SideBySide
        {
            get
            {
                var kept = _sideBySide;
                return kept != null && ReferenceEquals(kept.Of, Planes) ? kept : _sideBySide = new HullFaces(Planes, PlaneSpans, AllCorners, LocalCentre);
            }
        }

        /// <summary>[tel-ucuz] A hull of many faces, none of which the floor answers for: what is asked of its faces side by side.</summary>
        internal bool ManyFaces => (Kind == ShapeKind.ConvexHull || Kind == ShapeKind.Points) && Planes.Length >= 12 && Array.IndexOf(FloorPlane, true) < 0;

        /// <summary>[tel-ucuz] Whether <see cref="SignedDistance"/> finds a place within a distance, without how far it is.</summary>
        internal bool IsWithin(Vec3 q, double distance) =>
            (ManyFaces ? SideBySide.Within(q, distance) : null) ?? SignedDistance(q, distance, out _, out _);

        public MeshModel? Mesh { get; private set; }

        /// <summary>Radius of a sphere about the body origin that encloses the shape.</summary>
        public double BoundingRadius { get; private set; }

        /// <summary>
        /// The middle of the shape (body frame) and the radius about it that holds the whole solid: tighter than
        /// <see cref="BoundingRadius"/> for a convex piece of a concave body, which lies off the body's origin.
        /// </summary>
        internal Vec3 LocalCentre { get; private set; }

        internal double LocalRadius => _localRadius >= 0 ? _localRadius : BoundingRadius;
        private double _localRadius = -1;

        private void Enclose(IEnumerable<Vec3> points)
        {
            var lo = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue);
            var hi = -lo;
            int n = 0;
            foreach (var v in points)
            {
                lo = new Vec3(Math.Min(lo.X, v.X), Math.Min(lo.Y, v.Y), Math.Min(lo.Z, v.Z));
                hi = new Vec3(Math.Max(hi.X, v.X), Math.Max(hi.Y, v.Y), Math.Max(hi.Z, v.Z));
                n++;
            }

            if (n == 0) return;
            var c = (lo + hi) * 0.5;
            double r = 0;
            foreach (var v in points) r = Math.Max(r, (v - c).Length);
            LocalCentre = c;
            _localRadius = r;
            _localLow = lo;
            _localHigh = hi;
            _localBox = true;
        }

        // [isi-gorus] the box holding the whole solid (body frame), where it is known: a ray through a thin wall's sphere that passes
        // beside the wall itself misses it without a test against each of its faces
        private Vec3 _localLow, _localHigh;
        private bool _localBox;

        /// <summary>[isi-atis] The box holding the whole solid in the body frame, where it is known.</summary>
        internal bool LocalBox(out Vec3 low, out Vec3 high)
        {
            low = _localLow;
            high = _localHigh;
            return _localBox;
        }

        /// <summary>Whether a ray (body frame) within <paramref name="maxDistance"/> can meet the box holding the solid (true where none is known).</summary>
        private bool RayMeetsBox(Vec3 o, Vec3 d, double maxDistance)
        {
            if (!_localBox) return true;
            double enter = 0, leave = maxDistance, pad = 1e-9 * (1 + LocalRadius);
            for (int axis = 0; axis < 3; axis++)
            {
                double oa = axis == 0 ? o.X : axis == 1 ? o.Y : o.Z, da = axis == 0 ? d.X : axis == 1 ? d.Y : d.Z;
                double lo = (axis == 0 ? _localLow.X : axis == 1 ? _localLow.Y : _localLow.Z) - pad, hi = (axis == 0 ? _localHigh.X : axis == 1 ? _localHigh.Y : _localHigh.Z) + pad;
                if (Math.Abs(da) < 1e-300)
                {
                    if (oa < lo || oa > hi) return false;
                    continue;
                }

                double t1 = (lo - oa) / da, t2 = (hi - oa) / da;
                if (t1 > t2) (t1, t2) = (t2, t1);
                if (t1 > enter) enter = t1;
                if (t2 < leave) leave = t2;
                if (enter > leave) return false;
            }

            return true;
        }

        /// <summary>Solid volume (m³), 0 for point clouds.</summary>
        public double Volume { get; private set; }

        internal bool HasSolid => Kind == ShapeKind.Sphere || Kind == ShapeKind.Cylinder || Kind == ShapeKind.Mesh || Planes.Length > 0;
        internal bool IsRound => Kind == ShapeKind.Sphere || Kind == ShapeKind.Cylinder;

        // ------------------------------------------------------------------ factories

        public static CollisionShape Box(Vec3 size)
        {
            var h = new Vec3(Math.Abs(size.X) / 2, Math.Abs(size.Y) / 2, Math.Abs(size.Z) / 2);
            var s = new CollisionShape(ShapeKind.Box) { HalfExtents = h, Volume = 8 * h.X * h.Y * h.Z };
            var v = new Vec3[8];
            int k = 0;
            for (int i = 0; i < 2; i++)
            for (int j = 0; j < 2; j++)
            for (int m = 0; m < 2; m++)
                v[k++] = new Vec3(i == 0 ? -h.X : h.X, j == 0 ? -h.Y : h.Y, m == 0 ? -h.Z : h.Z);
            s.Verts = v;
            s.Planes = new[]
            {
                new HullPlane(Vec3.UnitX, h.X), new HullPlane(-Vec3.UnitX, h.X), new HullPlane(Vec3.UnitY, h.Y), new HullPlane(-Vec3.UnitY, h.Y),
                new HullPlane(Vec3.UnitZ, h.Z), new HullPlane(-Vec3.UnitZ, h.Z)
            };
            s.FloorPlane = new bool[6];
            s.Caster = new bool[8];
            s.BoundingRadius = h.Length;
            return s;
        }

        public static CollisionShape Sphere(double radius)
        {
            double r = Math.Abs(radius);
            return new CollisionShape(ShapeKind.Sphere) { Radius = r, BoundingRadius = r, Volume = 4.0 / 3 * Math.PI * r * r * r };
        }

        /// <summary>Solid cylinder of the given radius and height along the body z axis.</summary>
        public static CollisionShape Cylinder(double radius, double height)
        {
            double r = Math.Abs(radius), hh = Math.Abs(height) / 2;
            return new CollisionShape(ShapeKind.Cylinder)
            {
                Radius = r, HalfHeight = hh, BoundingRadius = Math.Sqrt(r * r + hh * hh), Volume = Math.PI * r * r * 2 * hh
            };
        }

        /// <summary>Convex hull of points (body frame); at most <paramref name="maxVertices"/> well-spread contact vertices.</summary>
        public static CollisionShape ConvexHull(IReadOnlyList<Vec3> points, int maxVertices = 32)
        {
            var hull = Mechanics.ConvexHull.Compute(points);
            return FromHull(hull, maxVertices);
        }

        public static CollisionShape FromHull(ConvexHull hull, int maxVertices = 32)
        {
            var s = new CollisionShape(ShapeKind.ConvexHull);
            var verts = ContactGeometry.ContactPointsFromHull(hull, maxVertices);
            s.Verts = verts.ToArray();
            if (hull.Vertices.Count > s.Verts.Length)
            {
                s._corners = new Vec3[hull.Vertices.Count];
                for (int i = 0; i < s._corners.Length; i++) s._corners[i] = hull.Vertices[i];
            }

            s.Caster = new bool[s.Verts.Length];
            if (!hull.IsDegenerate)
            {
                s.Planes = new HullPlane[hull.Planes.Count];
                for (int i = 0; i < s.Planes.Length; i++) s.Planes[i] = hull.Planes[i];
                s.FloorPlane = new bool[s.Planes.Length];
                s._faces = new int[hull.Indices.Count];
                for (int i = 0; i < s._faces.Length; i++) s._faces[i] = hull.Indices[i];
                try
                {
                    s.Volume = MassProperties.FromMesh(hull.ToMesh(), 1).Volume;
                }
                catch (ArgumentException)
                {
                    s.Volume = 0;
                }
            }

            double r = 0;
            foreach (var v in hull.Vertices) r = Math.Max(r, v.Length);
            s.BoundingRadius = r;
            s.Enclose(hull.Vertices);
            return s;
        }

        /// <summary>
        /// [rigidbody] The same solid moved by <paramref name="d"/> in the body frame (a body whose centre of mass was set
        /// by hand moves its solid the other way): boxes, hulls and point clouds exactly (their corners and faces moved);
        /// a sphere or a cylinder, whose round test needs it on the origin, as a fine hull of its surface.
        /// </summary>
        public CollisionShape Translated(Vec3 d)
        {
            if (d.LengthSquared < 1e-24) return this;
            switch (Kind)
            {
                case ShapeKind.Box:
                case ShapeKind.ConvexHull:
                case ShapeKind.Points:
                    {
                        var s = new CollisionShape(Kind == ShapeKind.Points ? ShapeKind.Points : ShapeKind.ConvexHull)
                        {
                            Verts = new Vec3[Verts.Length],
                            Planes = new HullPlane[Planes.Length],
                            FloorPlane = (bool[])FloorPlane.Clone(),
                            Shared = Shared,
                            Caster = (bool[])Caster.Clone(),
                            Volume = Volume,
                            BoundingRadius = BoundingRadius + d.Length,
                            LocalCentre = LocalCentre + d,
                            _localRadius = LocalRadius,
                            _localLow = _localLow + d,
                            _localHigh = _localHigh + d,
                            _localBox = _localBox
                        };
                        for (int i = 0; i < Verts.Length; i++) s.Verts[i] = Verts[i] + d;
                        if (_corners != null) s._corners = Array.ConvertAll(_corners, v => v + d);
                        s._faces = _faces;
                        for (int i = 0; i < Planes.Length; i++) s.Planes[i] = new HullPlane(Planes[i].Normal, Planes[i].Offset + Planes[i].Normal.Dot(d));
                        return s;
                    }

                case ShapeKind.Sphere:
                    {
                        var pts = new List<Vec3>();
                        const int rings = 8, segs = 16;   // every corner on the sphere, the poles too
                        for (int i = 0; i <= rings; i++)
                        {
                            double th = Math.PI * i / rings;
                            for (int j = 0; j < (i == 0 || i == rings ? 1 : segs); j++)
                            {
                                double ph = 2 * Math.PI * j / segs;
                                pts.Add(new Vec3(Radius * Math.Sin(th) * Math.Cos(ph), Radius * Math.Sin(th) * Math.Sin(ph), Radius * Math.Cos(th)) + d);
                            }
                        }

                        return ConvexHull(pts, pts.Count);
                    }

                case ShapeKind.Cylinder:
                    {
                        var pts = new List<Vec3>();
                        const int segs = 48;
                        for (int j = 0; j < segs; j++)
                        {
                            double ph = 2 * Math.PI * j / segs;
                            pts.Add(new Vec3(Radius * Math.Cos(ph), Radius * Math.Sin(ph), -HalfHeight) + d);
                            pts.Add(new Vec3(Radius * Math.Cos(ph), Radius * Math.Sin(ph), HalfHeight) + d);
                        }

                        return ConvexHull(pts, 96);
                    }

                default:
                    return this;   // a triangle mesh is static: it has no centre of mass to move
            }
        }

        private CollisionShape? _grownFrom;
        private double _grownBy = 1;

        /// <summary>
        /// [isi-genlesme] The same solid <paramref name="k"/> times as large about its body's origin (a part grown with its
        /// temperature): a box, a ball, a cylinder and a hull; null for a kind that is not scaled. A hull keeps its faces, its
        /// corners, its triangles and which of its faces are cuts, each where it was times k: built again from the corners it
        /// touches things with (64 at most), a wheel of 192 corners was left with a third of them by its first third of a kelvin and
        /// grew smaller as it warmed, and a hull of many corners took 25 ms of the step it was built again in.
        /// </summary>
        internal CollisionShape? Grown(double k)
        {
            switch (Kind)
            {
                case ShapeKind.Box: return Box(HalfExtents * (2 * k));
                case ShapeKind.Sphere: return Sphere(Radius * k);
                case ShapeKind.Cylinder: return Cylinder(Radius * k, 2 * HalfHeight * k);
                case ShapeKind.ConvexHull: break;
                default: return null;
            }

            var s = new CollisionShape(ShapeKind.ConvexHull)
            {
                Verts = Array.ConvertAll(Verts, v => v * k),
                Planes = Array.ConvertAll(Planes, p => new HullPlane(p.Normal, p.Offset * k)),
                FloorPlane = (bool[])FloorPlane.Clone(),
                HasFloorFace = HasFloorFace,
                Shared = Shared,
                Caster = (bool[])Caster.Clone(),
                Volume = Volume * k * k * k,
                BoundingRadius = BoundingRadius * k,
                LocalCentre = LocalCentre * k,
                _localRadius = LocalRadius * k,
                _localLow = _localLow * k,
                _localHigh = _localHigh * k,
                _localBox = _localBox,
                _faces = _faces,
                _grownFrom = this,
                _grownBy = k
            };
            if (_corners != null) s._corners = Array.ConvertAll(_corners, v => v * k);
            return s;
        }

        /// <summary>Contact point cloud (e.g. chassis corners) plus low-friction caster points.</summary>
        public static CollisionShape Points(IReadOnlyList<Vec3> points, IReadOnlyList<Vec3>? casters = null)
        {
            var s = new CollisionShape(ShapeKind.Points);
            int n = points.Count, c = casters?.Count ?? 0;
            s.Verts = new Vec3[n + c];
            s.Caster = new bool[n + c];
            double r = 0;
            for (int i = 0; i < n; i++)
            {
                s.Verts[i] = points[i];
                r = Math.Max(r, points[i].Length);
            }

            for (int i = 0; i < c; i++)
            {
                s.Verts[n + i] = casters![i];
                s.Caster[n + i] = true;
                r = Math.Max(r, casters[i].Length);
            }

            s.BoundingRadius = r;
            if (n + c >= 4)
            {
                var hull = Mechanics.ConvexHull.Compute(s.Verts);
                if (!hull.IsDegenerate)
                {
                    s.Planes = new HullPlane[hull.Planes.Count];
                    for (int i = 0; i < s.Planes.Length; i++) s.Planes[i] = hull.Planes[i];
                    s.FloorPlane = new bool[s.Planes.Length];
                }
            }

            return s;
        }

        /// <summary>[acik-kabuk] The shape has no inside: a point behind a face is as far from it as one in front, and a ray stops on either side.</summary>
        internal bool TwoSided { get; private set; }

        /// <summary>
        /// [acik-kabuk] An open model's own surface in the body frame, met from either side: what a wire lies against where the part's
        /// collision shape is only its hull.
        /// </summary>
        internal static CollisionShape Surface(MeshModel mesh)
        {
            var s = new CollisionShape(ShapeKind.Mesh) { Mesh = mesh, Bvh = new MeshBvh(mesh), TwoSided = true };
            double r = 0;
            foreach (var v in mesh.Vertices) r = Math.Max(r, v.Length);
            s.BoundingRadius = r;
            s.Enclose(mesh.Vertices);
            return s;
        }

        /// <summary>Concave triangle mesh in the body frame (static bodies only).</summary>
        public static CollisionShape TriangleMesh(MeshModel mesh)
        {
            var s = new CollisionShape(ShapeKind.Mesh) { Mesh = mesh, Bvh = new MeshBvh(mesh) };
            double r = 0;
            foreach (var v in mesh.Vertices) r = Math.Max(r, v.Length);
            s.BoundingRadius = r;
            // A handful of hull vertices let the mesh's corners hit dynamic bodies too.
            var hull = Mechanics.ConvexHull.FromMesh(mesh);
            s.Verts = hull.IsDegenerate ? NoVerts : ContactGeometry.ContactPointsFromHull(hull, 32).ToArray();
            s.Caster = new bool[s.Verts.Length];
            return s;
        }

        /// <summary>
        /// Marks faces that lie on the ground plane z = <paramref name="groundZ"/> when the body is
        /// at the given pose: such faces never push other bodies down into the floor.
        /// </summary>
        public void MarkFloorFaces(Vec3 position, Quat orientation, double groundZ = 0, double tolerance = 1e-3)
        {
            for (int i = 0; i < Planes.Length; i++)
            {
                var n = orientation.Rotate(Planes[i].Normal);
                if (n.Z > -0.99) continue;
                // World plane: n·p = offset + n·position; for a face pointing straight down that is z = −offset'.
                double worldOffset = Planes[i].Offset + n.Dot(position);
                FloorPlane[i] = Math.Abs(worldOffset / n.Z - groundZ) < tolerance;
            }

            HasFloorFace = Array.IndexOf(FloorPlane, true) >= 0;
        }

        /// <summary>A face rests on the floor (see <see cref="MarkFloorFaces"/>): below it the signed distance leaves the point to the ground.</summary>
        internal bool HasFloorFace { get; private set; }

        /// <summary>Exact world-space bounding box of the shape at a pose.</summary>
        public Aabb WorldBounds(Vec3 position, Quat orientation)
        {
            switch (Kind)
            {
                case ShapeKind.Sphere:
                    return new Aabb(position - new Vec3(Radius, Radius, Radius), position + new Vec3(Radius, Radius, Radius));
                case ShapeKind.Cylinder when Rings != null: return TurnedBounds(position, orientation);   // [yuvarlak-zarf] Mechanics/CollisionShape.Turned.cs
                case ShapeKind.Cylinder:
                {
                    var a = orientation.Rotate(Vec3.UnitZ);
                    var e = new Vec3(Radius * Math.Sqrt(Math.Max(0, 1 - a.X * a.X)) + HalfHeight * Math.Abs(a.X),
                        Radius * Math.Sqrt(Math.Max(0, 1 - a.Y * a.Y)) + HalfHeight * Math.Abs(a.Y),
                        Radius * Math.Sqrt(Math.Max(0, 1 - a.Z * a.Z)) + HalfHeight * Math.Abs(a.Z));
                    return new Aabb(position - e, position + e);
                }

                case ShapeKind.Box:
                {
                    var r = Mat3.FromQuat(orientation);
                    var h = HalfExtents;
                    var e = new Vec3(Math.Abs(r.M00) * h.X + Math.Abs(r.M01) * h.Y + Math.Abs(r.M02) * h.Z,
                        Math.Abs(r.M10) * h.X + Math.Abs(r.M11) * h.Y + Math.Abs(r.M12) * h.Z,
                        Math.Abs(r.M20) * h.X + Math.Abs(r.M21) * h.Y + Math.Abs(r.M22) * h.Z);
                    return new Aabb(position - e, position + e);
                }

                case ShapeKind.Mesh when Mesh != null:
                {
                    var b = Aabb.Empty;
                    foreach (var v in Mesh.Vertices) b = b.Include(position + orientation.Rotate(v));
                    return b;
                }

                default:
                {
                    if (Verts.Length == 0) return new Aabb(position, position);
                    var b = Aabb.Empty;
                    foreach (var v in Verts) b = b.Include(position + orientation.Rotate(v));
                    return b;
                }
            }
        }

        // ------------------------------------------------------------------ local queries

        /// <summary>
        /// Signed distance from a body-frame point to the solid (negative inside) and the outward
        /// normal there. Returns false when the shape has no solid or the point is far/irrelevant. [ince-dilim] With
        /// <paramref name="cuts"/> (the contacts' question) a face shared with the next piece is no surface, and a point nearest to it is
        /// that piece's: false.
        /// </summary>
        internal bool SignedDistance(Vec3 q, double maxDistance, out double distance, out Vec3 normal, bool cuts = false)
        {
            distance = double.PositiveInfinity;
            normal = Vec3.UnitZ;
            // [perf] A point farther than maxDistance from the sphere that holds the whole solid is farther from the solid
            // too: settled without its faces or its tree (a cable next to a part made of many convex pieces asks every
            // piece about every bit of wire, several times a substep).
            if (Kind == ShapeKind.ConvexHull || Kind == ShapeKind.Points || Kind == ShapeKind.Mesh)
            {
                double reach = LocalRadius + maxDistance;
                if (reach < 1e150 && (q - LocalCentre).LengthSquared > reach * reach) return false;
            }

            switch (Kind)
            {
                case ShapeKind.Sphere:
                {
                    double len = q.Length;
                    distance = len - Radius;
                    normal = len > 1e-12 ? q / len : Vec3.UnitZ;
                    return distance < maxDistance;
                }

                case ShapeKind.Box:
                {
                    var h = HalfExtents;
                    double ox = Math.Abs(q.X) - h.X, oy = Math.Abs(q.Y) - h.Y, oz = Math.Abs(q.Z) - h.Z;
                    // [kutu-yonu] (nearer than this the way from its nearest point is lost in the last digits: it is off the face it is over, as from inside)
                    const double tells = 1e-12;
                    if (ox > tells || oy > tells || oz > tells)
                    {
                        var c = new Vec3(Math.Max(-h.X, Math.Min(h.X, q.X)), Math.Max(-h.Y, Math.Min(h.Y, q.Y)), Math.Max(-h.Z, Math.Min(h.Z, q.Z)));
                        var d = q - c;
                        distance = d.Length;
                        if (distance >= maxDistance) return false;
                        normal = d / distance;
                        return true;
                    }

                    if (ox >= oy && ox >= oz)
                    {
                        distance = ox;
                        normal = new Vec3(q.X >= 0 ? 1 : -1, 0, 0);
                    }
                    else if (oy >= oz)
                    {
                        distance = oy;
                        normal = new Vec3(0, q.Y >= 0 ? 1 : -1, 0);
                    }
                    else
                    {
                        distance = oz;
                        normal = new Vec3(0, 0, q.Z >= 0 ? 1 : -1);
                    }

                    return true;
                }

                case ShapeKind.Cylinder when Rings != null:
                {
                    double reach = LocalRadius + maxDistance;
                    return (reach >= 1e150 || (q - LocalCentre).LengthSquared <= reach * reach) && TurnedDistance(q, maxDistance, out distance, out normal);
                }

                case ShapeKind.Cylinder:
                {
                    double rho = Math.Sqrt(q.X * q.X + q.Y * q.Y);
                    double dr = rho - Radius, dz = Math.Abs(q.Z) - HalfHeight;
                    var radial = rho > 1e-12 ? new Vec3(q.X / rho, q.Y / rho, 0) : Vec3.UnitX;
                    var axial = new Vec3(0, 0, q.Z >= 0 ? 1 : -1);
                    if (dr > 0 && dz > 0)
                    {
                        distance = Math.Sqrt(dr * dr + dz * dz);
                        normal = (radial * dr + axial * dz) / distance;
                    }
                    else if (dr > dz)
                    {
                        distance = dr;
                        normal = radial;
                    }
                    else
                    {
                        distance = dz;
                        normal = axial;
                    }

                    return distance < maxDistance;
                }

                case ShapeKind.Mesh:
                {
                    if (Bvh == null || !Bvh.ClosestPoint(q, TwoSided ? maxDistance : maxDistance + 0.05, out var c, out var fn, out double dist)) return false;   // [acik-kabuk] no inside to look for behind a surface
                    var d = q - c;
                    bool inside = !TwoSided && fn.Dot(d) < 0;
                    if (!inside && dist >= maxDistance) return false;
                    distance = inside ? -dist : dist;
                    normal = dist > 1e-9 ? (inside ? -d / dist : d / dist) : fn;
                    if (inside && (normal.Dot(fn) < 0.3)) normal = fn;
                    return true;
                }

                default:
                {
                    if (Planes.Length == 0) return false;
                    double best = double.NegativeInfinity;
                    int bi = -1;
                    bool beyond = false;
                    for (int i = 0; i < Planes.Length; i++)
                    {
                        double d = Planes[i].Distance(q);
                        if (cuts && Shared.Length > 0 && Shared[i])
                        {
                            if (d >= maxDistance) return false;
                            beyond |= d > 1e-9;   // [ince-dilim] past a cut
                            continue;
                        }

                        if (FloorPlane[i])
                        {
                            // Below a face that rests on the floor: the ground handles it.
                            if (d > 0) return false;
                            continue;
                        }

                        if (d > best)
                        {
                            best = d;
                            bi = i;
                            if (best >= maxDistance) return false;
                        }
                    }

                    if (bi < 0) return false;
                    distance = best;
                    normal = Planes[bi].Normal;
                    if (beyond)
                    {
                        // [ince-dilim] the next piece answers for it, unless this one's own face is what it is nearest to: a ball at the foot
                        // of a ramp touches it while its middle is still over the floor
                        if (best <= 1e-9) return false;
                        if (OverFace(q - normal * best, bi)) return true;
                        if (!PhysicsScene.NearestPoints(this, Vec3.Zero, Quat.Identity, APoint, q, Quat.Identity, out var foot, out _)) return false;
                        for (int i = 0; i < Planes.Length; i++)
                            if (Shared[i] && Planes[i].Distance(foot) > -1e-7) return false;
                        distance = (q - foot).Length;
                        if (!(distance > 1e-12)) return false;
                        normal = (q - foot) / distance;
                        return distance < maxDistance;
                    }

                    if (best <= 1e-9 || OverFace(q - normal * best, bi)) return true;
                    // [keskin-govde] outside past an edge or a corner: the furthest plane is nearer than the solid, by any amount
                    // off a sharp edge (a ball 4.5 mm from a wedge's tip was told it was 46 mm inside, and pushed). Its nearest point.
                    if (!PhysicsScene.NearestPoints(this, Vec3.Zero, Quat.Identity, APoint, q, Quat.Identity, out var at, out _)) return true;
                    var off = q - at;
                    double away = off.Length;
                    if (away <= best) return true;   // (a hull's contact corners may be fewer than its own: never nearer than its planes)
                    distance = away;
                    normal = off / away;
                    return away < maxDistance;
                }
            }
        }

        private CollisionShape? _core;
        private double _skin;

        /// <summary>[en-yakin] The solid a little inside this one (a ball's middle; a box, a cylinder or a hull a millimetre in, a fifth of its thinnest side at most), and how far in: none for a flat hull.</summary>
        internal CollisionShape Core
        {
            get
            {
                if (_core != null) return _core;
                if (_grownFrom is { } drawn)
                {
                    // [isi-genlesme] a grown hull's is the drawn one's, grown alike
                    var inner = drawn.Core;
                    if (ReferenceEquals(inner, drawn)) return _core = this;
                    _skin = drawn._skin * _grownBy;
                    return _core = inner.Grown(_grownBy)!;
                }

                if (Kind == ShapeKind.ConvexHull) return _core = HullCore(out _skin);
                if (Rings != null) return _core = TurnedCore(out _skin);
                double thin = Kind == ShapeKind.Box ? Math.Min(HalfExtents.X, Math.Min(HalfExtents.Y, HalfExtents.Z)) : Kind == ShapeKind.Cylinder ? Math.Min(Radius, HalfHeight) : 0;
                double skin = Math.Min(1e-3, 0.4 * thin);
                var core = Kind switch
                {
                    ShapeKind.Sphere => APoint,
                    ShapeKind.Box => Box(new Vec3(HalfExtents.X - skin, HalfExtents.Y - skin, HalfExtents.Z - skin) * 2),
                    ShapeKind.Cylinder => Cylinder(Radius - skin, 2 * (HalfHeight - skin)),
                    _ => this
                };
                _skin = Kind == ShapeKind.Sphere ? Radius : skin;
                return _core = core;
            }
        }

        internal double Skin => Core == null ? 0 : _skin;

        /// <summary>
        /// [kenar-govde] A hull with every face moved in by <paramref name="skin"/>, so its edges run as the hull's own do. Its
        /// corners come of the dual: seen from a point inside, a face n·x = d is the point n/d, and each face of those points'
        /// hull is a corner of this one.
        /// </summary>
        private CollisionShape HullCore(out double skin)
        {
            skin = 0;
            if (Planes.Length < 4 || Verts.Length < 4) return this;
            var middle = Vec3.Zero;
            foreach (var v in Verts) middle += v;
            middle /= Verts.Length;
            double thin = double.PositiveInfinity;
            // [ince-dilim] a cut is no surface: the core goes up to it, or near a ridge the cores of the two pieces each pointed to the other
            bool Cut(int i) => Shared.Length > 0 && Shared[i];
            for (int i = 0; i < Planes.Length; i++)
            {
                double inside = -Planes[i].Distance(middle);
                if (!(inside > 1e-6)) return this;
                if (!Cut(i)) thin = Math.Min(thin, inside);
            }

            if (double.IsPositiveInfinity(thin)) return this;
            double deep = Math.Min(1e-3, 0.4 * thin);
            var dual = new Vec3[Planes.Length];
            for (int i = 0; i < dual.Length; i++) dual[i] = Planes[i].Normal / (-Planes[i].Distance(middle) - (Cut(i) ? 0 : deep));
            var hull = Mechanics.ConvexHull.Compute(dual);
            if (hull.IsDegenerate) return this;
            var core = new CollisionShape(ShapeKind.ConvexHull) { Planes = new HullPlane[Planes.Length], FloorPlane = new bool[Planes.Length] };
            for (int i = 0; i < Planes.Length; i++) core.Planes[i] = new HullPlane(Planes[i].Normal, Planes[i].Offset - (Cut(i) ? 0 : deep));
            var corners = new System.Collections.Generic.List<Vec3>();
            foreach (var f in hull.Planes)
                if (f.Offset > 1e-12) corners.Add(middle + f.Normal / f.Offset);
            if (corners.Count < 4) return this;
            // [ince-dilim] a sliver's dual is a thousand times longer one way than another, and the hull of it may leave a face out: the core
            // then reached out of its solid, and a ball on the plate met an edge 4 mm away
            foreach (var v in corners)
                foreach (var f in core.Planes)
                    if (f.Distance(v) > 1e-6) return this;
            core.Verts = corners.ToArray();
            core.Caster = new bool[core.Verts.Length];
            foreach (var v in core.Verts) core.BoundingRadius = Math.Max(core.BoundingRadius, v.Length);
            core.Enclose(core.Verts);
            skin = deep;
            return core;
        }

        /// <summary>A point as a solid, for the distance to one.</summary>
        private static readonly CollisionShape APoint = new CollisionShape(ShapeKind.Sphere) { Radius = 0 };

        /// <summary>A point on a face's plane lies on the face: no other face has it outside.</summary>
        private bool OverFace(Vec3 p, int face)
        {
            for (int i = 0; i < Planes.Length; i++)
                if (i != face && Planes[i].Distance(p) > 1e-7) return false;
            return true;
        }

        /// <summary>Deepest point of a round shape in direction <paramref name="dir"/> (body frame).</summary>
        internal Vec3 Support(Vec3 dir)
        {
            switch (Kind)
            {
                case ShapeKind.Sphere:
                    return dir.Normalized() * Radius;
                case ShapeKind.Cylinder when Rings != null: return TurnedSupport(dir);
                case ShapeKind.Cylinder:
                {
                    var radial = new Vec3(dir.X, dir.Y, 0);
                    double len = radial.Length;
                    // [yatan-silindir] by the direction's own size: the apart test asks along the gap itself, and at a gap under
                    // a nanometre the rim was left out, the cylinder was taken a radius thinner and proved that far apart
                    var rim = len > 1e-9 * dir.Length ? radial * (Radius / len) : Vec3.Zero;
                    return rim + new Vec3(0, 0, dir.Z >= 0 ? HalfHeight : -HalfHeight);
                }

                case ShapeKind.Box:
                    return new Vec3(dir.X >= 0 ? HalfExtents.X : -HalfExtents.X, dir.Y >= 0 ? HalfExtents.Y : -HalfExtents.Y,
                        dir.Z >= 0 ? HalfExtents.Z : -HalfExtents.Z);
                default:
                {
                    var best = Vec3.Zero;
                    double bd = double.NegativeInfinity;
                    foreach (var v in Verts)
                    {
                        double d = v.Dot(dir);
                        if (d > bd)
                        {
                            bd = d;
                            best = v;
                        }
                    }

                    return best;
                }
            }
        }

        /// <summary>
        /// Contact candidates of a cylinder toward direction <paramref name="dir"/> (body frame):
        /// the deepest rim point of each cap, plus rim samples when a cap faces the direction.
        /// </summary>
        /// <summary>
        /// Points of the tread line a cylinder lying on its side touches with: both edges and the middle. With the edges
        /// alone, a wheel turning on the spot stuck at one edge and slid at the other (two points cannot share the scrub
        /// of a turn), so a differential-drive robot turned about the inner edges, 26 % faster than its wheel spacing says;
        /// with the middle, the edges' scrub cancels and the wheel rolls about its centre line, as a tyre's patch does.
        /// </summary>
        internal const int TreadPoints = 3;

        internal int CylinderCandidates(Vec3 dir, Span<Vec3> output)
        {
            if (Tapers(dir)) return TurnedCandidates(dir, output);
            int n = 0;
            var radial = new Vec3(dir.X, dir.Y, 0);
            double len = radial.Length;
            double dl = dir.Length;
            if (len > 1e-6 * Math.Max(dl, 1e-12))
            {
                var rim = radial * (Radius / len);
                output[n++] = rim + new Vec3(0, 0, HalfHeight);
                output[n++] = rim + new Vec3(0, 0, -HalfHeight);
                output[n++] = rim;   // [phys] the middle of the tread
            }

            // Caps facing the direction (upright cylinder on a face): a ring of samples for a stable support.
            if (Math.Abs(dir.Z) > 0.2 * dl)
            {
                double z = dir.Z > 0 ? HalfHeight : -HalfHeight;
                for (int i = 0; i < 6; i++)
                {
                    double a = i * Math.PI / 3;
                    output[n++] = new Vec3(Radius * Math.Cos(a), Radius * Math.Sin(a), z);
                }
            }

            return n;
        }

        /// <summary>
        /// [yuvarlanan-para] Which of <see cref="CylinderCandidates"/>'s rim samples lies beside the lowest rim point (<paramref name="lowest"/>), and says over again what that says: -1 for none.
        /// They turn with the body: on a coin rolling on its rim one after the other came down past the place it stands on, at 30 mm/s, was taken for a blow, and the coin hopped.
        /// Standing on its end all of them hold it, and which way it leans is chance.
        /// </summary>
        internal int BesideLowest(Vec3 dir, out int lowest)
        {
            lowest = dir.Z > 0 ? 0 : 1;
            double len = Math.Sqrt(dir.X * dir.X + dir.Y * dir.Y), dl = dir.Length;
            if (!(Math.Abs(dir.Z) > 0.2 * dl) || !(len * Radius > 5e-6 * dl)) return -1;
            bool tapers = Tapers(dir);
            if (tapers) lowest = 3;
            return (tapers ? 4 : 3) + ((int)Math.Round(Math.Atan2(dir.Y, dir.X) * 3 / Math.PI) + 6) % 6;
        }

        /// <summary>
        /// [tel-ucuz] <see cref="SignedDistance"/> of an open surface (<see cref="TwoSided"/>), asked of the triangles kept near the
        /// place alone.
        /// </summary>
        internal bool SurfaceDistance(MeshBvh.NearSet near, Vec3 q, double maxDistance, out double distance, out Vec3 normal)
        {
            normal = Vec3.UnitZ;
            if (!Bvh!.ClosestAmong(near, q, maxDistance, out var c, out var face, out distance) || distance >= maxDistance) return false;
            normal = distance > 1e-9 ? (q - c) / distance : face;
            return true;
        }

        /// <summary>Ray in the body frame; returns the entry distance and outward normal.</summary>
        internal bool RaycastLocal(Vec3 o, Vec3 d, double maxDistance, out double t, out Vec3 n)
        {
            t = 0;
            n = Vec3.UnitZ;
            // [perf] A ray that passes outside the sphere holding the whole solid misses it.
            if (Kind == ShapeKind.ConvexHull || Kind == ShapeKind.Points || Kind == ShapeKind.Mesh)
            {
                double dd = d.LengthSquared;
                if (dd > 0)
                {
                    double along = Math.Max(0, Math.Min(maxDistance, (LocalCentre - o).Dot(d) / dd));
                    double radius = LocalRadius;
                    if ((o + d * along - LocalCentre).LengthSquared > radius * radius) return false;
                    if (!RayMeetsBox(o, d, maxDistance)) return false;
                }
            }

            switch (Kind)
            {
                case ShapeKind.Sphere:
                {
                    double b = o.Dot(d), c = o.LengthSquared - Radius * Radius;
                    if (c > 0 && b > 0) return false;
                    double disc = b * b - c;
                    if (disc < 0) return false;
                    t = Math.Max(0, -b - Math.Sqrt(disc));
                    if (t > maxDistance) return false;
                    n = (o + d * t).Normalized();
                    return true;
                }

                case ShapeKind.Box:
                    return RayPlanes(o, d, maxDistance, out t, out n);
                case ShapeKind.Cylinder:
                {
                    double best = double.PositiveInfinity;
                    var bn = Vec3.UnitZ;
                    // Side
                    double a = d.X * d.X + d.Y * d.Y;
                    if (a > 1e-14)
                    {
                        double b = o.X * d.X + o.Y * d.Y, c = o.X * o.X + o.Y * o.Y - Radius * Radius;
                        double disc = b * b - a * c;
                        if (disc >= 0)
                        {
                            double ts = (-b - Math.Sqrt(disc)) / a;
                            if (ts >= 0)
                            {
                                var p = o + d * ts;
                                if (Math.Abs(p.Z) <= HalfHeight && ts < best)
                                {
                                    best = ts;
                                    bn = new Vec3(p.X, p.Y, 0).Normalized();
                                }
                            }
                        }
                    }

                    // Caps
                    if (Math.Abs(d.Z) > 1e-14)
                    {
                        for (int cap = 0; cap < 2; cap++)   // [perf] both caps without an array per ray
                        {
                            double z = cap == 0 ? HalfHeight : -HalfHeight;
                            double tc = (z - o.Z) / d.Z;
                            if (tc < 0 || tc >= best) continue;
                            if ((z > 0 && d.Z > 0) || (z < 0 && d.Z < 0)) continue;
                            var p = o + d * tc;
                            if (p.X * p.X + p.Y * p.Y <= Radius * Radius)
                            {
                                best = tc;
                                bn = new Vec3(0, 0, Math.Sign(z));
                            }
                        }
                    }

                    if (o.X * o.X + o.Y * o.Y <= Radius * Radius && Math.Abs(o.Z) <= HalfHeight) best = 0;
                    if (best > maxDistance) return false;
                    t = best;
                    n = bn;
                    return true;
                }

                case ShapeKind.Mesh:
                    if (Bvh != null && Bvh.Raycast(o, d, maxDistance, out var hit))
                    {
                        t = hit.Distance;
                        n = TwoSided && hit.Normal.Dot(d) > 0 ? hit.Normal * -1.0 : hit.Normal;   // [acik-kabuk] the side the ray came from
                        return true;
                    }

                    return false;
                default:
                    return Planes.Length > 0 && RayPlanes(o, d, maxDistance, out t, out n);
            }
        }

        private bool RayPlanes(Vec3 o, Vec3 d, double maxDistance, out double t, out Vec3 n)
        {
            double tEnter = 0, tExit = maxDistance;
            n = Vec3.UnitZ;
            t = 0;
            bool entered = false;
            for (int i = 0; i < Planes.Length; i++)
            {
                var pl = Planes[i];
                double denom = pl.Normal.Dot(d), dist = pl.Distance(o);
                if (Math.Abs(denom) < 1e-14)
                {
                    if (dist > 0) return false;
                    continue;
                }

                double ti = -dist / denom;
                if (denom < 0)
                {
                    if (ti > tEnter)
                    {
                        tEnter = ti;
                        n = pl.Normal;
                        entered = true;
                    }
                }
                else if (ti < tExit)
                {
                    tExit = ti;
                }

                if (tEnter > tExit) return false;
            }

            if (!entered && Planes.Length > 0)
            {
                // Origin inside the solid.
                tEnter = 0;
            }

            t = tEnter;
            return t <= maxDistance;
        }
    }
}
