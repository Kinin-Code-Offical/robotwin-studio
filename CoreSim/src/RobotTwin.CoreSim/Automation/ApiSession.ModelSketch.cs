using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [api-cad] Dimensioned sketches through the API, the Part page's own (Modeling/SketchConstraints.cs): model.sketch draws
    /// points, lines, arcs, circles, ellipses and splines by name, holds them with relations and dimensions (numbers or formulas
    /// of the model's parameters), and makes the result a new part (extruded, turned, wrapped), a pocket or a boss on a part's
    /// face, or the section of a part that is there. The same call edits a sketch: dimensions set, things added and removed,
    /// corners rounded, mirrored and patterned. A sketch whose rules contradict each other changes nothing and names them.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddModelSketchMethods()
        {
            Add("model.sketch", "{id?, feature?: name | integer | index?: integer, section?: bottom|top|integer, make?: extrude|revolve|wrap|cut|boss, height?: number | formula, angle?: number | formula, diameter?: number | formula, depth?: number | formula, at? [x,y,z], normal? [x,y,z], x_axis? [x,y,z], plane?: xy|xz|yz, name?, replace?: bool, points? {<name>: [x,y]}, entities? [{id?, line: [point] | polyline: [point] | rect: {from[x,y], to[x,y]} | circle: {center: name | [x,y], radius: number | diameter: number} | arc: {from: name | [x,y], to: name | [x,y], center?: name | [x,y], through?[x,y]} | ellipse: {center: name | [x,y], major: name | [x,y], minor: number} | spline: [point], construction?}], constraints? [{id?, kind, a, b?, c?, value?: number | formula}], fillet? [{point, radius}], chamfer? [{point, size}], mirror? [{entities[], line: id}], pattern? [{entities[], count, step? [x,y], center?: name | [x,y], angle?}], remove?[], set? {<dimension>: number|formula}} → {id, feature?, state: free|full|redundant, freedom, residual_mm, redundant[], area_mm2, closed, sketch{points, entities, constraints}} — a dimensioned sketch; given the id alone, it reads it", ModelSketch);
        }

        /// <summary>The relations by the names the API gives them: point_on_line, horizontal_distance …</summary>
        private static string ApiName(SketchConstraintKind k) =>
            string.Concat(k.ToString().Select((c, i) => char.IsUpper(c) ? (i > 0 ? "_" : "") + char.ToLowerInvariant(c) : c.ToString()));

        private static readonly Dictionary<string, SketchConstraintKind> Relations = Enum.GetValues(typeof(SketchConstraintKind)).Cast<SketchConstraintKind>().ToDictionary(ApiName, k => k, StringComparer.Ordinal);

        private static bool IsDimension(SketchConstraintKind k) => k is SketchConstraintKind.Distance or SketchConstraintKind.HorizontalDistance or SketchConstraintKind.VerticalDistance
            or SketchConstraintKind.Length or SketchConstraintKind.Radius or SketchConstraintKind.Diameter or SketchConstraintKind.Angle;

        private JsonNode ModelSketch(JsonObject? p)
        {
            string[] edits = { "make", "replace", "points", "entities", "constraints", "fillet", "chamfer", "mirror", "pattern", "remove", "set", "name", "height", "angle", "diameter", "depth" };
            if (p == null || edits.All(e => !J.Has(p, e)))
            {
                // only reading
                var draft = ModelDraft;
                var part = FindModelObject(draft, J.ReqStr(p, "id"));
                var (profile, feature) = SketchOf(part, p!);
                var sketch = profile.Constrained ?? ConstrainedSketch.From(profile);
                return SketchJson(part, feature, sketch, sketch.Clone().Solve(explain: false));
            }

            return ModelChange(doc => SketchChange(doc, p));
        }

        /// <summary>The profile a request names: a part's section (a loft's or a boundary solid's by its place), or a feature's.</summary>
        private static (Sketch2D Profile, ModelFeature? Feature) SketchOf(ModelObject o, JsonObject p)
        {
            var f = J.Has(p, "feature") ? FindFeature(o, p, "feature") : null;
            var spec = f != null ? f.Primitive : o.Primitive;
            string what = f != null ? "'" + f.Name + "'" : "'" + o.Name + "'";
            if (spec == null) throw ApiException.BadParam("id", what + " is a mesh: it has no sketch");
            if (spec.Kind == PrimitiveKind.Boundary)
            {
                int i = J.Int(p, "section") ?? 0;
                if (spec.Sections == null || i < 0 || i >= spec.Sections.Count) throw ApiException.BadParam("section", "0 … " + ((spec.Sections?.Count ?? 0) - 1));
                return (spec.Sections[i], f);
            }

            string side = (J.Str(p, "section") ?? "bottom").Trim().ToLowerInvariant();
            if (side != "bottom" && side != "top") throw ApiException.Missing("section", side, new[] { "bottom", "top" });
            if (side == "top")
            {
                if (spec.Kind != PrimitiveKind.Loft) throw ApiException.BadParam("section", "only a loft has a top section");
                return (spec.Sketch2 ??= new Sketch2D { Outer = SketchShape.Circle(20) }, f);
            }

            if (spec.Sketch == null) throw ApiException.BadParam("id", what + " is not made from a sketch (" + spec.Kind.ToString().ToLowerInvariant() + ")");
            return (spec.Sketch, f);
        }

        private JsonObject SketchChange(ModelDocument doc, JsonObject p)
        {
            string? make = J.Str(p, "make")?.Trim().ToLowerInvariant();
            string[] makes = { "extrude", "revolve", "wrap", "cut", "boss" };
            if (make != null && !makes.Contains(make)) throw ApiException.Missing("make", make, makes);
            if (make == null && !J.Has(p, "id")) throw ApiException.BadParam("make", "a new sketch needs what it makes: extrude, revolve, wrap, cut or boss; to edit a part's sketch give its id");
            var part = J.Has(p, "id") ? FindModelObject(doc, J.ReqStr(p, "id")) : null;
            if (make is "cut" or "boss" && part == null) throw ApiException.BadParam("id", "the part the sketch is " + (make == "cut" ? "cut into" : "built on"));

            Sketch2D profile;
            ModelFeature? feature = null;
            ConstrainedSketch sketch;
            if (make != null)
            {
                profile = new Sketch2D();
                sketch = new ConstrainedSketch();
            }
            else
            {
                (profile, feature) = SketchOf(part!, p);
                sketch = J.Bool(p, "replace", false) ? new ConstrainedSketch() : profile.Constrained?.Clone() ?? ConstrainedSketch.From(profile);
            }

            Draw(doc, sketch, p);
            var solved = sketch.Solve();
            if (solved.State == SketchState.Conflicting)
                throw ApiException.BadParam("constraints", "they contradict each other" + (solved.Culprits.Count > 0 ? "; without any one of these the rest can be met: " + string.Join(", ", solved.Culprits) : "")
                    + " (the sketch is left as it was)");
            bool closed = false;
            void Take()
            {
                profile.Constrained = sketch;
                closed = profile.ApplyConstrained();
            }

            if (make == null) ModelFeatures.Following(part!, Take);   // [islem-yuz] what stands on it goes with its sides
            else Take();
            if (!closed) throw ApiException.BadParam("entities", "no closed outline: every end has to meet another (a shared point, or a coincident)");

            if (make != null) (part, feature) = Make(doc, part, make, profile, p);
            else
            {
                // the measures of what the sketch makes, when they are given with it
                var spec = feature?.Primitive ?? part!.Primitive!;
                foreach (var (name, key) in new[] { ("height", "h"), ("angle", "angle"), ("diameter", "d"), ("depth", "depth") })
                    if (J.Has(p, name)) SetMeasure(doc, part!, feature, spec, name, key, J.Get(p, name)!);
                if (J.Str(p, "name") is { } n)
                {
                    if (feature != null) feature.Name = n;
                    else part!.Name = n;
                }
            }

            part!.Invalidate();
            if (part.LocalMesh().IsEmpty) throw ApiException.BadParam("entities", "the sketch makes no solid");
            if (feature != null && part.Features!.IndexOf(feature) is var at && at >= 0 && at < part.FeatureNotesTold.Count && part.FeatureNotesTold[at] is { } note && ModelFeatures.SaysFailed(note))
                throw ApiException.BadParam("entities", note.English);
            return SketchJson(part, feature, sketch, solved);
        }

        private void SetMeasure(ModelDocument doc, ModelObject part, ModelFeature? feature, PrimitiveSpec spec, string name, string key, JsonNode value)
        {
            if (feature != null)
            {
                SetFeature(doc, part, feature, name is "height" or "depth" && feature.OnFace ? "depth" : key, value, name);
                return;
            }

            SetParams(doc, part, PrimitiveSchema.For(spec), new JsonObject { [key] = value.DeepClone() });
        }

        /// <summary>What a new sketch becomes.</summary>
        private (ModelObject Part, ModelFeature? Feature) Make(ModelDocument doc, ModelObject? part, string make, Sketch2D profile, JsonObject p)
        {
            if (make is "cut" or "boss")
            {
                if (part!.IsReference) throw ApiException.BadParam("id", "'" + part.Name + "' is a reference, not a part");
                var (at, formulas) = PointFormulas(doc, p, "at", Vec3.Zero);
                if (!J.Has(p, "at")) throw ApiException.BadParam("at", "a point of the face: the sketch's origin");
                var normal = Dir(p, "normal", Vec3.UnitZ);
                // the sketch lies on the face as seen from outside, its X along x_axis (the model's X laid flat on it when not given)
                var across = Point(p, "x_axis") ?? (Math.Abs(normal.X) < 0.9 ? Vec3.UnitX : Vec3.UnitY);
                across -= normal * across.Dot(normal);
                if (across.Length < 1e-6) throw ApiException.BadParam("x_axis", "a direction along the face, not its normal");
                across = across.Normalized();
                var up = normal.Cross(across);
                var feature = new ModelFeature
                {
                    Kind = make == "cut" ? FeatureKind.Cut : FeatureKind.Join, OnFace = true, Through = make == "cut",
                    Primitive = new PrimitiveSpec { Kind = PrimitiveKind.Extrude, Sketch = profile }
                };
                foreach (var s in PrimitiveSchema.For(PrimitiveKind.Extrude)) feature.Primitive.Set(s.Key, s.Default);
                // a cut runs into the part and the sketch is still drawn as seen from outside: a left-handed frame (the tool's faces turn with it)
                var z = make == "cut" ? -normal : normal;
                var world = new Affine(across.X, up.X, z.X, across.Y, up.Y, z.Y, across.Z, up.Z, z.Z, at.X, at.Y, at.Z);
                feature.Placement = doc.WorldMatrix(part).Inverse() * world;
                feature.Name = J.Str(p, "name") ?? NewNames.Of(make == "cut" ? "Eskiz cebi" : "Eskiz çıkıntısı");
                ModelFeatures.Put(part, feature);
                ModelFeatures.IdOf(part, feature);
                if (formulas != null) feature.Expressions = formulas;
                if (J.Has(p, "depth")) SetFeature(doc, part, feature, "depth", J.Get(p, "depth")!, "depth", made: true);
                else if (make == "boss") throw ApiException.BadParam("depth", "how far the boss stands out (mm)");
                return (part, feature);
            }

            var kind = make == "extrude" ? PrimitiveKind.Extrude : make == "revolve" ? PrimitiveKind.Revolve : PrimitiveKind.Wrap;
            var spec = new PrimitiveSpec { Kind = kind, Sketch = profile };
            foreach (var s in PrimitiveSchema.For(kind)) spec.Set(s.Key, s.Default);
            var o = doc.Add(new ModelObject { Name = J.Str(p, "name") ?? NewNames.Of(PrimitiveSchema.Name(kind)), Primitive = spec, Anchor = kind == PrimitiveKind.Extrude ? "bottom" : null });
            foreach (var (name, key, kinds) in new[]
                     {
                         ("height", "h", new[] { PrimitiveKind.Extrude }), ("angle", "angle", new[] { PrimitiveKind.Revolve }), ("diameter", "d", new[] { PrimitiveKind.Wrap }), ("depth", "depth", new[] { PrimitiveKind.Wrap })
                     })
            {
                if (!J.Has(p, name)) continue;
                if (!kinds.Contains(kind)) throw ApiException.BadParam(name, "not a measure of " + make);
                SetParams(doc, o, PrimitiveSchema.For(kind), new JsonObject { [key] = J.Get(p, name)!.DeepClone() });
            }

            if (kind == PrimitiveKind.Extrude && !J.Has(p, "height")) throw ApiException.BadParam("height", "how far the sketch is drawn out (mm)");
            string plane = (J.Str(p, "plane") ?? "xy").Trim().ToLowerInvariant();
            // the sketch's plane in the model: its own X and Y along the plane's two axes, drawn out to the side that looks at it
            o.Transform.Rotation = plane switch
            {
                "xy" => Vec3.Zero, "xz" => new Vec3(90, 0, 0), "yz" => new Vec3(90, 0, 90), _ => throw ApiException.Missing("plane", plane, new[] { "xy", "xz", "yz" })
            };
            var place = Point(p, "at") ?? Vec3.Zero;
            o.Transform.Position = place + o.Transform.ToAffine().ApplyVector(new Vec3(0, 0, kind == PrimitiveKind.Extrude ? PrimitiveSchema.BottomOffset(spec) : 0));
            return (o, null);
        }

        // ------------------------------------------------------------------ drawing

        private void Draw(ModelDocument doc, ConstrainedSketch s, JsonObject p)
        {
            var byPlace = new Dictionary<(long, long), SketchPoint>();
            foreach (var q in s.Points) byPlace[Spot(q.X, q.Y)] = q;

            if (J.Get(p, "points") is { } praw)
            {
                if (!(praw is JsonObject points)) throw ApiException.BadParam("points", "expected {name: [x, y]}");
                foreach (var kv in points)
                {
                    if (!IsSketchName(kv.Key)) throw ApiException.BadParam("points." + kv.Key, "not a name (a letter, then letters, digits and _)");
                    var (x, y) = Pair(kv.Value, "points." + kv.Key);
                    if (s.Point(kv.Key) is { } have) (have.X, have.Y) = (x, y);   // moved: where the solver starts from
                    else
                    {
                        if (Taken(s, kv.Key)) throw ApiException.BadParam("points." + kv.Key, "the name is taken");
                        s.Points.Add(new SketchPoint { Id = kv.Key, X = x, Y = y });
                    }

                    byPlace[Spot(x, y)] = s.Point(kv.Key)!;
                }
            }

            SketchPoint At(JsonNode? n, string where)
            {
                if (n is JsonValue v && v.TryGetValue(out string? name))
                    return s.Point(name) ?? throw ApiException.Missing("point", name ?? "", s.Points.Select(q => q.Id));
                var (x, y) = Pair(n, where);
                if (!byPlace.TryGetValue(Spot(x, y), out var q)) byPlace[Spot(x, y)] = q = s.AddPoint(x, y);   // the same place is the same point
                return q;
            }

            foreach (var (e, where) in Items(p, "entities")) Entity(s, e, where, At);
            foreach (var (c, where) in Items(p, "constraints")) Constraint(doc, s, c, where);

            void Done(string? why, string where)
            {
                if (why != null) throw ApiException.BadParam(where, why);
            }

            foreach (var (c, where) in Items(p, "fillet"))
            {
                ApiException.OnlyFields(c, where, new[] { "point", "radius" });
                Done(SketchCorners.Fillet(s, J.ReqStr(c, "point"), J.ReqNum(c, "radius", 1e-3, 1e5)), where);
            }

            foreach (var (c, where) in Items(p, "chamfer"))
            {
                ApiException.OnlyFields(c, where, new[] { "point", "size" });
                Done(SketchCorners.Chamfer(s, J.ReqStr(c, "point"), J.ReqNum(c, "size", 1e-3, 1e5)), where);
            }

            foreach (var (c, where) in Items(p, "mirror"))
            {
                ApiException.OnlyFields(c, where, new[] { "entities", "line" });
                Done(SketchMirror.Mirror(s, EntityIds(s, c, where), J.ReqStr(c, "line")), where);
            }

            foreach (var (c, where) in Items(p, "pattern"))
            {
                ApiException.OnlyFields(c, where, new[] { "entities", "count", "step", "center", "angle" });
                int count = J.Int(c, "count") ?? throw ApiException.BadParam(where + ".count", "how many, the original included");
                if (count < 2 || count > 360) throw ApiException.BadParam(where + ".count", "2 … 360");
                var ids = EntityIds(s, c, where);
                if (J.Has(c, "center")) Done(SketchPattern.Circular(s, ids, At(J.Get(c, "center"), where + ".center").Id, count, J.Num(c, "angle", -360, 360) ?? 360), where);
                else
                {
                    var (dx, dy) = Pair(J.Get(c, "step"), where + ".step");
                    Done(SketchPattern.Linear(s, ids, count, dx, dy), where);
                }
            }

            foreach (string id in J.StrList(p, "remove"))
            {
                if (!Taken(s, id)) throw ApiException.Missing("remove", id, s.Points.Select(q => q.Id).Concat(s.Entities.Select(q => q.Id)).Concat(s.Constraints.Select(q => q.Id)));
                s.Remove(id);
            }

            if (J.Get(p, "set") is { } sraw)
            {
                if (!(sraw is JsonObject set)) throw ApiException.BadParam("set", "expected {dimension: number or formula}");
                foreach (var kv in set)
                {
                    var c = s.Constraints.FirstOrDefault(x => x.Id == kv.Key) ?? throw ApiException.Missing("dimension", kv.Key, s.Dimensions.Select(x => x.Id));
                    if (!IsDimension(c.Kind)) throw ApiException.BadParam("set." + kv.Key, "a " + ApiName(c.Kind) + " has no value to set");
                    Value(doc, c, kv.Value, "set." + kv.Key);
                }
            }
        }

        private static (long, long) Spot(double x, double y) => ((long)Math.Round(x * 1e6), (long)Math.Round(y * 1e6));

        private static bool IsSketchName(string? name) => !string.IsNullOrEmpty(name) && char.IsLetter(name![0]) && name.All(c => char.IsLetterOrDigit(c) || c == '_');

        private static bool Taken(ConstrainedSketch s, string id) => s.Points.Any(x => x.Id == id) || s.Entities.Any(x => x.Id == id) || s.Constraints.Any(x => x.Id == id);

        private static (double X, double Y) Pair(JsonNode? n, string where)
        {
            if (n is JsonArray a && a.Count == 2 && J.TryNumber(a[0], out double x) && J.TryNumber(a[1], out double y) && Math.Abs(x) < 1e6 && Math.Abs(y) < 1e6) return (x, y);
            throw ApiException.BadParam(where, "expected [x, y] in mm, or a point's name where one is taken");
        }

        private static List<string> EntityIds(ConstrainedSketch s, JsonObject c, string where)
        {
            var ids = J.StrList(c, "entities");
            if (ids.Count == 0) throw ApiException.BadParam(where + ".entities", "at least one line, circle or curve");
            foreach (string id in ids)
                if (s.Entity(id) == null) throw ApiException.Missing("entity", id, s.Entities.Select(e => e.Id));
            return ids;
        }

        private static readonly string[] Shapes = { "line", "polyline", "rect", "circle", "arc", "ellipse", "spline" };

        private static void Entity(ConstrainedSketch s, JsonObject e, string where, Func<JsonNode?, string, SketchPoint> at)
        {
            ApiException.OnlyFields(e, where, Shapes.Concat(new[] { "id", "construction" }).ToArray());
            var given = Shapes.Where(k => J.Has(e, k)).ToList();
            if (given.Count != 1) throw ApiException.BadParam(where, "one of " + string.Join(", ", Shapes));
            string shape = given[0], spot = where + "." + shape;
            bool construction = J.Bool(e, "construction", false);
            var body = J.Get(e, shape)!;
            string? id = J.Str(e, "id");
            if (id != null && !IsSketchName(id)) throw ApiException.BadParam(where + ".id", "not a name (a letter, then letters, digits and _)");
            if (id != null && Taken(s, id)) throw ApiException.BadParam(where + ".id", "the name '" + id + "' is taken");

            JsonArray List(int least)
            {
                if (body is JsonArray a && a.Count >= least) return a;
                throw ApiException.BadParam(spot, "expected a list of at least " + least + " points (names or [x, y])");
            }

            JsonObject Fields(params string[] fields)
            {
                var o = body as JsonObject ?? throw ApiException.BadParam(spot, "expected {" + string.Join(", ", fields) + "}");
                ApiException.OnlyFields(o, spot, fields);
                return o;
            }

            void Named(SketchEntity made)
            {
                if (id != null) made.Id = id;
            }

            switch (shape)
            {
                case "line":
                {
                    var a = List(2);
                    if (a.Count != 2) throw ApiException.BadParam(spot, "a line has two ends; more make a polyline");
                    SketchPoint p0 = at(a[0], spot), p1 = at(a[1], spot);
                    if (p0 == p1) throw ApiException.BadParam(spot, "its ends are the same point");
                    Named(s.AddLine(p0, p1, construction));
                    break;
                }

                case "polyline":
                {
                    // lines from point to point, named id_1, id_2 …; closed when it ends where it began
                    var pts = List(2).Select(n => at(n, spot)).ToList();
                    for (int i = 0; i + 1 < pts.Count; i++)
                    {
                        if (pts[i] == pts[i + 1]) throw ApiException.BadParam(spot, "two points in a row are the same");
                        var line = s.AddLine(pts[i], pts[i + 1], construction);
                        if (id != null) Rename(s, line, id + "_" + (i + 1), where);
                    }

                    break;
                }

                case "rect":
                {
                    // four lines level and upright, named id_bottom, id_right, id_top, id_left
                    var o = Fields("from", "to");
                    var (x0, y0) = Pair(J.Get(o, "from"), spot + ".from");
                    var (x1, y1) = Pair(J.Get(o, "to"), spot + ".to");
                    if (Math.Abs(x1 - x0) < 1e-9 || Math.Abs(y1 - y0) < 1e-9) throw ApiException.BadParam(spot, "two opposite corners");
                    (x0, x1) = (Math.Min(x0, x1), Math.Max(x0, x1));
                    (y0, y1) = (Math.Min(y0, y1), Math.Max(y0, y1));
                    var corners = new[] { new JsonArray(x0, y0), new JsonArray(x1, y0), new JsonArray(x1, y1), new JsonArray(x0, y1) }.Select(n => at(n, spot)).ToArray();
                    string[] sides = { "bottom", "right", "top", "left" };
                    for (int i = 0; i < 4; i++)
                    {
                        var line = s.AddLine(corners[i], corners[(i + 1) % 4], construction);
                        if (id != null) Rename(s, line, id + "_" + sides[i], where);
                        s.Constrain(i % 2 == 0 ? SketchConstraintKind.Horizontal : SketchConstraintKind.Vertical, line.Id);
                    }

                    break;
                }

                case "circle":
                {
                    var o = Fields("center", "radius", "diameter");
                    double r = J.Num(o, "radius", 1e-3, 1e5) ?? J.Num(o, "diameter", 1e-3, 2e5) / 2 ?? throw ApiException.BadParam(spot, "its radius or its diameter");
                    Named(s.AddCircle(at(J.Get(o, "center"), spot + ".center"), r, construction));
                    break;
                }

                case "arc":
                {
                    // counter-clockwise from 'from' to 'to' round 'center'; through a point, its centre found
                    var o = Fields("center", "from", "to", "through");
                    SketchPoint from = at(J.Get(o, "from"), spot + ".from"), to = at(J.Get(o, "to"), spot + ".to"), c;
                    if (J.Has(o, "through"))
                    {
                        var (mx, my) = Pair(J.Get(o, "through"), spot + ".through");
                        double ax = from.X - mx, ay = from.Y - my, bx = to.X - mx, by = to.Y - my, d = 2 * (ax * by - ay * bx);
                        if (Math.Abs(d) < 1e-9) throw ApiException.BadParam(spot + ".through", "the three points are in line");
                        double a2 = ax * ax + ay * ay, b2 = bx * bx + by * by;
                        c = s.AddPoint(mx + (by * a2 - ay * b2) / d, my + (ax * b2 - bx * a2) / d);
                        if (d > 0) (from, to) = (to, from);   // the point lies on the arc drawn the other way round
                    }
                    else c = at(J.Get(o, "center"), spot + ".center");
                    if (from == to) throw ApiException.BadParam(spot, "its ends are the same point: use a circle");
                    if (from == c || to == c) throw ApiException.BadParam(spot, "its centre is one of its ends");
                    Named(s.AddArc(c, from, to, construction));
                    break;
                }

                case "ellipse":
                {
                    var o = Fields("center", "major", "minor");
                    Named(s.AddEllipse(at(J.Get(o, "center"), spot + ".center"), at(J.Get(o, "major"), spot + ".major"), J.ReqNum(o, "minor", 1e-3, 1e5), construction));
                    break;
                }

                default:
                    Named(s.AddSpline(List(3).Select(n => at(n, spot)).ToList(), construction));
                    break;
            }
        }

        private static void Rename(ConstrainedSketch s, SketchEntity e, string id, string where)
        {
            if (Taken(s, id)) throw ApiException.BadParam(where + ".id", "the name '" + id + "' is taken");
            e.Id = id;
        }

        private void Constraint(ModelDocument doc, ConstrainedSketch s, JsonObject c, string where)
        {
            ApiException.OnlyFields(c, where, new[] { "id", "kind", "a", "b", "c", "value" });
            string name = J.ReqStr(c, "kind").Trim().ToLowerInvariant();
            if (!Relations.TryGetValue(name, out var kind)) throw ApiException.Missing("kind", name, Relations.Keys);
            string a = J.ReqStr(c, "a");
            string? b = J.Str(c, "b"), third = J.Str(c, "c"), id = J.Str(c, "id");
            if (id != null && !IsSketchName(id)) throw ApiException.BadParam(where + ".id", "not a name (a letter, then letters, digits and _)");
            if (id != null && Taken(s, id)) throw ApiException.BadParam(where + ".id", "the name '" + id + "' is taken");
            foreach (string? used in new[] { a, b, third })
                if (used != null && s.Point(used) == null && s.Entity(used) == null) throw ApiException.Missing("point or entity", used, s.Points.Select(q => q.Id).Concat(s.Entities.Select(q => q.Id)));
            var k = s.Constrain(kind, a, b, 0, third);
            if (!s.Accepts(k)) throw ApiException.BadParam(where, name + " takes " + Takes(kind));
            if (id != null) k.Id = id;
            if (IsDimension(kind))
            {
                if (J.Get(c, "value") is { } value) Value(doc, k, value, where + ".value");
                else k.Value = s.Measure(k);   // as it is drawn
            }
            else if (kind == SketchConstraintKind.Tangent) k.Value = s.TangentSide(k);   // the side it is drawn on
            else if (J.Has(c, "value")) throw ApiException.BadParam(where + ".value", name + " has no value");
        }

        private static string Takes(SketchConstraintKind k) => k switch
        {
            SketchConstraintKind.Coincident or SketchConstraintKind.Distance or SketchConstraintKind.HorizontalDistance or SketchConstraintKind.VerticalDistance => "two points (a, b)",
            SketchConstraintKind.Fix => "a point (a)",
            SketchConstraintKind.Horizontal or SketchConstraintKind.Vertical or SketchConstraintKind.Length => "a line (a)",
            SketchConstraintKind.Radius or SketchConstraintKind.Diameter => "a circle, an arc or an ellipse (a)",
            SketchConstraintKind.Angle or SketchConstraintKind.Parallel or SketchConstraintKind.Perpendicular => "two lines (a, b)",
            SketchConstraintKind.Equal => "two lines or two circles (a, b)",
            SketchConstraintKind.PointOnLine or SketchConstraintKind.Midpoint => "a point and a line (a, b)",
            SketchConstraintKind.PointOnCircle => "a point and a circle or an arc (a, b)",
            SketchConstraintKind.Tangent => "a line and a circle or an arc, or two of those (a, b)",
            SketchConstraintKind.Concentric => "two circles or arcs (a, b)",
            _ => "two points and the line they mirror about (a, b, c)"
        };

        /// <summary>A dimension's value: a number, or a formula that is kept and worked out again when the parameters change.</summary>
        private static void Value(ModelDocument doc, SketchConstraint k, JsonNode? value, string where)
        {
            var (v, formula) = NumberOrFormula(doc, value, where);
            k.Value = v;
            k.Expression = formula;
        }

        // ------------------------------------------------------------------ the answer

        private static JsonObject SketchJson(ModelObject part, ModelFeature? feature, ConstrainedSketch s, SketchSolveResult solved)
        {
            var points = new JsonObject();
            foreach (var q in s.Points) points[q.Id] = J.Arr(new[] { Math.Round(q.X, 9) + 0.0, Math.Round(q.Y, 9) + 0.0 });
            var entities = new JsonArray();
            foreach (var e in s.Entities)
            {
                var j = new JsonObject { ["id"] = e.Id, ["kind"] = e.Kind.ToString().ToLowerInvariant() };
                if (e.Center != null) j["center"] = e.Center;
                if (e.Through != null) j["through"] = J.Strs(e.Through);
                else if (e.Kind == SketchEntityKind.Ellipse) j["major"] = e.Start;
                else if (e.Start != null) (j["from"], j["to"]) = (e.Start, e.End);
                if (e.Kind is SketchEntityKind.Circle or SketchEntityKind.Arc) j["radius"] = J.N(Math.Round(e.Radius, 9));
                if (e.Kind == SketchEntityKind.Ellipse) j["minor"] = J.N(Math.Round(e.Radius, 9));
                if (e.Construction) j["construction"] = true;
                entities.Add(j);
            }

            var constraints = new JsonArray();
            foreach (var c in s.Constraints)
            {
                var j = new JsonObject { ["id"] = c.Id, ["kind"] = ApiName(c.Kind), ["a"] = c.A };
                if (c.B != null) j["b"] = c.B;
                if (c.C != null) j["c"] = c.C;
                if (IsDimension(c.Kind)) j["value"] = J.N(Math.Round(c.Value, 9));
                if (!string.IsNullOrWhiteSpace(c.Expression)) j["formula"] = c.Expression;
                constraints.Add(j);
            }

            var loops = s.Loops();
            double area = 0;
            if (s.ToProfile(2880) is { } profile)
                area = Math.Abs(Triangulator.SignedArea(profile.Outer.ToPolygon())) - profile.Holes.Sum(h => Math.Abs(Triangulator.SignedArea(h.ToPolygon())));
            var json = new JsonObject
            {
                ["id"] = part.Id, ["name"] = part.Name,
                ["state"] = solved.State switch { SketchState.FullyConstrained => "full", SketchState.UnderConstrained => "free", SketchState.Redundant => "redundant", _ => "conflicting" },
                ["freedom"] = solved.Freedom, ["residual_mm"] = J.N(solved.Residual), ["redundant"] = J.Strs(solved.State == SketchState.Redundant ? solved.Culprits : new List<string>()),
                ["closed"] = loops.Count, ["area_mm2"] = J.N(area),
                ["sketch"] = new JsonObject { ["points"] = points, ["entities"] = entities, ["constraints"] = constraints }
            };
            if (feature != null) json["feature"] = ModelFeatures.IdOf(part, feature);
            return json;
        }
    }
}
