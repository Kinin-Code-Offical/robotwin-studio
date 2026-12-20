using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    public sealed partial class PhysicsScene
    {
        /// <summary>
        /// [isi-atis] The bodies as they stand now in a tree of boxes round their spheres, for many rays cast while nothing moves
        /// (the views between parts): a ray looks only at the bodies whose boxes it passes through instead of walking all of
        /// them. Each ray's answer is <see cref="Raycast"/>'s, bit for bit: the same tests on each body, the nearest kept, and of
        /// two at one distance the earlier in the scene's order, as that walk keeps it.
        /// </summary>
        internal BodyRays RaysAmongBodies() => new BodyRays(this);

        /// <summary>[gorus-artimli] The same among some of the bodies only (<paramref name="only"/>): what a ray meets of those.</summary>
        internal BodyRays RaysAmongBodies(Func<SceneBody, bool> only) => new BodyRays(this, only);

        internal sealed class BodyRays
        {
            private const int Leaf = 4;
            private const double Slack = 1e-9;   // m: a box a little larger than its sphere, so rounding never drops a body the walk would meet

            private readonly PhysicsScene _scene;
            private readonly SceneBody[] _body;          // the bodies a ray can meet, in the tree's order
            private readonly CollisionShape[] _shape;
            // [gorus-yayili] where each stood when the tree was built: a ray is tested against that, so the tree can be asked
            // in later steps as if the bodies had stood still (its boxes are of that moment too)
            private readonly Vec3[] _at;
            private readonly Quat[] _turn;
            private readonly int[] _order;               // each one's place in the scene's list
            private readonly Vec3[] _lo, _hi;            // each node's box
            private readonly int[] _left, _right;        // an inner node's two children
            private readonly int[] _first, _count;       // a leaf's run of bodies (count > 0)
            private int _nodes;

            public BodyRays(PhysicsScene scene, Func<SceneBody, bool>? only = null)
            {
                _scene = scene;
                var bodies = scene.Bodies;
                var at = new List<int>();
                for (int i = 0; i < bodies.Count; i++)
                {
                    var s = bodies[i].EffectiveShape;
                    if (s == null || (s.Kind == ShapeKind.Points && s.Planes.Length == 0)) continue;
                    if (only != null && !only(bodies[i])) continue;
                    at.Add(i);
                }

                int n = at.Count;
                var ids = at.ToArray();
                // each body's box as it stands (its pieces' where it has them, as a ray is tested against them): a thin wall's,
                // not its sphere's, which a ray through a car's body passes through far more often than the wall itself
                var lows = new Vec3[bodies.Count];
                var highs = new Vec3[bodies.Count];
                foreach (int i in ids)
                {
                    var b = bodies[i];
                    var box = Aabb.Empty;
                    if (b.Pieces is { } pieces)
                        foreach (var p in pieces) box = box.Union(BoxOf(p, b));
                    else box = BoxOf(b.EffectiveShape!, b);
                    lows[i] = box.Min;
                    highs[i] = box.Max;
                }

                int cap = Math.Max(1, 2 * n);
                _lo = new Vec3[cap];
                _hi = new Vec3[cap];
                _left = new int[cap];
                _right = new int[cap];
                _first = new int[cap];
                _count = new int[cap];
                var keys = new double[n];
                if (n > 0) Build(ids, keys, lows, highs, 0, n);

                _body = new SceneBody[n];
                _shape = new CollisionShape[n];
                _at = new Vec3[n];
                _turn = new Quat[n];
                _order = ids;
                for (int k = 0; k < n; k++)
                {
                    _body[k] = bodies[ids[k]];
                    _shape[k] = bodies[ids[k]].EffectiveShape!;
                    _at[k] = _body[k].Position;
                    _turn[k] = _body[k].Orientation;
                }
            }

            /// <summary>
            /// A shape's box where the body stands: the box holding its whole solid in its own frame where that is known (a hull's
            /// contact points are fewer than its corners), turned with it; a box's, a ball's, a cylinder's or a mesh's own; else
            /// its sphere's.
            /// </summary>
            private static Aabb BoxOf(CollisionShape shape, SceneBody b)
            {
                if (shape.LocalBox(out var low, out var high))
                {
                    var r = Mat3.FromQuat(b.Orientation);
                    Vec3 h = (high - low) * 0.5, m = b.Position + b.Orientation.Rotate((low + high) * 0.5);
                    var e = new Vec3(Math.Abs(r.M00) * h.X + Math.Abs(r.M01) * h.Y + Math.Abs(r.M02) * h.Z,
                        Math.Abs(r.M10) * h.X + Math.Abs(r.M11) * h.Y + Math.Abs(r.M12) * h.Z,
                        Math.Abs(r.M20) * h.X + Math.Abs(r.M21) * h.Y + Math.Abs(r.M22) * h.Z);
                    return new Aabb(m - e, m + e);
                }

                if (shape.Kind is ShapeKind.Box or ShapeKind.Sphere or ShapeKind.Cylinder || (shape.Kind == ShapeKind.Mesh && shape.Mesh != null))
                    return shape.WorldBounds(b.Position, b.Orientation);
                double radius = shape.BoundingRadius;
                return new Aabb(b.Position - new Vec3(radius, radius, radius), b.Position + new Vec3(radius, radius, radius));
            }

            /// <summary>A node over <paramref name="ids"/>[start, end): a leaf of a few, or the two halves along its widest spread of middles.</summary>
            private int Build(int[] ids, double[] keys, Vec3[] lows, Vec3[] highs, int start, int end)
            {
                int node = _nodes++;
                var lo = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue);
                var hi = -lo;
                var mlo = lo;
                var mhi = hi;
                for (int k = start; k < end; k++)
                {
                    Vec3 l = lows[ids[k]], h = highs[ids[k]], m = (l + h) * 0.5;
                    lo = new Vec3(Math.Min(lo.X, l.X), Math.Min(lo.Y, l.Y), Math.Min(lo.Z, l.Z));
                    hi = new Vec3(Math.Max(hi.X, h.X), Math.Max(hi.Y, h.Y), Math.Max(hi.Z, h.Z));
                    mlo = new Vec3(Math.Min(mlo.X, m.X), Math.Min(mlo.Y, m.Y), Math.Min(mlo.Z, m.Z));
                    mhi = new Vec3(Math.Max(mhi.X, m.X), Math.Max(mhi.Y, m.Y), Math.Max(mhi.Z, m.Z));
                }

                var pad = new Vec3(Slack, Slack, Slack);
                _lo[node] = lo - pad;
                _hi[node] = hi + pad;
                if (end - start <= Leaf)
                {
                    _first[node] = start;
                    _count[node] = end - start;
                    return node;
                }

                var spread = mhi - mlo;
                int axis = spread.X >= spread.Y && spread.X >= spread.Z ? 0 : spread.Y >= spread.Z ? 1 : 2;
                for (int k = start; k < end; k++)
                {
                    var m = (lows[ids[k]] + highs[ids[k]]) * 0.5;
                    keys[k] = axis == 0 ? m.X : axis == 1 ? m.Y : m.Z;
                }

                Array.Sort(keys, ids, start, end - start);
                int mid = (start + end) / 2;
                _left[node] = Build(ids, keys, lows, highs, start, mid);
                _right[node] = Build(ids, keys, lows, highs, mid, end);
                return node;
            }

            /// <summary>The nearest hit along a ray, as <see cref="PhysicsScene.Raycast"/> gives it.</summary>
            public bool Raycast(Vec3 origin, Vec3 direction, double maxDistance, out SceneRayHit hit, Func<SceneBody, bool>? filter = null, bool ground = true)
            {
                hit = default;
                var d = direction.Normalized();
                if (d.LengthSquared < 0.5) return false;
                double groundAt = _scene.GroundAlong(origin, d, maxDistance, ground);
                double first = groundAt >= 0 && groundAt < maxDistance ? groundAt : maxDistance;   // what the walk looks within before any body
                double reach = first, near = double.PositiveInfinity;
                int nearAt = -1;
                Vec3 nearNormal = default;
                var inv = new Vec3(d.X != 0 ? 1 / d.X : 1e300, d.Y != 0 ? 1 / d.Y : 1e300, d.Z != 0 ? 1 / d.Z : 1e300);

                if (_nodes > 0)
                {
                    Span<int> stack = stackalloc int[128];
                    int top = 0;
                    if (Enters(0, origin, inv, reach, out _)) stack[top++] = 0;
                    while (top > 0)
                    {
                        int node = stack[--top];
                        if (!Enters(node, origin, inv, reach, out _)) continue;   // the ray may have met something nearer since it was put here
                        if (_count[node] == 0)
                        {
                            int a = _left[node], b = _right[node];
                            bool ia = Enters(a, origin, inv, reach, out double ta), ib = Enters(b, origin, inv, reach, out double tb);
                            // the nearer looked at first, so what it meets closes the farther sooner
                            if (ia && ib && ta <= tb)
                            {
                                stack[top++] = b;
                                stack[top++] = a;
                            }
                            else if (ia && ib)
                            {
                                stack[top++] = a;
                                stack[top++] = b;
                            }
                            else if (ia) stack[top++] = a;
                            else if (ib) stack[top++] = b;
                            continue;
                        }

                        for (int k = _first[node], end = _first[node] + _count[node]; k < end; k++)
                        {
                            var b = _body[k];
                            var shape = _shape[k];
                            var oc = _at[k] - origin;
                            double tc = oc.Dot(d);
                            double r = shape.BoundingRadius;
                            if (tc < -r || tc - r > reach) continue;
                            if ((oc - d * tc).LengthSquared > r * r) continue;
                            if (filter != null && !filter(b)) continue;
                            var lo = _turn[k].InverseRotate(origin - _at[k]);
                            var ld = _turn[k].InverseRotate(d);
                            // as far as the walk would look for this one were it the nearest: the ground's (or the ray's end), else
                            // just past the nearest met so far
                            double cap = Math.Min(first, Up(reach));
                            if (!b.RaycastSolid(shape, lo, ld, cap, out double t, out var nl) || t >= maxDistance || t > first) continue;
                            if (t > near || (t == near && _order[k] > _order[nearAt])) continue;
                            near = t;
                            nearAt = k;
                            nearNormal = nl;
                            reach = Math.Min(reach, t);
                        }
                    }
                }

                bool found = false;
                if (nearAt >= 0)
                {
                    var b = _body[nearAt];
                    found = true;
                    hit = new SceneRayHit { Distance = near, Point = origin + d * near, Normal = _turn[nearAt].Rotate(nearNormal), Body = b, Material = b.Material };
                }

                if (ground && _scene.GroundEnabled && groundAt >= 0 && groundAt < (found ? near : maxDistance))
                {
                    found = true;
                    hit = _scene.GroundHit(origin, d, groundAt);
                }

                return found;
            }

            /// <summary>Whether the ray passes through a node's box ahead of it, no farther than <paramref name="reach"/>; where it enters.</summary>
            private bool Enters(int node, Vec3 o, Vec3 inv, double reach, out double enter)
            {
                var lo = _lo[node];
                var hi = _hi[node];
                double t1 = (lo.X - o.X) * inv.X, t2 = (hi.X - o.X) * inv.X;
                double tmin = Math.Min(t1, t2), tmax = Math.Max(t1, t2);
                t1 = (lo.Y - o.Y) * inv.Y;
                t2 = (hi.Y - o.Y) * inv.Y;
                tmin = Math.Max(tmin, Math.Min(t1, t2));
                tmax = Math.Min(tmax, Math.Max(t1, t2));
                t1 = (lo.Z - o.Z) * inv.Z;
                t2 = (hi.Z - o.Z) * inv.Z;
                tmin = Math.Max(tmin, Math.Min(t1, t2));
                tmax = Math.Min(tmax, Math.Max(t1, t2));
                enter = tmin;
                return tmax >= Math.Max(tmin, 0) - Slack && tmin <= reach + Slack;
            }

            /// <summary>The next double above a distance.</summary>
            private static double Up(double x) => x >= 0 && x < double.MaxValue ? BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(x) + 1) : x;
        }
    }
}
