using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [clipboard] A piece of a world to copy, cut, paste or duplicate, as Unity's hierarchy does with an object and its
    /// children: the chosen objects with everything mounted on them, the joints among them (a joint to something left out
    /// is dropped: the copy stands free), the cables whose both ends are inside, and the mates, couplings, ropes and sensors that
    /// only involve them. Pasting gives every object, joint and cable a new id and a unique name, points what they say of each
    /// other at the copies (WorldReferences), and moves it by an offset. Into another world it brings the boards' designs, the
    /// parts and the materials that are the first world's own.
    /// </summary>
    public sealed class WorldFragment
    {
        public List<WorldObject> Objects { get; set; } = new List<WorldObject>();
        public List<WorldJoint> Joints { get; set; } = new List<WorldJoint>();
        public List<WorldCable> Cables { get; set; } = new List<WorldCable>();
        public List<WorldMate> Mates { get; set; } = new List<WorldMate>();
        public List<WorldCoupling> Couplings { get; set; } = new List<WorldCoupling>();

        /// <summary>[yuk-cizelgesi] What the timeline puts on its parts.</summary>
        public List<TimedLoad> Loads { get; set; } = new List<TimedLoad>();

        /// <summary>[kopya-baglar] The ropes tied to its parts alone, and the sensors asked for on them.</summary>
        public List<WorldRope> Ropes { get; set; } = new List<WorldRope>();
        public List<JsonObject> Sensors { get; set; } = new List<JsonObject>();

        /// <summary>The robots that are in it whole: a copy is a robot of its own from the same project. A part of one is the world's own.</summary>
        public List<WorldRobot> Robots { get; set; } = new List<WorldRobot>();

        /// <summary>What its objects need of the world they come from.</summary>
        [JsonIgnore]
        public List<WorldDesign> Designs { get; } = new List<WorldDesign>();
        public List<CustomPart> Parts { get; set; } = new List<CustomPart>();
        public List<Analysis.Fem.ProjectMaterial> Materials { get; set; } = new List<Analysis.Fem.ProjectMaterial>();

        public bool IsEmpty => Objects.Count == 0;

        private static T Copy<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, RobotWinFormats.Json), RobotWinFormats.Json)!;

        /// <summary>The chosen objects (and, unless told not to, what is mounted on them) with what lies among them.</summary>
        public static WorldFragment Take(WorldDocument world, IEnumerable<string> ids, bool withMounted = true)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var order = new List<WorldObject>();
            void Add(WorldObject o)
            {
                if (set.Add(o.Id)) order.Add(o);
            }

            foreach (var id in ids)
            {
                if (world.Find(id) is not { } o) continue;
                Add(o);
                if (withMounted)
                    foreach (var m in world.MountedOn(o.Id)) Add(m);
            }

            var f = new WorldFragment();
            f.Objects.AddRange(order.Select(Copy));
            var joints = world.Joints.Where(j => set.Contains(j.ObjectA) && (string.IsNullOrEmpty(j.ObjectB) || set.Contains(j.ObjectB!))).ToList();
            f.Joints.AddRange(joints.Select(Copy));
            f.Cables.AddRange(world.Cables.Where(c => set.Contains(c.A.ObjectId) && set.Contains(c.B.ObjectId)).Select(Copy));
            if (world.Mates != null)
                f.Mates.AddRange(world.Mates.Where(m => m.Features.All(x => set.Contains(x.Object))).Select(m => m.Clone()));
            var jointIds = new HashSet<string>(joints.Select(j => j.Id), StringComparer.OrdinalIgnoreCase);
            if (world.Couplings != null)
                f.Couplings.AddRange(world.Couplings.Where(c => jointIds.Contains(c.JointA) && jointIds.Contains(c.JointB)).Select(Copy));
            if (world.Loads != null) f.Loads.AddRange(world.Loads.Where(l => l.OfJoint ? jointIds.Contains(l.Target) : set.Contains(l.Target)).Select(l => l.Clone()));
            if (world.Ropes != null) f.Ropes.AddRange(world.Ropes.Where(r => WorldReferences.Among(r, set.Contains)).Select(r => r.Clone()));
            foreach (var asked in world.Sensors ?? new List<JsonObject>())
            {
                // a sensor names its part by the id or by the name
                string? on = (string?)asked["object"];
                var o = on == null ? null : order.FirstOrDefault(x => string.Equals(x.Id, on, StringComparison.OrdinalIgnoreCase)) ?? order.FirstOrDefault(x => x.Name == on);
                if (o == null) continue;
                var s = (JsonObject)asked.DeepClone();
                s["object"] = o.Id;
                f.Sensors.Add(s);
            }

            foreach (var r in WorldRobots.Of(world))
                if (WorldRobots.ObjectsOf(world, r.Id) is { Count: > 0 } whole && whole.All(o => set.Contains(o.Id))) f.Robots.Add(Copy(r));
            f.Designs.AddRange(order.Select(o => world.FindDesign(o.DesignId)).OfType<WorldDesign>().Distinct());
            f.Parts.AddRange(world.Parts.Where(p => order.Any(o => string.Equals(o.PartId, p.Id, StringComparison.OrdinalIgnoreCase))));
            if (world.Materials != null) f.Materials.AddRange(world.Materials.Where(m => order.Any(o => string.Equals(o.Material, m.Name, StringComparison.OrdinalIgnoreCase))));
            return f;
        }

        public string ToJson() => JsonSerializer.Serialize(this, RobotWinFormats.Json);

        public static WorldFragment? FromJson(string json)
        {
            try
            {
                return JsonSerializer.Deserialize<WorldFragment>(json, RobotWinFormats.Json);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        /// <summary>
        /// Adds a copy to the world, moved by an offset (world metres): new ids, unique names, the joints, cables, mates
        /// and couplings pointing at the copies. Returns the copied objects whose parent was not copied (the new roots).
        /// </summary>
        public List<WorldObject> PasteInto(WorldDocument world, Vec3 offset)
        {
            using var names = world.BeginAdding();
            foreach (var part in Parts)
                if (world.Parts.All(p => !string.Equals(p.Id, part.Id, StringComparison.OrdinalIgnoreCase))) world.Parts.Add(part);
            var materials = Materials.Where(m => world.Materials == null || world.Materials.All(x => !string.Equals(x.Name, m.Name, StringComparison.OrdinalIgnoreCase))).ToList();
            if (materials.Count > 0) world.Materials = (world.Materials ?? new List<Analysis.Fem.ProjectMaterial>()).Concat(materials.Select(Copy)).ToList();
            var designs = Designs.ToDictionary(d => d.Id, d => DesignIn(world, d), StringComparer.OrdinalIgnoreCase);
            var robots = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in Robots) robots[r.Id] = WorldRobots.AddCopy(world, r, offset);
            string? RobotOf(string? id) => id != null && robots.TryGetValue(id, out var copy) ? copy : null;

            var ids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var made = new List<WorldObject>();
            foreach (var src in Objects)
            {
                var o = Copy(src);
                o.Id = world.NextId("O");
                o.Name = world.UniqueName(src.Name);
                o.Pose.X += offset.X;
                o.Pose.Y += offset.Y;
                o.Pose.Z += offset.Z;
                o.Robot = RobotOf(src.Robot);
                if (o.Robot == null) (o.RobotPart, o.RobotBase) = (null, null);
                if (o.DesignId != null && designs.TryGetValue(o.DesignId, out var design)) o.DesignId = design;
                ids[src.Id] = o.Id;
                world.Objects.Add(o);
                made.Add(o);
            }

            var renamed = Named(Objects, made);
            WorldReferences.RenewGroups(world, made);

            // [kopya-baglar] a lid, a servo's rudder, a constraint whose other part was copied too points at that part's copy
            for (int i = 0; i < made.Count; i++)
            {
                WorldReferences.Renew(made[i], ids, renamed);
                WorldReferences.Move(made[i], p => p + offset);
                if (made[i].Robot != null) WorldRobots.KeepBase(made[i], Objects[i], ids);
            }

            var jointIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var src in Joints)
            {
                var j = Copy(src);
                j.Id = world.NextId("J");
                j.Robot = RobotOf(src.Robot);
                jointIds[src.Id] = j.Id;
                j.ObjectA = ids[src.ObjectA];
                if (!string.IsNullOrEmpty(src.ObjectB)) j.ObjectB = ids[src.ObjectB!];
                if (j.AnchorX != 0 || j.AnchorY != 0 || j.AnchorZ != 0)
                {
                    j.AnchorX += offset.X;
                    j.AnchorY += offset.Y;
                    j.AnchorZ += offset.Z;
                }

                world.Joints.Add(j);
            }

            foreach (var j in world.Joints.Skip(world.Joints.Count - Joints.Count))
                if (j.MimicOf != null && jointIds.TryGetValue(j.MimicOf, out var lead)) j.MimicOf = lead;   // [urdf] a gripper's second finger follows its own first

            foreach (var src in Cables)
            {
                var c = Copy(src);
                c.Id = world.NextId("C");
                c.Robot = RobotOf(src.Robot);
                c.A.ObjectId = ids[src.A.ObjectId];
                c.B.ObjectId = ids[src.B.ObjectId];
                world.Cables.Add(c);
            }

            if (Mates.Count > 0)
            {
                world.Mates ??= new List<WorldMate>();
                var used = new HashSet<string>(world.Mates.Select(m => m.Id), StringComparer.Ordinal);
                int n = 1;
                foreach (var src in Mates)
                {
                    var m = src.Clone();
                    while (used.Contains("MT" + n)) n++;
                    m.Id = "MT" + n;
                    m.Robot = RobotOf(src.Robot);
                    used.Add(m.Id);
                    m.A.Object = ids[src.A.Object];
                    m.B.Object = ids[src.B.Object];
                    if (m.C != null) m.C.Object = ids[src.C!.Object];   // [mate-adv]
                    if (m.D != null) m.D.Object = ids[src.D!.Object];
                    world.Mates.Add(m);
                }
            }

            if (Couplings.Count > 0)
            {
                world.Couplings ??= new List<WorldCoupling>();
                var used = new HashSet<string>(world.Couplings.Select(c => c.Id), StringComparer.OrdinalIgnoreCase);
                int n = 1;
                foreach (var src in Couplings)
                {
                    var c = Copy(src);
                    while (used.Contains("K" + n)) n++;
                    c.Id = "K" + n;
                    used.Add(c.Id);
                    c.JointA = jointIds[src.JointA];
                    c.JointB = jointIds[src.JointB];
                    world.Couplings.Add(c);
                }
            }

            foreach (var src in Loads)
            {
                var l = src.Clone();
                l.Id = world.NextId("L");
                l.Target = src.OfJoint ? jointIds[src.Target] : ids[src.Target];
                l.When?.Rename(id => ids.TryGetValue(id, out var copy) || jointIds.TryGetValue(id, out copy) ? copy : null);   // [yuk-tetik] a part, or the joint it waits for to break
                (world.Loads ??= new List<TimedLoad>()).Add(l);
            }

            foreach (var src in Ropes)
            {
                if (WorldReferences.Renew(src, ids, p => p + offset) is not { } r) continue;
                r.Id = world.NextId("R");
                r.Name = FreeNames.First(src.Name, " ", null, world.Ropes ?? new List<WorldRope>(), x => x.Name);
                r.Robot = RobotOf(src.Robot);
                (world.Ropes ??= new List<WorldRope>()).Add(r);
            }

            foreach (var src in Sensors)
            {
                if ((string?)src["object"] is not { } on || !ids.TryGetValue(on, out var copy)) continue;
                var s = (JsonObject)src.DeepClone();
                s["object"] = copy;
                if ((string?)s["name"] is { Length: > 0 } name) s["name"] = FreeNames.First(name, " ", null, world.Sensors ?? new List<JsonObject>(), x => (string?)x["name"] ?? string.Empty);
                (world.Sensors ??= new List<JsonObject>()).Add(s);
            }

            var mounted = new HashSet<string>(Joints.Where(j => !string.IsNullOrEmpty(j.ObjectB)).Select(j => ids[j.ObjectA]), StringComparer.OrdinalIgnoreCase);
            return made.Where(o => !mounted.Contains(o.Id)).ToList();
        }

        /// <summary>The copied objects' new names by their old ones.</summary>
        internal static Dictionary<string, string> Named(IReadOnlyList<WorldObject> from, IReadOnlyList<WorldObject> to)
        {
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < from.Count; i++)
                if (from[i].Name.Length > 0) names.TryAdd(from[i].Name, to[i].Name);
            return names;
        }

        /// <summary>The design's id in a world: its own when it is there already (also after an undo, which keeps its name and file), else brought in.</summary>
        private static string DesignIn(WorldDocument world, WorldDesign design)
        {
            bool Same(WorldDesign d) => ReferenceEquals(d.Package, design.Package) || (d.Id == design.Id && d.Name == design.Name && d.SourcePath == design.SourcePath);
            if (world.Designs.FirstOrDefault(Same) is { } here) return here.Id;
            var brought = new WorldDesign { Id = world.NextId("D"), Name = design.Name, SourcePath = design.SourcePath, Package = design.Package };
            world.Designs.Add(brought);
            return brought.Id;
        }

        /// <summary>Removes the chosen objects and everything mounted on them (a cut, a delete with the children).</summary>
        public static void RemoveFrom(WorldDocument world, IEnumerable<string> ids)
        {
            var all = new List<WorldObject>();
            foreach (var id in ids)
            {
                if (world.Find(id) is not { } o) continue;
                all.Add(o);
                all.AddRange(world.MountedOn(o.Id));
            }

            foreach (var o in all.Distinct().ToList())
                if (world.Objects.Contains(o))
                    world.Remove(o);
        }
    }
}
