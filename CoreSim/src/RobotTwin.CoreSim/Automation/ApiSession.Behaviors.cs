using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sdk;
using RobotTwin.CoreSim.Sdk.Expressions;
using RobotTwin.CoreSim.Sdk.Scripting;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [davranis-api] A world's air, force fields, behaviours and C# scripts without a window: put in and changed with world.edit (air,
    /// object_air, field, behavior, script), what they do read with world.behaviors, the types there are with behavior.types, scripts
    /// compiled with script.build. Scripts run only on a server started with --scripts, and always in their own process.
    /// </summary>
    public sealed partial class ApiSession
    {
        private ScriptTypes? _scripts;       // the loaded world's
        private ScriptTypes? _scriptsNext;   // those of a world being loaded: the loaded one keeps its own until the new one stands

        private void RegisterBehaviors()
        {
            Add("behavior.types", "{kind?: behavior | field | wind} → {types[{key, name, kind, attach: object|world, description, parameters[{name, label, type: number|integer|boolean|string|vector, unit, default, min, max, means, description}]}], scripts} — what world.edit's behavior and field take as \"type\": the built-in ones, plugins', and the loaded world's own scripts'", BehaviorTypes);
            Add("world.behaviors", "→ {air{density, pressure_hpa, wind}, fields[], behaviors[{id, name, type, object, enabled, active, errors, last_error, average_ms}], scripts[{id, name, enabled}], scripts_run, readings{}} — the loaded world's air, its force fields and behaviours with how they go, and the values they publish", _ => Behaviors());
            Add("script.build", "{sources?: [{name, source}]} → {ok, summary, cached, types[], diagnostics[{file, line, column, code, message, error}]} — C# scripts compiled and their types read without a run (default: the loaded world's); needs a server started with --scripts and a .NET SDK on its computer", BuildScripts);
        }

        /// <summary>The scripts of the world about to run, compiled, or told why not.</summary>
        private void TakeScripts(WorldDocument world)
        {
            _scriptsNext?.Dispose();
            _scriptsNext = ScriptTypes.Hold(world, _host.Scripts, _host.ScriptFolder);
            if (_scriptsNext?.Registry.NoScripts is { } why) (_loadNotes ??= new List<string>()).Add(why.Told.English);
        }

        /// <summary>The new world stands (null: nothing is loaded any more): its scripts' types stay, the ones before are let go.</summary>
        private void ScriptsStand()
        {
            _scripts?.Dispose();
            _scripts = _scriptsNext;
            _scriptsNext = null;
        }

        private BehaviorRegistry TypesNow => _scripts?.Registry ?? ScriptTypes.None();

        // ================================================================ reading

        private static string KindWord(SdkTypeKind kind) => kind switch { SdkTypeKind.Behavior => "behavior", SdkTypeKind.ForceField => "field", SdkTypeKind.WindSource => "wind", _ => "parts" };

        private static JsonObject TypeJson(SdkTypeInfo t)
        {
            var list = new JsonArray();
            foreach (var p in t.Parameters)
            {
                var o = new JsonObject
                {
                    ["name"] = p.Name, ["label"] = CatalogueEnglish.Say(p.Label),
                    ["type"] = p.ValueType switch { "bool" => "boolean", "int" => "integer", "double" => "number", _ => p.ValueType },
                    ["unit"] = p.Unit, ["default"] = p.DefaultText
                };
                if (J.IsFinite(p.Min)) o["min"] = p.Min;
                if (J.IsFinite(p.Max)) o["max"] = p.Max;
                if (p.Means != ParameterMeaning.Value) o["means"] = p.Means.ToString().ToLowerInvariant();
                if (p.Description.Length > 0) o["description"] = CatalogueEnglish.Say(p.Description);
                list.Add(o);
            }

            return new JsonObject
            {
                ["key"] = t.Key, ["name"] = CatalogueEnglish.Say(t.Name), ["kind"] = KindWord(t.Kind), ["attach"] = t.AttachTo,
                ["description"] = CatalogueEnglish.Say(t.Description), ["parameters"] = list
            };
        }

        private JsonNode BehaviorTypes(JsonObject? p)
        {
            string? kind = J.Str(p, "kind");
            if (kind != null && !new[] { "behavior", "field", "wind" }.Contains(kind)) throw ApiException.BadParam("kind", "one of behavior | field | wind");
            var all = TypesNow.Types.Where(t => t.Kind != SdkTypeKind.PartProvider && (kind == null || KindWord(t.Kind) == kind)).OrderBy(t => t.Key, StringComparer.Ordinal);
            return new JsonObject { ["types"] = new JsonArray(all.Select(t => (JsonNode)TypeJson(t)).ToArray()), ["scripts"] = ScriptsRun() };
        }

        /// <summary>Whether the loaded world's scripts run: "none" (it has none), "apart" (in their own process), else why not.</summary>
        private string ScriptsRun() => _scripts == null ? "none" : _scripts.Registry.NoScripts is { } why ? why.Told.English : "apart";

        private JsonNode Behaviors()
        {
            if (!(R is WorldRunner w)) throw new ApiException(ApiException.Unsupported, "world.behaviors needs a world", "unsupported", null);
            var sdk = w.Physics?.Sdk;
            var set = w.World.Sdk;
            var now = new Dictionary<string, SdkRunnerStatus>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in sdk?.Status ?? (IReadOnlyList<SdkRunnerStatus>)Array.Empty<SdkRunnerStatus>())
                if (!now.ContainsKey(s.Id)) now[s.Id] = s;   // a field that blows as well stands twice: its force first
            void Live(JsonObject o, string id, bool enabled)
            {
                o["enabled"] = enabled;
                o["active"] = now.TryGetValue(id, out var s) && s.Active;
                o["errors"] = s?.Errors ?? 0;
                if (s?.LastErrorEnglish is { } last) o["last_error"] = last;
                if (s != null) o["average_ms"] = J.N(Math.Round(s.AverageMs, 5));
            }

            var fields = new JsonArray();
            foreach (var f in set.Fields)
            {
                var o = new JsonObject { ["id"] = f.Id, ["name"] = f.Name, ["kind"] = f.Kind };
                if (f.PluginType != null) o["type"] = f.PluginType;
                Live(o, f.Id, f.Enabled);
                fields.Add(o);
            }

            var behaviours = new JsonArray();
            foreach (var b in set.Behaviors)
            {
                var o = new JsonObject { ["id"] = b.Id, ["name"] = b.Name, ["type"] = b.Type, ["object"] = b.ObjectId };
                if (b.IsExpression) o["expression"] = b.Expression;
                Live(o, b.Id, b.Enabled);
                behaviours.Add(o);
            }

            var readings = new JsonObject();
            if (sdk != null) foreach (var kv in sdk.Published.OrderBy(x => x.Key, StringComparer.Ordinal)) readings[kv.Key] = J.N(kv.Value);
            var air = new JsonObject
            {
                ["density"] = J.N(sdk?.AirDensity ?? Atmosphere.DensityFor(set.Atmosphere, w.World.Environment.AmbientC)),
                ["pressure_hpa"] = set.Atmosphere.PressureHPa, ["altitude"] = set.Atmosphere.AltitudeM, ["humidity"] = set.Atmosphere.Humidity,
                ["wind"] = sdk != null ? J.V(sdk.WindAt(new Vec3(0, 0, 1))) : null   // 1 m above the middle of the ground
            };
            return new JsonObject
            {
                ["air"] = air, ["fields"] = fields, ["behaviors"] = behaviours,
                ["scripts"] = new JsonArray(set.Scripts.Select(s => (JsonNode)new JsonObject { ["id"] = s.Id, ["name"] = s.Name, ["enabled"] = s.Enabled }).ToArray()),
                ["scripts_run"] = ScriptsRun(), ["readings"] = readings
            };
        }

        private JsonNode BuildScripts(JsonObject? p)
        {
            if (!_host.Scripts) throw new ApiException(ApiException.Unauthorized, "C# scripts are not compiled or run here: start the server with --scripts", "scripts_not_allowed", null);
            var files = new List<(string Name, string Source)>();
            if (J.Get(p, "sources") is { } raw)
            {
                if (!(raw is JsonArray given) || given.Count == 0) throw ApiException.BadParam("sources", "a list of {name, source}");
                for (int i = 0; i < given.Count; i++)
                {
                    if (!(given[i] is JsonObject one)) throw ApiException.BadParam("sources[" + i + "]", "{name, source}");
                    ApiException.OnlyFields(one, "sources[" + i + "]", "name", "source");
                    files.Add((J.Str(one, "name") ?? "Script" + (i + 1) + ".cs", J.ReqStr(one, "source")));
                }
            }
            else if (Runner is WorldRunner w) files.AddRange(w.World.Sdk.Scripts.Where(s => s.Enabled).Select(s => (s.Name, s.Source)));
            if (files.Count == 0) throw ApiException.BadParam("sources", "the loaded world has no scripts: give some");
            var doc = new WorldDocument();
            foreach (var (name, source) in files) doc.Sdk.Scripts.Add(new WorldScript { Id = doc.Sdk.NextId("S"), Name = name, Source = source });
            using var held = ScriptTypes.Hold(doc, true, _host.ScriptFolder)!;
            var built = held.Build!;
            var said = new JsonArray();
            foreach (var d in built.Diagnostics)
                said.Add(new JsonObject { ["file"] = d.File, ["line"] = d.Line, ["column"] = d.Column, ["code"] = d.Code, ["message"] = CatalogueEnglish.Say(d.Message), ["error"] = d.IsError });
            return new JsonObject
            {
                ["ok"] = held.Registry.NoScripts == null, ["summary"] = held.Registry.NoScripts?.Told.English ?? CatalogueEnglish.Say(built.Summary), ["cached"] = built.FromCache,
                ["types"] = new JsonArray(held.Registry.Types.Where(t => t.PluginId == BehaviorRegistry.ScriptId).Select(t => (JsonNode)TypeJson(t)).ToArray()),
                ["diagnostics"] = said
            };
        }

        // ================================================================ editing

        private static string WordOf(JsonObject op, string name, string now, params string[] words)
        {
            if (!(J.Str(op, name) is { } given)) return now;
            return words.Contains(given, StringComparer.OrdinalIgnoreCase) ? given.ToLowerInvariant() : throw ApiException.BadParam(name, "one of " + string.Join(" | ", words));
        }

        /// <summary>A setting with nothing in its place when it is null ("density": null: worked out again).</summary>
        private static double? OrNone(JsonObject op, string name, double least, double most, double? now) =>
            op.ContainsKey(name) && op[name] == null ? null : J.Num(op, name, least, most) ?? now;

        private static JsonNode EditAir(WorldDocument doc, JsonObject op)
        {
            var wind = doc.Sdk.Wind;
            wind.Speed = J.Num(op, "wind_speed", 0, 1000) ?? wind.Speed;
            wind.DirectionDeg = J.Num(op, "wind_direction_deg", -3600, 3600) ?? wind.DirectionDeg;
            wind.Vertical = J.Num(op, "wind_up", -1000, 1000) ?? wind.Vertical;
            wind.Profile = WordOf(op, "profile", wind.Profile, "uniform", "power", "log");
            wind.ReferenceHeight = J.Num(op, "reference_height", 1e-3, 1e4) ?? wind.ReferenceHeight;
            wind.PowerExponent = J.Num(op, "power_exponent", 0, 2) ?? wind.PowerExponent;
            wind.Roughness = J.Num(op, "roughness", 1e-6, 100) ?? wind.Roughness;
            wind.Turbulence = WordOf(op, "turbulence", wind.Turbulence, "none", "dryden", "sine");
            wind.Intensity = J.Num(op, "intensity", 0, 1000) ?? wind.Intensity;
            wind.VerticalRatio = J.Num(op, "vertical_ratio", 0, 10) ?? wind.VerticalRatio;
            wind.LengthScale = J.Num(op, "length_scale", 1e-3, 1e5) ?? wind.LengthScale;
            wind.Gusts = J.Bool(op, "gusts", wind.Gusts);
            wind.GustAmplitude = J.Num(op, "gust_amplitude", -1000, 1000) ?? wind.GustAmplitude;
            wind.GustDuration = J.Num(op, "gust_duration", 1e-3, 1e4) ?? wind.GustDuration;
            wind.GustInterval = J.Num(op, "gust_interval", 1e-3, 1e6) ?? wind.GustInterval;
            var air = doc.Sdk.Atmosphere;
            air.PressureHPa = J.Num(op, "pressure_hpa", 0, 1e6) ?? air.PressureHPa;
            air.AltitudeM = J.Num(op, "altitude", -1e4, 1e5) ?? air.AltitudeM;
            air.Humidity = J.Num(op, "humidity", 0, 1) ?? air.Humidity;
            air.DensityOverride = OrNone(op, "density", 0, 2000, air.DensityOverride);
            var aero = doc.Sdk.Aero;
            aero.Drag = J.Bool(op, "drag", aero.Drag);
            aero.Buoyancy = J.Bool(op, "buoyancy", aero.Buoyancy);
            aero.AngularDamping = J.Num(op, "angular_damping", 0, 1e3) ?? aero.AngularDamping;
            doc.Sdk.Seed = J.Int(op, "seed") ?? doc.Sdk.Seed;
            return "air";
        }

        private static WorldObject ObjectNamed(WorldDocument doc, string key, string param) =>
            doc.Find(key) ?? doc.Objects.FirstOrDefault(x => string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase))
            ?? throw ApiException.Missing(param == "id" ? "object" : param, key, doc.Objects.SelectMany(o => new[] { o.Id, o.Name }));

        private static JsonNode EditObjectAir(WorldDocument doc, JsonObject op)
        {
            var o = Find(doc, op);
            if (J.Bool(op, "remove", false))
            {
                doc.Sdk.ObjectAero.RemoveAll(a => string.Equals(a.ObjectId, o.Id, StringComparison.OrdinalIgnoreCase));
                return o.Id;
            }

            var air = doc.Sdk.AeroFor(o.Id);
            air.Drag = J.Bool(op, "drag", air.Drag);
            air.Cd = OrNone(op, "cd", 0, 100, air.Cd);
            air.AreaM2 = OrNone(op, "area_m2", 0, 1e6, air.AreaM2);
            air.Buoyancy = J.Bool(op, "buoyancy", air.Buoyancy);
            air.VolumeM3 = OrNone(op, "volume_m3", 0, 1e9, air.VolumeM3);
            return o.Id;
        }

        /// <summary>One of a world's fields, behaviours or scripts by its id or its name; null when the edit names none (a new one).</summary>
        private static T? Named<T>(JsonObject op, string param, IReadOnlyList<T> all, Func<T, string> id, Func<T, string> name) where T : class
        {
            if (!(J.Str(op, param) is { } key)) return null;
            return all.FirstOrDefault(x => string.Equals(id(x), key, StringComparison.OrdinalIgnoreCase)) ?? all.FirstOrDefault(x => string.Equals(name(x), key, StringComparison.OrdinalIgnoreCase))
                ?? throw ApiException.Missing(param, key, all.SelectMany(x => new[] { id(x), name(x) }).Where(x => x.Length > 0));
        }

        private JsonNode EditField(WorldDocument doc, JsonObject op)
        {
            var old = Named(op, "field", doc.Sdk.Fields, x => x.Id, x => x.Name);
            if (J.Bool(op, "remove", false))
            {
                if (old == null) throw ApiException.BadParam("field", "the field to take out");
                doc.Sdk.Fields.Remove(old);
                return old.Id;
            }

            var f = old?.Clone() ?? new ForceFieldSpec { Id = doc.Sdk.NextId("F") };
            string? type = J.Str(op, "type");
            f.Kind = WordOf(op, "kind", type != null ? "plugin" : f.Kind, "uniform", "radial", "vortex", "fan", "conveyor", "expression", "plugin");
            if (old == null && type == null && J.Str(op, "kind") == null) throw ApiException.BadParam("kind", "one of uniform | radial | vortex | fan | conveyor | expression, or a \"type\" of behavior.types");
            f.Name = J.Str(op, "name") ?? (f.Name.Length > 0 ? f.Name : f.Kind);
            f.Enabled = J.Bool(op, "enabled", f.Enabled);
            if (J.Vec(op, "position", 1e6) is { } at) (f.X, f.Y, f.Z) = (at.X, at.Y, at.Z);
            if (J.Vec(op, "size", 1e6) is { } size)
            {
                if (size.X <= 0 || size.Y <= 0 || size.Z <= 0) throw ApiException.BadParam("size", "every side must be above 0 (m)");
                (f.SizeX, f.SizeY, f.SizeZ) = (size.X, size.Y, size.Z);
                f.Bounded = true;   // a size is asked for a place it ends at
            }

            f.Bounded = J.Bool(op, "bounded", f.Bounded);
            f.Yaw = J.Num(op, "yaw_deg", -3600, 3600) ?? f.Yaw;
            if (J.Vec(op, "direction", 1e6) is { } dir)
            {
                if (dir.Length < 1e-9) throw ApiException.BadParam("direction", "a direction that is not zero");
                (f.DirX, f.DirY, f.DirZ) = (dir.X, dir.Y, dir.Z);
            }

            f.Strength = J.Num(op, "strength", -1e9, 1e9) ?? f.Strength;
            f.Acceleration = J.Bool(op, "acceleration", f.Acceleration);
            f.Radius = J.Num(op, "radius", 1e-6, 1e6) ?? f.Radius;
            f.Falloff = WordOf(op, "falloff", f.Falloff, "none", "linear", "inverse-square", "gaussian");
            f.Inflow = J.Num(op, "inflow", -100, 100) ?? f.Inflow;
            f.Updraft = J.Num(op, "updraft", -100, 100) ?? f.Updraft;
            f.Grip = J.Num(op, "grip", 0, 100) ?? f.Grip;
            f.Expression = J.Str(op, "expression") ?? f.Expression;
            if (J.Get(op, "targets") != null) f.Targets = J.StrList(op, "targets").Select(k => ObjectNamed(doc, k, "targets").Id).ToList();
            if (f.Kind == "expression")
            {
                TakeValues(op, f.Parameters, null);
                var program = Parsed(f.Expression, true, f.Parameters);
                if (!program.WritesForce && !program.WritesWind) throw ApiException.BadParam("expression", "it gives nothing: write F.x, F.y, F.z (N) or wind.x, wind.y, wind.z (m/s)");
            }
            else if (f.Kind == "plugin")
            {
                if (type != null)
                {
                    var info = TypeNamed(doc, type, SdkTypeKind.ForceField, SdkTypeKind.WindSource);
                    f.PluginType = info?.Key ?? type;
                    Allow(doc, info);
                }

                if (f.PluginType == null) throw ApiException.BadParam("type", "a field's or a wind's key (behavior.types)");
                TakeValues(op, f.Parameters, TypesFor(doc).Find(f.PluginType));
            }
            else if (J.Get(op, "params") != null) throw ApiException.BadParam("params", "they are an expression's or a type's; a " + f.Kind + " field has strength, direction, size, radius, falloff …");

            if (old != null) doc.Sdk.Fields[doc.Sdk.Fields.IndexOf(old)] = f;
            else doc.Sdk.Fields.Add(f);
            return f.Id;
        }

        private JsonNode EditBehavior(WorldDocument doc, JsonObject op)
        {
            var old = Named(op, "behavior", doc.Sdk.Behaviors, x => x.Id, x => x.Name);
            if (J.Bool(op, "remove", false))
            {
                if (old == null) throw ApiException.BadParam("behavior", "the behaviour to take out");
                doc.Sdk.Behaviors.Remove(old);
                return old.Id;
            }

            string? type = J.Str(op, "type"), expression = J.Str(op, "expression");
            if (old == null && type == null && expression == null) throw ApiException.BadParam("type", "a key of behavior.types, or an \"expression\"");
            var b = old ?? new BehaviorAttachment { Id = doc.Sdk.NextId("B") };
            if (type != null)
            {
                var info = string.Equals(type, BehaviorAttachment.ExpressionType, StringComparison.OrdinalIgnoreCase) ? null : TypeNamed(doc, type, SdkTypeKind.Behavior);
                string key = info?.Key ?? type;
                if (!string.Equals(key, b.Type, StringComparison.Ordinal)) b.Parameters.Clear();   // another type's
                b.Type = key;
                Allow(doc, info);
            }
            else if (expression != null) b.Type = BehaviorAttachment.ExpressionType;

            if (J.Str(op, "id") is { } on) b.ObjectId = ObjectNamed(doc, on, "id").Id;
            b.Enabled = J.Bool(op, "enabled", b.Enabled);
            b.Name = J.Str(op, "name") ?? b.Name;
            if (b.IsExpression)
            {
                if (type != null && expression == null && b.Expression.Length == 0) throw ApiException.BadParam("expression", "what it does, e.g. \"F.z = -k*(z - z0)\"");
                if (b.ObjectId == null) throw ApiException.BadParam("id", "the object it acts on (for the whole world: a field of kind \"expression\")");
                b.Expression = expression ?? b.Expression;
                TakeValues(op, b.Parameters, null);
                if (!Parsed(b.Expression, false, b.Parameters).WritesForce) throw ApiException.BadParam("expression", "it gives nothing: write F.x, F.y, F.z (N), T.x … (N·m), or FL, TL in the body's own axes");
            }
            else
            {
                if (expression != null) throw ApiException.BadParam("expression", "an expression has no type: leave one of them out");
                var info = TypesFor(doc).Find(b.Type);
                if (info != null && info.AttachTo != "world" && b.ObjectId == null) throw ApiException.BadParam("id", "the object it acts on");
                TakeValues(op, b.Parameters, info);
            }

            if (old == null) doc.Sdk.Behaviors.Add(b);
            return b.Id;
        }

        private JsonNode EditScript(WorldDocument doc, JsonObject op)
        {
            var old = Named(op, "script", doc.Sdk.Scripts, x => x.Id, x => x.Name);
            if (J.Bool(op, "remove", false))
            {
                if (old == null) throw ApiException.BadParam("script", "the script to take out");
                doc.Sdk.Scripts.Remove(old);
                return old.Id;
            }

            string? source = J.Str(op, "source");
            if (J.Str(op, "path") is { } file)
            {
                if (source != null) throw ApiException.BadParam("path", "the text itself or its file, not both");
                string full = SafePath(file, ".cs");
                if (!File.Exists(full)) throw ApiException.Missing("file", full);
                if (new FileInfo(full).Length > MostScript) throw ApiException.BadParam("path", "at most " + MostScript / (1 << 20) + " MB of source");
                source = File.ReadAllText(full, Encoding.UTF8);
            }

            if (old == null && source == null) throw ApiException.BadParam("source", "the script's C#");
            if (source is { Length: > MostScript }) throw ApiException.BadParam("source", "at most " + MostScript / (1 << 20) + " MB of source");
            var s = old ?? new WorldScript { Id = doc.Sdk.NextId("S"), Name = J.Str(op, "path") is { } p ? Path.GetFileName(p) : "Script.cs" };
            s.Name = J.Str(op, "name") ?? s.Name;
            s.Source = source ?? s.Source;
            s.Enabled = J.Bool(op, "enabled", s.Enabled);
            if (old == null) doc.Sdk.Scripts.Add(s);
            if (!_host.Scripts && s.Enabled) (_warnings ??= new List<string>()).Add("the script " + ApiException.Shown(s.Name) + " is kept in the world and does not run here: start the server with --scripts");
            return s.Id;
        }

        private const int MostScript = 4 << 20;

        /// <summary>The types an edited world will find: its own scripts' compiled where they may be, for the edits after the one that wrote them.</summary>
        private BehaviorRegistry TypesFor(WorldDocument doc)
        {
            if (!doc.Sdk.Scripts.Any(s => s.Enabled)) return ScriptTypes.None();
            var held = ScriptTypes.Hold(doc, _host.Scripts, _host.ScriptFolder)!;
            _editScripts.Add(held);
            return held.Registry;
        }

        private readonly List<ScriptTypes> _editScripts = new List<ScriptTypes>();   // held until the edit is over: its world finds them there

        private void DropEditScripts()
        {
            foreach (var held in _editScripts) held.Dispose();
            _editScripts.Clear();
        }

        /// <summary>A type by its key or by its name alone; null for a script's where scripts are not compiled (kept as it was written, and said).</summary>
        private SdkTypeInfo? TypeNamed(WorldDocument doc, string typed, params SdkTypeKind[] kinds)
        {
            var types = TypesFor(doc);
            var fit = types.Types.Where(t => kinds.Contains(t.Kind)).ToList();
            if (fit.FirstOrDefault(t => string.Equals(t.Key, typed, StringComparison.OrdinalIgnoreCase)) is { } exact) return exact;
            var byName = fit.Where(t => string.Equals(t.Type.Name, typed, StringComparison.OrdinalIgnoreCase)).ToList();
            if (byName.Count == 1) return byName[0];
            if (typed.StartsWith(BehaviorRegistry.ScriptId + ":", StringComparison.OrdinalIgnoreCase) && types.NoScripts is { } why)
            {
                (_warnings ??= new List<string>()).Add("'" + ApiException.Shown(typed) + "' was not checked: " + why.Told.English);
                return null;
            }

            throw ApiException.UnknownName("type", typed, fit.Select(t => t.Key).Concat(fit.Select(t => t.Type.Name)), "type", "invalid_param");
        }

        /// <summary>A plugin's type asked for by name: the plugin is used in this world, as it is when the app's list is picked from.</summary>
        private static void Allow(WorldDocument doc, SdkTypeInfo? info)
        {
            if (info == null || info.PluginId == BehaviorRegistry.BuiltinId || info.PluginId == BehaviorRegistry.ScriptId) return;
            if (!doc.Sdk.EnabledPlugins.Contains(info.PluginId, StringComparer.OrdinalIgnoreCase)) doc.Sdk.EnabledPlugins.Add(info.PluginId);
        }

        private static ExpressionForce Parsed(string text, bool field, IReadOnlyDictionary<string, string> values)
        {
            try
            {
                return new ExpressionForce(text, field, values);
            }
            catch (ExpressionException ex)
            {
                throw ApiException.BadParam("expression", Told.Of(ex).English);
            }
        }

        /// <summary>"params" into an attachment's texts: a type's checked by its own list, an expression's as numbers it can name.</summary>
        private static void TakeValues(JsonObject op, Dictionary<string, string> values, SdkTypeInfo? type)
        {
            if (!(J.Get(op, "params") is { } raw)) return;
            if (!(raw is JsonObject given)) throw ApiException.BadParam("params", "an object of name: value");
            foreach (var kv in given)
            {
                if (kv.Value == null)
                {
                    values.Remove(kv.Key);   // back to its own first value
                    continue;
                }

                string at = "params." + kv.Key, text = Text(kv.Value, at);
                if (type == null)
                {
                    if (!BehaviorRegistry.TryParse(text, typeof(double), out var n) || !(n is double d) || !J.IsFinite(d)) throw ApiException.BadParam(at, "a number");
                    values[kv.Key] = text;
                    continue;
                }

                var info = type.Parameters.FirstOrDefault(x => string.Equals(x.Name, kv.Key, StringComparison.OrdinalIgnoreCase))
                    ?? throw ApiException.UnknownName("parameter", kv.Key, type.Parameters.Select(x => x.Name), "params", "invalid_param");
                var wanted = info.ValueType switch { "bool" => typeof(bool), "string" => typeof(string), "vector" => typeof(Vec3), "int" => typeof(long), _ => typeof(double) };
                if (!BehaviorRegistry.TryParse(text, wanted, out var read)) throw ApiException.BadParam(at, info.ValueType switch { "bool" => "true or false", "vector" => "[x, y, z]", "int" => "a whole number", _ => "a number" });
                if (read is double v && (v < info.Min || v > info.Max))
                    throw ApiException.BadParam(at, FormattableString.Invariant($"from {info.Min} to {info.Max}"));
                values[info.Name] = text;
            }
        }

        private static string Text(JsonNode value, string at)
        {
            if (value is JsonArray a)
            {
                if (a.Count != 3) throw ApiException.BadParam(at, "a vector is [x, y, z]");
                return string.Join(",", Enumerable.Range(0, 3).Select(i => J.Item(a, i, at).ToString("R", CultureInfo.InvariantCulture)));
            }

            if (value is JsonValue v)
            {
                if (v.TryGetValue(out bool b)) return b ? "true" : "false";
                if (v.TryGetValue(out string? s)) return s;
                if (J.TryNumber(value, out double d)) return d.ToString("R", CultureInfo.InvariantCulture);
            }

            throw ApiException.BadParam(at, "a number, true or false, a text or [x, y, z]");
        }
    }
}
