using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [film-kap-tabani] Whether the liquid reaches the gap between two bodies. It was wet wherever the liquid was near, whatever stood between: the oil in a
    /// cup wetted the table under it through the cup's own floor, the cup hung a tenth of a millimetre over the table on a film of it and slid on without
    /// slowing. Now a particle has to touch both surfaces, with no other body in between.
    /// </summary>
    public sealed partial class LiquidBody
    {
        /// <summary>Where the particles are that touch both of two bodies, as its last step left them.</summary>
        private sealed class Gap
        {
            public int Step = -1, Count;
            public Vec3 A, B;
            public readonly List<Vec3> At = new List<Vec3>();
            public readonly List<int> Of = new List<int>();   // and which they are
        }

        private readonly List<SceneBody> _between = new List<SceneBody>();
        private readonly Dictionary<(SceneBody A, SceneBody? B), Gap> _gaps = new Dictionary<(SceneBody A, SceneBody? B), Gap>();

        /// <summary>Whether it is between two bodies (the second null: the ground) where they meet at a point.</summary>
        public bool Wets(PhysicsScene scene, Vec3 at, SceneBody a, SceneBody? b)
        {
            // a round one's surface leaves the other so slowly that a particle finds room √(2Rs) from where they meet
            double round = Math.Min(RoundOf(a), b != null ? RoundOf(b) : double.MaxValue), near = 1.5 * Spacing;
            double reach = near + (round < double.MaxValue ? Math.Sqrt(2 * round * Spacing) : 0);
            if (!Wets(at, reach - near)) return false;
            foreach (var p in Between(scene, a, b, near).At)
                if ((p - at).LengthSquared <= reach * reach) return true;
            return false;
        }

        private static double RoundOf(SceneBody b) => b.WireShape is { } s && s.Kind != ShapeKind.Box ? s.BoundingRadius : double.MaxValue;

        private Gap Between(PhysicsScene scene, SceneBody a, SceneBody? b, double near)
        {
            if (!_gaps.TryGetValue((a, b), out var gap))
            {
                if (_gaps.Count > 256) _gaps.Clear();
                _gaps[(a, b)] = gap = new Gap();
            }

            var stands = b?.Position ?? Vec3.Zero;
            double still = 0.01 * Spacing;
            if (gap.Step == _wetStep && gap.Count == Count && (gap.A - a.Position).LengthSquared < still * still && (gap.B - stands).LengthSquared < still * still) return gap;
            (gap.Step, gap.Count, gap.A, gap.B) = (_wetStep, Count, a.Position, stands);
            gap.At.Clear();
            gap.Of.Clear();
            // the cheap look first: outside the ball round either body it touches neither, and a box is asked before a mesh
            double farA = FarOf(a, near), farB = b != null ? FarOf(b, near) : 0;
            bool meshFirst = b != null && a.WireShape?.Kind == ShapeKind.Mesh, looked = false;
            for (int i = 0; i < Count; i++)
            {
                var p = new Vec3(_x[3 * i], _x[3 * i + 1], _x[3 * i + 2]);
                if ((p - a.Position).LengthSquared > farA || b != null && (p - b.Position).LengthSquared > farB) continue;
                double da = 0, db;
                Vec3 na = default, nb;
                if (!meshFirst && !NearTo(a, p, near, out da, out na)) continue;
                if (b == null)
                {
                    nb = scene.GroundNormal(p.X, p.Y);
                    db = (p.Z - scene.GroundHeight(p.X, p.Y)) * nb.Z;
                    if (db > near) continue;
                }
                else if (!NearTo(b, p, near, out db, out nb)) continue;
                if (meshFirst && !NearTo(a, p, near, out da, out na)) continue;
                if (!looked) LookBetween(scene, a, b);
                looked = true;
                if (Hidden(b, p, nb, db) || Hidden(a, p, na, da)) continue;
                gap.At.Add(p);
                gap.Of.Add(i);
            }

            return gap;
        }

        /// <summary>The solids that can stand between a point near both and either: those whose ball meets the ball round each.</summary>
        private void LookBetween(PhysicsScene scene, SceneBody a, SceneBody? b)
        {
            _between.Clear();
            bool Meets(SceneBody c, double r, SceneBody of) => of.WireShape is { } s && (c.Position - of.Position).Length < r + s.BoundingRadius + 3 * Spacing;
            foreach (var c in scene.Bodies)
                if (c.Collides && (Ignore == null || !Ignore.Contains(c)) && c.WireShape is { HasSolid: true } s && Meets(c, s.BoundingRadius, a) && (b == null || Meets(c, s.BoundingRadius, b))) _between.Add(c);
        }

        private static double FarOf(SceneBody body, double near) => body.WireShape is { } s ? (s.BoundingRadius + near) * (s.BoundingRadius + near) : 0;

        private static bool NearTo(SceneBody body, Vec3 p, double near, out double distance, out Vec3 normal)
        {
            (distance, normal) = (0, default);
            if (body.WireShape is not { HasSolid: true } shape) return false;
            var from = p - body.Position;
            if (!body.SignedDistanceSolid(shape, body.Orientation.InverseRotate(from), near, out distance, out var local) || distance > near) return false;
            normal = body.Orientation.Rotate(local);
            return true;
        }

        /// <summary>Whether another body stands between a point and the surface of one, <paramref name="distance"/> behind it along a normal: a vessel's floor, though its wall is asked about.</summary>
        private bool Hidden(SceneBody? of, Vec3 p, Vec3 normal, double distance)
        {
            if (distance <= 0) return false;
            foreach (var body in _between)
            {
                if (body == of) continue;
                var shape = body.WireShape!;
                double far = shape.BoundingRadius + distance;
                if ((p - body.Position).LengthSquared > far * far) continue;
                if (body.RaycastSolid(shape, body.Orientation.InverseRotate(p - body.Position), body.Orientation.InverseRotate(-normal), distance, out double t, out _) && t < distance) return true;
            }

            return false;
        }
    }
}
