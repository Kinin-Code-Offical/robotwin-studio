using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// Collision filtering inside assemblies and detection of parts that start inside each other.
    /// Only parts that are joined directly, or through a single intermediate body (a wheel on a
    /// motor's shaft rotor, two parts screwed onto the same plate) skip collisions with each other;
    /// everything else in an assembly collides like in the real world, so a wheel cannot pass
    /// through the chassis it is mounted under. [collide] A joint set to collide its parts
    /// (WorldJoint.CollideConnected) is no link here: its two parts collide, and the hops do not
    /// pass through it.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>Joint hops within which two bodies of one assembly do not collide.</summary>
        public const int NoCollideHops = 2;

        private void FilterAssemblyCollisions()
        {
            var adjacency = new Dictionary<SceneBody, List<SceneBody>>();
            void Link(SceneBody a, SceneBody b)
            {
                if (!adjacency.TryGetValue(a, out var la)) adjacency[a] = la = new List<SceneBody>();
                if (!adjacency.TryGetValue(b, out var lb)) adjacency[b] = lb = new List<SceneBody>();
                la.Add(b);
                lb.Add(a);
            }

            foreach (var j in Scene.Joints)
            {
                if (_shellJoints.Contains(j)) continue;   // [shell] walls collide with what sits inside
                if (j.CollideConnected) continue;   // [collide] its parts collide with each other
                if (j.B != null) Link(j.A, j.B);
            }

            var seen = new HashSet<(SceneBody, SceneBody)>();
            foreach (var start in adjacency.Keys)
            {
                // Breadth-first up to NoCollideHops joints away.
                var depth = new Dictionary<SceneBody, int> { [start] = 0 };
                var queue = new Queue<SceneBody>();
                queue.Enqueue(start);
                while (queue.Count > 0)
                {
                    var b = queue.Dequeue();
                    int d = depth[b];
                    if (d == NoCollideHops) continue;
                    foreach (var n in adjacency[b])
                    {
                        if (depth.ContainsKey(n)) continue;
                        depth[n] = d + 1;
                        queue.Enqueue(n);
                    }
                }

                foreach (var other in depth.Keys)
                {
                    if (ReferenceEquals(other, start)) continue;
                    // [ayni-ozet] in the order they are come to: which of the two came first followed where they lay in memory, and two loads
                    // of one world were not the same state
                    if (!seen.Contains((other, start)) && seen.Add((start, other))) Scene.NoCollide.Add((start, other));
                }
            }
        }

        /// <summary>[montaj-ici] The part's key that keeps its whole assembly from colliding with itself ("off").</summary>
        public const string AssemblyCollisionKey = "collision.assembly";

        /// <summary>
        /// [carpisma-sekli] How a part collides, when it is told ("collision.shape"): <c>none</c> (it meets nothing, the floor
        /// neither; its mass counts and its joints hold), <c>hull</c> (its model's hull, one convex shape), <c>box</c> (its model's
        /// bounding box) or <c>pieces</c> (a closed model cut into convex pieces). Not told, a closed model is cut into pieces and an
        /// open one is its hull. Its mass and inertia are its model's whichever it is.
        /// </summary>
        public const string CollisionShapeKey = "collision.shape";

        /// <summary>The shapes a part may be told to collide as.</summary>
        public static IReadOnlyList<string> CollisionShapes { get; } = new[] { "none", "hull", "box", "pieces" };

        /// <summary>What a part is told to collide as: one of <see cref="CollisionShapes"/>, or empty (as its model is).</summary>
        public static string CollisionShapeOf(WorldObject o)
        {
            if (!o.Parameters.TryGetValue(CollisionShapeKey, out var told) || told == null) return string.Empty;
            string t = told.Trim().ToLowerInvariant();
            return CollisionShapes.Contains(t) ? t : string.Empty;
        }

        /// <summary>Whether <paramref name="o"/>'s assembly is told not to collide with itself.</summary>
        public static bool AssemblyQuiet(WorldObject o) => o.Parameters.TryGetValue(AssemblyCollisionKey, out var v) && v == "off";

        /// <summary>
        /// [montaj-ici] The parts joined to <paramref name="o"/> through any joints, either way round, itself included: its assembly.
        /// </summary>
        public static List<WorldObject> AssemblyOf(WorldDocument world, WorldObject o)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { o.Id };
            var result = new List<WorldObject> { o };
            var queue = new Queue<string>();
            queue.Enqueue(o.Id);
            while (queue.Count > 0)
            {
                string id = queue.Dequeue();
                foreach (var j in world.Joints)
                {
                    string? other = string.Equals(j.ObjectA, id, StringComparison.OrdinalIgnoreCase) ? j.ObjectB
                        : string.Equals(j.ObjectB, id, StringComparison.OrdinalIgnoreCase) ? j.ObjectA : null;
                    if (other == null || !seen.Add(other) || world.Find(other) is not { } next) continue;
                    result.Add(next);
                    queue.Enqueue(other);
                }
            }

            return result;
        }

        /// <summary>
        /// [montaj-ici] An assembly told not to collide with itself (any of its parts set so, the inspector's switch): none of its
        /// parts collide with each other, however many joints apart, as the layers and their matrix could do only with a layer of
        /// its own; with the floor, the walls and everything else they collide as before. A car whose body panels stand a little
        /// into its wheels runs, which the two-joint rule would have stopped.
        /// </summary>
        private void QuietAssemblies(WorldDocument world)
        {
            var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seen = new HashSet<(SceneBody, SceneBody)>(Scene.NoCollide);
            foreach (var o in world.Objects)
            {
                if (!AssemblyQuiet(o) || done.Contains(o.Id)) continue;
                var bodies = new List<SceneBody>();
                foreach (var m in AssemblyOf(world, o))
                {
                    done.Add(m.Id);
                    if (!_items.TryGetValue(m.Id, out var it)) continue;
                    foreach (var b in SolidsOf(it))
                        if (!bodies.Contains(b)) bodies.Add(b);
                    if (it.Rotor != null && !bodies.Contains(it.Rotor)) bodies.Add(it.Rotor);   // a motor's shaft, a servo's horn
                }

                for (int x = 0; x < bodies.Count; x++)
                    for (int y = x + 1; y < bodies.Count; y++)
                    {
                        var key = (bodies[x], bodies[y]);
                        if (!seen.Contains(key) && !seen.Contains((key.Item2, key.Item1)) && seen.Add(key)) Scene.NoCollide.Add(key);
                    }
            }
        }

        /// <summary>
        /// Pairs of objects whose collision shapes overlap by more than <paramref name="tolerance"/> (m)
        /// although they are meant to collide — e.g. a wheel placed inside the chassis. Uses oriented
        /// bounding boxes of the collision shapes (separating-axis test) and reports the overlap depth.
        /// </summary>
        public IReadOnlyList<(string A, string B, double Depth)> FindInterpenetrations(double tolerance = 0.0005)
        {
            var result = new List<(string, string, double)>();
            var ignore = new HashSet<(SceneBody, SceneBody)>();
            foreach (var (a, b) in Scene.NoCollide)
            {
                ignore.Add((a, b));
                ignore.Add((b, a));
            }

            var list = _items.Values.Where(i => i.Body.Collides && i.Body.EffectiveShape != null).ToList();
            for (int x = 0; x < list.Count; x++)
            {
                for (int y = x + 1; y < list.Count; y++)
                {
                    var a = list[x].Body;
                    var b = list[y].Body;
                    if (a.IsStatic && b.IsStatic) continue;
                    // [perf] solids whose bounding spheres miss each other cannot overlap (600 objects: 180 000 pairs)
                    double reach = a.EffectiveShape!.BoundingRadius + b.EffectiveShape!.BoundingRadius + tolerance;
                    if ((a.Position - b.Position).LengthSquared > reach * reach) continue;
                    if (ignore.Contains((a, b))) continue;
                    double depth = ObbOverlap(a, b);
                    if (depth > tolerance) depth = Math.Min(depth, ShapeOverlap(a, b));   // boxes overlap; do the shapes?
                    if (depth > tolerance) result.Add((list[x].Object.Id, list[y].Object.Id, depth));
                }
            }

            return result;
        }

        /// <summary>Boxes of a body: one per convex piece of a concave body (a tray's floor and walls), else one.</summary>
        private static List<(Vec3 C, Vec3[] Axes, Vec3 Half)> Obbs(SceneBody body)
        {
            if (body.Pieces is not { Length: > 0 } pieces) return new List<(Vec3, Vec3[], Vec3)> { Obb(body) };
            var q = body.Orientation;
            var axes = new[] { q.Rotate(Vec3.UnitX), q.Rotate(Vec3.UnitY), q.Rotate(Vec3.UnitZ) };
            var list = new List<(Vec3, Vec3[], Vec3)>(pieces.Length);
            foreach (var p in pieces)
            {
                if (p.Vertices.Count == 0) continue;
                var lo = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue);
                var hi = new Vec3(double.MinValue, double.MinValue, double.MinValue);
                foreach (var v in p.Vertices)
                {
                    lo = new Vec3(Math.Min(lo.X, v.X), Math.Min(lo.Y, v.Y), Math.Min(lo.Z, v.Z));
                    hi = new Vec3(Math.Max(hi.X, v.X), Math.Max(hi.Y, v.Y), Math.Max(hi.Z, v.Z));
                }

                list.Add((body.Position + q.Rotate((lo + hi) * 0.5), axes, (hi - lo) * 0.5));
            }

            return list;
        }

        private static (Vec3 C, Vec3[] Axes, Vec3 Half) Obb(SceneBody body)
        {
            var s = body.EffectiveShape!;
            if (s.Kind == ShapeKind.ConvexHull && s.Vertices.Count >= 4)
            {
                // A part shaped by its model: the tight box around its hull in the body frame.
                var lo = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue);
                var hi = new Vec3(double.MinValue, double.MinValue, double.MinValue);
                foreach (var v in s.Vertices)
                {
                    lo = new Vec3(Math.Min(lo.X, v.X), Math.Min(lo.Y, v.Y), Math.Min(lo.Z, v.Z));
                    hi = new Vec3(Math.Max(hi.X, v.X), Math.Max(hi.Y, v.Y), Math.Max(hi.Z, v.Z));
                }

                var bq = body.Orientation;
                return (body.Position + bq.Rotate((lo + hi) * 0.5), new[] { bq.Rotate(Vec3.UnitX), bq.Rotate(Vec3.UnitY), bq.Rotate(Vec3.UnitZ) }, (hi - lo) * 0.5);
            }

            Vec3 half = s.Kind switch
            {
                ShapeKind.Box => s.HalfExtents,
                ShapeKind.Sphere => new Vec3(s.Radius, s.Radius, s.Radius),
                ShapeKind.Cylinder => new Vec3(s.Radius, s.Radius, s.HalfHeight),
                _ => s.HalfExtents.LengthSquared > 0 ? s.HalfExtents : new Vec3(s.BoundingRadius, s.BoundingRadius, s.BoundingRadius)
            };
            var q = body.Orientation;
            return (body.Position, new[] { q.Rotate(Vec3.UnitX), q.Rotate(Vec3.UnitY), q.Rotate(Vec3.UnitZ) }, half);
        }

        /// <summary>Penetration depth of two oriented boxes (0 when separated), minimum over the 15 SAT axes.</summary>
        private static double ObbOverlap(SceneBody ba, SceneBody bb)
        {
            double worst = 0;
            foreach (var a in Obbs(ba))
            {
                foreach (var b in Obbs(bb)) worst = Math.Max(worst, BoxOverlap(a, b));
            }

            return worst;
        }

        /// <summary>Directions spread evenly over the sphere (a Fibonacci lattice), for separating the shapes themselves.</summary>
        private static readonly Vec3[] Directions = Enumerable.Range(0, 128).Select(i =>
        {
            double z = 1 - (2 * i + 1) / 256.0, r = Math.Sqrt(1 - z * z), t = i * Math.PI * (3 - Math.Sqrt(5));
            return new Vec3(r * Math.Cos(t), r * Math.Sin(t), z);
        }).ToArray();

        private static IReadOnlyList<CollisionShape> Convex(SceneBody b) =>
            b.Pieces is { Length: > 0 } p ? p : b.EffectiveShape is { } s ? new[] { s } : Array.Empty<CollisionShape>();

        /// <summary>
        /// How deep two bodies' own shapes (not their boxes) overlap: the least overlap of their extents over the bodies'
        /// axes, their cross products and 128 directions round the sphere; 0 as soon as one separates them. A pillow
        /// block's base passing under a neighbouring shaft is clear, though its box is not.
        /// </summary>
        private static double ShapeOverlap(SceneBody a, SceneBody b)
        {
            var sa = Convex(a);
            var sb = Convex(b);
            if (sa.Count == 0 || sb.Count == 0) return ObbOverlap(a, b);
            var qa = a.Orientation;
            var qb = b.Orientation;
            var axes = new List<Vec3>(Directions.Length + 15);
            var ua = new[] { qa.Rotate(Vec3.UnitX), qa.Rotate(Vec3.UnitY), qa.Rotate(Vec3.UnitZ) };
            var ub = new[] { qb.Rotate(Vec3.UnitX), qb.Rotate(Vec3.UnitY), qb.Rotate(Vec3.UnitZ) };
            axes.AddRange(ua);
            axes.AddRange(ub);
            foreach (var u in ua)
                foreach (var v in ub)
                    if (u.Cross(v) is var c && c.LengthSquared > 1e-10) axes.Add(c.Normalized());
            axes.AddRange(Directions);
            double Reach(SceneBody body, CollisionShape shape, Quat q, Vec3 n) => (body.Position + q.Rotate(shape.Support(q.Conjugate.Rotate(n)))).Dot(n);
            double worst = 0;
            foreach (var pa in sa)
            {
                foreach (var pb in sb)
                {
                    double min = double.PositiveInfinity;
                    foreach (var n in axes)
                    {
                        double overlap = Math.Min(Reach(a, pa, qa, n) + Reach(b, pb, qb, -n), Reach(b, pb, qb, n) + Reach(a, pa, qa, -n));
                        if (overlap <= 0)
                        {
                            min = 0;
                            break;
                        }

                        min = Math.Min(min, overlap);
                    }

                    worst = Math.Max(worst, min);
                }
            }

            return worst;
        }

        internal static double BoxOverlap((Vec3 C, Vec3[] Axes, Vec3 Half) a, (Vec3 C, Vec3[] Axes, Vec3 Half) b)
        {
            var d = b.C - a.C;
            double min = double.PositiveInfinity;
            IEnumerable<Vec3> Axes()
            {
                foreach (var u in a.Axes) yield return u;
                foreach (var v in b.Axes) yield return v;
                foreach (var u in a.Axes)
                {
                    foreach (var v in b.Axes)
                    {
                        var c = u.Cross(v);
                        if (c.LengthSquared > 1e-10) yield return c.Normalized();
                    }
                }
            }

            foreach (var axis in Axes())
            {
                double ra = a.Half.X * Math.Abs(a.Axes[0].Dot(axis)) + a.Half.Y * Math.Abs(a.Axes[1].Dot(axis)) + a.Half.Z * Math.Abs(a.Axes[2].Dot(axis));
                double rb = b.Half.X * Math.Abs(b.Axes[0].Dot(axis)) + b.Half.Y * Math.Abs(b.Axes[1].Dot(axis)) + b.Half.Z * Math.Abs(b.Axes[2].Dot(axis));
                double overlap = ra + rb - Math.Abs(d.Dot(axis));
                if (overlap <= 0) return 0;
                if (overlap < min) min = overlap;
            }

            return min;
        }
    }
}
