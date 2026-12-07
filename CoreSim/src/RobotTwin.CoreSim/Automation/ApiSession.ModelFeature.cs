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
    /// [basliksiz-uretim] A part's parametric features and its constraints through the API, as the Part page's history
    /// keeps them (each stays editable, the part is rebuilt): model.feature drills hole-wizard holes, cuts rectangular or
    /// round pockets, fillets or chamfers edges (chosen by a point near each, or all vertical or all edges), joins, cuts or
    /// intersects other objects as features, and suppresses or removes a feature; model.constrain sets the model's
    /// parameters (formulas of one another), binds a part's dimensions to formulas, and places a part's face against
    /// another's (with an offset that may be a formula, and its middle on the other's along the axes named). All or none;
    /// millimetres and the model's frame (z up).
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddModelFeatureMethods()
        {
            Add("model.feature", "{id, kind: hole|pocket|fillet|chamfer|boolean|suppress|unsuppress|remove, at? [x,y,z] | [[x,y,z]…] (hole, pocket), direction? [x,y,z]=[0,0,-1] (into the part), size?=M3, type?: clearance|counterbore|countersink|tapped|insert, fit?: close|normal|loose, depth? (0: through), shape?: rect|round (pocket), width?, length?, diameter?, edges?: all|vertical|[[x,y,z]…] (fillet, chamfer), radius?, segments?, tools?[], mode?: cut|join|intersect (boolean), index? (suppress, remove)} → {id, features[], volume_mm3, size}", ModelFeatureOp);
            Add("model.constrain", "{parameters? {name: formula}, bind? [{id, param, formula}], place? [{id, face: top|bottom|left|right|front|back, to, to_face?, offset? (mm or formula), center? [x|y|z…]}]} → {parameters[{name, expression, value}], objects[]}", ModelConstrain);
        }

        /// <summary>A model edit made on a copy, kept only when all of it works.</summary>
        private JsonNode ModelChange(Func<ModelDocument, JsonObject> change)
        {
            var draft = ModelDraft;
            var doc = ModelDocument.FromJson(draft.ToJson());
            var result = change(doc);
            Remember(new EditState { Kind = "model", Model = draft.ToJson() });
            _model = doc;
            return result;
        }

        private static Vec3 Dir(JsonObject p, string name, Vec3 fallback)
        {
            var d = Point(p, name) ?? fallback;
            if (d.Length < 1e-9) throw ApiException.BadParam(name, "a direction, not zero");
            return d.Normalized();
        }

        /// <summary>One point or a list of points.</summary>
        private static List<Vec3> Points(JsonObject p, string name)
        {
            if (J.Get(p, name) is JsonArray a && a.Count > 0 && a[0] is JsonArray)
            {
                var list = new List<Vec3>();
                for (int i = 0; i < a.Count; i++)
                    list.Add(Point(new JsonObject { ["p"] = a[i]!.DeepClone() }, "p") ?? throw ApiException.BadParam(name + "[" + i + "]", "expected [x, y, z]"));
                return list;
            }

            return Point(p, name) is { } one ? new List<Vec3> { one } : throw ApiException.BadParam(name, "expected [x, y, z] or a list of them");
        }

        /// <summary>A frame at <paramref name="origin"/> whose z runs along <paramref name="z"/> and whose x is the world's x (or y) laid flat on it.</summary>
        private static Affine FrameAlong(Vec3 origin, Vec3 z)
        {
            var n = z.Normalized();
            var x = Vec3.UnitX - n * n.Dot(Vec3.UnitX);
            if (x.Length < 1e-6) x = Vec3.UnitY - n * n.Dot(Vec3.UnitY);
            x = x.Normalized();
            var y = n.Cross(x);
            return new Affine(x.X, y.X, n.X, x.Y, y.Y, n.Y, x.Z, y.Z, n.Z, origin.X, origin.Y, origin.Z);
        }

        /// <summary>How far the part reaches along a line from a point (mm): its extent along the direction past the point.</summary>
        private static double Reach(PolyMesh mesh, Vec3 from, Vec3 dir) => mesh.Vertices.Count == 0 ? 0 : mesh.Vertices.Max(v => (v - from).Dot(dir));

        private JsonNode ModelFeatureOp(JsonObject? p)
        {
            var kind = J.ReqStr(p, "kind").Trim().ToLowerInvariant();
            string[] kinds = { "hole", "pocket", "fillet", "chamfer", "boolean", "suppress", "unsuppress", "remove" };
            if (!kinds.Contains(kind)) throw ApiException.Missing("kind", kind, kinds);
            return ModelChange(doc =>
            {
                var o = FindModelObject(doc, J.ReqStr(p, "id"));
                if (o.IsReference) throw ApiException.BadParam("id", "'" + o.Name + "' is a reference, not a part");
                var toLocal = doc.WorldMatrix(o).Inverse();
                switch (kind)
                {
                    case "hole":
                    {
                        var dir = Dir(p!, "direction", new Vec3(0, 0, -1));
                        var spec = new DrillSpec
                        {
                            Size = J.Str(p, "size") ?? "M3",
                            Type = Parse(J.Str(p, "type") ?? "clearance", "type", HoleType.Clearance),
                            Fit = Parse(J.Str(p, "fit") ?? "normal", "fit", HoleFit.Normal),
                            Depth = J.Num(p, "depth", 0, 1e5) ?? 0
                        };
                        try
                        {
                            HoleWizard.Find(spec.Size);
                        }
                        catch (Exception ex) when (ex is ArgumentException || ex is KeyNotFoundException || ex is InvalidOperationException)
                        {
                            throw ApiException.BadParam("size", "a metric size such as M3 (" + ex.Message + ")");
                        }

                        foreach (var at in Points(p!, "at")) ModelFeatures.AddHole(doc, o, at, -dir, spec);
                        break;
                    }

                    case "pocket":
                    {
                        var dir = Dir(p!, "direction", new Vec3(0, 0, -1));
                        string shape = (J.Str(p, "shape") ?? "rect").Trim().ToLowerInvariant();
                        if (shape != "rect" && shape != "round") throw ApiException.Missing("shape", shape, new[] { "rect", "round" });
                        double depth = J.Num(p, "depth", 0, 1e5) ?? 0;
                        var mesh = o.LocalMesh();
                        foreach (var at in Points(p!, "at"))
                        {
                            var a = toLocal.Apply(at);
                            var d = toLocal.ApplyVector(dir).Normalized();
                            double over = 1, cut = depth > 0 ? depth : Math.Max(1, Reach(mesh, a, d)) + 1;   // through: past the far side
                            var tool = new PrimitiveSpec { Kind = shape == "rect" ? PrimitiveKind.Box : PrimitiveKind.Cylinder };
                            if (shape == "rect")
                            {
                                tool.Set("x", J.Num(p, "width", 0.01, 1e5) ?? throw ApiException.BadParam("width", "a rectangular pocket's width (mm)"));
                                tool.Set("y", J.Num(p, "length", 0.01, 1e5) ?? throw ApiException.BadParam("length", "a rectangular pocket's length (mm)"));
                                tool.Set("z", cut + over);
                            }
                            else
                            {
                                tool.Set("d", J.Num(p, "diameter", 0.01, 1e5) ?? throw ApiException.BadParam("diameter", "a round pocket's diameter (mm)"));
                                tool.Set("h", cut + over);
                                tool.Set("seg", 96);
                            }

                            // the tool from just outside the face to the pocket's depth, centred on its axis
                            var centre = a + d * ((cut - over) / 2);
                            var f = new ModelFeature
                            {
                                Name = (shape == "rect" ? "Cep " : "Yuvarlak cep ") + (depth > 0 ? depth.ToString("0.###", CultureInfo.InvariantCulture) + " mm" : "boydan boya"),
                                Kind = FeatureKind.Cut, Primitive = tool, Placement = FrameAlong(centre, d)
                            };
                            (o.Features ??= new List<ModelFeature>()).Add(f);
                        }

                        o.Invalidate();
                        break;
                    }

                    case "fillet":
                    case "chamfer":
                    {
                        double width = J.Num(p, "radius", 0.001, 1e4) ?? J.Num(p, "size", 0.001, 1e4) ?? throw ApiException.BadParam("radius", "the fillet's radius or the chamfer's size (mm)");
                        int segments = kind == "chamfer" ? 1 : Math.Max(2, J.Int(p, "segments") ?? 6);
                        var mesh = o.LocalMesh();
                        var sharp = ModelFeatures.SharpEdges(mesh);
                        List<(int A, int B)> chosen;
                        string? rule = null;
                        if (J.Get(p, "edges") is JsonValue v && v.TryGetValue(out string? which))
                        {
                            if (which != "all" && which != "vertical") throw ApiException.Missing("edges", which ?? "", new[] { "all", "vertical" });
                            rule = which;
                            chosen = ModelFeatures.SharpEdges(mesh, which);
                        }
                        else
                        {
                            chosen = new List<(int, int)>();
                            foreach (var at in Points(p!, "edges"))
                            {
                                var a = toLocal.Apply(at);
                                if (sharp.Count == 0) break;
                                var best = sharp.OrderBy(e => SegmentDistance(a, mesh.Vertices[e.A], mesh.Vertices[e.B])).First();
                                if (!chosen.Contains(best)) chosen.Add(best);
                            }
                        }

                        if (chosen.Count == 0) throw ApiException.BadParam("edges", "no sharp edge there");
                        var bevel = ModelFeatures.AddBevel(o, mesh, chosen, width, segments);
                        bevel.EdgeRule = rule;   // a rule is found again on the part as it changes
                        break;
                    }

                    case "boolean":
                    {
                        var tools = J.StrList(p, "tools").Select(id => FindModelObject(doc, id)).ToList();
                        if (tools.Count == 0) throw ApiException.BadParam("tools", "at least one object to join, cut or intersect with");
                        if (tools.Contains(o)) throw ApiException.BadParam("tools", "the part cannot be its own tool");
                        var mode = (J.Str(p, "mode") ?? "cut").Trim().ToLowerInvariant() switch
                        {
                            "cut" or "difference" => BooleanOp.Difference,
                            "join" or "union" => BooleanOp.Union,
                            "intersect" or "intersection" => BooleanOp.Intersection,
                            var m => throw ApiException.Missing("mode", m, new[] { "cut", "join", "intersect" })
                        };
                        ModelFeatures.AddBoolean(doc, o, tools, mode);
                        break;
                    }

                    default:
                    {
                        int count = o.Features?.Count ?? 0;
                        int index = J.Int(p, "index") ?? throw ApiException.BadParam("index", "the feature's place in the part's history (0 …)");
                        if (index < 0 || index >= count) throw ApiException.BadParam("index", count == 0 ? "the part has no features" : "0 … " + (count - 1));
                        if (kind == "remove") ModelFeatures.Remove(o, index);
                        else
                        {
                            o.Features![index].Suppressed = kind == "suppress";
                            o.Invalidate();
                        }

                        break;
                    }
                }

                return FeatureJson(doc, o);
            });
        }

        private static T Parse<T>(string text, string name, T fallback) where T : struct, Enum =>
            Enum.TryParse<T>(text.Trim(), true, out var v) && Enum.IsDefined(typeof(T), v) ? v : throw ApiException.Missing(name, text, Enum.GetNames(typeof(T)).Select(x => x.ToLowerInvariant()));

        private static double SegmentDistance(Vec3 x, Vec3 a, Vec3 b)
        {
            var ab = b - a;
            double t = ab.LengthSquared > 0 ? Math.Max(0, Math.Min(1, (x - a).Dot(ab) / ab.LengthSquared)) : 0;
            return (a + ab * t - x).Length;
        }

        private static JsonObject FeatureJson(ModelDocument doc, ModelObject o)
        {
            var mesh = o.LocalMesh();
            var notes = o.FeatureNotes;
            var s = o.Transform.Scale;
            var b = ModelOps.WorldBounds(doc, new[] { o });
            var features = new JsonArray();
            for (int i = 0; i < (o.Features?.Count ?? 0); i++)
            {
                var f = o.Features![i];
                features.Add(new JsonObject
                {
                    ["index"] = i, ["name"] = f.Name, ["kind"] = f.Kind.ToString().ToLowerInvariant(), ["suppressed"] = f.Suppressed,
                    ["note"] = i < notes.Count ? notes[i] : null
                });
            }

            return new JsonObject
            {
                ["id"] = o.Id, ["name"] = o.Name, ["features"] = features,
                ["volume_mm3"] = J.N(Math.Abs(mesh.Volume()) * Math.Abs(s.X * s.Y * s.Z)),
                ["size"] = b.IsEmpty ? null : J.Arr(new[] { b.Max.X - b.Min.X, b.Max.Y - b.Min.Y, b.Max.Z - b.Min.Z })
            };
        }

        private JsonNode ModelConstrain(JsonObject? p)
        {
            return ModelChange(doc =>
            {
                if (J.Get(p, "parameters") is { } raw)
                {
                    if (!(raw is JsonObject ps)) throw ApiException.BadParam("parameters", "expected {name: formula}");
                    doc.Parameters ??= new List<ModelParameter>();
                    foreach (var kv in ps)
                    {
                        if (!Expression.IsName(kv.Key)) throw ApiException.BadParam("parameters." + kv.Key, "not a name (letters, digits and _)");
                        string expr = kv.Value is JsonValue jv && jv.TryGetValue(out double d) ? d.ToString("R", CultureInfo.InvariantCulture)
                            : kv.Value is JsonValue sv && sv.TryGetValue(out string? text) && !string.IsNullOrWhiteSpace(text) ? text!.Trim()
                            : throw ApiException.BadParam("parameters." + kv.Key, "a number or a formula");
                        var have = doc.Parameters.FirstOrDefault(x => x.Name == kv.Key);
                        if (have != null) have.Expression = expr;
                        else doc.Parameters.Add(new ModelParameter { Name = kv.Key, Expression = expr });
                    }
                }

                if (J.Get(p, "bind") is { } braw)
                {
                    if (!(braw is JsonArray binds)) throw ApiException.BadParam("bind", "expected [{id, param, formula}]");
                    for (int i = 0; i < binds.Count; i++)
                    {
                        if (!(binds[i] is JsonObject b)) throw ApiException.BadParam("bind[" + i + "]", "expected {id, param, formula}");
                        var o = FindModelObject(doc, J.ReqStr(b, "id"));
                        if (o.Primitive == null) throw ApiException.BadParam("bind[" + i + "].id", o.Name + " is a mesh: it has no dimensions");
                        var specs = o.Primitive.Template is { } tid && RobotParts.Find(tid) is { } t ? t.Params : PrimitiveSchema.For(o.Primitive.Kind);
                        string key = J.ReqStr(b, "param");
                        var spec = specs.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase)) ?? throw ApiException.Missing("param", key, specs.Select(x => x.Key));
                        string formula = J.ReqStr(b, "formula").Trim();
                        (o.Primitive.Expressions ??= new Dictionary<string, string>(StringComparer.Ordinal))[spec.Key] = formula;
                        o.Invalidate();
                    }
                }

                var problems = ModelParameters.Apply(doc);
                if (problems.Count > 0) throw ApiException.BadParam("parameters", string.Join("; ", problems));

                if (J.Get(p, "place") is { } praw)
                {
                    if (!(praw is JsonArray places)) throw ApiException.BadParam("place", "expected [{id, face, to, to_face?, offset?, center?}]");
                    for (int i = 0; i < places.Count; i++)
                    {
                        if (!(places[i] is JsonObject pl)) throw ApiException.BadParam("place[" + i + "]", "expected {id, face, to}");
                        Place(doc, pl, "place[" + i + "]");
                    }
                }

                var json = (JsonObject)ModelJson(doc);
                json["parameters"] = new JsonArray((doc.Parameters ?? new List<ModelParameter>()).Select(x => (JsonNode)new JsonObject
                {
                    ["name"] = x.Name, ["expression"] = x.Expression, ["value"] = J.N(x.Value)
                }).ToArray());
                return json;
            });
        }

        private static readonly string[] PlaceFaces = { "top", "bottom", "left", "right", "front", "back" };

        /// <summary>Moves a part so its face lies against another's (facing it), offset along the face's normal, its middle on the other's along the axes named.</summary>
        private static void Place(ModelDocument doc, JsonObject pl, string at)
        {
            var o = FindModelObject(doc, J.ReqStr(pl, "id"));
            var to = FindModelObject(doc, J.ReqStr(pl, "to"));
            if (o == to) throw ApiException.BadParam(at + ".to", "a part is not placed against itself");
            string face = J.ReqStr(pl, "face").Trim().ToLowerInvariant();
            if (!PlaceFaces.Contains(face)) throw ApiException.Missing("face", face, PlaceFaces);
            string opposite = face switch { "top" => "bottom", "bottom" => "top", "left" => "right", "right" => "left", "front" => "back", _ => "front" };
            string toFace = (J.Str(pl, "to_face") ?? opposite).Trim().ToLowerInvariant();
            if (!PlaceFaces.Contains(toFace)) throw ApiException.Missing("to_face", toFace, PlaceFaces);
            double offset = 0;
            if (J.Get(pl, "offset") is JsonValue ov)
            {
                if (ov.TryGetValue(out double d)) offset = d;
                else if (ov.TryGetValue(out string? f) && !ModelParameters.TryValue(doc, f ?? "", out offset, out var err)) throw ApiException.BadParam(at + ".offset", err ?? "a formula of the parameters");
            }

            var a = ModelOps.WorldBounds(doc, new[] { o });
            var b = ModelOps.WorldBounds(doc, new[] { to });
            if (a.IsEmpty || b.IsEmpty) throw ApiException.BadParam(at, "both parts need a shape");
            static (int Axis, double Value, int Sign) FaceOf(Aabb box, string f) => f switch
            {
                "top" => (2, box.Max.Z, 1), "bottom" => (2, box.Min.Z, -1), "right" => (0, box.Max.X, 1), "left" => (0, box.Min.X, -1),
                "back" => (1, box.Max.Y, 1), _ => (1, box.Min.Y, -1)
            };
            var fa = FaceOf(a, face);
            var fb = FaceOf(b, toFace);
            if (fa.Axis != fb.Axis) throw ApiException.BadParam(at + ".to_face", "'" + face + "' and '" + toFace + "' face different ways");
            double[] move = new double[3];
            move[fa.Axis] = fb.Value + fb.Sign * offset - fa.Value;
            var centres = J.StrList(pl, "center");
            foreach (string c in centres)
            {
                int axis = c.Trim().ToLowerInvariant() switch { "x" => 0, "y" => 1, "z" => 2, _ => throw ApiException.Missing("center", c, new[] { "x", "y", "z" }) };
                if (axis == fa.Axis) throw ApiException.BadParam(at + ".center", "'" + c + "' is the axis the faces meet along");
                double ma = (Get(a.Min, axis) + Get(a.Max, axis)) / 2, mb = (Get(b.Min, axis) + Get(b.Max, axis)) / 2;
                move[axis] = mb - ma;
            }

            var delta = doc.ParentMatrix(o).Inverse().ApplyVector(new Vec3(move[0], move[1], move[2]));
            o.Transform.Position += delta;
        }

        private static double Get(Vec3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;
    }
}
