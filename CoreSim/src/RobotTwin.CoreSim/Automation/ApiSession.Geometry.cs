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
        /// <summary>[gercek-yuzey] The parts a check is kept to ("objects", ids or names); null: every pair.</summary>
        private static ICollection<string>? OnlyThese(WorldRunner w, JsonObject? p) =>
            J.StrList(p, "objects") is { Count: > 0 } names ? new HashSet<string>(names.Select(n => w.ResolveObject(n).Id)) : null;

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
                var (w, o, solids) = Solids(p, "object");
                var bodies = w.Physics!.MassesOf(o.Id);   // [mil-kutle] a motor's with its shaft
                double m = bodies.Sum(b => b.Mass);
                var com = m > 0 ? bodies.Aggregate(Vec3.Zero, (acc, b) => acc + b.Position * b.Mass) * (1 / m) : Vec3.Zero;
                var I = new double[3, 3];
                foreach (var b in bodies)
                {
                    var q = b.Orientation * b.PrincipalAxes;   // the moments are about these, not the part's own axes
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
                double volume = solids.Sum(b => b.EffectiveShape?.Volume ?? 0);
                return new JsonObject { ["object"] = o.Id, ["mass_kg"] = J.N(m), ["com"] = J.V(com), ["inertia_kg_m2"] = rows, ["volume_m3"] = J.N(volume), ["material"] = o.Material };
            });
            Add("geometry.distance", "{a, b} → {distance_m, point_a[x,y,z], point_b[x,y,z], touching} — the gap between two objects' solids and their nearest points (0 and touching when they meet)", p =>
            {
                var (w, oa, ba) = Solids(p, "a");
                var (_, ob, bb) = Solids(p, "b");
                var (best, pa, pb) = WorldPhysics.GapBetween(ba, bb);   // piece by piece: what stands in a tray is not in its filled hull
                if (double.IsPositiveInfinity(best)) throw new ApiException(ApiException.Unsupported, "No solids to measure between '" + oa.Name + "' and '" + ob.Name + "'", "unsupported", null);
                return new JsonObject { ["a"] = oa.Id, ["b"] = ob.Id, ["distance_m"] = J.N(best), ["point_a"] = J.V(pa), ["point_b"] = J.V(pb), ["touching"] = best <= 1e-4 };
            });
            Add("geometry.raycast", "{from[x,y,z], direction[x,y,z], max_m=10, ignore?} → {hit, object?, name?, point?, normal?, distance_m?} — the first solid or cloth (or the floor) a ray meets", p =>
            {
                var w = R is VehicleRunner ? R : WorldOnly("geometry.raycast");   // [arac-resmi] a vehicle's arena too
                var from = J.Vec(p, "from", 1e4) ?? throw ApiException.BadParam("from", "required [x, y, z]");
                var dir = J.Vec(p, "direction", 1e4) ?? throw ApiException.BadParam("direction", "required [x, y, z]");
                if (dir.Length < 1e-12) throw ApiException.BadParam("direction", "must not be nought");
                double max = J.Num(p, "max_m", 1e-6, 1e4) ?? 10;
                string? ignore = J.Str(p, "ignore") is { } ig ? ObjectId(ig) : null;
                bool met = w.Raycast(from, dir.Normalized(), max, ignore, out var hit);
                string? sheet = null;
                if (w.RaycastCloth(from, dir.Normalized(), met ? hit.Distance : max, out var cloth, out string of) && of != ignore) (met, hit, sheet) = (true, cloth, of);
                if (!met) return new JsonObject { ["hit"] = false };
                var r = new JsonObject { ["hit"] = true, ["point"] = J.V(hit.Point), ["normal"] = J.V(hit.Normal), ["distance_m"] = J.N(hit.Distance) };
                if (sheet != null)
                {
                    r["object"] = sheet;
                    r["name"] = (w as WorldRunner)?.World.Find(sheet)?.Name ?? sheet;
                }
                else if (hit.Body != null)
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
            Add("geometry.clashes", "{objects?: [string], min_depth_m=0.0001, joined=false, touching=false, step_m=0.0005} → [{a, b, volume_m3, depth_m, centre[x,y,z], min[x,y,z], max[x,y,z], joined}] — the parts that share space now, by their own surfaces (a hole is open, a hollow box is hollow) and not by the solids the physics collides: how much, where, and how deep across the overlap's thinnest way; objects: only these against everything; joined: also pairs a joint, a press fit or a mesh of gears ties; touching: also faces that only touch (volume 0); step_m: how closely the parts are looked through", p =>
            {
                var w = WorldOnly("geometry.clashes");
                double least = J.Num(p, "min_depth_m", 0, 1) ?? 1e-4;
                bool touching = J.Bool(p, "touching", false);
                var options = new InterferenceOptions
                {
                    Only = OnlyThese(w, p), IncludeJoined = J.Bool(p, "joined", false), TouchingCounts = touching,
                    ResolutionMm = (J.Num(p, "step_m", 1e-5, 1) ?? 5e-4) * 1000, At = o => w.Physics?.PoseOf(o.Id),
                };
                return new JsonArray(Interference.Find(w.World, w.Geometry, options).Where(i => touching || i.DepthMm > least * 1000).Select(i => (JsonNode)new JsonObject
                {
                    ["a"] = i.A, ["b"] = i.B, ["volume_m3"] = J.N(i.VolumeM3), ["depth_m"] = J.N(i.DepthMm / 1000), ["centre"] = J.V(i.Center),
                    ["min"] = J.V(i.Min), ["max"] = J.V(i.Max), ["joined"] = i.Joined,
                }).ToArray());
            });
            Add("geometry.clearance", "{min_m=0.001, objects?: [string], overlapping=true, joined=false} → [{a, b, gap_m, point_a[x,y,z], point_b[x,y,z], overlapping, joined}] — the pairs of parts nearer each other now than min_m, nearest first, by their own surfaces (a shaft in its hole has the gap its radii leave); overlapping: also pairs that share space, their gap 0", p =>
            {
                var w = WorldOnly("geometry.clearance");
                var options = new ClearanceOptions
                {
                    MinimumMm = (J.Num(p, "min_m", 0, 10) ?? 1e-3) * 1000, Only = OnlyThese(w, p), IncludeOverlapping = J.Bool(p, "overlapping", true),
                    IncludeJoined = J.Bool(p, "joined", false), At = o => w.Physics?.PoseOf(o.Id),
                };
                return new JsonArray(Clearance.Find(w.World, w.Geometry, options).Select(c => (JsonNode)new JsonObject
                {
                    ["a"] = c.A, ["b"] = c.B, ["gap_m"] = J.N(c.GapMm / 1000), ["point_a"] = J.V(c.PointA), ["point_b"] = J.V(c.PointB),
                    ["overlapping"] = c.Overlapping, ["joined"] = c.Joined,
                }).ToArray());
            });
            Add("geometry.hole_alignment", "{max_m=0.001, axial_gap_m=0.001, objects?: [string]} → [{a, b, diameter_a_m, diameter_b_m, off_m, point_a[x,y,z], point_b[x,y,z]}] — holes of two parts that run on into each other now but stand off each other's axis by up to max_m: the bolt that would not go through; axial_gap_m: how far apart along the axis they may be (a washer)", p =>
            {
                var w = WorldOnly("geometry.hole_alignment");
                var options = new HoleAlignmentOptions
                {
                    MaxDeviationMm = (J.Num(p, "max_m", 0, 1) ?? 1e-3) * 1000, AxialGapMm = (J.Num(p, "axial_gap_m", 0, 1) ?? 1e-3) * 1000, Only = OnlyThese(w, p),
                    At = o => w.Physics?.PoseOf(o.Id),
                };
                return new JsonArray(HoleAlignment.Find(w.World, w.Geometry, options).Select(h => (JsonNode)new JsonObject
                {
                    ["a"] = h.A, ["b"] = h.B, ["diameter_a_m"] = J.N(h.DiameterAMm / 1000), ["diameter_b_m"] = J.N(h.DiameterBMm / 1000), ["off_m"] = J.N(h.DeviationMm / 1000),
                    ["point_a"] = J.V(h.PointA), ["point_b"] = J.V(h.PointB),
                }).ToArray());
            });
            Add("geometry.collision", "{object?} → [{object, name, shape: pieces|hull|box|cylinder|sphere|own|none, pieces, model_volume_m3?, shape_volume_m3?, ratio?, beyond_m?, beyond_at?, left_out_m?, holes?[{diameter_m, depth_m, clear_m, point, axis, blocked}]}] — what the physics collides for a part beside its model: both volumes, how far the shape stands out of the model and where, how far the model stands out of the shape, and what is left of each round hole (clear_m: the thickest pin that still goes in). own: the part's shape is its model", p =>
            {
                var w = WorldOnly("geometry.collision");
                string? only = J.Str(p, "object") is { } key ? ObjectId(key) : null;
                var rows = new JsonArray();
                foreach (var o in w.World.Objects)
                {
                    if (only != null && o.Id != only || only == null && (o.Kind == WorldObjectKind.Empty || (w.Physics?.BodiesOf(o.Id).Count ?? 0) == 0)) continue;
                    var row = new JsonObject { ["object"] = o.Id, ["name"] = o.Name };
                    rows.Add(row);
                    if (w.Physics?.AuditShape(o, w.Geometry) is not { } f)
                    {
                        row["shape"] = WorldPhysics.CollisionShapeOf(o) == "none" ? "none" : "own";   // [carpisma-sekli] told to meet nothing
                        continue;
                    }

                    row["shape"] = f.Shape;
                    row["pieces"] = f.Pieces;
                    row["model_volume_m3"] = J.N(f.ModelVolume);
                    row["shape_volume_m3"] = J.N(f.ShapeVolume);
                    row["ratio"] = J.N(f.Ratio);
                    row["beyond_m"] = J.N(f.ShapeBeyond);
                    row["beyond_at"] = J.V(f.ShapeBeyondAt);
                    row["left_out_m"] = J.N(f.ModelBeyond);
                    row["holes"] = new JsonArray(f.Holes.Select(h => (JsonNode)HoleJson(h)).ToArray());
                }

                return rows;
            });
            Add("world.check", "{min_m=0.001, holes=true} → {ok, overlaps[{a, b, depth_m, joined}], gaps[{a, b, gap_m, point_a, point_b}], holes[{object, diameter_m, depth_m, clear_m, point, axis, blocked}], cables[{cable, object?, kind: no_way|through|short, message}]} — what could not be built as it stands, before it runs: parts inside each other (joined: parts fixed to each other, which do not collide and so never show it), parts fixed to each other across the air, holes the collision shape closes to a pin that fits the model's, cables through a solid or shorter than their way", p =>
            {
                var w = WorldOnly("world.check");
                var ph = w.Physics ?? throw new ApiException(ApiException.Unsupported, "This world has no physics", "unsupported", null);
                double min = J.Num(p, "min_m", 0, 1) ?? 0.001;
                JsonObject Pair(string a, string b, double depth, bool joined) => new JsonObject { ["a"] = a, ["b"] = b, ["depth_m"] = J.N(depth), ["joined"] = joined };
                var overlaps = ph.FindInterpenetrations(min).Select(o => Pair(o.A, o.B, o.Depth, false)).Concat(ph.JoinedOverlaps(min).Select(i => Pair(i.A, i.B, i.Amount, true))).ToList();
                var gaps = ph.FixedGaps(min);
                var holes = new JsonArray();
                if (J.Bool(p, "holes", true))
                    foreach (var o in w.World.Objects)
                        foreach (var h in ph.AuditShape(o, w.Geometry)?.Holes.Where(h => h.Blocked) ?? Enumerable.Empty<ShapeHole>())
                        {
                            var row = HoleJson(h);
                            row["object"] = o.Id;
                            holes.Add(row);
                        }

                var (cables, shorts) = w.CableFaults();
                var ropes = new JsonArray(cables.Select(c => (JsonNode)new JsonObject
                {
                    ["cable"] = c.A, ["object"] = c.B.Length > 0 ? c.B : null, ["kind"] = c.Kind == "yol yok" ? "no_way" : "through", ["message"] = c.English ?? c.Message,
                }).ToArray());
                foreach (var (id, way, length) in shorts)
                    ropes.Add(new JsonObject { ["cable"] = id, ["object"] = null, ["kind"] = "short", ["message"] = w.ShortCable(id, way, length).English });
                return new JsonObject
                {
                    ["ok"] = overlaps.Count + gaps.Count + holes.Count + ropes.Count == 0,
                    ["overlaps"] = new JsonArray(overlaps.Select(o => (JsonNode)o).ToArray()),
                    ["gaps"] = new JsonArray(gaps.Select(g => (JsonNode)new JsonObject { ["a"] = g.A, ["b"] = g.B, ["gap_m"] = J.N(g.Gap), ["point_a"] = J.V(g.PointA), ["point_b"] = J.V(g.PointB) }).ToArray()),
                    ["holes"] = holes,
                    ["cables"] = ropes,
                };
            });
            Add("world.graph", "{contacts=true} → {nodes[{id, name, kind}], edges[{a, b, kind: joint|cable|contact|rope|coupling|heat|radiation|air|magnet|liquid|gas|induction|light, id?, detail?, measure?, unit?, operator?}]} — who acts on whom now: what is joined, wired, touching, roped, geared or belted, heat-linked, warmed by radiation, blown on, magnetically pulled, pressed by a liquid or a vessel's gas, coupled through a field and lit, \"world\" for the floor and the room", p =>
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
                        o["unit"] = x.Unit;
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

        private static JsonObject HoleJson(ShapeHole h) => new JsonObject
        {
            ["diameter_m"] = J.N(h.Diameter), ["depth_m"] = J.N(h.Depth), ["clear_m"] = J.N(h.Clear), ["point"] = J.V(h.Point), ["axis"] = J.V(h.Axis), ["blocked"] = h.Blocked,
        };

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
