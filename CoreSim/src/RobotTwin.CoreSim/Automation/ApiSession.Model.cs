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
            Add("model.new", "{title?} → model — boş bir parça taslağı", p =>
            {
                _model = new ModelDocument();
                if (J.Str(p, "title") is { } t && t.Trim().Length > 0) _model.Title = t.Trim();
                return ModelJson(_model);
            });
            Add("model.open", "{path} → model — bir .rwmodel'i taslak olarak açar", p =>
            {
                string path = SafePath(J.ReqStr(p, "path"), ModelDocument.Extension);
                if (!File.Exists(path)) throw ApiException.Missing("file", path);
                _model = ModelDocument.Load(path);
                return ModelJson(_model);
            });
            Add("model.edit", "{ops:[{op: add_shape|add_part|move|set|boolean|duplicate|remove, …}], dry_run?} → model — hep ya da hiç", ModelEdit);
            Add("model.get", "→ {title, objects[{id, name, kind, template?, params{}, position, rotation, scale, size}], size}", p => ModelJson(ModelDraft));
            Add("model.save", "{path} → path — taslağı .rwmodel olarak kaydeder (Parça sayfasında açılır)", p =>
            {
                string path = SafePath(J.ReqStr(p, "path"), ModelDocument.Extension);
                ModelDraft.Save(path);
                return path;
            });
            Add("model.export", "{path, objects?[]} → {path, triangles} — ağ olarak dışa aktarır (.stl, .obj, .ply; mm)", p =>
            {
                string path = SafePath(J.ReqStr(p, "path"), ".stl", ".obj", ".ply");
                var doc = ModelDraft;
                var ids = J.StrList(p, "objects");
                var objects = ids.Count == 0 ? doc.Objects.Where(o => o.Visible).ToList() : ids.Select(id => FindModelObject(doc, id)).ToList();
                if (objects.Count == 0) throw ApiException.BadParam("objects", "the draft has nothing to export");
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
            Add("assembly.open", "→ describe — taslağın montajını (yoksa boş bir montajı) oturumun dünyası olarak açar; world.edit ile kurulur", p =>
            {
                var draft = Draft;
                var world = draft.Montaj != null ? Sandbox.WorldDocument.FromBytes(draft.Montaj)
                    : new Sandbox.WorldDocument { Title = (string.IsNullOrWhiteSpace(draft.Schematic.Title) ? "Proje" : draft.Schematic.Title) + " · Montaj" };
                Load(new JsonObject { ["world_json"] = world.ToJson(), ["firmware"] = false });
                return R.Describe();
            });
            Add("assembly.save", "→ {objects, joints} — oturumdaki dünyayı taslağın montajı olarak yazar (circuit.save onu .rwproj'a koyar)", p =>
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
            for (int i = 0; i < ops.Count; i++)
            {
                if (!(ops[i] is JsonObject op)) throw ApiException.BadParam("ops[" + i + "]", "expected an edit (an object)");
                try
                {
                    results.Add(ModelOp(doc, op));
                }
                catch (ApiException ex)
                {
                    throw ex.Prefixed("ops[" + i + "]: ");
                }
            }

            if (J.Bool(p, "dry_run", false)) return new JsonObject { ["dry_run"] = true, ["results"] = results };   // [api-atomik] checked, not applied
            Remember(new EditState { Kind = "model", Model = draft.ToJson() });
            _model = doc;
            var json = (JsonObject)ModelJson(doc);
            json["results"] = results;
            return json;
        }

        private static readonly Dictionary<string, string[]> ModelFields = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["add_shape"] = new[] { "op", "kind", "params", "at", "name" },
            ["add_part"] = new[] { "op", "template", "params", "at", "name" },
            ["move"] = new[] { "op", "id", "position", "rotation", "scale" },
            ["set"] = new[] { "op", "id", "params", "name" },
            ["boolean"] = new[] { "op", "target", "tools", "mode", "keep_tools" },
            ["duplicate"] = new[] { "op", "id" },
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
                    SetParams(o.Primitive!, PrimitiveSchema.For(shape), J.Get(op, "params") as JsonObject);
                    o.Transform.Position = new Vec3(at.X, at.Y, at.Z + PrimitiveSchema.BottomOffset(o.Primitive!));
                    return o.Id;
                }

                case "add_part":
                {
                    string id = J.ReqStr(op, "template");
                    var t = RobotParts.Find(id) ?? throw ApiException.Missing("template", id, RobotParts.All.Select(x => x.Id));
                    var at = Point(op, "at") ?? Vec3.Zero;
                    var added = RobotParts.Insert(doc, t.Id, at.X, at.Y);
                    if (J.Get(op, "params") is JsonObject ps) SetParams(added[0].Primitive!, t.Params, ps);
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
                    if (J.Get(op, "params") is JsonObject ps)
                    {
                        if (o.Primitive == null) throw ApiException.BadParam("params", o.Name + " is a mesh: it has no parameters");
                        var specs = o.Primitive.Template is { } tid && RobotParts.Find(tid) is { } t ? t.Params : PrimitiveSchema.For(o.Primitive.Kind);
                        SetParams(o.Primitive, specs, ps);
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

        /// <summary>Sets a shape's or a part's parameters by their keys, each within its range (an unknown key is refused with the likely one).</summary>
        private static void SetParams(PrimitiveSpec spec, IReadOnlyList<ParamSpec> specs, JsonObject? ps)
        {
            if (ps == null) return;
            foreach (var kv in ps)
            {
                var s = specs.FirstOrDefault(x => string.Equals(x.Key, kv.Key, StringComparison.OrdinalIgnoreCase))
                        ?? throw ApiException.Missing("param", kv.Key, specs.Select(x => x.Key));
                if (!(kv.Value is JsonValue v) || !v.TryGetValue(out double d) || !double.IsFinite(d)) throw ApiException.BadParam("params." + kv.Key, "expected a number");
                if (d < s.Min || d > s.Max) throw ApiException.BadParam("params." + kv.Key, "must be within " + s.Min + " … " + s.Max + " " + s.Unit);
                spec.Set(s.Key, s.Clamp(d));
            }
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
                    ["size"] = b.IsEmpty ? null : V(b.Max - b.Min)
                };
                if (o.Primitive?.Template is { } tid) j["template"] = tid;
                if (o.Primitive != null)
                {
                    var ps = new JsonObject();
                    foreach (var kv in o.Primitive.Values.OrderBy(kv => kv.Key, StringComparer.Ordinal)) ps[kv.Key] = J.N(kv.Value);
                    j["params"] = ps;
                }

                objects.Add(j);
            }

            var all = ModelOps.WorldBounds(doc, doc.Objects);
            return new JsonObject { ["title"] = doc.Title, ["objects"] = objects, ["size"] = all.IsEmpty ? null : V(all.Max - all.Min) };
        }
    }
}
