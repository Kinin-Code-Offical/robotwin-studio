using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    public sealed partial class WorldPhysics
    {
        /// <summary>How deep a free part may start in the floor before it is set on it (m): a resting contact's own overlap stays.</summary>
        internal const double FloorStartTolerance = 1e-4;

        /// <summary>
        /// [kablo-baslangic] A free part, or a group of parts joined only to each other, whose solid starts below the floor is
        /// set on it before the run: a part cannot stand in the floor, and the floor would throw it up in the first
        /// steps instead (an Arduino placed at its board's underside, its solder pins 2.9 mm into the floor, jumped up
        /// 2.9 mm when Run was pressed and swung the six cables plugged into it for two seconds). A group is lifted whole,
        /// by its deepest point, so its joints keep their shape; a group held by a static part or joined to the world
        /// stays where it is.
        /// </summary>
        private void OutOfTheFloor()
        {
            if (!Scene.GroundEnabled) return;
            var bodies = Scene.Bodies;
            if (bodies.Count == 0) return;
            var index = new Dictionary<SceneBody, int>(bodies.Count);
            for (int i = 0; i < bodies.Count; i++) index[bodies[i]] = i;
            var parent = new int[bodies.Count];
            for (int i = 0; i < parent.Length; i++) parent[i] = i;
            int Root(int i)
            {
                while (parent[i] != i) i = parent[i] = parent[parent[i]];
                return i;
            }

            var held = new bool[bodies.Count];
            for (int i = 0; i < bodies.Count; i++) held[i] = bodies[i].IsStatic || bodies[i].IsKinematic;
            foreach (var j in Scene.Joints)
            {
                if (!index.TryGetValue(j.ChildBody, out int c)) continue;
                if (j.ParentBody == null || !index.TryGetValue(j.ParentBody, out int p))
                {
                    held[c] = true;   // joined to the world
                    continue;
                }

                int rc = Root(c), rp = Root(p);
                if (rc != rp) parent[rc] = rp;
            }

            var heldGroup = new HashSet<int>();
            for (int i = 0; i < bodies.Count; i++)
                if (held[i]) heldGroup.Add(Root(i));
            var depth = new Dictionary<int, double>();
            for (int i = 0; i < bodies.Count; i++)
            {
                int g = Root(i);
                if (heldGroup.Contains(g)) continue;
                var b = bodies[i];
                if (!b.Collides || b.EffectiveShape is not { } shape || !shape.HasSolid) continue;
                double d = 0;
                if (b.Pieces is { Length: > 0 } pieces)
                {
                    foreach (var piece in pieces) d = Math.Max(d, Below(b, piece));
                }
                else
                {
                    d = Below(b, shape);
                }

                if (d > (depth.TryGetValue(g, out double was) ? was : 0)) depth[g] = d;
            }

            foreach (var kv in depth)
            {
                if (kv.Value <= FloorStartTolerance) continue;
                var lift = new Vec3(0, 0, kv.Value);
                for (int i = 0; i < bodies.Count; i++)
                    if (Root(i) == kv.Key) bodies[i].Position += lift;
            }
        }

        /// <summary>How far a body's solid reaches below the floor under its lowest point (m; 0 above it).</summary>
        private double Below(SceneBody b, CollisionShape shape)
        {
            var down = b.Orientation.InverseRotate(new Vec3(0, 0, -1));
            var low = b.Position + b.Orientation.Rotate(shape.Support(down));
            double d = Scene.GroundHeight(low.X, low.Y) - low.Z;
            return double.IsFinite(d) && d > 0 ? d : 0;
        }
    }
}
