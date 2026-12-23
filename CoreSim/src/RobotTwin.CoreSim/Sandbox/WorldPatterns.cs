using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [pattern] SolidWorks' and Fusion's component patterns: copies of the chosen parts (with what is mounted on them) in a
    /// row by a step, or round an axis through a point. The count includes the original; a full turn shares 360° among
    /// them, a partial one puts the last copy at the end of the angle. A copy can be fixed where its original is fixed
    /// (screws on a plate stay screwed on), so the pattern needs no further joints.
    /// </summary>
    public static class WorldPatterns
    {
        /// <summary>A row: copies 1 … count−1 moved by step × i. Returns every object made.</summary>
        public static List<WorldObject> Linear(WorldDocument world, IReadOnlyList<string> ids, int count, Vec3 step, bool keepMount = true) =>
            Make(world, ids, count, (copy, i) => { }, i => step * i, keepMount);

        /// <summary>Round an axis through a pivot: copy i turned by i × (360° / count), or by i × angle / (count − 1) for less than a full turn.</summary>
        public static List<WorldObject> Circular(WorldDocument world, IReadOnlyList<string> ids, int count, double totalDegrees, Vec3 axis, Vec3 pivot, bool keepMount = true)
        {
            bool full = Math.Abs(Math.Abs(totalDegrees) - 360) < 1e-9 || Math.Abs(totalDegrees) > 360;
            double each = count <= 1 ? 0 : full ? 360.0 / count : totalDegrees / (count - 1);
            var unit = axis.Length > 1e-12 ? axis.Normalized() : Vec3.UnitZ;
            return Make(world, ids, count, (root, i) =>
            {
                var turn = Quat.FromAxisAngle(unit, each * i * Math.PI / 180);
                world.RotateAssembly(root, turn, pivot);
            }, _ => Vec3.Zero, keepMount, (i, p) => pivot + Quat.FromAxisAngle(unit, each * i * Math.PI / 180).Rotate(p - pivot));
        }

        private static List<WorldObject> Make(WorldDocument world, IReadOnlyList<string> ids, int count, Action<WorldObject, int> place, Func<int, Vec3> offset, bool keepMount, Func<int, Vec3, Vec3>? turned = null)
        {
            var made = new List<WorldObject>();
            if (count < 2 || ids.Count == 0) return made;
            // the chosen parts not mounted on another chosen one: each carries its own riders
            var chosen = ids.Where(id => world.Find(id) != null).ToList();
            var ridden = new HashSet<string>(chosen.SelectMany(id => world.MountedOn(id)).Select(m => m.Id), StringComparer.OrdinalIgnoreCase);
            var roots = chosen.Where(id => !ridden.Contains(id)).ToList();
            var fragment = WorldFragment.Take(world, roots);
            var inside = new HashSet<string>(fragment.Objects.Select(o => o.Id), StringComparer.OrdinalIgnoreCase);
            // where each root is fixed outside the pattern (a plate, the ground): its copies are fixed there too
            var holds = keepMount
                ? roots.Select(r => (Root: r, Joint: world.Joints.FirstOrDefault(j => string.Equals(j.ObjectA, r, StringComparison.OrdinalIgnoreCase)
                                                                                       && j.Kind == WorldJointKind.Fixed && string.IsNullOrEmpty(j.PortB)
                                                                                       && (j.ObjectB == null || !inside.Contains(j.ObjectB)))))
                       .Where(x => x.Joint != null).ToDictionary(x => x.Root, x => x.Joint!, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, WorldJoint>(StringComparer.OrdinalIgnoreCase);

            using var names = world.BeginAdding();
            for (int i = 1; i < count; i++)
            {
                int before = world.Objects.Count, ropes = world.Ropes?.Count ?? 0;
                fragment.PasteInto(world, offset(i));
                if (turned != null)
                {
                    // [kopya-baglar] what is placed in the world itself goes round with its copy: a rope's end, a pump's hose
                    foreach (var end in (world.Ropes ?? new List<WorldRope>()).Skip(ropes).SelectMany(r => new[] { r.A, r.B }).Where(e => string.IsNullOrEmpty(e.ObjectId)))
                    {
                        var p = turned(i, new Vec3(end.X, end.Y, end.Z));
                        (end.X, end.Y, end.Z) = (p.X, p.Y, p.Z);
                    }

                    foreach (var o in world.Objects.Skip(before)) WorldReferences.Move(o, p => turned(i, p));
                }

                var copies = world.Objects.GetRange(before, world.Objects.Count - before);   // every copy, in the fragment's order (the paste returns only roots)
                made.AddRange(copies);
                for (int k = 0; k < fragment.Objects.Count && k < copies.Count; k++)
                {
                    string source = fragment.Objects[k].Id;
                    if (!roots.Contains(source, StringComparer.OrdinalIgnoreCase)) continue;
                    var copy = copies[k];
                    place(copy, i);
                    if (holds.TryGetValue(source, out var hold))
                        world.Joints.Add(new WorldJoint
                        {
                            Id = world.NextId("J"),
                            Kind = WorldJointKind.Fixed,
                            ObjectA = copy.Id,
                            ObjectB = hold.ObjectB,
                            AnchorX = copy.Pose.X,
                            AnchorY = copy.Pose.Y,
                            AnchorZ = copy.Pose.Z,
                            Fastening = hold.Fastening,
                            BreakForce = hold.BreakForce,
                            BreakTorque = hold.BreakTorque
                        });
                }
            }

            return made;
        }
    }
}
