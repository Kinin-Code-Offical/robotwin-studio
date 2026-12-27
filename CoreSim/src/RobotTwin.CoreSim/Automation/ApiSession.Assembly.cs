using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [montaj-api] An assembly through the API, as the World page's align tool and exploded view make it: mates between the
    /// parts' faces, axes and points (Sandbox/WorldMates.cs), the joint they leave a part, and the steps of the exploded view.
    /// </summary>
    public sealed partial class ApiSession
    {
        /// <summary>A mate's kinds by the names the API gives them, those of the world's file in small letters.</summary>
        private static readonly Dictionary<string, MateKind> MateKinds =
            Enum.GetValues(typeof(MateKind)).Cast<MateKind>().ToDictionary(k => SnakeCase(k.ToString()), k => k, StringComparer.Ordinal);

        private static readonly Dictionary<string, Vec3> Sides = new Dictionary<string, Vec3>(StringComparer.Ordinal)
        {
            ["+x"] = new Vec3(1, 0, 0), ["-x"] = new Vec3(-1, 0, 0), ["+y"] = new Vec3(0, 1, 0), ["-y"] = new Vec3(0, -1, 0), ["+z"] = new Vec3(0, 0, 1), ["-z"] = new Vec3(0, 0, -1),
        };

        private void AddMateMethods()
        {
            Add("world.mates", "→ {solved, freedom, mates[{id, kind, a{object, kind, at, direction}, b{…}, c?, d?, value, value2?, press_fit?, state: satisfied|over_defined|unsolved, residual, reason?}], objects[{id, name, freedom, fixed, slides[[x,y,z]], turns[{axis, point}]}]} — the assembly's mates, whether they hold together, and how each part they place can still move; nothing is moved", p =>
            {
                var doc = Design(WorldOnly("world.mates")).Clone();
                WorldMates.Prune(doc);
                var solved = MateSolver.Solve(doc);
                var mates = new JsonArray();
                foreach (var (m, how) in (doc.Mates ?? new List<WorldMate>()).Zip(solved.Mates, (m, how) => (m, how)))
                {
                    var o = DescribeMate(m);
                    (o["state"], o["residual"]) = (SnakeCase(how.State.ToString()), J.N(how.Residual));
                    if (how.ReasonEnglish != null) o["reason"] = how.ReasonEnglish;
                    mates.Add(o);
                }

                return new JsonObject
                {
                    ["solved"] = solved.Solved,
                    ["freedom"] = solved.Objects.Values.Sum(o => o.Freedom),
                    ["mates"] = mates,
                    ["objects"] = new JsonArray(solved.Objects.Values.Select(o => (JsonNode)new JsonObject
                    {
                        ["id"] = o.ObjectId, ["name"] = doc.Find(o.ObjectId)?.Name, ["freedom"] = o.Freedom, ["fixed"] = o.Fixed,
                        ["slides"] = new JsonArray(o.Slides.Select(v => (JsonNode)J.V(v)).ToArray()),
                        ["turns"] = new JsonArray(o.Turns.Zip(o.TurnPoints, (axis, at) => (JsonNode)new JsonObject { ["axis"] = J.V(axis), ["point"] = J.V(at) }).ToArray()),
                    }).ToArray()),
                };
            });
        }

        /// <summary>[bag-secim] A part's surface as the align tool picks from it: what a mate may name by at and direction.</summary>
        private void AddFeatureMethods()
        {
            Add("object.features", "{id, kind?: face|wall|edge|rim|corner, most?} → {id, faces[{at, direction, area}], walls[{at, direction, radius, length}], edges[{at, direction, length}], rims[{at, direction, radius}], corners[{at}], left_out?} — the flat faces, round walls (holes, bosses, rounded edges), straight edges, round edges and corners of a part's surface in its own frame (m), the largest first: a mate's plane, axis or point; most of each kind (200)", p =>
            {
                var doc = Design(WorldOnly("object.features"));
                var o = ObjectNamed(doc, J.ReqStr(p, "id"), "id");
                string? only = J.Str(p, "kind")?.Trim().ToLowerInvariant();
                var kinds = new[] { ("face", "faces"), ("wall", "walls"), ("edge", "edges"), ("rim", "rims"), ("corner", "corners") };
                if (only != null && !kinds.Any(k => k.Item1 == only)) throw ApiException.BadParam("kind", string.Join(" | ", kinds.Select(k => k.Item1)));
                int most = J.Int(p, "most", 1, 100_000) ?? 200;
                var map = SurfaceMap.Of(o, new ApproximateGeometry(doc, _host.Library), _host.Library) ?? throw ApiException.BadParam("id", o.Name + " has no surface of its own");
                var faces = only is null or "face" or "wall" ? map.Faces() : new List<SurfaceSpot>();
                var edges = only is null or "edge" or "rim" ? map.Edges().OrderByDescending(e => e.Length + e.Radius).ToList() : new List<SurfaceSpot>();
                var result = new JsonObject { ["id"] = o.Id };
                int left = 0;
                foreach (var (kind, list) in kinds)
                {
                    if (only != null && only != kind) continue;
                    var spots = kind switch
                    {
                        "face" => faces.Where(f => f.Kind == SurfaceSpotKind.Face).ToList(),
                        "wall" => faces.Where(f => f.Kind == SurfaceSpotKind.Wall).ToList(),
                        "edge" => edges.Where(f => f.Kind == SurfaceSpotKind.Edge).ToList(),
                        "rim" => edges.Where(f => f.Kind == SurfaceSpotKind.Rim).ToList(),
                        _ => map.Corners()
                    };
                    left += Math.Max(0, spots.Count - most);
                    result[list] = new JsonArray(spots.Take(most).Select(s =>
                    {
                        var r = new JsonObject { ["at"] = J.V(s.At) };
                        if (s.Kind != SurfaceSpotKind.Corner) r["direction"] = J.V(s.Direction);
                        if (s.Radius > 0) r["radius"] = J.N(s.Radius);
                        if (s.Length > 0) r["length"] = J.N(s.Length);
                        if (s.Area > 0) r["area"] = J.N(s.Area);
                        return (JsonNode)r;
                    }).ToArray());
                }

                if (left > 0) result["left_out"] = left;
                return result;
            });
        }

        /// <summary>A mate as world.edit's "mate" takes it.</summary>
        internal static JsonObject DescribeMate(WorldMate m)
        {
            static JsonObject Feature(MateFeature f)
            {
                var o = new JsonObject { ["object"] = f.Object, ["kind"] = f.Kind.ToString().ToLowerInvariant(), ["at"] = J.V(f.Origin) };
                if (f.Kind != MateFeatureKind.Point) o["direction"] = J.V(f.Direction);
                return o;
            }

            var r = new JsonObject { ["id"] = m.Id, ["kind"] = SnakeCase(m.Kind.ToString()), ["a"] = Feature(m.A), ["b"] = Feature(m.B) };
            if (m.C != null) r["c"] = Feature(m.C);
            if (m.D != null) r["d"] = Feature(m.D);
            r["value"] = J.N(m.Value);
            if (m.Kind is MateKind.LimitAngle or MateKind.LimitDistance or MateKind.Gear) r["value2"] = J.N(m.Value2);
            if (m.PressFit) r["press_fit"] = true;
            if (m.Robot != null) r["robot"] = m.Robot;
            return r;
        }

        internal static JsonObject DescribeStep(ExplodeStep s)
        {
            var r = new JsonObject { ["name"] = s.Name, ["objects"] = J.Strs(s.Objects), ["distance"] = J.N(s.Distance) };
            if (s.Radial) r["radial"] = true;
            else r["direction"] = J.V(new Vec3(s.DirX, s.DirY, s.DirZ));
            return r;
        }

        private JsonNode EditMate(WorldDocument doc, JsonObject op)
        {
            if (J.Str(op, "mate") is { } key)
            {
                var had = doc.Mates?.FirstOrDefault(m => m.Id == key) ?? throw ApiException.Missing("mate", key, (doc.Mates ?? new List<WorldMate>()).Select(m => m.Id));
                if (J.Bool(op, "remove", false))
                {
                    doc.Mates!.Remove(had);
                    if (doc.Mates.Count == 0) doc.Mates = null;
                    return had.Id;
                }

                // [bag-duzenle] its kind and what it holds change in place, as the panel's
                var next = had.Clone();
                if (J.Has(op, "a")) next.A = FeatureOf(doc, op, "a");
                if (J.Has(op, "b")) next.B = FeatureOf(doc, op, "b");
                if (next.A.Object == next.B.Object) throw ApiException.BadParam("b", "a mate is between two parts");
                if (J.Str(op, "kind") is { } other) next.Kind = KindNamed(other);
                Others(next);
                if (next.Kind == MateKind.Gear && had.Kind != MateKind.Gear) (next.Value, next.Value2) = (20, 40);
                else if (next.Kind == MateKind.Gear != (had.Kind == MateKind.Gear) || Turns(next.Kind) != Turns(had.Kind)) (next.Value, next.Value2) = (0, 0);   // degrees are no metres
                if (next.Kind != MateKind.Concentric) next.PressFit = false;
                Values(next);
                doc.Mates![doc.Mates.IndexOf(had)] = next;
                Hold(doc, next);
                TurnedOver(next);
                return next.Id;
            }

            if (J.Has(op, "remove")) throw ApiException.BadParam("mate", "the mate to remove, by its id");
            var (a, b) = (FeatureOf(doc, op, "a"), FeatureOf(doc, op, "b"));
            if (a.Object == b.Object) throw ApiException.BadParam("b", "a mate is between two parts");
            MateKind kind;
            if (J.Str(op, "kind") is { } named)
                kind = KindNamed(named);
            else
                kind = WorldMates.Likely(a.Kind, InWorld(doc, a), b.Kind, InWorld(doc, b)) ?? throw ApiException.BadParam("kind", "required");
            var made = new WorldMate { Kind = kind, A = a, B = b };
            Others(made);
            (made.Value, made.Value2) = kind == MateKind.Gear ? (20, 40) : (0, 0);
            Values(made);
            made.Id = WorldMates.NewId(doc);
            (doc.Mates ??= new List<WorldMate>()).Add(made);
            Hold(doc, made);
            TurnedOver(made);
            return made.Id;

            // [bag-secim] the other way round than it stands, where the mate holds both ways
            void TurnedOver(WorldMate m)
            {
                if (!J.Bool(op, "turn_over", false)) return;
                if (!WorldMates.TurnsOver(m.Kind, m.A.Kind, m.B.Kind)) throw ApiException.BadParam("turn_over", "a " + Name(m.Kind) + " mate between " + Name(m.A.Kind) + " and " + Name(m.B.Kind) + " holds one way round");
                if (WorldMates.TurnOver(doc, m) != null) Hold(doc, m);
            }

            static MateKind KindNamed(string named) =>
                MateKinds.TryGetValue(named.Trim().ToLowerInvariant(), out var k) ? k : throw ApiException.UnknownName("mate", named, MateKinds.Keys, "kind", "invalid_param");

            static bool Turns(MateKind kind) => kind is MateKind.Angle or MateKind.LimitAngle;

            // its third and fourth features, and whether all of them suit the kind
            void Others(WorldMate m)
            {
                if (m.Kind is not (MateKind.Symmetric or MateKind.Width))
                {
                    if (J.Has(op, "c")) throw ApiException.BadParam("c", "a symmetric mate's plane or a width mate's third face; a " + Name(m.Kind) + " mate has two features");
                    m.C = null;
                }
                else if (m.C == null || J.Has(op, "c")) m.C = FeatureOf(doc, op, "c");

                if (m.Kind != MateKind.Width)
                {
                    if (J.Has(op, "d")) throw ApiException.BadParam("d", "a width mate's fourth face; a " + Name(m.Kind) + " mate has none");
                    m.D = null;
                }
                else if (m.D == null || J.Has(op, "d")) m.D = FeatureOf(doc, op, "d");

                if (!WorldMates.Fits(m))
                    throw ApiException.BadParam("kind", "a " + Name(m.Kind) + " mate does not fit " + Name(m.A.Kind) + " and " + Name(m.B.Kind) + " (" + Takes(m.Kind) + ")");
            }

            void Values(WorldMate m)
            {
                bool turns = Turns(m.Kind), teeth = m.Kind == MateKind.Gear;
                var (least, most) = teeth ? (1.0, 1e4) : turns ? (m.A.Kind == m.B.Kind ? (-360.0, 360.0) : (0.0, 90.0)) : (-1e4, 1e4);   // an axis leans to a face by 0 to 90
                bool one = turns || teeth || m.Kind is MateKind.Mate or MateKind.Flush or MateKind.Distance or MateKind.LimitDistance or MateKind.Width;
                bool two = m.Kind is MateKind.Gear or MateKind.LimitAngle or MateKind.LimitDistance;
                if (!one && J.Has(op, "value")) throw ApiException.BadParam("value", "a " + Name(m.Kind) + " mate has no size");
                if (!two && J.Has(op, "value2")) throw ApiException.BadParam("value2", "only a limit (its other end) and a gear mate (b's teeth) take it");
                m.Value = J.Num(op, "value", least, most) ?? m.Value;
                m.Value2 = J.Num(op, "value2", least, most) ?? m.Value2;
                if (J.Has(op, "press_fit") && m.Kind != MateKind.Concentric) throw ApiException.BadParam("press_fit", "a concentric mate's: a shaft pressed into its hole");
                m.PressFit = J.Bool(op, "press_fit", m.PressFit);
            }
        }

        /// <summary>The mates solved with this one among them, the parts placed; refused with the ones it contradicts.</summary>
        private static void Hold(WorldDocument doc, WorldMate mate)
        {
            var r = WorldMates.Solve(doc);
            if (r.State != MateState.Conflicting) return;
            var against = r.Culprits.Where(id => id != mate.Id).ToList();
            bool still = mate.Features.All(f => doc.Find(f.Object)?.IsStatic == true);
            throw ApiException.BadParam("kind", "the " + Name(mate.Kind) + " mate cannot hold" + (against.Count > 0 ? " together with " + string.Join(", ", against) : string.Empty)
                + (still ? ": every part it names is fixed" : string.Empty));
        }

        /// <summary>After parts were moved: those their mates hold go with them, as after a drag on the World page.</summary>
        private static void SettleMates(WorldDocument doc, JsonArray ops)
        {
            if (doc.Mates == null || !ops.OfType<JsonObject>().Any(o => J.Str(o, "op") is "move" or "set" && (o.ContainsKey("position") || o.ContainsKey("rpy_deg")))) return;
            var r = WorldMates.Solve(doc);
            if (r.State == MateState.Conflicting) Warn("mates: " + string.Join(", ", r.Culprits) + " cannot hold where the parts are now; they stay where they were put");
            else if (r.Moved.Count > 0) Warn("mates: moved " + string.Join(", ", r.Moved) + " to where they hold");
        }

        private static string Name(MateKind kind) => SnakeCase(kind.ToString()).Replace('_', ' ');

        private static string Name(MateFeatureKind kind) => kind switch { MateFeatureKind.Axis => "an axis", MateFeatureKind.Point => "a point", _ => "a plane" };

        private static string Takes(MateKind kind) => kind switch
        {
            MateKind.Mate or MateKind.Flush => "two planes",
            MateKind.Concentric or MateKind.Gear => "two axes",
            MateKind.Distance or MateKind.LimitDistance => "planes, axes and points",
            MateKind.Coincident => "a point and anything, or an axis and a plane",
            MateKind.Symmetric => "two of a kind, and a plane as c",
            MateKind.Width => "four planes: a and c of the groove, b and d of the tab",
            _ => "planes and axes"
        };

        private static Vec3 InWorld(WorldDocument doc, MateFeature f) => doc.Find(f.Object)!.Pose.Orientation.Rotate(f.Direction);

        /// <summary>
        /// A part's face, axis or point in its own frame: a side of its box by its name, its own axis where nothing more is
        /// said of a round part, or the place and direction given.
        /// </summary>
        private MateFeature FeatureOf(WorldDocument doc, JsonObject op, string field)
        {
            var f = J.Get(op, field) as JsonObject
                ?? throw ApiException.BadParam(field, "an object: {\"object\": id or name, \"face\": \"+x\" … \"-z\"} or {\"object\", \"kind\": plane | axis | point, \"at\": [x, y, z] m, \"direction\": [x, y, z]} in its own frame, or {\"object\", \"between\": [two of these]}");
            ApiException.OnlyFields(f, "'" + field + "'", "object", "face", "kind", "at", "direction", "between");
            var o = ObjectNamed(doc, J.ReqStr(f, "object"), field + ".object");
            var own = WorldMates.AxisOf(o);
            string? word = J.Str(f, "kind")?.Trim().ToLowerInvariant();
            if (word != null && word != "plane" && word != "axis" && word != "point") throw ApiException.BadParam(field + ".kind", "plane | axis | point");
            if (J.Has(f, "between"))   // [ara-referans] what two features of the part give between them
            {
                foreach (string other in new[] { "face", "at", "direction" })
                    if (J.Has(f, other)) throw ApiException.BadParam(field + "." + other, "between has its two features instead");
                if (J.Get(f, "between") is not JsonArray { Count: 2 } pair) throw ApiException.BadParam(field + ".between", "two features of " + o.Name + ", each {face} or {kind, at, direction}");
                var ends = new MateFeature[2];
                for (int i = 0; i < 2; i++)
                {
                    string at1 = field + ".between[" + i + "]";
                    var end = (pair[i] as JsonObject)?.DeepClone().AsObject() ?? throw ApiException.BadParam(at1, "a feature: {face} or {kind, at, direction}");
                    if (!J.Has(end, "object")) end["object"] = o.Id;
                    ends[i] = FeatureOf(doc, new JsonObject { [at1] = end }, at1);
                    if (ends[i].Object != o.Id) throw ApiException.BadParam(at1 + ".object", "both are of one part (" + o.Name + ")");
                }

                var given = MateReference.Between(ends[0], ends[1]);
                if (given.Count == 0) throw ApiException.BadParam(field + ".between", "the two lie on one another: there is nothing between them");
                return word == null ? given[0] : given.FirstOrDefault(g => g.Kind.ToString().Equals(word, StringComparison.OrdinalIgnoreCase))
                    ?? throw ApiException.BadParam(field + ".kind", "these two give " + string.Join(" or ", given.Select(g => Name(g.Kind))));
            }

            if (J.Str(f, "face") is { } side)
            {
                if (!Sides.TryGetValue(side.Trim().ToLowerInvariant(), out var normal)) throw ApiException.BadParam(field + ".face", "one of +x | -x | +y | -y | +z | -z, in the part's own frame");
                if (J.Has(f, "at") || J.Has(f, "direction") || (word != null && word != "plane")) throw ApiException.BadParam(field + ".face", "a face is a plane with its own place: give it alone, or kind, at and direction");
                if ((own is { } round && Math.Abs(round.Direction.Dot(normal)) < 0.999) || (o.Kind == WorldObjectKind.Body && o.Shape == "sphere"))
                    throw ApiException.BadParam(field + ".face", o.Name + " is round there: take its axis (kind: axis), or a plane by at and direction");
                var (min, max) = BoundsOf(o, new ApproximateGeometry(doc, _host.Library));
                var middle = (min + max) / 2;
                var half = (max - min) / 2;
                return Feature(MateFeatureKind.Plane, middle + new Vec3(half.X * normal.X, half.Y * normal.Y, half.Z * normal.Z), normal);
            }

            var at = J.Vec(f, "at", 1e4);
            var direction = J.Vec(f, "direction", 1e6);
            if (direction is { } d && d.Length < 1e-9) throw ApiException.BadParam(field + ".direction", "a direction, not [0, 0, 0]");
            if (word == null && direction != null) throw ApiException.BadParam(field + ".kind", "plane (direction is the way it faces) or axis (direction runs along it)");
            if (word == "point" || (word == null && at != null))
            {
                if (direction != null) throw ApiException.BadParam(field + ".direction", "a point has none");
                return Feature(MateFeatureKind.Point, at ?? throw ApiException.BadParam(field + ".at", "required"), Vec3.UnitZ);
            }

            if (word == "plane") return Feature(MateFeatureKind.Plane, at ?? throw ApiException.BadParam(field + ".at", "required"), direction ?? throw ApiException.BadParam(field + ".direction", "required: the way the plane faces"));
            if (at == null && direction == null)
            {
                if (!(own is { } axis))
                    throw ApiException.BadParam(field, o.Name + " has no axis of its own (a cylinder, a wheel, a gear, a pulley, a bearing, a shaft has): give a face, or kind, at and direction");
                return Feature(MateFeatureKind.Axis, axis.Origin, axis.Direction);
            }

            if (at is { } place && direction == null)   // [delik-ekseni] a place on a round wall: its axis
            {
                var wall = SurfaceMap.Of(o, new ApproximateGeometry(doc, _host.Library), _host.Library)?.WallAt(place)
                           ?? throw ApiException.BadParam(field + ".at", "a place on a round wall of " + o.Name + " (a hole, a boss), in its own frame: the surface there is not round; or give the axis's direction as well");
                return Feature(MateFeatureKind.Axis, wall.At, wall.Direction);
            }

            return Feature(MateFeatureKind.Axis, at ?? throw ApiException.BadParam(field + ".at", "required"), direction ?? throw ApiException.BadParam(field + ".direction", "required: the way the axis runs"));

            MateFeature Feature(MateFeatureKind kind, Vec3 p, Vec3 n)
            {
                n = n.Normalized();
                return new MateFeature { Object = o.Id, Kind = kind, X = p.X, Y = p.Y, Z = p.Z, DX = n.X, DY = n.Y, DZ = n.Z };
            }
        }

        /// <summary>The joint a part's mates leave it (none, one way to slide, one way to turn), as the inspector's button makes it.</summary>
        private static JsonNode EditMateJoint(WorldDocument doc, JsonObject op)
        {
            var o = Find(doc, op);
            var (joint, why) = WorldMates.JointOf(doc, o.Id);
            if (joint == null) throw ApiException.BadParam("id", o.Name + ": " + why!.Value.English);
            if (doc.Joints.FirstOrDefault(j => (j.ObjectA == joint.ObjectA && j.ObjectB == joint.ObjectB) || (j.ObjectA == joint.ObjectB && j.ObjectB == joint.ObjectA)) is { } had)
                throw ApiException.BadParam("id", o.Name + " is joined to " + (doc.Find(joint.ObjectB)?.Name ?? joint.ObjectB) + " already (" + had.Id + ")");
            if (J.Str(op, "name") is { Length: > 0 } name) joint.Name = name;
            doc.Joints.Add(joint);
            return joint.Id;
        }

        /// <summary>The exploded view's steps: given one by one, or worked out as the World page's automatic one.</summary>
        private JsonNode EditExplode(WorldDocument doc, JsonObject op)
        {
            bool given = J.Has(op, "steps");
            if (J.Bool(op, "remove", false))
            {
                doc.Explode = null;
                return "explode";
            }

            if (given)
            {
                foreach (string other in new[] { "layout", "axis", "gap", "objects" })
                    if (J.Has(op, other)) throw ApiException.BadParam(other, "it is for the steps worked out by themselves; these are given");
                if (!(J.Get(op, "steps") is JsonArray list)) throw ApiException.BadParam("steps", "expected a list of steps");
                if (list.Count > 1000) throw ApiException.BadParam("steps", "at most 1000 steps");
                var steps = new List<ExplodeStep>();
                for (int i = 0; i < list.Count; i++)
                {
                    string at = "steps[" + i + "]";
                    var s = list[i] as JsonObject ?? throw ApiException.BadParam(at, "expected a step ({objects, direction | radial, distance})");
                    ApiException.OnlyFields(s, "'" + at + "'", "name", "objects", "direction", "radial", "distance");
                    var moved = J.StrList(s, "objects").Select(key => ObjectNamed(doc, key, at + ".objects")).ToList();
                    if (moved.Count == 0) throw ApiException.BadParam(at + ".objects", "the parts it moves, by id or name");
                    bool radial = J.Bool(s, "radial", false);
                    if (radial && J.Has(s, "direction")) throw ApiException.BadParam(at + ".direction", "a radial step moves each part out from the middle: it has none");
                    var way = J.Vec(s, "direction", 1e6) ?? Vec3.UnitZ;
                    if (way.Length < 1e-9) throw ApiException.BadParam(at + ".direction", "a direction, not [0, 0, 0]");
                    way = way.Normalized();
                    steps.Add(new ExplodeStep
                    {
                        Name = J.Str(s, "name") ?? moved[0].Name, Objects = moved.Select(o => o.Id).ToList(), Radial = radial, DirX = way.X, DirY = way.Y, DirZ = way.Z,
                        Distance = J.Num(s, "distance", -1e4, 1e4) ?? 0.05
                    });
                }

                doc.Explode = steps.Count == 0 ? null : steps;
                return "explode";
            }

            string layout = J.Str(op, "layout")?.Trim().ToLowerInvariant() ?? "axis";
            if (layout != "axis" && layout != "radial") throw ApiException.BadParam("layout", "axis (along one direction, the parts in their order on it) | radial (outward from the middle)");
            var axis = J.Vec(op, "axis", 1e6) ?? Vec3.UnitZ;
            if (axis.Length < 1e-9) throw ApiException.BadParam("axis", "a direction, not [0, 0, 0]");
            var only = J.StrList(op, "objects").Select(key => ObjectNamed(doc, key, "objects").Id).ToList();
            var auto = ExplodedView.Auto(doc, new ApproximateGeometry(doc, _host.Library), layout == "radial" ? ExplodeLayout.Radial : ExplodeLayout.Axis, axis,
                J.Num(op, "gap", 1e-4, 1e3) ?? 0.03, only.Count > 0 ? only : null);
            if (auto.Count == 0) throw ApiException.BadParam("op", "there is nothing to take apart: it needs two parts at least");
            doc.Explode = auto;
            return "explode";
        }
    }
}
