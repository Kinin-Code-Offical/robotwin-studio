using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[carpisma-denetim] A round hole of a part's model and what its collision shape leaves of it (world frame, m).</summary>
    public sealed record ShapeHole(double Diameter, double Depth, double Clear, Vec3 Point, Vec3 Axis)
    {
        /// <summary>A pin that goes into the model's hole does not go into the one the physics has (a round wall of flat faces leaves a little less than the circle).</summary>
        public bool Blocked => Clear < 0.8 * Diameter;
    }

    /// <summary>
    /// [carpisma-denetim] What the physics collides for a part beside the part's own model: the shape's kind and how many convex
    /// pieces it is, both volumes (m³), how far the shape stands out of the model and where, how far the model stands out of the
    /// shape (m), and the model's holes.
    /// </summary>
    public sealed record ShapeAudit(string Object, string Shape, int Pieces, double ModelVolume, double ShapeVolume, double ShapeBeyond, Vec3 ShapeBeyondAt,
        double ModelBeyond, IReadOnlyList<ShapeHole> Holes)
    {
        public double Ratio => ModelVolume > 0 ? ShapeVolume / ModelVolume : double.NaN;
    }

    /// <summary>[carpisma-denetim] Two parts fixed to each other that stand apart (m): what holds them is in the air.</summary>
    public sealed record AssemblyGap(string A, string B, double Gap, Vec3 PointA, Vec3 PointB);

    /// <summary>
    /// [carpisma-denetim] Does what collides look like what is seen? A part's collision shape is its model in convex pieces, or one
    /// solid: a hole the pieces closed takes no pin, a tab they left out meets nothing. Measured on the solids the physics really has.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>
        /// A part's collision shape against its model; null for a part with no model of its own (a box, a cylinder, a ball are their
        /// own shape), one that bends, and one whose own triangles collide.
        /// </summary>
        public ShapeAudit? AuditShape(WorldObject o, IWorldGeometry geometry)
        {
            if (PoseOf(o.Id) is not { } pose || geometry.MeshOf(o) is not { TriangleCount: > 0 } local) return null;
            var bodies = BodiesOf(o.Id);
            if (bodies.Count != 1 || bodies[0].EffectiveShape is not { HasSolid: true } whole || !bodies[0].Collides) return null;
            var body = bodies[0];
            var shapes = body.Pieces is { Length: > 0 } pieces ? pieces : new[] { whole };
            if (shapes.Any(s => s.Kind == ShapeKind.Mesh)) return null;

            // everything in the body's own frame
            var q = body.Orientation.Conjugate;
            Vec3 Own(Vec3 p) => q.Rotate(pose.Position + pose.Orientation.Rotate(p) - body.Position);
            var mesh = new MeshModel();
            mesh.Vertices.AddRange(local.Vertices.Select(Own));
            mesh.Indices.AddRange(local.Indices);
            double size = (local.Bounds.Max - local.Bounds.Min).Length, far = 2 * size;
            double Outside(Vec3 p) => body.SignedDistanceSolid(whole, p, far, out double d, out _) ? d : far;

            double model = Math.Abs(CollisionFit.EnclosedVolume(mesh.Vertices, mesh.Indices)), hull = CollisionFit.HullVolume(mesh.Vertices);
            bool closed = model > 0 && model <= 1.05 * hull;
            if (!closed) model = hull;   // an open sheet encloses nothing: its hull stands for it

            var solid = new MeshObstacle(mesh);
            double beyond = 0;
            var at = Vec3.Zero;
            foreach (var s in shapes)
                foreach (var p in SamplesOf(s))
                {
                    if (closed && solid.Contains(p)) continue;   // a face between two pieces, in the part's own material
                    if (!solid.Bvh.ClosestPoint(p, far, out _, out _, out double d) || d <= beyond || Outside(p) < -1e-6 * size) continue;
                    (beyond, at) = (d, p);
                }

            double left = 0;
            int step = Math.Max(1, mesh.Vertices.Count / 4000);
            for (int i = 0; i < mesh.Vertices.Count; i += step) left = Math.Max(left, Outside(mesh.Vertices[i]));

            var holes = new List<ShapeHole>();
            foreach (var h in HoleFinder.Find(mesh))
            {
                const int n = 12;
                double clear = h.Radius;
                for (int i = 0; i <= n; i++) clear = Math.Min(clear, Outside(h.Center + h.Axis * (h.Depth * 0.9 * ((double)i / n - 0.5))));
                holes.Add(new ShapeHole(h.Diameter, h.Depth, 2 * Math.Max(0, clear), body.ToWorld(h.Center), body.Orientation.Rotate(h.Axis)));
            }

            string kind = shapes.Length > 1 ? "pieces" : CollisionShapeOf(o) == "box" ? "box" : whole.Kind switch { ShapeKind.Box => "box", ShapeKind.Sphere => "sphere", ShapeKind.Cylinder => "cylinder", _ => "hull" };
            return new ShapeAudit(o.Id, kind, shapes.Length, model, VolumeOf(shapes, Outside), beyond, body.ToWorld(at), left, holes);
        }

        /// <summary>The volume of a body's solids together: one's own, several's counted on a grid where they overlap.</summary>
        private static double VolumeOf(CollisionShape[] shapes, Func<Vec3, double> outside)
        {
            if (shapes.Length == 1) return shapes[0].Volume;
            var lo = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue);
            var hi = lo * -1;
            foreach (var v in shapes.SelectMany(s => s.Vertices))
            {
                lo = new Vec3(Math.Min(lo.X, v.X), Math.Min(lo.Y, v.Y), Math.Min(lo.Z, v.Z));
                hi = new Vec3(Math.Max(hi.X, v.X), Math.Max(hi.Y, v.Y), Math.Max(hi.Z, v.Z));
            }

            // the pieces' own volumes, less the share of what they hold that more than one of them does
            const int n = 24;
            var size = hi - lo;
            double once = 0, held = 0;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                    for (int k = 0; k < n; k++)
                    {
                        var p = lo + new Vec3(size.X * (i + 0.5) / n, size.Y * (j + 0.5) / n, size.Z * (k + 0.5) / n);
                        if (outside(p) > 0) continue;
                        once++;
                        foreach (var s in shapes) if (s.SignedDistance(p, 1e-9, out double d, out _) && d <= 0) held++;
                    }

            return shapes.Sum(s => s.Volume) * (held > 0 ? once / held : 1);
        }

        /// <summary>Points over a convex solid's surface: each triangle of its faces at its corners, its edges' middles and its own.</summary>
        private static IEnumerable<Vec3> SamplesOf(CollisionShape s)
        {
            if (s.Kind == ShapeKind.Sphere)
            {
                for (int i = 0; i < 200; i++)
                {
                    double z = 1 - 2.0 * (i + 0.5) / 200, r = Math.Sqrt(1 - z * z), a = i * Math.PI * (3 - Math.Sqrt(5));
                    yield return s.LocalCentre + new Vec3(r * Math.Cos(a), r * Math.Sin(a), z) * s.Radius;
                }

                yield break;
            }

            if (MeshOf(s) is not { } m) yield break;
            for (int t = 0; t + 2 < m.Indices.Count; t += 3)
            {
                Vec3 a = m.Vertices[m.Indices[t]], b = m.Vertices[m.Indices[t + 1]], c = m.Vertices[m.Indices[t + 2]];
                yield return a;
                yield return (a + b) * 0.5;
                yield return (b + c) * 0.5;
                yield return (c + a) * 0.5;
                yield return (a + b + c) * (1.0 / 3);
            }
        }

        /// <summary>The gap between two bodies' solids and their nearest points, piece by piece (0 where they meet).</summary>
        internal static (double Gap, Vec3 OnA, Vec3 OnB) GapBetween(IEnumerable<SceneBody> a, IEnumerable<SceneBody> b)
        {
            var best = (Gap: double.PositiveInfinity, OnA: Vec3.Zero, OnB: Vec3.Zero);
            var others = b.SelectMany(SupportsOf).ToList();
            foreach (var x in a.SelectMany(SupportsOf))
                foreach (var y in others)
                {
                    var gap = ConvexDistance.Between(x.Points, y.Points);
                    double d = gap.Overlapping ? 0 : Math.Max(0, gap.Distance - x.Radius - y.Radius);
                    if (d >= best.Gap) continue;
                    var dir = gap.OnB - gap.OnA;
                    var n = dir.Length > 1e-12 ? dir * (1 / dir.Length) : Vec3.UnitZ;
                    best = (d, gap.OnA + n * x.Radius, gap.OnB - n * y.Radius);
                    if (d <= 0) return best;
                }

            return best;
        }

        /// <summary>Each convex solid of a body as points in the world and a radius round them (a ball: its centre and radius; a cylinder: its rims).</summary>
        private static IEnumerable<(List<Vec3> Points, double Radius)> SupportsOf(SceneBody b)
        {
            foreach (var s in b.Pieces is { Length: > 0 } pieces ? pieces : b.EffectiveShape is { } one ? new[] { one } : Array.Empty<CollisionShape>())
            {
                var pts = new List<Vec3>();
                if (s.Kind == ShapeKind.Sphere) pts.Add(b.ToWorld(s.LocalCentre));
                else if (s.Kind == ShapeKind.Cylinder)
                {
                    for (int k = 0; k < 48; k++)
                        foreach (double z in new[] { -s.HalfHeight, s.HalfHeight })
                            pts.Add(b.ToWorld(s.LocalCentre + new Vec3(s.Radius * Math.Cos(Math.PI * k / 24), s.Radius * Math.Sin(Math.PI * k / 24), z)));
                }
                else pts.AddRange((s.Vertices.Count > 0 || s.Mesh == null ? s.Vertices : s.Mesh.Vertices).Select(b.ToWorld));

                if (pts.Count > 0) yield return (pts, s.Kind == ShapeKind.Sphere ? s.Radius : 0);
            }
        }

        /// <summary>
        /// The parts fixed to each other whose solids stand more than <paramref name="least"/> (m) apart, the widest first.
        /// [ekransiz-govde] A part is measured whole: a box's joint holds its floor, and a wing on its rim was "52 mm off" the
        /// floor. Two parts with a third of the same rigid piece between them, touching both (a wing on the lid, a board on
        /// its spacer), are not apart.
        /// </summary>
        public IReadOnlyList<AssemblyGap> FixedGaps(double least = 0.001)
        {
            var result = new Dictionary<(string, string), AssemblyGap>();
            var whole = new Dictionary<string, List<SceneBody>>(StringComparer.OrdinalIgnoreCase);
            List<SceneBody> Whole(WorldObject o, SceneBody body)
            {
                if (!whole.TryGetValue(o.Id, out var bodies))
                    whole[o.Id] = bodies = _items.TryGetValue(o.Id, out var it) && SolidsOf(it).Where(Solid).ToList() is { Count: > 0 } all && all.Contains(body) ? all : new List<SceneBody> { body };
                return bodies;
            }

            // How far a leaded part's legs reach under its body, where the body here ends at the package (headless; the app's has them)
            double Legs(WorldObject o, List<SceneBody> bodies)
            {
                if (o.Kind != WorldObjectKind.Component || Models3D.ModelBody.Of(o) is not { } model || PoseOf(o.Id) is not { } at) return 0;
                double bottom = bodies.SelectMany(SupportsOf).SelectMany(s => s.Points).Min(x => at.Orientation.InverseRotate(x - at.Position).Z);
                return Math.Max(0, bottom - model.Min.Z);
            }

            foreach (var j in Scene.Joints)
            {
                if (j.Kind != JointKind.Fixed || !j.Enabled || j.Broken || j.B == null || _shellJoints.Contains(j)) continue;
                if (j.A.Tag is not WorldObject a || j.B.Tag is not WorldObject b || ReferenceEquals(a, b) || !Solid(j.A) || !Solid(j.B)) continue;
                var key = string.CompareOrdinal(a.Id, b.Id) < 0 ? (a.Id, b.Id) : (b.Id, a.Id);
                if (result.ContainsKey(key)) continue;
                List<SceneBody> ofA = Whole(a, j.A), ofB = Whole(b, j.B);
                var (gap, onA, onB) = GapBetween(ofA, ofB);
                if (gap <= least || double.IsInfinity(gap) || gap <= least + Math.Max(Legs(a, ofA), Legs(b, ofB))) continue;
                bool between = FixedSet(j.A).Where(x => x.Tag is WorldObject o && !ReferenceEquals(o, a) && !ReferenceEquals(o, b) && Solid(x))
                    .Select(x => (WorldObject)x.Tag!).Distinct()
                    .Any(o => _items.TryGetValue(o.Id, out var it) && Whole(o, it.Body) is var third && GapBetween(third, ofA).Gap <= least && GapBetween(third, ofB).Gap <= least);
                if (!between) result[key] = new AssemblyGap(a.Id, b.Id, gap, onA, onB);
            }

            return result.Values.OrderByDescending(g => g.Gap).ToList();
        }
    }
}
