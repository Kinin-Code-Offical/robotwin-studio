using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [d12-6] A part (the Part page's model, .rwmodel) built through the API: model.new or model.open starts a draft, model.edit
    /// adds shapes and robot parts, moves them, sets their parameters and joins or cuts them (all or none), model.get reads
    /// it back with each object's size, model.save writes the .rwmodel the app opens and model.export a mesh (STL, OBJ, PLY)
    /// for a printer or a world. Lengths in mm and angles in degrees, as on the Part page.
    /// </summary>
    public sealed partial class ApiSession
    {
        private ModelDocument? _model;

        private ModelDocument ModelDraft => _model ?? throw new ApiException(ApiException.NotLoaded, "No part draft: call model.new or model.open first", "no_model");

        private void AddModelMethods()
        {
            Add("model.new", "{title?} → model — an empty part draft", p =>
            {
                _model = new ModelDocument();
                if (J.Str(p, "title") is { } t && t.Trim().Length > 0) _model.Title = t.Trim();
                return ModelJson(_model);
            });
            Add("model.open", "{path} → model — opens a .rwmodel as the draft", p =>
            {
                string path = SafePath(J.ReqStr(p, "path"), ModelDocument.Extension);
                if (!File.Exists(path)) throw ApiException.Missing("file", path);
                _model = ModelDocument.Load(path);
                return ModelJson(_model);
            });
            Add("model.edit", "{ops:[{op: add_shape|add_part|move|set|boolean|duplicate|array|remove, …}], dry_run?} → model — all or nothing", ModelEdit);
            Add("model.get", "→ {title, parameters[{name, expression, value, error?}], objects[{id, name, kind, template?, params{}, formulas?, features?[], position, rotation, scale, size, volume_mm3}], size}", p => ModelJson(ModelDraft));
            Add("model.save", "{path} → path — saves the draft as a .rwmodel (the Part page opens it)", p =>
            {
                string path = SafePath(J.ReqStr(p, "path"), ModelDocument.Extension);
                ModelDraft.Save(path);
                return path;
            });
            AddModelLibraryMethods();   // [api-cad] model.library, model.import (Automation/ApiSession.ModelLibrary.cs)
            Add("model.export", "{path, objects?[]} → {path, triangles, faces?, solids?} — exports it as a mesh (.stl, .obj, .ply) or a solid (.step, .stp); mm", p =>
            {
                string path = SafePath(J.ReqStr(p, "path"), ".stl", ".obj", ".ply", ".step", ".stp");
                var doc = ModelDraft;
                var ids = J.StrList(p, "objects");
                var objects = ids.Count == 0 ? doc.Objects.Where(o => o.Visible).ToList() : ids.Select(id => FindModelObject(doc, id)).ToList();
                if (objects.Count == 0) throw ApiException.BadParam("objects", "the draft has nothing to export");
                if (path.EndsWith(".step", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".stp", StringComparison.OrdinalIgnoreCase)) return ExportStep(doc, objects, path);
                var mesh = ModelOps.ToMeshModel(doc, objects, doc.Title);
                mesh.Save(path, new MeshSaveOptions { Units = MeshUnits.Millimeter });
                return new JsonObject { ["path"] = path, ["triangles"] = mesh.Indices.Count / 3 };
            });
        }

        /// <summary>
        /// [d12-6] The circuit draft's assembly (its Montaj: a world of its boards and parts as 3D parts, kept in the .rwproj):
        /// assembly.open loads it (or an empty one) as the session's world, so world.edit builds it as any world; assembly.save
        /// puts the world as it is now back into the draft, which circuit.save writes.
        /// </summary>
        private void AddAssemblyMethods()
        {
            Add("assembly.open", "→ describe — opens the draft's assembly (an empty one when it has none) as the session's world; world.edit builds it", p =>
            {
                var draft = Draft;
                var world = draft.Montaj != null ? Sandbox.WorldDocument.FromBytes(draft.Montaj)
                    : new Sandbox.WorldDocument { Title = (string.IsNullOrWhiteSpace(draft.Schematic.Title) ? "Proje" : draft.Schematic.Title) + " · Montaj" };
                Load(new JsonObject { ["world_json"] = world.ToJson(), ["firmware"] = false });
                Fresh();
                _journal.Clear();   // a snapshot from here on is this world, as of world.load
                return R.Describe();
            });
            Add("assembly.save", "→ {objects, joints} — writes the session's world as the draft's assembly (circuit.save puts it in the .rwproj)", p =>
            {
                var world = WorldOnly("assembly.save").World;
                Draft.Montaj = world.ToBytes();
                return new JsonObject { ["objects"] = world.Objects.Count, ["joints"] = world.Joints.Count };
            });
        }

        private JsonNode ModelEdit(JsonObject? p)
        {
            var draft = ModelDraft;
            if (!(J.Get(p, "ops") is JsonArray ops) || ops.Count == 0) throw ApiException.BadParam("ops", "expected a list of edits");
            if (ops.Count > 500) throw ApiException.BadParam("ops", "at most 500 edits in one request");
            var doc = ModelDocument.FromJson(draft.ToJson());
            var results = new JsonArray();
            var lost = new List<Told>();
            for (int i = 0; i < ops.Count; i++)
            {
                if (!(ops[i] is JsonObject op)) throw ApiException.BadParam("ops[" + i + "]", "expected an edit (an object)");
                try
                {
                    results.Add(ModelOp(doc, op));
                    lost.AddRange(doc.FollowFaces());   // [analiz-yuzey] after each edit: what a study or a region was picked on
                }
                catch (ApiException ex)
                {
                    throw ex.Prefixed("ops[" + i + "]: ");
                }
            }

            if (J.Bool(p, "dry_run", false)) return WithLost(new JsonObject { ["dry_run"] = true, ["results"] = results }, lost);   // [api-atomik] checked, not applied
            Remember(new EditState { Kind = "model", Model = draft.ToJson() });
            _model = doc;
            var json = (JsonObject)ModelJson(doc);
            json["results"] = results;
            return WithLost(json, lost);
        }

        /// <summary>[analiz-yuzey] An edit's answer with what it took a picked surface from (a study's fixture or load, a flexible region), when it did.</summary>
        private static JsonObject WithLost(JsonObject answer, List<Told> lost)
        {
            if (lost.Count > 0) answer["warnings"] = new JsonArray(lost.Select(x => (JsonNode)x.English).ToArray());
            return answer;
        }

        private static readonly Dictionary<string, string[]> ModelFields = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["add_shape"] = new[] { "op", "kind", "params", "at", "name", "path", "heights", "holes" },
            ["add_part"] = new[] { "op", "template", "params", "at", "name" },
            ["move"] = new[] { "op", "id", "position", "rotation", "scale" },
            ["set"] = new[] { "op", "id", "params", "name", "path", "heights", "holes" },
            ["boolean"] = new[] { "op", "target", "tools", "mode", "keep_tools" },
            ["duplicate"] = new[] { "op", "id" },
            ["array"] = new[] { "op", "id", "count", "step", "axis", "center", "angle" },
            ["remove"] = new[] { "op", "id" },
        };

        /// <summary>The shapes the API adds, by the names the Part page's library gives them in English.</summary>
        private static readonly PrimitiveKind[] ApiShapes =
        {
            PrimitiveKind.Box, PrimitiveKind.Cylinder, PrimitiveKind.Cone, PrimitiveKind.Sphere, PrimitiveKind.Torus, PrimitiveKind.Tube, PrimitiveKind.Wedge,
            PrimitiveKind.Plate, PrimitiveKind.Helix, PrimitiveKind.Extrude, PrimitiveKind.Revolve, PrimitiveKind.Loft, PrimitiveKind.Sweep, PrimitiveKind.Wrap, PrimitiveKind.Boundary
        };

        private JsonNode? ModelOp(ModelDocument doc, JsonObject op)
        {
            string kind = J.ReqStr(op, "op");
            if (!ModelFields.TryGetValue(kind, out var fields)) throw ApiException.Missing("op", kind, ModelFields.Keys);
            ApiException.OnlyFields(op, "'" + kind + "'", fields);   // [api-fields]
            switch (kind)
            {
                case "add_shape":
                {
                    string name = J.ReqStr(op, "kind");
                    var shape = ApiShapes.FirstOrDefault(k => string.Equals(k.ToString(), name, StringComparison.OrdinalIgnoreCase));
                    if (!ApiShapes.Any(k => string.Equals(k.ToString(), name, StringComparison.OrdinalIgnoreCase)))
                        throw ApiException.Missing("kind", name, ApiShapes.Select(k => k.ToString().ToLowerInvariant()));
                    var at = Point(op, "at") ?? Vec3.Zero;
                    var o = ModelOps.AddPrimitive(doc, shape, at.X, at.Y, at.Z);
                    if (J.Str(op, "name") is { } n) o.Name = n;
                    SetShapeLists(o, op);
                    SetParams(doc, o, PrimitiveSchema.For(shape), J.Get(op, "params") as JsonObject);
                    o.Anchor = "bottom";   // [api-cad] placed by the point it stands on, and kept there when it changes
                    o.Transform.Position = new Vec3(at.X, at.Y, at.Z + PrimitiveSchema.BottomOffset(o.Primitive!));
                    return o.Id;
                }

                case "add_part":
                {
                    string id = J.ReqStr(op, "template");
                    var t = RobotParts.Find(id) ?? throw ApiException.Missing("template", id, RobotParts.All.Select(x => x.Id));
                    var at = Point(op, "at") ?? Vec3.Zero;
                    var added = RobotParts.Insert(doc, t.Id, at.X, at.Y);
                    if (J.Get(op, "params") is JsonObject ps) SetParams(doc, added[0], t.Params, ps);
                    added[0].Transform.Position = new Vec3(at.X, at.Y, at.Z + PrimitiveSchema.BottomOffset(added[0].Primitive!));   // its own foot, at the height asked
                    added[0].Anchor = "bottom";
                    if (J.Str(op, "name") is { } n) added[0].Name = n;
                    return J.Strs(added.Select(o => o.Id));
                }

                case "move":
                {
                    var o = FindModelObject(doc, J.ReqStr(op, "id"));
                    if (Point(op, "position") is { } pos) o.Transform.Position = pos;
                    if (Point(op, "rotation") is { } rot) o.Transform.Rotation = rot;
                    if (Point(op, "scale") is { } sc)
                    {
                        if (sc.X <= 0 || sc.Y <= 0 || sc.Z <= 0) throw ApiException.BadParam("scale", "every factor above zero");
                        o.Transform.Scale = sc;
                    }

                    return o.Id;
                }

                case "set":
                {
                    var o = FindModelObject(doc, J.ReqStr(op, "id"));
                    if (J.Str(op, "name") is { } n) o.Name = n;
                    ModelFeatures.Following(o, () => SetShapeLists(o, op));
                    if (J.Get(op, "params") is JsonObject ps)
                    {
                        if (o.Primitive == null) throw ApiException.BadParam("params", o.Name + " is a mesh: it has no parameters");
                        var specs = o.Primitive.Template is { } tid && RobotParts.Find(tid) is { } t ? t.Params : PrimitiveSchema.For(o.Primitive.Kind);
                        SetParams(doc, o, specs, ps);
                    }

                    return o.Id;
                }

                case "boolean":
                {
                    var target = FindModelObject(doc, J.ReqStr(op, "target"));
                    var tools = J.StrList(op, "tools").Select(id => FindModelObject(doc, id)).ToList();
                    if (tools.Count == 0) throw ApiException.BadParam("tools", "at least one object to join, cut or intersect with");
                    if (tools.Contains(target)) throw ApiException.BadParam("tools", "the target cannot be its own tool");
                    var mode = (J.Str(op, "mode") ?? "union").Trim().ToLowerInvariant() switch
                    {
                        "union" or "join" => BooleanOp.Union,
                        "difference" or "cut" => BooleanOp.Difference,
                        "intersection" or "intersect" => BooleanOp.Intersection,
                        var m => throw ApiException.Missing("mode", m, new[] { "union", "difference", "intersection" })
                    };
                    return ModelOps.Boolean(doc, target, tools, mode, J.Bool(op, "keep_tools", false)).Id;
                }

                case "array":   // [api-cad] copies of the whole object, each a part of its own
                {
                    var o = FindModelObject(doc, J.ReqStr(op, "id"));
                    int count = J.Int(op, "count") ?? throw ApiException.BadParam("count", "how many, the original included");
                    if (count < 2 || count > 1000) throw ApiException.BadParam("count", "2 … 1000");
                    if (J.Has(op, "step") == (J.Has(op, "axis") || J.Has(op, "center"))) throw ApiException.BadParam("step", "a step for a row, or an axis and a center for a ring");
                    var copies = J.Has(op, "step") ? ModelOps.ArrayLinear(doc, new[] { o }, count, Point(op, "step")!.Value)
                        : ModelOps.ArrayCircular(doc, new[] { o }, count, J.Num(op, "angle", -360, 360) ?? 360, AxisOf(op, "axis", Vec3.UnitZ), Point(op, "center") ?? Vec3.Zero);
                    return J.Strs(ModelOps.TopOf(copies).Select(c => c.Id));   // what hangs on a copy goes with it
                }

                case "duplicate":
                    return ModelOps.Duplicate(doc, new[] { FindModelObject(doc, J.ReqStr(op, "id")) })[0].Id;

                case "remove":
                {
                    var o = FindModelObject(doc, J.ReqStr(op, "id"));
                    doc.Remove(o);
                    return o.Id;
                }
            }

            return null;
        }

        /// <summary>
        /// Sets a shape's or a part's parameters by their keys, each within its range (an unknown key is refused with the likely one).
        /// [api-cad] A value is a number, a formula of the model's parameters (kept, and worked out again when they change) or, where a
        /// size is picked from a standard, its name ("M6"). The part's foot stays where it stands.
        /// </summary>
        private static void SetParams(ModelDocument doc, ModelObject o, IReadOnlyList<ParamSpec> specs, JsonObject? ps)
        {
            if (ps == null) return;
            var spec = o.Primitive!;
            var values = new List<(ParamSpec Spec, double Value, string? Formula)>();
            foreach (var kv in ps)
            {
                var s = specs.FirstOrDefault(x => string.Equals(x.Key, kv.Key, StringComparison.OrdinalIgnoreCase))
                        ?? throw ApiException.Missing("param", kv.Key, specs.Select(x => x.Key));
                string where = "params." + kv.Key;
                var (d, formula) = s.Choices != null ? ChoiceOf(doc, s, kv.Value, where) : NumberOrFormula(doc, kv.Value, where);
                if (d < s.Min || d > s.Max) throw ApiException.BadParam(where, "must be within " + s.Min + " … " + s.Max + " " + s.Unit);
                values.Add((s, s.Clamp(d), formula));
            }

            ModelFeatures.KeepFoot(o, () =>
            {
                foreach (var (s, d, formula) in values)
                {
                    spec.Set(s.Key, d);
                    if (formula != null) (spec.Expressions ??= new Dictionary<string, string>(StringComparer.Ordinal))[s.Key] = formula;
                    else spec.Expressions?.Remove(s.Key);
                }

                if (spec.Expressions is { Count: 0 }) spec.Expressions = null;
            });
        }

        /// <summary>[api-cad] The lists a shape is made from: a sweep's path, a boundary solid's heights, a plate's own holes.</summary>
        private static void SetShapeLists(ModelObject o, JsonObject op)
        {
            if (!J.Has(op, "path") && !J.Has(op, "heights") && !J.Has(op, "holes")) return;
            var spec = o.Primitive ?? throw ApiException.BadParam("id", o.Name + " is a mesh: it has no parameters");
            if (J.Has(op, "path"))
            {
                if (spec.Kind != PrimitiveKind.Sweep) throw ApiException.BadParam("path", "only a sweep follows a path");
                var path = Points(op, "path");
                if (path.Count < 2) throw ApiException.BadParam("path", "at least two points");
                spec.Path = path.SelectMany(v => new[] { v.X, v.Y, v.Z }).ToList();
            }

            if (J.Has(op, "heights"))
            {
                if (spec.Kind != PrimitiveKind.Boundary) throw ApiException.BadParam("heights", "only a boundary solid has heights");
                var heights = J.Get(op, "heights") is JsonArray a && a.Count >= 2 && a.All(x => J.TryNumber(x, out _)) ? a.Select(x => (double)x!).ToList() : throw ApiException.BadParam("heights", "expected at least two numbers (mm), rising");
                for (int i = 1; i < heights.Count; i++)
                    if (heights[i] <= heights[i - 1]) throw ApiException.BadParam("heights", "each above the one before");
                spec.Sections ??= new List<Sketch2D>();
                while (spec.Sections.Count < heights.Count) spec.Sections.Add(spec.Sections.Count > 0 ? spec.Sections[spec.Sections.Count - 1].Clone() : new Sketch2D());
                spec.Sections.RemoveRange(heights.Count, spec.Sections.Count - heights.Count);
                spec.Heights = heights;
            }

            if (J.Has(op, "holes"))
            {
                if (spec.Kind != PrimitiveKind.Plate) throw ApiException.BadParam("holes", "only a plate lists its holes; model.feature drills any part");
                if (!(J.Get(op, "holes") is JsonArray holes)) throw ApiException.BadParam("holes", "expected [{x, y, d}]");
                spec.Holes = holes.Select((h, i) =>
                {
                    var one = h as JsonObject ?? throw ApiException.BadParam("holes[" + i + "]", "expected {x, y, d}");
                    ApiException.OnlyFields(one, "holes[" + i + "]", new[] { "x", "y", "d" });
                    return new HoleSpec { X = J.ReqNum(one, "x", -1e4, 1e4), Y = J.ReqNum(one, "y", -1e4, 1e4), D = J.ReqNum(one, "d", 0.01, 1e4) };
                }).ToList();
            }

            o.Invalidate();
        }

        private static Vec3? Point(JsonObject op, string name)
        {
            if (J.Get(op, name) is not { } n) return null;
            if (n is JsonArray a && a.Count == 3 && a.All(x => x is JsonValue jv && jv.TryGetValue(out double _)))
                return new Vec3((double)a[0]!, (double)a[1]!, (double)a[2]!);
            throw ApiException.BadParam(name, "expected [x, y, z]");
        }

        private static ModelObject FindModelObject(ModelDocument doc, string key) =>
            doc.Find(key) ?? doc.Objects.FirstOrDefault(o => string.Equals(o.Name, key, StringComparison.OrdinalIgnoreCase))
            ?? throw ApiException.Missing("object", key, doc.Objects.SelectMany(o => new[] { o.Id, o.Name }));

        private static JsonNode ModelJson(ModelDocument doc)
        {
            JsonArray V(Vec3 v) => J.Arr(new[] { v.X, v.Y, v.Z });
            var objects = new JsonArray();
            foreach (var o in doc.Objects)
            {
                var b = ModelOps.WorldBounds(doc, new[] { o });
                var j = new JsonObject
                {
                    ["id"] = o.Id, ["name"] = o.Name,
                    ["kind"] = o.Primitive == null ? "mesh" : o.Primitive.Template != null ? "part" : o.Primitive.Kind.ToString().ToLowerInvariant(),
                    ["position"] = V(o.Transform.Position), ["rotation"] = V(o.Transform.Rotation), ["scale"] = V(o.Transform.Scale),
                    ["size"] = b.IsEmpty ? null : V(b.Max - b.Min), ["volume_mm3"] = J.N(Math.Abs(o.LocalMesh().Volume() * doc.WorldMatrix(o).Determinant))
                };
                if (o.Primitive?.Template is { } tid) j["template"] = tid;
                if (o.Primitive != null)
                {
                    var ps = new JsonObject();
                    foreach (var kv in o.Primitive.Values.OrderBy(kv => kv.Key, StringComparer.Ordinal)) ps[kv.Key] = J.N(kv.Value);
                    j["params"] = ps;
                    if (o.Primitive.Expressions is { Count: > 0 } bound) j["formulas"] = new JsonObject(bound.Select(kv => new KeyValuePair<string, JsonNode?>(kv.Key, kv.Value)));   // [api-cad]
                    if (o.Primitive.Sketch?.Constrained != null) j["sketch"] = true;
                }

                if (o.Features is { Count: > 0 }) j["features"] = FeatureJson(doc, o)["features"]!.DeepClone();   // [api-cad]

                objects.Add(j);
            }

            var all = ModelOps.WorldBounds(doc, doc.Objects);
            var json = new JsonObject { ["title"] = doc.Title, ["objects"] = objects, ["size"] = all.IsEmpty ? null : V(all.Max - all.Min) };
            if (doc.Parameters is { Count: > 0 })
            {
                ModelParameters.Evaluate(doc);
                json["parameters"] = ParametersJson(doc);
            }

            return json;
        }

        private static JsonArray ParametersJson(ModelDocument doc) => new JsonArray((doc.Parameters ?? new List<ModelParameter>()).Select(x =>
        {
            var one = new JsonObject { ["name"] = x.Name, ["expression"] = x.Expression, ["value"] = x.Error == null ? J.N(x.Value) : null };
            if (x.ErrorTold is { } why) one["error"] = why.English;   // a formula of an opened file that has no value: its last one was given as if it had
            return (JsonNode)one;
        }).ToArray());
    }
}
