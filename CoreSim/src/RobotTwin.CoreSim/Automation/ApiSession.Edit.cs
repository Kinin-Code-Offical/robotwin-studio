using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [d12-6] Building a world through the API: parts and bodies added, moved, set, removed, cables connected and taken off,
    /// all of a request or none of it, and the world built again from its start with the load's own settings (seed, firmware,
    /// solver). What can be added comes from <c>parts.list</c>, the app's own part catalogue.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddEditMethods()
        {
            Add("parts.list", "{query?, category?, max?} → [{id, name, category, name_en, category_en, part, pins[]}] — the parts a world takes (presets and parts), all of them unless max asks for the first few; query and category are looked for in both languages", p =>
            {
                string? query = J.Str(p, "query"), category = J.Str(p, "category");
                int max = J.Int(p, "max", 1, 1_000_000) ?? int.MaxValue;   // [kesik-liste] a list has nowhere to say it was cut: it is, only when asked
                bool Has(string text) => text.IndexOf(query!, StringComparison.OrdinalIgnoreCase) >= 0 || CatalogueEnglish.Find(text)?.IndexOf(query!, StringComparison.OrdinalIgnoreCase) >= 0;
                bool Wanted(string id, string name, string cat, string description) =>
                    (category == null || string.Equals(cat, category, StringComparison.OrdinalIgnoreCase) || string.Equals(CatalogueEnglish.Find(cat), category, StringComparison.OrdinalIgnoreCase))
                    && (query == null || id.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 || Has(name) || Has(description));
                var lib = _host.Library;
                // the catalogue's ready parts (a TT motor, a 4×AA pack: a part with its values) first, then the bare parts
                var rows = lib.Presets.Where(x => Wanted(x.Id, x.Name, x.Category, x.Description))
                    .Select(x => (x.Id, x.Name, x.Category, Part: x.PartId))
                    .Concat(lib.Parts.Where(d => Wanted(d.Id, d.Name, d.Category, d.Description)).Select(d => (d.Id, d.Name, d.Category, Part: d.Id)))
                    .Concat(DriveParts.All.Where(d => Wanted(d.Id, d.Name, DriveParts.Group, d.Description)).Select(d => (d.Id, d.Name, Category: DriveParts.Group, Part: d.Id)))   // [guc-aktarim-api]
                    .GroupBy(x => x.Id, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
                    .Take(max);
                return new JsonArray(rows.Select(x => (JsonNode)new JsonObject
                {
                    ["id"] = x.Id, ["name"] = x.Name, ["category"] = x.Category,
                    ["name_en"] = CatalogueEnglish.Of(x.Name), ["category_en"] = CatalogueEnglish.Of(x.Category), ["part"] = x.Part,
                    ["pins"] = J.Strs(lib.Find(x.Part)?.Pins.Select(pin => pin.Name) ?? Enumerable.Empty<string>()),
                }).ToArray());
            });
            Add("parts.describe", "{part} → {id, name, name_en, description, description_en, category, category_en, part, footprint?, pins[{name, pad}], params[{key, name, name_en, unit, default, value, choices?, choices_en?, needs?[{key, value?}]}]} — what a part of parts.list is and the settings circuit.edit and world.edit take for it in params: default is the bare part's, value this ready part's; one with needs matters only while one of those settings has the value (above 0 when none is given)", DescribePart);
            Add("world.edit", "{ops:[{op: add_part|add_body|add_light|add_model|move|set|remove|connect|cable|disconnect|layers|join|joint|unjoin|couple|assemble|fit_belt|uncouple|mate|mate_joint|explode|tolerance|environment|flow_box|about|terrain|ground|add_prop|add_urdf|add_robot|refresh_robot|remove_robot|unlink_robot|refresh_board|revert|scatter|friction_pair|material|air|object_air|field|behavior|script|panel|screen|widget|alarm, …}], dry_run?} → {ids[], world, warnings?, mechanism?{joined[], problems[]}} | dry_run: {ids[], would{added[], removed[], changed[], joints, cables}} — all or nothing; the world is built again from its start; world.undo takes it back", Edit);
            Add("edit.undo", "→ {undone: world.edit | circuit.edit | model.edit, left, world?} — the last edit (world, circuit or board, part model) taken back; as many as 50", p => UndoRedo(true));
            Add("edit.redo", "→ {redone, left, world?} — the edit edit.undo took back, again", p => UndoRedo(false));
            Add("world.undo", "→ edit.undo", p => UndoRedo(true));
            Add("world.redo", "→ edit.redo", p => UndoRedo(false));
            Add("project.map", "{folder, depth=3} → {folder, documents[{path, kind, title, modified, unreadable, used_in[], uses[]}]} — the folder's documents; which world uses which project as a robot or a board, and whether it is up to date", Map);
            Add("project.validate", "{path (a .rwproj, .rwworld, .rwpart, model file or a folder), depth=3} → {documents, errors, warnings, clean, issues[{document, severity, code, subject, detail}]} — the documents opened with the app's own loaders: what would not open whole and editable (unreadable, unknown_part, broken_link, missing_file, missing_field, duplicate, erc; warnings out_of_date, unknown_material, unread_value, no_firmware, outside_workspace)", ValidateProject);
            Add("world.links", "→ {robots[{id, name, path, state, objects[]}], boards[{design, name, path, state, objects[]}]} — the robots and boards linked to their projects; state: up_to_date|source_changed|source_missing|source_unreadable|outside_workspace", Links);
        }

        /// <summary>[api-atomik] How many edits world.undo can take back.</summary>
        private const int UndoDepth = 50;

        /// <summary>[api-atomik] An edit's before: which draft (world, circuit and board, part model) and how it was.</summary>
        private sealed class EditState
        {
            public string Kind = "world";
            public byte[]? World;   // [terrain] the world's file (.rwworld): its terrain and embedded designs with it, which its JSON leaves out
            public byte[]? Package;
            public string? Model;
        }

        private readonly List<EditState> _undo = new List<EditState>(), _redo = new List<EditState>();

        private EditState Current(string kind) => kind switch
        {
            "world" => new EditState { Kind = kind, World = Design((WorldRunner)R).ToBytes() },
            "model" => new EditState { Kind = kind, Model = ModelDraft.ToJson() },
            _ => new EditState { Kind = kind, Package = Draft.ToBytes() },
        };

        /// <summary>[api-atomik] A draft's state before its edit goes on the undo list (the redo list starts again).</summary>
        private void Remember(EditState before)
        {
            _undo.Add(before);
            if (_undo.Count > UndoDepth) _undo.RemoveAt(0);
            _redo.Clear();
        }

        /// <summary>[api-atomik] What an edit would change: the objects it adds, removes and changes (by id and name).</summary>
        private static JsonObject Would(WorldDocument before, WorldDocument after)
        {
            JsonNode Row(WorldObject o) => new JsonObject { ["id"] = o.Id, ["name"] = o.Name };
            var was = before.Objects.ToDictionary(o => o.Id, o => o, StringComparer.Ordinal);
            var now = after.Objects.ToDictionary(o => o.Id, o => o, StringComparer.Ordinal);
            string Json(WorldObject o) => System.Text.Json.JsonSerializer.Serialize(o);
            return new JsonObject
            {
                ["added"] = new JsonArray(after.Objects.Where(o => !was.ContainsKey(o.Id)).Select(Row).ToArray()),
                ["removed"] = new JsonArray(before.Objects.Where(o => !now.ContainsKey(o.Id)).Select(Row).ToArray()),
                ["changed"] = new JsonArray(after.Objects.Where(o => was.TryGetValue(o.Id, out var old) && Json(old) != Json(o)).Select(Row).ToArray()),
                ["joints"] = after.Joints.Count - before.Joints.Count,
                ["cables"] = after.Cables.Count - before.Cables.Count,
            };
        }

        /// <summary>[api-atomik] The last edit (of the world, the circuit or board, the part model) taken back or done again.</summary>
        private JsonNode UndoRedo(bool undo)
        {
            var from = undo ? _undo : _redo;
            var to = undo ? _redo : _undo;
            if (from.Count == 0)
                throw new ApiException(ApiException.InvalidParams, undo ? "Nothing to undo: no edit since the world was loaded" : "Nothing to redo", undo ? "nothing_to_undo" : "nothing_to_redo");
            var target = from[from.Count - 1];
            to.Add(Current(target.Kind));
            from.RemoveAt(from.Count - 1);
            var r = new JsonObject { [undo ? "undone" : "redone"] = target.Kind switch { "world" => "world.edit", "model" => "model.edit", _ => "circuit.edit" }, ["left"] = from.Count };
            switch (target.Kind)
            {
                case "world":
                    if (!(R is WorldRunner w)) throw new ApiException(ApiException.Unsupported, "the world's edit can be undone in its world only", "unsupported", null);
                    _warnings = null;
                    Reload(w, WorldDocument.FromBytes(target.World!));
                    r["world"] = R.Describe();
                    if (_warnings is { Count: > 0 } said) r["warnings"] = J.Strs(said);
                    break;
                case "model":
                    _model = RobotTwin.CoreSim.Modeling.ModelDocument.FromJson(target.Model!);
                    break;
                default:
                    _draft = ProjectPackage.FromBytes(target.Package!);
                    break;
            }

            return r;
        }

        /// <summary>The edits on a copy of the world; the copy loaded in its place only when every one of them took.</summary>
        private JsonNode Edit(JsonObject? p)
        {
            try
            {
                return EditAll(p);
            }
            finally
            {
                DropEditScripts();   // [davranis-api]
                if (Runner is WorldRunner now) Analysis.Fem.UserMaterials.Use(now.World.Materials);   // [malzeme-api] a try-out or a refused edit leaves the solvers' materials as they were
            }
        }

        private JsonNode EditAll(JsonObject? p)
        {
            if (!(R is WorldRunner w)) throw new ApiException(ApiException.Unsupported, "world.edit needs a world (load one first; a vehicle or a circuit is not edited this way)", "unsupported", null);
            if (!(J.Get(p, "ops") is JsonArray ops) || ops.Count == 0) throw ApiException.BadParam("ops", "expected a list of edits");
            if (ops.Count > 500) throw ApiException.BadParam("ops", "at most 500 edits in one request");
            var doc = Design(w).Clone();   // a copy of the design (its terrain too): an edit that fails leaves the loaded world as it was
            _warnings = new List<string>();
            _joined.Clear();
            var ids = new JsonArray();
            for (int i = 0; i < ops.Count; i++)
            {
                if (!(ops[i] is JsonObject op)) throw ApiException.BadParam("ops[" + i + "]", "expected an edit (an object)");
                try
                {
                    ids.Add(EditOne(doc, op));
                }
                catch (ApiException ex)
                {
                    throw ex.Prefixed("ops[" + i + "]: ");
                }
            }

            SettleMates(doc, ops);   // [montaj-api]
            SayBuried(Design(w), doc, ops);   // [arazi-api]
            SayPanelProblems(doc, ops);   // [panel-api]
            var before = Design(w);
            // [guc-aktarim-api] what the drive parts' places join, before the answer: a gear on its shaft, a shaft in its bearings, two gears that mesh
            JsonObject? machine = null;
            if (doc.Objects.Any(o => DriveParts.Of(o) != null))
            {
                var found = DriveAssembly.Assemble(doc);
                machine = Mechanism(_joined.Concat(found.Links), found.Problems);
            }

            if (J.Bool(p, "dry_run", false))
            {
                var tried = new JsonObject { ["dry_run"] = true, ["ids"] = ids, ["would"] = Would(before, doc) };   // [api-atomik] checked, not applied
                if (machine != null) tried["mechanism"] = machine;
                return tried;
            }

            Remember(new EditState { Kind = "world", World = before.ToBytes() });   // [api-atomik] the design before the edit, for edit.undo
            Reload(w, doc);
            var result = new JsonObject { ["ids"] = ids, ["world"] = R.Describe() };
            if (machine != null) result["mechanism"] = machine;
            if (_warnings is { Count: > 0 } said) result["warnings"] = J.Strs(said);   // [api-parametre] parameters no body reads, kept
            return result;
        }

        /// <summary>[guc-aktarim-api] What this request's edits have joined already, in the assembler's words.</summary>
        private readonly List<string> _joined = new List<string>();

        /// <summary>[guc-aktarim-api] What the drive parts joined and what keeps them from working, in the language asked for.</summary>
        private static JsonObject Mechanism(IEnumerable<string> links, IEnumerable<string> problems) =>
            new JsonObject { ["joined"] = J.Strs(links.Select(NewNames.Of)), ["problems"] = J.Strs(problems.Select(NewNames.Of)) };

        /// <summary>[arazi-api] Ground raised over what stands on it: a start inside the ground throws it out, so the edit says which.</summary>
        private static void SayBuried(WorldDocument before, WorldDocument after, JsonArray ops)
        {
            if (after.Terrain == null || !ops.Any(x => J.Str(x as JsonObject, "op") == "terrain")) return;
            bool Under(WorldDocument doc, WorldObject o) => o.Pose.Z < WorldBuilding.GroundZ(doc, o.Pose.X, o.Pose.Y) - 0.001;
            var buried = after.Objects.Where(o => o.Kind != WorldObjectKind.Empty && Under(after, o) && !(before.Find(o.Id) is { } was && Under(before, was))).Select(o => o.Name).ToList();
            if (buried.Count > 0) Warn("terrain: the ground now stands above the foot of " + string.Join(", ", buried.Take(20)) + (buried.Count > 20 ? " …" : string.Empty) + " (op 'ground' puts an object on it)");
        }

        /// <summary>
        /// The world built again from its start with the load's own settings, as an edited document (world.edit, region.set):
        /// the world as a world_json load, the sensors added through the API with it (they were lost with the old run), those
        /// on an object the edits took away left out.
        /// </summary>
        private void Reload(WorldRunner w, WorldDocument doc)
        {
            var load = (JsonObject)(_loadParams?.DeepClone() ?? new JsonObject());
            // [api-0.13] "environment" too: the document already holds what the load set (its obstacles, friction …); applied
            // again on top, every edit added the load's obstacles once more (one became three after two edits)
            // [api-geometri] the geometry it was loaded with goes on (a baked file named, or the one beside its file): built again
            // without it, every cable lost its plug places and ran without physics after an edit (objects the edit added take
            // the approximate geometry, as a baked file's unknown objects always have)
            string? baked = J.Str(load, "geometry");
            if (baked == null && J.Str(load, "path") is { } from)
            {
                string beside = SafePath(from, WorldDocument.Extension, ".rwproj", ".rwpkg", ".json") + BakedGeometry.Suffix;
                if (File.Exists(beside)) baked = beside;
            }

            foreach (var key in new[] { "path", "example", "world_json", "world_data", "project_data", "geometry", "sensors", "environment" }) load.Remove(key);
            if (baked != null) load["geometry"] = baked;
            // [terrain] the whole world file, not its JSON: the terrain and the embedded designs are not in the JSON, and loaded
            // as world_json the edited world had no ground (and was saved without it); a snapshot's restore loads it so too
            load["world_data"] = Convert.ToBase64String(doc.ToBytes());
            var carried = w.Sensors.Specs.Where(s => s.Asked != null && (s.Object == null || doc.Find(s.Object) != null))
                .Select(s => (JsonNode)s.Asked!.DeepClone()).ToArray();
            if (carried.Length > 0) load["sensors"] = new JsonArray(carried);
            Load(load);
            // [snapshot] a new start, as world.load: a snapshot from here on is this world (the edits are in it) and what is
            // done to it. The edit was journaled while the load already held it, so a restore made the edits twice (two
            // cables became four) and made again the steps taken before it.
            _journal.Clear();
            Fresh();
            CarryInstruments(w.Instruments);   // [alet-api]
        }

        /// <summary>
        /// [api-malzeme] The material an op names, if it names one: a material the world's models know (its structure's or its
        /// surface's name, in either language), or refused with the likely one.
        /// </summary>
        internal static string? MaterialOf(JsonObject? op, string param = "material", WorldDocument? doc = null)
        {
            if (!(J.Str(op, param) is { } m)) return null;
            // [malzeme-api] a world is given its own materials only: another open world's would be PLA once this one is saved and read alone
            bool known = Analysis.Fem.StructuralMaterial.IsKnown(m) || Mechanics.Materials.IsKnown(m);
            if (known && doc == null) return m;
            if (known && doc!.OwnMaterial(m) is { } own) return own.Name;
            if (known && Analysis.Fem.StructuralMaterial.IsLibrary(m)) return LibraryName(m);   // "steel" is kept as "ÇELİK", the name the app's list and its looks know it by
            throw ApiException.UnknownMaterial(m, Analysis.Fem.StructuralMaterial.Names.Concat(Mechanics.Materials.Names)
                .Concat(doc?.Materials?.Select(x => x.Name) ?? Enumerable.Empty<string>()), param);
        }

        private JsonNode? EditOne(WorldDocument doc, JsonObject op)
        {
            string kind = J.ReqStr(op, "op");
            if (EditFields.TryGetValue(kind, out var fields) && fields.Length > 0) ApiException.OnlyFields(op, "'" + kind + "'", fields);   // [api-fields]
            switch (kind)
            {
                case "add_part":
                {
                    string part = J.ReqStr(op, "part");
                    if (_host.Library.FindPreset(part) == null && _host.Library.Find(part) == null)
                    {
                        // [guc-aktarim-api] a gear, a pulley, a bearing, a shaft, a lead screw …: the World page's own list
                        if (DriveParts.Find(part) is not { } drive)
                            throw ApiException.UnknownPart(part, _host.Library.Presets.Select(x => x.Id).Concat(_host.Library.Parts.Select(x => x.Id)).Concat(DriveParts.All.Select(x => x.Id)));
                        var made = DriveParts.Add(doc, drive.Id, Pose(op, new WorldPose()));
                        Common(doc, made, op);
                        return made.Id;
                    }

                    var o = doc.AddComponent(_host.Library, part, Pose(op, new WorldPose()));
                    Common(doc, o, op);
                    if (EnglishNames && !o.Parameters.ContainsKey("program")) ExampleText.Program(o, CatalogueEnglish.Of);   // [adsiz-adlar] the program a PLC comes with
                    return o.Id;
                }

                case "terrain":
                    // [arazi-api] the ground laid, shaped and painted, as the World page's terrain tools do it
                    TerrainEditing.Apply(doc, op, Warn);
                    return "terrain";

                case "ground":
                {
                    var o = Find(doc, op);
                    WorldBuilding.PlaceOnGround(doc, o, J.Bool(op, "align", false));
                    return o.Id;
                }

                case "add_prop":
                {
                    string prop = J.ReqStr(op, "prop");
                    if (TerrainProps.Find(prop) == null) throw ApiException.UnknownName("prop", prop, TerrainProps.All.Select(x => x.Id), "prop", "invalid_param");
                    var o = WorldBuilding.AddProp(doc, prop, J.ReqNum(op, "x", -1e4, 1e4), J.ReqNum(op, "y", -1e4, 1e4), J.Num(op, "yaw_deg", -36000, 36000) ?? 0, J.Bool(op, "align", false));
                    Common(doc, o, op);
                    return o.Id;
                }

                case "scatter":
                {
                    // [fir-sacma] many obstacles strewn at once; the ids of all of them, as a list
                    string shape = J.Str(op, "shape") ?? "box";
                    if (!new[] { "box", "sphere", "cylinder" }.Contains(shape)) throw ApiException.BadParam("shape", "one of box | sphere | cylinder");
                    int count = (int)(J.Num(op, "count", 1, 2000) ?? 20);
                    var at = J.Vec(op, "center", 1e4) ?? new Vec3(0, 0, 0);
                    double radius = J.Num(op, "radius", 0.01, 1000) ?? 1.0;
                    double least = J.Num(op, "size_min", 0.002, 100) ?? 0.05, most = J.Num(op, "size_max", 0.002, 100) ?? 0.15;
                    if (most < least) throw ApiException.BadParam("size_max", "must be at least size_min");
                    var made = WorldScatter.Scatter(doc, shape, count, at.X, at.Y, radius, least, most, J.Int(op, "seed", 1), MaterialOf(op, doc: doc) ?? "PLA",
                        J.Get(op, "fixed") == null || J.Bool(op, "fixed", true));
                    return J.Strs(made.Select(o => o.Id));
                }

                case "add_body":
                {
                    string shape = J.Str(op, "shape") ?? "box";
                    if (!new[] { "box", "plate", "cylinder", "sphere", "wheel", "wing" }.Contains(shape)) throw ApiException.BadParam("shape", "one of box | plate | cylinder | sphere | wheel | wing (size: chord, span, thickness)");
                    var size = J.Vec(op, "size", 100) ?? new Vec3(0.1, 0.1, 0.1);
                    if (size.X <= 0 || size.Y <= 0 || size.Z <= 0) throw ApiException.BadParam("size", "every side must be above 0 (m)");
                    var o = doc.AddBody(shape, size.X, size.Y, size.Z, Pose(op, new WorldPose()), MaterialOf(op, doc: doc) ?? "PLA");
                    Common(doc, o, op);
                    return o.Id;
                }

                case "add_light":
                {
                    // [isik] a scene light: an empty that carries a light component, along its −Z (rpy_deg aims it)
                    string lightKind = J.Str(op, "kind") ?? "point";
                    if (!new[] { "point", "spot", "directional", "area" }.Contains(lightKind)) throw ApiException.BadParam("kind", "one of point | spot | directional | area");
                    var o = new WorldObject
                    {
                        Id = doc.NextId("O"), Kind = WorldObjectKind.Empty, Shape = "empty", SizeX = 0.02, SizeY = 0.02, SizeZ = 0.02, IsStatic = true,
                        Name = doc.UniqueName(J.Str(op, "name") ?? NewNames.Of(lightKind switch { "spot" => "Spot ışık", "directional" => "Yönlü ışık", "area" => "Alan ışığı", _ => "Nokta ışık" })),
                        Pose = Pose(op, new WorldPose { Z = lightKind == "directional" ? 3 : 2 })
                    };
                    o.Parameters[Sandbox.Sensing.WorldLights.LightKey] = lightKind;
                    void Set(string key, double? v)
                    {
                        if (v is double x) o.Parameters[key] = Sandbox.Sensing.WorldLights.Text(x);
                    }

                    Set(Sandbox.Sensing.WorldLights.LumenKey, J.Num(op, "lumens", 0, 1e7));
                    Set(Sandbox.Sensing.WorldLights.LuxKey, J.Num(op, "lux", 0, 2e5));
                    Set(Sandbox.Sensing.WorldLights.KelvinKey, J.Num(op, "kelvin", 1000, 40000));
                    Set(Sandbox.Sensing.WorldLights.RangeKey, J.Num(op, "range_m", 0, 1e5));
                    Set(Sandbox.Sensing.WorldLights.AngleKey, J.Num(op, "angle_deg", 1, 179));
                    Set(Sandbox.Sensing.WorldLights.InnerKey, J.Num(op, "inner_pct", 0, 100));
                    doc.Objects.Add(o);
                    return o.Id;
                }

                case "add_model":
                {
                    // [basliksiz-uretim] a part designed through model.* (the draft, or a .rwmodel) put into the world as a model
                    ModelDocument part;
                    if (J.Str(op, "path") is { } file)
                    {
                        string full = SafePath(file, ModelDocument.Extension);
                        if (!System.IO.File.Exists(full)) throw ApiException.Missing("file", full);
                        part = ModelDocument.Load(full);
                    }
                    else part = _model ?? throw new ApiException(ApiException.NotLoaded, "No part draft: give a .rwmodel path, or make one with model.new", "no_model", "path");
                    var ids = J.StrList(op, "objects");
                    var parts = ids.Count == 0 ? part.Objects.Where(x => x.Visible && !x.IsReference).ToList() : ids.Select(id => FindModelObject(part, id)).ToList();
                    var mesh = ModelOps.ToMeshModel(part, parts, part.Title);
                    if (mesh.TriangleCount == 0) throw ApiException.BadParam("objects", "the part has no shape to put into the world");
                    var o = doc.AddModel(mesh, string.IsNullOrWhiteSpace(part.Title) ? NewNames.Of("Parça") : part.Title, Pose(op, new WorldPose()), MaterialOf(op, doc: doc) ?? "PLA");
                    AsDesigned(o, part, parts, op);
                    Common(doc, o, op);
                    PlaceByOrigin(doc, o, mesh, op);
                    return o.Id;
                }

                case "move":
                {
                    var o = Find(doc, op);
                    o.Pose = Pose(op, o.Pose.Clone());
                    return o.Id;
                }

                case "set":
                {
                    var o = Find(doc, op);
                    Common(doc, o, op);
                    o.Drawing = KeptSheet(op, o.Drawing);   // [kesit-gorunus]
                    return o.Id;
                }

                case "remove":
                {
                    var o = Find(doc, op);
                    doc.Remove(o);
                    return o.Id;
                }

                case "connect":
                {
                    var a = End(doc, J.ReqStr(op, "a"), "a");
                    var b = End(doc, J.ReqStr(op, "b"), "b");
                    if (a.ObjectId == b.ObjectId && string.Equals(a.Pin, b.Pin, StringComparison.OrdinalIgnoreCase)) throw ApiException.BadParam("b", "a cable needs two different pins");
                    var c = doc.Connect(a, b);
                    if (J.Str(op, "name") is { Length: > 0 } named) c.Name = named;
                    CableMake(c, op);
                    return c.Id;
                }

                case "cable":
                    return EditCable(doc, op);   // [nesne-api]
                case "layers":
                    return EditLayers(doc, op);

                case "add_rope":
                {
                    // [dr-ip-makara] a mechanical rope: its ends on parts (or in the world), round the parts it wraps in order
                    var rope = new WorldRope { Id = doc.NextId("R") };
                    rope.Name = J.Str(op, "name") ?? NewNames.Of("İp") + " " + rope.Id;
                    WorldRopeEnd RopeEnd(string field)
                    {
                        var e = J.Get(op, field) as JsonObject ?? throw ApiException.BadParam(field, "an object: {\"object\": id or name (none: the world), \"at\": [x, y, z] m in its frame}");
                        var at = J.Vec(e, "at", 1e4) ?? Vec3.Zero;
                        string id = J.Str(e, "object") is { } key ? ObjectKey(doc, key, field + ".object") : string.Empty;
                        return new WorldRopeEnd { ObjectId = id, X = at.X, Y = at.Y, Z = at.Z };
                    }

                    rope.A = RopeEnd("a");
                    rope.B = RopeEnd("b");
                    if (J.Get(op, "wraps") is JsonArray wraps)
                        for (int i = 0; i < wraps.Count; i++)
                        {
                            string field = "wraps[" + i + "]";
                            var w = wraps[i] as JsonObject ?? throw ApiException.BadParam(field, "an object: {\"object\", \"at\", \"axis\", \"radius\", \"side\", \"turns\", \"friction\"}");
                            var at = J.Vec(w, "at", 1e4) ?? Vec3.Zero;
                            var axis = J.Vec(w, "axis", 1e4) ?? Vec3.UnitZ;
                            if (axis.Length < 1e-9) throw ApiException.BadParam(field + ".axis", "a direction, not nought");
                            int side = J.Int(w, "side", 0);
                            if (side < -1 || side > 1) throw ApiException.BadParam(field + ".side", "-1 (clockwise about its axis), 1 (counter-clockwise) or 0 (the way that bends the rope round it)");
                            int turns = J.Int(w, "turns", 0);
                            if (turns < 0 || turns > WorldRopeWrap.MaxTurns) throw ApiException.BadParam(field + ".turns", "a whole number within 0 … " + WorldRopeWrap.MaxTurns);
                            rope.Wraps.Add(new WorldRopeWrap
                            {
                                Turns = turns,
                                ObjectId = ObjectKey(doc, J.ReqStr(w, "object"), field + ".object"), X = at.X, Y = at.Y, Z = at.Z,
                                AxisX = axis.X, AxisY = axis.Y, AxisZ = axis.Z, Radius = J.Num(w, "radius", 0, 100) ?? 0, Side = side,
                                Friction = J.Num(w, "friction", 0, 10)
                            });
                        }

                    rope.Length = J.Num(op, "length", 0, 1e4) ?? 0;
                    rope.Diameter = J.Num(op, "diameter", 1e-5, 1) ?? rope.Diameter;
                    rope.Modulus = J.Num(op, "modulus", 1e6, 1e12) ?? rope.Modulus;
                    (doc.Ropes ??= new List<WorldRope>()).Add(rope);
                    return rope.Id;
                }

                case "remove_rope":
                {
                    string key = J.ReqStr(op, "rope");
                    var rope = doc.Ropes?.FirstOrDefault(x => x.Id == key) ?? doc.Ropes?.FirstOrDefault(x => string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase))
                        ?? throw ApiException.Missing("rope", key);
                    doc.Ropes!.Remove(rope);
                    if (doc.Ropes.Count == 0) doc.Ropes = null;
                    return rope.Id;
                }

                case "disconnect":
                {
                    var c = CableNamed(doc, op);
                    doc.Cables.Remove(c);
                    return c.Id;
                }

                // [eklem-api] ApiSession.Joints.cs
                case "join":
                    return EditJoin(doc, op);
                case "joint":
                    return EditJoint(doc, op);

                case "unjoin":
                {
                    var joint = JointNamed(doc, J.ReqStr(op, "joint"), "joint");
                    TakeOut(doc, joint);   // the gear or belt on it goes with it, and what followed it is let go
                    return joint.Id;
                }

                case "couple":
                {
                    // [api-bag] a gear pair, a belt, a lead screw or a cam between two joints, as the app's "Dişli, kayış, vidalı
                    // mil, kam" makes them: joint_a drives. Sizes as the app's card has them (teeth, pulley diameters in mm, a
                    // screw's lead and diameter in mm, a cam's lift in mm and lobes); what is not given is the app's default.
                    WorldJoint Joint(string field) => JointNamed(doc, J.ReqStr(op, field), field);

                    var ja = Joint("joint_a");
                    var jb = Joint("joint_b");
                    if (ReferenceEquals(ja, jb)) throw ApiException.BadParam("joint_b", "a joint cannot be coupled to itself");
                    string how = (J.Str(op, "kind") ?? WorldCoupling.Gear).ToLowerInvariant();
                    if (how != WorldCoupling.Gear && how != WorldCoupling.Belt && how != WorldCoupling.Screw && how != WorldCoupling.Cam)
                        throw ApiException.BadParam("kind", "gear | belt | screw | cam");
                    if (!WorldCoupling.Fits(how, ja.Kind, jb.Kind))
                        throw ApiException.BadParam("kind", $"a {how} does not fit a {ja.Kind.ToString().ToLowerInvariant()} driving a {jb.Kind.ToString().ToLowerInvariant()} (gear, belt: two hinges, or a hinge and a slider; screw, cam: a hinge driving a slider)");
                    doc.Couplings ??= new List<WorldCoupling>();
                    if (doc.Couplings.Any(c => (c.JointA == ja.Id && c.JointB == jb.Id) || (c.JointA == jb.Id && c.JointB == ja.Id)))
                        throw ApiException.BadParam("joint_b", "the two joints are coupled already (uncouple first)");
                    bool linear = WorldCoupling.Linear(ja.Kind, jb.Kind);
                    int n = 1;
                    while (doc.Couplings.Any(c => c.Id == "couple" + n)) n++;
                    var coupling = new WorldCoupling
                    {
                        Id = "couple" + n, Kind = how, JointA = ja.Id, JointB = jb.Id,
                        SizeA = J.Num(op, "size_a", 1e-3, 1e5) ?? (how == WorldCoupling.Screw ? 8 : how == WorldCoupling.Cam ? 10 : linear ? (how == WorldCoupling.Gear ? 20 : 12.73) : 20),
                        SizeB = J.Num(op, "size_b", 1e-3, 1e5) ?? (how == WorldCoupling.Screw ? 8 : how == WorldCoupling.Cam ? 1 : 40),
                        Reverse = J.Bool(op, "reverse", false),
                        Efficiency = J.Num(op, "efficiency", 0, 1) ?? 0,
                        Backlash = J.Num(op, "backlash", 0, 1e3) ?? 0,
                        BeltStiffness = J.Num(op, "belt_stiffness", 0, 1e6) ?? 0,
                    };
                    if (coupling.BeltStiffness > 0 && how != WorldCoupling.Belt) throw ApiException.BadParam("belt_stiffness", "a belt's; a " + how + " does not stretch");
                    // the two parts in it: a belt's pulleys (the scene draws it round them), a pinion and its rack or two gears, clear of each other
                    if (J.Has(op, "part_a") != J.Has(op, "part_b")) throw ApiException.BadParam(J.Has(op, "part_a") ? "part_b" : "part_a", "both parts of the coupling, or neither");
                    if (J.Str(op, "part_a") is { } partA && J.Str(op, "part_b") is { } partB)
                    {
                        (coupling.PulleyA, coupling.PulleyB) = (ObjectNamed(doc, partA, "part_a").Id, ObjectNamed(doc, partB, "part_b").Id);
                        if (coupling.PulleyA == coupling.PulleyB) throw ApiException.BadParam("part_b", "another part than part_a");
                    }

                    doc.Couplings.Add(coupling);
                    return coupling.Id;
                }

                case "assemble":
                {
                    // [guc-aktarim-api] what the drive parts placed so far join, now: the edits after it can name the joints (the app's "Mekanizmayı kur")
                    var known = new HashSet<string>(doc.Joints.Select(j => j.Id));
                    _joined.AddRange(DriveAssembly.Assemble(doc).Links);
                    return J.Strs(doc.Joints.Where(j => !known.Contains(j.Id)).Select(j => j.Id));
                }

                case "fit_belt":
                {
                    // [guc-aktarim-api] a closed GT2 belt round two pulleys, as the app's "Kayış tak" fits it: the shafts they sit on are joined first
                    WorldObject Pulley(string field) => ObjectNamed(doc, J.ReqStr(op, field), field) is var o && DriveParts.Of(o)?.Kind == DrivePartKind.Pulley
                        ? o
                        : throw ApiException.BadParam(field, "'" + o.Name + "' is no timing pulley (parts.list has them under 'Power transmission')");

                    var (pa, pb) = (Pulley("a"), Pulley("b"));
                    _joined.AddRange(DriveAssembly.Assemble(doc).Links);
                    var (belt, message) = DriveAssembly.Belt(doc, pa, pb);
                    if (belt == null) throw ApiException.BadParam("b", CatalogueEnglish.Say(message));
                    _joined.Add(message);
                    return belt.Id;
                }

                case "uncouple":
                {
                    string key = J.ReqStr(op, "coupling");
                    var coupling = doc.Couplings?.FirstOrDefault(c => c.Id == key) ?? throw ApiException.Missing("coupling", key, (doc.Couplings ?? new List<WorldCoupling>()).Select(c => c.Id));
                    doc.Couplings!.Remove(coupling);
                    return coupling.Id;
                }

                case "add_urdf":
                {
                    // [api-urdf] a robot description (URDF, xacro) put into the world as the app's "Robot ekle" does: every link
                    // with a shape a part, every joint a hinge, a slider or a weld. The first part's id comes back; what the
                    // description left out or the reader approximated is said in the result's warnings.
                    string path = SafePath(J.ReqStr(op, "path"), ".urdf", ".xacro");
                    if (!System.IO.File.Exists(path)) throw ApiException.Missing("path", path);
                    var options = new Formats.UrdfImportOptions { Placement = Pose(op, new WorldPose()), Within = _host.Workspace };
                    if (op["fixed_base"] != null) options.FixedBase = J.Bool(op, "fixed_base", false);
                    if (op["self_collide"] != null) options.SelfCollide = J.Bool(op, "self_collide", false);
                    if (J.Get(op, "args") is { } told)
                    {
                        // [xacro-python] what the command line gives a xacro: ur_type:=ur5e
                        if (!(told is JsonObject given)) throw ApiException.BadParam("args", "expected {name: value}");
                        foreach (var kv in given) options.XacroArgs[kv.Key] = kv.Value is JsonValue v ? v.ToString() : throw ApiException.BadParam("args", "'" + kv.Key + "' must be a text, a number or true/false");
                    }

                    if (J.Get(op, "packages") is { } folders)
                    {
                        if (!(folders is JsonArray many)) throw ApiException.BadParam("packages", "expected [folder, …]");
                        foreach (var f in many)
                        {
                            string folder = SafePath(f is JsonValue v && v.TryGetValue(out string? s) ? s : throw ApiException.BadParam("packages", "expected [folder, …]"));
                            if (!System.IO.Directory.Exists(folder)) throw ApiException.Missing("packages", folder);
                            options.PackagePaths.Add(folder);
                        }
                    }

                    Formats.UrdfImportResult made;
                    try
                    {
                        made = Formats.UrdfImport.Import(path, doc, options);
                    }
                    catch (Exception ex) when (ex is System.IO.IOException || ex is System.IO.InvalidDataException || ex is System.Xml.XmlException || ex is FormatException || ex is NotSupportedException)
                    {
                        throw ApiException.BadParam("path", "the description could not be read: " + Told.Of(ex).English + TakenArgs(path));
                    }

                    if (made.Objects.Count == 0) throw ApiException.BadParam("path", "the description has no link with a shape");
                    foreach (var note in made.Notes) (_warnings ??= new List<string>()).Add(CatalogueEnglish.Say(note));
                    return made.Objects[0].Id;
                }

                case "add_robot":
                {
                    // [l1-l2] a project's Montaj as a robot linked to it
                    string path = SafePath(J.ReqStr(op, "path"), ProjectPackage.Extension);
                    if (!System.IO.File.Exists(path)) throw ApiException.Missing("path", path);
                    var source = WorldRobots.SourceOf(ProjectPackage.Load(path), _host.Library, path);
                    if (source.Montaj.Objects.Count == 0) throw ApiException.BadParam("path", "the project has nothing to put in a world (no physical part)");
                    var at = Pose(op, new WorldPose());
                    if (J.Num(op, "yaw_deg", -3600, 3600) is { } yaw) at.Yaw = yaw;
                    if (!op.ContainsKey("position")) at = WorldRobots.FreePlace(doc, source.Montaj, _host.Library, at);   // [bos-yer]
                    return WorldRobots.Place(doc, source.Montaj, path, at, J.Str(op, "name"), source.Hash).Id;
                }

                case "refresh_robot":
                {
                    var robot = RobotOf(doc, op);
                    InWorkspace(robot.SourcePath);
                    var state = WorldRobots.StateOf(robot, _host.Library, out var source);
                    if (state == RobotLinkState.SourceMissing) throw ApiException.Missing("path", robot.SourcePath);
                    if (state == RobotLinkState.SourceUnreadable) throw ApiException.BadParam("robot", "its project could not be read: " + robot.SourcePath);
                    if (state == RobotLinkState.SourceChanged) WorldRobots.Refresh(doc, robot, source!);
                    return robot.Id;
                }

                case "revert":
                {
                    // [ui-gecersiz] a robot's part back as its robot brought it (one field, or every one changed)
                    var o = Find(doc, op);
                    if (o.Robot == null) throw ApiException.BadParam("id", "not a robot's part: nothing to revert to");
                    WorldRobots.Revert(o, J.Str(op, "field"));
                    return o.Id;
                }

                case "remove_robot":
                {
                    var robot = RobotOf(doc, op);
                    WorldRobots.Remove(doc, robot.Id);
                    return robot.Id;
                }

                case "unlink_robot":
                {
                    var robot = RobotOf(doc, op);
                    WorldRobots.Unlink(doc, robot.Id);
                    return robot.Id;
                }

                case "refresh_board":
                {
                    // [l1-l2] a board placed on its own, from its project (every copy of it)
                    string key = J.ReqStr(op, "board");
                    var design = doc.FindDesign(key) ?? doc.FindDesign((doc.Find(key) ?? doc.Objects.FirstOrDefault(o => string.Equals(o.Name, key, StringComparison.OrdinalIgnoreCase)))?.DesignId)
                        ?? throw ApiException.Missing("board", key);
                    if (doc.Objects.Any(o => o.DesignId == design.Id && o.Robot != null)) throw ApiException.BadParam("board", "a robot's board follows its robot (refresh_robot)");
                    InWorkspace(design.SourcePath);
                    var state = WorldRobots.DesignState(design, out var source);
                    if (state == RobotLinkState.SourceMissing) throw ApiException.Missing("path", design.SourcePath ?? "(none)");
                    if (state == RobotLinkState.SourceUnreadable) throw ApiException.BadParam("board", "its project could not be read: " + design.SourcePath);
                    if (state == RobotLinkState.SourceChanged) WorldRobots.RefreshDesign(doc, design, source!);
                    return design.Id;
                }

                case "friction_pair":
                {
                    // [surtunme-ayrinti] a pair of materials' own friction and Stribeck curve (Sandbox/WorldPhysics.Friction.cs)
                    string a = MaterialOf(op, "a", doc) ?? throw ApiException.BadParam("a", "a material");
                    string b = MaterialOf(op, "b", doc) ?? throw ApiException.BadParam("b", "a material");
                    // [malzeme-api] one pair by its surfaces, whatever it is called: "steel" beside "ÇELİK" was a second pair, and taking one out left the other
                    string sa = ObjectMaterial.SurfaceOf(a), sb = ObjectMaterial.SurfaceOf(b);
                    bool Same(FrictionPair f)
                    {
                        string fa = ObjectMaterial.SurfaceOf(f.A), fb = ObjectMaterial.SurfaceOf(f.B);
                        return (fa == sa && fb == sb) || (fa == sb && fb == sa);
                    }

                    doc.FrictionPairs ??= new List<FrictionPair>();
                    doc.FrictionPairs.RemoveAll(Same);
                    if (J.Bool(op, "remove", false))
                    {
                        if (doc.FrictionPairs.Count == 0) doc.FrictionPairs = null;
                        return a + "|" + b;
                    }

                    // [dr-sifir-surtunme] 0 is frictionless; a value left out keeps the material table's
                    double? us = J.Num(op, "static", 0, 5), uk = J.Num(op, "kinetic", 0, 5);
                    if (us is double s0 && uk is double k0 && k0 > s0) throw ApiException.BadParam("kinetic", "at most the static friction");
                    doc.FrictionPairs.Add(new FrictionPair
                    {
                        A = a, B = b, StaticFriction = us, KineticFriction = uk,
                        StribeckSpeed = J.Num(op, "stribeck_speed", 0, 10) ?? 0, StribeckExponent = J.Num(op, "stribeck_exponent", 0, 10) ?? 0,
                        Viscous = J.Num(op, "viscous", 0, 1000) ?? 0
                    });
                    return a + "|" + b;
                }

                case "material":
                    return EditMaterial(doc, op);   // [malzeme-api]

                // [davranis-api] ApiSession.Behaviors.cs
                case "air":
                    return EditAir(doc, op);
                case "object_air":
                    return EditObjectAir(doc, op);
                case "field":
                    return EditField(doc, op);
                case "behavior":
                    return EditBehavior(doc, op);
                case "script":
                    return EditScript(doc, op);

                // [panel-api] ApiSession.Panel.cs
                case "panel":
                    return EditPanel(doc, op);
                case "screen":
                    return EditScreen(doc, op);
                case "widget":
                    return EditWidget(doc, op);
                case "alarm":
                    return EditAlarm(doc, op);

                // [montaj-api] Automation/ApiSession.Assembly.cs
                case "mate":
                    return EditMate(doc, op);
                case "mate_joint":
                    return EditMateJoint(doc, op);
                case "explode":
                    return EditExplode(doc, op);
                case "tolerance":
                    return EditTolerance(doc, op);   // [tolerans-zinciri] Automation/ApiSession.Tolerance.cs

                case "environment":
                {
                    // [cevre-api] the settings world.load's "environment" takes, on the world as it is
                    var given = (JsonObject)op.DeepClone();
                    given.Remove("op");
                    if (given.Count == 0) throw ApiException.BadParam("environment", "at least one setting (as world.load's environment takes them)");
                    SetEnvironment(doc, given, Warn);
                    return "environment";
                }

                case "flow_box":
                    return EditFlowBox(doc, op);   // [akis-kutusu] ApiSession.CfdSolve.cs

                case "about":
                {
                    // [akis-kutusu] what the world is called, and what it is
                    if (J.Has(op, "title")) doc.Title = Words(op, "title", 200) is { Length: > 0 } title ? title : throw ApiException.BadParam("title", "1 … 200 characters");
                    else if (!op.ContainsKey("description")) throw ApiException.BadParam("about", "title or description");
                    if (op.ContainsKey("description")) doc.Description = Words(op, "description", 4000);
                    return "about";
                }

                default:
                    throw ApiException.BadParam("op", "one of " + string.Join(" | ", EditFields.Keys));
            }
        }

        /// <summary>[l1-l2] The robot an edit names ("robot": its id or name).</summary>
        private static WorldRobot RobotOf(WorldDocument doc, JsonObject op)
        {
            string key = J.ReqStr(op, "robot");
            return WorldRobots.Find(doc, key) ?? WorldRobots.Of(doc).FirstOrDefault(r => string.Equals(r.Name, key, StringComparison.OrdinalIgnoreCase))
                ?? throw ApiException.Missing("robot", key);
        }

        private static string State(RobotLinkState s) => s switch
        {
            RobotLinkState.UpToDate => "up_to_date",
            RobotLinkState.SourceChanged => "source_changed",
            RobotLinkState.SourceMissing => "source_missing",
            RobotLinkState.OutsideWorkspace => "outside_workspace",
            _ => "source_unreadable",
        };

        /// <summary>[calisma-klasoru] Whether a project a world is linked to may be opened: where the world says it is, that is the world's word, not the client's right.</summary>
        private bool Reachable(string? path) => string.IsNullOrEmpty(path) || _host.Workspace == null || (System.IO.Path.IsPathRooted(path) && WorkFolder.Resolve(_host.Workspace, path!) != null);

        private void InWorkspace(string? path)
        {
            if (!Reachable(path)) throw new ApiException(ApiException.Unauthorized, "Its project is outside the API's workspace: " + _host.Workspace, "outside_workspace", "path");
        }

        /// <summary>[l10] [l11] A folder's documents, and which world uses which project as a robot or a board.</summary>
        /// <summary>[ai-proje-uretim] A project's documents checked as the app would open them.</summary>
        private JsonNode ValidateProject(JsonObject? p)
        {
            string path = SafePath(J.ReqStr(p, "path"));
            if (!System.IO.File.Exists(path) && !System.IO.Directory.Exists(path)) throw ApiException.Missing("path", path);
            int depth = J.Int(p, "depth") ?? 3;
            if (depth < 0 || depth > 8) throw ApiException.BadParam("depth", "must be within 0 … 8");
            var issues = ProjectValidator.Validate(path, _host.Library, depth, Reachable);
            int documents = System.IO.File.Exists(path) ? 1
                : System.IO.Directory.EnumerateFiles(path, "*", System.IO.SearchOption.AllDirectories).Count(f => ProjectMap.KindOf(f) is "project" or "world" or "part" or "model");
            int errors = issues.Count(i => i.Severity == "error");
            return new JsonObject
            {
                ["path"] = path, ["documents"] = documents, ["errors"] = errors, ["warnings"] = issues.Count - errors, ["clean"] = errors == 0,
                ["issues"] = new JsonArray(issues.Select(i => (JsonNode)new JsonObject
                {
                    ["document"] = i.Document, ["severity"] = i.Severity, ["code"] = i.Code, ["subject"] = i.Subject, ["detail"] = i.Detail
                }).ToArray())
            };
        }

        private JsonNode Map(JsonObject? p)
        {
            string folder = SafePath(J.ReqStr(p, "folder"));
            if (!System.IO.Directory.Exists(folder)) throw ApiException.Missing("folder", folder);
            int depth = J.Int(p, "depth") ?? 3;
            if (depth < 0 || depth > 8) throw ApiException.BadParam("depth", "must be within 0 … 8");
            static JsonNode Use(ProjectUse u) => new JsonObject { ["world"] = u.World, ["project"] = u.Project, ["as"] = u.As, ["name"] = u.Name, ["state"] = State(u.State) };
            return new JsonObject
            {
                ["folder"] = folder,
                ["documents"] = new JsonArray(ProjectMap.Scan(folder, _host.Library, depth, reachable: Reachable).Select(e => (JsonNode)new JsonObject
                {
                    ["path"] = e.Path, ["kind"] = e.Kind, ["title"] = e.Title, ["modified"] = e.Modified.ToString("o", CultureInfo.InvariantCulture),
                    ["unreadable"] = e.Unreadable,
                    ["used_in"] = new JsonArray(e.UsedIn.Select(Use).ToArray()),
                    ["uses"] = new JsonArray(e.Uses.Select(Use).ToArray()),
                }).ToArray()),
            };
        }

        /// <summary>[l1-l2] The world's robots and boards linked to their projects, and where each stands against its project.</summary>
        private JsonNode Links(JsonObject? p)
        {
            if (!(R is WorldRunner w)) throw new ApiException(ApiException.Unsupported, "world.links needs a world (load one first)", "unsupported", null);
            return new JsonObject
            {
                ["robots"] = new JsonArray(WorldRobots.Of(w.World).Select(r => (JsonNode)new JsonObject
                {
                    ["id"] = r.Id, ["name"] = r.Name, ["path"] = r.SourcePath, ["state"] = State(Reachable(r.SourcePath) ? WorldRobots.StateOf(r, _host.Library, out _) : RobotLinkState.OutsideWorkspace),
                    ["objects"] = J.Strs(WorldRobots.ObjectsOf(w.World, r.Id).Select(o => o.Id)),
                    ["overrides"] = new JsonArray(WorldRobots.ObjectsOf(w.World, r.Id).SelectMany(o => WorldRobots.Overrides(o).Select(c => (JsonNode)new JsonObject
                    {
                        ["object"] = o.Id, ["field"] = c.Field, ["robot"] = c.Robot, ["now"] = c.Now,
                    })).ToArray()),
                }).ToArray()),
                ["boards"] = new JsonArray(WorldRobots.LinkedDesigns(w.World).Select(d => (JsonNode)new JsonObject
                {
                    ["design"] = d.Id, ["name"] = d.Name, ["path"] = d.SourcePath, ["state"] = State(Reachable(d.SourcePath) ? WorldRobots.DesignState(d, out _) : RobotLinkState.OutsideWorkspace),
                    ["objects"] = J.Strs(w.World.Objects.Where(o => o.DesignId == d.Id).Select(o => o.Id)),
                }).ToArray()),
            };
        }

        /// <summary>A pose from "position" [x, y, z] (m) and "rpy_deg" [roll, pitch, yaw] (°), the rest kept.</summary>
        /// <summary>
        /// [api-koken] Where a model's own origin is. In the world an object stands by the middle of its base, a model too: a cam
        /// drawn 15 mm off its origin turned about its own middle, its throw gone without a word (an outside tester's). With
        /// origin "own" the position given is the model's origin; without it, a model whose origin is elsewhere says where.
        /// </summary>
        private void PlaceByOrigin(WorldDocument doc, WorldObject o, Mechanics.MeshModel mesh, JsonObject op)
        {
            string how = J.Str(op, "origin") ?? "base";
            if (how != "own" && how != "base") throw ApiException.BadParam("origin", "base (the middle of its base) | own (the model's own origin)");
            var g = new ApproximateGeometry(doc, _host.Library).GeometryOf(o);
            var b = mesh.Bounds;
            var origin = (g.Min + g.Max - b.Min - b.Max) / 2;   // in the object's frame
            var away = o.Pose.Orientation.Rotate(origin);
            if (how == "own")
            {
                o.Pose.X -= away.X;
                o.Pose.Y -= away.Y;
                o.Pose.Z -= away.Z;
                return;
            }

            if (Math.Sqrt(origin.X * origin.X + origin.Y * origin.Y) <= 1e-3 * (b.Max - b.Min).Length) return;
            var at = o.Pose.Position + away;
            (_warnings ??= new List<string>()).Add(FormattableString.Invariant(
                $"{o.Id}: placed by the middle of its base; the model's own origin is at [{at.X:0.#####}, {at.Y:0.#####}, {at.Z:0.#####}] (origin: \"own\" puts that at the position given)"));
        }

        private static WorldPose Pose(JsonObject op, WorldPose pose)
        {
            if (J.Vec(op, "position", 1e4) is { } at)
            {
                pose.X = at.X;
                pose.Y = at.Y;
                pose.Z = at.Z;
            }

            if (J.Vec(op, "rpy_deg", 3600) is { } rpy)
            {
                pose.Roll = rpy.X;
                pose.Pitch = rpy.Y;
                pose.Yaw = rpy.Z;
            }

            return pose;
        }

        /// <summary>[api-fields] The fields each edit reads; any other is refused (a typo was quietly left out).</summary>
        private static readonly Dictionary<string, string[]> EditFields = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["add_part"] = new[] { "op", "part", "name", "fixed", "mass_g", "material", "color", "layer", "position", "rpy_deg", "params" },
            ["add_body"] = new[] { "op", "shape", "size", "name", "fixed", "mass_g", "material", "infill", "grain", "color", "layer", "position", "rpy_deg", "params" },
            ["add_light"] = new[] { "op", "kind", "name", "position", "rpy_deg", "lumens", "lux", "kelvin", "range_m", "angle_deg", "inner_pct" },   // [isik]
            ["add_model"] = new[] { "op", "path", "objects", "origin", "name", "fixed", "mass_g", "material", "infill", "grain", "color", "layer", "position", "rpy_deg", "params" },
            ["scatter"] = new[] { "op", "shape", "count", "center", "radius", "size_min", "size_max", "seed", "material", "fixed" },
            ["move"] = new[] { "op", "id", "position", "rpy_deg" },
            ["set"] = new[] { "op", "id", "name", "fixed", "mass_g", "material", "size", "infill", "grain", "color", "layer", "position", "rpy_deg", "params", "drawing" },
            ["remove"] = new[] { "op", "id" },
            ["connect"] = new[] { "op", "a", "b", "name" }.Concat(CableFields).ToArray(),
            ["cable"] = new[] { "op", "cable", "name" }.Concat(CableFields).ToArray(),   // [nesne-api]
            ["layers"] = new[] { "op", "a", "b", "collide" },
            ["disconnect"] = new[] { "op", "cable" },
            ["add_rope"] = new[] { "op", "name", "a", "b", "wraps", "length", "diameter", "modulus" },   // [dr-ip-makara]
            ["remove_rope"] = new[] { "op", "rope" },
            ["join"] = new[] { "op", "a", "b", "name", "kind", "axis", "anchor" }.Concat(JointSettings.Fields).ToArray(),
            ["joint"] = new[] { "op", "joint", "name", "axis", "anchor" }.Concat(JointSettings.Fields).ToArray(),   // [eklem-api]
            ["unjoin"] = new[] { "op", "joint" },
            ["couple"] = new[] { "op", "kind", "joint_a", "joint_b", "size_a", "size_b", "reverse", "efficiency", "backlash", "belt_stiffness", "part_a", "part_b" },   // [api-bag]
            ["assemble"] = new[] { "op" },   // [guc-aktarim-api]
            ["fit_belt"] = new[] { "op", "a", "b" },
            ["uncouple"] = new[] { "op", "coupling" },
            ["mate"] = new[] { "op", "mate", "kind", "a", "b", "c", "d", "value", "value2", "press_fit", "remove" },   // [montaj-api]
            ["mate_joint"] = new[] { "op", "id", "name" },
            ["explode"] = new[] { "op", "steps", "layout", "axis", "gap", "objects", "remove" },
            ["tolerance"] = new[] { "op", "chain", "remove" }.Concat(ChainSettings.Fields).ToArray(),   // [tolerans-zinciri]
            ["environment"] = Array.Empty<string>(),   // [cevre-api] its fields are the world's own settings (SetEnvironment)
            ["flow_box"] = FlowFields,
            ["about"] = new[] { "op", "title", "description" },
            ["terrain"] = Array.Empty<string>(),   // [arazi-api] each of its tools has its own (TerrainEditing)
            ["ground"] = new[] { "op", "id", "align" },
            ["add_prop"] = new[] { "op", "prop", "x", "y", "yaw_deg", "align", "size", "name", "fixed", "mass_g", "color", "layer" },
            ["add_robot"] = new[] { "op", "path", "position", "rpy_deg", "yaw_deg", "name" },
            ["add_urdf"] = new[] { "op", "path", "position", "rpy_deg", "fixed_base", "self_collide", "args", "packages" },   // [api-urdf]
            ["refresh_robot"] = new[] { "op", "robot" },
            ["remove_robot"] = new[] { "op", "robot" },
            ["unlink_robot"] = new[] { "op", "robot" },
            ["revert"] = new[] { "op", "id", "field" },
            ["refresh_board"] = new[] { "op", "board" },
            ["friction_pair"] = new[] { "op", "a", "b", "static", "kinetic", "stribeck_speed", "stribeck_exponent", "viscous", "remove" },
            ["material"] = new[]   // [malzeme-api]
            {
                "op", "name", "base", "rename", "remove", "density", "E_pa", "poisson", "yield_pa", "ultimate_pa", "crushes_pa", "weibull", "elongation", "fatigue_pa", "endurance_limit",
                "conductivity_w_mk", "specific_heat", "expansion_per_k", "emissivity", "stress_strain", "sn", "temperature",
            },
            // [davranis-api]
            ["air"] = new[]
            {
                "op", "wind_speed", "wind_direction_deg", "wind_up", "profile", "reference_height", "power_exponent", "roughness", "turbulence", "intensity", "vertical_ratio",
                "length_scale", "gusts", "gust_amplitude", "gust_duration", "gust_interval", "pressure_hpa", "altitude", "humidity", "density", "drag", "buoyancy", "angular_damping", "seed",
            },
            ["object_air"] = new[] { "op", "id", "drag", "cd", "area_m2", "buoyancy", "volume_m3", "remove" },
            ["field"] = new[]
            {
                "op", "field", "kind", "type", "name", "enabled", "position", "size", "bounded", "yaw_deg", "direction", "strength", "acceleration", "radius", "falloff",
                "inflow", "updraft", "grip", "expression", "params", "targets", "remove",
            },
            ["behavior"] = new[] { "op", "behavior", "id", "type", "expression", "name", "enabled", "params", "remove" },
            ["script"] = new[] { "op", "script", "name", "source", "path", "enabled", "remove" },
            // [panel-api]
            ["panel"] = new[] { "op", "width", "height", "grid", "remove" },
            ["screen"] = new[] { "op", "screen", "rename", "remove" },
            ["widget"] = new[]
            {
                "op", "widget", "kind", "label", "screen", "plc", "variable", "roles", "min", "max", "unit", "seconds", "target", "x", "y", "width", "height", "remove",
            },
            ["alarm"] = new[] { "op", "alarm", "plc", "variable", "level", "condition", "threshold", "text", "remove" },
        };

        /// <summary>[xacro-python] The arguments a xacro takes, for the answer that it could not be read as it was called.</summary>
        private static string TakenArgs(string path)
        {
            try
            {
                var args = Formats.Xacro.Arguments(path);
                return args.Count == 0 ? string.Empty : " (it takes args: " + string.Join(", ", args.Select(a => a.Default == null ? a.Name : a.Name + " = \"" + a.Default + "\"")) + ")";
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is System.Xml.XmlException)
            {
                return string.Empty;
            }
        }

        /// <summary>[api-parametre] This edit's parameters that no body reads (kept, said in the result).</summary>
        [ThreadStatic]
        private static List<string>? _warnings;

        /// <summary>
        /// [api-parametre] A world body's parameter checked as the physics will read it: a name a slip away from one it reads is
        /// refused with that one, a liquid's or open water's name must be one there is, a counted or sized one within its
        /// range; a name far from every one is kept and said in the result's warnings.
        /// </summary>
        private static void CheckBodyParameter(WorldObject o, string key, string value)
        {
            string param = "params." + key;
            if (!BodyParameters.IsKnown(key))
            {
                if (ApiException.Closest(key, BodyParameters.Known) is { } close) throw ApiException.UnknownParam(key, close, param);
                (_warnings ??= new List<string>()).Add(param + ": no body reads '" + key + "'; kept as it is");
                return;
            }

            if (string.Equals(key, "liquid", StringComparison.OrdinalIgnoreCase) && value.Trim().Length > 0
                && !BodyParameters.LiquidNames.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase))
                throw ApiException.UnknownName("liquid", value, BodyParameters.LiquidNames, param, "unknown_liquid");
            // a vessel's "water" is how much of it is in it (L), open water's which it is
            bool number = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && double.IsFinite(d);
            bool litres = string.Equals(key, WorldPhysics.WaterKey, StringComparison.OrdinalIgnoreCase) && WorldPhysics.IsVessel(o);
            if (litres && !(number && d >= 0) && value.Trim().Length > 0) throw ApiException.BadParam(param, "a vessel's water is a number of litres, 0 or more");
            if (string.Equals(key, WorldPhysics.WaterKey, StringComparison.OrdinalIgnoreCase) && !litres && value.Trim().Length > 0
                && !BodyParameters.WaterNames.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase))
                throw ApiException.UnknownName("water", value, BodyParameters.WaterNames, param, "unknown_liquid");
            // [carpisma-sekli] [montaj-ici] the two collision choices take a word each
            if (string.Equals(key, WorldPhysics.CollisionShapeKey, StringComparison.OrdinalIgnoreCase) && value.Trim().Length > 0
                && !WorldPhysics.CollisionShapes.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase))
                throw ApiException.UnknownName("collision shape", value, WorldPhysics.CollisionShapes, param, "unknown_collision_shape");
            if (string.Equals(key, WorldPhysics.AssemblyCollisionKey, StringComparison.OrdinalIgnoreCase) && value.Trim().Length > 0
                && !string.Equals(value.Trim(), "off", StringComparison.OrdinalIgnoreCase))
                throw ApiException.UnknownName("assembly collision", value, new[] { "off" }, param, "unknown_assembly_collision");
            if (value.Trim().Length > 0)
            {
                if (BodyParameters.Words.TryGetValue(key, out var words))
                    o.Parameters[key] = words.FirstOrDefault(x => string.Equals(x, value.Trim(), StringComparison.OrdinalIgnoreCase))   // as the physics spells it
                                        ?? throw ApiException.UnknownName(key, value, words, param, "unknown_name");
                if (string.Equals(key, WorldPhysics.FlexLayerKey, StringComparison.OrdinalIgnoreCase) && !Analysis.Fem.StructuralMaterial.IsKnown(value.Trim()))
                    throw ApiException.UnknownMaterial(value, Analysis.Fem.StructuralMaterial.Names, param);
                if (BodyParameters.IsNumber(key) && !number) throw new ApiException(ApiException.InvalidParams, "'" + param + "': a number, with a point for its decimals", "not_a_number", param) { Received = value };
                if (BodyParameters.IsVector(key) && !WorldPhysics.TryVector(value, out _))
                    throw new ApiException(ApiException.InvalidParams, "'" + param + "': three numbers, [x, y, z] or \"x,y,z\"", "not_a_vector", param) { Received = value };
                if (BodyParameters.IsAxes(key) && !BodyParameters.ReadsAxes(value))
                    throw new ApiException(ApiException.InvalidParams, "'" + param + "': the axes' letters, as \"xz\"", "not_axes", param) { Received = value };
                if (BodyParameters.IsFlag(key))
                {
                    if (BodyParameters.YesNo(value) is not { } yes) throw new ApiException(ApiException.InvalidParams, "'" + param + "': true or false", "not_true_or_false", param) { Received = value };
                    bool digit = string.Equals(key, WorldPhysics.KinematicKey, StringComparison.OrdinalIgnoreCase);
                    o.Parameters[key] = yes ? (digit ? "1" : "true") : digit ? "0" : "false";   // as the physics and the app read it
                }
            }

            if (BodyParameters.RangeOf(key) is { } range && number && (d < range.Min || d > range.Max))
                throw new ApiException(ApiException.InvalidParams, "'" + param + "': must be within " + range.Min.ToString("R", CultureInfo.InvariantCulture) + " … "
                    + range.Max.ToString("R", CultureInfo.InvariantCulture), "out_of_range", param) { Received = d };
        }

        /// <summary>[parca-ayarlari] What the Library page shows of a part, its settings with their units and choices.</summary>
        private JsonNode DescribePart(JsonObject? p)
        {
            string id = J.ReqStr(p, "part");
            var lib = _host.Library;
            if (DriveParts.All.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase)) is { } drive) return Described(drive.Id, drive.Name, drive.Description, DriveParts.Group, drive.Id);
            var preset = lib.FindPreset(id);
            var def = lib.Find(preset?.PartId ?? id)
                      ?? throw ApiException.Missing("part", id, lib.Presets.Select(x => x.Id).Concat(lib.Parts.Select(x => x.Id)).Concat(DriveParts.All.Select(d => d.Id)));
            var values = lib.ResolveParameters(def, preset, new Dictionary<string, string>());
            var o = Described(preset?.Id ?? def.Id, preset?.Name ?? def.Name, preset?.Description ?? def.Description, preset?.Category ?? def.Category, def.Id);
            if (def.ResolveFootprint(values) is { Length: > 0 } footprint) o["footprint"] = footprint;
            o["pins"] = new JsonArray(def.Pins.Select(pin => (JsonNode)new JsonObject { ["name"] = pin.Name, ["pad"] = def.ResolvePad(pin, values) }).ToArray());
            o["params"] = new JsonArray(def.Parameters.Select(x =>
            {
                var j = new JsonObject
                {
                    ["key"] = x.Key, ["name"] = x.Label, ["name_en"] = CatalogueEnglish.Of(x.Label), ["unit"] = x.Unit,
                    ["default"] = x.DefaultValue, ["value"] = values.TryGetValue(x.Key, out var v) ? v : x.DefaultValue
                };
                if (x.Choices != null)
                {
                    j["choices"] = J.Strs(x.Choices);
                    j["choices_en"] = J.Strs(x.Choices.Select(CatalogueEnglish.Of));
                }

                if (x.ShownWhen is { } when) j["needs"] = new JsonArray(new JsonObject { ["key"] = when.Key, ["value"] = when.Value });
                else if (x.ShownWith is { } with) j["needs"] = new JsonArray(with.Select(k => (JsonNode)new JsonObject { ["key"] = k }).ToArray());
                return (JsonNode)j;
            }).ToArray());
            return o;
        }

        private static JsonObject Described(string id, string name, string description, string category, string part) => new JsonObject
        {
            ["id"] = id, ["name"] = name, ["name_en"] = CatalogueEnglish.Of(name), ["description"] = description, ["description_en"] = CatalogueEnglish.Of(description),
            ["category"] = category, ["category_en"] = CatalogueEnglish.Of(category), ["part"] = part, ["pins"] = new JsonArray(), ["params"] = new JsonArray()
        };

        /// <summary>[api-parca-degeri] A part's setting as the part reads it, or refused with what it takes.</summary>
        private static string PartValue(PartDefinition? def, string key, string value)
        {
            if (def?.Parameters.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase)) is not { } p) return value;
            if (PartValues.Read(p, value) is { } read) return read;
            string param = "params." + key;
            if (p.Choices is { } list) throw ApiException.UnknownName(key, value, list, param, "unknown_choice");
            throw new ApiException(ApiException.InvalidParams, "'" + param + "': a number" + (p.Unit.Trim().Length > 0 ? " in " + p.Unit : string.Empty) + (NumberInput.TakesPrefix(p.Unit) ? ", its prefix after it when it has one (\"4.7k\", \"10u\")" : string.Empty), "not_a_number", param) { Received = value };
        }

        /// <summary>[api-parametre] Three numbers given as a list, as the parameter's text.</summary>
        private static string? VectorText(string key, JsonNode? value) =>
            BodyParameters.IsVector(key) && value is JsonArray { Count: 3 } a && a.All(x => x is JsonValue v && v.TryGetValue(out double n) && double.IsFinite(n))
                ? string.Join(",", a.Select(x => ((double)x!).ToString("R", CultureInfo.InvariantCulture))) : null;

        /// <summary>
        /// [parca-gorunus] What a part was designed of comes into the world with it, as when the Part page sends it: its biggest
        /// piece's material and infill, a colour it was painted, and what all of them weigh when they are not of one kind. It came as solid PLA.
        /// </summary>
        private static void AsDesigned(WorldObject o, ModelDocument part, List<ModelObject> parts, JsonObject op)
        {
            var solid = parts.Where(x => !x.IsReference).ToList();
            if (solid.Count == 0) return;
            var main = solid.OrderByDescending(x => ModelMeasure.Of(part, x).VolumeMm3).First();
            var of = ModelMaterials.Get(main.Material);
            if (!string.Equals(main.Color, of.Color, StringComparison.OrdinalIgnoreCase) && !string.Equals(main.Color, new ModelObject().Color, StringComparison.OrdinalIgnoreCase)) o.Color = main.Color;
            if (J.Has(op, "material")) return;   // given another: all of it is of that, solid unless the edit says otherwise
            o.Material = of.Name;
            o.Infill = of.Printed ? Math.Max(0.01, Math.Min(1, main.Infill)) : 1;
            if (!J.Has(op, "grain") && PartGrain.InTheModel(part, main) is { } way) o.Parameters[WorldPhysics.GrainKey] = way;   // [katman-calisma]
            if (!J.Has(op, "infill") && solid.Any(x => ModelMaterials.Get(x.Material) != of || (of.Printed && Math.Abs(x.Infill - main.Infill) > 1e-9)))
                o.MassKg = Math.Round(ModelMeasure.Total(part, solid).MassG / 1000, 9);
        }

        /// <summary>What add_part, add_body and set share: the name, fixed or free, the mass, the material and the parameters.</summary>
        private void Common(WorldDocument doc, WorldObject o, JsonObject op)
        {
            if (J.Str(op, "name") is { } name)
            {
                if (name.Trim().Length == 0) throw ApiException.BadParam("name", "must not be empty");
                if (doc.Objects.Any(x => x != o && string.Equals(x.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))) throw ApiException.BadParam("name", "'" + name.Trim() + "' is taken");
                doc.Rename(o, name.Trim());   // [b40-davranis-izlesin] what names it by its name follows
            }

            if (J.Get(op, "fixed") is { }) o.IsStatic = J.Bool(op, "fixed", false);
            if (J.Num(op, "mass_g", 0, 1e9) is { } grams) o.MassKg = grams > 0 ? grams / 1000 : null;
            if (MaterialOf(op, doc: doc) is { } material && o.Kind == WorldObjectKind.Body) o.Material = material;
            Make(doc, o, op);   // [nesne-api]
            if (J.Get(op, "position") is { } || J.Get(op, "rpy_deg") is { }) o.Pose = Pose(op, o.Pose.Clone());
            if (J.Get(op, "params") is { } raw)
            {
                if (!(raw is JsonObject ps)) throw ApiException.BadParam("params", "expected {name: value}");
                var def = o.PartId != null ? _host.Library.Find(o.PartId) : null;
                var held = new Dictionary<string, string>(o.Parameters);   // [nesne-api] a value it already has is not looked at again
                if (def != null)
                    ApiException.TypoInParams(ps, def.Id, def.Parameters.Select(x => x.Key).ToList());   // [api-fields]
                foreach (var kv in ps)
                {
                    if (kv.Value == null) o.Parameters.Remove(kv.Key);   // null takes a parameter off
                    else if (o.PartId == null && VectorText(kv.Key, kv.Value) is { } three) o.Parameters[kv.Key] = three;
                    else if (kv.Value is JsonValue v && v.TryGetValue(out double d))
                    {
                        if (!double.IsFinite(d)) throw ApiException.BadParam("params." + kv.Key, "must be a finite number");
                        o.Parameters[kv.Key] = PartValue(def, kv.Key, d.ToString("R", CultureInfo.InvariantCulture));
                    }
                    else if (kv.Value is JsonValue b && b.TryGetValue(out bool flag)) o.Parameters[kv.Key] = PartValue(def, kv.Key, flag ? "true" : "false");
                    else if (kv.Value is JsonValue s && s.TryGetValue(out string? text)) o.Parameters[kv.Key] = PartValue(def, kv.Key, text ?? string.Empty);
                    else throw ApiException.BadParam("params." + kv.Key, "a number, true or false, a text or null");
                }

                // [api-parametre] each as the physics will read it, all of them set and the yes and no first (a vessel's water is litres, open water's a name)
                if (o.PartId == null)
                    foreach (var kv in ps.OrderBy(x => BodyParameters.IsFlag(x.Key) ? 0 : 1))
                        if (o.Parameters.TryGetValue(kv.Key, out var set) && !(held.TryGetValue(kv.Key, out var had) && had == set)) CheckBodyParameter(o, kv.Key, set);
            }
        }

        /// <summary>[dr-ip-makara] An object's id from its id or its name, for a field other than "id".</summary>
        private static string ObjectKey(WorldDocument doc, string key, string field)
        {
            var o = doc.Find(key) ?? doc.Objects.FirstOrDefault(x => string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase));
            return o?.Id ?? throw ApiException.Missing("object", key, doc.Objects.SelectMany(x => new[] { x.Id, x.Name }));
        }

        private static WorldObject Find(WorldDocument doc, JsonObject op)
        {
            string key = J.ReqStr(op, "id");
            return doc.Find(key) ?? doc.Objects.FirstOrDefault(x => string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase))
                ?? throw ApiException.Missing("object", key, doc.Objects.SelectMany(o => new[] { o.Id, o.Name }));
        }

        /// <summary>
        /// A part's pin by its name, or "GND" for a board whose grounds are numbered (an Uno's GND1 … GND3 are one ground: the
        /// first of them); null when it has none of that name.
        /// </summary>
        internal static PinDefinition? PinNamed(PartDefinition def, string name)
        {
            var pin = def.Pins.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            if (pin != null || !string.Equals(name, "GND", StringComparison.OrdinalIgnoreCase)) return pin;
            return def.Pins.FirstOrDefault(x => x.Name.Length > 3 && x.Name.StartsWith("GND", StringComparison.OrdinalIgnoreCase) && x.Name.Substring(3).All(char.IsDigit));
        }

        /// <summary>"O1:5V" or "Name:5V": the object and its pin; a part's pin is checked against its catalogue entry and spelt as there.</summary>
        private CableEnd End(WorldDocument doc, string text, string param)
        {
            int colon = text.LastIndexOf(':');
            if (colon <= 0 || colon == text.Length - 1) throw ApiException.BadParam(param, "expected 'object:pin', e.g. 'O1:5V'");
            string key = text.Substring(0, colon), pin = text.Substring(colon + 1);
            var o = doc.Find(key) ?? doc.Objects.FirstOrDefault(x => string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase))
                ?? throw ApiException.Missing("object", key, doc.Objects.SelectMany(x => new[] { x.Id, x.Name }));
            if (o.Kind == WorldObjectKind.Component && o.PartId != null && _host.Library.Find(o.PartId) is { } def && def.Pins.Count > 0)
            {
                var known = PinNamed(def, pin)
                    ?? throw ApiException.Missing("pin", pin, o.Id + " (" + string.Join(", ", def.Pins.Select(x => x.Name).Take(40)) + ")");
                pin = known.Name;
            }

            return new CableEnd { ObjectId = o.Id, Pin = pin };
        }
    }
}
