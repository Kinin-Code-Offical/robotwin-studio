using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [geometri-sorgu] Questions about the world's shapes and how its objects hang together, on the physics' own solids as
    /// they stand: an object's bounds, mass and inertia, the gap between two objects and their nearest points, a ray, what
    /// overlaps, and the graph of what is joined, wired or touching what.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddGeometryMethods()
        {
            Add("geometry.bounds", "{object} → {min[x,y,z], max[x,y,z], size[x,y,z], centre[x,y,z]} — the box round an object's solids now (world frame, m)", p =>
            {
                var (w, o, bodies) = Solids(p, "object");
                var box = Aabb.Empty;
                foreach (var b in bodies) box = Union(box, BoundsOf(b));
                return new JsonObject { ["object"] = o.Id, ["min"] = J.V(box.Min), ["max"] = J.V(box.Max), ["size"] = J.V(box.Size), ["centre"] = J.V((box.Min + box.Max) * 0.5) };
            });
            Add("geometry.mass", "{object} → {mass_kg, com[x,y,z], inertia_kg_m2[[3×3]] (about the centre of mass, world axes), volume_m3, material} — an object's mass properties as the physics holds them", p =>
            {
                var (w, o, bodies) = Solids(p, "object");
                double m = bodies.Sum(b => b.Mass);
                var com = m > 0 ? bodies.Aggregate(Vec3.Zero, (acc, b) => acc + b.Position * b.Mass) * (1 / m) : Vec3.Zero;
                var I = new double[3, 3];
                foreach (var b in bodies)
                {
                    var q = b.Orientation;
                    Vec3[] axes = { q.Rotate(Vec3.UnitX), q.Rotate(Vec3.UnitY), q.Rotate(Vec3.UnitZ) };
                    double[] principal = { b.Inertia.X, b.Inertia.Y, b.Inertia.Z };
                    var d = b.Position - com;
                    double[] dv = { d.X, d.Y, d.Z };
                    for (int i = 0; i < 3; i++)
                        for (int j = 0; j < 3; j++)
                        {
                            double rot = 0;
                            for (int k = 0; k < 3; k++) rot += principal[k] * Comp(axes[k], i) * Comp(axes[k], j);
                            I[i, j] += rot + b.Mass * ((i == j ? d.LengthSquared : 0) - dv[i] * dv[j]);   // the parallel axes
                        }
                }

                var rows = new JsonArray();
                for (int i = 0; i < 3; i++) rows.Add(new JsonArray(J.N(I[i, 0]), J.N(I[i, 1]), J.N(I[i, 2])));
                double volume = bodies.Sum(b => b.EffectiveShape?.Volume ?? 0);
                return new JsonObject { ["object"] = o.Id, ["mass_kg"] = J.N(m), ["com"] = J.V(com), ["inertia_kg_m2"] = rows, ["volume_m3"] = J.N(volume), ["material"] = o.Material };
            });
            Add("geometry.distance", "{a, b} → {distance_m, point_a[x,y,z], point_b[x,y,z], touching} — the gap between two objects' solids and their nearest points (0 and touching when they meet)", p =>
            {
                var (w, oa, ba) = Solids(p, "a");
                var (_, ob, bb) = Solids(p, "b");
                double best = double.PositiveInfinity;
                Vec3 pa = Vec3.Zero, pb = Vec3.Zero;
                foreach (var x in ba)
                    foreach (var y in bb)
                    {
                        var (xs, xr) = Support(x);
                        var (ys, yr) = Support(y);
                        if (xs.Count == 0 || ys.Count == 0) continue;
                        var gap = ConvexDistance.Between(xs, ys);
                        double dist = gap.Overlapping ? 0 : Math.Max(0, gap.Distance - xr - yr);
                        if (dist >= best) continue;
                        best = dist;
                        var dir = gap.OnB - gap.OnA;
                        var n = dir.Length > 1e-12 ? dir * (1 / dir.Length) : Vec3.UnitZ;
                        pa = gap.OnA + n * xr;
                        pb = gap.OnB - n * yr;
                    }

                if (double.IsPositiveInfinity(best)) throw new ApiException(ApiException.Unsupported, "No solids to measure between '" + oa.Name + "' and '" + ob.Name + "'", "unsupported", null);
                return new JsonObject { ["a"] = oa.Id, ["b"] = ob.Id, ["distance_m"] = J.N(best), ["point_a"] = J.V(pa), ["point_b"] = J.V(pb), ["touching"] = best <= 1e-4 };
            });
            Add("geometry.raycast", "{from[x,y,z], direction[x,y,z], max_m=10, ignore?} → {hit, object?, name?, point?, normal?, distance_m?} — the first solid (or the floor) a ray meets", p =>
            {
                var w = WorldOnly("geometry.raycast");
                var from = J.Vec(p, "from", 1e4) ?? throw ApiException.BadParam("from", "required [x, y, z]");
                var dir = J.Vec(p, "direction", 1e4) ?? throw ApiException.BadParam("direction", "required [x, y, z]");
                if (dir.Length < 1e-12) throw ApiException.BadParam("direction", "must not be nought");
                double max = J.Num(p, "max_m", 1e-6, 1e4) ?? 10;
                string? ignore = J.Str(p, "ignore") is { } ig ? ObjectId(ig) : null;
                if (!w.Raycast(from, dir.Normalized(), max, ignore, out var hit)) return new JsonObject { ["hit"] = false };
                var r = new JsonObject { ["hit"] = true, ["point"] = J.V(hit.Point), ["normal"] = J.V(hit.Normal), ["distance_m"] = J.N(hit.Distance) };
                if (hit.Body != null)
                {
                    var (_, id, name) = w.LabelOf(hit.Body);
                    r["object"] = id;
                    r["name"] = name;
                }
                else r["object"] = "floor";

                return r;
            });
            Add("geometry.overlap", "{a?, b?, min_depth_m=0.0001} → [{a, b, depth_m, point[x,y,z]}] — the solids overlapping now (deeper than min_depth_m), of a or between a and b", p =>
            {
                var w = WorldOnly("geometry.overlap");
                string? a = J.Str(p, "a") is { } ka ? ObjectId(ka) : null;
                string? b = J.Str(p, "b") is { } kb ? ObjectId(kb) : null;
                double min = J.Num(p, "min_depth_m", 0, 1) ?? 1e-4;
                var samples = new List<ContactSample>();
                w.Physics?.Scene.CopyContacts(samples);
                var best = new Dictionary<(string, string), (double Depth, Vec3 At)>();
                foreach (var c in samples)
                {
                    if (!(c.Penetration > min)) continue;
                    string ia = w.LabelOf(c.A).Id, ib = c.B != null ? w.LabelOf(c.B).Id : "floor";
                    if (a != null && ia != a && ib != a) continue;
                    if (b != null && ia != b && ib != b) continue;
                    var key = string.CompareOrdinal(ia, ib) <= 0 ? (ia, ib) : (ib, ia);
                    if (!best.TryGetValue(key, out var was) || c.Penetration > was.Depth) best[key] = (c.Penetration, c.Point);
                }

                return new JsonArray(best.OrderByDescending(kv => kv.Value.Depth).Select(kv => (JsonNode)new JsonObject
                {
                    ["a"] = kv.Key.Item1, ["b"] = kv.Key.Item2, ["depth_m"] = J.N(kv.Value.Depth), ["point"] = J.V(kv.Value.At),
                }).ToArray());
            });
            Add("world.graph", "{contacts=true} → {nodes[{id, name, kind}], edges[{a, b, kind: joint|cable|contact|rope|heat|magnet|liquid|gas|induction|light, id?, detail?, measure?, unit?, operator?}]} — who acts on whom now: what is joined, wired, touching, roped, heat-linked, magnetically pulled, pressed by a liquid or a vessel's gas, coupled through a field and lit, \"world\" for the floor and the room", p =>
            {
                var w = WorldOnly("world.graph");
                var nodes = new JsonArray(w.World.Objects.Select(o => (JsonNode)new JsonObject { ["id"] = o.Id, ["name"] = o.Name, ["kind"] = o.Kind.ToString().ToLowerInvariant() }).ToArray());
                var edges = new JsonArray();
                var graph = w.Physics?.Graph();   // [hf-cizge] the engine's own interaction graph (Sandbox/WorldPhysics.Graph.cs)
                JsonObject Edge(string a, string b, string kind, Interaction? e, string? id = null, string? detail = null)
                {
                    var o = new JsonObject { ["a"] = a, ["b"] = b, ["kind"] = kind };
                    if (id != null) o["id"] = id;
                    if (detail != null) o["detail"] = detail;
                    if (e is { } x)
                    {
                        o["measure"] = J.N(x.Measure);
                        o["unit"] = Interaction.UnitOf(x.Kind);
                        o["operator"] = x.Operator.Id;
                    }

                    return o;
                }

                Interaction? Find(InteractionKind kind, string id) =>
                    graph?.Edges.Where(e => e.Kind == kind && string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase)).Select(e => (Interaction?)e).FirstOrDefault();
                foreach (var j in w.World.Joints)
                    edges.Add(Edge(j.ObjectA, j.ObjectB ?? InteractionGraph.World, "joint", Find(InteractionKind.Joint, j.Id), j.Id, j.Kind.ToString().ToLowerInvariant()));
                foreach (var c in w.World.Cables)
                    edges.Add(Edge(c.A.ObjectId, c.B.ObjectId, "cable", Find(InteractionKind.Cable, c.Id), c.Id, c.A.Pin + " → " + c.B.Pin));
                bool contacts = J.Bool(p, "contacts", true);
                foreach (var e in graph?.Edges ?? Array.Empty<Interaction>())
                {
                    if (e.Kind is InteractionKind.Joint or InteractionKind.Cable || e.Kind == InteractionKind.Contact && !contacts) continue;
                    edges.Add(Edge(e.A, e.B, e.Kind.ToString().ToLowerInvariant(), e, e.Id));
                }

                return new JsonObject { ["nodes"] = nodes, ["edges"] = edges };
            });
        }

        private static double Comp(Vec3 v, int i) => i == 0 ? v.X : i == 1 ? v.Y : v.Z;

        private static Aabb Union(Aabb a, Aabb b) =>
            a.IsEmpty ? b : b.IsEmpty ? a : new Aabb(new Vec3(Math.Min(a.Min.X, b.Min.X), Math.Min(a.Min.Y, b.Min.Y), Math.Min(a.Min.Z, b.Min.Z)),
                new Vec3(Math.Max(a.Max.X, b.Max.X), Math.Max(a.Max.Y, b.Max.Y), Math.Max(a.Max.Z, b.Max.Z)));

        private static Aabb BoundsOf(SceneBody b)
        {
            var box = Aabb.Empty;
            if (b.Pieces is { Length: > 0 } pieces)
                foreach (var s in pieces) box = Union(box, s.WorldBounds(b.Position, b.Orientation));
            else if (b.Shape != null) box = b.Shape.WorldBounds(b.Position, b.Orientation);
            return box;
        }

        /// <summary>A body's solid as points in the world and a radius round them (a sphere: its centre and radius; a cylinder: its rims).</summary>
        private static (List<Vec3> Points, double Radius) Support(SceneBody b)
        {
            var pts = new List<Vec3>();
            double radius = 0;
            void Of(CollisionShape s)
            {
                switch (s.Kind)
                {
                    case ShapeKind.Sphere:
                        pts.Add(b.Position + b.Orientation.Rotate(s.LocalCentre));
                        radius = Math.Max(radius, s.Radius);
                        break;
                    case ShapeKind.Cylinder:
                        for (int k = 0; k < 24; k++)
                        {
                            double t = 2 * Math.PI * k / 24;
                            foreach (double z in new[] { -s.HalfHeight, s.HalfHeight })
                                pts.Add(b.Position + b.Orientation.Rotate(s.LocalCentre + new Vec3(s.Radius * Math.Cos(t), s.Radius * Math.Sin(t), z)));
                        }

                        break;
                    default:
                        foreach (var v in s.Vertices) pts.Add(b.Position + b.Orientation.Rotate(v));
                        if (s.Mesh != null && s.Vertices.Count == 0)
                            foreach (var v in s.Mesh.Vertices) pts.Add(b.Position + b.Orientation.Rotate(v));
                        break;
                }
            }

            if (b.Pieces is { Length: > 0 } pieces)
                foreach (var s in pieces) Of(s);
            else if (b.Shape != null) Of(b.Shape);
            return (pts, radius);
        }

        /// <summary>An object by its id or name, its world and its solids now.</summary>
        private (WorldRunner World, WorldObject Object, IReadOnlyList<SceneBody> Bodies) Solids(JsonObject? p, string param)
        {
            var w = WorldOnly("geometry");
            var o = w.ResolveObject(J.ReqStr(p, param));
            var bodies = w.Physics?.BodiesOf(o.Id) ?? Array.Empty<SceneBody>();
            if (bodies.Count == 0) throw new ApiException(ApiException.Unsupported, "'" + o.Name + "' has no solid in the physics (a zone, a liquid, open water)", "no_solid", param) { Received = o.Name };
            return (w, o, bodies);
        }
    }
}
