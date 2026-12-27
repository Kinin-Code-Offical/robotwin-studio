using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sdk;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [b40-davranis-izlesin] What is an object's own but stands in a list of the world's: its behaviours and its own air, the
    /// timed loads on it, the sensors asked for on it, the material it is made of and how that rubs. A copy takes them along, an
    /// assembly put into a world brings them (<see cref="WorldFragment"/>), and with the object they go: the next one made gets
    /// its id, and a box added after a hovering plate was deleted hung in the air.
    /// </summary>
    internal static class WorldBelongings
    {
        /// <summary>
        /// The settings of a behaviour that name a part or a joint: those that say so (<see cref="ParameterMeaning"/>); of a plugin
        /// or a script that says it of none, its texts, and with its type not loaded what is no number, switch or vector.
        /// </summary>
        public static List<string> Named(BehaviorAttachment b)
        {
            if (b.IsExpression) return new List<string>();
            var info = BehaviorRegistry.Shared.Find(b.Type);
            bool says = BehaviorRegistry.PluginOf(b.Type) == BehaviorRegistry.BuiltinId || info != null && info.Parameters.Any(p => p.Means != ParameterMeaning.Value);
            return b.Parameters.Where(kv =>
            {
                if (string.IsNullOrWhiteSpace(kv.Value)) return false;
                var p = info?.Parameters.FirstOrDefault(x => string.Equals(x.Name, kv.Key, StringComparison.OrdinalIgnoreCase));
                if (p != null) return p.Means is ParameterMeaning.Part or ParameterMeaning.Joint || !says && p.ValueType == "string";
                return !says && !bool.TryParse(kv.Value, out _) && kv.Value.Split(',').Any(x => !double.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out _));
            }).Select(kv => kv.Key).ToList();
        }

        /// <summary>The part or the joint a setting names, without the port on it ("O3:horn").</summary>
        public static string IdOf(string value)
        {
            string id = value.Trim();
            int colon = id.IndexOf(':');
            return colon < 0 ? id : id.Substring(0, colon);
        }

        /// <summary>Carries a behaviour's points and directions with its parts: a fixed end of a spring, a push in the world's axes.</summary>
        public static void Move(BehaviorAttachment b, Func<Vec3, Vec3> point, Func<Vec3, Vec3> turn)
        {
            if (b.IsExpression || BehaviorRegistry.Shared.Find(b.Type) is not { } info) return;
            bool local = b.Parameters.TryGetValue("Local", out var own) && string.Equals(own.Trim(), "true", StringComparison.OrdinalIgnoreCase);
            foreach (var p in info.Parameters)
            {
                if (p.Means is not (ParameterMeaning.Point or ParameterMeaning.Direction) || p.Means == ParameterMeaning.Direction && local) continue;
                bool given = b.Parameters.TryGetValue(p.Name, out var text);
                if (!given && p.Means == ParameterMeaning.Point || !BehaviorRegistry.TryParse(given ? text! : p.DefaultText, typeof(Vec3), out var v) || v is not Vec3 from) continue;
                var to = p.Means == ParameterMeaning.Point ? point(from) : turn(from);
                if (to.X != from.X || to.Y != from.Y || to.Z != from.Z) b.Parameters[p.Name] = BehaviorRegistry.Format(to);
            }
        }

        /// <summary>
        /// Points a behaviour at the objects' and joints' new ids and names; what neither knows is left, or named by the object's
        /// name (<paramref name="gone"/>) when that id is another's in the world it comes to.
        /// </summary>
        public static void Renew(BehaviorAttachment b, Func<string, string?> renewed, Func<string, string?>? gone = null)
        {
            foreach (var key in Named(b))
            {
                string value = b.Parameters[key].Trim(), id = IdOf(value);
                if (renewed(value) is { } whole) b.Parameters[key] = whole;
                else if ((renewed(id) ?? gone?.Invoke(id)) is { } now) b.Parameters[key] = now + value.Substring(id.Length);
            }
        }

        public static BehaviorAttachment Clone(BehaviorAttachment b) => new BehaviorAttachment
        {
            Id = b.Id, Type = b.Type, ObjectId = b.ObjectId, Enabled = b.Enabled, Name = b.Name, Expression = b.Expression, Robot = b.Robot,
            Parameters = new Dictionary<string, string>(b.Parameters, StringComparer.OrdinalIgnoreCase)
        };

        /// <summary>
        /// Everything in the world that names one of these objects names its new id; with <paramref name="gone"/>, what names an
        /// object that is no longer there goes, or lets go of it (a behaviour keeps its name, <paramref name="named"/>: it says what it misses).
        /// </summary>
        public static void Renumber(WorldDocument world, IReadOnlyDictionary<string, string> ids, Func<string, bool>? gone = null, Func<string, string?>? named = null)
        {
            string? Now(string id) => ids.TryGetValue(id, out var now) ? now : null;
            bool Lost(string id) => gone != null && !ids.ContainsKey(id) && gone(id);
            foreach (var o in world.Objects) WorldReferences.Renew(o, ids, null, gone);
            if (world.Loads != null)
            {
                world.Loads.RemoveAll(l => !l.OfJoint && Lost(l.Target));
                foreach (var l in world.Loads)
                {
                    if (!l.OfJoint) l.Target = Now(l.Target) ?? l.Target;
                    l.When?.Rename(Now);
                }

                if (world.Loads.Count == 0) world.Loads = null;
            }

            foreach (var c in world.ToleranceChains ?? new List<ToleranceChain>())   // [tolerans-zinciri]
            {
                foreach (var end in new[] { c.From, c.To }) end.Object = Now(end.Object) ?? end.Object;
                foreach (string key in c.Own.Keys.ToList())
                    if (key.IndexOf('|') is > 0 and var bar && Now(key.Substring(0, bar)) is { } part && c.Own.TryGetValue(key, out string? own) && c.Own.Remove(key)) c.Own[part + key.Substring(bar)] = own;
            }

            world.Sdk.Behaviors.RemoveAll(b => b.ObjectId != null && Lost(b.ObjectId));
            foreach (var b in world.Sdk.Behaviors)
            {
                if (b.ObjectId != null) b.ObjectId = Now(b.ObjectId) ?? b.ObjectId;
                Renew(b, Now, named);
            }

            world.Sdk.ObjectAero.RemoveAll(a => Lost(a.ObjectId));
            foreach (var a in world.Sdk.ObjectAero) a.ObjectId = Now(a.ObjectId) ?? a.ObjectId;
            foreach (var f in world.Sdk.Fields)
            {
                if (f.Targets.Count == 0) continue;
                f.Targets = f.Targets.Where(t => !Lost(t)).Select(t => Now(t) ?? t).ToList();
                if (f.Targets.Count == 0) f.Enabled = false;   // no targets means every object there is
            }

            world.Sensors?.RemoveAll(s => (string?)s["object"] is { } on && Lost(on));
            foreach (var s in world.Sensors ?? new List<JsonObject>())
                if ((string?)s["object"] is { } on && Now(on) is { } now) s["object"] = now;
            if (world.Sensors is { Count: 0 }) world.Sensors = null;
            if (world.Explode != null)
            {
                // [explode] a removed part leaves its steps; a step with nothing left goes
                foreach (var step in world.Explode)
                {
                    step.Objects.RemoveAll(id => Lost(id));
                    for (int i = 0; i < step.Objects.Count; i++) step.Objects[i] = Now(step.Objects[i]) ?? step.Objects[i];
                }

                world.Explode.RemoveAll(step => step.Objects.Count == 0);
                if (world.Explode.Count == 0) world.Explode = null;
            }

            foreach (var v in world.CameraViews ?? new List<WorldCameraView>())
                if (v.Follow != null) v.Follow = Lost(v.Follow) ? null : Now(v.Follow) ?? v.Follow;
            foreach (var w in world.Hmi ?? new List<HmiWidget>()) w.Plc = Now(w.Plc) ?? w.Plc;
            foreach (var a in world.HmiAlarms ?? new List<HmiAlarm>()) a.Plc = Now(a.Plc) ?? a.Plc;
            if (world.DefaultParent != null) world.DefaultParent = Lost(world.DefaultParent) ? null : Now(world.DefaultParent) ?? world.DefaultParent;
        }

        /// <summary>
        /// Takes out of an opened world the behaviours and air settings of objects it does not have: an earlier version left them
        /// when the object was deleted, and the next one made got its id and them with it.
        /// </summary>
        public static void DropOrphans(WorldDocument world)
        {
            if (world.Sdk.Behaviors.Count == 0 && world.Sdk.ObjectAero.Count == 0) return;
            var ids = new HashSet<string>(world.Objects.Select(o => o.Id), StringComparer.OrdinalIgnoreCase);
            world.Sdk.Behaviors.RemoveAll(b => !string.IsNullOrEmpty(b.ObjectId) && !ids.Contains(b.ObjectId!));
            world.Sdk.ObjectAero.RemoveAll(a => !ids.Contains(a.ObjectId));
        }

        /// <summary>[b40-davranis-izlesin] An object's new name in what names it by its name: a behaviour's target, a cylinder's power unit, a sensor's object.</summary>
        public static void Renamed(WorldDocument world, WorldObject o, string was, string now)
        {
            // a name two objects have means the first of them
            if (was.Trim().Length == 0 || world.Objects.FirstOrDefault(x => string.Equals(x.Name, was, StringComparison.OrdinalIgnoreCase)) != o) return;
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [was.Trim()] = now };
            var none = new Dictionary<string, string>();
            foreach (var x in world.Objects) WorldReferences.Renew(x, none, names);
            foreach (var b in world.Sdk.Behaviors) Renew(b, v => names.TryGetValue(v, out var to) ? to : null);
            foreach (var s in world.Sensors ?? new List<JsonObject>())
                if ((string?)s["object"] is { } on && names.TryGetValue(on.Trim(), out var to)) s["object"] = to;
        }
    }

    public sealed partial class WorldFragment
    {
        /// <summary>[b40-davranis-izlesin] Its parts' behaviours with the scripts and the plugins they need, and their own air.</summary>
        public List<BehaviorAttachment> Behaviors { get; set; } = new List<BehaviorAttachment>();
        public List<AeroOverride> ObjectAero { get; set; } = new List<AeroOverride>();
        public List<WorldScript> Scripts { get; set; } = new List<WorldScript>();
        public List<string> Plugins { get; set; } = new List<string>();

        /// <summary>The force fields that act on its parts by name: the copies stand in them too, where the fields are.</summary>
        public List<ForceFieldSpec> Fields { get; set; } = new List<ForceFieldSpec>();

        /// <summary>How its materials rub, as the world says of its own.</summary>
        public List<FrictionPair> FrictionPairs { get; set; } = new List<FrictionPair>();

        /// <summary>The names of the objects outside it that it points at, by id: in another world that id is another object's.</summary>
        public Dictionary<string, string> Outside { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>What a list of the world's keeps for these objects and joints.</summary>
        internal void TakeBelongings(WorldDocument world, IReadOnlyList<WorldObject> order, HashSet<string> set, HashSet<string> jointIds)
        {
            if (world.Loads != null) Loads.AddRange(world.Loads.Where(l => l.OfJoint ? jointIds.Contains(l.Target) : set.Contains(l.Target)).Select(l => l.Clone()));
            foreach (var asked in world.Sensors ?? new List<JsonObject>())
            {
                // a sensor names its part by the id or by the name
                string? on = (string?)asked["object"];
                var o = on == null ? null : order.FirstOrDefault(x => string.Equals(x.Id, on, StringComparison.OrdinalIgnoreCase)) ?? order.FirstOrDefault(x => x.Name == on);
                if (o == null) continue;
                var s = (JsonObject)asked.DeepClone();
                s["object"] = o.Id;
                Sensors.Add(s);
            }

            Behaviors.AddRange(world.Sdk.Behaviors.Where(b => b.ObjectId != null && set.Contains(b.ObjectId)).Select(WorldBelongings.Clone));
            ObjectAero.AddRange(world.Sdk.ObjectAero.Where(a => set.Contains(a.ObjectId)).Select(Copy));
            TakeTypes(world, Behaviors);
            Fields.AddRange(world.Sdk.Fields.Where(f => f.Targets.Any(set.Contains)).Select(f => f.Clone()));
            var made = new HashSet<string>(order.Select(o => o.Material).OfType<string>(), StringComparer.OrdinalIgnoreCase);
            if (world.Materials != null) Materials.AddRange(world.Materials.Where(m => made.Contains(m.Name)));
            if (world.FrictionPairs != null) FrictionPairs.AddRange(world.FrictionPairs.Where(p => made.Contains(p.A) || made.Contains(p.B)).Select(Copy));

            void Points(string id)
            {
                if (!set.Contains(id) && world.Find(id) is { } o) Outside[o.Id] = o.Name;
            }

            foreach (var o in order)
                foreach (var p in o.Parameters)
                    if (WorldReferences.IsReference(p.Key) && !string.IsNullOrWhiteSpace(p.Value)) Points(WorldReferences.IdOf(p.Value));
            foreach (var b in Behaviors)
                foreach (var key in WorldBelongings.Named(b)) Points(WorldBelongings.IdOf(b.Parameters[key]));
        }

        /// <summary>
        /// [b41-montaj-eksiksiz] Of an assembly, what drives it from the world's side as well: a behaviour on no object that names
        /// one of its parts or joints. One that names none is the stage's it was built on, as its wind and its light are.
        /// </summary>
        internal void TakeWholes(WorldDocument montaj)
        {
            bool Its(string id) => montaj.Find(id) != null || montaj.Joints.Any(j => string.Equals(j.Id, id, StringComparison.OrdinalIgnoreCase))
                                                          || montaj.Objects.Any(o => string.Equals(o.Name, id, StringComparison.OrdinalIgnoreCase));
            int had = Behaviors.Count;
            Behaviors.AddRange(montaj.Sdk.Behaviors.Where(b => b.ObjectId == null && WorldBelongings.Named(b).Any(k => Its(WorldBelongings.IdOf(b.Parameters[k])))).Select(WorldBelongings.Clone));
            TakeTypes(montaj, Behaviors.Skip(had).ToList());
        }

        /// <summary>The scripts and the plugins these behaviours are of.</summary>
        private void TakeTypes(WorldDocument world, IReadOnlyList<BehaviorAttachment> of)
        {
            Scripts.AddRange(world.Sdk.Scripts.Where(s => Scripts.All(x => x.Id != s.Id) && of.Any(b => Defines(s, b.Type))).Select(Copy));
            Plugins.AddRange(world.Sdk.EnabledPlugins.Where(p => !Plugins.Contains(p) && of.Any(b => string.Equals(BehaviorRegistry.PluginOf(b.Type), p, StringComparison.OrdinalIgnoreCase))));
        }

        /// <summary>Whether a script holds a behaviour's type ("script:Type").</summary>
        private static bool Defines(WorldScript script, string type)
        {
            if (!type.StartsWith(BehaviorRegistry.ScriptId + ":", StringComparison.OrdinalIgnoreCase)) return false;
            string name = type.Substring(BehaviorRegistry.ScriptId.Length + 1);
            name = name.Substring(Math.Max(name.LastIndexOf('.'), name.LastIndexOf('+')) + 1);
            return Regex.IsMatch(script.Source, @"\b(class|struct|record)\s+" + Regex.Escape(name) + @"\b");
        }

        private static bool Same<T>(T a, T b) => JsonSerializer.Serialize(a, RobotWinFormats.Json) == JsonSerializer.Serialize(b, RobotWinFormats.Json);

        /// <summary>
        /// Brings its materials: one the world does not have as it is; one the world has another of under the same name with a
        /// name of its own. Returns those names by the old ones: the parts made of them take them (<see cref="MadeOf"/>).
        /// </summary>
        internal Dictionary<string, string> BringMaterials(WorldDocument world)
        {
            var renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var all = new List<ProjectMaterial>(world.Materials ?? new List<ProjectMaterial>());
            int had = all.Count;
            foreach (var m in Materials)
            {
                var here = all.FirstOrDefault(x => string.Equals(x.Name, m.Name, StringComparison.OrdinalIgnoreCase));
                if (here != null && Same(here, m)) continue;
                var copy = Copy(m);
                if (here != null)
                {
                    // the same one brought before under another name stays that one
                    var before = all.FirstOrDefault(x =>
                    {
                        copy.Name = x.Name;
                        return x.Name.StartsWith(m.Name + " ", StringComparison.OrdinalIgnoreCase) && Same(x, copy);
                    });
                    renamed[m.Name] = copy.Name = before?.Name ?? FreeNames.First(m.Name, " ", null, all, x => x.Name);
                    if (before != null) continue;
                }

                all.Add(copy);
            }

            if (all.Count > had) world.Materials = all;
            foreach (var src in FrictionPairs)
            {
                var p = Copy(src);
                p.A = MadeOf(p.A, renamed)!;
                p.B = MadeOf(p.B, renamed)!;
                bool Is(string x, string y) => string.Equals(x, y, StringComparison.OrdinalIgnoreCase);
                if (world.FrictionPairs != null && world.FrictionPairs.Any(x => Is(x.A, p.A) && Is(x.B, p.B) || Is(x.A, p.B) && Is(x.B, p.A))) continue;   // the world's own stands
                (world.FrictionPairs ??= new List<FrictionPair>()).Add(p);
            }

            return renamed;
        }

        internal static string? MadeOf(string? material, IReadOnlyDictionary<string, string> renamed) => material != null && renamed.TryGetValue(material, out var now) ? now : material;

        /// <summary>Puts what belongs to its parts on their copies. <paramref name="names"/>: the copies' names by the old ones; <paramref name="robotOf"/>: the robot a copy is part of, by its original's.</summary>
        /// <param name="t">How far they were carried, after <paramref name="q"/>'s turn about the origin.</param>
        internal void BringBelongings(WorldDocument world, IReadOnlyDictionary<string, string> ids, IReadOnlyDictionary<string, string> jointIds, IReadOnlyDictionary<string, string> names, Func<string?, string?> robotOf,
            Vec3 t, Quat? q = null)
        {
            string? Now(string id) => ids.TryGetValue(id, out var now) || jointIds.TryGetValue(id, out now) ? now : null;
            Vec3 Turn(Vec3 v) => q is { } by ? by.Rotate(v) : v;
            foreach (var src in Loads)
            {
                if ((src.OfJoint ? jointIds : ids).TryGetValue(src.Target, out var on) == false) continue;
                var l = src.Clone();
                l.Id = world.NextId("L");
                l.Robot = robotOf(src.Robot);
                l.Target = on!;
                l.When?.Rename(Now);   // [yuk-tetik] a part, or the joint it waits for to break
                if (q is { } turned && !l.Local && !l.OfJoint) l.Turn(turned);
                (world.Loads ??= new List<TimedLoad>()).Add(l);
            }

            foreach (var src in Sensors)
            {
                if ((string?)src["object"] is not { } on || !ids.TryGetValue(on, out var copy)) continue;
                var s = (JsonObject)src.DeepClone();
                s["object"] = copy;
                if (robotOf((string?)s["robot"]) is { } brought) s["robot"] = brought;
                else s.Remove("robot");
                if ((string?)s["name"] is { Length: > 0 } name) s["name"] = FreeNames.First(name, " ", null, world.Sensors ?? new List<JsonObject>(), x => (string?)x["name"] ?? string.Empty);
                (world.Sensors ??= new List<JsonObject>()).Add(s);
            }

            foreach (var src in Behaviors)
            {
                string? on = null;
                if (src.ObjectId != null && !ids.TryGetValue(src.ObjectId, out on)) continue;
                var b = WorldBelongings.Clone(src);
                b.Id = world.Sdk.NextId("B");
                b.Robot = robotOf(src.Robot);
                b.ObjectId = on;
                WorldBelongings.Renew(b, v => Now(v) ?? (names.TryGetValue(v, out var now) ? now : null), v => Elsewhere(world, v) ? Outside[v] : null);
                WorldBelongings.Move(b, p => Turn(p) + t, Turn);
                world.Sdk.Behaviors.Add(b);
            }

            foreach (var src in ObjectAero)
            {
                if (!ids.TryGetValue(src.ObjectId, out var on)) continue;
                var a = Copy(src);
                a.ObjectId = on;
                a.Robot = robotOf(src.Robot);
                world.Sdk.ObjectAero.RemoveAll(x => string.Equals(x.ObjectId, on, StringComparison.OrdinalIgnoreCase));
                world.Sdk.ObjectAero.Add(a);
            }

            foreach (var s in Scripts)
            {
                if (world.Sdk.Scripts.Any(x => Behaviors.Where(b => Defines(s, b.Type)).All(b => Defines(x, b.Type)))) continue;
                var script = Copy(s);
                script.Id = world.Sdk.NextId("S");
                world.Sdk.Scripts.Add(script);
            }

            foreach (var p in Plugins)
                if (!world.Sdk.EnabledPlugins.Contains(p, StringComparer.OrdinalIgnoreCase)) world.Sdk.EnabledPlugins.Add(p);
            foreach (var src in Fields)
            {
                // the same field: a copy of what it acts on is acted on too
                // (or, after a cut, one that was left with nothing to act on)
                if (world.Sdk.Fields.FirstOrDefault(f => f.Id == src.Id && f.Name == src.Name && f.Kind == src.Kind && (f.Targets.Count == 0 ? !f.Enabled : f.Targets.Intersect(src.Targets, StringComparer.OrdinalIgnoreCase).Any())) is not { } here) continue;
                if (here.Targets.Count == 0) here.Enabled = src.Enabled;
                foreach (var target in src.Targets)
                    if (ids.TryGetValue(target, out var copy) && !here.Targets.Contains(copy, StringComparer.OrdinalIgnoreCase)) here.Targets.Add(copy);
            }
        }

        /// <summary>An object outside it that is not the one of that id here.</summary>
        internal bool Elsewhere(WorldDocument world, string id) =>
            Outside.TryGetValue(id, out var name) && !string.Equals(world.Find(id)?.Name, name, StringComparison.OrdinalIgnoreCase);
    }
}
