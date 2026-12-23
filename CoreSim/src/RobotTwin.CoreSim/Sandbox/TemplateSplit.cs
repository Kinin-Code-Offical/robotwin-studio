using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [montaj-ortami] A ready-made world taken apart the way a user builds it now: each device in it (parts joined to one
    /// another by joints, cables or mates, with a board or a part of a circuit among them, or at least two of them with one
    /// moving) becomes an assembly of its own; the rest (the floor, the table, walls, obstacles, tracks, terrain, liquids,
    /// cloth, a free body on its own) stays the world's, and each assembly is put into the world whole, where it stood,
    /// linked to its file. The parts keep their ids and names, so what refers to them (an HMI, a script, an experiment)
    /// still finds them, and the world runs as the template did (docs/gelistirici/tasarim/montaj-ortami.md).
    /// </summary>
    public static class TemplateSplit
    {
        /// <summary>One device: its name and its parts' ids.</summary>
        public sealed class Device
        {
            public string Name { get; init; } = string.Empty;
            public List<string> Ids { get; init; } = new List<string>();
        }

        /// <summary>The devices of a world (none for a world of loose things: a liquid, cloth, a falling sheet).</summary>
        public static List<Device> Devices(WorldDocument w, string title)
        {
            var parent = w.Objects.ToDictionary(o => o.Id, o => o.Id, StringComparer.OrdinalIgnoreCase);
            string Find(string x)
            {
                while (!string.Equals(parent[x], x, StringComparison.OrdinalIgnoreCase))
                {
                    parent[x] = parent[parent[x]];
                    x = parent[x];
                }

                return x;
            }

            void Join(string? a, string? b)
            {
                if (a == null || b == null || !parent.ContainsKey(a) || !parent.ContainsKey(b)) return;
                string ra = Find(a), rb = Find(b);
                if (!string.Equals(ra, rb, StringComparison.OrdinalIgnoreCase)) parent[ra] = rb;
            }

            foreach (var j in w.Joints) Join(j.ObjectA, j.ObjectB);
            foreach (var c in w.Cables) Join(c.A.ObjectId, c.B.ObjectId);
            foreach (var m in w.Mates ?? new List<WorldMate>())
            {
                var objs = m.Features.Select(f => f.Object).Where(x => !string.IsNullOrEmpty(x)).ToList();
                for (int i = 1; i < objs.Count; i++) Join(objs[0], objs[i]);
            }

            var groups = w.Objects.GroupBy(o => Find(o.Id), StringComparer.OrdinalIgnoreCase).Select(g => g.ToList()).ToList();
            var devices = new List<List<WorldObject>>();
            foreach (var g in groups)
            {
                bool electronic = g.Any(o => o.Kind is WorldObjectKind.Board or WorldObjectKind.Component);
                bool loose = g.All(o => WorldPhysics.IsLiquid(o) || WorldPhysics.IsCloth(o));
                bool moving = g.Any(o => !o.IsStatic);
                if (loose && !electronic) continue;
                if (g.Count == 1 && g[0].Kind != WorldObjectKind.Board) continue;   // a part standing alone (a fence, a pallet) is the world's
                if (electronic || (g.Count >= 2 && moving)) devices.Add(g);
            }

            var names = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
            var result = new List<Device>();
            foreach (var g in devices)
            {
                string name = devices.Count == 1 ? title : MainName(w, g);
                string unique = name;
                for (int n = 2; !names.Add(unique); n++) unique = name + " " + n;
                result.Add(new Device { Name = unique, Ids = g.Select(o => o.Id).ToList() });
            }

            return result;
        }

        /// <summary>A device's name: its board's, else its biggest moving part's.</summary>
        private static string MainName(WorldDocument w, List<WorldObject> g)
        {
            var board = g.FirstOrDefault(o => o.Kind == WorldObjectKind.Board);
            if (board != null) return board.Name;
            var main = g.Where(o => !o.IsStatic).OrderByDescending(o => o.SizeX * o.SizeY * o.SizeZ).FirstOrDefault() ?? g[0];
            return main.Name;
        }

        /// <summary>A device's assembly: the template with only its parts (and what lies among them), as an assembly.</summary>
        public static WorldDocument AssemblyOf(WorldDocument template, Device device)
        {
            var montaj = template.Clone();
            var keep = new HashSet<string>(device.Ids, StringComparer.OrdinalIgnoreCase);
            montaj.Remove(montaj.Objects.Where(o => !keep.Contains(o.Id)).ToList());
            montaj.Designs.RemoveAll(d => montaj.Objects.All(o => !string.Equals(o.DesignId, d.Id, StringComparison.OrdinalIgnoreCase)));
            montaj.IsAssembly = true;
            montaj.Title = device.Name;
            montaj.Description = string.Empty;
            montaj.Terrain = null;
            montaj.Hmi = null;
            montaj.HmiAlarms = null;
            montaj.HmiPanel = null;
            montaj.Robots = null;
            // its parts' behaviours and own air are its own; the wind, the fields and what runs the whole world stay the world's
            var sdk = montaj.Sdk;
            montaj.Sdk = new Sdk.WorldSdkSettings { ObjectAero = sdk.ObjectAero, Behaviors = sdk.Behaviors.Where(b => b.ObjectId != null).ToList(), Scripts = sdk.Scripts, EnabledPlugins = sdk.EnabledPlugins };
            montaj.DefaultParent = null;
            montaj.Preview = null;
            return montaj;
        }

        private const string Held = "!";

        /// <summary>
        /// The world with each device put in as the assembly at <paramref name="paths"/> (same order as the devices), where
        /// it stood, its parts keeping their ids.
        /// </summary>
        public static WorldDocument WorldOf(WorldDocument template, IReadOnlyList<Device> devices, IReadOnlyList<WorldDocument> assemblies, IReadOnlyList<string> paths)
        {
            var world = template.Clone();
            var parts = new HashSet<string>(devices.SelectMany(d => d.Ids), StringComparer.OrdinalIgnoreCase);
            world.TakeOut(world.Objects.Where(o => parts.Contains(o.Id)).ToList());

            // what is on its parts comes back with each assembly; what else names one of them finds it again under its id, held
            // meanwhile under a name of its own (a part just placed may have that id until it takes its own back)
            WorldBelongings.Renumber(world, parts.ToDictionary(id => id, id => Held + id, StringComparer.OrdinalIgnoreCase));
            bool OnPart(string? id) => id != null && id.StartsWith(Held, StringComparison.Ordinal);
            world.Loads?.RemoveAll(l => OnPart(l.Target));
            if (world.Loads is { Count: 0 }) world.Loads = null;
            world.Sensors?.RemoveAll(s => (string?)s["object"] is { } on && (OnPart(on) || template.Objects.Any(o => o.Name == on && parts.Contains(o.Id))));
            if (world.Sensors is { Count: 0 }) world.Sensors = null;
            world.Sdk.Behaviors.RemoveAll(b => OnPart(b.ObjectId));
            world.Sdk.ObjectAero.RemoveAll(a => OnPart(a.ObjectId));
            world.Designs.RemoveAll(d => world.Objects.All(o => !string.Equals(o.DesignId, d.Id, StringComparison.OrdinalIgnoreCase)));
            if (world.DefaultParent != null && world.Find(world.DefaultParent) == null) world.DefaultParent = null;
            for (int i = 0; i < devices.Count; i++)
            {
                var montaj = assemblies[i];
                var objects = montaj.Objects;
                if (objects.Count == 0) continue;
                // the frame Place uses maps the assembly's middle to the pose: its own middle keeps every part where it was
                double cx = (objects.Min(o => o.Pose.X) + objects.Max(o => o.Pose.X)) / 2;
                double cy = (objects.Min(o => o.Pose.Y) + objects.Max(o => o.Pose.Y)) / 2;
                var robot = WorldRobots.Place(world, montaj, paths[i], new WorldPose { X = cx, Y = cy }, devices[i].Name);
                KeepIds(world, robot);
            }

            WorldBelongings.Renumber(world, parts.ToDictionary(id => Held + id, id => id, StringComparer.OrdinalIgnoreCase));

            // [b42-dik-aci] a part that names one of another assembly's (the igniter of a rocket's motor, on its pad) names it here
            foreach (var was in template.Objects)
            {
                if (!parts.Contains(was.Id) || world.Find(was.Id) is not { } o) continue;
                foreach (var p in was.Parameters)
                    if (WorldReferences.IsReference(p.Key) && !o.Parameters.ContainsKey(p.Key) && world.Find(WorldReferences.IdOf(p.Value)) != null) o.Parameters[p.Key] = p.Value;
            }

            return world;
        }

        /// <summary>The placed parts take back the ids they had in the template (what refers to them by id still finds them).</summary>
        private static void KeepIds(WorldDocument world, WorldRobot robot)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var placed = WorldRobots.ObjectsOf(world, robot.Id);
            var others = new HashSet<string>(world.Objects.Except(placed).Select(o => o.Id), StringComparer.OrdinalIgnoreCase);
            foreach (var o in placed)
                if (!string.IsNullOrEmpty(o.RobotPart) && !others.Contains(o.RobotPart!)) map[o.Id] = o.RobotPart!;
            foreach (var o in placed) o.Id = map.TryGetValue(o.Id, out var was) ? was : o.Id;
            WorldBelongings.Renumber(world, map);
            string Map(string id) => map.TryGetValue(id, out var to) ? to : id;
            foreach (var j in world.Joints)
            {
                j.ObjectA = Map(j.ObjectA);
                if (j.ObjectB != null) j.ObjectB = Map(j.ObjectB);
            }

            foreach (var c in world.Cables)
            {
                c.A.ObjectId = Map(c.A.ObjectId);
                c.B.ObjectId = Map(c.B.ObjectId);
            }

            foreach (var m in world.Mates ?? new List<WorldMate>())
                foreach (var f in m.Features)
                    f.Object = Map(f.Object);
        }
    }
}
