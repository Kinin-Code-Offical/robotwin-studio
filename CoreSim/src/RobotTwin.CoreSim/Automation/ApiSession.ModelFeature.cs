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
    /// keeps them (each stays editable, the part is rebuilt): model.feature drills hole-wizard holes, cuts pockets and raises
    /// bosses, cuts screw threads, fillets or chamfers edges (chosen by a point near each, or all vertical or all edges),
    /// joins, cuts or intersects other objects as features, makes features again in rows, round an axis or beyond a plane
    /// [api-cad], sets a feature's measures to numbers or formulas, and suppresses, moves or removes it; model.constrain sets the model's
    /// parameters (formulas of one another), binds a part's dimensions to formulas, and places a part's face against
    /// another's (with an offset that may be a formula, and its middle on the other's along the axes named). All or none;
    /// millimetres and the model's frame (z up).
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddModelFeatureMethods()
        {
            Add("model.feature", "{id, kind: hole|pocket|boss|thread|fillet|chamfer|\"boolean\"|pattern|mirror|set|suppress|unsuppress|remove|move|rollback, name?, at? [x,y,z] | [[x,y,z]…] (hole, pocket, boss, thread; each a number or a formula), direction? [x,y,z]=[0,0,-1] (into the part), size?=M3 (M6, M8x1), type?: clearance|counterbore|countersink|tapped|threaded|insert, fit?: close|normal|loose, depth?: number | formula (0: through), shape?: rect|round (pocket, boss), width?: number | formula, length?: number | formula, diameter?: number | formula, external?: bool, clearance? (thread), edges?: all|vertical|[[x,y,z]…] (fillet, chamfer), radius?: number | formula, segments?, tools?[], mode?: cut|join|intersect (boolean), of?[] (pattern, mirror: the features by id, name or place), count?: number | formula, step? [x,y,z], count2?: number | formula, step2? [x,y,z], axis?: x|y|z|[x,y,z], center? [x,y,z], angle?: number | formula (pattern), plane?: x|y|z, normal? (mirror), feature?: name | integer | index?: integer, values? {<measure>: number|formula} (set), to?: integer|null (move: its new place; rollback: how many are applied, the rest kept waiting, null: all)} → {id, made[], applied?, features[{index, id, name, kind, suppressed, values{}, formulas?, note}], volume_mm3, size}", ModelFeatureOp);
            Add("model.constrain", "{rename? {<name>: new_name} (first; the formulas follow), parameters? {<name>: formula}, comments? {<name>: text}, bind? [{id, param, formula}], place? [{id, face: top|bottom|left|right|front|back, to: id, to_face?, offset?: number | formula (mm), center? [x|y|z…]}]} → {parameters[{name, expression, value}], objects[]}", ModelConstrain);
        }

        /// <summary>A model edit made on a copy, kept only when all of it works.</summary>
        private JsonNode ModelChange(Func<ModelDocument, JsonObject> change)
        {
            var draft = ModelDraft;
            var doc = ModelDocument.FromJson(draft.ToJson());
            var result = WithLost(change(doc), doc.FollowFaces());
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

        private static readonly string[] FeatureKinds =
        {
            "hole", "pocket", "boss", "thread", "fillet", "chamfer", "boolean", "pattern", "mirror", "set", "suppress", "unsuppress", "remove", "move", "rollback"
        };

        private JsonNode ModelFeatureOp(JsonObject? p)
        {
            var kind = J.ReqStr(p, "kind").Trim().ToLowerInvariant();
            if (!FeatureKinds.Contains(kind)) throw ApiException.Missing("kind", kind, FeatureKinds);
            return ModelChange(doc =>
            {
                var o = FindModelObject(doc, J.ReqStr(p, "id"));
                if (o.IsReference) throw ApiException.BadParam("id", "'" + o.Name + "' is a reference, not a part");
                var before = new HashSet<ModelFeature>(o.Features ?? new List<ModelFeature>());
                switch (kind)
                {
                    case "hole":
                        DrillHoles(doc, o, p!);
                        break;
                    case "pocket":
                    case "boss":
                        Pockets(doc, o, p!, kind == "boss");
                        break;
                    case "thread":
                        Threads(doc, o, p!);
                        break;
                    case "fillet":
                    case "chamfer":
                        Edges(doc, o, p!, kind == "chamfer");
                        break;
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

                    case "pattern":
                    case "mirror":
                        Pattern(doc, o, p!, kind == "mirror");
                        break;
                    case "rollback":
                    {
                        // [cubuk-yeri] the history taken back to its first ones, as the Part page's rollback bar does it
                        int all = o.Features?.Count ?? 0;
                        if (!p!.ContainsKey("to")) throw ApiException.BadParam("to", "how many of its features are applied (0 … " + all + "), or null for all of them");
                        int to = J.Int(p, "to") ?? all;
                        if (to < 0 || to > all) throw ApiException.BadParam("to", "0 … " + all);
                        ModelFeatures.RollTo(o, to);
                        break;
                    }

                    case "set":
                    {
                        var f = FindFeature(o, p!, "feature");
                        if (!(J.Get(p, "values") is JsonObject values) || values.Count == 0) throw ApiException.BadParam("values", "expected {measure: number or formula}; the feature's are " + string.Join(", ", ModelFeatures.Dimensions(doc, o, f).Select(d => d.Key)));
                        foreach (var kv in values) SetFeature(doc, o, f, kv.Key, kv.Value, "values." + kv.Key);
                        if (J.Str(p, "name") is { } renamed) f.Name = renamed;
                        break;
                    }

                    default:
                    {
                        var f = FindFeature(o, p!, "feature");
                        int index = o.Features!.IndexOf(f);
                        if (kind == "remove")
                        {
                            var user = o.Features.FirstOrDefault(x => x != f && f.Id != null && x.Pattern?.Sources.Contains(f.Id) == true);
                            if (user != null) throw ApiException.BadParam("feature", "the pattern '" + user.Name + "' is made of it: remove that first");
                            ModelFeatures.Remove(o, index);
                        }
                        else if (kind == "move")
                        {
                            int to = J.Int(p, "to") ?? throw ApiException.BadParam("to", "its new place in the part's history (0 …)");
                            if (to < 0 || to >= o.Features.Count) throw ApiException.BadParam("to", "0 … " + (o.Features.Count - 1));
                            ModelFeatures.MoveTo(o, index, to);
                        }
                        else
                        {
                            f.Suppressed = kind == "suppress";
                            o.Invalidate();
                        }

                        break;
                    }
                }

                var made = (o.Features ?? new List<ModelFeature>()).Where(f => !before.Contains(f)).ToList();
                foreach (var f in made) ModelFeatures.IdOf(o, f);
                if (made.Count > 0 && J.Str(p, "name") is { } name)
                    for (int i = 0; i < made.Count; i++) made[i].Name = made.Count == 1 ? name : name + " " + (i + 1).ToString(CultureInfo.InvariantCulture);
                var json = FeatureJson(doc, o);
                json["made"] = J.Strs(made.Select(f => f.Id!));
                return json;
            });
        }

        // ------------------------------------------------------------------ numbers, places and features by name

        /// <summary>A number, or a formula of the model's parameters and what it comes to now.</summary>
        private static (double Value, string? Formula) NumberOrFormula(ModelDocument doc, JsonNode? value, string where)
        {
            if (J.TryNumber(value, out double d) && J.IsFinite(d)) return (d, null);
            if (value is JsonValue v && v.TryGetValue(out string? text) && !string.IsNullOrWhiteSpace(text))
            {
                ModelParameters.Evaluate(doc);
                var error = ModelParameters.ValueOf(doc, text!, out double at);
                if (error == null && J.IsFinite(at)) return (at, text!.Trim());
                throw ApiException.BadParam(where, "the formula '" + text + "' has no value: " + (error?.English ?? "not a number") + KnownNames(doc));
            }

            throw ApiException.BadParam(where, "expected a number or a formula");
        }

        private static string KnownNames(ModelDocument doc) => doc.Parameters is { Count: > 0 } ps ? " (the parameters are " + string.Join(", ", ps.Select(x => x.Name)) + ")" : " (the model has no parameters: model.constrain sets them)";

        /// <summary>A place whose x, y and z are numbers or formulas, and the formulas by the measures they set (at.x …); null when there are none.</summary>
        private static (Vec3 At, Dictionary<string, string>? Formulas) PointFormulas(ModelDocument doc, JsonObject p, string name, Vec3 fallback)
        {
            if (J.Get(p, name) is not { } n) return (fallback, null);
            return PlaceOf(doc, n, name);
        }

        private static (Vec3 At, Dictionary<string, string>? Formulas) PlaceOf(ModelDocument doc, JsonNode? n, string where, string measure = "at")
        {
            if (!(n is JsonArray a) || a.Count != 3 || a.Any(x => x is not JsonValue)) throw ApiException.BadParam(where, "expected [x, y, z], each a number or a formula");
            var at = new double[3];
            Dictionary<string, string>? formulas = null;
            for (int i = 0; i < 3; i++)
            {
                var (v, formula) = NumberOrFormula(doc, a[i], where + "[" + i + "]");
                at[i] = v;
                if (formula != null) (formulas ??= new Dictionary<string, string>(StringComparer.Ordinal))[measure + "." + "xyz"[i]] = formula;
            }

            return (new Vec3(at[0], at[1], at[2]), formulas);
        }

        /// <summary>One place or a list of them.</summary>
        private static List<(Vec3 At, Dictionary<string, string>? Formulas)> Places(ModelDocument doc, JsonObject p, string name)
        {
            if (J.Get(p, name) is JsonArray a && a.Count > 0 && a[0] is JsonArray)
                return a.Select((n, i) => PlaceOf(doc, n, name + "[" + i + "]")).ToList();
            if (!J.Has(p, name)) throw ApiException.BadParam(name, "expected [x, y, z] or a list of them");
            return new List<(Vec3, Dictionary<string, string>?)> { PlaceOf(doc, J.Get(p, name), name) };
        }

        /// <summary>A feature by its id, its name or its place in the history.</summary>
        private static ModelFeature FindFeature(ModelObject o, JsonObject p, string field)
        {
            var list = o.Features ?? new List<ModelFeature>();
            if (list.Count == 0) throw ApiException.BadParam(field, "'" + o.Name + "' has no features");
            var key = J.Get(p, field);
            if (key == null && field == "feature" && J.Has(p, "index"))
            {
                field = "index";
                key = J.Get(p, "index");
            }

            if (key == null) throw ApiException.BadParam(field, "the feature's id, name or place in the part's history (0 …)");
            return FeatureBy(list, key, field);
        }

        private static ModelFeature FeatureBy(List<ModelFeature> list, JsonNode? key, string where)
        {
            if (J.TryNumber(key, out double d))
            {
                if (Math.Floor(d) != d || d < 0 || d >= list.Count) throw ApiException.BadParam(where, "0 … " + (list.Count - 1));
                return list[(int)d];
            }

            string name = key is JsonValue v && v.TryGetValue(out string? text) ? text ?? "" : "";
            return list.FirstOrDefault(f => f.Id == name) ?? list.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase))
                ?? throw ApiException.Missing("feature", name, list.SelectMany(f => new[] { f.Id ?? "", f.Name }).Where(x => x.Length > 0));
        }

        /// <summary>One of a feature's measures set to a number, or bound to a formula that sets it again whenever a parameter changes.</summary>
        private static void SetFeature(ModelDocument doc, ModelObject o, ModelFeature f, string key, JsonNode? value, string where, bool made = false)
        {
            double v;
            string? formula;
            // a size picked from a standard may be given by its name ("M6")
            var choice = f.Primitive == null ? null : PrimitiveSchema.For(f.Primitive).FirstOrDefault(x => x.Choices != null && string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase));
            if (choice != null) (v, formula) = ChoiceOf(doc, choice, value, where);
            else (v, formula) = NumberOrFormula(doc, value, where);
            var why = made ? ModelFeatures.SetMade(doc, o, f, key, v) : ModelFeatures.SetDimensionTold(doc, o, f, key, v);
            if (why != null)
            {
                var known = ModelFeatures.Dimensions(doc, o, f).Select(d => d.Key).ToList();
                if (!known.Contains(key, StringComparer.OrdinalIgnoreCase)) throw ApiException.Missing("measure", key, known);
                throw ApiException.BadParam(where, why.Value.English);
            }

            string name = key.Trim().ToLowerInvariant() is "width" or "size" && f.Kind == FeatureKind.Bevel ? "radius" : key.Trim();
            if (f.Expressions != null)
                foreach (string old in f.Expressions.Keys.Where(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase)).ToList()) f.Expressions.Remove(old);
            if (formula != null) (f.Expressions ??= new Dictionary<string, string>(StringComparer.Ordinal))[name] = formula;
            if (f.Expressions is { Count: 0 }) f.Expressions = null;
        }

        /// <summary>A value of a list to pick from: its name ("M6"), its number, or a formula that comes to one of them.</summary>
        private static (double Value, string? Formula) ChoiceOf(ModelDocument doc, ParamSpec spec, JsonNode? value, string where)
        {
            if (value is JsonValue v && v.TryGetValue(out string? text) && spec.Choices!.Any(c => string.Equals(c.Name, text?.Trim(), StringComparison.OrdinalIgnoreCase)))
                return (spec.Choices!.First(c => string.Equals(c.Name, text!.Trim(), StringComparison.OrdinalIgnoreCase)).Value, null);
            string offered = string.Join(", ", spec.Choices!.Select(c => c.Name));
            if (value is JsonValue sv && sv.TryGetValue(out string? _) && !ModelParameters.TryValue(doc, (string)value!, out _, out _)) throw ApiException.BadParam(where, "one of " + offered);
            var (d, formula) = NumberOrFormula(doc, value, where);
            return spec.ChoiceName(d) != null ? (d, formula) : throw ApiException.BadParam(where, "one of " + offered);
        }

        // ------------------------------------------------------------------ the features

        private static void DrillHoles(ModelDocument doc, ModelObject o, JsonObject p)
        {
            var dir = Dir(p, "direction", new Vec3(0, 0, -1));
            var spec = new DrillSpec
            {
                Size = J.Str(p, "size") ?? "M3",
                Type = Parse(J.Str(p, "type") ?? "clearance", "type", HoleType.Clearance),
                Fit = Parse(J.Str(p, "fit") ?? "normal", "fit", HoleFit.Normal)
            };
            if (!HoleWizard.Has(spec.Type, spec.Size)) throw ApiException.Missing("size", spec.Size, HoleWizard.SizesOf(spec.Type).Select(s => s.Name));
            spec.Size = HoleWizard.Find(spec.Size.Trim()).Name;
            foreach (var (at, formulas) in Places(doc, p, "at"))
            {
                var f = ModelFeatures.AddHole(doc, o, at, -dir, spec);
                f.Expressions = formulas;
                if (J.Has(p, "depth")) SetFeature(doc, o, f, "depth", J.Get(p, "depth"), "depth", made: true);
            }
        }

        private static ModelFeature FaceFeature(ModelDocument doc, ModelObject o, Vec3 at, Vec3 into, FeatureKind kind, PrimitiveSpec tool)
        {
            // [api-cad] the tool stands on the face: its depth, its place and a through cut's reach are worked out each time the part is rebuilt
            var f = new ModelFeature { Kind = kind, Primitive = tool, OnFace = true, Placement = doc.WorldMatrix(o).Inverse() * FrameAlong(at, kind == FeatureKind.Cut ? into : -into) };
            ModelFeatures.Put(o, f);
            ModelFeatures.IdOf(o, f);
            return f;
        }

        private static void Pockets(ModelDocument doc, ModelObject o, JsonObject p, bool boss)
        {
            var dir = Dir(p, "direction", new Vec3(0, 0, -1));
            string shape = (J.Str(p, "shape") ?? "rect").Trim().ToLowerInvariant();
            if (shape != "rect" && shape != "round") throw ApiException.Missing("shape", shape, new[] { "rect", "round" });
            if (boss && !J.Has(p, "depth")) throw ApiException.BadParam("depth", "how far the boss stands out (mm)");
            foreach (var (at, formulas) in Places(doc, p, "at"))
            {
                var tool = new PrimitiveSpec { Kind = shape == "rect" ? PrimitiveKind.Box : PrimitiveKind.Cylinder };
                foreach (var s in PrimitiveSchema.For(tool.Kind)) tool.Set(s.Key, s.Default);
                if (shape == "round") tool.Set("seg", 96);
                var f = FaceFeature(doc, o, at, dir, boss ? FeatureKind.Join : FeatureKind.Cut, tool);
                f.Expressions = formulas;
                f.Through = !boss;
                foreach (var (name, key, what) in shape == "rect" ? new[] { ("width", "x", "a rectangular one's width (mm)"), ("length", "y", "a rectangular one's length (mm)") } : new[] { ("diameter", "d", "a round one's diameter (mm)") })
                    SetFeature(doc, o, f, key, J.Get(p, name) ?? throw ApiException.BadParam(name, what), name, made: true);
                if (J.Has(p, "depth")) SetFeature(doc, o, f, "depth", J.Get(p, "depth"), "depth", made: true);
                string deep = f.Through ? NewNames.Of("boydan boya") : f.Primitive!.Get(shape == "rect" ? "z" : "h").ToString("0.###", CultureInfo.InvariantCulture) + " mm";
                f.Name = NewNames.Of(boss ? "Çıkıntı" : shape == "rect" ? "Cep" : "Yuvarlak cep") + " " + deep;
            }

            o.Invalidate();
        }

        /// <summary>A screw size with its pitch: "M6" (coarse), "M8x1".</summary>
        private static (double D, double Pitch) ScrewOf(string text)
        {
            var m = System.Text.RegularExpressions.Regex.Match(text.Trim(), "^[Mm](\\d+(?:\\.\\d+)?)(?:\\s*[xX×]\\s*(\\d+(?:\\.\\d+)?))?$");
            if (!m.Success) throw ApiException.BadParam("size", "a metric thread such as M6, or M8x1 for a fine pitch");
            double d = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), pitch = m.Groups[2].Success ? double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : RobotParts.CoarsePitch(d);
            if (d < 1 || d > 200) throw ApiException.BadParam("size", "M1 … M200");
            if (pitch < 0.1 || pitch > 0.5 * d) throw ApiException.BadParam("size", "a pitch between 0.1 mm and half the diameter");
            return (d, pitch);
        }

        private static void Threads(ModelDocument doc, ModelObject o, JsonObject p)
        {
            var dir = Dir(p, "direction", new Vec3(0, 0, -1));
            var (d, pitch) = ScrewOf(J.ReqStr(p, "size"));
            bool external = J.Bool(p, "external", false);
            if (external && !J.Has(p, "depth")) throw ApiException.BadParam("depth", "how far the thread runs along the bar (mm)");
            foreach (var (at, formulas) in Places(doc, p, "at"))
            {
                var world = doc.WorldMatrix(o).Inverse();
                var f = ModelFeatures.AddThread(o, world.Apply(at), world.ApplyVector(dir).Normalized(), d, pitch, 0, external, J.Num(p, "clearance", 0, 1) ?? 0);
                f.Expressions = formulas;
                if (J.Has(p, "depth")) SetFeature(doc, o, f, "depth", J.Get(p, "depth"), "depth", made: true);
                if (external && f.Through) throw ApiException.BadParam("depth", "how far the thread runs along the bar (mm)");
            }

            o.Invalidate();
        }

        private static void Edges(ModelDocument doc, ModelObject o, JsonObject p, bool chamfer)
        {
            string given = J.Has(p, "radius") ? "radius" : "size";
            var (width, formula) = NumberOrFormula(doc, J.Get(p, given) ?? throw ApiException.BadParam("radius", "the fillet's radius or the chamfer's size (mm)"), given);
            if (width < 0.001 || width > 1e4) throw ApiException.BadParam(given, "must be within 0.001 … 10000");
            int segments = chamfer ? 1 : Math.Max(2, J.Int(p, "segments") ?? 6);
            var toLocal = doc.WorldMatrix(o).Inverse();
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
                foreach (var at in Points(p, "edges"))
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
            if (formula != null) bevel.Expressions = new Dictionary<string, string>(StringComparer.Ordinal) { ["radius"] = formula };
        }

        private static Vec3 AxisOf(JsonObject p, string name, Vec3 fallback)
        {
            if (J.Get(p, name) is JsonValue v && v.TryGetValue(out string? axis))
                return (axis ?? "").Trim().ToLowerInvariant() switch { "x" => Vec3.UnitX, "y" => Vec3.UnitY, "z" => Vec3.UnitZ, var a => throw ApiException.Missing(name, a, new[] { "x", "y", "z" }) };
            return Dir(p, name, fallback);
        }

        private static void Pattern(ModelDocument doc, ModelObject o, JsonObject p, bool mirror)
        {
            if (!(J.Get(p, "of") is { } of)) throw ApiException.BadParam("of", "the features to make again, by id, name or place in the history");
            var list = o.Features ?? new List<ModelFeature>();
            var keys = of is JsonArray many ? many.ToList() : new List<JsonNode?> { of };
            if (list.Count == 0 || keys.Count == 0) throw ApiException.BadParam("of", "'" + o.Name + "' has no features to make again");
            var sources = keys.Select((k, i) => FeatureBy(list, k, "of[" + i + "]")).ToList();
            if (sources.FirstOrDefault(f => f.EdgeRule != null) is { } ruled) throw ApiException.BadParam("of", "'" + ruled.Name + "' finds its edges by a rule: put it after the pattern, it reaches the copies too");
            var world = doc.WorldMatrix(o);
            var toLocal = world.Inverse();
            var pattern = new FeaturePattern();
            Dictionary<string, string>? formulas = null;
            double[] A(Vec3 v) => new[] { v.X, v.Y, v.Z };
            if (mirror)
            {
                // the plane through the part's middle unless a point of it is given
                var normal = J.Has(p, "normal") ? Dir(p, "normal", Vec3.UnitX) : AxisOf(p, "plane", Vec3.UnitX);
                var centre = Point(p, "center") ?? world.Apply(Vec3.Zero);
                pattern.Kind = PatternKind.Mirror;
                Vec3 c = toLocal.Apply(centre), n = toLocal.ApplyVector(normal).Normalized();
                pattern.Axis = A(c).Concat(A(n)).ToArray();
            }
            else
            {
                if (!J.Has(p, "count")) throw ApiException.BadParam("count", "how many, the original included");
                bool round = J.Has(p, "axis") || J.Has(p, "center") || J.Has(p, "angle");
                if (round && J.Has(p, "step")) throw ApiException.BadParam("step", "a row takes a step, a pattern round an axis takes axis, center and angle: not both");
                if (round)
                {
                    pattern.Kind = PatternKind.Circular;
                    Vec3 c = toLocal.Apply(Point(p, "center") ?? world.Apply(Vec3.Zero)), n = toLocal.ApplyVector(AxisOf(p, "axis", Vec3.UnitZ)).Normalized();
                    pattern.Axis = A(c).Concat(A(n)).ToArray();
                }
                else
                {
                    var (step, f1) = PlaceOf(doc, J.Get(p, "step") ?? throw ApiException.BadParam("step", "from one to the next, [x, y, z] mm (or axis and center for a pattern round an axis)"), "step", "step");
                    if (step.Length < 1e-9) throw ApiException.BadParam("step", "not zero");
                    pattern.Step = A(toLocal.ApplyVector(step));
                    formulas = f1;
                    if (J.Has(p, "count2"))
                    {
                        var (step2, f2) = PlaceOf(doc, J.Get(p, "step2") ?? throw ApiException.BadParam("step2", "from one row to the next, [x, y, z] mm"), "step2", "step2");
                        pattern.Step2 = A(toLocal.ApplyVector(step2));
                        foreach (var kv in f2 ?? new Dictionary<string, string>()) (formulas ??= new Dictionary<string, string>(StringComparer.Ordinal))[kv.Key] = kv.Value;
                    }
                }
            }

            var made = ModelFeatures.AddPattern(o, sources, pattern);
            made.Expressions = formulas;
            foreach (string name in new[] { "count", "count2", "angle" })
                if (J.Has(p, name)) SetFeature(doc, o, made, name, J.Get(p, name), name, made: true);
            made.Name = NewNames.Of(pattern.Describe());
            // (made of features behind the rollback bar it waits with them: nothing to say yet)
            if (o.Features!.IndexOf(made) is var place && place < o.FeatureNotesTold.Count && o.FeatureNotesTold[place] is { } note && ModelFeatures.SaysFailed(note)) throw ApiException.BadParam("of", note.English);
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
            var notes = o.FeatureNotesTold;
            var s = o.Transform.Scale;
            var b = ModelOps.WorldBounds(doc, new[] { o });
            var features = new JsonArray();
            for (int i = 0; i < (o.Features?.Count ?? 0); i++)
            {
                var f = o.Features![i];
                var j = new JsonObject
                {
                    ["index"] = i, ["id"] = f.Id, ["name"] = f.Name, ["kind"] = f.Kind.ToString().ToLowerInvariant(), ["suppressed"] = f.Suppressed,
                    ["values"] = new JsonObject(ModelFeatures.Dimensions(doc, o, f).GroupBy(d => d.Key).Select(g => new KeyValuePair<string, JsonNode?>(g.Key, J.N(g.First().Value)))),
                    ["note"] = i < notes.Count ? notes[i]?.English : null
                };
                if (f.Pattern != null) j["of"] = J.Strs(f.Pattern.Sources);
                if (f.Expressions is { Count: > 0 }) j["formulas"] = new JsonObject(f.Expressions.Select(kv => new KeyValuePair<string, JsonNode?>(kv.Key, kv.Value)));
                features.Add(j);
            }

            var json = new JsonObject
            {
                ["id"] = o.Id, ["name"] = o.Name, ["features"] = features,
                ["volume_mm3"] = J.N(Math.Abs(mesh.Volume()) * Math.Abs(s.X * s.Y * s.Z)),
                ["size"] = b.IsEmpty ? null : J.Arr(new[] { b.Max.X - b.Min.X, b.Max.Y - b.Min.Y, b.Max.Z - b.Min.Z })
            };
            if (o.AppliedFeatures.Count < features.Count) json["applied"] = o.AppliedFeatures.Count;   // [cubuk-yeri] the rest wait behind the rollback bar
            return json;
        }

        private JsonNode ModelConstrain(JsonObject? p)
        {
            return ModelChange(doc =>
            {
                if (J.Get(p, "rename") is { } names)   // [b51-kopan-baglar]
                {
                    if (!(names is JsonObject ns)) throw ApiException.BadParam("rename", "expected {name: new_name}");
                    foreach (var kv in ns)
                    {
                        var parameter = doc.Parameters?.FirstOrDefault(x => x.Name == kv.Key) ?? throw ApiException.Missing("parameter", kv.Key, (doc.Parameters ?? new List<ModelParameter>()).Select(x => x.Name));
                        if (ModelParameters.Rename(doc, parameter, J.ReqStr(ns, kv.Key).Trim()) is { } why) throw ApiException.BadParam("rename." + kv.Key, why.English);
                    }
                }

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

                if (J.Get(p, "comments") is { } notes)   // [parca-gorunus]
                {
                    if (!(notes is JsonObject ns)) throw ApiException.BadParam("comments", "expected {name: text}");
                    foreach (var kv in ns)
                    {
                        var parameter = doc.Parameters?.FirstOrDefault(x => x.Name == kv.Key) ?? throw ApiException.Missing("parameter", kv.Key, (doc.Parameters ?? new List<ModelParameter>()).Select(x => x.Name));
                        parameter.Comment = Words(ns, kv.Key, 400);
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
                        o.Anchor ??= "bottom";   // [api-cad] a part that changes with a formula keeps its foot where it stands
                        (o.Primitive.Expressions ??= new Dictionary<string, string>(StringComparer.Ordinal))[spec.Key] = formula;
                        o.Invalidate();
                    }
                }

                var problems = ModelParameters.ApplyTold(doc);
                if (problems.Count > 0) throw ApiException.BadParam("parameters", string.Join("; ", problems.Select(x => x.English)));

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
                json["parameters"] = ParametersJson(doc);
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
                else if (ov.TryGetValue(out string? f) && ModelParameters.ValueOf(doc, f ?? "", out offset) is { } err) throw ApiException.BadParam(at + ".offset", err.English);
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
